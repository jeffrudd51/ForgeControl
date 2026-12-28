using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>A pocket clicker round one to four mechanical keyboard switches.</summary>
public sealed class ClickerMaker : SlowMaker
{
    readonly TextBox _letters;
    readonly ComboBox _font;
    readonly CheckBox _loop, _two;

    public ClickerMaker(IMakerHost host) : base(host)
    {
        _letters = TextBox("FC", "One letter for each button");
        _letters.MaxLength = 4;
        _font = FontBox();
        _loop = Check("A loop for a key ring", true);
        _two = Check("The letters in a second color", true);
        _two.Click += (_, _) => Host.ShowSecondRows(_two.IsChecked == true);
    }

    public override string WindowTitle => "Clicker";
    public override string Heading => "Clicker";
    public override string HeaderNote =>
        "Something to click in your pocket: a small case with a letter on every button. It holds real keyboard switches (you buy those, " +
        "the usual MX style), which do the clicking. The lid presses in, no screws or glue.";
    public override string HeadLabel => "Case and buttons";
    public override string? SecondHeadLabel => "Letters";
    public override bool TwoColors => _two.IsChecked == true && base.TwoColors;

    public override void AddRows()
    {
        Row("On the buttons", _letters);
        Num("Buttons", "count", 2, 1, 4, unit: "");
        FontRow(_font);
        Row("", _loop);
        Row("", _two);
        Num("Play", "play", 0.1, 0, 0.3, 0.05, "0.00");
    }

    string _was = "FC";
    public override void OnChanged()
    {
        // Typing letters sets how many buttons there are; the slider can still add blank ones.
        var now = _letters.Text.Trim();
        if (now == _was) return;
        _was = now;
        if (now.Length > 0) SliderOf("count").Value = now.Length;
    }

    protected override Func<Built> Job()
    {
        var spec = new Clickers.Spec(_letters.Text.Trim(), (int)N("count"), FontOf(_font), _loop.IsChecked == true, TwoColors, N("play"));
        return () => new(Clickers.Make(spec), Clickers.Note(spec) + " Shown as it prints. If a switch is loose or tight, change the play.");
    }

    public override string TitleFor() => $"Clicker {_letters.Text.Trim()}".TrimEnd();
}
