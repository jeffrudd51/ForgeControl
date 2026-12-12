using System.Diagnostics;
using System.Globalization;
using System.IO;
using static ForgeControl.Services.Sculpt;
using SMesh = ForgeControl.Services.Sculpt.Mesh;
using Rgb = ForgeControl.Services.PictureColors.Rgb;

namespace ForgeControl.Services;

/// <summary>
/// Cuts a model made from a picture into parts that each print in one filament, the way the big kits are made: the
/// picture's colours are found on the surface, the solid is divided by the colour nearest to each point, small colours
/// become inserts in a pocket, a 0.15 mm gap lets every part fit, and a keyed peg under each shared face holds the
/// parts together. Each part lies flat and is grouped onto a plate of its own colour, so nothing is hand painted.
/// </summary>
public static class ColourSplit
{
    public const int MostParts = 12;
    public const double PegSize = 3.0;
    /// <summary>Below 100 mm tall a figure gets the smaller peg, where a 4 mm circle is enough.</summary>
    public const double SmallPegSize = 2.0;
    public const double PegHeight = 100;

    /// <summary>Colours: how many the picture may use. Smallest: a part thinner than this merges into its neighbour.</summary>
    public sealed record Settings(int Colors = 4, double Smallest = 4, double Step = 0, int MaxParts = MostParts);

    /// <summary>One part to print: its own colour, its regions of the surface, and how it joins the others.</summary>
    public sealed class Part
    {
        public string Name = "";
        public int Colour = 1;
        public bool Insert;
        public int Parent = -1;
        public List<int> Regions = [];
        public string? PegFor, SocketFor, GlueWith;
        public double Volume;
        public V Size;
        public V Centre;
        public bool Alive = true;
    }

    /// <summary>Where two parts meet: a peg on B (the bigger part) and a socket in A (the smaller).</summary>
    public sealed record JointInfo(int A, int B, Join Join);

    sealed class Region(int id, int slot, int[] triangles, double area, double perimeter, V centre, V normal)
    {
        public int Id { get; } = id;
        public int Slot { get; } = slot;
        public int[] Triangles { get; } = triangles;
        public double Area { get; } = area;
        public double Perimeter { get; } = perimeter;
        public V Centre { get; } = centre;
        public V Normal { get; } = normal;
        /// <summary>About how wide it is: a disc's radius, a stripe's width.</summary>
        public double Width => Perimeter > 1e-9 ? 2 * Area / Perimeter : 0;
    }

    // ---- the plan ----------------------------------------------------------------------------------------------------

    public sealed class Plan
    {
        public SMesh Mesh = null!;
        public List<Part> Parts = [];
        public List<JointInfo> Joints = [];
        public List<string> Warnings = [];
        public int Colours;
        public double Step;
        /// <summary>The model's height, its peg size and wall, and the height at which every join would get a peg.</summary>
        public double Height;
        public double PegSizeMm = PegSize;
        public double PegWall = 1.4;
        public double? PegHeightMm;
        public double TotalVolume;
        internal MeshShape Shape = null!;
        internal V Lo;
        internal int Nx, Ny, Nz;
        internal float[] Solid = [];
        internal int[] Label = [];
        internal int[] NodePart = [];
        internal int[] InsertRegion = [];
        /// <summary>The filament slot and the insert plane of each surface region.</summary>
        public int[] RegionSlot = [];
        public int[] RegionPlane = [];
        internal List<V> PlaneAt = [];
        internal List<V> PlaneNormal = [];
        internal List<double> PlaneDepth = [];
        readonly Dictionary<int, float[]> _boundaries = [];

        internal long Index(int i, int j, int k) => ((long)k * Ny + j) * Nx + i;

        /// <summary>The model's own distance: negative inside it.</summary>
        public double Distance(V p) => Shape.Distance(p);

        /// <summary>The colour region of the nearest grid node, for checking a plan.</summary>
        public int LabelAt(V p)
        {
            var i = Math.Clamp((int)Math.Round((p.X - Lo.X) / Step), 0, Nx - 1);
            var j = Math.Clamp((int)Math.Round((p.Y - Lo.Y) / Step), 0, Ny - 1);
            var k = Math.Clamp((int)Math.Round((p.Z - Lo.Z) / Step), 0, Nz - 1);
            return Label[Index(i, j, k)];
        }

        /// <summary>The part of the nearest grid node, -1 outside the model.</summary>
        public int PartAt(V p)
        {
            var i = Math.Clamp((int)Math.Round((p.X - Lo.X) / Step), 0, Nx - 1);
            var j = Math.Clamp((int)Math.Round((p.Y - Lo.Y) / Step), 0, Ny - 1);
            var k = Math.Clamp((int)Math.Round((p.Z - Lo.Z) / Step), 0, Nz - 1);
            return NodePart[Index(i, j, k)];
        }

        /// <summary>A part's field, negative inside it: the solid, cut back 0.15 mm at every shared face, with its
        /// insets, pockets, pegs and sockets.</summary>
        public double PartField(int part, V p)
        {
            // One part is the whole model: nothing is cut, so nothing shrinks.
            if (Parts.Count == 1) return SolidAt(p);
            var f = Math.Max(SolidAt(p), Boundary(part, p) + Join.Gap);
            var insert = InsertRegion[part];
            if (insert >= 0)
            {
                // The insert's flat back, 0.15 mm short of the pocket's floor, so it seats without bottoming out.
                var h = (p - PlaneAt[insert]).Dot(PlaneNormal[insert]);
                f = Math.Max(f, -(h + PlaneDepth[insert] - Join.Gap));
            }
            // The part an insert sits in gets a pocket for it: the insert's place, 0.15 mm bigger, with a flat floor.
            for (var other = 0; other < Parts.Count; other++)
            {
                var r = InsertRegion[other];
                if (r < 0 || Parts[other].Parent != part) continue;
                var h = (p - PlaneAt[r]).Dot(PlaneNormal[r]);
                var pocket = Math.Max(Math.Max(SolidAt(p) - Join.Gap, Boundary(other, p) - Join.Gap), -(h + PlaneDepth[r]));
                f = Math.Max(f, -pocket);
            }
            foreach (var j in Joints)
            {
                if (j.A == part) f = Math.Max(f, -j.Join.Socket(p));
                if (j.B == part) f = Math.Min(f, j.Join.Peg(p));
            }
            return f;
        }

        /// <summary>A part with nothing added or cut away, for checking that a peg has a wall round it.</summary>
        internal double Raw(int part, V p) =>
            Parts.Count == 1 ? SolidAt(p) : Math.Max(SolidAt(p), Boundary(part, p) + Join.Gap);

        /// <summary>The model's own distance, read from the grid it was measured on: the part meshes sit on the same
        /// grid, so this is as exact as they are, and far quicker than asking the triangles again for every node.</summary>
        public double SolidAt(V p) => Sample(Solid, p);

        /// <summary>The way out of a part at each of its seams, for laying it flat.</summary>
        public List<V> Seams(int part) =>
            Joints.Where(j => j.A == part || j.B == part)
                  .Select(j => j.A == part ? j.Join.Axis * -1 : j.Join.Axis).ToList();

        /// <summary>Where a part can be, with room for its peg or socket.</summary>
        public (V Lo, V Hi) Bounds(int part)
        {
            var p = Parts[part];
            var grow = Joints.Any(j => j.A == part || j.B == part) ? PegSizeMm + 1 : 0;
            var pad = 2 * Step + grow;
            var lo = p.Centre - p.Size * 0.5;
            var hi = p.Centre + p.Size * 0.5;
            return (lo - new V(pad, pad, pad), hi + new V(pad, pad, pad));
        }

        /// <summary>The distance from a point to the nearest point of another part, negative inside this one.</summary>
        internal float Boundary(int part, V p) => Sample(BoundaryField(part), p);

        internal float[] BoundaryField(int part)
        {
            // The mesher samples a part's field on many threads, and a part's field needs the boundary of the part
            // and of every insert in it: build each one once, under a lock, and keep them all.
            lock (_boundaries)
            {
            if (_boundaries.TryGetValue(part, out var found)) return found;
            var n = NodePart.Length;
            var cap = (float)(Step * 12);
            var values = new float[n];
            Array.Fill(values, cap);
            // The part's own box, a little wider: outside it the sign alone is enough.
            double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9;
            for (var k = 0; k < Nz; k++)
            for (var j = 0; j < Ny; j++)
            for (var i = 0; i < Nx; i++)
            {
                if (NodePart[Index(i, j, k)] != part) continue;
                x0 = Math.Min(x0, i); x1 = Math.Max(x1, i);
                y0 = Math.Min(y0, j); y1 = Math.Max(y1, j);
                z0 = Math.Min(z0, k); z1 = Math.Max(z1, k);
            }
            if (x1 < x0) return _boundaries[part] = values;
            int i0 = Math.Max(1, (int)x0 - 10), i1 = Math.Min(Nx - 2, (int)x1 + 10);
            int j0 = Math.Max(1, (int)y0 - 10), j1 = Math.Min(Ny - 2, (int)y1 + 10);
            int k0 = Math.Max(1, (int)z0 - 10), k1 = Math.Min(Nz - 2, (int)z1 + 10);
            var queue = new PriorityQueue<long, float>();
            for (var k = k0; k <= k1; k++)
            for (var j = j0; j <= j1; j++)
            for (var i = i0; i <= i1; i++)
            {
                var at = Index(i, j, k);
                var mine = NodePart[at] == part;
                // Deep inside the part (further than the wave reaches) is inside it; outside stays outside.
                values[at] = mine ? -cap : cap;
                if (!NextTo(i, j, k, part)) continue;
                // The boundary runs between two nodes, so each of them is half a step from it.
                var v = (float)(Step * 0.5);
                values[at] = mine ? -v : v;
                queue.Enqueue(at, v);
            }
            var reach = Step * 9;
            while (queue.TryDequeue(out var from, out var dist))
            {
                var i = (int)(from % Nx);
                var j = (int)(from / Nx % Ny);
                var kk = (int)(from / ((long)Nx * Ny));
                var mine = values[from] < 0;
                for (var dz = -1; dz <= 1; dz++)
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    if (dx == 0 && dy == 0 && dz == 0) continue;
                    int x = i + dx, y = j + dy, z = kk + dz;
                    if (x < 1 || y < 1 || z < 1 || x >= Nx - 1 || y >= Ny - 1 || z >= Nz - 1) continue;
                    var to = Index(x, y, z);
                    if ((NodePart[to] == part) != mine) continue;
                    var step = (float)(Step * Math.Sqrt(dx * dx + dy * dy + dz * dz));
                    var next = (float)(Math.Abs(dist) + step);
                    if (next > reach) continue;
                    var v = mine ? -next : next;
                    if (Math.Abs(values[to]) <= next) continue;
                    values[to] = v;
                    queue.Enqueue(to, next);
                }
            }
            // A gentler cut face: the grid puts a staircase in the seam, and averaging the distance over the band
            // round it softens that without moving the seam itself.
            var band = Step * 3;
            var smooth = new float[n];
            Array.Copy(values, smooth, n);
            for (var k = Math.Max(1, k0); k <= Math.Min(Nz - 2, k1); k++)
            for (var j = Math.Max(1, j0); j <= Math.Min(Ny - 2, j1); j++)
            for (var i = Math.Max(1, i0); i <= Math.Min(Nx - 2, i1); i++)
            {
                var at = Index(i, j, k);
                if (Math.Abs(smooth[at]) > band) continue;
                double sum = 0;
                var count = 0;
                for (var dz = -1; dz <= 1; dz++)
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    int x = i + dx, y = j + dy, z = k + dz;
                    if (x < 1 || y < 1 || z < 1 || x >= Nx - 1 || y >= Ny - 1 || z >= Nz - 1) continue;
                    sum += smooth[Index(x, y, z)];
                    count++;
                }
                if (count > 0) values[at] = (float)(sum / count);
            }
            if (_boundaries.Count >= Math.Max(4, Parts.Count + 1)) _boundaries.Clear();
            return _boundaries[part] = values;
            }
        }

        /// <summary>Whether this node touches a node of another part: only a shared face between parts counts, not
        /// the model's own outer skin (that stays exact, so a part does not shrink all over).</summary>
        bool NextTo(int i, int j, int k, int part)
        {
            ReadOnlySpan<(int, int, int)> off = [(1, 0, 0), (-1, 0, 0), (0, 1, 0), (0, -1, 0), (0, 0, 1), (0, 0, -1)];
            var mine = NodePart[Index(i, j, k)] == part;
            foreach (var (dx, dy, dz) in off)
            {
                int x = i + dx, y = j + dy, z = k + dz;
                if (x < 0 || y < 0 || z < 0 || x >= Nx || y >= Ny || z >= Nz) continue;
                var other = NodePart[Index(x, y, z)];
                if (other < 0) continue;                      // outside the model
                if ((other == part) != mine) return true;
            }
            return false;
        }

        internal float Sample(float[] field, V p)
        {
            var fx = (p.X - Lo.X) / Step;
            var fy = (p.Y - Lo.Y) / Step;
            var fz = (p.Z - Lo.Z) / Step;
            var i = Math.Clamp((int)Math.Floor(fx), 0, Nx - 2);
            var j = Math.Clamp((int)Math.Floor(fy), 0, Ny - 2);
            var k = Math.Clamp((int)Math.Floor(fz), 0, Nz - 2);
            var tx = (float)Math.Clamp(fx - i, 0, 1);
            var ty = (float)Math.Clamp(fy - j, 0, 1);
            var tz = (float)Math.Clamp(fz - k, 0, 1);
            float At(int ii, int jj, int kk) => field[Index(ii, jj, kk)];
            var c00 = At(i, j, k) + (At(i + 1, j, k) - At(i, j, k)) * tx;
            var c10 = At(i, j + 1, k) + (At(i + 1, j + 1, k) - At(i, j + 1, k)) * tx;
            var c01 = At(i, j, k + 1) + (At(i + 1, j, k + 1) - At(i, j, k + 1)) * tx;
            var c11 = At(i, j + 1, k + 1) + (At(i + 1, j + 1, k + 1) - At(i, j + 1, k + 1)) * tx;
            var c0 = c00 + (c10 - c00) * ty;
            var c1 = c01 + (c11 - c01) * ty;
            return c0 + (c1 - c0) * tz;
        }
    }

    // ---- making the plan ---------------------------------------------------------------------------------------------

    public static Plan Create(SMesh mesh, int[] slot, int colours, Settings settings, CancellationToken ct = default)
    {
        if (mesh.Triangles.Count == 0) throw new InvalidOperationException("The model has no triangles.");
        if (slot.Length != mesh.Triangles.Count) throw new ArgumentException("One colour per triangle.");
        if (colours < 2) throw new InvalidOperationException("A split needs at least 2 colours.");
        var clock = Stopwatch.StartNew();
        var smooth = DropStrays(mesh, SmoothSlots(mesh, slot, 2));
        var (triRegion, regions) = Surface(mesh, smooth);
        if (regions.Count > 600) throw new InvalidOperationException($"The painting has {regions.Count} separate colour patches: too many to cut into parts. Paint it more simply first.");

        var plan = new Plan { Mesh = mesh, Colours = colours, Warnings = [] };
        // A small figure gets a smaller peg: 3 mm with a 1.4 mm wall from 100 mm tall, 2 mm with a 1.0 mm wall below.
        plan.Height = mesh.Max.Z - mesh.Min.Z;
        var tall = plan.Height >= PegHeight;
        plan.PegSizeMm = tall ? PegSize : SmallPegSize;
        plan.PegWall = tall ? 1.4 : 1.0;
        // The model's own frame: its bottom centre is where the field was built.
        // At the mesh's own bottom centre, so the field is asked in the model's own coordinates.
        var min = mesh.Min;
        var max = mesh.Max;
        var shape = new MeshShape(mesh, "model", new V((min.X + max.X) / 2, (min.Y + max.Y) / 2, min.Z), 0, 1, null);
        plan.Shape = shape;

        // The grid: fine enough for a 0.15 mm gap and a 3 mm peg, quick enough for a big model.
        var size = max - min;
        var h = settings.Step > 0 ? settings.Step : Math.Clamp(size.Max / 140, 0.4, 1.0);
        while ((size.X / h + 6) * (size.Y / h + 6) * (size.Z / h + 6) > 14_000_000) h *= 1.15;
        plan.Step = h;
        plan.Lo = mesh.Min - new V(2 * h, 2 * h, 2 * h);
        var hi = mesh.Max + new V(2 * h, 2 * h, 2 * h);
        plan.Nx = (int)Math.Ceiling((hi.X - plan.Lo.X) / h) + 1;
        plan.Ny = (int)Math.Ceiling((hi.Y - plan.Lo.Y) / h) + 1;
        plan.Nz = (int)Math.Ceiling((hi.Z - plan.Lo.Z) / h) + 1;
        var n = (long)plan.Nx * plan.Ny * plan.Nz;
        if (n > int.MaxValue) throw new InvalidOperationException("The model is too big to cut into parts.");
        var count = (int)n;
        plan.Solid = new float[count];
        plan.Label = new int[count];
        plan.NodePart = new int[count];
        var (nx, ny, nz, lo, step) = (plan.Nx, plan.Ny, plan.Nz, plan.Lo, h);
        var label = plan.Label;
        var solid = plan.Solid;
        Parallel.For(0, nz, new ParallelOptions { CancellationToken = ct }, k =>
        {
            for (var j = 0; j < ny; j++)
            for (var i = 0; i < nx; i++)
            {
                var p = lo + new V(i * step, j * step, k * step);
                var d = shape.Signed(p, out var tri);
                var at = ((long)k * ny + j) * nx + i;
                solid[at] = (float)d;
                label[at] = tri >= 0 ? triRegion[tri] : 0;
            }
        });
        ct.ThrowIfCancellationRequested();
        SmoothLabels(plan, 2);

        var volume = new double[regions.Count];
        var cell = h * h * h;
        for (var at = 0; at < count; at++)
            if (solid[at] < 0 && label[at] >= 0 && label[at] < volume.Length) volume[label[at]] += cell;
        plan.TotalVolume = volume.Sum();

        // Surface borders: how much of each region touches each other region.
        var border = new Dictionary<(int, int), double>();
        foreach (var (a, b, length) in SurfaceBorders(mesh, triRegion)) border[Key(a, b)] = border.GetValueOrDefault(Key(a, b)) + length;
        double Border(int a, int b) => border.GetValueOrDefault(Key(a, b));

        // A thin region is too narrow to be even an insert: it takes the colour it touches most.
        var thinInto = Enumerable.Repeat(-1, regions.Count).ToArray();
        var surfaceArea = regions.Sum(r => r.Area);
        for (var r = 0; r < regions.Count; r++)
        {
            if (regions[r].Width >= 1.2) continue;
            var best = -1;
            var most = 0.0;
            for (var o = 0; o < regions.Count; o++)
            {
                if (o == r) continue;
                var len = Border(r, o);
                if (len > most) { most = len; best = o; }
            }
            thinInto[r] = best;
        }
        // Small colours become inserts (eyes, a nose, a stripe), inside the part they sit in.
        var insertParent = Enumerable.Repeat(-1, regions.Count).ToArray();
        for (var r = 0; r < regions.Count; r++)
        {
            if (regions.Count == 1 || thinInto[r] >= 0) continue;
            if (!(regions[r].Width < 3 || regions[r].Area < surfaceArea * 0.01)) continue;
            var best = -1;
            var most = 0.0;
            for (var o = 0; o < regions.Count; o++)
            {
                if (o == r) continue;
                var len = Border(r, o);
                if (len > most) { most = len; best = o; }
            }
            insertParent[r] = best;
        }
        var regionPlane = Enumerable.Repeat(-1, regions.Count).ToArray();
        for (var r = 0; r < regions.Count; r++)
        {
            if (insertParent[r] < 0) continue;
            regionPlane[r] = plan.PlaneAt.Count;
            plan.RegionPlane = regionPlane;
            plan.PlaneAt.Add(regions[r].Centre);
            plan.PlaneNormal.Add(regions[r].Normal);
            plan.PlaneDepth.Add(Math.Clamp(regions[r].Width, 0.8, 2.0));
        }
        // An insert keeps only the layer in front of its flat back: below it the parent has the pocket's floor.
        for (var at = 0; at < count; at++)
        {
            var r = label[at];
            if (r < 0 || r >= regions.Count || regionPlane[r] < 0) continue;
            var p = lo + new V((at % nx) * step, (at / nx % ny) * step, (at / ((long)nx * ny)) * step);
            if ((p - plan.PlaneAt[regionPlane[r]]).Dot(plan.PlaneNormal[regionPlane[r]]) < -plan.PlaneDepth[regionPlane[r]])
                label[at] = insertParent[r] >= 0 ? insertParent[r] : r;
        }

        // One part per region (a thin region joins its neighbour); a region's part is its neighbour's, all the way.
        var regionPart = Enumerable.Repeat(-1, regions.Count).ToArray();
        int Part(int r)
        {
            if (regionPart[r] >= 0) return regionPart[r];
            var seen = new List<int>();
            var at = r;
            while (thinInto[at] >= 0 && !seen.Contains(at)) { seen.Add(at); at = thinInto[at]; }
            var root = regionPart[at] >= 0 ? regionPart[at] : at;
            foreach (var s in seen) regionPart[s] = root;
            return regionPart[r] = root;
        }
        var parts = new List<Part>();
        var byRegion = new Dictionary<int, Part>();
        for (var r = 0; r < regions.Count; r++)
        {
            var root = Part(r);
            if (!byRegion.TryGetValue(root, out var part))
            {
                part = new Part { Colour = regions[root].Slot };
                byRegion[root] = part;
                parts.Add(part);
            }
            part.Regions.Add(r);
        }
        plan.Parts = parts;
        plan.RegionSlot = regions.Select(r => r.Slot).ToArray();
        for (var r = 0; r < regions.Count; r++) regionPart[r] = parts.IndexOf(byRegion[Part(r)]);
        Apply(plan, regionPart, regions, regionPlane, insertParent);

        Merge(plan, settings);
        Compact(plan);
        Name(plan);
        BuildJoins(plan, triRegion);
        Log.Info($"Colour split: {plan.Parts.Count(p => p.Alive)} parts in {clock.Elapsed.TotalSeconds:0.0} s, {regions.Count} colour regions, {plan.Step:0.00} mm grid");
        return plan;
    }

    static (int, int) Key(int a, int b) => a < b ? (a, b) : (b, a);

    /// <summary>The colours of the surface smoothed between neighbours, so a region isn't ragged (2–3 passes).</summary>
    public static int[] SmoothSlots(SMesh mesh, int[] slot, int passes = 2)
    {
        var next = Neighbours(mesh);
        var result = (int[])slot.Clone();
        var colours = slot.Max() + 1;
        for (var pass = 0; pass < passes; pass++)
        {
            var before = (int[])result.Clone();
            Parallel.For(0, mesh.Triangles.Count, t =>
            {
                Span<int> many = stackalloc int[colours];
                many[before[t]]++;
                for (var i = 0; i < 3; i++)
                {
                    var o = next[t * 3 + i];
                    if (o >= 0) many[before[o]]++;
                }
                var best = before[t];
                for (var s = 0; s < colours; s++) if (many[s] > many[best]) best = s;
                if (best != before[t] && many[best] >= 3) result[t] = best;
            });
        }
        return result;
    }

    /// <summary>next[t*3+i]: the triangle across edge i of triangle t, -1 if none.</summary>
    static int[] Neighbours(SMesh mesh)
    {
        var n = mesh.Triangles.Count;
        var edges = new Dictionary<(int, int), int>(n * 3 / 2);
        var next = new int[n * 3];
        Array.Fill(next, -1);
        for (var t = 0; t < n; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            ReadOnlySpan<(int, int)> e = [(a, b), (b, c), (c, a)];
            for (var i = 0; i < 3; i++)
            {
                var key = e[i].Item1 < e[i].Item2 ? e[i] : (e[i].Item2, e[i].Item1);
                if (edges.Remove(key, out var other)) { next[t * 3 + i] = other / 3; next[other] = t; }
                else edges[key] = t * 3 + i;
            }
        }
        return next;
    }

    /// <summary>
    /// A small colour patch the picture never saw (a white blot on a dark haunch, a dark spot on a cheek) is not a real
    /// part: a patch under 3% of the surface that faces away from the picture takes its neighbour's colour before the
    /// cut, so it doesn't become an insert or a ragged part.
    /// </summary>
    static int[] DropStrays(SMesh mesh, int[] slot)
    {
        var (tri, regions) = Surface(mesh, slot);
        var total = regions.Sum(r => r.Area);
        if (regions.Count < 2 || total <= 0) return slot;
        var next = Neighbours(mesh);
        var into = Enumerable.Repeat(-1, regions.Count).ToArray();
        var any = false;
        foreach (var r in regions)
        {
            if (r.Area >= total * 0.03) continue;
            if (r.Normal.Y <= -0.35) continue;          // it looks towards the picture: a real colour
            var border = new Dictionary<int, double>();
            foreach (var t in r.Triangles)
            for (var i = 0; i < 3; i++)
            {
                var o = next[t * 3 + i];
                if (o < 0 || tri[o] == r.Id) continue;
                border[tri[o]] = border.GetValueOrDefault(tri[o]) + 1;
            }
            if (border.Count == 0) continue;
            var near = border.OrderByDescending(x => x.Value).First().Key;
            into[r.Id] = regions[near].Slot;
            any = true;
        }
        if (!any) return slot;
        var result = (int[])slot.Clone();
        foreach (var r in regions)
            if (into[r.Id] >= 0)
                foreach (var t in r.Triangles) result[t] = into[r.Id];
        return result;
    }

    /// <summary>The joined triangles of one colour: each is a region.</summary>
    static (int[] TriRegion, List<Region> Regions) Surface(SMesh mesh, int[] slot)
    {
        var n = mesh.Triangles.Count;
        var next = Neighbours(mesh);
        var root = Enumerable.Range(0, n).ToArray();
        int Find(int x) { while (root[x] != x) x = root[x] = root[root[x]]; return x; }
        for (var t = 0; t < n; t++)
        for (var i = 0; i < 3; i++)
        {
            var o = next[t * 3 + i];
            if (o < 0 || slot[o] != slot[t]) continue;
            root[Find(o)] = Find(t);
        }
        var ids = new Dictionary<int, int>();
        var tri = new int[n];
        var members = new List<int>[Math.Max(1, n)];
        var count = 0;
        for (var t = 0; t < n; t++)
        {
            var r = Find(t);
            if (!ids.TryGetValue(r, out var id))
            {
                ids[r] = id = count++;
                members[id] = [];
            }
            tri[t] = id;
            members[id].Add(t);
        }
        var list = new List<Region>(count);
        for (var id = 0; id < count; id++)
        {
            double area = 0, perimeter = 0;
            var centre = default(V);
            var normal = default(V);
            foreach (var t in members[id])
            {
                var (a, b, c) = mesh.Triangles[t];
                V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
                var cross = (pb - pa).Cross(pc - pa);
                var twice = cross.Length;
                area += twice / 2;
                centre += (pa + pb + pc) * (twice / 6);
                normal += cross;
                for (var i = 0; i < 3; i++)
                {
                    var o = next[t * 3 + i];
                    if (o >= 0 && tri[o] == id) continue;
                    var (vi, vj) = (i == 0 ? a : i == 1 ? b : c, i == 0 ? b : i == 1 ? c : a);
                    perimeter += (mesh.Vertices[vj] - mesh.Vertices[vi]).Length;
                }
            }
            list.Add(new Region(id, slot[members[id][0]], [.. members[id]], area, perimeter,
                area > 1e-9 ? centre * (1 / area) : mesh.Min,
                normal.Length > 1e-12 ? normal.Normal : new V(0, 0, 1)));
        }
        return (tri, list);
    }

    /// <summary>The length of the surface border between each two regions.</summary>
    static IEnumerable<(int A, int B, double Length)> SurfaceBorders(SMesh mesh, int[] triRegion)
    {
        var next = Neighbours(mesh);
        for (var t = 0; t < mesh.Triangles.Count; t++)
        for (var i = 0; i < 3; i++)
        {
            var o = next[t * 3 + i];
            if (o < 0 || o < t || triRegion[o] == triRegion[t]) continue;
            var (a, b, c) = mesh.Triangles[t];
            var (vi, vj) = (i == 0 ? a : i == 1 ? b : c, i == 0 ? b : i == 1 ? c : a);
            yield return (triRegion[t], triRegion[o], (mesh.Vertices[vj] - mesh.Vertices[vi]).Length);
        }
    }

    /// <summary>A majority pass through the solid: a label changes when most of its neighbours already have another.</summary>
    static void SmoothLabels(Plan plan, int passes)
    {
        var (nx, ny, nz, step) = (plan.Nx, plan.Ny, plan.Nz, plan.Step);
        var label = plan.Label;
        var solid = plan.Solid;
        for (var pass = 0; pass < passes; pass++)
        {
            var before = (int[])label.Clone();
            Parallel.For(1, nz - 1, k =>
            {
                var counts = new Dictionary<int, int>(4);
                for (var j = 1; j < ny - 1; j++)
                for (var i = 1; i < nx - 1; i++)
                {
                    var at = ((long)k * ny + j) * nx + i;
                    if (solid[at] > step * 1.5f) continue;
                    counts.Clear();
                    void Add(int v) => counts[v] = counts.GetValueOrDefault(v) + 1;
                    Add(before[at]);
                    Add(before[at - 1]); Add(before[at + 1]);
                    Add(before[at - nx]); Add(before[at + nx]);
                    Add(before[at - (long)nx * ny]); Add(before[at + (long)nx * ny]);
                    var best = before[at];
                    foreach (var (key, count) in counts) if (count > counts[best]) best = key;
                    if (best != before[at] && counts[best] >= 4) label[at] = best;
                }
            });
        }
    }

    /// <summary>The nodes of each part, and each part's volume, size and middle, from the region map.</summary>
    static void Apply(Plan plan, int[] regionPart, List<Region> regions, int[] regionPlane, int[] insertParent)
    {
        var parts = plan.Parts;
        plan.InsertRegion = Enumerable.Repeat(-1, parts.Count).ToArray();
        var cell = plan.Step * plan.Step * plan.Step;
        var (nx, ny, nz, step) = (plan.Nx, plan.Ny, plan.Nz, plan.Step);
        var volume = new double[parts.Count];
        var sum = new V[parts.Count];
        var lo = Enumerable.Repeat(new V(1e9, 1e9, 1e9), parts.Count).ToArray();
        var hi = Enumerable.Repeat(new V(-1e9, -1e9, -1e9), parts.Count).ToArray();
        for (var k = 0; k < nz; k++)
        for (var j = 0; j < ny; j++)
        for (var i = 0; i < nx; i++)
        {
            var at = ((long)k * ny + j) * nx + i;
            var r = plan.Label[at];
            var part = r >= 0 && r < regionPart.Length ? regionPart[r] : -1;
            plan.NodePart[at] = plan.Solid[at] < 0 && part >= 0 ? part : -1;
            if (plan.NodePart[at] < 0) continue;
            volume[part] += cell;
            var p = plan.Lo + new V(i * step, j * step, k * step);
            sum[part] += p;
            lo[part] = new V(Math.Min(lo[part].X, p.X), Math.Min(lo[part].Y, p.Y), Math.Min(lo[part].Z, p.Z));
            hi[part] = new V(Math.Max(hi[part].X, p.X), Math.Max(hi[part].Y, p.Y), Math.Max(hi[part].Z, p.Z));
        }
        for (var p = 0; p < parts.Count; p++)
        {
            parts[p].Volume = volume[p];
            parts[p].Size = volume[p] > 0 ? hi[p] - lo[p] : new V(0, 0, 0);
            parts[p].Centre = volume[p] > 0 ? sum[p] * (1 / (volume[p] / cell)) : new V(0, 0, 0);
        }
        // An insert is a part with one region of its own, and it knows the part it sits in.
        for (var part = 0; part < parts.Count; part++)
        {
            var p = parts[part];
            if (p.Regions.Count != 1) continue;
            var r = p.Regions[0];
            if (regionPlane[r] < 0 || insertParent[r] < 0) continue;
            p.Insert = true;
            p.Parent = regionPart[insertParent[r]];
            plan.InsertRegion[part] = regionPlane[r];
        }
        _ = regions;
    }

    /// <summary>Merges parts too small or too thin to print, then any beyond the part limit, into their biggest neighbour.</summary>
    static void Merge(Plan plan, Settings settings)
    {
        var parts = plan.Parts;
        var shared = Shared(plan);
        Dictionary<int, double> NeighboursOf(int part) =>
            shared.TryGetValue(part, out var one) ? one : [];

        (int Part, double Area) BiggestNeighbour(int part)
        {
            var best = (-1, 0.0);
            foreach (var (other, area) in NeighboursOf(part))
                if (parts[other].Alive && area > best.Item2) best = (other, area);
            if (best.Item1 >= 0) return best;
            return (Enumerable.Range(0, parts.Count).Where(p => p != part && parts[p].Alive && !parts[p].Insert)
                              .OrderByDescending(p => parts[p].Volume).FirstOrDefault(-1), 0);
        }
        void MergeInto(int from, int into)
        {
            foreach (var r in parts[from].Regions) parts[into].Regions.Add(r);
            parts[into].Volume += parts[from].Volume;
            parts[from].Alive = false;
            parts[from].Regions.Clear();
            if (parts[into].Insert) parts[into].Insert = false;
            for (var at = 0; at < plan.NodePart.Length; at++) if (plan.NodePart[at] == from) plan.NodePart[at] = into;
            for (var i = 0; i < parts.Count; i++) if (parts[i].Parent == from) parts[i].Parent = into;
            plan.InsertRegion[from] = -1;
            shared = Shared(plan);
        }
        var biggest = Enumerable.Range(0, parts.Count).OrderByDescending(p => parts[p].Volume).First();
        for (var changed = true; changed;)
        {
            changed = false;
            for (var p = 0; p < parts.Count; p++)
            {
                var part = parts[p];
                if (!part.Alive || part.Insert || p == biggest) continue;
                var thin = Math.Min(part.Size.X, Math.Min(part.Size.Y, part.Size.Z)) < settings.Smallest;
                if (part.Volume >= plan.TotalVolume * 0.02 && !thin) continue;
                var (into, _) = BiggestNeighbour(p);
                if (into < 0) continue;
                MergeInto(p, into);
                changed = true;
            }
        }
        while (parts.Count(p => p.Alive) > settings.MaxParts)
        {
            // The biggest part is never merged away: it is what the others join to.
            var biggestNow = Enumerable.Range(0, parts.Count).Where(p => parts[p].Alive).OrderByDescending(p => parts[p].Volume).First();
            var candidates = Enumerable.Range(0, parts.Count).Where(p => parts[p].Alive && p != biggestNow).ToList();
            var small = candidates.Where(p => !parts[p].Insert).OrderBy(p => parts[p].Volume).FirstOrDefault(-1);
            if (small < 0) small = candidates.OrderBy(p => parts[p].Volume).FirstOrDefault(-1);
            if (small < 0) break;
            var (into, _) = BiggestNeighbour(small);
            if (into < 0) break;
            MergeInto(small, into);
        }
    }

    /// <summary>How much of each two parts' faces touch, from the grid.</summary>
    static Dictionary<int, Dictionary<int, double>> Shared(Plan plan)
    {
        var shared = new Dictionary<int, Dictionary<int, double>>();
        var (nx, ny, nz) = (plan.Nx, plan.Ny, plan.Nz);
        var face = plan.Step * plan.Step;
        for (var k = 1; k < nz - 1; k++)
        for (var j = 1; j < ny - 1; j++)
        for (var i = 1; i < nx - 1; i++)
        {
            var at = ((long)k * ny + j) * nx + i;
            var a = plan.NodePart[at];
            if (a < 0) continue;
            foreach (var o in new[] { at + 1, at + nx, at + (long)nx * ny })
            {
                var b = plan.NodePart[o];
                if (b < 0 || b == a) continue;
                if (!shared.TryGetValue(a, out var one)) shared[a] = one = [];
                if (!shared.TryGetValue(b, out var two)) shared[b] = two = [];
                one[b] = one.GetValueOrDefault(b) + face;
                two[a] = two.GetValueOrDefault(a) + face;
            }
        }
        return shared;
    }

    /// <summary>Drops the merged parts and numbers the rest, with no gaps.</summary>
    static void Compact(Plan plan)
    {
        var map = new int[plan.Parts.Count];
        var kept = new List<Part>();
        for (var p = 0; p < plan.Parts.Count; p++)
        {
            if (!plan.Parts[p].Alive) { map[p] = -1; continue; }
            map[p] = kept.Count;
            kept.Add(plan.Parts[p]);
        }
        var planes = new int[kept.Count];
        for (var p = 0; p < plan.Parts.Count; p++)
        {
            if (map[p] < 0) continue;
            planes[map[p]] = plan.InsertRegion[p];
        }
        for (var at = 0; at < plan.NodePart.Length; at++)
            if (plan.NodePart[at] >= 0) plan.NodePart[at] = map[plan.NodePart[at]];
        foreach (var p in kept) if (p.Parent >= 0) p.Parent = map[p.Parent];
        plan.Parts = kept;
        plan.InsertRegion = planes;
    }

    /// <summary>Names the parts: the biggest is the body, inserts are inserts, the rest are named by colour.</summary>
    static void Name(Plan plan)
    {
        var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var order = Enumerable.Range(0, plan.Parts.Count).OrderByDescending(p => plan.Parts[p].Volume).ToList();
        var perColour = new Dictionary<int, int>();
        var inserts = 0;
        for (var k = 0; k < order.Count; k++)
        {
            var part = plan.Parts[order[k]];
            string name;
            if (part.Insert) name = $"insert {++inserts}";
            else if (k == 0) name = "body";
            else
            {
                perColour[part.Colour] = perColour.GetValueOrDefault(part.Colour) + 1;
                name = $"colour{part.Colour}-{perColour[part.Colour]}";
            }
            var unique = name;
            for (var i = 2; !used.Add(unique); i++) unique = $"{name} {i}";
            part.Name = unique;
        }
    }

    /// <summary>Pegs under the shared face of every two parts that can take one; the rest are flagged to glue.</summary>
    static void BuildJoins(Plan plan, int[] triRegion)
    {
        var parts = plan.Parts;
        var regionPart = Enumerable.Repeat(-1, triRegion.Length == 0 ? 0 : (triRegion.Max() + 1)).ToArray();
        for (var p = 0; p < parts.Count; p++)
            foreach (var r in parts[p].Regions) regionPart[r] = p;
        var triPart = triRegion.Select(r => regionPart[r]).ToArray();

        var next = Neighbours(plan.Mesh);
        var normals = new V[plan.Mesh.Triangles.Count];
        for (var t = 0; t < normals.Length; t++)
        {
            var (a, b, c) = plan.Mesh.Triangles[t];
            normals[t] = (plan.Mesh.Vertices[b] - plan.Mesh.Vertices[a]).Cross(plan.Mesh.Vertices[c] - plan.Mesh.Vertices[a]).Normal;
        }
        var border = new Dictionary<(int, int), List<(V At, V Tangent, V Normal)>>();
        for (var t = 0; t < plan.Mesh.Triangles.Count; t++)
        for (var i = 0; i < 3; i++)
        {
            var o = next[t * 3 + i];
            if (o < 0 || o < t || triPart[o] == triPart[t]) continue;
            var a = triPart[t];
            var b = triPart[o];
            if (a < 0 || b < 0) continue;
            var key = a < b ? (a, b) : (b, a);
            var (ta, tb, tc) = plan.Mesh.Triangles[t];
            var (vi, vj) = (i == 0 ? ta : i == 1 ? tb : tc, i == 0 ? tb : i == 1 ? tc : ta);
            var p = plan.Mesh.Vertices[vi];
            var q = plan.Mesh.Vertices[vj];
            if (!border.TryGetValue(key, out var list)) border[key] = list = [];
            list.Add(((p + q) * 0.5, (q - p).Normal, (normals[t] + normals[o]).Normal));
        }
        var radius = plan.PegSizeMm / 2;
        var wall = plan.PegWall;
        // Deep enough under the skin that the peg's section has its wall above it.
        var depth = radius + wall + 0.5;
        foreach (var (key, points) in border)
        {
            var (a, b) = key;
            if (!parts[a].Alive || !parts[b].Alive || parts[a].Insert || parts[b].Insert) continue;
            if (points.Count < 3) continue;
            // The peg goes on the bigger part; the socket is in the smaller.
            var (small, big) = parts[a].Volume <= parts[b].Volume ? (a, b) : (b, a);
            var made = new List<(V At, V Axis)>();
            // The way across the seam, averaged over all of its edges: one edge alone points the wrong way on a
            // stepped seam, and the peg has to run straight through the shared face (S16 follow-up a).
            var middle = points.Aggregate(new V(0, 0, 0), (sum, x) => sum + x.At) * (1.0 / points.Count);
            var first = points[0].Tangent.Cross(points[0].Normal).Normal;
            var across = points.Aggregate(new V(0, 0, 0), (sum, x) =>
            {
                var e = x.Tangent.Cross(x.Normal);
                return sum + (e.Dot(first) >= 0 ? e : e * -1);
            });
            if (across.Length < 1e-6) across = parts[small].Centre - parts[big].Centre;
            if (across.Length < 1e-6) continue;
            var pegAxis = across.Normal;
            if ((parts[small].Centre - middle).Dot(pegAxis) < 0) pegAxis = pegAxis * -1;
            var centreLine = parts[small].Centre - parts[big].Centre;
            var thick = 0.0;
            foreach (var c in points.OrderByDescending(x => -plan.Distance(x.At - x.Normal * depth)))
            {
                if (made.Count >= 2) break;
                var at = c.At - c.Normal * depth;
                thick = Math.Max(thick, -plan.Distance(at));
                if (plan.Distance(at) > -depth + 0.5) continue;
                if (made.Any(m => (m.At - at).Length < 10)) continue;
                // Try the averaged way first; an edge's own way and the line between the parts next, so a stepped
                // seam still gets its peg.
                var found = false;
                foreach (var d0 in new[] { pegAxis, c.Tangent.Cross(c.Normal), centreLine })
                {
                    if (d0.Length < 1e-6) continue;
                    var d = (parts[small].Centre - middle).Dot(d0) >= 0 ? d0.Normal : d0.Normal * -1;
                    if (!Ring(plan, big, at, d, -1, radius + Join.Gap + wall) || !Ring(plan, small, at, d, 1, radius + Join.Gap + wall)) continue;
                    made.Add((at, d));
                    found = true;
                    break;
                }
                if (!found) continue;
            }
            if (made.Count == 0)
            {
                parts[small].GlueWith ??= parts[big].Name;
                parts[big].GlueWith ??= parts[small].Name;
                // How much taller the figure would have to be for this join to take a peg: the shared face grows
                // with the figure, and a peg needs its own circle plus the wall inside that face.
                var need = radius + Join.Gap + wall + 0.3;   // a little room beyond the ring, for the stepped cut face
                // The largest circle round the peg line that both parts keep solid there: a bigger figure keeps a
                // bigger one, so this says how tall it would have to be.
                var fit = 0.0;
                foreach (var c in points.OrderByDescending(x => -plan.Distance(x.At - x.Normal * depth)).Take(3))
                {
                    var at = c.At - c.Normal * depth;
                    if (plan.Distance(at) > -depth + 0.5) continue;
                    foreach (var d0 in new[] { pegAxis, c.Tangent.Cross(c.Normal), centreLine })
                    {
                        if (d0.Length < 1e-6) continue;
                        var d = (parts[small].Centre - middle).Dot(d0) >= 0 ? d0.Normal : d0.Normal * -1;
                        for (var r = need - 0.2; r >= 0.4; r -= 0.2)
                            if (Ring(plan, big, at, d, -1, r) && Ring(plan, small, at, d, 1, r)) { fit = Math.Max(fit, r); break; }
                    }
                }
                var faceR = points.Max(x => { var dd = x.At - middle; return (dd - pegAxis * dd.Dot(pegAxis)).Length; });
                var wider = faceR > 0.5 ? plan.Height * need / faceR : 0;
                // Too thin for the peg's depth is the other way a small figure runs out of room.
                var needT = depth - 0.5;
                var deeper = thick > 0.3 ? plan.Height * needT / thick : 0;
                var bigger = Math.Max(fit > 0.4 ? plan.Height * need / fit : 0, Math.Max(wider, deeper));
                // A glue join always names a height to try: at least a tenth taller, where there is more room.
                plan.PegHeightMm = Math.Max(plan.PegHeightMm ?? 0, Math.Max(bigger, plan.Height * 1.1));
                continue;
            }
            foreach (var (at, axis) in made)
                plan.Joints.Add(new JointInfo(small, big, new Join(parts[small].Name, parts[big].Name, at, axis, plan.PegSizeMm)));
            parts[small].SocketFor ??= parts[big].Name;
            parts[big].PegFor ??= parts[small].Name;
        }
        foreach (var p in parts.Where(x => x.Alive && x.GlueWith != null))
            plan.Warnings.Add($"The {p.Name} has no room for a peg at the join with the {p.GlueWith}: glue those two.");
    }

    /// <summary>Whether a peg's ring has solid material round it (1.2 mm of wall) on one side of the seam.</summary>
    static bool Ring(Plan plan, int part, V at, V axis, double h, double radius)
    {
        var u = Join.Across(axis);
        var v = axis.Cross(u).Normal;
        for (var k = 0; k < 16; k++)
        {
            var angle = k * Math.PI / 8;
            var p = at + axis * h + u * (Math.Cos(angle) * radius) + v * (Math.Sin(angle) * radius);
            if (plan.Raw(part, p) > -0.1) return false;
        }
        return true;
    }

    // ---- meshing and saving ------------------------------------------------------------------------------------------

    public sealed record MadePart(string Name, int Colour, string Stl, V Size, double Overhang, bool Insert, string? PegFor, string? SocketFor, string? Glue);

    /// <summary>Progress lines while making (the report-runner sets it); null in the app.</summary>
    public static Action<string>? Trace;

    public sealed record Made(string Folder, List<MadePart> Parts, List<(int Colour, List<string> Names)> Plates, List<string> Warnings,
                              string AssembledPng, string PartsPng, List<(int Colour, string Png)> PlatePngs, double Seconds, double Volume, V Size,
                              double PegSizeMm = PegSize, double? PegHeightMm = null);

    /// <summary>
    /// Cuts the model into colour parts, lays each one flat, and saves an STL per part, the assembled picture, the parts
    /// sheet and one picture per colour plate.
    /// </summary>
    public static Made Make(string name, SMesh mesh, int[] slot, IReadOnlyList<Rgb> palette, Settings settings, string folder, CancellationToken ct = default)
    {
        var clock = Stopwatch.StartNew();
        var plan = Create(mesh, slot, palette.Count, settings, ct);
        Trace?.Invoke($"create {plan.Parts.Count} parts {clock.Elapsed.TotalSeconds:0.0} s");
        // Build every part's boundary field once, in one thread, before the mesher asks for them in parallel.
        for (var p = 0; p < plan.Parts.Count; p++) plan.BoundaryField(p);
        Trace?.Invoke($"boundaries {clock.Elapsed.TotalSeconds:0.0} s");
        Directory.CreateDirectory(folder);
        var safe = SafeName(name);
        var made = new List<MadePart>();
        var inPlace = new List<(SMesh Mesh, (byte R, byte G, byte B) Color)>();
        var flat = new List<(SMesh Mesh, (byte R, byte G, byte B) Color, int Part)>();
        for (var p = 0; p < plan.Parts.Count; p++)
        {
            ct.ThrowIfCancellationRequested();
            var part = plan.Parts[p];
            var (lo, hi) = plan.Bounds(p);
            var pm = MeshField(x => plan.PartField(p, x), lo, hi, plan.Step, 2.2, ct);
            Trace?.Invoke($"  {part.Name} meshed {clock.Elapsed.TotalSeconds:0.0} s");
            var tint = palette[Math.Clamp(part.Colour - 1, 0, palette.Count - 1)];
            var colour = (tint.R, tint.G, tint.B);
            inPlace.Add((pm, colour));
            var down = Lie(pm, plan.Seams(p)).Down;
            var lay = Place(pm, down, MoveFor(pm, down));
            var file = Path.Combine(folder, $"{safe}-{SafeName(part.Name)}.stl");
            WriteStl(lay, file, $"{safe} {part.Name}");
            made.Add(new MadePart(part.Name, part.Colour, file, lay.Max - lay.Min,
                Overhang(lay, new V(0, 0, -1)), part.Insert, part.PegFor, part.SocketFor, part.GlueWith));
            flat.Add((lay, colour, p));
            Trace?.Invoke($"part {p} {part.Name} {clock.Elapsed.TotalSeconds:0.0} s");
        }
        if (inPlace.Count == 0) throw new InvalidOperationException("The model cuts into nothing: check its colours.");

        const int panel = 480;
        var assembled = Path.Combine(folder, safe + "-assembled.png");
        SavePng(Render(inPlace, panel), panel * 2, panel * 2, assembled);

        // Every part laid flat, side by side, 10 mm apart: the parts sheet.
        var partsPng = Path.Combine(folder, safe + "-parts.png");
        SavePng(Render(Row(flat, 10), panel), panel * 2, panel * 2, partsPng);

        // One picture per colour plate: everything of that colour, laid flat as it prints.
        var plates = new List<(int Colour, List<string> Names)>();
        var platePngs = new List<(int Colour, string Png)>();
        foreach (var colour in flat.Select(f => plan.Parts[f.Part].Colour).Distinct().Order())
        {
            var mine = flat.Where(f => plan.Parts[f.Part].Colour == colour).ToList();
            var png = Path.Combine(folder, $"{safe}-plate-{colour}.png");
            SavePng(Render(Row(mine, 12), panel), panel * 2, panel * 2, png);
            platePngs.Add((colour, png));
            plates.Add((colour, mine.Select(f => plan.Parts[f.Part].Name).ToList()));
        }
        var size = mesh.Max - mesh.Min;
        Log.Info($"Cut {safe} into {made.Count} colour parts in {clock.Elapsed.TotalSeconds:0.0} s");
        return new Made(folder, made, plates, plan.Warnings, assembled, partsPng, platePngs,
            clock.Elapsed.TotalSeconds, plan.TotalVolume, size, plan.PegSizeMm,
            plan.PegHeightMm is { } need ? Math.Ceiling(need / 5) * 5 : null);
    }

    static List<(SMesh Mesh, (byte R, byte G, byte B) Color)> Row(List<(SMesh Mesh, (byte R, byte G, byte B) Color, int Part)> parts, double gap)
    {
        var laid = new List<(SMesh, (byte, byte, byte))>();
        var x = 0.0;
        foreach (var (mesh, colour, _) in parts)
        {
            var min = mesh.Min;
            var max = mesh.Max;
            laid.Add((Shift(mesh, new V(x - min.X, 0, -min.Z)), colour));
            x += max.X - min.X + gap;
        }
        return laid;
    }

    /// <summary>A name that is safe in a file name.</summary>
    public static string SafeName(string name)
    {
        var safe = new string(name.Trim().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ' ? c : '-').ToArray()).Trim();
        return safe.Length == 0 ? "part" : safe;
    }

    /// <summary>The lines Claude is told about a split: the parts, their plates, the joins and the warnings.</summary>
    public static string Describe(Made made, IReadOnlyList<Rgb> palette)
    {
        var inv = CultureInfo.InvariantCulture;
        var lines = new List<string>
        {
            string.Format(inv, "Cut into {0} colour parts in {1:0} s: each prints in one filament, with no hand painting.", made.Parts.Count, made.Seconds),
            string.Format(inv, "Size {0:0.0} × {1:0.0} × {2:0.0} mm.", made.Size.X, made.Size.Y, made.Size.Z),
        };
        foreach (var p in made.Parts.OrderByDescending(p => p.Size.X * p.Size.Y * p.Size.Z))
        {
            var hex = p.Colour - 1 < palette.Count ? palette[p.Colour - 1].Hex : "";
            var fits = p.PegFor != null ? $"a peg into the {p.PegFor}" : p.SocketFor != null ? $"a socket for the {p.SocketFor}" : p.Glue != null ? $"glue to the {p.Glue}" : "";
            lines.Add(string.Format(inv, "- {0}{1}: {2}, {3:0.0} × {4:0.0} × {5:0.0} mm, filament {6} ({7}){8}",
                p.Name, p.Insert ? " (insert)" : "", p.Stl, p.Size.X, p.Size.Y, p.Size.Z, p.Colour, hex,
                fits.Length > 0 ? ", " + fits : ""));
        }
        foreach (var (colour, names) in made.Plates)
        {
            var hex = colour - 1 < palette.Count ? palette[colour - 1].Hex : "";
            lines.Add($"Plate {colour}: filament {colour} ({hex}) prints {string.Join(", ", names)}.");
        }
        lines.Add($"Assembled picture: {made.AssembledPng}");
        lines.Add($"Parts sheet, every part laid flat: {made.PartsPng}. Look at it: each part should sit on a flat face with its peg or hole in place.");
        foreach (var (colour, png) in made.PlatePngs) lines.Add($"Plate {colour} laid out flat: {png}");
        lines.Add(string.Format(inv, "A 0.15 mm gap each side lets the parts fit; a {0:0} mm keyed peg under each shared face holds them, so they slide together one way only.", made.PegSizeMm));
        foreach (var w in made.Warnings) lines.Add("Warning: " + w);
        if (made.PegHeightMm is { } need && made.Warnings.Count > 0)
            lines.Add(string.Format(inv, "At {0:0} mm tall every join gets a peg (this model is {1:0} mm).", need, made.Size.Z));
        return string.Join("\n", lines);
    }
}
