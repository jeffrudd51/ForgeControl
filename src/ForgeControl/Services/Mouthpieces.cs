namespace ForgeControl.Services;

/// <summary>
/// Mouthpieces for saxophones and brass, printed standing on the end that goes on the instrument. What has to fit (the
/// shank, the reed) is measured by the player; short test pieces in three sizes say which fits. Sizes in mm.
/// </summary>
public static class Mouthpieces
{
    // ---- saxophones --------------------------------------------------------------------------------------------

    /// <param name="Shank">The hole that goes on the neck's cork.</param>
    /// <param name="Reed">A reed's width at its tip.</param>
    /// <param name="Tip">How far the tip is from the reed.</param>
    /// <param name="Facing">How long the curve away from the reed is.</param>
    public sealed record Sax(string Tag, string Name, double Long, double Shank, double Reed, double Tip, double Facing);

    public static readonly Sax[] Saxes =
    [
        new("soprano", "Soprano sax", 70, 12.2, 13.2, 1.2, 19), new("alto", "Alto sax", 88, 16, 15.8, 1.6, 22),
        new("tenor", "Tenor sax", 97, 16.7, 16.8, 1.9, 24), new("bari", "Baritone sax", 112, 17.4, 18.2, 2.1, 28),
    ];

    /// <summary>The sound: how wide the chamber is, and how close the roof behind the tip comes to the reed.</summary>
    public static readonly (string Text, string Tag)[] Sounds = [("Even", "even"), ("Warm and dark", "warm"), ("Bright and loud", "bright")];

    /// <summary>How deep the hole for the neck goes, at its full width.</summary>
    public static double SaxBore(Sax s) => s.Long * 0.42;

    public static Mesh Make(Sax s, string sound, double cell = 0.32)
    {
        if (s.Shank is < 9 or > 22) throw new InvalidOperationException("The hole for the neck is 9 to 22 mm wide.");
        if (s.Reed is < 10 or > 24) throw new InvalidOperationException("A reed is 10 to 24 mm wide at its tip.");
        if (s.Tip is < 0.8 or > 4) throw new InvalidOperationException("The tip opening is 0.8 to 4 mm.");
        const double Rail = 1.1, TipRail = 1.1;
        double L = s.Long, bore = s.Shank / 2, body = bore + 4.2, table = -(bore + 1.7);
        double chamber = bore * (sound switch { "warm" => 0.95, "bright" => 0.74, _ => 0.85 });
        double beak = Math.Tan(24 * Math.PI / 180), roof = Math.Tan((sound switch { "warm" => 21, "bright" => 13, _ => 18 }) * Math.PI / 180);
        double deep = SaxBore(s), heel = L - s.Facing * 1.6, start = L - s.Facing * 3.1, curve = s.Reed * 1.15;

        // The reed is a little narrower at its thick end; the rails follow it.
        double Half(double z) => s.Reed / 2 - 0.018 * Math.Max(0, L - z);
        double Sag(double x) => curve - Math.Sqrt(Math.Max(0, curve * curve - x * x));
        // The face the reed lies on: flat, then curving away to the tip.
        double Face(double z) { var t = Math.Max(0, (z - (L - s.Facing)) / s.Facing); return table + s.Tip * t * t; }

        double Outside(double x, double y, double z)
        {
            double round = body - 0.02 * z - Math.Sqrt(x * x + y * y);
            // Beside the reed the front is as wide as the reed, not round.
            double front = z > start - 4 ? Math.Min(Half(z) + 0.2 - Math.Abs(x), Math.Min(y - table, 1 - y)) : -9;
            front = Math.Min(front, round + (z - start + 4) * 0.6);   // growing out of the round body, not a ledge
            double side = Half(L) + 0.2 + (L - z) * 0.16 - Math.Abs(x);
            double top = (Face(L) + 1.5 + (L - z) * beak - y) * 0.91;
            // Below the table the body is round again, over a short slope.
            double flat = y - Math.Min(Face(z), table) - Math.Max(0, Face(z) - table) + Math.Max(0, start - z) * 0.7;
            return Math.Min(Math.Min(Math.Max(round, front), side), Math.Min(Math.Min(top, flat), Math.Min(z, L - Sag(x) - z)));
        }
        double Hollow(double x, double y, double z)
        {
            double r = Math.Sqrt(x * x + y * y);
            // The neck's hole, opened at its mouth, closing to the chamber at 45 degrees so it prints without supports.
            double wide = z < 0.8 ? bore + 0.8 - z : z < deep ? bore : Math.Max(chamber, bore - (z - deep));
            double top = Math.Min((Face(L) + 0.35 + (L - TipRail - z) * roof - y) * 0.93, L - TipRail - Sag(x) - z);
            double tube = Math.Min(wide - r, z < deep ? 99 : Math.Max(top, (bore - (z - deep) - y) * 0.7));   // the low roof starts at 45 degrees too
            // The window under the reed, and the channel over it.
            double inside = Half(z) + 0.2 - Rail - Math.Abs(x);
            double window = Math.Min(Math.Min(inside, top), Math.Min(z - heel, (chamber - y) * 0.9));
            return Math.Max(tube, window);
        }
        return SolidShape.Make((x, y, z) => Math.Min(Outside(x, y, z), -Hollow(x, y, z)), (-body - 1, -body - 1, 0), (body + 1, body + 1, L), cell);
    }

    // ---- brass -------------------------------------------------------------------------------------------------

    /// <param name="Cup">Across the cup, inside the rim.</param>
    /// <param name="Shank">Outside, at the thin end that goes into the instrument.</param>
    /// <param name="Round">The cup's shape: less is more like a bowl, more is more like a funnel.</param>
    public sealed record Horn(string Tag, string Name, double Long, double Cup, double Rim, double Deep, double Throat, double Shank, double Round = 0.5);

    public static readonly Horn[] Horns =
    [
        new("trumpet", "Trumpet", 87, 16.3, 5.4, 10.5, 3.7, 9.7), new("cornet", "Cornet", 71, 16.3, 5.3, 12, 3.9, 8.9, 0.6),
        new("horn", "French horn", 65, 17.6, 3.9, 17, 4.6, 7.6, 0.9),
        new("trombone", "Trombone, small shank", 80, 25.2, 6.3, 22, 6.5, 11.2), new("trombonelarge", "Trombone or euphonium, large shank", 84, 26, 6.5, 25, 7.2, 12.5),
        new("tuba", "Tuba", 95, 32.5, 7.4, 36, 8.3, 13.3, 0.6),
    ];

    /// <summary>
    /// Sizes to start from, after what makers list for well-known mouthpieces: across the cup and the throat, or the tip
    /// opening and the length of its curve. The cup's depth and everything else is our own.
    /// </summary>
    public sealed record Size(string For, string Name, double Cup = 0, double Deep = 0, double Throat = 0, double Rim = 0, double Tip = 0, double Facing = 0);

    public static readonly Size[] Sizes =
    [
        new("soprano", "Classical, close tip (1.17 mm)", Tip: 1.17, Facing: 18), new("soprano", "Jazz, medium tip (1.50 mm)", Tip: 1.5, Facing: 19),
        new("alto", "Classical, close tip (1.55 mm)", Tip: 1.55, Facing: 24), new("alto", "All-round, medium tip (1.88 mm)", Tip: 1.88, Facing: 23), new("alto", "Jazz, open tip (2.10 mm)", Tip: 2.1, Facing: 23),
        new("tenor", "Classical, medium-close tip (1.90 mm)", Tip: 1.9, Facing: 23), new("tenor", "Jazz, open tip (2.50 mm)", Tip: 2.5, Facing: 25),
        new("bari", "Medium tip (2.18 mm)", Tip: 2.18, Facing: 26), new("bari", "Open tip (2.55 mm)", Tip: 2.55, Facing: 28), new("bari", "Very open tip (2.75 mm)", Tip: 2.75, Facing: 29),
        new("trumpet", "Starting out: small cup (16.1 mm)", 16.1, 11, 3.7, 5.4), new("trumpet", "All-round: medium cup (16.5 mm)", 16.45, 10.5, 3.65, 5.4),
        new("trumpet", "High notes: shallow cup (16.8 mm)", 16.75, 8.5, 3.65, 5.3), new("trumpet", "Orchestra: large cup (17 mm)", 17, 12, 3.65, 5.2),
        new("cornet", "All-round (16.5 mm)", 16.45, 12, 3.9, 5.3), new("cornet", "Dark and round: deep cup (16.5 mm)", 16.45, 14.5, 4, 5.3),
        new("horn", "Medium cup (17 mm)", 17.05, 17, 4.4, 4), new("horn", "Tighter throat, easier high notes (17 mm)", 17.05, 16, 3.9, 4), new("horn", "Large cup (17.8 mm)", 17.75, 18, 4.5, 3.8),
        new("trombone", "Medium cup (25.2 mm)", 25.2, 22, 6.5, 6.4), new("trombone", "Large cup (25.6 mm)", 25.55, 23, 6.7, 6.3),
        new("trombonelarge", "Medium cup (25.4 mm)", 25.4, 24, 7, 6.8), new("trombonelarge", "Large cup (25.8 mm)", 25.8, 25, 7.1, 6.6), new("trombonelarge", "Orchestra: extra large cup (26 mm)", 26, 26, 7.45, 6.5),
        new("tuba", "Smaller cup (31.9 mm)", 31.95, 34, 8.35, 7.4), new("tuba", "Medium cup (32.4 mm)", 32.4, 36, 8.3, 7.4), new("tuba", "Large cup (32.9 mm)", 32.9, 37, 8.2, 7.3),
    ];

    /// <summary>A shank gets this much wider for each mm up, on each side (1.41 degrees, the usual brass taper).</summary>
    const double Taper = 0.0246;

    public static Mesh Make(Horn h)
    {
        Check(h);
        const double step = 0.25;
        var n = (int)Math.Round(h.Long / step);
        double throat = h.Throat / 2, cup = h.Cup / 2, bottom = h.Long - h.Rim * 0.3 - h.Deep, straight = Math.Min(8, bottom * 0.15);
        double thin = h.Shank / 2 - 1.2;   // inside, at the thin end
        double Inside(double z)
        {
            if (z < bottom - straight) return throat + (Math.Max(thin, throat) - throat) * Math.Pow(1 - z / (bottom - straight), 0.9);
            if (z < bottom) return throat;
            var u = Math.Min(1, (z - bottom) / h.Deep);
            return throat + (cup - throat) * Math.Pow(Math.Sin(u * Math.PI / 2), h.Round * 1.15);
        }
        // Outside: the shank, and above it a stem that widens under the cup no faster than prints without supports.
        var need = new double[n + 1];
        double tapered = Math.Min(h.Long * 0.36, 32), outer = cup + h.Rim;
        for (var i = 0; i <= n; i++)
        {
            var z = i * step;
            need[i] = Math.Max(h.Shank / 2 + Taper * Math.Min(z, tapered), Inside(z) + (z <= tapered ? 1.15 : 1.8));
            if (z > h.Long - h.Rim * 0.6 - 5) need[i] = outer;
        }
        for (var i = n - 1; i >= 0; i--) need[i] = Math.Max(need[i], need[i + 1] - 0.85 * step);
        // Rounded off, but not where it has to fit or where the rim is.
        var soft = (double[])need.Clone();
        for (var pass = 0; pass < 60; pass++)
        {
            var was = (double[])soft.Clone();
            for (var i = 1; i < n; i++) if (i * step > tapered && i * step < h.Long - h.Rim) soft[i] = Math.Max((was[i - 1] + was[i] * 2 + was[i + 1]) / 4, Inside(i * step) + 1.8);
        }

        // Once round the wall: up the outside, over the round rim, and down the inside.
        var wall = new List<(double R, double Z)>();
        double rimLow = h.Long - h.Rim * 0.42;
        for (var i = 0; i <= n && i * step < rimLow; i++) wall.Add((soft[i], i * step));
        for (var a = 0; a <= 24; a++)
        {
            var t = Math.PI * a / 24;
            wall.Add((cup + h.Rim / 2 + h.Rim / 2 * Math.Cos(t), rimLow + (h.Long - rimLow) * Math.Pow(Math.Sin(t), 0.8)));
        }
        for (var i = n; i >= 0; i--) if (i * step < rimLow) wall.Add((Math.Min(Inside(i * step), cup), i * step));
        return Turn(wall);
    }

    static void Check(Horn h)
    {
        if (h.Shank is < 6 or > 18) throw new InvalidOperationException("The shank is 6 to 18 mm wide at its thin end.");
        if (h.Cup is < 12 or > 40) throw new InvalidOperationException("The cup is 12 to 40 mm wide.");
        if (h.Throat < 2.5 || h.Throat > h.Shank - 2.2) throw new InvalidOperationException("The throat is at least 2.5 mm, and at least 2.2 mm less than the shank.");
        if (h.Deep < h.Cup * 0.4 || h.Deep > h.Long * 0.55) throw new InvalidOperationException("The cup's depth doesn't suit its width and the mouthpiece's length.");
    }

    /// <summary>A closed outline (counterclockwise: up the outside, down the inside) turned round the Z axis.</summary>
    static Mesh Turn(List<(double R, double Z)> wall)
    {
        const int n = 160;
        var m = new Mesh();
        (double, double, double) P((double R, double Z) p, int i) { var a = 2 * Math.PI * (i % n) / n; return (p.R * Math.Cos(a), p.R * Math.Sin(a), p.Z); }
        for (var k = 0; k < wall.Count; k++)
        {
            var (a, b) = (wall[k], wall[(k + 1) % wall.Count]);
            for (var i = 0; i < n; i++) m.Triangle(P(a, i), P(a, i + 1), P(b, i + 1)).Triangle(P(a, i), P(b, i + 1), P(b, i));
        }
        return m;
    }

    // ---- which size fits ----------------------------------------------------------------------------------------

    /// <summary>How much the three test pieces differ.</summary>
    public const double TestStep = 0.2;

    /// <summary>Three short ends, 0.2 mm under, at, and 0.2 mm over the size given, with one, two and three marks.</summary>
    public static List<GeneratedPart> Test(double shank, bool brass)
    {
        var list = new List<GeneratedPart>();
        for (var k = 0; k < 3; k++)
        {
            double size = shank + (k - 1) * TestStep, high = brass ? 24 : 14;
            var ring = brass
                ? new Mesh().Radial(160, [0, high, high, high + 4], (_, j) => j < 2 ? size / 2 + (j == 0 ? 0 : Taper * high) : size / 2 + Taper * high + 2, [0, high + 4], (_, _) => size / 2 - 1.2)
                : new Mesh().Radial(160, [0, high], (_, _) => size / 2 + 3, [0, 0.8, high], (_, j) => size / 2 + (j == 0 ? 0.8 : 0));
            var at = size / 2 + (brass ? Taper * high + 2 : 3);
            for (var d = 0; d <= k; d++)
            {
                var a = (d - k / 2.0) * 0.32 - Math.PI / 2;
                ring.Merge(new Mesh().Radial(24, brass ? [high + 1, high + 4] : [0, high], (_, _) => 0.9).Shifted(at * Math.Cos(a), at * Math.Sin(a)));
            }
            list.Add(new($"test {k + 1}", ring.Shifted(k * (at * 2 + 8), 0), 1, $"test {k + 1}"));
        }
        return list;
    }
}
