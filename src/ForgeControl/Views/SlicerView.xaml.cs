using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// Prototype Slicer tab: starts our own OrcaSlicer build with FORGE_EMBED_PARENT set to a window inside this tab, and
/// the slicer puts its main window there as a borderless child. The tab keeps it sized to fit. Only shown when
/// the slicer is set up (<see cref="Slicers.Exe"/>).
/// </summary>
public partial class SlicerView : UserControl
{
    /// <summary>The slicer to embed, or null (then there's no Slicer tab).</summary>
    public static string? SlicerExe => Slicers.Exe;

    readonly SlicerHost _host = new();
    Process? _process;
    string? _pendingOpen;   // a file to open once the slicer is ready

    /// <summary>The window the slicer sits in (zero until the tab is first laid out).</summary>
    public IntPtr Container => _host.Container;
    DispatcherTimer? _waiter;
    DispatcherTimer? _picks;   // keeps SlicerFilaments' file current while the slicer runs

    public SlicerView()
    {
        InitializeComponent();
        ShowPrintBar(PrintHint);
        ShowInstallerNote();
        // The moving bar shows only while the slicer is starting, not under "it closed" and the like
        System.ComponentModel.DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))
            .AddValueChanged(StatusText, (_, _) =>
                LoadingBar.Visibility = StatusText.Text.StartsWith("Starting") ? Visibility.Visible : Visibility.Collapsed);
        Root.Children.Add(_host);
        _host.Visibility = Visibility.Hidden;
        _host.Message += OnSlicerMessage;
        Dispatcher.ShutdownStarted += (_, _) => Stop();
    }

    // ---- Print and Save in the slicer ------------------------------------------------------------

    /// <summary>Where the slicer leaves what its Print button hands over (a project copy and the sliced plates).</summary>
    static string Inbox => Path.Combine(AppSettings.LocalFolder, "slicer-inbox");

    /// <summary>
    /// Slicer files → the Library project made from them here, so later prints and saves go to the same project.
    /// "" is the slicer's untitled project: its first save takes that project over (its name changes on saving).
    /// </summary>
    readonly Dictionary<string, string> _made = new(StringComparer.OrdinalIgnoreCase);
    string? _savedFile, _savedName;

    void OnSlicerMessage(string text)
    {
        var parts = text.Split('\n');
        Log.Info($"Slicer tab: {parts[0]} from the slicer");
        // The calibration wizard is waiting for its test: Print goes to the wizard (the toolhead it tests), not the Library.
        if (parts[0] == "print" && parts.Length >= 6 && CalibrationPrint is { } take && take(parts[3], parts[5]))
            return;
        if (parts[0] == "calib-print-failed")
        {
            CalibrationPrintFailed?.Invoke(parts.Length > 1 ? parts[1] : "");
            return;
        }
        if (parts[0] is "calib-ready" or "calib-failed")
        {
            CalibrationAnswer?.Invoke(parts[0] == "calib-ready", parts.Length > 1 ? parts[1] : "");
            return;
        }
        if (parts[0] == "print" && parts.Length >= 6 && int.TryParse(parts[4], out var plate))
        {
            // A second Print while the first is still being handed over (or within a few seconds of it) is the same click
            // again: it made a second Library project and opened the print window over the print just sent.
            if (PrintIsRepeat(_handingOver, _handedOverAt, DateTime.Now))
            {
                Log.Info("Slicer tab: a second Print while the first was being sent; ignored");
                return;
            }
            _ = HandOverAsync(parts[1], parts[2], parts[3], plate, parts[5]);
        }
        else if (parts[0] == "saved" && parts.Length >= 3)
            Saved(parts[1], parts[2]);
        // The slicer's Calibration menu: the calibration wizard, which saves each result into the preset.
        else if (parts[0] == "calibrate")
            CalibrationWizardPane.Open();
    }

    // ---- the calibration wizard ------------------------------------------------------------------

    /// <summary>
    /// Set by the calibration wizard while it waits for its test: gets the sliced file and the project's name when you
    /// click Print in the slicer, and returns true when it took it (else Print goes on as usual).
    /// </summary>
    public static Func<string, string, bool>? CalibrationPrint;

    /// <summary>The slicer's answer to a test request: set up (true), or why not.</summary>
    public static event Action<bool, string>? CalibrationAnswer;

    /// <summary>"Use this test and print" couldn't hand the test over yet (why: still slicing, say).</summary>
    public static event Action<string>? CalibrationPrintFailed;

    /// <summary>
    /// The wizard's "Use this test and print": the slicer does what its Print does on the test's plate, which comes back through
    /// <see cref="CalibrationPrint"/>. False when the slicer isn't running.
    /// </summary>
    public bool RequestCalibrationPrint()
    {
        if (_process is not { HasExited: false } || _host.Child == IntPtr.Zero) return false;
        Log.Info("Slicer tab: asking the slicer to hand over the calibration test");
        return SlicerHost.SendForge(_host.Child, "calib-print");
    }

    /// <summary>
    /// Asks the slicer to set up one of its own calibration tests (<see cref="CalibrationWizard.Message"/>), starting it
    /// first when it isn't running. False when it couldn't be asked.
    /// </summary>
    public async Task<bool> RequestCalibrationAsync(string message)
    {
        if (_process is not { HasExited: false } || _host.Child == IntPtr.Zero)
        {
            Shown();
            if (!await PreloadAsync()) return false;
        }
        Log.Info("Slicer tab: asking the slicer for a calibration test");
        return SlicerHost.SendForge(_host.Child, message);
    }

    /// <summary>The Library project a slicer file belongs to: it's in that project's model folder.</summary>
    public static ProjectInfo? ProjectOf(string? root, string file)
    {
        if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(file)) return null;
        try
        {
            var model = Path.GetDirectoryName(Path.GetFullPath(file));
            if (model == null || !string.Equals(Path.GetFileName(model), "model", StringComparison.OrdinalIgnoreCase)) return null;
            var folder = Path.GetDirectoryName(model);
            if (folder == null || !string.Equals(Path.GetDirectoryName(folder), Path.GetFullPath(root).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) return null;
            return ProjectStore.Load(folder);
        }
        catch { return null; }
    }

    ProjectInfo? Known(string root, string file)
    {
        if (ProjectOf(root, file) is { } p) return p;
        if (_made.TryGetValue(file, out var folder) && ProjectStore.Load(folder) is { } made) { made.Folder = folder; return made; }
        // After a restart the map above is empty: the file's contents find the project it went into last time.
        return ProjectStore.FindBySource(root, file);
    }

    /// <summary>
    /// Notes the file in its project by its contents, so printing it again (even after a restart) is the same project.
    /// </summary>
    static void Remember(ProjectInfo project, string file)
    {
        try { ProjectStore.AddSources(project, [ProjectStore.Fingerprint(file)]); }
        catch (Exception e) { Log.Warn($"Slicer tab: couldn't note {Path.GetFileName(file)} in {project.FolderName}", e); }
    }

    // ---- Print straight to the slicer's printer --------------------------------------------------

    const string PrintHint = "Print sends the plate straight to the printer picked in the slicer when its filaments are loaded. Clear its bed first.";

    /// <summary>
    /// The printer Print in the slicer can send to without asking anything: the one whose slicer profile the plate was
    /// sliced with, free, sent as sliced, every filament on its own toolhead with that material loaded and enough on the
    /// spool. Otherwise null and why (then the print window opens, where those choices are made).
    /// </summary>
    public static (PrinterViewModel? Printer, ReslicePlan? Plan, string Why) DirectPrinter(ProjectInfo project, int plate, IEnumerable<PrinterViewModel> printers)
    {
        if (plate < 0 || plate >= project.Plates.Count) return (null, null, "no such plate");
        var gcode = project.PlateGcode(plate);
        if (!File.Exists(gcode)) return (null, null, "the gcode is missing");
        var machine = GcodeSettings.Read(gcode).Printer;
        if (machine.Length == 0) return (null, null, "the plate doesn't say which printer profile it was sliced with");
        var mine = printers.Where(p => string.Equals(SlicerProfiles.MachineFor(p.Host), machine, StringComparison.OrdinalIgnoreCase)).ToList();
        if (mine.Count != 1) return (null, null, mine.Count == 0 ? $"no printer uses the {machine} profile" : $"{mine.Count} printers use the {machine} profile");
        var p = mine[0];
        if (!p.CanStartPrint) return (null, null, $"{p.Name}: {PrintProjectWindow.PrinterState(p).ToLowerInvariant()}");
        if (Reslicer.SavedSince(project, plate) != null) return (null, null, "the slicer project was saved after this plate was sliced");
        var plan = Reslicer.Plan(project, plate, p);
        if (plan.Problem != null || plan.Action != ReslicePlan.Mode.AsSliced) return (null, null, plan.Problem ?? plan.Summary);
        var needed = project.Plates[plate].Filaments.OrderBy(f => f.Tool).ToList();
        if (needed.Count == 0) return (null, null, "no filament details were saved with the plate");
        var heads = p.Tools.Count > 0 ? p.Tools.Count : 4;
        if (needed.Any(f => f.Tool >= heads)) return (null, null, $"it uses more filaments than {p.Name} has toolheads");
        var none = new Dictionary<int, int>();
        if (PrintProjectWindow.Mismatches(p, needed, none) is var bad and > 0) return (null, null, $"{bad} filament(s) don't match what's loaded on {p.Name}");
        if (PrintProjectWindow.ShortSpools(p, needed, none).Count > 0) return (null, null, $"a spool on {p.Name} may run out");
        return (p, plan, "");
    }

    ProjectInfo? _printProject;
    int _printPlate;

    void ShowPrintBar(string text, bool error = false, double? progress = null, bool windowButton = false)
    {
        PrintText.Text = text;
        PrintText.Foreground = error ? Colors2.Red : (System.Windows.Media.Brush)FindResource("TextFillColorSecondaryBrush");
        PrintProgress.Visibility = progress is null ? Visibility.Collapsed : Visibility.Visible;
        if (progress is { } v) PrintProgress.Value = v;
        PrintWindowButton.Visibility = windowButton ? Visibility.Visible : Visibility.Collapsed;
    }

    void PrintWindow_Click(object sender, RoutedEventArgs e)
    {
        if (_printProject is { } project && Window.GetWindow(this) is { } owner)
        {
            if (_printRemote != null) PrintProjectWindow.Open(owner, project, _printPlate, ((App)Application.Current).Printers, _printRemote);
            else ((App)Application.Current).OpenPlatePrint(owner, project, _printPlate);
        }
        ShowPrintBar(PrintHint);
    }

    string? _printRemote;

    /// <summary>
    /// Client: the sliced plate goes into the server's Library (a new project the first time, then added plates, with the
    /// slicer project kept up to date so it can be re-sliced there), and the print window opens on the server's copy, so
    /// Print, Add to queue and the record all happen on the server.
    /// </summary>
    async Task PrintOnServerAsync(Window? owner, string projectFile, string copy, string sliced, int plate, string name)
    {
        var server = App.Settings.HubName ?? "the server";
        try
        {
            var plates = await Task.Run(() => PlateImporter.Read([sliced]));
            if (plates.Count == 0) throw new InvalidOperationException("The slicer handed over no sliced plate.");
            if (plate > 0 && plates.Count == 1 && plates[0].Name == PlateImporter.NameFromFile(sliced)) plates[0].Name = $"Plate {plate}";
            var status = new Progress<string>(s => ShowPrintBar(s, progress: 0));
            ShowPrintBar($"Sending the plate to {server}'s Library…", progress: 0);

            string folder;
            if (_madeRemote.TryGetValue(projectFile, out var known))
            {
                try
                {
                    await HubClient.ImportAsync([sliced], [], null, known, plates.Select(p => p.Name), status);
                    await HubClient.SaveSlicerProjectAsync(known, copy);   // so the server re-slices from what you have now
                    folder = known;
                }
                catch (Exception e) when (e.Message.Contains("No such project"))
                {
                    _madeRemote.Remove(projectFile);   // deleted on the server since: make it again
                    folder = await NewOnServerAsync();
                }
            }
            else folder = await NewOnServerAsync();

            async Task<string> NewOnServerAsync()
            {
                var asked = NameCleaner.Clean(name);
                if (ProjectStore.SafeName(asked).Length == 0) asked = "Untitled";
                var r = await HubClient.ImportAsync([sliced], [copy], asked, null, plates.Select(p => p.Name), status,
                                                    notes: $"Made in the Slicer tab on {Environment.MachineName} from {name}.");
                _madeRemote[projectFile] = r.Folder;
                return r.Folder;
            }

            var project = (await HubClient.DetailAsync(folder)).Project.Project;
            project.Folder = HubClient.CacheFolder(folder);
            // New plates are added at the end: open the first of them.
            var first = Math.Max(0, project.Plates.Count - plates.Count);
            Log.Info($"Slicer tab: {plates.Count} plate(s) of {name} into {folder} on {server}, opening the print window");
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            (_printProject, _printPlate, _printRemote) = (project, first, folder);
            ShowPrintBar($"In {server}'s Library as {folder}. {PrintHint}");
            if (owner != null) PrintProjectWindow.Open(owner, project, first, ((App)Application.Current).Printers, folder);
        }
        catch (Exception ex)
        {
            Log.Warn("Slicer tab: sending the plate to the server failed", ex);
            ShowPrintBar($"Couldn't send the plate to {server}: {ex.Message}", error: true);
        }
    }

    /// <summary>Sends the plate to <paramref name="p"/> with no window; a failure says why and offers the print window.</summary>
    async Task PrintDirectAsync(ProjectInfo project, int plate, PrinterViewModel p, ReslicePlan plan)
    {
        (_printProject, _printPlate, _printRemote) = (project, plate, null);
        ShowPrintBar($"Sending it to {p.Name}…", progress: 0);
        try
        {
            await App.Runs.PrintOneAsync(project, plate, p, new Progress<string>(s => ShowPrintBar(s, progress: PrintProgress.Value)),
                                         new Progress<double>(v => ShowPrintBar($"Sending it to {p.Name}…", progress: v)), plan);
            Log.Info($"Slicer tab: printing {project.FolderName} plate {plate + 1} on {p.Name}, sent straight from Print");
            ShowPrintBar($"Printing on {p.Name} (started {DateTime.Now:h:mm tt}).");
            if (Application.Current.MainWindow is MainWindow main) { main.ShowPrinters(); main.ScrollTo(p.Name); }
        }
        catch (Exception ex)
        {
            Log.Warn($"Slicer tab: couldn't print straight on {p.Name}", ex);
            ShowPrintBar($"It didn't start on {p.Name}: {ex.Message}", error: true, windowButton: true);
        }
    }

    /// <summary>
    /// Print in the slicer: the sliced plate goes into the Library (the project it came from, or a new one). When the
    /// printer picked in the slicer is free and its filaments match (<see cref="DirectPrinter"/>), it prints there at once:
    /// the click is the go-ahead, and the bar above the slicer asks for a clear bed before it. Otherwise ForgeControl's
    /// print window opens on it, where you pick the printer, toolheads and spools, and print or queue it.
    /// </summary>
    /// <summary>Client: slicer files → the server's Library project made from them, so later prints add plates to it.</summary>
    readonly Dictionary<string, string> _madeRemote = new(StringComparer.OrdinalIgnoreCase);

    bool _handingOver;
    DateTime _handedOverAt = DateTime.MinValue;

    /// <summary>
    /// Print arrived again while the last one is still being handed over, or within 10 s of it finishing (a click made
    /// while the first was sending waits in line and arrives just after): the same print, not a new one.
    /// </summary>
    public static bool PrintIsRepeat(bool handingOver, DateTime lastDone, DateTime now) =>
        handingOver || now - lastDone < TimeSpan.FromSeconds(10);

    async Task HandOverAsync(string projectFile, string copy, string sliced, int plate, string name)
    {
        _handingOver = true;
        try { await PrintAsync(projectFile, copy, sliced, plate, name); }
        finally { _handingOver = false; _handedOverAt = DateTime.Now; }
    }

    async Task PrintAsync(string projectFile, string copy, string sliced, int plate, string name)
    {
        var owner = Window.GetWindow(this);
        // A client prints, queues and records on the server, like everything from the Library tab: the plate goes into the
        // server's Library. (In this PC's own Library, Add to queue went to a queue nothing shows or starts.)
        if (App.Settings.IsClient) { await PrintOnServerAsync(owner, projectFile, copy, sliced, plate, name); return; }
        var root = App.Settings.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            Ask.Show(owner, "Printing from the Slicer tab keeps the plate in your Library first, and there's no Library folder yet. Choose one in the Library tab, then click Print again.",
                     "Print", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }
        try
        {
            var plates = await Task.Run(() => PlateImporter.Read([sliced]));
            if (plates.Count == 0) throw new InvalidOperationException("The slicer handed over no sliced plate.");
            // One plate on its own is named after the file: call it by its plate number, so each plate keeps its own place.
            if (plate > 0 && plates.Count == 1 && plates[0].Name == PlateImporter.NameFromFile(sliced)) plates[0].Name = $"Plate {plate}";

            var project = Known(root, projectFile);
            int first;
            if (project == null)
            {
                // No question: the tidied name is used, and the project can be renamed in the Library later. Print
                // from the Slicer tab is a print, not a naming step.
                var asked = NameCleaner.Clean(name);
                if (ProjectStore.SafeName(asked).Length == 0) asked = "Untitled";
                project = await Task.Run(() => ProjectStore.CreateFromPlates(root, asked, plates, [copy], $"Made in the Slicer tab from {name}."));
                Remember(project, copy);
                _made[projectFile] = project.Folder;
                first = 0;
            }
            else
            {
                var p = project;
                var ownFile = ProjectOf(root, projectFile) != null;
                first = await Task.Run(() => Place(p, plates, ownFile ? null : copy));
                project = ProjectStore.Load(p.Folder) ?? p;
                project.Folder = p.Folder;
            }
            Log.Info($"Slicer tab: {plates.Count} plate(s) of {name} into {project.FolderName}, opening the print window");
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            ProjectWindow.Refresh(project.Folder);
            var (printer, plan, why) = DirectPrinter(project, first, ((App)Application.Current).Printers);
            if (printer != null && plan != null) { await PrintDirectAsync(project, first, printer, plan); return; }
            Log.Info($"Slicer tab: opening the print window ({why})");
            (_printProject, _printPlate, _printRemote) = (project, first, null);
            if (owner != null) ((App)Application.Current).OpenPlatePrint(owner, project, first);
        }
        catch (Exception ex)
        {
            Log.Warn("Slicer tab: print hand-off failed", ex);
            Ask.Show(owner, "Couldn't get the plate ready to print: " + ex.Message, "Print", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Sliced plates into an existing project: a plate of the same name is replaced (its old gcode is kept), others are
    /// added. <paramref name="model"/>: the project file to keep in the project too (when it isn't saved there already).
    /// Returns the index of the first plate.
    /// </summary>
    static int Place(ProjectInfo p, List<ImportedPlate> plates, string? model)
    {
        if (model != null)
        {
            var target = ProjectStore.SlicerProjectFile(p) ?? Path.Combine(p.Folder, "model", Path.GetFileName(model));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            ProjectStore.BackupModel(target);
            File.Copy(model, target, true);
        }
        var first = -1;
        foreach (var ip in plates)
        {
            var index = p.Plates.FindIndex(pl => string.Equals(pl.Name, ip.Name, StringComparison.OrdinalIgnoreCase));
            if (index >= 0) p = ProjectStore.ReplacePlate(p, index, ip);
            else
            {
                index = p.Plates.Count;
                ProjectStore.AddPlates(p, [ip]);
            }
            if (first < 0) first = index;
        }
        return Math.Max(first, 0);
    }

    /// <summary>
    /// Saved in the slicer: a file of a Library project is already saved there; one a Library project was made from
    /// here is copied to it; any other gets a bar above the slicer offering to make it a Library project.
    /// </summary>
    void Saved(string file, string name)
    {
        var root = App.Settings.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || ProjectOf(root, file) != null) return;
        // Printed while untitled, saved now: from here on it's known by its file.
        if (!_made.ContainsKey(file) && _made.Remove("", out var untitled)) _made[file] = untitled;
        if (_made.TryGetValue(file, out var folder) && ProjectStore.Load(folder) is { } p)
        {
            p.Folder = folder;
            try
            {
                Place(p, [], file);
                App.Notify("Saved in the Library", $"{Path.GetFileName(file)} is saved in {p.FolderName} too.");
            }
            catch (Exception ex) { App.Notify("Not saved in the Library", ex.Message); }
            return;
        }
        _savedFile = file;
        _savedName = name;
        SavedText.Text = $"Saved {Path.GetFileName(file)}. It isn't in your Library.";
        SavedBar.Visibility = Visibility.Visible;
    }

    /// <summary>Hand-offs older than a day are in the Library by now (or weren't wanted).</summary>
    static void CleanInbox()
    {
        try
        {
            Directory.CreateDirectory(Inbox);
            foreach (var d in Directory.EnumerateDirectories(Inbox))
                if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-1))
                    try { Directory.Delete(d, true); } catch { }
        }
        catch { }
    }

    void SavedClose_Click(object sender, RoutedEventArgs e) => SavedBar.Visibility = Visibility.Collapsed;

    async void AddToLibrary_Click(object sender, RoutedEventArgs e)
    {
        if (_savedFile is not { } file || App.Settings.ProjectsFolder is not { Length: > 0 } root) return;
        var owner = Window.GetWindow(this);
        var name = Prompt.Ask(owner, "Add to Library", "Name of the new Library project:", _savedName ?? "", NameCleaner.Clean(_savedName ?? Path.GetFileNameWithoutExtension(file)));
        if (name == null || ProjectStore.SafeName(name).Length == 0) return;
        try
        {
            var p = await Task.Run(() => ProjectStore.CreateFromPlates(root, name, Array.Empty<ImportedPlate>(), [file],
                $"Made in the Slicer tab from {Path.GetFileName(file)}."));
            Remember(p, file);
            _made[file] = p.Folder;
            SavedBar.Visibility = Visibility.Collapsed;
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            App.Notify("New Library project", $"{p.FolderName}: later saves of {Path.GetFileName(file)} go there too. Print it from the slicer to add its plates.");
        }
        catch (Exception ex) { Ask.Show(owner, "Couldn't make the project: " + ex.Message, "Add to Library", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    /// <summary>True once the tab has been opened while this slicer runs (it may hold your work from then on).</summary>
    bool _used;
    int _preloadTries;

    /// <summary>
    /// ForgeControl has started: start the slicer behind the scenes, so the tab is ready at once when you open it.
    /// </summary>
    public void Preload()
    {
        _preloadPending = false;
        if (_process is { HasExited: false } || SlicerExe is not { } exe) return;
        if (_host.Container == IntPtr.Zero)
        {
            // The host window isn't made yet: try again a moment later.
            if (++_preloadTries > 120) return;
            _preloadPending = true;
            var again = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            again.Tick += (_, _) => { again.Stop(); Preload(); };
            again.Start();
            return;
        }
        Services.Log.Info("Slicer tab: starting the slicer in the background");
        Start(exe, background: true);
    }

    bool _preloadPending;

    /// <summary>
    /// Starts the slicer in the background and finishes once it's ready: its window is in place and it has shown no
    /// pop-up (a question it asks while starting) for two seconds. False when it didn't start or closed.
    /// </summary>
    public async Task<bool> PreloadAsync()
    {
        Preload();
        var quiet = 0;
        var brought = IntPtr.Zero;
        while (true)
        {
            await Task.Delay(250);
            if (_process == null) { if (_preloadPending) continue; return false; }
            if (_process.HasExited) return false;
            if (_host.Child == IntPtr.Zero) continue;
            var dialog = SlicerHost.DialogOf(_process.Id);
            if (dialog != IntPtr.Zero)
            {
                // A question while starting (restore the last project, a profile update…): in front, over the splash.
                if (dialog != brought) { SlicerHost.SetForegroundWindow(dialog); brought = dialog; }
                quiet = 0;
                continue;
            }
            if ((quiet += 250) >= 2000) return true;
        }
    }

    /// <summary>The tab was opened: start the slicer the first time (or again if it was closed).</summary>
    public void Shown()
    {
        if (_process is { HasExited: false }) { _used = true; return; }
        if (SlicerExe is not { } exe) { StatusText.Text = $"{SlicerProfiles.SlicerName} isn't set up on this PC."; return; }
        if (_host.Container == IntPtr.Zero)
        {
            // The host window is made when the tab is first laid out: try again then.
            Dispatcher.BeginInvoke(DispatcherPriority.Loaded, Shown);
            return;
        }
        Start(exe, background: false);
    }

    /// <summary>True when ForgeControl shows its dark theme (its text is light).</summary>
    bool IsDarkTheme() => TryFindResource("TextFillColorPrimaryBrush") is System.Windows.Media.SolidColorBrush b
                          && (b.Color.R + b.Color.G + b.Color.B) / 3 > 128;

    void Start(string exe, bool background)
    {
        _used = !background;
        _host.Visibility = Visibility.Hidden;
        StatusText.Text = "Starting the slicer…";
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! };
        var dataDir = Slicers.DataDir;
        Directory.CreateDirectory(dataDir);
        Slicers.ImportForcaOnce();
        Slicers.TrimLogs();
        psi.ArgumentList.Add("--datadir");
        psi.ArgumentList.Add(dataDir);
        // A file to open straight away (Open in slicer; FORGECONTROL_SLICER_OPEN is a test hook).
        var open = _pendingOpen ?? Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_OPEN");
        _pendingOpen = null;
        if (open is { Length: > 0 } && File.Exists(open))
            psi.ArgumentList.Add(open);
        psi.Environment["FORGE_EMBED_PARENT"] = _host.Container.ToInt64().ToString();
        psi.Environment["FORGE_EMBED_INBOX"] = Inbox;
        // Claude's design tools drive its Design tab over this pipe (only this Windows user can open it).
        psi.Environment["ORCA_CAD_MCP"] = DesignControl.PipeName;
        // Light or dark as ForgeControl is right now (it follows Windows)
        psi.Environment["FORGE_DARK"] = IsDarkTheme() ? "1" : "0";
        // Its filament sync selects the presets ForgeControl picked for the loaded spools (kept up to date while it runs).
        SlicerFilaments.Update(((App)Application.Current).Printers);
        psi.Environment["FORGE_FILAMENTS"] = SlicerFilaments.FilePath;
        _picks ??= new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Background,
            (_, _) =>
            {
                if (_process is not { HasExited: false }) return;
                // A branded spool with no preset of yours gets one first, so the pick below can use it.
                AutoPresets.Check(((App)Application.Current).Printers);
                SlicerFilaments.Update(((App)Application.Current).Printers);
            }, Dispatcher);
        CleanInbox();
        try { _process = Process.Start(psi); }
        catch (Exception ex) { StatusText.Text = "The slicer didn't start: " + ex.Message; return; }
        Services.Log.Info($"Slicer tab: started {exe} (pid {_process?.Id})");
        if (_process != null) Services.ChildJob.Attach(_process);
        _waiter?.Stop();
        _waiter = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
        var started = DateTime.Now;
        _waiter.Tick += (_, _) =>
        {
            if (_process is null || _process.HasExited)
            {
                _waiter!.Stop();
                StatusText.Text = $"The slicer closed{(_process != null ? $" (exit code {_process.ExitCode})" : "")}. Open the tab again to restart it.";
                _host.Visibility = Visibility.Hidden;
                return;
            }
            if (_host.Child != IntPtr.Zero)
            {
                _waiter!.Stop();
                _host.Visibility = Visibility.Visible;
                _host.FitChild();
                Services.Log.Info($"Slicer tab: window in place after {(DateTime.Now - started).TotalSeconds:0.0} s");
                WatchForExit();
                // Asked to open a file while it was starting: give it a moment to finish loading first.
                if (_pendingOpen != null)
                {
                    var later = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
                    later.Tick += (_, _) => { later.Stop(); if (_pendingOpen is { } f) { _pendingOpen = null; Send(f); } };
                    later.Start();
                }
            }
            else StatusText.Text = $"Starting the slicer… {(DateTime.Now - started).TotalSeconds:0} s";
        };
        _waiter.Start();
    }

    /// <summary>
    /// Opens a model or project in the slicer: straight away when it's running (like opening a file in the slicer while
    /// it's open), else it starts with it.
    /// </summary>
    public void Open(string file)
    {
        if (_process is { HasExited: false })
        {
            if (_host.Child != IntPtr.Zero) Send(file);
            else _pendingOpen = file;   // still starting: sent once its window is in place
            return;
        }
        _pendingOpen = file;
        Shown();
    }

    void Send(string file)
    {
        Services.Log.Info($"Slicer tab: opening {file}");
        if (!SlicerHost.SendOpen(_host.Child, OpenMessage(SlicerExe ?? "orca-slicer.exe", file)))
            StatusText.Text = "The slicer didn't take the file.";
    }

    /// <summary>
    /// What the slicer sends a running copy of itself when you open a file with it: its command line, each part in quotes
    /// (backslashes and quotes escaped) and separated by ';'. The first part (the program) is skipped.
    /// </summary>
    public static string OpenMessage(string exe, string file)
    {
        static string Quote(string s) => "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
        return Quote(exe) + ";" + Quote(file);
    }

    DispatcherTimer? _guard;

    void WatchForExit()
    {
        var p = _process;
        if (p == null) return;
        // Watches what the slicer does by itself: its questions.
        _guard?.Stop();
        {
            var dialogShown = false;
            var dialogTicks = 0;
            _guard = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _guard.Tick += (_, _) =>
            {
                if (_process != p || p.HasExited) { _guard?.Stop(); return; }
                // The slicer asks something while you're elsewhere (another tab, or the window is in the tray):
                // bring the Slicer tab up, so the question isn't floating over something else.
                // Only one that stays up: a progress window (loading a file) comes and goes by itself.
                var dialog = SlicerHost.DialogOf(p.Id) != IntPtr.Zero;
                dialogTicks = dialog ? dialogTicks + 1 : 0;
                if (dialogTicks >= 3 && !dialogShown && !IsVisible)
                {
                    Services.Log.Info("Slicer tab: the slicer asks something, showing the tab");
                    // Once you've used the tab, the question belongs there; before that, ForgeControl stays on Printers.
                    ((App)Application.Current).ShowSlicer(tab: _used);
                }
                dialogShown = dialogTicks >= 3;
            };
            _guard.Start();
        }
        p.EnableRaisingEvents = true;
        p.Exited += (_, _) => Dispatcher.BeginInvoke(() =>
        {
            if (_process != p) return;
            _host.Visibility = Visibility.Hidden;
            StatusText.Text = "The slicer closed. Open the tab again to restart it.";
            var after = _afterExit;
            _afterExit = null;
            after?.Invoke();
        });
    }

    Action? _afterExit;

    /// <summary>
    /// ForgeControl is about to close: ask the slicer to close first, so it can ask about unsaved changes, and run
    /// <paramref name="then"/> once it has. If the user cancels there, both stay open. False when there's no slicer
    /// running (close straight away).
    /// </summary>
    public bool CloseFirst(Action then)
    {
        if (_process is not { HasExited: false } || _host.Child == IntPtr.Zero) return false;
        _afterExit = then;
        Services.Log.Info("Slicer tab: asking the slicer to close first");
        SlicerHost.PostMessage(_host.Child, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        return true;
    }

    /// <summary>Written when the installer had to end the slicer, so the next start can say so once.</summary>
    static string ClosedForInstallerFile => Path.Combine(AppSettings.LocalFolder, "slicer-closed-for-installer.txt");

    /// <summary>
    /// The installer (an update or an uninstall) needs this copy of ForgeControl to end, and nobody is at the screen to
    /// answer the slicer's "unsaved changes" question: ask it to close, wait a few seconds, then end it. The work it had
    /// open is lost, and the next start says so once. A normal close by the user still asks, as before.
    /// </summary>
    public bool CloseForInstaller(Action then)
    {
        if (_process is not { HasExited: false }) return false;
        _afterExit = then;
        Services.Log.Info("Slicer tab: closing the slicer for the installer, without waiting for its question");
        if (_host.Child != IntPtr.Zero) SlicerHost.PostMessage(_host.Child, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
        var p = _process;
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            if (_process != p || p.HasExited) return;
            Services.Log.Info("Slicer tab: the slicer was still asking, so it was ended for the installer");
            try { File.WriteAllText(ClosedForInstallerFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm")); } catch { }
            try { p.Kill(); } catch { }
        };
        wait.Start();
        return true;
    }

    /// <summary>If the installer ended the slicer, say so once in this tab (no pop-up).</summary>
    void ShowInstallerNote()
    {
        try
        {
            if (!File.Exists(ClosedForInstallerFile)) return;
            var when = File.ReadAllText(ClosedForInstallerFile).Trim();
            File.Delete(ClosedForInstallerFile);
            Services.Log.Info($"Slicer tab: the installer ended the slicer at {(when.Length > 0 ? when : "? ")}; anything unsaved in it was lost");
            AddToLibraryButton.Visibility = Visibility.Collapsed;
            SavedText.Text = $"The update closed the slicer at {when}. Anything you had not saved in it was lost.";
            SavedBar.Visibility = Visibility.Visible;
        }
        catch (Exception e) { Services.Log.Warn("Slicer tab: couldn't read the installer's note", e); }
    }

    /// <summary>ForgeControl is closing: ask the slicer to close, then make sure it has.</summary>
    public void Stop()
    {
        var p = _process;
        _process = null;
        if (p == null || p.HasExited) return;
        try
        {
            if (_host.Child != IntPtr.Zero) SlicerHost.PostMessage(_host.Child, 0x0010 /* WM_CLOSE */, IntPtr.Zero, IntPtr.Zero);
            if (!p.WaitForExit(4000)) p.Kill();
        }
        catch { }
    }
}

/// <summary>A plain child window in the WPF tree for the slicer's window to sit in; keeps that window filling it.</summary>
public class SlicerHost : HwndHost
{
    public IntPtr Container { get; private set; }

    /// <summary>The slicer's window, once it has put itself in the container.</summary>
    public IntPtr Child => Container == IntPtr.Zero ? IntPtr.Zero : GetWindow(Container, 5 /* GW_CHILD */);

    protected override HandleRef BuildWindowCore(HandleRef hwndParent)
    {
        const int WS_CHILD = 0x40000000, WS_VISIBLE = 0x10000000, WS_CLIPCHILDREN = 0x02000000, WS_EX_LAYERED = 0x80000;
        // Layered and fully opaque: the slicer then gets a solid surface of its own. Otherwise Windows blends it onto
        // this window's see-through backdrop (Mica), and everything the slicer draws with plain Windows controls (they
        // leave their pixels "transparent") comes out lighter than its custom-drawn parts: a patchy, washed-out sidebar.
        Container = CreateWindowEx(WS_EX_LAYERED, "static", "", WS_CHILD | WS_VISIBLE | WS_CLIPCHILDREN, 0, 0, 100, 100,
                                   hwndParent.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
        SetLayeredWindowAttributes(Container, 0, 255, 2 /* LWA_ALPHA */);
        return new HandleRef(this, Container);
    }

    protected override void DestroyWindowCore(HandleRef hwnd)
    {
        DestroyWindow(hwnd.Handle);
        Container = IntPtr.Zero;
    }

    Rect _placed = Rect.Empty;

    protected override void OnWindowPositionChanged(Rect rcBoundingBox)
    {
        // WPF calls this on every layout pass of the window (e.g. each printer status update), and the base moves the
        // container even when nothing changed: that makes the slicer erase and redraw its whole window, a visible flash.
        _calls++;
        if (rcBoundingBox == _placed) { LogRate(); return; }
        _placed = rcBoundingBox;
        base.OnWindowPositionChanged(rcBoundingBox);
        FitChild();
    }

    int _calls, _resizes;
    DateTime _since = DateTime.Now;

    public void FitChild()
    {
        var child = Child;
        if (child == IntPtr.Zero || !GetClientRect(Container, out var r)) return;
        // Only when the size really changed: every resize makes the slicer lay out and redraw its whole window,
        // and WPF calls this on many layout passes that don't move anything.
        if (GetWindowRect(child, out var cur) && cur.Right - cur.Left == r.Right - r.Left && cur.Bottom - cur.Top == r.Bottom - r.Top)
        {
            LogRate();
            return;
        }
        _resizes++;
        SetWindowPos(child, IntPtr.Zero, 0, 0, r.Right - r.Left, r.Bottom - r.Top, 0x0004 /* NOZORDER */ | 0x0010 /* NOACTIVATE */);
        LogRate();
    }

    // Prototype diagnostics: how often WPF asks, and how often the slicer really gets resized.
    void LogRate()
    {
        if ((DateTime.Now - _since).TotalSeconds < 30) return;
        Services.Log.Info($"Slicer tab: {_calls} position updates, {_resizes} real resizes in the last {(DateTime.Now - _since).TotalSeconds:0} s");
        _calls = _resizes = 0;
        _since = DateTime.Now;
    }

    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);

    [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr CreateWindowEx(int exStyle, string cls, string name, int style, int x, int y, int w, int h, IntPtr parent, IntPtr menu, IntPtr inst, IntPtr param);
    [DllImport("user32.dll")] static extern bool DestroyWindow(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
    [DllImport("user32.dll")] static extern bool SetLayeredWindowAttributes(IntPtr h, uint key, byte alpha, uint flags);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr h, IntPtr after, int x, int y, int w, int hgt, uint flags);
    [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);

    /// <summary>
    /// A question window of the slicer's on screen (a dialog with a title bar, outside the tab), or zero. Its menus,
    /// tooltips and drop-down lists have no title bar, so they don't count.
    /// </summary>
    public static IntPtr DialogOf(int pid)
    {
        var found = IntPtr.Zero;
        EnumWindows((h, _) =>
        {
            GetWindowThreadProcessId(h, out var owner);
            if (owner != pid || !IsWindowVisible(h)) return true;
            const long WS_CAPTION = 0x00C00000;
            if ((GetWindowLongPtr(h, -16 /* GWL_STYLE */).ToInt64() & WS_CAPTION) != WS_CAPTION) return true;
            found = h;
            return false;
        }, IntPtr.Zero);
        return found;
    }

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc proc, IntPtr l);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll")] static extern IntPtr GetWindowLongPtr(IntPtr h, int index);

    /// <summary>Hands the slicer a file to open (WM_COPYDATA, the way a second copy of the slicer passes it on).</summary>
    public static bool SendOpen(IntPtr slicer, string message)
    {
        if (slicer == IntPtr.Zero) return false;
        var text = Marshal.StringToHGlobalUni(message);
        try
        {
            var data = new COPYDATASTRUCT { dwData = 1, cbData = (message.Length + 1) * 2, lpData = text };
            // Not forever if the slicer is busy: it only queues the file and answers at once.
            return SendMessageTimeout(slicer, 0x004A /* WM_COPYDATA */, IntPtr.Zero, ref data, 0x0002 /* ABORTIFHUNG */, 5000, out _) != IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(text); }
    }

    /// <summary>Hands the slicer a ForgeControl request ("calib\n…"): WM_COPYDATA marked "FORG". It answers at once.</summary>
    public static bool SendForge(IntPtr slicer, string message)
    {
        if (slicer == IntPtr.Zero) return false;
        var text = Marshal.StringToHGlobalUni(message);
        try
        {
            var data = new COPYDATASTRUCT { dwData = ForgeMessage, cbData = (message.Length + 1) * 2, lpData = text };
            return SendMessageTimeout(slicer, 0x004A /* WM_COPYDATA */, IntPtr.Zero, ref data, 0x0002 /* ABORTIFHUNG */, 5000, out _) != IntPtr.Zero;
        }
        finally { Marshal.FreeHGlobal(text); }
    }

    /// <summary>Text the slicer sends the tab (its Print and Save), on the UI thread.</summary>
    public event Action<string>? Message;

    const int ForgeMessage = 0x464F5247;   // "FORG", set by our slicer build (forge_notify)

    protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == 0x004A /* WM_COPYDATA */ && lParam != IntPtr.Zero)
        {
            var data = Marshal.PtrToStructure<COPYDATASTRUCT>(lParam);
            if (data.dwData == ForgeMessage && data.lpData != IntPtr.Zero && data.cbData >= 2)
            {
                var text = Marshal.PtrToStringUni(data.lpData, data.cbData / 2).TrimEnd('\0');
                // Answer at once: the slicer waits for it. The work happens after.
                Dispatcher.BeginInvoke(() => Message?.Invoke(text));
                handled = true;
                return 1;
            }
        }
        return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
    }

    [StructLayout(LayoutKind.Sequential)] struct COPYDATASTRUCT { public IntPtr dwData; public int cbData; public IntPtr lpData; }
    [DllImport("user32.dll", SetLastError = true)]
    static extern IntPtr SendMessageTimeout(IntPtr h, uint msg, IntPtr w, ref COPYDATASTRUCT l, uint flags, uint timeout, out IntPtr result);
}
