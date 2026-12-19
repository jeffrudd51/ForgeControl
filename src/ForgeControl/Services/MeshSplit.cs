namespace ForgeControl.Services;

/// <summary>A triangle mesh: vertices (x, y, z) and triangles (three vertex indices, counter-clockwise seen from outside).</summary>
public sealed class TriMesh
{
    public readonly List<double[]> V = new();
    public readonly List<int[]> T = new();

    public int Add(double x, double y, double z) { V.Add(new[] { x, y, z }); return V.Count - 1; }

    public (double[] Min, double[] Max) Bounds()
    {
        var min = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
        var max = new[] { double.MinValue, double.MinValue, double.MinValue };
        foreach (var t in T)
            foreach (var i in t)
                for (var a = 0; a < 3; a++) { min[a] = Math.Min(min[a], V[i][a]); max[a] = Math.Max(max[a], V[i][a]); }
        return (min, max);
    }

    public void Translate(double dx, double dy, double dz)
    {
        foreach (var v in V) { v[0] += dx; v[1] += dy; v[2] += dz; }
    }
}

/// <summary>
/// Straight cuts through a closed mesh, for models too big for the bed: each cut face is closed over, and pin holes are
/// sunk into both sides of a cut where there's solid enough around them, so the pieces line up and can be glued.
/// Every piece is checked to be a closed solid; anything that doesn't come out clean is refused, never returned broken.
/// </summary>
public static class MeshSplit
{
    /// <summary>Pin and hole sizes (mm): a 5 mm pin in a 5.4 mm hole, 7 mm deep on each side, with 2.5 mm of wall around it.</summary>
    public const double PinD = 5.0, HoleD = 5.4, PocketDepth = 7, Wall = 2.5;
    public static double PinLength => 2 * PocketDepth - 1;
    /// <summary>Which check stopped the last refused cut (for the log).</summary>
    public static string? LastFailure;
    const int Segments = 24;

    /// <summary>The two in-plane axes of a cut across <paramref name="axis"/>, in the order that makes a counter-clockwise
    /// outline face +axis.</summary>
    static (int U, int W) InPlane(int axis) => axis switch { 0 => (1, 2), 1 => (2, 0), _ => (0, 1) };

    /// <summary>The same mesh with identical vertices merged (3MF meshes from STLs often repeat them), degenerate triangles dropped.</summary>
    public static TriMesh Weld(TriMesh m) => Weld(m, out _);

    /// <summary>As <see cref="Weld(TriMesh)"/>, and <paramref name="kept"/> is the index in <paramref name="m"/> of each triangle kept.</summary>
    public static TriMesh Weld(TriMesh m, out int[] kept)
    {
        var map = new Dictionary<(long, long, long), int>();
        var o = new TriMesh();
        var idx = new int[m.V.Count];
        for (var i = 0; i < m.V.Count; i++)
        {
            var v = m.V[i];
            var key = ((long)Math.Round(v[0] * 1e5), (long)Math.Round(v[1] * 1e5), (long)Math.Round(v[2] * 1e5));
            if (!map.TryGetValue(key, out var j)) map[key] = j = o.Add(v[0], v[1], v[2]);
            idx[i] = j;
        }
        var keep = new List<int>(m.T.Count);
        for (var t = 0; t < m.T.Count; t++)
        {
            var tri = m.T[t];
            int a = idx[tri[0]], b = idx[tri[1]], c = idx[tri[2]];
            if (a != b && b != c && a != c) { o.T.Add(new[] { a, b, c }); keep.Add(t); }
        }
        kept = keep.ToArray();
        return o;
    }

    /// <summary>What keeps a mesh from being a closed solid: edges with no triangle on the other side, edges of three or
    /// more triangles, and edges two triangles run the same way (one of them facing the wrong way).</summary>
    public static (int Open, int Shared, int Flipped) Defects(TriMesh m)
    {
        var count = new Dictionary<(int, int), (int Fwd, int Back)>();
        foreach (var t in m.T)
            for (var k = 0; k < 3; k++)
            {
                int a = t[k], b = t[(k + 1) % 3];
                var key = a < b ? (a, b) : (b, a);
                var c = count.GetValueOrDefault(key);
                count[key] = a < b ? (c.Fwd + 1, c.Back) : (c.Fwd, c.Back + 1);
            }
        int open = 0, shared = 0, flipped = 0;
        foreach (var (fwd, back) in count.Values)
        {
            var n = fwd + back;
            if (n == 1) open++;
            else if (n > 2) shared++;
            else if (fwd != 1) flipped++;
        }
        return (open, shared, flipped);
    }

    /// <summary>No open edges and none facing the wrong way: solid enough to cut. Edges shared by three or more
    /// triangles (two parts of a model touching along an edge) are allowed; cuts avoid them.</summary>
    public static bool IsSolid(TriMesh m)
    {
        if (m.T.Count == 0) return false;
        var d = Defects(m);
        return d.Open == 0 && d.Flipped == 0;
    }

    /// <summary>Every edge is shared by exactly two triangles running opposite ways: a closed, consistently facing solid.</summary>
    public static bool IsClosed(TriMesh m)
    {
        if (m.T.Count == 0) return false;
        var edges = new HashSet<(int, int)>();
        foreach (var t in m.T)
            for (var k = 0; k < 3; k++)
                if (!edges.Add((t[k], t[(k + 1) % 3]))) return false;
        foreach (var (a, b) in edges)
            if (!edges.Contains((b, a))) return false;
        return true;
    }

    /// <summary>No holes: every edge is used as often one way as the other. Unlike <see cref="IsClosed"/> this lets two
    /// surfaces touch along an edge (four triangles on it), which many downloaded models do and which isn't a hole.</summary>
    public static bool HasNoHoles(TriMesh m)
    {
        if (m.T.Count == 0) return false;
        var edges = new Dictionary<(int, int), int>(m.T.Count * 3 / 2);
        foreach (var t in m.T)
            for (var k = 0; k < 3; k++)
            {
                int a = t[k], b = t[(k + 1) % 3];
                var key = a < b ? (a, b) : (b, a);
                edges[key] = edges.GetValueOrDefault(key) + (a < b ? 1 : -1);
            }
        return edges.Values.All(n => n == 0);
    }

    /// <summary>
    /// Cuts <paramref name="m"/> into as few straight pieces as fit a bed of <paramref name="bed"/> (width, depth, height,
    /// with <paramref name="margin"/> to spare), with pin holes across each cut. Null, with the reason, when a clean split
    /// can't be made.
    /// </summary>
    public static List<TriMesh>? Split(TriMesh m, double[] bed, double margin, out int pins, out string? why)
    {
        pins = 0;
        why = null;
        var (min, max) = m.Bounds();
        var planes = new List<(int Axis, double At)>();
        for (var a = 0; a < 3; a++)
        {
            var size = max[a] - min[a];
            var n = (int)Math.Ceiling(size / Math.Max(10, bed[a] - margin));
            for (var k = 1; k < n; k++) planes.Add((a, min[a] + size * k / n));
        }
        var pieces = new List<TriMesh> { m };
        foreach (var (axis, at) in planes)
        {
            var next = new List<TriMesh>();
            foreach (var p in pieces)
            {
                var (pmin, pmax) = p.Bounds();
                if (pmin[axis] > at - 0.01 || pmax[axis] < at + 0.01) { next.Add(p); continue; }
                // A cut that runs through an awkward spot (an edge three triangles share) moves a few millimetres.
                (TriMesh Neg, TriMesh Pos)? cut = null;
                List<(double U, double W)> spots = new();
                foreach (var shift in new[] { 0.0, 3, -3, 7, -7, 12, -12 })
                {
                    spots = PinSpots(p, axis, at + shift, planes.Where(o => o.Axis != axis).ToList());
                    cut = Cut(p, axis, at + shift, spots);
                    if (cut != null) break;
                }
                if (cut == null) { why = "a cut didn't come out as a clean, closed solid"; return null; }
                pins += spots.Count;
                if (cut.Value.Neg.T.Count > 0) next.Add(cut.Value.Neg);
                if (cut.Value.Pos.T.Count > 0) next.Add(cut.Value.Pos);
            }
            pieces = next;
        }
        foreach (var p in pieces)
        {
            if (!IsSolid(p)) { why = "a piece didn't come out as a closed solid"; { LastFailure = "a piece wasn't closed"; return null; } }
            var (pmin, pmax) = p.Bounds();
            for (var a = 0; a < 3; a++)
                if (pmax[a] - pmin[a] > bed[a] + 0.01) { why = "a piece would still be too big"; { LastFailure = "a piece was still too big"; return null; } }
        }
        return pieces;
    }

    /// <summary>One pin per pocket pair: upright cylinders in a row, for their own plate.</summary>
    public static TriMesh Pins(int count)
    {
        var m = new TriMesh();
        var cols = Math.Max(1, (int)Math.Ceiling(Math.Sqrt(count)));
        for (var i = 0; i < count; i++)
        {
            var (cx, cy) = ((i % cols) * (PinD + 5), (i / cols) * (PinD + 5));
            var bottom = new int[Segments];
            var top = new int[Segments];
            for (var s = 0; s < Segments; s++)
            {
                var ang = 2 * Math.PI * s / Segments;
                var (x, y) = (cx + PinD / 2 * Math.Cos(ang), cy + PinD / 2 * Math.Sin(ang));
                bottom[s] = m.Add(x, y, 0);
                top[s] = m.Add(x, y, PinLength);
            }
            var bc = m.Add(cx, cy, 0);
            var tc = m.Add(cx, cy, PinLength);
            for (var s = 0; s < Segments; s++)
            {
                var n = (s + 1) % Segments;
                m.T.Add(new[] { bottom[s], bottom[n], top[n] });
                m.T.Add(new[] { bottom[s], top[n], top[s] });
                m.T.Add(new[] { bc, bottom[n], bottom[s] });
                m.T.Add(new[] { tc, top[s], top[n] });
            }
        }
        return m;
    }

    // ---- one cut ---------------------------------------------------------------------------------

    /// <summary>
    /// Splits a closed mesh at <paramref name="axis"/> = <paramref name="c"/>: the part below and the part above, each with
    /// its cut face closed over, and a pin hole in both at each of <paramref name="pins"/> (in-plane positions). Null when
    /// the result wouldn't be clean.
    /// </summary>
    public static (TriMesh Neg, TriMesh Pos)? Cut(TriMesh m, int axis, double c, IReadOnlyList<(double U, double W)> pins)
    {
        // Keep the plane off the vertices, so every crossing is a clean edge crossing.
        for (var tries = 0; tries < 100 && m.V.Any(v => Math.Abs(v[axis] - c) < 1e-5); tries++) c += 3.7e-5;
        var (ua, wa) = InPlane(axis);
        var all = new List<double[]>(m.V.Select(v => (double[])v.Clone()));
        var neg = new List<int[]>();
        var pos = new List<int[]>();
        var crossing = new Dictionary<(int, int), int>();
        var segs = new List<(int A, int B)>();

        int At(int a, int b)
        {
            var key = a < b ? (a, b) : (b, a);
            if (crossing.TryGetValue(key, out var i)) return i;
            var (pa, pb) = (m.V[a], m.V[b]);
            var t = (c - pa[axis]) / (pb[axis] - pa[axis]);
            var p = new double[3];
            for (var j = 0; j < 3; j++) p[j] = pa[j] + (pb[j] - pa[j]) * t;
            p[axis] = c;
            all.Add(p);
            return crossing[key] = all.Count - 1;
        }

        foreach (var t in m.T)
        {
            var below = t.Select(i => m.V[i][axis] < c).ToArray();
            var nBelow = below.Count(x => x);
            if (nBelow == 3) { neg.Add(t); continue; }
            if (nBelow == 0) { pos.Add(t); continue; }
            // The vertex alone on its side, then the other two in the triangle's own order (keeps it facing out).
            var k = below[0] != below[1] && below[0] != below[2] ? 0 : below[1] != below[0] && below[1] != below[2] ? 1 : 2;
            int p0 = t[k], q = t[(k + 1) % 3], r = t[(k + 2) % 3];
            int i1 = At(p0, q), i2 = At(p0, r);
            var (lone, other) = below[k] ? (neg, pos) : (pos, neg);
            lone.Add(new[] { p0, i1, i2 });
            other.Add(new[] { i1, q, r });
            other.Add(new[] { i1, r, i2 });
            segs.Add((i1, i2));
        }

        // The outline(s) where the plane meets the surface: closed loops through the crossing points.
        var adj = new Dictionary<int, List<int>>();
        foreach (var (a, b) in segs)
        {
            (adj.TryGetValue(a, out var la) ? la : adj[a] = new()).Add(b);
            (adj.TryGetValue(b, out var lb) ? lb : adj[b] = new()).Add(a);
        }
        if (adj.Values.Any(l => l.Count != 2)) { LastFailure = "the cut outline branches (the model's surface has open or shared edges)"; return null; }
        var loops = new List<List<int>>();
        var seen = new HashSet<int>();
        foreach (var start in adj.Keys)
        {
            if (seen.Contains(start)) continue;
            var loop = new List<int>();
            int prev = -1, cur = start;
            do
            {
                loop.Add(cur);
                seen.Add(cur);
                var nx = adj[cur][0] == prev ? adj[cur][1] : adj[cur][0];
                prev = cur;
                cur = nx;
            } while (cur != start && loop.Count <= adj.Count);
            if (cur != start || loop.Count < 3) { LastFailure = "a cut outline doesn't close"; return null; }
            loops.Add(loop);
        }

        (double X, double Y) P(int i) => (all[i][ua], all[i][wa]);

        // Outlines and holes: an outline inside an even number of others is solid's edge; inside an odd number, a hole's.
        var depth = loops.Select(l => loops.Count(o => !ReferenceEquals(o, l) && Inside(P(l[0]), o, P))).ToList();
        var outers = Enumerable.Range(0, loops.Count).Where(i => depth[i] % 2 == 0).ToList();
        var holesOf = outers.ToDictionary(i => i, _ => new List<List<int>>());
        for (var h = 0; h < loops.Count; h++)
        {
            if (depth[h] % 2 == 0) continue;
            var parent = outers.Where(o => depth[o] == depth[h] - 1 && Inside(P(loops[h][0]), loops[o], P)).ToList();
            if (parent.Count != 1) { LastFailure = "a hole in the cut face has no outline round it"; return null; }
            holesOf[parent[0]].Add(loops[h]);
        }

        // Pin holes: a ring on the plane (a hole in the cut face), walls down/up into each side, and a floor.
        var negWalls = new List<int[]>();
        var posWalls = new List<int[]>();
        var wallNormals = new List<double[]>();
        var posWallNormals = new List<double[]>();
        foreach (var (pu, pw) in pins)
        {
            var owner = outers.FirstOrDefault(o => Inside((pu, pw), loops[o], P) && !holesOf[o].Any(h => Inside((pu, pw), h, P)), -1);
            if (owner < 0) { LastFailure = "a pin landed outside the cut face"; return null; }
            int Ring(double at)
            {
                var first = all.Count;
                for (var s = 0; s < Segments; s++)
                {
                    var ang = 2 * Math.PI * s / Segments;
                    var p = new double[3];
                    p[axis] = at;
                    p[ua] = pu + HoleD / 2 * Math.Cos(ang);
                    p[wa] = pw + HoleD / 2 * Math.Sin(ang);
                    all.Add(p);
                }
                return first;
            }
            int Centre(double at) { var p = new double[3]; p[axis] = at; p[ua] = pu; p[wa] = pw; all.Add(p); return all.Count - 1; }
            var ring0 = Ring(c);
            holesOf[owner].Add(Enumerable.Range(ring0, Segments).ToList());
            foreach (var (side, sign) in new[] { (neg, -1), (pos, 1) })
            {
                var floorAt = c + sign * PocketDepth;
                var ring1 = Ring(floorAt);
                var centre = Centre(floorAt);
                for (var s = 0; s < Segments; s++)
                {
                    int a0 = ring0 + s, b0 = ring0 + (s + 1) % Segments, a1 = ring1 + s, b1 = ring1 + (s + 1) % Segments;
                    // The wall faces the hole's middle; the floor faces back out of the hole.
                    var mid = new double[3];
                    for (var j = 0; j < 3; j++) mid[j] = (all[a0][j] + all[b0][j]) / 2;
                    var toAxis = new double[3];
                    toAxis[ua] = pu - mid[ua];
                    toAxis[wa] = pw - mid[wa];
                    AddFacing(side, all, a0, b0, b1, toAxis);
                    AddFacing(side, all, a0, b1, a1, toAxis);
                    var up = new double[3];
                    up[axis] = -sign;
                    AddFacing(side, all, centre, a1, b1, up);
                }
            }
        }

        // Close the cut face on both sides: facing +axis on the part below, -axis on the part above.
        var plus = new double[3];
        plus[axis] = 1;
        var minus = new double[3];
        minus[axis] = -1;
        foreach (var o in outers)
        {
            var tris = Triangulate(loops[o], holesOf[o], P);
            if (tris == null) return null;
            foreach (var t in tris)
            {
                AddFacing(neg, all, t[0], t[1], t[2], plus);
                AddFacing(pos, all, t[0], t[1], t[2], minus);
            }
        }

        var negMesh = Compact(all, neg);
        var posMesh = Compact(all, pos);
        if ((negMesh.T.Count > 0 && !IsSolid(negMesh)) || (posMesh.T.Count > 0 && !IsSolid(posMesh))) { LastFailure = "a cut piece wasn't closed"; return null; }
        return (negMesh, posMesh);
    }

    static void AddFacing(List<int[]> into, List<double[]> v, int a, int b, int c, double[] want)
    {
        var (pa, pb, pc) = (v[a], v[b], v[c]);
        double ux = pb[0] - pa[0], uy = pb[1] - pa[1], uz = pb[2] - pa[2];
        double wx = pc[0] - pa[0], wy = pc[1] - pa[1], wz = pc[2] - pa[2];
        double nx = uy * wz - uz * wy, ny = uz * wx - ux * wz, nz = ux * wy - uy * wx;
        into.Add(nx * want[0] + ny * want[1] + nz * want[2] < 0 ? new[] { a, c, b } : new[] { a, b, c });
    }

    static TriMesh Compact(List<double[]> all, List<int[]> tris)
    {
        var m = new TriMesh();
        var map = new Dictionary<int, int>();
        foreach (var t in tris)
            m.T.Add(t.Select(i => map.TryGetValue(i, out var j) ? j : map[i] = m.Add(all[i][0], all[i][1], all[i][2])).ToArray());
        return m;
    }

    // ---- where pins go ---------------------------------------------------------------------------

    /// <summary>
    /// Up to four pin spots on a cut: inside the cut face with <see cref="Wall"/> of solid around the hole, and still inside
    /// the solid a pocket's depth (and a millimetre) to either side; away from the other cuts; spread apart.
    /// </summary>
    static List<(double U, double W)> PinSpots(TriMesh m, int axis, double c, List<(int Axis, double At)> others)
    {
        var (ua, wa) = InPlane(axis);
        var need = HoleD / 2 + Wall;
        var at = Section(m, axis, c);
        if (at.Count == 0) return new();
        var below = Section(m, axis, c - PocketDepth - 1);
        var above = Section(m, axis, c + PocketDepth + 1);
        double u0 = at.Min(s => Math.Min(s.A.X, s.B.X)), u1 = at.Max(s => Math.Max(s.A.X, s.B.X));
        double w0 = at.Min(s => Math.Min(s.A.Y, s.B.Y)), w1 = at.Max(s => Math.Max(s.A.Y, s.B.Y));
        var step = Math.Max(1.5, Math.Max(u1 - u0, w1 - w0) / 120);
        var candidates = new List<(double U, double W, double Clear)>();
        for (var u = u0 + need; u <= u1 - need; u += step)
            for (var w = w0 + need; w <= w1 - need; w += step)
            {
                if (others.Any(o => (o.Axis == ua && Math.Abs(u - o.At) < need + 1) || (o.Axis == wa && Math.Abs(w - o.At) < need + 1))) continue;
                var clear = Clearance((u, w), at);
                if (clear < need || Clearance((u, w), below) < need || Clearance((u, w), above) < need) continue;
                candidates.Add((u, w, clear));
            }
        var chosen = new List<(double U, double W)>();
        foreach (var cand in candidates.OrderByDescending(x => x.Clear))
        {
            if (chosen.Count == 4) break;
            if (chosen.All(p => Math.Sqrt((p.U - cand.U) * (p.U - cand.U) + (p.W - cand.W) * (p.W - cand.W)) > 25)) chosen.Add((cand.U, cand.W));
        }
        return chosen;
    }

    /// <summary>The plane's crossing with the surface as 2D segments (no loops needed).</summary>
    static List<((double X, double Y) A, (double X, double Y) B)> Section(TriMesh m, int axis, double c)
    {
        while (m.V.Any(v => Math.Abs(v[axis] - c) < 1e-5)) c += 3.7e-5;
        var (ua, wa) = InPlane(axis);
        var list = new List<((double, double), (double, double))>();
        (double, double) X(double[] a, double[] b)
        {
            var t = (c - a[axis]) / (b[axis] - a[axis]);
            return (a[ua] + (b[ua] - a[ua]) * t, a[wa] + (b[wa] - a[wa]) * t);
        }
        foreach (var t in m.T)
        {
            var p = t.Select(i => m.V[i]).ToArray();
            var pts = new List<(double, double)>();
            for (var k = 0; k < 3; k++)
            {
                var (a, b) = (p[k], p[(k + 1) % 3]);
                if ((a[axis] < c) != (b[axis] < c)) pts.Add(X(a, b));
            }
            if (pts.Count == 2) list.Add((pts[0], pts[1]));
        }
        return list;
    }

    /// <summary>How far a point is from the outline, when it's inside the solid (0 outside).</summary>
    static double Clearance((double X, double Y) p, List<((double X, double Y) A, (double X, double Y) B)> segs)
    {
        var crossings = 0;
        var best = double.MaxValue;
        foreach (var (a, b) in segs)
        {
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) crossings++;
            best = Math.Min(best, SegDist(p, a, b));
        }
        return crossings % 2 == 1 ? best : 0;
    }

    static double SegDist((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var len = dx * dx + dy * dy;
        var t = len == 0 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len, 0, 1);
        double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
        return Math.Sqrt(x * x + y * y);
    }

    // ---- filling a cut face ----------------------------------------------------------------------

    static bool Inside((double X, double Y) p, List<int> loop, Func<int, (double X, double Y)> P)
    {
        var inside = false;
        for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
        {
            var (a, b) = (P(loop[i]), P(loop[j]));
            if ((a.Y > p.Y) != (b.Y > p.Y) && p.X < a.X + (p.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y)) inside = !inside;
        }
        return inside;
    }

    static double Area(List<int> loop, Func<int, (double X, double Y)> P)
    {
        var s = 0.0;
        for (int i = 0, j = loop.Count - 1; i < loop.Count; j = i++)
        {
            var (a, b) = (P(loop[j]), P(loop[i]));
            s += a.X * b.Y - b.X * a.Y;
        }
        return s / 2;
    }

    static double Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c) =>
        (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    /// <summary>
    /// Triangles filling an outline with holes in it. Triangles are vertex indices; which way they face is set by the
    /// caller. Every outline point is used, so the face meets the walls with no gaps.
    /// </summary>
    public static List<int[]>? Triangulate(List<int> outer, List<List<int>> holes, Func<int, (double X, double Y)> P)
    {
        var flat = Earcut.Run(outer, holes, P);
        if (flat == null) return null;
        var tris = new List<int[]>(flat.Count / 3);
        for (var i = 0; i + 2 < flat.Count; i += 3) tris.Add(new[] { flat[i], flat[i + 1], flat[i + 2] });

        // Earcut drops points in a straight line with their neighbours. Those points are shared with the walls, so put
        // each back by splitting the triangle whose edge it sits on.
        var used = new HashSet<int>(tris.SelectMany(x => x));
        foreach (var v in outer.Concat(holes.SelectMany(h => h)).Distinct())
        {
            if (used.Contains(v)) continue;
            var pv = P(v);
            var done = false;
            for (var ti = 0; ti < tris.Count && !done; ti++)
            {
                var tr = tris[ti];
                for (var k = 0; k < 3 && !done; k++)
                {
                    int ia = tr[k], ib = tr[(k + 1) % 3], ic = tr[(k + 2) % 3];
                    var (pa, pb) = (P(ia), P(ib));
                    double dx = pb.X - pa.X, dy = pb.Y - pa.Y;
                    var len2 = dx * dx + dy * dy;
                    if (len2 < 1e-18) continue;
                    var s = ((pv.X - pa.X) * dx + (pv.Y - pa.Y) * dy) / len2;
                    if (s <= 1e-9 || s >= 1 - 1e-9) continue;
                    var off = Math.Abs((pv.X - pa.X) * dy - (pv.Y - pa.Y) * dx) / Math.Sqrt(len2);
                    if (off > 1e-6) continue;
                    tris[ti] = new[] { ia, v, ic };
                    tris.Add(new[] { v, ib, ic });
                    done = true;
                }
            }
            if (!done) { LastFailure = "a cut-face point was left out"; return null; }
            used.Add(v);
        }
        return tris;
    }

    /// <summary>
    /// Polygon-with-holes triangulation: a port of Mapbox's earcut (ISC licence, Vladimir Agafonkin), without the
    /// z-order speed-up.
    /// </summary>
    static class Earcut
    {
        sealed class Node
        {
            public int I;
            public double X, Y;
            public Node Prev = null!, Next = null!;
            public bool Steiner;
            public Node(int i, double x, double y) { I = i; X = x; Y = y; }
        }

        public static List<int>? Run(List<int> outer, List<List<int>> holes, Func<int, (double X, double Y)> P)
        {
            var triangles = new List<int>();
            var outerNode = LinkedList(outer, P, true);
            if (outerNode == null || outerNode.Next == outerNode.Prev) return triangles;
            if (holes.Count > 0)
            {
                var queue = new List<Node>();
                foreach (var h in holes)
                {
                    var list = LinkedList(h, P, false);
                    if (list == null) continue;
                    if (list == list.Next) list.Steiner = true;
                    queue.Add(Leftmost(list));
                }
                queue.Sort((a, b) => a.X.CompareTo(b.X));
                foreach (var h in queue) outerNode = EliminateHole(h, outerNode);
            }
            EarcutLinked(outerNode, triangles, 0);
            return triangles;
        }

        static Node? LinkedList(List<int> ring, Func<int, (double X, double Y)> P, bool clockwise)
        {
            var sum = 0.0;
            for (int i = 0, j = ring.Count - 1; i < ring.Count; j = i++)
            {
                var (pi, pj) = (P(ring[i]), P(ring[j]));
                sum += (pj.X - pi.X) * (pi.Y + pj.Y);
            }
            Node? last = null;
            if (clockwise == (sum > 0))
                foreach (var v in ring) { var p = P(v); last = Insert(v, p.X, p.Y, last); }
            else
                for (var i = ring.Count - 1; i >= 0; i--) { var p = P(ring[i]); last = Insert(ring[i], p.X, p.Y, last); }
            if (last != null && Equal(last, last.Next)) { Remove(last); last = last.Next; }
            return last;
        }

        static Node? Filter(Node? start, Node? end = null)
        {
            if (start == null) return start;
            end ??= start;
            var p = start;
            bool again;
            do
            {
                again = false;
                if (!p.Steiner && (Equal(p, p.Next) || Area(p.Prev, p, p.Next) == 0))
                {
                    Remove(p);
                    p = end = p.Prev;
                    if (p == p.Next) break;
                    again = true;
                }
                else p = p.Next;
            } while (again || p != end);
            return end;
        }

        static void EarcutLinked(Node? ear, List<int> triangles, int pass)
        {
            if (ear == null) return;
            var stop = ear;
            while (ear.Prev != ear.Next)
            {
                var prev = ear.Prev;
                var next = ear.Next;
                if (IsEar(ear))
                {
                    triangles.Add(prev.I); triangles.Add(ear.I); triangles.Add(next.I);
                    Remove(ear);
                    ear = next.Next;
                    stop = next.Next;
                    continue;
                }
                ear = next;
                if (ear == stop)
                {
                    if (pass == 0) EarcutLinked(Filter(ear), triangles, 1);
                    else if (pass == 1) EarcutLinked(CureLocalIntersections(Filter(ear)!, triangles), triangles, 2);
                    else SplitEarcut(ear, triangles);
                    break;
                }
            }
        }

        static bool IsEar(Node ear)
        {
            Node a = ear.Prev, b = ear, c = ear.Next;
            if (Area(a, b, c) >= 0) return false;
            double x0 = Math.Min(a.X, Math.Min(b.X, c.X)), y0 = Math.Min(a.Y, Math.Min(b.Y, c.Y));
            double x1 = Math.Max(a.X, Math.Max(b.X, c.X)), y1 = Math.Max(a.Y, Math.Max(b.Y, c.Y));
            var p = c.Next;
            while (p != a)
            {
                if (p.X >= x0 && p.X <= x1 && p.Y >= y0 && p.Y <= y1 &&
                    PointInTriangle(a.X, a.Y, b.X, b.Y, c.X, c.Y, p.X, p.Y) && Area(p.Prev, p, p.Next) >= 0) return false;
                p = p.Next;
            }
            return true;
        }

        static Node? CureLocalIntersections(Node start, List<int> triangles)
        {
            var p = start;
            do
            {
                Node a = p.Prev, b = p.Next.Next;
                if (!Equal(a, b) && Intersects(a, p, p.Next, b) && LocallyInside(a, b) && LocallyInside(b, a))
                {
                    triangles.Add(a.I); triangles.Add(p.I); triangles.Add(b.I);
                    Remove(p);
                    Remove(p.Next);
                    p = start = b;
                }
                p = p.Next;
            } while (p != start);
            return Filter(p);
        }

        static void SplitEarcut(Node start, List<int> triangles)
        {
            var a = start;
            do
            {
                var b = a.Next.Next;
                while (b != a.Prev)
                {
                    if (a.I != b.I && IsValidDiagonal(a, b))
                    {
                        var c = Split(a, b);
                        var a2 = Filter(a, a.Next);
                        var c2 = Filter(c, c.Next);
                        EarcutLinked(a2, triangles, 0);
                        EarcutLinked(c2, triangles, 0);
                        return;
                    }
                    b = b.Next;
                }
                a = a.Next;
            } while (a != start);
        }

        static Node EliminateHole(Node hole, Node outerNode)
        {
            var bridge = FindHoleBridge(hole, outerNode);
            if (bridge == null) return outerNode;
            var bridgeReverse = Split(bridge, hole);
            Filter(bridgeReverse, bridgeReverse.Next);
            return Filter(bridge, bridge.Next)!;
        }

        static Node? FindHoleBridge(Node hole, Node outerNode)
        {
            var p = outerNode;
            double hx = hole.X, hy = hole.Y, qx = double.NegativeInfinity;
            Node? m = null;
            do
            {
                if (hy <= p.Y && hy >= p.Next.Y && p.Next.Y != p.Y)
                {
                    var x = p.X + (hy - p.Y) * (p.Next.X - p.X) / (p.Next.Y - p.Y);
                    if (x <= hx && x > qx)
                    {
                        qx = x;
                        m = p.X < p.Next.X ? p : p.Next;
                        if (x == hx) return m;
                    }
                }
                p = p.Next;
            } while (p != outerNode);
            if (m == null) return null;

            var stop = m;
            double mx = m.X, my = m.Y, tanMin = double.PositiveInfinity;
            p = m;
            do
            {
                if (hx >= p.X && p.X >= mx && hx != p.X &&
                    PointInTriangle(hy < my ? hx : qx, hy, mx, my, hy < my ? qx : hx, hy, p.X, p.Y))
                {
                    var tan = Math.Abs(hy - p.Y) / (hx - p.X);
                    if (LocallyInside(p, hole) &&
                        (tan < tanMin || (tan == tanMin && (p.X > m.X || (p.X == m.X && SectorContainsSector(m, p))))))
                    {
                        m = p;
                        tanMin = tan;
                    }
                }
                p = p.Next;
            } while (p != stop);
            return m;
        }

        static bool SectorContainsSector(Node m, Node p) => Area(m.Prev, m, p.Prev) < 0 && Area(p.Next, m, m.Next) < 0;

        static Node Leftmost(Node start)
        {
            Node p = start, left = start;
            do
            {
                if (p.X < left.X || (p.X == left.X && p.Y < left.Y)) left = p;
                p = p.Next;
            } while (p != start);
            return left;
        }

        static bool PointInTriangle(double ax, double ay, double bx, double by, double cx, double cy, double px, double py) =>
            (cx - px) * (ay - py) >= (ax - px) * (cy - py) &&
            (ax - px) * (by - py) >= (bx - px) * (ay - py) &&
            (bx - px) * (cy - py) >= (cx - px) * (by - py);

        static bool IsValidDiagonal(Node a, Node b) =>
            a.Next.I != b.I && a.Prev.I != b.I && !IntersectsPolygon(a, b) &&
            ((LocallyInside(a, b) && LocallyInside(b, a) && MiddleInside(a, b) &&
              (Area(a.Prev, a, b.Prev) != 0 || Area(a, b.Prev, b) != 0)) ||
             (Equal(a, b) && Area(a.Prev, a, a.Next) > 0 && Area(b.Prev, b, b.Next) > 0));

        static double Area(Node p, Node q, Node r) => (q.Y - p.Y) * (r.X - q.X) - (q.X - p.X) * (r.Y - q.Y);

        static bool Equal(Node a, Node b) => a.X == b.X && a.Y == b.Y;

        static bool Intersects(Node p1, Node q1, Node p2, Node q2)
        {
            int o1 = Math.Sign(Area(p1, q1, p2)), o2 = Math.Sign(Area(p1, q1, q2));
            int o3 = Math.Sign(Area(p2, q2, p1)), o4 = Math.Sign(Area(p2, q2, q1));
            if (o1 != o2 && o3 != o4) return true;
            if (o1 == 0 && OnSegment(p1, p2, q1)) return true;
            if (o2 == 0 && OnSegment(p1, q2, q1)) return true;
            if (o3 == 0 && OnSegment(p2, p1, q2)) return true;
            if (o4 == 0 && OnSegment(p2, q1, q2)) return true;
            return false;
        }

        static bool OnSegment(Node p, Node q, Node r) =>
            q.X <= Math.Max(p.X, r.X) && q.X >= Math.Min(p.X, r.X) && q.Y <= Math.Max(p.Y, r.Y) && q.Y >= Math.Min(p.Y, r.Y);

        static bool IntersectsPolygon(Node a, Node b)
        {
            var p = a;
            do
            {
                if (p.I != a.I && p.Next.I != a.I && p.I != b.I && p.Next.I != b.I && Intersects(p, p.Next, a, b)) return true;
                p = p.Next;
            } while (p != a);
            return false;
        }

        static bool LocallyInside(Node a, Node b) =>
            Area(a.Prev, a, a.Next) < 0
                ? Area(a, b, a.Next) >= 0 && Area(a, a.Prev, b) >= 0
                : Area(a, b, a.Prev) < 0 || Area(a, a.Next, b) < 0;

        static bool MiddleInside(Node a, Node b)
        {
            var p = a;
            var inside = false;
            double px = (a.X + b.X) / 2, py = (a.Y + b.Y) / 2;
            do
            {
                if ((p.Y > py) != (p.Next.Y > py) && p.Next.Y != p.Y &&
                    px < (p.Next.X - p.X) * (py - p.Y) / (p.Next.Y - p.Y) + p.X) inside = !inside;
                p = p.Next;
            } while (p != a);
            return inside;
        }

        static Node Split(Node a, Node b)
        {
            Node a2 = new(a.I, a.X, a.Y), b2 = new(b.I, b.X, b.Y), an = a.Next, bp = b.Prev;
            a.Next = b; b.Prev = a;
            a2.Next = an; an.Prev = a2;
            b2.Next = a2; a2.Prev = b2;
            bp.Next = b2; b2.Prev = bp;
            return b2;
        }

        static Node Insert(int i, double x, double y, Node? last)
        {
            var p = new Node(i, x, y);
            if (last == null) { p.Prev = p; p.Next = p; }
            else { p.Next = last.Next; p.Prev = last; last.Next.Prev = p; last.Next = p; }
            return p;
        }

        static void Remove(Node p) { p.Next.Prev = p.Prev; p.Prev.Next = p.Next; }
    }
}
