using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Drawer handle: a bar pull at the drawer's hole spacing, or a knob, in a few styles, that screws on from inside.</summary>
public sealed class HandleMaker : Maker
{
    readonly ComboBox _style = null!;
    readonly CheckBox _m3 = null!;
    UIElement[] _spacingRow = [];

    public HandleMaker(IMakerHost host) : base(host)
    {
        _style = Choose(Mechanical.HandleStyles.Select(h => (h.Name, h.Tag)).ToArray());
        _style.SelectionChanged += (_, _) => ShowRows(_spacingRow, !Knob);
        _m3 = Check("M3 screws (M4 if not ticked)");
    }

    string Style => (_style.SelectedItem as ComboBoxItem)?.Tag as string ?? "bar";
    bool Knob => Mechanical.IsKnob(Style);

    public override string WindowTitle => "Drawer handle";
    public override string Heading => "Drawer handle";
    public override string HeaderNote =>
        "A pull or a knob, in many styles. For a pull, measure between the centers of your drawer's holes (handles are " +
        "sold at 64, 96 and 128 mm). None needs supports: most pulls print on their side, so they're strong where you " +
        "pull. Each leg has a pilot hole: drive the screw through the drawer front into it, and it cuts its own thread. " +
        "The bolted-through bar on blocks takes screws from the front instead, with nuts inside the drawer.";

    public override void AddRows()
    {
        Row("Style", _style);
        _spacingRow = Num("Hole spacing", "spacing", 96, 32, 256);
        Num("Stands out", "out", 30, 18, 60);
        Num("Grip width", "wide", 16, 12, 60);
        Row("", _m3);
        ShowRows(_spacingRow, !Knob);
    }

    Mechanical.HandleSpec Spec()
    {
        // A knob's "grip width" is its size across: twice a bar's width reads right on the same slider.
        var wide = Knob ? N("wide") * 2 : N("wide");
        return new(Knob ? 0 : N("spacing"), N("out"), wide, _m3.IsChecked == true ? 3 : 4, Style);
    }

    public override List<GeneratedPart> Parts() => Mechanical.DrawerHandle(Spec());

    /// <summary>The handle as it sits on a drawer front, not as it lies on the bed.</summary>
    public override void Redraw()
    {
        try
        {
            var s = Spec();
            var fitted = Mechanical.HandleAsFitted(s, Parts()[0].Mesh);
            var board = Color.FromRgb(0xE4, 0xE0, 0xD8);
            Host.ShowPng(Generators.PreviewOf([(fitted, Host.PartColors()[0], 0), (Mechanical.DrawerBoard(fitted), board, 0)]), MakeNote());
            Host.ShowNote("");
        }
        catch (Exception ex) { Host.ShowNote(PlainError.Text(ex)); }
    }

    public override string MakeNote()
    {
        var s = Spec();
        if (Knob) return $"One M{s.Screw} screw, as long as the drawer front is thick plus about 10 mm.";
        if (s.Style == "bolted")
            return $"Two M{s.Screw} machine screws from the front, as long as the drawer front is thick plus {Mechanical.BoltSeat(s):0} mm, " +
                   "with a washer and nut on each inside the drawer.";
        if (s.Style == "cup")
            return $"Two small wood screws (M{s.Screw} size, about 16 mm long) through the plate's holes into the drawer front.";
        var screws = $"Two M{s.Screw} screws, as long as the drawer front is thick plus about 10 mm.";
        if (s.Style == "label")
        {
            var (l, h) = Mechanical.LabelCard(s);
            return $"{screws} Cut the label {l:0} × {h:0} mm, card or thick paper, and slide it in from the top edge.";
        }
        var grip = Mechanical.PrintsOnSide(s.Style) ? Mechanical.PullThick : Mechanical.HandleGrip;
        return $"{screws} There's {s.Out - grip:0} mm behind the grip for your fingers.";
    }

    public override string TitleFor() => Knob ? $"Drawer knob {N("wide") * 2:0}" : $"Drawer handle {N("spacing"):0}";
}
