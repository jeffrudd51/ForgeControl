using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using Microsoft.Win32;

namespace ForgeControl.Views;

public enum GeneratorKind { Swatch, NamePlate, Box, Photo, Lithophane, Words, Keyring, CookieCutter }

/// <summary>
/// The Tools generators: a few fields, a live picture in the spools' colors, then Make it (laid out and sliced with
/// your presets), Print, or Open in slicer to change anything first. The photo model is made by the local 3D
/// generator, so Make it can take a minute or two before the slicer starts.
/// </summary>
public partial class GeneratorWindow : Window
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] Fonts = { "Segoe UI", "Bahnschrift", "Arial", "Arial Black", "Georgia", "Impact", "Consolas", "Comic Sans MS" };
    const string DefaultProcess = MakeChoices.StandardProcess;

    readonly GeneratorKind _kind;
    readonly IList<PrinterViewModel> _printers = ((App)Application.Current).Printers;
    readonly DispatcherTimer _redraw = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly ComboBox _printer = new(), _head = new(), _preset = new(), _head2 = new(), _preset2 = new(), _process = new(), _font = new();
    readonly ComboBox _detail = new(), _place = new(), _shape = new(), _version = new();
    readonly Dictionary<string, Slider> _num = new();
    readonly TextBox _line1 = new(), _line2 = new(), _label = new(), _change = new();
    readonly CheckBox _border = new() { Content = "Raised border", IsChecked = true };
    readonly CheckBox _hinged = new() { Content = "Hinged (a filament pin)" };
    readonly CheckBox _frame = new() { Content = "A 4 mm frame around it", IsChecked = true };
    readonly CheckBox _lying = new() { Content = "Lay flat (can't fall over; the picture shows its steps)" };
    readonly CheckBox _separate = new() { Content = "Words in their own colour", ToolTip = "Make the words a part of their own on filament 2, so they print in the second head's colour." };
    readonly CheckBox _flip = new()
    {
        Content = "Print it upright, then flip it for the words",
        ToolTip = "Print the model on plate 1, pause, turn it onto its back between two printed stops, and print the words on top on plate 2.",
    };
    TextBlock? _flipNote;
    UIElement? _flipRow, _flipNoteRow;
    readonly List<UIElement> _secondColourRows = new();
    readonly TextBlock _photoName = new(), _modelName = new();
    readonly TextBlock _backName = new(), _leftName = new(), _rightName = new();
    readonly CheckBox _stand = new() { Content = "On a stand (a plate with a peg in each foot)", IsChecked = true };
    readonly CheckBox _colourParts = new()
    {
        Content = "Print in colour parts",
        ToolTip = "Each colour in the picture becomes its own part, in that colour, and pegs join them. You choose which spool prints which colour when you print.",
    };
    bool _colourJob;   // the last Make was colour parts: Print picks the spools, as for a downloaded project
    readonly ComboBox _colours = new();
    List<PictureColors.Rgb> _splitColours = new();
    readonly ComboBox _standShape = new();
    readonly TextBox _standName = new();
    TextBlock? _presetStatus, _presetLink, _sizeNote;
    string? _sizedPhoto;
    int _photoW, _photoH;
    readonly Slider _strength = new() { Minimum = 20, Maximum = 80, Value = 45, TickFrequency = 5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
    readonly List<Version> _versions = new();
    string? _photo, _modelPath, _loadedFrom;
    string? _backPhoto, _leftPhoto, _rightPhoto;
    /// <summary>What the generator said about a fallback, for the "Ready" line.</summary>
    string _generatorNote = "";
    Mesh? _loaded;
    double _loadedHeight;
    (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) _loadedBounds;
    GeneratedPrint? _made;
    bool _ready, _busy;

    sealed record Version(string Label, string Stl, string Photo);

    public GeneratorWindow(GeneratorKind kind)
    {
        InitializeComponent();
        CleanOld();
        _kind = kind;
        (Title, HeaderTitle.Text, HeaderNote.Text) = kind switch
        {
            GeneratorKind.Swatch => ("Filament swatch", "Filament swatch",
                "An 80 × 40 mm card printed with this spool and its preset: its name and settings raised on top, the top ironed at its " +
                "own ironing flow, and steps from 0.4 to 2 mm along the bottom to show how see-through it is."),
            GeneratorKind.NamePlate => ("Name plate", "Name plate", "A plate with raised letters, in one color or with the letters in a second."),
            GeneratorKind.Box => ("Box with lid", "Box with lid",
                "A box sized by the inside, with a lid that drops in or swings on a hinge, and an optional label on its front. " +
                "For the hinge, push a piece of 1.75 mm filament through the knuckles as the pin, and trim it."),
            GeneratorKind.Photo => ("Photo to model", "Photo to model",
                "Take one picture of a toy, a broken part or a drawing and turn it into a model to print. This PC's graphics card, " +
                "or the server picked in Settings → Claude → 3D generator, does this; a plain background and one object in the picture " +
                "work best. With the server, back, left and right pictures make a better model. A change makes a new version and keeps the old one."),
            GeneratorKind.Lithophane => ("Lithophane", "Lithophane",
                "A photo as a thin panel: thick where the photo is dark, thin where it is light, so the picture shows when light " +
                "shines through it. It stands on the bed, with feet at the bottom, and prints in one color."),
            GeneratorKind.Words => ("Words on a model", "Words on a model",
                "Load an STL and put raised words on its top or its front. The model is scaled to the size you pick and stands on " +
                "the bed. A name, a date or a serial number takes a minute; no second color is used."),
            GeneratorKind.Keyring => ("Keyring", "Keyring",
                "A rounded tag with raised words and a loop at the top, printed as one piece. The loop takes a split ring."),
            GeneratorKind.CookieCutter => ("Cookie cutter", "Cookie cutter",
                "A closed cutter with a lip to press, in a round, heart or star shape. A name on a tab outside the cutting line is " +
                "raised on top, clear of the dough."),
            _ => ("", "", ""),
        };
        _redraw.Tick += (_, _) => { _redraw.Stop(); Redraw(); };

        Row("Printer", _printer);
        Row(kind switch { GeneratorKind.NamePlate => "Plate from", GeneratorKind.Box => "Box from", GeneratorKind.Swatch => "Toolhead", _ => "Print from" }, _head);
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
            case GeneratorKind.Photo:
            {
                var row = FileRow(_photoName, "No photo yet", PickPhoto);
                Row("Photo", row);
                Num("Model height", "height", 60, 20, 250);
                Row("Back picture (optional)", FileRow(_backName, "None", () => PickView("back")));
                Row("Left picture (optional)", FileRow(_leftName, "None", () => PickView("left")));
                Row("Right picture (optional)", FileRow(_rightName, "None", () => PickView("right")));
                Row("", new TextBlock
                {
                    Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap,
                    Text = "The back, left and right pictures need the server. With the front picture, they make a better model.",
                });
                _detail.Items.Add(new ComboBoxItem { Content = "More detail (slower)", Tag = true });
                _detail.Items.Add(new ComboBoxItem { Content = "Normal (faster)", Tag = false });
                _detail.SelectedIndex = 0;
                Row("Detail", _detail);
                // One colour per toolhead (the U1 has four).
                for (var n = 2; n <= 4; n++) _colours.Items.Add(new ComboBoxItem { Content = n.ToString(Inv), Tag = n });
                _colours.SelectedIndex = 2;   // 4 colours
                _colourParts.Checked += (_, _) =>
                {
                    // S16 (a): from 100 mm every join takes a peg, so colour parts start at that height.
                    if (_num.TryGetValue("height", out var hs) && hs.Value < 100) hs.Value = 100;
                    Changed();
                };
                Row("Colour parts", _colourParts);
                Row("Most colours", _colours);
                Num("Smallest part", "smallest", 4, 2, 10, 1);
                _version.Items.Add(new ComboBoxItem { Content = "New model", Tag = null });
                _version.SelectedIndex = 0;
                Row("Version", _version);
                _change.ToolTip = "Name the whole thing: for example, a fox toy with bigger ears";
                Row("Change it (optional)", _change);
                var pct = new TextBlock { Text = "45%", Width = 48, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
                _strength.ValueChanged += (_, _) => pct.Text = $"{_strength.Value:0}%";
                var srow = new DockPanel();
                DockPanel.SetDock(pct, Dock.Right);
                srow.Children.Add(pct);
                srow.Children.Add(_strength);
                Row("How much may change", srow);
                Row("", _stand);
                _standShape.Items.Add(new ComboBoxItem { Content = "Oval", Tag = "oval" });
                _standShape.Items.Add(new ComboBoxItem { Content = "Round", Tag = "round" });
                _standShape.Items.Add(new ComboBoxItem { Content = "Rounded rectangle", Tag = "rounded" });
                _standShape.SelectedIndex = 0;
                Row("Stand shape", _standShape);
                _standName.ToolTip = "A name for the front of the stand, for example Fox";
                Row("Name on the stand (optional)", _standName);
                break;
            }
            case GeneratorKind.Lithophane:
                Row("Photo", FileRow(_photoName, "No photo yet", PickPhoto));
                Num("Width", "width", 120, 40, 220);
                Num("Thin side", "min", 0.8, 0.6, 2, 0.2, "0.0");
                Num("Thick side", "max", 3, 1.6, 6, 0.2, "0.0");
                Row("", _frame);
                Row("", _lying);
                _sizeNote = new TextBlock
                {
                    Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap,
                    Foreground = Colors2.Amber, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed,
                };
                Row("", _sizeNote);
                break;
            case GeneratorKind.Words:
                Row("Model", FileRow(_modelName, "No model yet", PickModel));
                _line1.Text = "Your words";
                Row("Words", _line1);
                FontRow();
                Num("Letter height", "cap", 10, 4, 40);
                _place.Items.Add(new ComboBoxItem { Content = "On the top", Tag = false });
                _place.Items.Add(new ComboBoxItem { Content = "On the front", Tag = true });
                _place.SelectedIndex = 0;
                Row("Where", _place);
                _flipNote = new TextBlock
                {
                    Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap,
                    Text = "The print pauses after the model. Lay it on its back between the two stops and press Resume. One head swap instead of one per layer.",
                };
                _flipRow = Row("", _flip);
                _flipNoteRow = Row("", _flipNote);
                _flipRow.Visibility = _flipNoteRow.Visibility = Visibility.Collapsed;
                Num("Stands out", "proud", 1, 0.4, 3, 0.2, "0.0");
                Num("Model height", "size", 60, 10, 250);
                Row("", _separate);
                var wordsHeadLabel = Row("Words from", _head2);
                var wordsPresetLabel = Row("Its preset", _preset2);
                _secondColourRows.Add(wordsHeadLabel);
                _secondColourRows.Add(_head2);
                _secondColourRows.Add(wordsPresetLabel);
                _secondColourRows.Add(_preset2);
                foreach (var secondRow in _secondColourRows) secondRow.Visibility = Visibility.Collapsed;
                break;
            case GeneratorKind.Keyring:
                _line1.Text = "Keys";
                Row("Words", _line1);
                FontRow();
                Num("Letter height", "cap", 10, 4, 18);
                break;
            case GeneratorKind.CookieCutter:
                _shape.Items.Add(new ComboBoxItem { Content = "Round", Tag = "round" });
                _shape.Items.Add(new ComboBoxItem { Content = "Heart", Tag = "heart" });
                _shape.Items.Add(new ComboBoxItem { Content = "Star", Tag = "star" });
                _shape.SelectedIndex = 0;
                Row("Shape", _shape);
                Num("Width", "width", 80, 40, 160);
                Num("Wall", "wall", 1.2, 0.8, 2.4, 0.2, "0.0");
                Num("Height", "height", 20, 10, 30);
                _line2.Text = "";
                Row("Name (optional)", _line2);
                FontRow();
                break;
        }

        MakeButton.Content = kind == GeneratorKind.Photo ? "Make the model" : "Make it";

        foreach (var p in _printers) _printer.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p });
        foreach (var n in SlicerProfiles.UserNames("process"))
            _process.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(n), Tag = n });
        // The last process used for this make, else fine for a lithophane and standard for the rest.
        var last = App.Settings.ProcessPicks.TryGetValue(_kind.ToString(), out var saved) ? saved : null;
        var pick = MakeChoices.FirstProcess(_kind, _process.Items.Cast<ComboBoxItem>().Select(i => (string)i.Tag), last);
        _process.SelectedItem = _process.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (string)i.Tag == pick) ?? (_process.Items.Count > 0 ? _process.Items[0] : null);
        _process.SelectionChanged += (_, _) => RememberProcess();

        _printer.SelectionChanged += (_, _) => FillHeads();
        _head.SelectionChanged += (_, _) => { FillPreset(_head, _preset); Changed(); };
        _head2.SelectionChanged += (_, _) => { FillPreset(_head2, _preset2); Changed(); };
        foreach (var c in new[] { _preset, _preset2, _process, _font, _detail, _place, _shape, _standShape }) c.SelectionChanged += (_, _) => Changed();
        foreach (var t in new[] { _line1, _line2, _label, _change, _standName }) t.TextChanged += (_, _) => Changed();
        foreach (var c in new[] { _border, _hinged, _frame, _lying, _stand }) c.Click += (_, _) => Changed();
        _separate.Click += (_, _) =>
        {
            if (_separate.IsChecked == true && HeadOf(_head2) is null)
            {
                var other = _head2.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is int h && h != HeadOf(_head));
                if (other != null) _head2.SelectedItem = other;
            }
            ShowSeparateColourRows();
            Changed();
        };
        _flip.Click += (_, _) =>
        {
            EnsureFlipWordsHead();
            ShowSeparateColourRows();
            Changed();
        };
        _place.SelectionChanged += (_, _) =>
        {
            if (!FrontPicked && _flip.IsChecked == true) _flip.IsChecked = false;
            ShowFlipRows();
            EnsureFlipWordsHead();
            ShowSeparateColourRows();
        };
        _preset.SelectionChanged += (_, _) => ShowPresetStatus();
        _version.SelectionChanged += (_, _) => { if (!_busy) Changed(); };
        if (kind == GeneratorKind.Photo)
        {
            // A new height or detail asks for a new model, not another slice of the one picked in Version.
            _num["height"].ValueChanged += (_, _) => NewVersion();
            _detail.SelectionChanged += (_, _) => NewVersion();
        }
        _ready = true;
        if (_printers.Count > 0) _printer.SelectedIndex = 0;
        else Show(Note, "Add a printer first (⚙ Settings → Printers).", Colors2.Amber);
    }

    // ---- fields ---------------------------------------------------------------------------------

    TextBlock Row(string label, FrameworkElement control)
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
        return t;
    }

    bool FrontPicked => _kind == GeneratorKind.Words && (_place.SelectedItem as ComboBoxItem)?.Tag is true;
    bool FlipWanted => _kind == GeneratorKind.Words && FrontPicked && _flip.IsChecked == true;

    void ShowFlipRows()
    {
        if (_kind != GeneratorKind.Words || _flipRow == null || _flipNoteRow == null) return;
        var front = FrontPicked;
        _flipRow.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        _flipNoteRow.Visibility = front && _flip.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>When the flip is ticked, pick another toolhead for the words, a smaller nozzle first.</summary>
    void EnsureFlipWordsHead()
    {
        if (!FlipWanted) return;
        var modelHead = HeadOf(_head);
        if (HeadOf(_head2) is int cur && cur != modelHead) return;
        var p = Printer;
        var other = _head2.Items.Cast<ComboBoxItem>().Where(i => i.Tag is int h && h != modelHead)
            .OrderBy(i =>
            {
                var h = (int)i.Tag!;
                var n = p != null && h < p.Tools.Count ? p.Tools[h].Nozzle : null;
                var mn = p != null && modelHead is int mh && mh < p.Tools.Count ? p.Tools[mh].Nozzle : null;
                return n != null && mn != null && n.Size < mn.Size - 1e-6 ? 0 : 1;
            })
            .ThenBy(i => (int)i.Tag!).FirstOrDefault();
        if (other != null) _head2.SelectedItem = other;
    }

    void ShowSeparateColourRows()
    {
        var show = _kind == GeneratorKind.Words && (_separate.IsChecked == true || FlipWanted);
        foreach (var row in _secondColourRows) row.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>A button that picks a file, and the name of the file picked.</summary>
    DockPanel FileRow(TextBlock name, string empty, Action pick)
    {
        name.Text = empty;
        name.VerticalAlignment = VerticalAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Margin = new Thickness(8, 0, 0, 0);
        name.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        var button = new Button { Content = "Choose…", Padding = new Thickness(12, 3, 12, 3), MinWidth = 78 };
        button.Click += (_, _) => pick();
        var row = new DockPanel();
        DockPanel.SetDock(button, Dock.Left);
        row.Children.Add(button);
        row.Children.Add(name);
        return row;
    }

    void PickPhoto()
    {
        var dlg = new OpenFileDialog { Title = "A photo to make", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        _photo = dlg.FileName;
        _photoName.Text = Path.GetFileName(dlg.FileName);
        _photoName.Foreground = (Brush)FindResource("TextFillColorPrimaryBrush");
        // The other views belong to the old photo, not this one.
        _backPhoto = _leftPhoto = _rightPhoto = null;
        foreach (var name in new[] { _backName, _leftName, _rightName })
        {
            name.Text = "None";
            name.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        }
        // Another photo is another thing: the old versions do not belong to it.
        _versions.Clear();
        _version.Items.Clear();
        _version.Items.Add(new ComboBoxItem { Content = "New model", Tag = null });
        _version.SelectedIndex = 0;
        Changed();
    }

    /// <summary>An optional view of the same thing, for the server's model that takes several pictures.</summary>
    void PickView(string view)
    {
        var dlg = new OpenFileDialog { Title = $"The {view} picture", Filter = "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        var name = view switch { "back" => _backName, "left" => _leftName, _ => _rightName };
        switch (view)
        {
            case "back": _backPhoto = dlg.FileName; break;
            case "left": _leftPhoto = dlg.FileName; break;
            default: _rightPhoto = dlg.FileName; break;
        }
        name.Text = Path.GetFileName(dlg.FileName);
        name.Foreground = (Brush)FindResource("TextFillColorPrimaryBrush");
        Changed();
    }

    void PickModel()
    {
        var dlg = new OpenFileDialog { Title = "A model to put words on", Filter = "Models|*.stl|All files|*.*" };
        if (dlg.ShowDialog(this) != true) return;
        _modelPath = dlg.FileName;
        _loaded = null;
        _modelName.Text = Path.GetFileName(dlg.FileName);
        _modelName.Foreground = (Brush)FindResource("TextFillColorPrimaryBrush");
        Changed();
    }

    void FontRow()
    {
        foreach (var f in Fonts) _font.Items.Add(new ComboBoxItem { Content = f, Tag = f, FontFamily = new FontFamily(f) });
        _font.SelectedIndex = 0;
        Row("Font", _font);
    }

    /// <summary>A size as a slider, with its value beside it.</summary>
    void Num(string label, string key, double value, double min, double max, double step = 1, string fmt = "0")
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = step, IsSnapToTickEnabled = true,
                             SmallChange = step, LargeChange = step * 5, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(s, label);
        var shown = new TextBlock { Text = $"{value.ToString(fmt, Inv)} mm", Width = 56, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        s.ValueChanged += (_, _) => { shown.Text = $"{s.Value.ToString(fmt, Inv)} mm"; Changed(); };
        var row = new DockPanel();
        DockPanel.SetDock(shown, Dock.Right);
        row.Children.Add(shown);
        row.Children.Add(s);
        _num[key] = s;
        Row(label, row);
    }

    double N(string key) => _num[key].Value;

    /// <summary>Pick "New model" in the Version list, without clearing anything else.</summary>
    void NewVersion()
    {
        if (!_ready || _busy || _version.Items.Count == 0 || _version.SelectedIndex == 0) return;
        _version.SelectedIndex = 0;
    }

    PrinterViewModel? Printer => (_printer.SelectedItem as ComboBoxItem)?.Tag as PrinterViewModel;
    static int? HeadOf(ComboBox c) => c.SelectedItem is ComboBoxItem { Tag: int h } ? h : null;
    static string? PresetOf(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string;
    bool TwoColors => _kind switch
    {
        GeneratorKind.NamePlate or GeneratorKind.Box => HeadOf(_head2) is int h2 && h2 != HeadOf(_head),
        GeneratorKind.Words => (_separate.IsChecked == true || FlipWanted) && HeadOf(_head2) is int hw && hw != HeadOf(_head),
        _ => false,
    };
    Version? PickedVersion => (_version.SelectedItem as ComboBoxItem)?.Tag as Version;
    bool HighDetail => (_detail.SelectedItem as ComboBoxItem)?.Tag is not false;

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
        if (_kind == GeneratorKind.Words && (_separate.IsChecked == true || FlipWanted))
        {
            EnsureFlipWordsHead();
            if (HeadOf(_head2) is null || HeadOf(_head2) == HeadOf(_head))
                _head2.SelectedItem = _head2.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag is int h && h != HeadOf(_head)) ?? _head2.SelectedItem;
        }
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

    /// <summary>A panel over 100 mm tall can tip over: say so, and offer laying it flat.</summary>
    void ShowSizeNote()
    {
        if (_sizeNote == null) return;
        var text = "";
        if (_kind == GeneratorKind.Lithophane && _lying.IsChecked != true && _photo is { Length: > 0 } photo && File.Exists(photo))
        {
            SizeOf(photo);
            var h = MakeChoices.PanelHeight(N("width"), _photoW, _photoH);
            if (h > 100) text = $"About {h:0} mm tall: a tall panel can tip over. Use a smaller width, or tick Lay flat.";
        }
        _sizeNote.Text = text;
        _sizeNote.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>The photo's pixel size, read once per photo.</summary>
    void SizeOf(string photo)
    {
        if (_sizedPhoto == photo) return;
        _sizedPhoto = photo;
        try
        {
            var frame = BitmapDecoder.Create(new Uri(photo), BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames[0];
            (_photoW, _photoH) = (frame.PixelWidth, frame.PixelHeight);
        }
        catch (Exception e)
        {
            Log.Warn($"Make: couldn't read the size of {Path.GetFileName(photo)}", e);
            _photoW = _photoH = 0;
        }
    }

    // ---- the model and its picture --------------------------------------------------------------

    void Changed()
    {
        if (!_ready || _busy) return;
        _made = null;
        _colourJob = false;
        PrintButton.Visibility = SlicerButton.Visibility = Visibility.Collapsed;
        MakeButton.Visibility = Visibility.Visible;
        _redraw.Stop();
        _redraw.Start();
        ShowFlipRows();
        ShowSizeNote();
    }

    string FontName => (_font.SelectedItem as ComboBoxItem)?.Tag as string ?? "Segoe UI";
    string ShapeName => (_shape.SelectedItem as ComboBoxItem)?.Tag as string ?? "round";

    List<GeneratedPart> Parts() => _kind switch
    {
        GeneratorKind.Swatch => Generators.Swatch(PresetOf(_preset) ?? throw new InvalidOperationException("Pick the spool's slicer preset.")).Parts,
        GeneratorKind.NamePlate => _line1.Text.Trim().Length == 0 && _line2.Text.Trim().Length == 0
            ? throw new InvalidOperationException("Type the text for the plate.")
            : Generators.NamePlate(_line1.Text.Trim().Length > 0 ? _line1.Text.Trim() : _line2.Text.Trim(), _line1.Text.Trim().Length > 0 ? _line2.Text.Trim() : "",
                                   FontName, N("cap"), _border.IsChecked == true, TwoColors),
        GeneratorKind.Box => Generators.Box(N("w"), N("d"), N("h"), _label.Text.Trim(), FontName, TwoColors, _hinged.IsChecked == true),
        GeneratorKind.Photo => throw new InvalidOperationException("Click Make the model."),
        GeneratorKind.Lithophane => Lithophane.Make(_photo ?? throw new InvalidOperationException("Choose a photo first."),
                                                    N("width"), N("min"), N("max"), _frame.IsChecked == true, _lying.IsChecked == true),
        GeneratorKind.Words => WordsParts(),
        GeneratorKind.Keyring => Makers.Keyring(_line1.Text, FontName, N("cap")),
        _ => Makers.CookieCutter(ShapeName, N("width"), N("wall"), N("height"), _line2.Text, FontName),
    };

    /// <summary>The STL loaded for the words, scaled to the size slider; reloaded when either changes.</summary>
    Mesh WordsModel()
    {
        if (_modelPath is not { Length: > 0 } path) throw new InvalidOperationException("Choose a model first.");
        if (_loaded == null || _loadedFrom != path || Math.Abs(_loadedHeight - N("size")) > 0.05)
        {
            _loaded = TextOnModel.Load(path, N("size"));
            _loadedFrom = path;
            _loadedHeight = N("size");
            _loadedBounds = Bounds(_loaded);
        }
        return _loaded;
    }

    List<GeneratedPart> WordsParts()
    {
        var model = WordsModel();
        var text = _line1.Text.Trim();
        if (text.Length == 0) throw new InvalidOperationException("Type the words.");
        var front = (_place.SelectedItem as ComboBoxItem)?.Tag is true;
        var b = _loadedBounds;
        var cap = N("cap");
        var (w, h) = TextMesh.Measure(text, cap, FontName);
        // Keep the words on the model, with a little room at the sides.
        var maxW = Math.Max(2, (b.MaxX - b.MinX) * 0.9);
        if (front) maxW = Math.Min(maxW, Math.Max(2, b.MaxZ - b.MinZ));
        if (w > maxW && w > 0)
        {
            cap *= maxW / w;
            (w, h) = TextMesh.Measure(text, cap, FontName);
        }
        var x = -(w / 2);
        var y = front ? (b.MinZ + b.MaxZ) / 2 - h / 2 : (b.MinY + b.MaxY) / 2 - h / 2;
        var separate = _kind == GeneratorKind.Words && _separate.IsChecked == true;
        if (separate && !TwoColors) throw new InvalidOperationException("Pick a second toolhead and its preset for the words.");
        return TextOnModel.Place(model, text, FontName, cap, front, x, y, N("proud"), separate);
    }

    static (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) Bounds(Mesh m)
    {
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (var t in m.Faces)
            foreach (var v in t)
            {
                minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X);
                minY = Math.Min(minY, v.Y); maxY = Math.Max(maxY, v.Y);
                minZ = Math.Min(minZ, v.Z); maxZ = Math.Max(maxZ, v.Z);
            }
        return (minX, minY, minZ, maxX, maxY, maxZ);
    }

    List<Color> PartColors()
    {
        if (_colourJob) return _splitColours.Select(c => Color.FromRgb(c.R, c.G, c.B)).ToList();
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
        if (_kind is GeneratorKind.Photo or GeneratorKind.Lithophane)
        {
            ShowPhoto();
            return;
        }
        if (_kind == GeneratorKind.Words && _modelPath == null)
        {
            PreviewImage.Source = null;
            PreviewNote.Text = "Choose a model (STL) to put words on.";
            Note.Text = "";
            return;
        }
        try
        {
            ShowPng(Generators.Preview(Parts(), PartColors()), TwoColors ? "Colors as loaded in the two toolheads" : "Color as loaded in the toolhead");
            Note.Text = "";
        }
        catch (Exception ex) { Show(Note, ex.Message, Colors2.Amber); }
    }

    void ShowPng(byte[] png, string note)
    {
        if (png.Length == 0) { PreviewImage.Source = null; return; }
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = new MemoryStream(png);
        img.EndInit();
        PreviewImage.Source = img;
        PreviewNote.Text = note;
    }

    void ShowPhoto()
    {
        PreviewImage.Source = null;
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo))
        {
            PreviewNote.Text = _kind == GeneratorKind.Photo ? "Choose a photo to make a model from." : "Choose a photo to turn into a panel.";
            Note.Text = "";
            return;
        }
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.UriSource = new Uri(photo);
            img.EndInit();
            PreviewImage.Source = img;
            var views = new[] { _backPhoto, _leftPhoto, _rightPhoto }.Count(p => p != null);
            PreviewNote.Text = _kind != GeneratorKind.Photo ? "Your photo. The panel is as tall as the photo's shape allows."
                : views == 0 ? "Your photo. Make the model, then look at it in the slicer before you print."
                : GeneratorServer.Chosen(App.Settings) ? "Your photo and its other views. The server makes the model from all of them."
                : "Your photo. This PC uses only the front picture: the other views need the server.";
            Note.Text = "";
        }
        catch (Exception ex) { Show(Note, "This picture can't be shown: " + ex.Message, Colors2.Amber); }
    }

    // ---- make, print, open ----------------------------------------------------------------------

    async void Make_Click(object sender, RoutedEventArgs e)
    {
        if (Printer is not { } p || HeadOf(_head) is not int head || PresetOf(_preset) is not { } preset)
        {
            Show(Note, "Pick the printer, the toolhead and its preset.", Colors2.Amber);
            return;
        }
        _busy = true;
        MakeButton.IsEnabled = false;
        _generatorNote = "";
        try
        {
            var flip = FlipWanted;
            var parts = _kind == GeneratorKind.Photo ? await PhotoParts() : flip ? new List<GeneratedPart>() : Parts();
            var fils = new List<string> { preset };
            var heads = new List<int> { head };
            List<string>? colourHex = null;
            _colourJob = _kind == GeneratorKind.Photo && _colourParts.IsChecked == true && _splitColours.Count > 1;
            if (flip)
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
                fils = Enumerable.Repeat(preset, _splitColours.Count).ToList();
                heads = Enumerable.Range(0, _splitColours.Count).ToList();
                colourHex = _splitColours.Select(c => c.Hex).ToList();
            }
            else if (TwoColors)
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
            Action<System.Text.Json.Nodes.JsonObject>? tweak = _kind switch
            {
                GeneratorKind.Swatch => Generators.SwatchProcess,
                GeneratorKind.Lithophane => Generators.LithophaneProcess,
                GeneratorKind.Photo => Generators.ModelProcess,   // a figure has overhangs: tree supports
                _ => null,
            };
            var title = TitleFor();
            var status = new Progress<string>(s => Show(Note, s, (Brush)FindResource("TextFillColorSecondaryBrush")));
            if (flip)
            {
                _made = await FlipPrint.SliceAsync(title, WordsModel(), _line1.Text, FontName, N("cap"), N("proud"),
                    Calibration.MachineFor(p), PresetOf(_process) ?? DefaultProcess, fils, heads, NozzleSetup.Of(p),
                    status, CancellationToken.None, PartColors(), colourHex);
            }
            else
            {
                _made = await Generators.SliceAsync(title, parts, Calibration.MachineFor(p), PresetOf(_process) ?? DefaultProcess, fils, heads,
                                                    p.Tools.Count, tweak, status, CancellationToken.None, PartColors(), colourHex);
            }
            var supports = _kind == GeneratorKind.Photo && parts.Count > 0 ? " " + Overhang.Line(parts[0].Mesh) : "";
            var generatorNote = _generatorNote.Length > 0 ? " " + _generatorNote : "";
            var pauseNote = _made.PauseMinutes > 0 ? $" Pauses at about {Math.Max(1, Math.Round(_made.PauseMinutes)):0} min to flip." : "";
            Show(Note, $"Ready: about {Minutes(_made.Minutes)}, {_made.Grams:0.#} g of filament.{supports}{generatorNote}{pauseNote}", Colors2.Green);
            MakeButton.Visibility = Visibility.Collapsed;
            PrintButton.Content = _colourJob ? "Choose spools and print…" : $"Print on {p.Name}";
            if (_colourJob) ShowPng(Generators.Preview(parts, PartColors()), "The colour parts, in the picture's colours");
            PrintButton.Visibility = SlicerButton.Visibility = Visibility.Visible;
            PrintButton.IsEnabled = true;
        }
        catch (Exception ex)
        {
            Log.Warn($"Generator ({_kind}): couldn't make it", ex);
            Show(Note, ex.Message, Colors2.Red);
        }
        finally
        {
            _busy = false;
            MakeButton.IsEnabled = true;
            Busy(false);
        }
    }

    string TitleFor()
    {
        var photo = _photo is { Length: > 0 } f ? Path.GetFileNameWithoutExtension(f) : "photo";
        return _kind switch
        {
            GeneratorKind.Swatch => $"Swatch {SlicerProfiles.Pretty(PresetOf(_preset) ?? "")}",
            GeneratorKind.NamePlate => $"Name plate {(_line1.Text.Trim().Length > 0 ? _line1.Text.Trim() : _line2.Text.Trim())}",
            GeneratorKind.Box => $"Box {N("w"):0}x{N("d"):0}x{N("h"):0}{(_hinged.IsChecked == true ? " hinged" : "")}",
            GeneratorKind.Photo => $"Photo model {photo}" + (PickedVersion is { } v ? $" ({v.Label})" : ""),
            GeneratorKind.Lithophane => $"Lithophane {photo}",
            GeneratorKind.Words => $"Words on {Path.GetFileNameWithoutExtension(_modelPath)}",
            GeneratorKind.Keyring => $"Keyring {_line1.Text.Trim()}",
            _ => $"Cookie cutter {ShapeName} {N("width"):0}",
        };
    }

    /// <summary>
    /// The photo as a model: the picture itself the first time, and with a change, a new picture made from the last one
    /// (the rest stays) and then a model. Both files are kept, so an older version can be printed again.
    /// </summary>
    async Task<List<GeneratedPart>> PhotoParts()
    {
        _splitColours = new();
        // The spinner is Make_Click's: its finally turns it off, whatever this throws.
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo))
            throw new InvalidOperationException("Choose a photo first.");
        var dir = Path.Combine(AppSettings.LocalFolder, "make");
        Directory.CreateDirectory(dir);
        var name = ProjectStore.SafeName(Path.GetFileNameWithoutExtension(photo)) is { Length: > 0 } s ? s : "photo";
        var picked = PickedVersion;
        string stl, picture;
        var change = _change.Text.Trim();
        if (change.Length > 0)
        {
            picture = Path.Combine(dir, $"{name} change {DateTime.Now:MMdd-HHmmss}.png");
            Busy(true);
            Show(Note, "Making the changed picture… (a minute or two)", (Brush)FindResource("TextFillColorSecondaryBrush"));
            await Generator3D.PictureAsync(change, picture, 1 + _versions.Count, CancellationToken.None, picked?.Photo ?? photo, _strength.Value / 100);
            stl = await ModelFrom(picture, name);
        }
        else if (picked != null)
        {
            stl = picked.Stl;
            picture = picked.Photo;
        }
        else
        {
            picture = photo;
            stl = await ModelFrom(photo, name);
        }

        if (change.Length > 0 || _versions.Count == 0)
        {
            var label = $"Version {_versions.Count + 1}";
            var version = new Version(label, stl, picture);
            _versions.Add(version);
                            _version.Items.Add(new ComboBoxItem { Content = label, Tag = version });
                _version.SelectedIndex = _version.Items.Count - 1;
                // The change is used up: the next Make starts from the version just made, not the same words again.
                _change.Text = "";
            }
            var mesh = await Task.Run(() => Mesh.ReadStl(stl));
        if (mesh.Faces.Count == 0) throw new InvalidOperationException("The model came out empty; try another picture.");
        if (_colourParts.IsChecked == true)
        {
            // S16: the picture's colours become parts; each part prints in its own filament and pegs into the next.
            Show(Note, "Cutting the model into colour parts… (a minute or two)", (Brush)FindResource("TextFillColorSecondaryBrush"));
            var most = (_colours.SelectedItem as ComboBoxItem)?.Tag is int n ? n : 4;
            // One colour per toolhead: the printer can't print more filaments than it has heads in one go.
            most = Math.Min(most, Printer is { Tools.Count: > 1 } pr ? pr.Tools.Count : 4);
            var settings = new ColourSplit.Settings(most, N("smallest"));
            var cut = await Task.Run(() => PictureColors.Load(picture));
            var palette = await Task.Run(() => PictureColors.MainColors(cut, most));
            if (palette.Count >= 2)
            {
                _splitColours = palette.Select(x => x.Color).ToList();
                var shape = await Task.Run(() => Sculpt.ReadStl(stl));
                var slot = await Task.Run(() => PictureColors.Paint(shape, cut, _splitColours));
                var made = await Task.Run(() => ColourSplit.Make(name + " parts", shape, slot, _splitColours, settings, dir));
                _generatorNote = $" Cut into {made.Parts.Count} colour parts; each prints in its own filament."
                    + (made.Warnings.Count > 0 ? " " + made.Warnings[0] : "")
                    + (made.PegHeightMm is { } peg && made.Warnings.Count > 0
                        ? $" At {peg:0} mm tall every join gets a peg." : "");
                return made.Parts.Select(x => new GeneratedPart(x.Name, MeshFromFile(x.Stl), x.Colour, x.Name)).ToList();
            }
            Show(Note, "The picture has one main colour: it prints as it is.", Colors2.Amber);
        }
        if (_stand.IsChecked != true) return new List<GeneratedPart> { new("model", mesh, 1) };

        // The same code as the sculpt tool's "stand": a plate under the figure, with a peg at the biggest circle in
        // each foot, as its own part. Too small a footprint prints the two as one piece.
        var spec = new Sculpt.StandSpec((_standShape.SelectedItem as ComboBoxItem)?.Tag as string ?? "oval", 4, 5,
            _standName.Text.Trim() is { Length: > 0 } words ? words : null, false, 1);
        var model = Sculpt.Figure(stl, N("height"), spec);
        Show(Note, "Making the stand…", (Brush)FindResource("TextFillColorSecondaryBrush"));
        var on = await Task.Run(() => Sculpt.Make(name + " on a stand", model, dir));
        var parts = new List<GeneratedPart>();
        if (on.Parts.Count > 0)
            foreach (var part in on.Parts) parts.Add(new GeneratedPart(part.Part, MeshFromFile(part.Stl), 1, part.Part));
        else parts.Add(new GeneratedPart("model on a stand", MeshFromFile(on.Stl), 1, "model"));
        return parts;
    }

    /// <summary>A model file as the app's own mesh, for the slicer's layout.</summary>
    static Mesh MeshFromFile(string stl)
    {
        var src = Sculpt.ReadStl(stl);
        var made = new Mesh();
        foreach (var (a, b, c) in src.Triangles)
        {
            Sculpt.V pa = src.Vertices[a], pb = src.Vertices[b], pc = src.Vertices[c];
            made.Triangle((pa.X, pa.Y, pa.Z), (pb.X, pb.Y, pb.Z), (pc.X, pc.Y, pc.Z));
        }
        return made;
    }

    async Task<string> ModelFrom(string picture, string name)
    {
        var dir = Path.Combine(AppSettings.LocalFolder, "make");
        var stl = Path.Combine(dir, $"{name} {DateTime.Now:MMdd-HHmmss}.stl");
        Busy(true);
        Show(Note, "Making the model… (a minute or two; the graphics card is working)", (Brush)FindResource("TextFillColorSecondaryBrush"));
        string? back = null, left = null, right = null;
        if (GeneratorServer.Chosen(App.Settings)) { back = _backPhoto; left = _leftPhoto; right = _rightPhoto; }
        else if (_backPhoto != null || _leftPhoto != null || _rightPhoto != null)
            Show(Note, "This PC uses only the front picture; the back, left and right pictures need the server.", Colors2.Amber);
        var made = await Generator3D.ModelAsync(picture, stl, N("height"), 1 + _versions.Count, HighDetail, back, left, right);
        _generatorNote = made.Note;
        return made.Stl;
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
            Show(Note, $"Printing on {p.Name} (about {Minutes(_made.Minutes)}).", Colors2.Green);
        }
        catch (Exception ex)
        {
            Show(Note, $"It didn't start: {ex.Message}", Colors2.Red);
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
            Show(Note, "Colour parts go into your Library first, so you can pick a spool for each colour. Choose a Library folder in the Library tab, then click again.", Colors2.Amber);
            return;
        }
        PrintButton.IsEnabled = false;
        try
        {
            var plates = await Task.Run(() => PlateImporter.Read([made.Gcode]));
            if (plates.Count == 0) throw new InvalidOperationException("the sliced plate couldn't be read");
            var name = NameCleaner.Clean(made.Title);
            if (ProjectStore.SafeName(name).Length == 0) name = "Colour parts";
            var project = await Task.Run(() => ProjectStore.CreateFromPlates(root, name, plates, [made.Project],
                "Made in Photo to model as colour parts: each colour is its own part, joined with pegs."));
            Log.Info($"Make: colour parts of {made.Title} into the Library as {project.FolderName}, opening the print window");
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            ((App)Application.Current).OpenPlatePrint(this, project, 0);
            Show(Note, "In the Library now. Pick a spool for each colour in the print window.", Colors2.Green);
        }
        catch (Exception ex)
        {
            Log.Warn("Make: colour parts couldn't go to the print window", ex);
            Show(Note, $"Couldn't get it ready to print: {ex.Message}", Colors2.Red);
        }
        finally { PrintButton.IsEnabled = true; }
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
