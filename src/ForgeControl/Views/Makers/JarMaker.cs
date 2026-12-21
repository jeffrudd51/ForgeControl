using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Screw-top jar: a round jar and its lid, which screws on.</summary>
public sealed class JarMaker : Maker
{
    readonly CheckBox _grip = null!;

    public JarMaker(IMakerHost host) : base(host) => _grip = Check("Ridges round the lid, to grip", true);

    public override string WindowTitle => "Screw-top jar";
    public override string Heading => "Screw-top jar";
    public override string HeaderNote =>
        "A round jar and its lid, which screws on. The lid prints top down, beside the jar. The neck carries the thread, " +
        "so the mouth is a little narrower than the inside; the line under the picture says how wide.";

    public override void AddRows()
    {
        Num("Inside width", "w", 70, 25, 150);
        Num("Height", "h", 80, 35, 220);
        Row("", _grip);
    }

    public override List<GeneratedPart> Parts() => Mechanical.Jar(new(N("w"), N("h"), _grip.IsChecked == true));

    public override string MakeNote() => $"The mouth is {Mechanical.Mouth(N("w")):0} mm across inside. Screw the lid on gently the first time.";

    public override string TitleFor() => $"Jar {N("w"):0}x{N("h"):0}";
}
