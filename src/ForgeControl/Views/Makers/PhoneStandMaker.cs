using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>A desk stand made to measure for the phone picked.</summary>
public sealed class PhoneStandMaker : SlowMaker
{
    readonly ComboBox _brand, _phone, _style, _case, _font;
    readonly CheckBox _cable;
    readonly TextBox _words;
    readonly List<UIElement> _phoneRows = [], _sizeRows = [];
    string _shown = "";

    public PhoneStandMaker(IMakerHost host) : base(host)
    {
        _brand = Choose([.. PhoneStands.Phones.Select(p => (p.Maker, p.Maker)), ("Another phone", "")]);
        _phone = Choose();
        _style = Choose(PhoneStands.Styles);
        _case = Choose(PhoneStands.Cases);
        _case.SelectedIndex = 1;
        _cable = Check("A gap for the charging cable", true, "Raises the phone so a plug fits under it");
        _words = TextBox("", "A name or a word on the foot, in front of the phone");
        _font = FontBox();
        Fill();
    }

    public override string WindowTitle => "Phone stand";
    public override string Heading => "Phone stand";
    public override string HeaderNote =>
        "Pick your phone and a style, and the stand is made to fit it, with its case if it has one. It prints standing up in one piece, without supports, and holds the phone upright or on its side.";
    public override string HeadLabel => "Stand";
    public override string? SecondHeadLabel => "Words";

    public override void AddRows()
    {
        Row("Make", _brand);
        _phoneRows.AddRange([Row("Model", _phone), _phone]);
        _sizeRows.AddRange([.. Num("Height", "high", 155, 80, 300, 0.5, "0.0"), .. Num("Width", "wide", 75, 45, 220, 0.5, "0.0"), .. Num("Thickness", "thick", 8.5, 4, 25, 0.1, "0.0")]);
        Row("Case", _case);
        Row("Style", _style);
        Num("Leans back", "lean", 20, 10, 35, 1, "0", "°");
        Row("", _cable);
        Row("Words (optional)", _words);
        FontRow(_font);
        OnChanged();
    }

    /// <summary>The models of the make picked.</summary>
    void Fill()
    {
        _shown = SizeOf(_brand);
        _phone.Items.Clear();
        foreach (var p in PhoneStands.Phones.FirstOrDefault(x => x.Maker == _shown).Phones ?? []) _phone.Items.Add(new ComboBoxItem { Content = p.Name, Tag = p.Name });
        _phone.SelectedIndex = _phone.Items.Count > 0 ? 0 : -1;
    }

    public override void ShowPicked() => OnChanged();

    public override void OnChanged()
    {
        if (_sizeRows.Count == 0) return;
        if (_shown != SizeOf(_brand)) Fill();
        ShowRows(_phoneRows, _shown.Length > 0);
        ShowRows(_sizeRows, _shown.Length == 0);
    }

    PhoneStands.Phone Phone() =>
        PhoneStands.Phones.FirstOrDefault(x => x.Maker == SizeOf(_brand)).Phones?.FirstOrDefault(p => p.Name == SizeOf(_phone)) ?? new("phone", N("high"), N("wide"), N("thick"));

    protected override Func<Built> Job()
    {
        var spec = new PhoneStands.Spec(Phone(), SizeOf(_style), double.Parse(SizeOf(_case), Inv), N("lean"), _cable.IsChecked == true, _words.Text, FontOf(_font));
        return () =>
        {
            var made = PhoneStands.Make(spec);
            return new(made.Parts, $"{made.Wide:0} × {made.Deep:0} mm, {made.High:0} mm high. Shown as it prints. PETG is best where the sun gets to it: PLA goes soft in a hot car.");
        };
    }

    public override string TitleFor() => $"Phone stand {Phone().Name}";
}
