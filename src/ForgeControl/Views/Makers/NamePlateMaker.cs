using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Name plate: raised words on a plate, with a picture beside them if you like, in one to four colors.</summary>
public sealed class NamePlateMaker : SignMaker
{
    readonly TextBox _line1 = null!, _line2 = null!;
    readonly ComboBox _font = null!, _shape = null!, _back = null!;
    readonly CheckBox _border = null!, _picture = null!;

    public NamePlateMaker(IMakerHost host) : base(host, 1)
    {
        _line1 = TextBox("Your Name");
        _line2 = TextBox();
        _font = FontBox();
        _shape = Choose(("Rounded", "rounded"), ("Pill", "pill"), ("Round", "round"), ("Heart", "heart"), ("Follows what's on it", "follow"));
        _border = Check("Raised border", true);
        _picture = Check("Put a picture on it");
        _back = LogoMaker.BackBox(this);
    }

    public override string WindowTitle => "Name plate";
    public override string Heading => "Name plate";
    public override string HeaderNote => "A plate with raised letters, and a logo or a drawing beside them if you like. In one color, or up to four.";
    protected override bool WithPicture => _picture.IsChecked == true;

    public override void AddRows()
    {
        Row("Line 1", _line1);
        Row("Line 2", _line2);
        FontRow(_font);
        Num("Letter height", "cap", 10, 4, 40);
        Row("Shape", _shape);
        Row("", _border);
        Row("", _picture);
        AddPictureRows(30, 120);
        Row("Back", _back);
        AddColorRows();
    }

    protected override Signs.Spec Spec() => new(null, N("pic"), _line1.Text, _line2.Text, FontOf(_font), N("cap"), ShapeOf(_shape),
        ShapeOf(_shape) == "follow" ? 4 : 6, _border.IsChecked == true, Behind: LogoMaker.BackOf(_back));

    protected override Func<Built> Job()
    {
        // The plain plate: exactly the shape it always was.
        if (WithPicture || ShapeOf(_shape) != "rounded" || LogoMaker.BackOf(_back) != Signs.Back.Plain) return base.Job();
        var (a, b, font, cap, border, two) = (_line1.Text.Trim(), _line2.Text.Trim(), FontOf(_font), N("cap"), _border.IsChecked == true, ColorCount > 1);
        return () => a.Length == 0 && b.Length == 0
            ? throw new InvalidOperationException("Type the text for the plate.")
            : new(Generators.NamePlate(a.Length > 0 ? a : b, a.Length > 0 ? b : "", font, cap, border, two), "", Signs.Usual);
    }

    public override string TitleFor() =>
        $"Name plate {(_line1.Text.Trim().Length > 0 ? _line1.Text.Trim() : _line2.Text.Trim())}".TrimEnd();
}
