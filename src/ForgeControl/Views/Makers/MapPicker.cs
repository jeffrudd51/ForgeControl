using System.Collections.Concurrent;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>
/// A map of the world to put a frame on: drag the frame or its corners, drag the map beside it to move about, scroll to
/// zoom, double-click to bring the frame there. The map is OpenStreetMap's, a square at a time as they come into view.
/// </summary>
public sealed class MapPicker : FrameworkElement
{
    const double Tile = 256, Round = 40_030_200;   // metres round the world, as the models measure it
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // The middle of the view, in worlds (0 to 1 each way, north on top), and how many times it is doubled.
    double _x = 0.23, _y = 0.38, _zoom = 3.4;
    MapModel.Place? _frame;
    MapModel.Shape _shape;
    IReadOnlyList<List<(double Lat, double Lon)>> _trail = [];
    enum Grab { None, Map, Frame, Corner }
    Grab _grab;
    (int X, int Y) _corner;
    Point _from;
    bool _moved;

    /// <summary>The frame was moved or sized with the mouse or the keys.</summary>
    public event Action? Changed;

    public MapPicker()
    {
        ClipToBounds = Focusable = true;
        System.Windows.Automation.AutomationProperties.SetName(this, "The map. Arrow keys move the frame, plus and minus size it.");
        IsVisibleChanged += (_, _) => InvalidateVisual();
    }

    public MapModel.Place? Frame => _frame;

    public MapModel.Shape Shape { get => _shape; set { _shape = value; if (value != MapModel.Shape.Rectangle && _frame is { } f) _frame = f with { Across = f.Longest, Deep = f.Longest }; InvalidateVisual(); } }

    public IReadOnlyList<List<(double Lat, double Lon)>> Trail { get => _trail; set { _trail = value; InvalidateVisual(); } }

    /// <summary>Puts the frame somewhere, and with <paramref name="look"/> the map round it.</summary>
    public void Put(MapModel.Place frame, bool look)
    {
        _frame = _shape == MapModel.Shape.Rectangle ? frame : frame with { Across = frame.Longest, Deep = frame.Longest };
        if (look)
        {
            (_x, _y) = World(frame.Lat, frame.Lon);
            var room = Math.Max(120, Math.Min(ActualWidth > 0 ? ActualWidth : 500, ActualHeight > 0 ? ActualHeight : 500));
            _zoom = Math.Clamp(Math.Log2(room * 0.6 / (frame.Longest / Around(frame.Lat)) / Tile), 1, 18);
        }
        InvalidateVisual();
    }

    // ---- places and pixels ---------------------------------------------------------------------------

    static double Around(double lat) => Round * Math.Cos(lat * Math.PI / 180);
    static (double X, double Y) World(double lat, double lon)
    {
        var a = Math.Clamp(lat, -85, 85) * Math.PI / 180;
        return ((lon + 180) / 360, (1 - Math.Log(Math.Tan(a) + 1 / Math.Cos(a)) / Math.PI) / 2);
    }
    static (double Lat, double Lon) Spot(double x, double y) => (Math.Atan(Math.Sinh(Math.PI * (1 - 2 * y))) * 180 / Math.PI, x * 360 - 180);
    double Scale => Tile * Math.Pow(2, _zoom);
    Point Screen(double lat, double lon) { var (x, y) = World(lat, lon); return new((x - _x) * Scale + ActualWidth / 2, (y - _y) * Scale + ActualHeight / 2); }
    (double Lat, double Lon) Under(Point p) => Spot(_x + (p.X - ActualWidth / 2) / Scale, _y + (p.Y - ActualHeight / 2) / Scale);
    double PerMeter(double lat) => Scale / Around(lat);

    Rect Box(MapModel.Place f)
    {
        var (c, k) = (Screen(f.Lat, f.Lon), PerMeter(f.Lat));
        return new(c.X - f.Across * k / 2, c.Y - f.Deep * k / 2, f.Across * k, f.Deep * k);
    }

    static Geometry ShapeIn(MapModel.Shape shape, Rect r)
    {
        if (shape == MapModel.Shape.Round) return new EllipseGeometry(r);
        if (shape is MapModel.Shape.Square or MapModel.Shape.Rectangle) return new RectangleGeometry(r);
        var (n, size, turn) = shape == MapModel.Shape.Hexagon ? (6, r.Width / 2, 0.0) : (8, r.Width / 2 / Math.Cos(Math.PI / 8), Math.PI / 8);
        var at = Enumerable.Range(0, n).Select(k => new Point(r.X + r.Width / 2 + size * Math.Cos(turn + k * 2 * Math.PI / n), r.Y + r.Height / 2 + size * Math.Sin(turn + k * 2 * Math.PI / n))).ToList();
        return new PathGeometry([new PathFigure(at[0], [new PolyLineSegment(at.Skip(1), true)], true)]);
    }

    // ---- drawing -------------------------------------------------------------------------------------

    static readonly Brush Paper = Frozen(Color.FromRgb(0xDD, 0xE3, 0xE8)), Shade = Frozen(Color.FromArgb(0x59, 0x0E, 0x14, 0x20)), Dark = Frozen(Color.FromArgb(0xE6, 0x14, 0x1A, 0x26)), Path = Frozen(Color.FromRgb(0xD9, 0x3A, 0x0B));
    static readonly Pen Edge = Line(Color.FromRgb(0x14, 0x3C, 0x8C), 2.5), Halo = Line(Colors.White, 5), Walk = Line(Color.FromRgb(0xD9, 0x3A, 0x0B), 3), WalkHalo = Line(Colors.White, 6);
    static Brush Frozen(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
    static Pen Line(Color c, double wide) { var p = new Pen(Frozen(c), wide) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }; p.Freeze(); return p; }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w < 1 || h < 1) return;
        var all = new Rect(0, 0, w, h);
        dc.DrawRectangle(Paper, null, all);

        // The squares of the nearest whole zoom, a little bigger or smaller; until one is here, the one it is a part of.
        var z = Math.Clamp((int)Math.Round(_zoom), 0, 19);
        var n = 1 << z;
        var size = Scale / n;
        int c0 = (int)Math.Floor((_x - w / 2 / Scale) * n), c1 = (int)Math.Floor((_x + w / 2 / Scale) * n), r0 = Math.Max(0, (int)Math.Floor((_y - h / 2 / Scale) * n)), r1 = Math.Min(n - 1, (int)Math.Floor((_y + h / 2 / Scale) * n));
        for (var r = r0; r <= r1; r++)
            for (var c = c0; c <= c1; c++)
            {
                var place = new Rect((c / (double)n - _x) * Scale + w / 2, (r / (double)n - _y) * Scale + h / 2, size + 0.6, size + 0.6);
                var col = ((c % n) + n) % n;
                if (Get(z, col, r) is { } here) { dc.DrawImage(here, place); continue; }
                for (var up = 1; up <= 4 && z - up >= 0; up++)
                    if (Kept.TryGetValue((z - up, col >> up, r >> up), out var big) && big != null)
                    {
                        double part = size * (1 << up), left = place.X - (col - ((col >> up) << up)) * size, top = place.Y - (r - ((r >> up) << up)) * size;
                        dc.PushClip(new RectangleGeometry(place));
                        dc.DrawImage(big, new Rect(left, top, part, part));
                        dc.Pop();
                        break;
                    }
            }

        foreach (var t in _trail)
        {
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(Screen(t[0].Lat, t[0].Lon), false, false);
                c.PolyLineTo(t.Skip(1).Select(p => Screen(p.Lat, p.Lon)).ToList(), true, true);
            }
            dc.DrawGeometry(null, WalkHalo, g);
            dc.DrawGeometry(null, Walk, g);
        }

        if (_frame is { } f && Box(f) is var box && box.Width > 6)
        {
            var shape = ShapeIn(_shape, box);
            dc.DrawGeometry(Shade, null, new CombinedGeometry(GeometryCombineMode.Exclude, new RectangleGeometry(all), shape));
            dc.DrawGeometry(null, Halo, shape);
            dc.DrawGeometry(null, Edge, shape);
            foreach (var p in new[] { box.TopLeft, box.TopRight, box.BottomLeft, box.BottomRight }) dc.DrawEllipse(Brushes.White, Edge, p, 6, 6);
            Say(dc, Size(f), new Point(box.X + box.Width / 2, box.Bottom + 10), 0.5, 13);
        }
        else Say(dc, _frame == null ? "Double-click the map to put a frame there" : "Double-click the map to bring the frame here", new Point(w / 2, 14), 0.5, 13);
        Say(dc, "© OpenStreetMap contributors", new Point(w - 6, h - 22), 1, 10.5);
    }

    static string Size(MapModel.Place f)
    {
        static string One(double m) => m < 1000 ? $"{m:0} m" : $"{(m / 1000).ToString(m < 9950 ? "0.0" : "0", Inv)} km";
        return Math.Abs(f.Across - f.Deep) < 1 ? $"{One(f.Across)} across" : $"{One(f.Across)} × {One(f.Deep)}";
    }

    void Say(DrawingContext dc, string text, Point at, double align, double size)
    {
        var t = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, new Typeface("Segoe UI"), size, Brushes.White, VisualTreeHelper.GetDpi(this).PixelsPerDip);
        var x = Math.Clamp(at.X - t.Width * align, 8, Math.Max(8, ActualWidth - t.Width - 8));
        var y = Math.Clamp(at.Y, 4, Math.Max(4, ActualHeight - t.Height - 28 * (align < 1 ? 1 : 0)));
        dc.DrawRoundedRectangle(Dark, null, new Rect(x - 7, y - 3, t.Width + 14, t.Height + 6), 4, 4);
        dc.DrawText(t, new Point(x, y));
    }

    // ---- the mouse and the keys -----------------------------------------------------------------------

    (Grab What, int X, int Y) At(Point p)
    {
        if (_frame is not { } f) return (Grab.Map, 0, 0);
        var box = Box(f);
        if (box.Width <= 6) return (Grab.Map, 0, 0);
        foreach (var (x, y, c) in new[] { (-1, -1, box.TopLeft), (1, -1, box.TopRight), (-1, 1, box.BottomLeft), (1, 1, box.BottomRight) })
            if ((p - c).Length < 13) return (Grab.Corner, x, y);
        // A frame that fills the view would leave nothing to move the map by.
        return box.Contains(p) && (box.Width < ActualWidth * 0.95 || box.Height < ActualHeight * 0.95) ? (Grab.Frame, 0, 0) : (Grab.Map, 0, 0);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Focus();
        _from = e.GetPosition(this);
        if (e.ClickCount == 2)
        {
            var (lat, lon) = Under(_from);
            if (Math.Abs(lat) > 80) return;
            // The size it had, if that can be seen from here.
            var most = 0.5 * Math.Min(ActualWidth, ActualHeight) / PerMeter(lat);
            var keep = _frame is { } old && old.Longest * PerMeter(lat) is > 40 && old.Longest < 2 * most;
            var side = Math.Clamp(most, MapModel.Smallest, MapModel.Largest);
            _frame = keep ? _frame! with { Name = "", Lat = lat, Lon = lon } : new("", lat, lon, side, side);
            if (side * PerMeter(lat) < 40) Put(_frame, true);
            InvalidateVisual();
            Changed?.Invoke();
            return;
        }
        (_grab, _corner.X, _corner.Y) = At(_from);
        _moved = false;
        CaptureMouse();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        var p = e.GetPosition(this);
        if (!IsMouseCaptured)
        {
            var (what, x, y) = At(p);
            Cursor = what switch { Grab.Frame => Cursors.SizeAll, Grab.Corner => x == y ? Cursors.SizeNWSE : Cursors.SizeNESW, _ => Cursors.Hand };
            return;
        }
        e.Handled = true;
        var by = p - _from;
        if (by.Length < 1) return;
        _from = p;
        if (_grab == Grab.Map) { _x -= by.X / Scale; _y = Math.Clamp(_y - by.Y / Scale, 0.02, 0.98); _x -= Math.Floor(_x); }
        else if (_frame is { } f)
        {
            _moved = true;
            if (_grab == Grab.Frame) Shift(by.X, by.Y);
            else
            {
                // The corner opposite stays where it is.
                var (box, k) = (Box(f), PerMeter(f.Lat));
                var still = new Point(_corner.X < 0 ? box.Right : box.Left, _corner.Y < 0 ? box.Bottom : box.Top);
                double a = Math.Clamp((p.X - still.X) * _corner.X / k, MapModel.Smallest, MapModel.Largest), d = Math.Clamp((p.Y - still.Y) * _corner.Y / k, MapModel.Smallest, MapModel.Largest);
                if (_shape != MapModel.Shape.Rectangle) a = d = Math.Max(a, d);
                var (lat, lon) = Under(new(still.X + _corner.X * a * k / 2, still.Y + _corner.Y * d * k / 2));
                _frame = f with { Name = "", Lat = lat, Lon = lon, Across = a, Deep = d };
            }
        }
        InvalidateVisual();
    }

    void Shift(double x, double y)
    {
        if (_frame is not { } f) return;
        var c = Screen(f.Lat, f.Lon);
        var (lat, lon) = Under(new(c.X + x, c.Y + y));
        _frame = f with { Name = "", Lat = Math.Clamp(lat, -80, 80), Lon = Math.Clamp(lon, -180, 180) };
    }

    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!IsMouseCaptured) return;
        e.Handled = true;
        ReleaseMouseCapture();
        if (_moved) Changed?.Invoke();
        _grab = Grab.None;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        e.Handled = true;
        // What is under the mouse stays under it.
        var p = e.GetPosition(this);
        double wx = _x + (p.X - ActualWidth / 2) / Scale, wy = _y + (p.Y - ActualHeight / 2) / Scale;
        _zoom = Math.Clamp(_zoom + e.Delta / 240.0, 1, 19);
        _x = wx - (p.X - ActualWidth / 2) / Scale;
        _y = Math.Clamp(wy - (p.Y - ActualHeight / 2) / Scale, 0.02, 0.98);
        InvalidateVisual();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (_frame is not { } f) return;
        switch (e.Key)
        {
            case Key.Left: Shift(-10, 0); break;
            case Key.Right: Shift(10, 0); break;
            case Key.Up: Shift(0, -10); break;
            case Key.Down: Shift(0, 10); break;
            case Key.OemPlus or Key.Add or Key.OemMinus or Key.Subtract:
                var by = Math.Clamp(e.Key is Key.OemPlus or Key.Add ? 1.1 : 1 / 1.1, MapModel.Smallest / Math.Min(f.Across, f.Deep), MapModel.Largest / f.Longest);
                _frame = f with { Name = "", Across = f.Across * by, Deep = f.Deep * by };
                break;
            default: return;
        }
        e.Handled = true;
        InvalidateVisual();
        Changed?.Invoke();
    }

    // ---- the map's squares -----------------------------------------------------------------------------

    static readonly HttpClient Http = MakeHttp();
    static readonly SemaphoreSlim Turn = new(4);
    static readonly ConcurrentDictionary<(int Z, int X, int Y), ImageSource?> Kept = new();
    static readonly ConcurrentDictionary<(int Z, int X, int Y), bool> Asked = new();
    static string Folder => System.IO.Path.Combine(AppSettings.LocalFolder, "map-squares");

    static HttpClient MakeHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ForgeControl");
        return http;
    }

    ImageSource? Get(int z, int x, int y)
    {
        if (Kept.TryGetValue((z, x, y), out var here)) return here;
        if (IsVisible && Asked.TryAdd((z, x, y), true)) _ = LoadAsync(z, x, y);
        return null;
    }

    /// <summary>OpenStreetMap asks that a square is kept at least a week, and not asked for again before.</summary>
    async Task LoadAsync(int z, int x, int y)
    {
        try
        {
            await Turn.WaitAsync();
            try
            {
                var picture = await Task.Run(async () =>
                {
                    var file = System.IO.Path.Combine(Folder, $"{z}_{x}_{y}.png");
                    if (File.Exists(file) && File.GetLastWriteTimeUtc(file) > DateTime.UtcNow.AddDays(-14)) return Read(File.ReadAllBytes(file));
                    var bytes = await Http.GetByteArrayAsync($"https://tile.openstreetmap.org/{z}/{x}/{y}.png");
                    var read = Read(bytes);
                    try { Directory.CreateDirectory(Folder); File.WriteAllBytes(file, bytes); } catch (IOException) { }
                    return read;
                });
                if (Kept.Count > 800) Kept.Clear();
                Kept[(z, x, y)] = picture;
                InvalidateVisual();
            }
            finally { Turn.Release(); }
        }
        catch (Exception e)
        {
            Log.Warn("Map: a square of the map didn't come", e);
            await Task.Delay(5000);
        }
        Asked.TryRemove((z, x, y), out _);
    }

    static ImageSource Read(byte[] png)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.StreamSource = new MemoryStream(png);
        image.EndInit();
        image.Freeze();
        return image;
    }

    /// <summary>Drops squares too old to use.</summary>
    internal static void Clean()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (var f in Directory.EnumerateFiles(Folder, "*.png")) if (File.GetLastWriteTimeUtc(f) < DateTime.UtcNow.AddDays(-14)) File.Delete(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
