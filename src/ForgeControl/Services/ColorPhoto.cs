using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// A photo in full colour from four filaments: white and three colours (normally cyan, magenta and yellow). Each spot
/// of the picture gets a few thin layers of each colour, stacked on each other with no gaps, so light passing through
/// them mixes the colours like ink on paper.
/// <list type="bullet">
/// <item><b>Lit from the front</b> (<see cref="Spec.Backlit"/> false): a flat panel, white at the back. The light goes in
/// through the colours, bounces off the white and comes back out, so it passes through them twice.</item>
/// <item><b>Lit from behind</b> (a colour lithophane): the colours at the back, and a white lithophane on top of them,
/// thick where the picture is dark, so the white gives the light and dark and the colours tint it. The white is a smooth
/// surface with the photo's fine detail, as a plain lithophane is, and the colours are smooth and soft-edged: the eye
/// takes its detail from light and dark, and colour in single 0.6 mm dots is more than a 0.4 mm nozzle can print (the
/// first one came out "very pixelated"). See <see cref="Relief"/>.</item>
/// </list>
/// The layers are worked out from each filament's real colour and how far light goes through it (its see-through, in
/// mm: the thickness at which it shows its own colour fully), not from ideal inks.
/// It prints lying flat, picture up, at one layer height for the whole print, so each colour is whole layers. Only the
/// first layer is thicker (<see cref="Stack.FirstLayer"/>), so it sticks, and it is white all over: back-lit, a white
/// sheet under the colours, taken off the white on top.
/// </summary>
public static class ColorPhoto
{
    /// <summary>
    /// What to make. <paramref name="Size"/> is the picture's longest side in mm, landscape or portrait.
    /// <paramref name="Turn"/> turns the photo more quarter turns clockwise (0 to 3). <paramref name="Depth"/> is the
    /// most of each colour, in mm. Front-lit: <paramref name="White"/> is the white behind the colours, at least
    /// <paramref name="WhiteMin"/> mm. Back-lit: the white lithophane is <paramref name="WhiteMin"/> mm where the picture
    /// is lightest and up to <paramref name="WhiteMax"/> where it is darkest. <paramref name="Stand"/> adds a stand the
    /// panel slides into (with a shelf for a tea light when back-lit).
    /// </summary>
    public sealed record Spec(double Size, int Turn, double LayerHeight, double Depth, IReadOnlyList<FilamentPainting.Filament> Colors,
                              FilamentPainting.Filament White, bool Backlit, double WhiteMin, double WhiteMax, bool Stand);

    /// <summary>The worked-out picture: the grid, each colour's layers per cell, the white's layers per cell.</summary>
    public sealed record Plan(int Cols, int Rows, double Width, double Height, int[][,] ColorLayers, int[,] WhiteLayers, int ColorMost, Relief? Smooth = null);

    /// <summary>
    /// A back-lit picture's surfaces, in mm above the first layer, at evenly spread points (the first and last on the
    /// panel's edges): where each colour ends, and the top of the white. Each colour's surface includes the ones under it.
    /// </summary>
    /// <param name="Rows">The rows of points the colours' surfaces go through, and the columns.</param>
    public sealed record Relief(double[][,] ColorTops, double[,] Top, IReadOnlyList<int> Rows, IReadOnlyList<int> Cols);

    /// <summary>The thickest the whole panel gets, in layers: what the stand's slot is made for.</summary>
    internal static int Thickest(Plan plan)
    {
        var most = 0;
        for (var r = 0; r < plan.Rows; r++)
        for (var c = 0; c < plan.Cols; c++)
        {
            var t = plan.WhiteLayers[r, c];
            foreach (var k in plan.ColorLayers) t += k[r, c];
            most = Math.Max(most, t);
        }
        return most;
    }

    /// <summary>
    /// Layers taken off the back-lit white on top, to make up for the white sheet on the bed (at least one stays).
    /// </summary>
    static int SheetLayers(Spec s) =>
        Math.Clamp((int)Math.Round(Stack.FirstLayer / s.LayerHeight), 0, Math.Max(1, (int)Math.Round(s.WhiteMin / s.LayerHeight)) - 1);

    /// <summary>The thickest the whole panel gets, in mm.</summary>
    internal static double Thickness(Plan plan, Spec s) =>
        plan.Smooth is { } smooth ? Stack.FirstLayer + smooth.Top.Cast<double>().Max() : Stack.Z(Thickest(plan), s.LayerHeight, Stack.FirstLayer);

    public static void Validate(Spec s)
    {
        if (s.Size is < 40 or > 250) throw new InvalidOperationException("The longest side is 40 to 250 mm.");
        if (s.LayerHeight is < 0.04 or > 0.2) throw new InvalidOperationException("The layer height is 0.04 to 0.2 mm.");
        if (s.Depth < s.LayerHeight || s.Depth > 3) throw new InvalidOperationException("Each color is at least one layer and at most 3 mm.");
        if (s.Colors == null || s.Colors.Count != 3) throw new InvalidOperationException("Choose three colors (cyan, magenta and yellow work best).");
        foreach (var f in s.Colors.Append(s.White))
            if (f.SeeThrough is <= 0 or > 20) throw new InvalidOperationException("The see-through is more than 0 and at most 20 mm.");
        if (s.WhiteMin < 0.2 || s.WhiteMin > 6) throw new InvalidOperationException("The white is 0.2 to 6 mm.");
        if (s.Backlit && s.WhiteMax <= s.WhiteMin) throw new InvalidOperationException("The thick white must be more than the thin white.");
        if (s.Backlit && s.WhiteMax > 8) throw new InvalidOperationException("The thick white is at most 8 mm.");
    }

    /// <summary>
    /// How see-through white, cyan, magenta and yellow PLA are with a light behind them, in mm. The colours are fitted to
    /// published back-lit colours of a CMYK set in 0.1 mm layers (PIXEstL's palette): one 0.1 mm layer of magenta takes a
    /// third of the green, of yellow half of the blue. At 1.2 mm each, as it was, the tool thought them two to five times
    /// weaker and laid too much: a real print came out dark, with red faces.
    /// </summary>
    internal static readonly double[] LitSeeThrough = [0.8, 0.6, 0.45, 0.3];

    // ---- the colour maths --------------------------------------------------------------------------------------

    /// <summary>
    /// How much light of each channel (red, green, blue: 0 to 1) a filament lets through per mm, as a log: a filament
    /// shows its own colour at its see-through thickness, so channel c passes (colour_c)^(mm / seeThrough).
    /// </summary>
    static double[] Absorb(FilamentPainting.Filament f, bool lit) =>
        lit && f.Measured?.Lit is { } measured ? measured :
        new double[] { f.Color.R, f.Color.G, f.Color.B }.Select(v => Math.Log(Math.Max(v, 8.0) / 255.0) / f.SeeThrough).ToArray();

    /// <summary>
    /// On white: the log of the light left per mm, in and out again, and the colour thick plastic ends at. Without the
    /// color card's numbers it goes on getting darker, down to nothing.
    /// </summary>
    static (double[] Log, double[] End) OnWhite(FilamentPainting.Filament f) =>
        f.Measured is { OnWhite: { } log, End: { } end } ? (log, end) : ([.. Absorb(f, false).Select(a => 2 * a)], new double[3]);

    static bool Known(Spec s) => !s.Backlit && s.Colors.All(f => f.Measured is { OnWhite: not null, End: not null });

    /// <summary>The see-through of the white with light behind it: measured, or as picked.</summary>
    static double WhiteSee(Spec s) => s.White.Measured?.WhiteLit is > 0 and var mm ? mm : s.White.SeeThrough;

    /// <summary>The picture averaged down to <paramref name="cols"/> by <paramref name="rows"/> cells: RGB, row 0 the top.</summary>
    internal static byte[] Average(Lithophane.Picture pic, int cols, int rows)
    {
        var rgb = new byte[cols * rows * 3];
        for (var r = 0; r < rows; r++)
        {
            var y0 = (int)((long)r * pic.Height / rows);
            var y1 = Math.Max(y0 + 1, (int)((long)(r + 1) * pic.Height / rows));
            for (var c = 0; c < cols; c++)
            {
                var x0 = (int)((long)c * pic.Width / cols);
                var x1 = Math.Max(x0 + 1, (int)((long)(c + 1) * pic.Width / cols));
                long b = 0, g = 0, red = 0, n = 0;
                for (var yy = y0; yy < y1; yy++)
                for (var xx = x0; xx < x1; xx++)
                {
                    var i = (yy * pic.Width + xx) * 4;
                    b += pic.Pixels[i]; g += pic.Pixels[i + 1]; red += pic.Pixels[i + 2]; n++;
                }
                var at = (r * cols + c) * 3;
                rgb[at] = (byte)(red / n); rgb[at + 1] = (byte)(g / n); rgb[at + 2] = (byte)(b / n);
            }
        }
        return rgb;
    }

    /// <summary>
    /// The colour thicknesses (mm, each 0 to <paramref name="most"/>) that come nearest to letting through
    /// <paramref name="want"/> (red, green, blue, each 0 to 1) in <paramref name="passes"/> passes: a small least-squares
    /// fit on the logs, one colour at a time.
    /// </summary>
    internal static double[] Fit(double[][] absorb, double[] want, double most, int passes)
    {
        var b = want.Select(v => Math.Log(Math.Clamp(v, 0.02, 1))).ToArray();
        var x = new double[absorb.Length];
        for (var round = 0; round < 40; round++)
        for (var k = 0; k < x.Length; k++)
        {
            double num = 0, den = 0;
            for (var c = 0; c < 3; c++)
            {
                var a = passes * absorb[k][c];
                var rest = b[c];
                for (var j = 0; j < x.Length; j++) if (j != k) rest -= passes * absorb[j][c] * x[j];
                num += a * rest;
                den += a * a;
            }
            x[k] = den <= 1e-12 ? 0 : Math.Clamp(num / den, 0, most);
        }
        return x;
    }

    /// <summary>The colour of a cell as it will look: front-lit off the white, or back-lit through everything (0 to 1).</summary>
    static double[] Seen(Spec s, double[][] absorb, (double[] Log, double[] End)[] onWhite, int[] layers, int white)
    {
        var outp = new double[3];
        for (var c = 0; c < 3; c++)
        {
            if (s.Backlit)
            {
                var log = WhiteLog(s, white * s.LayerHeight);
                for (var k = 0; k < layers.Length; k++) log += absorb[k][c] * layers[k] * s.LayerHeight;
                outp[c] = Math.Exp(log);
            }
            else outp[c] = Through(onWhite, layers, s.LayerHeight, c) * Math.Max(s.White.Color.ToArgbChannel(c), 8) / 255.0;
        }
        return outp;
    }

    /// <summary>One channel on white after these layers, from the white up, against the white alone.</summary>
    static double Through((double[] Log, double[] End)[] onWhite, int[] layers, double lh, int c)
    {
        var v = 1.0;
        for (var k = 0; k < layers.Length; k++)
            if (layers[k] > 0) v = onWhite[k].End[c] + (v - onWhite[k].End[c]) * Math.Exp(onWhite[k].Log[c] * layers[k] * lh);
        return v;
    }

    /// <summary>
    /// The layers of each colour for every cell, when the color card measured all three: of every stack that can print, the
    /// one that looks nearest, and what it is off by goes to the cells after it. What no stack can show (the darkest
    /// shadows) is eased into what they can, so it keeps its drawing.
    /// </summary>
    static void Match(Spec s, byte[] rgb, int[][,] made, int rows, int cols, int most)
    {
        most = Math.Min(most, 12);
        var onWhite = s.Colors.Select(OnWhite).ToArray();
        double[] tint = [.. Enumerable.Range(0, 3).Select(c => Math.Max(s.White.Color.ToArgbChannel(c), 8) / 255.0)];
        var stacks = new List<(int[] N, double[] V)>();
        for (var a = 0; a <= most; a++)
        for (var b = 0; b <= most; b++)
        for (var d = 0; d <= most; d++)
        {
            int[] n = [a, b, d];
            stacks.Add((n, [.. Enumerable.Range(0, 3).Select(c => Through(onWhite, n, s.LayerHeight, c))]));
        }
        var dark = stacks.Min(k => Luma(k.V));
        // The nearest stack for each of 48 steps a channel, worked out once.
        const int fine = 48;
        const double lo = -0.2, span = 1.4, light = 3;
        var near = new int[fine * fine * fine];
        Parallel.For(0, fine, r =>
        {
            for (var g = 0; g < fine; g++)
            for (var b = 0; b < fine; b++)
            {
                double[] want = [lo + span * (r + 0.5) / fine, lo + span * (g + 0.5) / fine, lo + span * (b + 0.5) / fine];
                var (least, best) = (double.MaxValue, 0);
                for (var i = 0; i < stacks.Count; i++)
                {
                    var v = stacks[i].V;
                    double x = want[0] - v[0], y = want[1] - v[1], z = want[2] - v[2], l = 0.299 * x + 0.587 * y + 0.114 * z;
                    var off = x * x + y * y + z * z + light * l * l;
                    if (off < least) (least, best) = (off, i);
                }
                near[(r * fine + g) * fine + b] = best;
            }
        });
        int Step(double v) => Math.Clamp((int)((v - lo) / span * fine), 0, fine - 1);
        var err = Enumerable.Range(0, 3).Select(_ => new double[rows + 1, cols + 2]).ToArray();
        for (var r = 0; r < rows; r++)
        for (var i = 0; i < cols; i++)
        {
            var on = r % 2 == 0 ? 1 : -1;
            var c = on > 0 ? i : cols - 1 - i;
            var want = new double[3];
            for (var k = 0; k < 3; k++) want[k] = Math.Min(1, rgb[(r * cols + c) * 3 + k] / 255.0 / tint[k]);
            var lift = dark * Math.Pow(1 - Luma(want), 2);
            for (var k = 0; k < 3; k++) want[k] += lift + err[k][r, c + 1];
            var (n, v) = stacks[near[(Step(want[0]) * fine + Step(want[1])) * fine + Step(want[2])]];
            for (var k = 0; k < 3; k++)
            {
                made[k][r, c] = n[k];
                var left = Math.Clamp(want[k] - v[k], -0.25, 0.25);
                err[k][r, c + 1 + on] += left * 7 / 16;
                err[k][r + 1, c + 1 - on] += left * 3 / 16;
                err[k][r + 1, c + 1] += left * 5 / 16;
                err[k][r + 1, c + 1 + on] += left * 1 / 16;
            }
        }
    }

    /// <summary>
    /// The white's light, as a log, relative to its thinnest: back-lit white dims evenly as it gets thicker. The colours
    /// here are a screen's numbers, which go up with about the 2.2nd root of the light, so the light's log is that much less.
    /// </summary>
    static double WhiteLog(Spec s, double mm) => -(mm - s.WhiteMin) / WhiteSee(s) / Gamma;
    const double Gamma = 2.2;

    static double Luma(double[] v) => 0.299 * v[0] + 0.587 * v[1] + 0.114 * v[2];

    static double ToArgbChannel(this Color c, int i) => i == 0 ? c.R : i == 1 ? c.G : c.B;

    /// <summary>Works the photo out into layers.</summary>
    public static Plan Work(string photo, Spec s, int? wantCols = null)
    {
        Validate(s);
        var pic = Lithophane.LoadTurned(photo, s.Turn);
        double w = pic.Width >= pic.Height ? s.Size : s.Size * pic.Width / pic.Height;
        double h = pic.Width >= pic.Height ? s.Size * pic.Height / pic.Width : s.Size;
        if (s.Backlit) return WorkBacklit(pic, s, w, h, wantCols);
        // About 0.6 mm a cell, near the nozzle's line, and up to 0.8 on a big picture, which is seen from further away and
        // takes hours: at 213 mm it saved over an hour and looked nearly the same drawn from the print file.
        var cols = wantCols ?? Math.Clamp((int)Math.Round(w / Math.Clamp(Math.Max(w, h) / 270, 0.6, 0.8)), 16, 500);
        var rows = Math.Clamp((int)Math.Round(cols * h / w), 8, 500);
        var rgb = Average(pic, cols, rows);
        const double even = 2;   // how much an uneven light counts beside a colour that's off; 0, 1 and 6 were worse

        var lh = s.LayerHeight;
        var most = Math.Max(1, (int)Math.Round(s.Depth / lh));
        var absorb = s.Colors.Select(f => Absorb(f, false)).ToArray();
        var colorLayers = s.Colors.Select(_ => new int[rows, cols]).ToArray();
        var white = new int[rows, cols];
        var whiteMin = Math.Max(1, (int)Math.Round(s.WhiteMin / lh));
        if (Known(s))
        {
            Match(s, rgb, colorLayers, rows, cols, most);
            for (var r = 0; r < rows; r++) for (var c = 0; c < cols; c++) white[r, c] = whiteMin;
            return new Plan(cols, rows, w, h, colorLayers, white, most);
        }
        // Whole layers are coarse steps (a colour has only a handful), so each cell's rounding is passed on to the cells
        // after it (Floyd–Steinberg, back and forth): a smooth sky comes out smooth, not in rings. Of the ways to round the
        // three colours, the one that keeps the light even wins: a cyan dot goes beside a magenta one, not on top of it,
        // and the eye sees far less of a grain in the colour than in the light.
        var err = Enumerable.Range(0, 3).Select(_ => new double[rows + 1, cols + 2]).ToArray();
        var darkens = absorb.Select(a => 1 - Luma(a.Select(v => Math.Exp(2 * lh * v)).ToArray())).ToArray();
        var darkest = Math.Max(darkens.Max(), 1e-6);
        for (var r = 0; r < rows; r++)
        for (var i = 0; i < cols; i++)
        {
            var on = r % 2 == 0 ? 1 : -1;
            var c = on > 0 ? i : cols - 1 - i;
            var px = new double[] { rgb[(r * cols + c) * 3] / 255.0, rgb[(r * cols + c) * 3 + 1] / 255.0, rgb[(r * cols + c) * 3 + 2] / 255.0 };
            // Off a white that is not quite white: aim for the photo relative to it.
            var want = new double[3];
            for (var k = 0; k < 3; k++) want[k] = px[k] / Math.Max(s.White.Color.ToArgbChannel(k) / 255.0, 0.05);
            var mm = Fit(absorb, want, most * lh, 2);
            var aim = new double[3];
            for (var k = 0; k < 3; k++) aim[k] = mm[k] / lh + err[k][r, c + 1];
            var best = new int[3];
            var least = double.MaxValue;
            for (var pick = 0; pick < 8; pick++)
            {
                var n = new int[3];
                double off = 0, light = 0;
                for (var k = 0; k < 3; k++)
                {
                    n[k] = Math.Clamp((int)Math.Floor(aim[k]) + (pick >> k & 1), 0, most);
                    off += (aim[k] - n[k]) * (aim[k] - n[k]);
                    light += (aim[k] - n[k]) * darkens[k] / darkest;
                }
                if (off + even * light * light < least) (least, best) = (off + even * light * light, n);
            }
            for (var k = 0; k < 3; k++)
            {
                colorLayers[k][r, c] = best[k];
                var left = Math.Clamp(aim[k] - best[k], -1, 1);
                err[k][r, c + 1 + on] += left * 7 / 16;
                err[k][r + 1, c + 1 - on] += left * 3 / 16;
                err[k][r + 1, c + 1] += left * 5 / 16;
                err[k][r + 1, c + 1 + on] += left * 1 / 16;
            }
            white[r, c] = whiteMin;
        }
        return new Plan(cols, rows, w, h, colorLayers, white, most);
    }

    /// <summary>How far each colour is softened, in mm: about two of the nozzle's lines each way.</summary>
    const double Soft = 0.8;

    /// <summary>Half the distance between the fine lines that blend a colour's layers, in mm. Of 0.5, 0.6 and 0.8, 0.6 showed least.</summary>
    const double Line = 0.6;
    /// <summary>This near a whole layer (in layers) there are no lines: they'd be thinner than the nozzle can lay.</summary>
    const double Snap = 0.15;

    /// <summary>
    /// The points a surface goes through on one side of the panel, and how far the colours are raised there, -0.5 to 0.5 of
    /// a layer, up and down in turn. Between two whole layers the slicer then cuts lines as wide as the colour is far along.
    /// </summary>
    static (List<int> At, double[] Raise) Lines(int points, double mm, bool across)
    {
        var step = across ? Math.Max(1, (int)Math.Round(Line / (mm / (points - 1)))) : 2;
        var at = new List<int>();
        for (var i = 0; i < points - 1; i += step) at.Add(i);
        if (at.Count > 1 && points - 1 - at[^1] < (step + 1) / 2) at.RemoveAt(at.Count - 1);
        at.Add(points - 1);
        var raise = new double[points];
        if (across)
            for (var k = 0; k + 1 < at.Count; k++)
            for (var i = at[k]; i <= at[k + 1]; i++)
                raise[i] = (k % 2 == 0 ? 1 : -1) * (0.5 - (i - at[k]) / (double)(at[k + 1] - at[k]));
        return (at, raise);
    }

    /// <summary>
    /// The back-lit picture. The colours are taken from a softened photo, so each is a smooth shape the nozzle can follow;
    /// the white on top is worked out from the sharp one. Its thickness goes evenly from the lightest to the darkest, as a
    /// plain lithophane's does, less what the colours under it dim already.
    /// <para>A colour only comes in whole layers, and one layer more is a step the eye sees: skin came out in pinkish and
    /// yellowish patches. So between two layers the colour is laid in fine lines, wider the nearer it is to the next one, as
    /// print does with halftones. The white evens out their light, and colour that fine blends by itself.</para>
    /// </summary>
    static Plan WorkBacklit(Lithophane.Picture pic, Spec s, double w, double h, int? wantCols)
    {
        // 0.3 mm a point, under the nozzle's line; a very big panel a little coarser, so the file stays workable.
        var cols = wantCols ?? Math.Max(16, (int)Math.Round(w / Math.Max(0.3, Math.Sqrt(w * h / 300_000))) + 1);
        var rows = Math.Max(8, (int)Math.Round((cols - 1) * h / w) + 1);
        var rgb = Average(pic, cols, rows);
        var sharp = Enumerable.Range(0, 3).Select(k => new double[rows, cols]).ToArray();
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
            for (var k = 0; k < 3; k++) sharp[k][r, c] = rgb[(r * cols + c) * 3 + k] / 255.0;
        var soft = SoftenInside(sharp, Soft * (cols - 1) / w);

        var lh = s.LayerHeight;
        var most = Math.Max(1, (int)Math.Round(s.Depth / lh));
        var absorb = s.Colors.Select(f => Absorb(f, true)).ToArray();
        var layers = s.Colors.Select(_ => new int[rows, cols]).ToArray();
        var tops = s.Colors.Select(_ => new double[rows, cols]).ToArray();
        var white = new int[rows, cols];
        var top = new double[rows, cols];
        var dim = new double[rows, cols];
        var off = SheetLayers(s) * lh;
        // The lines run along the longer side, so there are fewer of them.
        var (rowsAt, rowRaise) = Lines(rows, h, cols >= rows);
        var (colsAt, colRaise) = Lines(cols, w, cols < rows);
        Parallel.For(0, rows, r =>
        {
            for (var c = 0; c < cols; c++)
            {
                // The colour at full brightness: the white does the light and dark. Near black there is no colour to see,
                // only noise, so it fades out there.
                const double dark = 0.05;
                var px = new[] { soft[0][r, c], soft[1][r, c], soft[2][r, c] };
                var bright = px.Max() + dark;
                var mm = Fit(absorb, px.Select(v => (v + dark) / bright).ToArray(), most * lh, 1);
                double sum = 0;
                var log = new double[3];
                var below = 0;
                for (var k = 0; k < 3; k++)
                {
                    sum += mm[k];
                    var (whole, part) = (Math.Floor(sum / lh), sum / lh - Math.Floor(sum / lh));
                    var level = part < Snap ? whole : part > 1 - Snap ? whole + 1 : sum / lh;
                    level = Math.Max(0, level + rowRaise[r] + colRaise[c]);
                    tops[k][r, c] = level * lh;
                    // As the slicer cuts it: a layer is a colour's when the colour reaches past the layer's middle.
                    var n = Math.Max(below, (int)Math.Floor(level + 0.499));
                    layers[k][r, c] = n - below;
                    for (var ch = 0; ch < 3; ch++) log[ch] += absorb[k][ch] * (n - below) * lh;
                    below = n;
                }
                // The light the colours take, as mm of white, and their own height: what the white has to even out.
                dim[r, c] = -Math.Log(Math.Max(Luma(log.Select(Math.Exp).ToArray()), 1e-3)) * Gamma * WhiteSee(s);
                top[r, c] = below * lh;
            }
        });
        (dim, top) = (Soften(dim, 0.25 * (cols - 1) / w), Soften(top, 0.25 * (cols - 1) / w));
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
        {
            var light = Luma([sharp[0][r, c], sharp[1][r, c], sharp[2][r, c]]);
            var thick = s.WhiteMin + Math.Max(0, (1 - light) * (s.WhiteMax - s.WhiteMin) - dim[r, c]);
            top[r, c] += thick - off;
            white[r, c] = Math.Max(1, (int)Math.Round(thick / lh, MidpointRounding.AwayFromZero));
        }
        return new Plan(cols, rows, w, h, layers, white, most, new Relief(tops, top, rowsAt, colsAt));
    }

    /// <summary>
    /// The picture softened inside its shapes, not across them: a point is averaged with the ones round it that look like
    /// it. A plain blur mixed the colours on both sides of an edge, and left a coloured rim round a figure.
    /// </summary>
    static double[][,] SoftenInside(double[][,] v, double sigma)
    {
        int rows = v[0].GetLength(0), cols = v[0].GetLength(1), reach = Math.Max(1, (int)Math.Ceiling(sigma * 2.5));
        // What looks alike is judged on a slightly softened picture, so grain in the photo isn't taken for an edge.
        var like = v.Select(ch => Soften(ch, sigma * 0.4)).ToArray();
        var made = v.Select(_ => new double[rows, cols]).ToArray();
        Parallel.For(0, rows, r =>
        {
            for (var c = 0; c < cols; c++)
            {
                double all = 0, a = 0, b = 0, d = 0;
                for (var i = Math.Max(0, r - reach); i <= Math.Min(rows - 1, r + reach); i++)
                for (var j = Math.Max(0, c - reach); j <= Math.Min(cols - 1, c + reach); j++)
                {
                    double x = like[0][i, j] - like[0][r, c], y = like[1][i, j] - like[1][r, c], z = like[2][i, j] - like[2][r, c];
                    var weight = Math.Exp(-((i - r) * (i - r) + (j - c) * (j - c)) / (2 * sigma * sigma) - (x * x + y * y + z * z) / (2 * 0.15 * 0.15));
                    all += weight; a += weight * like[0][i, j]; b += weight * like[1][i, j]; d += weight * like[2][i, j];
                }
                made[0][r, c] = a / all; made[1][r, c] = b / all; made[2][r, c] = d / all;
            }
        });
        return made;
    }

    /// <summary>A soft blur (Gaussian, <paramref name="sigma"/> in points), the edges taken as going on as they are.</summary>
    static double[,] Soften(double[,] v, double sigma)
    {
        if (sigma < 0.3) return v;
        int rows = v.GetLength(0), cols = v.GetLength(1), reach = (int)Math.Ceiling(sigma * 3);
        var weight = Enumerable.Range(-reach, 2 * reach + 1).Select(i => Math.Exp(-i * i / (2 * sigma * sigma))).ToArray();
        var all = weight.Sum();
        var across = new double[rows, cols];
        var made = new double[rows, cols];
        Parallel.For(0, rows, r =>
        {
            for (var c = 0; c < cols; c++)
            {
                double sum = 0;
                for (var i = -reach; i <= reach; i++) sum += weight[i + reach] * v[r, Math.Clamp(c + i, 0, cols - 1)];
                across[r, c] = sum / all;
            }
        });
        Parallel.For(0, rows, r =>
        {
            for (var c = 0; c < cols; c++)
            {
                double sum = 0;
                for (var i = -reach; i <= reach; i++) sum += weight[i + reach] * across[Math.Clamp(r + i, 0, rows - 1), c];
                made[r, c] = sum / all;
            }
        });
        return made;
    }

    /// <summary>How the picture will look: one pixel per cell (RGBA), row 0 the top.</summary>
    public static FilamentPainting.Look Looks(Plan plan, Spec s)
    {
        var absorb = s.Colors.Select(f => Absorb(f, s.Backlit)).ToArray();
        var onWhite = s.Colors.Select(OnWhite).ToArray();
        var rgba = new byte[plan.Cols * plan.Rows * 4];
        // Back-lit, the brightest the panel gets is the thinnest white with no colour: show that as white.
        for (var r = 0; r < plan.Rows; r++)
        for (var c = 0; c < plan.Cols; c++)
        {
            var layers = plan.ColorLayers.Select(k => k[r, c]).ToArray();
            var seen = Seen(s, absorb, onWhite, layers, plan.WhiteLayers[r, c]);
            var i = (r * plan.Cols + c) * 4;
            for (var k = 0; k < 3; k++) rgba[i + k] = (byte)Math.Clamp(Math.Round(seen[k] * 255), 0, 255);
            rgba[i + 3] = 255;
        }
        return new FilamentPainting.Look(plan.Cols, plan.Rows, rgba);
    }

    /// <summary>
    /// Process changes for a back-lit picture: solid all through with no separate skins or ironing, as a plain lithophane
    /// is. Anything inside shows when it's lit: the first one had 15% infill, and its waves ran across the dark parts.
    /// </summary>
    public static void BacklitProcess(System.Text.Json.Nodes.JsonObject p)
    {
        var (brim, width) = (p["brim_type"]?.DeepClone(), p["brim_width"]?.DeepClone());
        Generators.LithophaneProcess(p);
        // It lies flat on a white sheet, so it needs no brim, which would take the tower's room on the plate.
        if (brim != null) p["brim_type"] = brim; else p.Remove("brim_type");
        if (width != null) p["brim_width"] = width; else p.Remove("brim_width");
    }

    /// <summary>
    /// The last edits to the project: the layers the colours were worked out in, and for a back-lit picture's stand
    /// ordinary walls and infill. No light goes through it, and solid in 0.08 mm layers it took four hours.
    /// </summary>
    public static void Finish(string project, double layer)
    {
        Slicer3mf.SetObjectLayerHeight(project, layer, Stack.FirstLayer);
        var skin = Math.Max(3, (int)Math.Ceiling(0.4 / layer - 1e-6)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        Slicer3mf.SetObjectSettings(project, "stand.stl", new Dictionary<string, string>
        {
            ["sparse_infill_density"] = "15%", ["top_shell_layers"] = skin, ["bottom_shell_layers"] = skin,
            ["top_shell_thickness"] = "0", ["bottom_shell_thickness"] = "0", ["outer_wall_speed"] = "100",
        });
    }

    /// <summary>
    /// Process changes for a picture seen in ordinary light, on its own or on a puzzle. It is half a million short moves
    /// round tiny dots, so how fast the head starts and stops sets the time, and a slow profile's gentle outer walls are
    /// lost on dots inside the picture. No ironing: it took an hour and a half on a 120 × 213 mm picture and drags each
    /// colour into the ones beside it.
    /// </summary>
    public static void FrontlitProcess(System.Text.Json.Nodes.JsonObject p)
    {
        Generators.Set(p, "ironing_type", "no ironing");
        foreach (var (key, least) in new[] { ("outer_wall_speed", 150), ("outer_wall_acceleration", 8000), ("inner_wall_acceleration", 10000), ("default_acceleration", 10000) })
        {
            var now = p[key] is System.Text.Json.Nodes.JsonArray { Count: > 0 } a ? a[0]?.ToString() : p[key]?.ToString();
            if (!double.TryParse(now, System.Globalization.CultureInfo.InvariantCulture, out var v) || v < least) Generators.Set(p, key, least.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
    }

    // ---- the parts ---------------------------------------------------------------------------------------------

    /// <summary>The panel's parts for the slicer (white is filament 1, the colours 2 to 4), and the stand if asked.</summary>
    public static List<GeneratedPart> Make(string photo, Spec s) => Build(photo, s).Parts;

    /// <summary>The parts and the plan behind them. A busy photo that makes too many triangles is worked again a little coarser.</summary>
    public static (List<GeneratedPart> Parts, Plan Plan) Build(string photo, Spec s)
    {
        var plan = Work(photo, s);
        if (s.Backlit) return (Parts(plan, s), plan);
        while (true)
        {
            var parts = Parts(plan, s);
            var tris = parts.Sum(p => p.Mesh.Triangles);
            const double limit = 1_000_000;
            if (tris <= limit || plan.Cols <= 40) return (parts, plan);
            var cols = Math.Max(40, (int)(plan.Cols * Math.Sqrt(0.9 * limit / tris) * 0.97));
            if (cols >= plan.Cols) cols = plan.Cols - 1;
            plan = Work(photo, s, cols);
        }
    }

    static List<GeneratedPart> Parts(Plan plan, Spec s)
    {
        int rows = plan.Rows, cols = plan.Cols;
        var lh = s.LayerHeight;
        var x0 = -plan.Width / 2;
        var y0 = -plan.Height / 2;
        var parts = new List<GeneratedPart>();
        if (plan.Smooth is { } smooth)
        {
            // One smooth solid inside another. Where parts of one object overlap, the slicer gives the plastic to the later
            // one: the white is the whole panel, and each colour takes its share out of the ones before it.
            const double first = Stack.FirstLayer;
            parts.Add(new GeneratedPart("white", Surface(smooth.Top, [.. Enumerable.Range(0, rows)], [.. Enumerable.Range(0, cols)], first, 0, plan, x0, y0), 1, "picture"));
            for (var k = 2; k >= 0; k--)
            {
                var t = smooth.ColorTops[k];
                if (t.Cast<double>().Max() < lh / 2) continue;
                parts.Add(new GeneratedPart($"color{k + 1}", Surface(t, smooth.Rows, smooth.Cols, first, first, plan, x0, y0, lh * 0.3), k + 2, "picture"));
            }
        }
        else
        {
            parts.Add(new GeneratedPart("white", new Mesh().Box(x0, y0, 0, x0 + plan.Width, y0 + plan.Height, Thickness(plan, s)), 1, "picture"));
            parts.AddRange(Inks(plan, s, x0, y0));
        }
        if (s.Stand)
        {
            // The stand's slot takes a plain white strip under the picture, as thick as the panel, so none of the picture hides in it.
            var thick = Thickness(plan, s);
            var slot = Lithophane.SlotFor(plan.Height);
            var tab = new Mesh().Box(x0, y0 - slot, 0, x0 + plan.Width, y0, thick);
            parts.Add(new GeneratedPart("tab", tab, 1, "picture"));
            var stand = Lithophane.Holder(plan.Width, thick, plan.Height, shelf: s.Backlit);
            // Beside the panel or behind it, turned a quarter if that's what fits. The slicer arranges them.
            switch (Lithophane.Layout((plan.Width, plan.Height + slot), Lithophane.Size(stand)))
            {
                case Lithophane.PlateFit.AsIs: break;
                case Lithophane.PlateFit.Turned: stand = Lithophane.Turn(stand); break;
                default: throw new InvalidOperationException("The picture and its stand don't fit on one plate together. Make it a little smaller, or untick the stand.");
            }
            parts.Add(new GeneratedPart("stand", stand, 1, "stand"));
        }
        return parts;
    }

    /// <summary>
    /// A closed solid the size of the panel, flat underneath at <paramref name="bottom"/>, with a smooth top through the
    /// rows <paramref name="rs"/> and columns <paramref name="cs"/> of <paramref name="z"/> (mm above
    /// <paramref name="above"/>, at least <paramref name="least"/>). With <paramref name="down"/> it is the other way up:
    /// flat on top at <paramref name="bottom"/>, and z is how far it reaches below.
    /// </summary>
    static Mesh Surface(double[,] z, IReadOnlyList<int> rs, IReadOnlyList<int> cs, double above, double bottom, Plan plan, double x0, double y0, double least = 0, bool down = false)
    {
        var way = down ? -1 : 1;
        double X(int j) => x0 + plan.Width * cs[j] / (plan.Cols - 1);
        double Y(int i) => y0 + plan.Height * (1 - rs[i] / (double)(plan.Rows - 1));
        (double, double, double) T(int i, int j) => (X(j), Y(i), above + way * Math.Max(z[rs[i], cs[j]], least));
        (double, double, double) B(int i, int j) => (X(j), Y(i), bottom);
        var made = new Mesh();
        // Upside down, every triangle turns round to go on facing out.
        var m = (Triangle: (Action<(double, double, double), (double, double, double), (double, double, double)>)((a, b, c) =>
        {
            if (down) made.Triangle(a, c, b); else made.Triangle(a, b, c);
        }), 0);
        int n = rs.Count - 1, w = cs.Count - 1;
        for (var i = 0; i < n; i++)
        for (var j = 0; j < w; j++)
        {
            m.Triangle(T(i, j), T(i + 1, j), T(i + 1, j + 1));
            m.Triangle(T(i, j), T(i + 1, j + 1), T(i, j + 1));
        }
        // Round the edge counter-clockwise from above: the walls, and the underside as a fan from its middle.
        var ring = new List<(int I, int J)>();
        for (var j = 0; j < w; j++) ring.Add((n, j));
        for (var i = n; i > 0; i--) ring.Add((i, w));
        for (var j = w; j > 0; j--) ring.Add((0, j));
        for (var i = 0; i < n; i++) ring.Add((i, 0));
        var middle = (x0 + plan.Width / 2, y0 + plan.Height / 2, bottom);
        for (var k = 0; k < ring.Count; k++)
        {
            var (a, b) = (ring[k], ring[(k + 1) % ring.Count]);
            m.Triangle(B(a.I, a.J), B(b.I, b.J), T(b.I, b.J));
            m.Triangle(B(a.I, a.J), T(b.I, b.J), T(a.I, a.J));
            m.Triangle(middle, B(b.I, b.J), B(a.I, a.J));
        }
        return made;
    }

    /// <summary>
    /// A front-lit picture's colours, each a solid from its underside to the flat face, one inside another: the later one
    /// takes its share out of those before it, and all of them out of the white. The underside goes smoothly through the
    /// cells' middles, not in a step round every cell: a fifth of the triangles, so a big picture keeps its fine cells, and a
    /// single cell comes out as a round dot. The jigsaw puzzle colours its pieces with the same ones.
    /// </summary>
    internal static List<GeneratedPart> Inks(Plan plan, Spec s, double x0, double y0)
    {
        int rows = plan.Rows, cols = plan.Cols;
        var lh = s.LayerHeight;
        var face = Thickness(plan, s);
        var under = new double[rows, cols];
        var inks = new List<GeneratedPart>();
        for (var k = 2; k >= 0; k--)
        {
            var any = false;
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++) { under[r, c] += plan.ColorLayers[k][r, c] * lh; any |= plan.ColorLayers[k][r, c] > 0; }
            if (any)
                inks.Insert(0, new GeneratedPart($"color{k + 1}", Surface(under, [.. Enumerable.Range(0, rows)], [.. Enumerable.Range(0, cols)],
                    face, face, plan, x0, y0, lh * 0.3, down: true), k + 2, "picture"));
        }
        return inks;
    }
}
