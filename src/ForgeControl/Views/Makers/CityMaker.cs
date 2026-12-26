using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>City map: buildings at their real heights, with streets, water, grass and trees, in one, two or four colours.</summary>
public sealed class CityMaker : Maker
{
    readonly TextBox _line1, _label;
    readonly ComboBox _shape, _font, _colors;
    readonly CheckBox _trees;
    readonly FilamentRows _fils;
    CityMap.Area? _map;
    int _mapTurn;
    /// <summary>The parts of the last map made: which of the colours it has.</summary>
    IReadOnlyList<string> _made = [];

    static readonly string[] Roles = { CityMap.Ground, CityMap.StreetPart, CityMap.WaterPart, CityMap.GreenPart };

    public CityMaker(IMakerHost host) : base(host)
    {
        _line1 = TextBox();
        _label = TextBox();
        _shape = Choose(("Square", "square"), ("Round", "round"));
        _font = FontBox();
        _colors = Choose(("Four colors", "4"), ("Two: streets and water", "2"), ("One color", "1"));
        _trees = Check("Trees", true, "Little trees where the map has them, and in the woods");
        _fils = new FilamentRows(host, Changed);
    }

    public override string? Missing => _map != null ? null : "Type a place and click Get the map.";
    public override string WindowTitle => "City map";
    public override string Heading => "City map";
    public override string HeaderNote =>
        "Buildings at their real heights, with streets, water, grass and trees, each in its own color. Type an address, a town or " +
        "a latitude and longitude and click Get the map: the place you type is sent to OpenStreetMap, which the map comes from. " +
        "Buildings and heights it doesn't have come from Overture Maps.";
    public override bool OwnsHeads => true;

    int ColorCount => SizeOf(_colors) switch { "4" => 4, "2" => 2, _ => 1 };

    public override void AddRows()
    {
        Row("Place", _line1);
        var get = new Button { Content = "Get the map", Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Left };
        get.Click += (_, _) => GetMap(get);
        Row("", get);
        Num("Shows", "meters", 800, 300, 2000, 100, unit: "m across");
        Num("Size", "width", 150, 80, 240, 5);
        Num("Building heights", "tall", 1, 0.5, 3, 0.1, "0.0", "times");
        Row("Plate", _shape);
        Row("Name on the front (optional)", _label);
        FontRow(_font);
        Row("Colors", _colors);
        Row("", _trees);
        _fils.Add("Buildings and ground", Color.FromRgb(0xF2, 0xF0, 0xEA), Row);
        _fils.Add("Streets", Color.FromRgb(0x38, 0x3C, 0x44), Row);
        _fils.Add("Water", Color.FromRgb(0x2F, 0x7F, 0xD0), Row);
        _fils.Add("Grass and trees", Color.FromRgb(0x4C, 0xA0, 0x48), Row);
    }

    public override void ShowPicked() => OnChanged();

    public override void OnChanged()
    {
        for (var i = 0; i < _fils.All.Count; i++) ShowRows(_fils.All[i].Rows, i < ColorCount);
        SliderOf("width").Maximum = WidestMap(ColorCount);
        _trees.Visibility = ColorCount == 4 ? Visibility.Visible : Visibility.Collapsed;
    }

    public override void AfterHeads()
    {
        _fils.AfterHeads(4);
        Changed();
    }

    CityMap.Spec Spec() => new(N("width"), N("meters"), N("tall"), ShapeOf(_shape) == "round", _label.Text, FontOf(_font),
                               ColorCount == 2, ColorCount == 4, _trees.IsChecked == true);

    /// <summary>The filaments the last map made prints with, filament 1 first: no water spool for a town with none.</summary>
    IEnumerable<FilamentRows.Fil> Used() => _made.Count == 0 ? _fils.All.Take(ColorCount) : _made.Select(p => _fils.All[Array.IndexOf(Roles, p)]);
    public override IReadOnlyList<(int Head, string Preset)>? SliceFilaments() => _fils.Slice(Used());
    public override IReadOnlyList<Color>? FilamentColors => Used().Select(_fils.ColorOf).ToList();

    /// <summary>Asks OpenStreetMap for the place typed: only on this click, never by itself.</summary>
    async void GetMap(Button button)
    {
        button.IsEnabled = false;
        Host.SetBusy(true);
        try
        {
            var status = new Progress<string>(s => Host.ShowStatus(s));
            _map = await CityMap.FetchAsync(_line1.Text, N("meters"), status, CancellationToken.None);
            Changed();
        }
        catch (Exception ex)
        {
            Log.Warn("City map: couldn't get the map", ex);
            Host.ShowNote(PlainError.Text(ex));
        }
        finally
        {
            Host.SetBusy(false);
            button.IsEnabled = true;
        }
    }

    public override List<GeneratedPart> Parts()
    {
        var parts = CityMap.Make(_map ?? throw new InvalidOperationException("Type a place and click Get the map."), Spec());
        _made = parts.Select(p => p.Name).ToList();
        return parts;
    }

    public override async Task<List<GeneratedPart>> PartsToSliceAsync()
    {
        if (_map is not { } map) return Parts();
        var spec = Spec();
        var parts = await Task.Run(() => CityMap.Make(map, spec));
        _made = parts.Select(p => p.Name).ToList();
        return parts;
    }

    public override void Redraw()
    {
        if (_map != null) { RedrawMap(_map); return; }
        if (Missing is { } first) { Host.ShowNoPicture(first); return; }
        base.Redraw();
    }

    /// <summary>A town is thousands of shapes: drawn off the window's thread, and only the newest drawing shows.</summary>
    async void RedrawMap(CityMap.Area map)
    {
        var turn = ++_mapTurn;
        try
        {
            var spec = Spec();
            var colors = _fils.All.Select(_fils.ColorOf).ToList();
            var (parts, png) = await Task.Run(() =>
            {
                var made = CityMap.Make(map, spec);
                return (made, Generators.Preview(made, made.Select(p => colors[Array.IndexOf(Roles, p.Name)]).ToList()));
            });
            if (turn != _mapTurn) return;
            _made = parts.Select(p => p.Name).ToList();
            Host.ShowPng(png, $"{map.Buildings.Count(b => !b.Part)} buildings. {CityMap.Credit}");
            Host.ShowNote("");
        }
        catch (Exception ex) { if (turn == _mapTurn) Host.ShowNote(PlainError.Text(ex)); }
    }

    public override string TitleFor() =>
        $"City map {(_label.Text.Trim().Length > 0 ? _label.Text.Trim() : _line1.Text.Trim())}";
}
