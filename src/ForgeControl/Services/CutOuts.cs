using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// Openwork ornaments: a frame with a name standing on a bar across it, and snowflakes, stars or firs in the gaps. All of
/// it holds together as one piece. Prints flat without supports. Sizes in mm.
/// </summary>
public static class CutOuts
{
    public static readonly (string Text, string Tag)[] Frames =
        [("Ball", "ball"), ("Ball with a bow", "bow"), ("Teardrop", "drop"), ("Lantern", "lantern"), ("Bell", "bell"), ("Christmas tree", "tree"), ("Cabin", "house")];
    /// <summary>What is round the name. The first six hold it between two bars.</summary>
    public static readonly (string Text, string Tag)[] Fills =
        [("Big snowflake", "flake"), ("Frost and stars", "frost"), ("Trees and snowflakes", "trees"), ("Snowflake trio", "trio"), ("Holly", "holly"), ("Scrolls", "scrolls"),
         ("Firs and a heart", "heart"), ("Snowy firs", "woods"), ("Falling snowflakes", "flakes"), ("Stars", "stars")];
    static bool TwoBars(string fill) => fill is "flake" or "frost" or "trees" or "trio" or "holly" or "scrolls";

    /// <param name="Line2">A year or a few words on a second bar below the name.</param>
    public sealed record Spec(string Frame = "ball", string Fill = "flakes", string Name = "", string Line2 = "", string Font = "Segoe Script", double Size = 90, double Thick = 3, bool Tilt = false, int Colors = 2);

    const double Lift = 0.8;

    public static Signs.Made Make(Spec s)
    {
        if (s.Size is < 60 or > 200) throw new InvalidOperationException("An ornament is 60 to 200 mm.");
        if (s.Thick is < 2 or > 6) throw new InvalidOperationException("A cut-out ornament is 2 to 6 mm thick.");
        if (!Frames.Any(f => f.Tag == s.Frame)) throw new InvalidOperationException($"There's no {s.Frame} ornament.");
        if (!Fills.Any(f => f.Tag == s.Fill)) throw new InvalidOperationException($"There's no {s.Fill} design.");
        string name = (s.Name ?? "").Trim(), more = (s.Line2 ?? "").Trim();
        if (name.Length == 0) throw new InvalidOperationException("Type a name for it.");
        double u = s.Size / 100, cell = Math.Max(0.1, Field.Grid.CellFor(s.Size * 1.2));
        var g = Field.Grid.Around(-60 * u, -56 * u, 60 * u, 74 * u, cell, 1);
        var (shape, extra) = OrnamentArt.Frame(s.Frame, g, u);
        var outer = Field.FromMask(g, i => shape[i]);
        double wide = Math.Max(2.6, 4.6 * u), bar = Math.Max(1.8, 2.3 * u), line = Math.Max(1.25, 1.35 * u);
        var inside = outer.Grow(-wide).Again();
        var frame = outer.Cut(inside).Join(Field.FromMask(g, i => extra[i]));
        double lean = s.Tilt ? 7 * Math.PI / 180 : 0, cos = Math.Cos(lean), sin = Math.Sin(lean);

        // ---- the name: as big as fits, standing on the bar ----
        const double cap = 10;
        var two = TwoBars(s.Fill);
        var ink = Written(name, cap, s.Font, 0.05, !two);
        var baseline = Baseline(ink);
        var edge = new List<(double X, double Y)>();
        for (var r = 0; r < ink.H; r += 6)
            for (var c = 0; c < ink.W; c++)
                if (ink.On[r * ink.W + c] && (c == 0 || c == ink.W - 1 || !ink.On[r * ink.W + c - 1] || !ink.On[r * ink.W + c + 1])) edge.Add(((c - ink.W / 2.0) * 0.05, (r - baseline) * 0.05));
        (double K, double Y) best = (0, 0);
        var most = (two ? 21 : 25) * u / cap;
        // Between two bars it is the middle of the letters that is tried up and down; on one, their feet.
        double liked = two ? 0 : -4;
        for (var y = two ? -12.0 : -20.0; y <= (two ? 6 : 12); y += 1)
        {
            double lo = 0, hi = most;
            for (var n = 0; n < 11; n++)
            {
                double k = (lo + hi) / 2, up = y * u - (two ? 0.45 * cap * k : 0);
                // The first and last letters may just touch the frame.
                if (edge.All(p => inside.At((p.X * cos - p.Y * sin) * k, up + (p.X * sin + p.Y * cos) * k) > -0.8 * u)) lo = k; else hi = k;
            }
            if (lo > best.K * 1.02 || lo > best.K * 0.985 && Math.Abs(y - liked) < Math.Abs(best.Y - liked)) best = (lo, y);
        }
        if (best.K * cap < 5) throw new InvalidOperationException("The name is too long for this one. Make it shorter, or make the ornament bigger.");
        double k0 = best.K, y0 = best.Y * u - (two ? 0.45 * cap * best.K : 0);
        var big = Written(name, cap * k0, s.Font, cell, !two);
        double foot = Baseline(big);
        var letters = Field.FromMask(g, i =>
        {
            double x = g.Px(i % g.W), y = g.Py(i / g.W) - y0;
            int c = (int)Math.Round((x * cos + y * sin) / cell + big.W / 2.0), r = (int)Math.Round((-x * sin + y * cos) / cell + foot);
            return c >= 0 && r >= 0 && c < big.W && r < big.H && big.On[r * big.W + c];
        }, 0.8).Grow(0.12 + 0.012 * s.Size / 9);
        Field Across(double y, double half) => Field.Of(g, (px, py) => half - Math.Abs(-px * sin + (py - y) * cos)).Keep(outer.Grow(-wide / 2));
        // A little into the letters' feet, so round ones hold too.
        var bars = Across(y0 - bar / 2 + 0.09 * cap * k0, bar / 2);
        var upper = y0 + 0.93 * cap * k0;
        if (two) bars = bars.Join(Across(upper, bar / 2));
        letters = letters.Keep(outer.Grow(-0.6));
        // The dot on an i holds on to its own letter.
        letters = Tie(letters.Join(bars), line).Cut(bars).Again().Join(letters);

        // ---- the second line, raised on a bar of its own ----
        Field? words = null;
        if (more.Length > 0)
        {
            double high = Math.Max(6.2, 8.4 * u), y = 0, size = 0, first = y0 - bar / 2 - Math.Max(13 * u, 0.55 * cap * k0) - high / 2;
            var (tw, _) = TextMesh.Measure(more, 10, "Segoe UI");
            // Where it is wide enough, as near as can be to the best place.
            foreach (var off in new[] { 0, -2, 2, -4, 4, -6, 6, -9, -12, -15, -18, -22 })
            {
                double at = first + off * u, half = 60 * u;
                foreach (var side in new[] { -1, 1 })
                {
                    var x = 0.0;
                    while (x < half && Math.Min(outer.At(side * x * cos, at + side * x * sin - high / 2), outer.At(side * x * cos, at + side * x * sin + high / 2)) > 1) x += 0.3;
                    half = Math.Min(half, x);
                }
                var fits = Math.Min(high * 0.56, 10 * 2 * (half - 0.8) / tw);
                if (fits > size + 0.4) (size, y) = (fits, at);
            }
            if (size < 2.8) throw new InvalidOperationException("The second line is too long for this one. Use fewer words, or leave it empty.");
            bars = bars.Join(Across(y, high / 2));
            var m = TextMesh.Mask(more, size, "Segoe UI", cell);
            words = Field.FromMask(g, i =>
            {
                double px = g.Px(i % g.W), py = g.Py(i / g.W) - y;
                int c = (int)Math.Round((px * cos + py * sin) / cell + m.W / 2.0), r = (int)Math.Round((-px * sin + py * cos) / cell + m.H / 2.0);
                return c >= 0 && r >= 0 && c < m.W && r < m.H && m.On[r * m.W + c];
            }, 0.6);
        }

        // ---- what fills the gaps ----
        var holds = frame.Join(bars);
        var drawn = OrnamentArt.Filling(s.Fill, holds.Again(), letters.Again(), inside, y0 - bar / 2, two ? upper + bar / 2 : y0, u, line);
        var art = Field.FromMask(g, i => drawn[i], 0.7).Keep(outer.Grow(-1)).Cut(letters.Grow(0.7));

        // ---- the ring ----
        double hx = 0, hy = 74 * u;
        var top = frame.BiggestFilled();
        while (hy > 0 && top.At(hx, hy) < 0) hy -= cell;
        var stem = hy;
        hy += 2.4;
        var ring = Field.Of(g, (x, y) => Math.Max(Field.Disc(hx, hy, 5)(x, y), Field.Bar(x, y, hx, hy, hx, stem - 2, 4)));
        var hole = Field.Of(g, Field.Disc(hx, hy, 2.4));
        frame = frame.Join(ring).Cut(hole);

        // ---- one piece: whatever is loose is tied to what is nearest ----
        var solid = Tie(frame.Join(bars).Join(letters).Join(art), line);
        solid = solid.Grow(0.2).Again().Grow(-0.2).Cut(hole).Again();
        // Where two things only just touch, a proper joint: the first layer is a little smaller all round.
        solid = solid.Join(Tie(solid.Grow(-0.45).Again(), line)).Cut(hole).Again();
        var lowest = solid.Grow(-0.3);
        var sizes = lowest.Pieces(i => lowest.V[i] > 0, out var label);
        if (sizes.Count > 1) { var main = sizes.IndexOf(sizes.Max()); for (var i = 0; i < label.Length; i++) if (label[i] >= 0 && label[i] != main) lowest.V[i] = -lowest.V[i]; }
        var strong = frame.Join(bars).Keep(solid);
        var low = s.Thick - 0.8;
        var colors = Math.Clamp(s.Colors, 1, 3);
        // A fine groove all round the frame, and a softened edge on the letters.
        var groove = outer.Again().Band(wide / 2 - 0.45, wide / 2 + 0.45).Cut(letters.Grow(0.7)).Cut(bars).Cut(Field.FromMask(g, i => extra[i]).Grow(0.5)).Cut(ring.Grow(0.5));
        var body = new Mesh().Raise(lowest, 0, 0.2).Raise(solid, 0.2, colors == 3 ? low - 0.6 : low).Raise(strong.Join(letters.Keep(solid)), low, s.Thick - 0.4, 0.2).Raise(strong.Join(letters.Keep(solid)).Cut(groove), s.Thick - 0.4, s.Thick, 0.2);
        var parts = new List<GeneratedPart>();
        if (colors == 3)
        {
            // The filling's top in its own color; the rest goes on up.
            var own = solid.Cut(strong).Cut(letters);
            body.Raise(solid.Cut(own), low - 0.6, low, 0.2);
            parts.Add(new("filling", new Mesh().Raise(own, low - 0.6, low, 0.2), 3));
        }
        parts.Insert(0, new("ornament", body, 1));
        var name2 = new Mesh().Raise(letters.Keep(solid.Grow(-0.05)), s.Thick, s.Thick + Lift - 0.2, 0.2).Raise(letters.Keep(solid.Grow(-0.05)).Grow(-0.15), s.Thick + Lift - 0.2, s.Thick + Lift, 0.2);
        if (words != null) name2.Raise(words.Keep(strong), s.Thick, s.Thick + Lift, 0.1);
        parts.Insert(1, new("name", name2, colors > 1 ? 2 : 1));
        var b = solid.Bounds()!.Value;
        return new(parts, OrnamentArt.CutOutLook, b.X1 - b.X0, b.Y1 - b.Y0, "");
    }

    /// <summary>The name's ink. A family's name with The before it goes on two lines where there is room: a small The, let down onto the name.</summary>
    static (bool[] On, int W, int H) Written(string name, double cap, string font, double cell, bool stack)
    {
        if (!stack || !name.StartsWith("The ", StringComparison.OrdinalIgnoreCase) || name.Length < 6) return TextMesh.Mask(name, cap, font, cell);
        var main = TextMesh.Mask(name[4..].Trim(), cap, font, cell);
        var the = TextMesh.Mask(name[..3], cap * 0.55, font, cell);
        int left = Math.Max(0, (int)(main.W * 0.56 - the.W / 2.0)), w = Math.Max(main.W, left + the.W), drop = main.H;
        bool Hits(int at)
        {
            var n = 0;
            for (var c = 0; c < the.W; c++)
                for (var r = 0; r < the.H; r++)
                    if (the.On[r * the.W + c] && r + at < main.H && c + left < main.W && main.On[(r + at) * main.W + c + left]) n++;
            return n * cell * cell > cap * cap * 0.004;
        }
        while (drop > 0 && !Hits(drop)) drop--;
        var h = Math.Max(main.H, drop + the.H);
        var on = new bool[w * h];
        for (var r = 0; r < main.H; r++) for (var c = 0; c < main.W; c++) on[r * w + c] = main.On[r * main.W + c];
        for (var r = 0; r < the.H; r++) for (var c = 0; c < the.W; c++) if (the.On[r * the.W + c]) on[(r + drop) * w + c + left] = true;
        return (on, w, h);
    }

    /// <summary>The row most letters stand on: where the ink sets in, seen from below.</summary>
    static int Baseline((bool[] On, int W, int H) m)
    {
        var rows = Enumerable.Range(0, m.H).Select(r => Enumerable.Range(0, m.W).Count(c => m.On[r * m.W + c])).ToArray();
        int step = Math.Max(1, m.H / 40), at = 0;
        double most = 0;
        for (var r = 0; r < m.H * 0.55; r++)
        {
            double above = 0, below = 0;
            for (var k = 0; k < step; k++) { above += rows[Math.Min(m.H - 1, r + k)]; below += r - 1 - k >= 0 ? rows[r - 1 - k] : 0; }
            if (above - below > most) (most, at) = (above - below, r);
        }
        return at;
    }

    static Field Tie(Field f, double wide)
    {
        for (var turn = 0; turn < 40; turn++)
        {
            var sizes = f.Pieces(i => f.V[i] > 0, out var label);
            if (sizes.Count <= 1) break;
            var main = sizes.IndexOf(sizes.Max());
            var other = Enumerable.Range(0, sizes.Count).Where(i => i != main).MaxBy(i => sizes[i]);
            var g = f.On;
            if (sizes[other] * g.Cell * g.Cell < 0.5) { f = f.Keep(Field.FromMask(g, i => label[i] == main, 0).Grow(g.Cell)); break; }
            var gap = Field.Squares(g, i => label[i] == main);
            var from = Enumerable.Range(0, g.Count).Where(i => label[i] == other).MinBy(i => gap[i]);
            double x = g.Px(from % g.W), y = g.Py(from / g.W), near = double.MaxValue;
            var to = from;
            for (var i = 0; i < g.Count; i++)
                if (label[i] == main) { double dx = g.Px(i % g.W) - x, dy = g.Py(i / g.W) - y, d = dx * dx + dy * dy; if (d < near) (near, to) = (d, i); }
            double tx = g.Px(to % g.W), ty = g.Py(to / g.W), len = Math.Max(0.01, Math.Sqrt(near)), ux = (tx - x) / len, uy = (ty - y) / len;
            f = f.Join(Field.Of(g, (px, py) => Field.Bar(px, py, x - ux * 0.8, y - uy * 0.8, tx + ux * 0.8, ty + uy * 0.8, wide / 2)));
        }
        return f;
    }
}

public static partial class OrnamentArt
{
    internal static List<PictureColors.Rgb> CutOutLook => [C(0xD8B98C), Red, Snow];

    /// <summary>A cut-out's outline, filled, and what stands on it.</summary>
    internal static (bool[] Shape, bool[] Extra) Frame(string kind, Field.Grid g, double unit) => TextMesh.OnSta(() =>
    {
        Geometry shape = kind switch
        {
            "drop" => Poly([.. Curve(false, (0, 48), (5, 44), (14, 36), (32, 24), (43, 7), (40, -10), (25, -25), (10, -36), (3.6, -46), (0, -52)), .. Curve(false, (0, -52), (-3.6, -46), (-10, -36), (-25, -25), (-40, -10), (-43, 7), (-32, 24), (-14, 36), (-5, 44), (0, 48))]),
            "lantern" => Poly((-13, 48), (13, 48), (42, 22), (42, -22), (13, -50), (-13, -50), (-42, -22), (-42, 22)),
            "bell" => Joined(Poly([.. Curve(false, (0, 47), (13, 44), (24, 33), (28, 14), (31, -8), (38, -24), (47, -33)), (47, -39), (-47, -39), .. Curve(false, (-47, -33), (-38, -24), (-31, -8), (-28, 14), (-24, 33), (-13, 44), (0, 47))])),
            "tree" => Poly((0, 52), (18, 24), (12, 24), (34, -4), (26, -4), (50, -40), (-50, -40), (-26, -4), (-34, -4), (-12, 24), (-18, 24)),
            "house" => Poly((0, 50), (50, 10), (43, 5), (43, -46), (-43, -46), (-43, 5), (-50, 10)),
            _ => Disc(0, 0, 48),
        };
        var extra = kind switch
        {
            "bow" => Joined(Line(3.6, [.. Curve(true, (0, 49), (12, 57), (25, 61), (30, 55), (25, 47), (12, 47))]), Line(3.6, [.. Curve(true, (0, 49), (-12, 57), (-25, 61), (-30, 55), (-25, 47), (-12, 47))]),
                Box(-5.5, 44, 5.5, 55, 3), Taper(4.4, 3, (3, 48), (12, 44), (18, 36.5)), Taper(4.4, 3, (-3, 48), (-12, 44), (-18, 36.5))),
            "bell" => Joined(Disc(0, -42, 7.5), Box(-7.5, -42, 7.5, -37)),
            "tree" => Box(-7, -51, 7, -38, 1),
            "house" => Box(20, 28, 30, 46),
            _ => Box(-7, 44, 7, 50, 1.5),
        };
        return (Mask(shape, null, g, unit), Mask(extra, null, g, unit));
    });

    /// <summary>A leaf of holly from its foot, with a slit down the middle.</summary>
    static Geometry HollyLeaf(double x, double y, double way, double len, double slit)
    {
        (double T, double W)[] side = [(0, 0.05), (0.10, 0.30), (0.17, 0.72), (0.27, 0.46), (0.36, 0.48), (0.45, 1.0), (0.56, 0.56), (0.64, 0.52), (0.74, 0.76), (0.83, 0.30), (1, 0)];
        double w = len * 0.27;
        var p = Curve(false, [.. side.Select(q => (q.T * len, q.W * w))]);
        var leaf = Poly([.. p, .. p.AsEnumerable().Reverse().Select(q => (q.X, -q.Y))]);
        return Placed(Less(leaf, Line(slit, (len * 0.16, 0), (len * 0.78, 0))), x, y, 1, way * 180 / Math.PI);
    }

    static (double X, double Y)[] FirLine(double x, double y, double high, double wide) =>
        new[] { (0.0, 1.0), (0.20, 0.66), (0.12, 0.66), (0.36, 0.34), (0.22, 0.34), (0.5, 0.0), (-0.5, 0.0), (-0.22, 0.34), (-0.36, 0.34), (-0.12, 0.66), (-0.20, 0.66) }.Select(q => (x + q.Item1 * wide, y + q.Item2 * high)).ToArray();

    /// <summary>
    /// What is round the name, under <paramref name="under"/> and over <paramref name="over"/>: drawings that run from the
    /// bars to the frame, and snowflakes, scrolls or stars put where they reach something that holds, a pair at a time.
    /// </summary>
    internal static bool[] Filling(string kind, Field holds, Field name, Field inside, double under, double over, double u, double line)
    {
        var g = holds.On;
        var strokes = new List<(double Wide, (double X, double Y)[] P)>();
        var shapes = new List<Func<Geometry>>();
        var free = holds.With(v => -v).Keep(name.With(v => -v - (float)(1.2 * u))).Keep(inside.Grow(0.5));
        // How far it is from a point to the frame, a bar or the name.
        double Far(double x, double y, double way)
        {
            double d = 1.2;
            while (d < 90 * u && holds.At(x + d * Math.Cos(way), y + d * Math.Sin(way)) < 0 && name.At(x + d * Math.Cos(way), y + d * Math.Sin(way)) < -0.6 * u) d += 0.2;
            return d;
        }
        void Draw(Func<Geometry> shape)
        {
            shapes.Add(shape);
            var on = TextMesh.OnSta(() => Mask(shape(), null, g, 1));
            free = free.Keep(Field.FromMask(g, i => on[i], 0).With(v => -v - (float)(0.9 * u)));
        }

        // ---- half a snowflake growing from a bar to the frame ----
        // Main arms with pairs of twigs, longest in the middle and all at 60 degrees, joined by a facet near the middle.
        void Half(double y, int up, double[] main, double[] small, (double At, double Len)[] twigs, double wide, bool dots, double facet)
        {
            (double X, double Y) At(double way, double d) => (d * Math.Cos(way), y + d * Math.Sin(way));
            // A letter's tail close to the middle doesn't stop an arm: it goes on past it.
            double Reach(double degrees)
            {
                double way = up * degrees * Math.PI / 180, d = 1.2;
                while (d < 90 * u && holds.At(d * Math.Cos(way), y + up * 0.3 + d * Math.Sin(way)) < 0) d += 0.2;
                return d;
            }
            var least = main.Min(Reach);
            void Dot((double X, double Y) p, double w) => strokes.Add((w, [p, (p.X + 0.01, p.Y)]));
            foreach (var degrees in main)
            {
                double way = up * degrees * Math.PI / 180, len = Reach(degrees);
                strokes.Add((wide, [(0, y), At(way, len + 1)]));
                foreach (var (at, part) in twigs)
                    foreach (var side in new[] { -1, 1 })
                    {
                        var (x0, y0) = At(way, at * len);
                        double w2 = way + side * Math.PI / 3, room = Far(x0, y0, w2), l = Math.Min(part * least, room > part * least + 1.6 * u ? 99 : room - 1.4 * u);
                        if (l < 2 * u) continue;
                        (double X, double Y) end = (x0 + l * Math.Cos(w2), y0 + l * Math.Sin(w2));
                        strokes.Add((wide * 0.86, [(x0, y0), end]));
                        if (dots) Dot(end, wide * 1.6);
                    }
            }
            foreach (var degrees in small)
            {
                double way = up * degrees * Math.PI / 180, len = Math.Min(Reach(degrees) - 2 * u, least * 0.60);
                strokes.Add((wide * 0.86, [(0, y), At(way, len)]));
                Dot(At(way, len), wide * 2.1);
            }
            if (facet > 0)
            {
                var ways = main.Concat(small).OrderBy(d => d).ToArray();
                strokes.Add((wide * 0.86, [.. ways.Select(d => At(up * d * Math.PI / 180, least * (main.Contains(d) ? facet : facet * 0.72)))]));
            }
        }

        // ---- packed in the gaps ----
        void Pack(string what, Func<double, double, bool> where, double biggest, double least, int count)
        {
            int points = what is "star" or "solid" ? 5 : what == "scroll" ? 12 : 6;
            var turnBy = 2 * Math.PI / points;
            for (var n = 0; n < count; n++)
            {
                (double Score, double X, double Y, double R, double Turn, double[] Arms) best = (0, 0, 0, 0, 0, []);
                for (var y = -52 * u; y < 52 * u; y += 1.2 * u)
                    for (var x = 0.0; x < 50 * u; x += 1.2 * u)
                    {
                        if (!where(x, y)) continue;
                        // One in the middle, or two alike.
                        var room = Math.Min(free.At(x, y), free.At(-x, y));
                        if (x > 0) room = Math.Min(room, x - 0.45 * u);
                        if (room < least) continue;
                        var r = Math.Min(room, biggest);
                        for (var k = 0; k < (what == "scroll" ? 1 : 6); k++)
                        {
                            var turn = (x == 0 ? Math.PI / 2 : 0) + turnBy * k / 6;
                            if (x == 0 && k % 3 != 0) continue;
                            var arms = new double[points];
                            var held = 0;
                            for (var a = 0; a < points; a++)
                            {
                                double dx = Math.Cos(turn + a * turnBy), dy = Math.Sin(turn + a * turnBy), d = r, to = what is "scroll" or "solid" ? r + 0.9 * u : r * 1.42;
                                while (d < to && free.At(x + dx * d, y + dy * d) > 0) d += 0.25;
                                if (d < to && holds.At(x + dx * (d + 0.6), y + dy * (d + 0.6)) > -0.3) { arms[a] = d + 1; held++; }
                            }
                            if (held < (what == "solid" ? 1 : 2)) continue;
                            var score = r / u + 1.8 * Math.Min(held, 4);
                            if (score > best.Score + 1e-6) best = (score, x, y, r, turn, arms);
                        }
                    }
                if (best.Score == 0) return;
                foreach (var flip in best.X == 0 ? new[] { 1 } : [1, -1]) Put(what, best.X, best.Y, best.R, best.Turn, best.Arms, flip, n);
                var (cx, cy, cr) = (best.X, best.Y, best.R);
                free = free.Keep(Field.Of(g, (x, y) => Math.Min(Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)), Math.Sqrt((x + cx) * (x + cx) + (y - cy) * (y - cy))) - cr - (what == "scroll" ? 0.2 : 0.9) * u));
            }
        }
        void Put(string what, double cx, double cy, double r, double turn, double[] reach, int flip, int n)
        {
            int points = reach.Length;
            var turnBy = 2 * Math.PI / points;
            (double X, double Y) At(double a, double d) => (flip * (cx + d * Math.Cos(a)), cy + d * Math.Sin(a));
            if (what == "solid") { var (sx, sy) = At(0, 0); shapes.Add(() => Rays(sx, sy, r + 0.6, r * 0.46, 5, flip * (turn - Math.PI / 2))); return; }
            if (what == "scroll")
            {
                // Round once, touching what is near, then in to a round end.
                double from = Enumerable.Range(0, points).Where(a => reach[a] > 0).Select(a => turn + a * turnBy).First(), turns = r < 6 * u ? 1.5 : 2.1;
                var p = Enumerable.Range(0, 90).Select(i => i / 89.0).Select(q => At(from + q * turns * 2 * Math.PI, q < 0.42 ? r + line * 0.2 : r + line * 0.2 - (r * 0.80) * (q - 0.42) / 0.58)).ToArray();
                strokes.Add((line * 1.25, p));
                strokes.Add((Math.Max(line * 1.9, r * 0.30), [p[^1], (p[^1].X + 0.01, p[^1].Y)]));
                return;
            }
            for (var a = 0; a < points; a++)
            {
                double way = turn + a * turnBy, tip = Math.Max(r * 0.96, reach[a]);
                if (what == "star")
                {
                    strokes.Add((line * 1.15, [At(way - turnBy / 2, r * 0.42), At(way, r), At(way + turnBy / 2, r * 0.42)]));
                    if (reach[a] > 0) strokes.Add((line, [At(way, r * 0.9), At(way, tip)]));
                    continue;
                }
                strokes.Add((line, [At(0, 0), At(way, tip)]));
                void Twigs(double at, double len)
                {
                    var (x, y) = (cx + at * r * Math.Cos(way), cy + at * r * Math.Sin(way));
                    foreach (var side in new[] { -1, 1 })
                        strokes.Add((line * 0.95, [(flip * x, y), (flip * (x + len * r * Math.Cos(way + side * Math.PI / 3)), y + len * r * Math.Sin(way + side * Math.PI / 3))]));
                }
                if (r < 5.4 * u) { if (reach[a] == 0) strokes.Add((line * 1.7, [At(way, tip), At(way, tip + 0.01)])); }
                else if (r < 8.6 * u) Twigs(0.56, 0.34);
                else if (n % 2 == 0)
                {
                    // The big ones: a star in the middle and a pair of twigs.
                    Twigs(0.68, 0.30);
                    strokes.Add((line * 0.95, [At(way, r * 0.46), At(way + turnBy / 2, r * 0.25), At(way + turnBy, r * 0.46)]));
                }
                else { Twigs(0.46, 0.30); Twigs(0.74, 0.22); }
            }
        }
        bool Over(double x, double y) => y > over;
        bool Under(double x, double y) => y < under;
        bool Any(double x, double y) => true;

        double Top(double x) => over + Far(x, over + 0.3, Math.PI / 2) + 0.3;
        double Floor(double x) => under - Far(x, under - 0.3, -Math.PI / 2) - 0.3;
        void FirAt(double x, double part, double wide, bool hollow = false)
        {
            // A pair is a pair: a letter's tail in the way of one keeps both out.
            double foot = Floor(x), high = Math.Min(under - foot, under - Floor(-x)) * part;
            if (high < 8 * u) return;
            var p = FirLine(x, foot - 0.8 * u, high + 0.8 * u, Math.Min(wide * u, high * 0.72));
            Draw(() => Joined(Poly(p), Line(line, [.. p, p[0]])));
        }

        switch (kind)
        {
            case "flake":
                foreach (var (y, up) in new[] { (over, 1), (under, -1) }) Half(y, up, [90, 32, 148], [61, 119], [(0.46, 0.20), (0.63, 0.27), (0.80, 0.17)], line * 1.12, false, 0.34);
                break;
            case "frost":
                foreach (var (y, up) in new[] { (over, 1), (under, -1) }) Half(y, up, [90, 57, 123, 24, 156], [], [(0.50, 0.15), (0.70, 0.17), (0.87, 0.09)], line, true, 0.26);
                Pack("solid", (_, y) => y > under && y < over, 4.2 * u, 2.6 * u, 2);
                break;
            case "trees":
            {
                double top = Top(0), high = top - over;
                var p = FirLine(0, over - 0.4, high + 0.6 * u, Math.Min(34 * u, high * 0.95));
                Draw(() => Line(line * 1.5, [.. p, p[0]]));
                FirAt(0, 0.96, 24);
                Pack("flake", Any, 9.5 * u, 4.6 * u, 6);
                break;
            }
            case "trio":
                Pack("flake", (x, y) => x == 0 && Over(x, y), 16 * u, 6 * u, 1);
                Pack("flake", (x, y) => x == 0 && Under(x, y), 14 * u, 6 * u, 1);
                Pack("flake", Any, 9.5 * u, 4.6 * u, 6);
                break;
            case "holly":
            {
                double top = Top(0), mid = over + (top - over) * 0.56;
                strokes.Add((line * 1.3, [(0, top + 0.8), (0, over - 0.4)]));
                // Leaves on short stalks, so each can be seen; their tips hold on to the frame.
                void Leaf(double y, double way, double stalk)
                {
                    double a = way * Math.PI / 180, from = stalk * u, len = Math.Min(38 * u, Far(0, y, a) + 1.2) - from;
                    if (len < 8 * u) return;
                    strokes.Add((line * 1.2, [(0, y), ((from + len * 0.1) * Math.Cos(a), y + (from + len * 0.1) * Math.Sin(a))]));
                    Draw(() => HollyLeaf(from * Math.Cos(a), y + from * Math.Sin(a), a, len, Math.Max(0.9, 1.1 * u)));
                }
                foreach (var way in new[] { 14.0, 166 }) Leaf(mid, way, 3);
                // Three berries where the leaves meet.
                foreach (var (x, y) in new[] { (-3.3, -5.2), (3.3, -5.2), (0.0, -10.2) }) if (mid + y * u > over + 1) Draw(() => Disc(x * u, mid + y * u, 3.5 * u));
                Leaf(under - 0.3, -90, 5);
                Leaf(under - 0.3, -33, 6);
                Leaf(under - 0.3, -147, 6);
                Pack("flake", Any, 8 * u, 4.6 * u, 3);
                break;
            }
            case "scrolls":
                Pack("scroll", Over, 11.5 * u, 3.5 * u, 5);
                Pack("scroll", Under, 11.5 * u, 3.5 * u, 5);
                break;
            case "heart":
            {
                double foot = Floor(0), high = under - foot, w = Math.Min(high * 1.08, 36 * u) / 2;
                var p = Enumerable.Range(0, 97).Select(i => i / 96.0 * 2 * Math.PI)
                    .Select(a => (X: 16 * Math.Pow(Math.Sin(a), 3), Y: 13 * Math.Cos(a) - 5 * Math.Cos(2 * a) - 2 * Math.Cos(3 * a) - Math.Cos(4 * a)))
                    .Select(q => (q.X / 16 * w, foot + 0.3 * u + (q.Y + 17) / 28.9 * (high + 0.2 * u))).ToArray();
                Draw(() => Line(line * 1.7, p));
                foreach (var side in new[] { -1, 1 }) FirAt(side * (w + 8.5 * u), 0.86, 14);
                Pack("flake", Any, 9.5 * u, 4.6 * u, 7);
                break;
            }
            case "woods":
                FirAt(0, 0.96, 17);
                foreach (var side in new[] { -1, 1 }) { FirAt(side * 13 * u, 0.78, 14); FirAt(side * 25 * u, 0.62, 11); }
                Pack("flake", Any, 10.5 * u, 4.6 * u, 6);
                break;
            case "stars":
                Pack("star", Any, 13 * u, 4.4 * u, 8);
                break;
            default:
                Pack("flake", Any, 15 * u, 4.4 * u, 8);
                break;
        }
        return TextMesh.OnSta(() => Mask(All([.. strokes.Select(d => Line(d.Wide, d.P)), .. shapes.Select(f => f())]), null, g, 1));
    }
}
