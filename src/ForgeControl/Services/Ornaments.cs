namespace ForgeControl.Services;

/// <summary>
/// Flat ornaments: a Christmas scene (<see cref="OrnamentArt"/>) in up to four colors and several heights, with a name in
/// it, a ring for a ribbon, and words let into the back. Prints flat without supports. Sizes in mm.
/// </summary>
public static class Ornaments
{
    public static readonly (string Text, string Tag)[] Scenes =
        [("Cabin in the woods", "cabin"), ("Stag in the moonlight", "stag"), ("Old truck with a tree", "truck"), ("Snow globe", "globe"), ("Christmas tree", "tree"), ("Wreath", "wreath"),
         ("Stocking", "stocking"), ("Knitted sweater", "sweater"), ("Christmas star", "star"), ("Snowflake", "snowflake")];

    /// <param name="Name">For the family tree: the names, with commas between them.</param>
    /// <param name="Size">About how tall it is.</param>
    /// <param name="Colors">1 to 4; with fewer, the ones left out turn into color 2 and a groove keeps them apart.</param>
    public sealed record Spec(string Scene = "cabin", string Name = "", string Line2 = "", string Back = "", string Font = "Segoe UI", double Size = 90, double Thick = 2.4, int Colors = 4);

    /// <summary>How far each height stands above the plate: whole layers at 0.2 mm.</summary>
    static readonly double[] Up = [0, 0.6, 1.0, 1.4, 1.8];
    const double Deep = 0.6;

    public static Signs.Made Make(Spec s)
    {
        if (s.Size is < 60 or > 200) throw new InvalidOperationException("An ornament is 60 to 200 mm.");
        if (s.Thick is < 1.6 or > 6) throw new InvalidOperationException("An ornament is 1.6 to 6 mm thick.");
        if (s.Scene != "family" && !Scenes.Any(x => x.Tag == s.Scene)) throw new InvalidOperationException($"There's no {s.Scene} ornament.");
        double unit = s.Size / 100, cell = Math.Max(0.1, Field.Grid.CellFor(s.Size * 1.1));
        var g = Field.Grid.Around(-64 * unit, -58 * unit, 64 * unit, 66 * unit, cell, 1);
        var art = OrnamentArt.Draw(s.Scene, (s.Name ?? "").Trim(), (s.Line2 ?? "").Trim(), s.Font, g, unit);
        var back = (s.Back ?? "").Trim();

        // ---- the plate: as drawn, or round everything that is on it ----
        var plate = art.Plate is { } drawn ? Field.FromMask(g, i => drawn[i]) : Field.FromMask(g, i => art.Slot[i] > 0).Grow(1.8).BiggestFilled().Soften(1.2);
        // The ring stands on the edge above the middle of its weight, so it hangs straight.
        double sum = 0, weigh = 0;
        for (var i = 0; i < g.Count; i++) if (plate.V[i] > 0) { sum += g.Px(i % g.W); weigh++; }
        double hx = art.RingX is { } at ? at * unit : sum / Math.Max(1, weigh), hy = plate.Bounds()!.Value.Y1;
        while (hy > 0 && plate.At(hx, hy) < 0) hy -= cell;
        var foot = hy;
        hy += 2.2;
        if (art.Hole is { } through) plate = plate.Cut(Field.Of(g, Field.Disc(through.X * unit, through.Y * unit, 2.2)));
        else plate = plate.Join(Field.Of(g, (x, y) => Math.Max(Field.Disc(hx, hy, 4.6)(x, y), Field.Bar(x, y, hx, hy, hx, foot - 2.5, 3.4)))).Cut(Field.Of(g, Field.Disc(hx, hy, 2.2)));

        // ---- the colors and heights ----
        var colors = Math.Clamp(s.Colors, 1, 4);
        int Filament(int slot) => slot <= 1 || colors == 1 ? 1 : slot <= colors ? slot : 2;
        var merged = colors < art.Look.Count;
        var meshes = new Mesh[5];
        for (var k = 1; k <= 4; k++) meshes[k] = new Mesh();
        var room = plate.Grow(-0.35);
        for (var slot = 1; slot <= 4; slot++)
            for (var level = 1; level < Up.Length; level++)
            {
                int a = slot, b = level;
                var any = false;
                for (var i = 0; i < g.Count && !any; i++) any = art.Slot[i] == a && art.Level[i] == b;
                if (!any) continue;
                var f = Field.FromMask(g, i => art.Slot[i] == a && art.Level[i] == b, 0.6);
                if (merged && slot > 1) f = f.Grow(-0.22);
                var to = Filament(slot);
                meshes[to].Raise(f.Keep(room), to == 1 ? s.Thick - 0.2 : s.Thick, s.Thick + Up[level], 0.15);
            }

        // ---- the back's words, mirrored on the bed ----
        Field? low = null;
        if (back.Length > 0)
        {
            var solid = plate.BiggestFilled();
            var (cx, cy, words) = Fit(back, s.Font, plate, solid, unit, cell);
            var on = new bool[g.Count];
            int c0 = (int)Math.Round((cx - g.X) / cell - words.W / 2.0), r0 = (int)Math.Round((cy - g.Y) / cell - words.H / 2.0);
            for (var r = 0; r < words.H; r++)
                for (var c = 0; c < words.W; c++)
                    if (words.On[r * words.W + words.W - 1 - c]) on[(r + r0) * g.W + c + c0] = true;
            low = Field.FromMask(g, i => on[i]).Keep(plate.Grow(-0.8));
        }
        const double step = 0.2;
        for (var i = 0; i < 3; i++)
        {
            var f = plate.Grow(i == 0 ? -0.35 : i == 1 ? -0.15 : 0);
            meshes[1].Raise(low != null ? f.Cut(low) : f, i * step, (i + 1) * step, 0.2);
        }
        meshes[1].Raise(plate, Deep, s.Thick);
        if (low != null && colors > 1) meshes[2].Raise(low, 0, Deep, 0.2);

        var size = plate.Bounds()!.Value;
        var parts = new List<GeneratedPart>();
        for (var k = 1; k <= 4; k++) if (meshes[k].Triangles > 0) parts.Add(new(k == 1 ? "ornament" : $"color {k}", meshes[k], k));
        var letters = art.Letters * unit;
        return new(parts, art.Look, size.X1 - size.X0, size.Y1 - size.Y0, letters is > 0 and < 5 ? "Small letters print best at a 0.12 mm layer." : "");
    }

    /// <summary>The biggest letters (up to 9 mm) that fit on the back, and where.</summary>
    static (double X, double Y, (bool[] On, int W, int H) Words) Fit(string text, string font, Field plate, Field solid, double unit, double cell)
    {
        var (tw, th) = TextMesh.Measure(text, 10, font);
        (double Cap, double X, double Y) best = (0, 0, 0);
        for (var y = -40; y <= 40; y += 2)
        {
            // How wide it is there, from the middle of that row out.
            double cy = y * unit, x0 = double.NaN, x1 = double.NaN, from = double.NaN;
            for (var x = -62 * unit; x <= 62 * unit; x += 0.5)
            {
                var on = plate.At(x, cy) > 1.5;
                if (on && double.IsNaN(from)) from = x;
                if ((!on || x + 0.5 > 62 * unit) && !double.IsNaN(from)) { if (double.IsNaN(x0) || x - from > x1 - x0) (x0, x1) = (from, x); from = double.NaN; }
            }
            if (double.IsNaN(x0)) continue;
            double cx = (x0 + x1) / 2, lo = 0, hi = 0.9;
            for (var i = 0; i < 10; i++)
            {
                double k = (lo + hi) / 2, w = tw * k / 2, h = th * k / 2;
                var fits = Enumerable.Range(0, 27).All(n => plate.At(cx + w * (n % 9 - 4) / 4, cy + h * (n / 9 - 1)) > 1.2);
                if (fits) lo = k; else hi = k;
            }
            if (lo * 10 > best.Cap + 0.2 || Math.Abs(lo * 10 - best.Cap) <= 0.2 && Math.Abs(cy) < Math.Abs(best.Y)) best = (lo * 10, cx, cy);
        }
        if (best.Cap < 3) throw new InvalidOperationException("The words for the back are too long for this one. Use fewer, or make it bigger.");
        return (best.X, best.Y, TextMesh.Mask(text, best.Cap, font, cell));
    }
}
