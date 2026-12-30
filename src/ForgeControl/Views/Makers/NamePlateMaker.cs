using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Name plate: words on a beveled plate with a frame, a background and bolts, for a door, a wall or a desk.</summary>
public sealed class NamePlateMaker : SignMaker
{
    readonly TextBox _line1, _line2;
    readonly ComboBox _font, _shape, _ground, _back, _front, _use;
    readonly CheckBox _frame, _bolts, _picture;

    public NamePlateMaker(IMakerHost host) : base(host, 3)
    {
        (_line1, _line2) = (TextBox("Your Name"), TextBox());
        _font = FontBox();
        _shape = Choose(("Plate", "bar"), ("Long points", "motel"), ("Round ends", "dogtag"), ("Shield", "shield"), ("Hexagon", "hexagon"), ("Round", "round"), ("Heart", "heart"), ("Follows what's on it", "follow"));
        _ground = Choose(Keyrings.Backgrounds);
        _front = Choose(("Raised", "raised"), ("Smooth, level with the plate", "level"));
        _frame = Check("A frame round the edge", true);
        _bolts = Check("Bolts in the corners", true);
        _picture = Check("Put a picture on it");
        _use = Choose(("On a desk, in a stand", "desk"), ("On a door or a wall", "wall"));
        _back = LogoMaker.BackBox(this);
    }

    public override string WindowTitle => "Name plate";
    public override string Heading => "Name plate";
    public override string HeaderNote => "A beveled plate that stands on a desk in its own stand, or goes on a door or a wall, with a background, a frame and bolts. Three colors give the background its own. Put a logo or a drawing beside the words if you like.";
    protected override bool WithPicture => _picture.IsChecked == true;
    protected override int Usable => WithPicture ? 4 : 3;

    readonly List<UIElement> _wall = new();
    bool Straight => SizeOf(_shape) is "bar" or "motel" or "dogtag";

    bool Desk => SizeOf(_use) == "desk";

    // Only a straight bottom stands in a slot.
    protected override List<GeneratedPart> ToShow(List<GeneratedPart> parts) => Signs.Standing(parts);

    public override void AddRows()
    {
        Row("It goes", _use);
        Row("Line 1", _line1);
        Row("Line 2", _line2);
        FontRow(_font);
        Num("Letter height", "cap", 14, 5, 50);
        Row("Shape", _shape);
        Row("Background", _ground);
        Row("", _frame);
        Row("", _bolts);
        Row("Words", _front);
        Num("Thickness", "thick", 4, 2.4, 8, 0.2, "0.0");
        _wall.AddRange([Row("Back", _back), _back]);
        Row("", _picture);
        AddPictureRows(30, 120);
        AddColorRows();
    }

    public override void OnChanged()
    {
        base.OnChanged();
        ShowRows([_bolts], SizeOf(_shape) == "bar");
        ShowRows(_wall, !Desk);
    }

    protected override Signs.Spec Spec() => new(null, N("pic"), _line1.Text);

    protected override Func<Signs.Spec, Signs.Made> Maker()
    {
        var mine = new Keyrings.Spec(_line1.Text, _line2.Text, Font: FontOf(_font), Cap: N("cap"), Shape: SizeOf(_shape), Loop: "none", Background: SizeOf(_ground), Frame: _frame.IsChecked == true,
            Raised: SizeOf(_front) == "raised", Thick: N("thick"), Bolts: _bolts.IsChecked == true, Behind: Desk ? Signs.Back.Plain : LogoMaker.BackOf(_back), Foot: Desk);
        if (Desk && !Straight) throw new InvalidOperationException("Only the Plate, Long points and Round ends shapes stand on a desk. Pick one of those, or put it on a door or a wall.");
        return s => Keyrings.Make(mine with { Colors = s.Colors, Picture = s.Picture, PictureWide = s.PictureWide, PictureOrder = s.Picture is { } p ? Signs.Order(s, p) : null });
    }

    public override string TitleFor() =>
        $"Name plate {(_line1.Text.Trim().Length > 0 ? _line1.Text.Trim() : _line2.Text.Trim())}".TrimEnd();
}
