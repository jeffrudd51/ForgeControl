using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>
/// Filament painting: a photo printed flat in thin layers of 2 to 4 filaments. Dark parts are low (the darkest
/// filament), light parts rise to the lightest; each filament prints from its own toolhead, so there are no colour
/// changes. The preview shows the photo beside how the layers will look.
/// </summary>
public sealed class PaintingMaker : Maker
{
    static readonly Color[] Fallback = { Color.FromRgb(0x22, 0x22, 0x26), Color.FromRgb(0xF2, 0xF2, 0xF2), Color.FromRgb(0xE0, 0x6C, 0x48), Color.FromRgb(0x4F, 0x86, 0xC6) };

    readonly TextBlock _photoName = new();
    readonly ComboBox _count = new();
    readonly List<Fil> _rows = new();
    string? _photo;
    bool _loading;

    sealed class Fil
    {
        public ComboBox Head = null!, Preset = null!;
        public Slider See = null!;
        public List<UIElement> Shown = new();
    }

    public PaintingMaker(IMakerHost host) : base(host)
    {
        foreach (var n in new[] { "2", "3", "4" }) _count.Items.Add(new ComboBoxItem { Content = n, Tag = int.Parse(n, CultureInfo.InvariantCulture) });
        _count.SelectedIndex = 0;
        _count.SelectionChanged += (_, _) => { if (!_loading) Changed(); };
    }

    public override string? Missing => _photo is { Length: > 0 } p && File.Exists(p) ? null : "Choose a photo first.";
    public override string WindowTitle => "Filament painting";
    public override string Heading => "Filament painting";
    public override string HeaderNote =>
        "A photo printed flat in thin layers of color: dark parts stay low (the darkest filament), light parts rise to " +
        "the lightest. Each filament prints from its own toolhead, so the picture needs no color changes.";
    public override bool OwnsHeads => true;

    public override void AddRows()
    {
        Row("Photo", FileRow(_photoName, "No photo yet", PickPhoto));
        Num("Width", "width", 120, 40, 250);
        Num("Base", "base", 0.6, 0.2, 1.5, 0.1, "0.0");
        Num("Layer height", "layer", 0.12, 0.08, 0.2, 0.04, "0.00");
        Row("Filaments", _count);
        for (var i = 0; i < 4; i++)
        {
            var (row, n) = (new Fil(), i);
            row.Head = new ComboBox();
            row.Head.SelectionChanged += (_, _) => { if (!_loading) OnHeadChanged(n); };
            row.Preset = new ComboBox();
            row.Preset.SelectionChanged += (_, _) => { if (!_loading) Changed(); };
            var headLabel = Row($"Filament {i + 1}", row.Head);
            var presetLabel = Row("Its preset", row.Preset);
            var see = Num($"See-through {i + 1}", $"see{i + 1}", i == 0 ? 1.0 : 3.0, 0.1, 10, 0.1, "0.0", "mm");
            row.See = SliderOf($"see{i + 1}");
            row.Shown = new List<UIElement> { headLabel, row.Head, presetLabel, row.Preset, see[0], see[1] };
            _rows.Add(row);
        }
    }

    int Count => (_count.SelectedItem as ComboBoxItem)?.Tag is int n ? n : 2;

    public override void ShowPicked()
    {
        for (var i = 0; i < _rows.Count; i++) ShowRows(_rows[i].Shown, i < Count);
    }

    public override void OnChanged() => ShowPicked();

    public override void AfterHeads()
    {
        _loading = true;
        try
        {
            var p = Host.Printer;
            var heads = p == null ? 4 : p.Tools.Count > 0 ? p.Tools.Count : 4;
            for (var i = 0; i < _rows.Count; i++)
            {
                var row = _rows[i];
                row.Head.Items.Clear();
                row.Preset.Items.Clear();
                for (var h = 0; h < heads; h++)
                    row.Head.Items.Add(HeadItem(h, p != null ? FilamentCheck.LoadedFor(p, h) : new LoadedFilament(0, 0, true, "", $"T{h}", null)));
                foreach (var n in ProjectConverter.Filaments()) row.Preset.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(n), Tag = n });
                if (p != null && heads > 0)
                {
                    row.Head.SelectedIndex = i % heads;
                    SetDefaultPreset(i);
                }
                else if (row.Preset.Items.Count > 0) row.Preset.SelectedIndex = 0;
                row.See.Value = FilamentPainting.DefaultSeeThrough(ColorOf(i));
            }
        }
        finally { _loading = false; }
        Changed();
    }

    ComboBoxItem HeadItem(int h, LoadedFilament l)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 12, Height = 12, Fill = l.Color ?? Brushes.Transparent, Margin = new Thickness(0, 0, 8, 0),
            Stroke = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)), VerticalAlignment = VerticalAlignment.Center,
        });
        sp.Children.Add(new TextBlock { Text = $"T{h} · {l.Text}", VerticalAlignment = VerticalAlignment.Center });
        return new ComboBoxItem { Content = sp, Tag = h };
    }

    void SetDefaultPreset(int i)
    {
        var row = _rows[i];
        if (Host.Printer is { } p && HeadOf(row.Head) is int h)
        {
            var best = FilamentPicks.PresetFor(FilamentCheck.LoadedFor(p, h));
            row.Preset.SelectedItem = row.Preset.Items.Cast<ComboBoxItem>().FirstOrDefault(x => (string)x.Tag == best) ?? row.Preset.SelectedItem;
        }
    }

    void OnHeadChanged(int i)
    {
        var row = _rows[i];
        if (_loading) return;
        _loading = true;
        try
        {
            SetDefaultPreset(i);
            row.See.Value = FilamentPainting.DefaultSeeThrough(ColorOf(i));
        }
        finally { _loading = false; }
        Changed();
    }

    static int? HeadOf(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag is int h ? h : null;
    static string? PresetOf(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string;

    Color ColorOf(int i)
    {
        if (Host.Printer is { } p && HeadOf(_rows[i].Head) is int h && FilamentCheck.LoadedFor(p, h).Color is SolidColorBrush b)
            return b.Color;
        return Fallback[i % Fallback.Length];
    }

    void PickPhoto()
    {
        var file = Host.PickFile("A photo to paint", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*");
        if (file == null) return;
        _photo = file;
        _photoName.Text = Path.GetFileName(file);
        _photoName.Foreground = Host.Brush("TextFillColorPrimaryBrush");
        Changed();
    }

    List<FilamentPainting.Filament> Filaments()
    {
        var list = new List<FilamentPainting.Filament>();
        var seen = new HashSet<int>();
        for (var i = 0; i < Count; i++)
        {
            if (HeadOf(_rows[i].Head) is not int head) throw new InvalidOperationException($"Pick a toolhead for filament {i + 1}.");
            if (!seen.Add(head)) throw new InvalidOperationException($"Toolhead T{head} is picked twice: pick a different toolhead for each filament.");
            list.Add(new FilamentPainting.Filament(ColorOf(i), _rows[i].See.Value));
        }
        return list;
    }

    FilamentPainting.Spec Spec() => new(N("width"), N("base"), N("layer"), Filaments());

    public override IReadOnlyList<(int Head, string Preset)>? SliceFilaments()
    {
        var list = new List<(int Head, string Preset)>();
        var seen = new HashSet<int>();
        for (var i = 0; i < Count; i++)
        {
            if (HeadOf(_rows[i].Head) is not int head) throw new InvalidOperationException($"Pick a toolhead for filament {i + 1}.");
            if (!seen.Add(head)) throw new InvalidOperationException($"Toolhead T{head} is picked twice: pick a different toolhead for each filament.");
            if (PresetOf(_rows[i].Preset) is not { Length: > 0 } preset) throw new InvalidOperationException($"Pick the preset for filament {i + 1}.");
            list.Add((head, preset));
        }
        return list;
    }

    public override IReadOnlyList<Color>? FilamentColors => Enumerable.Range(0, Count).Select(ColorOf).ToList();

    public override Action<JsonObject>? ProcessTweak => p =>
    {
        // The colour bands are whole layers of the height chosen here: the process (and the object) must use it too.
        var v = N("layer").ToString("0.###", Inv);
        Set(p, "layer_height", v);
        Set(p, "initial_layer_print_height", Stack.FirstLayer.ToString("0.###", Inv));
    };

    public override Action<string>? AfterJoin => project => Slicer3mf.SetObjectLayerHeight(project, N("layer"), Stack.FirstLayer);

    public override List<GeneratedPart> Parts()
    {
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo)) throw new InvalidOperationException("Choose a photo first.");
        return FilamentPainting.Make(photo, Spec());
    }

    // The sliders belong to the window's thread: the spec is read there, and only the slow part runs beside it.
    public override Task<List<GeneratedPart>> PartsToSliceAsync()
    {
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo)) throw new InvalidOperationException("Choose a photo first.");
        var spec = Spec();
        return Task.Run(() => FilamentPainting.Make(photo, spec));
    }

    public override string TitleFor()
    {
        var photo = _photo is { Length: > 0 } f ? Path.GetFileNameWithoutExtension(f) : "photo";
        return $"Filament painting {photo}";
    }

    public override string MakeNote() =>
        $"No color changes: each filament prints from its own toolhead. {Count} colors, {N("layer").ToString("0.00", Inv)} mm layers on a 0.2 mm first layer.";

    public override void Redraw()
    {
        Host.ShowNote("");
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo))
        {
            Host.ShowNoPicture("Choose a photo to paint with layers of filament.");
            return;
        }
        try
        {
            var spec = Spec();
            var looks = FilamentPainting.Looks(photo, spec);
            Host.ShowPng(SideBySide(photo, looks), MakeNote());
        }
        catch (Exception ex) { Host.ShowNote(PlainError.Text(ex)); }
    }

    /// <summary>The photo on the left and how the printed layers will look on the right.</summary>
    static byte[] SideBySide(string photo, FilamentPainting.Look looks)
    {
        var picture = new BitmapImage();
        picture.BeginInit();
        picture.CacheOption = BitmapCacheOption.OnLoad;
        picture.DecodePixelWidth = 520;
        picture.UriSource = new Uri(photo);
        picture.EndInit();
        return SideBySide(picture, looks);
    }

    /// <summary>A picture on the left and how the printed layers will look on the right.</summary>
    internal static byte[] SideBySide(ImageSource picture, FilamentPainting.Look looks)
    {
        const int W = 760, H = 420, pad = 14;
        var left = new Rect(pad, pad, (W - 3 * pad) / 2.0, H - 2 * pad);
        return Draw(W, H, (picture, left), (Bitmap(looks), new Rect(left.Right + pad, pad, left.Width, H - 2 * pad)));
    }

    /// <summary>Only how the printed layers will look: the picture for the printer's screen.</summary>
    internal static byte[] Alone(FilamentPainting.Look looks) => Draw(480, 480, (Bitmap(looks), new Rect(16, 16, 448, 448)));

    static BitmapSource Bitmap(FilamentPainting.Look looks)
    {
        var bgra = new byte[looks.Rgba.Length];
        for (var i = 0; i < bgra.Length; i += 4)
        {
            bgra[i] = looks.Rgba[i + 2];
            bgra[i + 1] = looks.Rgba[i + 1];
            bgra[i + 2] = looks.Rgba[i];
            bgra[i + 3] = looks.Rgba[i + 3];
        }
        return BitmapSource.Create(looks.Width, looks.Height, 96, 96, PixelFormats.Bgra32, null, bgra, looks.Width * 4);
    }

    static byte[] Draw(int W, int H, params (ImageSource Image, Rect Area)[] images)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, W, H));
            foreach (var (image, area) in images) DrawFitted(dc, image, area);
        }
        var rt = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
        rt.Render(visual);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rt));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();

        static void DrawFitted(DrawingContext dc, ImageSource image, Rect area)
        {
            var iw = image.Width;
            var ih = image.Height;
            if (iw <= 0 || ih <= 0) return;
            var s = Math.Min(area.Width / iw, area.Height / ih);
            var w = iw * s;
            var h = ih * s;
            dc.DrawImage(image, new Rect(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h));
        }
    }

    static void Set(JsonObject o, string key, string value) =>
        o[key] = o[key] is JsonArray a && a.Count > 0 ? new JsonArray(a.Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray()) : JsonValue.Create(value);
}
