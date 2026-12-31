using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>
/// The toolhead alignment print (<see cref="ToolheadAlign"/>): print it, pick the lines that meet, and every print on this
/// printer has its toolheads lined up. Opened from the calibration's Printer page.
/// </summary>
public sealed class ToolheadAlignMaker : Maker
{
    static readonly Color[] Plain = { Colors.WhiteSmoke, Color.FromRgb(0x00, 0xA8, 0xE0), Color.FromRgb(0xE0, 0x1E, 0x8C), Color.FromRgb(0xF8, 0xE0, 0x10) };

    readonly FilamentRows _fils;
    readonly List<(TextBlock Label, StackPanel Row, ComboBox Side, ComboBox Front)> _reads = new();
    readonly Button _save = new() { Content = "Save", Padding = new Thickness(18, 4, 18, 4), HorizontalAlignment = HorizontalAlignment.Left };
    readonly Button _clear = new() { Content = "Remove", Padding = new Thickness(12, 3, 12, 3) };
    readonly TextBlock _now = new() { TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center };

    public ToolheadAlignMaker(IMakerHost host) : base(host) => _fils = new FilamentRows(host, Changed);

    public override string WindowTitle => "Toolhead alignment";
    public override string Heading => WindowTitle;
    public override string HeaderNote =>
        "Lines the toolheads up from a small print, with the plate on. T0 prints rows of lines and each other toolhead prints lines against them. " +
        "For each toolhead, pick the number of the line that runs straight into T0's.";
    public override bool OwnsHeads => true;
    public override bool OwnLayers => true;
    public override string MakeButtonText => "Make the test";

    /// <summary>The toolheads with something loaded, T0 first.</summary>
    List<int> Loaded() => Host.Printer is { IsKobra: false } p
        ? Enumerable.Range(0, Math.Min(4, Math.Max(p.Tools.Count, 4))).Where(h => !FilamentCheck.LoadedFor(p, h).Empty).ToList() : new();

    List<FilamentRows.Fil> Rows() => Loaded().Select(h => _fils.All[h]).ToList();

    public override string? Missing =>
        Host.Printer is { IsKobra: true } p ? $"{p.Name} has one toolhead, so there's nothing to line up."
        : !Loaded().Contains(0) ? "Load a filament on T0: the others are compared with it."
        : Loaded().Count < 2 ? "Load a filament on another toolhead too." : null;

    public override void AddRows()
    {
        for (var h = 0; h < 4; h++) _fils.Add($"T{h}", Plain[h], Row);
        for (var h = 1; h < 4; h++)
        {
            ComboBox Pick(string name)
            {
                var box = new ComboBox { MinWidth = 82, Margin = new Thickness(0, 0, 14, 0) };
                box.Items.Add(new ComboBoxItem { Content = "Line…" });
                for (var n = 1; n <= ToolheadAlign.Lines; n++) box.Items.Add(new ComboBoxItem { Content = n.ToString(Inv), Tag = n });
                box.SelectedIndex = 0;
                box.SelectionChanged += (_, _) => ShowSave();
                System.Windows.Automation.AutomationProperties.SetName(box, name);
                return box;
            }
            StackPanel Under(string label, ComboBox box)
            {
                var s = new StackPanel();
                s.Children.Add(new TextBlock { Text = label, Style = Host.Caption, Margin = new Thickness(0, 0, 0, 2) });
                s.Children.Add(box);
                return s;
            }
            var (side, front) = (Pick($"T{h} side to side"), Pick($"T{h} front to back"));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(Under("Side to side", side));
            row.Children.Add(Under("Front to back", front));
            _reads.Add((Row($"T{h} lines up at", row), row, side, front));
        }
        _save.Click += (_, _) => Save();
        _clear.Click += (_, _) => Remove();
        Row("", _save);
        var now = new DockPanel();
        DockPanel.SetDock(_clear, Dock.Right);
        now.Children.Add(_clear);
        now.Children.Add(_now);
        Row("In use now", now);
        ShowSave();
        ShowNow();
    }

    public override void AfterHeads()
    {
        _fils.AfterHeads(4);
        // Each row is its own toolhead here: only the preset is a choice.
        for (var h = 0; h < 4; h++)
        {
            var f = _fils.All[h];
            if (h < f.Head.Items.Count) f.Head.SelectedIndex = h;
            f.Head.IsEnabled = false;
        }
        var loaded = Loaded();
        for (var h = 0; h < 4; h++) ShowRows(_fils.All[h].Rows, loaded.Contains(h) || loaded.Count == 0);
        for (var h = 1; h < 4; h++)
        {
            var (label, row, _, _) = _reads[h - 1];
            label.Visibility = row.Visibility = loaded.Contains(h) || loaded.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }
        Forget();
        ShowNow();
        Changed();
    }

    static int? Line(ComboBox b) => (b.SelectedItem as ComboBoxItem)?.Tag is int n ? n : null;

    void Forget() { foreach (var r in _reads) r.Side.SelectedIndex = r.Front.SelectedIndex = 0; }

    /// <summary>What is picked: a toolhead counts once both its lines are.</summary>
    Dictionary<int, (double X, double Y)> Read() => _reads.Select((r, i) => (Head: i + 1, X: Line(r.Side), Y: Line(r.Front)))
        .Where(r => r is { X: not null, Y: not null }).ToDictionary(r => r.Head, r => (ToolheadAlign.Shift(r.X!.Value), ToolheadAlign.Shift(r.Y!.Value)));

    void ShowSave()
    {
        var half = _reads.Any(r => Line(r.Side) == null != (Line(r.Front) == null));
        _save.IsEnabled = !half && Read().Count > 0;
        _save.ToolTip = _save.IsEnabled ? null : "Pick both lines for each toolhead you read";
    }

    void ShowNow()
    {
        var k = Host.Printer is { } p ? ToolheadAlign.For(p.Name) : null;
        _now.Text = k == null ? "Prints go out as sliced." : $"{ToolheadAlign.Describe(k)}  (side to side / front to back)";
        _clear.Visibility = k == null ? Visibility.Collapsed : Visibility.Visible;
    }

    async void Save()
    {
        if (Host.Printer is not { } p) return;
        _save.IsEnabled = false;
        try
        {
            Host.ShowNote("");
            var read = Read();
            var own = await p.ToolheadOffsetsAsync() ?? throw new InvalidOperationException($"{p.Name} didn't answer. Its own offsets are kept with the result, so it has to be on.");
            ToolheadAlign.Add(p.Name, read, own);
            await ToolheadAlign.ShareAsync();
            var straight = read.Values.All(v => v.X == 0 && v.Y == 0);
            if (straight)
            {
                App.Settings.ToolheadsAligned[p.Name] = DateTime.Now;
                App.Settings.Save();
            }
            // Read twice, the same print would count twice.
            Forget();
            Host.ShowStatus(straight ? $"{p.Name}'s toolheads are lined up."
                : $"Saved. Everything sent to {p.Name} from now on is lined up. Print the test once more: every toolhead should meet at line {ToolheadAlign.Middle}.");
        }
        catch (Exception ex) { Host.ShowNote(PlainError.Text(ex)); }
        ShowSave();
        ShowNow();
    }

    async void Remove()
    {
        if (Host.Printer is not { } p) return;
        ToolheadAlign.Clear(p.Name);
        ShowNow();
        Host.ShowStatus($"Removed. Prints go to {p.Name} as sliced.");
        await ToolheadAlign.ShareAsync();
    }

    public override IReadOnlyList<(int Head, string Preset)>? SliceFilaments() => _fils.Slice(Rows());
    public override IReadOnlyList<Color>? FilamentColors => Shown().Select(_fils.ColorOf).ToList();
    /// <summary>Without a printer the picture shows all four.</summary>
    List<FilamentRows.Fil> Shown() => Rows() is { Count: > 1 } r ? r : _fils.All;

    public override Action<JsonObject>? ProcessTweak => ToolheadAlign.Process;
    public override List<GeneratedPart> Parts() => ToolheadAlign.Make(Shown().Count - 1);
    public override void Redraw()
    {
        try
        {
            var shown = Shown();
            var heads = Rows() is { Count: > 1 } ? Loaded() : [0, 1, 2, 3];
            Host.ShowPng(Picture(Parts(), shown.Select(_fils.ColorOf).ToList(), heads), MakeNote());
        }
        catch (Exception ex) { Host.ShowNote(PlainError.Text(ex)); }
    }

    /// <summary>The print from straight above, as it lies on the plate, with each comb named.</summary>
    internal static byte[] Picture(IReadOnlyList<GeneratedPart> parts, IReadOnlyList<Color> colors, IReadOnlyList<int> heads)
    {
        const double scale = 7, edge = 14, head = 26;
        var boxes = parts.SelectMany(p => p.Mesh.Faces.Chunk(12).Select(b => (F: p.Filament - 1, X0: b.Min(f => f.Min(v => v.X)), X1: b.Max(f => f.Max(v => v.X)),
            Y0: b.Min(f => f.Min(v => v.Y)), Y1: b.Max(f => f.Max(v => v.Y)), Z: b.Max(f => f.Max(v => v.Z))))).OrderBy(b => b.Z).ToList();
        double wide = boxes.Max(b => b.X1), high = boxes.Max(b => b.Y1);
        int w = (int)(wide * scale + 2 * edge), h = (int)(high * scale + 2 * edge + head);
        var view = new DrawingVisual();
        using (var dc = view.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x2A, 0x2E, 0x33)), null, new Rect(0, 0, w, h));
            foreach (var b in boxes)
                dc.DrawRectangle(new SolidColorBrush(colors[b.F]), null, new Rect(edge + b.X0 * scale, h - edge - b.Y1 * scale, (b.X1 - b.X0) * scale, (b.Y1 - b.Y0) * scale));
            void Say(string text, double x, double y) => dc.DrawText(new FormattedText(text, Inv, FlowDirection.LeftToRight, new Typeface("Segoe UI Semibold"), 17, Brushes.White, 1), new Point(x, y));
            for (var t = 1; t < parts.Count; t++)
            {
                // Its two spines: the widest box it has, and the tallest.
                var mine = boxes.Where(b => b.F == t).ToList();
                var row = mine.MaxBy(b => b.X1 - b.X0);
                var column = mine.MaxBy(b => b.Y1 - b.Y0);
                Say($"T{heads[t]} side to side", edge + row.X0 * scale + 2, h - edge - row.Y1 * scale - 24);
                Say($"T{heads[t]} front to back", edge + (column.X1 - 27.2) * scale, h - edge - column.Y1 * scale - 24);
            }
        }
        var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(view);
        var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
        png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        using var ms = new System.IO.MemoryStream();
        png.Save(ms);
        return ms.ToArray();
    }

    public override string TitleFor() => "Toolhead alignment";
    public override string MakeNote() =>
        "Left: side to side, lines counted from the left. Right: front to back, counted from the front. " +
        $"Read it on the plate or keep it this way round. Line {ToolheadAlign.Middle} means nothing is off; each line beside it is {ToolheadAlign.Step:0.00} mm.";
}
