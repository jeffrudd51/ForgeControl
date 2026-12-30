using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>
/// A toolhead and a preset for each filament a maker prints with, for makers that pick their own toolheads
/// (<see cref="Maker.OwnsHeads"/>). Each row starts on the toolhead whose spool is nearest the colour it wants, and on
/// that spool's preset.
/// </summary>
internal sealed class FilamentRows
{
    internal sealed class Fil
    {
        public string Name = "";
        public Color Ideal;
        public ComboBox Head = null!, Preset = null!;
        public TextBlock HeadLabel = null!;
        public List<UIElement> Rows = new();
    }

    readonly IMakerHost _host;
    readonly Action _changed;
    bool _loading;
    public readonly List<Fil> All = new();

    public FilamentRows(IMakerHost host, Action changed) => (_host, _changed) = (host, changed);

    /// <summary>A row for a filament: its toolhead, then its preset.</summary>
    public Fil Add(string name, Color ideal, Func<string, FrameworkElement, TextBlock> row)
    {
        var f = new Fil { Name = name, Ideal = ideal, Head = new ComboBox(), Preset = new ComboBox() };
        f.Head.SelectionChanged += (_, _) => { if (!_loading) { WithoutEvents(() => SetDefaultPreset(f)); _changed(); } };
        f.Preset.SelectionChanged += (_, _) => { if (!_loading) _changed(); };
        f.HeadLabel = row(name, f.Head);
        f.Rows.AddRange([f.HeadLabel, f.Head, row("Its preset", f.Preset), f.Preset]);
        All.Add(f);
        return f;
    }

    void WithoutEvents(Action a)
    {
        _loading = true;
        try { a(); }
        finally { _loading = false; }
    }

    /// <summary>
    /// Fills the lists from the printer, then picks: the rows in <paramref name="first"/>, in order, each the nearest
    /// spool to its colour that no earlier one took; any other row the nearest spool to its colour that is not
    /// <paramref name="first"/>'s first row's.
    /// </summary>
    public void AfterHeads(int first)
    {
        WithoutEvents(() =>
        {
            var p = _host.Printer;
            var heads = p == null ? 4 : p.Tools.Count > 0 ? p.Tools.Count : 4;
            var loaded = Enumerable.Range(0, heads)
                .Select(h => p != null ? FilamentCheck.LoadedFor(p, h) : new LoadedFilament(0, 0, true, "", $"T{h}", null)).ToList();
            double Off(int h, Color want) => loaded[h].Color is SolidColorBrush b ? Distance(b.Color, want) : 1e9;
            var taken = new HashSet<int>();
            for (var i = 0; i < All.Count; i++)
            {
                var f = All[i];
                f.Head.Items.Clear();
                f.Preset.Items.Clear();
                for (var h = 0; h < heads; h++) f.Head.Items.Add(HeadItem(h, loaded[h]));
                foreach (var n in ProjectConverter.Filaments()) f.Preset.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(n), Tag = n });
                var pool = Enumerable.Range(0, heads).Where(h => i < first ? !taken.Contains(h) : h != HeadOf(All[0]));
                var best = pool.OrderBy(h => Off(h, f.Ideal)).ThenBy(h => h).DefaultIfEmpty(i % Math.Max(1, heads)).First();
                if (i < first) taken.Add(best);
                if (heads > 0) f.Head.SelectedIndex = best;
                SetDefaultPreset(f);
                if (f.Preset.SelectedIndex < 0 && f.Preset.Items.Count > 0) f.Preset.SelectedIndex = 0;
            }
        });
    }

    static double Distance(Color a, Color b) =>
        Math.Pow(a.R - b.R, 2) * 0.3 + Math.Pow(a.G - b.G, 2) * 0.59 + Math.Pow(a.B - b.B, 2) * 0.11;

    ComboBoxItem HeadItem(int h, LoadedFilament l)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        sp.Children.Add(new System.Windows.Shapes.Ellipse
        {
            Width = 12, Height = 12, Fill = l.Color ?? Brushes.Transparent, Margin = new Thickness(0, 0, 8, 0),
            Stroke = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)), VerticalAlignment = VerticalAlignment.Center,
        });
        sp.Children.Add(new TextBlock { Text = $"T{h} · {l.Text}", VerticalAlignment = VerticalAlignment.Center });
        return new ComboBoxItem { Content = sp, Tag = h };
    }

    void SetDefaultPreset(Fil f)
    {
        if (_host.Printer is { } p && HeadOf(f) is int h)
        {
            var best = FilamentPicks.PresetFor(FilamentCheck.LoadedFor(p, h));
            f.Preset.SelectedItem = f.Preset.Items.Cast<ComboBoxItem>().FirstOrDefault(x => (string)x.Tag == best) ?? f.Preset.SelectedItem;
        }
    }

    public static int? HeadOf(Fil f) => (f.Head.SelectedItem as ComboBoxItem)?.Tag is int h ? h : null;
    static string? PresetOf(Fil f) => (f.Preset.SelectedItem as ComboBoxItem)?.Tag as string;

    /// <summary>The colour of the spool on a row's toolhead; the colour it wants when there's no printer.</summary>
    public Color ColorOf(Fil f) =>
        _host.Printer is { } p && HeadOf(f) is int h && FilamentCheck.LoadedFor(p, h).Color is SolidColorBrush b ? b.Color : f.Ideal;

    /// <summary>What the color card found for a row's filament, or null.</summary>
    public FilamentColors.Measured? MeasuredFor(Fil f) => FilamentColors.For(PresetOf(f), ColorOf(f));

    /// <summary>The same for rows that may share a toolhead: each toolhead once, with the first of its rows' presets.</summary>
    public IReadOnlyList<(int Head, string Preset)> Shared(IEnumerable<Fil> rows) => Slice(rows.DistinctBy(HeadOf));

    /// <summary>The toolhead and preset of each row given, filament 1 first; says what's missing or picked twice.</summary>
    public IReadOnlyList<(int Head, string Preset)> Slice(IEnumerable<Fil> rows)
    {
        var list = new List<(int Head, string Preset)>();
        var seen = new HashSet<int>();
        foreach (var f in rows)
        {
            var what = f.Name.ToLowerInvariant();
            if (HeadOf(f) is not int head) throw new InvalidOperationException($"Pick a toolhead for {what}.");
            if (!seen.Add(head)) throw new InvalidOperationException($"Toolhead T{head} is picked twice: pick a different toolhead for each color.");
            if (PresetOf(f) is not { Length: > 0 } preset) throw new InvalidOperationException($"Pick the preset for {what}.");
            list.Add((head, preset));
        }
        return list;
    }
}
