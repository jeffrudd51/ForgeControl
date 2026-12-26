using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Logo sign: a simple picture as flat, raised areas of color, for a sign, a coaster or a magnet.</summary>
public sealed class LogoMaker : SignMaker
{
    readonly ComboBox _shape = null!, _back = null!;
    readonly CheckBox _border = null!;

    public LogoMaker(IMakerHost host) : base(host, 4)
    {
        _shape = Choose(("Follows the picture", "follow"), ("Round", "round"), ("Rounded square", "rounded"));
        _border = Check("Raised edge", false, "A raised rim round the plate, as on a coaster");
        _back = BackBox(this);
    }

    /// <summary>What the back can have, for the makers with a plate.</summary>
    internal static ComboBox BackBox(SignMaker maker) => maker.Choices(
        ("Plain", "plain"), ("Two 6 × 2 mm magnets", "small"), ("Two 10 × 3 mm magnets", "big"), ("Two screw slots", "screws"));

    internal static Signs.Back BackOf(ComboBox box) => SizeOf(box) switch
        { "small" => Signs.Back.SmallMagnets, "big" => Signs.Back.BigMagnets, "screws" => Signs.Back.Screws, _ => Signs.Back.Plain };

    public override string WindowTitle => "Logo sign";
    public override string Heading => "Logo sign";
    public override string HeaderNote =>
        "A logo, drawing or clip art as clean raised shapes, in up to four colors: a sign, a coaster or a fridge magnet. Simple " +
        "pictures with flat colors work best. For a photo, use Filament painting or Color photo.";
    protected override bool WithPicture => true;

    public override void AddRows()
    {
        AddPictureRows(90, 230);
        Row("Shape", _shape);
        Num("Edge round it", "margin", 3, 1, 20, 0.5, "0.0");
        Row("", _border);
        Num("Plate thickness", "thick", 3, 1.2, 10, 0.2, "0.0");
        Num("Colors stand out", "raise", 0.8, 0.4, 3, 0.2, "0.0");
        Row("Back", _back);
        AddColorRows();
    }

    protected override Signs.Spec Spec() => new(null, N("pic"), Shape: ShapeOf(_shape), Margin: N("margin"), Border: _border.IsChecked == true,
        Thick: N("thick"), Raise: N("raise"), Behind: BackOf(_back));

    public override string TitleFor() => $"Logo sign {N("pic"):0}";
}
