using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Box with lid: sized by the inside, with compartments, a finish on its sides and lid, and four kinds of lid.</summary>
public sealed class BoxMaker : SignMaker
{
    readonly TextBox _label, _top;
    readonly ComboBox _font, _lid, _finish;

    public BoxMaker(IMakerHost host) : base(host, 3)
    {
        (_label, _top) = (TextBox(), TextBox());
        _font = FontBox();
        _lid = Choose(("Drops in", "drop"), ("Hinged", "hinge"), ("Hinged, with a latch", "latch"), ("Slides", "slide"));
        _finish = Choose(Finishes.Kinds);
    }

    public override string WindowTitle => "Box with lid";
    public override string Heading => "Box with lid";
    public override string HeaderNote =>
        "Sized by the inside, with framed panels on its sides and your words on the front and the lid. The lid drops in, slides, or swings on a " +
        "hinge, with a latch that snaps shut. For the hinge, push a piece of 1.75 mm filament through the knuckles and trim it.";
    protected override bool WithPicture => false;
    protected override int Usable => 3;
    protected override string[] ColorNames => ["Box", "Words and frames", "Finish color", ""];

    public override void AddRows()
    {
        Num("Inside width", "w", 60, 15, 200);
        Num("Inside depth", "d", 40, 15, 200);
        Num("Inside height", "h", 30, 8, 150);
        Num("Compartments across", "across", 1, 1, 8, unit: "");
        Num("Compartments deep", "back", 1, 1, 8, unit: "");
        Row("Lid", _lid);
        Row("Finish", _finish);
        Row("On the front", _label);
        Row("On the lid", _top);
        FontRow(_font);
        AddColorRows();
    }

    protected override Signs.Spec Spec() => new();

    protected override Func<Signs.Spec, Signs.Made> Maker()
    {
        var mine = new Boxes.Spec(N("w"), N("d"), N("h"), _label.Text, _top.Text, FontOf(_font), SizeOf(_lid), SizeOf(_finish), (int)N("across"), (int)N("back"));
        return s => Signs.Of(Boxes.Box(mine with { Colors = s.Colors }));
    }

    protected override List<GeneratedPart> ToShow(List<GeneratedPart> parts) => Boxes.ToShow(parts);

    public override string TitleFor() =>
        $"Box {N("w"):0}x{N("d"):0}x{N("h"):0}{SizeOf(_lid) switch { "hinge" => " hinged", "latch" => " latched", "slide" => " sliding", _ => "" }}";
}
