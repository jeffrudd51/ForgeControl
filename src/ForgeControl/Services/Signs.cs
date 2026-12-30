namespace ForgeControl.Services;

/// <summary>
/// Flat things with words or a picture on them, in up to four colors: keyrings, name plates, logo signs, coasters,
/// magnets and layered name signs. The plate is a plain shape or follows what is on it. Sizes in mm.
/// </summary>
public static class Signs
{
    public const double Biggest = 240;

    /// <summary>What the back has: nothing, room for two magnets, or two slots that hang on screws.</summary>
    public enum Back { Plain, SmallMagnets, BigMagnets, Screws }

    /// <param name="Picture">The picture on it, or null.</param>
    /// <param name="PictureWide">How wide the picture is.</param>
    /// <param name="Cap">The first line's capital letters; the second line's are 0.6 of that.</param>
    /// <param name="Shape">"rounded", "pill", "round", "heart", or "follow": the plate goes round what is on it.</param>
    /// <param name="Margin">From what is on it to the plate's edge.</param>
    /// <param name="Colors">1 to 4. Filament 1 is the plate.</param>
    /// <param name="Plate">Which of the picture's colors the plate is: "dark", "light", "big" or "own" (none of them).</param>
    /// <param name="Middle">A second, smaller outline between the plate and the letters.</param>
    public sealed record Spec(PictureShapes.Areas? Picture = null, double PictureWide = 60, string Line1 = "", string Line2 = "", string Font = "Segoe UI",
        double Cap = 10, string Shape = "rounded", double Margin = 5, bool Border = false, bool Loop = false, double Thick = 3, double Raise = 1.2,
        Back Behind = Back.Plain, int Colors = 2, string Plate = "dark", bool Middle = false, double MiddleHigh = 2, bool Foot = false);

    /// <param name="Look">The color each filament stands for, filament 1 first.</param>
    /// <param name="Note">What to know about it that the picture can't show.</param>
    public sealed record Made(List<GeneratedPart> Parts, List<PictureColors.Rgb> Look, double Wide, double High, string Note);

    /// <summary>Parts from another tool, with their size.</summary>
    internal static Made Of(List<GeneratedPart> parts, string note = "")
    {
        var v = parts.SelectMany(p => p.Mesh.Faces).SelectMany(f => f).ToList();
        return new(parts, [], v.Max(p => (double)p.X) - v.Min(p => (double)p.X), v.Max(p => (double)p.Y) - v.Min(p => (double)p.Y), note);
    }

    static readonly PictureColors.Rgb White = new(0xF2, 0xF2, 0xEE), Dark = new(0x20, 0x24, 0x2C), Orange = new(0xE8, 0x6A, 0x24), Blue = new(0x2F, 0x7F, 0xD0);

    /// <summary>The colors a make starts with when there's no picture to take them from.</summary>
    public static readonly PictureColors.Rgb[] Usual = [Dark, White, Orange, Blue];

    /// <summary>The picture's colors in the order the filaments have them: the plate's first.</summary>
    public static List<PictureColors.Rgb> Look(Spec s)
    {
        if (s.Picture is not { } p) return Usual.Take(Math.Clamp(s.Colors, 1, 4)).ToList();
        var order = Order(s, p);
        return order.Select(k => k < 0 ? (p.Colors.Average(c => c.R * 0.3 + c.G * 0.59 + c.B * 0.11) > 140 ? Dark : White) : p.Colors[k]).ToList();
    }

    /// <summary>The picture's color each filament has; -1 for a plate in a color of its own.</summary>
    internal static List<int> Order(Spec s, PictureShapes.Areas p)
    {
        double L(int k) => p.Colors[k].R * 0.3 + p.Colors[k].G * 0.59 + p.Colors[k].B * 0.11;
        var all = Enumerable.Range(0, p.Colors.Count).ToList();
        if (s.Plate == "own" || all.Count == 1) return [-1, .. all];
        var plate = s.Plate == "light" ? all.MaxBy(L) : s.Plate == "big" ? 0 : all.MinBy(L);
        return [plate, .. all.Where(k => k != plate)];
    }

    /// <summary>How many colors to read from the picture for this many filaments.</summary>
    public static int PictureColorsFor(int colors, string plate) => Math.Max(plate == "own" ? 1 : 2, plate == "own" ? colors - 1 : colors);

    public static Made Make(Spec s)
    {
        var (line1, line2) = ((s.Line1 ?? "").Trim(), (s.Line2 ?? "").Trim());
        if (line1.Length == 0) (line1, line2) = (line2, "");
        if (line1.Length == 0 && s.Picture == null) throw new InvalidOperationException("Type the words, or choose a picture.");

        // ---- how big everything is ----
        var (w1, h1) = line1.Length > 0 ? TextMesh.Measure(line1, s.Cap, s.Font) : (0, 0);
        var (w2, h2) = line2.Length > 0 ? TextMesh.Measure(line2, s.Cap * 0.6, s.Font) : (0, 0);
        double between = h2 > 0 ? s.Cap * 0.35 : 0, wordsW = Math.Max(w1, w2), wordsH = h1 + between + h2;
        double picW = s.Picture != null ? s.PictureWide : 0, picH = s.Picture?.High(picW) ?? 0;
        var above = s.Shape is "round" or "heart";          // the picture over the words, or to the left of them
        var gap = picW > 0 && wordsW > 0 ? Math.Max(2, s.Cap * 0.4) : 0;
        double inW = above ? Math.Max(picW, wordsW) : picW + gap + wordsW, inH = above ? picH + gap + wordsH : Math.Max(picH, wordsH);
        var margin = s.Margin + (s.Border && s.Shape != "follow" ? 2.5 : 0);

        // The plain shapes, by their middle at (0, 0); the thing on them sits in the middle too.
        double W = inW + 2 * margin, H = inH + 2 * margin, down = 0;
        Func<double, double, double>? plain = null;
        List<(double X, double Y)>? heart = null;
        switch (s.Shape)
        {
            case "follow": break;
            case "round":
                W = H = Math.Sqrt(inW * inW + inH * inH) + 2 * s.Margin + (s.Border ? 4 : 0);
                plain = Field.Disc(0, 0, W / 2);
                break;
            case "heart":
                heart = Heart(inW + 2 * margin, inH + 2 * margin, out down);
                (W, H) = (heart.Max(p => p.X) - heart.Min(p => p.X), heart.Max(p => p.Y) - heart.Min(p => p.Y));
                break;
            case "pill":
                W += H * 0.35;
                plain = Field.Rect(0, 0, W, H, H / 2);
                break;
            default:
                plain = Field.Rect(0, 0, W, H, 4);
                break;
        }
        if (W > Biggest + 0.5 || H > Biggest + 0.5)
            throw new InvalidOperationException($"This comes to {W:0} × {H:0} mm, and {Biggest:0} mm is the most that fits the bed. Make it smaller.");

        var cell = Field.Grid.CellFor(Math.Max(W, H) + 12);
        var pad = s.Shape == "follow" ? 14 : 2;
        var g = Field.Grid.Around(-W / 2, -H / 2, W / 2, H / 2 + (s.Loop ? 12 : 0), cell, pad);

        // ---- what is on it ----
        var slot = new int[g.Count];           // 0: nothing raised; 1 and up: raised, in that filament (0-based)
        var here = new bool[g.Count];          // anything at all, for a plate that follows it
        var order = s.Picture is { } pic0 ? Order(s, pic0) : null;
        if (s.Picture is { } pic)
        {
            double x0 = above ? -picW / 2 : -inW / 2, y0 = above ? inH / 2 - picH : -picH / 2, to = pic.W / picW;
            Parallel.For(0, g.H, r =>
            {
                var py = (int)Math.Floor((g.Py(r) - y0 - down) * to);
                if (py < 0 || py >= pic.H) return;
                for (var c = 0; c < g.W; c++)
                {
                    var px = (int)Math.Floor((g.Px(c) - x0) * to);
                    if (px < 0 || px >= pic.W || pic.Slot[py * pic.W + px] is var k && k < 0) continue;
                    here[r * g.W + c] = true;
                    slot[r * g.W + c] = order!.IndexOf(k);
                }
            });
        }
        var words = s.Middle && s.Colors >= 3 ? 2 : 1;
        var wordsX = above ? 0 : inW / 2 - wordsW / 2;
        var wordsTop = above ? -inH / 2 + wordsH : wordsH / 2;
        void Write(string text, double cap, double wide, double high, double top)
        {
            var (on, w, h) = TextMesh.Mask(text, cap, s.Font, cell);
            int c0 = (int)Math.Round((wordsX - wide / 2 - g.X) / cell), r0 = (int)Math.Round((top - high + down - g.Y) / cell);
            for (var r = 0; r < h; r++)
                for (var c = 0; c < w; c++)
                    if (on[r * w + c] && r + r0 >= 0 && r + r0 < g.H && c + c0 >= 0 && c + c0 < g.W)
                    {
                        var i = (r + r0) * g.W + c + c0;
                        (here[i], slot[i]) = (true, words);
                    }
        }
        if (h1 > 0) Write(line1, s.Cap, w1, h1, wordsTop);
        if (h2 > 0) Write(line2, s.Cap * 0.6, w2, h2, wordsTop - h1 - between);

        // ---- the plate ----
        var note = "";
        Field plate;
        Field? content = null;
        if (s.Shape == "follow")
        {
            content = Field.FromMask(g, i => here[i]);
            // Wide enough that it is all one piece: the dot of an i, or a gap between two words.
            var grow = s.Margin;
            for (; grow <= s.Margin + 10; grow += 0.5)
            {
                var wide = grow;
                if (content.Pieces(i => content.V[i] > -wide, out _).Count(n => n * cell * cell > 1) == 1) break;
            }
            if (grow > s.Margin + 10) throw new InvalidOperationException("The parts are too far apart to share one plate. Pick another plate shape, or move them closer in the picture.");
            if (grow > s.Margin + 0.01) note = $"The outline is {grow:0.#} mm wide, so everything on it holds together.";
            plate = content.Grow(grow).BiggestFilled();
        }
        else if (heart != null) plate = Field.FromMask(g, i => Inside(heart, g.Px(i % g.W), g.Py(i / g.W)), 1.2);
        else plate = Field.Of(g, plain!);

        if (s.Foot && plate.Bounds() is { } f0)
        {
            // A straight bottom, to stand in its foot.
            var bar = Field.Of(g, Field.Rect((f0.X0 + f0.X1) / 2, f0.Y0 + 4, (f0.X1 - f0.X0) * 0.8, 8, 1));
            plate = plate.Join(bar);
        }
        if (s.Loop && plate.Bounds() is { } top)
        {
            // The ring stands on the highest point near the middle (a heart's is off to a side, so it sits in the dip).
            double at = (top.X0 + top.X1) / 2, y = top.Y1;
            if (s.Shape != "follow") while (y > top.Y0 && plate.At(at, y) < 0) y -= cell;
            else
            {
                var best = double.NegativeInfinity;
                for (var c = 0; c < g.W; c++)
                    for (var r = g.H - 1; r >= 0; r--)
                        if (plate.V[r * g.W + c] > 0)
                        {
                            var score = g.Py(r) - Math.Abs(g.Px(c) - (top.X0 + top.X1) / 2) * 0.35;
                            if (score > best) (best, at, y) = (score, g.Px(c), g.Py(r));
                            break;
                        }
            }
            var hole = Field.Of(g, Field.Disc(at, y + 2.6, 2.4));
            plate = plate.Join(Field.Of(g, (px, py) => Math.Max(5.2 - Math.Sqrt((px - at) * (px - at) + (py - y - 2.6) * (py - y - 2.6)),
                Field.Bar(px, py, at, y + 1, at, y - 3, 4)))).Cut(hole);
        }
        var size = plate.Bounds() ?? throw new InvalidOperationException("There's nothing to make.");
        if (size.X1 - size.X0 > Biggest + 0.5 || size.Y1 - size.Y0 > Biggest + 0.5)
            throw new InvalidOperationException($"This comes to {size.X1 - size.X0:0} × {size.Y1 - size.Y0:0} mm, and {Biggest:0} mm is the most that fits the bed. Make it smaller.");

        // ---- in layers, from the bed up ----
        var thick = Math.Max(s.Thick, s.Behind switch { Back.SmallMagnets => 3.2, Back.BigMagnets => 4.2, Back.Screws => 5.4, _ => 0.6 });
        var body = new Mesh();
        var from = s.Behind == Back.Plain ? 0 : Behind(body, plate, s.Behind, ref note);
        body.Raise(plate, from, thick, 1);
        var one = s.Colors == 1;
        var parts = new List<GeneratedPart>();
        var meshes = new Mesh?[5];
        // In one color what is raised goes a little into the plate, so it's one solid; in two they only touch.
        void Add(int filament, Field f, double z0, double z1, double least = 0.3)
        {
            if (one) body.Raise(f, z0 - 0.2, z1, least);
            else (meshes[filament] ??= new Mesh()).Raise(f, z0, z1, least);
        }
        var floor = thick;
        if (s.Middle && content != null)
        {
            var middle = content.Grow(Math.Max(1, s.Margin * 0.45)).Keep(plate.Grow(-1));
            Add(1, middle, thick, thick + s.MiddleHigh);
            floor += s.MiddleHigh;
        }
        if (s.Border) Add(1, plate.Band(s.Shape == "follow" ? 0.8 : 2, s.Shape == "follow" ? 2.2 : 3.6), floor, floor + s.Raise);
        var most = slot.Max();
        for (var k = 1; k <= most; k++)
        {
            var kk = k;
            if (!slot.Contains(kk)) continue;
            var f = Field.FromMask(g, i => slot[i] == kk);
            // On a plate that has a frame, the frame wins; on any plate, nothing hangs over the edge.
            Add(Math.Min(kk, 4), f.Keep(plate), floor, floor + s.Raise);
        }
        parts.Add(new("plate", body, 1));
        var look = Look(s);
        var used = new List<PictureColors.Rgb> { look[0] };
        for (var k = 1; k < meshes.Length; k++)
            if (meshes[k] is { Triangles: > 0 } m)
            {
                used.Add(s.Picture == null ? Usual[Math.Min(k, 3)] : look[Math.Min(k, look.Count - 1)]);
                parts.Add(new($"color {k + 1}", m, k + 1));
            }
        if (s.Foot) parts.Add(new("foot", FootFor(size.X1 - size.X0, size.Y1 - size.Y0, thick).Shifted(0, size.Y0 - 60), 1, "foot"));
        return new(parts, used, size.X1 - size.X0, size.Y1 - size.Y0, note);
    }

    const double Lean = 14 * Math.PI / 180, Floor = 3;
    static double FootDeep(double high) => Math.Clamp(high * 0.6, 34, 72);

    /// <summary>A stand with a slot the sign's straight bottom sits in, leaning back a little, long enough that it doesn't tip.</summary>
    internal static Mesh FootFor(double wide, double high, double thick)
    {
        double deep = FootDeep(high), half = Math.Clamp(wide * 0.72, 34, 180) / 2, slot = (thick / 2 + 0.2) / Math.Cos(Lean), mid = deep * 0.3, tan = Math.Tan(Lean);
        double At(double z) => mid + (z - Floor) * tan;
        const double front = 7.5, back = 17;
        // A low lip in front, so nothing on the sign is covered, and a sloped back rest behind it.
        return new Mesh().AlongX(-half, half, (0.8, 0), (deep - 0.8, 0), (deep, 0.8), (deep, Floor), (0, Floor), (0, 0.8))
            .AlongX(-half, half, (0.8, 0), (At(0) - slot, 0), (At(front) - slot, front), (At(front) - slot - 3, front), (0, Floor + 0.5), (0, 0.8))
            .AlongX(-half, half, (At(0) + slot, 0), (deep - 0.8, 0), (deep, 0.8), (deep, Floor + 0.5), (At(back) + slot + 4, back), (At(back) + slot, back));
    }

    /// <summary>The sign as it stands in its foot, for the preview.</summary>
    internal static List<GeneratedPart> Standing(List<GeneratedPart> parts)
    {
        if (!parts.Any(p => p.Group == "foot")) return parts;
        var flat = parts.Where(p => p.Group != "foot").SelectMany(p => p.Mesh.Faces).SelectMany(f => f).ToList();
        var foot = parts.Where(p => p.Group == "foot").SelectMany(p => p.Mesh.Faces).SelectMany(f => f).ToList();
        double cx = (flat.Min(v => (double)v.X) + flat.Max(v => (double)v.X)) / 2, low = flat.Min(v => (double)v.Y), high = flat.Max(v => (double)v.Y) - low;
        double fx = (foot.Min(v => (double)v.X) + foot.Max(v => (double)v.X)) / 2, fy = foot.Min(v => (double)v.Y);
        double thick = parts.Where(p => p.Group != "foot").SelectMany(p => p.Mesh.Faces).SelectMany(f => f).Where(v => v.Y < low + 1.5).Max(v => (double)v.Z);
        double sin = Math.Sin(Lean), cos = Math.Cos(Lean), mid = FootDeep(high) * 0.3;
        // Its face to the front: what was up on the bed looks at you.
        return parts.Select(p => p.Group == "foot" ? p with { Group = "sign", Mesh = p.Mesh.Shifted(-fx, -fy) }
            : p with { Group = "sign", Mesh = p.Mesh.Turned((x, y, z) => (x - cx, mid + (y - low) * sin - (z - thick / 2) * cos, Floor + (y - low) * cos + (z - thick / 2) * sin)) }).ToList();
    }

    // ---- the back ---------------------------------------------------------------------------------------

    /// <summary>
    /// The bottom layers, with the pockets in them; returns the height they end at. Pockets go as far apart as there is
    /// room, level with each other, or one in the middle when two don't fit.
    /// </summary>
    static double Behind(Mesh m, Field plate, Back back, ref string note)
    {
        var from = 0.0;
        foreach (var (to, cut) in Openings(plate, back, ref note)) { m.Raise(plate.Cut(cut), from, to); from = to; }
        return from;
    }

    /// <summary>What is cut out of a back, layer by layer from the bed: up to each height, that shape.</summary>
    internal static List<(double To, Field Cut)> Openings(Field plate, Back back, ref string note)
    {
        if (back == Back.Plain) return [];
        var (r, deep, lift) = back switch { Back.SmallMagnets => (3.1, 2.2, 0.0), Back.BigMagnets => (5.15, 3.2, 0.0), _ => (4.4, 4.2, 9.0) };
        var spots = Spots(plate, r + 1.4, lift);
        if (spots.Count == 0)
        {
            Say(ref note, back == Back.Screws ? "There's no room for screw slots on the back: use tape strips, or make it bigger." : "There's no room for a magnet on the back: make it bigger.");
            return [];
        }
        Field Holes(double half, double round) => Field.Of(plate.On, (x, y) =>
            spots.Max(p => Math.Max(round - Math.Sqrt((x - p.X) * (x - p.X) + (y - p.Y) * (y - p.Y)), lift > 0 ? Field.Bar(x, y, p.X, p.Y, p.X, p.Y + lift, half) : -99)));
        if (back == Back.Screws)
        {
            // The head goes in at the round end; the sign drops and the narrow slot holds it.
            Say(ref note, spots.Count == 2
                ? $"Put two screws {Math.Abs(spots[1].X - spots[0].X):0} mm apart in the wall (heads up to 8 mm), left standing out 3 mm."
                : "One screw slot fits, in the middle (a screw head up to 8 mm, left standing out 3 mm).");
            return [(1.6, Holes(2.2, r)), (deep, Holes(r, r))];
        }
        Say(ref note, $"Glue {(spots.Count == 2 ? "a" : "one")} {(back == Back.BigMagnets ? "10 × 3" : "6 × 2")} mm magnet into {(spots.Count == 2 ? "each hole" : "the hole")} in the back.");
        return [(deep, Holes(0, r))];
    }

    static void Say(ref string note, string more) => note = note.Length == 0 ? more : note + " " + more;

    static List<(double X, double Y)> Spots(Field plate, double room, double lift)
    {
        var b = plate.Bounds()!.Value;
        bool Fits(double x, double y) => plate.At(x, y) >= room && (lift == 0 || plate.At(x, y + lift) >= room && plate.At(x, y + lift / 2) >= room);
        double best = 0, mid = (b.Y0 + b.Y1) / 2;
        (double X0, double X1, double Y) at = default;
        for (var y = b.Y0; y <= b.Y1; y += 1)
        {
            double x0 = double.NaN, x1 = double.NaN;
            for (var x = b.X0; x <= b.X1; x += 1)
                if (Fits(x, y)) { if (double.IsNaN(x0)) x0 = x; x1 = x; }
            if (double.IsNaN(x0)) continue;
            // Two that hang are best above the middle; magnets, in the middle.
            var score = x1 - x0 + 0.01 - 0.6 * Math.Abs(y - mid - (lift > 0 ? (b.Y1 - b.Y0) * 0.15 : 0));
            if (at == default || score > best) (best, at) = (score, (x0, x1, y));
        }
        if (at == default) return [];
        if (at.X1 - at.X0 >= 2 * room + 4) return [(at.X0, at.Y), (at.X1, at.Y)];
        var x2 = (at.X0 + at.X1) / 2;
        return [Fits(x2, at.Y) ? (x2, at.Y) : (at.X0, at.Y)];
    }

    // ---- shapes ------------------------------------------------------------------------------------------

    /// <summary>The smallest heart a box fits in, its middle at (0, 0); the box's middle is <paramref name="up"/> from it.</summary>
    static List<(double X, double Y)> Heart(double w, double h, out double up)
    {
        var p = Enumerable.Range(0, 200).Select(i => 2 * Math.PI * i / 200).Select(t => (X: 16 * Math.Pow(Math.Sin(t), 3),
            Y: 13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t))).ToList();
        double mid = (p.Max(v => v.Y) + p.Min(v => v.Y)) / 2, best = double.MaxValue, lift = 0;
        p = p.Select(v => (v.X, v.Y - mid)).ToList();
        for (var u = -4.0; u <= 6; u += 0.5)
        {
            double lo = 0.1, hi = 100;
            for (var i = 0; i < 24; i++)
            {
                var s = (lo + hi) / 2;
                var fits = Enumerable.Range(0, 21).All(k =>
                    Inside(p, (k / 10.0 - 1) * w / 2 / s, h / 2 / s + u) && Inside(p, (k / 10.0 - 1) * w / 2 / s, -h / 2 / s + u));
                if (fits) hi = s; else lo = s;
            }
            if (hi < best) (best, lift) = (hi, u * hi);
        }
        up = lift;
        return p.Select(v => (v.X * best, v.Y * best)).ToList();
    }

    static bool Inside(List<(double X, double Y)> p, double x, double y)
    {
        var inside = false;
        for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
            if (p[i].Y > y != p[j].Y > y && x < (p[j].X - p[i].X) * (y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) inside = !inside;
        return inside;
    }
}
