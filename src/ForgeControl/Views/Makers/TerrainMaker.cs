using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Terrain map: a piece of real land with its hills, from public elevation data, its ground, green, water and snow painted.</summary>
public sealed class TerrainMaker : Maker
{
    readonly TextBox _line1, _label;
    readonly ComboBox _shape = null!, _font = null!, _second = null!;
    readonly CheckBox _contours, _snowLine;
    readonly FilamentRows _fils;
    /// <summary>What the last map made has on it, and its painted ground: known once it is made.</summary>
    IReadOnlyList<Terrain.Cover> _covers = [];
    (Mesh Mesh, int[] Paint)? _painted;
    byte[]? _picture;
    UIElement[]? _contourRows, _snowRows;
    Terrain.Area? _map;
    int _mapTurn;

    public TerrainMaker(IMakerHost host) : base(host)
    {
        _line1 = TextBox();
        _label = TextBox();
        _shape = Choose(("Square", "square"), ("Round", "round"));
        _font = FontBox();
        _second = Choose(("Four colors", "land"), ("Two: contour lines", "contours"), ("Two: snow on top", "snow"), ("One color", "none"));
        _snowLine = Check("Snow above a height too");
        _fils = new FilamentRows(host, Changed);
        _contours = Check("Contour lines, raised 0.4 mm");
    }

    public override string? Missing => _map != null ? null : "Type a place and click Get the map.";
    public override string WindowTitle => "Terrain map";
    public override string Heading => "Terrain map";
    public override string HeaderNote =>
        "A piece of real land with its hills and valleys, and its grass and trees, water and snow in their own colors. Type a place " +
        "or a latitude and longitude and click Get the map: the place you type is sent to OpenStreetMap to find it. The heights " +
        "come from the US Geological Survey, or Mapzen Terrain Tiles outside the US, and the colors from ESA's satellites.";
    public override bool OwnsHeads => true;

    public override void AddRows()
    {
        Row("Place", _line1);
        var get = new Button { Content = "Get the map", Padding = new Thickness(12, 3, 12, 3), HorizontalAlignment = HorizontalAlignment.Left };
        get.Click += (_, _) => GetMap(get);
        Row("", get);
        Num("Shows", "km", 10, 1, 50, 1, unit: "km across");
        Num("Size", "width", 150, 80, 240, 5);
        Num("Height scale", "tall", 1, 1, 5, 0.1, "0.0", "times");
        Num("Base under it", "base", 3, 1, 10, 0.5, "0.0");
        Row("Plate", _shape);
        Row("Name on the front (optional)", _label);
        FontRow(_font);
        Row("", _contours);
        var every = Num("Contour every", "every", 100, 10, 1000, 10, "0", "m");
        _contourRows = new UIElement[] { every[0], every[1] };
        Row("Colors", _second);
        Row("", _snowLine);
        var snow = Num("Snow above", "snow", 1500, 0, 6000, 50, "0", "m");
        _snowRows = new UIElement[] { snow[0], snow[1] };
        _fils.Add("Ground", Color.FromRgb(0xA8, 0x8C, 0x6C), Row);
        _fils.Add("Grass and trees", Color.FromRgb(0x4C, 0xA0, 0x48), Row);
        _fils.Add("Water", Color.FromRgb(0x2F, 0x7F, 0xD0), Row);
        _fils.Add("Snow", Color.FromRgb(0xF6, 0xF6, 0xF4), Row);
        _fils.Add("Contour lines", Color.FromRgb(0x20, 0x20, 0x20), Row);
    }

    public override void ShowPicked() => UpdateRows();
    public override void OnChanged() => UpdateRows();

    void UpdateRows()
    {
        if (_contourRows == null || _snowRows == null) return;
        var second = SecondOf();
        ShowRows(_contourRows, _contours.IsChecked == true || second == "contours");
        ShowRows(_snowRows, second == "snow" || second == "land" && _snowLine.IsChecked == true);
        _snowLine.Visibility = second == "land" ? Visibility.Visible : Visibility.Collapsed;
        var rows = RowsOf(second);
        SliderOf("width").Maximum = WidestMap(rows.Length);
        for (var i = 0; i < _fils.All.Count; i++) ShowRows(_fils.All[i].Rows, rows.Contains(i));
    }

    string SecondOf() => _second.SelectedItem is ComboBoxItem { Tag: string t } ? t : "none";

    /// <summary>The filament rows a choice of colours uses, filament 1 first.</summary>
    static int[] RowsOf(string second) => second switch { "land" => [0, 1, 2, 3], "snow" => [0, 3], "contours" => [0, 4], _ => [0] };

    public override void AfterHeads()
    {
        _fils.AfterHeads(4);
        Changed();
    }

    /// <summary>The filaments the last map made prints with: no snow spool for a place with none.</summary>
    IEnumerable<FilamentRows.Fil> Used() => SecondOf() == "land" && _covers.Count > 0
        ? _covers.Select(c => _fils.All[(int)c]) : RowsOf(SecondOf()).Select(i => _fils.All[i]);
    public override IReadOnlyList<(int Head, string Preset)>? SliceFilaments() => _fils.Slice(Used());
    public override IReadOnlyList<Color>? FilamentColors => Used().Select(_fils.ColorOf).ToList();
    public override Action<string>? AfterJoin => SecondOf() == "land" && _painted is { } p ? project => Slicer3mf.Paint(project, p.Mesh, p.Paint) : null;
    public override byte[]? ScreenPicture() => SecondOf() == "land" ? _picture : null;

    Terrain.Spec Spec()
    {
        var second = SecondOf();
        var kind = second switch { "contours" => Terrain.SecondColor.Contours, "snow" => Terrain.SecondColor.Snow, "land" => Terrain.SecondColor.Land, _ => Terrain.SecondColor.None };
        var contours = _contours.IsChecked == true || kind == Terrain.SecondColor.Contours;
        return new(N("width"), N("km"), N("tall"), ShapeOf(_shape) == "round", _label.Text, FontOf(_font),
                   kind, N("base"), contours ? N("every") : 0, kind == Terrain.SecondColor.Snow || kind == Terrain.SecondColor.Land && _snowLine.IsChecked == true ? N("snow") : double.NaN);
    }

    /// <summary>Asks for the place and tiles only on this click, never by itself.</summary>
    async void GetMap(Button button)
    {
        button.IsEnabled = false;
        Host.SetBusy(true);
        try
        {
            var status = new Progress<string>(s => Host.ShowStatus(s));
            _map = await Terrain.FetchAsync(_line1.Text, N("km"), status, CancellationToken.None);
            Changed();
        }
        catch (Exception ex)
        {
            Log.Warn("Terrain map: couldn't get the map", ex);
            Host.ShowNote(PlainError.Text(ex));
        }
        finally
        {
            Host.SetBusy(false);
            button.IsEnabled = true;
        }
    }

    sealed record Made(List<GeneratedPart> Parts, int[]? Paint, IReadOnlyList<Terrain.Cover> Covers);

    static Made MakeIt(Terrain.Area map, Terrain.Spec spec)
    {
        var parts = Terrain.Make(map, spec);
        if (spec.Second != Terrain.SecondColor.Land) return new(parts, null, []);
        var paint = Terrain.Paint(parts[0].Mesh, map, spec, out var covers);
        return new(parts, paint, covers);
    }

    /// <summary>The model as it will look, in the colours given for the rows.</summary>
    static byte[] Picture(Made made, IReadOnlyList<Color> rows, int[] used)
    {
        if (made.Paint == null) return Generators.Preview(made.Parts, used.Select(i => rows[i]).ToList());
        return Generators.PreviewOf(Terrain.ByFilament(made.Parts[0].Mesh, made.Paint).Select(x => (x.Mesh, rows[(int)made.Covers[x.Filament - 1]], 0.0))
            .Concat(made.Parts.Skip(1).Select(p => (p.Mesh, rows[0], 0.0))).ToList());
    }

    void Keep(Made made, byte[] png)
    {
        _covers = made.Covers;
        _painted = made.Paint is { } paint ? (made.Parts[0].Mesh, paint) : null;
        _picture = png.Length > 0 ? png : null;
    }

    public override List<GeneratedPart> Parts()
    {
        var made = MakeIt(_map ?? throw new InvalidOperationException("Type a place and click Get the map."), Spec());
        Keep(made, []);
        return made.Parts;
    }

    public override async Task<List<GeneratedPart>> PartsToSliceAsync()
    {
        if (_map is not { } map) return Parts();
        var (spec, rows, used) = (Spec(), _fils.All.Select(_fils.ColorOf).ToList(), RowsOf(SecondOf()));
        var (made, png) = await Task.Run(() => { var m = MakeIt(map, spec); return (m, m.Paint == null ? [] : Picture(m, rows, used)); });
        Keep(made, png);
        return made.Parts;
    }

    public override void Redraw()
    {
        if (_map != null) { RedrawMap(_map); return; }
        if (Missing is { } first) { Host.ShowNoPicture(first); return; }
        base.Redraw();
    }

    /// <summary>A height grid and its contours are heavy: drawn off the window's thread, and only the newest shows.</summary>
    async void RedrawMap(Terrain.Area map)
    {
        var turn = ++_mapTurn;
        try
        {
            var (spec, rows, used) = (Spec(), _fils.All.Select(_fils.ColorOf).ToList(), RowsOf(SecondOf()));
            var (made, png) = await Task.Run(() => { var m = MakeIt(map, spec); return (m, Picture(m, rows, used)); });
            if (turn != _mapTurn) return;
            Keep(made, png);
            Host.ShowPng(png, $"{map.Name}. {map.Source}" + (made.Paint != null ? ". " + LandCover.Credit : ""));
            Host.ShowNote("");
        }
        catch (Exception ex) { if (turn == _mapTurn) Host.ShowNote(PlainError.Text(ex)); }
    }

    public override string TitleFor() =>
        $"Terrain {(_label.Text.Trim().Length > 0 ? _label.Text.Trim() : _line1.Text.Trim())}";
}
