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
    sealed record Picture(byte[] Pixels, int Width, int Height);

    /// <summary>
    /// The panel as a part for the slicer: <paramref name="widthMm"/> across, as tall as the picture's shape allows
    /// (40 to 260 mm), <paramref name="minMm"/> thick where the picture is light and <paramref name="maxMm"/> where it
    /// is dark. A 4 mm border, if <paramref name="frame"/> is set, is always the full thickness.
    /// </summary>
    public static List<GeneratedPart> Make(string photo, double widthMm, double minMm, double maxMm, bool frame)
    {
        if (!File.Exists(photo)) throw new InvalidOperationException($"There's no picture at {photo}.");
        if (widthMm is < 20 or > 300) throw new InvalidOperationException("The width is 20 to 300 mm.");
        if (minMm < 0.4 || maxMm > 8) throw new InvalidOperationException("The thin side is at least 0.4 mm, and the thick side at most 8 mm.");
        if (maxMm <= minMm) throw new InvalidOperationException("The thick side must be more than the thin side.");

        Picture pic;
        try { pic = TextMesh.OnSta(() => Load(photo)); }
        catch (Exception e) { throw new InvalidOperationException($"The picture couldn't be read ({Path.GetFileName(photo)}).", e); }
        if (pic.Width <= 0 || pic.Height <= 0) throw new InvalidOperationException("The picture has no pixels.");

        // The picture's shape sets the height. Very tall or very wide pictures are scaled down to keep the aspect.
        double w = widthMm, h = widthMm * pic.Height / pic.Width;
        if (h > 260) { w *= 260 / h; h = 260; }
        if (h < 40) { w *= 40 / h; h = 40; }
        if (w > 300) { h *= 300 / w; w = 300; }

        // A grid of about 0.5 mm cells; very large panels get a little coarser so the file stays workable.
        var cell = Math.Max(0.5, w / 360);
        var nx = Math.Max(2, (int)Math.Ceiling(w / cell) + 1);
        var nz = Math.Max(2, (int)Math.Ceiling(h / cell) + 1);
        var dx = w / (nx - 1);
        var dz = h / (nz - 1);
        const double border = 4;
        var T = maxMm;

        // The picture's face: y = T - thickness, so a thick (dark) part comes forward towards the camera.
        var y = new double[nx, nz];
        for (var j = 0; j < nz; j++)
        for (var i = 0; i < nx; i++)
        {
            double x = i * dx, z = j * dz;
            var t = frame && (x < border || x > w - border || z < border || z > h - border)
                ? T
                : Thickness(pic, x / w, z / h, minMm, T);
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

        // A flange at the bottom, so it stands: it wraps the panel's lowest 3 mm and comes 4 mm forward.
        m.Box(0, -4, 0, w, T + 1, 3);

        return new List<GeneratedPart> { new("light picture", m) };
    }

    /// <summary>The panel's thickness at a point (u across, v up, both 0 to 1): dark is thick.</summary>
    static double Thickness(Picture pic, double u, double v, double minMm, double maxMm)
    {
        var col = Math.Clamp((int)(u * pic.Width), 0, pic.Width - 1);
        var row = Math.Clamp((int)((1 - v) * pic.Height), 0, pic.Height - 1);
        var i = (row * pic.Width + col) * 4;   // BGRA
        var lum = 0.299 * pic.Pixels[i + 2] + 0.587 * pic.Pixels[i + 1] + 0.114 * pic.Pixels[i];
        return minMm + (maxMm - minMm) * (1 - lum / 255.0);
    }

    static Picture Load(string photo)
    {
        var decoder = BitmapDecoder.Create(new Uri(photo), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad);
        if (decoder.Frames.Count == 0) throw new InvalidOperationException("The picture has no frames.");
        var frame = decoder.Frames[0];
        var converted = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
        var w = converted.PixelWidth;
        var h = converted.PixelHeight;
        var pixels = new byte[w * h * 4];
        converted.CopyPixels(pixels, w * 4, 0);
        return new Picture(pixels, w, h);
    }
}
