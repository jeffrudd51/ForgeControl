using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Spool helps: a clip for the filament's end, or an adapter for the spool's hole.</summary>
public sealed class SpoolMaker : Maker
{
    readonly ComboBox _shape = null!, _size = null!;
    readonly CheckBox _bearing = null!;
    readonly List<UIElement> _clipRows = new(), _adapterRows = new(), _rodRows = new();

    public SpoolMaker(IMakerHost host) : base(host)
    {
        _shape = new ComboBox();
        foreach (var (text, tag) in new[] { ("Filament end clip", "clip"), ("Adapter for the spool's hole", "adapter") })
            _shape.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
        _shape.SelectedIndex = 0;
        _shape.SelectionChanged += (_, _) => { ShowPicked(); Changed(); };
        _size = new ComboBox { MinWidth = 120 };
        foreach (var (text, tag) in new[] { ("1.75 mm", "1.75"), ("2.85 mm", "2.85") })
            _size.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
        _size.SelectedIndex = 0;
        _size.SelectionChanged += (_, _) => Changed();
        _bearing = Check("A 608 skate bearing in the middle (22 mm)", true);
        _bearing.Click += (_, _) => ShowPicked();
    }

    public override string WindowTitle => "Spool helps";
    public override string Heading => "Spool helps";
    public override string HeaderNote =>
        "A clip that pushes onto the side of a spool and holds the filament's end, or an adapter that fills a spool's hole " +
        "so it turns on a rod or a 608 skate bearing. Measure the side's thickness or the hole with calipers.";

    public override void AddRows()
    {
        Row("What", _shape);
        _clipRows.AddRange(Num("Spool side's thickness", "rim", 2.6, 1, 8, 0.1, "0.0"));
        _clipRows.Add(Row("Filament", _size)); _clipRows.Add(_size);
        _adapterRows.AddRange(Num("Spool's hole", "hole", 53, 25, 110, 0.5, "0.0"));
        _adapterRows.AddRange(Num("How far it goes in", "deep", 12, 4, 60));
        _adapterRows.Add(Row("", _bearing)); _adapterRows.Add(_bearing);
        _rodRows.AddRange(Num("Rod", "rod", 8, 3, 40, 0.5, "0.0"));
    }

    public override void ShowPicked()
    {
        var s = ShapeOf(_shape);
        ShowRows(_clipRows, s == "clip");
        ShowRows(_adapterRows, s == "adapter");
        ShowRows(_rodRows, s == "adapter" && _bearing.IsChecked != true);
    }

    public override List<GeneratedPart> Parts() => ShapeOf(_shape) == "clip"
        ? Mechanical.SpoolClip(N("rim"), SizeOf(_size) == "2.85" ? 2.85 : 1.75)
        : Mechanical.SpoolAdapter(N("hole"), N("deep"), N("rod"), _bearing.IsChecked == true);

    public override string MakeNote() => ShapeOf(_shape) == "clip"
        ? "Push it onto the side's edge and thread the filament's end through the hole."
        : _bearing.IsChecked == true ? "Press a 608 bearing into the seat; it stops on the lip." : "";

    public override string TitleFor() => ShapeOf(_shape) == "clip"
        ? $"Spool clip {N("rim"):0.0}"
        : $"Spool adapter {N("hole"):0.#}{(_bearing.IsChecked == true ? " 608" : $" rod {N("rod"):0.#}")}";
}
