namespace ForgeControl.Services;

/// <summary>The looks the tools share, in low relief: on tags, plates, boxes, jars and lids. Above 0 is raised.</summary>
public static class Finishes
{
    public static readonly (string Text, string Tag)[] Kinds =
        [("Hot-rod flames", "flames"), ("Diamond plate", "diamond"), ("Honeycomb", "honeycomb"), ("Racing stripes", "stripes"), ("Carbon weave", "carbon"), ("Contour lines", "contour"), ("Plain", "plain")];

    static double Mod(double a, double n) => a - n * Math.Floor(a / n);

    /// <param name="b">The part of the grid it is drawn for.</param>
    /// <param name="stream">Flames: -1 they stream right from the left end, 1 the other way, 0 they rise from the bottom.</param>
    /// <param name="size">1 is right for a keyring.</param>
    /// <param name="round">The way round, when it is wrapped round something: the pattern meets itself.</param>
    public static Field On(Field.Grid g, string kind, (double X0, double Y0, double X1, double Y1) b, int stream = 0, double size = 1, double round = 0)
    {
        double z = size;
        // Stretched a little, so a whole number of them goes round.
        double Fit(double period) => round <= 0 ? 1 / z : Math.Max(1, Math.Round(round / (period * z))) * period / round;
        switch (kind)
        {
            case "diamond":
            {
                const double p = 3.4;
                var kx = Fit(2 * p);
                return Field.Of(g, (x, y) =>
                {
                    // Tread plate: short bars, every other one the other way.
                    (x, y) = (x * kx, y / z);
                    int i = (int)Math.Floor(x / p), j = (int)Math.Floor(y / p);
                    double u = x - (i + 0.5) * p, v = y - (j + 0.5) * p, k = Math.Sqrt(0.5), s = ((i + j) & 1) == 0 ? 1 : -1;
                    double along = (u + s * v) * k, across = (v - s * u) * k;
                    return (0.62 * (1 - along * along / 3.2) - Math.Abs(across)) * z;
                });
            }
            case "honeycomb":
            {
                const double p = 4.2;
                var kx = Fit(p);
                return Field.Of(g, (x, y) =>
                {
                    (x, y) = (x * kx, y / z);
                    double h = p * Math.Sqrt(3) / 2, best = 99, row = Math.Round(y / h);
                    for (var r = row - 1; r <= row + 1; r++)
                    {
                        var off = Mod(r, 2) * p / 2;
                        double cx = Math.Round((x - off) / p) * p + off, dx = Math.Abs(x - cx), dy = Math.Abs(y - r * h);
                        best = Math.Min(best, Math.Max(dx, dx * 0.5 + dy * 0.866));
                    }
                    return (p / 2 - 0.38 - best) * z;
                });
            }
            case "stripes":
            {
                const double p = 4.64;
                var kx = Fit(p);
                return Field.Of(g, (x, y) => (0.95 - Math.Abs(Mod((x * kx + y / z * 0.7) * 0.819, p * 0.819) - p * 0.4095)) * z);
            }
            case "carbon":
            {
                const double p = 1.7;
                var kx = Fit(4 * p);
                return Field.Of(g, (x, y) =>
                {
                    (x, y) = (x * kx, y / z);
                    int i = (int)Math.Floor(x / p), j = (int)Math.Floor(y / p);
                    return (Mod(i + j, 4) < 2 ? p / 2 - 0.24 - Math.Abs(y - (j + 0.5) * p) : -0.2) * z;
                });
            }
            case "contour":
            {
                // The lines of a map, round hills that aren't anywhere.
                double w = round > 0 ? round : 97 * z, a = 2 * Math.PI / w;
                double High(double x, double y) => 1.5 * Math.Sin(2 * a * x + y / (11 * z) + 0.6) + 1.2 * Math.Sin(3 * a * x - y / (8 * z) + 2.1) + 0.9 * Math.Cos(5 * a * x + y / (13 * z)) + 0.7 * Math.Sin(a * x + y / (6 * z) + 4);
                return Field.Of(g, (x, y) =>
                {
                    const double d = 0.05, each = 0.62;
                    double h = High(x, y), gx = (High(x + d, y) - h) / d, gy = (High(x, y + d) - h) / d, steep = Math.Max(0.09 / z, Math.Sqrt(gx * gx + gy * gy));
                    return 0.48 * Math.Sqrt(z) - Math.Abs(Mod(h, each) - each / 2) / steep;
                });
            }
            case "flames": return stream != 0 ? Streaming(g, b, stream) : Rising(g, b, z, round);
            default: return Field.Of(g, (_, _) => -9);
        }
    }

    /// <summary>Tongues of flame streaming away from one end, each a wave that thins to a point.</summary>
    static Field Streaming(Field.Grid g, (double X0, double Y0, double X1, double Y1) b, int side)
    {
        double w = b.X1 - b.X0, h = b.Y1 - b.Y0, start = side < 0 ? b.X0 : b.X1;
        (double At, double Long, double Half, double Wave)[] tongues =
            [(-0.44, 0.92, 0.075, 0.4), (-0.30, 0.52, 0.07, 2.6), (-0.15, 0.74, 0.075, 4.4), (0.0, 0.45, 0.07, 1.2), (0.15, 0.80, 0.075, 5.6), (0.30, 0.56, 0.07, 3.4), (0.44, 0.97, 0.075, 2.2)];
        var on = new bool[g.Count];
        Parallel.For(0, g.H, r =>
        {
            for (var c = 0; c < g.W; c++)
            {
                double t = (g.Px(c) - start) * -side / w, y = (g.Py(r) - (b.Y0 + b.Y1) / 2) / h;
                if (t < -0.02) continue;
                foreach (var (at, far, half, wave) in tongues)
                {
                    var u = t / far;
                    if (u >= 1) continue;
                    // Together at the root, then a belly that thins to a curling point.
                    var middle = at * (1 - 0.1 * u) + 0.06 * Math.Sin(wave + u * 5.5) * Math.Min(1, u * 2);
                    var wide = half * Math.Pow(1 - Math.Max(0, u), 0.8) * (1 + 0.3 * Math.Sin(wave + u * 6)) + Math.Max(0, 0.16 - t) * 0.5;
                    if (Math.Abs(y - middle) < wide) { on[r * g.W + c] = true; break; }
                }
            }
        });
        return Field.FromMask(g, i => on[i], 1.2);
    }

    /// <summary>A fire along the bottom: tongues of different heights, each with a smaller flame let into it.</summary>
    static Field Rising(Field.Grid g, (double X0, double Y0, double X1, double Y1) b, double size, double round)
    {
        double w = round > 0 ? round : b.X1 - b.X0, h = b.Y1 - b.Y0;
        var n = Math.Max(3, (int)Math.Round(w / Math.Clamp(h * 0.34, 8 * size, 17 * size)));
        var step = w / n;
        double[] tall = [0.96, 0.56, 0.80, 0.48, 0.90, 0.62, 0.74], wave = [0.3, 2.2, 4.0, 1.2, 5.2, 3.1, 0.9];
        // Of 7 heights, whole rounds: the last one would else stand beside one just like it.
        double Tall(int i) => tall[(int)Mod(i, n) % 7] - (i % n == n - 1 && n % 7 == 1 ? 0.3 : 0);
        var on = new bool[g.Count];
        Parallel.For(0, g.H, r =>
        {
            for (var c = 0; c < g.W; c++)
            {
                double x = (g.Px(c) - b.X0) / step, y = (g.Py(r) - b.Y0) / h;
                if (y < -0.05 || y > 1) continue;
                bool fire = y < 0.10, core = false;
                for (var i = (int)Math.Floor(x) - 1; i <= Math.Floor(x) + 1; i++)
                {
                    int k = (int)Mod(i, n);
                    double v = y / Tall(k), ph = wave[k % 7];
                    if (v >= 1) continue;
                    double middle = i + 0.5 + 0.34 * Math.Sin(ph + Math.Max(0, v) * 3.8) * Math.Max(0, v), half = 0.60 * Math.Pow(1 - Math.Max(0, v), 0.85) * (1 + 0.28 * Math.Sin(ph + v * 5));
                    if (Math.Abs(x - middle) < half) fire = true;
                    // The core: the same flame, half as big.
                    double vi = (y - 0.10) / (Tall(k) * 0.52);
                    if (vi is >= 0 and < 1 && Math.Abs(x - (i + 0.5 + 0.34 * Math.Sin(ph + v * 3.8) * v)) < 0.24 * Math.Pow(1 - vi, 0.8) * Math.Min(1, 0.3 + vi * 5)) core = true;
                }
                on[r * g.W + c] = fire && !(core && step > 7);
            }
        });
        return Field.FromMask(g, i => on[i], 1.2);
    }
}
