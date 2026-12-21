using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Gears: involute teeth, straight, helical or herringbone, and a second gear that meshes with it.</summary>
public sealed class GearMaker : Maker
{
    readonly ComboBox _shape = null!;

    public GearMaker(IMakerHost host) : base(host) =>
        _shape = Choose(("Straight teeth", "spur"), ("Helical (quieter)", "helical"), ("Herringbone (stays put)", "herringbone"));

    public override string WindowTitle => "Gears";
    public override string Heading => "Gears";
    public override string HeaderNote =>
        "Gears with proper involute teeth, straight, helical or herringbone, and a second gear that meshes with it. Two " +
        "gears mesh when they have the same tooth size; their centers go the distance the line under the picture gives.";

    public override void AddRows()
    {
        Row("Teeth", _shape);
        Num("Tooth size (module)", "mod", 2, 0.8, 5, 0.1, "0.0", "");
        Num("Teeth", "teeth", 20, 8, 150, unit: "");
        Num("Teeth on a second gear", "mate", 0, 0, 150, unit: "(0: none)");
        Num("Thickness", "thick", 8, 2, 40);
        Num("Hole in the middle", "bore", 5, 0, 50, 0.5, "0.0");
    }

    public override List<GeneratedPart> Parts() =>
        Mechanical.Gears(new(N("mod"), (int)N("teeth"), N("thick"), N("bore"), ShapeOf(_shape), (int)N("mate")));

    public override string MakeNote() => N("mate") >= 8
        ? $"Put their centers {N("mod") * (N("teeth") + N("mate")) / 2 + 0.1:0.0} mm apart. Outside widths {N("mod") * (N("teeth") + 2):0.0} and {N("mod") * (N("mate") + 2):0.0} mm."
        : $"{N("mod") * (N("teeth") + 2):0.0} mm across the teeth. Another gear meshes at {N("mod") / 2:0.00} mm × (its teeth + {N("teeth"):0}) from the center.";

    public override string TitleFor() =>
        $"Gear {ShapeOf(_shape)} m{N("mod"):0.#} {N("teeth"):0}T" + (N("mate") >= 8 ? $" and {N("mate"):0}T" : "");
}
