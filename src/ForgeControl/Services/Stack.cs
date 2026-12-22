namespace ForgeControl.Services;

/// <summary>
/// A solid on a grid of square cells, each cell filled from one height to another (in layers), so the bottom and the
/// top can both change from cell to cell: what layers of colour stacked on each other need. The mesh is closed and
/// every edge is shared by exactly two triangles (no T-junctions), so the slicer reads it cleanly.
/// </summary>
public static class Stack
{
    /// <summary>
    /// The first layer of a picture made of thin layers, in mm. A 0.08 mm first layer barely sticks to the plate, so the
    /// first layer is this thick whatever the rest are.
    /// </summary>
    public const double FirstLayer = 0.2;

    /// <summary>The height of the top of layer <paramref name="n"/>: a first layer of its own, then layers of <paramref name="lh"/>.</summary>
    public static double Z(int n, double lh, double first) => n <= 0 ? 0 : first + (n - 1) * lh;

    /// <summary>
    /// The cells (row 0 at the top of the picture, +Y) filled from layer <paramref name="lo"/> to <paramref name="hi"/>;
    /// a cell with hi ≤ lo is empty. Cell (r, c) covers x0 + c·cell to x0 + (c+1)·cell, and from the top row down.
    /// </summary>
    public static Mesh Solid(int[,] lo, int[,] hi, int rows, int cols, double cell, double x0, double y0, double lh, double? first = null)
    {
        var m = new Mesh();
        double H(int n) => Z(n, lh, first ?? lh);
        bool On(int r, int c) => r >= 0 && r < rows && c >= 0 && c < cols && hi[r, c] > lo[r, c];
        double X(int c) => x0 + c * cell;
        double Y(int r) => y0 + (rows - r) * cell;

        // Tops and bottoms: rectangles of one height, every grid point on their edges kept as a corner (fanned from the
        // middle), so the walls beside them meet them point for point.
        foreach (var top in new[] { true, false })
        {
            int Z(int r, int c) => top ? hi[r, c] : lo[r, c];
            var used = new bool[rows, cols];
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                if (used[r, c] || !On(r, c)) continue;
                var z = Z(r, c);
                var c1 = c;
                while (c1 < cols && !used[r, c1] && On(r, c1) && Z(r, c1) == z) c1++;
                var r1 = r + 1;
                while (r1 < rows && Enumerable.Range(c, c1 - c).All(cc => !used[r1, cc] && On(r1, cc) && Z(r1, cc) == z)) r1++;
                for (var rr = r; rr < r1; rr++) for (var cc = c; cc < c1; cc++) used[rr, cc] = true;
                // Counter-clockwise from above: the south edge east, the east edge north, the north edge west, the west edge south.
                var ring = new List<(double X, double Y)>();
                for (var cc = c; cc < c1; cc++) ring.Add((X(cc), Y(r1)));
                for (var rr = r1; rr > r; rr--) ring.Add((X(c1), Y(rr)));
                for (var cc = c1; cc > c; cc--) ring.Add((X(cc), Y(r)));
                for (var rr = r; rr < r1; rr++) ring.Add((X(c), Y(rr)));
                var mid = ((X(c) + X(c1)) / 2, (Y(r) + Y(r1)) / 2);
                var zz = H(z);
                for (var i = 0; i < ring.Count; i++)
                {
                    var a = ring[i]; var b = ring[(i + 1) % ring.Count];
                    if (top) m.Triangle((mid.Item1, mid.Item2, zz), (a.X, a.Y, zz), (b.X, b.Y, zz));
                    else m.Triangle((mid.Item1, mid.Item2, zz), (b.X, b.Y, zz), (a.X, a.Y, zz));
                }
            }
        }

        // The heights where anything round a grid point starts or stops: a wall's upright edge there is split at each.
        List<int> Cuts(int r, int c, int a, int b)
        {
            var set = new SortedSet<int>();
            foreach (var (rr, cc) in new[] { (r - 1, c - 1), (r - 1, c), (r, c - 1), (r, c) })
                if (On(rr, cc))
                {
                    if (lo[rr, cc] > a && lo[rr, cc] < b) set.Add(lo[rr, cc]);
                    if (hi[rr, cc] > a && hi[rr, cc] < b) set.Add(hi[rr, cc]);
                }
            return set.ToList();
        }

        // What one side has that the other doesn't: up to two stretches of height.
        static IEnumerable<(int A, int B)> Minus(bool on, int a0, int a1, bool otherOn, int b0, int b1)
        {
            if (!on) yield break;
            if (!otherOn || b1 <= a0 || b0 >= a1) { yield return (a0, a1); yield break; }
            if (b0 > a0) yield return (a0, b0);
            if (b1 < a1) yield return (b1, a1);
        }

        // A wall in a plane, from point P (u0) to Q (u1), heights a to b, split at the cuts on each upright edge. Built
        // counter-clockwise as seen from the side it faces, fanned from its middle.
        void Wall(Func<double, double, (double, double, double)> at, double u0, double u1, int a, int b, List<int> cutsAt0, List<int> cutsAt1)
        {
            var poly = new List<(double U, double Z)> { (u0, H(a)), (u1, H(a)) };
            foreach (var z in cutsAt1) poly.Add((u1, H(z)));
            poly.Add((u1, H(b)));
            poly.Add((u0, H(b)));
            for (var i = cutsAt0.Count - 1; i >= 0; i--) poly.Add((u0, H(cutsAt0[i])));
            var mu = (u0 + u1) / 2; var mz = (H(a) + H(b)) / 2;
            for (var i = 0; i < poly.Count; i++)
            {
                var p = poly[i]; var q = poly[(i + 1) % poly.Count];
                m.Triangle(at(mu, mz), at(p.U, p.Z), at(q.U, q.Z));
            }
        }

        // Walls on the lines between rows: north of line r is row r − 1, south is row r.
        for (var r = 0; r <= rows; r++)
        for (var c = 0; c < cols; c++)
        {
            bool n = On(r - 1, c), s = On(r, c);
            if (!n && !s) continue;
            int n0 = n ? lo[r - 1, c] : 0, n1 = n ? hi[r - 1, c] : 0, s0 = s ? lo[r, c] : 0, s1 = s ? hi[r, c] : 0;
            var y = Y(r);
            // The north cell's extra faces south (seen from −Y, x runs to the right).
            foreach (var (a, b) in Minus(n, n0, n1, s, s0, s1))
                Wall((u, z) => (u, y, z), X(c), X(c + 1), a, b, Cuts(r, c, a, b), Cuts(r, c + 1, a, b));
            // The south cell's extra faces north (seen from +Y, x runs to the left).
            foreach (var (a, b) in Minus(s, s0, s1, n, n0, n1))
                Wall((u, z) => (u, y, z), X(c + 1), X(c), a, b, Cuts(r, c + 1, a, b), Cuts(r, c, a, b));
        }
        // Walls on the lines between columns: west of line c is column c − 1, east is column c.
        for (var c = 0; c <= cols; c++)
        for (var r = 0; r < rows; r++)
        {
            bool w = On(r, c - 1), e = On(r, c);
            if (!w && !e) continue;
            int w0 = w ? lo[r, c - 1] : 0, w1 = w ? hi[r, c - 1] : 0, e0 = e ? lo[r, c] : 0, e1 = e ? hi[r, c] : 0;
            var x = X(c);
            // The west cell's extra faces east (seen from +X, y runs to the right): from the south point to the north one.
            foreach (var (a, b) in Minus(w, w0, w1, e, e0, e1))
                Wall((u, z) => (x, u, z), Y(r + 1), Y(r), a, b, Cuts(r + 1, c, a, b), Cuts(r, c, a, b));
            // The east cell's extra faces west.
            foreach (var (a, b) in Minus(e, e0, e1, w, w0, w1))
                Wall((u, z) => (x, u, z), Y(r), Y(r + 1), a, b, Cuts(r, c, a, b), Cuts(r + 1, c, a, b));
        }
        return m;
    }
}
