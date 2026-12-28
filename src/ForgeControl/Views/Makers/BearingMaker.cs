using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>A roller bearing that prints in one go.</summary>
public sealed class BearingMaker : SlowMaker
{
    readonly ComboBox _size;

    public BearingMaker(IMakerHost host) : base(host)
    {
        _size = Choose([.. Bearings.Sizes.Select(s => ($"{s.Name}: {s.Bore:0} × {s.Outside:0} × {s.Wide:0} mm", s.Name)), ("Your own size", "own")]);
    }

    public override string WindowTitle => "Bearing";
    public override string Heading => "Bearing";
    public override string HeaderNote =>
        "A roller bearing that comes off the plate in one piece, ready to turn, with nothing to put together. In the usual sizes, or your own. " +
        "Good for turntables, wheels and toys; for speed or heavy loads, use a metal one.";

    readonly List<System.Windows.UIElement> _own = new();

    public override void AddRows()
    {
        Row("Size", _size);
        _own.AddRange(Num("Hole", "bore", 20, 4, 150));
        _own.AddRange(Num("Outside", "outside", 60, 18, 240));
        _own.AddRange(Num("Width", "wide", 10, 6, 40));
        Num("Gap", "gap", 0.2, 0.1, 0.4, 0.05, "0.00");
        ShowPicked();
    }

    public override void ShowPicked() => ShowRows(_own, SizeOf(_size) == "own");
    public override void OnChanged() => ShowPicked();

    Bearings.Size Picked() => SizeOf(_size) == "own" ? new("own", N("bore"), N("outside"), N("wide")) : Bearings.Named(SizeOf(_size));

    protected override Func<Built> Job()
    {
        var (size, gap) = (Picked(), N("gap"));
        return () => new(Bearings.Make(size, gap), $"{Bearings.Plan(size, gap).Count} rollers. Work it loose by hand once it has cooled. If it's stuck, use a bigger gap; if it rattles, a smaller one.");
    }

    public override string TitleFor() => Picked() is var s && s.Name == "own" ? $"Bearing {s.Bore:0}x{s.Outside:0}x{s.Wide:0}" : $"Bearing {s.Name}";
}
