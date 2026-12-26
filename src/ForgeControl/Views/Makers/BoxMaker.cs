using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Box with lid: sized by the inside, with compartments, and a lid that drops in, swings on a hinge or slides.</summary>
public sealed class BoxMaker : Maker
{
    readonly TextBox _label = null!;
    readonly ComboBox _font = null!;
    readonly ComboBox _lid = null!;

    public BoxMaker(IMakerHost host) : base(host)
    {
        _label = TextBox();
        _font = FontBox();
        _lid = Choose(("Drops in", "drop"), ("Hinged", "hinge"), ("Hinged, with a latch", "latch"), ("Slides", "slide"));
    }

    public override string WindowTitle => "Box with lid";
    public override string Heading => "Box with lid";
    public override string HeaderNote =>
        "A box sized by the inside, with compartments and a label on its front if you like. The lid drops in, slides, or swings on a " +
        "hinge, with a latch that snaps shut. For the hinge, push a piece of 1.75 mm filament through the knuckles and trim it.";
    public override string HeadLabel => "Box from";
    public override string? SecondHeadLabel => "Label from";

    public override void AddRows()
    {
        Num("Inside width", "w", 60, 15, 200);
        Num("Inside depth", "d", 40, 15, 200);
        Num("Inside height", "h", 30, 8, 150);
        Num("Compartments across", "across", 1, 1, 8, unit: "");
        Num("Compartments deep", "back", 1, 1, 8, unit: "");
        Row("Lid", _lid);
        Row("Label (optional)", _label);
        FontRow(_font);
    }

    public override List<GeneratedPart> Parts() => SizeOf(_lid) == "slide"
        ? Generators.SlidingBox(N("w"), N("d"), N("h"), _label.Text.Trim(), FontOf(_font), TwoColors, (int)N("across"), (int)N("back"))
        : Generators.Box(N("w"), N("d"), N("h"), _label.Text.Trim(), FontOf(_font), TwoColors, SizeOf(_lid) is "hinge" or "latch", SizeOf(_lid) == "latch",
                         (int)N("across"), (int)N("back"));

    public override string TitleFor() =>
        $"Box {N("w"):0}x{N("d"):0}x{N("h"):0}{SizeOf(_lid) switch { "hinge" => " hinged", "latch" => " latched", "slide" => " sliding", _ => "" }}";
}
