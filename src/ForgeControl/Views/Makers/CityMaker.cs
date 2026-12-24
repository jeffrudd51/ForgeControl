using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>City map: buildings at their real heights, with the streets and water round them.</summary>
public sealed class CityMaker : Maker
{
    readonly TextBox _line1, _label;
    readonly ComboBox _shape = null!, _font = null!;
    CityMap.Area? _map;
    int _mapTurn;

    public CityMaker(IMakerHost host) : base(host)
    {
        _line1 = TextBox();
        _label = TextBox();
        _shape = Choose(("Square", "square"), ("Round", "round"));
        _font = FontBox();
    }

    public override string? Missing => _map != null ? null : "Type a place and click Get the map.";
    public override string WindowTitle => "City map";
    public override string Heading => "City map";
    public override string HeaderNote =>
        "Buildings at their real heights, with the streets and water round them. Type an address, a town or a latitude and " +
        "longitude and click Get the map: the place you type is sent to OpenStreetMap, which the map comes from.";
    public override string HeadLabel => "Buildings from";
    public override string? SecondHeadLabel => "Streets from";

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
    }

    CityMap.Spec Spec() => new(N("width"), N("meters"), N("tall"), ShapeOf(_shape) == "round", _label.Text, FontOf(_font), TwoColors);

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

    public override List<GeneratedPart> Parts() =>
        CityMap.Make(_map ?? throw new InvalidOperationException("Type a place and click Get the map."), Spec());

    public override Task<List<GeneratedPart>> PartsToSliceAsync() =>
        _map is { } map ? Task.Run(() => CityMap.Make(map, Spec())) : Task.FromResult(Parts());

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
        var spec = Spec();
        var colors = Host.PartColors();
        try
        {
            var png = await Task.Run(() => Generators.Preview(CityMap.Make(map, spec), colors));
            if (turn != _mapTurn) return;
            Host.ShowPng(png, $"{map.Buildings.Count} buildings. {CityMap.Credit}");
            Host.ShowNote("");
        }
        catch (Exception ex) { if (turn == _mapTurn) Host.ShowNote(PlainError.Text(ex)); }
    }

    public override string TitleFor() =>
        $"City map {(_label.Text.Trim().Length > 0 ? _label.Text.Trim() : _line1.Text.Trim())}";
}
