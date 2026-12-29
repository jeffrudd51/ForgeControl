namespace ForgeControl.Services;

/// <summary>Any shape given as a function of a point (above 0 is inside, about how far in, in mm) as a closed solid.</summary>
public static class SolidShape
{
    /// <summary>The box is cut into cubes and each into six wedges, so what one makes always meets what its neighbour makes.</summary>
    public static Mesh Make(Func<double, double, double, double> f, (double X, double Y, double Z) from, (double X, double Y, double Z) to, double cell)
    {
        int nx = (int)Math.Ceiling((to.X - from.X) / cell) + 2, ny = (int)Math.Ceiling((to.Y - from.Y) / cell) + 2, nz = (int)Math.Ceiling((to.Z - from.Z) / cell) + 2;
        double X(int i) => from.X + (i - 0.5) * cell;
        double Y(int i) => from.Y + (i - 0.5) * cell;
        double Z(int i) => from.Z + (i - 0.5) * cell;
        var v = new float[nz + 1][];
        Parallel.For(0, nz + 1, k =>
        {
            var one = new float[(nx + 1) * (ny + 1)];
            for (var j = 0; j <= ny; j++)
                for (var i = 0; i <= nx; i++)
                {
                    // The box's own edge is outside, so it always closes; on 0 exactly a corner would sit on the surface.
                    var d = (float)f(X(i), Y(j), Z(k));
                    one[j * (nx + 1) + i] = i == 0 || j == 0 || k == 0 || i == nx || j == ny || k == nz ? Math.Min(d, -0.001f) : Math.Abs(d) < 1e-5f ? -1e-5f : d;
                }
            v[k] = one;
        });
        // The six ways from a cube's first corner to its last, one step along each axis.
        int[][] ways = [[1, 3, 7], [1, 5, 7], [2, 3, 7], [2, 6, 7], [4, 5, 7], [4, 6, 7]];
        bool[] turned = [false, true, true, false, false, true];
        var layers = new List<(float, float, float)[]>[nz];
        Parallel.For(0, nz, k =>
        {
            var list = layers[k] = [];
            var (p, d) = (new (float, float, float)[8], new float[8]);
            for (var j = 0; j < ny; j++)
                for (var i = 0; i < nx; i++)
                {
                    int full = 0;
                    for (var c = 0; c < 8; c++)
                    {
                        d[c] = v[k + (c >> 2)][(j + (c >> 1 & 1)) * (nx + 1) + i + (c & 1)];
                        if (d[c] > 0) full++;
                    }
                    if (full is 0 or 8) continue;
                    for (var c = 0; c < 8; c++) p[c] = ((float)X(i + (c & 1)), (float)Y(j + (c >> 1 & 1)), (float)Z(k + (c >> 2)));
                    for (var w = 0; w < 6; w++) Wedge(list, p, d, 0, ways[w][0], ways[w][1], ways[w][2], turned[w]);
                }
        });
        var m = new Mesh();
        foreach (var layer in layers) foreach (var t in layer) m.Triangle(t[0], t[1], t[2]);
        return m;
    }

    static void Wedge(List<(float, float, float)[]> list, (float X, float Y, float Z)[] p, float[] d, int a, int b, int c, int e, bool turned)
    {
        Span<int> at = [a, b, c, e];
        Span<int> into = stackalloc int[4], outof = stackalloc int[4];
        int n = 0, o = 0;
        // Which are inside, keeping track of how often the order was changed.
        var odd = turned;
        for (var i = 0; i < 4; i++) if (d[at[i]] > 0) { odd ^= o % 2 == 1; into[n++] = at[i]; } else outof[o++] = at[i];
        if (n is 0 or 4) return;
        if (n == 1) Add(Cut(into[0], outof[0]), Cut(into[0], outof[1]), Cut(into[0], outof[2]));
        else if (n == 3) Add(Cut(into[0], outof[0]), Cut(into[1], outof[0]), Cut(into[2], outof[0]));
        else
        {
            var (q0, q1, q2, q3) = (Cut(into[0], outof[0]), Cut(into[0], outof[1]), Cut(into[1], outof[1]), Cut(into[1], outof[0]));
            Add(q0, q1, q2);
            Add(q0, q2, q3);
        }

        void Add((float, float, float) x, (float, float, float) y, (float, float, float) z)
        {
            if (x == y || y == z || x == z) return;
            list.Add(odd ? [x, z, y] : [x, y, z]);
        }
        // The same point whichever wedge asks: from the lower corner to the higher.
        (float, float, float) Cut(int i, int j)
        {
            if (i > j) (i, j) = (j, i);
            var t = d[i] / (d[i] - d[j]);
            return (p[i].X + (p[j].X - p[i].X) * t, p[i].Y + (p[j].Y - p[i].Y) * t, p[i].Z + (p[j].Z - p[i].Z) * t);
        }
    }
}
