namespace ForgeControl.Services;

/// <summary>
/// Vases, and planters with holes in the bottom and a tray to stand in. The sides never lean out more than 45°, and
/// never close in faster than that, so they print without supports.
/// </summary>
public static class Vases
{
    public static readonly (string Text, string Tag)[] Looks =
        [("Spiral ribs", "twist"), ("Straight ribs", "ribs"), ("Facets", "facets"), ("Twisted facets", "crystal"), ("Waves", "waves"), ("Smooth", "smooth")];
    public static readonly (string Text, string Tag)[] Outlines =
        [("Belly", "belly"), ("Wider at the top", "flare"), ("Tulip", "tulip"), ("Straight", "straight")];

    /// <param name="Wide">Across the widest part.</param>
    /// <param name="Planter">With drain holes, a rim and a tray under it.</param>
    /// <param name="Thin">Solid, for the slicer to print as one continuous wall without a seam.</param>
    public sealed record Spec(string Look = "twist", string Outline = "belly", double Wide = 100, double High = 160, bool Planter = false, bool Thin = false);

    /// <summary>Four lines of a 0.4 mm nozzle: solid, with no gap between them for the slicer to fill bit by bit.</summary>
    const double Wall = 1.75;

    public static List<GeneratedPart> Make(Spec s)
    {
        if (s.Wide is < 40 or > 230) throw new InvalidOperationException("Width is 40 to 230 mm.");
        if (s.High is < 30 or > 250) throw new InvalidOperationException("Height is 30 to 250 mm.");
        const int n = 480;
        var rows = Math.Clamp((int)(s.High / 1.0), 40, 250);
        var z = Enumerable.Range(0, rows + 1).Select(i => s.High * i / rows).ToArray();
        var body = z.Select(h => s.Wide / 2 * Profile(s.Outline, h / s.High)).ToArray();
        // A tall narrow vase follows the profile easily; a low wide one has to be held to 45°.
        for (var j = 1; j < body.Length; j++) body[j] = Math.Clamp(body[j], body[j - 1] - (z[j] - z[j - 1]) * 0.8, body[j - 1] + (z[j] - z[j - 1]) * 0.8);

        double Outer(double a, int j) => body[j] * (1 - Pattern(s, a, z[j], body[j]));
        // The inside is the outside moved in square to the wall, not toward the middle: toward the middle the wall would be
        // thinner on the side of every rib, and the slicer would stop and start there on every layer.
        double Inner(double a, int j)
        {
            double at = Outer(a, j), least = at - Wall, step = 2 * Math.PI / n / 2, reach = Wall / Math.Max(4, at * 0.8);
            for (var d = -reach; d <= reach; d += step)
            {
                double r = Outer(a + d, j), side = r * Math.Sin(d);
                if (Math.Abs(side) < Wall) least = Math.Min(least, r * Math.Cos(d) - Math.Sqrt(Wall * Wall - side * side));
            }
            return least;
        }
        if (s.Thin && !s.Planter) return new() { new("vase", new Mesh().Radial(n, z, Outer)) };

        const double floor = 2.4;
        if (!s.Planter)
        {
            var zi = new[] { floor }.Concat(z.Where(h => h > floor + 0.2)).ToArray();
            var first = z.Length - (zi.Length - 1);
            return new() { new("vase", new Mesh().Radial(n, z, Outer, zi, (a, k) => Inner(a, Math.Max(0, first + k - 1)))) };
        }

        // A ring for the side and a plate with holes for the bottom, one inside the other, so they print as one.
        var pot = new Mesh().Radial(n, z, Outer, z, Inner);
        double r = body[0] * (1 - Deepest(s)) - 0.8;
        var holes = new List<List<(double X, double Y)>> { Solids.Circle(0, 0, 3.5, 32) };
        if (r > 18) for (var i = 0; i < 6; i++) holes.Add(Solids.Circle(r * 0.55 * Math.Cos(i * Math.PI / 3), r * 0.55 * Math.Sin(i * Math.PI / 3), 3.5, 32));
        pot.Upright(Solids.Circle(0, 0, r, 120), holes, 0, 3);

        // The tray: the pot's bottom stands in it on three ribs, so the holes stay open.
        double inR = body[0] + 5, high = 14;
        var tray = new Mesh().Radial(160, [0, 1, high], (_, j) => inR + Wall - 1 + (j == 0 ? 0 : j == 1 ? 1 : 4), [2, high], (_, j) => inR + (j == 0 ? 0 : 3));
        for (var i = 0; i < 3; i++)
        {
            var a = i * 2 * Math.PI / 3 + 0.3;
            var rib = Field.Grid.Around(-inR, -inR, inR, inR, 0.4);
            tray.Raise(Field.Of(rib, (x, y) => Field.Bar(x, y, r * 0.25 * Math.Cos(a), r * 0.25 * Math.Sin(a), (inR - 2) * Math.Cos(a), (inR - 2) * Math.Sin(a), 1.2)), 1.8, 4.5);
        }
        return new() { new("planter", pot, 1, "planter"), new("tray", tray.Shifted(s.Wide / 2 + inR + 12, 0), 1, "tray") };
    }

    /// <summary>The width at a height (0 at the bottom, 1 at the top), as a share of the widest.</summary>
    static double Profile(string outline, double t) => outline switch
    {
        "flare" => 0.62 + 0.38 * t * t * (3 - 2 * t),
        "tulip" => 0.60 + 0.40 * Math.Sin(Math.PI * Math.Min(1, t * 1.12) * 0.62) / Math.Sin(Math.PI * 0.5) - 0.10 * Math.Pow(t, 6),
        "straight" => 0.96 + 0.04 * t,
        // A foot, a belly at two fifths, a neck, and a lip that opens again.
        _ => 0.60 + 0.40 * Math.Pow(Math.Sin(Math.PI * Math.Pow(Math.Min(t / 0.86, 1), 0.72)), 1.3) + 0.12 * Math.Pow(Math.Max(0, (t - 0.80) / 0.20), 2),
    };

    /// <summary>The most a look takes off the width.</summary>
    static double Deepest(Spec s) => s.Look switch { "smooth" => 0, "waves" => 0.07, "facets" or "crystal" => 0.08, _ => 0.07 };

    /// <summary>How much the look takes off the width here.</summary>
    static double Pattern(Spec s, double a, double z, double r)
    {
        var t = z / s.High;
        // Ribs about 11 mm wide, whatever the size, and always a whole number of them.
        var ribs = Math.Max(10, (int)Math.Round(s.Wide * Math.PI / 11));
        switch (s.Look)
        {
            case "smooth": return 0;
            case "ribs": return Math.Min(0.07, 2.6 / r) * (1 - Math.Abs(Math.Sin(ribs * a / 2)));
            case "twist": return Math.Min(0.07, 2.6 / r) * (1 - Math.Abs(Math.Sin(ribs * (a + Turn(s, 1.1) * t) / 2)));
            case "waves": return 0.035 * (1 - Math.Sin(5 * a + 3.5 * Math.PI * t) * Math.Sin(Math.PI * Math.Min(1, 0.15 + t)));
            default:
                // A flat between corners: the corner's radius is 1, the middle of the flat is nearer.
                const int sides = 9;
                var at = a + (s.Look == "crystal" ? Turn(s, 0.9) * t : 0);
                var in1 = ((at % (2 * Math.PI / sides)) + 2 * Math.PI / sides) % (2 * Math.PI / sides) - Math.PI / sides;
                return 1 - Math.Cos(Math.PI / sides) / Math.Cos(in1);
        }
    }

    /// <summary>The turn from bottom to top, in radians: less on a low wide one, so the ribs don't lean over too far.</summary>
    static double Turn(Spec s, double most) => Math.Min(most, 0.7 * s.High / (s.Wide / 2));

    /// <summary>One continuous wall, rising as it goes round.</summary>
    public static void SpiralProcess(System.Text.Json.Nodes.JsonObject p)
    {
        foreach (var (key, value) in new[] { ("spiral_mode", "1"), ("spiral_mode_smooth", "1"), ("wall_loops", "1"), ("top_shell_layers", "0"), ("bottom_shell_layers", "4"),
                     ("sparse_infill_density", "0%"), ("enable_support", "0"), ("detect_thin_wall", "0"), ("overhang_reverse", "0"), ("timelapse_type", "0"),
                     ("ensure_vertical_shell_thickness", "none"), ("outer_wall_line_width", "0.6") })
            Generators.Set(p, key, value);
    }
}
