using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.Views.Makers;

/// <summary>
/// A make that takes a moment to work out: built and drawn off the window's thread, so the sliders stay smooth, and only
/// the newest drawing shows.
/// </summary>
public abstract class SlowMaker : Maker
{
    protected SlowMaker(IMakerHost host) : base(host) { }

    /// <param name="Look">The colors the filaments stand for, or null.</param>
    protected sealed record Built(List<GeneratedPart> Parts, string Note, IReadOnlyList<PictureColors.Rgb>? Look = null);

    /// <summary>Reads the rows (on the window's thread) and returns the work to do elsewhere.</summary>
    protected abstract Func<Built> Job();

    /// <summary>What was built, back on the window's thread, before it is drawn or sliced.</summary>
    protected virtual Built Take(Built b) => b;

    /// <summary>What the preview shows: the parts, or with more round them.</summary>
    protected virtual List<GeneratedPart> ToShow(List<GeneratedPart> parts) => parts;

    string _note = "";
    int _turn;

    public override string MakeNote() => _note.Length > 0 ? _note : base.MakeNote();

    /// <summary>Says what still has to be picked, when something does.</summary>
    void NeedFirst() { if (Missing is { } first) throw new InvalidOperationException(first); }

    public override List<GeneratedPart> Parts()
    {
        NeedFirst();
        var b = Take(Job()());
        _note = b.Note;
        return b.Parts;
    }

    public override async Task<List<GeneratedPart>> PartsToSliceAsync()
    {
        NeedFirst();
        var b = Take(await Task.Run(Job()));
        _note = b.Note;
        return b.Parts;
    }

    public override async void Redraw()
    {
        var turn = ++_turn;
        if (Missing is { } first) { Host.ShowNoPicture(first); return; }
        try
        {
            var made = await Task.Run(Job());
            if (turn != _turn) return;
            made = Take(made);
            var colors = Host.PartColors();
            var png = await Task.Run(() => Generators.Preview(ToShow(made.Parts), colors));
            if (turn != _turn) return;
            _note = made.Note;
            Host.ShowPng(png, MakeNote());
            Host.ShowNote("");
        }
        catch (Exception ex) { if (turn == _turn) Host.ShowNote(PlainError.Text(ex)); }
    }
}

/// <summary>
/// A make with a picture on it, in one to four colors, each with a toolhead of its own. The toolheads start on the spools
/// nearest the picture's colors.
/// </summary>
public abstract class SignMaker : SlowMaker
{
    readonly FilamentRows _fils;
    readonly TextBlock _fileName = new();
    readonly CheckBox _noBackground;
    readonly ComboBox _colors, _plate;
    readonly List<System.Windows.UIElement> _pictureRows = new();
    string? _file;
    List<int> _used = [0];
    (string File, int Colors, bool NoBackground, PictureShapes.Areas Areas)? _read;

    protected SignMaker(IMakerHost host, int colors, string plate = "dark") : base(host)
    {
        _colors = Choose(("One color", "1"), ("Two colors", "2"), ("Three colors", "3"), ("Four colors", "4"));
        _colors.SelectedIndex = colors - 1;
        _plate = Choose(("Its darkest color", "dark"), ("Its lightest color", "light"), ("Its biggest color", "big"), ("Another color", "own"));
        _plate.SelectedIndex = plate switch { "light" => 1, "big" => 2, "own" => 3, _ => 0 };
        _noBackground = Check("Remove the background", true, "Takes away the color round the edge of the picture. A see-through background always goes.");
        _fils = new FilamentRows(host, Changed);
    }

    public override bool OwnsHeads => true;
    protected bool HasFile => _file != null;
    protected int ColorCount => _colors.SelectedIndex + 1;
    /// <summary>A picture is on it (or will be, once one is chosen).</summary>
    protected abstract bool WithPicture { get; }
    /// <summary>How many of the colors this make can use as it is set up.</summary>
    protected virtual int Usable => WithPicture ? 4 : 2;
    protected virtual string[] ColorNames => ["Plate", "Color 2", "Color 3", "Color 4"];
    protected abstract Signs.Spec Spec();
    /// <summary>What makes it, with the rows already read: called on the window's thread, run elsewhere.</summary>
    protected virtual Func<Signs.Spec, Signs.Made> Maker() => Signs.Make;

    public override string? Missing => WithPicture && _file == null ? "Choose a picture first." : null;

    protected void AddPictureRows(double wide, double most)
    {
        var file = FileRow(_fileName, "A logo, drawing or clip art", Pick);
        _pictureRows.AddRange([Row("Picture", file), file]);
        _pictureRows.AddRange(Num("Picture width", "pic", wide, 10, most));
        _pictureRows.AddRange([Row("", _noBackground), _noBackground]);
        _pictureRows.AddRange([Row("Plate color", _plate), _plate]);
    }

    protected void AddColorRows()
    {
        Row("Colors", _colors);
        var names = ColorNames;
        for (var i = 0; i < 4; i++)
        {
            var c = Signs.Usual[i];
            _fils.Add(names[i], Color.FromRgb(c.R, c.G, c.B), Row);
        }
    }

    public override void ShowPicked() => OnChanged();

    public override void OnChanged()
    {
        ShowRows(_pictureRows, WithPicture);
        for (var i = 0; i < _fils.All.Count; i++) ShowRows(_fils.All[i].Rows, i < Math.Min(ColorCount, Usable));
    }

    public override void AfterHeads()
    {
        _fils.AfterHeads(4);
        Changed();
    }

    void Pick()
    {
        if (Host.PickFile("A picture", "Pictures|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.webp|All files|*.*") is not { } file) return;
        Use(file);
        Changed();
    }

    internal void Use(string file)
    {
        _file = file;
        _fileName.Text = System.IO.Path.GetFileName(file);
    }

    protected override Func<Built> Job()
    {
        var spec = Spec() with { Colors = Math.Min(ColorCount, Usable), Plate = SizeOf(_plate) };
        var (file, noBackground, want) = (WithPicture ? _file : null, _noBackground.IsChecked == true, Signs.PictureColorsFor(ColorCount, SizeOf(_plate)));
        var read = _read;
        var make = Maker();
        return () =>
        {
            if (file != null)
            {
                if (read is not { } r || r.File != file || r.Colors != want || r.NoBackground != noBackground)
                    read = _read = (file, want, noBackground, PictureShapes.Read(file, want, noBackground));
                spec = spec with { Picture = read.Value.Areas };
            }
            var made = make(spec);
            var note = $"{made.Wide:0} × {made.High:0} mm. {made.Note}".TrimEnd();
            return new(made.Parts, note, made.Look.Count > 0 ? made.Look : Signs.Look(spec));
        };
    }

    /// <summary>
    /// New colors in the picture pick the spools nearest them. The filaments the parts use are numbered without gaps: a
    /// picture with two colors asks for no third spool.
    /// </summary>
    protected override Built Take(Built b)
    {
        if (b.Look is { } look)
        {
            var fresh = false;
            for (var i = 0; i < _fils.All.Count; i++)
            {
                var c = i < look.Count ? look[i] : Signs.Usual[i];
                var ideal = Color.FromRgb(c.R, c.G, c.B);
                if (_fils.All[i].Ideal != ideal) { _fils.All[i].Ideal = ideal; fresh = true; }
            }
            if (fresh && Host.Printer != null) _fils.AfterHeads(4);
        }
        _used = b.Parts.Select(p => p.Filament - 1).Distinct().Order().ToList();
        return b with { Parts = b.Parts.Select(p => p with { Filament = _used.IndexOf(p.Filament - 1) + 1 }).ToList() };
    }

    IEnumerable<FilamentRows.Fil> Used() => _used.Select(i => _fils.All[i]);
    public override IReadOnlyList<(int Head, string Preset)>? SliceFilaments() => _fils.Slice(Used());
    public override IReadOnlyList<Color>? FilamentColors => Used().Select(_fils.ColorOf).ToList();
}
