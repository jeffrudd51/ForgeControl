using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>
/// A lithophane: a photo turned into a thin panel whose thickness follows the picture's brightness, so the picture
/// shows when light shines through it. Dark parts print thick, light parts thin. It stands on the bed, with a flange
/// at the bottom and the picture facing the camera (the -Y side).
/// </summary>
public static class Lithophane
{
    internal sealed record Picture(byte[] Pixels, int Width, int Height);

    /// <summary>
    /// A photo's pixels (BGRA), the right way up from the camera's note, then turned <paramref name="turn"/> more
    /// quarter turns clockwise (0 to 3), for a photo that should be shown the other way, landscape or portrait.
    /// </summary>
    internal static Picture LoadTurned(string photo, int turn)
    {
        if (!File.Exists(photo)) throw new InvalidOperationException($"There's no picture at {photo}.");
        Picture pic;
        try { pic = TextMesh.OnSta(() => Load(photo)); }
        catch (Exception e) { throw new InvalidOperationException($"The picture couldn't be read ({Path.GetFileName(photo)}).", e); }
        if (pic.Width <= 0 || pic.Height <= 0) throw new InvalidOperationException("The picture has no pixels.");
        return Turn(pic, (((turn % 4) + 4) % 4) switch { 1 => 6, 2 => 3, 3 => 8, _ => 1 });
    }

    /// <summary>
    /// The photo's shape in pixels once it is the right way up and turned <paramref name="turn"/> quarter turns, read
    /// from its header without loading the whole picture. (0, 0) if it can't be read.
    /// </summary>
    public static (int W, int H) ShapeOf(string photo, int turn)
    {
        try
        {
            using var file = File.OpenRead(photo);
            var frame = BitmapDecoder.Create(file, BitmapCreateOptions.DelayCreation, BitmapCacheOption.OnLoad).Frames[0];
            var quarter = (Note(frame) >= 5) ^ ((((turn % 4) + 4) % 4) % 2 == 1);
            return quarter ? (frame.PixelHeight, frame.PixelWidth) : (frame.PixelWidth, frame.PixelHeight);
        }
        catch (Exception) { return (0, 0); }
    }

    /// <summary>A small PNG of the photo the right way up and turned, for the window's picture.</summary>
    public static byte[] PreviewPng(string photo, int turn, int most = 720) => Png(LoadTurned(photo, turn), most);

    /// <summary>A picture as a PNG, no bigger than this on its longest side.</summary>
    internal static byte[] Png(Picture pic, int most = 1200) => TextMesh.OnSta(() =>
    {
        var bmp = Bitmap(pic);
        var scale = Math.Min(1.0, most / (double)Math.Max(bmp.PixelWidth, bmp.PixelHeight));
        BitmapSource small = scale < 1 ? new TransformedBitmap(bmp, new ScaleTransform(scale, scale)) : bmp;
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(small));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    });

    /// <summary>A picture's pixels as a bitmap (on the thread that will use it).</summary>
    internal static BitmapSource Bitmap(Picture pic) =>
        BitmapSource.Create(pic.Width, pic.Height, 96, 96, PixelFormats.Bgra32, null, pic.Pixels, pic.Width * 4);

    /// <summary>How deep the holder's slot is for a panel this tall: 6 mm up to 100 mm, then deeper, to 12 mm, so a tall portrait panel stands firm.</summary>
    public static double SlotFor(double panelHeight) => Math.Clamp(Math.Round((6 + (panelHeight - 100) * 0.04) * 2) / 2, HolderSlot, 12);

    /// <summary>
    /// The panel as a part for the slicer: <paramref name="widthMm"/> across, as tall as the picture's shape allows
    /// (40 to 260 mm), <paramref name="minMm"/> thick where the picture is light and <paramref name="maxMm"/> where it
    /// is dark. A 4 mm border, if <paramref name="frame"/> is set, is always the full thickness. A foot on both sides
    /// holds the panel up, and grows with its height. With <paramref name="lying"/> the panel is built flat on the bed
    /// instead (the picture faces up), so it cannot tip; the layer steps show a little more.
    /// </summary>
    public static List<GeneratedPart> Make(string photo, double widthMm, double minMm, double maxMm, bool frame, bool lying = false,
                                           bool holder = false, bool holderOnly = false, int turn = 0)
    {
        if (!File.Exists(photo)) throw new InvalidOperationException($"There's no picture at {photo}.");
        if (widthMm is < 20 or > 300) throw new InvalidOperationException("The width is 20 to 300 mm.");
        if (minMm < 0.4 || maxMm > 8) throw new InvalidOperationException("The thin side is at least 0.4 mm, and the thick side at most 8 mm.");
        if (maxMm <= minMm) throw new InvalidOperationException("The thick side must be more than the thin side.");

        var pic = LoadTurned(photo, turn);

        // The picture's shape sets the height. Very tall or very wide pictures are scaled down to keep the aspect.
        double w = widthMm, h = widthMm * pic.Height / pic.Width;
        if (h > 260) { w *= 260 / h; h = 260; }
        if (h < 40) { w *= 40 / h; h = 40; }
        if (w > 300) { h *= 300 / w; w = 300; }

        // Just the holder, for a panel already made that was too big to share a plate with it.
        if (holderOnly) return new List<GeneratedPart> { new("holder", Holder(w, maxMm, h), 1, "holder") };

        // The flange wraps the panel's lowest 3 mm. Without a frame that would cover the bottom of the picture, so the
        // picture starts above the flange and the panel is 3 mm taller.
        // With a holder the panel has a plain tab at the bottom instead: it slides into the holder's slot, so none of
        // the picture is hidden, and the panel prints lying flat (no feet to stand on).
        const double border = 4, flangeMm = 3;
        if (holder) lying = true;
        var lift = holder ? SlotFor(h) : frame ? 0 : flangeMm;
        var pictureH = h;
        h += lift;

        // A grid of about 0.5 mm cells; very large panels get a little coarser so the file stays workable.
        var cell = Math.Max(0.5, w / 360);
        var nx = Math.Max(2, (int)Math.Ceiling(w / cell) + 1);
        var nz = Math.Max(2, (int)Math.Ceiling(h / cell) + 1);
        var dx = w / (nx - 1);
        var dz = h / (nz - 1);
        var T = maxMm;

        // One colour per cell, so a big photo does not read one pixel in thirteen and print as noise.
        var cells = Fit(pic, nx - 1, nz - 1);

        // The picture's face: y = T - thickness, so a thick (dark) part comes forward towards the camera.
        var y = new double[nx, nz];
        for (var j = 0; j < nz; j++)
        for (var i = 0; i < nx; i++)
        {
            double x = i * dx, z = j * dz;
            var t = (holder && z < lift) || (frame && (x < border || x > w - border || z < lift + border || z > h - border))
                ? T
                : Thickness(cells, x / w, (z - lift) / pictureH, minMm, T);
            y[i, j] = T - t;
        }

        var m = new Mesh();

        // The picture's face, two triangles a cell, facing -Y.
        for (var j = 0; j < nz - 1; j++)
        for (var i = 0; i < nx - 1; i++)
        {
            double x0 = i * dx, x1 = x0 + dx, z0 = j * dz, z1 = z0 + dz;
            m.Triangle((x0, y[i, j], z0), (x1, y[i + 1, j], z0), (x1, y[i + 1, j + 1], z1));
            m.Triangle((x0, y[i, j], z0), (x1, y[i + 1, j + 1], z1), (x0, y[i, j + 1], z1));
        }

        // The flat back, facing +Y.
        m.Triangle((0, T, 0), (0, T, h), (w, T, h));
        m.Triangle((0, T, 0), (w, T, h), (w, T, 0));

        // The four sides, joining the picture's face to the flat back.
        for (var j = 0; j < nz - 1; j++)
        {
            (double, double, double) F(int i, int k) => (i * dx, y[i, k], k * dz);
            (double, double, double) B(int i, int k) => (i * dx, T, k * dz);
            // Left (facing -X) and right (facing +X).
            m.Triangle(F(0, j), F(0, j + 1), B(0, j + 1));
            m.Triangle(F(0, j), B(0, j + 1), B(0, j));
            var r = nx - 1;
            m.Triangle(F(r, j), B(r, j), B(r, j + 1));
            m.Triangle(F(r, j), B(r, j + 1), F(r, j + 1));
        }
        for (var i = 0; i < nx - 1; i++)
        {
            (double, double, double) F(int k, int j) => (k * dx, y[k, j], j * dz);
            (double, double, double) B(int k, int j) => (k * dx, T, j * dz);
            // Bottom (facing -Z) and top (facing +Z).
            m.Triangle(F(i, 0), B(i, 0), B(i + 1, 0));
            m.Triangle(F(i, 0), B(i + 1, 0), F(i + 1, 0));
            var t = nz - 1;
            m.Triangle(F(i, t), F(i + 1, t), B(i + 1, t));
            m.Triangle(F(i, t), B(i + 1, t), B(i, t));
        }

        // A flange at the bottom, and a foot on both sides, so a tall panel can't tip. The foot grows with the height:
        // 15% of it each way, the flange's 3 mm tall, with a 45° ramp on its outer edge so it prints on its own.
        if (lying)
        {
            // Flat on the bed: no flange and no feet, because the panel lies down.
            var flat = new List<GeneratedPart> { new("lithophane", Lying(m, T)) };
            if (holder)
            {
                // Beside the panel or behind it, turned a quarter if that's what fits. The slicer arranges them.
                var stand = Holder(w, T, pictureH);
                switch (Layout((w, h), Size(stand)))
                {
                    case PlateFit.AsIs: break;
                    case PlateFit.Turned: stand = Turn(stand); break;
                    default:
                        throw new InvalidOperationException("The panel and its holder don't fit on one plate together. Make the panel " +
                            "with the holder unticked, then tick Just the holder to make the holder on its own.");
                }
                flat.Add(new("holder", stand, 1, "holder"));
            }
            return flat;
        }
        m.Box(0, -4, 0, w, T + 1, flangeMm);
        var foot = Math.Max(0.15 * h, 8);
        Foot(m, w, [(0, 0), (0, flangeMm), (-foot, flangeMm), (-(foot + flangeMm), 0)]);
        Foot(m, w, [(T, 0), (T + foot + flangeMm, 0), (T + foot, flangeMm), (T, flangeMm)]);

        return new List<GeneratedPart> { new("lithophane", m) };
    }

    /// <summary>
    /// A foot under the panel: a flat plate with a 45° ramp on its outer edge, the profile in Y and Z, pushed along X
    /// from 0 to <paramref name="w"/>. The profile goes round counter-clockwise seen from +X.
    /// </summary>
    static void Foot(Mesh m, double w, (double Y, double Z)[] profile)
    {
        // The mesh's prism pushes an outline along Z, so build it with Y for X and Z for Y, then turn it round once:
        // (x, y, z) becomes (z, x, y), which keeps the triangles facing outwards.
        var local = new Mesh().Prism(profile.Select(p => (p.Y, p.Z)).ToList(), 0, w);
        foreach (var t in local.Faces)
            m.Triangle((t[0].Z, t[0].X, t[0].Y), (t[1].Z, t[1].X, t[1].Y), (t[2].Z, t[2].X, t[2].Y));
    }

    /// <summary>How deep the holder's slot is at least (see <see cref="SlotFor"/>): the panel's plain tab is as tall.</summary>
    public const double HolderSlot = 6;
    /// <summary>The slot's play: 0.2 mm on each side of the panel, and at each end.</summary>
    public const double HolderPlay = 0.4;
    /// <summary>The shelf behind the slot, room for an LED tea light (38 mm) to stand behind the picture.</summary>
    public const double HolderShelf = 45;

    /// <summary>How far back the slot leans the panel, in degrees, so the picture isn't bolt upright.</summary>
    public const double HolderLean = 5;

    /// <summary>
    /// A holder for a panel <paramref name="w"/> wide, <paramref name="T"/> thick and <paramref name="h"/> tall (its
    /// picture): a base with a slot the panel's tab slides into (front at y = 0), leaning back <see cref="HolderLean"/>°,
    /// as deep as <see cref="SlotFor"/> says. Behind it, a flat shelf for a tea light or a small LED; or, with no
    /// <paramref name="shelf"/>, a foot a quarter of the panel's height deep, so a tall picture can't tip back.
    /// </summary>
    internal static Mesh Holder(double w, double T, double h = 100, bool shelf = true)
    {
        const double wall = 5, floor = 3;
        var lean = Math.Tan(HolderLean * Math.PI / 180);
        var slot = SlotFor(h);
        double sx = w + HolderPlay, top = floor + slot, rise = slot * lean;
        // The slot's width across, measured level, so it's T + play square to the leaning panel.
        var sy = (T + HolderPlay) / Math.Cos(HolderLean * Math.PI / 180);
        double xEnd = sx + 2 * wall, yBack = wall + sy + rise + wall, yEnd = yBack + (shelf ? HolderShelf : Math.Max(20, h / 4));
        var m = new Mesh();
        m.Box(0, 0, 0, xEnd, yEnd, floor);                       // the base and the shelf
        // In front of the panel and behind it: walls whose slot side leans back, pushed along the whole width.
        Foot(m, xEnd, [(0, floor), (wall, floor), (wall + rise, top), (0, top)]);
        Foot(m, xEnd, [(wall + sy, floor), (yBack, floor), (yBack, top), (wall + sy + rise, top)]);
        m.Box(0, 0, floor, wall, yBack, top);                    // the two ends of the slot
        m.Box(wall + sx, 0, floor, xEnd, yBack, top);
        return m;
    }

    /// <summary>A mesh's footprint on the bed (X by Y).</summary>
    internal static (double W, double D) Size(Mesh m)
    {
        var v = m.Faces.SelectMany(f => f).ToList();
        return (v.Max(p => p.X) - v.Min(p => p.X), v.Max(p => p.Y) - v.Min(p => p.Y));
    }

    internal enum PlateFit { None, AsIs, Turned }

    /// <summary>
    /// How the second footprint fits beside or behind the first on a U1's plate (270 mm, with a margin and a gap): as it
    /// is, turned a quarter, or not at all.
    /// </summary>
    internal static PlateFit Layout((double W, double D) a, (double W, double D) b)
    {
        const double plate = 256, gap = 8;
        bool Fits((double W, double D) x) =>
            (a.W + gap + x.W <= plate && Math.Max(a.D, x.D) <= plate) || (a.D + gap + x.D <= plate && Math.Max(a.W, x.W) <= plate);
        return Fits(b) ? PlateFit.AsIs : Fits((b.D, b.W)) ? PlateFit.Turned : PlateFit.None;
    }

    /// <summary>A mesh turned a quarter about Z, still at x, y ≥ 0: (x, y) becomes (y, width − x).</summary>
    internal static Mesh Turn(Mesh m)
    {
        var w = m.Faces.SelectMany(f => f).Max(p => p.X);
        var turned = new Mesh();
        foreach (var t in m.Faces)
            turned.Triangle((t[0].Y, w - t[0].X, t[0].Z), (t[1].Y, w - t[1].X, t[1].Z), (t[2].Y, w - t[2].X, t[2].Z));
        return turned;
    }

    /// <summary>The panel turned to lie on its back: the picture faces up, and the thickness is in Z.</summary>
    static Mesh Lying(Mesh m, double T)
    {
        var lying = new Mesh();
        foreach (var t in m.Faces)
            lying.Triangle((t[0].X, t[0].Z, T - t[0].Y), (t[1].X, t[1].Z, T - t[1].Y), (t[2].X, t[2].Z, T - t[2].Y));
        return lying;
    }

    /// <summary>The panel's thickness at a point (u across, v up, both 0 to 1): dark is thick.</summary>
    internal static double Thickness(Picture pic, double u, double v, double minMm, double maxMm)
    {
        var col = Math.Clamp((int)(u * pic.Width), 0, pic.Width - 1);
        var row = Math.Clamp((int)((1 - v) * pic.Height), 0, pic.Height - 1);
        var i = (row * pic.Width + col) * 4;   // BGRA
        var lum = 0.299 * pic.Pixels[i + 2] + 0.587 * pic.Pixels[i + 1] + 0.114 * pic.Pixels[i];
        return minMm + (maxMm - minMm) * (1 - lum / 255.0);
    }

    /// <summary>
    /// The picture averaged down to one colour per cell of the panel. A 4000-pixel photo on a 0.5 mm grid would
    /// otherwise read one pixel in thirteen, and the noise between them prints as a grainy surface.
    /// </summary>
    internal static Picture Fit(Picture pic, int cols, int rows)
    {
        var dst = new byte[cols * rows * 4];
        for (var r = 0; r < rows; r++)
        {
            var y0 = (int)((long)r * pic.Height / rows);
            var y1 = Math.Max(y0 + 1, (int)((long)(r + 1) * pic.Height / rows));
            for (var c = 0; c < cols; c++)
            {
                var x0 = (int)((long)c * pic.Width / cols);
                var x1 = Math.Max(x0 + 1, (int)((long)(c + 1) * pic.Width / cols));
                long b = 0, g = 0, red = 0, a = 0;
                var n = 0;
                for (var yy = y0; yy < y1; yy++)
                for (var xx = x0; xx < x1; xx++)
                {
                    var i = (yy * pic.Width + xx) * 4;
                    b += pic.Pixels[i]; g += pic.Pixels[i + 1]; red += pic.Pixels[i + 2]; a += pic.Pixels[i + 3];
                    n++;
                }
                var d = (r * cols + c) * 4;
                dst[d] = (byte)(b / n); dst[d + 1] = (byte)(g / n); dst[d + 2] = (byte)(red / n); dst[d + 3] = (byte)(a / n);
            }
        }
        return new Picture(dst, cols, rows);
    }

    internal static Picture Load(string photo)
    {
        var decoder = BitmapDecoder.Create(new Uri(photo), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0) throw new InvalidOperationException("The picture has no frames.");
        var frame = decoder.Frames[0];
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var w = converted.PixelWidth;
        var h = converted.PixelHeight;
        var pixels = new byte[w * h * 4];
        converted.CopyPixels(pixels, w * 4, 0);
        return Turn(new Picture(pixels, w, h), Note(frame));
    }

    /// <summary>The "turn the picture this way" note a camera writes: 1 to 8, and 1 for anything else.</summary>
    static int Note(BitmapFrame frame)
    {
        try
        {
            if (frame.Metadata is BitmapMetadata md)
            {
                // The same tag has a name and a raw path; a JPEG answers to the raw one even if the name is unknown.
                var path = md.Format is "jpg" or "jpeg" ? "/app1/ifd/{ushort=274}" : "/ifd/{ushort=274}";
                if ((md.GetQuery("System.Photo.Orientation") ?? md.GetQuery(path)) is { } tag)
                    return Convert.ToInt32(tag);
            }
        }
        catch (Exception) { /* Some files have no readable note: read them as they are. */ }
        return 1;
    }

    /// <summary>
    /// The picture turned to match the note: 2 across, 3 around, 4 up and down, 6 a quarter turn clockwise, 8 the
    /// other way, and 5 and 7 a quarter turn and across. A phone saves a tall photo as a wide one with a note like 6.
    /// </summary>
    static Picture Turn(Picture pic, int note)
    {
        if (note is < 2 or > 8) return pic;
        int w = pic.Width, h = pic.Height;
        var quarter = note >= 5;
        int nw = quarter ? h : w, nh = quarter ? w : h;
        var dst = new byte[pic.Pixels.Length];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var (nx, ny) = note switch
            {
                2 => (w - 1 - x, y),
                3 => (w - 1 - x, h - 1 - y),
                4 => (x, h - 1 - y),
                5 => (y, x),
                6 => (h - 1 - y, x),
                7 => (h - 1 - y, w - 1 - x),
                _ => (y, w - 1 - x),   // 8: a quarter turn the other way
            };
            Buffer.BlockCopy(pic.Pixels, (y * w + x) * 4, dst, (ny * nw + nx) * 4, 4);
        }
        return new Picture(dst, nw, nh);
    }
}
