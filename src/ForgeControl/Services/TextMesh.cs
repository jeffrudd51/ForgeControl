using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>
/// Raised text for the generators and swatches. The text is drawn with a Windows font at a fine grid (10 cells per mm,
/// finer than the nozzle can show), and each run of filled cells becomes a thin box; runs that line up row after row
/// are joined into one box. The slicer melts the boxes into one solid shape.
/// </summary>
public static class TextMesh
{
    public const double CellsPerMm = 10;

    /// <summary>Size in mm of the text with capitals <paramref name="capHeightMm"/> tall.</summary>
    public static (double Width, double Height) Measure(string text, double capHeightMm, string font = "Segoe UI", bool bold = true) =>
        OnSta(() =>
        {
            var g = Geometry(text, capHeightMm, font, bold);
            return g.Bounds.IsEmpty ? (0, 0) : (g.Bounds.Width / CellsPerMm, g.Bounds.Height / CellsPerMm);
        });

    /// <summary>
    /// Adds the text, left edge at <paramref name="x"/> and bottom at <paramref name="y"/> (descenders included),
    /// standing from <paramref name="z0"/> to <paramref name="z1"/>. Returns its size in mm.
    /// </summary>
    public static (double Width, double Height) AddText(this Mesh m, string text, double x, double y, double z0, double z1,
                                                       double capHeightMm, string font = "Segoe UI", bool bold = true)
    {
        var (cells, w, h) = OnSta(() => Rasterize(text, capHeightMm, font, bold));
        if (w == 0) return (0, 0);
        // cells[row] = filled runs (start, end) in cells; row 0 is the top.
        var open = new Dictionary<(int, int), int>();   // run → row it started
        void Close((int S, int E) run, int fromRow, int toRow)
        {
            // Rows fromRow..toRow-1 (top to bottom) → mm, y up. A hair of overlap so neighbouring boxes join.
            const double hair = 0.005;
            m.Box(x + run.S / CellsPerMm - hair, y + (h - toRow) / CellsPerMm - hair, z0,
                  x + run.E / CellsPerMm + hair, y + (h - fromRow) / CellsPerMm + hair, z1);
        }
        for (var row = 0; row <= h; row++)
        {
            var now = row < h ? cells[row] : new List<(int, int)>();
            foreach (var (run, start) in open.Where(kv => !now.Contains(kv.Key)).ToList())
            {
                Close(run, start, row);
                open.Remove(run);
            }
            foreach (var run in now) open.TryAdd(run, row);
        }
        return (w / CellsPerMm, h / CellsPerMm);
    }

    /// <summary>
    /// Text standing out <paramref name="proud"/> mm from a front face (y = 0, facing you), left edge at <paramref name="x"/>,
    /// bottom at <paramref name="z"/>: for labels on the side of a box, or words on a model. It reaches
    /// <paramref name="into"/> mm behind that face, so it joins a front that is not flat.
    /// </summary>
    public static (double Width, double Height) AddTextFront(this Mesh m, string text, double x, double z, double capHeightMm, string font = "Segoe UI", bool bold = true, double proud = 0.8, double into = 0.3)
    {
        var boxes = FrontBoxes(text, x, z, capHeightMm, font, bold, proud, into, out var w, out var h);
        foreach (var b in boxes) m.Box(b.X0, b.Y0, b.Z0, b.X1, b.Y1, b.Z1);
        return (w, h);
    }

    /// <summary>
    /// The same text as boxes, without adding them to a mesh: for a part built from shapes, such as the words on a
    /// stand, where the boxes are shapes in that part.
    /// </summary>
    public static List<(double X0, double Y0, double Z0, double X1, double Y1, double Z1)> FrontBoxes(
        string text, double x, double z, double capHeightMm, string font, bool bold, double proud, double into,
        out double width, out double height)
    {
        var boxes = new List<(double X0, double Y0, double Z0, double X1, double Y1, double Z1)>();
        var (cells, w, h) = OnSta(() => Rasterize(text, capHeightMm, font, bold));
        width = height = 0;
        if (w == 0) return boxes;
        const double hair = 0.005;
        var open = new Dictionary<(int, int), int>();
        for (var row = 0; row <= h; row++)
        {
            var now = row < h ? cells[row] : new List<(int, int)>();
            foreach (var (run, start) in open.Where(kv => !now.Contains(kv.Key)).ToList())
            {
                boxes.Add((x + run.Item1 / CellsPerMm - hair, -proud, z + (h - row) / CellsPerMm - hair,
                           x + run.Item2 / CellsPerMm + hair, into, z + (h - start) / CellsPerMm + hair));
                open.Remove(run);
            }
            foreach (var run in now) open.TryAdd(run, row);
        }
        width = w / CellsPerMm;
        height = h / CellsPerMm;
        return boxes;
    }

    /// <summary>
    /// The text filled in on a grid of <paramref name="cell"/> mm squares, row 0 at the bottom, trimmed to the ink: for
    /// shapes that follow the letters (<see cref="Field"/>).
    /// </summary>
    public static (bool[] On, int W, int H) Mask(string text, double capHeightMm, string font, double cell, bool bold = true)
    {
        var (rows, w, h) = OnSta(() => Rasterize(text, capHeightMm / (cell * CellsPerMm), font, bold));
        var on = new bool[w * h];
        for (var r = 0; r < h; r++)
            foreach (var (s, e) in rows[r])
                for (var c = s; c < e; c++) on[(h - 1 - r) * w + c] = true;
        return (on, w, h);
    }

    internal static Geometry Geometry(string text, double capHeightMm, string font, bool bold)
    {
        var typeface = new Typeface(new FontFamily(font), FontStyles.Normal, bold ? FontWeights.Bold : FontWeights.Normal, FontStretches.Normal);
        var caps = typeface.TryGetGlyphTypeface(out var gt) ? gt.CapsHeight : 0.7;
        var em = capHeightMm * CellsPerMm / caps;
        var ft = new FormattedText(text, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, em, Brushes.Black, 1.0);
        return ft.BuildGeometry(new Point(0, 0));
    }

    static (List<(int, int)>[] Rows, int W, int H) Rasterize(string text, double capHeightMm, string font, bool bold)
    {
        var g = Geometry(text, capHeightMm, font, bold);
        if (g.Bounds.IsEmpty) return (Array.Empty<List<(int, int)>>(), 0, 0);
        var b = g.Bounds;
        int w = (int)Math.Ceiling(b.Width) + 2, h = (int)Math.Ceiling(b.Height) + 2;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.PushTransform(new TranslateTransform(-b.X + 1, -b.Y + 1));
            dc.DrawGeometry(Brushes.Black, null, g);
        }
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var px = new byte[w * h * 4];
        bmp.CopyPixels(px, w * 4, 0);
        var rows = new List<(int, int)>[h];
        for (var r = 0; r < h; r++)
        {
            var list = new List<(int, int)>();
            var start = -1;
            for (var c = 0; c <= w; c++)
            {
                var on = c < w && px[(r * w + c) * 4 + 3] >= 128;   // alpha: covered at least half
                if (on && start < 0) start = c;
                else if (!on && start >= 0) { list.Add((start, c)); start = -1; }
            }
            rows[r] = list;
        }
        return (rows, w, h);
    }

    /// <summary>WPF drawing needs a single-threaded apartment: run it on one when called from anywhere else.</summary>
    internal static T OnSta<T>(Func<T> f)
    {
        if (Thread.CurrentThread.GetApartmentState() == ApartmentState.STA) return f();
        T result = default!;
        Exception? error = null;
        var t = new Thread(() => { try { result = f(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
        return result;
    }
}
