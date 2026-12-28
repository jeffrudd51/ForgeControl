using System.Collections.ObjectModel;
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
/// Many files into the Library at once: a folder and its subfolders (Import → A folder…), or several files picked in New
/// project. Projects made for other printers are converted for the U1, sliced files are added as they are; each
/// becomes its own project, one after another. Files already in the Library (same contents, file name, or project
/// name) are listed but not ticked. One that fails is marked with why, and the rest carry on.
/// </summary>
public partial class BulkConvertWindow : Window
{
    public sealed class Item : ObservableObject
    {
        public required string File { get; init; }
        /// <summary>A project to convert (else a sliced file, added as it is).</summary>
        public bool Convert { get; init; }
        public string Kind => Convert ? "convert for the U1" : "sliced: add as is";
        public ConvertSource? Source { get; set; }
        public SourceFile? Print { get; set; }
        string _name = "";
        public string Name { get => _name; set => Set(ref _name, value); }
        string _info = "";
        public string Info { get => _info; set => Set(ref _info, value); }
        ImageSource? _thumb;
        public ImageSource? Thumb { get => _thumb; set => Set(ref _thumb, value); }
        string _status = "";
        public string Status { get => _status; set => Set(ref _status, value); }
        Brush _brush = Brushes.Gray;
        public Brush StatusBrush { get => _brush; set => Set(ref _brush, value); }
        bool _selected = true;
        public bool Selected { get => _selected; set => Set(ref _selected, value); }
        bool _canChange = true;
        public bool CanChange { get => _canChange; set => Set(ref _canChange, value); }
        bool _shown = true;
        public bool Shown { get => _shown; set => Set(ref _shown, value); }
        /// <summary>"#4 Wall Panels" when it's already in the Library.</summary>
        public string? InLibrary { get; set; }
        public bool Done { get; set; }
        public bool Failed { get; set; }
    }

    const string NearestProcess = "Nearest to each project's layer height";

    readonly ObservableCollection<Item> _items = new();
    readonly string? _folder;
    readonly List<string>? _files;
    List<string> _processes = new(), _filaments = new();
    Dictionary<string, string> _types = new();
    HashSet<string> _mine = new();
    CancellationTokenSource? _cts;
    bool _scanning = true;

    /// <summary>Several files picked in New project.</summary>
    public static void Open(Window owner, IEnumerable<string> files) => new BulkConvertWindow(null, files.ToList()) { Owner = owner }.Show();

    /// <summary>Everything in a folder and its subfolders.</summary>
    public static void OpenFolder(Window owner, string folder) => new BulkConvertWindow(folder, null) { Owner = owner }.Show();

    /// <summary>Asks for a folder, then opens the window on it.</summary>
    public static void PickFolder(Window owner)
    {
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Import a folder (its subfolders too) into the Library" };
        if (App.Settings.LastImportFolder is { } last && Directory.Exists(last)) dlg.InitialDirectory = last;
        if (dlg.ShowDialog(owner) != true) return;
        App.Settings.LastImportFolder = dlg.FolderName;
        App.Settings.Save();
        OpenFolder(owner, dlg.FolderName);
    }

    BulkConvertWindow(string? folder, List<string>? files)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        (_folder, _files) = (folder, files);
        FolderText.Text = folder ?? "";
        FolderRow.Visibility = folder == null ? Visibility.Collapsed : Visibility.Visible;
        List.ItemsSource = _items;
        Loaded += async (_, _) => await LoadAsync();
        Closed += (_, _) => _closed = true;
        UpdateHeading();
    }

    bool _closed;

    /// <summary>Another folder instead: this list closes and one for the new folder opens in its place.</summary>
    void ChangeFolder_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = "Import a folder (its subfolders too) into the Library" };
        if (_folder != null && Directory.Exists(_folder)) dlg.InitialDirectory = _folder;
        if (dlg.ShowDialog(this) != true || string.Equals(dlg.FolderName, _folder, StringComparison.OrdinalIgnoreCase)) return;
        App.Settings.LastImportFolder = dlg.FolderName;
        App.Settings.Save();
        var next = new BulkConvertWindow(dlg.FolderName, null)
        {
            Owner = Owner, WindowStartupLocation = WindowStartupLocation.Manual,
            Left = Left, Top = Top, Width = Width, Height = Height,
        };
        next.Show();
        Close();
    }

    /// <summary>"Edge+Panels_snapmaker-orca.3mf" → "Edge Panels".</summary>
    public static string SuggestedName(string file)
    {
        var stem = Path.GetFileName(file);
        foreach (var s in new[] { ".gcode.3mf", ".3mf" })
            if (stem.EndsWith(s, StringComparison.OrdinalIgnoreCase)) { stem = stem[..^s.Length]; break; }
        return NameCleaner.Clean(Regex.Replace(stem, @"[_ -]*snapmaker[-_ ]orca$|_plate_\d+$", "", RegexOptions.IgnoreCase).Replace('+', ' ').Trim());
    }

    void UpdateHeading()
    {
        var picked = _items.Count(i => i.Selected && !i.Done);
        Heading.Text = _scanning ? $"Looking for projects… {_items.Count} found"
                     : $"{_items.Count} file{(_items.Count == 1 ? "" : "s")} found · {_items.Count(i => i.InLibrary != null && !i.Done)} already in the Library";
        ConvertButton.Content = picked == 0 ? "Import" : $"Import {picked}";
        ConvertButton.IsEnabled = picked > 0 && _cts == null && !_scanning && PrinterBox.Items.Count > 0;
        ChangeFolderButton.IsEnabled = _cts == null;
    }

    // ---- finding the files -------------------------------------------------------------------

    async Task LoadAsync()
    {
        try
        {
            if (SlicerProfiles.Exe == null && (_files == null || _files.Any(ProjectConverter.IsUnslicedProject)))
                StatusText.Text = $"{SlicerProfiles.SlicerName} isn't installed on this PC: projects that need converting can't be imported here (sliced files can).";
            var library = LibraryIndex.BuildAsync();
            var (printers, processes, fils, types, mine) = await Task.Run(() =>
            {
                var f = SlicerProfiles.Exe == null ? new List<string>() : ProjectConverter.Filaments();
                return (SlicerProfiles.Exe == null ? new List<string>() : ProjectConverter.Printers(),
                        SlicerProfiles.Exe == null ? new List<string>() : ProjectConverter.Processes(), f,
                        ProjectConverter.FilamentTypes(f), SlicerProfiles.UserNames("filament").ToHashSet());
            });
            (_processes, _filaments, _types, _mine) = (processes, fils, types, mine);
            PrinterBox.ItemsSource = printers;
            if (printers.Count > 0) PrinterBox.SelectedIndex = 0;
            ProcessBox.ItemsSource = new[] { NearestProcess }.Concat(processes).ToList();
            ProcessBox.SelectedIndex = 0;

            LibraryIndex index;
            try { index = await library; }
            catch (Exception e) { index = new LibraryIndex(); StatusText.Text = "Couldn't read the Library to check for files already in it: " + PlainError.Text(e); }

            // Files: the ones picked, or every project and sliced file under the folder (not inside the Library itself).
            var libraryRoot = App.Settings.IsClient ? null : App.Settings.ProjectsFolder;
            await foreach (var (file, convert) in Find(libraryRoot))
            {
                if (_closed) return;   // closed (or another folder picked) while still looking
                // A folder can hold hundreds: nothing is ticked to start with (All new ticks them). Picked files are.
                var item = new Item { File = file, Convert = convert, Name = SuggestedName(file), Selected = _folder == null };
                try
                {
                    var (src, thumb, print) = await Task.Run(() => (ProjectConverter.Inspect(file), FirstPicture(file), ProjectStore.Fingerprint(file)));
                    item.Source = src;
                    item.Thumb = thumb;
                    item.Print = print;
                    var from = src.PrinterModel.Length > 0 ? src.PrinterModel : src.Printer.Length > 0 ? src.Printer : "another printer";
                    var where = _folder != null ? Path.GetRelativePath(_folder, Path.GetDirectoryName(file)!) : Path.GetDirectoryName(file)!;
                    item.Info = $"{(where == "." ? "" : where + "\\")}{Path.GetFileName(file)} · from {from} · " +
                                $"{src.PlateNames.Count} plate{(src.PlateNames.Count == 1 ? "" : "s")} · {src.Colours.Count} color{(src.Colours.Count == 1 ? "" : "s")}";
                    if (convert && SlicerProfiles.Exe == null) { item.Selected = false; item.CanChange = false; item.Status = $"Needs {SlicerProfiles.SlicerName} on this PC to convert."; }
                    if (index.Find(print, item.Name) is { } existing)
                    {
                        item.InLibrary = existing;
                        item.Selected = false;
                        item.Status = $"Already in the Library: {existing}. Tick it to import it again.";
                    }
                }
                catch (Exception e)
                {
                    item.Info = Path.GetFileName(file);
                    item.Status = "Can't read this file: " + PlainError.Text(e);
                    item.StatusBrush = Colors2.Red;
                    item.Selected = false;
                    item.CanChange = false;
                }
                item.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(Item.Selected)) UpdateHeading(); };
                _items.Add(item);
                ApplyFilter(item);
                UpdateHeading();
            }
            if (_items.Count == 0) StatusText.Text = _folder != null ? "No projects or sliced files in that folder or its subfolders." : "Nothing to import.";
        }
        catch (Exception e)
        {
            StatusText.Text = PlainError.Text(e);
            StatusText.Foreground = Colors2.Red;
        }
        _scanning = false;
        UpdateHeading();
    }

    /// <summary>The picked files, or what's under the folder: projects to convert (unsliced .3mf) and sliced .gcode.3mf.</summary>
    async IAsyncEnumerable<(string File, bool Convert)> Find(string? libraryRoot)
    {
        IEnumerable<string> files = _files ?? Enumerable.Empty<string>();
        if (_folder != null)
            files = await Task.Run(() => Directory.EnumerateFiles(_folder, "*.3mf", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .Where(f => libraryRoot == null || !Path.GetFullPath(f).StartsWith(Path.GetFullPath(libraryRoot).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList());
        foreach (var f in files)
        {
            var kind = await Task.Run(() => ProjectConverter.IsUnslicedProject(f) ? 1 : IsSliced(f) ? 2 : 0);
            if (kind > 0) yield return (f, kind == 1);
        }
    }

    static bool IsSliced(string file)
    {
        if (file.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var zip = ZipFile.OpenRead(file);
            return zip.Entries.Any(e => Regex.IsMatch(e.FullName, @"^Metadata/plate_\d+\.gcode$", RegexOptions.IgnoreCase));
        }
        catch { return false; }
    }

    static ImageSource? FirstPicture(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var e = zip.GetEntry("Metadata/plate_1_small.png") ?? zip.GetEntry("Metadata/plate_1.png");
            if (e == null) return null;
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            var b = new BitmapImage();
            b.BeginInit();
            b.CacheOption = BitmapCacheOption.OnLoad;
            b.StreamSource = new MemoryStream(ms.ToArray());
            b.DecodePixelWidth = 112;
            b.EndInit();
            b.Freeze();
            return b;
        }
        catch { return null; }
    }

    // ---- choosing -----------------------------------------------------------------------------

    void ApplyFilter(Item i)
    {
        var q = SearchBox.Text.Trim();
        i.Shown = (ShowExisting.IsChecked == true || i.InLibrary == null || i.Selected || i.Done)
                  && (q.Length == 0 || i.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || i.Info.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    void Search_Changed(object sender, System.Windows.Controls.TextChangedEventArgs e) { foreach (var i in _items) ApplyFilter(i); }
    void Filter_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) foreach (var i in _items) ApplyFilter(i); }

    void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var i in _items.Where(i => i.Shown && i.CanChange && !i.Done)) i.Selected = i.InLibrary == null;
        UpdateHeading();
    }

    void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var i in _items.Where(i => i.CanChange && !i.Done)) i.Selected = false;
        UpdateHeading();
    }

    // ---- importing ----------------------------------------------------------------------------

    async void Convert_Click(object sender, RoutedEventArgs e)
    {
        var machine = PrinterBox.SelectedItem as string;
        var processChoice = ProcessBox.SelectedItem as string ?? NearestProcess;
        var root = App.Settings.ProjectsFolder;
        if (!App.Settings.IsClient && (string.IsNullOrEmpty(root) || !Directory.Exists(root)))
        {
            StatusText.Text = "Choose a Library folder first (⚙ Settings → Printers & Library).";
            return;
        }
        var todo = _items.Where(i => i.Selected && !i.Done && i.Source != null).ToList();
        if (todo.Any(i => i.Convert) && machine == null) { StatusText.Text = $"No U1 printer profile in {SlicerProfiles.SlicerName} to convert for."; return; }
        _cts = new CancellationTokenSource();
        PrinterBox.IsEnabled = ProcessBox.IsEnabled = false;
        foreach (var i in _items) i.CanChange = false;
        UpdateHeading();
        Progress.Visibility = Visibility.Visible;
        Progress.Maximum = todo.Count;
        Progress.Value = 0;
        int made = 0, failed = 0, fix = 0;
        try
        {
            foreach (var item in todo)
            {
                if (_cts.IsCancellationRequested) break;
                if (List.ItemContainerGenerator.ContainerFromItem(item) is FrameworkElement fe) fe.BringIntoView();
                item.StatusBrush = (Brush)FindResource("TextFillColorSecondaryBrush");
                item.Failed = false;
                try
                {
                    var name = ProjectStore.SafeName(item.Name).Length > 0 ? item.Name.Trim() : SuggestedName(item.File);
                    var at = Progress.Value;
                    var progress = new Progress<string>(s =>
                    {
                        item.Status = s;
                        StatusText.Text = $"{item.Name}: {s}";
                        // Within this project's share of the bar, so it moves while each one converts.
                        if (ProjectConverter.ProgressOf(s) is { } f) Progress.Value = Math.Max(Progress.Value, at + f * 0.95);
                    });
                    List<string> gcodes, models, plateNames;
                    string? toFix = null;
                    if (item.Convert)
                    {
                        var src = item.Source!;
                        var process = processChoice == NearestProcess ? ProjectConverter.DefaultProcess(src.LayerHeight, _processes) : processChoice;
                        var filaments = src.Colours.Select(c => ProjectConverter.DefaultFilament(c, _filaments, _types, _mine)).ToList();
                        var result = await ProjectConverter.ConvertAsync(src, machine!, process, filaments, progress, _cts.Token);
                        (gcodes, models, plateNames) = (result.Gcodes, new List<string> { result.Project }, result.PlateNames);
                        toFix = result.Problem;
                    }
                    else
                        // A sliced file is also the whole the slicer project: keep it so plates can be re-sliced later.
                        (gcodes, models, plateNames) = (new List<string> { item.File }, new List<string> { item.File }, new List<string>());

                    item.Status = "Saving in the Library…";
                    var sources = item.Print != null ? new[] { item.Print } : null;
                    var notes = DownloadImport.NotesFor(new[] { item.File });
                    string where;
                    if (App.Settings.IsClient)
                    {
                        var r = await HubClient.ImportAsync(gcodes, models, name, null, plateNames, new Progress<string>(s => item.Status = s), sources, notes, toFix);
                        where = $"saved on {App.Settings.HubName ?? "the server"} ({r.Folder})";
                    }
                    else
                    {
                        var plates = await Task.Run(() => PlateImporter.Read(gcodes));
                        if (plates.Count == 0 && toFix == null) throw new InvalidOperationException("No plates found in it.");
                        for (var i = 0; i < plates.Count && i < plateNames.Count; i++) plates[i].Name = plateNames[i];
                        var project = await Task.Run(() => ProjectStore.CreateFromPlates(root!, name, plates, models, notes, toFix));
                        await Task.Run(() => ProjectStore.AddSources(project, sources));
                        where = $"#{project.Number} in the Library";
                    }
                    var many = gcodes.Count == 1 && !item.Convert ? (item.Source?.PlateNames.Count ?? 1) : gcodes.Count;
                    item.Status = toFix == null ? $"✓ {where} · {many} plate{(many == 1 ? "" : "s")}" : $"✓ {where}. To fix in the slicer before printing: {toFix}";
                    item.StatusBrush = toFix == null ? Colors2.Green : Colors2.Amber;
                    item.Done = true;
                    made++;
                    if (toFix != null) fix++;
                    if (Application.Current.MainWindow is MainWindow main) main.RefreshGallery();
                }
                catch (OperationCanceledException) { item.Status = "Stopped."; break; }
                catch (Exception ex)
                {
                    item.Status = "✗ " + PlainError.Text(ex);
                    item.StatusBrush = Colors2.Red;
                    item.Failed = true;
                    failed++;
                    Log.Warn($"Import: {Path.GetFileName(item.File)} failed", ex);
                }
                Progress.Value = Math.Floor(Progress.Value) + 1;
            }
        }
        finally
        {
            _cts = null;
            Progress.Visibility = Visibility.Collapsed;
            PrinterBox.IsEnabled = ProcessBox.IsEnabled = true;
            foreach (var i in _items.Where(i => !i.Done)) i.CanChange = i.Source != null;
            foreach (var i in _items.Where(i => i.Done)) i.Selected = false;
            StatusText.Text = $"{made} added to the Library" + (fix > 0 ? $" ({fix} to fix in the slicer before printing)" : "") + (failed > 0 ? $", {failed} couldn't be imported (see why above)." : ".");
            StatusText.Foreground = failed > 0 ? Colors2.Amber : (Brush)FindResource("TextFillColorPrimaryBrush");
            CancelButton.Content = "Close";
            UpdateHeading();
        }
    }

    void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (_cts != null) { _cts.Cancel(); return; }   // stops after the slicer is stopped; finished projects stay
        Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        _cts?.Cancel();
        base.OnClosing(e);
    }
}
