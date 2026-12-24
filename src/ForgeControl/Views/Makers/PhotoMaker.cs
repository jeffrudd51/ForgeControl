using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>Photo to model: the PC's (or the server's) 3D generator turns a picture into a model, with versions.</summary>
public sealed class PhotoMaker : Maker
{
    readonly TextBlock _photoName = new(), _backName = new(), _leftName = new(), _rightName = new();
    readonly TextBox _change, _standName;
    readonly CheckBox _stand, _colourParts;
    readonly ComboBox _detail = new(), _colours = new(), _version = new(), _standShape = new();
    readonly Slider _strength;
    readonly List<Version> _versions = new();
    string? _photo, _backPhoto, _leftPhoto, _rightPhoto;
    List<PictureColors.Rgb> _splitColours = new();

    sealed record Version(string Label, string Stl, string Photo);

    public PhotoMaker(IMakerHost host) : base(host)
    {
        _change = TextBox();
        _standName = TextBox();
        _stand = Check("On a stand (a plate with a peg in each foot)", true);
        _colourParts = new CheckBox
        {
            Content = "Print in color parts",
            ToolTip = "Each color in the picture becomes its own part, in that color, and pegs join them. You choose which spool prints which color when you print.",
        };
        _strength = new Slider { Minimum = 20, Maximum = 80, Value = 45, TickFrequency = 5, IsSnapToTickEnabled = true, VerticalAlignment = VerticalAlignment.Center };
    }

    public override string? Missing => _photo is { Length: > 0 } p && File.Exists(p) ? null : "Choose a photo first.";
    public override string WindowTitle => "Photo to model";
    public override string Heading => "Photo to model";
    public override string HeaderNote =>
        "Take one picture of a toy, a broken part or a drawing and turn it into a model to print. This PC's graphics card, " +
        "or the server picked in Settings → Claude → 3D generator, does this; a plain background and one object in the picture " +
        "work best. With the server, back, left and right pictures make a better model. A change makes a new version and keeps the old one.";
    public override string MakeButtonText => "Make the model";
    public override Action<System.Text.Json.Nodes.JsonObject>? ProcessTweak => Generators.ModelProcess;
    public override bool ColourPartsJob => _colourParts.IsChecked == true && _splitColours.Count > 1;
    public override IReadOnlyList<PictureColors.Rgb> SplitColours => _splitColours;
    public override string SupportsNote(IReadOnlyList<GeneratedPart> parts) => parts.Count > 0 ? " " + Overhang.Line(parts[0].Mesh) : "";

    public override void AddRows()
    {
        Row("Photo", FileRow(_photoName, "No photo yet", PickPhoto));
        Num("Model height", "height", 60, 20, 250);
        Row("Back picture (optional)", FileRow(_backName, "None", () => PickView("back")));
        Row("Left picture (optional)", FileRow(_leftName, "None", () => PickView("left")));
        Row("Right picture (optional)", FileRow(_rightName, "None", () => PickView("right")));
        Row("", new TextBlock
        {
            Style = Host.Caption, TextWrapping = TextWrapping.Wrap,
            Text = "The back, left and right pictures need the server. With the front picture, they make a better model.",
        });
        _detail.Items.Add(new ComboBoxItem { Content = "More detail (slower)", Tag = true });
        _detail.Items.Add(new ComboBoxItem { Content = "Normal (faster)", Tag = false });
        _detail.SelectedIndex = 0;
        _detail.SelectionChanged += (_, _) => { Changed(); NewVersion(); };
        Row("Detail", _detail);
        // One colour per toolhead (the U1 has four).
        for (var n = 2; n <= 4; n++) _colours.Items.Add(new ComboBoxItem { Content = n.ToString(Inv), Tag = n });
        _colours.SelectedIndex = 2;   // 4 colours
        _colours.SelectionChanged += (_, _) => Changed();
        _colourParts.Checked += (_, _) =>
        {
            // S16 (a): from 100 mm every join takes a peg, so colour parts start at that height.
            if (N("height") < 100) SliderOf("height").Value = 100;
            Changed();
        };
        Row("Color parts", _colourParts);
        Row("Most colors", _colours);
        Num("Smallest part", "smallest", 4, 2, 10, 1);
        _version.Items.Add(new ComboBoxItem { Content = "New model", Tag = null });
        _version.SelectedIndex = 0;
        _version.SelectionChanged += (_, _) => Changed();
        Row("Version", _version);
        _change.ToolTip = "Name the whole thing: for example, a fox toy with bigger ears";
        Row("Change it (optional)", _change);
        var pct = new TextBlock { Text = "45%", Width = 48, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        _strength.ValueChanged += (_, _) => pct.Text = $"{_strength.Value:0}%";
        var srow = new DockPanel();
        DockPanel.SetDock(pct, Dock.Right);
        srow.Children.Add(pct);
        srow.Children.Add(_strength);
        Row("How much may change", srow);
        Row("", _stand);
        _standShape.Items.Add(new ComboBoxItem { Content = "Oval", Tag = "oval" });
        _standShape.Items.Add(new ComboBoxItem { Content = "Round", Tag = "round" });
        _standShape.Items.Add(new ComboBoxItem { Content = "Rounded rectangle", Tag = "rounded" });
        _standShape.SelectedIndex = 0;
        _standShape.SelectionChanged += (_, _) => Changed();
        Row("Stand shape", _standShape);
        _standName.ToolTip = "A name for the front of the stand, for example Fox";
        Row("Name on the stand (optional)", _standName);
        // A new height or detail asks for a new model, not another slice of the one picked in Version.
        SliderOf("height").ValueChanged += (_, _) => NewVersion();
    }

    void PickPhoto()
    {
        var file = Host.PickFile("A photo to make", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*");
        if (file == null) return;
        _photo = file;
        _photoName.Text = Path.GetFileName(file);
        _photoName.Foreground = Host.Brush("TextFillColorPrimaryBrush");
        // The other views belong to the old photo, not this one.
        _backPhoto = _leftPhoto = _rightPhoto = null;
        foreach (var name in new[] { _backName, _leftName, _rightName })
        {
            name.Text = "None";
            name.Foreground = Host.Brush("TextFillColorSecondaryBrush");
        }
        // Another photo is another thing: the old versions do not belong to it.
        _versions.Clear();
        _version.Items.Clear();
        _version.Items.Add(new ComboBoxItem { Content = "New model", Tag = null });
        _version.SelectedIndex = 0;
        Changed();
    }

    /// <summary>An optional view of the same thing, for the server's model that takes several pictures.</summary>
    void PickView(string view)
    {
        var file = Host.PickFile($"The {view} picture", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.webp|All files|*.*");
        if (file == null) return;
        var name = view switch { "back" => _backName, "left" => _leftName, _ => _rightName };
        switch (view)
        {
            case "back": _backPhoto = file; break;
            case "left": _leftPhoto = file; break;
            default: _rightPhoto = file; break;
        }
        name.Text = Path.GetFileName(file);
        name.Foreground = Host.Brush("TextFillColorPrimaryBrush");
        Changed();
    }

    Version? PickedVersion => (_version.SelectedItem as ComboBoxItem)?.Tag as Version;
    bool HighDetail => (_detail.SelectedItem as ComboBoxItem)?.Tag is not false;

    /// <summary>Pick "New model" in the Version list, without clearing anything else.</summary>
    void NewVersion()
    {
        if (!Host.Ready || Host.Busy || _version.Items.Count == 0 || _version.SelectedIndex == 0) return;
        _version.SelectedIndex = 0;
    }

    public override List<GeneratedPart> Parts() =>
        _photo is { Length: > 0 } && File.Exists(_photo)
            ? throw new InvalidOperationException("Click Make the model.")
            : throw new InvalidOperationException("Choose a photo first.");

    public override Task<List<GeneratedPart>> PartsToSliceAsync() => PhotoParts();

    public override string TitleFor()
    {
        var photo = _photo is { Length: > 0 } f ? Path.GetFileNameWithoutExtension(f) : "photo";
        return $"Photo model {photo}" + (PickedVersion is { } v ? $" ({v.Label})" : "");
    }

    public override void Redraw()
    {
        Host.ShowNoPicture(_photo is { Length: > 0 } photo && File.Exists(photo) ? "" : "Choose a photo to make a model from.");
        Host.ShowNote("");
        if (_photo is not { Length: > 0 } file || !File.Exists(file)) return;
        var views = new[] { _backPhoto, _leftPhoto, _rightPhoto }.Count(p => p != null);
        var note = views == 0 ? "Your photo. Make the model, then look at it in the slicer before you print."
            : GeneratorServer.Chosen(App.Settings) ? "Your photo and its other views. The server makes the model from all of them."
            : "Your photo. This PC uses only the front picture: the other views need the server.";
        var bad = Host.ShowPhoto(file, note);
        if (bad != null) Host.ShowNote("This picture can't be shown: " + bad);
    }

    /// <summary>
    /// The photo as a model: the picture itself the first time, and with a change, a new picture made from the last one
    /// (the rest stays) and then a model. Both files are kept, so an older version can be printed again.
    /// </summary>
    async Task<List<GeneratedPart>> PhotoParts()
    {
        _splitColours = new();
        // The spinner is Make_Click's: its finally turns it off, whatever this throws.
        if (_photo is not { Length: > 0 } photo || !File.Exists(photo))
            throw new InvalidOperationException("Choose a photo first.");
        var dir = Path.Combine(AppSettings.LocalFolder, "make");
        Directory.CreateDirectory(dir);
        var name = ProjectStore.SafeName(Path.GetFileNameWithoutExtension(photo)) is { Length: > 0 } s ? s : "photo";
        var picked = PickedVersion;
        string stl, picture;
        var change = _change.Text.Trim();
        if (change.Length > 0)
        {
            picture = Path.Combine(dir, $"{name} change {DateTime.Now:MMdd-HHmmss}.png");
            Host.SetBusy(true);
            Host.ShowStatus("Making the changed picture… (a minute or two)");
            await Generator3D.PictureAsync(change, picture, 1 + _versions.Count, CancellationToken.None, picked?.Photo ?? photo, _strength.Value / 100);
            stl = await ModelFrom(picture, name);
        }
        else if (picked != null)
        {
            stl = picked.Stl;
            picture = picked.Photo;
        }
        else
        {
            picture = photo;
            stl = await ModelFrom(photo, name);
        }

        if (change.Length > 0 || _versions.Count == 0)
        {
            var label = $"Version {_versions.Count + 1}";
            var version = new Version(label, stl, picture);
            _versions.Add(version);
            _version.Items.Add(new ComboBoxItem { Content = label, Tag = version });
            _version.SelectedIndex = _version.Items.Count - 1;
            // The change is used up: the next Make starts from the version just made, not the same words again.
            _change.Text = "";
        }
        var mesh = await Task.Run(() => Mesh.ReadStl(stl));
        if (mesh.Faces.Count == 0) throw new InvalidOperationException("The model came out empty; try another picture.");
        if (_colourParts.IsChecked == true)
        {
            // S16: the picture's colours become parts; each part prints in its own filament and pegs into the next.
            Host.ShowStatus("Cutting the model into color parts… (a minute or two)");
            var most = (_colours.SelectedItem as ComboBoxItem)?.Tag is int n ? n : 4;
            // One colour per toolhead: the printer can't print more filaments than it has heads in one go.
            most = Math.Min(most, Host.Printer is { Tools.Count: > 1 } pr ? pr.Tools.Count : 4);
            var settings = new ColourSplit.Settings(most, N("smallest"));
            var cut = await Task.Run(() => PictureColors.Load(picture));
            var palette = await Task.Run(() => PictureColors.MainColors(cut, most));
            if (palette.Count >= 2)
            {
                _splitColours = palette.Select(x => x.Color).ToList();
                var shape = await Task.Run(() => Sculpt.ReadStl(stl));
                var slot = await Task.Run(() => PictureColors.Paint(shape, cut, _splitColours));
                var made = await Task.Run(() => ColourSplit.Make(name + " parts", shape, slot, _splitColours, settings, dir));
                GeneratorNote = $" Cut into {made.Parts.Count} color parts; each prints in its own filament."
                    + (made.Warnings.Count > 0 ? " " + made.Warnings[0] : "")
                    + (made.PegHeightMm is { } peg && made.Warnings.Count > 0
                        ? $" At {peg:0} mm tall every join gets a peg." : "");
                return made.Parts.Select(x => new GeneratedPart(x.Name, MeshFromFile(x.Stl), x.Colour, x.Name)).ToList();
            }
            Host.ShowNote("The picture has one main color: it prints as it is.");
        }
        if (_stand.IsChecked != true) return new List<GeneratedPart> { new("model", mesh, 1) };

        // The same code as the sculpt tool's "stand": a plate under the figure, with a peg at the biggest circle in
        // each foot, as its own part. Too small a footprint prints the two as one piece.
        var spec = new Sculpt.StandSpec((_standShape.SelectedItem as ComboBoxItem)?.Tag as string ?? "oval", 4, 5,
            _standName.Text.Trim() is { Length: > 0 } words ? words : null, false, 1);
        var model = Sculpt.Figure(stl, N("height"), spec);
        Host.ShowStatus("Making the stand…");
        var on = await Task.Run(() => Sculpt.Make(name + " on a stand", model, dir));
        var parts = new List<GeneratedPart>();
        if (on.Parts.Count > 0)
            foreach (var part in on.Parts) parts.Add(new GeneratedPart(part.Part, MeshFromFile(part.Stl), 1, part.Part));
        else parts.Add(new GeneratedPart("model on a stand", MeshFromFile(on.Stl), 1, "model"));
        return parts;
    }

    /// <summary>A model file as the app's own mesh, for the slicer's layout.</summary>
    static Mesh MeshFromFile(string stl)
    {
        var src = Sculpt.ReadStl(stl);
        var made = new Mesh();
        foreach (var (a, b, c) in src.Triangles)
        {
            Sculpt.V pa = src.Vertices[a], pb = src.Vertices[b], pc = src.Vertices[c];
            made.Triangle((pa.X, pa.Y, pa.Z), (pb.X, pb.Y, pb.Z), (pc.X, pc.Y, pc.Z));
        }
        return made;
    }

    async Task<string> ModelFrom(string picture, string name)
    {
        var dir = Path.Combine(AppSettings.LocalFolder, "make");
        var stl = Path.Combine(dir, $"{name} {DateTime.Now:MMdd-HHmmss}.stl");
        Host.SetBusy(true);
        Host.ShowStatus("Making the model… (a minute or two; the graphics card is working)");
        string? back = null, left = null, right = null;
        if (GeneratorServer.Chosen(App.Settings)) { back = _backPhoto; left = _leftPhoto; right = _rightPhoto; }
        else if (_backPhoto != null || _leftPhoto != null || _rightPhoto != null)
            Host.ShowNote("This PC uses only the front picture; the back, left and right pictures need the server.");
        var made = await Generator3D.ModelAsync(picture, stl, N("height"), 1 + _versions.Count, HighDetail, back, left, right);
        GeneratorNote = made.Note;
        return made.Stl;
    }
}
