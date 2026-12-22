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
/// thick where the picture is dark, so the white gives the light and dark and the colours tint it.</item>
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
    public sealed record Plan(int Cols, int Rows, double Width, double Height, int[][,] ColorLayers, int[,] WhiteLayers, int ColorMost);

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
        Stack.Z(Thickest(plan) + (s.Backlit ? 1 - SheetLayers(s) : 0), s.LayerHeight, Stack.FirstLayer);

    public static void Validate(Spec s)
    {
        if (s.Size is < 40 or > 250) throw new InvalidOperationException("The longest side is 40 to 250 mm.");
        if (s.LayerHeight is < 0.04 or > 0.2) throw new InvalidOperationException("The layer height is 0.04 to 0.2 mm.");
        if (s.Depth < s.LayerHeight || s.Depth > 3) throw new InvalidOperationException("Each colour is at least one layer and at most 3 mm.");
        if (s.Colors == null || s.Colors.Count != 3) throw new InvalidOperationException("Choose three colours (cyan, magenta and yellow work best).");
        foreach (var f in s.Colors.Append(s.White))
            if (f.SeeThrough is <= 0 or > 20) throw new InvalidOperationException("The see-through is more than 0 and at most 20 mm.");
        if (s.WhiteMin < 0.2 || s.WhiteMin > 6) throw new InvalidOperationException("The white is 0.2 to 6 mm.");
        if (s.Backlit && s.WhiteMax <= s.WhiteMin) throw new InvalidOperationException("The thick white must be more than the thin white.");
        if (s.Backlit && s.WhiteMax > 8) throw new InvalidOperationException("The thick white is at most 8 mm.");
    }

    // ---- the colour maths --------------------------------------------------------------------------------------

    /// <summary>
    /// How much light of each channel (red, green, blue: 0 to 1) a filament lets through per mm, as a log: a filament
    /// shows its own colour at its see-through thickness, so channel c passes (colour_c)^(mm / seeThrough).
    /// </summary>
    static double[] Absorb(FilamentPainting.Filament f) =>
        new double[] { f.Color.R, f.Color.G, f.Color.B }.Select(v => Math.Log(Math.Max(v, 8.0) / 255.0) / f.SeeThrough).ToArray();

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
    static double[] Seen(Spec s, double[][] absorb, double[] whiteAbsorb, int[] layers, int white)
    {
        var passes = s.Backlit ? 1 : 2;
        var outp = new double[3];
        for (var c = 0; c < 3; c++)
        {
            var log = 0.0;
            for (var k = 0; k < layers.Length; k++) log += passes * absorb[k][c] * layers[k] * s.LayerHeight;
            if (s.Backlit) log += WhiteLog(s, white * s.LayerHeight);
            else log += Math.Log(Math.Max(s.White.Color.ToArgbChannel(c), 8) / 255.0);
            outp[c] = Math.Exp(log);
        }
        return outp;
    }

    /// <summary>The white's light, as a log, relative to its thinnest: back-lit white dims evenly as it gets thicker.</summary>
    static double WhiteLog(Spec s, double mm) => -(mm - s.WhiteMin) / s.White.SeeThrough;

    static double ToArgbChannel(this Color c, int i) => i == 0 ? c.R : i == 1 ? c.G : c.B;

    /// <summary>Works the photo out into layers.</summary>
    public static Plan Work(string photo, Spec s, int? wantCols = null)
    {
        Validate(s);
        var pic = Lithophane.LoadTurned(photo, s.Turn);
        double w = pic.Width >= pic.Height ? s.Size : s.Size * pic.Width / pic.Height;
        double h = pic.Width >= pic.Height ? s.Size * pic.Height / pic.Width : s.Size;
        // About 0.6 mm a cell, near the nozzle's line.
        var cols = wantCols ?? Math.Clamp((int)Math.Round(w / 0.6), 16, 300);
        var rows = Math.Clamp((int)Math.Round(cols * h / w), 8, 400);
        var rgb = Average(pic, cols, rows);

        var lh = s.LayerHeight;
        var most = Math.Max(1, (int)Math.Round(s.Depth / lh));
        var absorb = s.Colors.Select(Absorb).ToArray();
        var colorLayers = s.Colors.Select(_ => new int[rows, cols]).ToArray();
        var white = new int[rows, cols];
        var whiteMin = Math.Max(1, (int)Math.Round(s.WhiteMin / lh));
        var whiteMax = s.Backlit ? Math.Max(whiteMin + 1, (int)Math.Round(s.WhiteMax / lh)) : whiteMin;
        // Whole layers are coarse steps (a colour has only a handful), so each cell's rounding is passed on to the cells
        // after it (Floyd–Steinberg): a smooth sky comes out smooth, not in rings.
        var err = Enumerable.Range(0, 4).Select(_ => new double[rows + 1, cols + 2]).ToArray();
        int Dither(double[,] e, int r, int c, double want, int low, int high)
        {
            var d = want + e[r, c + 1];
            var q = Math.Clamp((int)Math.Round(d, MidpointRounding.AwayFromZero), low, high);
            var left = Math.Clamp(d - q, -1, 1);
            e[r, c + 2] += left * 7 / 16;
            e[r + 1, c] += left * 3 / 16;
            e[r + 1, c + 1] += left * 5 / 16;
            e[r + 1, c + 2] += left * 1 / 16;
            return q;
        }
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
        {
            var px = new double[] { rgb[(r * cols + c) * 3] / 255.0, rgb[(r * cols + c) * 3 + 1] / 255.0, rgb[(r * cols + c) * 3 + 2] / 255.0 };
            double[] want;
            if (s.Backlit)
            {
                // The colours tint; the white does the light and dark. So the colours aim for the colour at full brightness.
                var top = Math.Max(px.Max(), 1e-3);
                want = px.Select(v => v / top).ToArray();
            }
            else
            {
                // Off a white that is not quite white: aim for the photo relative to it.
                want = new double[3];
                for (var k = 0; k < 3; k++) want[k] = px[k] / Math.Max(s.White.Color.ToArgbChannel(k) / 255.0, 0.05);
            }
            var mm = Fit(absorb, want, most * lh, s.Backlit ? 1 : 2);
            var layers = new int[3];
            for (var k = 0; k < 3; k++) colorLayers[k][r, c] = layers[k] = Dither(err[k], r, c, mm[k] / lh, 0, most);
            if (!s.Backlit) { white[r, c] = whiteMin; continue; }
            // How much the colours dim it already (as brightness), and the white that makes up the rest.
            double Luma(double[] v) => 0.299 * v[0] + 0.587 * v[1] + 0.114 * v[2];
            var tinted = Seen(s, absorb, Absorb(s.White), layers, whiteMin);
            var need = Luma(px) / Math.Max(Luma(tinted), 1e-4);
            var whiteMm = s.WhiteMin - s.White.SeeThrough * Math.Log(Math.Clamp(need, 1e-4, 1));
            white[r, c] = Dither(err[3], r, c, whiteMm / lh, whiteMin, whiteMax);
        }
        return new Plan(cols, rows, w, h, colorLayers, white, most);
    }

    /// <summary>How the picture will look: one pixel per cell (RGBA), row 0 the top.</summary>
    public static FilamentPainting.Look Looks(Plan plan, Spec s)
    {
        var absorb = s.Colors.Select(Absorb).ToArray();
        var whiteAbsorb = Absorb(s.White);
        var rgba = new byte[plan.Cols * plan.Rows * 4];
        // Back-lit, the brightest the panel gets is the thinnest white with no colour: show that as white.
        for (var r = 0; r < plan.Rows; r++)
        for (var c = 0; c < plan.Cols; c++)
        {
            var layers = plan.ColorLayers.Select(k => k[r, c]).ToArray();
            var seen = Seen(s, absorb, whiteAbsorb, layers, plan.WhiteLayers[r, c]);
            var i = (r * plan.Cols + c) * 4;
            for (var k = 0; k < 3; k++) rgba[i + k] = (byte)Math.Clamp(Math.Round(seen[k] * 255), 0, 255);
            rgba[i + 3] = 255;
        }
        return new FilamentPainting.Look(plan.Cols, plan.Rows, rgba);
    }

    // ---- the parts ---------------------------------------------------------------------------------------------

    /// <summary>The panel's parts for the slicer (white is filament 1, the colours 2 to 4), and the stand if asked.</summary>
    public static List<GeneratedPart> Make(string photo, Spec s) => Build(photo, s).Parts;

    /// <summary>The parts and the plan behind them. A busy photo that makes too many triangles is worked again a little coarser.</summary>
    public static (List<GeneratedPart> Parts, Plan Plan) Build(string photo, Spec s)
    {
        var plan = Work(photo, s);
        while (true)
        {
            var parts = Parts(plan, s);
            var tris = parts.Sum(p => p.Mesh.Triangles);
            if (tris <= 420_000 || plan.Cols <= 40) return (parts, plan);
            var cols = Math.Max(40, (int)(plan.Cols * Math.Sqrt(380_000.0 / tris) * 0.97));
            if (cols >= plan.Cols) cols = plan.Cols - 1;
            plan = Work(photo, s, cols);
        }
    }

    static List<GeneratedPart> Parts(Plan plan, Spec s)
    {
        int rows = plan.Rows, cols = plan.Cols;
        var lh = s.LayerHeight;
        var cell = plan.Width / cols;
        var bands = Bands(plan, s);
        var x0 = -plan.Width / 2;
        var y0 = -plan.Height / 2;
        var parts = new List<GeneratedPart>();
        foreach (var (name, fil, l, h) in bands)
        {
            var m = Stack.Solid(l, h, rows, cols, cell, x0, y0, lh, Stack.FirstLayer);
            if (m.Triangles > 0) parts.Add(new GeneratedPart(name, m, fil, "picture"));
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
    /// Each filament's band in every cell, bottom to top, in layers: white is filament 1, the colours 2 to 4. The jigsaw
    /// puzzle cuts the same bands into pieces.
    /// </summary>
    internal static List<(string Name, int Filament, int[,] Lo, int[,] Hi)> Bands(Plan plan, Spec s)
    {
        int rows = plan.Rows, cols = plan.Cols;
        // The bands of each cell, bottom to top. Back-lit: one white sheet on the bed (small patches of four filaments
        // don't stick by themselves), the colours on it, the white lithophane on top. Front-lit: the white at the back,
        // the colours on top, so the panel's face is flat.
        var top = s.Backlit ? 0 : Thickest(plan);
        var bands = new List<(string Name, int Filament, int[,] Lo, int[,] Hi)>();
        var lo = new int[rows, cols];
        var hi = new int[rows, cols];
        if (s.Backlit)
        {
            var at = new int[rows, cols];
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++) at[r, c] = 1;
            var (sheet, off) = ((int[,])at.Clone(), SheetLayers(s));
            for (var k = 0; k < 3; k++)
            {
                var (l, h) = (new int[rows, cols], new int[rows, cols]);
                for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++) { l[r, c] = at[r, c]; h[r, c] = at[r, c] += plan.ColorLayers[k][r, c]; }
                bands.Add(($"color{k + 1}", k + 2, l, h));
            }
            var (wl, wh) = (new int[rows, cols], new int[rows, cols]);
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++) { wl[r, c] = at[r, c]; wh[r, c] = at[r, c] + plan.WhiteLayers[r, c] - off; }
            bands.Insert(0, ("white", 1, wl, wh));
            bands.Insert(0, ("sheet", 1, new int[rows, cols], sheet));
        }
        else
        {
            var at = new int[rows, cols];
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                var sum = plan.ColorLayers.Sum(k => k[r, c]);
                at[r, c] = top - sum;
            }
            var (wl, wh) = (new int[rows, cols], (int[,])at.Clone());
            bands.Add(("white", 1, wl, wh));
            for (var k = 0; k < 3; k++)
            {
                var (l, h) = (new int[rows, cols], new int[rows, cols]);
                for (var r = 0; r < rows; r++)
                for (var c = 0; c < cols; c++) { l[r, c] = at[r, c]; h[r, c] = at[r, c] += plan.ColorLayers[k][r, c]; }
                bands.Add(($"color{k + 1}", k + 2, l, h));
            }
        }
        return bands;
    }
}
