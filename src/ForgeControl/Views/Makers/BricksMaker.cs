using System.IO;
using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Plain building bricks that click onto LEGO bricks: one size at a time, or all the plain ones in a set's parts list.</summary>
public sealed class BricksMaker : SlowMaker
{
    readonly ComboBox _from, _kind, _color;
    readonly TextBlock _file = new();
    readonly List<UIElement> _oneRows = [], _listRows = [];
    Bricks.PartsList? _list;

    public BricksMaker(IMakerHost host) : base(host)
    {
        _from = Choose(("One kind of brick", "one"), ("A set's parts list", "list"));
        _kind = Choose(Bricks.Kinds);
        _color = Choose(("Every color", ""));
    }

    public override string WindowTitle => "Building bricks";
    public override string Heading => "Building bricks";
    public override string HeaderNote =>
        "Plain bricks, plates, tiles and slopes in the size that clicks onto LEGO bricks. Or bring in a set's parts list (a CSV file, such as Rebrickable's Export parts) " +
        "and print the plain parts in it, one color at a time. Print a few first and set the fit. Not made or approved by the LEGO Group.";
    public override string? Missing => SizeOf(_from) == "list" && _list == null ? "Choose a parts list first." : null;

    public override void AddRows()
    {
        Row("Make", _from);
        _oneRows.AddRange([Row("Kind", _kind), _kind, .. Num("Studs along the front", "across", 4, 1, 32, 1, "0", ""), .. Num("Studs deep", "deep", 2, 1, 32, 1, "0", ""), .. Num("How many", "count", 6, 1, 100, 1, "0", "")]);
        var file = FileRow(_file, "No parts list yet", Pick);
        _listRows.AddRange([Row("Parts list", file), file, Row("Print the ones in", _color), _color]);
        Num("Fit (more is looser)", "fit", 0.06, -0.14, 0.3, 0.02, "0.00");
        OnChanged();
    }

    public override void ShowPicked() => OnChanged();

    public override void OnChanged()
    {
        if (_listRows.Count == 0) return;
        ShowRows(_oneRows, SizeOf(_from) == "one");
        ShowRows(_listRows, SizeOf(_from) == "list");
    }

    void Pick()
    {
        if (Host.PickFile("A parts list", "Parts lists|*.csv;*.tsv;*.txt|All files|*.*") is not { } file) return;
        try
        {
            using var text = new StreamReader(file);
            _list = Bricks.Read(text);
            _file.Text = Path.GetFileName(file);
            _color.Items.Clear();
            _color.Items.Add(new ComboBoxItem { Content = $"Every color ({_list.Can})", Tag = "" });
            foreach (var c in _list.Lines.GroupBy(l => l.Color).Where(g => g.Key.Length > 0))
                _color.Items.Add(new ComboBoxItem { Content = $"{(c.Key.All(char.IsDigit) ? "Color " : "")}{c.Key} ({c.Sum(l => l.Count)})", Tag = c.Key });
            _color.SelectedIndex = 0;
            Changed();
        }
        catch (Exception ex)
        {
            Log.Warn("Bricks: couldn't read the parts list", ex);
            Host.ShowNote(PlainError.Text(ex));
        }
    }

    protected override Func<Built> Job()
    {
        var fit = N("fit");
        if (SizeOf(_from) == "list" && _list is { } list)
        {
            var color = SizeOf(_color);
            return () =>
            {
                var lines = list.Lines.Where(l => color.Length == 0 || l.Color == color).ToList();
                if (lines.Count == 0) throw new InvalidOperationException("None of this list's parts are plain bricks, plates, tiles or slopes, so there is nothing here to print.");
                var parts = Bricks.SetOut(lines.Select(l => (l.Part, l.Count)), fit);
                return new(parts, $"{lines.Sum(l => l.Count)} bricks here. Of the list's {list.Pieces} parts, {list.Can} are plain ones that print; the other {list.Other} have special shapes and don't.{Plates(parts.Count)}");
            };
        }
        var kind = SizeOf(_kind);
        int most = Bricks.Most(kind), across = Math.Min((int)N("across"), most), deep = Math.Min((int)N("deep"), most), count = (int)N("count");
        var part = new Bricks.Part(kind, across, kind == "slope" ? 2 : kind is "round" or "roundplate" ? across : deep);
        return () =>
        {
            var parts = Bricks.SetOut([(part, count)], fit);
            return new(parts, $"{count} × {part.Name}: {part.Across * Bricks.Pitch:0} × {part.Deep * Bricks.Pitch:0} mm, {part.High:0.0} mm high under the studs. Too tight or too loose? Change the fit by 0.04 and print one.{Plates(parts.Count)}");
        };
    }

    static string Plates(int n) => n > 1 ? $" They take {n}{(n == 12 ? " or more" : "")} plates: Print does the first, and Open in slicer has {(n == 12 ? "the first 12" : "them all")}." : "";

    public override string TitleFor() => SizeOf(_from) == "list" ? $"Bricks {Path.GetFileNameWithoutExtension(_file.Text)} {SizeOf(_color)}".TrimEnd() : $"Bricks {SizeOf(_kind)} {N("across"):0}x{N("deep"):0}";
}
