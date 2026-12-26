using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Hooks and shelf brackets that screw to a wall, printed on their side for strength.</summary>
public sealed class HookMaker : SlowMaker
{
    readonly ComboBox _kind = null!, _screw = null!;
    string _was = "hook";

    public HookMaker(IMakerHost host) : base(host)
    {
        _kind = Choose(WallHooks.Kinds);
        _screw = Choose(("4 mm (#8)", "4"), ("3.5 mm (#6)", "3.5"), ("5 mm (#10)", "5"));
    }

    public override string WindowTitle => "Hook or bracket";
    public override string Heading => "Hook or bracket";
    public override string HeaderNote =>
        "Hooks and shelf brackets for two countersunk screws. They print lying on their side with extra walls, so the load pulls " +
        "along the plastic, not between the layers.";

    public override void AddRows()
    {
        Row("Make", _kind);
        Num("Stands out", "reach", 45, 25, 220);
        Num("Width", "wide", 20, 12, 60);
        Row("Screws", _screw);
    }

    public override void OnChanged()
    {
        // A size that suits what was picked, the first time it is.
        var kind = SizeOf(_kind);
        if (kind == _was) return;
        _was = kind;
        SliderOf("reach").Value = kind switch { "bracket" => 150, "cradle" => 90, "coat" => 60, _ => 45 };
        SliderOf("wide").Value = kind switch { "cradle" => 35, "bracket" => 25, _ => 20 };
    }

    protected override Func<Built> Job()
    {
        var spec = new WallHooks.Spec(SizeOf(_kind), N("reach"), N("wide"), double.Parse(SizeOf(_screw), Inv));
        return () => new(WallHooks.Make(spec), "Shown as it prints, on its side. Hang something light on it first, then the real load: how much it holds depends on the plastic, the print and the wall.");
    }

    public override Action<System.Text.Json.Nodes.JsonObject>? ProcessTweak => WallHooks.StrongProcess;

    public override string TitleFor() => $"{(SizeOf(_kind) == "bracket" ? "Shelf bracket" : "Hook")} {N("reach"):0}";
}
