using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Name sign: thick letters with one or two outlines behind them, for a wall, a door or a desk.</summary>
public sealed class NameSignMaker : SignMaker
{
    static readonly string[] Scripts = ["Segoe Script", "Brush Script MT", "Lucida Handwriting", "Cooper Black", "Arial Rounded MT Bold", "Ink Free", "Arial Black", "Impact", "Bahnschrift", "Georgia", "Segoe UI"];
    readonly TextBox _line1 = null!, _line2 = null!;
    readonly ComboBox _font = null!, _use = null!;
    readonly CheckBox _middle = null!;

    public NameSignMaker(IMakerHost host) : base(host, 3)
    {
        _line1 = TextBox("Forge");
        _line2 = TextBox();
        _font = FontBox(Scripts);
        _middle = Check("A second outline between", true);
        _use = Choose(("On a wall, with screws", "wall"), ("On a desk, in a foot", "desk"), ("On metal, with magnets", "magnets"), ("With tape", "plain"));
    }

    public override string WindowTitle => "Name sign";
    public override string Heading => "Name sign";
    public override string HeaderNote => "A name in thick letters with colored outlines behind them. The back holds screws or magnets, or it stands on a desk in a foot of its own.";
    protected override bool WithPicture => false;
    protected override int Usable => _middle.IsChecked == true ? 3 : 2;

    protected override List<GeneratedPart> ToShow(List<GeneratedPart> parts) => Signs.Standing(parts);

    public override void AddRows()
    {
        Row("Name", _line1);
        Row("Second line", _line2);
        FontRow(_font);
        Num("Letter height", "cap", 35, 12, 100);
        Num("Outline", "margin", 7, 2, 16, 0.5, "0.0");
        Row("", _middle);
        Num("Back thickness", "thick", 4, 2, 10, 0.2, "0.0");
        Num("Letters stand out", "raise", 4, 1, 15, 0.5, "0.0");
        Row("Goes", _use);
        AddColorRows();
    }

    protected override Signs.Spec Spec() => new(null, 0, _line1.Text, _line2.Text, FontOf(_font), N("cap"), "follow", N("margin"), Thick: N("thick"), Raise: N("raise"),
        Middle: _middle.IsChecked == true, Foot: SizeOf(_use) == "desk",
        Behind: SizeOf(_use) switch { "wall" => Signs.Back.Screws, "magnets" => Signs.Back.BigMagnets, _ => Signs.Back.Plain });

    public override string TitleFor() => $"Name sign {_line1.Text.Trim()}".TrimEnd();
}
