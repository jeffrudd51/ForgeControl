using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// Turns sliced files (.gcode.3mf with one or many plates, or .gcode) into a new Gallery project, or adds them
/// as plates of an existing one. Nothing has to be printed first.
/// </summary>
public partial class ImportWindow : Window
{
    public sealed class Row : ObservableObject
    {
        public required ImportedPlate Plate { get; init; }
        public string Number { get; init; } = "";
        public ImageSource? Thumb { get; init; }
        public string Details { get; init; } = "";
        public string Warning { get; init; } = "";
        public string Name { get => Plate.Name; set { Plate.Name = value; OnPropertyChanged(nameof(Name)); } }
    }

    readonly List<string> _files;
    readonly ProjectInfo? _addTo;
    /// <summary>Client: the files go to the server (adding to its project folder <c>_remoteAddTo</c>, or a new one).</summary>
    readonly bool _remote;
    readonly string? _remoteAddTo;
    readonly ObservableCollection<Row> _rows = new();
    readonly ObservableCollection<string> _models = new();
    bool _busy;

    /// <summary>File picker for sliced files, starting in the slicer's last export folder.</summary>
    /// <param name="shared">New project: shared ForgeControl projects (.forgecontrol) can be picked too.</param>
    public static List<string>? PickFiles(Window owner, bool shared = false)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = shared ? "Choose sliced files, a project to convert for the U1 (MakerWorld, Printables…), or a shared ForgeControl project"
                           : "Choose sliced files, or a project to convert for the U1 (MakerWorld, Printables…)",
            Multiselect = true,
            Filter = shared
                ? "Sliced files and projects (*.gcode.3mf;*.gcode;*.3mf;*.forgecontrol)|*.gcode.3mf;*.gcode;*.3mf;*.forgecontrol|All files|*.*"
                : "Sliced files and projects (*.gcode.3mf;*.gcode;*.3mf)|*.gcode.3mf;*.gcode;*.3mf|All files|*.*",
        };
        var start = SourceModels.LastExportFolder();
        if (start != null) dlg.InitialDirectory = start;
        return dlg.ShowDialog(owner) == true ? dlg.FileNames.ToList() : null;
    }

    public static void Open(Window owner, List<string> files, ProjectInfo? addTo = null, string? remoteAddTo = null)
    {
        // A project that isn't sliced (a MakerWorld / Printables download, or any slicer's project): convert it first.
        var projects = files.Where(ProjectConverter.IsUnslicedProject).ToList();
        // Projects with other files (New project): the import list takes both kinds, each its own Library project.
        if (projects.Count > 0 && files.Count > 1 && addTo == null && remoteAddTo == null)
        {
            BulkConvertWindow.Open(owner, files);
            return;
        }
        // One project (or Add plates… to a project): converted on its own; other files picked with it are added afterwards.
        if (projects.FirstOrDefault() is { } project)
        {
            ConvertWindow.Open(owner, project, addTo, remoteAddTo);
            return;
        }
        new ImportWindow(files, addTo, remoteAddTo) { Owner = owner }.Show();
    }

    /// <summary>Plates the converter sliced: named as in the project, with the converted project kept as the model.</summary>
    public static void OpenConverted(Window owner, List<string> gcodes, List<string> plateNames, string convertedProject, string name,
                                     ProjectInfo? addTo, string? remoteAddTo, string? original = null, string? toFix = null)
    {
        var w = new ImportWindow(gcodes, addTo, remoteAddTo, plateNames) { Owner = owner, _toFix = toFix };
        if (original != null) w._sourceFiles = new List<string> { original };
        w._models.Clear();
        if (addTo == null) w._models.Add(convertedProject);
        w.NameBox.Text = name;
        w.Show();
    }

    /// <summary>What to put right in the slicer before it prints (from converting it): the project is saved all the same.</summary>
    string? _toFix;
    readonly List<string>? _plateNames;
    /// <summary>The files this came from (the project before converting), recorded with it so importing them again is skipped.</summary>
    List<string>? _sourceFiles;

    List<SourceFile> Sources()
    {
        var list = new List<SourceFile>();
        foreach (var f in _sourceFiles ?? _files)
            try { list.Add(ProjectStore.Fingerprint(f)); } catch { }
        return list;
    }

    ImportWindow(List<string> files, ProjectInfo? addTo, string? remoteAddTo, List<string>? plateNames = null)
    {
        _plateNames = plateNames;
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _remote = App.Settings.IsClient;
        _remoteAddTo = remoteAddTo;
        _files = files;
        _addTo = addTo;
        PlateList.ItemsSource = _rows;
        ModelList.ItemsSource = _models;
        if (addTo != null)
        {
            Title = $"Add plates · {addTo.Title}";
            NamePanel.Visibility = Visibility.Collapsed;
            ModelPanel.Visibility = Visibility.Collapsed;
        }
        else
        {
            var stem = files.Count > 0 ? Path.GetFileName(files[0]) : "";
            foreach (var s in new[] { ".gcode.3mf", ".3mf", ".gcode" })
                if (stem.EndsWith(s, StringComparison.OrdinalIgnoreCase)) { stem = stem[..^s.Length]; break; }
            NameBox.Text = NameCleaner.Clean(Regex.Replace(stem, @"_plate_\d+$", "", RegexOptions.IgnoreCase));
            if (files.Count > 0 && SourceModels.Find(files[0]) is { } src) _models.Add(src);
            // A sliced .gcode.3mf is also the whole the slicer project: keep it so plates can be re-sliced later.
            foreach (var f in files.Where(f => f.EndsWith(".gcode.3mf", StringComparison.OrdinalIgnoreCase) && !_models.Contains(f)))
                _models.Add(f);
        }
        Summary.Text = "Reading the files…";
        Loaded += async (_, _) => await ReadAsync();
    }

    static string Dur(double s)
    {
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m";
    }

    async Task ReadAsync()
    {
        List<ImportedPlate> plates;
        try { plates = await Task.Run(() => PlateImporter.Read(_files)); }
        catch (Exception e)
        {
            Summary.Text = "Couldn't read those files: " + PlainError.Text(e);
            return;
        }
        var start = _addTo?.Plates.Count ?? 0;
        for (var i = 0; i < plates.Count; i++)
        {
            var p = plates[i];
            if (_plateNames != null && i < _plateNames.Count && _plateNames[i].Length > 0) p.Name = _plateNames[i];
            ImageSource? thumb = null;
            if (p.Thumbnail != null)
            {
                try
                {
                    var img = new BitmapImage();
                    img.BeginInit();
                    img.CacheOption = BitmapCacheOption.OnLoad;
                    img.StreamSource = new MemoryStream(p.Thumbnail);
                    img.EndInit();
                    img.Freeze();
                    thumb = img;
                }
                catch { }
            }
            _rows.Add(new Row
            {
                Plate = p,
                Number = $"Plate {start + i + 1}",
                Thumb = thumb,
                Details = string.Join("  ·  ", new[]
                {
                    p.EstimatedSeconds > 0 ? Dur(p.EstimatedSeconds) : null,
                    p.WeightG > 0 ? $"{p.WeightG:0.#} g" : null,
                    string.Join(", ", p.Filaments.Select(f => $"T{f.Tool} {f.Label} {f.Color}")),
                }.Where(s => !string.IsNullOrEmpty(s))),
                Warning = PlateImporter.LooksForeign(p) ? $"⚠ Sliced for a {p.PrinterModel}, not a Snapmaker U1. Re-slice it for the U1 before printing."
                        : p.Filaments.Count > 4 ? $"⚠ Uses {p.Filaments.Count} colors: a U1 prints up to 4 on one plate. Split it in {SlicerProfiles.SlicerName} (Open in {SlicerProfiles.SlicerName}) before printing."
                        : "",
            });
        }

        var foreign = plates.Count(PlateImporter.LooksForeign);
        Warning.Text = foreign == 0 ? "" : $"⚠ {foreign} of these plates were sliced for another printer ({plates.First(PlateImporter.LooksForeign).PrinterModel}). They can be kept, but don't print them on a U1.";
        if (_toFix != null) Warning.Text = $"⚠ To fix in {SlicerProfiles.SlicerName} before printing: {_toFix}" + (foreign > 0 ? "\n" + Warning.Text : "");
        Warning.Visibility = foreign > 0 || _toFix != null ? Visibility.Visible : Visibility.Collapsed;
        Summary.Text = plates.Count == 0 && _toFix != null ? "Converted. No plate of it could be sliced yet; the project is kept for the slicer."
            : plates.Count == 0 ? "No plates found in those files. Export them from the slicer with \"Export plate sliced file\" or \"Export all sliced file\" (or as .gcode)."
            : $"{plates.Count} plate{(plates.Count == 1 ? "" : "s")} · about {Dur(plates.Sum(p => p.EstimatedSeconds))} of printing · {plates.Sum(p => p.WeightG):0} g";
        CreateButton.Content = _addTo != null ? $"Add {plates.Count} plate{(plates.Count == 1 ? "" : "s")}" : "Create project";
        CreateButton.IsEnabled = plates.Count > 0 || (_toFix != null && _addTo == null);
        UpdatePreview();
    }

    void UpdatePreview()
    {
        if (_addTo != null || !IsInitialized) return;
        if (_remote) { FolderPreview.Text = $"Saved in the Library on {App.Settings.HubName ?? "the server"}."; return; }
        var root = App.Settings.ProjectsFolder;
        FolderPreview.Text = string.IsNullOrEmpty(root) ? "" :
            $"Folder: {ProjectStore.FolderName(ProjectStore.NextNumber(root), NameBox.Text.Trim().Length > 0 ? NameBox.Text : "Untitled")}";
    }

    void Name_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e) => UpdatePreview();

    void AddModel_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Add model files",
            Multiselect = true,
            Filter = "3D models (*.3mf;*.stl;*.step;*.stp;*.obj;*.scad)|*.3mf;*.stl;*.step;*.stp;*.obj;*.scad|All files|*.*",
        };
        if (_files.Concat(_models).FirstOrDefault() is { } near && Path.GetDirectoryName(near) is { } d && Directory.Exists(d)) dlg.InitialDirectory = d;
        if (dlg.ShowDialog(this) == true)
            foreach (var f in dlg.FileNames.Where(f => !_models.Contains(f))) _models.Add(f);
    }

    void RemoveModel_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string f }) _models.Remove(f);
    }

    async void Create_Click(object sender, RoutedEventArgs e)
    {
        if (_remote) { await CreateOnServerAsync(); return; }
        var root = App.Settings.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            StatusText.Text = "Choose a Projects folder first (⚙ Settings → Library).";
            return;
        }
        var name = NameBox.Text.Trim();
        if (_addTo == null && ProjectStore.SafeName(name).Length == 0) { StatusText.Text = "Give the project a name."; return; }

        _busy = true;
        CreateButton.IsEnabled = false;
        StatusText.Text = "Saving…";
        var plates = _rows.Select(r => r.Plate).ToList();
        try
        {
            ProjectInfo project;
            if (_addTo != null)
            {
                project = ProjectStore.Load(_addTo.Folder) ?? _addTo;
                await Task.Run(() => ProjectStore.AddPlates(project, plates));
            }
            else
            {
                var models = _models.ToList();
                var notes = DownloadImport.NotesFor(_sourceFiles ?? _files);
                project = await Task.Run(() => ProjectStore.CreateFromPlates(root, name, plates, models, notes, _toFix));
                await Task.Run(() => ProjectStore.AddSources(project, Sources()));
            }
            if (Application.Current.MainWindow is MainWindow main) main.RefreshGallery();
            ProjectWindow.Refresh(project.Folder);
            // Saved: no longer busy, or OnClosing (which guards a save in progress) would keep the window open.
            _busy = false;
            Close();
            // Added, not printed: it's in the Library, and opens in the slicer when you want to print it.
        }
        catch (Exception ex)
        {
            StatusText.Text = "Couldn't save: " + PlainError.Text(ex);
            CreateButton.IsEnabled = true;
        }
        finally { _busy = false; }
    }

    /// <summary>Client: send the files to the server, which makes the project (or adds the plates).</summary>
    async Task CreateOnServerAsync()
    {
        var name = NameBox.Text.Trim();
        if (_addTo == null && ProjectStore.SafeName(name).Length == 0) { StatusText.Text = "Give the project a name."; return; }
        _busy = true;
        CreateButton.IsEnabled = false;
        try
        {
            var r = await HubClient.ImportAsync(_files, _addTo == null ? _models.ToList() : new List<string>(),
                _addTo == null ? name : null, _remoteAddTo, _rows.Select(x => x.Name),
                new Progress<string>(s => StatusText.Text = s), _addTo == null ? Sources() : null,
                _addTo == null ? DownloadImport.NotesFor(_sourceFiles ?? _files) : null, _toFix);
            if (Application.Current.MainWindow is MainWindow main) main.RefreshGallery();
            if (_remoteAddTo != null) ProjectWindow.Refresh(_remoteAddTo);
            _busy = false;
            Close();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Couldn't save: " + PlainError.Text(ex);
            CreateButton.IsEnabled = true;
        }
        finally { _busy = false; }
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_busy) e.Cancel = true;
        base.OnClosing(e);
    }
}
