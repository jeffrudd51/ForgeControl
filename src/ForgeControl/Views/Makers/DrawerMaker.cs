using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Drawer tray: trays of the same size that fill the inside of a drawer.</summary>
public sealed class DrawerMaker : Maker
{
    readonly ComboBox _layout = null!;
    readonly TextBox _rows = null!;
    readonly List<UIElement> _sameRows = new(), _mixedRows = new();

    public DrawerMaker(IMakerHost host) : base(host)
    {
        _layout = Choose(("All the same size", "same"), ("Different rows", "rows"), ("Different columns", "columns"));
        _rows = TextBox("1, 4", "How many compartments each one has. 1, 4 is one long slot, then four small ones. Add x2 to make one twice as wide: 1x2, 4.");
    }

    public override string WindowTitle => "Drawer tray";
    public override string Heading => "Drawer tray";
    public override string HeaderNote =>
        "Measure the inside of the drawer. A big drawer is filled with several trays of the same size, and the line under the " +
        "picture says how many to print. For compartments of different sizes, type how many each row has: 1, 4 is one long slot, then " +
        "four small ones. 1x2, 4 makes the long slot twice as wide.";

    public override void AddRows()
    {
        Num("Drawer width", "w", 400, 50, 1000);
        Num("Drawer depth", "d", 300, 50, 800);
        Num("Tray height", "h", 45, 15, 120);
        Row("Compartments", _layout);
        _sameRows.AddRange(Num("Across", "across", 2, 1, 10, unit: "in a tray"));
        _sameRows.AddRange(Num("Deep", "back", 2, 1, 10, unit: "in a tray"));
        _mixedRows.AddRange([Row("In each one", _rows), _rows]);
    }

    public override void ShowPicked()
    {
        ShowRows(_sameRows, SizeOf(_layout) == "same");
        ShowRows(_mixedRows, SizeOf(_layout) != "same");
    }

    public override void OnChanged() => ShowPicked();

    public override List<GeneratedPart> Parts() => SizeOf(_layout) != "same"
        ? Organizers.Tray(Organizers.Plan(N("w"), N("d")), N("h"), Organizers.Rows(_rows.Text), SizeOf(_layout) == "columns")
        : Organizers.Tray(Organizers.Plan(N("w"), N("d")), N("h"), (int)N("across"), (int)N("back"));

    public override string MakeNote() => Organizers.Plan(N("w"), N("d")).Text;

    public override string TitleFor() =>
        $"Drawer tray {Organizers.Plan(N("w"), N("d")).TrayWide:0}x{Organizers.Plan(N("w"), N("d")).TrayDeep:0}";
}
