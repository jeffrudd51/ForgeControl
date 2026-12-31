namespace ForgeControl.Services;

/// <summary>
/// A strip that shows what color two filaments make on the side of a model, printed in turns of thin layers: white,
/// cyan, magenta and yellow by themselves, and each two of them one to two and two to one, in a frame of cyan. It prints
/// standing up and is read lying down, one photo for each side: with the toolheads a little out of line, a blend is
/// another color on the other side.
/// <para>What it finds is kept as logs of the light given back, against the white beside each patch. A blend is the
/// average of its filaments' logs by their shares, plus what the strip shows the two do beyond that.</para>
/// </summary>
public static class BlendCard
{
    public const double Layer = 0.04;
    const double Patch = 5.6, Gap = 1.6, Pitch = Patch + Gap, End = 2, Rail = 1.6, Room = 0.4, Tall = 2.88;
    public const double Wide = 2 * End + Gap + 16 * Pitch, High = 2 * Rail + 2 * Room + Tall, Deep = 4;
    /// <summary>The process it prints with: solid thin layers, no brim (its edge is what the photo is read by), and no more flushing than thin color layers need.</summary>
    public static void Process(System.Text.Json.Nodes.JsonObject p)
    {
        ColorPhoto.BacklitProcess(p);
        Generators.Set(p, "layer_height", Layer.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        Generators.Set(p, "initial_layer_print_height", Stack.FirstLayer.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture));
        Generators.Set(p, "ironing_type", "no ironing");
        Generators.Set(p, "brim_type", "no_brim");
        Generators.Set(p, "prime_volume", "15");
    }

    // A gap in the frame's top, left of the middle, says which side the photo is of and which way up.
    const double WinX = Wide * 0.25 - 5, WinW = 10;

    /// <summary>A patch: filament A (0 white, 1 cyan, 2 magenta, 3 yellow) and B, and how many of every three layers are A's.</summary>
    public sealed record Cell(int A, int B, int Thirds);

    public static readonly IReadOnlyList<Cell> Cells =
    [
        new(1, 1, 3), new(1, 2, 2), new(1, 2, 1), new(2, 2, 3), new(2, 3, 2), new(2, 3, 1), new(3, 3, 3), new(1, 3, 1),
        new(1, 3, 2), new(0, 0, 3), new(0, 1, 2), new(0, 1, 1), new(0, 2, 2), new(0, 2, 1), new(0, 3, 2), new(0, 3, 1),
    ];

    static double Middle(int i) => End + Gap + i * Pitch + Patch / 2;

    /// <summary>The strip's parts, standing up: white is filament 1, cyan, magenta and yellow 2 to 4.</summary>
    public static List<GeneratedPart> Make()
    {
        var mesh = Enumerable.Range(0, 4).Select(_ => new Mesh()).ToArray();
        void Box(int f, double x0, double x1, double z0, double z1) => mesh[f].Box(x0 - Wide / 2, -Deep / 2, z0, x1 - Wide / 2, Deep / 2, z1);
        double low = Rail + Room, high = low + Tall, top = High - Rail;
        Box(1, 0, Wide, 0, Rail);
        Box(1, 0, End, Rail, top);
        Box(1, Wide - End, Wide, Rail, top);
        Box(1, 0, WinX, top, High);
        Box(0, WinX, WinX + WinW, top, High);
        Box(1, WinX + WinW, Wide, top, High);
        Box(0, End, Wide - End, Rail, low);
        Box(0, End, Wide - End, high, top);
        for (var i = 0; i <= Cells.Count; i++) Box(0, End + i * Pitch, End + i * Pitch + Gap, low, high);
        var layers = (int)Math.Round(Tall / Layer);
        for (var i = 0; i < Cells.Count; i++)
        {
            var (a, b, thirds) = Cells[i];
            double x0 = Middle(i) - Patch / 2, x1 = x0 + Patch;
            if (a == b) { Box(a, x0, x1, low, high); continue; }
            // The one with a single layer of the three lies between two of the other's.
            for (var n = 0; n < layers; n++)
                Box((n % 3 == 1) == (thirds == 1) ? a : b, x0, x1, low + n * Layer, low + (n + 1) * Layer);
        }
        string[] names = ["white", "cyan", "magenta", "yellow"];
        return mesh.Select((m, f) => new GeneratedPart(names[f], m, f + 1, "blends")).ToList();
    }

    // ---- the photos ------------------------------------------------------------------------------------------------

    /// <summary>One side as its photo has it: each patch's light against the white beside it, red, green and blue.</summary>
    public sealed record Side(bool Front, IReadOnlyList<double[]> Light);

    /// <summary>What the two filaments do together beyond the average of their logs: K, and D for the lean to the first one's share.</summary>
    public sealed record Pair(int A, int B, double[] K, double[] D);

    /// <param name="Solid">Each filament by itself, white first: light against the white's.</param>
    /// <param name="Apart">How much of a share the blends of two colors move from one side to the other, 0 to 1. Null with one side.</param>
    public sealed record Reading(double[][] Solid, IReadOnlyList<Pair> Pairs, double? Apart, IReadOnlyList<double[]> Seen);

    /// <summary>More than this, and the toolheads look out of line.</summary>
    public const double TooFarApart = 0.08;

    /// <summary>Reads one side of the strip lying on white paper. Which side it is, the photo says itself.</summary>
    public static Side Read(string photo)
    {
        var pic = ColorCard.Load(photo);
        var front = true;
        bool Fits(Func<double, double, bool> ink)
        {
            foreach (var side in new[] { true, false })
            {
                var win = side ? WinX : Wide - WinX - WinW;
                int on = 0, all = 0;
                for (var i = 1; i < 60; i++)
                {
                    var x = Wide * i / 60;
                    if (x < win - 1.5 || x > win + WinW + 1.5) { all++; if (ink(x, Rail / 2)) on++; }
                    all++;
                    if (ink(x, High - Rail / 2)) on++;
                }
                var open = Enumerable.Range(0, 5).Count(i => !ink(win + WinW * (0.2 + 0.15 * i), Rail / 2));
                if (on < all * 0.88 || open < 4) continue;
                front = side;
                return true;
            }
            return false;
        }
        var to = ColorCard.Find(pic, 1200, Wide, High, 0.03, Fits) ?? ColorCard.Find(pic, 2400, Wide, High, 0.03, Fits)
            ?? throw new ColorCard.UnseenException(ColorCard.Dark(pic) ? ColorCard.TooDark(false) :
                "The strip's cyan frame wasn't found. Lay the strip on plain white paper and take the photo from straight above, with the strip filling most of its width.");
        to = Even(pic, Row(pic, Even(pic, to)));
        var light = new List<double[]>();
        var whites = new List<double>();
        for (var i = 0; i < Cells.Count; i++)
        {
            var at = Middle(front ? i : Cells.Count - 1 - i);
            double[] Spot(double x, double half) => ColorCard.MeanAt(pic, to, x, High / 2, half, Tall * 0.3);
            double[] l = Spot(at - Pitch / 2, Gap * 0.22), r = Spot(at + Pitch / 2, Gap * 0.22), here = Spot(at, Patch * 0.28);
            whites.Add(Enumerable.Range(0, 3).Max(c => (l[c] + r[c]) / 2));
            light.Add([.. Enumerable.Range(0, 3).Select(c => Math.Clamp(here[c] / Math.Max((l[c] + r[c]) / 2, 1e-4), Least, 1))]);
        }
        var bright = whites.Order().ElementAt(whites.Count / 2);
        if (bright > ColorCard.Linear[252]) throw new InvalidOperationException(ColorCard.TooBright);
        if (bright < ColorCard.Linear[70]) throw new InvalidOperationException(ColorCard.TooDark(false));
        for (var f = 1; f < 4; f++)
        {
            var solid = light[SolidAt(f)];
            if (Enumerable.Range(0, 3).Any(c => c != f - 1 && solid[c] < solid[f - 1] * 0.95))
                throw new InvalidOperationException($"The plain {new[] { "", "cyan", "magenta", "yellow" }[f]} patch isn't that color. Check that the strip was printed with each color in its own toolhead.");
        }
        return new(front, light);
    }

    /// <summary>
    /// From a little to one side the photo has the strip's side wall in it too, and the patches aren't in the middle of
    /// what was found. The white the patches lie in says where they are: where it starts and ends in each gap.
    /// </summary>
    static Func<double, double, (double X, double Y)> Row(Lithophane.Picture pic, Func<double, double, (double X, double Y)> to)
    {
        const double step = 0.05;
        var ends = new List<(double X, double Top, double Bottom)>();
        for (var i = 0; i <= Cells.Count; i++)
        {
            var x = End + Gap / 2 + i * Pitch;
            // Beside the gap in the frame there is no edge to see.
            if ((x > WinX - 1.5 && x < WinX + WinW + 1.5) || (x > Wide - WinX - WinW - 1.5 && x < Wide - WinX + 1.5)) continue;
            // Cyan gives back little red, white a lot.
            var red = Enumerable.Range(0, (int)(High / step) + 1).Select(n => ColorCard.MeanAt(pic, to, x, n * step, 0.25, 0.05)[0]).ToArray();
            var mid = Enumerable.Range(red.Length / 4, red.Length / 2).MaxBy(n => red[n]);
            var half = (red[mid] + red.Min()) / 2;
            int a = mid, b = mid;
            while (a > 0 && red[a] > half) a--;
            while (b < red.Length - 1 && red[b] > half) b++;
            if (a > 0 && b < red.Length - 1) ends.Add((x, a * step, b * step));
        }
        // Both edges within reason, or the photo stays as it was found.
        ends = [.. ends.Where(e => e.Bottom - e.Top is > (High - 2 * Rail) * 0.6 and < (High - 2 * Rail) * 1.3)];
        if (ends.Count < 8) return to;
        Func<double, double> Line(Func<(double X, double Top, double Bottom), double> y)
        {
            double Middle(IEnumerable<double> v) { var s = v.Order().ToList(); return s[s.Count / 2]; }
            var slope = Middle(ends.SelectMany((p, i) => ends.Skip(i + 1).Select(q => (y(q) - y(p)) / (q.X - p.X))));
            var start = Middle(ends.Select(p => y(p) - slope * p.X));
            return x => start + slope * x;
        }
        var (top, bottom) = (Line(e => e.Top), Line(e => e.Bottom));
        return (x, y) => to(x, top(x) + (y - Rail) / (High - 2 * Rail) * (bottom(x) - top(x)));
    }

    /// <summary>
    /// The strip is so long and low that a corner a pixel off moves its middle a millimetre along. The white between the
    /// patches says how far: the middle of the places where every gap is white.
    /// </summary>
    static Func<double, double, (double X, double Y)> Even(Lithophane.Picture pic, Func<double, double, (double X, double Y)> to)
    {
        Func<double, double, (double X, double Y)> By(double mm) => (x, y) => to(x + mm * 4 * x * (Wide - x) / (Wide * Wide), y);
        double White(double mm)
        {
            var map = By(mm);
            return Enumerable.Range(0, Cells.Count + 1).Sum(i => new[] { -0.5, 0, 0.5 }.Min(d => ColorCard.MeanAt(pic, map, End + Gap / 2 + i * Pitch + d, High / 2, 0.05, Tall * 0.25).Min()));
        }
        var tried = Enumerable.Range(-35, 71).Select(i => (Mm: i * 0.1, White: White(i * 0.1))).ToList();
        var best = tried.MaxBy(t => t.White);
        var good = tried.Where(t => Math.Abs(t.Mm - best.Mm) < 0.8 && t.White > best.White * 0.97).ToList();
        return By(good.Average(t => t.Mm));
    }

    const double Least = 0.004;
    static int SolidAt(int filament) => Enumerable.Range(0, Cells.Count).First(i => Cells[i].A == filament && Cells[i].B == filament);

    /// <summary>What one side or both say together.</summary>
    public static Reading Work(IReadOnlyList<Side> sides)
    {
        var log = Enumerable.Range(0, Cells.Count).Select(i => Enumerable.Range(0, 3).Select(c => sides.Average(s => Math.Log(s.Light[i][c]))).ToArray()).ToList();
        var solid = Enumerable.Range(0, 4).Select(f => f == 0 ? new double[3] : log[SolidAt(f)]).ToArray();
        var pairs = new List<Pair>();
        foreach (var g in Enumerable.Range(0, Cells.Count).Where(i => Cells[i].A != Cells[i].B).GroupBy(i => (Cells[i].A, Cells[i].B)))
        {
            double Beyond(int thirds, int c) => (log[g.First(i => Cells[i].Thirds == thirds)][c] - (solid[g.Key.A][c] * thirds + solid[g.Key.B][c] * (3 - thirds)) / 3) * 4.5;
            pairs.Add(new(g.Key.A, g.Key.B, [.. Enumerable.Range(0, 3).Select(c => (Beyond(1, c) + Beyond(2, c)) / 2)],
                [.. Enumerable.Range(0, 3).Select(c => (Beyond(2, c) - Beyond(1, c)) * 1.5)]));
        }
        double? apart = null;
        if (sides.FirstOrDefault(s => s.Front) is { } a && sides.FirstOrDefault(s => !s.Front) is { } b)
        {
            // Where a blend lies between its two plain colors in the same photo, so the photos' own light doesn't count.
            // Blends with white are left out: how light a photo is moves those most.
            double Share(Side s, int i)
            {
                double[] one = s.Light[SolidAt(Cells[i].A)], two = s.Light[SolidAt(Cells[i].B)];
                double sum = 0, all = 0;
                for (var c = 0; c < 3; c++)
                {
                    var d = Math.Log(one[c] / two[c]);
                    sum += Math.Log(s.Light[i][c] / two[c]) * d;
                    all += d * d;
                }
                return sum / all;
            }
            apart = Enumerable.Range(0, Cells.Count).Where(i => Cells[i].A != Cells[i].B && Cells[i].A > 0).GroupBy(i => (Cells[i].A, Cells[i].B))
                .Average(g => Math.Abs(g.Average(i => Share(a, i) - Share(b, i))));
        }
        return new([.. solid.Select(s => s.Select(Math.Exp).ToArray())], pairs, apart, [.. log.Select(l => l.Select(Math.Exp).ToArray())]);
    }

    /// <summary>The light a blend gives back, by each filament's share: the same sum the slicer does.</summary>
    public static double[] Blend(Reading r, params double[] shares)
    {
        var sum = shares.Sum();
        double W(int f) => shares[f] / sum;
        return [.. Enumerable.Range(0, 3).Select(c => Math.Exp(Enumerable.Range(0, 4).Sum(f => W(f) * Math.Log(r.Solid[f][c]))
            + r.Pairs.Sum(p => W(p.A) * W(p.B) * (p.K[c] + p.D[c] * (W(p.A) - W(p.B))))))];
    }

    /// <summary>The patches as a picture: the plain colors in the first row, then each two filaments' blends.</summary>
    public static byte[] Picture(Reading r)
    {
        const int size = 84, gap = 14, cols = 4;
        int w = cols * (size + gap) + gap, h = 4 * (size + gap) + gap;
        var px = new byte[w * h * 4];
        Array.Fill(px, (byte)255);
        var order = Enumerable.Range(0, Cells.Count).OrderBy(i => Cells[i].A != Cells[i].B).ThenBy(i => Cells[i].A).ThenBy(i => Cells[i].B).ThenByDescending(i => Cells[i].Thirds).ToList();
        for (var n = 0; n < order.Count; n++)
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var at = ((gap + n / cols * (size + gap) + y) * w + gap + n % cols * (size + gap) + x) * 4;
            for (var c = 0; c < 3; c++) px[at + 2 - c] = Screen(r.Seen[order[n]][c]);
        }
        // White on white wouldn't show.
        for (var i = 0; i < px.Length; i += 4) if (px[i] == 255 && px[i + 1] == 255 && px[i + 2] == 255 && !InPatch(i / 4 % w, i / 4 / w)) (px[i], px[i + 1], px[i + 2]) = (0xD8, 0xD8, 0xD8);
        return Lithophane.Png(new Lithophane.Picture(px, w, h));

        static bool InPatch(int x, int y) => x % (size + gap) >= gap && y % (size + gap) >= gap;
    }

    static byte Screen(double v) => (byte)Math.Clamp(Math.Round(255 * (v <= 0.0031308 ? 12.92 * v : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055)), 0, 255);
}
