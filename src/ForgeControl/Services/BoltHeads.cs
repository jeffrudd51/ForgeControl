namespace ForgeControl.Services;

/// <summary>More bolt heads and nuts for <see cref="Mechanical.Fasteners"/>: all print head down, without supports.</summary>
public static partial class Mechanical
{
    public static readonly (string Text, string Tag)[] Heads =
        [("Hex", "hex"), ("Socket (hex key)", "socket"), ("Countersunk (hex key)", "flat"), ("Button (hex key)", "button"), ("Thumb screw", "thumb")];
    public static readonly (string Text, string Tag)[] NutKinds =
        [("Hex", "hex"), ("Hex with a flange", "flange"), ("Thumb nut", "thumb"), ("Wing nut", "wing"), ("Square", "square")];

    /// <summary>The hex key each size takes: in a socket head, and in the flatter countersunk and button heads (ISO 4762, 10642, 7380).</summary>
    static readonly Dictionary<string, (double Socket, double Flat)> Keys = new()
    {
        ["M3"] = (2.5, 2), ["M4"] = (3, 2.5), ["M5"] = (4, 3), ["M6"] = (5, 4), ["M8"] = (6, 5), ["M10"] = (8, 6), ["M12"] = (10, 8), ["M16"] = (14, 10), ["M20"] = (17, 12),
    };

    /// <summary>The hex key a bolt takes, or 0 for a head you turn with a wrench or your fingers.</summary>
    public static double KeyFor(string size, string head) => head switch { "socket" => Keys[size].Socket, "flat" or "button" => Keys[size].Flat, _ => 0 };

    /// <summary>How thick and wide a head is.</summary>
    public static (double High, double Wide) HeadOf(Metric s, string head) => head switch
    {
        "socket" => (s.D, s.D * 1.5 + 1),
        "flat" => (s.D * 0.5 + 0.4, s.D * 2),
        "button" => (Math.Max(1.6, s.D * 0.55), s.D * 1.85),
        "thumb" => (Math.Max(4, s.D * 0.9), Math.Max(12, s.D * 2.6)),
        _ => (s.HeadHigh, s.Across),
    };

    /// <summary>A grip your fingers can turn: a round with <paramref name="n"/> soft hollows in it.</summary>
    static double Grip(double a, double r, int n) => r * (1 - 0.055 * (1 - Math.Cos(n * a)));

    /// <summary>A bolt with this head. A countersunk one's length is all of it, as they are sold; the others' is under the head.</summary>
    public static Mesh Bolt(Metric s, double length, double play, string head)
    {
        if (head == "hex") return Bolt(s, length, play);
        var (k, wide) = HeadOf(s, head);
        var shank = head == "flat" ? length - k : length;
        if (shank < s.D || length > 200) throw new InvalidOperationException($"This {s.Name} bolt is {Math.Ceiling(head == "flat" ? s.D + k : s.D):0} to 200 mm long.");
        // Built head up, so the hex key's hole is a cup's inside; turned over at the end. A half turn keeps the thread's hand.
        double R = s.D / 2 - play, depth = IsoDepth * s.Pitch, total = shank + k, r = wide / 2, key = KeyFor(s.Name, head);
        var shaft = Span(0, shank, s.Pitch / 12).ToArray();
        double[] top = head switch
        {
            "flat" => [shank, total - 0.4, total],
            "button" => [shank, shank + k * 0.15, .. Enumerable.Range(1, 8).Select(i => shank + k * (0.15 + 0.85 * i / 8))],
            _ => [shank, shank + 0.4, total - 0.6, total],
        };
        double At(double angle, double z, int row)
        {
            var up = (z - shank) / k;
            return head switch
            {
                "flat" => z > total - 0.41 ? r : R + (r - R) * (z - shank) / (k - 0.4),
                // Its face lies on the bed, so the dome is gentle and ends in a flat wide enough to hold on.
                "button" => up <= 0.15 ? r : r * Math.Sqrt(1 - 0.42 * Math.Pow((up - 0.15) / 0.85, 2)),
                "thumb" => Grip(angle, r, 12) - (row == 0 || row == top.Length - 1 ? 0.4 : 0),
                _ => r - (row == top.Length - 1 ? 0.5 : row == 0 ? 0.1 : 0),
            };
        }
        double[] z = [.. shaft, .. top];
        double Outer(double a, int j)
        {
            if (j >= shaft.Length) return At(a, z[j], j - shaft.Length);
            var fade = Math.Clamp(Math.Min(z[j], shank - z[j]) / s.Pitch, 0, 1);
            return R - depth * (1 - (1 - ThreadDepth(a, z[j], s.Pitch, IsoRamp)) * fade);
        }
        var n = Around(Math.Max(wide, s.Across));
        var m = new Mesh();
        if (key > 0)
        {
            double floor = total - Math.Min(k * 0.62, key * 0.9 + 0.5);
            m.Radial(n, z, Outer, [floor, total - 0.4, total], (a, j) => Hex(a, key + 0.2 + (j == 2 ? 0.4 : 0)));
        }
        else m.Radial(n, z, Outer);
        return m.Turned((x, y, h) => (x, -y, total - h));
    }

    public static Mesh Nut(Metric s, double play, string kind)
    {
        if (kind == "hex") return Nut(s, play);
        double R = s.D / 2 + play, depth = IsoDepth * s.Pitch, across = s.Across;
        var h = kind switch { "thumb" or "wing" => Math.Max(4, s.NutHigh * 1.1), "flange" => s.NutHigh + Math.Max(0.8, s.D * 0.12), _ => s.NutHigh };
        double lip = h - s.NutHigh, wide = Math.Max(14, s.D * 2.8);
        double[] z = kind == "flange" ? [0, lip, lip + 0.6, h * 0.88, h] : [0, 0.5, h - 0.5, h];
        double corner = across * 0.5 / Math.Cos(Math.PI / 6);
        double Out(double a, int j)
        {
            var end = j == 0 || j == z.Length - 1;
            switch (kind)
            {
                case "flange": return j < 2 ? across * 0.75 : Math.Min(Hex(a, across), j == z.Length - 1 ? across / 2 + (corner - across / 2) * 0.35 : corner);
                case "thumb": return Grip(a, wide / 2, 14) - (end ? 0.5 : 0);
                case "wing": return across * 0.55 - (end ? 0.4 : 0);
                default:
                    var q = (a + Math.PI / 4) % (Math.PI / 2) - Math.PI / 4;
                    return Math.Min(across / 2 / Math.Cos(q), across * 0.67) - (end ? 0.3 : 0);
            }
        }
        var zi = Span(0, h, s.Pitch / 12).ToArray();
        var m = new Mesh().Radial(Around(kind == "thumb" ? wide : s.Across), z, Out, zi, (a, j) =>
        {
            var fade = Math.Clamp(Math.Min(zi[j], h - zi[j]) / s.Pitch, 0, 1);
            return R - depth * ThreadDepth(a, zi[j], s.Pitch, IsoRamp) * fade;
        });
        if (kind != "wing") return m;
        // Two wings that lean out and up, and start inside the nut's wall, clear of the thread.
        double from = (R + across * 0.55) / 2, t = Math.Max(2.4, s.D * 0.35), reach = across * 0.55 + s.D * 1.1, high = h + s.D * 0.9;
        foreach (var side in new[] { 1, -1 })
        {
            var wing = new Mesh().AlongX(-t / 2, t / 2, (from, 0), (across * 0.55 + 1, 0), (reach, high * 0.55), (reach, high - 1), (reach - 1, high), (reach - s.D * 0.55, high), (across * 0.55, h * 0.95), (from, h * 0.95));
            m.Merge(wing.Turned((x, y, h2) => side > 0 ? (y, -x, h2) : (-y, x, h2)));
        }
        return m;
    }
}
