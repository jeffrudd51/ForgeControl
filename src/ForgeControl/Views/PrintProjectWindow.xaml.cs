using System.Collections.ObjectModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// Print one plate of a Gallery project: pick a printer, check each slot holds the filament you want
/// (the material has to match, the color is up to you; a filament can print from another head with the same material), then upload if needed and start. The print is recorded in the
/// project's history when it finishes.
/// </summary>
public partial class PrintProjectWindow : Window
{
    static readonly Dictionary<string, PrintProjectWindow> OpenWindows = new();

    /// <summary>What it prints: the project, or with Print again this plate as it last printed (a copy, never saved).</summary>
    ProjectInfo _project;
    /// <summary>The project as it is in the Library (rename and export work on this one).</summary>
    ProjectInfo _library;
    /// <summary>Print again: what this plate last printed with, when it's kept; null = the plate as it is now.</summary>
    readonly PrintedSettings? _last;
    readonly int _plateIndex;
    readonly ObservableCollection<PrinterViewModel> _printers;
    readonly HashSet<PrinterViewModel> _watched = new();
    PrinterViewModel? _printer;
    PlateInfo? _plate;
    bool _busy, _started;
    int _mismatches;

    /// <summary>Client: the project's folder name on the server (everything is asked of the server). Null = this PC's own Gallery.</summary>
    string? _remote;

    static string ServerName => App.Settings.HubName ?? "the server";

    /// <summary>Closes print windows of these project folders (null: all), after they were renumbered.</summary>
    public static void CloseFor(ISet<string>? folders)
    {
        foreach (var (key, w) in OpenWindows.ToList())
            if (folders == null || folders.Contains(key[..key.LastIndexOf('|')])) { if (!w._busy) w.Close(); }
    }

    /// <param name="again">Print again: with the settings it last printed with; you pick the printer and the toolheads.</param>
    public static void Open(Window owner, ProjectInfo project, int plate, ObservableCollection<PrinterViewModel> printers, string? remote = null, bool again = false)
    {
        var key = $"{remote ?? project.Folder}|{plate}";
        if (OpenWindows.TryGetValue(key, out var w))
        {
            if (w._again == again || w._busy) { w.Activate(); return; }
            w.Close();
        }
        w = new PrintProjectWindow(project, plate, printers, remote, again) { Owner = owner };
        OpenWindows[key] = w;
        w.Closed += (_, _) => OpenWindows.Remove(key);
        w.Show();
    }

    readonly bool _again;

    internal PrintProjectWindow(ProjectInfo project, int plate, ObservableCollection<PrinterViewModel> printers, string? remote, bool again)
    {
        _again = again;
        _library = project;
        if (again) project = ProjectStore.AsPrinted(project, plate, remote != null);
        if (project.IsAsPrinted) _last = project.Plates[plate].LastPrint;
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _remote = remote;
        if (remote != null)
        {
            // On a client the project lives on the server: no folder to open here.
            OpenFolderButton.Visibility = Visibility.Collapsed;
        }
        AddProjectButton.Content = $"Add {SlicerProfiles.SlicerName} project…";
        _project = project;
        _plateIndex = plate;
        _printers = printers;
        _plate = plate < project.Plates.Count ? project.Plates[plate] : null;
        FillProcesses();
        LoadFineDetailPref();
        var multi = project.Plates.Count > 1;
        ExportButton.Content = multi ? "Export plate…" : "Export…";
        Title = TitleText();
        ShowAgainNote();

        ProjectName.Text = multi ? project.PlateLabel(plate) : $"#{project.Number}  {project.Title}";
        var pic = project.PlateThumbnail(plate);
        void ShowPicture(string file)
        {
            try
            {
                var img = new BitmapImage();
                img.BeginInit();
                img.CacheOption = BitmapCacheOption.OnLoad;
                img.StreamSource = new MemoryStream(File.ReadAllBytes(file));
                img.EndInit();
                Cover.Source = img;
            }
            catch { }
        }
        if (remote == null) { if (File.Exists(pic)) ShowPicture(pic); }
        else
        {
            // A client: the picture comes from the server (cached here), fetched if this PC hasn't got it yet.
            var rel = System.IO.Path.GetRelativePath(project.Folder, pic);
            Loaded += async (_, _) =>
            {
                var file = rel == "cover.png" ? (File.Exists(pic) ? pic : null) : await HubClient.PlateThumbAsync(remote, rel);
                if (file != null) ShowPicture(file);
            };
        }
        var history = project.History.Where(h => h.Plate == plate).OrderByDescending(h => h.Date).ToList();
        ProjectHistory.Text = (multi ? $"#{project.Number} {project.Name}  ·  " : "") + (history.Count == 0 ? "Not printed yet" :
            $"Printed {(history.Count == 1 ? "once" : $"{history.Count} times")} · last {history[0].Date:ddd MMM d} on {App.Settings.CurrentPrinterName(history[0].Printer)}" +
            (history[0].Rating is { } stars ? " " + new string('★', stars) : "") +
            $" · {Costing.Money(history.Sum(h => Costing.Of(h, _plate)))} of filament so far");
        ShowPlate();

        BuildPrinterChoices();
        printers.CollectionChanged += OnPrintersChanged;
        Closed += (_, _) =>
        {
            printers.CollectionChanged -= OnPrintersChanged;
            foreach (var p in _watched) p.Changed -= Refresh;
        };
        Refresh();
        // A client: costs use the server's spool prices once they've arrived.
        if (App.Settings.IsClient) Loaded += async (_, _) => { await Costing.EnsureAsync(); _checklistKey = ""; ShowPlate(); Refresh(); };
    }

    string TitleText() => (_project.Plates.Count > 1 ? $"Print plate {_plateIndex + 1}{(_again ? " again" : "")}" : _again ? "Print again" : "Print") + $" · {_project.Title}";

    /// <summary>"Same settings as its print on Dec 10", and the way to the plate as it is now when that's another one.</summary>
    void ShowAgainNote()
    {
        if (_last is not { } last) return;
        AgainNote.Visibility = Visibility.Visible;
        AgainNote.Inlines.Add(new System.Windows.Documents.Run($"Same settings as its print on {last.Date:ddd MMM d}. Pick any printer below."));
        if (last.Process.Length > 0 && _process != last.Process)
            AgainNote.Inlines.Add(new System.Windows.Documents.Run($" It used the print profile {last.Process}, which you don't have any more: pick one below.") { Foreground = Colors2.Amber });
        var changed = !string.Equals(last.Gcode, _library.Plates[_plateIndex].Gcode, StringComparison.OrdinalIgnoreCase)
                      || (_remote == null && Reslicer.SavedSince(_library, _plateIndex) != null);
        if (!changed) return;
        AgainNote.Inlines.Add(new System.Windows.Documents.Run(" It was changed since: "));
        var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("print the changed version"));
        link.Click += (_, _) => Open(Owner ?? Application.Current.MainWindow!, _library, _plateIndex, _printers, _remote);
        AgainNote.Inlines.Add(link);
    }

    /// <summary>Another printer: its own picks. The one it last printed on starts with the toolheads it used then.</summary>
    void StartMoves(PrinterViewModel p)
    {
        _moves.Clear();
        _movesFor = p;
        if (_last is { Moves: { } then } last && App.Settings.CurrentPrinterName(last.Printer) == p.Name)
            foreach (var (t, h) in then) _moves[t] = h;
    }

    string? LocalGcode => _plate == null ? null : _project.PlateGcode(_plateIndex);

    void ShowPlate()
    {
        if (_plate == null) { ProjectInfo.Text = "This plate has no gcode saved."; return; }
        var est = TimeSpan.FromSeconds(_plate.EstimatedSeconds);
        PrintFacts.Text = string.Join(", ", new[]
        {
            _plate.EstimatedSeconds > 0 ? (est.TotalHours >= 1 ? $"{(int)est.TotalHours} h {est.Minutes} min" : $"{Math.Max(1, est.Minutes)} min") : null,
            Costing.Grams(_plate) is var g && g > 0 ? $"{g:0} g" : null,
        }.Where(s => s != null));
        PrintFacts.Visibility = PrintFacts.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        ProjectInfo.Text = string.Join(", ", new[]
        {
            _plate.LayerHeight > 0 ? $"{_plate.LayerHeight:0.##} mm layers" : null,
            System.IO.Path.GetFileName(_plate.Gcode),
        }.Where(s => s != null));
        if (_printer is { IsKobra: true })
            ProjectInfo.Text += PlateImporter.ForeignWarning(_plate.PrinterModel, kobra: true, _printer.KobraModel);
        else if (_plate.PrinterModel.Length > 0 && !_plate.PrinterModel.Contains("U1", StringComparison.OrdinalIgnoreCase))
            ProjectInfo.Text += $"\n⚠ Sliced for a {_plate.PrinterModel}, not a Snapmaker U1.";
    }

    void Plate_Changed(object sender, SelectionChangedEventArgs e) { }

    // ---- printers --------------------------------------------------------------------------

    void OnPrintersChanged(object? s, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    {
        if (_printer != null && !_printers.Contains(_printer)) _printer = null;
        BuildPrinterChoices();
        Refresh();
    }

    void BuildPrinterChoices()
    {
        foreach (var p in _watched.Where(p => !_printers.Contains(p)).ToList()) { p.Changed -= Refresh; _watched.Remove(p); }
        foreach (var p in _printers.Where(p => _watched.Add(p))) p.Changed += Refresh;

        PrinterChoices.Children.Clear();
        PrinterChoices.Columns = Math.Clamp(_printers.Count, 1, 4);
        foreach (var p in _printers)
        {
            var rb = new RadioButton { Style = (Style)FindResource("PrinterChoice"), GroupName = "Printer", Tag = p, IsChecked = p == _printer };
            System.Windows.Automation.AutomationProperties.SetName(rb, p.Name);
            rb.Content = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = p.Name, FontWeight = FontWeights.SemiBold, FontSize = 17, TextTrimming = TextTrimming.CharacterEllipsis },
                    // No color of its own: it goes dark with the rest when this printer is the one picked.
                    new TextBlock { FontSize = 14, Opacity = 0.8, TextTrimming = TextTrimming.CharacterEllipsis },
                }
            };
            rb.Checked += (_, _) => { _printer = p; _checklistKey = ""; Refresh(); };
            PrinterChoices.Children.Add(rb);
        }
        if (_printers.Count == 0)
            PrinterChoices.Children.Add(new TextBlock { Text = "No printers set up. Add one in ⚙ Settings → Printers." });
    }

    public static string PrinterState(PrinterViewModel p) =>
        !p.IsOnline ? "Offline"
        : p.PrintState is "printing" ? $"Busy: printing {p.Progress:P0}"
        : p.PrintState is "paused" ? "Busy: paused"
        : p.AceMoving ? "Busy: MultiACE is moving filament"
        : p.BedDrying ? "Busy: drying a spool on its bed"
        : "Ready";

    // ---- live refresh ------------------------------------------------------------------------

    void Refresh()
    {
        foreach (var rb in PrinterChoices.Children.OfType<RadioButton>())
        {
            var p = (PrinterViewModel)rb.Tag;
            ((TextBlock)((StackPanel)rb.Content).Children[1]).Text = PrinterState(p);
            rb.IsEnabled = true;   // a busy printer can still take plates in its queue
        }

        if (_printer != _shownFor) { _shownFor = _printer; ShowPlate(); }
        DoneText.Text = _plate is { EstimatedSeconds: > 0 } plate && _printer is { CanStartPrint: true }
            ? $"Start now and it's done {StartLater.Say(DateTime.Now.AddSeconds(plate.EstimatedSeconds), DateTime.Now)}" : "";
        DoneText.Visibility = DoneText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        FilamentSection.Visibility = _printer != null ? Visibility.Visible : Visibility.Collapsed;
        KobraNote.Visibility = _printer?.IsKobra == true ? Visibility.Visible : Visibility.Collapsed;
        // Unload or eject when it finishes: only a printer whose MultiACE can eject.
        AfterRow.Visibility = _printer is { CanEject: true } ? Visibility.Visible : Visibility.Collapsed;
        UpdatePrintOptions(_printer);
        // The rows first: they settle the picks (a 5th+ colour goes on a free head), which the plan then shows.
        if (_printer != null)
        {
            if (_movesFor != _printer) StartMoves(_printer);
            UpdateFineDetail(_printer);
            BuildChecklist(_printer);
            UpdatePlan(_printer);
        }
        else FineDetailRow.Visibility = Visibility.Collapsed;

        var gcodeOk = _remote != null || (LocalGcode != null && File.Exists(LocalGcode));
        var planOk = _plan is { Problem: null } && !_updatingPlate;
        PrintButton.IsEnabled = !_busy && !_started && gcodeOk && planOk && _printer is { CanStartPrint: true } && BedClear.IsChecked == true;
        QueueButton.IsEnabled = !_busy && !_started && gcodeOk && planOk && _printer != null;
        LaterButton.IsEnabled = QueueButton.IsEnabled && _printer!.CanStartPrint;
        MultiAceSendButton.Visibility = _printer is { Features.MultiAce: true, Ace: not null } ? Visibility.Visible : Visibility.Collapsed;
        MultiAceSendButton.IsEnabled = !_busy && !_started && gcodeOk && planOk && _printer is { Features.MultiAce: true, Ace: not null, IsOnline: true };
        if (!_busy && !_started)
        {
            StatusText.Text = !gcodeOk ? "The gcode file is missing from this project's folder."
                : _printer == null ? "Choose a printer."
                : !_printer.CanStartPrint ? $"{_printer.Name} can't start a print right now ({PrinterState(_printer).ToLowerInvariant()}). Add to queue: it waits until you clear the bed."
                : !planOk ? _plan?.Problem ?? ""
                : BedClear.IsChecked != true ? "Tick \"The bed is clear\" when it is."
                : _mismatches > 0 ? $"{_mismatches} slot{(_mismatches == 1 ? "" : "s")} don't match what this print was made with. You can still print."
                : ShortSpools(_printer, Needed(), _moves) is { Count: > 0 } sh
                    ? $"{string.Join(", ", sh.Keys.Order().Select(h => $"T{h}"))} may run out before the print ends. You can still print."
                // Only as sliced: another print profile changes both things it looks at.
                : _plan?.Action != ReslicePlan.Mode.Reslice && PrintAdvice.For(LocalGcode) is { Count: > 0 } advice
                    ? $"Ready to print. Note: {string.Join("; ", advice)}."
                : "Ready to print.";
            StatusText.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        }
    }

    string _checklistKey = "";
    PrinterViewModel? _shownFor;

    /// <summary>The plate's filaments: the toolheads it prints on and the material each needs.</summary>
    List<FilamentInfo> Needed() => (_plate?.Filaments ?? new()).OrderBy(f => f.Tool).Select(f => new FilamentInfo
        { Tool = f.Tool, Color = f.Color, WeightG = f.WeightG, Type = f.Type, Name = SlicerProfiles.Pretty(f.Name) }).ToList();

    /// <summary>Sliced toolhead → the head it prints on this time (only the ones moved). Cleared when the printer changes.</summary>
    readonly Dictionary<int, int> _moves = new();
    PrinterViewModel? _movesFor;

    void BuildChecklist(PrinterViewModel p)
    {
        if (_movesFor != p) StartMoves(p);
        var filaments = Needed();
        var key = p.Name + "|" + RowsKey(p, filaments, _moves);
        // Printers report several times a second: only rebuild when what's loaded (or picked) actually changes.
        if (key == _checklistKey) return;
        _checklistKey = key;
        FilamentRows.Children.Clear();
        if (filaments.Count == 0)
        {
            _mismatches = 0;
            FilamentRows.Children.Add(new TextBlock { Text = "No filament details were saved with this plate.", Style = (Style)FindResource("Caption") });
            return;
        }
        GcodeNozzles? gn = LocalGcode is { Length: > 0 } lg && File.Exists(lg) ? GcodeNozzles.Read(lg) : null;
        var fineVisible = FineDetailRow.Visibility == Visibility.Visible;
        bool Forced(int t, int h) => fineVisible && _fineHead == h && _fineTools.Contains(t);
        bool Can(int t, int h) => gn == null || gn.CanMove(t, p, h) || Forced(t, h);
        _mismatches = AddRows(FilamentRows, this, p, filaments, _moves, () => { _checklistKey = ""; Refresh(); }, total: true,
                              canMove: gn == null ? null : (t, h) => Can(t, h), forcedMove: Forced);
    }

    internal static int HeadCount(PrinterViewModel p) => p.Tools.Count > 0 ? p.Tools.Count : 4;

    internal static FilamentInfo On(FilamentInfo f, int head) => new() { Tool = head, Color = f.Color, WeightG = f.WeightG, Type = f.Type, Name = f.Name };

    /// <summary>How many of these filaments don't match what's loaded, with the picks applied.</summary>
    public static int Mismatches(PrinterViewModel p, List<FilamentInfo> needed, Dictionary<int, int> moves) =>
        needed.Count(f => !FilamentCheck.Compare(p, On(f, moves.TryGetValue(f.Tool, out var h) ? h : f.Tool)).Ok);

    /// <summary>What the rows show (loaded per head, and the picks): rebuild only when it changes.</summary>
    public static string RowsKey(PrinterViewModel p, List<FilamentInfo> needed, Dictionary<int, int> moves) =>
        string.Join("|", Enumerable.Range(0, HeadCount(p)).Select(h => FilamentCheck.LoadedFor(p, h))) + "|" +
        string.Join(",", needed.Select(f => f.Tool + f.Type)) + "|" + string.Join(",", moves.Select(kv => $"{kv.Key}>{kv.Value}")) + "|" +
        string.Join(",", Enumerable.Range(0, HeadCount(p)).Select(h => PrinterViewModel.GramsLeft(p.SpoolFor(h)) is { } g ? $"{g:0}" : "")) + "|" +
        string.Join(",", Enumerable.Range(0, HeadCount(p)).Select(h => h < p.Tools.Count ? p.Tools[h].NozzleText : ""));

    /// <summary>
    /// Heads whose spool (MultiACE's estimate) may not last these filaments: less than they need, or too close to call
    /// (estimates drift: a spool can run out with a couple of hundred grams still on the books). head → (needed, left).
    /// </summary>
    public static Dictionary<int, (double Need, double Left)> ShortSpools(PrinterViewModel p, List<FilamentInfo> needed, Dictionary<int, int> moves)
    {
        var shortOn = new Dictionary<int, (double, double)>();
        foreach (var g in needed.GroupBy(f => moves.TryGetValue(f.Tool, out var h) ? h : f.Tool))
            if (g.Key < HeadCount(p) && PrinterViewModel.GramsLeft(p.SpoolFor(g.Key)) is { } left && g.Sum(f => f.WeightG) is var need && Tight(need, left))
                shortOn[g.Key] = (need, left);
        return shortOn;
    }

    /// <summary>Too close to trust: under 15% (and at least 30 g) to spare on the spool's estimate.</summary>
    public static bool Tight(double need, double left) => need > 0 && need > left - Math.Max(30, need * 0.15);

    /// <summary>"About 120 g left on this spool, and it needs 180 g" / "only about 40 g to spare".</summary>
    public static string ShortText(double need, double left, string what = "it needs") =>
        need > left ? $"About {left:0} g left on this spool, and {what} {need:0} g"
                    : $"About {left:0} g left on this spool and {what} {need:0} g: only about {left - need:0} g to spare, and the estimate can be off";

    /// <summary>
    /// The slicer numbers tools by filament: T4… (a 5th+ color) has no head of its own. It goes on a free head with that
    /// material and nozzle. Only a printer with MultiACE (the U1) maps extra colors onto spare heads.
    /// </summary>
    internal static void MoveExtras(PrinterViewModel p, List<FilamentInfo> needed, Dictionary<int, int> moves, Func<int, int, bool>? canMove = null)
    {
        if (!p.Features.MultiAce) return;
        var heads = HeadCount(p);
        bool Taken(FilamentInfo f, int h) => needed.Any(o => o != f && (moves.TryGetValue(o.Tool, out var to) ? to : o.Tool) == h);
        foreach (var f in needed.Where(f => f.Tool >= heads && !moves.ContainsKey(f.Tool)))
            if (Enumerable.Range(0, heads).Where(h => !Taken(f, h) && (canMove?.Invoke(f.Tool, h) ?? true) && FilamentCheck.Compare(p, On(f, h)).Ok).Cast<int?>().FirstOrDefault() is { } free)
                moves[f.Tool] = free;
    }

    /// <summary>
    /// One row per filament the plate(s) need on this printer, each with a "Print with" list of the other heads holding the
    /// same material (sliced tool → head goes into <paramref name="moves"/>). Returns how many don't match.
    /// Used by this window (one plate) and the project window (the plates of a run, per printer).
    /// </summary>
    public static int AddRows(Panel target, FrameworkElement res, PrinterViewModel p, List<FilamentInfo> needed, Dictionary<int, int> moves, Action changed,
                              bool total = false, Func<int, int, bool>? canMove = null, Func<int, int, bool>? forcedMove = null)
    {
        var heads = HeadCount(p);
        int Target(FilamentInfo f) => moves.TryGetValue(f.Tool, out var h) ? h : f.Tool;
        bool Taken(FilamentInfo f, int h) => needed.Any(o => o != f && Target(o) == h);
        bool NozzleOk(int tool, int head) => canMove?.Invoke(tool, head) ?? true;
        // A move that no longer makes sense (that head's material or nozzle changed, or another filament took it) is dropped.
        foreach (var (t, h) in moves.ToList())
            if (needed.FirstOrDefault(f => f.Tool == t) is not { } f || h >= heads || Taken(f, h) || !NozzleOk(t, h)
                || (forcedMove?.Invoke(t, h) != true && !FilamentCheck.Compare(p, On(f, h)).Ok))
                moves.Remove(t);
        MoveExtras(p, needed, moves, canMove);
        var bad = 0;
        var shortOn = ShortSpools(p, needed, moves);
        foreach (var f in needed)
        {
            var to = Target(f);
            // If the spool runs out mid-print: what takes over (another head with the same filament, or a backup slot).
            var backup = to < heads ? p.RunoutBackup(to) : null;
            var spoolNote = shortOn.TryGetValue(to, out var s)
                ? "⚠ " + ShortText(s.Need, s.Left, needed.Count(o => Target(o) == to) > 1 ? "this head's filaments need" : "it needs") +
                  (backup != null ? $". {backup} takes over if it runs out." : ", and nothing takes over if it runs out.")
                : null;
            var backupNote = spoolNote == null && to < heads && !FilamentCheck.LoadedFor(p, to).Empty
                ? backup != null ? $"If it runs out: {backup} takes over (same filament)." : "If it runs out: no backup, the print pauses."
                : null;
            var m = FilamentCheck.Compare(p, On(f, to));
            if (to >= heads) m = m with { Ok = false, Verdict = $"✗ No toolhead with {f.Type} free for it", VerdictBrush = Colors2.Red };
            if (!m.Ok) bad++;
            // Heads with the same material, not printing another of these filaments.
            var forced = forcedMove?.Invoke(f.Tool, to) == true;
            var options = forced
                ? new List<(int Head, LoadedFilament Loaded)> { (to, to < heads ? FilamentCheck.LoadedFor(p, to) : new LoadedFilament(-1, to, true, "", "Empty", null)) }
                : Enumerable.Range(0, heads)
                    .Where(h => h == to || (!Taken(f, h) && NozzleOk(f.Tool, h) && FilamentCheck.Compare(p, On(f, h)).Ok))
                    .Select(h => (Head: h, Loaded: FilamentCheck.LoadedFor(p, h))).ToList();
            var picker = options.Count > 1 || (f.Tool >= heads && options.Count > 0) ? HeadPicker(res, f, to, options, moves, changed) : null;
            var row = ChecklistRow(res, p, m, picker,
                to != f.Tool ? $"sliced as T{f.Tool}" : null, to >= heads ? $"T{f.Tool}" : null,
                to < heads ? PrinterViewModel.GramsLeft(p.SpoolFor(to)) : null, spoolNote, backupNote);
            if (to < heads && m.Ok && CalibrationNote(res, p, to) is { } calib && row.Child is Grid g && g.Children.OfType<StackPanel>().ElementAtOrDefault(1) is { } mid)
                mid.Children.Add(calib);
            target.Children.Add(row);
        }
        if (total && needed.Sum(f => f.WeightG) is var grams && grams > 0)
        {
            // From the spools these heads print from (their prices, or the default per kg): follows the Print with picks.
            var cost = needed.Sum(f => f.WeightG * (Target(f) < heads ? Costing.PerGramFor(p, Target(f)) : Costing.DefaultPerGram));
            var line = new TextBlock { Margin = new Thickness(0, 8, 0, 0), FontSize = 15 };
            line.Inlines.Add(new System.Windows.Documents.Run("Total for this print: ") { Foreground = (Brush)res.FindResource("TextFillColorSecondaryBrush") });
            line.Inlines.Add(new System.Windows.Documents.Run(Costing.Money(cost)) { FontWeight = FontWeights.SemiBold });
            line.Inlines.Add(new System.Windows.Documents.Run($" of filament, {grams:0.#} g") { Foreground = (Brush)res.FindResource("TextFillColorSecondaryBrush") });
            target.Children.Add(line);
        }
        return bad;
    }

    /// <summary>
    /// "Not calibrated yet (2 of 5 steps) · Calibrate it": when the preset for the spool on that head isn't fully
    /// calibrated. Only a note: it prints either way.
    /// </summary>
    static FrameworkElement? CalibrationNote(FrameworkElement res, PrinterViewModel p, int head)
    {
        try
        {
            if (!p.Features.Calibration) return null;
            var loaded = FilamentCheck.LoadedFor(p, head);
            if (loaded.Empty || FilamentPicks.PresetFor(loaded) is not { } preset) return null;
            System.Text.Json.Nodes.JsonObject? flat = null;
            try { flat = SlicerProfiles.Flatten("filament", preset); }
            catch (Exception e) { Log.Warn($"Print check: couldn't read the filament preset {preset}", e); }
            var n = CalibrationStatus.Done(preset, flat).Count(s => !CalibrationWizard.Optional(s));
            if (n >= CalibrationStatus.Required) return null;
            var text = new TextBlock { Style = (Style)res.FindResource("Caption"), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap };
            text.Inlines.Add(new System.Windows.Documents.Run(n == 0 ? $"{SlicerProfiles.Pretty(preset)} isn't calibrated yet. "
                                                                     : $"{SlicerProfiles.Pretty(preset)} is partly calibrated ({n} of {CalibrationStatus.Required} steps). "));
            var link = new System.Windows.Documents.Hyperlink(new System.Windows.Documents.Run("Calibrate it"));
            link.Click += (_, _) => CalibrationWizardPane.Open(p, head);
            text.Inlines.Add(link);
            return text;
        }
        catch (Exception e) { Log.Warn($"{p.Name} T{head}: calibration note", e); return null; }
    }

    /// <summary>"Print with: T3 · slot 4 · Biqu PLA ●": the heads holding the same material.</summary>
    static FrameworkElement HeadPicker(FrameworkElement res, FilamentInfo f, int current, List<(int Head, LoadedFilament Loaded)> options,
                                       Dictionary<int, int> moves, Action changed)
    {
        var combo = new ComboBox { Width = 400, HorizontalAlignment = HorizontalAlignment.Left, MaxDropDownHeight = 240,
            ToolTip = "Print this filament from another toolhead with the same material. Whichever head it prints from, if that spool is a different " +
                      "filament (Silk instead of Basic), the plate is re-sliced with your slicer preset for it." };
        var sliced = FilamentPicks.OfPreset(f.Name, f.Type);
        System.Windows.Automation.AutomationProperties.SetName(combo, $"Toolhead for T{f.Tool}");
        foreach (var (h, l) in options)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Tag = h };
            sp.Children.Add(new Spool { Width = 22, Height = 22, Color = l.Color, IsEmpty = l.Empty, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center });
            var own = !l.Empty && !sliced.SameAs(FilamentPicks.Of(l));
            sp.Children.Add(new TextBlock { Text = $"T{h}" + (l.Ace < 0 ? "" : $", slot {l.Slot + 1}") + $", {l.Text}" +
                                                   (own ? "  (its own settings)" : h == f.Tool ? "  (as sliced)" : ""), VerticalAlignment = VerticalAlignment.Center });
            var item = new ComboBoxItem { Content = sp, Tag = h };
            combo.Items.Add(item);
            if (h == current) combo.SelectedItem = item;
        }
        combo.SelectionChanged += (_, _) =>
        {
            if (combo.SelectedItem is not ComboBoxItem { Tag: int h }) return;
            if (h == f.Tool) moves.Remove(f.Tool); else moves[f.Tool] = h;
            combo.Dispatcher.BeginInvoke(changed);
        };
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        row.Children.Add(new TextBlock { Text = "Print with", Width = 70, Style = (Style)res.FindResource("Caption"), VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(combo);
        return row;
    }

    /// <summary>One "T0 · ACE slot 1 · needs … · loaded … · ✓/⚠" row, with the Print with list when there's a choice.</summary>
    public static Border ChecklistRow(FrameworkElement res, PrinterViewModel p, FilamentMatch m, FrameworkElement? picker = null, string? note = null, string? noHead = null,
                                      double? gramsLeft = null, string? spoolNote = null, string? backupNote = null)
    {
        var f = m.Needed;
        var dim = (Brush)res.FindResource("TextFillColorSecondaryBrush");
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(210) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(74) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());

        // The color as sliced, by the name anyone would give it.
        var label = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        var color = Colors2.FromHex(f.Color);
        label.Children.Add(new Border { Width = 24, Height = 24, Background = color ?? Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = (Brush)res.FindResource("ControlStrongStrokeColorDefaultBrush"),
                                        Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center });
        var cost = f.WeightG > 0 && noHead == null ? $", {Costing.Money(f.WeightG * Costing.PerGramFor(p, f.Tool))}" : "";
        var words = new Grid { VerticalAlignment = VerticalAlignment.Center };
        words.RowDefinitions.Add(new RowDefinition()); words.RowDefinitions.Add(new RowDefinition());
        words.Children.Add(new TextBlock { Text = ColorNames.Of(color?.Color) is { Length: > 0 } called ? called : f.Label, FontWeight = FontWeights.SemiBold, FontSize = 16 });
        var amount = new TextBlock { Text = $"{f.WeightG:0.#} g{cost}", Style = (Style)res.FindResource("Caption") };
        Grid.SetRow(amount, 1);
        words.Children.Add(amount);
        label.Children.Add(words);
        label.ToolTip = f.Label;
        grid.Children.Add(label);

        var with = new TextBlock { Text = "prints with", FontSize = 14, Foreground = dim, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 18, 0) };
        Grid.SetColumn(with, 1);
        grid.Children.Add(with);
        var spool = new Spool { Width = 54, Height = 54, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center, IsEmpty = noHead != null || m.Loaded.Empty,
                                Color = m.Loaded.Color, Left = f.Tool >= 0 && f.Tool < p.Tools.Count ? p.Tools[f.Tool].FilamentLeft : 1 };
        Grid.SetColumn(spool, 2);
        grid.Children.Add(spool);

        var mid = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var where = noHead != null ? $"{noHead}: no such toolhead" : m.Loaded.Ace < 0 ? $"T{f.Tool}, loaded by hand"
            : p.IsKobra ? $"ACE {m.Loaded.Ace + 1}, slot {m.Loaded.Slot + 1}" : $"T{f.Tool}, slot {m.Loaded.Slot + 1}";
        mid.Children.Add(new TextBlock { Text = where + (note != null ? $" ({note})" : ""), FontSize = 16, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        if (noHead == null) mid.Children.Add(new TextBlock { Text = m.Loaded.Text + (gramsLeft is { } g && !m.Loaded.Empty ? $", {g:0} g left" : ""), FontSize = 15, Foreground = dim, TextTrimming = TextTrimming.CharacterEllipsis });
        if (!m.Ok) mid.Children.Add(new TextBlock { Text = m.Verdict, Foreground = m.VerdictBrush, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        if (spoolNote != null)
            mid.Children.Add(new TextBlock { Text = spoolNote, Foreground = Colors2.Amber, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
        else if (backupNote != null)
            mid.Children.Add(new TextBlock { Text = backupNote, Style = (Style)res.FindResource("Caption"), Margin = new Thickness(0, 2, 0, 0), TextWrapping = TextWrapping.Wrap });
        if (picker != null) mid.Children.Add(picker);
        Grid.SetColumn(mid, 3);
        grid.Children.Add(mid);

        if (m.Loaded.Ace < 0) mid.ToolTip = "No ACE on this printer: load it, and set the filament, on the printer's screen.";

        return new Border
        {
            Child = grid,
            Padding = new Thickness(0, 11, 0, 11),
            BorderThickness = new Thickness(0, 1, 0, 0),
            BorderBrush = (Brush)res.FindResource("CardStrokeColorDefaultBrush"),
        };
    }

    void BedClear_Click(object sender, RoutedEventArgs e) => Refresh();

    // ---- how it gets to the printer: as sliced, re-sliced for this printer's profile, or Z shifted ----

    // ---- print profile ------------------------------------------------------------------------

    /// <summary>The print profile picked for this print; null = the one it was sliced with.</summary>
    string? _process;
    bool _fillingProcesses;

    /// <summary>
    /// The Print profile list: the profile the plate was sliced with first, then your own U1 print profiles. Picking
    /// another re-slices the plate with it for this print (the Library keeps the plate as it was).
    /// </summary>
    void FillProcesses()
    {
        var sliced = "";
        try { if (LocalGcode is { } g && File.Exists(g)) sliced = GcodeSettings.Read(g).Process; } catch { }
        List<string> mine;
        try { mine = ProjectConverter.Processes(); } catch { mine = new(); }
        _fillingProcesses = true;
        ProcessChoice.Items.Clear();
        ProcessChoice.Items.Add(new ComboBoxItem { Content = sliced.Length > 0 ? $"{sliced} (as sliced)" : "As sliced", Tag = null });
        foreach (var name in ProcessList(sliced, mine)) ProcessChoice.Items.Add(new ComboBoxItem { Content = name, Tag = name });
        // Print again: the profile picked for that print.
        var then = _last is { Process.Length: > 0 } last ? ProcessChoice.Items.Cast<ComboBoxItem>().FirstOrDefault(i => i.Tag as string == last.Process) : null;
        if (then != null) ProcessChoice.SelectedItem = then; else ProcessChoice.SelectedIndex = 0;
        ProcessChoice.IsEnabled = ProcessChoice.Items.Count > 1;
        _fillingProcesses = false;
        _process = then?.Tag as string;
    }

    /// <summary>Your profiles to offer besides the one it was sliced with (that one is the first choice already), A to Z.</summary>
    public static List<string> ProcessList(string sliced, IEnumerable<string> mine) =>
        mine.Where(n => !string.IsNullOrWhiteSpace(n) && n != sliced).Distinct().OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    void ProcessChoice_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingProcesses) return;
        _process = (ProcessChoice.SelectedItem as ComboBoxItem)?.Tag as string;
        _planKey = "";
        Refresh();
    }

    // ---- fine detail on a smaller nozzle -------------------------------------------------------

    readonly List<int> _fineTools = new();
    int? _fineHead;
    bool _fillingFine;
    string _fineBuildKey = "";
    bool _finePrefLoaded;

    List<int>? FineToolsNow => FineDetailRow.Visibility == Visibility.Visible && _fineTools.Count > 0 ? _fineTools.Order().ToList() : null;
    int? FineHeadNow => FineToolsNow != null ? _fineHead : null;

    void LoadFineDetailPref()
    {
        _finePrefLoaded = true;
        if (_last is { } last) { _fineHead = last.FineHead; _fineTools.AddRange(last.FineTools ?? []); return; }
        if (App.Settings.FineDetailPicks is not { } picks || !picks.TryGetValue(_remote ?? _project.Folder, out var saved)) return;
        var parts = saved.Split('|', 2);
        if (parts.Length == 2 && int.TryParse(parts[0], out var h)) _fineHead = h;
        if (parts.Length == 2)
            foreach (var t in parts[1].Split(',', StringSplitOptions.RemoveEmptyEntries))
                if (int.TryParse(t, out var n)) _fineTools.Add(n);
    }

    void SaveFineDetailPref()
    {
        if (!_finePrefLoaded || _last != null) return;
        App.Settings.FineDetailPicks ??= new();
        var key = _remote ?? _project.Folder;
        var val = $"{_fineHead?.ToString() ?? ""}|{string.Join(",", _fineTools.Order())}";
        if (App.Settings.FineDetailPicks.TryGetValue(key, out var old) && old == val) return;
        App.Settings.FineDetailPicks[key] = val;
        try { App.Settings.Save(); } catch { }
    }

    /// <summary>The heads with a nozzle smaller than the plate was sliced for; the smallest ones can print fine detail.</summary>
    static List<(int Head, Nozzle Nozzle)> SmallHeads(PrinterViewModel p, List<FilamentInfo> filaments, string? gcode)
    {
        var gn = gcode is { Length: > 0 } && File.Exists(gcode) ? GcodeNozzles.Read(gcode) : null;
        var sliced = filaments.Select(f => gn?.ForTool(f.Tool)?.Size ?? 0).Where(s => s > 0).ToList();
        var baseline = sliced.Count > 0 ? sliced.Max() : 0.4;
        var known = Enumerable.Range(0, HeadCount(p))
            .Select(h => (Head: h, Nozzle: h < p.Tools.Count ? p.Tools[h].Nozzle : null))
            .Where(x => x.Nozzle != null).Select(x => (x.Head, Nozzle: x.Nozzle!)).ToList();
        if (known.Count == 0) return new();
        var min = known.Min(x => x.Nozzle.Size);
        if (min >= baseline - 0.0005) return new();
        return known.Where(x => Math.Abs(x.Nozzle.Size - min) < 0.0005).OrderBy(x => x.Head).ToList();
    }

    void UpdateFineDetail(PrinterViewModel p)
    {
        var filaments = Needed();
        var small = filaments.Count >= 2 ? SmallHeads(p, filaments, LocalGcode) : new();
        if (small.Count == 0)
        {
            FineDetailRow.Visibility = Visibility.Collapsed;
            _fineBuildKey = "";
            SyncFineMoves();
            return;
        }
        if (_fineHead is not int fh || small.All(x => x.Head != fh)) _fineHead = small[0].Head;
        var tools = filaments.Select(f => f.Tool).ToHashSet();
        _fineTools.RemoveAll(t => !tools.Contains(t));
        var head = small.First(x => x.Head == _fineHead);
        var key = p.Name + "|" + string.Join(",", small.Select(x => $"{x.Head}:{x.Nozzle.Text}")) + "|" +
                  string.Join(",", filaments.Select(f => $"{f.Tool}:{f.Name}:{f.Color}")) + "|" +
                  _fineHead + "|" + string.Join(",", _fineTools.Order());
        FineDetailRow.Visibility = Visibility.Visible;
        FineDetailLabel.Text = $"Fine detail on the {head.Nozzle.Size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} (T{_fineHead}):";
        _fillingFine = true;
        FineDetailHeadChoice.Visibility = small.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        if (key != _fineBuildKey)
        {
            _fineBuildKey = key;
            FineDetailHeadChoice.Items.Clear();
            foreach (var x in small)
                FineDetailHeadChoice.Items.Add(new ComboBoxItem { Content = $"T{x.Head} ({x.Nozzle.Text})", Tag = x.Head });
            FineDetailHeadChoice.SelectedItem = FineDetailHeadChoice.Items.Cast<ComboBoxItem>().FirstOrDefault(i => (int)i.Tag == _fineHead);
            FineDetailChoices.Children.Clear();
            foreach (var f in filaments)
            {
                var sp = new StackPanel { Orientation = Orientation.Horizontal };
                sp.Children.Add(new Ellipse
                {
                    Width = 12, Height = 12, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center,
                    Fill = Colors2.FromHex(f.Color) ?? Brushes.Gray,
                    Stroke = new SolidColorBrush(Color.FromArgb(0x60, 0x80, 0x80, 0x80)),
                });
                sp.Children.Add(new TextBlock { Text = f.Name, VerticalAlignment = VerticalAlignment.Center });
                var cb = new CheckBox
                {
                    Content = sp, Tag = f.Tool, IsChecked = _fineTools.Contains(f.Tool),
                    VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 14, 0),
                };
                System.Windows.Automation.AutomationProperties.SetName(cb, f.Name);
                cb.Click += FineDetail_Changed;
                FineDetailChoices.Children.Add(cb);
            }
        }
        _fillingFine = false;
        SyncFineMoves();
    }

    void FineDetail_Changed(object sender, RoutedEventArgs e)
    {
        if (_fillingFine || sender is not CheckBox { Tag: int t } cb) return;
        if (cb.IsChecked == true)
        {
            if (!_fineTools.Contains(t)) _fineTools.Add(t);
        }
        else
        {
            _fineTools.Remove(t);
            if (_fineHead is int h && _moves.TryGetValue(t, out var m) && m == h) _moves.Remove(t);
        }
        SaveFineDetailPref();
        _fineBuildKey = "";
        _checklistKey = "";
        _planKey = "";
        Refresh();
    }

    void FineDetailHead_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingFine || (FineDetailHeadChoice.SelectedItem as ComboBoxItem)?.Tag is not int h) return;
        _fineHead = h;
        SaveFineDetailPref();
        _fineBuildKey = "";
        _checklistKey = "";
        _planKey = "";
        Refresh();
    }

    /// <summary>The ticked filaments go to the small head as moves, like the Print with picks (but the plate is re-sliced).</summary>
    void SyncFineMoves()
    {
        var changed = false;
        var active = FineDetailRow.Visibility == Visibility.Visible && _fineHead is int;
        if (!active)
        {
            foreach (var t in _fineTools)
                if (_fineHead is int old && _moves.TryGetValue(t, out var m) && m == old) { _moves.Remove(t); changed = true; }
        }
        else if (_fineHead is int h)
        {
            foreach (var t in _fineTools)
            {
                if (!_moves.TryGetValue(t, out var cur) || cur != h) { _moves[t] = h; changed = true; }
                foreach (var other in _moves.Where(kv => kv.Key != t && kv.Value == h).Select(kv => kv.Key).ToList())
                {
                    _moves.Remove(other);
                    changed = true;
                }
            }
        }
        if (changed) { _checklistKey = ""; _planKey = ""; }
    }

    /// <summary>A server older than 0.1.0-alpha.43 doesn't know the print profile and would print it as sliced.</summary>
    /// <summary>The "When it's done" pick: null to leave the filament in (or a printer that can't eject).</summary>
    string? After => _printer is { CanEject: true } && (AfterChoice.SelectedItem as ComboBoxItem)?.Tag is string t && t != AfterPrint.Leave ? t : null;

    // ---- print options (U1 only: bed levelling, flow calibration, time-lapse), remembered per printer --------------

    bool _fillingOptions;
    string _optionsKey = "";

    /// <summary>The choices shown now.</summary>
    PrintOptionPrefs CurrentOptions()
    {
        static OptionChoice Choice(ComboBox box) =>
            (OptionChoice)(int.TryParse((box.SelectedItem as ComboBoxItem)?.Tag as string, out var n) ? n : 0);
        return new PrintOptionPrefs { BedLevel = Choice(BedLevelChoice), FlowCalibrate = Choice(FlowCalibrateChoice), TimeLapse = Choice(TimeLapseChoice) };
    }

    bool CanFlowCalibrate => PrintOptions.HasFlowCalibrate(LocalGcode is { Length: > 0 } lg && File.Exists(lg) ? lg : null);

    /// <summary>What will be sent for this file: flow calibration is left out when the file has no flow-calibration step.</summary>
    PrintOptionPrefs EffectiveOptions()
    {
        var prefs = CurrentOptions();
        return CanFlowCalibrate ? prefs : new PrintOptionPrefs { BedLevel = prefs.BedLevel, FlowCalibrate = OptionChoice.AsPrinter, TimeLapse = prefs.TimeLapse };
    }

    PrintOptionPick? OptionsNow() => _printer is { IsU1: true } ? PrintOptions.PickOf(EffectiveOptions()) : null;

    /// <summary>Shows the printer's remembered choices (U1 only). On is never offered for a file with no flow-calibration step.</summary>
    void UpdatePrintOptions(PrinterViewModel? p)
    {
        if (p is not { IsU1: true }) { PrintOptionsRow.Visibility = Visibility.Collapsed; _optionsKey = ""; return; }
        var prefs = PrintOptions.For(App.Settings, p.Name);
        var canFlow = CanFlowCalibrate;
        var key = $"{p.Name}|{canFlow}|{(int)prefs.BedLevel}|{(int)prefs.FlowCalibrate}|{(int)prefs.TimeLapse}";
        PrintOptionsRow.Visibility = Visibility.Visible;
        if (key == _optionsKey) return;
        _optionsKey = key;
        _fillingOptions = true;
        var flowOn = FlowCalibrateChoice.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == "1");
        if (!canFlow && flowOn != null) FlowCalibrateChoice.Items.Remove(flowOn);
        else if (canFlow && flowOn == null) FlowCalibrateChoice.Items.Insert(1, new ComboBoxItem { Content = "On", Tag = "1" });
        ShowChoice(BedLevelChoice, prefs.BedLevel);
        ShowChoice(FlowCalibrateChoice, canFlow ? prefs.FlowCalibrate : prefs.FlowCalibrate == OptionChoice.On ? OptionChoice.AsPrinter : prefs.FlowCalibrate);
        ShowChoice(TimeLapseChoice, prefs.TimeLapse);
        _fillingOptions = false;
        PrintOptionsNote.Text = (!canFlow ? "This gcode has no flow-calibration step, so flow calibration can't be turned on for it. " : "") +
            "Flow calibration adds 4 to 15 minutes; most prints don't need it: the slices already carry a calibrated pressure advance. " +
            "Bed levelling may be forced on in the printer's firmware settings, so Off can do nothing there.";
        UpdateOptionsHeader();
    }

    static void ShowChoice(ComboBox box, OptionChoice value)
    {
        var tag = ((int)value).ToString();
        box.SelectedItem = box.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == tag) ?? box.Items[0];
    }

    void UpdateOptionsHeader() => PrintOptionsRow.Header = "Print options · " + PrintOptions.Describe(EffectiveOptions());

    /// <summary>A pick was changed: remembered for this printer in settings.json.</summary>
    void PrintOption_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingOptions || _printer is not { IsU1: true } p) return;
        PrintOptions.Save(App.Settings, p.Name, EffectiveOptions());
        UpdateOptionsHeader();
    }

    /// <summary>A client's server must know print options, or it would print without them.</summary>
    void CheckServerTakesOptions()
    {
        if (_remote == null || OptionsNow() is not { } pick) return;
        if (pick is { BedLevel: 0, FlowCalibrate: 0, TimeLapse: 0 }) return;
        if (!AppVersion.AtLeast(HubClient.LastStatus?.Version, "0.1.0-alpha.57"))
            throw new InvalidOperationException($"{ServerName} runs an older ForgeControl that can't set print options. " +
                                                $"Update {ServerName} first, or leave Print options as the printer is set.");
    }

    void CheckServerTakesAfter()
    {
        if (_remote != null && After != null && !AppVersion.AtLeast(HubClient.LastStatus?.Version, "0.1.0-alpha.50"))
            throw new InvalidOperationException($"{ServerName} runs an older ForgeControl that can't unload or eject when a print is done. " +
                                                $"Update {ServerName} first, or pick Leave the filament in.");
    }

    void CheckServerTakesProcess()
    {
        if (_remote != null && _process != null && !AppVersion.AtLeast(HubClient.LastStatus?.Version, "0.1.0-alpha.43"))
            throw new InvalidOperationException($"{ServerName} runs an older ForgeControl that can't print with another print profile (it would print as sliced). " +
                                                $"Update {ServerName} first, or pick the profile it was sliced with.");
    }

    ReslicePlan? _plan;
    string _planKey = "";
    int _projectStamp;

    void UpdatePlan(PrinterViewModel p)
    {
        var fineKey = $"{string.Join(",", FineToolsNow ?? new List<int>())}|{FineHeadNow}";
        var key = $"{p.Name}|{p.KobraModel}|{_process}|{fineKey}|{_projectStamp}|{string.Join(",", _moves.Select(kv => $"{kv.Key}>{kv.Value}"))}|{RowsKey(p, Needed(), _moves)}";
        if (key == _planKey || _updatingPlate) return;
        _planKey = key;
        if (p.IsKobra && Needed().Count > 1)
        {
            _plan = new ReslicePlan { Problem = KobraCheck.OneColour };
            ShowPlan();
            return;
        }
        if (_remote != null) { _ = FetchPlanAsync(p, key); return; }
        if (KobraCheck.PlateProblem(_project, _plateIndex, p) is { } other) { _plan = new ReslicePlan { Problem = other }; ShowPlan(); return; }
        // Changed in the slicer since this plate was sliced: make it again first, so its filaments and picks are current.
        if (Reslicer.SavedSince(_project, _plateIndex) != null && SlicerProfiles.MachineFor(p) != null) { _ = UpdatePlateAsync(p); return; }
        try
        {
            _plan = Reslicer.Plan(_project, _plateIndex, p);
            Reslicer.AddPicks(_plan, _project, _plateIndex, p, _moves);
            Reslicer.AddProcess(_plan, _project, _plateIndex, p, _process);
            Reslicer.AddFineDetail(_plan, _project, _plateIndex, p, FineToolsNow, FineHeadNow, _moves);
        }
        catch (Exception e) { _plan = new ReslicePlan { Problem = "Couldn't read the slicer settings: " + PlainError.Text(e) }; }
        ShowPlan();
    }

    bool _updatingPlate;

    async Task UpdatePlateAsync(PrinterViewModel p)
    {
        _updatingPlate = true;
        SliceInfo.Text = $"Updating this plate from your {SlicerProfiles.SlicerName} project, saved after it was sliced…";
        SliceInfo.Foreground = Colors2.Amber;
        Refresh();
        try
        {
            if (await Reslicer.UpdateFromSavedAsync(_project, _plateIndex, p, new Progress<string>(s => SliceInfo.Text = s)) is { } fresh)
            {
                _project = _library = fresh;
                _plate = fresh.Plates[_plateIndex];
                ShowPlate();
                _moves.Clear();
                Status($"Updated from your {SlicerProfiles.SlicerName} project: its filaments and time are current.");
            }
        }
        catch (Exception e) { _plan = new ReslicePlan { Problem = PlainError.Text(e) }; ShowPlan(); }
        finally
        {
            _updatingPlate = false;
            _projectStamp++;
            _planKey = _checklistKey = "";
            Refresh();
        }
    }

    /// <summary>Client: the server works out the plan (it has the slicer, the profiles and the project).</summary>
    async Task FetchPlanAsync(PrinterViewModel p, string key)
    {
        _plan = null;
        SliceInfo.Text = $"Asking {ServerName}…";
        SliceInfo.Foreground = (Brush)FindResource("TextFillColorSecondaryBrush");
        ReslicePlan plan;
        try
        {
            var r = await HubClient.PlanAsync(_remote!, _plateIndex, p.Name, new Dictionary<int, int>(_moves), _process, FineToolsNow, FineHeadNow, _again);
            plan = new ReslicePlan
            {
                Action = Enum.TryParse<ReslicePlan.Mode>(r.Action, out var a) ? a : ReslicePlan.Mode.AsSliced,
                Summary = r.Summary, Problem = r.Problem,
                SourceProject = r.HasProject ? "on the server" : null,
            };
        }
        catch (Exception e) { plan = new ReslicePlan { Problem = $"Couldn't ask {ServerName}: {PlainError.Text(e)}" }; }
        if (key != _planKey) return;   // something changed meanwhile; a newer request is on its way
        _plan = plan;
        ShowPlan();
        _checklistKey = "";
        Refresh();
    }

    void ShowPlan()
    {
        if (_plan == null) return;
        SliceInfo.Text = _plan.Problem ?? _plan.Summary + (_plan.PicksProblem is { } pp ? "\n⚠ " + pp : "");
        SliceInfo.Foreground = _plan.Problem != null ? Colors2.Red
            : _plan.Action == ReslicePlan.Mode.AsSliced && _plan.PicksProblem == null ? (Brush)FindResource("TextFillColorSecondaryBrush") : Colors2.Amber;
        AddProjectButton.Visibility = _plan.SourceProject == null ? Visibility.Visible : Visibility.Collapsed;
    }

    void AddProject_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = $"The {SlicerProfiles.SlicerName} project this print was sliced from",
            Filter = "Slicer project (*.3mf)|*.3mf",
            InitialDirectory = SourceModels.LastExportFolder() ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
        };
        if (dlg.ShowDialog(this) != true || LocalGcode == null) return;
        if (_remote != null) { _ = AddRemoteProjectAsync(dlg.FileName); return; }
        var problem = Reslicer.CheckProject(dlg.FileName, LocalGcode);
        if (problem != null) { Ask.Show(this, problem, $"Add {SlicerProfiles.SlicerName} project", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
        try
        {
            var dir = System.IO.Path.Combine(_project.Folder, "model");
            Directory.CreateDirectory(dir);
            File.Copy(dlg.FileName, System.IO.Path.Combine(dir, System.IO.Path.GetFileName(dlg.FileName)), true);
            ProjectStore.SetBedChosen(_project.Folder);
            _projectStamp++;
            Refresh();
        }
        catch (Exception ex) { Ask.Show(this, "Couldn't copy it: " + PlainError.Text(ex), $"Add {SlicerProfiles.SlicerName} project", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    async Task AddRemoteProjectAsync(string file)
    {
        Status($"Sending it to {ServerName} to check…");
        try
        {
            var r = await HubClient.AddSlicerProjectAsync(_remote!, _plateIndex, file);
            Status(r.Message);
            _projectStamp++;
            Refresh();
        }
        catch (Exception ex) { Ask.Show(this, PlainError.Text(ex), $"Add {SlicerProfiles.SlicerName} project", MessageBoxButton.OK, MessageBoxImage.Warning); Status(""); }
    }

    // ---- print -----------------------------------------------------------------------------

    /// <summary>Export… (a single-plate project) or Export plate… (this plate of a bigger one).</summary>
    /// <summary>Rate this print…: this plate's finished prints, each with stars and a short note.</summary>
    void Prints_Click(object sender, RoutedEventArgs e) => PrintHistoryWindow.Open(this, _library, _plateIndex, _remote);

    /// <summary>Share picture…: one PNG of this plate's print, to copy or save.</summary>
    async void Share_Click(object sender, RoutedEventArgs e)
    {
        var p = _library;
        byte[]? picture = null;
        try
        {
            if (p.Plates.Count > 0)
            {
                var file = p.PlateThumbnail(_plateIndex);
                if (_remote == null)
                {
                    if (File.Exists(file)) picture = await File.ReadAllBytesAsync(file);
                }
                else
                {
                    var rel = System.IO.Path.GetRelativePath(p.Folder, file);
                    var cached = await HubClient.PlateThumbAsync(_remote, rel);
                    if (cached != null && File.Exists(cached)) picture = await File.ReadAllBytesAsync(cached);
                }
            }
        }
        catch { }
        SharePictureWindow.Open(this, p, _plateIndex, SharePictureWindow.PhotoOf(p, _plateIndex), picture);
    }

    async void Export_Click(object sender, RoutedEventArgs e)
    {
        ExportButton.IsEnabled = false;
        try
        {
            await GalleryView.ExportAsync(this, _library, _project.Plates.Count > 1 ? _plateIndex : null, _remote,
                s => Status(s, s.StartsWith("Couldn't")));
        }
        finally { ExportButton.IsEnabled = true; }
    }

    void Status(string text, bool error = false)
    {
        StatusText.Text = text;
        StatusText.Foreground = error ? Colors2.Red : (Brush)FindResource("TextFillColorSecondaryBrush");
    }

    async void Print_Click(object sender, RoutedEventArgs e)
    {
        if (_printer is not { } p || _plate == null) return;
        if (_mismatches > 0)
        {
            var r = Ask.Show(this,
                $"{_mismatches} slot{(_mismatches == 1 ? "" : "s")} on {p.Name} don't match what this print was made with.\n\nPrint anyway with what's loaded?",
                "Print", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No);
            if (r != MessageBoxResult.Yes) return;
        }

        _busy = true;
        Refresh();
        try
        {
            UploadProgress.Value = 0;
            var upload = new Progress<double>(v => { UploadProgress.Visibility = Visibility.Visible; UploadProgress.Value = v; });
            if (_remote != null && _moves.Count > 0 && !AppVersion.AtLeast(HubClient.LastStatus?.Version, "0.9.10"))
                throw new InvalidOperationException($"{ServerName} runs an older ForgeControl that can't move filaments to other toolheads (it would print as sliced). Update {ServerName} to 0.9.10 or newer first.");
            CheckServerTakesProcess();
            CheckServerTakesAfter();
            CheckServerTakesOptions();
            if (_remote != null)
            {
                Status($"{ServerName} is getting it ready and sending it to {p.Name} (re-slicing first if needed)…");
                var r = await HubClient.PrintAsync(_remote, _plateIndex, p.Name, _moves.Count > 0 ? new Dictionary<int, int>(_moves) : null, _process, After, FineToolsNow, FineHeadNow, _again, OptionsNow());
                lock (HubClient.SentByMe) HubClient.SentByMe[p.Name] = r.RemoteFile;
            }
            else await App.Runs.PrintOneAsync(_project, _plateIndex, p, new Progress<string>(s => Status(s)), upload, _plan, moves: _moves.Count > 0 ? new Dictionary<int, int>(_moves) : null, process: _process, after: After, fineTools: FineToolsNow, fineHead: FineHeadNow, options: OptionsNow());
            UploadProgress.Visibility = Visibility.Collapsed;

            _started = true;
            // Started: back to the printers, showing this one.
            _busy = false;
            var projectWindow = Owner as ProjectWindow;
            if (Application.Current.MainWindow is MainWindow main) { main.ShowPrinters(); main.ScrollTo(p.Name); }
            Owner = null;
            Close();
            projectWindow?.Close();   // printing: nothing more to do in the project (opening it again shows its plates)
            return;
        }
        catch (Exception ex)
        {
            UploadProgress.Visibility = Visibility.Collapsed;
            Status("Couldn't start the print: " + PlainError.Text(ex), true);
        }
        finally
        {
            _busy = false;
            Refresh();
        }
    }

    /// <summary>"Add to queue": this plate waits for the chosen printer (with the toolheads picked under Print with).</summary>
    void Queue_Click(object sender, RoutedEventArgs e) => _ = QueueAsync(null);

    /// <summary>"Start later": the plate is queued with a time.</summary>
    void Later_Click(object sender, RoutedEventArgs e)
    {
        if (_printer is { } p && _plate != null) StartLaterPopup.Show(LaterButton, p.Name, _plate.EstimatedSeconds, at => _ = QueueAsync(at));
    }

    async Task QueueAsync(DateTime? at)
    {
        var queued = false;
        if (_printer is not { } p || _plate == null) return;
        var moves = _moves.Count > 0 ? new Dictionary<int, int>(_moves) : null;
        var plate = _project.Plates.Count > 1 ? $"Plate {_plateIndex + 1}" : _project.Name;
        _busy = true;
        Refresh();
        try
        {
            int waiting;
            if (_remote != null)
            {
                if (!AppVersion.AtLeast(HubClient.LastStatus?.Version, "0.9.12"))
                    throw new InvalidOperationException($"{ServerName} runs an older ForgeControl without Add to queue. Update {ServerName} first.");
                if (at != null && !AppVersion.AtLeast(HubClient.LastStatus?.Version, "0.1.0-alpha.88"))
                    throw new InvalidOperationException($"{ServerName} runs an older ForgeControl without Start later. Update {ServerName} first.");
                CheckServerTakesProcess();
                CheckServerTakesOptions();
                waiting = (await HubClient.QueueAsync(_remote, _plateIndex, p.Name, moves, _process, FineToolsNow, FineHeadNow, _again, OptionsNow())).Waiting;
                queued = true;
                if (at != null) await HubClient.QueueEditAsync("startat", _remote, _plateIndex, at: at);
                App.SyncPendingSoon();
            }
            else
            {
                waiting = App.Runs.Enqueue(_project, _plateIndex, p.Name, moves, _process, FineToolsNow, FineHeadNow, OptionsNow());
                queued = true;
                if (at != null) App.Runs.SetStart(System.IO.Path.GetFileName(_project.Folder), _plateIndex, at);
            }
            if (at is { } t) App.Notify("Starts by itself", $"{plate} starts on {p.Name} {(t.Date == DateTime.Today ? "at " : "")}{StartLater.Say(t, DateTime.Now)}. Keep the bed clear.");
            else App.Notify("Added to the queue", $"{plate} waits for {p.Name} ({waiting} waiting). "
                + (p.CanStartPrint ? "Clear the bed, then click Start next on its card." : "When the print there finishes, clear the bed and click Start next on its card."));
            _started = true;
            _busy = false;
            if (Owner is ProjectWindow pw) pw.RefreshNow();
            Close();   // back to the project: click another plate to add it
        }
        catch (Exception ex) { Status((queued ? "It's in the queue, but it won't start by itself: " : "Couldn't add it: ") + PlainError.Text(ex), true); }
        finally
        {
            _busy = false;
            if (!_started) Refresh();
        }
    }

    async void SendToMultiAce_Click(object sender, RoutedEventArgs e)
    {
        if (_printer is not { } p || _plate == null) return;
        _busy = true;
        Refresh();
        (string Text, bool Error)? said = null;
        try
        {
            UploadProgress.Value = 0;
            var upload = new Progress<double>(v => { UploadProgress.Visibility = Visibility.Visible; UploadProgress.Value = v; });
            string name;
            if (_remote != null)
            {
                if (!AppVersion.AtLeast(HubClient.LastStatus?.Version, "0.1.0-alpha.50"))
                    throw new InvalidOperationException($"{ServerName} runs an older ForgeControl that can't send to MultiACE. Update {ServerName} first.");
                CheckServerTakesProcess();
                Status($"{ServerName} is getting it ready and sending it to MultiACE on {p.Name}…");
                name = (await HubClient.SendToMultiAceAsync(_remote, _plateIndex, p.Name, _process, FineToolsNow, FineHeadNow, _again)).RemoteFile;
            }
            else name = await App.Runs.SendToMultiAceAsync(_project, _plateIndex, p, new Progress<string>(s => Status(s)), upload, _plan, _process, FineToolsNow, FineHeadNow);
            UploadProgress.Visibility = Visibility.Collapsed;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(p.WebUrl("multiace/")) { UseShellExecute = true }); }
            catch (Exception ex) { Log.Warn($"Couldn't open MultiACE's page for {p.Name}", ex); }
            said = ($"Sent {name} to MultiACE on {p.Name}. Its page picks it up: choose the plan there and print from it. " +
                    "ForgeControl doesn't record this print in the project.", false);
        }
        catch (Exception ex) { UploadProgress.Visibility = Visibility.Collapsed; said = ("Couldn't send it to MultiACE: " + PlainError.Text(ex), true); }
        finally
        {
            _busy = false;
            Refresh();
            if (said is { } s) Status(s.Text, s.Error);   // after Refresh, which writes its own line
        }
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();

    async void Rename_Click(object sender, RoutedEventArgs e)
    {
        var name = Prompt.Ask(this, "Rename", $"Library name for #{_project.Number}:", _project.Name, NameCleaner.Clean(_project.Name));
        if (name == null || name == _project.Name) return;
        try
        {
            if (_remote != null)
            {
                var r = await HubClient.RenameAsync(_remote, name);
                _remote = r.Folder;
                _library.Name = name.Trim();
                _library.Folder = HubClient.CacheFolder(r.Folder);
            }
            else _library = ProjectStore.Rename(_library, name);
            _project = _again ? ProjectStore.AsPrinted(_library, _plateIndex, _remote != null) : _library;
            _projectStamp++;
            Title = TitleText();
            if (_project.Plates.Count <= 1) ProjectName.Text = $"#{_project.Number}  {_project.Name}";
            if (Application.Current.MainWindow is MainWindow main) main.RefreshGallery();
        }
        catch (Exception ex) { Ask.Show(this, "Couldn't rename it: " + PlainError.Text(ex), "Rename", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }

    void OpenFolder_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_project.Folder}\"") { UseShellExecute = true });

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        if (_busy) e.Cancel = true;   // don't close mid-upload
        base.OnClosing(e);
    }
}
