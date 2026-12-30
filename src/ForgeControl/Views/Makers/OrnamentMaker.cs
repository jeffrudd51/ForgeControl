using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>A cut-out name in a frame, a family tree with a name on every row, a flat Christmas scene or a round bauble, with a name, in one to four colors.</summary>
public sealed class OrnamentMaker : SignMaker
{
    readonly ComboBox _kind, _scene, _shape, _pattern, _font, _frame, _fill, _script, _serif;
    readonly CheckBox _tilt;
    readonly TextBox _name, _more, _back, _names, _year;
    readonly List<UIElement> _cut = new(), _flat = new(), _round = new(), _family = new(), _named = new(), _fonted = new(), _sized = new(), _thick = new(), _second = new();

    public OrnamentMaker(IMakerHost host) : base(host, 4)
    {
        _kind = Choose(("Cut-out name", "cut"), ("Family tree", "family"), ("Flat scene", "flat"), ("Round bauble", "round"));
        _frame = Choose(CutOuts.Frames);
        _fill = Choose(CutOuts.Fills);
        _tilt = Check("Tilt the name a little");
        _script = FontBox(["Script MT Bold", "Brush Script MT", "Segoe Script", "Lucida Handwriting", "Monotype Corsiva", "Gabriola", "Segoe Print", "Segoe UI", "Georgia", "Arial Black"]);
        _scene = Choose(Ornaments.Scenes);
        _shape = Choose(Baubles.Shapes);
        _pattern = Choose(Baubles.Patterns);
        _name = TextBox("Riley");
        _names = TextBox("Riley, Brenna, Grace", "Up to eight names, from the top down, with commas between them");
        _year = TextBox(DateTime.Today.Year.ToString(), "On the top row, or empty for a star");
        _serif = FontBox(["Georgia", "Palatino Linotype", "Book Antiqua", "Segoe UI", "Bahnschrift", "Arial Black", "Comic Sans MS"]);
        _more = TextBox("", "A year or a few words, smaller, with the name");
        _back = TextBox("", "Who it is from, or the year");
        _font = FontBox(["Segoe UI", "Segoe Print", "Segoe Script", "Georgia", "Bahnschrift", "Arial Black", "Comic Sans MS", "Brush Script MT", "Lucida Handwriting"]);
    }

    bool IsCut => SizeOf(_kind) == "cut";
    bool IsFamily => SizeOf(_kind) == "family";
    bool IsRound => SizeOf(_kind) == "round";
    public override string WindowTitle => "Ornament";
    public override string Heading => "Ornament";
    public override string HeaderNote => "A name cut out of a frame with snowflakes round it, a tree with everyone's name on it, Christmas scenes with a name in them, and hollow baubles with the name round the middle. In up to four colors, without supports.";
    protected override bool WithPicture => false;
    protected override int Usable => IsRound || IsCut ? 3 : 4;

    public override void AddRows()
    {
        Row("Kind", _kind);
        void Only(List<UIElement> to, string label, FrameworkElement what) => to.AddRange([Row(label, what), what]);
        Only(_cut, "Frame", _frame);
        Only(_cut, "Design", _fill);
        Only(_flat, "Scene", _scene);
        Only(_round, "Shape", _shape);
        Only(_round, "Pattern", _pattern);
        Only(_named, "Name", _name);
        Only(_family, "Names", _names);
        Only(_family, "Year", _year);
        Only(_second, "Second line", _more);
        Only(_thick, "On the back", _back);
        Only(_fonted, "Font", _font);
        Only(_family, "Font", _serif);
        Only(_cut, "Font", _script);
        Only(_cut, "", _tilt);
        _sized.AddRange(Num("Size", "size", 90, 60, 200));
        _family.AddRange(Num("Size", "tall", 120, 90, 200));
        _thick.AddRange(Num("Thickness", "thick", 2.4, 1.6, 6, 0.2, "0.0"));
        _cut.AddRange(Num("Thickness", "deep", 3, 2, 6, 0.2, "0.0"));
        _round.AddRange(Num("Width", "wide", 70, 45, 120));
        AddColorRows();
    }

    public override void OnChanged()
    {
        base.OnChanged();
        ShowRows(_cut, IsCut);
        ShowRows(_family, IsFamily);
        ShowRows(_flat, !IsCut && !IsRound && !IsFamily);
        ShowRows(_thick, !IsCut && !IsRound);
        ShowRows(_named, !IsFamily);
        ShowRows(_fonted, !IsCut && !IsFamily);
        ShowRows(_second, !IsRound && !IsFamily);
        ShowRows(_sized, !IsRound && !IsFamily);
        ShowRows(_round, IsRound);
    }

    protected override Signs.Spec Spec() => new(null, Line1: IsFamily ? _names.Text : _name.Text);

    protected override Func<Signs.Spec, Signs.Made> Maker()
    {
        var ball = new Baubles.Spec(SizeOf(_shape), SizeOf(_pattern), _name.Text, FontOf(_font), N("wide"));
        var flat = new Ornaments.Spec(SizeOf(_scene), _name.Text, _more.Text, _back.Text, FontOf(_font), N("size"), N("thick"));
        var cut = new CutOuts.Spec(SizeOf(_frame), SizeOf(_fill), _name.Text, _more.Text, FontOf(_script), N("size"), N("deep"), _tilt.IsChecked == true);
        if (IsFamily) flat = new("family", _names.Text, _year.Text, _back.Text, FontOf(_serif), N("tall"), N("thick"));
        if (IsCut) return s => CutOuts.Make(cut with { Colors = s.Colors });
        if (IsRound) return s => Baubles.Make(ball with { Colors = s.Colors });
        return s => Ornaments.Make(flat with { Colors = s.Colors });
    }

    // A bauble prints upside down; the preview shows it as it hangs.
    protected override List<GeneratedPart> ToShow(List<GeneratedPart> parts) => parts.Any(p => p.Name == "bauble") ? Baubles.Hanging(parts) : parts;

    public override string TitleFor() => IsFamily ? "Family tree ornament" : $"Ornament {_name.Text.Trim()}".TrimEnd();
}
