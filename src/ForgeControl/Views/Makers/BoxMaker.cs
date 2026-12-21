using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Box with lid: sized by the inside, a lid that drops in or swings on a hinge.</summary>
public sealed class BoxMaker : Maker
{
    readonly TextBox _label = null!;
    readonly ComboBox _font = null!;
    readonly CheckBox _hinged = null!;

    public BoxMaker(IMakerHost host) : base(host)
    {
        _label = TextBox();
        _font = FontBox();
        _hinged = Check("Hinged (a filament pin)");
    }

    public override string WindowTitle => "Box with lid";
    public override string Heading => "Box with lid";
    public override string HeaderNote =>
        "A box sized by the inside, with a lid that drops in or swings on a hinge, and an optional label on its front. " +
        "For the hinge, push a piece of 1.75 mm filament through the knuckles as the pin, and trim it.";
    public override string HeadLabel => "Box from";
    public override string? SecondHeadLabel => "Label from";

    public override void AddRows()
    {
        Num("Inside width", "w", 60, 15, 200);
        Num("Inside depth", "d", 40, 15, 200);
        Num("Inside height", "h", 30, 8, 150);
        Row("Lid", _hinged);
        Row("Label (optional)", _label);
        FontRow(_font);
    }

    public override List<GeneratedPart> Parts() =>
        Generators.Box(N("w"), N("d"), N("h"), _label.Text.Trim(), FontOf(_font), TwoColors, _hinged.IsChecked == true);

    public override string TitleFor() =>
        $"Box {N("w"):0}x{N("d"):0}x{N("h"):0}{(_hinged.IsChecked == true ? " hinged" : "")}";
}
