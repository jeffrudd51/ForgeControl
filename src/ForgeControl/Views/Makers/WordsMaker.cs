using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Words on a model: raised words on the top or the front of your own model (and the flip print).</summary>
public sealed class WordsMaker : Maker
{
    readonly TextBlock _modelName = new();
    readonly TextBox _line1;
    readonly ComboBox _font, _place;
    readonly CheckBox _separate, _flip;
    readonly TextBlock _flipNote;
    UIElement? _flipRow, _flipNoteRow;
    string? _modelPath;
    Mesh? _loaded;
    double _loadedHeight;
    (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) _loadedBounds;

    public WordsMaker(IMakerHost host) : base(host)
    {
        _line1 = TextBox("Your words");
        _font = FontBox();
        _place = new ComboBox();
        _place.Items.Add(new ComboBoxItem { Content = "On the top", Tag = false });
        _place.Items.Add(new ComboBoxItem { Content = "On the front", Tag = true });
        _place.SelectedIndex = 0;
        _separate = new CheckBox { Content = "Words in their own color", ToolTip = "Make the words a part of their own on filament 2, so they print in the second head's color." };
        _separate.Click += (_, _) =>
        {
            if (_separate.IsChecked == true && Host.SecondHead is null)
            {
                var others = Host.OtherHeads(Host.Head);
                if (others.Count > 0) Host.SelectSecondHead(others[0]);
            }
            ShowSeparateColourRows();
            Changed();
        };
        _flip = new CheckBox
        {
            Content = "Print it upright, then flip it for the words",
            ToolTip = "Print the model on plate 1, pause, turn it onto its back between two printed stops, and print the words on top on plate 2.",
        };
        _flip.Click += (_, _) =>
        {
            EnsureFlipWordsHead();
            ShowSeparateColourRows();
            Changed();
        };
        _place.SelectionChanged += (_, _) =>
        {
            if (!FrontPicked && _flip.IsChecked == true) _flip.IsChecked = false;
            ShowFlipRows();
            EnsureFlipWordsHead();
            ShowSeparateColourRows();
            Changed();
        };
        _flipNote = new TextBlock
        {
            Style = Host.Caption, TextWrapping = TextWrapping.Wrap,
            Text = "The print pauses after the model. Lay it on its back between the two stops and press Resume. One head swap instead of one per layer.",
        };
    }

    public override string WindowTitle => "Words on a model";
    public override string Heading => "Words on a model";
    public override string HeaderNote =>
        "Open a 3MF, STL or OBJ and put raised words on its top or its front. The model is scaled to the size you pick and stands on " +
        "the bed. A name, a date or a serial number takes a minute; no second color is used.";
    public override string? SecondHeadLabel => "Words from";
    public override bool HideSecondRowsAtStart => true;
    public override bool TwoColors => (_separate.IsChecked == true || FlipWanted) && Host.SecondHead is int hw && hw != Host.Head;
    public override bool FlipWanted => FeatureSwitch.FlipPrint && FrontPicked && _flip.IsChecked == true;

    public override void AddRows()
    {
        Row("Model", FileRow(_modelName, "No model yet", PickModel));
        Row("Words", _line1);
        FontRow(_font);
        Num("Letter height", "cap", 10, 4, 40);
        Row("Where", _place);
        _flipRow = Row("", _flip);
        _flipNoteRow = Row("", _flipNote);
        _flipRow.Visibility = _flipNoteRow.Visibility = Visibility.Collapsed;
        Num("Stands out", "proud", 1, 0.4, 3, 0.2, "0.0");
        Num("Model height", "size", 60, 10, 250);
        Row("", _separate);
    }

    public override void OnChanged() => ShowFlipRows();

    public override void AfterHeads()
    {
        if (!(_separate.IsChecked == true || FlipWanted)) return;
        EnsureFlipWordsHead();
        if (Host.SecondHead is null || Host.SecondHead == Host.Head)
        {
            var others = Host.OtherHeads(Host.Head);
            if (others.Count > 0 && Host.SecondHead != others[0]) Host.SelectSecondHead(others[0]);
        }
    }

    bool FrontPicked => (_place.SelectedItem as ComboBoxItem)?.Tag is true;

    void ShowFlipRows()
    {
        if (_flipRow == null || _flipNoteRow == null) return;
        var front = FeatureSwitch.FlipPrint && FrontPicked;
        _flipRow.Visibility = front ? Visibility.Visible : Visibility.Collapsed;
        _flipNoteRow.Visibility = front && _flip.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>When the flip is ticked, pick another toolhead for the words, a smaller nozzle first.</summary>
    void EnsureFlipWordsHead()
    {
        if (!FlipWanted) return;
        var modelHead = Host.Head;
        if (Host.SecondHead is int cur && cur != modelHead) return;
        var p = Host.Printer;
        var other = Host.OtherHeads(modelHead)
            .OrderBy(h =>
            {
                var n = p != null && h < p.Tools.Count ? p.Tools[h].Nozzle : null;
                var mn = p != null && modelHead is int mh && mh < p.Tools.Count ? p.Tools[mh].Nozzle : null;
                return n != null && mn != null && n.Size < mn.Size - 1e-6 ? 0 : 1;
            })
            .ThenBy(h => h).Cast<int?>().FirstOrDefault();
        if (other != null) Host.SelectSecondHead(other.Value);
    }

    void ShowSeparateColourRows() => Host.ShowSecondRows(_separate.IsChecked == true || FlipWanted);

    void PickModel()
    {
        var file = Host.PickFile("A model to put words on", "Models|*.3mf;*.stl;*.obj|All files|*.*");
        if (file == null) return;
        _modelPath = file;
        _loaded = null;
        _modelName.Text = Path.GetFileName(file);
        _modelName.Foreground = Host.Brush("TextFillColorPrimaryBrush");
        Changed();
    }

    public override List<GeneratedPart> Parts() => WordsParts();

    /// <summary>The STL loaded for the words, scaled to the size slider; reloaded when either changes.</summary>
    Mesh WordsModel()
    {
        if (_modelPath is not { Length: > 0 } path) throw new InvalidOperationException("Choose a model first.");
        if (_loaded == null || _loadedFrom != path || Math.Abs(_loadedHeight - N("size")) > 0.05)
        {
            _loaded = TextOnModel.Load(path, N("size"));
            _loadedFrom = path;
            _loadedHeight = N("size");
            _loadedBounds = Bounds(_loaded);
        }
        return _loaded;
    }

    string? _loadedFrom;

    List<GeneratedPart> WordsParts()
    {
        var model = WordsModel();
        var text = _line1.Text.Trim();
        if (text.Length == 0) throw new InvalidOperationException("Type the words.");
        var front = (_place.SelectedItem as ComboBoxItem)?.Tag is true;
        var b = _loadedBounds;
        var cap = N("cap");
        var (w, h) = TextMesh.Measure(text, cap, FontOf(_font));
        // Keep the words on the model, with a little room at the sides.
        var maxW = Math.Max(2, (b.MaxX - b.MinX) * 0.9);
        if (front) maxW = Math.Min(maxW, Math.Max(2, b.MaxZ - b.MinZ));
        if (w > maxW && w > 0)
        {
            cap *= maxW / w;
            (w, h) = TextMesh.Measure(text, cap, FontOf(_font));
        }
        var x = -(w / 2);
        var y = front ? (b.MinZ + b.MaxZ) / 2 - h / 2 : (b.MinY + b.MaxY) / 2 - h / 2;
        var separate = _separate.IsChecked == true;
        if (separate && !TwoColors) throw new InvalidOperationException("Pick a second toolhead and its preset for the words.");
        return TextOnModel.Place(model, text, FontOf(_font), cap, front, x, y, N("proud"), separate);
    }

    static (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) Bounds(Mesh m)
    {
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (var t in m.Faces)
            foreach (var v in t)
            {
                minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X);
                minY = Math.Min(minY, v.Y); maxY = Math.Max(maxY, v.Y);
                minZ = Math.Min(minZ, v.Z); maxZ = Math.Max(maxZ, v.Z);
            }
        return (minX, minY, minZ, maxX, maxY, maxZ);
    }

    public override void Redraw()
    {
        if (_modelPath == null)
        {
            Host.ShowNoPicture("Choose a model (3MF, STL or OBJ) to put words on.");
            Host.ShowNote("");
            return;
        }
        base.Redraw();
    }

    public override Task<GeneratedPrint> MakeFlipAsync(string title, string machine, string process, IReadOnlyList<string> fils,
        IReadOnlyList<int> heads, IReadOnlyList<Nozzle?>? nozzles, IProgress<string> status, IReadOnlyList<Color>? colors,
        IReadOnlyList<string>? colourHex) =>
        FlipPrint.SliceAsync(title, WordsModel(), _line1.Text, FontOf(_font), N("cap"), N("proud"),
            machine, process, fils, heads, nozzles, status, CancellationToken.None, colors, colourHex);

    public override string TitleFor() => $"Words on {Path.GetFileNameWithoutExtension(_modelPath)}";
}
