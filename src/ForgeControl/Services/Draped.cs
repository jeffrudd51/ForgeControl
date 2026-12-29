namespace ForgeControl.Services;

/// <summary>
/// A flat shape laid over uneven ground, as a closed solid: its outline is where a <see cref="Field"/> crosses 0, its top
/// and bottom are heights given for every point of the grid. Where the ground is even it uses big triangles.
/// </summary>
public static class Draped
{
    const int Block = 32;

    /// <param name="top">A height for every grid point; <paramref name="bottom"/> the same, below it.</param>
    /// <param name="tol">How far, in mm, a big triangle may be off the ground.</param>
    public static Mesh Drape(this Mesh m, Field shape, float[] top, float[] bottom, double tol = 0.03)
    {
        var g = shape.On;
        int w = g.W, h = g.H;
        // The grid's own edge is outside, so every wall closes. On 0 exactly, a corner would sit on the outline.
        var f = new float[g.Count];
        for (var r = 0; r < h; r++)
            for (var c = 0; c < w; c++)
            {
                var v = shape.V[r * w + c];
                f[r * w + c] = c == 0 || r == 0 || c == w - 1 || r == h - 1 ? Math.Min(v, -0.01f) : Math.Abs(v) < 1e-5f ? -1e-5f : v;
            }

        // Squares wholly inside and even stay whole; the ones the outline crosses go down to single cells.
        var corner = new bool[g.Count];
        var whole = new List<(int R0, int C0, int R1, int C1)>();
        var cut = new List<int>();
        void Split(int r0, int c0, int r1, int c1)
        {
            bool any = false, all = true;
            for (var r = r0; r <= r1; r++)
                for (var c = c0; c <= c1; c++)
                    if (f[r * w + c] > 0) any = true; else all = false;
            if (!any) return;
            var one = r1 - r0 == 1 && c1 - c0 == 1;
            if (all && (one || Even(top, r0, c0, r1, c1) && Even(bottom, r0, c0, r1, c1))) whole.Add((r0, c0, r1, c1));
            else if (one) cut.Add(r0 * w + c0);
            else
            {
                if (r1 - r0 >= c1 - c0) { var mid = (r0 + r1) / 2; Split(r0, c0, mid, c1); Split(mid, c0, r1, c1); }
                else { var mid = (c0 + c1) / 2; Split(r0, c0, r1, mid); Split(r0, mid, r1, c1); }
                return;
            }
            corner[r0 * w + c0] = corner[r0 * w + c1] = corner[r1 * w + c0] = corner[r1 * w + c1] = true;
        }
        bool Even(float[] z, int r0, int c0, int r1, int c1)
        {
            // Two triangles, along the same diagonal every cell uses.
            double a = z[r0 * w + c0], b = z[r0 * w + c1], d = z[r1 * w + c1], e = z[r1 * w + c0];
            for (var r = r0; r <= r1; r++)
                for (var c = c0; c <= c1; c++)
                {
                    double u = (c - c0) / (double)(c1 - c0), v = (r - r0) / (double)(r1 - r0);
                    if (Math.Abs(z[r * w + c] - (u >= v ? a + u * (b - a) + v * (d - b) : a + v * (e - a) + u * (d - e))) > tol) return false;
                }
            return true;
        }
        for (var r = 0; r + 1 < h; r += Block)
            for (var c = 0; c + 1 < w; c += Block)
                Split(r, c, Math.Min(r + Block, h - 1), Math.Min(c + Block, w - 1));

        void Both(in V a, in V b, in V c)
        {
            m.Triangle((a.X, a.Y, a.Top), (b.X, b.Y, b.Top), (c.X, c.Y, c.Top));
            m.Triangle((a.X, a.Y, a.Low), (c.X, c.Y, c.Low), (b.X, b.Y, b.Low));
        }
        V At(int i) => new(g.Px(i % w), g.Py(i / w), top[i], bottom[i]);

        var round = new List<V>();
        foreach (var (r0, c0, r1, c1) in whole)
        {
            round.Clear();
            void Side(int from, int step, int count) { for (var k = 0; k < count; k++) if (k == 0 || corner[from + k * step]) round.Add(At(from + k * step)); }
            Side(r0 * w + c0, 1, c1 - c0);
            Side(r0 * w + c1, w, r1 - r0);
            Side(r1 * w + c1, -1, c1 - c0);
            Side(r1 * w + c0, -w, r1 - r0);
            if (round.Count == 4) { Both(round[0], round[1], round[2]); Both(round[0], round[2], round[3]); continue; }
            // A smaller neighbour's corners lie along its sides: a fan from the middle meets them all.
            V p = At(r0 * w + c0), q = At(r1 * w + c1);
            var mid = new V((p.X + q.X) / 2, (p.Y + q.Y) / 2, (p.Top + q.Top) / 2, (p.Low + q.Low) / 2);
            for (var k = 0; k < round.Count; k++) Both(mid, round[k], round[(k + 1) % round.Count]);
        }

        // Where the outline runs between two points; worked out the same way from both sides of the edge.
        V Cross(int i, int j)
        {
            if (i > j) (i, j) = (j, i);
            var t = Math.Clamp(f[i] / (double)(f[i] - f[j]), 0.02, 0.98);
            V a = At(i), b = At(j);
            return new(a.X + t * (b.X - a.X), a.Y + t * (b.Y - a.Y), a.Top + t * (b.Top - a.Top), a.Low + t * (b.Low - a.Low));
        }
        Span<int> tri = stackalloc int[3];
        foreach (var i in cut)
            for (var half = 0; half < 2; half++)
            {
                (tri[0], tri[1], tri[2]) = half == 0 ? (i, i + 1, i + w + 1) : (i, i + w + 1, i + w);
                round.Clear();
                int leave = -1, back = -1;
                for (var k = 0; k < 3; k++)
                {
                    int a = tri[k], b = tri[(k + 1) % 3];
                    if (f[a] > 0) round.Add(At(a));
                    if (f[a] > 0 == f[b] > 0) continue;
                    if (f[a] > 0) leave = round.Count; else back = round.Count;
                    round.Add(Cross(a, b));
                }
                for (var k = 1; k + 1 < round.Count; k++) Both(round[0], round[k], round[k + 1]);
                if (leave < 0) continue;
                V o = round[leave], n = round[back];
                m.Triangle((o.X, o.Y, o.Low), (n.X, n.Y, n.Low), (n.X, n.Y, n.Top)).Triangle((o.X, o.Y, o.Low), (n.X, n.Y, n.Top), (o.X, o.Y, o.Top));
            }
        return m;
    }

    readonly record struct V(double X, double Y, double Top, double Low);
}
