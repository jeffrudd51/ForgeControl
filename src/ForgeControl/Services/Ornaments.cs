namespace ForgeControl.Services;

/// <summary>
/// A flat ornament with a name on it and a loop to hang it by. The name is made as big as fits in the shape. Two colors:
/// the ornament, and its edge, name and trimmings on top. Sizes in mm.
/// </summary>
public static class Ornaments
{
    public static readonly (string Text, string Tag)[] Shapes =
        [("Round", "round"), ("Star", "star"), ("Tree", "tree"), ("Heart", "heart"), ("Snowflake", "snowflake"), ("Bell", "bell"), ("Gift tag", "tag")];

    public sealed record Spec(string Shape = "round", string Name = "", string Line2 = "", string Font = "Segoe UI", double Size = 80, double Thick = 2.4, double Raise = 0.8, bool Trim = true);
    public sealed record Made(List<GeneratedPart> Parts, double Wide, double High, double Letters);

    static List<(double X, double Y)> Points(string shape)
    {
        // Half a shape, from the top down its right side, in units of its height; the left is its mirror.
        List<(double X, double Y)> half = shape switch
        {
            "tree" => [(0, 0.5), (0.2, 0.2), (0.12, 0.2), (0.3, -0.07), (0.2, -0.07), (0.4, -0.37), (0.085, -0.37), (0.085, -0.5), (0, -0.5)],
            "bell" => [(0, 0.5), (0.08, 0.49), (0.18, 0.44), (0.25, 0.35), (0.285, 0.22), (0.3, 0.05), (0.32, -0.12), (0.37, -0.25), (0.44, -0.32), (0.44, -0.38), (0.1, -0.38),
                       (0.095, -0.43), (0.06, -0.48), (0, -0.5)],
            _ => [(0, 0.5), (0.2, 0.5), (0.32, 0.38), (0.32, -0.5), (0, -0.5)],
        };
        if (shape == "bell")
        {
            // A curve through the points, except at the corners of its rim.
            var curve = new List<(double X, double Y)>();
            for (var i = 0; i < half.Count - 1; i++)
            {
                if (i >= 7 && i < 10) { curve.Add(half[i]); continue; }
                var (a, b, c, d) = (half[Math.Max(i - 1, i is 10 ? 10 : 0)], half[i], half[i + 1], half[Math.Min(i + 2, i < 7 ? 7 : half.Count - 1)]);
                for (var k = 0; k < 10; k++)
                {
                    double t = k / 10.0;
                    double On(double p, double q, double r, double u) => 0.5 * (2 * q + (r - p) * t + (2 * p - 5 * q + 4 * r - u) * t * t + (3 * q - p - 3 * r + u) * t * t * t);
                    curve.Add((On(a.X, b.X, c.X, d.X), On(a.Y, b.Y, c.Y, d.Y)));
                }
            }
            half = [.. curve, half[^1]];
        }
        return [.. half, .. half.AsEnumerable().Reverse().Where(p => p.X > 0).Select(p => (-p.X, p.Y))];
    }

    static bool Inside(List<(double X, double Y)> p, double x, double y)
    {
        var inside = false;
        for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
            if (p[i].Y > y != p[j].Y > y && x < (p[j].X - p[i].X) * (y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) inside = !inside;
        return inside;
    }

    static Field Shape(Field.Grid g, Spec s)
    {
        var size = s.Size;
        switch (s.Shape)
        {
            case "round": return Field.Of(g, Field.Disc(0, 0, size / 2));
            case "star":
            {
                var p = Enumerable.Range(0, 10).Select(i => (A: Math.PI / 2 + i * Math.PI / 5, R: size / 2 * (i % 2 == 0 ? 1.05 : 0.56))).Select(q => (q.R * Math.Cos(q.A), q.R * Math.Sin(q.A))).ToList();
                return Field.FromMask(g, i => Inside(p, g.Px(i % g.W), g.Py(i / g.W))).Soften(1.5);
            }
            case "heart":
            {
                var p = Enumerable.Range(0, 240).Select(i => 2 * Math.PI * i / 240).Select(t => (X: 16 * Math.Pow(Math.Sin(t), 3) / 32 * size,
                    Y: (13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t) + 2.5) / 32 * size)).ToList();
                return Field.FromMask(g, i => Inside(p, g.Px(i % g.W), g.Py(i / g.W)), 1.2);
            }
            case "snowflake":
            {
                double r = size / 2, arm = Math.Max(1.6, size * 0.028);
                return Field.Of(g, (x, y) =>
                {
                    double d = Math.Sqrt(x * x + y * y), v = r * 0.2 - d;
                    // One arm, turned to all six: the nearest one counts.
                    var a = Math.Atan2(y, x) - Math.PI / 2;
                    a -= Math.Round(a / (Math.PI / 3)) * (Math.PI / 3);
                    double u = d * Math.Cos(a), w = Math.Abs(d * Math.Sin(a));
                    v = Math.Max(v, Field.Bar(u, w, 0, 0, r - arm, 0, arm));
                    foreach (var (at, len) in new[] { (0.42, 0.2), (0.64, 0.24), (0.84, 0.13) })
                        v = Math.Max(v, Field.Bar(u, w, r * at, 0, r * (at + len * 0.5), r * len * 0.87, arm * 0.85));
                    return v;
                });
            }
            default:
            {
                var p = Points(s.Shape).Select(q => (q.X * size, q.Y * size)).ToList();
                return Field.FromMask(g, i => Inside(p, g.Px(i % g.W), g.Py(i / g.W))).Soften(s.Shape == "tree" ? 1.2 : 2);
            }
        }
    }

    public static Made Make(Spec s)
    {
        string name = (s.Name ?? "").Trim(), more = (s.Line2 ?? "").Trim();
        if (name.Length == 0) (name, more) = (more, "");
        if (s.Size is < 40 or > 200) throw new InvalidOperationException("An ornament is 40 to 200 mm.");
        var cell = Math.Max(0.12, Field.Grid.CellFor(s.Size));
        var g = Field.Grid.Around(-s.Size * 0.62, -s.Size * 0.55, s.Size * 0.62, s.Size * 0.55 + 12, cell, 2);
        var plate = Shape(g, s);
        const double edge = 2.6;

        // ---- the name, as big as fits ----
        double cap = 0, x0 = 0, y0 = 0;
        var (w1, h1) = name.Length > 0 ? TextMesh.Measure(name, 10, s.Font) : (0, 0);
        var (w2, h2) = more.Length > 0 ? TextMesh.Measure(more, 6, s.Font) : (0, 0);
        double tw = Math.Max(w1, w2), gap = h2 > 0 ? 3 : 0, th = h1 + gap + h2;       // at 10 mm letters
        if (tw > 0)
        {
            var flake = s.Shape == "snowflake";
            if (!flake)
                // From the middle outwards, so a shape with room everywhere gets its name in the middle.
                for (var n = 0; n <= 64; n++)
                {
                    var y = (n % 2 == 0 ? -1 : 1) * ((n + 1) / 2) * s.Size / 80;
                    // The box the words fill, each row as wide as it is.
                    bool Fits(double k)
                    {
                        for (var q = 0; q <= 8; q++)
                        {
                            double at = y + (q / 8.0 - 0.5) * th * k, half = (h2 > 0 && q / 8.0 * th < h2 ? w2 : w1) * k / 2;
                            for (var u = -4; u <= 4; u++) if (plate.At(half * u / 4, at) < edge + 1.2) return false;
                        }
                        return true;
                    }
                    double lo = 0, hi = 6;
                    if (!Fits(0.05)) continue;
                    for (var i = 0; i < 14; i++) { var m = (lo + hi) / 2; if (Fits(m)) lo = m; else hi = m; }
                    if (lo * 10 > cap + 0.05) (cap, y0) = (lo * 10, y);
                }
            else cap = Math.Min(Math.Min(10.0 * (s.Size * 0.94 - 8) / tw, 10.0 * s.Size * 0.3 / th), s.Size * 0.16);
            cap = Math.Min(cap, s.Size * 0.3);
            if (cap < 3) throw new InvalidOperationException("The name is too long for this shape. Make it bigger, shorten the name, or pick another shape.");
            // A snowflake has nothing to write on: the name gets a band of its own across the middle.
            if (flake) plate = plate.Join(Field.Of(g, Field.Rect(0, 0, tw * cap / 10 + 10, th * cap / 10 + 8, 4)));
        }

        // ---- the loop, on the highest point in the middle ----
        double top = plate.Bounds()!.Value.Y1;
        while (top > 0 && plate.At(0, top) < 0) top -= cell;
        var hole = Field.Of(g, Field.Disc(0, top + 2.4, 2.2));
        plate = plate.Join(Field.Of(g, (x, y) => Math.Max(4.6 - Math.Sqrt(x * x + (y - top - 2.4) * (y - top - 2.4)), Field.Bar(x, y, 0, top, 0, top - 2.5, 3.2)))).Cut(hole);

        // ---- what is raised on it ----
        var words = new bool[g.Count];
        void Write(string text, double size, double middle)
        {
            var (on, w, h) = TextMesh.Mask(text, size, s.Font, cell);
            int c0 = (int)Math.Round((x0 - g.X) / cell - w / 2.0), r0 = (int)Math.Round((middle - g.Y) / cell - h / 2.0);
            for (var r = 0; r < h; r++)
                for (var c = 0; c < w; c++)
                    if (on[r * w + c] && r + r0 >= 0 && r + r0 < g.H && c + c0 >= 0 && c + c0 < g.W) words[(r + r0) * g.W + c + c0] = true;
        }
        var kk = cap / 10;
        if (cap > 0)
        {
            Write(name, cap, y0 + (h2 + gap) * kk / 2);
            if (h2 > 0) Write(more, cap * 0.6, y0 - (h1 + gap) * kk / 2);
        }
        var raised = Field.FromMask(g, i => words[i], 0.6);
        if (s.Trim)
        {
            raised = raised.Join(plate.Band(0.7, 2.1));
            if (s.Shape is "tree" or "bell" or "star" or "round" or "heart")
            {
                // A few baubles where there is room for them, evenly spread and always in the same places.
                var spots = new List<(double X, double Y, double R)>();
                var step = s.Size / 7.5;
                for (var j = -5; j <= 5; j++)
                    for (var i = -5; i <= 5; i++)
                    {
                        double x = (i + (j & 1) * 0.5) * step, y = j * step * 0.87, r = s.Size * ((i + 2 * j) % 3 == 0 ? 0.022 : 0.015);
                        if (plate.At(x, y) < edge + r + 1 || raised.At(x, y) > -(r + 1.6)) continue;
                        if (cap > 0 && Math.Abs(x) < tw * kk / 2 + r + 1 && Math.Abs(y - y0) < th * kk / 2 + r + 1) continue;
                        spots.Add((x, y, r));
                    }
                if (spots.Count > 0) raised = raised.Join(Field.Of(g, (x, y) => spots.Max(p => p.R - Math.Sqrt((x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y)))));
            }
        }
        var size2 = plate.Bounds()!.Value;
        var parts = new List<GeneratedPart>
        {
            new("ornament", new Mesh().Raise(plate.Grow(-0.3), 0, 0.2).Raise(plate, 0.2, s.Thick)),
        };
        var over = new Mesh().Raise(raised.Keep(plate.Grow(-0.3)), s.Thick, s.Thick + s.Raise);
        if (over.Triangles > 0) parts.Add(new("name", over, 2));
        return new(parts, size2.X1 - size2.X0, size2.Y1 - size2.Y0, cap);
    }
}
