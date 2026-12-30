using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Screw-top jar: a round jar with a finish and a label, and its lid, which screws on.</summary>
public sealed class JarMaker : SignMaker
{
    readonly CheckBox _grip;
    readonly TextBox _label, _top;
    readonly ComboBox _font, _finish;

    public JarMaker(IMakerHost host) : base(host, 3)
    {
        _grip = Check("Ridges round the lid, to grip", true);
        (_label, _top) = (TextBox(), TextBox());
        _font = FontBox();
        _finish = Choose(Finishes.Kinds);
    }

    public override string WindowTitle => "Screw-top jar";
    public override string Heading => "Screw-top jar";
    public override string HeaderNote =>
        "A round jar with a label and a finish all the way round, and a lid that screws on. The lid prints top down, beside the jar. The neck " +
        "carries the thread, so the mouth is a little narrower than the inside; the line under the picture says how wide.";
    protected override bool WithPicture => false;
    protected override int Usable => 3;
    protected override string[] ColorNames => ["Jar", "Words and frames", "Finish color", ""];

    public override void AddRows()
    {
        Num("Inside width", "w", 70, 25, 150);
        Num("Height", "h", 80, 35, 220);
        Row("Finish", _finish);
        Row("On the jar", _label);
        Row("On the lid", _top);
        FontRow(_font);
        Row("", _grip);
        AddColorRows();
    }

    protected override Signs.Spec Spec() => new();

    protected override Func<Signs.Spec, Signs.Made> Maker()
    {
        var mine = new Boxes.JarSpec(N("w"), N("h"), _label.Text, _top.Text, FontOf(_font), SizeOf(_finish), _grip.IsChecked == true);
        return s => Signs.Of(Boxes.Jar(mine with { Colors = s.Colors }), $"The mouth is {Mechanical.Mouth(mine.Inside):0} mm across inside. Screw the lid on gently the first time.");
    }

    protected override List<GeneratedPart> ToShow(List<GeneratedPart> parts) => Boxes.ToShow(parts);

    public override string TitleFor() => $"Jar {N("w"):0}x{N("h"):0}";
}
