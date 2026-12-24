using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// A slicer project from somewhere else (MakerWorld / Bambu Studio, Printables, OrcaSlicer…) made into U1 plates: pick
/// the printer profile, print settings and a filament for each colour; the slicer converts and slices every plate, and the
/// usual import window takes them into the Gallery (the converted project is kept with it, for the slicer later).
/// </summary>
public partial class ConvertWindow : Window
{
    public sealed class ColourRow : ObservableObject
    {
        public required ConvertColour Colour { get; init; }
        public string Label => $"Color {Colour.Index + 1}";
        public string Type => Colour.Type;
        public Brush Swatch => Colors2.FromHex(Colour.Colour) ?? Brushes.Gray;
        public string Was => Colour.OriginalPreset.Length > 0 ? $"Was: {SlicerProfiles.Pretty(Colour.OriginalPreset)}" : "";
        public required List<string> Choices { get; init; }
        string _preset = "";
        public string Preset { get => _preset; set { _preset = value; OnPropertyChanged(nameof(Preset)); } }
    }

    public sealed record PlateThumb(string Name, ImageSource? Thumb);

    readonly string _file;
    readonly ProjectInfo? _addTo;
    readonly string? _remoteAddTo;
    ConvertSource? _src;
    readonly List<ColourRow> _rows = new();
    CancellationTokenSource? _cts;
    PaintedModel.Summary? _paintedLook;
    PaintedModel.Painted? _paintedSplit;
    ColourSplit.Made? _paintedMade;
    string? _paintedFolder;

    public static void Open(Window owner, string file, ProjectInfo? addTo = null, string? remoteAddTo = null) =>
        new ConvertWindow(file, addTo, remoteAddTo) { Owner = owner }.Show();

    ConvertWindow(string file, ProjectInfo? addTo, string? remoteAddTo)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _file = file;
        _addTo = addTo;
        _remoteAddTo = remoteAddTo;
        FileName.Text = Path.GetFileName(file);
        Title = $"Convert for the U1 · {Path.GetFileNameWithoutExtension(file)}";
        SourceText.Text = "Reading the project…";
        Loaded += async (_, _) => await LoadAsync();
    }

    async Task LoadAsync()
    {
        try
        {
            if (SlicerProfiles.Exe == null) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't installed on this PC, and it does the converting and slicing.");
            var (src, thumbs, printers, processes, fils, types, mine) = await Task.Run(() =>
            {
                var s = ProjectConverter.Inspect(_file);
                var f = ProjectConverter.Filaments();
                return (s, Thumbs(_file, s.PlateNames), ProjectConverter.Printers(), ProjectConverter.Processes(), f,
                        ProjectConverter.FilamentTypes(f), SlicerProfiles.UserNames("filament").ToHashSet());
            });
            _src = src;
            Plates.ItemsSource = thumbs;
            var from = src.PrinterModel.Length > 0 ? src.PrinterModel : src.Printer.Length > 0 ? src.Printer : "another printer";
            SourceText.Text = $"From {from} · {src.PlateNames.Count} plate{(src.PlateNames.Count == 1 ? "" : "s")} · {src.Colours.Count} " +
                              $"color{(src.Colours.Count == 1 ? "" : "s")}" + (src.LayerHeight > 0 ? $" · {src.LayerHeight:0.##} mm layers" : "") +
                              (src.IsU1 ? ". It's already for a U1: converting puts your own presets on it." : "");
            if (printers.Count == 0) throw new InvalidOperationException($"No U1 printer profile in {SlicerProfiles.SlicerName} to convert for.");

            PrinterBox.ItemsSource = printers;
            // The printer that's free, else the first (Home U1 / Work U1 slice the same apart from Z offset and start G-code).
            PrinterBox.SelectedIndex = 0;
            ProcessBox.ItemsSource = processes;
            ProcessBox.SelectedItem = ProjectConverter.DefaultProcess(src.LayerHeight, processes);

            foreach (var c in src.Colours)
            {
                // Same material first, then the rest.
                var want = ProjectConverter.DefaultFilament(c, fils, types, mine);
                var wantType = types.GetValueOrDefault(want, "");
                var ordered = fils.OrderBy(n => types.GetValueOrDefault(n, "") == wantType ? 0 : 1).ThenBy(n => mine.Contains(n) ? 0 : 1).ToList();
                _rows.Add(new ColourRow { Colour = c, Choices = ordered, Preset = want });
            }
            Colours.ItemsSource = _rows;
            ConvertButton.IsEnabled = true;
            StatusText.Text = src.Colours.Count > 4
                ? $"{src.Colours.Count} colors: a U1 prints up to 4 on a plate, so plates that use more than 4 will be marked."
                : "";
            await CheckSizeAsync();
            await CheckPaintedAsync();
        }
        catch (Exception e)
        {
            SourceText.Text = "";
            StatusText.Text = "Couldn't read this project: " + PlainError.Text(e);
            StatusText.Foreground = Colors2.Red;
        }
    }

    /// <summary>Shows the painted panel when the project has a painted object: its colours, or why it can't be split.</summary>
    async Task CheckPaintedAsync()
    {
        if (_src == null) return;
        try
        {
            var look = await Task.Run(() => PaintedModel.Look(_src.File));
            _paintedLook = look;
            _paintedMade = null;
            _paintedSplit = null;
            _paintedFolder = null;
            if (!look.HasPaint) { PaintedPanel.Visibility = Visibility.Collapsed; return; }
            PaintedPanel.Visibility = Visibility.Visible;
            PaintedPreview.Visibility = Visibility.Collapsed;
            PaintedReason.Visibility = Visibility.Collapsed;
            PaintedText.Visibility = Visibility.Visible;
            UsePartsButton.Visibility = KeepPaintedButton.Visibility = Visibility.Collapsed;
            if (look.CanSplit)
            {
                PaintedTitle.Text = $"Painted in {look.Colours} colors";
                SplitColourButton.Visibility = Visibility.Visible;
                SplitColourButton.IsEnabled = true;
            }
            else
            {
                PaintedTitle.Text = "Painted model";
                PaintedText.Visibility = Visibility.Collapsed;
                PaintedReason.Text = look.Reason ?? PaintedModel.NotPaintedSentence;
                PaintedReason.Visibility = Visibility.Visible;
                SplitColourButton.Visibility = Visibility.Collapsed;
            }
        }
        catch (Exception e)
        {
            Log.Warn($"Couldn't look at the paint in {Path.GetFileName(_src.File)}", e);
            PaintedPanel.Visibility = Visibility.Collapsed;
        }
    }

    async void SplitColour_Click(object sender, RoutedEventArgs e)
    {
        if (_src == null || _paintedLook is not { CanSplit: true, ObjectId: { } objectId }) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;
        SplitColourButton.IsEnabled = ConvertButton.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = true;
        StatusText.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        StatusText.Text = "Splitting the colors into parts… a big model can take several minutes.";
        PaintedReason.Visibility = Visibility.Collapsed;
        var file = _src.File;
        var name = NameFor(file);
        try
        {
            var dir = Path.Combine(ProjectConverter.WorkRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-colour");
            Directory.CreateDirectory(dir);
            var (made, painted) = await Task.Run(() =>
            {
                var p = PaintedModel.Read(file, objectId, PaintedModel.MaxTriangles, token);
                // A painted download keeps more detail: a 0.25 mm grid (grown when needed) and up to 24 parts.
                var settings = new ColourSplit.Settings(p.Colours.Count, 4, 0.25, ColourSplit.MostPaintedParts, FitSurface: true, Painted: true);
                var m = ColourSplit.Make(name, p.Mesh, p.Slot, p.Colours, settings, dir, token);
                return (m, p);
            }, token);
            _paintedMade = made;
            _paintedSplit = painted;
            _paintedFolder = dir;
            AssembledImage.Source = PreviewImage(made.AssembledPng);
            PartsImage.Source = PreviewImage(made.PartsPng);
            PaintedPreview.Visibility = Visibility.Visible;
            PaintedText.Visibility = Visibility.Collapsed;
            SplitColourButton.Visibility = Visibility.Collapsed;
            UsePartsButton.Visibility = KeepPaintedButton.Visibility = Visibility.Visible;
            UsePartsButton.IsEnabled = KeepPaintedButton.IsEnabled = true;
            var notes = ColourSplit.JoinedLines(made.Warnings);
            if (painted.Unreadable > 0)
                notes.Add($"{painted.Unreadable} painted spot{(painted.Unreadable == 1 ? "" : "s")} couldn't be read and print{(painted.Unreadable == 1 ? "s" : "")} in the model's main color.");
            if (notes.Count > 0)
            {
                PaintedReason.Text = string.Join(" ", notes);
                PaintedReason.Visibility = Visibility.Visible;
            }
            StatusText.Text = "Look at the pictures: use the parts, or keep it painted.";
            Log.Info($"Color split for {Path.GetFileName(file)}: {made.Parts.Count} parts on {made.Plates.Count} plates in {made.Seconds:0} s, outer skin over 0.1 mm {made.SkinOverBefore:P0} before and {made.SkinOverAfter:P0} after, {made.SkinMoved} vertices moved");
        }
        catch (OperationCanceledException) { StatusText.Text = "Stopped."; }
        catch (Exception ex)
        {
            PaintedTitle.Text = "Can't split by color";
            PaintedText.Visibility = Visibility.Collapsed;
            PaintedReason.Text = PlainError.Text(ex);
            PaintedReason.Visibility = Visibility.Visible;
            SplitColourButton.Visibility = Visibility.Collapsed;
            StatusText.Text = "Can't split by color: " + PlainError.Text(ex);
            Log.Warn($"Splitting the colors of {Path.GetFileName(file)} failed", ex);
        }
        finally
        {
            _cts = null;
            Progress.Visibility = Visibility.Collapsed;
            Progress.IsIndeterminate = true;
            SplitColourButton.IsEnabled = true;
            ConvertButton.IsEnabled = true;
        }
    }

    async void UseParts_Click(object sender, RoutedEventArgs e)
    {
        if (_src == null || _paintedMade is not { } made || _paintedSplit is not { } painted
            || PrinterBox.SelectedItem is not string machine || ProcessBox.SelectedItem is not string process) return;
        UsePartsButton.IsEnabled = KeepPaintedButton.IsEnabled = SplitColourButton.IsEnabled = false;
        ConvertButton.IsEnabled = PrinterBox.IsEnabled = ProcessBox.IsEnabled = Colours.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = true;
        StatusText.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        StatusText.Text = "Making the project with one plate per color…";
        var oldRows = _rows.ToList();
        var dir = _paintedFolder ?? Path.Combine(ProjectConverter.WorkRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-colour");
        var name = NameFor(_src.File);
        try
        {
            var presets = new List<string>();
            var hexes = new List<string>();
            var fallback = ProjectConverter.Filaments().FirstOrDefault() ?? "";
            for (var k = 0; k < painted.Colours.Count; k++)
            {
                var idx = painted.SourceFilaments[k] - 1;
                var preset = idx >= 0 && idx < oldRows.Count ? oldRows[idx].Preset : "";
                if (preset.Length == 0) preset = fallback;
                presets.Add(preset);
                hexes.Add(painted.Colours[k].Hex);
            }
            var plates = made.Plates.Select(plate => (plate.Colour,
                (IReadOnlyList<string>)made.Parts.Where(x => plate.Names.Contains(x.Name)).Select(x => x.Stl).ToList())).ToList();
            var project = await ClaudeSlicer.ColourPlatesAsync(machine, name, plates, presets, hexes, dir);
            var info = ProjectConverter.Inspect(project);
            var newRows = new List<ColourRow>();
            foreach (var c in info.Colours)
            {
                // Colour k of the new project is the painted model's filament SourceFilaments[k]: by place, because two
                // filaments can share a colour and still be different materials.
                var from = c.Index < painted.SourceFilaments.Count ? painted.SourceFilaments[c.Index] - 1 : 0;
                var old = from >= 0 && from < oldRows.Count ? oldRows[from] : oldRows.FirstOrDefault();
                if (old == null) continue;
                newRows.Add(new ColourRow { Colour = c, Choices = old.Choices, Preset = old.Preset });
            }
            _rows.Clear();
            _rows.AddRange(newRows);
            Colours.ItemsSource = null;
            Colours.ItemsSource = _rows;
            _src = info;
            Plates.ItemsSource = Thumbs(project, info.PlateNames);
            var joined = ColourSplit.JoinedLines(made.Warnings);
            StatusText.Text = "Each color is its own part on its own plate. Check the pieces before printing." +
                              (joined.Count > 0 ? " " + string.Join(" ", joined) : "");
            PaintedPanel.Visibility = Visibility.Collapsed;
            _paintedLook = null;
            _paintedMade = null;
            _paintedSplit = null;
            _paintedFolder = null;
            await CheckSizeAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Couldn't make the color project: " + PlainError.Text(ex);
            StatusText.Foreground = Colors2.Red;
            Log.Warn($"Making the color plates of {Path.GetFileName(_src.File)} failed", ex);
            UsePartsButton.IsEnabled = KeepPaintedButton.IsEnabled = SplitColourButton.IsEnabled = true;
        }
        finally
        {
            Progress.Visibility = Visibility.Collapsed;
            Progress.IsIndeterminate = true;
            ConvertButton.IsEnabled = PrinterBox.IsEnabled = ProcessBox.IsEnabled = Colours.IsEnabled = true;
            SplitColourButton.IsEnabled = true;
        }
    }

    void KeepPainted_Click(object sender, RoutedEventArgs e)
    {
        _paintedMade = null;
        _paintedSplit = null;
        _paintedFolder = null;
        PaintedPreview.Visibility = Visibility.Collapsed;
        UsePartsButton.Visibility = KeepPaintedButton.Visibility = Visibility.Collapsed;
        PaintedText.Visibility = Visibility.Visible;
        PaintedReason.Visibility = Visibility.Collapsed;
        SplitColourButton.Visibility = Visibility.Visible;
        SplitColourButton.IsEnabled = true;
        StatusText.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        StatusText.Text = "Kept as painted.";
    }

    static ImageSource? PreviewImage(string path)
    {
        try
        {
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.UriSource = new Uri(path);
            b.DecodePixelWidth = 360;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    static string NameFor(string file) =>
        NameCleaner.Clean(Regex.Replace(Path.GetFileNameWithoutExtension(file), @"[_ -]*snapmaker[-_ ]orca$", "", RegexOptions.IgnoreCase)
                          .Replace('+', ' ').Trim());

    /// <summary>Shows the too-big panel when a model is bigger than the printer's build area (hides it when all fit).</summary>
    async Task CheckSizeAsync()
    {
        if (_src == null || PrinterBox.SelectedItem is not string machine) return;
        var file = _src.File;
        List<TooBigPart> big;
        double[] bed;
        try
        {
            (big, bed) = await Task.Run(() =>
            {
                var flat = SlicerProfiles.Flatten("machine", machine);
                return (SplitToFit.Find(file, flat), SplitToFit.BedOf(flat));
            });
        }
        catch (Exception e) { Log.Warn($"Couldn't check the model sizes in {Path.GetFileName(file)}", e); return; }
        if (big.Count == 0) { TooBigPanel.Visibility = Visibility.Collapsed; return; }

        var canSplit = FeatureSwitch.SplitToFit && big.Any(p => p.CantSplit == null);
        var slicer = SlicerProfiles.SlicerName;
        TooBigTitle.Text = big.Count == 1 ? $"{big[0].Name} is too big for the U1" : $"{big.Count} models are too big for the U1";
        TooBigText.Text = $"The build area is {bed[0]:0} × {bed[1]:0} × {bed[2]:0} mm.\n" +
            string.Join("\n", big.Select(p => $"• {p.Name} on plate {p.Plate + 1}: {p.Size}" + (FeatureSwitch.SplitToFit && p.CantSplit != null ? $". It can't be split here: {p.CantSplit}." : ""))) +
            (canSplit
                ? $"\n\nSplit to fit cuts it into pieces that fit, with pin holes across each cut and the pins on a plate of their own. " +
                  $"Or convert it as it is, and cut it in {slicer} when you want to print it."
                : $"\n\nConvert it as it is: it goes into the Library, and you cut or shrink it in {slicer} when you want to print it.");
        SplitButton.Visibility = canSplit ? Visibility.Visible : Visibility.Collapsed;
        OpenSlicerButton.Content = $"Open in {slicer}";
        TooBigPanel.Visibility = Visibility.Visible;
    }

    async void Split_Click(object sender, RoutedEventArgs e)
    {
        if (_src == null || PrinterBox.SelectedItem is not string machine) return;
        SplitButton.IsEnabled = ConvertButton.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        StatusText.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        StatusText.Text = "Cutting it into pieces that fit…";
        var src = _src;
        try
        {
            var dir = Path.Combine(ProjectConverter.WorkRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-split");
            Directory.CreateDirectory(dir);
            var outFile = Path.Combine(dir, Path.GetFileName(_file));
            var (result, info, thumbs) = await Task.Run(() =>
            {
                var r = SplitToFit.Split(src.File, outFile, SlicerProfiles.Flatten("machine", machine));
                var i = ProjectConverter.Inspect(outFile);
                return (r, i, Thumbs(outFile, i.PlateNames));
            });
            // Convert the cut copy from now on; the import still takes its name from the file you opened.
            _src = src with { File = outFile, PlateNames = info.PlateNames };
            Plates.ItemsSource = thumbs;
            StatusText.Text = string.Join(" ", result.Lines) + $" {info.PlateNames.Count} plates now. Check the pieces before printing.";
            await CheckSizeAsync();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Couldn't split it: " + PlainError.Text(ex);
            StatusText.Foreground = Colors2.Red;
            Log.Warn($"Splitting {Path.GetFileName(_file)} failed", ex);
        }
        finally
        {
            Progress.Visibility = Visibility.Collapsed;
            SplitButton.IsEnabled = ConvertButton.IsEnabled = true;
        }
    }

    void OpenSlicer_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Environment.GetEnvironmentVariable("FORGECONTROL_TEST_NOLAUNCH") == "1") return;
            MainWindow.TryOpenInSlicer(_file);   // the Slicer tab
        }
        catch (Exception ex)
        {
            StatusText.Text = $"Couldn't open {SlicerProfiles.SlicerName}: " + PlainError.Text(ex);
            StatusText.Foreground = Colors2.Red;
        }
    }

    static List<PlateThumb> Thumbs(string file, List<string> names)
    {
        var list = new List<PlateThumb>();
        try
        {
            using var zip = ZipFile.OpenRead(file);
            for (var i = 0; i < Math.Max(1, names.Count); i++)
            {
                ImageSource? img = null;
                var e = zip.GetEntry($"Metadata/plate_{i + 1}_small.png") ?? zip.GetEntry($"Metadata/plate_{i + 1}.png");
                if (e != null)
                {
                    using var s = e.Open();
                    using var ms = new MemoryStream();
                    s.CopyTo(ms);
                    var b = new BitmapImage();
                    b.BeginInit();
                    b.CacheOption = BitmapCacheOption.OnLoad;
                    b.StreamSource = new MemoryStream(ms.ToArray());
                    b.DecodePixelWidth = 128;
                    b.EndInit();
                    b.Freeze();
                    img = b;
                }
                list.Add(new PlateThumb(i < names.Count ? names[i] : $"Plate {i + 1}", img));
            }
        }
        catch { }
        return list;
    }

    async void Convert_Click(object sender, RoutedEventArgs e)
    {
        if (_src == null || PrinterBox.SelectedItem is not string machine || ProcessBox.SelectedItem is not string process) return;
        _cts = new CancellationTokenSource();
        ConvertButton.IsEnabled = PrinterBox.IsEnabled = ProcessBox.IsEnabled = Colours.IsEnabled = PaintedPanel.IsEnabled = false;
        Progress.Visibility = Visibility.Visible;
        Progress.IsIndeterminate = false;
        Progress.Maximum = 1;
        Progress.Value = 0;
        StatusText.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        var started = DateTime.Now;
        // The step, how far along, and the time so far (ticking, so a long plate still shows it's working).
        var step = "Starting…";
        void Show()
        {
            var t = DateTime.Now - started;
            StatusText.Text = $"{step}  ·  {Progress.Value:0%}  ·  {(int)t.TotalMinutes}:{t.Seconds:00}";
        }
        var tick = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        tick.Tick += (_, _) => Show();
        tick.Start();
        Show();
        try
        {
            var result = await ProjectConverter.ConvertAsync(_src, machine, process, _rows.Select(r => r.Preset).ToList(),
                new Progress<string>(s =>
                {
                    step = s;
                    if (ProjectConverter.ProgressOf(s) is { } f && f > Progress.Value) Progress.Value = f;
                    Show();
                }), _cts.Token);
            tick.Stop();
            StatusText.Text = $"Done in {(DateTime.Now - started).TotalSeconds:0} s.";
            // The usual import: name the project, look the plates over, save. The converted project goes with it.
            // MakerWorld / Printables downloads use "+" for spaces ("Edge+Panels").
            var name = NameCleaner.Clean(Regex.Replace(Path.GetFileNameWithoutExtension(_file), @"[_ -]*snapmaker[-_ ]orca$", "", RegexOptions.IgnoreCase)
                                         .Replace('+', ' ').Trim());
            if (result.Gcodes.Count == 0 && (_addTo != null || _remoteAddTo != null))
                throw new InvalidOperationException($"No plate of it could be sliced, so there's nothing to add. {result.Problem} Add it as a project of its own (New project) to fix it there.");
            ImportWindow.OpenConverted(Owner, result.Gcodes, result.PlateNames, result.Project, name, _addTo, _remoteAddTo, _file, result.Problem);
            _cts = null;
            Close();
        }
        catch (OperationCanceledException) { StatusText.Text = "Stopped."; }
        catch (Exception ex)
        {
            StatusText.Text = "Couldn't convert it: " + PlainError.Text(ex);
            StatusText.Foreground = Colors2.Red;
            Log.Warn($"Converting {Path.GetFileName(_file)} failed", ex);
        }
        finally
        {
            tick.Stop();
            Progress.Visibility = Visibility.Collapsed;
            Progress.IsIndeterminate = true;   // Split to fit uses it too, with no steps to count
            if (IsLoaded) ConvertButton.IsEnabled = PrinterBox.IsEnabled = ProcessBox.IsEnabled = Colours.IsEnabled = PaintedPanel.IsEnabled = true;
        }
    }

    void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) { _cts.Cancel(); return; }   // stops the slicer; the window stays to try again
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _cts?.Cancel();
        base.OnClosing(e);
    }
}
