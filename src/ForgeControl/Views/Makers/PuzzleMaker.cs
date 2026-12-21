using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Jigsaw puzzle: pieces printed put together, words in a second colour and a tray.</summary>
public sealed class PuzzleMaker : Maker
{
    readonly ComboBox _shape = null!, _font = null!;
    readonly TextBox _label = null!;
    readonly CheckBox _tray = null!;

    public PuzzleMaker(IMakerHost host) : base(host)
    {
        _shape = Choose(("Rectangle", "rect"), ("Round", "round"));
        _label = TextBox();
        _font = FontBox();
        _tray = Check("A tray to keep it in, printed beside it", true);
    }

    public override string WindowTitle => "Jigsaw puzzle";
    public override string Heading => "Jigsaw puzzle";
    public override string HeaderNote =>
        "A jigsaw puzzle printed put together: the pieces are a small gap apart, so they come off the bed separate. " +
        "Words across the top go in a second color, from the second toolhead, and a tray prints beside it.";
    public override string? SecondHeadLabel => "Words from";

    public override void AddRows()
    {
        Row("Shape", _shape);
        Num("Width", "w", 150, 40, 250, 5);
        Num("Depth", "d", 100, 40, 250, 5);
        Num("Pieces across", "across", 5, 2, 12, unit: "");
        Num("Pieces deep", "back", 4, 2, 12, unit: "");
        Num("Thickness", "thick", 4, 2, 8, 0.5, "0.0");
        Num("Gap between pieces", "gap", 0.4, 0.3, 0.8, 0.05, "0.00");
        Num("Shuffle the knobs", "seed", 1, 1, 50, unit: "");
        Row("Words on top (optional)", _label);
        FontRow(_font);
        Row("", _tray);
    }

    Puzzle.Spec Spec() => new(N("w"), N("d"), (int)N("across"), (int)N("back"), ShapeOf(_shape) == "round",
                              N("thick"), N("gap"), TwoColors ? _label.Text : "", FontOf(_font), _tray.IsChecked == true, (int)N("seed"));

    public override List<GeneratedPart> Parts() => Puzzle.Make(Spec());

    public override string MakeNote() =>
        $"{N("across") * N("back"):0} pieces." + (_label.Text.Trim().Length > 0 && !TwoColors ? " Pick a second toolhead for the words." : "");

    public override string TitleFor() =>
        $"Puzzle {N("across") * N("back"):0} pieces {(_label.Text.Trim().Length > 0 ? _label.Text.Trim() : "")}".Trim();
}
