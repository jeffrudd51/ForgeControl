using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Cookie cutter: round, heart or star, or the outline of a picture with a stamp for the lines inside it.</summary>
public sealed class CookieCutterMaker : SlowMaker
{
    readonly ComboBox _shape = null!, _stamp = null!;
    readonly CheckBox _noBackground = null!;
    readonly TextBlock _fileName = new();
    readonly List<UIElement> _pictureRows = new(), _stampRows = new();
    string? _file;
    (string File, bool NoBackground, PictureShapes.Areas Areas)? _read;

    public CookieCutterMaker(IMakerHost host) : base(host)
    {
        _shape = Choose([.. OrnamentArt.Cookies, ("Round", "round"), ("Heart", "heart"), ("Star", "star"), ("From a picture", "picture")]);
        _stamp = Choose(("The lines in it", "lines"), ("Where its colors meet", "edges"), ("No stamp", "none"));
        _noBackground = Check("Remove the background", true, "Takes away the color round the edge of the picture. A see-through background always goes.");
    }

    public override string WindowTitle => "Cookie cutter";
    public override string Heading => "Cookie cutter";
    public override string HeaderNote =>
        "A cutter with a lip to press, and a stamp that drops through it and presses the details into the cookie. Pick a shape, or make one from " +
        "your own picture. Turn the cutter over to use it: the lip goes on top. The stamp is shown from both sides, with its handle in the middle of its back.";

    protected override List<GeneratedPart> ToShow(List<GeneratedPart> parts) => CookieCutters.ToShow(parts);

    bool Picture => ShapeOf(_shape) == "picture";
    public override string? Missing => Picture && _file == null ? "Choose a picture first." : null;

    public override void AddRows()
    {
        Row("Shape", _shape);
        var file = FileRow(_fileName, "A drawing or clip art", Pick);
        _pictureRows.AddRange([Row("Picture", file), file, Row("", _noBackground), _noBackground]);
        Num("Width", "width", 80, 40, 160);
        Num("Wall", "wall", 1.2, 0.8, 2.4, 0.2, "0.0");
        Num("Height", "height", 20, 10, 30);
        _pictureRows.AddRange(Num("Smooth the outline", "soft", 1.5, 0, 6, 0.5, "0.0"));
        _stampRows.AddRange([Row("Stamp", _stamp), _stamp]);
    }

    bool Simple => ShapeOf(_shape) is "round" or "heart" or "star";
    public override void ShowPicked() { ShowRows(_pictureRows, Picture); ShowRows(_stampRows, !Simple); }
    public override void OnChanged() => ShowPicked();

    void Pick()
    {
        if (Host.PickFile("A picture", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|All files|*.*") is not { } file) return;
        _file = file;
        _fileName.Text = System.IO.Path.GetFileName(file);
        Changed();
    }

    protected override Func<Built> Job()
    {
        var (shape, wide, wall, high) = (ShapeOf(_shape), N("width"), N("wall"), N("height"));
        if (Simple) return () => new(ForgeControl.Services.Makers.CookieCutter(shape, wide, wall, high), "");
        var (file, noBackground, read) = (_file!, _noBackground.IsChecked == true, _read);
        var spec = new CookieCutters.Spec(wide, wall, high, Picture ? N("soft") : 1, SizeOf(_stamp));
        if (!Picture) return () => { var (parts, note) = CookieCutters.Make(OrnamentArt.Cookie(shape), spec); return new(parts, note); };
        return () =>
        {
            if (read is not { } r || r.File != file || r.NoBackground != noBackground) read = _read = (file, noBackground, PictureShapes.Read(file, 4, noBackground));
            var (parts, note) = CookieCutters.Make(read.Value.Areas, spec);
            return new(parts, note);
        };
    }

    public override string TitleFor() => $"Cookie cutter {ShapeOf(_shape)} {N("width"):0}";
}
