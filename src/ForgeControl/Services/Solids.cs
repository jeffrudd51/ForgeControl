namespace ForgeControl.Services;

/// <summary>
/// Closed shapes the makers share: a skin through a chain of outlines, any flat shape (with holes) stood up, and a grid
/// of filled squares. Sizes in mm; outlines run counter-clockwise seen from above.
/// </summary>
public static class Solids
{
    /// <summary>A circle, for <see cref="Skin"/> and for holes.</summary>
    public static List<(double X, double Y)> Circle(double cx, double cy, double r, int segments = 48) =>
        Enumerable.Range(0, segments).Select(i => 2 * Math.PI * i / segments)
            .Select(a => (cx + r * Math.Cos(a), cy + r * Math.Sin(a))).ToList();

    /// <summary>
    /// One closed solid through a chain of outlines with the same number of points: a lid facing down on the first, a
    /// skin from each to the next, a lid facing up on the last. Up the outside and down the inside again makes a cup.
    /// The outlines are convex. <paramref name="holes"/> are cut <paramref name="depth"/> mm up into the first lid.
    /// </summary>
    public static Mesh Skin(this Mesh m, IReadOnlyList<(IReadOnlyList<(double X, double Y)> Loop, double Z)> rings,
                            IReadOnlyList<List<(double X, double Y)>>? holes = null, double depth = 0)
    {
        var (first, z0) = rings[0];
        var (last, z1) = rings[^1];
        if (holes is { Count: > 0 })
        {
            foreach (var (a, b, c) in Triangulate(first, holes)) m.Triangle((a.X, a.Y, z0), (c.X, c.Y, z0), (b.X, b.Y, z0));
            foreach (var hole in holes)
                for (var i = 0; i < hole.Count; i++)
                {
                    var (a, b) = (hole[i], hole[(i + 1) % hole.Count]);
                    m.Triangle((a.X, a.Y, z0), (b.X, b.Y, z0 + depth), (b.X, b.Y, z0)).Triangle((a.X, a.Y, z0), (a.X, a.Y, z0 + depth), (b.X, b.Y, z0 + depth));
                    if (i > 0 && i < hole.Count - 1)
                        m.Triangle((hole[0].X, hole[0].Y, z0 + depth), (b.X, b.Y, z0 + depth), (a.X, a.Y, z0 + depth));
                }
        }
        else
            for (var i = 1; i < first.Count - 1; i++)
                m.Triangle((first[0].X, first[0].Y, z0), (first[i + 1].X, first[i + 1].Y, z0), (first[i].X, first[i].Y, z0));
        for (var k = 0; k + 1 < rings.Count; k++) Band(m, rings[k], rings[k + 1]);
        for (var i = 1; i < last.Count - 1; i++)
            m.Triangle((last[0].X, last[0].Y, z1), (last[i].X, last[i].Y, z1), (last[i + 1].X, last[i + 1].Y, z1));
        return m;
    }

    /// <summary>A closed frame: the last outline joins the first again, so there is a hole right through.</summary>
    public static Mesh Frame(this Mesh m, IReadOnlyList<(IReadOnlyList<(double X, double Y)> Loop, double Z)> rings)
    {
        for (var k = 0; k < rings.Count; k++) Band(m, rings[k], rings[(k + 1) % rings.Count]);
        return m;
    }

    static void Band(Mesh m, (IReadOnlyList<(double X, double Y)> Loop, double Z) a, (IReadOnlyList<(double X, double Y)> Loop, double Z) b)
    {
        for (var i = 0; i < a.Loop.Count; i++)
        {
            var j = (i + 1) % a.Loop.Count;
            (double, double, double) ai = (a.Loop[i].X, a.Loop[i].Y, a.Z), aj = (a.Loop[j].X, a.Loop[j].Y, a.Z);
            (double, double, double) bi = (b.Loop[i].X, b.Loop[i].Y, b.Z), bj = (b.Loop[j].X, b.Loop[j].Y, b.Z);
            m.Triangle(ai, aj, bj).Triangle(ai, bj, bi);
        }
    }

    /// <summary>
    /// A profile in (Y, Z) drawn out along X. Every point of it can be seen from its first point; it runs
    /// counter-clockwise seen from the right (Y away from you, Z up).
    /// </summary>
    public static Mesh AlongX(this Mesh m, double x0, double x1, params (double Y, double Z)[] p)
    {
        for (var i = 1; i < p.Length - 1; i++)
        {
            m.Triangle((x1, p[0].Y, p[0].Z), (x1, p[i].Y, p[i].Z), (x1, p[i + 1].Y, p[i + 1].Z));
            m.Triangle((x0, p[0].Y, p[0].Z), (x0, p[i + 1].Y, p[i + 1].Z), (x0, p[i].Y, p[i].Z));
        }
        for (var i = 0; i < p.Length; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Length]);
            m.Triangle((x0, a.Y, a.Z), (x0, b.Y, b.Z), (x1, b.Y, b.Z)).Triangle((x0, a.Y, a.Z), (x1, b.Y, b.Z), (x1, a.Y, a.Z));
        }
        return m;
    }

    /// <summary>
    /// The filled squares of a grid as raised boxes; row 0 is the back row, (x, y) the front left corner. Squares in a
    /// line are one box, and lines that match the one before grow it, so a picture stays a small model.
    /// </summary>
    public static Mesh Grid(this Mesh m, bool[,] on, double cell, double x, double y, double z0, double z1)
    {
        const double hair = 0.005;   // neighbouring boxes overlap a hair, so the slicer joins them
        int rows = on.GetLength(0), cols = on.GetLength(1);
        var open = new Dictionary<(int S, int E), int>();
        for (var r = 0; r <= rows; r++)
        {
            var now = new HashSet<(int, int)>();
            if (r < rows)
                for (var c = 0; c < cols;)
                {
                    if (!on[r, c]) { c++; continue; }
                    var s = c;
                    while (c < cols && on[r, c]) c++;
                    now.Add((s, c));
                }
            foreach (var (run, from) in open.Where(o => !now.Contains(o.Key)).ToList())
            {
                m.Box(x + run.S * cell - hair, y + (rows - r) * cell - hair, z0, x + run.E * cell + hair, y + (rows - from) * cell + hair, z1);
                open.Remove(run);
            }
            foreach (var run in now) open.TryAdd(run, r);
        }
        return m;
    }

    /// <summary>The model as a mirror shows it, left and right changed over, between x = 0 and <paramref name="width"/>.</summary>
    public static Mesh Mirrored(this Mesh m, double width)
    {
        var r = new Mesh();
        foreach (var t in m.Faces)
            r.Triangle((width - t[0].X, t[0].Y, t[0].Z), (width - t[2].X, t[2].Y, t[2].Z), (width - t[1].X, t[1].Y, t[1].Z));
        return r;
    }

    /// <summary>Any flat shape, holes and all, stood up from z0 to z1. Either way round is fine.</summary>
    public static Mesh Upright(this Mesh m, IReadOnlyList<(double X, double Y)> outline, IReadOnlyList<List<(double X, double Y)>> holes, double z0, double z1)
    {
        var outer = Area(outline) < 0 ? outline.Reverse().ToList() : outline;
        var inner = holes.Select(h => Area(h) < 0 ? h.AsEnumerable().Reverse().ToList() : h).ToList();
        foreach (var (a, b, c) in Triangulate(outer, inner))
            m.Triangle((a.X, a.Y, z1), (b.X, b.Y, z1), (c.X, c.Y, z1)).Triangle((a.X, a.Y, z0), (c.X, c.Y, z0), (b.X, b.Y, z0));
        Side(outer, false);
        foreach (var h in inner) Side(h, true);
        return m;

        void Side(IReadOnlyList<(double X, double Y)> loop, bool hole)
        {
            for (var i = 0; i < loop.Count; i++)
            {
                var (a, b) = (loop[i], loop[(i + 1) % loop.Count]);
                if (hole) (a, b) = (b, a);
                m.Triangle((a.X, a.Y, z0), (b.X, b.Y, z0), (b.X, b.Y, z1)).Triangle((a.X, a.Y, z0), (b.X, b.Y, z1), (a.X, a.Y, z1));
            }
        }
    }

    /// <summary>The area, positive when the outline runs counter-clockwise.</summary>
    public static double Area(IReadOnlyList<(double X, double Y)> p)
    {
        double sum = 0;
        for (var i = 0; i < p.Count; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Count]);
            sum += a.X * b.Y - b.X * a.Y;
        }
        return sum / 2;
    }

    // ---- triangles for any flat shape ---------------------------------------------------------------

    sealed class Node(double x, double y)
    {
        public readonly double X = x, Y = y;
        public Node Prev = null!, Next = null!;
    }

    /// <summary>
    /// The shape as counter-clockwise triangles, by cutting off ears: a corner with nothing else inside it goes, until
    /// three points are left. Each hole is first joined to the outside by a slit. The outline and the holes run
    /// counter-clockwise.
    /// </summary>
    public static List<((double X, double Y) A, (double X, double Y) B, (double X, double Y) C)> Triangulate(
        IReadOnlyList<(double X, double Y)> outline, IReadOnlyList<List<(double X, double Y)>> holes)
    {
        var result = new List<((double, double), (double, double), (double, double))>();
        var outer = Ring(outline);
        if (outer == null) return result;
        foreach (var hole in holes.Select(h => Ring(h.AsEnumerable().Reverse().ToList())).Where(h => h != null)
                     .Select(h => Leftmost(h!)).OrderBy(h => h.X).ThenBy(h => h.Y))
            outer = Join(outer, hole);

        var p = outer;
        var left = Count(p);
        var stuck = 0;
        var loose = false;
        while (left > 2)
        {
            var area = Cross(p.Prev, p, p.Next);
            if (Math.Abs(area) < 1e-12 && (loose || (p.Next.X - p.X) * (p.X - p.Prev.X) + (p.Next.Y - p.Y) * (p.Y - p.Prev.Y) <= 0))
            {
                // A spike, or the same point twice: nothing to fill. (A point on a straight side stays for a triangle
                // of its own, or the wall under it would meet no edge.)
                p = Drop(p);
                left--;
                stuck = 0;
                continue;
            }
            if (area >= 1e-12 && (loose || IsEar(p)))
            {
                result.Add(((p.Prev.X, p.Prev.Y), (p.X, p.Y), (p.Next.X, p.Next.Y)));
                p = Drop(p).Next;
                left--;
                stuck = 0;
                loose = false;
                continue;
            }
            p = p.Next;
            // Lines that cross a hair (a map has them) can leave no clean ear: take the next corner that turns the right way.
            if (++stuck > left) { if (loose) break; loose = true; stuck = 0; }
        }
        return result;
    }

    static Node? Ring(IReadOnlyList<(double X, double Y)> pts)
    {
        Node? last = null;
        foreach (var (x, y) in pts)
        {
            if (last != null && last.X == x && last.Y == y) continue;
            var n = new Node(x, y);
            if (last == null) n.Prev = n.Next = n;
            else Insert(n, last);
            last = n;
        }
        if (last != null && last.Next != last && last.X == last.Next.X && last.Y == last.Next.Y) last = Drop(last);
        return last == null || last.Next == last || last.Next.Next == last ? null : last.Next;
    }

    static void Insert(Node n, Node after)
    {
        n.Next = after.Next;
        n.Prev = after;
        after.Next.Prev = n;
        after.Next = n;
    }

    static Node Drop(Node p)
    {
        p.Prev.Next = p.Next;
        p.Next.Prev = p.Prev;
        return p.Prev;
    }

    static int Count(Node p)
    {
        var n = 1;
        for (var q = p.Next; q != p; q = q.Next) n++;
        return n;
    }

    static Node Leftmost(Node p)
    {
        var best = p;
        for (var q = p.Next; q != p; q = q.Next)
            if (q.X < best.X || q.X == best.X && q.Y < best.Y) best = q;
        return best;
    }

    static double Cross(Node a, Node b, Node c) => (b.X - a.X) * (c.Y - b.Y) - (b.Y - a.Y) * (c.X - b.X);

    static bool Inside(double ax, double ay, double bx, double by, double cx, double cy, double x, double y) =>
        (bx - ax) * (y - ay) - (by - ay) * (x - ax) >= 0 && (cx - bx) * (y - by) - (cy - by) * (x - bx) >= 0 && (ax - cx) * (y - cy) - (ay - cy) * (x - cx) >= 0;

    static bool IsEar(Node p)
    {
        Node a = p.Prev, c = p.Next;
        double x0 = Math.Min(a.X, Math.Min(p.X, c.X)), x1 = Math.Max(a.X, Math.Max(p.X, c.X));
        double y0 = Math.Min(a.Y, Math.Min(p.Y, c.Y)), y1 = Math.Max(a.Y, Math.Max(p.Y, c.Y));
        for (var q = c.Next; q != a; q = q.Next)
        {
            if (q.X < x0 || q.X > x1 || q.Y < y0 || q.Y > y1) continue;
            if (q.X == a.X && q.Y == a.Y || q.X == c.X && q.Y == c.Y || q.X == p.X && q.Y == p.Y) continue;
            // Only a corner that turns inward can reach into the ear.
            if (Cross(q.Prev, q, q.Next) <= 0 && Inside(a.X, a.Y, p.X, p.Y, c.X, c.Y, q.X, q.Y)) return false;
        }
        return true;
    }

    /// <summary>Joins a hole to the outline by a slit from the hole's leftmost point to a point that can see it.</summary>
    static Node Join(Node outer, Node hole)
    {
        // Straight left from the hole: the nearest edge it meets, and that edge's left-hand end.
        double best = double.NegativeInfinity;
        Node? at = null;
        var p = outer;
        do
        {
            // Counter-clockwise outline: an edge with the inside on its right-hand side as seen from here runs downward.
            if (hole.Y <= p.Y && hole.Y >= p.Next.Y && p.Next.Y != p.Y)
            {
                var x = p.X + (hole.Y - p.Y) * (p.Next.X - p.X) / (p.Next.Y - p.Y);
                if (x <= hole.X && x > best) { best = x; at = p.X < p.Next.X ? p : p.Next; }
            }
            p = p.Next;
        } while (p != outer);
        if (at == null) return outer;   // not inside: leave the hole out

        // Any inward corner in the triangle between the hole, the edge and its end would be in the way: of those, the one
        // at the flattest angle is seen first.
        double mx = at.X, my = at.Y, flat = double.PositiveInfinity;
        var bridge = at;
        p = at;
        do
        {
            if (hole.X >= p.X && p.X >= mx && hole.X != p.X &&
                (hole.Y < my ? Inside(hole.X, hole.Y, mx, my, best, hole.Y, p.X, p.Y) || Inside(best, hole.Y, mx, my, hole.X, hole.Y, p.X, p.Y)
                             : Inside(best, hole.Y, hole.X, hole.Y, mx, my, p.X, p.Y) || Inside(hole.X, hole.Y, best, hole.Y, mx, my, p.X, p.Y)))
            {
                var tan = Math.Abs(hole.Y - p.Y) / (hole.X - p.X);
                if (Sees(p, hole) && (tan < flat || tan == flat && p.X > bridge.X)) { bridge = p; flat = tan; }
            }
            p = p.Next;
        } while (p != at);

        // Cut the slit: outline → hole → round the hole → back along the slit.
        var a2 = new Node(bridge.X, bridge.Y);
        var h2 = new Node(hole.X, hole.Y);
        Node an = bridge.Next, hp = hole.Prev;
        bridge.Next = hole; hole.Prev = bridge;
        hp.Next = h2; h2.Prev = hp;
        h2.Next = a2; a2.Prev = h2;
        a2.Next = an; an.Prev = a2;
        return bridge;
    }

    /// <summary>Does the line from corner a to b start out inside the shape?</summary>
    static bool Sees(Node a, Node b)
    {
        double Turn(Node p, Node q, Node r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        var left = Turn(a, a.Next, b) >= 0;
        var right = Turn(a, b, a.Prev) >= 0;
        return Turn(a.Prev, a, a.Next) > 0 ? left && right : left || right;
    }
}
