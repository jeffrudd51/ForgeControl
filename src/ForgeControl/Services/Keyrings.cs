namespace ForgeControl.Services;

/// <summary>
/// Keyrings with words on both sides: a beveled tag with a frame, a background in low relief and a ringed hole on the
/// left, the right or the top. The back's words are let into the bottom layers, so it prints flat without supports.
/// Sizes in mm.
/// </summary>
public static class Keyrings
{
    public const double Longest = 150;
    const double Step = 0.2, Bevel = 0.6, Deep = 0.6, HoleR = 2.5;

    public static readonly (string Text, string Tag)[] Shapes =
        [("Motel tag", "motel"), ("Luggage tag", "luggage"), ("Dog tag", "dogtag"), ("Bar", "bar"), ("Shield", "shield"), ("Hexagon", "hexagon"), ("Round", "round"), ("Heart", "heart"), ("Follows what's on it", "follow")];
    public static readonly (string Text, string Tag)[] Sides = [("Left", "left"), ("Right", "right"), ("Top", "top")];
    public static (string Text, string Tag)[] Backgrounds => Finishes.Kinds;

    /// <param name="Loop">Where the hole is, seen from the front: "left", "right", "top", or "none": a plate for a door or a desk.</param>
    /// <param name="Bolts">A plate with bolt heads in its corners (a "bar" only).</param>
    /// <param name="Raised">The front stands up from the tag; otherwise it is let in, level with it.</param>
    /// <param name="Colors">1: all one. 2: the tag; words and frame. 3: the background too. With a picture, its own colors.</param>
    public sealed record Spec(string Line1, string Line2 = "", string Back1 = "", string Back2 = "", string Font = "Segoe UI", double Cap = 9, string Shape = "motel", string Loop = "left",
        string Background = "diamond", bool Frame = true, bool Raised = true, double Thick = 3.4, int Colors = 2,
        PictureShapes.Areas? Picture = null, double PictureWide = 22, IReadOnlyList<int>? PictureOrder = null,
        bool Bolts = false, Signs.Back Behind = Signs.Back.Plain, bool Foot = false);

    public static Signs.Made Make(Spec s)
    {
        string Clean(string? t) => (t ?? "").Trim();
        var front = new[] { Clean(s.Line1), Clean(s.Line2) }.Where(t => t.Length > 0).ToArray();
        var back = new[] { Clean(s.Back1), Clean(s.Back2) }.Where(t => t.Length > 0).ToArray();
        if (front.Length == 0 && s.Picture == null) throw new InvalidOperationException("Type the words for the front, or choose a picture.");
        var plaque = s.Loop == "none";
        if (s.Cap < 4 || s.Cap > (plaque ? 50 : 20)) throw new InvalidOperationException($"Letter height is 4 to {(plaque ? 50 : 20)} mm.");
        if (s.Thick is < 2.4 or > 8) throw new InvalidOperationException("It is 2.4 to 8 mm thick.");
        // A plate's frame, bevel and background grow with its letters.
        var scale = plaque ? Math.Clamp(s.Cap / 10, 1, 2.2) : 1;
        double most = plaque ? Signs.Biggest : Longest, bevel = plaque ? Math.Round(Bevel * scale / Step) * Step : Bevel;
        var thick = Math.Max(s.Thick, s.Behind switch { Signs.Back.SmallMagnets => 3.2, Signs.Back.BigMagnets => 4.2, Signs.Back.Screws => 5.4, _ => 0 }) is var th0 ? Math.Round(Math.Max(th0, 2 * bevel + 1) / Step) * Step : 0;

        // ---- how big everything is ----
        List<(string Text, double Cap, double W, double H)> Lines(string[] text, double cap) =>
            text.Select((t, i) => { var c = i == 0 ? cap : cap * 0.62; var (w, h) = TextMesh.Measure(t, c, s.Font); return (t, c, w, h); }).ToList();
        static double Wide(List<(string Text, double Cap, double W, double H)> l) => l.Count == 0 ? 0 : l.Max(x => x.W);
        double High(List<(string Text, double Cap, double W, double H)> l) => l.Sum(x => x.H) + Math.Max(0, l.Count - 1) * s.Cap * 0.36;
        var lines = Lines(front, s.Cap);
        double picW = s.Picture != null ? s.PictureWide : 0, picH = s.Picture?.High(picW) ?? 0, wordsW = Wide(lines), wordsH = High(lines);
        var above = s.Shape is "round" or "heart" or "shield" or "hexagon";
        var gap = picW > 0 && wordsW > 0 ? Math.Max(2, s.Cap * 0.4) : 0;
        double w0 = above ? Math.Max(picW, wordsW) : picW + gap + wordsW, h0 = above ? picH + gap + wordsH : Math.Max(picH, wordsH);
        // The back's words get smaller to fit the front's room, down to 3.6 mm letters; past that the tag grows.
        var backCap = s.Cap * 0.9;
        var behind = Lines(back, backCap);
        while (behind.Count > 0 && backCap > 5.8 && (Wide(behind) > Math.Max(w0, 26) || High(behind) > Math.Max(h0, 8))) behind = Lines(back, backCap -= 0.4);
        double inW = Math.Max(Math.Max(w0, Wide(behind)), 16), inH = Math.Max(Math.Max(h0, High(behind)), 8);
        var margin = (s.Frame ? 4.2 : 3) * scale;
        var bolts = s.Bolts && s.Shape == "bar";

        // ---- the tag, with the words' middle at (0, 0) ----
        var top = s.Loop is "top" or "none";
        double side = s.Loop == "right" ? 1 : -1, half = inW / 2 + margin + (bolts ? 8 * scale : 0), tall = inH / 2 + margin + (s.Background == "plain" ? 0 : s.Background == "flames" ? 2.6 : 1.4) * scale, room = top ? 0 : 9.5, holeX = 0;
        Func<double, double, double>? plain = null;
        var inside = false;                     // the hole is in the tag itself, not in a loop on its edge
        switch (s.Shape)
        {
            case "motel":
            {
                // The widest part holds the words; both ends run to a blunt tip.
                double far = half + Math.Max(9, tall * 0.8), tip = Math.Max(5.6, tall * 0.42);
                plain = Polygon([(-half + 2, -tall), (half - 2, -tall), (far, -tip), (far, tip), (half - 2, tall), (-half + 2, tall), (-far, tip), (-far, -tip)], 2.4);
                (inside, holeX) = (!top, side * (far - 6.6));
                break;
            }
            case "luggage":
            {
                double far = half + room, cut = Math.Min(tall - 5.4, 7);
                (double, double)[] p = [(-half, -tall), (far - cut, -tall), (far, -tall + cut), (far, tall - cut), (far - cut, tall), (-half, tall)];
                plain = top ? Field.Rect(0, 0, 2 * half, 2 * tall, 3) : Polygon(side > 0 ? p : [.. p.Select(q => (-q.Item1, q.Item2))], 2);
                (inside, holeX) = (!top, side * (far - 6.6));
                break;
            }
            case "dogtag" or "bar":
            {
                var r = s.Shape == "bar" ? 3.5 * scale : tall * 0.8;
                var more = room + (s.Shape == "bar" ? 0 : tall * 0.22);
                plain = Field.Rect(side * (top ? 0 : more / 2 - (s.Shape == "bar" ? 0 : tall * 0.11)), 0, 2 * half + more + (s.Shape == "bar" ? 0 : tall * 0.22), 2 * tall, r);
                (inside, holeX) = (!top, side * (half + more - 6.6));
                break;
            }
            case "round": plain = Field.Disc(0, 0, Math.Sqrt(inW * inW + inH * inH) / 2 + margin - 1); break;
            case "shield" or "hexagon" or "heart": plain = Fitted(Outline(s.Shape), inW, inH, margin - 1.2); break;
            case "follow": margin = 2.6; break;
            default: throw new InvalidOperationException($"There's no {s.Shape} keyring.");
        }

        var reach = Math.Max(half, tall) * 2 + 24;
        var cell = Field.Grid.CellFor(reach) is var c0 && reach > 60 ? Math.Max(c0, 0.1) : 0.1;
        var g = Field.Grid.Around(-Math.Min(reach, half * 1.9 + 24), -Math.Min(reach, tall * 2.6 + 24), Math.Min(reach, half * 1.9 + 24), Math.Min(reach, tall * 2.6 + 24), cell);

        // ---- what is on it ----
        var slot = new int[g.Count];                    // on the front, the filament (0-based); 0 is the tag's own
        bool[] here = new bool[g.Count], under = new bool[g.Count];
        double wordsX = above || picW == 0 ? 0 : w0 / 2 - wordsW / 2;
        if (s.Picture is { } pic)
        {
            double x0 = above ? -picW / 2 : -w0 / 2, y0 = above ? h0 / 2 - picH : -picH / 2, to = pic.W / picW;
            var order = s.PictureOrder ?? Enumerable.Range(0, pic.Colors.Count).ToList();
            for (var i = 0; i < g.Count; i++)
            {
                int px = (int)Math.Floor((g.Px(i % g.W) - x0) * to), py = (int)Math.Floor((g.Py(i / g.W) - y0) * to);
                if (px < 0 || px >= pic.W || py < 0 || py >= pic.H || pic.Slot[py * pic.W + px] is var k && k < 0) continue;
                (here[i], slot[i]) = (true, Math.Max(0, order.ToList().IndexOf(k)));
            }
        }
        void Write(List<(string Text, double Cap, double W, double H)> text, double atX, double topY, bool mirrored)
        {
            var y = topY;
            foreach (var line in text)
            {
                var (on, w, h) = TextMesh.Mask(line.Text, line.Cap, s.Font, cell);
                int cc = (int)Math.Round((atX - line.W / 2 - g.X) / cell), rr = (int)Math.Round((y - line.H - g.Y) / cell);
                for (var r = 0; r < h; r++)
                    for (var c = 0; c < w; c++)
                    {
                        if (!on[r * w + (mirrored ? w - 1 - c : c)] || r + rr < 0 || r + rr >= g.H || c + cc < 0 || c + cc >= g.W) continue;
                        var i = (r + rr) * g.W + c + cc;
                        if (mirrored) under[i] = true; else (here[i], slot[i]) = (true, 1);
                    }
                y -= line.H + s.Cap * 0.36;
            }
        }
        Write(lines, wordsX, above ? -h0 / 2 + wordsH : wordsH / 2, false);
        Write(behind, 0, High(behind) / 2, true);

        // ---- the tag's outline and its hole ----
        var content = Field.FromMask(g, i => here[i]);
        Field plate;
        if (plain != null) plate = Field.Of(g, plain);
        else
        {
            // All one piece: the dot of an i, or a gap between two words.
            var both = back.Length > 0 ? content.Join(Field.FromMask(g, i => under[i])) : content;
            var grow = margin;
            for (; grow <= margin + 10; grow += 0.5)
            {
                var wide = grow;
                if (both.Pieces(i => both.V[i] > -wide, out _).Count(n => n * cell * cell > 1) == 1) break;
            }
            if (grow > margin + 10) throw new InvalidOperationException("The parts are too far apart to share one tag. Pick another shape, or move them closer in the picture.");
            plate = both.Grow(grow).BiggestFilled();
        }
        double hx = holeX, hy = 0;
        if (plaque) (hx, hy) = (0, 9999);
        else if (!inside)
        {
            (hx, hy) = Edge(plate, s.Loop, s.Shape == "heart" && top);
            (double ox, double oy) = top ? (0.0, 1.0) : (side, 0.0);
            (hx, hy) = (hx + ox * 2.2, hy + oy * 2.2);
            // A loop on the edge, its corners rounded into the tag.
            plate = plate.Join(Field.Of(g, (x, y) => Math.Max(Field.Disc(hx, hy, 5.4)(x, y), Field.Bar(x, y, hx, hy, hx - ox * 5, hy - oy * 5, 4.6)))).Grow(2.5).Again().Grow(-2.5).Again();
        }
        var hole = Field.Of(g, Field.Disc(hx, hy, HoleR));
        var solid = plate;
        plate = plate.Cut(hole);
        var size = plate.Bounds() ?? throw new InvalidOperationException("There's nothing to make.");
        if (size.X1 - size.X0 > most + 0.5 || size.Y1 - size.Y0 > most + 0.5)
            throw new InvalidOperationException($"This comes to {size.X1 - size.X0:0} × {size.Y1 - size.Y0:0} mm, and {most:0} mm is the most. Use fewer words or smaller letters.");

        // ---- in what color, and where ----
        var one = s.Colors <= 1;
        var accent = s.Colors >= 3 && s.Picture == null ? 2 : 0;      // the background's: 0 is the tag's own
        var frame = s.Frame ? solid.Band(bevel + 0.5, bevel + 0.5 + scale).Cut(Field.Of(g, Field.Disc(hx, hy, 5.3))) : null;
        var ringed = Field.Of(g, Field.Disc(hx, hy, 4.1)).Cut(Field.Of(g, Field.Disc(hx, hy, HoleR + 0.5))).Keep(solid.Grow(-0.9));
        var ground = solid.Grow(s.Frame ? -(bevel + 1.3 + scale) : -(bevel + 0.8)).Cut(Field.Of(g, Field.Disc(hx, hy, 5.2))).Cut(content.Grow(s.Shape == "follow" ? 0.9 : 1.3));
        Field? nuts = null, washers = null;
        if (bolts)
        {
            var spots = new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) }.Select(q => (X: q.Item1 * (half - bevel - 6.2 * scale), Y: q.Item2 * (tall - bevel - 6.2 * scale))).ToList();
            // Low plates have room for one at each end.
            if (tall - bevel - 6.2 * scale < 4.4 * scale) spots = [(-(half - bevel - 6.2 * scale), 0), (half - bevel - 6.2 * scale, 0)];
            washers = Field.Of(g, (x, y) => spots.Max(q => 4 * scale - Math.Sqrt((x - q.X) * (x - q.X) + (y - q.Y) * (y - q.Y))));
            nuts = Field.Of(g, (x, y) => spots.Max(q => Mechanical.Hex(Math.Atan2(y - q.Y, x - q.X) + 2 * Math.PI + 0.3, 5.6 * scale) - Math.Sqrt((x - q.X) * (x - q.X) + (y - q.Y) * (y - q.Y))));
            ground = ground.Cut(washers.Grow(0.8 * scale));
        }
        var pattern = s.Background == "plain" ? null : Finishes.On(g, s.Background, solid.Bounds()!.Value, (int)side, scale).Keep(ground);

        // ---- in layers, from the bed up ----
        var body = new Mesh();
        var meshes = new Mesh?[4];
        void Put(int filament, Field f, double z0, double z1, double least = 0.25)
        {
            // In one color what is raised goes a little into the tag, so it is one solid; in two they only touch.
            if (one || filament == 0) body.Raise(f, z0 - Step, z1, least);
            else (meshes[filament] ??= new Mesh()).Raise(f, z0, z1, least);
        }
        Field? low = back.Length > 0 ? Field.FromMask(g, i => under[i]).Keep(plate.Grow(-1)) : null;
        if (low != null && frame != null) low = low.Join(frame.Cut(low.Grow(0.8)));
        var words = Enumerable.Range(1, 3).Where(k => slot.Contains(k)).Select(k => (Fil: k, On: Field.FromMask(g, i => slot[i] == k).Keep(plate.Grow(-0.4)))).ToList();
        if (frame != null) words.Add((1, frame));
        if (!plaque) words.Add((accent > 0 ? accent : 1, ringed));
        var note = "";
        var opening = Signs.Openings(plate, s.Behind, ref note);
        Field? cutIn = null;
        if (!s.Raised)
        {
            foreach (var w in words) cutIn = cutIn == null ? w.On : cutIn.Join(w.On);
            if (pattern != null) cutIn = cutIn!.Join(pattern);
        }
        // The body, less the slots or holes in its back.
        void Solid(Field f, double z0, double z1, double least)
        {
            var at = z0;
            foreach (var (to, cut) in opening)
            {
                if (at >= z1 - 1e-6) return;
                if (to <= at + 1e-6) continue;
                body.Raise(f.Cut(cut), at, Math.Min(z1, to), least);
                at = Math.Min(z1, to);
            }
            if (at < z1 - 1e-6) body.Raise(f, at, z1, least);
        }
        var n = (int)Math.Round(bevel / Step);
        for (var i = 0; i < n; i++)
        {
            var f = plate.Grow(-(bevel - i * Step));
            Solid(low != null && i * Step < Deep - 1e-6 ? f.Cut(low) : f, i * Step, (i + 1) * Step, 0.25);
        }
        Solid(plate, bevel, thick - bevel, 1);
        for (var i = 0; i < n; i++)
        {
            var f = plate.Grow(-(i + 1) * Step);
            body.Raise(cutIn != null && (n - i) * Step <= Deep + 1e-6 ? f.Cut(cutIn) : f, thick - bevel + i * Step, thick - bevel + (i + 1) * Step, 0.25);
        }
        if (low != null && !one) (meshes[1] ??= new Mesh()).Raise(low, 0, Deep, 0.25);
        if (nuts != null) { Put(accent > 0 ? accent : 1, washers!, thick, thick + 0.6); Put(accent > 0 ? accent : 1, nuts, thick, thick + 2.4); }
        if (s.Raised)
        {
            foreach (var (fil, on) in words) Put(fil, on, thick, thick + (plaque ? 1.4 : 1));
            if (pattern != null) Put(accent, pattern, thick, thick + 0.4, 0.6);
        }
        else if (!one)
        {
            foreach (var (fil, on) in words) (meshes[fil] ??= new Mesh()).Raise(on, thick - Deep, thick, 0.25);
            if (pattern != null && accent > 0) (meshes[accent] ??= new Mesh()).Raise(pattern, thick - Deep, thick, 0.6);
        }

        var parts = new List<GeneratedPart> { new("tag", body, 1) };
        for (var k = 1; k < meshes.Length; k++) if (meshes[k] is { Triangles: > 0 } m) parts.Add(new($"color {k + 1}", m, k + 1));
        if (s.Foot) parts.Add(new("foot", Signs.FootFor(size.X1 - size.X0, size.Y1 - size.Y0, thick).Shifted(0, size.Y0 - 60), 1, "foot"));
        if (back.Length > 0) note += one ? "The back's words are cut in." : "The back's words are let in, smooth and level.";
        return new(parts, [], size.X1 - size.X0, size.Y1 - size.Y0, note);
    }

    /// <summary>The keyring and, below it, its back, for the preview.</summary>
    public static List<GeneratedPart> BothSides(List<GeneratedPart> parts)
    {
        var v = parts.SelectMany(p => p.Mesh.Faces).SelectMany(t => t).ToList();
        double down = v.Max(p => p.Y) - v.Min(p => p.Y) + 9, mid = v.Min(p => p.X) + v.Max(p => p.X), high = v.Max(p => p.Z);
        return [.. parts, .. parts.Select(p => p with { Mesh = p.Mesh.Turned((x, y, z) => (mid - x, y - down, high - z)) })];
    }

    /// <summary>Where a loop goes: the furthest point that way, but near the middle.</summary>
    static (double X, double Y) Edge(Field plate, string where, bool inTheDip)
    {
        var g = plate.On;
        var b = plate.Bounds() ?? throw new InvalidOperationException("There's nothing to make.");
        double midX = (b.X0 + b.X1) / 2, midY = (b.Y0 + b.Y1) / 2, best = double.NegativeInfinity;
        (double X, double Y) at = (midX, b.Y1);
        for (var i = 0; i < g.Count; i++)
        {
            if (plate.V[i] <= 0) continue;
            double x = g.Px(i % g.W), y = g.Py(i / g.W);
            if (inTheDip && Math.Abs(x - midX) > g.Cell) continue;
            var score = where switch { "left" => -x - Math.Abs(y - midY) * 0.35, "right" => x - Math.Abs(y - midY) * 0.35, _ => y - Math.Abs(x - midX) * 0.35 };
            if (score > best) (best, at) = (score, (x, y));
        }
        return at;
    }

    // ---- outlines --------------------------------------------------------------------------------------------------

    /// <summary>The distance into an outline (counterclockwise or not), its corners rounded.</summary>
    static Func<double, double, double> Polygon((double X, double Y)[] p, double round)
    {
        // Rounded by going in and out again: each corner's circle, and the straight sides between them.
        double area = 0;
        for (var i = 0; i < p.Length; i++) { var (a, b) = (p[i], p[(i + 1) % p.Length]); area += a.X * b.Y - b.X * a.Y; }
        if (area < 0) Array.Reverse(p);
        var inner = p;
        if (round > 0)
        {
            inner = new (double, double)[p.Length];
            for (var i = 0; i < p.Length; i++)
            {
                var (a, b, c) = (p[(i + p.Length - 1) % p.Length], p[i], p[(i + 1) % p.Length]);
                double l1 = Math.Sqrt((b.X - a.X) * (b.X - a.X) + (b.Y - a.Y) * (b.Y - a.Y)), l2 = Math.Sqrt((c.X - b.X) * (c.X - b.X) + (c.Y - b.Y) * (c.Y - b.Y));
                (double X, double Y) n1 = (-(b.Y - a.Y) / l1, (b.X - a.X) / l1), n2 = (-(c.Y - b.Y) / l2, (c.X - b.X) / l2);
                var k = round / (1 + n1.X * n2.X + n1.Y * n2.Y);
                inner[i] = (b.X + (n1.X + n2.X) * k, b.Y + (n1.Y + n2.Y) * k);
            }
        }
        return (x, y) =>
        {
            var (near, odd) = (double.MaxValue, false);
            for (int i = 0, j = inner.Length - 1; i < inner.Length; j = i++)
            {
                double ex = inner[j].X - inner[i].X, ey = inner[j].Y - inner[i].Y, wx = x - inner[i].X, wy = y - inner[i].Y;
                var t = Math.Clamp((wx * ex + wy * ey) / (ex * ex + ey * ey), 0, 1);
                near = Math.Min(near, (wx - ex * t) * (wx - ex * t) + (wy - ey * t) * (wy - ey * t));
                if (inner[i].Y > y != inner[j].Y > y && x < ex * (y - inner[i].Y) / (inner[j].Y - inner[i].Y) + inner[i].X) odd = !odd;
            }
            return (odd ? Math.Sqrt(near) : -Math.Sqrt(near)) + round;
        };
    }

    /// <summary>A shape's outline, about 1 across.</summary>
    static (double X, double Y)[] Outline(string shape)
    {
        if (shape == "hexagon") return Enumerable.Range(0, 6).Select(i => (0.58 * Math.Cos(i * Math.PI / 3), 0.58 * Math.Sin(i * Math.PI / 3))).ToArray();
        if (shape == "heart")
            return Enumerable.Range(0, 120).Select(i => 2 * Math.PI * i / 120).Select(t => (16 * Math.Pow(Math.Sin(t), 3) / 32,
                (13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t) + 2.5) / 32)).ToArray();
        // A shield: a small peak in the middle of its top, straight shoulders, and curved sides to a point.
        var half = new List<(double X, double Y)> { (0, 0.56), (0.24, 0.49), (0.47, 0.50), (0.48, 0.10) };
        for (var i = 1; i <= 14; i++) { var t = i / 14.0; half.Add((0.48 * Math.Cos(t * Math.PI / 2) * (1 - 0.12 * t), 0.10 - 0.72 * Math.Pow(Math.Sin(t * Math.PI / 2), 1.15))); }
        half[^1] = (0, -0.62);
        return [.. half, .. half.Skip(1).SkipLast(1).Reverse().Select(p => (-p.X, p.Y))];
    }

    /// <summary>The smallest copy of an outline a box fits in with <paramref name="margin"/> to spare; the box's middle is (0, 0).</summary>
    static Func<double, double, double> Fitted((double X, double Y)[] outline, double w, double h, double margin)
    {
        var f = Polygon([.. outline], 0);
        double best = double.MaxValue, lift = 0;
        for (var u = -0.2; u <= 0.25; u += 0.025)
        {
            double lo = 1, hi = 400;
            for (var i = 0; i < 22; i++)
            {
                var s = (lo + hi) / 2;
                var fits = Enumerable.Range(0, 13).All(k =>
                    f((k / 6.0 - 1) * w / 2 / s, h / 2 / s + u) * s >= margin && f((k / 6.0 - 1) * w / 2 / s, -h / 2 / s + u) * s >= margin);
                if (fits) hi = s; else lo = s;
            }
            if (hi < best) (best, lift) = (hi, u);
        }
        return Polygon([.. outline.Select(p => (p.X * best, (p.Y - lift) * best))], 0);
    }
}
