namespace ForgeControl.Services;

/// <summary>
/// A pocket clicker: a small case that holds one to four mechanical keyboard switches (the usual MX kind, bought), with
/// a button on each and a lid that presses in. The switch does the clicking, so it feels right the first time. Everything
/// prints without supports: the case and buttons face down, the lid as it is. Sizes in mm.
/// </summary>
public static class Clickers
{
    /// <param name="Letters">What is on the buttons, one letter each; the number of buttons.</param>
    /// <param name="Play">Room in the switch's hole and the button's cross.</param>
    public sealed record Spec(string Letters, int Buttons, string Font = "Segoe UI", bool Loop = true, bool TwoColors = true, double Play = 0.1);

    // The switch: a 14 mm square hole in a 1.5 mm plate, 19.05 mm apart, 8.3 mm of it under the plate, a cross-shaped stem.
    public const double Pitch = 19.05, Hole = 14, Plate = 1.5, Under = 9, CrossLong = 4.05, CrossThin = 1.2;
    const double Wall = 2, High = 24, CapTop = 1.6, CapInside = 7.6, PostHigh = 5.6, Inlay = 0.4;

    static Mesh Steps(this Mesh m, Field f, double z0, double z1)
    {
        // The edge on the bed is eased off in three steps, so it isn't sharp and doesn't bulge.
        m.Raise(f.Grow(-0.6), z0, z0 + 0.2).Raise(f.Grow(-0.35), z0 + 0.2, z0 + 0.4).Raise(f.Grow(-0.15), z0 + 0.4, z0 + 0.6);
        return m.Raise(f, z0 + 0.6, z1);
    }

    public static List<GeneratedPart> Make(Spec s)
    {
        if (s.Buttons is < 1 or > 4) throw new InvalidOperationException("One to four buttons.");
        double wide = (s.Buttons - 1) * Pitch + High, depth = Plate + Under;
        var spots = Enumerable.Range(0, s.Buttons).Select(i => (i - (s.Buttons - 1) / 2.0) * Pitch).ToArray();
        var parts = new List<GeneratedPart>();

        // ---- the case, its top on the bed ----
        var g = Field.Grid.Around(-wide / 2 - 14, -High / 2, wide / 2, High / 2, 0.1, 2);
        var outside = Field.Of(g, Field.Rect(0, 0, wide, High, 5));
        var holes = Field.Of(g, (x, y) => spots.Max(at => Field.Rect(at, 0, Hole + s.Play, Hole + s.Play, 0.3)(x, y)));
        var room = outside.Grow(-Wall);
        var body = new Mesh();
        body.Raise(outside.Grow(-0.6).Cut(holes), 0, 0.2).Raise(outside.Grow(-0.35).Cut(holes), 0.2, 0.4).Raise(outside.Grow(-0.15).Cut(holes), 0.4, 0.6);
        body.Raise(outside.Cut(holes), 0.6, Plate).Raise(outside.Cut(room), Plate, depth);
        if (s.Loop)
        {
            var at = -wide / 2 - 4.2;
            body.Raise(Field.Of(g, (x, y) => Math.Max(5.4 - Math.Sqrt((x - at) * (x - at) + y * y), Field.Bar(x, y, at, 0, -wide / 2 + 1, 0, 5.4)))
                .Cut(Field.Of(g, Field.Disc(at, 0, 2.6))).Cut(room), 0, 4);
        }
        parts.Add(new("case", body, 1, "case"));

        // ---- the lid: a plate, and a rim that presses into the case ----
        var rim = room.Grow(-0.1 - s.Play / 2);
        var lid = new Mesh().Steps(outside, 0, 1.8).Raise(rim.Cut(rim.Grow(-1.6)), 1.8, 4.6).Raise(rim.Grow(-0.3).Cut(rim.Grow(-1.6)), 4.6, 5.2);
        parts.Add(new("lid", lid.Shifted(0, -High - 8), 1, "lid"));

        // ---- the buttons, their tops on the bed ----
        for (var i = 0; i < s.Buttons; i++)
        {
            var letter = i < s.Letters.Length ? s.Letters[i].ToString().Trim() : "";
            var (cap, mark) = Button(letter, s);
            double x = spots[i] + (s.Buttons - 1) * 0 , y = High + 8;
            parts.Add(new($"button {i + 1}", cap.Shifted(x * 1.35, y), 1, $"button {i + 1}"));
            if (mark is { Triangles: > 0 }) parts.Add(new($"button {i + 1} letter", mark.Shifted(x * 1.35, y), 2, $"button {i + 1}"));
        }
        return parts;
    }

    static (Mesh Cap, Mesh? Mark) Button(string letter, Spec s)
    {
        const double deep = CapTop + CapInside;
        var g = Field.Grid.Around(-9.2, -9.2, 9.2, 9.2, 0.08, 1);
        // Slightly smaller at the top than at the skirt, as a key is.
        Field Out(double z) { var side = 15.6 + 2.4 * Math.Min(1, z / (deep * 0.8)); return Field.Of(g, Field.Rect(0, 0, side, side, 3.2)); }
        Field? words = null;
        if (letter.Length > 0)
        {
            var (w0, h0) = TextMesh.Measure(letter, 8, s.Font);
            var size = 8 * Math.Min(1, 11 / Math.Max(1, Math.Max(w0, h0)));
            var (on, w, h) = TextMesh.Mask(letter, size, s.Font, g.Cell);
            // On the bed it is seen from below: left and right change places.
            words = Field.FromMask(g, i =>
            {
                int c = (int)Math.Round(-g.Px(i % g.W) / g.Cell + w / 2.0), r = (int)Math.Round(g.Py(i / g.W) / g.Cell + h / 2.0);
                return c >= 0 && r >= 0 && c < w && r < h && on[r * w + c];
            }, 0.6);
        }
        var m = new Mesh();
        var layers = (int)Math.Round(deep / 0.2);
        for (var i = 0; i < layers; i++)
        {
            double z0 = i * 0.2, z1 = z0 + 0.2;
            var f = Out(z1);
            if (i < 3) f = f.Grow(-0.45 + 0.15 * i);
            if (words != null && z1 < Inlay + 0.01) f = f.Cut(words);
            if (z0 > CapTop - 0.01) f = f.Cut(Out(z1).Grow(-1.4));
            m.Raise(f, z0, z1, 0.1);
        }
        // The post in the middle, with a cross the switch's stem goes into.
        double half = (CrossLong + s.Play) / 2, thin = (CrossThin + s.Play) / 2;
        var post = Field.Of(g, Field.Disc(0, 0, 2.8));
        var cross = Field.Of(g, (x, y) => Math.Max(Math.Min(half - Math.Abs(x), thin - Math.Abs(y)), Math.Min(thin - Math.Abs(x), half - Math.Abs(y))));
        const double slot = 3.9;
        m.Raise(post, CapTop - 0.1, CapTop + PostHigh - slot).Raise(post.Cut(cross), CapTop + PostHigh - slot, CapTop + PostHigh, 0.05);
        Mesh? mark = words == null ? null : new Mesh().Raise(words, 0, Inlay, 0.1);
        if (mark != null && !s.TwoColors) mark = null;      // one color: the letter is just pressed in
        return (m, mark);
    }

    public static string Note(Spec s) =>
        $"You also need {(s.Buttons == 1 ? "one mechanical keyboard switch" : $"{s.Buttons} mechanical keyboard switches")} (the usual MX style; blue ones click loudest). " +
        "Press each switch into the case from the top, push a button onto it, then press the lid in.";
}
