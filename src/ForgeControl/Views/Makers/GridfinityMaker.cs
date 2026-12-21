using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Gridfinity: bins that stand in a baseplate and stack on each other, and the baseplate itself.</summary>
public sealed class GridfinityMaker : Maker
{
    readonly ComboBox _shape = null!;
    readonly CheckBox _ledge = null!, _scoop = null!, _magnets = null!;
    readonly List<UIElement> _binRows = new();

    public GridfinityMaker(IMakerHost host) : base(host)
    {
        _shape = new ComboBox();
        foreach (var (text, tag) in new[] { ("Bin", "bin"), ("Baseplate", "plate") }) _shape.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
        _shape.SelectedIndex = 0;
        _shape.SelectionChanged += (_, _) => { ShowPicked(); Changed(); };
        _ledge = Check("A shelf for a label at the back", true);
        _scoop = Check("A curved front, to slide small parts out", true);
        _magnets = Check("Holes for 6 × 2 mm magnets in the feet");
    }

    public override string WindowTitle => "Gridfinity";
    public override string Heading => "Gridfinity";
    public override string HeaderNote =>
        "Storage on the open Gridfinity grid: bins that stand in a baseplate and stack on each other, 42 mm a square. " +
        "They fit other people's Gridfinity prints too. Print a baseplate for the drawer or shelf, then the bins you need.";

    public override void AddRows()
    {
        Row("What", _shape);
        Num("Squares wide", "w", 2, 1, 6, unit: "");
        Num("Squares deep", "d", 1, 1, 6, unit: "");
        _binRows.AddRange(Num("Height (7 mm steps)", "h", 6, 2, 15, unit: ""));
        _binRows.AddRange(Num("Compartments across", "across", 1, 1, 8, unit: ""));
        _binRows.AddRange(Num("Compartments deep", "back", 1, 1, 8, unit: ""));
        foreach (var box in new[] { _ledge, _scoop, _magnets }) { _binRows.Add(Row("", box)); _binRows.Add(box); }
    }

    public override void ShowPicked() => ShowRows(_binRows, ShapeOf(_shape) == "bin");

    public override List<GeneratedPart> Parts() => ShapeOf(_shape) == "plate"
        ? Organizers.Baseplate((int)N("w"), (int)N("d"))
        : Organizers.Bin(new((int)N("w"), (int)N("d"), (int)N("h"), (int)N("across"), (int)N("back"),
                             _ledge.IsChecked == true, _scoop.IsChecked == true, _magnets.IsChecked == true));

    public override string TitleFor() =>
        $"Gridfinity {(ShapeOf(_shape) == "plate" ? "baseplate" : "bin")} {N("w"):0}x{N("d"):0}{(ShapeOf(_shape) == "plate" ? "" : $"x{N("h"):0}")}";
}
