using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>A photo as dots, on tiles that lock together on a wall.</summary>
public sealed class PhotoWallMaker : Maker
{
    static readonly (string Name, Color Ideal)[] Usual =
        [("Tile", Color.FromRgb(0xF4, 0xF4, 0xF0)), ("Dots", Color.FromRgb(0x1C, 0x1C, 0x20)), ("Dots, color 2", Color.FromRgb(0xE4, 0x5A, 0x2A)), ("Dots, color 3", Color.FromRgb(0x2F, 0x7F, 0xD0))];

    readonly FilamentRows _fils;
    readonly TextBlock _photoName = new();
    readonly ComboBox _colors, _turn, _tile;
    string? _photo;
    int _turnOf;
    List<int> _used = [0, 1];

    public PhotoWallMaker(IMakerHost host) : base(host)
    {
        _colors = Choose(("One color of dots", "2"), ("Two colors of dots", "3"), ("Three colors of dots", "4"));
        _turn = Choose(("As it is", "0"), ("A quarter turn right", "1"), ("Upside down", "2"), ("A quarter turn left", "3"));
        _tile = Choose(("120 mm", "120"), ("80 mm", "80"), ("100 mm", "100"), ("160 mm", "160"), ("200 mm", "200"));
        _fils = new FilamentRows(host, Changed);
    }

    public override string? Missing => _photo is { Length: > 0 } p && File.Exists(p) ? null : "Choose a photo first.";
    public override string WindowTitle => "Photo wall";
    public override string Heading => "Photo wall";
    public override string HeaderNote =>
        "A photo as dots, big enough to see across a room, on tiles that lock together. The dots are only two layers deep, so it takes " +
        "little of the other colors. Hang it with tape strips. It looks best from a few steps away.";
    public override bool OwnsHeads => true;
    public override bool OwnLayers => true;

    public override void AddRows()
    {
        Row("Photo", FileRow(_photoName, "No photo yet", Pick));
        Row("Turn the photo", _turn);
        Row("Tile size", _tile);
        Num("Tiles across", "across", 2, 1, 8, unit: "");
        Num("Tiles down", "down", 2, 1, 8, unit: "");
        Num("Between dots", "dot", 4, 2.4, 10, 0.2, "0.0");
        Num("Thick", "thick", 2.4, 1.6, 4, 0.2, "0.0");
        Row("Colors", _colors);
        foreach (var (name, ideal) in Usual) _fils.Add(name, ideal, Row);
    }

    int Colors => int.Parse(SizeOf(_colors), Inv);
    public override void ShowPicked() => OnChanged();
    public override void OnChanged() { for (var i = 0; i < _fils.All.Count; i++) ShowRows(_fils.All[i].Rows, i < Colors); }
    public override void AfterHeads() { _fils.AfterHeads(4); Changed(); }

    void Pick()
    {
        if (Host.PickFile("A photo for the wall", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*") is not { } file) return;
        _photo = file;
        _photoName.Text = Path.GetFileName(file);
        _photoName.Foreground = Host.Brush("TextFillColorPrimaryBrush");
        // As many tiles each way as suit the photo's shape, about four in all.
        var (w, h) = Lithophane.ShapeOf(file, int.Parse(SizeOf(_turn), Inv));
        if (w > 0) (SliderOf("across").Value, SliderOf("down").Value) = w > h * 1.25 ? (3, 2) : h > w * 1.25 ? (2, 3) : (2, 2);
        Changed();
    }

    PhotoWall.Spec Spec() => new(double.Parse(SizeOf(_tile), Inv), (int)N("across"), (int)N("down"), N("dot"),
        _fils.All.Take(Colors).Select(_fils.ColorOf).ToList(), N("thick"), int.Parse(SizeOf(_turn), Inv));

    /// <summary>The filaments the tiles use, numbered without gaps: a color no dot came nearest to asks for no spool.</summary>
    List<GeneratedPart> Take(List<GeneratedPart> parts)
    {
        _used = parts.Select(p => p.Filament - 1).Distinct().Order().ToList();
        return parts.Select(p => p with { Filament = _used.IndexOf(p.Filament - 1) + 1 }).ToList();
    }

    public override List<GeneratedPart> Parts() => Take(PhotoWall.Make(_photo ?? throw new InvalidOperationException("Choose a photo first."), Spec()).Parts);

    public override async Task<List<GeneratedPart>> PartsToSliceAsync()
    {
        var (photo, spec) = (_photo ?? throw new InvalidOperationException("Choose a photo first."), Spec());
        return Take(await Task.Run(() => PhotoWall.Make(photo, spec).Parts));
    }

    IEnumerable<FilamentRows.Fil> Used() => _used.Select(i => _fils.All[i]);
    public override IReadOnlyList<(int Head, string Preset)>? SliceFilaments() => _fils.Slice(Used());
    public override IReadOnlyList<Color>? FilamentColors => Used().Select(_fils.ColorOf).ToList();
    public override Action<System.Text.Json.Nodes.JsonObject>? ProcessTweak => PhotoWall.Process;
    public override string TitleFor() => $"Photo wall {(_photo is { Length: > 0 } f ? Path.GetFileNameWithoutExtension(f) : "")}".TrimEnd();
    public override string MakeNote() => Note(Spec());

    static string Note(PhotoWall.Spec spec) =>
        $"{spec.Tile * spec.Across:0} × {spec.Tile * spec.Down:0} mm on the wall, from the front. The tiles print face down, so in the slicer you see their backs, left and right swapped." +
        (Plates(spec) is > 1 and var plates ? $" They take {plates} plates: Print does the first, and Open in slicer has them all." : "");

    public override async void Redraw()
    {
        var turn = ++_turnOf;
        if (Missing is { } first) { Host.ShowNoPicture(first); return; }
        try
        {
            var (photo, spec) = (_photo!, Spec());
            var png = await Task.Run(() => Draw(photo, spec));
            if (turn != _turnOf) return;
            Host.ShowPng(png, Note(spec));
            Host.ShowNote("");
        }
        catch (Exception ex) { if (turn == _turnOf) Host.ShowNote(PlainError.Text(ex)); }
    }

    /// <summary>About how many plates the tiles take, each with its prime tower.</summary>
    static int Plates(PhotoWall.Spec s)
    {
        var tiles = Enumerable.Repeat((s.Tile + 6, s.Tile + 6, false), s.Across * s.Down).ToList();
        for (var each = tiles.Count; each > 0; each--)
            if (OnePlate.Pack(270, 270, [.. tiles.Take(each), OnePlate.TowerSize(35, 3, true, 1)]) != null) return (tiles.Count + each - 1) / each;
        return tiles.Count;
    }

    static byte[] Draw(string photo, PhotoWall.Spec spec)
    {
        var pic = Lithophane.LoadTurned(photo, spec.Turn);
        return Lithophane.Png(PhotoWall.Picture(PhotoWall.Work(pic, spec), spec));
    }

    public override byte[]? ScreenPicture() { try { return Missing == null ? Draw(_photo!, Spec()) : null; } catch { return null; } }
}
