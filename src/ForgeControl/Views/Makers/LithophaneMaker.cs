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
    readonly CheckBox _frame, _lying, _holder, _holderOnly;
    readonly ComboBox _turn;
    string? _photo;

    public LithophaneMaker(IMakerHost host) : base(host)
    {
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

    public override string WindowTitle => "Lithophane";
    public override string Heading => "Lithophane";
    public override string HeaderNote =>
        "A photo, landscape or portrait, as a thin panel: thick where the photo is dark, thin where it is light, so the picture shows when light " +
        "shines through it. It stands on the bed, with feet at the bottom, and prints in one color. Or tick the holder (it leans the picture back a little): " +
        "a base it slides into, with a shelf behind it for an LED tea light.";
    public override Action<System.Text.Json.Nodes.JsonObject>? ProcessTweak => Generators.LithophaneProcess;

    public override void AddRows()
    {
        Row("Photo", FileRow(_photoName, "No photo yet", PickPhoto));
        Row("Turn the photo", _turn);
        Num("Longest side", "width", 120, 40, 220);
        Num("Thin side", "min", 0.8, 0.6, 2, 0.2, "0.0");
        Num("Thick side", "max", 3, 1.6, 6, 0.2, "0.0");
        Row("", _frame);
        Row("", _lying);
        Row("", _holder);
        Row("", _holderOnly);
        Row("", _sizeNote);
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

    public override List<GeneratedPart> Parts() => Lithophane.Make(_photo ?? throw new InvalidOperationException("Choose a photo first."),
        Width(), N("min"), N("max"), _frame.IsChecked == true, _lying.IsChecked == true, _holder.IsChecked == true,
        _holderOnly.IsChecked == true, Turn);

    public override string TitleFor()
    {
        var photo = _photo is { Length: > 0 } f ? Path.GetFileNameWithoutExtension(f) : "photo";
        return _holderOnly.IsChecked == true ? $"Lithophane holder {photo}" : $"Lithophane {photo}";
    }

    public override void Redraw()
    {
        Host.ShowNoPicture(_photo is { Length: > 0 } photo && File.Exists(photo) ? "" : "Choose a photo to turn into a panel.");
        Host.ShowNote("");
        if (_photo is not { Length: > 0 } file || !File.Exists(file)) return;
        try
        {
            var (w, h) = Shape();
            var tall = MakeChoices.PanelHeight(Width(), w, h);
            var shape = w >= h ? "landscape" : "portrait";
            var stand = _holder.IsChecked == true || _holderOnly.IsChecked == true ? $" The holder is made for its {Width():0} mm width and {tall:0} mm height." : "";
            Host.ShowPng(Lithophane.PreviewPng(file, Turn), $"Your photo, {shape}: the panel is about {Width():0} × {tall:0} mm.{stand}");
        }
        catch (Exception ex) { Host.ShowNote("This picture can't be shown: " + ex.Message); }
    }

    /// <summary>A panel over 100 mm tall can tip over: say so, and offer laying it flat.</summary>
    void ShowSizeNote()
    {
        var text = "";
        if (_lying.IsChecked != true && _holder.IsChecked != true && _holderOnly.IsChecked != true && _photo is { Length: > 0 } photo && File.Exists(photo))
        {
            var (w, ph) = Shape();
            var h = MakeChoices.PanelHeight(Width(), w, ph);
            if (h > 100) text = $"About {h:0} mm tall: a tall panel can tip over. Use a smaller size, or tick Lay flat or the holder.";
        }
        _sizeNote.Text = text;
        _sizeNote.Visibility = text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

}
