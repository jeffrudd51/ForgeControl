using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>A sign with a QR code on it.</summary>
public static class QrSigns
{
    /// <summary>
    /// A finished card: the code in a white window, a dark frame round it with an icon and a headline cut into it, and a
    /// second line below.
    /// </summary>
    public sealed record Card(string Holds, string Words, string More, bool Wifi, string Font, double Wide, bool Foot = false);

    static (Field Plate, Field Dark, double Wide, double High) Layout(Card s)
    {
        var code = QrCode.Make(s.Holds);
        var n = code.GetLength(0);
        double W = s.Wide, edge = W * 0.02, rim = W * 0.045, side = W - 2 * (edge + rim), cell = side / (n + 8);
        if (cell < 0.9) throw new InvalidOperationException($"The squares would be {cell:0.0} mm, too small to print cleanly. Make it at least {Math.Ceiling(W * 0.9 / cell):0} mm wide, or use a shorter text.");
        string words = (s.Words ?? "").Trim(), more = (s.More ?? "").Trim();
        double head = words.Length > 0 ? W * 0.185 : rim, foot = more.Length > 0 ? W * 0.125 : rim, high = 2 * edge + head + side + foot, y0 = edge + foot, x0 = edge + rim;
        var g = Field.Grid.Around(0, 0, W, high, Math.Max(0.1, Field.Grid.CellFor(high)));
        var plate = Field.Of(g, Field.Rect(W / 2, high / 2, W, high, W * 0.055));
        var light = new bool[g.Count];
        void Write(string text, double cx, double cy, double wide, double cap)
        {
            var (tw, th) = TextMesh.Measure(text, cap, s.Font);
            if (tw > wide) cap *= wide / tw;
            if (cap < 2.8) throw new InvalidOperationException("The words are too long for this width; use fewer, or a wider sign.");
            var (on, w, h) = TextMesh.Mask(text, cap, s.Font, g.Cell);
            int c0 = (int)Math.Round((cx - g.X) / g.Cell - w / 2.0), r0 = (int)Math.Round((cy - g.Y) / g.Cell - h / 2.0);
            for (var r = 0; r < h; r++) for (var c = 0; c < w; c++) if (on[r * w + c] && r + r0 >= 0 && r + r0 < g.H && c + c0 >= 0 && c + c0 < g.W) light[(r + r0) * g.W + c + c0] = true;
        }
        var icon = Field.Of(g, (_, _) => -9);
        if (words.Length > 0)
        {
            double cy = high - edge - head / 2 - W * 0.004, r = head * 0.60, cap = W * 0.075, wide = side - r * 1.5;
            var tw = Math.Min(wide, TextMesh.Measure(words, cap, s.Font).Width);
            // The icon and the words, in the middle together.
            double all = r * 1.35 + tw, ix = W / 2 - all / 2 + r * 0.5;
            Write(words, W / 2 + all / 2 - tw / 2, cy, wide, cap);
            icon = s.Wifi ? Field.Of(g, (x, y) =>
            {
                // A dot and three waves.
                double dx = x - ix, dy = y - (cy - r * 0.40), d = Math.Sqrt(dx * dx + dy * dy), t = r * 0.065, inCone = (dy - Math.Abs(dx)) * 0.707;
                return Math.Max(r * 0.10 - d, Math.Min(inCone + t * 0.4, new[] { 0.32, 0.58, 0.84 }.Max(k => t - Math.Abs(d - r * k))));
            }) : Field.Of(g, (x, y) =>
            {
                // The corners of a finder, round a dot.
                double dx = Math.Abs(x - ix), dy = Math.Abs(y - cy), t = r * 0.075, q = r * 0.42;
                return Math.Max(Math.Min(t - Math.Abs(Math.Max(dx, dy) - q), Math.Min(dx, dy) - r * 0.17), r * 0.17 - Math.Max(dx, dy));
            });
        }
        if (more.Length > 0) Write(more, W / 2, edge + foot / 2 + W * 0.004, side, W * 0.05);
        var window = Field.Of(g, Field.Rect(W / 2, y0 + side / 2, side, side, W * 0.03));
        var dark = plate.Grow(-edge).Cut(window).Cut(Field.FromMask(g, i => light[i], 0.6)).Cut(icon);
        // The code's squares, exactly on their places.
        var squares = Field.Of(g, (x, y) =>
        {
            double u = (x - x0) / cell - 4, v = (y0 + side - y) / cell - 4;
            int c = (int)Math.Floor(u), r = (int)Math.Floor(v);
            bool On(int rr, int cc) => rr >= 0 && cc >= 0 && rr < n && cc < n && code[rr, cc];
            var here = On(r, c);
            // How far to the nearest side where it changes.
            double fu = u - c, fv = v - r, near = 0.5;
            if (On(r, c - 1) != here) near = Math.Min(near, fu);
            if (On(r, c + 1) != here) near = Math.Min(near, 1 - fu);
            if (On(r - 1, c) != here) near = Math.Min(near, fv);
            if (On(r + 1, c) != here) near = Math.Min(near, 1 - fv);
            return (here ? near : -near) * cell;
        });
        return (plate, dark.Join(squares), W, high);
    }

    public static List<GeneratedPart> Make(Card s)
    {
        var (plate, dark, wide, high) = Layout(s);
        const double thick = 3;
        var body = new Mesh().Raise(plate.Grow(-0.5), 0, 0.2).Raise(plate.Grow(-0.25), 0.2, 0.4).Raise(plate, 0.4, thick - 0.4).Raise(plate.Grow(-0.25), thick - 0.4, thick - 0.2).Raise(plate.Grow(-0.5), thick - 0.2, thick);
        var parts = new List<GeneratedPart> { new("plate", body, 1), new("code", new Mesh().Raise(dark, thick, thick + 0.8, 0.1), 2) };
        if (s.Foot) parts.Add(new("foot", Signs.FootFor(wide, high, thick).Shifted(wide / 2, -60), 1, "foot"));
        return parts;
    }

    /// <summary>The card straight from above in its two colors, to try with a phone.</summary>
    public static byte[] CardPicture(Card s, Color light, Color dark)
    {
        var (plate, ink, wide, high) = Layout(s);
        const int px = 640;
        int h = (int)(px * high / wide);
        var bytes = new byte[px * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < px; x++)
            {
                double mx = (x + 0.5) * wide / px, my = high - (y + 0.5) * wide / px;
                if (plate.At(mx, my) < 0) continue;
                // Blended over a dot at the edges, as a camera would see it.
                double k = Math.Clamp(ink.At(mx, my) / (wide / px) + 0.5, 0, 1);
                var i = (y * px + x) * 4;
                (bytes[i], bytes[i + 1], bytes[i + 2], bytes[i + 3]) = ((byte)(light.B + (dark.B - light.B) * k), (byte)(light.G + (dark.G - light.G) * k), (byte)(light.R + (dark.R - light.R) * k), 255);
            }
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(px, h, 96, 96, PixelFormats.Bgra32, null, bytes, px * 4)));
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
