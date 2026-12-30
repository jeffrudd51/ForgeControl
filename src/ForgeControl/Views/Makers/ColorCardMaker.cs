using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>
/// The color card (<see cref="ColorCard"/>): print it, take a photo of it, and the color tools know what these filaments
/// really do. A photo is read and kept as soon as it is picked.
/// </summary>
public sealed class ColorCardMaker : Maker
{
    static readonly string[] Names = { "White", "Cyan", "Magenta", "Yellow" };
    static readonly Color[] Ideal = { Color.FromRgb(0xF4, 0xF4, 0xF0), Color.FromRgb(0x00, 0xA8, 0xE0), Color.FromRgb(0xE0, 0x1E, 0x8C), Color.FromRgb(0xF8, 0xE0, 0x10) };

    readonly FilamentRows _fils;
    readonly TextBlock _table = new(), _light = new();
    readonly Button _look = new() { Content = "Read it with the printer's camera", HorizontalAlignment = HorizontalAlignment.Left };
    TextBlock? _lookLabel;
    byte[]? _found;
    string _foundNote = "";

    public ColorCardMaker(IMakerHost host) : base(host) => _fils = new FilamentRows(host, () => { _found = null; Changed(); });

    public override string WindowTitle => "Color calibration";
    public override string Heading => WindowTitle;
    public override string HeaderNote =>
        "Shows ForgeControl what your white, cyan, magenta and yellow really look like together, so color photos, puzzles and " +
        "lithophanes come out right. Print the card, then choose a photo of it here, or read it on the plate if the printer has a USB camera above it. Each roll keeps its own colors.";
    public override bool OwnsHeads => true;
    public override string MakeButtonText => "Make the card";

    public override void AddRows()
    {
        for (var i = 0; i < 4; i++) _fils.Add(Names[i], Ideal[i], Row);
        _look.Click += (_, _) => Look();
        _lookLabel = Row("Card still on the plate", _look);
        Row("Photo on white paper", FileRow(_table, "For color photos and puzzles", () => Pick(false)));
        Row("Photo lit from behind", FileRow(_light, "For color lithophanes", () => Pick(true)));
    }

    public override void AfterHeads()
    {
        _fils.AfterHeads(4);
        // Only a printer with a camera looking down at its plate can read the card itself.
        _look.Visibility = Host.Printer?.HasUsbCamera == true ? Visibility.Visible : Visibility.Collapsed;
        if (_lookLabel != null) _lookLabel.Visibility = _look.Visibility;
        _found = null;
        Changed();
    }

    async void Pick(bool lit)
    {
        var file = Host.PickFile(lit ? "The card with a light behind it" : "The card on white paper", "Pictures|*.jpg;*.jpeg;*.png;*.heic;*.webp;*.bmp|All files|*.*");
        if (file == null) return;
        if (!await Read(lit, "Reading the photo…", () => Task.Run(() => ColorCard.Read(file, lit)))) return;
        var name = lit ? _light : _table;
        name.Text = Path.GetFileName(file);
        name.Foreground = Host.Brush("TextFillColorPrimaryBrush");
    }

    async void Look()
    {
        if (Host.Printer is not { } p) return;
        _look.IsEnabled = false;
        try { await Read(false, $"{p.Name} is looking at the card, about 15 seconds…", p.ReadColorCardAsync); }
        finally { _look.IsEnabled = true; }
    }

    /// <summary>Reads the card, keeps what it says for the four filaments and shows it.</summary>
    async Task<bool> Read(bool lit, string status, Func<Task<ColorCard.Reading>> read)
    {
        try
        {
            var filaments = _fils.Slice(_fils.All).Zip(_fils.All, (s, f) => (s.Preset, _fils.ColorOf(f))).ToList();
            Host.ShowNote("");
            Host.ShowStatus(status);
            var reading = await read();
            var png = await Task.Run(() => ColorCard.Picture(reading));
            Services.FilamentColors.Keep(filaments, reading, lit);
            _found = png;
            _foundNote = $"Saved for these four filaments. {(lit ? "Color lithophanes use" : "Color photos and puzzles use")} them from now on. " +
                         "Each patch: as the camera saw it on the left, what ForgeControl will expect on the right.";
            Host.ShowPng(png, _foundNote);
            Host.ShowNote("");
            return true;
        }
        catch (Exception ex) { Host.ShowNote(PlainError.Text(ex)); return false; }
    }

    public override IReadOnlyList<(int Head, string Preset)>? SliceFilaments() => _fils.Slice(_fils.All);
    public override IReadOnlyList<Color>? FilamentColors => _fils.All.Select(_fils.ColorOf).ToList();

    public override Action<JsonObject>? ProcessTweak => p =>
    {
        Generators.Set(p, "layer_height", ColorCard.Layer.ToString("0.###", CultureInfo.InvariantCulture));
        Generators.Set(p, "initial_layer_print_height", Stack.FirstLayer.ToString("0.###", CultureInfo.InvariantCulture));
        // Solid all through: a pattern inside would show with a light behind it.
        ColorPhoto.BacklitProcess(p);
        Generators.Set(p, "ironing_type", "no ironing");
    };

    public override Action<string>? AfterJoin => project => Slicer3mf.SetObjectLayerHeight(project, ColorCard.Layer, Stack.FirstLayer);

    public override List<GeneratedPart> Parts() => ColorCard.Make();
    public override string TitleFor() => "Color card";
    public override string MakeNote() => $"{ColorCard.Wide:0} × {ColorCard.High:0} mm. On white paper, take the photo from straight above in soft light, no flash. " +
                                         "For lithophanes, hold the card against a white screen at full brightness.";

    public override void Redraw()
    {
        if (_found != null) { Host.ShowPng(_found, _foundNote); return; }
        base.Redraw();
    }
}
