using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Map: any piece of the world with its hills, buildings, streets, water and woods, and a trail on it, picked on a map.</summary>
public sealed class MapMaker : Maker
{
    static readonly (MapModel.Role Role, string Name, Color Ideal)[] Roles =
    [
        (MapModel.Role.Land, "Land", Color.FromRgb(0xA8, 0x9A, 0x86)), (MapModel.Role.Green, "Grass and trees", Color.FromRgb(0x4F, 0x7F, 0x45)),
        (MapModel.Role.Water, "Water", Color.FromRgb(0x2F, 0x6F, 0xC0)), (MapModel.Role.Streets, "Streets", Color.FromRgb(0x38, 0x3C, 0x44)),
        (MapModel.Role.Buildings, "Buildings", Color.FromRgb(0xE8, 0xE4, 0xDA)), (MapModel.Role.Snow, "Snow", Color.FromRgb(0xF6, 0xF6, 0xF4)),
        (MapModel.Role.Trail, "Trail", Color.FromRgb(0xFF, 0x6A, 0x2B)), (MapModel.Role.Contours, "Contour lines", Color.FromRgb(0x20, 0x20, 0x20)),
        (MapModel.Role.Frame, "Plate behind it", Color.FromRgb(0x20, 0x22, 0x26)), (MapModel.Role.Name, "Name", Color.FromRgb(0xF2, 0xF0, 0xEA)),
    ];

    readonly TextBox _place, _label;
    readonly TextBlock _trailName = new();
    readonly ComboBox _shape, _font, _colors, _magnets;
    readonly CheckBox _buildings, _trees, _contours, _snowLine, _presets;
    readonly Button _find, _get, _look, _noTrail;
    readonly MapPicker _picker = new();
    readonly FilamentRows _fils;
    UIElement[] _contourRows = [], _snowRows = [], _trailRows = [], _tallRows = [];
    List<List<(double Lat, double Lon)>> _trail = [];
    MapModel.Map? _map;
    /// <summary>What the last map made has on it.</summary>
    List<MapModel.Role> _made = [];
    bool _choosing = true, _setting;
    int _turn;

    public MapMaker(IMakerHost host) : base(host)
    {
        _place = TextBox("", "An address, a town, a mountain, or a latitude and longitude");
        _label = TextBox();
        _shape = Choose(("Square", "Square"), ("Rectangle", "Rectangle"), ("Round", "Round"), ("Hexagon", "Hexagon"), ("Octagon", "Octagon"));
        _font = FontBox();
        _colors = Choose(("Full color", "full"), ("One color", "one"));
        _magnets = Choose(("None", "0,0"), ("6 × 2 mm", "6,2"), ("6 × 3 mm", "6,3"), ("8 × 3 mm", "8,3"), ("10 × 3 mm", "10,3"));
        _buildings = Check("Buildings", true, "Up to 6 km across; past that they are too small to print");
        _trees = Check("Trees", true, "Little trees where the map has them, and in the woods, up to 3 km across");
        _contours = Check("Contour lines");
        _snowLine = Check("Snow above a height too");
        _presets = Check("Pick the presets myself", false, "Otherwise each color uses the preset of the spool on its toolhead");
        _fils = new FilamentRows(host, Changed);
        Button New(string text, Action click)
        {
            var b = new Button { Content = text, Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Left };
            b.Click += (_, _) => click();
            return b;
        }
        _find = New("Find it", Find);
        _get = New("Make the map", GetMap);
        _look = New("Show the model", () => Choose(!_choosing));
        _noTrail = New("Remove the trail", () => { _trail = []; _picker.Trail = _trail; _trailName.Text = "None"; Changed(); });
        _place.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; Find(); } };
        _picker.Changed += () => { FrameToRows(); Changed(); };
        MapPicker.Clean();
    }

    public override string? Missing => _map == null ? "Find a place or double-click the map, then click Make the map."
        : _picker.Frame is { } f && !Same(f, _map.At) ? "The frame has moved: click Make the map." : null;
    static bool Same(MapModel.Place a, MapModel.Place b) => (a.Lat, a.Lon) == (b.Lat, b.Lon) && Math.Abs(a.Across - b.Across) < 1 && Math.Abs(a.Deep - b.Deep) < 1;

    public override string WindowTitle => "Map";
    public override string Heading => "Map";
    public override string HeaderNote =>
        "Any place on Earth, from a few blocks to a whole mountain range: hills, buildings, streets, water and woods in their own colors, " +
        "and a trail you walked. Put the frame on the map and click Make the map. The places you look at and search for are sent to OpenStreetMap.";
    public override bool OwnsHeads => true;

    public override void AddRows()
    {
        Row("Place", _place);
        Row("", _find);
        Row("Trail (GPX file)", FileRow(_trailName, "None", PickTrail));
        _trailRows = [Row("", _noTrail), _noTrail, .. Num("Trail width", "trail", 1.6, 0.8, 4, 0.2, "0.0")];
        Row("Shape", _shape);
        Num("Shows", "km", 2, 0.3, 50, 0.1, "0.0", "km across");
        Row("", _get);
        Row("", _look);
        Num("Size", "size", 180, 60, MapModel.LargestSize, 10);
        Num("Hills", "hills", 1, 0, 5, 0.1, "0.0", "times");
        _tallRows = [Row("", _buildings), _buildings, .. Num("Building heights", "tall", 1, 0.5, 3, 0.1, "0.0", "times"), Row("", _trees), _trees];
        Num("Base under it", "base", 2, 1, 10, 0.5, "0.0");
        Num("Plate behind it", "border", 0, 0, 20, 1);
        Row("Name on the front (optional)", _label);
        FontRow(_font);
        Row("Magnet holes", _magnets);
        Row("", _contours);
        _contourRows = Num("Contour every", "every", 100, 5, 1000, 5, "0", "m");
        Row("", _snowLine);
        _snowRows = Num("Snow above", "snow", 1500, 0, 8000, 50, "0", "m");
        Row("Colors", _colors);
        foreach (var (_, name, ideal) in Roles) _fils.Add(name, ideal, Row);
        Row("", _presets);
        Host.ShowView(_picker);
    }

    MapModel.Shape ShapeNow => Enum.Parse<MapModel.Shape>(ShapeOf(_shape));
    bool Full => SizeOf(_colors) == "full";

    public override void ShowPicked() => OnChanged();

    public override void OnChanged()
    {
        if (_contourRows.Length == 0 || _setting) return;
        if (_picker.Shape != ShapeNow) _picker.Shape = ShapeNow;
        // The slider moved: the frame follows.
        if (_picker.Frame is { } f && Math.Abs(f.Longest / 1000 - N("km")) > 0.051) _picker.Put(f with { Across = f.Across * N("km") * 1000 / f.Longest, Deep = Math.Max(MapModel.Smallest, f.Deep * N("km") * 1000 / f.Longest) }, false);
        ShowRows(_contourRows, _contours.IsChecked == true);
        ShowRows(_snowRows, _snowLine.IsChecked == true);
        ShowRows(_trailRows, _trail.Count > 0);
        ShowRows(_tallRows, N("km") <= CityMap.WithBuildings / 1000);
        _look.Visibility = _map != null ? Visibility.Visible : Visibility.Collapsed;
        ShowColors();
    }

    void ShowColors()
    {
        var used = Used();
        for (var i = 0; i < _fils.All.Count; i++)
        {
            var on = used.Contains(_fils.All[i]);
            ShowRows(_fils.All[i].Rows.Take(2), on);
            ShowRows(_fils.All[i].Rows.Skip(2), on && _presets.IsChecked == true);
        }
    }

    public override void AfterHeads()
    {
        _fils.AfterHeads(4);
        Changed();
    }

    /// <summary>The rows the map prints with; before there is a map, what most of them have.</summary>
    List<FilamentRows.Fil> Used() => !Full ? [_fils.All[0]]
        : (_made.Count > 0 ? _made : [MapModel.Role.Land, MapModel.Role.Green, MapModel.Role.Water, MapModel.Role.Streets]).Select(RowOf).ToList();
    FilamentRows.Fil RowOf(MapModel.Role r) => _fils.All[Array.FindIndex(Roles, x => x.Role == r)];
    public override IReadOnlyList<(int Head, string Preset)>? SliceFilaments() => _fils.Shared(Used());
    public override IReadOnlyList<Color>? FilamentColors => Used().DistinctBy(FilamentRows.HeadOf).Select(_fils.ColorOf).ToList();

    // ---- the place ----------------------------------------------------------------------------------------

    void FrameToRows()
    {
        if (_picker.Frame is not { } f) return;
        _setting = true;
        try { SliderOf("km").Value = f.Longest / 1000; }
        finally { _setting = false; }
    }

    void Choose(bool choosing)
    {
        _choosing = choosing;
        _look.Content = choosing ? "Show the model" : "Change the area";
        Host.ShowView(choosing ? _picker : null);
    }

    void PickTrail()
    {
        if (Host.PickFile("A trail", "GPX trails|*.gpx|All files|*.*") is not { } file) return;
        try
        {
            _trail = MapModel.ReadTrail(file);
            _trailName.Text = Path.GetFileName(file);
            _picker.Trail = _trail;
            _picker.Put(MapModel.Round(_trail, Path.GetFileNameWithoutExtension(file)), true);
            FrameToRows();
            Choose(true);
            Changed();
        }
        catch (Exception ex)
        {
            Log.Warn("Map: couldn't read the trail", ex);
            Host.ShowNote(PlainError.Text(ex));
        }
    }

    /// <summary>Asks OpenStreetMap for the place typed: only on this click or Enter.</summary>
    async void Find() => await While(_find, async _ =>
    {
        Host.ShowStatus("Finding the place…");
        await FindAsync();
        Choose(true);
        Host.ShowStatus("Set the frame if you like, then click Make the map.");
    });

    async Task FindAsync()
    {
        var name = _place.Text.Trim();
        var (lat, lon, wide) = await CityMap.LocateAreaAsync(name, CancellationToken.None);
        // A town as big as it is; an address or a peak with what is round it.
        var side = wide is > 1000 ? Math.Clamp(wide, MapModel.Smallest, 20_000) : N("km") * 1000;
        _found = name;
        _picker.Put(new(name, lat, lon, side, side), true);
        FrameToRows();
        Changed();
    }
    string _found = "";

    async void GetMap() => await While(_get, async status =>
    {
        // Straight from the place typed, as on a phone.
        if (_place.Text.Trim() is { Length: > 0 } typed && typed != _found) await FindAsync();
        if (_picker.Frame is not { } frame) throw new InvalidOperationException("Type a place, or double-click the map, to say where.");
        var map = await MapModel.FetchAsync(frame, status, CancellationToken.None);
        _map = map;
        if (map.Town == null) Host.ShowNote("The streets and buildings didn't come, so this is only the land. Try Make the map again in a minute.");
        SliderOf("hills").Value = MapModel.HillsFor(map);
        Choose(false);
        Changed();
    });

    async Task While(Button button, Func<IProgress<string>, Task> work)
    {
        button.IsEnabled = false;
        Host.SetBusy(true);
        try { await work(new Progress<string>(s => Host.ShowStatus(s))); }
        catch (Exception ex)
        {
            Log.Warn("Map: couldn't get the map", ex);
            Host.ShowNote(PlainError.Text(ex));
        }
        finally
        {
            Host.SetBusy(false);
            button.IsEnabled = true;
        }
        // While it was busy the window drew nothing.
        Changed();
    }

    // ---- the model ----------------------------------------------------------------------------------------

    MapModel.Spec Spec()
    {
        var magnet = SizeOf(_magnets).Split(',').Select(v => double.Parse(v, Inv)).ToArray();
        return new(N("size"), ShapeNow, N("hills"), N("tall"), _buildings.IsChecked == true, _trees.IsChecked == true, N("base"), N("border"), _label.Text, FontOf(_font),
            N("trail"), _contours.IsChecked == true ? N("every") : 0, _snowLine.IsChecked == true ? N("snow") : double.NaN, magnet[0], magnet[1] > 0 ? magnet[1] + 0.2 : 0, WidestMap(Full ? 4 : 1));
    }

    /// <summary>The toolhead of each row, read before the work goes to another thread; in one color, all the first row's.</summary>
    Dictionary<MapModel.Role, int?> Heads() => Roles.ToDictionary(r => r.Role, r => FilamentRows.HeadOf(Full ? RowOf(r.Role) : _fils.All[0]));

    /// <summary>The parts in the filaments of their rows: rows on one toolhead share its filament.</summary>
    List<GeneratedPart> Take(MapModel.Made made, Dictionary<MapModel.Role, int?> heads)
    {
        _made = On(made);
        var filaments = _made.Select(r => heads[r]).Distinct().ToList();
        return MapModel.ToPrint(made, r => Roles.First(x => x.Role == r).Name.ToLowerInvariant(), r => filaments.IndexOf(heads[r]) + 1);
    }
    static List<MapModel.Role> On(MapModel.Made made) => Roles.Select(r => r.Role).Where(r => made.Parts.Any(p => p.Role == r)).ToList();

    MapModel.Map Ready() => Missing is { } first ? throw new InvalidOperationException(first) : _map!;

    public override List<GeneratedPart> Parts() => Take(MapModel.Make(Ready(), Spec(), _trail), Heads());

    public override async Task<List<GeneratedPart>> PartsToSliceAsync()
    {
        var (map, spec, trail, heads) = (Ready(), Spec(), _trail, Heads());
        return Take(await Task.Run(() => MapModel.Make(map, spec, trail)), heads);
    }

    public override async void Redraw()
    {
        if (_map is not { } map) { Host.ShowNoPicture(Missing!); return; }
        var turn = ++_turn;
        try
        {
            var (spec, trail) = (Spec() with { Draft = true }, _trail);
            var made = await Task.Run(() => MapModel.Make(map, spec, trail));
            if (turn != _turn) return;
            _made = On(made);
            ShowColors();
            var colors = Roles.ToDictionary(r => r.Role, r => _fils.ColorOf(Full ? RowOf(r.Role) : _fils.All[0]));
            // Pieces of a big map stand a little apart.
            double gap = made.Panels > 1 ? spec.Size * 0.012 : 0;
            var png = await Task.Run(() => Generators.PreviewOf(made.Parts.Select(p => (p.Panel < made.Across || gap == 0 ? p.Mesh : p.Mesh.Shifted(0, p.Panel / made.Across * gap), colors[p.Role], p.Panel % made.Across * gap)).ToList()));
            if (turn != _turn) return;
            var pieces = made.Panels > 1 ? $" in {made.Panels} pieces, one to a plate: Print does the first, and Open in slicer has them all" : "";
            Host.ShowPng(png, $"{made.Wide:0} × {made.Deep:0} mm{pieces}. {MapModel.CreditOf(map)}");
            Host.ShowNote(Missing ?? "");
        }
        catch (Exception ex) { if (turn == _turn) Host.ShowNote(PlainError.Text(ex)); }
    }

    public override string TitleFor() =>
        $"Map {(_label.Text.Trim() is { Length: > 0 } label ? label : _map?.At.Name is { Length: > 0 } name ? name : _place.Text.Trim())}".TrimEnd();
}
