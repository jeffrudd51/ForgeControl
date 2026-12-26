namespace ForgeControl.Services;

/// <summary>
/// A simple picture (a logo, a drawing, clip art) as flat areas of a few colors. Nothing is made up: every edge is the
/// picture's own. The soft pixels along an edge go to one side or the other, and the background can be taken away.
/// </summary>
public static class PictureShapes
{
    /// <summary>
    /// The picture on its own pixels, row 0 at the bottom. <paramref name="Slot"/> is each pixel's color in
    /// <paramref name="Colors"/> (the biggest area first), or -1 where there is no picture.
    /// </summary>
    public sealed record Areas(int W, int H, int[] Slot, List<PictureColors.Rgb> Colors, byte[] Light)
    {
        public double High(double width) => width * H / W;
    }

    const int Most = 900, Least = 500;

    /// <param name="colors">How many colors to keep, 1 to 4.</param>
    /// <param name="noBackground">Take away the color round the edge of the picture. A see-through background always goes.</param>
    public static Areas Read(string file, int colors, bool noBackground)
    {
        if (!System.IO.File.Exists(file)) throw new InvalidOperationException("That picture isn't there any more. Choose it again.");
        var pic = Lithophane.Load(file);
        return Read(new PictureColors.Image(pic.Pixels, pic.Width, pic.Height), colors, noBackground);
    }

    public static Areas Read(PictureColors.Image picture, int colors, bool noBackground)
    {
        colors = Math.Clamp(colors, 1, 4);
        var longest = Math.Max(picture.Width, picture.Height);
        var small = longest < Least ? (double)Least / longest : 1;
        var img = Sized(picture, longest > Most ? (double)Most / longest : small);
        int w = img.Width, h = img.Height, n = w * h;

        var on = new bool[n];
        for (var i = 0; i < n; i++) on[i] = img.Bgra[i * 4 + 3] >= 128;
        var clear = on.Count(v => !v);
        if (clear < n * 0.01 && noBackground) DropBackground(img, on);
        if (on.Count(v => v) < n * 0.002) throw new InvalidOperationException("Nothing is left of this picture once its background is taken away. Untick Remove the background.");

        // The colors come from what is left, not from the background.
        var solid = (byte[])img.Bgra.Clone();
        for (var i = 0; i < n; i++) solid[i * 4 + 3] = on[i] ? (byte)255 : (byte)0;
        var cut = new PictureColors.Image(solid, w, h);
        List<PictureColors.Rgb> palette;
        try { palette = PictureColors.MainColors(cut, colors).Select(c => c.Color).ToList(); }
        catch (InvalidOperationException) { palette = [Average(cut, on)]; }   // only thin lines: one color

        var slot = new int[n];
        var seen = new System.Collections.Concurrent.ConcurrentDictionary<int, int>();
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                if (!on[i]) { slot[i] = -1; continue; }
                var c = cut.At(x, y);
                slot[i] = seen.GetOrAdd(c.R << 16 | c.G << 8 | c.B, _ => Nearest(c, palette));
            }
        });
        // The soft edge between two colors can look like a third: a strip that thin goes to the areas beside it.
        if (palette.Count > 1) Thin(slot, w, h, palette.Count, 0.8 * small);

        // Biggest first, colors nothing uses dropped, and the picture turned so that row 0 is its bottom.
        var size = new int[palette.Count];
        foreach (var s in slot) if (s >= 0) size[s]++;
        var order = Enumerable.Range(0, palette.Count).Where(k => size[k] > 0).OrderByDescending(k => size[k]).ToList();
        var flipped = new int[n];
        var light = new byte[n];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var to = (h - 1 - y) * w + x;
                flipped[to] = slot[y * w + x] < 0 ? -1 : order.IndexOf(slot[y * w + x]);
                var c = img.At(x, y);
                light[to] = (byte)(0.299 * c.R + 0.587 * c.G + 0.114 * c.B);
            }
        return new(w, h, flipped, order.Select(k => palette[k]).ToList(), light);
    }

    static int Nearest(PictureColors.Rgb c, List<PictureColors.Rgb> palette)
    {
        var best = 0;
        var off = double.MaxValue;
        for (var k = 0; k < palette.Count; k++)
            if (PictureColors.Difference(c, palette[k]) is var d && d < off) (best, off) = (k, d);
        return best;
    }

    static PictureColors.Rgb Average(PictureColors.Image img, bool[] on)
    {
        long r = 0, g = 0, b = 0, n = 0;
        for (var i = 0; i < on.Length; i++) if (on[i]) { b += img.Bgra[i * 4]; g += img.Bgra[i * 4 + 1]; r += img.Bgra[i * 4 + 2]; n++; }
        n = Math.Max(1, n);
        return new((byte)(r / n), (byte)(g / n), (byte)(b / n));
    }

    /// <summary>
    /// What can be reached from the picture's edge without leaving the background's color. White inside a drawing on
    /// white paper stays, because the drawing's lines are in the way.
    /// </summary>
    static void DropBackground(PictureColors.Image img, bool[] on)
    {
        int w = img.Width, h = img.Height;
        var rim = new List<int>();
        for (var x = 0; x < w; x++) { rim.Add(x); rim.Add((h - 1) * w + x); }
        for (var y = 0; y < h; y++) { rim.Add(y * w); rim.Add(y * w + w - 1); }
        PictureColors.Rgb C(int i) => img.At(i % w, i / w);
        // The color most of the edge has: the one with the most others like it.
        var some = rim.Where((_, i) => i % Math.Max(1, rim.Count / 200) == 0).Select(C).ToList();
        var back = some.MaxBy(a => some.Count(b => PictureColors.Difference(a, b) < 8));
        var like = new Dictionary<int, bool>();
        bool Back(int i)
        {
            var c = C(i);
            var key = c.R << 16 | c.G << 8 | c.B;
            return like.TryGetValue(key, out var v) ? v : like[key] = PictureColors.Difference(c, back) < 14;
        }
        var todo = new Stack<int>();
        void Try(int i) { if (on[i] && Back(i)) { on[i] = false; todo.Push(i); } }
        foreach (var i in rim) Try(i);
        while (todo.Count > 0)
        {
            var i = todo.Pop();
            int x = i % w, y = i / w;
            if (x > 0) Try(i - 1);
            if (x < w - 1) Try(i + 1);
            if (y > 0) Try(i - w);
            if (y < h - 1) Try(i + w);
        }
    }

    /// <summary>Strips narrower than about two of the picture's own pixels join the nearest wider area.</summary>
    static void Thin(int[] slot, int w, int h, int colors, double half)
    {
        var g = new Field.Grid(0, 0, w, h, 1);
        var near = new float[colors][];
        Parallel.For(0, colors, k =>
        {
            var out2 = Field.Squares(g, i => slot[i] != k);
            var limit = (float)(half * half);
            // The middle of an area that is wide enough, and how far every other pixel is from one.
            near[k] = Field.Squares(g, i => slot[i] == k && out2[i] > limit * 1.6f);
        });
        var before = (int[])slot.Clone();
        Parallel.For(0, slot.Length, i =>
        {
            if (before[i] < 0) return;
            var own = near[before[i]][i];
            if (own <= (1.8 * half + 1) * (1.8 * half + 1)) return;
            var best = before[i];
            var off = float.MaxValue;
            for (var k = 0; k < colors; k++) if (near[k][i] < off) (best, off) = (k, near[k][i]);
            if (off < 1e11f) slot[i] = best;
        });
    }

    /// <summary>The picture bigger or smaller: averaged on the way down, smoothly filled in on the way up.</summary>
    internal static PictureColors.Image Sized(PictureColors.Image src, double by)
    {
        if (Math.Abs(by - 1) < 1e-6) return src;
        int w = Math.Max(1, (int)Math.Round(src.Width * by)), h = Math.Max(1, (int)Math.Round(src.Height * by));
        var dst = new byte[w * h * 4];
        Parallel.For(0, h, y =>
        {
            Span<double> sum = stackalloc double[4];
            for (var x = 0; x < w; x++)
            {
                sum.Clear();
                double total = 0;
                if (by < 1)
                {
                    int x0 = (int)(x / by), x1 = Math.Clamp((int)((x + 1) / by), x0 + 1, src.Width), y0 = (int)(y / by), y1 = Math.Clamp((int)((y + 1) / by), y0 + 1, src.Height);
                    for (var yy = Math.Min(y0, src.Height - 1); yy < y1; yy++)
                        for (var xx = Math.Min(x0, src.Width - 1); xx < x1; xx++) Add(sum, ref total, xx, yy, 1);
                }
                else
                {
                    double sx = (x + 0.5) / by - 0.5, sy = (y + 0.5) / by - 0.5;
                    int cx = (int)Math.Floor(sx), cy = (int)Math.Floor(sy);
                    for (var j = -1; j <= 2; j++)
                        for (var i = -1; i <= 2; i++)
                            Add(sum, ref total, Math.Clamp(cx + i, 0, src.Width - 1), Math.Clamp(cy + j, 0, src.Height - 1), Curve(sx - cx - i) * Curve(sy - cy - j));
                }
                var d = (y * w + x) * 4;
                var a = sum[3];
                for (var c = 0; c < 3; c++) dst[d + c] = (byte)Math.Clamp(a > 1e-6 ? sum[c] / a : 0, 0, 255);
                dst[d + 3] = (byte)Math.Clamp(a / Math.Max(1e-9, total), 0, 255);
            }
        });
        return new(dst, w, h);

        // Colors count by how solid they are, or a see-through pixel's black would darken the edge.
        void Add(Span<double> sum, ref double total, int x, int y, double weight)
        {
            var i = (y * src.Width + x) * 4;
            var a = src.Bgra[i + 3] * weight;
            for (var c = 0; c < 3; c++) sum[c] += src.Bgra[i + c] * a;
            sum[3] += a;
            total += weight;
        }
        // A soft curve through the pixels (a cubic B-spline): no steps and no halo.
        static double Curve(double t)
        {
            t = Math.Abs(t);
            return t < 1 ? (4 - 6 * t * t + 3 * t * t * t) / 6 : t < 2 ? Math.Pow(2 - t, 3) / 6 : 0;
        }
    }
}
