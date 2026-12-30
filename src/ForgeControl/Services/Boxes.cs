namespace ForgeControl.Services;

/// <summary>
/// The finished look of the boxes and jars: framed panels with a finish and a name on the sides, and a lid with its words
/// and pattern let into the top, smooth because that side prints on the bed. Sizes in mm.
/// </summary>
public static class Boxes
{
    /// <param name="Lid">"drop", "hinge", "latch" or "slide".</param>
    /// <param name="Colors">1; 2: the words, frames and finish; 3: the finish has its own.</param>
    public sealed record Spec(double W = 60, double D = 40, double H = 30, string Label = "", string LidWords = "", string Font = "Segoe UI", string Lid = "drop",
        string Finish = "flames", int Across = 1, int Back = 1, int Colors = 2);
    public sealed record JarSpec(double Inside = 70, double High = 80, string Label = "", string LidWords = "", string Font = "Segoe UI", string Finish = "flames", bool Grip = true, int Colors = 2);

    const double Proud = 0.6, Face = 0.6;

    static int Pattern(int colors) => Math.Min(colors, 3);
    static int Words(int colors) => Math.Min(colors, 2);

    static Field.Grid GridFor(double w, double h) => Field.Grid.Around(0, 0, w, h, Math.Max(0.12, Field.Grid.CellFor(Math.Max(w, h))), 1);

    /// <summary>What goes on a flat face: a frame, a finish and words in the middle.</summary>
    static (Field Words, Field? Finish) Art(Field face, string finish, string words, string font, double most, double size, int stream, bool flip, double rim = 0)
    {
        var g = face.On;
        var b = face.Bounds() ?? throw new InvalidOperationException("There's no room for a pattern on this box.");
        double w = b.X1 - b.X0, h = b.Y1 - b.Y0, cx = (b.X0 + b.X1) / 2, cy = (b.Y0 + b.Y1) / 2;
        words = words.Trim();
        var ink = Field.Of(g, (_, _) => -9);
        var clear = ink;
        if (words.Length > 0)
        {
            var (tw, th) = TextMesh.Measure(words, 10, font);
            // Inside a round face the corners of the words count.
            var cap = Math.Min(most, 10 * Math.Min((w - 7) / tw, (h - 6) / th));
            while (cap > 3 && (face.At(cx - tw * cap / 20, cy + th * cap / 20) < 2.4 || face.At(cx + tw * cap / 20, cy - th * cap / 20) < 2.4)) cap -= 0.25;
            if (cap < 3) throw new InvalidOperationException($"\"{words}\" is too long for this size. Use fewer letters, or make it bigger.");
            var (on, mw, mh) = TextMesh.Mask(words, cap, font, g.Cell);
            var set = new bool[g.Count];
            int c0 = (int)Math.Round((cx - g.X) / g.Cell - mw / 2.0), r0 = (int)Math.Round((cy - g.Y) / g.Cell - mh / 2.0);
            for (var r = 0; r < mh; r++)
                for (var c = 0; c < mw; c++)
                    if (on[(flip ? mh - 1 - r : r) * mw + c] && c + c0 >= 0 && c + c0 < g.W && r + r0 >= 0 && r + r0 < g.H) set[(r + r0) * g.W + c + c0] = true;
            ink = Field.FromMask(g, i => set[i]);
            clear = ink.Grow(1.3);
        }
        var frame = face.Band(rim, rim + 1.1);
        Field? pattern = null;
        if (finish != "plain" && w > 12 && h > 10)
        {
            pattern = Finishes.On(g, finish, (b.X0 + 1, b.Y0 + 1, b.X1 - 1, b.Y1 - 1), stream, size);
            if (flip && finish == "flames") pattern = Flip(pattern, cy);
            pattern = pattern.Keep(face.Grow(-(rim + 1.9))).Cut(clear);
        }
        return (ink.Join(frame), pattern);
    }

    static Field Flip(Field f, double cy) => Field.Of(f.On, (x, y) => f.At(x, 2 * cy - y));

    /// <summary>A lid that prints top down, raised by a thin layer that has the art let into it.</summary>
    static void Lid(List<GeneratedPart> parts, Field outline, Field face, Spec s, double size)
    {
        var (ink, pattern) = Art(face, s.Finish, s.LidWords, s.Font, 16, size, 0, true);
        Lid(parts, outline, ink, pattern, s.Colors);
    }

    static void Lid(List<GeneratedPart> parts, Field outline, Field ink, Field? pattern, int colors)
    {
        var at = parts.FindIndex(p => p.Name == "lid");
        var lid = parts[at].Mesh.Shifted(0, 0, Face);
        var art = pattern == null ? ink : ink.Join(pattern);
        // Its edge is beveled: that is the first thing a hand feels.
        lid.Raise(outline.Grow(-0.5).Cut(art), 0, 0.2, 0.2).Raise(outline.Grow(-0.3).Cut(art), 0.2, 0.4, 0.2).Raise(outline.Grow(-0.1).Cut(art), 0.4, Face, 0.2);
        parts[at] = parts[at] with { Mesh = lid };
        if (colors <= 1) return;
        parts.Add(new("lid words", new Mesh().Raise(pattern != null ? ink : art, 0, Face, 0.2), Words(colors), "lid"));
        if (pattern != null && new Mesh().Raise(pattern, 0, Face, 0.4) is { Triangles: > 0 } m) parts.Add(new("lid finish", m, Pattern(colors), "lid"));
    }

    public static List<GeneratedPart> Box(Spec s)
    {
        var size = Math.Clamp(Math.Min(s.W, s.H * 1.6) / 60, 0.9, 1.7);
        List<GeneratedPart> parts;
        double W, D, sides, front;                      // outside, and how high the faces are
        if (s.Lid == "slide")
        {
            parts = Generators.SlidingBox(s.W, s.D, s.H, "", s.Font, false, s.Across, s.Back);
            (W, D, front, sides) = (s.W + 6.8, s.D + 6.8, 2 + s.H, 2 + s.H + 2.6);
            // The lid's top is up: its art stands on it, between the grooves.
            var top = GridFor(W, D);
            var face = Field.Of(top, Field.Rect(W / 2, (16 + D - 6) / 2, W - 2 * 5.2, D - 6 - 16, 2));
            if (D - 22 > 12 && W > 24)
            {
                var (ink, pattern) = Art(face, s.Finish, s.LidWords, s.Font, 14, size, 0, false);
                Relief(parts, "lid", ink, pattern, s.Colors, (u, v, d) => (u, v, 2.35 + d));
            }
            else if (s.LidWords.Trim().Length > 0) throw new InvalidOperationException("This lid is too small for words. Make the box bigger, or leave the lid's words out.");
        }
        else
        {
            var hinged = s.Lid is "hinge" or "latch";
            parts = hinged ? Generators.Box(s.W, s.D, s.H, "", s.Font, false, true, s.Lid == "latch", s.Across, s.Back) : Drop(s);
            (W, D, front, sides) = (s.W + 4, s.D + 4, 2 + s.H, 2 + s.H);
            if (!hinged)
            {
                var g = GridFor(W, D);
                Lid(parts, Field.Of(g, Field.Rect(W / 2, D / 2, W, D, 4)), Field.Of(g, Field.Rect(W / 2, D / 2, W - 4, D - 4, 2.5)), s, size);
            }
            else
            {
                // As it prints the lid lies the other side of y 0, with the hinge at its far end and the tab in front.
                var under = parts.First(p => p.Name == "lid").Mesh.Faces.Where(t => t.All(v => v.Z < 1e-3)).SelectMany(t => t).ToList();
                double back = under.Min(v => (double)v.Y), tab = under.Max(v => (double)v.Y), t0 = under.Where(v => v.Y > 0.6).Min(v => (double)v.X), t1 = under.Where(v => v.Y > 0.6).Max(v => (double)v.X);
                var g = Field.Grid.Around(0, back, W, tab, Math.Max(0.12, Field.Grid.CellFor(Math.Max(W, D))), 1);
                var outline = Field.Of(g, (x, y) => Math.Max(Field.Rect(W / 2, back / 2, W, -back, 0.6)(x, y), Field.Rect((t0 + t1) / 2, tab / 2 - 1, t1 - t0, tab + 2, 0.6)(x, y)));
                Lid(parts, outline, Field.Of(g, Field.Rect(W / 2, -D / 2, W - 4, D - 4, 2)), s, size);
            }
        }

        // ---- the sides ----
        void Side(double wide, double high, string words, bool finish, Func<double, double, double, (double, double, double)> to)
        {
            double inset = 4.4, w = wide - 2 * inset, h = high - 5;
            if (w < 12 || h < 8) { if (words.Length > 0) throw new InvalidOperationException("This box is too small for a label. Make it bigger, or leave the label out."); return; }
            var g = GridFor(wide, high);
            var (ink, pattern) = Art(Field.Of(g, Field.Rect(wide / 2, 2.5 + h / 2, w, h, 2.2)), finish ? s.Finish : "plain", words, s.Font, 12, size, 0, false);
            Relief(parts, "box", ink, pattern, s.Colors, to);
        }
        var latched = s.Lid == "latch";
        Side(W, latched ? front - 14 : front - (s.Lid == "hinge" ? 1 : 0), s.Label.Trim(), true, (u, v, d) => (u, -d, v));
        if (s.Finish != "plain")
        {
            Side(D, sides, "", true, (u, v, d) => (W + d, u, v));
            Side(D, sides, "", true, (u, v, d) => (-d, D - u, v));
            if (s.Lid is "drop" or "slide") Side(W, sides, "", true, (u, v, d) => (W - u, D + d, v));
        }
        return parts;
    }

    /// <summary>Art standing on a face: <paramref name="to"/> takes a place on it and a distance out to where that is.</summary>
    static void Relief(List<GeneratedPart> parts, string group, Field ink, Field? pattern, int colors, Func<double, double, double, (double, double, double)> to)
    {
        void Add(string name, Field f, int filament)
        {
            var m = new Mesh().Raise(f, -0.35, Proud, 0.35).Turned(to);
            if (m.Triangles == 0) return;
            var at = parts.FindIndex(p => p.Group == group && p.Filament == filament);
            if (at >= 0) parts[at].Mesh.Merge(m); else parts.Add(new(name, m, filament, group));
        }
        Add(group + " words", ink, Words(colors));
        if (pattern != null) Add(group + " finish", pattern, Pattern(colors));
    }

    /// <summary>A box with round corners, and a lid that drops in: its lip goes inside the walls.</summary>
    static List<GeneratedPart> Drop(Spec s)
    {
        const double wall = 2, floor = 2, fit = 0.25, lidTop = 2.4, lip = 5;
        double W = s.W + 2 * wall, D = s.D + 2 * wall, top = floor + s.H;
        // The dividers, and what they refuse, as on the others.
        var plain = Generators.Box(s.W, s.D, s.H, "", s.Font, false, false, false, s.Across, s.Back);
        var g = GridFor(W, D);
        Field outer = Field.Of(g, Field.Rect(W / 2, D / 2, W, D, 4)), inner = Field.Of(g, Field.Rect(W / 2, D / 2, s.W, s.D, 2.2));
        var walls = outer.Cut(inner);
        // A dip at both ends of the rim, for the thumbs that lift the lid.
        var thumbs = Field.Of(g, (x, y) => Math.Min(Math.Min(9, D * 0.25) - Math.Abs(y - D / 2), 1.1 - Math.Min(x, W - x)));
        var box = new Mesh().Raise(outer.Grow(-0.5), 0, 0.2).Raise(outer.Grow(-0.25), 0.2, 0.4).Raise(outer, 0.4, floor).Raise(walls, floor - 0.2, top - 1.6).Raise(walls.Cut(thumbs), top - 1.8, top);
        double Divide(int i, int n, double from, double wide) => from + wide * i / n;
        for (var i = 1; i < s.Across; i++) { var x = Divide(i, s.Across, wall, s.W); box.Box(x - 0.6, wall - 0.3, floor - 0.2, x + 0.6, D - wall + 0.3, top - lip - 0.4); }
        for (var i = 1; i < s.Back; i++) { var y = Divide(i, s.Back, wall, s.D); box.Box(wall - 0.3, y - 0.6, floor - 0.2, W - wall + 0.3, y + 0.6, top - lip - 0.4); }
        var plug = inner.Grow(-fit);
        var lid = new Mesh().Raise(outer, 0, lidTop).Raise(plug.Band(0, 1.6), lidTop - 0.2, lidTop + lip - 0.6).Raise(plug.Grow(-0.35).Band(0, 1.25), lidTop + lip - 0.8, lidTop + lip);
        return [new("box", box, 1, "box"), new("lid", lid, 1, plain[^1].Group)];
    }

    /// <summary>For the preview: the lid the right way up, so its top shows, and a jar with its words to the front.</summary>
    public static List<GeneratedPart> ToShow(List<GeneratedPart> parts)
    {
        var v = parts.Where(p => p.Group == "lid").SelectMany(p => p.Mesh.Faces).SelectMany(f => f).ToList();
        if (v.Count == 0 || parts.Any(p => p.Group == "lid" && p.Filament > 1 && p.Mesh.Faces.SelectMany(f => f).Min(q => q.Z) > 1)) return parts;    // one that slides already is
        double y = v.Min(q => (double)q.Y) + v.Max(q => (double)q.Y), high = v.Max(q => (double)q.Z), cos = Math.Cos(0.55), sin = Math.Sin(0.55);
        return parts.Select(p => p.Group == "lid" ? p with { Mesh = p.Mesh.Turned((a, b, c) => (a, y - b, high - c)) }
            : p.Group == "jar" ? p with { Mesh = p.Mesh.Turned((a, b, c) => (a * cos - b * sin, a * sin + b * cos, c)) } : p).ToList();
    }

    // ---- the jar -------------------------------------------------------------------------------------------------

    public static List<GeneratedPart> Jar(JarSpec s)
    {
        var parts = Mechanical.Jar(new(s.Inside, s.High, s.Grip));
        double R = s.Inside / 2 + 2, neck = s.High - 14, size = Math.Clamp(s.Inside / 70, 0.9, 1.7), low = 4, high = neck - 3;

        // ---- round the side ----
        double around = 2 * Math.PI * R;
        if (high - low > 10 && (s.Finish != "plain" || s.Label.Trim().Length > 0))
        {
            var across = (int)Math.Round(around / Math.Max(0.14, around / 1700));
            // It opens at the back, away from the words.
            var g = new Field.Grid(-around / 2, 0, across + 1, (int)(neck / (around / across)), around / across);
            var ink = Field.Of(g, (_, y) => Math.Max(0.55 - Math.Abs(y - low), 0.55 - Math.Abs(y - high)));
            var clear = Field.Of(g, (_, _) => -9);
            var label = s.Label.Trim();
            if (label.Length > 0)
            {
                var (tw, th) = TextMesh.Measure(label, 10, s.Font);
                var cap = Math.Min(13 * size, 10 * Math.Min(around * 0.40 / tw, (high - low - 12) / th));
                if (cap < 3.4) throw new InvalidOperationException("The label is too long for this jar. Use fewer letters, or a bigger jar.");
                double w = tw * cap / 10, h = th * cap / 10, mid = (low + high) / 2;
                var (on, mw, mh) = TextMesh.Mask(label, cap, s.Font, g.Cell);
                var set = new bool[g.Count];
                int c0 = (int)Math.Round(-g.X / g.Cell - mw / 2.0), r0 = (int)Math.Round(mid / g.Cell - mh / 2.0);
                for (var r = 0; r < mh; r++) for (var c = 0; c < mw; c++) if (on[r * mw + c]) set[(r + r0) * g.W + c + c0] = true;
                // The words on a plaque of their own, with a frame.
                var plaque = Field.Of(g, Field.Rect(0, mid, w + 9, h + 8, 3));
                ink = ink.Join(Field.FromMask(g, i => set[i])).Join(plaque.Band(0, 1.1));
                clear = plaque.Grow(0.8);
            }
            Field? pattern = null;
            if (s.Finish != "plain")
                pattern = Finishes.On(g, s.Finish, (-around / 2, low, around / 2, high), 0, size, around).Keep(Field.Of(g, (_, y) => Math.Min(y - low - 1.3, high - 1.3 - y))).Cut(clear);
            Relief(parts, "jar", ink, pattern, s.Colors, (u, v, d) => ((R + d) * Math.Sin(u / R), -(R + d) * Math.Cos(u / R), v));
        }

        // ---- the lid ----
        if (s.Finish != "plain" || s.LidWords.Trim().Length > 0)
        {
            var shift = 2 * R + 8;
            var g = Field.Grid.Around(-R, -R, R, R, Math.Max(0.12, Field.Grid.CellFor(2 * R)));
            var outline = Field.Of(g, Field.Disc(0, 0, R - 0.5));
            var (ink, pattern) = Art(outline.Grow(-2), s.Finish, s.LidWords, s.Font, 14 * size, size, 0, true);
            var i = parts.FindIndex(p => p.Name == "lid");
            parts[i] = parts[i] with { Mesh = parts[i].Mesh.Shifted(-shift, 0) };
            Lid(parts, outline, ink, pattern, s.Colors);
            parts = parts.Select(p => p.Group == "lid" ? p with { Mesh = p.Mesh.Shifted(shift, 0) } : p).ToList();
        }
        return parts;
    }
}
