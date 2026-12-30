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
/// Jigsaw puzzle: a photo cut into pieces, in full color (white, cyan, magenta and yellow) or in black and white (each
/// piece a lithophane), or a plain puzzle with words on top. Pieces print put together, and a tray prints beside it.
/// </summary>
public sealed class PuzzleMaker : Maker
{
    static readonly Color[] Ideal = { Color.FromRgb(0xF4, 0xF4, 0xF0), Color.FromRgb(0x00, 0xA8, 0xE0), Color.FromRgb(0xE0, 0x1E, 0x8C), Color.FromRgb(0xF8, 0xE0, 0x10), Color.FromRgb(0x20, 0x22, 0x28) };

    readonly ComboBox _picture, _shape, _turn, _font;
    readonly TextBox _label;
    readonly CheckBox _tray;
    readonly TextBlock _photoName = new();
    readonly FilamentRows _fils;
    readonly List<UIElement> _photoRows = new(), _colorRows = new(), _grayRows = new(), _plainRows = new(), _thickRows = new();
    readonly List<Slider> _see = new();
    readonly List<UIElement> _seeRows = new();
    string? _photo;

    public PuzzleMaker(IMakerHost host) : base(host)
    {
        _fils = new FilamentRows(host, Changed);
        _picture = Choose(("A photo in color", "color"), ("A photo in black and white (a lithophane)", "gray"), ("No photo: plain, with words on top", "plain"));
        _picture.SelectionChanged += (_, _) => ShowPicked();
        _shape = Choose(("Rectangle", "rect"), ("Round", "round"));
        _turn = Choose(("As it is", "0"), ("A quarter turn right", "1"), ("Upside down", "2"), ("A quarter turn left", "3"));
        _label = TextBox();
        _font = FontBox();
        _tray = Check("A tray to keep it in, printed beside it", true);
    }

    string Kind => SizeOf(_picture) is { Length: > 0 } k ? k : "color";
    bool Photo => Kind != "plain";

    public override string? Missing => !Photo || _photo is { Length: > 0 } p && File.Exists(p) ? null : "Choose a photo first.";
    public override string WindowTitle => "Jigsaw puzzle";
    public override string Heading => "Jigsaw puzzle";
    public override string HeaderNote =>
        "Your photo as a jigsaw puzzle, printed put together: the pieces are a small gap apart, so they come off the bed separate. " +
        "In color it takes white, cyan, magenta and yellow, one in each toolhead; in black and white it takes one, and the photo " +
        "shows when you hold the puzzle up to a light. A tray to keep it in prints beside it.";
    public override bool OwnsHeads => true;

    public override void AddRows()
    {
        Row("Picture", _picture);
        var file = FileRow(_photoName, "No photo yet", PickPhoto);
        _photoRows.AddRange([Row("Photo", file), file]);
        _photoRows.AddRange([Row("Turn the photo", _turn), _turn]);
        Row("Shape", _shape);
        _photoRows.AddRange(Num("Longest side", "size", 150, 60, 250, 5));
        _photoRows.AddRange(Num("About how many pieces", "pieces", 20, 4, 144, 1, "0", ""));
        _plainRows.AddRange(Num("Width", "w", 150, 40, 250, 5));
        _plainRows.AddRange(Num("Depth", "d", 100, 40, 250, 5));
        _plainRows.AddRange(Num("Pieces across", "across", 5, 2, 12, unit: ""));
        _plainRows.AddRange(Num("Pieces deep", "back", 4, 2, 12, unit: ""));
        _thickRows.AddRange(Num("Thickness", "thick", 4, 2, 8, 0.5, "0.0"));
        _grayRows.AddRange(Num("Where the photo is dark", "dark", 3.2, 1.6, 5, 0.1, "0.0"));
        _grayRows.AddRange(Num("Where the photo is light", "light", 1, 0.6, 2, 0.1, "0.0"));
        _colorRows.AddRange(Num("Layer height", "layer", 0.08, 0.04, 0.16, 0.04, "0.00"));
        _colorRows.AddRange(Num("Most of each color", "depth", 0.48, 0.16, 1.2, 0.08, "0.00"));
        Num("Gap between pieces", "gap", 0.4, 0.3, 0.8, 0.05, "0.00");
        Num("Shuffle the knobs", "seed", 1, 1, 50, unit: "");
        _plainRows.AddRange([Row("Words on top (optional)", _label), _label, FontRow(_font), _font]);
        Row("", _tray);
        // Row 0 is the puzzle's own filament (white for a photo), 1 to 3 the colors, 4 the words.
        string[] names = ["White", "Cyan", "Magenta", "Yellow", "Words"];
        for (var i = 0; i < names.Length; i++)
        {
            var f = _fils.Add(names[i], Ideal[i], Row);
            if (i is >= 1 and <= 3) _colorRows.AddRange(f.Rows);
            if (i <= 3)
            {
                var rows = Num($"{names[i]} see-through", $"see{i}", i == 0 ? 1.0 : 1.2, 0.2, 6, 0.1, "0.0");
                _colorRows.AddRange(rows);
                _seeRows.AddRange(rows);
                _see.Add(SliderOf($"see{i}"));
            }
        }
        _plainRows.AddRange(_fils.All[4].Rows);
        ShowPicked();
    }

    public override void ShowPicked()
    {
        if (_fils.All.Count == 0) return;
        ShowRows(_photoRows, Photo);
        ShowRows(_plainRows, !Photo);
        ShowRows(_colorRows, Kind == "color");
        ShowRows(_grayRows, Kind == "gray");
        ShowRows(_thickRows, Kind != "gray");
        _fils.All[0].HeadLabel.Text = Kind == "color" ? "White" : "Puzzle";
        Changed();
    }

    /// <summary>The color card measured these colors on white, so their see-through isn't asked.</summary>
    public override void OnChanged()
    {
        if (_fils.All.Count > 0) ShowRows(_seeRows, Kind == "color" && !Enumerable.Range(1, 3).All(i => _fils.MeasuredFor(_fils.All[i])?.OnWhite != null));
    }

    public override void AfterHeads()
    {
        _fils.AfterHeads(4);
        Changed();
    }

    int Turn => int.Parse(SizeOf(_turn) is { Length: > 0 } t ? t : "0", CultureInfo.InvariantCulture);

    void PickPhoto()
    {
        var file = Host.PickFile("A photo for the puzzle", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*");
        if (file == null) return;
        _photo = file;
        _photoName.Text = Path.GetFileName(file);
        _photoName.Foreground = Host.Brush("TextFillColorPrimaryBrush");
        Changed();
    }

    bool Words => _label.Text.Trim().Length > 0;

    /// <summary>The rows whose filaments print, filament 1 first.</summary>
    IEnumerable<FilamentRows.Fil> Used() => Kind switch
    {
        "color" => _fils.All.Take(4),
        "gray" => _fils.All.Take(1),
        _ => Words ? [_fils.All[0], _fils.All[4]] : _fils.All.Take(1),
    };

    public override IReadOnlyList<(int Head, string Preset)>? SliceFilaments() => _fils.Slice(Used());
    public override IReadOnlyList<Color>? FilamentColors => Used().Select(_fils.ColorOf).ToList();

    public override Action<JsonObject>? ProcessTweak => Kind switch
    {
        // Each color is whole layers of the height chosen here: the process (and the object) must use it too.
        "color" => LayerTweak(N("layer")) + ColorPhoto.FrontlitProcess,
        // A lithophane wants solid pieces all the way through, no shells, as the lithophane tile prints.
        // No brim: it would join the pieces.
        "gray" => p => { Generators.LithophaneProcess(p); Set(p, "brim_type", "no_brim"); },
        _ => null,
    };

    static Action<JsonObject> LayerTweak(double layer) => p =>
    {
        var v = layer.ToString("0.###", Inv);
        Set(p, "layer_height", v);
        Set(p, "initial_layer_print_height", Stack.FirstLayer.ToString("0.###", Inv));
    };

    public override Action<string>? AfterJoin => Kind == "color" ? project => Slicer3mf.SetObjectLayerHeight(project, N("layer"), Stack.FirstLayer) : null;

    /// <summary>What to make, read from the rows (on the window's thread).</summary>
    Func<List<GeneratedPart>> Plan()
    {
        if (!Photo)
        {
            var plain = new Puzzle.Spec(N("w"), N("d"), (int)N("across"), (int)N("back"), ShapeOf(_shape) == "round",
                N("thick"), N("gap"), Words ? _label.Text : "", FontOf(_font), _tray.IsChecked == true, (int)N("seed"));
            return () => Puzzle.Make(plain);
        }
        var s = Spec();
        return () => PhotoPuzzle.Make(s);
    }

    PhotoPuzzle.Spec Spec()
    {
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo)) throw new InvalidOperationException("Choose a photo first.");
        var color = Kind == "color";
        ColorPhoto.Spec? inks = null;
        if (color)
        {
            var fils = Enumerable.Range(0, 4).Select(i => new FilamentPainting.Filament(_fils.ColorOf(_fils.All[i]), _see[i].Value, _fils.MeasuredFor(_fils.All[i]))).ToList();
            inks = new ColorPhoto.Spec(N("size"), Turn, N("layer"), N("depth"), fils.Skip(1).ToList(), fils[0], false, 0.8, 0.8, false);
        }
        return new PhotoPuzzle.Spec(photo, Turn, N("size"), (int)N("pieces"), color ? PhotoPuzzle.Kind.Color : PhotoPuzzle.Kind.Gray,
            color ? N("thick") : N("dark"), inks, N("light"), ShapeOf(_shape) == "round", N("gap"), _tray.IsChecked == true, (int)N("seed"));
    }

    public override byte[]? ScreenPicture() => Kind == "color" ? PaintingMaker.Alone(LookFor(Spec()).Look) : null;

    public override List<GeneratedPart> Parts() => Plan()();

    public override Task<List<GeneratedPart>> PartsToSliceAsync()
    {
        var make = Plan();
        return Task.Run(make);
    }

    /// <summary>Pieces across and down, as the photo puzzle will cut them.</summary>
    (int Across, int Back, double W, double D) Cut()
    {
        if (!Photo || _photo is not { Length: > 0 } f || !File.Exists(f)) return ((int)N("across"), (int)N("back"), N("w"), N("d"));
        var (w, d) = PhotoPuzzle.SizeOf(f, Turn, N("size"));
        var (a, b) = PhotoPuzzle.Grid(w, d, (int)N("pieces"));
        return (a, b, w, d);
    }

    public override string MakeNote()
    {
        if (Photo && (_photo is not { Length: > 0 } f || !File.Exists(f))) return "Choose a photo, landscape or portrait.";
        var (a, b, w, d) = Cut();
        var size = $"{a * b} pieces, {a} across and {b} down, {w:0} × {d:0} mm.";
        return Kind switch
        {
            "color" => size + $" White, cyan, magenta and yellow, each from its own toolhead; {N("layer").ToString("0.00", Inv)} mm layers on a 0.2 mm first layer.",
            "gray" => size + " One color, white is best: hold the finished puzzle up to a light to see the photo.",
            _ => size + (Words ? " The words come from their own toolhead." : ""),
        };
    }

    public override string TitleFor()
    {
        var (a, b, _, _) = Cut();
        var what = Photo ? (_photo is { Length: > 0 } f ? Path.GetFileNameWithoutExtension(f) : "photo") : _label.Text.Trim();
        return $"Puzzle {a * b} pieces {what}".Trim();
    }

    public override void Redraw()
    {
        if (!Photo) { base.Redraw(); return; }
        Host.ShowNote("");
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo))
        {
            Host.ShowNoPicture("Choose a photo, landscape or portrait.");
            return;
        }
        try
        {
            var s = Spec();
            Host.ShowPng(PreviewFor(s),
                $"Your photo, and the puzzle {(s.Picture == PhotoPuzzle.Kind.Color ? "as it should look" : "held up to a light")}: {MakeNote()}");
        }
        catch (Exception ex) { Host.ShowNote(PlainError.Text(ex)); }
    }

    /// <summary>The photo beside the puzzle's look (colors as they mix, or the lithophane against a light) with its cuts.</summary>
    internal static byte[] PreviewFor(PhotoPuzzle.Spec s)
    {
        var picture = TextMesh.OnSta(() => { var p = Lithophane.Bitmap(Lithophane.LoadTurned(s.Photo, s.Turn)); p.Freeze(); return p; });
        return PaintingMaker.SideBySide(picture, LookFor(s).Look);
    }

    /// <summary>The puzzle's look with its cuts.</summary>
    static (FilamentPainting.Look Look, Puzzle.Spec Cut) LookFor(PhotoPuzzle.Spec s)
    {
        FilamentPainting.Look look;
        double w, d;
        if (s.Picture == PhotoPuzzle.Kind.Color)
        {
            var ink = s.Inks!;
            var white = Math.Max(0.8, (Math.Floor(s.Thick / ink.LayerHeight + 1e-6) - 3 * Math.Max(1, Math.Round(ink.Depth / ink.LayerHeight))) * ink.LayerHeight);
            var spec = ink with { Size = s.Longest, Turn = s.Turn, WhiteMin = white, WhiteMax = white };
            var plan = ColorPhoto.Work(s.Photo, spec, 160);
            look = ColorPhoto.Looks(plan, spec);
            (w, d) = (plan.Width, plan.Width * plan.Rows / plan.Cols);
        }
        else
        {
            (w, d) = PhotoPuzzle.SizeOf(s.Photo, s.Turn, s.Longest);
            look = GrayLook(s.Photo, s.Turn);
        }
        var (a, b) = PhotoPuzzle.Grid(w, d, s.Pieces);
        var cut = new Puzzle.Spec(w, d, a, b, s.Round, s.Thick, s.Gap, Seed: s.Seed);
        return (WithCuts(look, cut), cut);
    }

    /// <summary>The photo in shades of grey, as the lithophane shows it against a light.</summary>
    static FilamentPainting.Look GrayLook(string photo, int turn)
    {
        var pic = Lithophane.LoadTurned(photo, turn);
        var scale = Math.Min(1, 480.0 / Math.Max(pic.Width, pic.Height));
        int w = Math.Max(1, (int)(pic.Width * scale)), h = Math.Max(1, (int)(pic.Height * scale));
        var rgb = ColorPhoto.Average(pic, w, h);
        var rgba = new byte[w * h * 4];
        for (var i = 0; i < w * h; i++)
        {
            var v = (byte)Math.Round(0.299 * rgb[i * 3] + 0.587 * rgb[i * 3 + 1] + 0.114 * rgb[i * 3 + 2]);
            // A warm light through white plastic.
            (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2], rgba[i * 4 + 3]) = (v, (byte)(v * 0.94), (byte)(v * 0.82), 255);
        }
        return new FilamentPainting.Look(w, h, rgba);
    }

    /// <summary>The look with the puzzle's cuts drawn on it, and nothing outside a round puzzle's edge.</summary>
    static FilamentPainting.Look WithCuts(FilamentPainting.Look look, Puzzle.Spec cut)
    {
        var (board, cuts) = Puzzle.Outline(cut);
        return TextMesh.OnSta(() =>
        {
            int w = look.Width, h = look.Height;
            var bgra = new byte[look.Rgba.Length];
            for (var i = 0; i < w * h; i++) (bgra[i * 4], bgra[i * 4 + 1], bgra[i * 4 + 2], bgra[i * 4 + 3]) = (look.Rgba[i * 4 + 2], look.Rgba[i * 4 + 1], look.Rgba[i * 4], 255);
            var src = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, bgra, w * 4);
            // mm on the bed (y up) to pixels (y down).
            var place = new MatrixTransform(w / cut.Wide, 0, 0, -h / cut.Deep, 0, h);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                var edge = board.Clone();
                edge.Transform = place;
                dc.PushClip(edge);
                dc.DrawImage(src, new Rect(0, 0, w, h));
                var lines = cuts.Clone();
                lines.Transform = place;
                var ink = new SolidColorBrush(Color.FromArgb(190, 20, 20, 24));
                dc.DrawGeometry(ink, new Pen(ink, Math.Max(0.8, w / 360.0)) { LineJoin = PenLineJoin.Round }, lines);
                dc.Pop();
            }
            var rt = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
            rt.Render(dv);
            var px = new byte[w * h * 4];
            rt.CopyPixels(px, w * 4, 0);
            var rgba = new byte[px.Length];
            for (var i = 0; i < w * h; i++)
            {
                // Outside a round puzzle: the page's white.
                var alpha = px[i * 4 + 3] / 255.0;
                byte Mix(byte v) => (byte)Math.Round(v + 255 * (1 - alpha));
                (rgba[i * 4], rgba[i * 4 + 1], rgba[i * 4 + 2], rgba[i * 4 + 3]) = (Mix(px[i * 4 + 2]), Mix(px[i * 4 + 1]), Mix(px[i * 4]), 255);
            }
            return new FilamentPainting.Look(w, h, rgba);
        });
    }

    static void Set(JsonObject o, string key, string value) =>
        o[key] = o[key] is JsonArray a && a.Count > 0 ? new JsonArray(a.Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray()) : JsonValue.Create(value);
}
