using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// Skip a part of a running print. Shows the plate from above with each part filled (the printing one marked, skipped
/// ones greyed and crossed), and the same parts as a list. Click one in either place, then Skip this part. No message
/// box: the answer shows in the window. The map follows the print while it's open.
/// </summary>
public partial class SkipPartsWindow : Window
{
    static readonly Dictionary<PrinterViewModel, SkipPartsWindow> OpenWindows = new();

    public static void Open(PrinterViewModel p)
    {
        if (OpenWindows.TryGetValue(p, out var w)) { w.Activate(); return; }
        w = new SkipPartsWindow(p) { Owner = Application.Current.MainWindow };
        OpenWindows[p] = w;
        w.Closed += (_, _) => OpenWindows.Remove(p);
        w.Show();
    }

    sealed record SkipRow(string Name, string Text);

    readonly PrinterViewModel _p;
    SkipParts.PrintIdentity _openedOn = SkipParts.PrintIdentity.None;
    List<SkipParts.Part> _parts = new();
    SkipParts.Part? _picked;
    string _signature = "";
    bool _ready, _busy, _refreshing;

    SkipPartsWindow(PrinterViewModel p)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _p = p;
        Title = $"{p.Name} · Skip a part";
        Header.Text = $"Skip a part on {p.Name}";
        Map.Picked += Pick;
        p.Changed += OnChanged;
        Closed += (_, _) => p.Changed -= OnChanged;
        Loaded += async (_, _) =>
        {
            _openedOn = await SkipParts.IdentityAsync(p);
            _ready = true;
            Refresh();
        };
    }

    void OnChanged()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(Refresh); return; }
        if (_ready) Refresh();
    }

    void Refresh()
    {
        _parts = SkipParts.Read(_p.Status("exclude_object"));
        var bed = _p.SkipBed;
        var sig = string.Join("|", _parts.Select(x => $"{x.Name}:{x.Label}:{x.Printing}:{x.Skipped}:{x.Points.Count}"))
                  + $"#{bed.MinX},{bed.MinY},{bed.MaxX},{bed.MaxY}";
        if (sig != _signature)
        {
            _signature = sig;
            _refreshing = true;
            var keep = _picked?.Name;
            var rows = _parts.Select(x => new SkipRow(x.Name, x.Label
                + (x.Skipped ? " · skipped" : x.Printing ? " · printing" : ""))).ToList();
            PartList.ItemsSource = rows;
            _picked = _parts.FirstOrDefault(x => x.Name == keep);
            PartList.SelectedItem = _picked == null ? null : rows.FirstOrDefault(r => r.Name == _picked.Name);
            Map.MinX = bed.MinX;
            Map.MinY = bed.MinY;
            Map.MaxX = bed.MaxX;
            Map.MaxY = bed.MaxY;
            Map.Parts = _parts;
            Map.Selected = _picked?.Name;
            Map.InvalidateVisual();
            _refreshing = false;
        }
        UpdateButtons();
    }

    void UpdateButtons()
    {
        SkipButton.IsEnabled = _ready && !_busy && _picked is { Skipped: false } && _p.IsOnline
                               && _p.PrintState is "printing" or "paused";
    }

    void PartList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_refreshing || PartList.SelectedItem is not SkipRow row) return;
        Pick(row.Name);
    }

    void Pick(string name)
    {
        var part = _parts.FirstOrDefault(x => x.Name == name);
        if (part == null || _picked?.Name == part.Name) return;
        _picked = part;
        Message.Text = "";
        Map.Selected = part.Name;
        Map.InvalidateVisual();
        _refreshing = true;
        if (PartList.ItemsSource is IEnumerable<SkipRow> rows)
            PartList.SelectedItem = rows.FirstOrDefault(r => r.Name == name);
        _refreshing = false;
        UpdateButtons();
    }

    async void Skip_Click(object sender, RoutedEventArgs e)
    {
        if (_picked is not { } part || _busy) return;
        _busy = true;
        Message.Foreground = Colors2.Gray;
        Message.Text = "Skipping…";
        UpdateButtons();
        var result = await _p.SkipPartAsync(part.Name, _openedOn);
        _busy = false;
        Message.Text = result.Message;
        Message.Foreground = result.Ok ? Colors2.Green : Colors2.Red;
        Refresh();
    }
}

/// <summary>The plate from above: x to the right, y up, so the printer's front is at the bottom. Clicking a part picks it.</summary>
public sealed class SkipMap : FrameworkElement
{
    public IReadOnlyList<SkipParts.Part> Parts { get; set; } = Array.Empty<SkipParts.Part>();
    public double MinX { get; set; }
    public double MinY { get; set; }
    public double MaxX { get; set; } = 270;
    public double MaxY { get; set; } = 270;
    public string? Selected { get; set; }
    public event Action<string>? Picked;

    static Brush Fill(byte a, byte r, byte g, byte b)
    {
        var br = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        br.Freeze();
        return br;
    }
    static Pen Line(byte a, byte r, byte g, byte b, double width)
    {
        var pen = new Pen(Fill(a, r, g, b), width);
        pen.Freeze();
        return pen;
    }

    static readonly Brush BedFill = Fill(0x14, 0x80, 0x80, 0x80);
    static readonly Pen BedPen = Line(0x66, 0x80, 0x80, 0x80, 1);
    static readonly Brush PartFill = Fill(0x55, 0x6E, 0x9B, 0xD8);
    static readonly Pen PartPen = Line(0xCC, 0x50, 0x70, 0x9A, 1.2);
    static readonly Brush PrintingFill = Fill(0x88, 0x2E, 0xB8, 0x72);
    static readonly Pen PrintingPen = Line(0xFF, 0x1E, 0x7A, 0x46, 1.6);
    static readonly Brush SkippedFill = Fill(0x55, 0x88, 0x88, 0x88);
    static readonly Pen SkippedPen = Line(0xCC, 0x70, 0x70, 0x70, 1.2);
    static readonly Pen CrossPen = Line(0xEE, 0x40, 0x40, 0x40, 1.8);
    static readonly Pen SelectedPen = Line(0xFF, 0x00, 0x5F, 0xB8, 3);

    (double S, double Ox, double Oy) Fit()
    {
        var w = Math.Max(1, ActualWidth);
        var h = Math.Max(1, ActualHeight);
        var bw = Math.Max(1e-6, MaxX - MinX);
        var bd = Math.Max(1e-6, MaxY - MinY);
        var s = Math.Min((w - 16) / bw, (h - 16) / bd);
        if (s <= 0 || double.IsNaN(s) || double.IsInfinity(s)) s = 1;
        return (s, (w - bw * s) / 2, (h - bd * s) / 2);
    }

    Point ToScreen(double x, double y, (double S, double Ox, double Oy) f) =>
        new(f.Ox + (x - MinX) * f.S, ActualHeight - f.Oy - (y - MinY) * f.S);

    Geometry Shape(SkipParts.Part part, (double S, double Ox, double Oy) f)
    {
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            var first = true;
            foreach (var (x, y) in part.Points)
            {
                var pt = ToScreen(x, y, f);
                if (first) { c.BeginFigure(pt, true, true); first = false; }
                else c.LineTo(pt, true, false);
            }
        }
        g.Freeze();
        return g;
    }

    static double Area(IReadOnlyList<(double X, double Y)> pts)
    {
        double a = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            var (x0, y0) = pts[i];
            var (x1, y1) = pts[(i + 1) % pts.Count];
            a += x0 * y1 - x1 * y0;
        }
        return Math.Abs(a) / 2;
    }

    protected override void OnRender(DrawingContext dc)
    {
        var f = Fit();
        var bed = new Rect(f.Ox, f.Oy, (MaxX - MinX) * f.S, (MaxY - MinY) * f.S);
        dc.DrawRectangle(BedFill, BedPen, bed);
        SkipParts.Part? selected = null;
        foreach (var part in Parts.OrderByDescending(x => Area(x.Points)))   // small ones on top, as a click takes them
        {
            if (!part.Drawable) continue;
            if (part.Name == Selected) { selected = part; continue; }   // drawn last, on top
            DrawPart(dc, part, f);
        }
        if (selected != null) DrawPart(dc, selected, f);
    }

    void DrawPart(DrawingContext dc, SkipParts.Part part, (double S, double Ox, double Oy) f)
    {
        var geo = Shape(part, f);
        var fill = part.Skipped ? SkippedFill : part.Printing ? PrintingFill : PartFill;
        var pen = part.Name == Selected ? SelectedPen : part.Skipped ? SkippedPen : part.Printing ? PrintingPen : PartPen;
        dc.DrawGeometry(fill, pen, geo);
        if (part.Skipped)
        {
            var b = geo.Bounds;
            dc.DrawLine(CrossPen, new Point(b.Left, b.Top), new Point(b.Right, b.Bottom));
            dc.DrawLine(CrossPen, new Point(b.Left, b.Bottom), new Point(b.Right, b.Top));
        }
    }

    /// <summary>The smallest part whose outline is under the pointer, or null.</summary>
    SkipParts.Part? Hit(Point at)
    {
        if (Parts.Count == 0) return null;
        var f = Fit();
        SkipParts.Part? best = null;
        double bestArea = double.MaxValue;
        foreach (var part in Parts)
        {
            if (!part.Drawable) continue;
            if (!Shape(part, f).FillContains(at)) continue;
            var area = Area(part.Points);
            if (area < bestArea) { bestArea = area; best = part; }
        }
        return best;
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnMouseLeftButtonDown(e);
        if (Hit(e.GetPosition(this)) is { } part)
        {
            Picked?.Invoke(part.Name);
            e.Handled = true;
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = Hit(e.GetPosition(this)) != null ? Cursors.Hand : null;
    }
}
