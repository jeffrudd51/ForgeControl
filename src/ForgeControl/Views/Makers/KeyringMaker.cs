using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Keyring: a rounded tag with raised words and a loop at the top, printed as one piece.</summary>
public sealed class KeyringMaker : Maker
{
    readonly TextBox _line1 = null!;
    readonly ComboBox _font = null!;

    public KeyringMaker(IMakerHost host) : base(host)
    {
        _line1 = TextBox("Keys");
        _font = FontBox();
    }

    public override string WindowTitle => "Keyring";
    public override string Heading => "Keyring";
    public override string HeaderNote => "A rounded tag with raised words and a loop at the top, printed as one piece. The loop takes a split ring.";

    public override void AddRows()
    {
        Row("Words", _line1);
        FontRow(_font);
        Num("Letter height", "cap", 10, 4, 18);
    }

    public override List<GeneratedPart> Parts() => ForgeControl.Services.Makers.Keyring(_line1.Text, FontOf(_font), N("cap"));

    public override string TitleFor() => $"Keyring {_line1.Text.Trim()}";
}
