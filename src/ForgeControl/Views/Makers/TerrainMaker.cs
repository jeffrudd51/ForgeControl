using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Terrain map: a piece of real land with its hills, from public elevation tiles.</summary>
public sealed class TerrainMaker : Maker
{
    readonly TextBox _line1, _label;
    readonly ComboBox _shape = null!, _font = null!, _second = null!;
    readonly CheckBox _contours;
    UIElement[]? _contourRows, _snowRows;
    Terrain.Area? _map;
    int _mapTurn;

    public TerrainMaker(IMakerHost host) : base(host)
    {
        _line1 = TextBox();
        _label = TextBox();
        _shape = Choose(("Square", "square"), ("Round", "round"));
        _font = FontBox();
        _second = Choose(("One color", "none"), ("Contour lines in the second color", "contours"), ("Snow above a height in the second color", "snow"));
        _contours = Check("Contour lines, raised 0.4 mm");
    }

    public override string? Missing => _map != null ? null : "Type a place and click Get the map.";
    public override string WindowTitle => "Terrain map";
    public override string Heading => "Terrain map";
    public override string HeaderNote =>
        "A piece of real land with its hills and valleys. Type a place or a latitude and longitude and click Get the map: " +
        "the place you type is sent to OpenStreetMap to find it, and the height tiles come from Mapzen Terrain Tiles " +
        "(USGS, SRTM and others).";
    public override string HeadLabel => "Ground from";
    public override string? SecondHeadLabel => "Second color from";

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
        Row("Second color", _second);
        var snow = Num("Snow above", "snow", 1500, 0, 6000, 50, "0", "m");
        _snowRows = new UIElement[] { snow[0], snow[1] };
    }

    public override void ShowPicked() => UpdateRows();
    public override void OnChanged() => UpdateRows();

    void UpdateRows()
    {
        if (_contourRows == null || _snowRows == null) return;
        var second = SecondOf();
        ShowRows(_contourRows, _contours.IsChecked == true || second == "contours");
        ShowRows(_snowRows, second == "snow");
    }

    string SecondOf() => _second.SelectedItem is ComboBoxItem { Tag: string t } ? t : "none";

    Terrain.Spec Spec()
    {
        var second = SecondOf();
        if (second != "none" && !TwoColors) throw new InvalidOperationException("Pick a second toolhead for the second color.");
        var kind = second switch { "contours" => Terrain.SecondColor.Contours, "snow" => Terrain.SecondColor.Snow, _ => Terrain.SecondColor.None };
        var contours = _contours.IsChecked == true || kind == Terrain.SecondColor.Contours;
        return new(N("width"), N("km"), N("tall"), ShapeOf(_shape) == "round", _label.Text, FontOf(_font),
                   kind, N("base"), contours ? N("every") : 0, kind == Terrain.SecondColor.Snow ? N("snow") : double.NaN);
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

    public override List<GeneratedPart> Parts() =>
        Terrain.Make(_map ?? throw new InvalidOperationException("Type a place and click Get the map."), Spec());

    public override Task<List<GeneratedPart>> PartsToSliceAsync() =>
        _map is { } map ? Task.Run(() => Terrain.Make(map, Spec())) : Task.FromResult(Parts());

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
            var spec = Spec();
            var colors = Host.PartColors();
            var png = await Task.Run(() => Generators.Preview(Terrain.Make(map, spec), colors));
            if (turn != _mapTurn) return;
            Host.ShowPng(png, $"{map.Name}. {Terrain.Credit}");
            Host.ShowNote("");
        }
        catch (Exception ex) { if (turn == _mapTurn) Host.ShowNote(PlainError.Text(ex)); }
    }

    public override string TitleFor() =>
        $"Terrain {(_label.Text.Trim().Length > 0 ? _label.Text.Trim() : _line1.Text.Trim())}";
}
