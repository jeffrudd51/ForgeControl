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
        public string Label => $"Colour {Colour.Index + 1}";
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
                              $"colour{(src.Colours.Count == 1 ? "" : "s")}" + (src.LayerHeight > 0 ? $" · {src.LayerHeight:0.##} mm layers" : "") +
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
                ? $"{src.Colours.Count} colours: a U1 prints up to 4 on a plate, so plates that use more than 4 will be marked."
                : "";
            await CheckSizeAsync();
        }
        catch (Exception e)
        {
            SourceText.Text = "";
            StatusText.Text = "Couldn't read this project: " + e.Message;
            StatusText.Foreground = Colors2.Red;
        }
    }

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

        var canSplit = big.Any(p => p.CantSplit == null);
        var slicer = SlicerProfiles.SlicerName;
        TooBigTitle.Text = big.Count == 1 ? $"{big[0].Name} is too big for the U1" : $"{big.Count} models are too big for the U1";
        TooBigText.Text = $"The build area is {bed[0]:0} × {bed[1]:0} × {bed[2]:0} mm.\n" +
            string.Join("\n", big.Select(p => $"• {p.Name} on plate {p.Plate + 1}: {p.Size}" + (p.CantSplit != null ? $". It can't be split here: {p.CantSplit}." : ""))) +
            (canSplit
                ? $"\n\nSplit to fit cuts it into pieces that fit, with pin holes across each cut and the pins on a plate of their own. " +
                  $"Or cut it yourself with {slicer}'s Cut tool, save, and open the saved project here."
                : $"\n\nCut it with {slicer}'s Cut tool (it can add connectors), save, and open the saved project here.");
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
            StatusText.Text = "Couldn't split it: " + ex.Message;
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
            StatusText.Text = $"Couldn't open {SlicerProfiles.SlicerName}: " + ex.Message;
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
        ConvertButton.IsEnabled = PrinterBox.IsEnabled = ProcessBox.IsEnabled = Colours.IsEnabled = false;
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
            ImportWindow.OpenConverted(Owner, result.Gcodes, result.PlateNames, result.Project, name, _addTo, _remoteAddTo, _file);
            _cts = null;
            Close();
        }
        catch (OperationCanceledException) { StatusText.Text = "Stopped."; }
        catch (Exception ex)
        {
            StatusText.Text = "Couldn't convert it: " + ex.Message;
            StatusText.Foreground = Colors2.Red;
            Log.Warn($"Converting {Path.GetFileName(_file)} failed", ex);
        }
        finally
        {
            tick.Stop();
            Progress.Visibility = Visibility.Collapsed;
            Progress.IsIndeterminate = true;   // Split to fit uses it too, with no steps to count
            if (IsLoaded) ConvertButton.IsEnabled = PrinterBox.IsEnabled = ProcessBox.IsEnabled = Colours.IsEnabled = true;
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
