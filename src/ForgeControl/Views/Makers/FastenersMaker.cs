using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Bolts, nuts and washers in metric sizes, with the thread cut a little smaller (the play).</summary>
public sealed class FastenersMaker : Maker
{
    readonly ComboBox _shape = null!, _size = null!, _head, _nut;
    readonly List<UIElement> _boltRows = new(), _nutRows = new();

    public FastenersMaker(IMakerHost host) : base(host)
    {
        _shape = new ComboBox();
        foreach (var (text, tag) in new[] { ("A bolt, its nut and a washer", "set"), ("Bolts", "bolt"), ("Nuts", "nut"), ("Washers", "washer") })
            _shape.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
        _shape.SelectedIndex = 0;
        _shape.SelectionChanged += (_, _) => { ShowPicked(); Changed(); };
        _head = Choose(Mechanical.Heads);
        _nut = Choose(Mechanical.NutKinds);
        _size = new ComboBox { MinWidth = 120 };
        foreach (var m in Mechanical.Sizes) _size.Items.Add(new ComboBoxItem { Content = m.Name, Tag = m.Name });
        _size.SelectedIndex = Array.FindIndex(Mechanical.Sizes, m => m.Name == "M8");
        _size.SelectionChanged += (_, _) => Changed();
    }

    public override string WindowTitle => "Bolts, nuts and washers";
    public override string Heading => "Bolts, nuts and washers";
    public override string HeaderNote =>
        "Metric bolts, nuts and washers, M3 to M20, with a choice of heads. The thread is cut a little smaller (the play), so a printed nut " +
        "turns on a printed bolt, or on a metal one. M6 and up print best; under that, metal is stronger.";

    public override void AddRows()
    {
        Row("What", _shape);
        Row("Size", _size);
        _boltRows.AddRange([Row("Bolt head", _head), _head]);
        _nutRows.AddRange([Row("Nut", _nut), _nut]);
        _boltRows.AddRange(Num("Bolt length", "len", 30, 6, 200));
        Num("How many", "count", 1, 1, 12, unit: "");
        Num("Play", "play", 0.2, 0, 0.5, 0.05, "0.00");
    }

    public override void ShowPicked()
    {
        ShowRows(_boltRows, ShapeOf(_shape) is "set" or "bolt");
        ShowRows(_nutRows, ShapeOf(_shape) is "set" or "nut");
    }

    bool HasBolt => ShapeOf(_shape) is "set" or "bolt";

    public override List<GeneratedPart> Parts() =>
        Mechanical.Fasteners(ShapeOf(_shape), SizeOf(_size), N("len"), N("play"), (int)N("count"), SizeOf(_head), SizeOf(_nut));

    public override string MakeNote() => SizeOf(_size) is var z && Mechanical.Size(z) is var m
        ? $"{m.Name}: {m.Pitch:0.##} mm pitch, {(HasBolt && Mechanical.KeyFor(z, SizeOf(_head)) is > 0 and var key ? $"takes a {key:0.#} mm hex key" : HasBolt && SizeOf(_head) == "thumb" ? "turned by hand" : $"{m.Across:0.#} mm across the flats")}. Print the bolt standing, at 0.12 or 0.16 mm layers for small sizes." : "";

    public override string TitleFor() =>
        $"{SizeOf(_size)} {(HasBolt && SizeOf(_head) != "hex" ? SizeOf(_head) switch { "flat" => "countersunk ", var h => h + " head " } : "")}{(ShapeOf(_shape) == "set" ? "bolt, nut and washer" : ShapeOf(_shape) + "s")}{(ShapeOf(_shape) is "set" or "bolt" ? $" {N("len"):0}" : "")}";
}
