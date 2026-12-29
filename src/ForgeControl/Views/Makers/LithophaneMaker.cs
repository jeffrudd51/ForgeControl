using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views.Makers;

/// <summary>Lithophane: a photo as a thin panel, thick where the photo is dark and thin where it is light.</summary>
public sealed class LithophaneMaker : Maker
{
    readonly TextBlock _photoName = new(), _sizeNote = null!;
    readonly TextBlock[] _moreNames = [new(), new(), new()];
    readonly string?[] _more = new string?[3];
    readonly CheckBox _frame, _lying, _holder, _holderOnly;
    readonly ComboBox _turn;
    readonly ComboBox _what, _form;
    readonly CheckBox _base;
    readonly List<UIElement> _pictureRows = new(), _frameRows = new(), _whatRows = new(), _panelRows = new(), _lampRows = new(), _highRows = new(), _moreRows = new();
    string? _photo;

    public LithophaneMaker(IMakerHost host) : base(host)
    {
        _what = Choose(LightFrame.Choices);
        _what.SelectionChanged += (_, _) => ShowPicked();
        _form = Choose(LithophaneShapes.Choices);
        _form.SelectionChanged += (_, _) => FormPicked();
        _base = Check("A base for it to stand in", true);
        _turn = Choose(("As it is", "0"), ("A quarter turn right", "1"), ("Upside down", "2"), ("A quarter turn left", "3"));
        _frame = Check("A 4 mm frame around it", true);
        _lying = Check("Lay flat (can't fall over; the picture shows its steps)");
        _holder = Check("A holder to stand it in, with room behind for a tea light (the picture prints lying flat)");
        _holderOnly = Check("Just the holder (for a big panel that can't share a plate with it)");
        _sizeNote = new TextBlock
        {
            Style = Host.Caption, TextWrapping = TextWrapping.Wrap,
            Foreground = Colors2.Amber, Margin = new Thickness(0, 0, 0, 8), Visibility = Visibility.Collapsed,
        };
    }

    public override string? Missing => _photo is { Length: > 0 } p && File.Exists(p) ? null : "Choose a photo first.";
    public override string WindowTitle => "Lithophane";
    public override string Heading => "Lithophane";
    public override string HeaderNote =>
        "A photo, landscape or portrait, as a thin panel: thick where the photo is dark, thin where it is light, so the picture shows when light " +
        "shines through it. It stands on the bed, with feet at the bottom, and prints in one color. Or tick the holder (it leans the picture back a little): " +
        "a base it slides into, with a shelf behind it for an LED tea light. Or make a light frame for it, with room for a USB LED board. " +
        "It can also be a curved panel that stands by itself, a lamp shade, a ball, a column or a box with up to four photos round it, or a heart or a circle to hang in a window.";
    public override Action<System.Text.Json.Nodes.JsonObject>? ProcessTweak => Frame != null ? null : Generators.LithophaneProcess;

    /// <summary>A shape other than the flat panel, or null.</summary>
    string? Form => SizeOf(_form) is { Length: > 0 } f && f != "flat" ? f : null;

    /// <summary>The light frame is picked: "frame" (all of it), "front" or "back". Null: the picture.</summary>
    string? Frame => Form == null && SizeOf(_what) is { Length: > 0 } w && w != "picture" ? w : null;

    public override void AddRows()
    {
        Row("Shape", _form);
        _whatRows.AddRange([Row("What to make", _what), _what]);
        Row("Photo", FileRow(_photoName, "No photo yet", PickPhoto));
        for (var i = 0; i < _more.Length; i++)
        {
            var k = i;
            var pick = FileRow(_moreNames[k], "None", () => PickMore(k));
            _moreRows.AddRange([Row(new[] { "Second photo", "Third photo", "Fourth photo" }[k], pick), pick]);
        }
        Row("Turn the photo", _turn);
        _width = (TextBlock)Num("Longest side", "width", 120, 40, 220)[0];
        _highRows.AddRange(Num("Height", "high", 110, 40, 220));
        Num("Thin side", "min", 0.8, 0.6, 2, 0.2, "0.0");
        Num("Thick side", "max", 3, 1.6, 6, 0.2, "0.0");
        _panelRows.AddRange([Row("", _frame), _frame]);
        _lampRows.AddRange([Row("", _base), _base]);
        foreach (var c in new[] { _lying, _holder, _holderOnly }) _pictureRows.AddRange([Row("", c), c]);
        Row("", _sizeNote);
        _frameRows.AddRange(Num("LED board, long side", "boardL", 156, 60, 250));
        _frameRows.AddRange(Num("LED board, short side", "boardS", 120, 40, 250));
        ShowPicked();
    }

    public override void ShowPicked()
    {
        if (_frameRows.Count == 0) return;
        ShowRows(_whatRows, Form == null);
        ShowRows(_panelRows, Form == null);
        ShowRows(_highRows, Form is "lamp" or "column" or "six" or "box");
        ShowRows(_lampRows, Form == "lamp" || LithophaneShapes.Holds(Form));
        ShowRows(_moreRows, LithophaneShapes.Holds(Form));
        ShowRows(_pictureRows, Form == null && Frame == null);
        ShowRows(_frameRows, Frame != null);
        Changed();
    }

    TextBlock _width = null!;

    /// <summary>A size that suits the shape, the moment it is picked.</summary>
    void FormPicked()
    {
        if (_frameRows.Count == 0) return;
        _width.Text = Form switch { "lamp" or "ball" or "column" or "six" or "box" => "Width across", "curved" => "Width along the curve", "heart" or "round" => "Width", _ => "Longest side" };
        SliderOf("width").Value = Form switch { "lamp" => 90, "ball" => 120, "column" => 80, "six" => 90, "box" => 90, "curved" => 150, "heart" or "round" => 100, _ => 120 };
        SliderOf("high").Value = Form switch { "column" or "six" => 180, "box" => 90, _ => 110 };
        ShowPicked();
    }

    LithophaneShapes.Spec FormSpec() => new(Form!, N("width"), N("high"), N("min"), N("max"), _base.IsChecked == true, Turn, _more.Where(f => f != null && File.Exists(f)).Select(f => f!).ToList());

    /// <summary>One more photo to go round it; no pick takes the one there away.</summary>
    void PickMore(int k)
    {
        var file = Host.PickFile("Another photo", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*");
        _more[k] = file;
        _moreNames[k].Text = file == null ? "None" : Path.GetFileName(file);
        Changed();
    }

    LightFrame.Spec FrameSpec()
    {
        var (w, h) = Shape();
        if (w <= 0) throw new InvalidOperationException("Choose the picture's photo first.");
        // Without its 4 mm frame the panel has a plain 3 mm strip under the picture.
        return new(Width(), MakeChoices.PanelHeight(Width(), w, h) + (_frame.IsChecked == true ? 0 : 3), N("max"), N("boardL"), N("boardS"));
    }

    public override void OnChanged() => ShowSizeNote();

    void PickPhoto()
    {
        var file = Host.PickFile("A photo to make", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*");
        if (file == null) return;
        _photo = file;
        _photoName.Text = Path.GetFileName(file);
        _photoName.Foreground = Host.Brush("TextFillColorPrimaryBrush");
        Changed();
    }

    int Turn => int.Parse(SizeOf(_turn) is { Length: > 0 } t ? t : "0", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The photo's shape once turned: (0, 0) with no photo.</summary>
    (int W, int H) Shape() => _photo is { Length: > 0 } p && File.Exists(p) ? Lithophane.ShapeOf(p, Turn) : (0, 0);

    /// <summary>The panel's width for the longest side asked: the longest side itself for a landscape photo, less for a portrait one.</summary>
    double Width()
    {
        var (w, h) = Shape();
        return w <= 0 || h <= 0 || w >= h ? N("width") : Math.Max(20, N("width") * w / h);
    }

    public override List<GeneratedPart> Parts() => Form != null ? LithophaneShapes.Make(_photo ?? throw new InvalidOperationException("Choose a photo first."), FormSpec()) : Frame is { } what ? LightFrame.Make(FrameSpec(), what) : Lithophane.Make(_photo ?? throw new InvalidOperationException("Choose a photo first."),
        Width(), N("min"), N("max"), _frame.IsChecked == true, _lying.IsChecked == true, _holder.IsChecked == true,
        _holderOnly.IsChecked == true, Turn);

    public override string TitleFor()
    {
        var photo = _photo is { Length: > 0 } f ? Path.GetFileNameWithoutExtension(f) : "photo";
        if (Form is { } form) return $"Lithophane {(form == "lamp" ? "lamp" : form)} {photo}";
        if (Frame is { } what) return what switch { LightFrame.Back => $"Light frame back {photo}", LightFrame.Front => $"Light frame front {photo}", _ => $"Light frame {photo}" };
        return _holderOnly.IsChecked == true ? $"Lithophane holder {photo}" : $"Lithophane {photo}";
    }

    public override void Redraw()
    {
        Host.ShowNoPicture(_photo is { Length: > 0 } photo && File.Exists(photo) ? "" : "Choose a photo to turn into a panel.");
        Host.ShowNote("");
        if (_photo is not { Length: > 0 } file || !File.Exists(file)) return;
        if (Form is { } form) { DrawForm(file, FormSpec(), form); return; }
        if (Frame is { } what)
        {
            try
            {
                var spec = FrameSpec();
                Host.ShowPng(LightFrame.Preview(LightFrame.Make(spec, what), Host.PartColors().FirstOrDefault()),
                    LightFrame.Note(spec) + " Print the picture with Lay flat ticked and no holder.");
            }
            catch (Exception ex) { Host.ShowNote(PlainError.Text(ex)); }
            return;
        }
        try
        {
            var (w, h) = Shape();
            var tall = MakeChoices.PanelHeight(Width(), w, h);
            var shape = w >= h ? "landscape" : "portrait";
            var stand = _holder.IsChecked == true || _holderOnly.IsChecked == true ? $" The holder is made for its {Width():0} mm width and {tall:0} mm height." : "";
            Host.ShowPng(Lithophane.PreviewPng(file, Turn), $"Your photo, {shape}: the panel is about {Width():0} × {tall:0} mm.{stand}");
        }
        catch (Exception ex) { Host.ShowNote("This picture can't be shown: " + PlainError.Text(ex)); }
    }

    int _drawing;

    /// <summary>The other shapes are drawn as they print; working one out takes a moment.</summary>
    async void DrawForm(string file, LithophaneShapes.Spec spec, string form)
    {
        var turn = ++_drawing;
        try
        {
            var colors = Host.PartColors();
            var png = await Task.Run(() => Generators.Preview(LithophaneShapes.Make(file, spec), colors));
            if (turn != _drawing || Form != form) return;
            Host.ShowPng(png, form switch
            {
                "curved" => "It stands on its own, printed upright. The picture is on the outside of the curve: put a light behind it.",
                "ball" => "The photos go round the ball. Use an LED light only: a candle or a hot bulb melts it.",
                "column" or "six" or "box" => "The photos go round it in turn; with one photo it is on every side. Use an LED light only: a candle or a hot bulb melts it.",
                "lamp" => "The photo's middle is cut to go all the way round. Use an LED light only: a candle or a hot bulb melts it.",
                _ => "The photo's middle, cut to the shape. It prints lying flat; hang it in a window or in front of a light.",
            });
        }
        catch (Exception ex) { if (turn == _drawing) Host.ShowNote(PlainError.Text(ex)); }
    }

    /// <summary>A panel over 100 mm tall can tip over: say so, and offer laying it flat.</summary>
    void ShowSizeNote()
    {
        var text = "";
        if (Form == null && Frame == null && _lying.IsChecked != true && _holder.IsChecked != true && _holderOnly.IsChecked != true && _photo is { Length: > 0 } photo && File.Exists(photo))
        {
            var (w, ph) = Shape();
            var h = MakeChoices.PanelHeight(Width(), w, ph);
            if (h > 100) text = $"About {h:0} mm tall: a tall panel can tip over. Use a smaller size, or tick Lay flat or the holder.";
        }
        _sizeNote.Text = text;
        _sizeNote.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

}
