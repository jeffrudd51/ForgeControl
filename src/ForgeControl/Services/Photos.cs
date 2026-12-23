using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>
/// Photos given to Claude, and real sizes read from them. A photo is kept twice in Claude's folder: the one Claude
/// sees (at most <see cref="Seen"/> pixels on its long side, the right way up) and the original beside it, which the
/// close-ups are cut from. Every place in a photo is given in pixels of the smaller one.
/// </summary>
public static class Photos
{
    /// <summary>The long side of the photo Claude sees. Larger ones would be shrunk on the way, and its points would be off.</summary>
    public const int Seen = 1500;
    public const int MaxBytes = 40 * 1024 * 1024;
    /// <summary>A phone's main camera, as a 35 mm lens, when the photo doesn't say.</summary>
    public const double PhoneLens = 26;
    static readonly double FullFrame = Math.Sqrt(36 * 36 + 24 * 24);

    public static string Folder => Path.Combine(ClaudeWorkspace.Folder, "photos");
    public const string Filter = "Pictures|*.jpg;*.jpeg;*.png;*.webp;*.heic;*.heif;*.bmp;*.gif;*.tif;*.tiff";
    static readonly string[] Extensions = Filter.Split('|')[1].Split(';').Select(e => e[1..]).ToArray();
    public static bool IsPicture(string path) => Extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    // ---- keeping one -------------------------------------------------------------------------------------------------

    /// <summary>Copies a picture file into Claude's folder; returns the path of the one Claude sees.</summary>
    public static string Keep(string file, string? folder = null)
    {
        var info = new FileInfo(file);
        if (!info.Exists) throw new InvalidOperationException($"There's no picture at {file}.");
        if (info.Length > MaxBytes) throw new InvalidOperationException($"{info.Name} is too big ({info.Length / 1048576} MB; {MaxBytes / 1048576} MB at most).");
        return Save(Load(file), Path.GetExtension(file).ToLowerInvariant(), full => File.Copy(file, full), folder);
    }

    /// <summary>A picture from the clipboard.</summary>
    public static string Keep(BitmapSource picture, string? folder = null) => Save(picture, ".png", full => Write(picture, full), folder);

    static string Save(BitmapSource picture, string extension, Action<string> writeFull, string? folder)
    {
        folder ??= Folder;
        Directory.CreateDirectory(folder);
        var name = $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}";
        var seen = Path.Combine(folder, name + ".jpg");
        Write(OnWhite(Shrink(picture, Seen)), seen);
        writeFull(Path.Combine(folder, name + "-full" + extension));
        return seen;
    }

    /// <summary>The original kept beside a photo, or the photo itself.</summary>
    static string FullOf(string path)
    {
        var stem = Path.GetFileNameWithoutExtension(path) + "-full";
        return Extensions.Select(e => Path.Combine(Path.GetDirectoryName(path) ?? "", stem + e)).FirstOrDefault(File.Exists) ?? path;
    }

    /// <summary>A picture file, the right way up.</summary>
    public static BitmapSource Load(string path)
    {
        try
        {
            var p = Lithophane.Load(path);
            var b = BitmapSource.Create(p.Width, p.Height, 96, 96, PixelFormats.Bgra32, null, p.Pixels, p.Width * 4);
            b.Freeze();
            return b;
        }
        catch (Exception e) when (e is NotSupportedException or FileFormatException or System.Runtime.InteropServices.COMException or ArgumentException)
        {
            var heic = Path.GetExtension(path).ToLowerInvariant() is ".heic" or ".heif";
            throw new InvalidOperationException($"{Path.GetFileName(path)} can't be opened as a picture." +
                (heic ? " It's an iPhone HEIC photo, and this PC has no reader for those: send it as a JPG or take a screenshot of it." : ""), e);
        }
    }

    static BitmapSource Shrink(BitmapSource b, int longest)
    {
        var scale = (double)longest / Math.Max(b.PixelWidth, b.PixelHeight);
        return scale >= 1 ? b : new TransformedBitmap(b, new ScaleTransform(scale, scale));
    }

    /// <summary>See-through parts of a picture on white: a JPG has none, and they would come out black.</summary>
    static BitmapSource OnWhite(BitmapSource b)
    {
        var c = new FormatConvertedBitmap(b, PixelFormats.Bgra32, null, 0);
        int w = c.PixelWidth, h = c.PixelHeight;
        var px = new byte[w * h * 4];
        c.CopyPixels(px, w * 4, 0);
        for (var i = 0; i < px.Length; i += 4)
        {
            int a = px[i + 3];
            if (a == 255) continue;
            for (var k = 0; k < 3; k++) px[i + k] = (byte)((px[i + k] * a + 255 * (255 - a)) / 255);
            px[i + 3] = 255;
        }
        return BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgr32, null, px, w * 4);
    }

    static void Write(BitmapSource b, string path)
    {
        BitmapEncoder enc = path.EndsWith(".png", StringComparison.OrdinalIgnoreCase) ? new PngBitmapEncoder() : new JpegBitmapEncoder { QualityLevel = 92 };
        enc.Frames.Add(BitmapFrame.Create(b));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var f = File.Create(path);
        enc.Save(f);
    }

    /// <summary>The lens the camera noted in the photo, as a 35 mm one; null when it says nothing (a screenshot, a photo sent by text).</summary>
    public static double? LensOf(string path)
    {
        try
        {
            using var f = File.OpenRead(FullOf(path));
            var frame = BitmapDecoder.Create(f, BitmapCreateOptions.DelayCreation, BitmapCacheOption.None).Frames[0];
            if (frame.Metadata is not BitmapMetadata md) return null;
            var tag = md.GetQuery("System.Photo.FocalLengthInFilm") ?? md.GetQuery("/app1/ifd/exif/{ushort=41989}");
            return tag == null ? null : Convert.ToDouble(tag, CultureInfo.InvariantCulture) is var mm and >= 8 and <= 600 ? mm : null;
        }
        catch { return null; }   // a format without such notes
    }

    /// <summary>A photo's size as Claude sees it.</summary>
    static (double W, double H, double Scale) SizeOf(BitmapSource full)
    {
        var scale = Math.Min(1, (double)Seen / Math.Max(full.PixelWidth, full.PixelHeight));
        return (full.PixelWidth * scale, full.PixelHeight * scale, scale);
    }

    /// <summary>A picture as a content block for Claude (JPG, so a big close-up stays small).</summary>
    public static System.Text.Json.Nodes.JsonObject Block(string path, bool mcp = false)
    {
        var bytes = File.ReadAllBytes(path);
        if (!path.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase))
        {
            using var s = new MemoryStream(bytes);
            var enc = new JpegBitmapEncoder { QualityLevel = 90 };
            enc.Frames.Add(BitmapFrame.Create(OnWhite(BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0])));
            using var o = new MemoryStream();
            enc.Save(o);
            bytes = o.ToArray();
        }
        var data = Convert.ToBase64String(bytes);
        return mcp ? new() { ["type"] = "image", ["data"] = data, ["mimeType"] = "image/jpeg" }
                   : new() { ["type"] = "image", ["source"] = new System.Text.Json.Nodes.JsonObject { ["type"] = "base64", ["media_type"] = "image/jpeg", ["data"] = data } };
    }

    // ---- looking closer ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Part of a photo from the original, enlarged, with a labelled grid in the photo's own pixels so places can be read
    /// off exactly. <paramref name="size"/>: how many of those pixels across; 0 = the whole photo.
    /// </summary>
    public static void Zoom(string photo, double x, double y, double size, string png)
    {
        var full = Load(FullOf(photo));
        var (w, h, scale) = SizeOf(full);
        double vw = w, vh = h;
        if (size > 0) { vw = Math.Clamp(size, 20, w); vh = Math.Min(vw, h); }
        else { x = w / 2; y = h / 2; }
        var left = Math.Clamp(x - vw / 2, 0, w - vw);
        var top = Math.Clamp(y - vh / 2, 0, h - vh);
        Picture(full, new Rect(left, top, vw, vh), scale, png, (dc, at, px) =>
        {
            double[] steps = [1, 2, 5, 10, 20, 50, 100, 200, 500];
            var step = steps.First(s => s >= vw / 12 || s == 500);
            var light = new Pen(new SolidColorBrush(Color.FromArgb(150, 0, 230, 255)), 1);
            for (var gx = Math.Ceiling(left / step) * step; gx <= left + vw; gx += step)
            {
                dc.DrawLine(light, at(new Point(gx, top)), at(new Point(gx, top + vh)));
                Label(dc, gx.ToString("0", CultureInfo.InvariantCulture), at(new Point(gx, top)) + new Vector(3, 1));
            }
            for (var gy = Math.Ceiling(top / step) * step; gy <= top + vh; gy += step)
            {
                dc.DrawLine(light, at(new Point(left, gy)), at(new Point(left + vw, gy)));
                Label(dc, gy.ToString("0", CultureInfo.InvariantCulture), at(new Point(left, gy)) + new Vector(3, 1));
            }
        });
    }

    /// <summary>The part of the photo in <paramref name="view"/>, about 1200 px across, with something drawn over it.</summary>
    static void Picture(BitmapSource full, Rect view, double scale, string png, Action<DrawingContext, Func<Point, Point>, double> over)
    {
        var crop = new Int32Rect((int)(view.X / scale), (int)(view.Y / scale), Math.Max(1, (int)(view.Width / scale)), Math.Max(1, (int)(view.Height / scale)));
        crop.Width = Math.Min(crop.Width, full.PixelWidth - crop.X);
        crop.Height = Math.Min(crop.Height, full.PixelHeight - crop.Y);
        var k = 1200 / Math.Max(view.Width, view.Height);
        double pw = Math.Round(view.Width * k), ph = Math.Round(view.Height * k);
        var visual = new DrawingVisual();
        RenderOptions.SetBitmapScalingMode(visual, BitmapScalingMode.HighQuality);
        using (var dc = visual.RenderOpen())
        {
            dc.DrawImage(new CroppedBitmap(full, crop), new Rect(0, 0, pw, ph));
            over(dc, p => new Point((p.X - view.X) * k, (p.Y - view.Y) * k), k);
        }
        var bmp = new RenderTargetBitmap((int)pw, (int)ph, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        Write(bmp, png);
    }

    static void Label(DrawingContext dc, string text, Point at)
    {
        var t = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 15, Brushes.White, 1);
        dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(170, 0, 0, 0)), null, new Rect(at.X - 2, at.Y, t.Width + 4, t.Height));
        dc.DrawText(t, at);
    }

    // ---- real sizes --------------------------------------------------------------------------------------------------

    /// <summary>A distance to work out: between two places in the photo, <c>Raised</c> mm nearer the camera than the rectangle.</summary>
    public sealed record Span(Point From, Point To, string Label, double Raised = 0);
    /// <summary>A size, and how far it moves when the places are a few pixels off.</summary>
    public sealed record Size(string Label, double Mm, double Low, double High);
    /// <summary><c>SideA</c>: corner 1 to 2; <c>SideB</c>: corner 2 to 3. <c>OffSquare</c>: how far from 90° the corner comes out, in degrees.</summary>
    public sealed record Measured(Size SideA, Size SideB, IReadOnlyList<Size> Sizes, double OffSquare, double Slant, double Lens, bool LensKnown);

    /// <summary>
    /// Real sizes on a flat surface seen at any angle, from the four corners of a rectangle on it (in order round it) and
    /// one length on the same surface. The rectangle's own proportions come from the way it narrows, given the lens.
    /// With <paramref name="card"/> (both sides known: a bank card, a sheet of paper) the lens hardly matters.
    /// </summary>
    public static Measured Measure(double width, double height, IReadOnlyList<Point> corners, Span? known, double knownMm,
                                   (double A, double B)? card, IReadOnlyList<Span> spans, double? lens = null, double slack = 2)
    {
        if (corners.Count != 4) throw new InvalidOperationException("The rectangle needs its four corners, in order round it.");
        if (corners.Concat(spans.SelectMany(s => new[] { s.From, s.To })).Any(p => p.X < -1 || p.Y < -1 || p.X > width + 1 || p.Y > height + 1))
            throw new InvalidOperationException(FormattableString.Invariant($"A place is outside the photo: x is 0 to {width:0}, y is 0 to {height:0}."));
        for (var i = 0; i < 4; i++)
        {
            var turn = Vector.CrossProduct(corners[(i + 1) % 4] - corners[i], corners[(i + 2) % 4] - corners[(i + 1) % 4]);
            var first = Vector.CrossProduct(corners[1] - corners[0], corners[2] - corners[1]);
            if (Math.Abs(turn) < 25 || turn * first <= 0)
                throw new InvalidOperationException("Those four corners don't make a rectangle: give them in order round it (not crossing over), well apart.");
        }
        if (card == null && (known == null || knownMm <= 0)) throw new InvalidOperationException("One real length is needed: known_from, known_to and known_mm, or rectangle_mm.");

        var diagonal = Math.Sqrt(width * width + height * height);
        var f = (lens ?? PhoneLens) / FullFrame * diagonal;
        var centre = new Point(width / 2, height / 2);
        if (card is { } c0) f = FitLens(corners, centre, f, diagonal, c0.A / c0.B, lens != null);

        double[] Solve(IReadOnlyList<Point> q, Func<Point, Point> move, out double square, out double slant)
        {
            var plane = Plane(q, centre, f, out square, out slant);
            double Length(Point a, Point b, double raised) => (plane.At(b, raised) - plane.At(a, raised)).Length;
            var unit = card is { } cc ? (cc.A / Length(q[0], q[1], 0) + cc.B / Length(q[1], q[2], 0)) / 2
                                      : knownMm / Length(move(known!.From), move(known.To), 0);
            return [Length(q[0], q[1], 0) * unit, Length(q[1], q[2], 0) * unit,
                    .. spans.Select(s => Length(move(s.From), move(s.To), s.Raised / unit) * unit)];
        }

        var best = Solve(corners, p => p, out var off, out var tilt);
        // The same sum with every place a little off, many times over: what the answer can be trusted to.
        var random = new Random(1);
        Point Shake(Point p) => new(p.X + (random.NextDouble() * 2 - 1) * slack, p.Y + (random.NextDouble() * 2 - 1) * slack);
        var runs = new List<double[]>();
        for (var i = 0; i < 300; i++)
            try { runs.Add(Solve(corners.Select(Shake).ToList(), Shake, out _, out _)); } catch (InvalidOperationException) { }
        if (runs.Count < 100) throw new InvalidOperationException("The rectangle is too small or too flat in the photo to measure from.");
        Size At(int i, string label)
        {
            var v = runs.Select(r => r[i]).OrderBy(x => x).ToList();
            return new Size(label, best[i], v[v.Count / 20], v[v.Count - 1 - v.Count / 20]);
        }
        return new Measured(At(0, "rectangle, corner 1 to 2"), At(1, "rectangle, corner 2 to 3"),
            spans.Select((s, i) => At(i + 2, s.Label)).ToList(), off, tilt, f / diagonal * FullFrame, lens != null);
    }

    /// <summary>The flat surface in front of the camera, in units of the first corner's distance.</summary>
    readonly record struct Surface(Vector3 Normal, double D, Point Centre, double F)
    {
        public Vector3 At(Point p, double raised)
        {
            var ray = Ray(p, Centre, F);
            return ray * ((D - raised) / Normal.Dot(ray));
        }
    }
    readonly record struct Vector3(double X, double Y, double Z)
    {
        public static Vector3 operator -(Vector3 a, Vector3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static Vector3 operator *(Vector3 a, double k) => new(a.X * k, a.Y * k, a.Z * k);
        public double Dot(Vector3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public Vector3 Cross(Vector3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Length => Math.Sqrt(Dot(this));
    }
    static Vector3 Ray(Point p, Point c, double f) => new((p.X - c.X) / f, (p.Y - c.Y) / f, 1);

    static Surface Plane(IReadOnlyList<Point> q, Point centre, double f, out double offSquare, out double slant)
    {
        // The corners' distances that make the four a parallelogram in space (Zhang's whiteboard).
        Vector3 a = Ray(q[0], centre, f), b = Ray(q[1], centre, f), d = Ray(q[2], centre, f), c = Ray(q[3], centre, f);
        var kb = a.Cross(d).Dot(c) / b.Cross(d).Dot(c);
        var kc = a.Cross(d).Dot(b) / c.Cross(d).Dot(b);
        Vector3 along = b * kb - a, across = c * kc - a;
        if (!(kb > 0) || !(kc > 0) || along.Length < 1e-6 || across.Length < 1e-6)
            throw new InvalidOperationException("Those four corners don't make a rectangle in the photo.");
        offSquare = Math.Abs(Math.Asin(Math.Clamp(along.Dot(across) / (along.Length * across.Length), -1, 1))) * 180 / Math.PI;
        var n = along.Cross(across);
        n *= 1 / n.Length;
        if (n.Z < 0) n *= -1;
        slant = Math.Acos(Math.Clamp(n.Z, -1, 1)) * 180 / Math.PI;
        return new Surface(n, n.Dot(a), centre, f);
    }

    /// <summary>The lens that makes a known card come out in its own proportions and square; the noted one when it's near enough.</summary>
    static double FitLens(IReadOnlyList<Point> q, Point centre, double noted, double diagonal, double ratio, bool sure)
    {
        double Miss(double f)
        {
            try
            {
                var s = Plane(q, centre, f, out var off, out _);
                var got = (s.At(q[1], 0) - s.At(q[0], 0)).Length / (s.At(q[2], 0) - s.At(q[1], 0)).Length;
                return Math.Abs(Math.Log(got / ratio)) + off * Math.PI / 180;
            }
            catch (InvalidOperationException) { return 9; }
        }
        if (sure) return noted;
        double best = noted, miss = Miss(noted) - 0.01;   // seen straight on, any lens fits: then keep the usual one
        for (var f = 0.45 * diagonal; f < 3 * diagonal; f *= 1.02)
            if (Miss(f) is var m && m < miss) (best, miss) = (f, m);
        return best;
    }

    /// <summary>The photo with the rectangle and the measured lines drawn on it, to check the places were right.</summary>
    static void Drawn(string photo, IReadOnlyList<Point> corners, Span? known, double knownMm, IReadOnlyList<(Span Span, Size Size)> spans, string png)
    {
        var full = Load(FullOf(photo));
        var (w, h, scale) = SizeOf(full);
        var all = corners.Concat(spans.SelectMany(s => new[] { s.Span.From, s.Span.To })).ToList();
        if (known != null) { all.Add(known.From); all.Add(known.To); }
        var box = new Rect(new Point(all.Min(p => p.X), all.Min(p => p.Y)), new Point(all.Max(p => p.X), all.Max(p => p.Y)));
        box.Inflate(Math.Max(20, box.Width * 0.12), Math.Max(20, box.Height * 0.12));
        box.Intersect(new Rect(0, 0, w, h));
        Picture(full, box, scale, png, (dc, at, _) =>
        {
            void Line(Point a, Point b, Color c, string text)
            {
                var pen = new Pen(new SolidColorBrush(c), 2.5);
                dc.DrawLine(pen, at(a), at(b));
                foreach (var p in new[] { a, b }) dc.DrawEllipse(null, pen, at(p), 6, 6);
                Label(dc, text, at(new Point((a.X + b.X) / 2, (a.Y + b.Y) / 2)) + new Vector(6, -10));
            }
            for (var i = 0; i < 4; i++) Line(corners[i], corners[(i + 1) % 4], Color.FromRgb(0, 220, 255), i == 0 ? "1 to 2" : i == 1 ? "2 to 3" : "");
            if (known != null) Line(known.From, known.To, Color.FromRgb(90, 230, 90), FormattableString.Invariant($"known {knownMm:0.##} mm"));
            foreach (var (s, size) in spans) Line(s.From, s.To, Color.FromRgb(255, 170, 40), FormattableString.Invariant($"{s.Label} {size.Mm:0.0}"));
        });
    }

    /// <summary>Measures and says it in words for Claude, with the picture to check at <paramref name="png"/>.</summary>
    public static string MeasureText(string photo, IReadOnlyList<Point> corners, Span? known, double knownMm, (double A, double B)? card,
                                     IReadOnlyList<Span> spans, double? lens, string png)
    {
        var (w, h, _) = SizeOf(Load(FullOf(photo)));
        var noted = lens ?? LensOf(photo);
        var m = Measure(w, h, corners, known, knownMm, card, spans, noted);
        Drawn(photo, corners, known, knownMm, spans.Zip(m.Sizes).ToList(), png);
        return Describe(m, card != null) + $"\nPreview: {png} (check every line really ends on the edge it should; photo_zoom shows exact places).";
    }

    public static string Describe(Measured m, bool card)
    {
        string Row(Size s) => FormattableString.Invariant($"- {s.Label}: {s.Mm:0.0} mm ({s.Low:0.0} to {s.High:0.0} if the places are 2 pixels off)");
        var lines = new List<string> { Row(m.SideA), Row(m.SideB) };
        lines.AddRange(m.Sizes.Select(Row));
        lines.Add(FormattableString.Invariant($"The surface is tilted {m.Slant:0}° from straight on. ") +
            (card ? "Sizes come from the rectangle's own two sides."
             : m.LensKnown ? FormattableString.Invariant($"Lens from the photo: {m.Lens:0} mm.")
             : FormattableString.Invariant($"The photo doesn't say its lens, so a phone's {m.Lens:0} mm was used: a zoomed or cropped photo gives wrong proportions.")));
        if (m.OffSquare > 6)
            lines.Add(FormattableString.Invariant($"CHECK: the rectangle's corner comes out {m.OffSquare:0}° away from square: a corner is misplaced, it isn't a true rectangle, or the photo is cropped or zoomed. Treat these sizes as wrong until that is put right."));
        if (new[] { m.SideA, m.SideB }.Concat(m.Sizes).Any(s => s.High - s.Low > s.Mm * 0.12))
            lines.Add("CHECK: some sizes have a wide range: use a bigger rectangle, a longer known length or a closer photo, or ask for that measurement.");
        lines.Add("Only things in the same flat surface measure right; something nearer the camera looks bigger (give raised_mm for it).");
        return string.Join("\n", lines);
    }
}
