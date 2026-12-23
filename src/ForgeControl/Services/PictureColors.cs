using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using static ForgeControl.Services.Sculpt;
using SMesh = ForgeControl.Services.Sculpt.Mesh;

namespace ForgeControl.Services;

/// <summary>
/// Colours a model made from a picture with the picture's own colours, as up to four filaments: the picture's main
/// colours are found, laid onto the model from the front (the way the picture saw it), the parts the picture can't
/// see take the colour of the nearest part it can (or are painted from a second picture of the back, when there is
/// one), and specks too small to print are smoothed away. The result is a
/// 3MF painted the way the slicer's colour painting stores it, so it opens ready to print in several colours.
/// </summary>
public static class PictureColors
{
    public readonly record struct Rgb(byte R, byte G, byte B)
    {
        public string Hex => $"#{R:X2}{G:X2}{B:X2}";
    }

    /// <summary>
    /// Slot[t] is the filament (1..Palette.Count) for triangle t; Palette[n-1] is filament n's colour as seen in the
    /// picture, Share[n-1] how much of the surface it covers (0..1).
    /// </summary>
    public sealed record Painting(int[] Slot, List<Rgb> Palette, List<double> Share);

    // ---- the picture -------------------------------------------------------------------------------------------------

    public sealed record Image(byte[] Bgra, int Width, int Height)
    {
        public byte A(int x, int y) => Bgra[(y * Width + x) * 4 + 3];
        public Rgb At(int x, int y) { var i = (y * Width + x) * 4; return new Rgb(Bgra[i + 2], Bgra[i + 1], Bgra[i]); }

        bool[]? _inner;
        /// <summary>
        /// Solid pixels a little way in from the edge: a cut-out's edge keeps a fringe of the old background (often a
        /// dark line), which would otherwise count as a colour of the object.
        /// </summary>
        public bool Inner(int x, int y) => (_inner ??= Erode())[y * Width + x];

        bool[] Erode()
        {
            var r = Math.Max(2, Math.Max(Width, Height) / 200);
            var solid = new bool[Width * Height];
            for (var i = 0; i < solid.Length; i++) solid[i] = Bgra[i * 4 + 3] > 128;
            // A square min filter, rows then columns.
            var rows = new bool[solid.Length];
            for (var y = 0; y < Height; y++)
            {
                for (var x = 0; x < Width; x++)
                {
                    var ok = true;
                    for (var d = -r; d <= r && ok; d++) { var xx = x + d; ok = xx >= 0 && xx < Width && solid[y * Width + xx]; }
                    rows[y * Width + x] = ok;
                }
            }
            var inner = new bool[solid.Length];
            for (var x = 0; x < Width; x++)
            for (var y = 0; y < Height; y++)
            {
                var ok = true;
                for (var d = -r; d <= r && ok; d++) { var yy = y + d; ok = yy >= 0 && yy < Height && rows[yy * Width + x]; }
                inner[y * Width + x] = ok;
            }
            return inner;
        }
    }

    public static Image Load(string png)
    {
        using var f = File.OpenRead(png);
        var frame = BitmapDecoder.Create(f, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
        var bmp = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
        bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
        return new Image(px, bmp.PixelWidth, bmp.PixelHeight);
    }

    // ---- colours -----------------------------------------------------------------------------------------------------

    /// <summary>
    /// CIE Lab with lightness at 0.7: shading (the same fur in light and shadow) counts for less than hue, but a white
    /// chest stays apart from the orange around it (at 0.5 the two merged into one muddy grey).
    /// </summary>
    static (double L, double A, double B) Lab(Rgb c)
    {
        static double Lin(byte v) { var s = v / 255.0; return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4); }
        double r = Lin(c.R), g = Lin(c.G), b = Lin(c.B);
        double x = (0.4124 * r + 0.3576 * g + 0.1805 * b) / 0.95047, y = 0.2126 * r + 0.7152 * g + 0.0722 * b, z = (0.0193 * r + 0.1192 * g + 0.9505 * b) / 1.08883;
        static double F(double t) => t > 0.008856 ? Math.Cbrt(t) : 7.787 * t + 16.0 / 116;
        double fx = F(x), fy = F(y), fz = F(z);
        return ((116 * fy - 16) * 0.7, 500 * (fx - fy), 200 * (fy - fz));
    }

    static double Dist((double L, double A, double B) p, (double L, double A, double B) q) =>
        Math.Sqrt((p.L - q.L) * (p.L - q.L) + (p.A - q.A) * (p.A - q.A) + (p.B - q.B) * (p.B - q.B));

    /// <summary>How alike two colours look (0 = the same; under about 12 hard to tell apart).</summary>
    public static double Difference(Rgb a, Rgb b) => Dist(Lab(a), Lab(b));

    /// <summary>
    /// The picture's main colours (up to <paramref name="most"/>), from its solid pixels: k-means into more groups than
    /// colours, groups that cover under 2% or look alike merged, then the colours that cover the picture best kept.
    /// Biggest first.
    /// </summary>
    public static List<(Rgb Color, double Share)> MainColors(Image img, int most)
    {
        var rnd = new Random(1);
        var samples = new List<(Rgb C, (double, double, double) P)>();
        var step = Math.Max(1, (int)Math.Sqrt(img.Width * img.Height / 40000.0));
        for (var y = 0; y < img.Height; y += step)
        for (var x = 0; x < img.Width; x += step)
            if (img.Inner(x, y)) { var c = img.At(x, y); samples.Add((c, Lab(c))); }
        if (samples.Count == 0) throw new InvalidOperationException("The picture has nothing solid in it to take colours from.");

        // k-means++ start, then refine. More groups than colours: a small bright colour (a white chest on an orange
        // fox) is found on its own instead of being averaged into the big one.
        var groupsWanted = Math.Min(samples.Count, Math.Max(most + 4, 6));
        var centers = new List<(double L, double A, double B)> { samples[rnd.Next(samples.Count)].P };
        while (centers.Count < groupsWanted)
        {
            var d = samples.Select(s => centers.Min(c => Dist(s.P, c))).Select(v => v * v).ToArray();
            var pick = rnd.NextDouble() * d.Sum();
            var i = 0;
            for (; i < d.Length - 1 && pick > d[i]; i++) pick -= d[i];
            centers.Add(samples[i].P);
        }
        var label = new int[samples.Count];
        for (var round = 0; round < 25; round++)
        {
            for (var s = 0; s < samples.Count; s++) label[s] = Nearest(centers, samples[s].P);
            for (var k = 0; k < centers.Count; k++)
            {
                var mine = Enumerable.Range(0, samples.Count).Where(s => label[s] == k).ToList();
                if (mine.Count > 0) centers[k] = (mine.Average(s => samples[s].P.Item1), mine.Average(s => samples[s].P.Item2), mine.Average(s => samples[s].P.Item3));
            }
        }

        var groups = Enumerable.Range(0, centers.Count).Select(k => Enumerable.Range(0, samples.Count).Where(s => label[s] == k).ToList()).ToList();
        // Merge the smallest group into its nearest while one is tiny or two look alike.
        while (groups.Count > 1)
        {
            var mid = groups.Select(g => Center(g)).ToList();
            int worst = -1, into = -1;
            var small = groups.Select((g, k) => (g.Count, k)).Where(t => t.Count < samples.Count * 0.02).OrderBy(t => t.Count).FirstOrDefault();
            if (small.Count > 0 || groups.Any(g => g.Count == 0))
            {
                worst = groups.FindIndex(g => g.Count == 0) is var e and >= 0 ? e : small.k;
                into = Enumerable.Range(0, groups.Count).Where(k => k != worst).MinBy(k => Dist(mid[k], mid[worst]));
            }
            else
            {
                var pairs = from p in Enumerable.Range(0, groups.Count) from q in Enumerable.Range(p + 1, groups.Count - p - 1)
                            select (p, q, d: Dist(mid[p], mid[q]));
                var close = pairs.MinBy(t => t.d);
                if (close.d >= 26) break;   // the same colour in light and shade is about 20 apart
                (worst, into) = groups[close.p].Count < groups[close.q].Count ? (close.p, close.q) : (close.q, close.p);
            }
            groups[into].AddRange(groups[worst]);
            groups.RemoveAt(worst);
        }

        // More colours than the printer has filaments: keep the biggest, then the one that adds the most to the
        // palette (its share times how far it looks from the colours kept), so a light colour isn't dropped for a
        // second shade of the biggest one.
        if (groups.Count > most)
        {
            var mid = groups.Select(g => Center(g)).ToList();
            var keep = new List<int> { Enumerable.Range(0, groups.Count).MaxBy(k => groups[k].Count) };
            while (keep.Count < most)
            {
                var next = Enumerable.Range(0, groups.Count)
                                     .Where(k => !keep.Contains(k))
                                     .MaxBy(k => groups[k].Count * keep.Min(c => Dist(mid[c], mid[k])));
                keep.Add(next);
            }
            groups = keep.OrderByDescending(k => groups[k].Count).Select(k => groups[k]).ToList();
        }
        var colours = groups.OrderByDescending(g => g.Count)
                            .Select(g => (C: Lit(g.Select(s => samples[s]).ToList()), S: g.Count / (double)samples.Count)).ToList();
        // Two colours can end up looking alike (a white chest and a cream belly): one filament, not two. Greys and
        // whites are merged further apart than colours are: shading splits white fur into two greys that a print
        // should show as one light filament, while a grey and an orange stay apart even when they are close.
        static double Chroma(Rgb c) { var p = Lab(c); return Math.Sqrt(p.A * p.A + p.B * p.B); }
        for (var i = colours.Count - 1; i > 0; i--)
            for (var j = 0; j < i; j++)
            {
                var sameFamily = Chroma(colours[i].C) < 20 && Chroma(colours[j].C) < 20;
                if (Difference(colours[i].C, colours[j].C) < (sameFamily ? 30 : 18))
                {
                    // Two whites stay the lighter one: the darker grey is that white in shade.
                    var keep = sameFamily && Lab(colours[i].C).L > Lab(colours[j].C).L ? colours[i].C : colours[j].C;
                    colours[j] = (keep, colours[j].S + colours[i].S);
                    colours.RemoveAt(i);
                    break;
                }
            }
        // One colour in light and in shade: the same hue, and it fades from one to the other instead of stopping at an
        // edge, as a marking does. One filament, in the colour it has in the light, not a camouflage of two.
        for (var again = true; again && colours.Count > 1;)
        {
            again = false;
            for (var i = colours.Count - 1; i > 0 && !again; i--)
                for (var j = 0; j < i && !again; j++)
                {
                    if (!SameHue(colours[i].C, colours[j].C) || EdgeSharpness(img, colours.Select(c => c.C).ToList(), i, j) > SharpEdge) continue;
                    colours[j] = (Lab(colours[i].C).L > Lab(colours[j].C).L ? colours[i].C : colours[j].C, colours[j].S + colours[i].S);
                    colours.RemoveAt(i);
                    again = true;
                }
        }
        return colours.OrderByDescending(c => c.S).ToList();

        (double, double, double) Center(List<int> g) =>
            g.Count == 0 ? (0, 0, 0) : (g.Average(s => samples[s].P.Item1), g.Average(s => samples[s].P.Item2), g.Average(s => samples[s].P.Item3));
    }

    /// <summary>Two real colours (not greys) of about one hue, one lighter than the other.</summary>
    static bool SameHue(Rgb a, Rgb b)
    {
        var (p, q) = (Lab(a), Lab(b));
        if (Math.Sqrt(p.A * p.A + p.B * p.B) < 25 || Math.Sqrt(q.A * q.A + q.B * q.B) < 25) return false;
        var turn = Math.Abs(Math.Atan2(p.B, p.A) - Math.Atan2(q.B, q.A)) * 180 / Math.PI;
        return Math.Min(turn, 360 - turn) < 25;
    }

    /// <summary>Over this, two colours meet at an edge; under it, one fades into the other.</summary>
    const double SharpEdge = 0.65;

    /// <summary>
    /// How suddenly the picture changes where colours <paramref name="i"/> and <paramref name="j"/> meet: the difference
    /// across a few pixels there, as a share of the difference between the two colours (1 = a clean edge; 1 when they hardly meet).
    /// </summary>
    internal static double EdgeSharpness(Image img, List<Rgb> colours, int i, int j)
    {
        img = Smaller(img, 512);
        var pal = colours.Select(Lab).ToList();
        int reach = Math.Max(1, Math.Max(img.Width, img.Height) / 340), w = img.Width, h = img.Height;
        var across = new List<double>();
        (double, double, double) Around(int x, int y)
        {
            double l = 0, a = 0, b = 0; var n = 0;
            for (var dy = -1; dy <= 1; dy++) for (var dx = -1; dx <= 1; dx++)
            {
                if (x + dx < 0 || y + dy < 0 || x + dx >= w || y + dy >= h || !img.Inner(x + dx, y + dy)) continue;
                var p = Lab(img.At(x + dx, y + dy)); l += p.L; a += p.A; b += p.B; n++;
            }
            return n == 0 ? (0, 0, 0) : (l / n, a / n, b / n);
        }
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            if (!img.Inner(x, y)) continue;
            var here = -1;
            foreach (var (dx, dy) in new[] { (1, 0), (0, 1) })
            {
                int x1 = x + dx, y1 = y + dy;
                if (x1 >= w || y1 >= h || !img.Inner(x1, y1)) continue;
                if (here < 0) here = Nearest(pal, Around(x, y));
                if (here != i && here != j) break;
                if (Nearest(pal, Around(x1, y1)) != i + j - here) continue;
                int ax = x - dx * reach, ay = y - dy * reach, bx = x1 + dx * reach, by = y1 + dy * reach;
                if (ax < 0 || ay < 0 || bx >= w || by >= h || !img.Inner(ax, ay) || !img.Inner(bx, by)) continue;
                across.Add(Dist(Around(ax, ay), Around(bx, by)));
            }
        }
        if (across.Count < 12) return 1;
        across.Sort();
        return across[across.Count / 2] / Math.Max(Dist(pal[i], pal[j]), 1e-9);
    }

    static int Nearest(List<(double L, double A, double B)> centers, (double L, double A, double B) p)
    {
        var best = 0;
        for (var k = 1; k < centers.Count; k++) if (Dist(p, centers[k]) < Dist(p, centers[best])) best = k;
        return best;
    }

    /// <summary>A group's colour: the median of each channel, so it's a colour actually in the picture, not a muddy average.</summary>
    static Rgb Typical(List<Rgb> cs)
    {
        static byte Med(IEnumerable<byte> v) { var s = v.OrderBy(b => b).ToList(); return s[s.Count / 2]; }
        return new Rgb(Med(cs.Select(c => c.R)), Med(cs.Select(c => c.G)), Med(cs.Select(c => c.B)));
    }

    /// <summary>
    /// A group's print colour: its median hue at the brighter end of the group's lightness. A photo's white chest is
    /// mostly in shade, and its median is a grey; a filament is the colour the fur is, not the shade in the picture.
    /// A dark colour is left alone: black fur is also dark in the light.
    /// </summary>
    static Rgb Lit(List<(Rgb C, (double L, double A, double B) P)> g)
    {
        var mid = Typical(g.Select(s => s.C).ToList());
        var p = Lab(mid);
        // A strong colour is the material already (orange fur in shade is still orange); this is for whites and greys.
        if (p.L < 20 || Math.Sqrt(p.A * p.A + p.B * p.B) > 20) return mid;
        var ls = g.Select(s => s.P.Item1).OrderBy(v => v).ToList();
        var high = ls[Math.Min(ls.Count - 1, (int)(ls.Count * 0.85))];
        var want = Math.Min(high, p.L + 18);   // a step towards the lit colour, not a white-out
        return FromLab(want, p.A, p.B);
    }

    /// <summary>The colour of a point in Lab (lightness at 0.7, as <see cref="Lab"/>), back as RGB.</summary>
    static Rgb FromLab(double l, double a, double b)
    {
        var fy = (l / 0.7 + 16) / 116;
        var fx = fy + a / 500;
        var fz = fy - b / 200;
        static double Inv(double f) { var t = f * f * f; return t > 0.008856 ? t : (f - 16.0 / 116) / 7.787; }
        double x = 0.95047 * Inv(fx), y = Inv(fy), z = 1.08883 * Inv(fz);
        static byte Enc(double v)
        {
            v = Math.Clamp(v, 0, 1);
            var s = v <= 0.0031308 ? v * 12.92 : 1.055 * Math.Pow(v, 1 / 2.4) - 0.055;
            return (byte)Math.Round(s * 255);
        }
        return new Rgb(Enc(3.2406 * x - 1.5372 * y - 0.4986 * z),
                       Enc(-0.9689 * x + 1.8758 * y + 0.0415 * z),
                       Enc(0.0557 * x - 0.2040 * y + 1.0570 * z));
    }

    /// <summary>The colours of two pictures as one set, biggest first (see the four-picture overload).</summary>
    public static List<(Rgb Color, double Share)> Combine(
        IReadOnlyList<(Rgb Color, double Share)> front, IReadOnlyList<(Rgb Color, double Share)> back, int most) =>
        Combine([front, back], most);

    /// <summary>
    /// The colours of all the pictures as one set, biggest first: the front's own colours, then any colour that only a
    /// side picture has, so every side is painted with its own colours instead of the front's nearest. At most
    /// <paramref name="most"/>.
    /// </summary>
    public static List<(Rgb Color, double Share)> Combine(
        IReadOnlyList<IReadOnlyList<(Rgb Color, double Share)>> views, int most)
    {
        var keep = new List<(Rgb Color, double Share)>();
        foreach (var c in views.SelectMany(v => v).OrderByDescending(c => c.Share))
        {
            if (keep.Count >= most) break;
            if (keep.Any(k => Difference(k.Color, c.Color) < 12)) continue;   // the same colour twice
            keep.Add(c);
        }
        return keep;
    }

    // ---- painting the model ------------------------------------------------------------------------------------------

    /// <summary>
    /// Paints <paramref name="mesh"/> (made from <paramref name="cutout"/>, front facing -Y, Z up) with the colours in
    /// <paramref name="palette"/> (filament n = palette[n-1]). <paramref name="flatBase"/>: the share of the height cut
    /// off the bottom for a flat base, so the picture's feet line up. Each of <paramref name="back"/>,
    /// <paramref name="left"/> and <paramref name="right"/>, when given, is a straight side view of the same thing:
    /// every face takes the colour of the view that looks at it most squarely, so a side the front never saw gets its own
    /// colours instead of patches of the front's. A left picture is one taken from the model's left (its +X side); a
    /// right picture from its right (-X). <paramref name="turn"/>: the angle the main picture was seen from, when
    /// <see cref="ViewTurn"/> has already worked it out.
    /// </summary>
    public static int[] Paint(SMesh mesh, Image cutout, IReadOnlyList<Rgb> palette, double flatBase = 0.02,
                              Image? back = null, Image? left = null, Image? right = null, double? turn = null)
    {
        var n = mesh.Triangles.Count;
        var slot = new int[n];
        if (palette.Count < 2) { Array.Fill(slot, 1); return slot; }
        var pal = palette.Select(Lab).ToList();
        // A strong colour in shade is still that colour: its darker shades stand for it too (a fox's tail in shadow is
        // orange, not the black of its paws), unless the palette has a colour of its own nearer to them.
        var stands = Enumerable.Range(1, palette.Count).ToList();
        foreach (var (c, s) in palette.Select((c, i) => (c, i + 1)))
            if (pal[s - 1] is var p && Math.Sqrt(p.A * p.A + p.B * p.B) >= 25)
                foreach (var k in new[] { 0.74, 0.55, 0.4 })   // of its screen value: about a half, a quarter and an eighth of its light
                {
                    pal.Add(Lab(new Rgb((byte)(c.R * k), (byte)(c.G * k), (byte)(c.B * k))));
                    stands.Add(s);
                }

        V min = mesh.Min, max = mesh.Max;
        var bottom = min.Z - (max.Z - min.Z) * flatBase / (1 - flatBase);   // where the uncut feet were
        var cent = new V[n];
        var norm = new V[n];
        var area = new double[n];
        for (var t = 0; t < n; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
            cent[t] = (pa + pb + pc) * (1.0 / 3);
            var cross = (pb - pa).Cross(pc - pa);
            norm[t] = cross.Normal;
            area[t] = cross.Length / 2;
        }
        var tolerance = (max - min).Length * 0.006;
        var seen = new bool[n];

        // The pictures, each with the way it looks at the model (towards its camera) and across it (the picture's own
        // left to right). A picture from behind or from the side is the other way round, because someone standing
        // there sees the model's other faces.
        var angle = (turn ?? ViewTurn(mesh, cutout)) * Math.PI / 180;
        var views = new List<(Image Img, V Cam, V Across, bool Required)>
        {
            (cutout, new V(-Math.Sin(angle), -Math.Cos(angle), 0), new V(Math.Cos(angle), -Math.Sin(angle), 0), true),
        };
        if (back != null) views.Add((back, new V(0, 1, 0), new V(-1, 0, 0), false));
        if (left != null) views.Add((left, new V(1, 0, 0), new V(0, 1, 0), false));
        if (right != null) views.Add((right, new V(-1, 0, 0), new V(0, -1, 0), false));

        // How squarely each picture looks at each face: the picture that does most gets the face.
        var facing = new double[n];
        foreach (var v in views)
            for (var t = 0; t < n; t++) facing[t] = Math.Max(facing[t], norm[t].Dot(v.Cam));

        // First each face from the picture that looks at it most squarely, then the faces whose own picture had no
        // colour there (a gap in a cut-out) from whichever other picture does see them.
        foreach (var v in views) PaintView(v.Img, v.Cam, v.Across, v.Required, bestOnly: true);
        foreach (var v in views) PaintView(v.Img, v.Cam, v.Across, v.Required, bestOnly: false);

        void PaintView(Image img, V cam, V across, bool required, bool bestOnly)
        {
            // Where the object is in this picture.
            int ax0 = img.Width, ax1 = -1, ay0 = img.Height, ay1 = -1;
            for (var y = 0; y < img.Height; y++)
            for (var x = 0; x < img.Width; x++)
                if (img.A(x, y) > 128) { ax0 = Math.Min(ax0, x); ax1 = Math.Max(ax1, x); ay0 = Math.Min(ay0, y); ay1 = Math.Max(ay1, y); }
            if (ax1 < ax0)
            {
                if (required) throw new InvalidOperationException("The cut-out picture is empty.");
                return;   // a side picture with nothing in it paints nothing
            }
            int w = img.Width, h = img.Height;
            // One scale from the height, centred on the picture, as FrontMatch does: a model wider or narrower than
            // its picture keeps its colours in the right place instead of being stretched sideways to fit.
            var scale = (ay1 - ay0) / Math.Max(max.Z - bottom, 1e-9);
            double from = double.MaxValue, to = double.MinValue;
            foreach (var p in mesh.Vertices) { var d = p.Dot(across); from = Math.Min(from, d); to = Math.Max(to, d); }
            var mid = (from + to) / 2;
            var centre = (ax0 + ax1) / 2.0;
            double ImgX(V p) => centre + (p.Dot(across) - mid) * scale;
            double ImgY(V p) => ay1 - (p.Z - bottom) * scale;
            double Depth(V p) => -p.Dot(cam);   // smaller is nearer this picture

            // What this picture sees: a depth buffer, in its own pixels.
            var depth = new float[w * h];
            Array.Fill(depth, float.MaxValue);
            for (var t = 0; t < n; t++)
            {
                var (a, b, c) = mesh.Triangles[t];
                V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
                Raster(ImgX(pa), ImgY(pa), Depth(pa), ImgX(pb), ImgY(pb), Depth(pb), ImgX(pc), ImgY(pc), Depth(pc), depth, w, h);
            }
            Parallel.For(0, n, t =>
            {
                // Only surfaces turned well towards the picture: steep ones are squashed into a pixel or two of it,
                // where the colour is mostly shading and edge.
                var dot = norm[t].Dot(cam);
                if (dot < 0.35) return;
                if (bestOnly && dot < facing[t] - 1e-6) return;   // another picture looks at it more squarely
                if (!bestOnly && seen[t]) return;                 // its own picture had a colour for it
                double fx = ImgX(cent[t]), fy = ImgY(cent[t]);
                int x = (int)fx, y = (int)fy;
                if (x < 0 || y < 0 || x >= w || y >= h) return;
                if (Depth(cent[t]) > depth[y * w + x] + tolerance) return;   // hidden behind something nearer
                // The colour around that spot, from pixels clear of the cut-out's edge (the nearest such, near the edge).
                for (var r = 1; r <= 10; r++)
                {
                    double L = 0, A = 0, B = 0; var k = 0;
                    for (var dy = -r; dy <= r; dy++)
                    for (var dx = -r; dx <= r; dx++)
                    {
                        int sx = x + dx, sy = y + dy;
                        if (sx < 0 || sy < 0 || sx >= w || sy >= h || !img.Inner(sx, sy)) continue;
                        var p = Lab(img.At(sx, sy)); L += p.L; A += p.A; B += p.B; k++;
                    }
                    if (k == 0) continue;
                    slot[t] = stands[Nearest(pal, (L / k, A / k, B / k))];
                    seen[t] = true;
                    return;
                }
            });
        }

        // The rest take the colour of the nearest seen triangle across the surface, but only a little way (so the back
        // of the chest gets the body's colour, not the chest's from straight through). A face the picture never saw and
        // has no painted face nearby takes the main colour, instead of a front colour creeping round the side and making
        // patches (S14 follow-up a).
        var reach = (max - min).Length * 0.05;
        var next = Neighbours(mesh);
        var dist = new double[n];
        Array.Fill(dist, double.MaxValue);
        var queue = new PriorityQueue<int, double>();
        for (var t = 0; t < n; t++) if (seen[t]) { dist[t] = 0; queue.Enqueue(t, 0); }
        if (queue.Count == 0) { Array.Fill(slot, 1); return slot; }
        while (queue.TryDequeue(out var t, out var d))
        {
            if (d > dist[t]) continue;
            for (var i = 0; i < 3; i++)
            {
                var o = next[t * 3 + i];
                if (o < 0) continue;
                var nd = d + (cent[o] - cent[t]).Length;
                if (nd >= dist[o] || nd > reach) continue;
                dist[o] = nd; slot[o] = slot[t]; queue.Enqueue(o, nd);
            }
        }
        // A piece the picture never saw, or a face too far from what it did see: the colour the picture has where the
        // model turns away from it, which is what carries on round the back (a fox's orange, not its white chest).
        var rim = new double[palette.Count + 1];
        for (var t = 0; t < n; t++) if (seen[t] && slot[t] > 0 && facing[t] < 0.6) rim[slot[t]] += area[t];
        var rest = rim.Max() > 0 ? Array.IndexOf(rim, rim.Max()) : 1;
        for (var t = 0; t < n; t++) if (slot[t] == 0) slot[t] = rest;

        // The pictures' own texture leaves millimetre-sized specks, and a print shows each as a colour change. The
        // limit grows with the figure: 1% of what the pictures painted, at least 4 mm² and at most 12 mm², so a big
        // model's shading is smoothed away but its eyes, teeth and markings (under about 7 mm across) stay.
        var painted = 0.0;
        for (var t = 0; t < n; t++) if (seen[t]) painted += area[t];
        Tidy(mesh, slot, Math.Clamp(painted * 0.01, 4, 12));
        return slot;
    }

    /// <summary>The mesh turned about its upright axis, so that a picture seen from <paramref name="degrees"/> round it is a front view.</summary>
    static SMesh Turned(SMesh mesh, double degrees)
    {
        if (degrees == 0) return mesh;
        double c = Math.Cos(degrees * Math.PI / 180), s = Math.Sin(degrees * Math.PI / 180);
        var made = new SMesh();
        made.Vertices.AddRange(mesh.Vertices.Select(v => new V(v.X * c - v.Y * s, v.X * s + v.Y * c, v.Z)));
        made.Triangles.AddRange(mesh.Triangles);
        return made;
    }

    /// <summary>
    /// The angle round the model, in degrees, that its picture was seen from. A picture is often a three-quarter view,
    /// while the model comes out facing the front: painted straight on, every colour would land beside its place. It's
    /// the turn whose outline fits the picture's best; 0 unless another fits clearly better.
    /// </summary>
    public static double ViewTurn(SMesh mesh, Image cutout)
    {
        var small = Smaller(cutout, 220);
        var tried = new System.Collections.Concurrent.ConcurrentDictionary<int, double>();
        void Try(IEnumerable<int> angles) => Parallel.ForEach(angles.Where(a => !tried.ContainsKey(a)).ToList(), new ParallelOptions { MaxDegreeOfParallelism = 6 },
                                                              a => tried[a] = FrontMatch(Turned(mesh, a), small));
        Try(Enumerable.Range(-12, 25).Select(i => i * 6));
        var best = tried.MaxBy(t => t.Value).Key;
        Try(Enumerable.Range(best - 5, 11));
        best = tried.OrderByDescending(t => t.Value).ThenBy(t => Math.Abs(t.Key)).First().Key;
        return tried[best] > tried[0] + 0.03 ? best : 0;
    }

    /// <summary>The picture with its long side at most this many pixels (every so many pixels kept: only its outline matters here).</summary>
    static Image Smaller(Image img, int longest)
    {
        var step = Math.Max(1, (int)Math.Ceiling(Math.Max(img.Width, img.Height) / (double)longest));
        if (step == 1) return img;
        int w = img.Width / step, h = img.Height / step;
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
            Buffer.BlockCopy(img.Bgra, ((y * step + step / 2) * img.Width + x * step + step / 2) * 4, px, (y * w + x) * 4, 4);
        return new Image(px, w, h);
    }

    /// <summary>How well the model's outline matches its picture's, seen from <paramref name="turn"/> round it.</summary>
    public static double Match(SMesh mesh, Image cutout, double turn) => FrontMatch(Turned(mesh, turn), cutout);

    /// <summary>
    /// How well the model's front view matches the cut-out's outline: the share of the two shapes that overlaps, from
    /// 0 (nothing alike) to 1 (the same). Both are given the same height and centred on each other, so the model's
    /// size and the picture's margin don't count, but its width does: a too-thin or too-wide model leaves pixels
    /// unmatched. With <paramref name="fromBehind"/>, the model is seen from behind, so its X is mirrored, as a back
    /// picture of it would be.
    /// </summary>
    public static double FrontMatch(SMesh mesh, Image cutout, bool fromBehind = false)
    {
        int ax0 = cutout.Width, ax1 = -1, ay0 = cutout.Height, ay1 = -1;
        for (var y = 0; y < cutout.Height; y++)
        for (var x = 0; x < cutout.Width; x++)
            if (cutout.A(x, y) > 128) { ax0 = Math.Min(ax0, x); ax1 = Math.Max(ax1, x); ay0 = Math.Min(ay0, y); ay1 = Math.Max(ay1, y); }
        if (ax1 < ax0) return 0;

        var w = cutout.Width;
        var h = cutout.Height;
        var min = mesh.Min;
        var max = mesh.Max;
        var mid = (min + max) * 0.5;
        // One scale for both axes, from the height, so the model keeps its own proportions.
        var scale = (ay1 - ay0) / Math.Max(max.Z - min.Z, 1e-9);
        var hit = new bool[w * h];
        double ImgX(V p) => (ax0 + ax1) / 2.0 + (fromBehind ? -(p.X - mid.X) : p.X - mid.X) * scale;
        double ImgY(V p) => ay1 - (p.Z - min.Z) * scale;
        foreach (var (a, b, c) in mesh.Triangles)
        {
            var ax = ImgX(mesh.Vertices[a]); var ay = ImgY(mesh.Vertices[a]);
            var bx = ImgX(mesh.Vertices[b]); var by = ImgY(mesh.Vertices[b]);
            var cx = ImgX(mesh.Vertices[c]); var cy = ImgY(mesh.Vertices[c]);
            var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
            if (Math.Abs(area) < 1e-12) continue;
            var xs = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx))));
            var xe = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
            var ys = Math.Max(0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy))));
            var ye = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
            for (var y = ys; y <= ye; y++)
            for (var x = xs; x <= xe; x++)
            {
                double sx = x + 0.5, sy = y + 0.5;
                var w0 = ((bx - sx) * (cy - sy) - (by - sy) * (cx - sx)) / area;
                var w1 = ((cx - sx) * (ay - sy) - (cy - sy) * (ax - sx)) / area;
                if (w0 < -0.02 || w1 < -0.02 || w0 + w1 > 1.02) continue;
                hit[y * w + x] = true;
            }
        }
        int both = 0, either = 0;
        for (var i = 0; i < hit.Length; i++)
        {
            var solid = cutout.Bgra[i * 4 + 3] > 128;
            if (solid || hit[i]) either++;
            if (solid && hit[i]) both++;
        }
        return either == 0 ? 0 : (double)both / either;
    }

    static void Raster(double ax, double ay, double ad, double bx, double by, double bd, double cx, double cy, double cd, float[] depth, int w, int h)
    {
        int xs = Math.Max(0, (int)Math.Floor(Math.Min(ax, Math.Min(bx, cx)))), xe = Math.Min(w - 1, (int)Math.Ceiling(Math.Max(ax, Math.Max(bx, cx))));
        int ys = Math.Max(0, (int)Math.Floor(Math.Min(ay, Math.Min(by, cy)))), ye = Math.Min(h - 1, (int)Math.Ceiling(Math.Max(ay, Math.Max(by, cy))));
        var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
        if (Math.Abs(area) < 1e-12)
        {
            // Smaller than a pixel: mark the pixel it's in.
            int px = (int)ax, py = (int)ay;
            if (px >= 0 && py >= 0 && px < w && py < h) depth[py * w + px] = Math.Min(depth[py * w + px], (float)Math.Min(ad, Math.Min(bd, cd)));
            return;
        }
        for (var y = ys; y <= ye; y++)
        for (var x = xs; x <= xe; x++)
        {
            double sx = x + 0.5, sy = y + 0.5;
            var w0 = ((bx - sx) * (cy - sy) - (by - sy) * (cx - sx)) / area;
            var w1 = ((cx - sx) * (ay - sy) - (cy - sy) * (ax - sx)) / area;
            var w2 = 1 - w0 - w1;
            if (w0 < -0.01 || w1 < -0.01 || w2 < -0.01) continue;
            var d = (float)(w0 * ad + w1 * bd + w2 * cd);
            if (d < depth[y * w + x]) depth[y * w + x] = d;
        }
    }

    /// <summary>next[t*3+i]: the triangle across edge i of triangle t, -1 if none.</summary>
    static int[] Neighbours(SMesh mesh)
    {
        var n = mesh.Triangles.Count;
        var edges = new Dictionary<(int, int), int>(n * 3 / 2);
        var next = new int[n * 3];
        Array.Fill(next, -1);
        for (var t = 0; t < n; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            ReadOnlySpan<(int, int)> e = [(a, b), (b, c), (c, a)];
            for (var i = 0; i < 3; i++)
            {
                var key = e[i].Item1 < e[i].Item2 ? e[i] : (e[i].Item2, e[i].Item1);
                if (edges.Remove(key, out var other)) { next[t * 3 + i] = other / 3; next[other] = t; }
                else edges[key] = t * 3 + i;
            }
        }
        return next;
    }

    /// <summary>
    /// Smooths the painting: islands of one colour smaller than <paramref name="minArea"/> mm² (too small to print as a
    /// colour of their own) take the colour around them.
    /// </summary>
    public static void Tidy(SMesh mesh, int[] slot, double minArea)
    {
        var n = mesh.Triangles.Count;
        var next = Neighbours(mesh);
        var area = new double[n];
        for (var t = 0; t < n; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            area[t] = (mesh.Vertices[b] - mesh.Vertices[a]).Cross(mesh.Vertices[c] - mesh.Vertices[a]).Length / 2;
        }

        for (var pass = 0; pass < 3; pass++)
        {
            var island = new int[n];
            Array.Fill(island, -1);
            var changed = false;
            var stack = new Stack<int>();
            var members = new List<int>();
            for (var start = 0; start < n; start++)
            {
                if (island[start] >= 0) continue;
                members.Clear();
                var size = 0.0;
                var around = new Dictionary<int, double>();
                stack.Push(start); island[start] = start;
                while (stack.Count > 0)
                {
                    var t = stack.Pop();
                    members.Add(t); size += area[t];
                    for (var i = 0; i < 3; i++)
                    {
                        var o = next[t * 3 + i];
                        if (o < 0) continue;
                        if (slot[o] != slot[start]) { around[slot[o]] = around.GetValueOrDefault(slot[o]) + area[o]; continue; }
                        if (island[o] >= 0) continue;
                        island[o] = start; stack.Push(o);
                    }
                }
                if (size >= minArea || around.Count == 0) continue;
                var into = around.MaxBy(kv => kv.Value).Key;
                foreach (var t in members) slot[t] = into;
                changed = true;
            }
            if (!changed) break;
        }
    }

    // ---- saving --------------------------------------------------------------------------------------------------

    /// <summary>How the slicer's 3MF stores "painted with filament n" on a whole triangle (filament 1 = unpainted).</summary>
    public static string PaintCode(int filament) => filament switch
    {
        <= 1 => "",
        2 => "8",
        3 => "0C",
        4 => "1C",
        _ => throw new ArgumentOutOfRangeException(nameof(filament)),
    };

    /// <summary>A plain 3MF of the mesh with each triangle painted with its filament, as the slicer's colour painting saves it.</summary>
    public static void Write3mf(SMesh mesh, int[] slot, string path, string name)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Text(string entry, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(entry, CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        Text("[Content_Types].xml",
            """<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="model" ContentType="application/vnd.ms-package.3dmanufacturing-3dmodel+xml"/></Types>""");
        Text("_rels/.rels",
            """<?xml version="1.0" encoding="UTF-8"?><Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Target="/3D/3dmodel.model" Id="rel0" Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel"/></Relationships>""");
        using var m = new StreamWriter(zip.CreateEntry("3D/3dmodel.model", CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
        var inv = CultureInfo.InvariantCulture;
        m.Write("""<?xml version="1.0" encoding="UTF-8"?>""");
        m.Write("""<model unit="millimeter" xml:lang="en-US" xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02">""");
        m.Write($"""<metadata name="Title">{System.Security.SecurityElement.Escape(name)}</metadata>""");
        m.Write("""<resources><object id="1" type="model"><mesh><vertices>""");
        foreach (var v in mesh.Vertices)
            m.Write($"<vertex x=\"{v.X.ToString("0.####", inv)}\" y=\"{v.Y.ToString("0.####", inv)}\" z=\"{v.Z.ToString("0.####", inv)}\"/>");
        m.Write("</vertices><triangles>");
        for (var t = 0; t < mesh.Triangles.Count; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            var code = PaintCode(slot[t]);
            m.Write(code.Length == 0 ? $"<triangle v1=\"{a}\" v2=\"{b}\" v3=\"{c}\"/>" : $"<triangle v1=\"{a}\" v2=\"{b}\" v3=\"{c}\" paint_color=\"{code}\"/>");
        }
        m.Write("""</triangles></mesh></object></resources><build><item objectid="1"/></build></model>""");
    }

    /// <summary>One object of a painted model: its mesh, the filament slot of each of its triangles, and its part's name.</summary>
    public sealed record PaintedPart(SMesh Mesh, int[] Slot, string Name);

    /// <summary>
    /// The same painted 3MF, but with several objects: a figure in its picture's colours and the stand it plugs into.
    /// Each object keeps its own mesh, so a colour never spreads from one part to another.
    /// </summary>
    public static void Write3mf(IReadOnlyList<PaintedPart> parts, string path, string title)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Text(string entry, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(entry, CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        Text("[Content_Types].xml",
            """<?xml version="1.0" encoding="UTF-8"?><Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types"><Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/><Default Extension="model" ContentType="application/vnd.ms-package.3dmanufacturing-3dmodel+xml"/></Types>""");
        Text("_rels/.rels",
            """<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships"><Relationship Target="/3D/3dmodel.model" Id="rel0" Type="http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel"/></Relationships>""");
        using var m = new StreamWriter(zip.CreateEntry("3D/3dmodel.model", CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
        var inv = CultureInfo.InvariantCulture;
        m.Write("""<?xml version="1.0" encoding="UTF-8"?>""");
        m.Write("""<model unit="millimeter" xml:lang="en-US" xmlns="http://schemas.microsoft.com/3dmanufacturing/core/2015/02">""");
        m.Write($"""<metadata name="Title">{System.Security.SecurityElement.Escape(title)}</metadata>""");
        m.Write("<resources>");
        for (var o = 0; o < parts.Count; o++)
        {
            var part = parts[o];
            m.Write($"""<object id="{o + 1}" type="model"><mesh><vertices>""");
            foreach (var v in part.Mesh.Vertices)
                m.Write($"<vertex x=\"{v.X.ToString("0.####", inv)}\" y=\"{v.Y.ToString("0.####", inv)}\" z=\"{v.Z.ToString("0.####", inv)}\"/>");
            m.Write("</vertices><triangles>");
            for (var t = 0; t < part.Mesh.Triangles.Count; t++)
            {
                var (a, b, c) = part.Mesh.Triangles[t];
                var code = PaintCode(t < part.Slot.Length ? part.Slot[t] : 1);
                m.Write(code.Length == 0 ? $"<triangle v1=\"{a}\" v2=\"{b}\" v3=\"{c}\"/>" : $"<triangle v1=\"{a}\" v2=\"{b}\" v3=\"{c}\" paint_color=\"{code}\"/>");
            }
            m.Write("</triangles></mesh></object>");
        }
        m.Write("</resources><build>");
        for (var o = 0; o < parts.Count; o++) m.Write($"<item objectid=\"{o + 1}\"/>");
        m.Write("</build></model>");
    }

    /// <summary>
    /// Splits each triangle that lies on a colour border into four, <paramref name="levels"/> times, so the border can
    /// follow the picture instead of the old triangles. Paint is then run again on the finer mesh: that is what makes the
    /// colours stop at the right place. The rest of the mesh is left as it is.
    /// </summary>
    public static SMesh Refine(SMesh mesh, int[] slot, int levels = 2)
    {
        var current = mesh;
        var labels = slot;
        for (var level = 0; level < levels; level++)
        {
            // The two triangles on each edge, so a triangle on a colour border can be found.
            var owner = new Dictionary<(int, int), (int A, int B)>();
            for (var t = 0; t < current.Triangles.Count; t++)
            {
                var (a, b, c) = current.Triangles[t];
                foreach (var (u, v) in new[] { (a, b), (b, c), (c, a) })
                {
                    var key = u < v ? (u, v) : (v, u);
                    owner[key] = owner.TryGetValue(key, out var two) ? (two.A, t) : (t, -1);
                }
            }
            // Only the edges between two colours are halved; each triangle then splits along the halved edges it has
            // (red-green), so a neighbour is never left with a crack along an edge that was halved.
            var split = new HashSet<(int, int)>();
            foreach (var (key, two) in owner)
                if (two.B >= 0 && labels[two.A] != labels[two.B]) split.Add(key);
            if (split.Count == 0) break;
            bool Halved(int u, int v) => split.Contains(u < v ? (u, v) : (v, u));
            var next = new SMesh();
            next.Vertices.AddRange(current.Vertices);
            var middle = new Dictionary<(int, int), int>();
            int Mid(int u, int v)
            {
                var key = u < v ? (u, v) : (v, u);
                if (!middle.TryGetValue(key, out var n))
                {
                    n = next.Vertices.Count;
                    middle[key] = n;
                    var (p, q) = (current.Vertices[u], current.Vertices[v]);
                    next.Vertices.Add(new V((p.X + q.X) / 2, (p.Y + q.Y) / 2, (p.Z + q.Z) / 2));
                }
                return n;
            }
            var nextSlot = new List<int>(current.Triangles.Count);
            void Add((int, int, int) tri, int k) { next.Triangles.Add(tri); nextSlot.Add(k); }
            for (var t = 0; t < current.Triangles.Count; t++)
            {
                var (a, b, c) = current.Triangles[t];
                var k = labels[t];
                var (ab, bc, ca) = (Halved(a, b), Halved(b, c), Halved(c, a));
                if (!ab && !bc && !ca) { Add((a, b, c), k); continue; }
                if (ab && !bc && !ca)
                {
                    var m = Mid(a, b);
                    Add((a, m, c), k); Add((m, b, c), k);
                }
                else if (bc && !ab && !ca)
                {
                    var m = Mid(b, c);
                    Add((b, m, a), k); Add((m, c, a), k);
                }
                else if (ca && !ab && !bc)
                {
                    var m = Mid(c, a);
                    Add((c, m, b), k); Add((m, a, b), k);
                }
                else if (ab && bc && !ca)
                {
                    var (m1, m2) = (Mid(a, b), Mid(b, c));
                    Add((a, m1, c), k); Add((m1, b, m2), k); Add((m1, m2, c), k);
                }
                else if (bc && ca && !ab)
                {
                    var (m1, m2) = (Mid(b, c), Mid(c, a));
                    Add((b, m1, a), k); Add((m1, c, m2), k); Add((m1, m2, a), k);
                }
                else if (ca && ab && !bc)
                {
                    var (m1, m2) = (Mid(c, a), Mid(a, b));
                    Add((c, m1, b), k); Add((m1, a, m2), k); Add((m1, m2, b), k);
                }
                else
                {
                    var (m1, m2, m3) = (Mid(a, b), Mid(b, c), Mid(c, a));
                    Add((a, m1, m3), k); Add((m1, b, m2), k); Add((m3, m2, c), k); Add((m1, m2, m3), k);
                }
            }
            current = next;
            labels = nextSlot.ToArray();
        }
        return current;
    }

    /// <summary>The mesh split by filament, each with its colour, for <see cref="Sculpt.Render"/>.</summary>
    public static List<(SMesh, (byte R, byte G, byte B))> Parts(SMesh mesh, int[] slot, IReadOnlyList<Rgb> colors) =>
        Enumerable.Range(1, colors.Count).Select(k =>
        {
            var part = new SMesh();
            part.Vertices.AddRange(mesh.Vertices);
            for (var t = 0; t < slot.Length; t++) if (slot[t] == k) part.Triangles.Add(mesh.Triangles[t]);
            var c = colors[k - 1];
            // Black would vanish against the picture's dark background: a dark grey still reads as black.
            var tint = c.R * 0.3 + c.G * 0.59 + c.B * 0.11 < 55 ? ((byte)Math.Max(c.R, (byte)62), (byte)Math.Max(c.G, (byte)62), (byte)Math.Max(c.B, (byte)68)) : (c.R, c.G, c.B);
            return (part, tint);
        }).Where(p => p.part.Triangles.Count > 0).ToList();

    /// <summary>
    /// Which filament slot each picture colour goes in: matched to the spools loaded (slot = the loaded spool that looks
    /// most like it, greedily, best match first), the rest in the slots left. Returns slot (1-based) per palette entry.
    /// </summary>
    public static int[] MatchSlots(IReadOnlyList<Rgb> palette, IReadOnlyList<Rgb?> loaded, int slots = 4)
    {
        var to = new int[palette.Count];
        var free = Enumerable.Range(1, slots).ToHashSet();
        var pairs = (from p in Enumerable.Range(0, palette.Count)
                     from s in Enumerable.Range(0, Math.Min(slots, loaded.Count))
                     where loaded[s] is not null
                     let d = Difference(palette[p], loaded[s]!.Value)
                     where d < 30
                     orderby d
                     select (p, s: s + 1)).ToList();
        foreach (var (p, s) in pairs)
            if (to[p] == 0 && free.Contains(s)) { to[p] = s; free.Remove(s); }
        for (var p = 0; p < palette.Count; p++)
            if (to[p] == 0) { to[p] = free.Min(); free.Remove(to[p]); }
        return to;
    }
}
