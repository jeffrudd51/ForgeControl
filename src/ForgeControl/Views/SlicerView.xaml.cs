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

    /// <summary>The slicer is open and its window title starts with '*' (its project has unsaved changes).</summary>
    public bool HasUnsavedWork
    {
        get
        {
            if (_process is not { HasExited: false } || _host.Child == IntPtr.Zero) return false;
            return UpdateWait.Unsaved(SlicerHost.WindowTitle(_host.Child));
        }
    }
    DispatcherTimer? _waiter;
    DispatcherTimer? _picks;   // keeps SlicerFilaments' file current while the slicer runs

    public SlicerView()
    {
        InitializeComponent();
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
        // A working copy opened from the Library, even when it was saved since (its contents no longer match the project's).
        if (SlicerWatch.ProjectFor(file)?.Local is { } opened && ProjectStore.Load(opened) is { } from) return from;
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


    /// <summary>
    /// Client: the sliced plate goes into the server's Library (a new project the first time, then added plates, with the
    /// slicer project kept up to date so it can be re-sliced there), and the server prints it, so the queue and the
    /// record are all there.
    /// </summary>
    async Task<bool> PrintOnServerAsync(string projectFile, string copy, string sliced, int plate, string name)
    {
        var server = App.Settings.HubName ?? "the server";
        try
        {
            var plates = await Task.Run(() => PlateImporter.Read([sliced]));
            if (plates.Count == 0) throw new InvalidOperationException("The slicer handed over no sliced plate.");
            if (plate > 0 && plates.Count == 1 && plates[0].Name == PlateImporter.NameFromFile(sliced)) plates[0].Name = $"Plate {plate}";
            var status = new Progress<string>(s => Bar.Say(s, progress: 0));
            Bar.Say($"Sending the plate to {server}'s Library…", progress: 0);

            string folder;
            // Opened from the server's Library, or made from here before: the same project.
            if (SlicerWatch.ProjectFor(projectFile)?.Remote is { } opened) _madeRemote[projectFile] = opened;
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
            Log.Info($"Slicer tab: {plates.Count} plate(s) of {name} into {folder} on {server}");
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            var verdict = QuickPrint.ForSlicer(plates[0].GcodePath, plates[0].Filaments, ((App)Application.Current).Printers);
            return await Bar.SendAsync(verdict, What(project, first),
                async (_, _) =>
                {
                    var r = await HubClient.PrintAsync(folder, first, verdict.Printer!.Name, verdict.Moves.Count > 0 ? verdict.Moves : null);
                    lock (HubClient.SentByMe) HubClient.SentByMe[verdict.Printer.Name] = r.RemoteFile;
                },
                async () =>
                {
                    var waiting = (await HubClient.QueueAsync(folder, first, verdict.Printer!.Name, verdict.Moves.Count > 0 ? verdict.Moves : null)).Waiting;
                    App.SyncPendingSoon();
                    return waiting;
                });
        }
        catch (Exception ex)
        {
            Log.Warn("Slicer tab: sending the plate to the server failed", ex);
            Bar.Say($"Couldn't send the plate to {server}: {ex.Message}", error: true);
            return false;
        }
    }

    /// <summary>"Bunny", or "Bunny, plate 2" when the project has several.</summary>
    static string What(ProjectInfo project, int plate) => project.Plates.Count > 1 ? $"{project.Title}, {project.PlateLabel(plate)}" : project.Title;

    /// <summary>Client: slicer files → the server's Library project made from them, so later prints add plates to it.</summary>
    readonly Dictionary<string, string> _madeRemote = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>What the slicer called its untitled project when it was last printed.</summary>
    string? _untitled;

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
        var started = false;
        try { started = await PrintAsync(projectFile, copy, sliced, plate, name); }
        // Only a print that started makes the next click a repeat: one that was stopped (an empty toolhead, say) may be
        // put right and clicked again within seconds.
        finally { _handingOver = false; _handedOverAt = started ? DateTime.Now : DateTime.MinValue; }
    }

    /// <summary>
    /// Print in the slicer: the sliced plate goes into the Library (the project it came from, or a new one), then it
    /// prints on the printer picked in the slicer. Nothing is asked: the click is the go-ahead, and the bar above the
    /// slicer asks for a clear bed before it. When it can't start, that bar says why. True when it started.
    /// </summary>
    async Task<bool> PrintAsync(string projectFile, string copy, string sliced, int plate, string name)
    {
        if (Bar.Busy) return false;
        // Another untitled project than the one printed before (File › New in between): never into that one's place.
        if (projectFile.Length == 0)
        {
            if (_untitled != name) { _made.Remove(""); _madeRemote.Remove(""); }
            _untitled = name;
        }
        // A client prints, queues and records on the server, like everything from the Library tab: the plate goes into the
        // server's Library. (In this PC's own Library, Add to queue went to a queue nothing shows or starts.)
        if (App.Settings.IsClient) return await PrintOnServerAsync(projectFile, copy, sliced, plate, name);
        var root = App.Settings.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            Bar.Say("Print keeps the plate in your Library first, and there's no Library folder yet. Choose one in the Library tab, then click Print again.", error: true);
            return false;
        }
        try
        {
            Bar.Say("Saving the plate in the Library…", progress: 0);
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
                // The copy has what's in the slicer right now, saved there or not: the settings it prints with.
                first = await Task.Run(() => Place(p, plates, copy, plate));
                project = ProjectStore.Load(p.Folder) ?? p;
                project.Folder = p.Folder;
            }
            JustSliced(project, plates.Count == project.Plates.Count ? Enumerable.Range(0, plates.Count) : [first]);
            Log.Info($"Slicer tab: {plates.Count} plate(s) of {name} into {project.FolderName}");
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            ProjectWindow.Refresh(project.Folder);
            var verdict = QuickPrint.ForSlicer(project.PlateGcode(first), project.Plates[first].Filaments, ((App)Application.Current).Printers);
            var moves = verdict.Moves.Count > 0 ? verdict.Moves : null;
            return await Bar.SendAsync(verdict, What(project, first),
                (status, upload) => App.Runs.PrintOneAsync(project, first, verdict.Printer!, status, upload, moves: moves),
                () => Task.FromResult(App.Runs.Enqueue(project, first, verdict.Printer!.Name, moves)));
        }
        catch (Exception ex)
        {
            Log.Warn("Slicer tab: print hand-off failed", ex);
            Bar.Say("Couldn't get the plate ready to print: " + ex.Message, error: true);
            return false;
        }
    }

    /// <summary>
    /// The plates were sliced from the project kept with them, so their gcode is the newer file. (The slicer writes its
    /// copy of the project when you click Print; over a minute after slicing, the plate looked out of date and the print
    /// window opened.)
    /// </summary>
    static void JustSliced(ProjectInfo project, IEnumerable<int> plates)
    {
        foreach (var i in plates)
            try { File.SetLastWriteTimeUtc(project.PlateGcode(i), DateTime.UtcNow); }
            catch (Exception e) { Log.Warn($"Couldn't note when {project.FolderName}'s plate {i + 1} was sliced", e); }
    }

    /// <summary>
    /// Which Library plate a plate from the slicer is, or -1 for a new one: the one with its name; else, when the project
    /// has as many plates as the slicer's, the one with its <paramref name="number"/> (1-based, 0 = not known).
    /// </summary>
    internal static int PlateIndex(ProjectInfo p, string name, int number, int platesInSlicer)
    {
        bool Named(int i) => string.Equals(p.Plates[i].Name, name, StringComparison.OrdinalIgnoreCase);
        var sameCount = number >= 1 && number <= p.Plates.Count && platesInSlicer == p.Plates.Count;
        if (sameCount && Named(number - 1)) return number - 1;
        var named = p.Plates.FindIndex(pl => string.Equals(pl.Name, name, StringComparison.OrdinalIgnoreCase));
        return named >= 0 ? named : sameCount ? number - 1 : -1;
    }

    /// <summary>
    /// Sliced plates into an existing project: a plate of the same name is replaced (its old gcode is kept), others are
    /// added. <paramref name="model"/>: the project file to keep in the project too (when it isn't saved there already).
    /// <paramref name="number"/>: the one plate's number in the slicer. Returns the index of the first plate.
    /// </summary>
    static int Place(ProjectInfo p, List<ImportedPlate> plates, string? model, int number = 0)
    {
        var inSlicer = 0;
        if (model != null)
        {
            try { inSlicer = ProjectConverter.Inspect(model).PlateNames.Count; } catch { }
            var target = ProjectStore.SlicerProjectFile(p) ?? Path.Combine(p.Folder, "model", Path.GetFileName(model));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            ProjectStore.BackupModel(target);
            File.Copy(model, target, true);
        }
        var first = -1;
        foreach (var (ip, i) in plates.Select((x, i) => (x, i)))
        {
            var index = PlateIndex(p, ip.Name, plates.Count == 1 ? number : i + 1, inSlicer);
            if (index >= 0) p = ProjectStore.ReplacePlate(p, index, ip);
            else
            {
                index = p.Plates.Count;
                ProjectStore.AddPlates(p, [ip]);
            }
            if (first < 0) first = index;
        }
        // Every plate in the slicer is sliced now: what the converter couldn't place has been put right.
        if (plates.Count > 0 && p.Plates.Count >= inSlicer && ProjectStore.Load(p.Folder) is { ToFix: not null } now)
        {
            now.Folder = p.Folder;
            now.ToFix = null;
            ProjectStore.Write(now);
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
        Slicers.FitToForgeControl();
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
        // Unsaved work makes the installer wait first (App.UpdateWaitingForSlicer), so by now its title is clean: a
        // question still up is one that loses nothing (the first-run Setup Wizard, a notice). Only unsaved work gets the
        // "anything you had not saved was lost" note.
        var wait = new DispatcherTimer { Interval = TimeSpan.FromSeconds(5) };
        wait.Tick += (_, _) =>
        {
            wait.Stop();
            if (_process != p || p.HasExited) return;
            var dialog = SlicerHost.DialogOf(p.Id);
            var asking = dialog != IntPtr.Zero ? SlicerHost.WindowTitle(dialog) : null;
            var unsaved = HasUnsavedWork;
            Services.Log.Info($"Slicer tab: the slicer didn't close{(asking is { Length: > 0 } ? $" (it was showing \"{asking}\")" : "")}, " +
                $"so it was ended for the installer{(unsaved ? "; it had unsaved work" : "; nothing unsaved was lost")}");
            if (unsaved) try { File.WriteAllText(ClosedForInstallerFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm")); } catch { }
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

    /// <summary>A window's title (the slicer's starts with '*' while its project has unsaved changes).</summary>
    public static string WindowTitle(IntPtr h)
    {
        if (h == IntPtr.Zero) return "";
        var n = GetWindowTextLength(h);
        if (n <= 0) return "";
        var s = new System.Text.StringBuilder(n + 2);
        GetWindowText(h, s, s.Capacity);
        return s.ToString();
    }

    delegate bool EnumProc(IntPtr h, IntPtr l);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr h);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, System.Text.StringBuilder s, int max);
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
