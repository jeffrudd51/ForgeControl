using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Drawer tray: trays of the same size that fill the inside of a drawer.</summary>
public sealed class DrawerMaker : Maker
{
    public DrawerMaker(IMakerHost host) : base(host) { }

    public override string WindowTitle => "Drawer tray";
    public override string Heading => "Drawer tray";
    public override string HeaderNote =>
        "Measure the inside of the drawer. A big drawer is filled with several trays of the same size, and the line under the " +
        "picture says how many to print.";

    public override void AddRows()
    {
        Num("Drawer width", "w", 400, 50, 1000);
        Num("Drawer depth", "d", 300, 50, 800);
        Num("Tray height", "h", 45, 15, 120);
        Num("Compartments across", "across", 2, 1, 10, unit: "in a tray");
        Num("Compartments deep", "back", 2, 1, 10, unit: "in a tray");
    }

    public override List<GeneratedPart> Parts() =>
        Organizers.Tray(Organizers.Plan(N("w"), N("d")), N("h"), (int)N("across"), (int)N("back"));

    public override string MakeNote() => Organizers.Plan(N("w"), N("d")).Text;

    public override string TitleFor() =>
        $"Drawer tray {Organizers.Plan(N("w"), N("d")).TrayWide:0}x{Organizers.Plan(N("w"), N("d")).TrayDeep:0}";
}
