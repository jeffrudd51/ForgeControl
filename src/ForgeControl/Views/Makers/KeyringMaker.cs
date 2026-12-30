using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Keyring: a tag with words on both sides, a frame, a background and a hole on any side, in one to four colors.</summary>
public sealed class KeyringMaker : SignMaker
{
    readonly TextBox _line1, _line2, _back1, _back2;
    readonly ComboBox _font, _shape, _loop, _ground, _front;
    readonly CheckBox _picture, _frame;

    public KeyringMaker(IMakerHost host) : base(host, 3)
    {
        (_line1, _line2, _back1, _back2) = (TextBox("Keys"), TextBox(), TextBox(), TextBox());
        _font = FontBox();
        _shape = Choose(Keyrings.Shapes);
        _loop = Choose(Keyrings.Sides);
        _ground = Choose(Keyrings.Backgrounds);
        _front = Choose(("Raised", "raised"), ("Smooth, level with the tag", "level"));
        _frame = Check("A frame round the edge", true);
        _picture = Check("Put a picture on it");
    }

    public override string WindowTitle => "Keyring";
    public override string Heading => "Keyring";
    public override string HeaderNote => "A beveled tag with words on both sides and the hole where you want it. Three colors give the background its own. The preview shows the front, and the back below it.";
    protected override bool WithPicture => _picture.IsChecked == true;
    protected override int Usable => WithPicture ? 4 : 3;

    public override void AddRows()
    {
        Row("Front", _line1);
        Row("Front, second line", _line2);
        Row("Back", _back1);
        Row("Back, second line", _back2);
        FontRow(_font);
        Num("Letter height", "cap", 9, 4, 20);
        Row("Tag", _shape);
        Row("Hole", _loop);
        Row("Background", _ground);
        Row("", _frame);
        Row("Words on the front", _front);
        Num("Thickness", "thick", 3.4, 2.4, 6, 0.2, "0.0");
        Row("", _picture);
        AddPictureRows(22, 80);
        AddColorRows();
    }

    protected override Signs.Spec Spec() => new(null, N("pic"), _line1.Text);

    protected override Func<Signs.Spec, Signs.Made> Maker()
    {
        var mine = new Keyrings.Spec(_line1.Text, _line2.Text, _back1.Text, _back2.Text, FontOf(_font), N("cap"), SizeOf(_shape), SizeOf(_loop), SizeOf(_ground),
            _frame.IsChecked == true, SizeOf(_front) == "raised", N("thick"));
        return s => Keyrings.Make(mine with { Colors = s.Colors, Picture = s.Picture, PictureWide = s.PictureWide, PictureOrder = s.Picture is { } p ? Signs.Order(s, p) : null });
    }

    protected override List<GeneratedPart> ToShow(List<GeneratedPart> parts) => Keyrings.BothSides(parts);

    public override string TitleFor() => $"Keyring {_line1.Text.Trim()}".TrimEnd();
}
