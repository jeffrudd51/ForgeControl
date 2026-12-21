using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Cookie cutter: a closed cutter with a lip to press, in a round, heart or star shape.</summary>
public sealed class CookieCutterMaker : Maker
{
    readonly ComboBox _shape = null!;

    public CookieCutterMaker(IMakerHost host) : base(host)
    {
        _shape = Choose(("Round", "round"), ("Heart", "heart"), ("Star", "star"));
    }

    public override string WindowTitle => "Cookie cutter";
    public override string Heading => "Cookie cutter";
    public override string HeaderNote => "A closed cutter with a lip to press, in a round, heart or star shape. Turn it over to cut: the lip goes on top.";

    public override void AddRows()
    {
        Row("Shape", _shape);
        Num("Width", "width", 80, 40, 160);
        Num("Wall", "wall", 1.2, 0.8, 2.4, 0.2, "0.0");
        Num("Height", "height", 20, 10, 30);
    }

    public override List<GeneratedPart> Parts() => ForgeControl.Services.Makers.CookieCutter(ShapeOf(_shape), N("width"), N("wall"), N("height"));

    public override string TitleFor() => $"Cookie cutter {ShapeOf(_shape)} {N("width"):0}";
}
