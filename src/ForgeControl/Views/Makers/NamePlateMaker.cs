using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Name plate: raised words on a plate, in one color or two.</summary>
public sealed class NamePlateMaker : Maker
{
    readonly TextBox _line1 = null!, _line2 = null!;
    readonly ComboBox _font = null!;
    readonly CheckBox _border = null!;

    public NamePlateMaker(IMakerHost host) : base(host)
    {
        _line1 = TextBox("Your Name");
        _line2 = TextBox();
        _font = FontBox();
        _border = Check("Raised border", true);
    }

    public override string WindowTitle => "Name plate";
    public override string Heading => "Name plate";
    public override string HeaderNote => "A plate with raised letters, in one color or with the letters in a second.";
    public override string HeadLabel => "Plate from";
    public override string? SecondHeadLabel => "Letters from";

    public override void AddRows()
    {
        Row("Line 1", _line1);
        Row("Line 2", _line2);
        FontRow(_font);
        Num("Letter height", "cap", 10, 4, 40);
        Row("", _border);
    }

    public override List<GeneratedPart> Parts()
    {
        var a = _line1.Text.Trim();
        var b = _line2.Text.Trim();
        if (a.Length == 0 && b.Length == 0) throw new InvalidOperationException("Type the text for the plate.");
        return Generators.NamePlate(a.Length > 0 ? a : b, a.Length > 0 ? b : "", FontOf(_font), N("cap"),
                                   _border.IsChecked == true, TwoColors);
    }

    public override string TitleFor() =>
        $"Name plate {(_line1.Text.Trim().Length > 0 ? _line1.Text.Trim() : _line2.Text.Trim())}";
}
