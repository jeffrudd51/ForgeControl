using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>
/// A photo in full colour from white, cyan, magenta and yellow, one toolhead each (<see cref="ColorPhoto"/>). Two tiles
/// share it: the color photo (lit from the front, a flat panel) and the color lithophane (lit from behind). Both take
/// a landscape or a portrait photo, can turn it, and can have a stand made to the panel's size.
/// </summary>
public sealed class ColorPhotoMaker : Maker
{
    static readonly string[] Names = { "White", "Cyan", "Magenta", "Yellow" };
    static readonly Color[] Ideal = { Color.FromRgb(0xF4, 0xF4, 0xF0), Color.FromRgb(0x00, 0xA8, 0xE0), Color.FromRgb(0xE0, 0x1E, 0x8C), Color.FromRgb(0xF8, 0xE0, 0x10) };

    readonly bool _backlit;
    readonly TextBlock _photoName = new();
    readonly ComboBox _turn;
    readonly CheckBox _stand;
    readonly FilamentRows _fils;
    readonly List<Slider> _see = new();
    readonly ComboBox _what;
    readonly List<UIElement> _pictureRows = new(), _frameRows = new();
    readonly List<UIElement[]> _seeRows = new();
    string? _photo;

    public ColorPhotoMaker(IMakerHost host, bool backlit) : base(host)
    {
        _backlit = backlit;
        _fils = new FilamentRows(host, Changed);
        _what = Choose(LightFrame.Choices);
        _what.SelectionChanged += (_, _) => ShowPicked();
        _turn = Choose(("As it is", "0"), ("A quarter turn right", "1"), ("Upside down", "2"), ("A quarter turn left", "3"));
        _stand = Check(backlit ? "A stand to slide it into, with room behind for an LED tea light"
                               : "A stand to slide it into, to show it on a shelf", true);
    }

    public override string? Missing => _photo is { Length: > 0 } p && File.Exists(p) ? null : "Choose a photo first.";
    public override string WindowTitle => _backlit ? "Color lithophane" : "Color photo";
    public override string Heading => WindowTitle;
    public override string HeaderNote => _backlit
        ? "A photo in full color that glows when a light is behind it. Thin layers of cyan, magenta and yellow at the back " +
          "tint the light, and a white lithophane on top gives the light and dark. Load white, cyan, magenta and yellow, one in each toolhead. " +
          "Then make a light frame for it, with room for a USB LED board, in any one filament."
        : "A photo in full color on a flat panel, to see in ordinary light. Thin layers of cyan, magenta and yellow sit on " +
          "white and mix like ink on paper. Load white, cyan, magenta and yellow, one in each toolhead.";
    public override bool OwnsHeads => true;

    /// <summary>The light frame is picked: "frame" (all of it), "front" or "back". Null: the picture.</summary>
    string? Frame => _backlit && SizeOf(_what) is { Length: > 0 } w && w != "picture" ? w : null;

    public override void AddRows()
    {
        if (_backlit) Row("What to make", _what);
        Row("Photo", FileRow(_photoName, "No photo yet", PickPhoto));
        Row("Turn the photo", _turn);
        Num("Longest side", "size", _backlit ? 100 : 120, 40, 220);
        _pictureRows.AddRange(Num("Layer height", "layer", 0.08, 0.04, 0.16, 0.04, "0.00"));
        _pictureRows.AddRange(Num("Most of each color", "depth", _backlit ? 0.8 : 0.48, 0.16, 1.6, 0.08, "0.00"));
        if (_backlit)
        {
            _pictureRows.AddRange(Num("Thin white", "wmin", 0.6, 0.4, 1.6, 0.1, "0.0"));
            _pictureRows.AddRange(Num("Thick white", "wmax", 3, 1.2, 4, 0.1, "0.0"));
        }
        else Num("White behind", "wmin", 0.8, 0.4, 2, 0.1, "0.0");
        _pictureRows.AddRange([Row("", _stand), _stand]);
        for (var i = 0; i < 4; i++)
        {
            _pictureRows.AddRange(_fils.Add(Names[i], Ideal[i], Row).Rows);
            _seeRows.Add(Num($"{Names[i]} see-through", $"see{i}", _backlit ? ColorPhoto.LitSeeThrough[i] : i == 0 ? 1.0 : 1.2, _backlit ? 0.1 : 0.2, 6, _backlit ? 0.05 : 0.1, _backlit ? "0.00" : "0.0"));
            _pictureRows.AddRange(_seeRows[^1]);
            _see.Add(SliderOf($"see{i}"));
        }
        if (!_backlit) return;
        _frameRows.AddRange(Num("LED board, long side", "boardL", 156, 60, 250));
        _frameRows.AddRange(Num("LED board, short side", "boardS", 120, 40, 250));
        _frameRows.AddRange(_fils.Add("Frame", Color.FromRgb(0x18, 0x18, 0x18), Row).Rows);
        ShowPicked();
    }

    public override void ShowPicked()
    {
        if (!_backlit || _frameRows.Count == 0) return;
        ShowRows(_pictureRows, Frame == null);
        ShowRows(_frameRows, Frame != null);
        Changed();
    }

    /// <summary>The color card measured this filament for this kind of light: its see-through isn't asked.</summary>
    bool Measured(int i) => _fils.MeasuredFor(_fils.All[i]) is { } m && (_backlit ? i == 0 ? m.WhiteLit > 0 : m.Lit != null : i == 0 || m.OnWhite != null);
    bool AllMeasured => Enumerable.Range(1, 3).All(Measured);

    public override void OnChanged()
    {
        for (var i = 0; i < _seeRows.Count; i++) ShowRows(_seeRows[i], Frame == null && !(Measured(i) && AllMeasured));
    }

    /// <summary>The frame for the picture these settings make. Read on the window's thread.</summary>
    Func<LightFrame.Spec> FrameSpec()
    {
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo)) throw new InvalidOperationException("Choose the picture's photo first.");
        var (spec, l, s) = (Spec(), N("boardL"), N("boardS"));
        return () =>
        {
            var plan = ColorPhoto.Work(photo, spec);
            return new LightFrame.Spec(plan.Width, plan.Height, ColorPhoto.Thickness(plan, spec), l, s);
        };
    }

    /// <summary>The rows whose filaments print, filament 1 first.</summary>
    IEnumerable<FilamentRows.Fil> Used() => Frame != null ? [_fils.All[4]] : _fils.All.Take(4);

    public override void AfterHeads()
    {
        _fils.AfterHeads(4);
        Changed();
    }

    int Turn => int.Parse(SizeOf(_turn) is { Length: > 0 } t ? t : "0", CultureInfo.InvariantCulture);

    void PickPhoto()
    {
        var file = Host.PickFile("A photo to make", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*");
        if (file == null) return;
        _photo = file;
        _photoName.Text = Path.GetFileName(file);
        _photoName.Foreground = Host.Brush("TextFillColorPrimaryBrush");
        Changed();
    }

    ColorPhoto.Spec Spec()
    {
        var fils = Enumerable.Range(0, 4).Select(i => new FilamentPainting.Filament(_fils.ColorOf(_fils.All[i]), _see[i].Value, _fils.MeasuredFor(_fils.All[i]))).ToList();
        return new ColorPhoto.Spec(N("size"), Turn, N("layer"), N("depth"), fils.Skip(1).ToList(), fils[0], _backlit,
            N("wmin"), _backlit ? N("wmax") : N("wmin"), _stand.IsChecked == true);
    }

    public override IReadOnlyList<(int Head, string Preset)>? SliceFilaments() => _fils.Slice(Used());

    public override IReadOnlyList<Color>? FilamentColors => Used().Select(_fils.ColorOf).ToList();

    public override Action<JsonObject>? ProcessTweak => Frame != null ? null : p =>
    {
        // Each color is whole layers of the height chosen here: the process (and the object) must use it too.
        var v = N("layer").ToString("0.###", Inv);
        Set(p, "layer_height", v);
        Set(p, "initial_layer_print_height", Stack.FirstLayer.ToString("0.###", Inv));
        if (_backlit) ColorPhoto.BacklitProcess(p); else ColorPhoto.FrontlitProcess(p);
    };

    public override Action<string>? AfterJoin => Frame != null ? null : project => ColorPhoto.Finish(project, N("layer"));

    public override byte[]? ScreenPicture()
    {
        if (Frame != null || _photo is not { Length: > 0 } photo || !File.Exists(photo)) return null;
        var spec = Spec();
        return PaintingMaker.Alone(ColorPhoto.Looks(ColorPhoto.Work(photo, spec, 160), spec));
    }

    public override List<GeneratedPart> Parts()
    {
        if (Frame is { } what) return LightFrame.Make(FrameSpec()(), what);
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo)) throw new InvalidOperationException("Choose a photo first.");
        return ColorPhoto.Make(photo, Spec());
    }

    // The sliders belong to the window's thread: the spec is read there, and only the slow part runs beside it.
    public override Task<List<GeneratedPart>> PartsToSliceAsync()
    {
        if (Frame is { } what)
        {
            var frame = FrameSpec();
            return Task.Run(() => LightFrame.Make(frame(), what));
        }
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo)) throw new InvalidOperationException("Choose a photo first.");
        var spec = Spec();
        return Task.Run(() => ColorPhoto.Make(photo, spec));
    }

    public override string TitleFor()
    {
        var photo = _photo is { Length: > 0 } f ? Path.GetFileNameWithoutExtension(f) : "photo";
        return Frame switch { null => $"{WindowTitle} {photo}", LightFrame.Back => $"Light frame back {photo}", LightFrame.Front => $"Light frame front {photo}", _ => $"Light frame {photo}" };
    }

    public override string MakeNote() =>
        $"White, cyan, magenta and yellow, each from its own toolhead. {N("layer").ToString("0.00", Inv)} mm layers on a 0.2 mm first layer, which sticks better." +
        (AllMeasured ? " Uses your measured colors." : " For truer colors, print and photograph the card in Color calibration first.");

    public override void Redraw()
    {
        Host.ShowNote("");
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo))
        {
            Host.ShowNoPicture("Choose a photo, landscape or portrait.");
            return;
        }
        try
        {
            if (Frame is { } what)
            {
                var made = FrameSpec()();
                Host.ShowPng(LightFrame.Preview(LightFrame.Make(made, what), _fils.ColorOf(_fils.All[4])),
                    LightFrame.Note(made) + " Use the settings the picture was made with, and make the picture without its stand.");
                return;
            }
            var spec = Spec();
            var plan = ColorPhoto.Work(photo, spec, 160);
            var looks = ColorPhoto.Looks(plan, spec);
            var picture = TextMesh.OnSta(() => { var b = Lithophane.Bitmap(Lithophane.LoadTurned(photo, spec.Turn)); b.Freeze(); return b; });
            var shape = plan.Width >= plan.Height ? "landscape" : "portrait";
            Host.ShowPng(PaintingMaker.SideBySide(picture, looks),
                $"Your photo, and how it should look {(_backlit ? "with a light behind it" : "in ordinary light")}: {plan.Width:0} × {plan.Height:0} mm, {shape}."
                + (spec.Stand ? $" With its stand it prints {Lithophane.SlotFor(plan.Height).ToString("0.#", Inv)} mm taller: a plain white strip at the bottom that sits in the stand." : ""));
        }
        catch (Exception ex) { Host.ShowNote(PlainError.Text(ex)); }
    }

    static void Set(JsonObject o, string key, string value) =>
        o[key] = o[key] is JsonArray a && a.Count > 0 ? new JsonArray(a.Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray()) : JsonValue.Create(value);
}
