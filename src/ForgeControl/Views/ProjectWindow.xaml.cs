using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// A multi-plate project: every plate with its picture and status. Click a plate to print just that one,
/// or tick several and run them across printers (each free printer takes the next plate).
/// </summary>
public partial class ProjectWindow : Window
{
    public sealed class PlateTile : ObservableObject
    {
        public int Index { get; init; }
        public string Title => $"Plate {Index + 1}";
        public string Name { get; init; } = "";
        public string Sub { get; init; } = "";
        public List<Brush> Dots { get; init; } = new();
        ImageSource? _thumb;
        public ImageSource? Thumb { get => _thumb; set => Set(ref _thumb, value); }
        string _status = "";
        Brush _statusBrush = Colors2.Gray;
        public string Status { get => _status; set => Set(ref _status, value); }
        public Brush StatusBrush { get => _statusBrush; set => Set(ref _statusBrush, value); }
        bool _selected;
        public bool Selected { get => _selected; set => Set(ref _selected, value); }
        public bool Printed { get; set; }
        public bool Busy { get; set; }
        public Visibility AgainVisibility => Printed && !Busy ? Visibility.Visible : Visibility.Collapsed;
    }

    static readonly Dictionary<string, ProjectWindow> OpenWindows = new();

    ProjectInfo _project;
    readonly ObservableCollection<PrinterViewModel> _printers;
    readonly ObservableCollection<PlateTile> _tiles = new();
    readonly HashSet<PrinterViewModel> _chosen = new();
    readonly HashSet<PrinterViewModel> _watched = new();
    RunInfo? _run;
    bool _busy;
    /// <summary>Client: the project's folder name on the server (everything goes through it).</summary>
    string? _remote;
    HubProject? _remoteInfo;
    System.Windows.Threading.DispatcherTimer? _poll;
    static string ServerName => App.Settings.HubName ?? "the server";
    string Key => _remote ?? _project.Folder;
    /// <summary>The run is this PC's to drive (always, on a client: the server runs it).</summary>

    /// <summary>Closes the windows of projects whose folders moved (renumbered), and their print windows.</summary>
    public static void CloseFor(IEnumerable<string> folders)
    {
        var set = folders.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, w) in OpenWindows.ToList()) if (set.Contains(key)) w.Close();
        PrintProjectWindow.CloseFor(set);
    }

    /// <summary>Closes every project window (a client after renumbering on the server: folder names changed there).</summary>
    public static void CloseAll()
    {
        foreach (var w in OpenWindows.Values.ToList()) w.Close();
        PrintProjectWindow.CloseFor(null);
    }

    public static void Open(Window owner, ProjectInfo project, ObservableCollection<PrinterViewModel> printers, string? remote = null)
    {
        var key = remote ?? project.Folder;
        if (OpenWindows.TryGetValue(key, out var w)) { w.Activate(); return; }
        w = new ProjectWindow(project, printers, remote) { Owner = owner };
        OpenWindows[key] = w;
        w.Closed += (_, _) => OpenWindows.Remove(w.Key);
        w.Show();
    }

    ProjectWindow(ProjectInfo project, ObservableCollection<PrinterViewModel> printers, string? remote)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _project = project;
        _printers = printers;
        _remote = remote;
        if (remote != null)
        {
            OpenFolderButton.Visibility = Visibility.Collapsed;
            // The server runs the queue: check on it now and then.
            _poll = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
            _poll.Tick += (_, _) => { if (!_busy) Reload(); };
            _poll.Start();
            Closed += (_, _) => _poll.Stop();
        }
        Plates.ItemsSource = _tiles;
        // Every online printer by default: a busy one joins in when its current print is done.
        foreach (var p in printers.Where(p => p.IsOnline)) _chosen.Add(p);

        App.Runs.Changed += OnRunChanged;
        printers.CollectionChanged += OnPrintersChanged;
        Closed += (_, _) =>
        {
            App.Runs.Changed -= OnRunChanged;
            printers.CollectionChanged -= OnPrintersChanged;
            foreach (var p in _watched) p.Changed -= OnPrinterUpdate;
        };
        if (remote != null) Fill();   // show what the Gallery had at once, then ask the server
        Reload();
        SelectNotPrinted_Click(this, new RoutedEventArgs());
    }

    void OnRunChanged(string folder) { if (folder == _project.Folder) Dispatcher.BeginInvoke(Reload); }
    void OnPrintersChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Reload();

    /// <summary>Per printer: sliced toolhead → the head it prints on (Print with). Every plate of the run on that printer uses it.</summary>
    readonly Dictionary<string, Dictionary<int, int>> _moves = new();
    Dictionary<int, int> MovesFor(PrinterViewModel p) => _moves.TryGetValue(p.Name, out var m) ? m : _moves[p.Name] = new();

    string _printerKey = "";
    void OnPrinterUpdate()
    {
        // Printers report several times a second: only redraw when something we show changed.
        var needed = FilamentCheck.Union(SelectedPlates());
        var key = string.Join("|", _printers.Select(p => p.Name + p.PrintState + p.CanStartPrint + PrintProjectWindow.RowsKey(p, needed, MovesFor(p))));
        if (key == _printerKey) return;
        _printerKey = key;
        RefreshBottom();
    }

    static BitmapImage? Load(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = new MemoryStream(File.ReadAllBytes(path));
            img.DecodePixelWidth = 320;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    static string Dur(double s)
    {
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m";
    }

    /// <summary>A plate was added to the queue from its window.</summary>
    public void RefreshNow() => Reload();

    /// <summary>Re-reads project.json and run.json.</summary>
    void Reload()
    {
        if (_remote != null) { _ = ReloadRemoteAsync(); return; }
        _project = ProjectStore.Load(_project.Folder) ?? _project;
        _run = App.Runs.RunFor(_project.Folder) ?? PlateRuns.Load(_project.Folder);
        // Only the PC that keeps the Gallery runs queues. A queue recorded by another PC (the folder was copied here)
        // is this PC's now: take it over, so its plates can be started.
        if (_run is { Mine: false } && _run.Plates.Any(x => x.Status != "done"))
        {
            Services.Log.Info($"Queue for {_project.Title}: taken over from {_run.Owner} (this PC keeps the Library)");
            _run = App.Runs.TakeOver(_project.Folder) ?? _run;
        }
        Cover.Source ??= Load(_project.CoverPath);
        Fill();
    }

    bool _reloading;
    async Task ReloadRemoteAsync()
    {
        if (_reloading) return;
        _reloading = true;
        try
        {
            var d = await HubClient.DetailAsync(_remote!);
            _remoteInfo = d.Project;
            _project = d.Project.Project;
            _project.Folder = HubClient.CacheFolder(d.Project.Folder);
            _run = d.Run;
            if (Cover.Source == null && await HubClient.CoverAsync(d.Project) is { } cover) Cover.Source = Load(cover);
            Fill();
        }
        catch (Exception e) { if (!_busy) StatusText.Text = $"Couldn't reach {ServerName}: {PlainError.Text(e)}"; }
        finally { _reloading = false; }
    }

    void Fill()
    {
        Title = _project.Title;
        ProjectName.Text = $"#{_project.Number}  {_project.Name}";
        var total = _project.Plates.Sum(p => p.EstimatedSeconds);
        var grams = _project.Plates.Sum(Costing.Grams);
        var spent = _project.History.Sum(h => Costing.Of(h, h.Plate >= 0 && h.Plate < _project.Plates.Count ? _project.Plates[h.Plate] : null));
        ProjectInfo.Text = $"{_project.Plates.Count} plates · {_project.PrintedPlates} printed · about {Dur(total)} in all · {grams:0} g " +
                           $"(about {Costing.Money(grams * Costing.AveragePerGram)} of filament)" +
                           (_project.History.Count > 0 ? $" · {Costing.Money(spent)} spent so far" : "");

        var selected = _tiles.Where(t => t.Selected).Select(t => t.Index).ToHashSet();
        var old = _tiles.ToDictionary(t => t.Index);
        _tiles.Clear();
        for (var i = 0; i < _project.Plates.Count; i++)
        {
            var pl = _project.Plates[i];
            var hist = _project.History.Where(h => h.Plate == i).OrderByDescending(h => h.Date).ToList();
            var rp = _run?.Plates.FirstOrDefault(x => x.Plate == i && x.Status != "done");
            var tile = new PlateTile
            {
                Index = i,
                Name = _project.PlateOwnName(i),
                Sub = $"{Dur(pl.EstimatedSeconds)} · {Costing.Grams(pl):0.#} g · {Costing.Money(Costing.Grams(pl) * Costing.AveragePerGram)}",
                Dots = pl.Filaments.Select(f => (Brush)(Colors2.FromHex(f.Color) ?? Colors2.Gray)).ToList(),
                Printed = hist.Count > 0,
                Busy = rp != null,
                Selected = selected.Contains(i),
                Thumb = old.TryGetValue(i, out var o) ? o.Thumb : null,
            };
            (tile.Status, tile.StatusBrush) =
                rp?.Status == "printing" ? ($"● Printing on {rp.Printer}", Colors2.Green)
                : rp?.Status == "queued" ? ($"Waiting for {rp.For ?? "a free printer"}" + (rp.Moves is { Count: > 0 } mv ? " · " + string.Join(", ", mv.Select(kv => $"T{kv.Key}→T{kv.Value}")) : ""), Colors2.Amber)
                : hist.Count > 0 ? ($"✓ Printed {hist[0].Date:MMM d} on {App.Settings.CurrentPrinterName(hist[0].Printer)}" + (hist[0].Rating is { } stars ? " " + new string('★', stars) : "") + (hist.Count > 1 ? $" ({hist.Count}×)" : ""), Colors2.Blue)
                : ("Not printed yet", (Brush)FindResource("TextFillColorSecondaryBrush"));
            _tiles.Add(tile);
        }
        _ = LoadThumbsAsync();

        // Run status
        if (_run == null || _run.Plates.All(x => x.Status == "done"))
        {
            RunInfo.Text = "";
            RunButtons.Visibility = Visibility.Collapsed;
        }
        else
        {
            var printing = _run.Plates.Where(x => x.Status == "printing").Select(x => $"plate {x.Plate + 1} on {x.Printer}").ToList();
            RunInfo.Text = (printing.Count > 0 ? $"Printing {string.Join(", ", printing)}. " : "")
                         + $"{_run.Queued} waiting.";
            RunButtons.Visibility = Visibility.Visible;
            ClearQueueButton.Visibility = _run.Queued > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        foreach (var p in _watched.Where(p => !_printers.Contains(p)).ToList()) { p.Changed -= OnPrinterUpdate; _watched.Remove(p); }
        foreach (var p in _printers.Where(p => _watched.Add(p))) p.Changed += OnPrinterUpdate;
        _chosen.RemoveWhere(p => !_printers.Contains(p));
        BuildPrinterBoxes();
        _printerKey = "";
        RefreshBottom();
    }

    async Task LoadThumbsAsync()
    {
        foreach (var t in _tiles.ToList())
        {
            if (t.Thumb != null) continue;
            var path = _project.PlateThumbnail(t.Index);
            if (_remote != null)
            {
                var rel = Path.GetRelativePath(_project.Folder, path);
                path = (rel == "cover.png" && _remoteInfo != null ? await HubClient.CoverAsync(_remoteInfo) : await HubClient.PlateThumbAsync(_remote, rel, _remoteInfo?.CoverStamp ?? 0)) ?? "";
            }
            t.Thumb = await Task.Run(() => Load(path));
        }
    }

    void BuildPrinterBoxes()
    {
        PrinterBoxes.Children.Clear();
        foreach (var p in _printers)
        {
            var cb = new CheckBox { Content = p.Name, Margin = new Thickness(0, 0, 16, 0), IsChecked = _chosen.Contains(p), Tag = p };
            cb.Click += (_, _) =>
            {
                if (cb.IsChecked == true) _chosen.Add(p); else _chosen.Remove(p);
                _printerKey = "";
                RefreshBottom();
            };
            PrinterBoxes.Children.Add(cb);
        }
    }

    List<PlateInfo> SelectedPlates() => _tiles.Where(t => t.Selected).Select(t => _project.Plates[t.Index]).ToList();

    /// <summary>Selection summary, per-printer filament check, Start button.</summary>
    void RefreshBottom()
    {
        var sel = _tiles.Where(t => t.Selected).ToList();
        var secs = sel.Sum(t => _project.Plates[t.Index].EstimatedSeconds);
        var printers = _chosen.Where(p => _printers.Contains(p)).ToList();
        SelectionText.Text = sel.Count == 0 ? "Tick plates to print several, or click a plate to print just that one."
            : $"{sel.Count} plate{(sel.Count == 1 ? "" : "s")} selected · about {Dur(secs)} of printing"
              + (printers.Count > 1 ? $" (roughly {Dur(secs / printers.Count)} on {printers.Count} printers)" : "");

        foreach (var cb in PrinterBoxes.Children.OfType<CheckBox>())
        {
            var p = (PrinterViewModel)cb.Tag;
            cb.Content = $"{p.Name}  ({PrintProjectWindow.PrinterState(p).ToLowerInvariant()})";
        }

        // Filament: every printer in the run needs what the selected plates use.
        FilamentSummary.Children.Clear();
        var needed = FilamentCheck.Union(SelectedPlates());
        var mismatches = 0;
        foreach (var p in printers)
        {
            var rows = new StackPanel();
            var canMove = MoveGuard(p);
            var bad = PrintProjectWindow.AddRows(rows, this, p, needed, MovesFor(p), () => { _printerKey = ""; RefreshBottom(); }, canMove: canMove);
            mismatches += bad;
            var line = new TextBlock { Margin = new Thickness(0, 2, 0, 2) };
            line.Inlines.Add(new System.Windows.Documents.Run(p.Name + ":  ") { FontWeight = FontWeights.SemiBold });
            line.Inlines.Add(new System.Windows.Documents.Run(bad == 0 ? "✓ filaments match" : $"⚠ {bad} slot{(bad == 1 ? "" : "s")} differ")
                { Foreground = bad == 0 ? Colors2.Green : Colors2.Amber });
            FilamentSummary.Children.Add(line);
            FilamentSummary.Children.Add(rows);
        }

        var free = printers.Count(p => p.CanStartPrint);
        StartButton.Content = sel.Count == 0 ? "Start" : $"Start {sel.Count} plate{(sel.Count == 1 ? "" : "s")} on {printers.Count} printer{(printers.Count == 1 ? "" : "s")}";
        StartButton.IsEnabled = !_busy && sel.Count > 0 && printers.Count > 0 && BedClear.IsChecked == true;
        if (!_busy)
            StatusText.Text = sel.Count == 0 ? ""
                : printers.Count == 0 ? "Tick at least one printer."
                : BedClear.IsChecked != true ? "Tick \"The beds are clear\" when they are."
                : (free < printers.Count ? $"{printers.Count - free} of the chosen printers is busy: it joins in when you start the next plate there. " : "")
                  + "Longest plates go first. After each plate you'll be asked to clear the bed before the next one starts."
                  + (mismatches > 0 ? " Some slots differ from what the plates were sliced with." : "");
    }

    // ---- actions -----------------------------------------------------------------------------

    void Plate_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: PlateTile t }) return;
        // Printed before: with the settings it printed with (that window links to the plate as it is now, if it changed).
        PrintProjectWindow.Open(this, _project, t.Index, _printers, _remote, again: t.Printed);
    }

    /// <summary>Print again on a plate: the same window as clicking it.</summary>
    void Again_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;   // the plate around it is a button too
        Plate_Click(sender, e);
    }

    void Select_Click(object sender, RoutedEventArgs e) { _printerKey = ""; RefreshBottom(); }
    void Refresh_Click(object sender, RoutedEventArgs e) => RefreshBottom();

    void SelectNotPrinted_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tiles) t.Selected = !t.Printed && !t.Busy;
        _printerKey = "";
        RefreshBottom();
    }

    void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tiles) t.Selected = !t.Busy;
        _printerKey = "";
        RefreshBottom();
    }

    void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in _tiles) t.Selected = false;
        RefreshBottom();
    }

    /// <summary>A head may only take a filament when its nozzle matches the one each selected plate sliced it for.</summary>
    Func<int, int, bool>? MoveGuard(PrinterViewModel p)
    {
        var byTool = new Dictionary<int, List<Nozzle?>>();
        foreach (var t in _tiles.Where(t => t.Selected))
        {
            var gcode = _project.PlateGcode(t.Index);
            if (!File.Exists(gcode)) continue;
            var gn = GcodeNozzles.Read(gcode);
            foreach (var f in _project.Plates[t.Index].Filaments)
            {
                if (!byTool.TryGetValue(f.Tool, out var list)) byTool[f.Tool] = list = new();
                list.Add(gn.ForTool(f.Tool));
            }
        }
        if (byTool.Count == 0) return null;
        return (tool, head) => !byTool.TryGetValue(tool, out var list) ||
            (head >= 0 && head < p.Tools.Count && list.All(n => NozzleSetup.CanMove(n, p.Tools[head].Nozzle)));
    }

    async void Start_Click(object sender, RoutedEventArgs e)
    {
        var plates = _tiles.Where(t => t.Selected).Select(t => t.Index).ToList();
        var printers = _chosen.Where(p => _printers.Contains(p)).ToList();
        if (plates.Count == 0 || printers.Count == 0) return;

        var needed = FilamentCheck.Union(SelectedPlates());
        var bad = printers.Sum(p => PrintProjectWindow.Mismatches(p, needed, MovesFor(p)));
        var moves = printers.Where(p => MovesFor(p).Count > 0).ToDictionary(p => p.Name, p => new Dictionary<int, int>(MovesFor(p)));
        if (bad > 0 && Ask.Show(this, $"{bad} slot{(bad == 1 ? "" : "s")} on the chosen printers don't match what these plates were sliced with.\n\nStart anyway with what's loaded?",
                "Start", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) != MessageBoxResult.Yes) return;

        _busy = true;
        StartButton.IsEnabled = false;
        try
        {
            List<string> log;
            if (_remote != null)
            {
                StatusText.Text = $"{ServerName} is getting the plates ready and sending them (re-slicing first if needed)…";
                if (moves.Count > 0 && !AppVersion.AtLeast(HubClient.LastStatus?.Version, "0.9.11"))
                    throw new InvalidOperationException($"{ServerName} runs an older ForgeControl that can't move filaments to other toolheads (it would print as sliced). Update {ServerName} first.");
                var r = await HubClient.StartPoolAsync(_remote, plates, printers.Select(p => p.Name), moves);
                lock (HubClient.SentByMe) foreach (var s in r.Started) HubClient.SentByMe[s.Printer] = s.RemoteFile;
                log = r.Log;
                App.SyncPendingSoon();
            }
            else log = await App.Runs.StartPoolAsync(_project, plates, printers, new Progress<string>(s => StatusText.Text = s), moves: moves);
            if (log.Any(l => l.Contains(": started ")))
            {
                // Running: back to the printers. (Opening the project again shows the queue.)
                _busy = false;
                if (Application.Current.MainWindow is MainWindow main) main.ShowPrinters();
                Close();
                return;
            }
            StatusText.Text = string.Join("  ", log);
            BedClear.IsChecked = false;
        }
        catch (Exception ex) { StatusText.Text = "Couldn't start: " + PlainError.Text(ex); }
        finally
        {
            _busy = false;
            Reload();
        }
    }

    async void ClearQueue_Click(object sender, RoutedEventArgs e)
    {
        if (_remote != null)
        {
            try { await HubClient.ClearQueueAsync(_remote); App.SyncPendingSoon(); }
            catch (Exception ex) { StatusText.Text = PlainError.Text(ex); }
        }
        else App.Runs.CancelQueued(_project.Folder);
        Reload();
    }

    void AddPlates_Click(object sender, RoutedEventArgs e)
    {
        if (ImportWindow.PickFiles(this) is not { } files) return;
        ImportWindow.Open(this, files, _project, _remote);
    }

    async void Rename_Click(object sender, RoutedEventArgs e)
    {
        var name = Prompt.Ask(this, "Rename", $"Library name for #{_project.Number}:", _project.Name, NameCleaner.Clean(_project.Name));
        if (name == null || name == _project.Name) return;
        if (_remote != null)
        {
            try
            {
                var r = await HubClient.RenameAsync(_remote, name);
                if (OpenWindows.Remove(_remote)) OpenWindows[r.Folder] = this;
                _remote = r.Folder;
                Reload();
                if (Application.Current.MainWindow is MainWindow m) m.RefreshGallery();
            }
            catch (Exception ex) { Ask.Show(this, "Couldn't rename it: " + PlainError.Text(ex), "Rename", MessageBoxButton.OK, MessageBoxImage.Warning); }
            return;
        }
        try
        {
            var old = _project.Folder;
            _project = ProjectStore.Rename(_project, name);
            if (old != _project.Folder && OpenWindows.Remove(old)) OpenWindows[_project.Folder] = this;
            Reload();
            if (Application.Current.MainWindow is MainWindow main) main.RefreshGallery();
        }
        catch (Exception ex) { Ask.Show(this, "Couldn't rename it: " + PlainError.Text(ex), "Rename", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_project.Folder}\"") { UseShellExecute = true });

    /// <summary>Prints…: the project's finished prints, each with stars and a short note.</summary>
    void Prints_Click(object sender, RoutedEventArgs e) => PrintHistoryWindow.Open(this, _project, null, _remote);

    /// <summary>Share picture…: one PNG of its latest print's plate (or the first plate), to copy or save.</summary>
    async void Share_Click(object sender, RoutedEventArgs e)
    {
        var p = _project;
        var last = p.History.OrderByDescending(h => h.Date).FirstOrDefault();
        var plate = last != null && last.Plate >= 0 && last.Plate < p.Plates.Count ? last.Plate : 0;
        byte[]? picture = null;
        try
        {
            if (_remote == null)
            {
                var file = p.Plates.Count > 0 ? p.PlateThumbnail(plate) : "";
                if (File.Exists(file)) picture = await File.ReadAllBytesAsync(file);
            }
            else if (_remoteInfo != null)
            {
                var rel = p.Plates.Count > 0 ? Path.GetRelativePath(p.Folder, p.PlateThumbnail(plate)) : "cover.png";
                var cached = await HubClient.PlateThumbAsync(_remote, rel, _remoteInfo.CoverStamp);
                if (cached != null && File.Exists(cached)) picture = await File.ReadAllBytesAsync(cached);
            }
        }
        catch { }
        SharePictureWindow.Open(this, p, plate, SharePictureWindow.PhotoOf(p, plate), picture);
    }

    /// <summary>After plates were added from the import window.</summary>
    public static void Refresh(string folder)
    {
        if (OpenWindows.TryGetValue(folder, out var w)) w.Reload();
    }
}
