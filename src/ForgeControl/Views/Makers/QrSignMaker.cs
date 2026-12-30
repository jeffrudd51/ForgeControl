using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>QR code sign: a plate with a QR code and a line of words.</summary>
public sealed class QrSignMaker : Maker
{
    readonly ComboBox _shape = null!, _font = null!;
    readonly TextBox _line1, _change, _line2, _label, _more;
    readonly CheckBox _foot;
    readonly List<UIElement> _wifiRows = new(), _linkRows = new();

    public QrSignMaker(IMakerHost host) : base(host)
    {
        _shape = new ComboBox();
        foreach (var (text, tag) in new[] { ("Join a Wi-Fi network", "wifi"), ("Open a link, or show a text", "text") })
            _shape.Items.Add(new ComboBoxItem { Content = text, Tag = tag });
        _shape.SelectedIndex = 0;
        _shape.SelectionChanged += (_, _) => { ShowPicked(); Changed(); };
        _line1 = TextBox(tip: "The network's name, exactly as your phone shows it");
        _change = TextBox(tip: "Only in the code itself: ForgeControl doesn't keep it. Anyone who can scan the sign can join the network.");
        _line2 = TextBox("https://");
        _label = TextBox("Scan for Wi-Fi");
        _more = TextBox("", "Smaller, along the bottom: the network's name, a table number, a web address");
        _foot = Check("A foot, to stand it on a table", true);
        _font = FontBox();
    }

    public override string? Missing
    {
        get
        {
            try { _ = QrText; } catch (Exception ex) { return ex.Message; }
            return TwoColors ? null : "Pick a second toolhead for the code: in one color a phone can't read it.";
        }
    }
    public override string WindowTitle => "QR code sign";
    public override string Heading => "QR code sign";
    public override string HeaderNote =>
        "A finished card: the code in a frame, with an icon and your words. Guests point their phone at it. Put a light filament in the plate's toolhead and a dark one in the " +
        "code's. Try the picture with your phone before you print it.";
    public override string HeadLabel => "Plate from";
    public override string? SecondHeadLabel => "Code from";

    public override void AddRows()
    {
        Row("What it does", _shape);
        _wifiRows.Add(Row("Network name", _line1)); _wifiRows.Add(_line1);
        _wifiRows.Add(Row("Password", _change)); _wifiRows.Add(_change);
        _linkRows.Add(Row("Link or text", _line2)); _linkRows.Add(_line2);
        Row("Headline", _label);
        Row("Below the code", _more);
        FontRow(_font);
        Num("Width", "width", 90, 40, 200);
        Row("", _foot);
    }

    public override void ShowPicked()
    {
        ShowRows(_wifiRows, ShapeOf(_shape) == "wifi");
        ShowRows(_linkRows, ShapeOf(_shape) == "text");
        if (_label.Text is "Scan for Wi-Fi" or "Scan me") _label.Text = ShapeOf(_shape) == "wifi" ? "Scan for Wi-Fi" : "Scan me";
    }

    /// <summary>What the code holds. It can be a password: it goes into no title, file name or log.</summary>
    string QrText => ShapeOf(_shape) == "wifi" ? QrCode.WiFi(_line1.Text, _change.Text)
        : _line2.Text.Trim() is var t && t is "" or "https://" ? throw new InvalidOperationException("Type the link or the text.") : _line2.Text.Trim();

    QrSigns.Card Card => new(QrText, _label.Text, _more.Text, ShapeOf(_shape) == "wifi", FontOf(_font), N("width"), _foot.IsChecked == true);
    public override List<GeneratedPart> Parts() => QrSigns.Make(Card);

    public override Task<List<GeneratedPart>> PartsToSliceAsync()
    {
        var parts = Parts();
        if (!TwoColors) throw new InvalidOperationException("Pick a second toolhead for the code: in one color a phone can't read it.");
        return Task.FromResult(parts);
    }

    public override void Redraw()
    {
        try
        {
            var colors = Host.PartColors();
            Host.ShowPng(QrSigns.CardPicture(Card, TwoColors ? colors[0] : Colors.White, TwoColors ? colors[1] : Colors.Black),
                    "Scan this with your phone to try it.");
            var bad = TwoColors ? QrSigns.ColorNote(colors[0], colors[1]) : "Pick a second toolhead for the code: in one color a phone can't read it.";
            Host.ShowNote(bad);
        }
        catch (Exception ex) { Host.ShowNote(PlainError.Text(ex)); }
    }

    public override string TitleFor() => $"QR sign {_label.Text.Trim()}".Trim();
}
