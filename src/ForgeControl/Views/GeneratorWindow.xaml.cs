using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

public enum GeneratorKind { Swatch, NamePlate, Box }

/// <summary>
/// The Tools generators: a few fields, a live picture in the spools' colors, then Make it (laid out and sliced with
/// your presets), Print, or Open in slicer to change anything first.
/// </summary>
public partial class GeneratorWindow : Window
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] Fonts = { "Segoe UI", "Bahnschrift", "Arial", "Arial Black", "Georgia", "Impact", "Consolas", "Comic Sans MS" };
    const string DefaultProcess = "0.20 Standard @Snapmaker U1 (0.4 nozzle)";

    readonly GeneratorKind _kind;
    readonly IList<PrinterViewModel> _printers = ((App)Application.Current).Printers;
    readonly DispatcherTimer _redraw = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly ComboBox _printer = new(), _head = new(), _preset = new(), _head2 = new(), _preset2 = new(), _process = new(), _font = new();
    readonly Dictionary<string, Slider> _num = new();
    readonly TextBox _line1 = new(), _line2 = new(), _label = new();
    readonly CheckBox _border = new() { Content = "Raised border", IsChecked = true };
    readonly CheckBox _hinged = new() { Content = "Hinged (a filament pin)" };
    GeneratedPrint? _made;
    bool _ready;

    public GeneratorWindow(GeneratorKind kind)
    {
        InitializeComponent();
        _kind = kind;
        (Title, HeaderTitle.Text, HeaderNote.Text) = kind switch
        {
            GeneratorKind.Swatch => ("Filament swatch", "Filament swatch",
                "An 80 × 40 mm card printed with this spool and its preset: its name and settings raised on top, the top ironed at its " +
                "own ironing flow, and steps from 0.4 to 2 mm along the bottom to show how see-through it is."),
            GeneratorKind.NamePlate => ("Name plate", "Name plate", "A plate with raised letters, in one color or with the letters in a second."),
            _ => ("Box with lid", "Box with lid",
                "A box sized by the inside, with a lid that drops in or swings on a hinge, and an optional label on its front. " +
                "For the hinge, push a piece of 1.75 mm filament through the knuckles as the pin, and trim it."),
        };
        _redraw.Tick += (_, _) => { _redraw.Stop(); Redraw(); };

        Row("Printer", _printer);
        Row(kind == GeneratorKind.NamePlate ? "Plate from" : kind == GeneratorKind.Box ? "Box from" : "Toolhead", _head);
        Row("Slicer preset", _preset);
        if (kind is GeneratorKind.NamePlate or GeneratorKind.Box)
        {
            Row(kind == GeneratorKind.NamePlate ? "Letters from" : "Label from", _head2);
            Row("Its preset", _preset2);
        }
        Row("Process", _process);

        switch (kind)
        {
            case GeneratorKind.NamePlate:
                _line1.Text = "Your Name";
                Row("Line 1", _line1);
                Row("Line 2", _line2);
                FontRow();
                Num("Letter height", "cap", 10, 4, 40);
                Row("", _border);
                break;
            case GeneratorKind.Box:
                Num("Inside width", "w", 60, 15, 200);
                Num("Inside depth", "d", 40, 15, 200);
                Num("Inside height", "h", 30, 8, 150);
                Row("Lid", _hinged);
                _label.Text = "";
                Row("Label (optional)", _label);
                FontRow();
                break;
        }

        foreach (var p in _printers) _printer.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
        foreach (var n in SlicerProfiles.UserNames("process"))
            _process.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(n), Tag = n });
        _process.SelectedItem = _process.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == DefaultProcess) ?? (_process.Items.Count > 0 ? _process.Items[0] : null);

        _printer.SelectionChanged += (_, _) => FillHeads();
        _head.SelectionChanged += (_, _) => { FillPreset(_head, _preset); Changed(); };
        _head2.SelectionChanged += (_, _) => { FillPreset(_head2, _preset2); Changed(); };
        foreach (var c in new[] { _preset, _preset2, _process, _font }) c.SelectionChanged += (_, _) => Changed();
        foreach (var t in new[] { _line1, _line2, _label }) t.TextChanged += (_, _) => Changed();
        _border.Click += (_, _) => Changed();
        _hinged.Click += (_, _) => Changed();
        _ready = true;
        if (_printers.Count > 0) _printer.SelectedIndex = 0;
        else Show(Note, "Add a printer first (⚙ Settings → Printers).", Colors2.Amber);
    }

    // ---- fields ---------------------------------------------------------------------------------

    void Row(string label, FrameworkElement control)
    {
        var r = Fields.RowDefinitions.Count;
        Fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var t = new TextBlock { Text = label, Style = (Style)FindResource("FieldLabel") };
        Grid.SetRow(t, r);
        control.Margin = new Thickness(0, 0, 0, 8);
        Grid.SetRow(control, r);
        Grid.SetColumn(control, 1);
        Fields.Children.Add(t);
        Fields.Children.Add(control);
    }

    void FontRow()
    {
        foreach (var f in Fonts) _font.Items.Add(new ComboBoxItem { Content = f, Tag = f, FontFamily = new FontFamily(f) });
        _font.SelectedIndex = 0;
        Row("Font", _font);
    }

    /// <summary>A size as a slider in whole mm, with its value beside it.</summary>
    void Num(string label, string key, double value, double min, double max)
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = 1, IsSnapToTickEnabled = true,
                             SmallChange = 1, LargeChange = 5, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(s, label);
        var shown = new TextBlock { Text = $"{value:0} mm", Width = 56, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        s.ValueChanged += (_, _) => { shown.Text = $"{s.Value:0} mm"; Changed(); };
        var row = new DockPanel();
        DockPanel.SetDock(shown, Dock.Right);
        row.Children.Add(shown);
        row.Children.Add(s);
        _num[key] = s;
        Row(label, row);
    }

    double N(string key) => _num[key].Value;

    PrinterViewModel? Printer => (_printer.SelectedItem as ComboBoxItem)?.Tag as PrinterViewModel;
    static int? HeadOf(ComboBox c) => c.SelectedItem is ComboBoxItem { Tag: int h } ? h : null;
    static string? PresetOf(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string;
    bool TwoColors => _kind is GeneratorKind.NamePlate or GeneratorKind.Box && HeadOf(_head2) is int h2 && h2 != HeadOf(_head);

    void FillHeads()
    {
        _head.Items.Clear();
        _head2.Items.Clear();
        if (Printer is not { } p) return;
        var heads = p.Tools.Count > 0 ? p.Tools.Count : 4;
        _head2.Items.Add(new ComboBoxItem { Content = "Same as above (one color)", Tag = null });
        for (var h = 0; h < heads; h++)
        {
            var l = FilamentCheck.LoadedFor(p, h);
            _head.Items.Add(HeadItem(h, l));
            _head2.Items.Add(HeadItem(h, l));
        }
        _head.SelectedIndex = 0;
        _head2.SelectedIndex = 0;
    }

    static ComboBoxItem HeadItem(int h, LoadedFilament l)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new System.Windows.Shapes.Ellipse { Width = 12, Height = 12, Fill = l.Color ?? Brushes.Transparent, Margin = new Thickness(0, 0, 8, 0),
                                                            Stroke = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)), VerticalAlignment = VerticalAlignment.Center });
        sp.Children.Add(new TextBlock { Text = $"T{h} · {l.Text}", VerticalAlignment = VerticalAlignment.Center });
        return new ComboBoxItem { Content = sp, Tag = h };
    }

    void FillPreset(ComboBox head, ComboBox preset)
    {
        preset.Items.Clear();
        if (Printer is not { } p || HeadOf(head) is not int h) { preset.IsEnabled = false; return; }
        preset.IsEnabled = true;
        foreach (var n in ProjectConverter.Filaments()) preset.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(n), Tag = n });
        var best = FilamentPicks.PresetFor(FilamentCheck.LoadedFor(p, h));
        preset.SelectedItem = preset.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == best) ?? (preset.Items.Count > 0 ? preset.Items[0] : null);
    }

    // ---- the model and its picture --------------------------------------------------------------

    void Changed()
    {
        if (!_ready) return;
        _made = null;
        PrintButton.Visibility = SlicerButton.Visibility = Visibility.Collapsed;
        MakeButton.Visibility = Visibility.Visible;
        _redraw.Stop();
        _redraw.Start();
    }

    string FontName => (_font.SelectedItem as ComboBoxItem)?.Tag as string ?? "Segoe UI";

    List<GeneratedPart> Parts() => _kind switch
    {
        GeneratorKind.Swatch => Generators.Swatch(PresetOf(_preset) ?? throw new InvalidOperationException("Pick the spool's slicer preset.")).Parts,
        GeneratorKind.NamePlate => _line1.Text.Trim().Length == 0 && _line2.Text.Trim().Length == 0
            ? throw new InvalidOperationException("Type the text for the plate.")
            : Generators.NamePlate(_line1.Text.Trim().Length > 0 ? _line1.Text.Trim() : _line2.Text.Trim(), _line1.Text.Trim().Length > 0 ? _line2.Text.Trim() : "",
                                   FontName, N("cap"), _border.IsChecked == true, TwoColors),
        _ => Generators.Box(N("w"), N("d"), N("h"), _label.Text.Trim(), FontName, TwoColors, _hinged.IsChecked == true),
    };

    List<Color> PartColors()
    {
        Color Of(ComboBox head)
        {
            if (Printer is { } p && HeadOf(head) is int h && FilamentCheck.LoadedFor(p, h).Color is SolidColorBrush b) return b.Color;
            return Color.FromRgb(0xE0, 0x6C, 0x48);
        }
        var list = new List<Color> { Of(_head) };
        if (TwoColors) list.Add(Of(_head2));
        return list;
    }

    void Redraw()
    {
        try
        {
            var png = Generators.Preview(Parts(), PartColors());
            if (png.Length == 0) { PreviewImage.Source = null; return; }
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = new MemoryStream(png);
            img.EndInit();
            PreviewImage.Source = img;
            PreviewNote.Text = TwoColors ? "Colors as loaded in the two toolheads" : "Color as loaded in the toolhead";
            Note.Text = "";
        }
        catch (Exception ex) { Show(Note, ex.Message, Colors2.Amber); }
    }

    // ---- make, print, open ----------------------------------------------------------------------

    async void Make_Click(object sender, RoutedEventArgs e)
    {
        if (Printer is not { } p || HeadOf(_head) is not int head || PresetOf(_preset) is not { } preset)
        {
            Show(Note, "Pick the printer, the toolhead and its preset.", Colors2.Amber);
            return;
        }
        MakeButton.IsEnabled = false;
        try
        {
            var parts = Parts();
            var fils = new List<string> { preset };
            var heads = new List<int> { head };
            if (TwoColors)
            {
                fils.Add(PresetOf(_preset2) ?? throw new InvalidOperationException("Pick the preset for the second color."));
                heads.Add(HeadOf(_head2)!.Value);
            }
            foreach (var (h, f) in heads.Zip(fils))
            {
                var l = FilamentCheck.LoadedFor(p, h);
                if (l.Empty) throw new InvalidOperationException($"T{h} has no filament loaded.");
                if (ProjectConverter.MaterialOf(l.Type) != ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(f)))
                    throw new InvalidOperationException($"T{h} has {l.Type} loaded, but {SlicerProfiles.Pretty(f)} is {SlicerProfiles.FilamentType(f)}.");
            }
            Action<System.Text.Json.Nodes.JsonObject>? tweak = _kind == GeneratorKind.Swatch ? Generators.SwatchProcess : null;
            var title = _kind switch
            {
                GeneratorKind.Swatch => $"Swatch {SlicerProfiles.Pretty(preset)}",
                GeneratorKind.NamePlate => $"Name plate {(_line1.Text.Trim().Length > 0 ? _line1.Text.Trim() : _line2.Text.Trim())}",
                _ => $"Box {N("w"):0}x{N("d"):0}x{N("h"):0}{(_hinged.IsChecked == true ? " hinged" : "")}",
            };
            var status = new Progress<string>(s => Show(Note, s, (Brush)FindResource("TextFillColorSecondaryBrush")));
            _made = await Generators.SliceAsync(title, parts, Calibration.MachineFor(p), PresetOf(_process) ?? DefaultProcess, fils, heads,
                                                p.Tools.Count, tweak, status, CancellationToken.None, PartColors());
            Show(Note, $"Ready: about {Minutes(_made.Minutes)}, {_made.Grams:0.#} g of filament.", Colors2.Green);
            MakeButton.Visibility = Visibility.Collapsed;
            PrintButton.Content = $"Print on {p.Name}";
            PrintButton.Visibility = SlicerButton.Visibility = Visibility.Visible;
            PrintButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Generator ({_kind}): couldn't make it", ex);
            Show(Note, ex.Message, Colors2.Red);
        }
        finally { MakeButton.IsEnabled = true; }
    }

    async void Print_Click(object sender, RoutedEventArgs e)
    {
        if (_made == null || Printer is not { } p) return;
        if (!p.CanStartPrint) { Show(Note, $"{p.Name} is busy ({p.StatusText}). Print when it's free.", Colors2.Amber); return; }
        PrintButton.IsEnabled = false;
        UploadProgress.Visibility = Visibility.Visible;
        try
        {
            var status = new Progress<string>(s => Show(Note, s, (Brush)FindResource("TextFillColorSecondaryBrush")));
            await PrintService.StartAsync(p, _made.Gcode, status, new Progress<double>(v => UploadProgress.Value = v));
            Show(Note, $"Printing on {p.Name} (about {Minutes(_made.Minutes)}).", Colors2.Green);
        }
        catch (Exception ex)
        {
            Show(Note, $"It didn't start: {ex.Message}", Colors2.Red);
            PrintButton.IsEnabled = true;
        }
        finally { UploadProgress.Visibility = Visibility.Collapsed; }
    }

    void OpenInSlicer_Click(object sender, RoutedEventArgs e)
    {
        if (_made == null) return;
        if (!MainWindow.TryOpenInSlicer(_made.Project))   // the Slicer tab
            Show(Note, $"{SlicerProfiles.SlicerName} isn't set up on this PC.", Colors2.Red);
    }

    static string Minutes(double m) => m >= 60 ? $"{(int)(m / 60)} h {(int)(m % 60)} min" : $"{Math.Max(1, m):0} min";
    static void Show(TextBlock t, string text, Brush brush) { t.Text = text; t.Foreground = brush; }
    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
