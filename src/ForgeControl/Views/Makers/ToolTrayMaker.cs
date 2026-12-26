using System.Windows.Controls;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Tool holder: a bin with a pocket in the shape of a tool, from a photo of it on a sheet of paper.</summary>
public sealed class ToolTrayMaker : SlowMaker
{
    readonly ComboBox _paper = null!, _kind = null!;
    readonly CheckBox _notches = null!;
    readonly TextBlock _fileName = new();
    string? _file;
    (string File, string Paper, double Pick, ToolTray.Tool Tool)? _read;

    public ToolTrayMaker(IMakerHost host) : base(host)
    {
        _paper = Choose(ToolTray.Papers);
        _kind = Choose(("Gridfinity bin", "bin"), ("Plain tray", "plain"));
        _notches = Check("Finger notches", true, "Round cut-outs beside the tool, to lift it out by");
    }

    public override string WindowTitle => "Tool holder";
    public override string Heading => "Tool holder";
    public override string HeaderNote =>
        "Lay one tool on a white sheet of paper on something darker. Take the photo from straight above, standing back and zoomed in, " +
        "with all four corners of the sheet in it. The paper gives the size.";
    public override string? Missing => _file == null ? "Choose a photo first." : null;

    public override void AddRows()
    {
        Row("Photo", FileRow(_fileName, "The tool on a sheet of paper", Pick));
        Row("Paper", _paper);
        Num("Pick up", "pick", 50, 0, 100, 5, unit: "%");
        Num("Gap round the tool", "room", 0.8, 0, 3, 0.1, "0.0");
        Num("Tool sits this deep", "deep", 15, 4, 60);
        Row("Make", _kind);
        Row("", _notches);
    }

    void Pick()
    {
        if (Host.PickFile("A photo of the tool on a sheet of paper", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*") is not { } file) return;
        _file = file;
        _fileName.Text = System.IO.Path.GetFileName(file);
        Changed();
    }

    protected override Func<Built> Job()
    {
        var (file, paper, pick, read) = (_file!, SizeOf(_paper), N("pick"), _read);
        var spec = new ToolTray.Spec(N("room"), N("deep"), SizeOf(_kind) == "bin", _notches.IsChecked == true);
        return () =>
        {
            if (read is not { } r || r.File != file || r.Paper != paper || r.Pick != pick) read = _read = (file, paper, pick, ToolTray.Read(file, paper, pick));
            var (parts, note) = ToolTray.Make(read.Value.Tool, spec);
            return new(parts, note);
        };
    }

    public override string TitleFor() => $"Tool holder {System.IO.Path.GetFileNameWithoutExtension(_file ?? "")}".TrimEnd();
}
