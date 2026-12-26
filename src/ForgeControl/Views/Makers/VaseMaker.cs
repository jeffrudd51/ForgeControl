using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Vase or planter: ribs, facets or waves on a few outlines; a planter has drain holes and a tray.</summary>
public sealed class VaseMaker : SlowMaker
{
    readonly ComboBox _kind = null!, _look = null!, _outline = null!;

    public VaseMaker(IMakerHost host) : base(host)
    {
        _kind = Choose(("Vase", "vase"), ("Vase, one thin wall", "thin"), ("Planter with a tray", "planter"));
        _look = Choose(Vases.Looks);
        _outline = Choose(Vases.Outlines);
    }

    public override string WindowTitle => "Vase or planter";
    public override string Heading => "Vase or planter";
    public override string HeaderNote =>
        "A vase, or a planter with drain holes and a tray to stand in. One thin wall prints in a single line that climbs round and " +
        "round, so there's no seam: quick and very smooth, for dried flowers.";

    public override void AddRows()
    {
        Row("Make", _kind);
        Row("Sides", _look);
        Row("Outline", _outline);
        Num("Width", "wide", 100, 50, 220, 5);
        Num("Height", "high", 160, 40, 250, 5);
    }

    protected override Func<Built> Job()
    {
        var kind = SizeOf(_kind);
        var spec = new Vases.Spec(SizeOf(_look), SizeOf(_outline), N("wide"), N("high"), kind == "planter", kind == "thin");
        var note = kind switch
        {
            "thin" => "Shown solid: it prints as one thin wall with a bottom. Don't fill it with water.",
            "planter" => "The pot stands on ribs in its tray, so the water runs out.",
            _ => "Fill it with water over a sink the first time, and wait a while: a printed wall can seep.",
        };
        return () => new(Vases.Make(spec), note);
    }

    public override Action<System.Text.Json.Nodes.JsonObject>? ProcessTweak => SizeOf(_kind) == "thin" ? Vases.SpiralProcess : null;

    public override string TitleFor() => $"{(SizeOf(_kind) == "planter" ? "Planter" : "Vase")} {SizeOf(_look)} {N("wide"):0}x{N("high"):0}";
}
