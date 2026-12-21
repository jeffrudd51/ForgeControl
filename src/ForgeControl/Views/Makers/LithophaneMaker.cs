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
    string? _photo;
    string? _sizedPhoto;
    int _photoW, _photoH;

    public LithophaneMaker(IMakerHost host) : base(host)
    {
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
        "A photo as a thin panel: thick where the photo is dark, thin where it is light, so the picture shows when light " +
        "shines through it. It stands on the bed, with feet at the bottom, and prints in one color. Or tick the holder (it leans the picture back a little): " +
        "a base it slides into, with a shelf behind it for an LED tea light.";
    public override Action<System.Text.Json.Nodes.JsonObject>? ProcessTweak => Generators.LithophaneProcess;

    public override void AddRows()
    {
        Row("Photo", FileRow(_photoName, "No photo yet", PickPhoto));
        Num("Width", "width", 120, 40, 220);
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

    public override List<GeneratedPart> Parts() => Lithophane.Make(_photo ?? throw new InvalidOperationException("Choose a photo first."),
        N("width"), N("min"), N("max"), _frame.IsChecked == true, _lying.IsChecked == true, _holder.IsChecked == true,
        _holderOnly.IsChecked == true);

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
        var bad = Host.ShowPhoto(file, "Your photo. The panel is as tall as the photo's shape allows.");
        if (bad != null) Host.ShowNote("This picture can't be shown: " + bad);
    }

    /// <summary>A panel over 100 mm tall can tip over: say so, and offer laying it flat.</summary>
    void ShowSizeNote()
    {
        var text = "";
        if (_lying.IsChecked != true && _holder.IsChecked != true && _holderOnly.IsChecked != true && _photo is { Length: > 0 } photo && File.Exists(photo))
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
}
