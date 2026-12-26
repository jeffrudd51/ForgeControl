using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Keyring: a tag with a loop, with words, a picture or both on it, in one to four colors.</summary>
public sealed class KeyringMaker : SignMaker
{
    readonly TextBox _line1 = null!;
    readonly ComboBox _font = null!, _shape = null!;
    readonly CheckBox _picture = null!;

    public KeyringMaker(IMakerHost host) : base(host, 1)
    {
        _line1 = TextBox("Keys");
        _font = FontBox();
        _shape = Choose(("Rounded", "rounded"), ("Pill", "pill"), ("Round", "round"), ("Heart", "heart"), ("Follows what's on it", "follow"));
        _picture = Check("Put a picture on it");
    }

    public override string WindowTitle => "Keyring";
    public override string Heading => "Keyring";
    public override string HeaderNote => "A tag with raised words, a logo or a drawing, and a loop at the top that takes a split ring. In one color, or up to four.";
    protected override bool WithPicture => _picture.IsChecked == true;

    public override void AddRows()
    {
        Row("Words", _line1);
        FontRow(_font);
        Num("Letter height", "cap", 10, 4, 18);
        Row("Tag", _shape);
        Row("", _picture);
        AddPictureRows(28, 80);
        AddColorRows();
    }

    protected override Signs.Spec Spec() => new(null, N("pic"), _line1.Text, "", FontOf(_font), N("cap"), ShapeOf(_shape),
        ShapeOf(_shape) == "follow" ? 2.4 : 5, Loop: true, Thick: 2.4);

    protected override Func<Built> Job()
    {
        // The plain tag, in one color: exactly the shape it always was.
        if (WithPicture || ColorCount > 1 || ShapeOf(_shape) != "rounded") return base.Job();
        var (words, font, cap) = (_line1.Text, FontOf(_font), N("cap"));
        return () => new(ForgeControl.Services.Makers.Keyring(words, font, cap), "");
    }

    public override string TitleFor() => $"Keyring {_line1.Text.Trim()}".TrimEnd();
}
