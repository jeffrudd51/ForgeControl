using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>A mouthpiece for a saxophone or a brass instrument, and three short test pieces to find the size that fits.</summary>
public sealed class MouthpieceMaker : SlowMaker
{
    readonly ComboBox _horn, _what, _sound, _size;
    readonly List<UIElement> _sax = [], _brass = [];
    string _was = "", _wasSize = "";
    bool _filling;

    public MouthpieceMaker(IMakerHost host) : base(host)
    {
        _horn = Choose([.. Mouthpieces.Saxes.Select(s => (s.Name, s.Tag)), .. Mouthpieces.Horns.Select(h => (h.Name, h.Tag))]);
        _horn.SelectedIndex = 1;
        _what = Choose(("The mouthpiece", "whole"), ("Test pieces for the fit", "test"));
        _sound = Choose(Mouthpieces.Sounds);
        _size = Choose(("", "0"));
    }

    public override string WindowTitle => "Mouthpiece";
    public override string Heading => "Mouthpiece";
    public override string HeaderNote =>
        "A mouthpiece for soprano, alto, tenor or baritone sax, trumpet, cornet, French horn, trombone, euphonium or tuba. Measure the one you have and print the test pieces first. " +
        "For trying shapes and practice: print it at 0.08 mm layers in PLA or PETG, smooth the edges that touch your lips, wash it in cool soapy water after playing, and replace it when it wears, because layer lines hold dirt.";

    public override void AddRows()
    {
        Row("Instrument", _horn);
        Row("Start from", _size);
        Row("Make", _what);
        var (s, h) = (Mouthpieces.Saxes[1], Mouthpieces.Horns[0]);
        _sax.AddRange([.. Num("Hole for the neck, across", "bore", s.Shank, 9, 22, 0.1, "0.0"), .. Num("Reed's width at its tip", "reed", s.Reed, 10, 24, 0.1, "0.0"),
            .. Num("Tip opening", "tip", s.Tip, 0.8, 4, 0.05, "0.00"), .. Num("Length of the curve to the tip", "facing", s.Facing, 14, 34, 1, "0"), Row("Sound", _sound), _sound]);
        _brass.AddRange([.. Num("Shank, across its thin end", "shank", h.Shank, 6, 18, 0.05, "0.00"), .. Num("Cup, across inside the rim", "cup", h.Cup, 12, 40, 0.1, "0.0"),
            .. Num("Cup depth", "deep", h.Deep, 7, 45, 0.5, "0.0"), .. Num("Throat, across", "throat", h.Throat, 2.5, 10, 0.05, "0.00"), .. Num("Rim width", "rim", h.Rim, 3, 9, 0.1, "0.0")]);
        OnChanged();
    }

    public override void ShowPicked() => OnChanged();

    public override void OnChanged()
    {
        if (_brass.Count == 0) return;
        var tag = SizeOf(_horn);
        var sax = Mouthpieces.Saxes.FirstOrDefault(s => s.Tag == tag);
        ShowRows(_sax, sax != null);
        ShowRows(_brass, sax == null);
        if (_filling) return;
        void Set(params (string Key, double Value)[] all) { foreach (var (key, v) in all) if (v > 0) SliderOf(key).Value = v; }
        if (tag != _was)
        {
            // Another instrument starts from its own usual sizes.
            _was = tag;
            _wasSize = "";
            if (sax != null) Set(("bore", sax.Shank), ("reed", sax.Reed));
            else Set(("shank", Mouthpieces.Horns.First(x => x.Tag == tag).Shank));
            _filling = true;
            _size.Items.Clear();
            foreach (var s in Mouthpieces.Sizes.Where(s => s.For == tag)) _size.Items.Add(new ComboBoxItem { Content = s.Name, Tag = s.Name });
            _size.SelectedIndex = 0;
            _filling = false;
        }
        if (SizeOf(_size) is var name && name != _wasSize && Mouthpieces.Sizes.FirstOrDefault(s => s.For == tag && s.Name == name) is { } z)
        {
            _wasSize = name;
            Set(("tip", z.Tip), ("facing", z.Facing), ("cup", z.Cup), ("deep", z.Deep), ("throat", z.Throat), ("rim", z.Rim));
        }
    }

    protected override Func<Built> Job()
    {
        var (tag, test) = (SizeOf(_horn), SizeOf(_what) == "test");
        if (Mouthpieces.Saxes.FirstOrDefault(s => s.Tag == tag) is { } sax)
        {
            var (s, sound) = (sax with { Shank = N("bore"), Reed = N("reed"), Tip = N("tip"), Facing = N("facing") }, SizeOf(_sound));
            if (test) return () => new(Mouthpieces.Test(s.Shank, false), Tests(s.Shank, "slides onto the neck's cork with a firm twist"));
            return () => new([new("mouthpiece", Mouthpieces.Make(s, sound))],
                $"{s.Long:0} mm long, tip opening {s.Tip:0.00} mm. Prints standing up, no supports. Rub the flat side on fine sandpaper on a flat table until it is even: a reed only seals on a flat table.");
        }
        var h = Mouthpieces.Horns.First(x => x.Tag == tag) with { Shank = N("shank"), Cup = N("cup"), Deep = N("deep"), Throat = N("throat"), Rim = N("rim") };
        if (test) return () => new(Mouthpieces.Test(h.Shank, true), Tests(h.Shank, "goes in as far as your own mouthpiece and doesn't wobble"));
        return () => new([new("mouthpiece", Mouthpieces.Make(h))],
            $"{h.Long:0} mm long, cup {h.Cup:0.0} mm across, throat {h.Throat:0.00} mm. Prints standing up, no supports; add a brim. Don't force it into the instrument.");
    }

    static string Tests(double size, string fits) =>
        $"Three short ends: one mark is {size - Mouthpieces.TestStep:0.0#} mm, two is {size:0.0#} mm and three is {size + Mouthpieces.TestStep:0.0#} mm. Use the size that {fits}.";

    public override string TitleFor() => $"Mouthpiece {SizeOf(_horn)}{(SizeOf(_what) == "test" ? " test" : "")}";
}
