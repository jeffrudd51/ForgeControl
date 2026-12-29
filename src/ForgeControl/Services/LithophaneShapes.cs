namespace ForgeControl.Services;

/// <summary>
/// Lithophanes that aren't a flat panel: a curved one that stands by itself, a lamp shade with the photo all the way
/// round, a ball, a column or a box with up to four photos round it, and a heart or a round one to hang up. The photo is cut to fill the shape, from its middle. Sizes in mm.
/// </summary>
public static class LithophaneShapes
{
    public static readonly (string Text, string Tag)[] Choices =
        [("Flat panel", "flat"), ("Curved panel", "curved"), ("Lamp shade", "lamp"), ("Ball lamp", "ball"), ("Column", "column"), ("Six-sided column", "six"),
         ("Box", "box"), ("Heart to hang up", "heart"), ("Round to hang up", "round")];

    /// <summary>Lit from inside, with a base, and room for more photos than one.</summary>
    public static bool Holds(string? shape) => shape is "ball" or "column" or "six" or "box";

    /// <param name="Wide">The panel's width along its curve, the lamp's width across, or the hanging one's width.</param>
    /// <param name="High">The lamp's height (the others follow from the photo or the shape).</param>
    /// <param name="More">More photos to put round it with the first, for the shapes that <see cref="Holds"/> them.</param>
    public sealed record Spec(string Shape, double Wide, double High, double Thin, double Thick, bool Base = true, int Turn = 0, IReadOnlyList<string>? More = null);

    const double Border = 3;

    public static List<GeneratedPart> Make(string photo, Spec s)
    {
        if (s.Thin < 0.4 || s.Thick > 8) throw new InvalidOperationException("The thin side is at least 0.4 mm, and the thick side at most 8 mm.");
        if (s.Thick <= s.Thin) throw new InvalidOperationException("The thick side must be more than the thin side.");
        return Holds(s.Shape) ? Round([.. (s.More ?? []).Prepend(photo).Select(f => Lithophane.LoadTurned(f, s.Turn))], s) : Make(Lithophane.LoadTurned(photo, s.Turn), s);
    }

    internal static List<GeneratedPart> Make(Lithophane.Picture pic, Spec s) => s.Shape switch
    {
        "curved" => Curved(pic, s),
        "lamp" => Lamp(pic, s),
        "heart" or "round" => Hanging(pic, s),
        _ when Holds(s.Shape) => Round([pic], s),
        _ => throw new InvalidOperationException("Pick a shape."),
    };

    /// <summary>The middle of the photo, cut to this shape (wide over high).</summary>
    internal static Lithophane.Picture Cover(Lithophane.Picture p, double shape)
    {
        int w = p.Width, h = p.Height;
        if ((double)w / h > shape) w = Math.Max(1, (int)Math.Round(h * shape)); else h = Math.Max(1, (int)Math.Round(w / shape));
        int x0 = (p.Width - w) / 2, y0 = (p.Height - h) / 2;
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++) Buffer.BlockCopy(p.Pixels, ((y + y0) * p.Width + x0) * 4, px, y * w * 4, w * 4);
        return new(px, w, h);
    }

    /// <summary>How tall a curved panel this wide is, with the photo's own shape.</summary>
    public static double CurvedHigh(double wide, int w, int h) => w <= 0 ? wide : Math.Clamp(wide * h / w, 40, 240);

    /// <summary>
    /// A quarter of a tube: it stands on the bed and on a shelf without feet. The picture is on the outside, and each
    /// point's thickness goes straight out from the middle of the curve.
    /// </summary>
    static List<GeneratedPart> Curved(Lithophane.Picture pic, Spec s)
    {
        double wide = Math.Clamp(s.Wide, 40, 300), high = CurvedHigh(wide, pic.Width, pic.Height), radius = wide / (Math.PI / 2);
        pic = Cover(pic, wide / high);
        int n = (int)Math.Ceiling(wide / 0.5), rows = (int)Math.Ceiling(high / 0.5);
        var cells = Lithophane.Fit(pic, n, rows);
        double T(int i, int j)
        {
            double u = (double)i / n, v = (double)j / rows;
            var frame = u * wide < Border || (1 - u) * wide < Border || v * high < Border || (1 - v) * high < Border;
            return frame ? s.Thick : Lithophane.Thickness(cells, u, v, s.Thin, s.Thick);
        }
        // Seen from the front (-Y), left to right.
        (double, double, double) P(int i, int j, bool front)
        {
            var a = -Math.PI * 0.75 + Math.PI / 2 * i / n;
            var r = front ? radius + T(i, j) : radius;
            return (r * Math.Cos(a), r * Math.Sin(a), high * j / rows);
        }
        var m = new Mesh();
        for (var j = 0; j < rows; j++)
            for (var i = 0; i < n; i++)
            {
                Quad(m, P(i, j, true), P(i + 1, j, true), P(i + 1, j + 1, true), P(i, j + 1, true));
                Quad(m, P(i + 1, j, false), P(i, j, false), P(i, j + 1, false), P(i + 1, j + 1, false));
            }
        for (var i = 0; i < n; i++)
        {
            Quad(m, P(i, 0, false), P(i + 1, 0, false), P(i + 1, 0, true), P(i, 0, true));
            Quad(m, P(i, rows, true), P(i + 1, rows, true), P(i + 1, rows, false), P(i, rows, false));
        }
        for (var j = 0; j < rows; j++)
        {
            Quad(m, P(0, j, false), P(0, j, true), P(0, j + 1, true), P(0, j + 1, false));
            Quad(m, P(n, j, true), P(n, j, false), P(n, j + 1, false), P(n, j + 1, true));
        }
        return [new("lithophane", m)];
    }

    static void Quad(Mesh m, (double, double, double) a, (double, double, double) b, (double, double, double) c, (double, double, double) d) =>
        m.Triangle(a, b, c).Triangle(a, c, d);

    /// <summary>The photo wrapped round a tube with a full-thickness ring at both ends, and a base it stands in.</summary>
    static List<GeneratedPart> Lamp(Lithophane.Picture pic, Spec s)
    {
        if (s.Wide is < 50 or > 200) throw new InvalidOperationException("A lamp shade is 50 to 200 mm across.");
        if (s.High is < 40 or > 240) throw new InvalidOperationException("A lamp shade is 40 to 240 mm high.");
        double inside = s.Wide / 2 - s.Thick, round = 2 * Math.PI * (inside + s.Thick / 2);
        pic = Cover(pic, round / s.High);
        int n = (int)Math.Ceiling(round / 0.5), rows = (int)Math.Ceiling(s.High / 0.5);
        var cells = Lithophane.Fit(pic, n, rows);
        var z = Enumerable.Range(0, rows + 1).Select(j => s.High * j / rows).ToArray();
        var m = new Mesh().Radial(n, z, (a, j) =>
        {
            if (z[j] < Border || z[j] > s.High - Border) return inside + s.Thick;
            var u = (a / (2 * Math.PI) + 0.25) % 1;       // the photo's middle faces the front
            return inside + Lithophane.Thickness(cells, u, z[j] / s.High, s.Thin, s.Thick);
        }, z, (_, _) => inside);
        var parts = new List<GeneratedPart> { new("lamp shade", m) };
        if (s.Base) parts.Add(Stand(inside, s.Wide / 2, 0, s.Wide));
        return parts;
    }

    /// <summary>A plate with a ring the lamp stands round, open in the middle for a lamp's cable or to press a light in.</summary>
    static GeneratedPart Stand(double inside, double outside, int sides, double wide)
    {
        double r = inside - 0.3, out2 = outside + 3, open = Math.Min(20, inside * 0.55);
        var stand = new Mesh().Radial(192, [0, 0.6, 3], (a, j) => (out2 - (j == 0 ? 0.6 : 0)) * Corner(a, sides), [0, 3], (_, _) => open)
            .Merge(new Mesh().Radial(192, [2.9, 7.4, 8], (a, j) => (r - (j == 2 ? 0.6 : 0)) * Corner(a, sides), [2.9, 8], (a, _) => (r - 2.4) * Corner(a, sides)));
        return new("base", stand.Shifted(wide * (sides == 0 ? 1 : 1.2) + 14, 0), 1, "base");
    }

    /// <summary>How much further out a shape with flat sides is at an angle than at the middle of a side; one side faces the front. 0 sides: a circle.</summary>
    static double Corner(double a, int sides) => sides == 0 ? 1 : 1 / Math.Cos(OffSide(a, sides));
    static double OffSide(double a, int sides) { var one = 2 * Math.PI / sides; return Math.IEEERemainder(a + Math.PI / 2, one); }

    /// <summary>
    /// A ball, a column or a box with the photos round it, thickest at its frames. A box and a six-sided column have one photo
    /// to a side; the round ones are shared out so each photo keeps as much of itself as it can. They go round in turn.
    /// </summary>
    internal static List<GeneratedPart> Round(IReadOnlyList<Lithophane.Picture> photos, Spec s)
    {
        if (photos.Count > 4) throw new InvalidOperationException("It takes up to four photos.");
        if (s.Wide is < 50 or > 200) throw new InvalidOperationException("It is 50 to 200 mm across.");
        var ball = s.Shape == "ball";
        if (!ball && s.High is < 40 or > 240) throw new InvalidOperationException("It is 40 to 240 mm high.");
        var sides = s.Shape switch { "box" => 4, "six" => 6, _ => 0 };
        double inside = s.Wide / 2 - s.Thick, middle = inside + s.Thick / 2;
        // The ball stands on the cut where its side leans out no more than prints without supports, and its photos end
        // below the top, which is nearly flat.
        double low = -0.82, crown = 1.13;
        double tall = ball ? middle * (crown - low) : s.High, round = sides == 0 ? 2 * Math.PI * middle : 2 * sides * Math.Tan(Math.PI / sides) * middle;

        // How many go round, and how many up.
        var shape = photos.Average(p => Math.Log((double)p.Width / p.Height));
        var (across, up) = (from a in sides > 0 ? [sides] : new[] { 2, 3, 4 }
                            from b in ball ? new[] { 1 } : [1, 2, 3]
                            where a * b >= photos.Count
                            orderby Math.Abs(Math.Log(round / a / (tall / b)) - shape) + (a % photos.Count == 0 || b % photos.Count == 0 ? 0 : 0.4)
                            select (a, b)).First();
        double wide = round / across, high = tall / up;
        int cols = (int)Math.Ceiling(wide / 0.45), rows = (int)Math.Ceiling(high / 0.45);
        var cells = photos.Select(p => Lithophane.Fit(Cover(p, wide / high), cols, rows)).ToArray();

        // The thickness at an angle round and a height up it (0 to 1); the photos meet in a thin line, and in the corners of a box.
        double T(double a, double v)
        {
            double at = (a / (2 * Math.PI) + 0.25 + 0.5 / across) % 1 * across, x = at - Math.Floor(at), line = sides > 0 ? Border : 0.8;
            if (sides > 0) x = 0.5 + Math.Tan(OffSide(a, sides)) / Math.Tan(Math.PI / sides) / 2;
            double y = Math.Clamp(v, 0, 1 - 1e-9) * up, z = y - Math.Floor(y);
            if (Math.Min(x, 1 - x) * wide < line || Math.Min(z, 1 - z) * high < 0.8 || Math.Min(v, 1 - v) * tall < (ball ? 1.5 : Border)) return s.Thick;
            return Lithophane.Thickness(cells[((int)at % across + (up - 1 - (int)y)) % photos.Count], x, z, s.Thin, s.Thick);
        }

        var n = (int)Math.Ceiling(round / 0.5 / 24) * 24;   // a point at every corner
        if (!ball)
        {
            var z = Enumerable.Range(0, (int)Math.Ceiling(s.High / 0.5) + 1).ToArray();
            var heights = z.Select(j => s.High * j / (z.Length - 1)).ToArray();
            var tube = new Mesh().Radial(n, heights, (a, j) => (inside + T(a, heights[j] / s.High)) * Corner(a, sides), heights, (a, _) => inside * Corner(a, sides));
            var parts = new List<GeneratedPart> { new(s.Shape == "box" ? "box" : "column", tube) };
            if (s.Base) parts.Add(Stand(inside, s.Wide / 2, sides, s.Wide));
            return parts;
        }

        // The ball: both faces from the cut to the pole.
        double floor = inside * Math.Sin(low), outer0 = Math.Asin(floor / (inside + s.Thick));
        var turns = (int)Math.Ceiling(inside * (Math.PI / 2 - low) / 0.5);
        (double, double, double) P(int i, int j, bool front)
        {
            double a = 2 * Math.PI * (i % n) / n, from = front ? outer0 : low, lat = from + (Math.PI / 2 - from) * j / turns, r = inside;
            if (front)
            {
                r += j == 0 ? s.Thick : lat > crown ? s.Thick : T(a, (lat - low) / (crown - low));
                // The top is one even skin: thin enough to glow, thick enough to close over.
                if (lat > crown) r = inside + Math.Max(Math.Min(2, s.Thick), s.Thick - (lat - crown) * inside * 0.5);
            }
            return (r * Math.Cos(lat) * Math.Cos(a), r * Math.Cos(lat) * Math.Sin(a), r * Math.Sin(lat) - floor);
        }
        var m = new Mesh();
        for (var i = 0; i < n; i++)
        {
            Quad(m, P(i, 0, false), P(i + 1, 0, false), P(i + 1, 0, true), P(i, 0, true));
            for (var j = 0; j < turns - 1; j++)
            {
                Quad(m, P(i, j, true), P(i + 1, j, true), P(i + 1, j + 1, true), P(i, j + 1, true));
                Quad(m, P(i + 1, j, false), P(i, j, false), P(i, j + 1, false), P(i + 1, j + 1, false));
            }
            var (o, k) = (P(0, turns, true), P(0, turns, false));
            m.Triangle(P(i, turns - 1, true), P(i + 1, turns - 1, true), (0, 0, o.Item3));
            m.Triangle(P(i + 1, turns - 1, false), P(i, turns - 1, false), (0, 0, k.Item3));
        }
        List<GeneratedPart> made = [new("ball", m)];
        if (s.Base) made.Add(Stand(inside * Math.Cos(low), (inside + s.Thick) * Math.Cos(outer0), 0, s.Wide));
        return made;
    }

    /// <summary>
    /// A heart or a circle, lying down with the photo up. Built from the middle out, so its edge is a smooth line
    /// however fine the photo's own cells are.
    /// </summary>
    static List<GeneratedPart> Hanging(Lithophane.Picture pic, Spec s)
    {
        if (s.Wide is < 40 or > 230) throw new InvalidOperationException("It is 40 to 230 mm wide.");
        const int n = 1440;
        var rim = new double[n];
        double half = s.Wide / 2, up = half, down = half;
        if (s.Shape == "round") Array.Fill(rim, half);
        else
        {
            // The heart's own curve, measured at every angle from a point its whole edge can be seen from.
            var p = Enumerable.Range(0, 2000).Select(i => 2 * Math.PI * i / 2000).Select(t => (X: 16 * Math.Pow(Math.Sin(t), 3) / 16 * half,
                Y: (13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t)) / 16 * half)).ToList();
            (up, down) = (p.Max(v => v.Y), -p.Min(v => v.Y));
            for (var i = 0; i < n; i++)
            {
                double a = 2 * Math.PI * i / n, dx = Math.Cos(a), dy = Math.Sin(a);
                for (var k = 0; k < p.Count; k++)
                {
                    var (q, w) = (p[k], p[(k + 1) % p.Count]);
                    double ex = w.X - q.X, ey = w.Y - q.Y, det = dx * ey - dy * ex;
                    if (Math.Abs(det) < 1e-12) continue;
                    double t = (q.X * ey - q.Y * ex) / det, along = (q.X * dy - q.Y * dx) / det;
                    if (t > 0 && along is >= -1e-9 and <= 1 + 1e-9) rim[i] = Math.Max(rim[i], t);
                }
            }
        }
        double high = up + down;
        pic = Cover(pic, s.Wide / high);
        var cells = Lithophane.Fit(pic, (int)Math.Ceiling(s.Wide / 0.4), (int)Math.Ceiling(high / 0.4));
        var rings = (int)Math.Ceiling(half / 0.45);
        (double, double, double) P(int i, double r, double z) { var a = 2 * Math.PI * (i % n) / n; return (r * Math.Cos(a), r * Math.Sin(a), z); }
        double Up(int i, double r)
        {
            var (x, y, _) = P(i, r, 0);
            return Lithophane.Thickness(cells, (x + half) / s.Wide, (y + down) / high, s.Thin, s.Thick);
        }
        double In(int i) => rim[i % n] - Border;
        var m = new Mesh();
        var middle = Up(0, 0);
        for (var i = 0; i < n; i++)
        {
            var k = i + 1;
            m.Triangle((0, 0, 0), P(k, rim[k % n], 0), P(i, rim[i], 0));
            double a = In(i) / rings, b = In(k) / rings;
            m.Triangle((0, 0, middle), P(i, a, Up(i, a)), P(k, b, Up(k, b)));
            for (var j = 1; j < rings; j++)
                Quad(m, P(i, a * j, Up(i, a * j)), P(i, a * (j + 1), Up(i, a * (j + 1))), P(k, b * (j + 1), Up(k, b * (j + 1))), P(k, b * j, Up(k, b * j)));
            // The border: up its inside, across its top and down its outside.
            Quad(m, P(i, In(i), Up(i, In(i))), P(i, In(i), s.Thick), P(k, In(k), s.Thick), P(k, In(k), Up(k, In(k))));
            Quad(m, P(i, In(i), s.Thick), P(i, rim[i], s.Thick), P(k, rim[k % n], s.Thick), P(k, In(k), s.Thick));
            Quad(m, P(i, rim[i], s.Thick), P(i, rim[i], 0), P(k, rim[k % n], 0), P(k, rim[k % n], s.Thick));
        }
        // The loop stands on the edge at the top. In a heart that is the dip: it goes up until its hole is clear of both sides.
        double top = rim[n / 4], ring = top + 2.6;
        while (Enumerable.Range(0, n).Any(i => { var (x, y, _) = P(i, rim[i], 0); return x * x + (y - ring) * (y - ring) < 2.55 * 2.55; })) ring += 0.1;
        var g = Field.Grid.Around(-6, top - 4, 6, ring + 6, 0.1, 1);
        m.Raise(Field.Of(g, (x, y) => Math.Max(5 - Math.Sqrt(x * x + (y - ring) * (y - ring)), Field.Bar(x, y, 0, ring, 0, top + 0.1, 2.6)))
            .Cut(Field.Of(g, Field.Disc(0, ring, 2.4))), 0, s.Thick);
        return [new("lithophane", m)];
    }
}
