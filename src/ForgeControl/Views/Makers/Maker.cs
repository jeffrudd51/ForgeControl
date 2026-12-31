using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views.Makers;

/// <summary>
/// What a maker needs from the Make something window: a place for its rows, the printer and toolheads picked there,
/// the preview and the note under it. The window is the only implementation; tests use their own.
/// </summary>
public interface IMakerHost
{
    /// <summary>Adds a row (label and control) to the form; returns the label.</summary>
    TextBlock Row(string label, FrameworkElement control);
    /// <summary>A theme brush by its resource key.</summary>
    Brush Brush(string key);
    /// <summary>The window's Caption text style.</summary>
    Style? Caption { get; }
    PrinterViewModel? Printer { get; }
    /// <summary>The toolhead picked for the first filament, and the second one (null: the same as the first).</summary>
    int? Head { get; }
    int? SecondHead { get; }
    string? Preset { get; }
    string? Preset2 { get; }
    /// <summary>Make it is running (a long make or slice).</summary>
    bool Busy { get; }
    /// <summary>The window is built and listens to its controls.</summary>
    bool Ready { get; }
    /// <summary>A control changed: the window rebuilds the preview shortly.</summary>
    void Changed();
    /// <summary>Shows or hides the second toolhead and its preset rows.</summary>
    void ShowSecondRows(bool on);
    /// <summary>The toolheads in the second list that are not <paramref name="except"/> (in the list's order).</summary>
    IReadOnlyList<int> OtherHeads(int? except);
    void SelectSecondHead(int head);
    /// <summary>Asks for a file with the standard open dialog; the path, or null.</summary>
    string? PickFile(string title, string filter);
    /// <summary>The colors the parts preview in (the picked toolheads' filaments, or the photo's colour parts).</summary>
    List<Color> PartColors();
    /// <summary>Shows a picture (its PNG bytes) and the line under it.</summary>
    void ShowPng(byte[] png, string note);
    /// <summary>Shows a photo file, with the line under it. Returns why it can't be shown, or null.</summary>
    string? ShowPhoto(string file, string note);
    /// <summary>Clears the picture and shows a line in its place.</summary>
    void ShowNoPicture(string note);
    /// <summary>The line under the picture says a problem (amber); an empty text clears it.</summary>
    void ShowNote(string text);
    /// <summary>A plain line under the picture while a make runs.</summary>
    void ShowStatus(string text);
    /// <summary>Something of the maker's own where the picture goes (a map to pick a place on), or null for the picture.</summary>
    void ShowView(FrameworkElement? view) { }
    /// <summary>The busy bar under the picture.</summary>
    void SetBusy(bool on);
}

/// <summary>
/// One Make something maker: its header, its rows, its parts, its file title and the note under the picture. One file
/// per maker under Views/Makers. The window keeps what all makers share: printer, toolheads, presets, process,
/// preview, Make it and slicing.
/// </summary>
public abstract class Maker
{
    protected static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly string[] Fonts = { "Segoe UI", "Bahnschrift", "Arial", "Arial Black", "Georgia", "Impact", "Consolas", "Comic Sans MS" };

    protected readonly IMakerHost Host;
    readonly Dictionary<string, Slider> _num = new();

    protected Maker(IMakerHost host) => Host = host;

    /// <summary>The maker for a kind of make.</summary>
    public static Maker Create(GeneratorKind kind, IMakerHost host) => kind switch
    {
        GeneratorKind.Swatch => new SwatchMaker(host),
        GeneratorKind.NamePlate => new NamePlateMaker(host),
        GeneratorKind.Box => new BoxMaker(host),
        GeneratorKind.Photo => new PhotoMaker(host),
        GeneratorKind.Lithophane => new LithophaneMaker(host),
        GeneratorKind.Words => new WordsMaker(host),
        GeneratorKind.Keyring => new KeyringMaker(host),
        GeneratorKind.CookieCutter => new CookieCutterMaker(host),
        GeneratorKind.Gridfinity => new GridfinityMaker(host),
        GeneratorKind.Drawer => new DrawerMaker(host),
        GeneratorKind.QrSign => new QrSignMaker(host),
        GeneratorKind.Map => new MapMaker(host),
        GeneratorKind.Spool => new SpoolMaker(host),
        GeneratorKind.Handle => new HandleMaker(host),
        GeneratorKind.Fasteners => new FastenersMaker(host),
        GeneratorKind.Jar => new JarMaker(host),
        GeneratorKind.Gear => new GearMaker(host),
        GeneratorKind.Puzzle => new PuzzleMaker(host),
        GeneratorKind.Painting => new PaintingMaker(host),
        GeneratorKind.ColorLithophane => new ColorPhotoMaker(host, backlit: true),
        GeneratorKind.ColorPhoto => new ColorPhotoMaker(host, backlit: false),
        GeneratorKind.Logo => new LogoMaker(host),
        GeneratorKind.NameSign => new NameSignMaker(host),
        GeneratorKind.ToolTray => new ToolTrayMaker(host),
        GeneratorKind.Vase => new VaseMaker(host),
        GeneratorKind.Hook => new HookMaker(host),
        GeneratorKind.PhotoWall => new PhotoWallMaker(host),
        GeneratorKind.Clicker => new ClickerMaker(host),
        GeneratorKind.Ornament => new OrnamentMaker(host),
        GeneratorKind.Bearing => new BearingMaker(host),
        GeneratorKind.Mouthpiece => new MouthpieceMaker(host),
        GeneratorKind.Bricks => new BricksMaker(host),
        GeneratorKind.PhoneStand => new PhoneStandMaker(host),
        GeneratorKind.ShelfLegs => new ShelfLegsMaker(host),
        GeneratorKind.ColorCard => new ColorCardMaker(host),
        GeneratorKind.ToolheadAlign => new ToolheadAlignMaker(host),
        _ => new CookieCutterMaker(host),
    };

    // ---- what the window asks about this make ------------------------------------------------

    public abstract string WindowTitle { get; }
    public abstract string Heading { get; }
    public abstract string HeaderNote { get; }
    /// <summary>The first toolhead row's label.</summary>
    public virtual string HeadLabel => "Print from";
    /// <summary>The second toolhead row's label, or null: this make prints in one colour.</summary>
    public virtual string? SecondHeadLabel => null;
    /// <summary>The second toolhead and its preset start hidden (shown when the make wants a second colour).</summary>
    public virtual bool HideSecondRowsAtStart => false;
    public virtual string MakeButtonText => "Make it";
    /// <summary>What still has to be picked before it can be made ("Choose a photo first."), or null.</summary>
    public virtual string? Missing => null;
    /// <summary>The second toolhead is a different one from the first: the make prints in two colours.</summary>
    public virtual bool TwoColors => Host.SecondHead is int h2 && h2 != Host.Head;
    /// <summary>Photo to model made colour parts: each colour prints in its own filament.</summary>
    public virtual bool ColourPartsJob => false;
    public virtual IReadOnlyList<PictureColors.Rgb>? SplitColours => null;
    /// <summary>Words on a model: print it upright, then flip it for the words (behind FeatureSwitch.FlipPrint).</summary>
    public virtual bool FlipWanted => false;
    /// <summary>What the maker said about a fallback or a cut, for the "Ready" line.</summary>
    public string GeneratorNote { get; set; } = "";
    /// <summary>What the slicer needs changed in the process for this make, or null.</summary>
    public virtual Action<System.Text.Json.Nodes.JsonObject>? ProcessTweak => null;
    /// <summary>This make only works in its own layer height, so there is no process to choose: the window picks one and shows no row for it.</summary>
    public virtual bool OwnLayers => false;
    /// <summary>This make adds its own toolhead and preset rows (filament painting): the window adds none.</summary>
    public virtual bool OwnsHeads => false;
    /// <summary>One head and preset per filament, in the parts' filament order; null: the window's usual one or two.</summary>
    public virtual IReadOnlyList<(int Head, string Preset)>? SliceFilaments() => null;
    /// <summary>The colours of this make's filaments for the sliced picture, or null: the picked toolheads' colours.</summary>
    public virtual IReadOnlyList<Color>? FilamentColors => null;
    /// <summary>After the parts are joined into one object: a last edit to the project file (filament painting's layer height).</summary>
    public virtual Action<string>? AfterJoin => null;
    /// <summary>A PNG for the printer's screen, or null to draw the parts (a photo's colours lie on each other: drawn, they'd be one flat colour).</summary>
    public virtual byte[]? ScreenPicture() => null;

    // ---- what a maker does -------------------------------------------------------------------

    /// <summary>Adds this maker's rows to the form.</summary>
    public abstract void AddRows();
    /// <summary>Only the rows that belong to the picked choice (and the like) show.</summary>
    public virtual void ShowPicked() { }
    /// <summary>A control changed: show or hide rows that belong to the picked choice (and the like).</summary>
    public virtual void OnChanged() { }
    /// <summary>After the window filled the toolheads (printer picked, or at start).</summary>
    public virtual void AfterHeads() { }
    /// <summary>The parts to lay out and slice, from the rows' current values.</summary>
    public abstract List<GeneratedPart> Parts();
    /// <summary>The file name of the sliced project.</summary>
    public abstract string TitleFor();
    /// <summary>The line under the picture: what you need to know that the picture can't show.</summary>
    public virtual string MakeNote() => TwoColors ? "Colors as loaded in the two toolheads" : "Color as loaded in the toolhead";
    /// <summary>Draws the preview and its note (the default: the parts in the picked colours).</summary>
    public virtual void Redraw()
    {
        try
        {
            Host.ShowPng(Generators.Preview(Parts(), Host.PartColors()), MakeNote());
            Host.ShowNote("");
        }
        catch (Exception ex) { Host.ShowNote(PlainError.Text(ex)); }
    }
    /// <summary>The parts for Make it (the default: Parts()).</summary>
    public virtual Task<List<GeneratedPart>> PartsToSliceAsync() => Task.FromResult(Parts());
    /// <summary>The flip print (Words only): slices both plates itself instead of the parts.</summary>
    public virtual Task<GeneratedPrint> MakeFlipAsync(string title, string machine, string process, IReadOnlyList<string> fils,
        IReadOnlyList<int> heads, IReadOnlyList<Nozzle?>? nozzles, IProgress<string> status, IReadOnlyList<Color>? colors,
        IReadOnlyList<string>? colourHex) => throw new NotSupportedException();
    /// <summary>An extra sentence for the "Ready" line (Photo: overhangs that need supports).</summary>
    public virtual string SupportsNote(IReadOnlyList<GeneratedPart> parts) => "";

    // ---- rows and fields ---------------------------------------------------------------------

    protected TextBlock Row(string label, FrameworkElement control) => Host.Row(label, control);

    /// <summary>A size as a slider, with its value beside it.</summary>
    protected UIElement[] Num(string label, string key, double value, double min, double max, double step = 1, string fmt = "0", string unit = "mm")
    {
        var s = new Slider { Minimum = min, Maximum = max, Value = value, TickFrequency = step, IsSnapToTickEnabled = true,
                             SmallChange = step, LargeChange = step * 5, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(s, label);
        string Say(double v) => $"{v.ToString(fmt, Inv)} {unit}".TrimEnd();
        var shown = new TextBlock { Text = Say(value), Width = unit.Length > 2 ? 98 : 60, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        s.ValueChanged += (_, _) => { shown.Text = Say(s.Value); Changed(); };
        var row = new DockPanel();
        DockPanel.SetDock(shown, Dock.Right);
        row.Children.Add(shown);
        row.Children.Add(s);
        _num[key] = s;
        return new UIElement[] { Row(label, row), row };
    }

    protected double N(string key) => _num[key].Value;
    protected Slider SliderOf(string key) => _num[key];

    /// <summary>The widest map: more than one color needs room beside it for the prime tower.</summary>
    protected static double WidestMap(int colors) => colors > 1 ? 220 : 240;

    /// <summary>Call after a control changed: the window rebuilds the preview shortly.</summary>
    protected void Changed() => Host.Changed();

    /// <summary>A text box that tells the window when it changes.</summary>
    protected TextBox TextBox(string text = "", string? tip = null)
    {
        var t = new TextBox { Text = text };
        if (tip != null) t.ToolTip = tip;
        t.TextChanged += (_, _) => Changed();
        return t;
    }

    /// <summary>A check box that tells the window when it is clicked.</summary>
    protected CheckBox Check(string content, bool isChecked = false, string? tip = null)
    {
        var c = new CheckBox { Content = content, IsChecked = isChecked };
        if (tip != null) c.ToolTip = tip;
        c.Click += (_, _) => Changed();
        return c;
    }

    /// <summary>A drop-down list of choices that tells the window when the choice changes.</summary>
    protected ComboBox Choose(params (string Text, string Tag)[] choices)
    {
        var box = new ComboBox();
        foreach (var (text, tag) in choices) box.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
        box.SelectedIndex = 0;
        box.SelectionChanged += (_, _) => Changed();
        return box;
    }

    /// <summary>The same, for a part shared by several makers.</summary>
    internal ComboBox Choices(params (string Text, string Tag)[] choices) => Choose(choices);

    protected static string ShapeOf(ComboBox shape) => (shape.SelectedItem as ComboBoxItem)?.Tag as string ?? "round";
    protected static string SizeOf(ComboBox size) => (size.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    protected ComboBox FontBox() => FontBox(Fonts);

    /// <summary>These fonts, as far as this PC has them (some come with Office).</summary>
    protected ComboBox FontBox(IEnumerable<string> fonts)
    {
        var box = new ComboBox();
        foreach (var f in fonts.Where(f => ReferenceEquals(fonts, Fonts) || Has(f))) box.Items.Add(new ComboBoxItem { Content = f, Tag = f, FontFamily = new FontFamily(f) });
        box.SelectedIndex = 0;
        box.SelectionChanged += (_, _) => Changed();
        return box;
    }

    static readonly Lazy<HashSet<string>> Installed = new(() => System.Windows.Media.Fonts.SystemFontFamilies
        .SelectMany(f => f.FamilyNames.Values.Append(f.Source)
            .Concat(f.FamilyTypefaces.SelectMany(t => t.AdjustedFaceNames.Values.Select(n => $"{f.Source} {n}")))).ToHashSet(StringComparer.OrdinalIgnoreCase));
    static bool Has(string font) => Installed.Value.Contains(font);

    protected TextBlock FontRow(ComboBox font) => Row("Font", font);
    protected static string FontOf(ComboBox font) => (font.SelectedItem as ComboBoxItem)?.Tag as string ?? "Segoe UI";

    /// <summary>A button that picks a file, and the name of the file picked.</summary>
    protected DockPanel FileRow(TextBlock name, string empty, Action pick)
    {
        name.Text = empty;
        name.VerticalAlignment = VerticalAlignment.Center;
        name.TextTrimming = TextTrimming.CharacterEllipsis;
        name.Margin = new Thickness(8, 0, 0, 0);
        name.Foreground = Host.Brush("TextFillColorSecondaryBrush");
        var button = new Button { Content = "Choose…", Padding = new Thickness(12, 3, 12, 3), MinWidth = 78 };
        button.Click += (_, _) => pick();
        var row = new DockPanel();
        DockPanel.SetDock(button, Dock.Left);
        row.Children.Add(button);
        row.Children.Add(name);
        return row;
    }

    protected static void ShowRows(IEnumerable<UIElement> rows, bool on)
    {
        foreach (var r in rows) r.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
    }
}
