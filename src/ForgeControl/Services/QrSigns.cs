using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>A sign with a QR code on it.</summary>
public static class QrSigns
{
    const double PlateThick = 2.4;

    /// <summary>
    /// A plate with a QR code standing on it, and a line of words under it. The dark squares are their own part, so they
    /// print in a second colour: without one the code can't be read.
    /// </summary>
    public static List<GeneratedPart> QrSign(string holds, string words, string font, double wide, bool twoColors)
    {
        var code = QrCode.Make(holds);
        var n = code.GetLength(0);
        const int border = 4;   // the white border a scanner needs
        var cell = wide / (n + 2 * border);
        if (cell < 0.9)
            throw new InvalidOperationException($"The squares would be {cell:0.0} mm, too small to print cleanly. Make it at least {Math.Ceiling((n + 2 * border) * 0.9):0} mm wide, or use a shorter text.");
        words = (words ?? "").Trim();
        double cap = wide * 0.075, tw = 0, th = 0;
        if (words.Length > 0)
        {
            (tw, th) = TextMesh.Measure(words, cap, font);
            if (tw > wide * 0.88) { cap *= wide * 0.88 / tw; (tw, th) = TextMesh.Measure(words, cap, font); }
            if (cap < 3) throw new InvalidOperationException("The words are too long for this width; use fewer, or a wider sign.");
        }
        var strip = words.Length > 0 ? th + wide * 0.05 : 0;
        var z = twoColors ? PlateThick : PlateThick - 0.2;
        var plate = new Mesh().Prism(Mesh.RoundedRect(0, 0, wide, wide + strip, wide * 0.05), 0, PlateThick);
        var dark = new Mesh().Grid(code, cell, border * cell, strip + border * cell, z, PlateThick + 0.8);
        if (words.Length > 0) dark.AddText(words, (wide - tw) / 2, wide * 0.05, z, PlateThick + 0.8, cap, font);
        return twoColors ? new() { new("plate", plate, 1), new("code", dark, 2) } : new() { new("sign", plate.Merge(dark), 1) };
    }

    /// <summary>The sign seen straight from above in two colours: a phone can read it off the screen before it is printed.</summary>
    public static byte[] QrPicture(string holds, Color light, Color dark)
    {
        var code = QrCode.Make(holds);
        int n = code.GetLength(0), full = n + 8, px = Math.Max(4, 560 / full), side = full * px;
        var bytes = new byte[side * side * 3];
        for (var y = 0; y < side; y++)
            for (var x = 0; x < side; x++)
            {
                int r = y / px - 4, c = x / px - 4;
                var color = r >= 0 && c >= 0 && r < n && c < n && code[r, c] ? dark : light;
                var i = (y * side + x) * 3;
                (bytes[i], bytes[i + 1], bytes[i + 2]) = (color.R, color.G, color.B);
            }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(side, side, 96, 96, PixelFormats.Rgb24, null, bytes, side * 3)));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    /// <summary>
    /// What is wrong with these two colours for a code, or "": scanners want dark squares on a light plate, well apart.
    /// </summary>
    public static string ColorNote(Color plate, Color squares)
    {
        static double Light(Color c) => (0.299 * c.R + 0.587 * c.G + 0.114 * c.B) / 255;
        double p = Light(plate), s = Light(squares);
        return p < s ? "The plate is darker than the code: many phones can't read that. Change the two toolheads over."
             : p - s < 0.4 ? "These two colors are close together: phones may not read the code. A light plate with a dark code works best." : "";
    }
}
