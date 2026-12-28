using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>A flat ornament with a name on it.</summary>
public sealed class OrnamentMaker : SlowMaker
{
    readonly ComboBox _shape, _font;
    readonly TextBox _name, _more;
    readonly CheckBox _trim;

    public OrnamentMaker(IMakerHost host) : base(host)
    {
        _shape = Choose(Ornaments.Shapes);
        _name = TextBox("Emma");
        _more = TextBox("", "A year or a few words, smaller, under the name");
        _font = FontBox(["Segoe Script", "Segoe Print", "Georgia", "Segoe UI", "Bahnschrift", "Arial Black", "Comic Sans MS", "Brush Script MT", "Lucida Handwriting"]);
        _trim = Check("A raised edge and dots", true);
    }

    public override string WindowTitle => "Ornament";
    public override string Heading => "Ornament";
    public override string HeaderNote =>
        "For the tree, a gift or a window: a shape with a name on it and a loop for a ribbon. The name is made as big as fits, so you only type it.";
    public override string HeadLabel => "Ornament";
    public override string? SecondHeadLabel => "Name and edge";

    public override void AddRows()
    {
        Row("Shape", _shape);
        Row("Name", _name);
        Row("Second line", _more);
        FontRow(_font);
        Num("Size", "size", 80, 40, 200);
        Num("Thick", "thick", 2.4, 1.2, 5, 0.2, "0.0");
        Row("", _trim);
    }

    protected override Func<Built> Job()
    {
        var spec = new Ornaments.Spec(SizeOf(_shape), _name.Text, _more.Text, FontOf(_font), N("size"), N("thick"), 0.8, _trim.IsChecked == true);
        return () =>
        {
            var made = Ornaments.Make(spec);
            return new(made.Parts, $"{made.Wide:0} × {made.High:0} mm{(made.Letters > 0 ? $", with {made.Letters:0.#} mm letters" : "")}.{(made.Letters is > 0 and < 5 ? " Small letters print best at a 0.12 mm layer." : "")}");
        };
    }

    public override string TitleFor() => $"Ornament {_name.Text.Trim()}".TrimEnd();
}
