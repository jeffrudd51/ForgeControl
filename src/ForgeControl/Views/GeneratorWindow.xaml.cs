using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using ForgeControl.Views.Makers;
using Microsoft.Win32;

namespace ForgeControl.Views;

public enum GeneratorKind { Swatch, NamePlate, Box, Photo, Lithophane, Words, Keyring, CookieCutter, Gridfinity, Drawer, QrSign, Map, Spool, Fasteners, Jar, Gear, Puzzle, Painting, Handle, ColorLithophane, ColorPhoto, Logo, NameSign, ToolTray, Vase, Hook, PhotoWall, Clicker, Ornament, Bearing, PhoneStand, Bricks, Mouthpiece, ShelfLegs, ColorCard, ToolheadAlign }

/// <summary>
/// The Tools generators: a few fields, a live picture in the spools' colors, then Make it (laid out and sliced with
/// your presets), Print, or Open in slicer to change anything first. The photo model is made by the local 3D
/// generator, so Make it can take a minute or two before the slicer starts. What a single make adds (its header, rows,
/// parts, title and note) lives in its Maker under Views/Makers; this window keeps what all makes share: printer,
/// toolheads, presets, process, preview, Make it and slicing.
/// </summary>
public partial class GeneratorWindow : Window, IMakerHost
{
    public const string DefaultProcess = MakeChoices.StandardProcess;

    readonly GeneratorKind _kind;
    readonly Maker _maker;
    readonly IList<PrinterViewModel> _printers = ((App)Application.Current).Printers;
    readonly DispatcherTimer _redraw = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly ComboBox _printer = new(), _head = new(), _preset = new(), _head2 = new(), _preset2 = new(), _process = new();
    UIElement[]? _secondRows;
    TextBlock? _presetStatus, _presetLink;
    GeneratedPrint? _made;
    bool _ready, _busy, _colourJob;

    /// <param name="picker">Set for a make opened from the phone: the window is never shown, and this gives the files it asks for.</param>
    public GeneratorWindow(GeneratorKind kind, Func<string, string?>? picker = null, PrinterViewModel? printer = null)
    {
        _picker = picker;
        InitializeComponent();
        CleanOld();
        _kind = kind;
        _maker = Maker.Create(kind, this);
        (Title, HeaderTitle.Text, HeaderNote.Text) = (_maker.WindowTitle, _maker.Heading, _maker.HeaderNote);
        _redraw.Tick += (_, _) => { _redraw.Stop(); Redraw(); };

        Row("Printer", _printer);
        if (!_maker.OwnsHeads)
        {
            Row(_maker.HeadLabel, _head);
            Row("Slicer preset", _preset);
            // Under the preset: what it still needs calibrated, with a way to the wizard.
            var presetInfo = new StackPanel { Margin = new Thickness(0, 0, 0, 8) };
            _presetStatus = new TextBlock { Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
            _presetLink = new TextBlock { Style = (Style)FindResource("Caption"), Visibility = Visibility.Collapsed };
            var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("Calibrate it"));
            link.Click += (_, _) => OpenCalibration();
            _presetLink.Inlines.Add(link);
            presetInfo.Children.Add(_presetStatus);
            presetInfo.Children.Add(_presetLink);
            Row("", presetInfo);
            if (_maker.SecondHeadLabel is { } secondHead)
            {
                var headLabel = Row(secondHead, _head2);
                var presetLabel = Row("Its preset", _preset2);
                _secondRows = new UIElement[] { headLabel, _head2, presetLabel, _preset2 };
                if (_maker.HideSecondRowsAtStart) ShowSecondRows(false);
            }
        }
        var processLabel = Row("Process", _process);
        if (_maker.OwnLayers) processLabel.Visibility = _process.Visibility = Visibility.Collapsed;
        SetupRows = Fields.RowDefinitions.Count;

        _maker.AddRows();
        _maker.ShowPicked();
        MakeButton.Content = _maker.MakeButtonText;

        foreach (var p in _printers) _printer.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
        foreach (var n in SlicerProfiles.UserNames("process"))
            _process.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(n), Tag = n });
        // The last process used for this make, else fine for a lithophane and standard for the rest.
        var last = !_maker.OwnLayers && App.Settings.ProcessPicks.TryGetValue(_kind.ToString(), out var saved) ? saved : null;
        var pick = MakeChoices.FirstProcess(_kind, _process.Items.Cast<ComboBoxItem>().Select(i => (string)i.Tag), last);
        _process.SelectedItem = _process.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == pick) ?? (_process.Items.Count > 0 ? _process.Items[0] : null);
        _process.SelectionChanged += (_, _) => RememberProcess();

        _printer.SelectionChanged += (_, _) => FillHeads();
        _head.SelectionChanged += (_, _) => { FillPreset(_head, _preset); Changed(); };
        _head2.SelectionChanged += (_, _) => { FillPreset(_head2, _preset2); Changed(); };
        foreach (var c in new[] { _preset, _preset2, _process }) c.SelectionChanged += (_, _) => Changed();
        _preset.SelectionChanged += (_, _) => ShowPresetStatus();
        // A long name that doesn't fit its box shows when you point at it.
        foreach (var c in Fields.Children.OfType<ComboBox>())
        {
            void Tip() => c.ToolTip = (c.SelectedItem as ComboBoxItem)?.Content is string { Length: > 24 } s ? s : null;
            if (c.ToolTip == null) { c.SelectionChanged += (_, _) => Tip(); Tip(); }
        }
        _ready = true;
        if (_printers.Count > 0) _printer.SelectedIndex = Math.Max(0, printer == null ? 0 : _printers.ToList().IndexOf(printer));
        else Show(Note, "Add a printer first (⚙ Settings → Printers).", Colors2.Amber);
        ShowReady();
    }

    /// <summary>What's still missing before Make it can work, or null.</summary>
    string? Blocked() =>
        Printer == null ? "Add a printer first (⚙ Settings → Printers)."
        : SlicerProfiles.Exe == null ? "ForgeControl Slicer isn't set up on this PC, so nothing can be sliced here."
        : !_maker.OwnsHeads && PresetOf(_preset) == null ? "Pick the slicer preset for the spool."
        : _maker.Missing;

    /// <summary>Make it is lit only when it can work; pointing at it says what's missing.</summary>
    void ShowReady()
    {
        var why = Blocked();
        MakeButton.IsEnabled = !_busy && why == null;
        MakeButton.ToolTip = why;
    }

    // ---- rows -------------------------------------------------------------------------------------

    /// <summary>Adds a row (a label and a control) to the form; returns the label.</summary>
    public TextBlock Row(string label, FrameworkElement control)
    {
        var r = Fields.RowDefinitions.Count;
        Fields.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var t = new TextBlock { Text = label, Style = (Style)FindResource("FieldLabel") };
        Grid.SetRow(t, r);
        control.Margin = new Thickness(0, 0, 0, 8);
        // A check box doesn't wrap plain text: a long one would run out of the form.
        if (control is CheckBox { Content: string says } box) box.Content = new TextBlock { Text = says, TextWrapping = TextWrapping.Wrap };
        Grid.SetRow(control, r);
        Grid.SetColumn(control, 1);
        Fields.Children.Add(t);
        Fields.Children.Add(control);
        return t;
    }

    void ShowSecondRows(bool on)
    {
        if (_secondRows == null) return;
        foreach (var r in _secondRows) r.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }

    // ---- the printer, toolheads and presets ---------------------------------------------------------

    PrinterViewModel? Printer => (_printer.SelectedItem as ComboBoxItem)?.Tag as PrinterViewModel;
    static int? HeadOf(ComboBox c) => c.SelectedItem is ComboBoxItem { Tag: int h } ? h : null;
    static string? PresetOf(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string;

    void FillHeads()
    {
        _head.Items.Clear();
        _head2.Items.Clear();
        if (Printer is not { } p) return;
        var heads = p.Tools.Count > 0 ? p.Tools.Count : 4;
        _head2.Items.Add(new ComboBoxItem { Content = "Same as above", Tag = null });
        for (var h = 0; h < heads; h++)
        {
            var l = FilamentCheck.LoadedFor(p, h);
            _head.Items.Add(HeadItem(h, l));
            _head2.Items.Add(HeadItem(h, l));
        }
        _head.SelectedIndex = 0;
        _head2.SelectedIndex = 0;
        _maker.AfterHeads();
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
        if (preset == _preset) ShowPresetStatus();
    }

    /// <summary>The line under the filament preset: what it still needs calibrated, and a way to the wizard.</summary>
    void ShowPresetStatus()
    {
        if (_presetStatus == null || _presetLink == null) return;
        var text = "";
        if (_preset.Items.Count == 0 && Printer != null)
        {
            _presetStatus.Text = SlicerProfiles.Exe == null ? "ForgeControl Slicer isn't set up on this PC." : "No filament presets yet. Make one in the Slicer tab.";
            _presetStatus.Visibility = Visibility.Visible;
            _presetLink.Visibility = Visibility.Collapsed;
            return;
        }
        if (PresetOf(_preset) is { Length: > 0 } preset)
        {
            try { text = MakeChoices.NotCalibratedText(CalibrationStatus.Done(preset, SlicerProfiles.Flatten("filament", preset))); }
            catch (Exception e) { Log.Warn($"Make: couldn't read the calibration of {preset}", e); }
        }
        _presetStatus.Text = text;
        _presetStatus.Visibility = _presetLink.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void OpenCalibration()
    {
        if (Printer is { } p && HeadOf(_head) is int h) CalibrationWizardPane.Open(p, h);
        else CalibrationWizardPane.Open();
    }

    /// <summary>Remembers the process this make was last cut with, so the window opens on it next time.</summary>
    void RememberProcess()
    {
        if (!_ready || PresetOf(_process) is not { Length: > 0 } name) return;
        if (App.Settings.ProcessPicks.GetValueOrDefault(_kind.ToString()) == name) return;
        App.Settings.ProcessPicks[_kind.ToString()] = name;
        App.Settings.Save();
    }

    // ---- the model and its picture --------------------------------------------------------------

    void Changed()
    {
        if (!_ready || _busy) return;
        _made = null;
        _colourJob = false;
        Drawing = true;
        PrintButton.Visibility = SlicerButton.Visibility = Visibility.Collapsed;
        MakeButton.Visibility = Visibility.Visible;
        _redraw.Stop();
        _redraw.Start();
        _maker.OnChanged();
        ShowReady();
    }

    List<Color> PartColors()
    {
        if (_maker.FilamentColors is { Count: > 0 } own) return own.ToList();
        if (_colourJob && _maker.SplitColours is { } split) return split.Select(c => Color.FromRgb(c.R, c.G, c.B)).ToList();
        Color Of(ComboBox head)
        {
            if (Printer is { } p && HeadOf(head) is int h && FilamentCheck.LoadedFor(p, h).Color is SolidColorBrush b) return b.Color;
            return Color.FromRgb(0xE0, 0x6C, 0x48);
        }
        var list = new List<Color> { Of(_head) };
        if (_maker.TwoColors) list.Add(Of(_head2));
        return list;
    }

    void Redraw() => _maker.Redraw();

    // ---- the live view: the model turns and zooms with the mouse ----------------------------------

    double _yaw, _pitch, _zoom = 1;
    Point? _drag;
    Point3D _center;
    double _extent;
    int _scene;
    readonly ModelVisual3D _lights = new(), _models = new();

    async void Show3D(IReadOnlyList<(Mesh Mesh, Color Color, double OffsetX)> parts)
    {
        var gen = ++_scene;
        try
        {
            var (models, center, extent) = await Task.Run(() => { var m = ModelPreview.Models(parts, out var c, out var e); return (m, c, e); });
            if (gen != _scene || extent <= 0) return;
            (_center, _extent) = (center, extent);
            _models.Content = models;
            if (Preview3D.Children.Count == 0) { Preview3D.Children.Add(_lights); Preview3D.Children.Add(_models); }
            UpdateCamera();
            Preview3D.Visibility = TurnHint.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Hidden;
        }
        catch (Exception ex) { Log.Warn("Generator: couldn't show the live view", ex); Hide3D(); }
    }

    void Hide3D()
    {
        _scene++;
        _drag = null;
        Preview3D.Visibility = TurnHint.Visibility = Visibility.Collapsed;
        PreviewImage.Visibility = Visibility.Visible;
    }

    void UpdateCamera()
    {
        var look = ModelPreview.Look(_yaw, _pitch);
        Preview3D.Camera = ModelPreview.Camera(_center, _extent, look, _zoom);
        _lights.Content = ModelPreview.Lights(look);
    }

    void Preview_MouseDown(object sender, MouseButtonEventArgs e)
    {
        if (Preview3D.Visibility != Visibility.Visible) return;
        if (e.ClickCount == 2) { (_yaw, _pitch, _zoom) = (0, 0, 1); UpdateCamera(); return; }
        _drag = e.GetPosition(PreviewArea);
        PreviewArea.CaptureMouse();
        PreviewArea.Cursor = Cursors.SizeAll;
    }

    void Preview_MouseMove(object sender, MouseEventArgs e)
    {
        if (_drag is not { } from) return;
        var to = e.GetPosition(PreviewArea);
        _yaw -= (to.X - from.X) * 0.5;
        _pitch = Math.Clamp(_pitch - (to.Y - from.Y) * 0.4, -58, 118);   // from straight above to straight below, no further
        _drag = to;
        UpdateCamera();
    }

    void Preview_MouseUp(object sender, MouseButtonEventArgs e)
    {
        _drag = null;
        PreviewArea.ReleaseMouseCapture();
        PreviewArea.Cursor = null;
    }

    void Preview_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Preview3D.Visibility != Visibility.Visible) return;
        _zoom = Math.Clamp(_zoom * Math.Pow(1.15, e.Delta / 120.0), 0.4, 8);
        UpdateCamera();
        e.Handled = true;
    }

    void ShowPng(byte[] png, string note)
    {
        Drew(png, note);
        if (_picker != null) return;
        if (Generators.Last is { } last && ReferenceEquals(last.Png, png) && png.Length > 0) Show3D(last.Parts);
        else Hide3D();
        if (png.Length == 0) { PreviewImage.Source = null; return; }
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = new MemoryStream(png);
        img.EndInit();
        PreviewImage.Source = img;
        PreviewNote.Text = note;
        PlaceNote();
    }

    // ---- make, print, open ----------------------------------------------------------------------

    async void Make_Click(object sender, RoutedEventArgs e)
    {
        if (Printer is not { } p || (!_maker.OwnsHeads && (HeadOf(_head) is not int || PresetOf(_preset) is not { })))
        {
            Show(Note, "Pick the printer, the toolhead and its preset.", Colors2.Amber);
            return;
        }
        _busy = true;
        MakeButton.IsEnabled = false;
        _maker.GeneratorNote = "";
        try
        {
            var status = new Progress<string>(s => Show(Note, s, (Brush)FindResource("TextFillColorSecondaryBrush")));
            List<GeneratedPart> parts;
            (_made, parts) = await MakeAsync(p, status, CancellationToken.None);
            var supports = _maker.SupportsNote(parts);
            var generatorNote = _maker.GeneratorNote.Length > 0 ? " " + _maker.GeneratorNote : "";
            var pauseNote = _made.PauseMinutes > 0 ? $" Pauses at about {Math.Max(1, Math.Round(_made.PauseMinutes)):0} min to flip." : "";
            Show(Note, $"Ready: about {Minutes(_made.Minutes)}, {_made.Grams:0.#} g of filament.{supports}{generatorNote}{pauseNote}{_made.LeftOutNote}", _made.LeftOut.Count > 0 ? Colors2.Amber : Colors2.Green);
            MakeButton.Visibility = Visibility.Collapsed;
            PrintButton.Content = _colourJob ? "Choose spools and print…" : $"Print on {p.Name}";
            if (_colourJob) ShowPng(Generators.Preview(parts, PartColors()), "The color parts, in the picture's colors");
            PrintButton.Visibility = SlicerButton.Visibility = Visibility.Visible;
            PrintButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Generator ({_kind}): couldn't make it", ex);
            Show(Note, PlainError.Text(ex), Colors2.Red);
        }
        finally
        {
            _busy = false;
            ShowReady();
            Busy(false);
        }
    }

    /// <summary>Builds the parts and slices them with the filaments picked. Throws, in plain words, when something doesn't fit.</summary>
    async Task<(GeneratedPrint Made, List<GeneratedPart> Parts)> MakeAsync(PrinterViewModel p, IProgress<string> status, CancellationToken ct)
    {
        GeneratedPrint made;
        var flip = _maker.FlipWanted;
        var parts = flip ? new List<GeneratedPart>() : await _maker.PartsToSliceAsync();
        var own = _maker.SliceFilaments();
        var head = HeadOf(_head) ?? 0;
        var preset = PresetOf(_preset) ?? (own is { Count: > 0 } ? own[0].Preset : "");
        var fils = new List<string> { preset };
        var heads = new List<int> { head };
        List<string>? colourHex = null;
        _colourJob = _maker.ColourPartsJob;
        if (own is { Count: > 0 })
        {
            fils = own.Select(x => x.Preset).ToList();
            heads = own.Select(x => x.Head).ToList();
        }
        else if (flip)
        {
            if (PresetOf(_preset2) is not { Length: > 0 } wordsPreset || HeadOf(_head2) is not int wordsHead || wordsHead == head)
                throw new InvalidOperationException("Pick another toolhead and its preset for the words (for the flip).");
            fils.Add(wordsPreset);
            heads.Add(wordsHead);
        }
        else if (_colourJob)
        {
            // S16: one filament per colour, shown in the picture's colour, like a downloaded multi-colour project.
            // Nothing has to be loaded yet: Print opens the print window, where the spools are matched to the colours,
            // and in the slicer any part can go on any filament (or one filament, to paint by hand).
            var split = _maker.SplitColours!;
            fils = Enumerable.Repeat(preset, split.Count).ToList();
            heads = Enumerable.Range(0, split.Count).ToList();
            colourHex = split.Select(c => c.Hex).ToList();
        }
        else if (_maker.TwoColors)
        {
            fils.Add(PresetOf(_preset2) ?? throw new InvalidOperationException("Pick the preset for the second color."));
            heads.Add(HeadOf(_head2)!.Value);
        }
        if (!_colourJob)
            foreach (var (h, f) in heads.Zip(fils))
            {
                var l = FilamentCheck.LoadedFor(p, h);
                if (l.Empty) throw new InvalidOperationException($"T{h} has no filament loaded.");
                if (ProjectConverter.MaterialOf(l.Type) != ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(f)))
                    throw new InvalidOperationException($"T{h} has {l.Type} loaded, but {SlicerProfiles.Pretty(f)} is {SlicerProfiles.FilamentType(f)}.");
            }
        // The phone shows the sliced plate in the spools' colors.
        if (_picker != null && PartColors() is { } shown && shown.Count >= fils.Count) colourHex ??= shown.Take(fils.Count).Select(c => $"#{c.R:X2}{c.G:X2}{c.B:X2}").ToList();
        var tweak = _maker.ProcessTweak;
        var title = _maker.TitleFor();
        if (flip)
        {
            made = await _maker.MakeFlipAsync(title, Calibration.MachineFor(p), PresetOf(_process) ?? DefaultProcess, fils, heads,
                NozzleSetup.Of(p), status, PartColors(), colourHex);
        }
        else
        {
            made = await Generators.SliceAsync(title, parts, Calibration.MachineFor(p), PresetOf(_process) ?? DefaultProcess, fils, heads,
                                                p.Tools.Count, tweak, status, ct, PartColors(), colourHex, NozzleSetup.Of(p), afterJoin: _maker.AfterJoin, screen: _maker.ScreenPicture());
        }
        return (made, parts);
    }

    // ---- a make opened from the phone: this window is never shown (PhoneMaker reads and sets its rows) --------

    readonly Func<string, string?>? _picker;
    internal Grid Rows => Fields;
    /// <summary>The first rows are the printer, filament and process; the rest are the make's own.</summary>
    internal int SetupRows { get; }
    internal string About => _maker.HeaderNote;
    internal string? Missing => Blocked();
    internal byte[]? PicturePng { get; private set; }
    internal int PictureRev { get; private set; }
    internal string PictureNote { get; private set; } = "";
    internal string Warning { get; private set; } = "";
    internal string WorkStatus { get; private set; } = "";
    /// <summary>A change was made and its picture isn't there yet, or a map is being fetched.</summary>
    internal bool Drawing { get => _drawing || Working; private set => _drawing = value; }
    bool _drawing;
    bool Working { get; set; }
    internal bool Slicing => _busy;
    internal string MakeTitle => _maker.TitleFor();
    internal string PrinterName => Printer?.Name ?? "";
    internal string ProcessName => PresetOf(_process) ?? DefaultProcess;

    void Drew(byte[]? png, string note)
    {
        PicturePng = png is { Length: > 0 } ? png : null;
        PictureNote = note;
        PictureRev++;
        Drawing = false;
    }

    internal async Task<GeneratedPrint> MakeForPhoneAsync(IProgress<string> status, CancellationToken ct)
    {
        _busy = true;
        _maker.GeneratorNote = "";
        try { return (await MakeAsync(Printer ?? throw new InvalidOperationException("Pick a printer."), status, ct)).Made; }
        finally { _busy = false; ShowReady(); }
    }

    void Busy(bool on)
    {
        UploadProgress.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UploadProgress.IsIndeterminate = on;
        if (!on) UploadProgress.Value = 0;
    }

    /// <summary>Each version keeps a picture and a model; they are kept a month, so the folder does not grow for ever.</summary>
    static void CleanOld()
    {
        var dir = Path.Combine(AppSettings.LocalFolder, "make");
        if (!Directory.Exists(dir)) return;
        foreach (var f in Directory.EnumerateFiles(dir).ToList())
            try { if (File.GetLastWriteTime(f) < DateTime.Now.AddDays(-30)) File.Delete(f); }
            catch (Exception e) { Log.Warn($"Couldn't remove the old make file {f}", e); }
    }

    async void Print_Click(object sender, RoutedEventArgs e)
    {
        if (_made == null || Printer is not { } p) return;
        if (_colourJob) { await PrintColourPartsAsync(_made); return; }
        if (!p.CanStartPrint) { Show(Note, $"{p.Name} is busy ({p.StatusText}). Print when it's free.", Colors2.Amber); return; }
        PrintButton.IsEnabled = false;
        UploadProgress.IsIndeterminate = false;
        UploadProgress.Visibility = Visibility.Visible;
        try
        {
            var status = new Progress<string>(s => Show(Note, s, (Brush)FindResource("TextFillColorSecondaryBrush")));
            await PrintService.StartAsync(p, _made.Gcode, status, new Progress<double>(v => UploadProgress.Value = v));
            Log.Info($"Make: {_made.Title} started on {p.Name}; closing the make windows and showing the Printers tab");
            // It's printing: the make windows have done their job, and the printer's card is where to watch it.
            CloseMakeWindows();
            (Application.Current.MainWindow as MainWindow)?.ShowPrinters();
            return;
        }
        catch (Exception ex)
        {
            Show(Note, $"It didn't start: {PlainError.Text(ex)}", Colors2.Red);
            PrintButton.IsEnabled = true;
        }
        finally { UploadProgress.Visibility = Visibility.Collapsed; }
    }

    /// <summary>
    /// Colour parts print the way a downloaded multi-colour project does: the plate goes into the Library, and the print
    /// window shows each colour with the spools loaded, so the user picks (or loads) a spool per colour.
    /// </summary>
    async Task PrintColourPartsAsync(GeneratedPrint made)
    {
        var root = App.Settings.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            Show(Note, "Color parts go into your Library first, so you can pick a spool for each color. Choose a Library folder in the Library tab, then click again.", Colors2.Amber);
            return;
        }
        PrintButton.IsEnabled = false;
        try
        {
            var plates = await Task.Run(() => PlateImporter.Read([made.Gcode]));
            if (plates.Count == 0) throw new InvalidOperationException("the sliced plate couldn't be read");
            var name = NameCleaner.Clean(made.Title);
            if (ProjectStore.SafeName(name).Length == 0) name = "Color parts";
            var project = await Task.Run(() => ProjectStore.CreateFromPlates(root, name, plates, [made.Project],
                "Made in Photo to model as color parts: each color is its own part, joined with pegs."));
            Log.Info($"Make: color parts of {made.Title} into the Library as {project.FolderName}, opening the print window");
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            // The print window takes over (owned by the main window, so closing this one leaves it open).
            ((App)Application.Current).OpenPlatePrint(Application.Current.MainWindow ?? this, project, 0);
            CloseMakeWindows();
            return;
        }
        catch (Exception ex)
        {
            Log.Warn("Make: color parts couldn't go to the print window", ex);
            Show(Note, $"Couldn't get it ready to print: {PlainError.Text(ex)}", Colors2.Red);
        }
        finally { PrintButton.IsEnabled = true; }
    }

    void OpenInSlicer_Click(object sender, RoutedEventArgs e)
    {
        if (_made == null) return;
        if (!MainWindow.TryOpenInSlicer(_made.Project))   // the Slicer tab
        {
            Show(Note, $"{SlicerProfiles.SlicerName} isn't set up on this PC.", Colors2.Red);
            return;
        }
        // The make is in the Slicer tab now, to change and print from there: the make windows would only sit over it.
        Log.Info($"Make: {_made.Title} opened in the Slicer tab; closing the make windows");
        CloseMakeWindows();
    }

    /// <summary>Closes this make window and the Make something picker, if it's open: their work is done.</summary>
    void CloseMakeWindows()
    {
        foreach (var w in Application.Current.Windows.OfType<MakeWindow>().ToList()) w.Close();
        Close();
    }

    static string Minutes(double m) => m >= 60 ? $"{(int)(m / 60)} h {(int)(m % 60)} min" : $"{Math.Max(1, m):0} min";
    static void Show(TextBlock t, string text, Brush brush) { t.Text = text; t.Foreground = brush; }
    void Close_Click(object sender, RoutedEventArgs e) => Close();

    // ---- IMakerHost: what a maker uses from the window -------------------------------------------

    PrinterViewModel? IMakerHost.Printer => Printer;
    int? IMakerHost.Head => HeadOf(_head);
    int? IMakerHost.SecondHead => HeadOf(_head2);
    string? IMakerHost.Preset => PresetOf(_preset);
    string? IMakerHost.Preset2 => PresetOf(_preset2);
    bool IMakerHost.Busy => _busy;
    bool IMakerHost.Ready => _ready;
    Brush IMakerHost.Brush(string key) => (Brush)FindResource(key);
    Style? IMakerHost.Caption => (Style)FindResource("Caption");
    void IMakerHost.Changed() => Changed();
    void IMakerHost.ShowSecondRows(bool on) => ShowSecondRows(on);
    void IMakerHost.ShowPng(byte[] png, string note) => ShowPng(png, note);
    void IMakerHost.ShowNoPicture(string note) { Drew(null, note); Hide3D(); PreviewImage.Source = null; PreviewNote.Text = note; PlaceNote(); }
    void IMakerHost.ShowNote(string text)
    {
        Warning = text;
        if (text.Length > 0) { WorkStatus = ""; Drawing = false; }
        // Nothing to look at yet: say what's needed where the picture will be.
        if (text.Length > 0 && PreviewImage.Source == null && Preview3D.Visibility != Visibility.Visible)
        {
            PreviewNote.Text = text;
            text = "";
        }
        PlaceNote();
        Show(Note, text, Colors2.Amber);
    }

    /// <summary>The line has its own place under the picture, and sits in the middle while there is no picture.</summary>
    void PlaceNote()
    {
        var empty = PreviewImage.Source == null && Preview3D.Visibility != Visibility.Visible;
        Grid.SetRow(PreviewNote, empty ? 0 : 1);
        PreviewNote.VerticalAlignment = empty ? VerticalAlignment.Center : VerticalAlignment.Bottom;
    }
    void IMakerHost.ShowStatus(string text) => Show(Note, WorkStatus = text, (Brush)FindResource("TextFillColorSecondaryBrush"));
    void IMakerHost.ShowView(FrameworkElement? view)
    {
        if (_picker != null) return;   // the phone shows pictures only
        if (_view != null) PreviewArea.Children.Remove(_view);
        if ((_view = view) != null) PreviewArea.Children.Add(_view);
    }
    FrameworkElement? _view;
    void IMakerHost.SetBusy(bool on) { Working = on; if (!on) WorkStatus = ""; Busy(on); }
    List<Color> IMakerHost.PartColors() => PartColors();

    string? IMakerHost.ShowPhoto(string file, string note)
    {
        try { Drew(_picker == null ? null : File.ReadAllBytes(file), note); } catch (IOException) { }
        Hide3D();
        PreviewImage.Source = null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.UriSource = new Uri(file);
            img.EndInit();
            PreviewImage.Source = img;
            PreviewNote.Text = note;
            PlaceNote();
            return null;
        }
        catch (Exception ex) { return PlainError.Text(ex); }
    }

    IReadOnlyList<int> IMakerHost.OtherHeads(int? except) =>
        _head2.Items.Cast<ComboBoxItem>().Where(i => i.Tag is int h && h != except).Select(i => (int)i.Tag!).ToList();

    void IMakerHost.SelectSecondHead(int head) =>
        _head2.SelectedItem = _head2.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is int h && h == head) ?? _head2.SelectedItem;

    string? IMakerHost.PickFile(string title, string filter)
    {
        if (_picker != null) return _picker(filter);
        var dlg = new OpenFileDialog { Title = title, Filter = filter };
        return dlg.ShowDialog(this) == true ? dlg.FileName : null;
    }
}
