using System.Collections.ObjectModel;
using System.IO;
using System.Text.Json;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>A Library print that finished well: its printer's card asks whether to keep its settings.</summary>
public sealed class KeepAsk
{
    public string Folder { get; set; } = "";
    public int Plate { get; set; }
    public string Printer { get; set; } = "";
}

/// <summary>A Keep / Don't keep ask as the server sends it to paired PCs: the newest ask on a printer's card, with its line.
/// Folder is the project's folder name, never a path; the line has only the project title and plate.</summary>
public sealed record KeepItem(string Printer, string Text, string Folder, int Plate);

public sealed class RunPlate
{
    public int Plate { get; set; }
    /// <summary>queued, printing, done.</summary>
    public string Status { get; set; } = "queued";
    public string? Printer { get; set; }
    /// <summary>Queued for this printer only; null = any free printer of the run (the "Start N plates" pool).</summary>
    public string? For { get; set; }
    /// <summary>Sliced toolhead → head for this plate ("Print with" in its window); null = the run's choice for the printer.</summary>
    public Dictionary<int, int>? Moves { get; set; }
    /// <summary>Print profile picked in its window (re-sliced with it when it starts); null = as sliced.</summary>
    public string? Process { get; set; }
    /// <summary>Fine-detail filaments ticked in the print window (0-based sliced tools) and their small head.</summary>
    public List<int>? FineTools { get; set; }
    public int? FineHead { get; set; }
    /// <summary>Print options picked in the Print window for this queue add (Job 21); null = the printer's remembered ones.</summary>
    public PrintOptionPick? Options { get; set; }
    /// <summary>Print again: the plate as it last printed well, not as it is now.</summary>
    public bool Again { get; set; }
    public string RemoteFile { get; set; } = "";
    public DateTime? Started { get; set; }
    /// <summary>Start later: starts by itself then. Only for a plate queued for one printer, whose bed you said is clear.</summary>
    public DateTime? StartAt { get; set; }
    /// <summary>Place in the queue, across every project: lower goes first. 0 = not set yet (queues from before 0.9.32).</summary>
    public double Order { get; set; }
    /// <summary>Printed straight from its window (Print), never queued: if it fails or is cancelled it isn't queued either.</summary>
    public bool Single { get; set; }
}

/// <summary>
/// run.json in a project folder: plates being printed from the Gallery. The PC that keeps the Gallery runs it (Owner
/// records which one; a copied folder is taken over when its project is opened); clients see it through the server.
/// </summary>
public sealed class RunInfo
{
    public string Owner { get; set; } = Environment.MachineName;
    public DateTime Started { get; set; } = DateTime.Now;
    /// <summary>Printers that take plates from this project's pool (plates queued for "any free printer").</summary>
    public List<string> Printers { get; set; } = new();
    public List<RunPlate> Plates { get; set; } = new();
    /// <summary>Per printer: sliced toolhead → the head it prints on ("Print with" in the project window), for the pool's plates.</summary>
    public Dictionary<string, Dictionary<int, int>> Moves { get; set; } = new();

    [System.Text.Json.Serialization.JsonIgnore] public string Folder { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore] public bool Mine => Owner == Environment.MachineName;
    [System.Text.Json.Serialization.JsonIgnore] public int Queued => Plates.Count(p => p.Status == "queued");
    /// <summary>Plates waiting that this printer may take.</summary>
    public int QueuedFor(string printer) => Plates.Count(p => p.Status == "queued" && MayTake(p, printer));
    /// <summary>A plate queued for this printer, or for any free printer of the pool when this printer is in it.</summary>
    public bool MayTake(RunPlate p, string printer) => p.For == printer || (p.For == null && Printers.Contains(printer));
}

/// <summary>One waiting or printing plate, as the Queue tab shows it (here and on clients).</summary>
public sealed record QueueItem(string Folder, string Project, int Number, int Plate, string PlateLabel, bool MultiPlate,
                               string Status, string? For, string? Printer, List<string> PoolPrinters, string Moves,
                               double Seconds, double WeightG, List<string> Colors, string Thumb, double Order, DateTime? Started, DateTime? StartAt = null);

/// <summary>
/// Prints Gallery plates and keeps track of them. Each printer has a queue (plates added for it, in the order you
/// set), and a project's plates can also wait for "any free printer" of its pool. When a plate finishes it's recorded
/// in the project; the printer then waits for you to say the bed is clear before taking the next plate. Nothing
/// starts by itself, except a plate you gave a time (<see cref="StartLater"/>).
/// </summary>
public sealed class PlateRuns
{
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    readonly ObservableCollection<PrinterViewModel> _printers;
    readonly List<RunInfo> _runs = new();

    /// <summary>A run changed (plate queued, started, finished, moved): the Queue tab and Gallery windows refresh.</summary>
    public event Action<string>? Changed;

    public PlateRuns(ObservableCollection<PrinterViewModel> printers)
    {
        _printers = printers;
        foreach (var folder in App.Settings.ActiveRuns.ToList())
        {
            var r = Load(folder);
            if (r is { Mine: true }) _runs.Add(r);
            else App.Settings.ActiveRuns.Remove(folder);
        }
        foreach (var r in _runs) FillOrder(r);
        App.Settings.Save();
        printers.CollectionChanged += (_, _) => Attach();
        Attach();
        _clock.Tick += (_, _) => _ = StartTimedAsync(DateTime.Now);
        if (Timed().Any()) _clock.Start();
    }

    // ---- start later ---------------------------------------------------------------------------

    readonly System.Windows.Threading.DispatcherTimer _clock = new() { Interval = TimeSpan.FromSeconds(15) };

    IEnumerable<(RunInfo Run, RunPlate Plate)> Timed() =>
        _runs.SelectMany(r => r.Plates.Where(p => p.Status == "queued" && p.StartAt != null).Select(p => (r, p)));

    /// <summary>The plate starts by itself at this time (null: no longer). Setting it says the printer's bed is clear.</summary>
    public void SetStart(string folder, int plate, DateTime? at)
    {
        var (run, rp) = Find(folder, plate);
        if (at is { } t)
        {
            if (rp.For is not { } name) throw new InvalidOperationException("Give the plate to a printer first.");
            if (StartLater.Problem(t, DateTime.Now) is { } problem) throw new InvalidOperationException(problem);
            if (_printers.FirstOrDefault(p => p.Name == name) is not { } printer) throw new InvalidOperationException($"There is no printer called {name}.");
            // The bed has to be clear now, and stay clear: so the printer is free now, and has one such plate.
            if (!printer.CanStartPrint) throw new InvalidOperationException($"{name} isn't free ({Views.PrintProjectWindow.PrinterState(printer).ToLowerInvariant()}). Set the time once its bed is clear.");
            if (Timed().Any(x => x.Plate != rp && x.Plate.For == name)) throw new InvalidOperationException($"{name} already has a plate with a start time.");
        }
        rp.StartAt = at;
        Save(run);
        if (at != null) { _clock.Start(); Log.Info($"{rp.For}: plate {plate + 1} of {folder} starts at {at:g}"); }
    }

    /// <summary>The printer's bed isn't clear any more: its timed plate just waits in the queue again, and you're told.</summary>
    public void DropTimed(string printer, string why)
    {
        foreach (var (run, rp) in Timed().Where(x => x.Plate.For == printer).ToList())
        {
            rp.StartAt = null;
            Save(run);
            Log.Info($"{printer}: start later dropped ({why})");
            _printers.FirstOrDefault(p => p.Name == printer)?.RaiseAlert(AlertKind.Problem, $"{printer}: the timed print won't start",
                $"{char.ToUpperInvariant(why[0])}{why[1..]}. The plate is still in the queue.");
        }
    }

    bool _starting;

    internal async Task StartTimedAsync(DateTime now)
    {
        if (_starting) return;
        _starting = true;
        try
        {
            foreach (var (run, rp) in Timed().ToList())
            {
                var printer = _printers.FirstOrDefault(p => p.Name == rp.For);
                switch (StartLater.Judge(rp.StartAt!.Value, now, printer?.IsOnline == true, printer?.CanStartPrint == true))
                {
                    case StartNow.Missed: DropTimed(rp.For ?? "", "its time passed while the printer or ForgeControl was off"); break;
                    case StartNow.Busy: DropTimed(rp.For ?? "", "the printer was busy at that time"); break;
                    case StartNow.Start:
                        // Once only: whatever happens, it never tries again by itself.
                        rp.StartAt = null;
                        Save(run);
                        printer!.SetNextUp("Starting the timed print…", null, null);
                        try { await StartPlateAsync(run, rp, printer, JobOrigins.Server); }
                        catch (Exception e)
                        {
                            RefreshBanners();
                            printer.RaiseAlert(AlertKind.Problem, $"{printer.Name}: the timed print didn't start", PlainError.Text(e) + " The plate is still in the queue.");
                        }
                        break;
                }
            }
            if (!Timed().Any()) _clock.Stop();
        }
        finally { _starting = false; }
    }

    readonly Dictionary<PrinterViewModel, string> _lastState = new();

    void Attach()
    {
        foreach (var p in _printers)
        {
            if (p.JobEnded == null) p.Changed += () => WatchState(p);
            p.JobEnded = OnJobEnded;
        }
        RefreshBanners();
    }

    /// <summary>Show or hide a printer's "start next" banner when it starts or stops printing.</summary>
    void WatchState(PrinterViewModel p)
    {
        var s = p.PrintState + "|" + p.IsOnline;
        if (_lastState.TryGetValue(p, out var was) && was == s) return;
        _lastState[p] = s;
        // Something else prints there first: the bed won't be clear when the time comes.
        if (p.PrintState is "printing" or "paused") DropTimed(p.Name, "something else printed there first");
        if (_runs.Any(r => r.Plates.Any(x => x.Status != "done" && (r.MayTake(x, p.Name) || x.Printer == p.Name))))
        {
            RefreshBanners();
            Changed?.Invoke("");
        }
    }

    public static RunInfo? Load(string folder)
    {
        var path = Path.Combine(folder, "run.json");
        if (!File.Exists(path)) return null;
        try
        {
            var r = JsonSerializer.Deserialize<RunInfo>(File.ReadAllText(path), Json);
            if (r != null) r.Folder = folder;
            return r;
        }
        catch (Exception e) { Log.Warn($"Couldn't read the queue in {Path.GetFileName(folder)}", e); return null; }
    }

    /// <summary>A printer was renamed: plates queued for it, printing on it, and its place in pools follow it.</summary>
    public void RenamePrinter(string from, string to)
    {
        foreach (var r in _runs.ToList())
        {
            var changed = false;
            for (var i = 0; i < r.Printers.Count; i++)
                if (r.Printers[i] == from) { r.Printers[i] = to; changed = true; }
            if (r.Moves.Remove(from, out var m)) { r.Moves[to] = m; changed = true; }
            foreach (var p in r.Plates)
            {
                if (p.Printer == from) { p.Printer = to; changed = true; }
                if (p.For == from) { p.For = to; changed = true; }
            }
            if (changed) Save(r);
        }
    }

    void Save(RunInfo r)
    {
        var done = r.Plates.All(p => p.Status == "done");
        try
        {
            var path = Path.Combine(r.Folder, "run.json");
            if (done) File.Delete(path);
            else
            {
                // Written whole, then swapped in: a crash mid-write can't leave a half-written queue.
                File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(r, Json));
                File.Move(path + ".tmp", path, overwrite: true);
            }
        }
        catch (Exception e) { Log.Warn($"Couldn't save the queue for {Path.GetFileName(r.Folder)}", e); }
        if (done)
        {
            _runs.Remove(r);
            App.Settings.ActiveRuns.Remove(r.Folder);
        }
        else if (!App.Settings.ActiveRuns.Contains(r.Folder)) App.Settings.ActiveRuns.Add(r.Folder);
        App.Settings.Save();
        RefreshBanners();
        Changed?.Invoke(r.Folder);
    }

    /// <summary>After this PC became the server: take over the queues listed in ActiveRuns.</summary>
    public void AdoptActive()
    {
        foreach (var folder in App.Settings.ActiveRuns.ToList())
            if (Load(folder) is { Mine: true } r && RunFor(folder) == null) { FillOrder(r); _runs.Add(r); }
        RefreshBanners();
    }

    /// <summary>This PC stopped being the server: the new one runs the queues.</summary>
    public void ForgetAll()
    {
        _runs.Clear();
        App.Settings.ActiveRuns.Clear();
        App.Settings.Save();
        foreach (var p in _printers) p.SetNextUp(null, null, null);
    }

    /// <summary>This PC's run for a project, if any.</summary>
    public RunInfo? RunFor(string folder) => _runs.FirstOrDefault(r => r.Folder == folder);

    /// <summary>Plates waiting or printing from the Library (they're tracked by their project's folder path).</summary>
    public bool HasActive => _runs.Any(r => r.Plates.Any(p => p.Status != "done"));

    RunInfo RunOrNew(ProjectInfo project)
    {
        var run = RunFor(project.Folder);
        if (run == null)
        {
            run = new RunInfo { Folder = project.Folder };
            _runs.Add(run);
        }
        return run;
    }

    // ---- order -------------------------------------------------------------------------------

    IEnumerable<RunPlate> AllQueued => _runs.SelectMany(r => r.Plates.Where(p => p.Status == "queued"));

    /// <summary>A place after everything already waiting.</summary>
    double NextOrder() => AllQueued.Select(p => p.Order).DefaultIfEmpty(0).Max() + 1;

    /// <summary>A place before everything already waiting (a cancelled plate goes back to the front).</summary>
    double FrontOrder() => AllQueued.Where(p => p.Order > 0).Select(p => p.Order).DefaultIfEmpty(1).Min() - 1;

    /// <summary>Queues from before 0.9.32 have no order: plates for a printer keep the order they were added in,
    /// the pool's go longest first.</summary>
    void FillOrder(RunInfo r)
    {
        var missing = r.Plates.Where(p => p.Status == "queued" && p.Order == 0).ToList();
        if (missing.Count == 0) return;
        var project = ProjectStore.Load(r.Folder);
        double Secs(RunPlate p) => project != null && p.Plate < project.Plates.Count ? project.Plates[p.Plate].EstimatedSeconds : 0;
        var next = NextOrder();
        foreach (var p in missing.Where(p => p.For != null)) p.Order = next++;
        foreach (var p in missing.Where(p => p.For == null).OrderByDescending(Secs)) p.Order = next++;
    }

    /// <summary>What this printer takes next: its own queue first, then the pools it's in, each in queue order.</summary>
    (RunInfo Run, RunPlate Plate)? NextFor(string printer)
    {
        var waiting = _runs.SelectMany(r => r.Plates.Where(p => p.Status == "queued" && r.MayTake(p, printer)).Select(p => (Run: r, Plate: p))).ToList();
        return waiting.Where(x => x.Plate.For == printer).OrderBy(x => x.Plate.StartAt == null).ThenBy(x => x.Plate.Order).Cast<(RunInfo, RunPlate)?>().FirstOrDefault()
            ?? waiting.Where(x => x.Plate.For == null).OrderBy(x => x.Plate.Order).Cast<(RunInfo, RunPlate)?>().FirstOrDefault();
    }

    /// <summary>How many plates this printer may take.</summary>
    public int WaitingFor(string printer) => _runs.Sum(r => r.QueuedFor(printer));

    /// <summary>Plates waiting, every project and printer (the Queue tab's count).</summary>
    public int TotalWaiting => AllQueued.Count();

    // ---- starting ------------------------------------------------------------------------

    /// <summary>A plate re-sliced from a newer the slicer save: its toolheads must hold the materials it was sliced with.</summary>
    static void CheckSavedSlice(string gcode, PrinterViewModel printer, IProgress<string>? status)
    {
        if (Reslicer.CheckLoaded(gcode, printer) is { } problem)
        {
            Log.Warn($"{printer.Name}: not started: {problem}");
            throw new InvalidOperationException(problem);
        }
        status?.Report("Printing on the toolheads your saved project uses…");
    }

    /// <summary>
    /// The gcode to send: the plate made again first if its slicer project was saved since; fitted to this printer's
    /// profile (as sliced, re-sliced or Z-shifted); re-sliced with your presets for picked spools of another filament;
    /// and with the toolheads renumbered for the Print with picks.
    /// </summary>
    static async Task<(string Gcode, ProjectInfo Project)> GcodeForAsync(ProjectInfo project, int plate, PrinterViewModel printer, ReslicePlan? plan,
                                                                          IReadOnlyDictionary<int, int>? moves, IProgress<string>? status,
                                                                          string? process = null, IReadOnlyList<int>? fineTools = null, int? fineHead = null)
    {
        var updated = false;
        if (await Reslicer.UpdateFromSavedAsync(project, plate, printer, status) is { } fresh)
        {
            (project, plan, updated) = (fresh, null, true);
            moves = StillFits(project, plate, printer, moves);
        }
        moves = GcodeNozzles.Read(project.PlateGcode(plate)).FitMoves(moves, printer);
        plan ??= Reslicer.Plan(project, plate, printer);
        Reslicer.AddPicks(plan, project, plate, printer, moves);
        if (plan.PicksProblem != null) { Log.Warn($"{printer.Name}: {plan.PicksProblem}"); status?.Report(plan.PicksProblem); }
        Reslicer.AddProcess(plan, project, plate, printer, process);
        if (fineTools is { Count: > 0 } || plan.HasFineDetail)
            Reslicer.AddFineDetail(plan, project, plate, printer, fineTools ?? plan.FineDetailTools, fineHead ?? plan.FineDetailHead, moves);
        if (plan.HasFineDetail) moves = plan.Moves;   // includes the detail filaments moved to the small head
        var gcode = await Reslicer.PrepareAsync(project, plate, plan, printer.Name, status);
        // Filaments moved to other toolheads (where the spool you want is): a copy with the heads renumbered.
        // Only a printer with MultiACE has spare heads to move filaments to; a Kobra keeps its single head.
        if (moves is { Count: > 0 } && printer.Features.MultiAce && GcodeRemap.Permutation(moves) is { } perm)
        {
            status?.Report("Moving filaments to the toolheads you picked…");
            gcode = await Task.Run(() => GcodeRemap.ApplyCopy(gcode, perm, moves.Keys, padShortLists: plan.HasFineDetail));
        }
        // A plate just made again (its toolheads may have changed): each head it prints from must hold the right material.
        if (updated || plan.FromNewerSave) CheckSavedSlice(gcode, printer, status);
        return (gcode, project);
    }

    /// <summary>Print with picks made for the plate as it was: only those that still fit the plate made again.</summary>
    static Dictionary<int, int>? StillFits(ProjectInfo project, int plate, PrinterViewModel printer, IReadOnlyDictionary<int, int>? moves)
    {
        if (moves is not { Count: > 0 }) return null;
        var needed = project.Plates[plate].Filaments.ToDictionary(f => f.Tool);
        var gn = GcodeNozzles.Read(project.PlateGcode(plate));
        var kept = moves.Where(kv => needed.TryGetValue(kv.Key, out var f) && kv.Value < printer.Tools.Count
                                     && gn.CanMove(kv.Key, printer, kv.Value)
                                     && FilamentCheck.Compare(printer, new FilamentInfo { Tool = kv.Value, Type = f.Type }).Ok)
                        .ToDictionary(kv => kv.Key, kv => kv.Value);
        return kept.Count == 0 || kept.Values.Distinct().Count() != kept.Count ? null : kept;
    }


    /// <summary>
    /// Sends a plate to MultiACE's preflight instead of printing it: the gcode as it would print here (re-sliced or
    /// Z-shifted for this printer, the picked print profile) but with the slicer's own toolheads, because MultiACE
    /// plans which spool goes where. Nothing prints until it's started from MultiACE's page. Returns the file's name.
    /// </summary>
    public async Task<string> SendToMultiAceAsync(ProjectInfo project, int plate, PrinterViewModel printer,
                                                  IProgress<string>? status = null, IProgress<double>? upload = null,
                                                  ReslicePlan? plan = null, string? process = null,
                                                  IReadOnlyList<int>? fineTools = null, int? fineHead = null)
    {
        (var gcode, _) = await GcodeForAsync(project, plate, printer, plan, null, status, process, fineTools, fineHead);
        var name = Path.GetFileName(project.PlateGcode(plate));
        if (await printer.MultiAce.InboxWaitingAsync() is { } waiting)
            status?.Report($"{waiting} was still waiting in MultiACE; this one replaces it…");
        else status?.Report($"Sending it to MultiACE on {printer.Name}…");
        await printer.MultiAce.InboxSendAsync(gcode, name, upload);
        Log.Info($"{printer.Name}: sent {name} to MultiACE's preflight");
        return name;
    }
    /// <summary>Print one plate on one printer (from the print window). Recorded in the project when it finishes.</summary>
    public async Task<string> PrintOneAsync(ProjectInfo project, int plate, PrinterViewModel printer,
                                            IProgress<string>? status = null, IProgress<double>? upload = null, ReslicePlan? plan = null,
                                            string origin = JobOrigins.Server, IReadOnlyDictionary<int, int>? moves = null,
                                            string? process = null, string? after = null,
                                            IReadOnlyList<int>? fineTools = null, int? fineHead = null, PrintOptionPick? options = null)
    {
        (var gcode, project) = await GcodeForAsync(project, plate, printer, plan, moves, status, process, fineTools, fineHead);
        var sentAt = DateTime.Now;
        var remote = await PrintService.StartAsync(printer, gcode, status, upload, after: after, options: PrintOptions.FromPick(options));
        JobOrigins.Set(printer.Name, origin, remote);
        var run = RunOrNew(project);
        // A plate that was waiting in the queue is taken from it; otherwise it's a one-off print.
        var rp = run.Plates.FirstOrDefault(x => x.Plate == plate && x.Status == "queued");
        if (rp == null) run.Plates.Add(rp = new RunPlate { Plate = plate, Single = true });
        (rp.Status, rp.Printer, rp.RemoteFile, rp.Started) = ("printing", printer.Name, remote, sentAt);
        // What it prints with, for Print again when it's done.
        rp.Again = project.IsAsPrinted;
        rp.StartAt = null;
        rp.Moves = moves is { Count: > 0 } ? new(moves) : null;
        rp.Process = string.IsNullOrWhiteSpace(process) ? null : process;
        rp.FineTools = fineTools is { Count: > 0 } ? fineTools.Distinct().Order().ToList() : null;
        rp.FineHead = rp.FineTools != null ? fineHead : null;
        Save(run);
        return remote;
    }

    /// <summary>
    /// "Start N plates on M printers" in a project window: the plates wait for any of those printers, longest first,
    /// and each chosen printer that's free takes one now. Returns what happened, for the window to show.
    /// </summary>
    public async Task<List<string>> StartPoolAsync(ProjectInfo project, IEnumerable<int> plates, IEnumerable<PrinterViewModel> printers,
                                                   IProgress<string>? status = null,
                                                   string origin = JobOrigins.Server, List<PrintReply>? started = null,
                                                   IReadOnlyDictionary<string, Dictionary<int, int>>? moves = null)
    {
        var run = RunOrNew(project);
        foreach (var pr in printers.Where(pr => !run.Printers.Contains(pr.Name))) run.Printers.Add(pr.Name);
        foreach (var pr in printers)
            if (moves != null && moves.TryGetValue(pr.Name, out var mv) && mv.Count > 0) run.Moves[pr.Name] = new(mv);
            else run.Moves.Remove(pr.Name);
        var order = NextOrder();
        foreach (var i in plates.Where(i => i < project.Plates.Count && !run.Plates.Any(x => x.Plate == i && x.Status != "done"))
                                .OrderByDescending(i => project.Plates[i].EstimatedSeconds))
            run.Plates.Add(new RunPlate { Plate = i, Order = order++ });
        Save(run);

        var log = new List<string>();
        foreach (var pr in printers)
        {
            if (!pr.CanStartPrint) { log.Add($"{pr.Name} is busy: it takes a plate when you start the next one there."); continue; }
            try
            {
                var next = run.Plates.Where(p => p.Status == "queued" && run.MayTake(p, pr.Name))
                                     .OrderBy(p => p.For == pr.Name ? 0 : 1).ThenBy(p => p.Order).FirstOrDefault();
                if (next == null) continue;
                var n = await StartPlateAsync(run, next, pr, origin, project, status);
                log.Add($"{pr.Name}: started {n.Label}.");
                started?.Add(new PrintReply(n.Remote, pr.Name));
            }
            catch (Exception e) { log.Add($"{pr.Name}: couldn't start ({e.Message})."); }
        }
        return log;
    }

    /// <summary>Starts one waiting plate on a printer.</summary>
    async Task<(string Label, string Remote)> StartPlateAsync(RunInfo run, RunPlate next, PrinterViewModel printer, string origin,
                                                              ProjectInfo? project = null, IProgress<string>? status = null)
    {
        project ??= ProjectStore.Load(run.Folder) ?? throw new IOException("The project folder can't be read.");
        if (next.Plate >= project.Plates.Count) throw new InvalidOperationException("That plate is no longer in the project.");
        if (next.Again) project = ProjectStore.AsPrinted(project, next.Plate);
        var moves = MovesFor(run, next, printer.Name, project);
        var (gcode, _) = await GcodeForAsync(project, next.Plate, printer, null, moves, status, next.Process, next.FineTools, next.FineHead);
        var sentAt = DateTime.Now;
        var remote = await PrintService.StartAsync(printer, gcode, status, options: PrintOptions.FromPick(next.Options));
        JobOrigins.Set(printer.Name, origin, remote);
        (next.Status, next.Printer, next.RemoteFile, next.Started) = ("printing", printer.Name, remote, sentAt);
        next.StartAt = null;
        next.Moves = moves is { Count: > 0 } ? new(moves) : null;
        Save(run);
        return (project.Plates.Count > 1 ? "p" + PlateLabel(project, next.Plate)[1..] : project.Name, remote);
    }

    /// <summary>
    /// The toolhead picks for a plate on a printer: its own (from its window), or the pool's for that printer, kept to
    /// the toolheads this plate prints with (a pick made for other plates of the project doesn't carry over).
    /// </summary>
    Dictionary<int, int>? MovesFor(RunInfo run, RunPlate plate, string printer, ProjectInfo project)
    {
        Dictionary<int, int>? chosen;
        if (plate.Moves is { Count: > 0 } own) chosen = new(own);
        else if (plate.For != null && plate.For != printer) return null;
        else if (!run.Moves.TryGetValue(printer, out var pool)) return null;
        else
        {
            var tools = project.Plates[plate.Plate].Filaments.Select(f => f.Tool).ToHashSet();
            var mine = pool.Where(kv => tools.Contains(kv.Key)).ToDictionary(kv => kv.Key, kv => kv.Value);
            chosen = mine.Count > 0 ? mine : null;
        }
        if (chosen is not { Count: > 0 }) return null;
        // Never start a plate with a filament moved to a head of another nozzle.
        if (_printers.FirstOrDefault(p => p.Name == printer) is { } vm) chosen = GcodeNozzles.Read(project.PlateGcode(plate.Plate)).FitMoves(chosen, vm);
        // Two of this plate's tools sent to one head can't be printed: leave it as sliced.
        return chosen is not { Count: > 0 } || chosen.Values.Distinct().Count() != chosen.Count ? null : chosen;
    }

    /// <summary>"Plate 13", or "Plate 13: Left boot" when the plate has a name of its own.</summary>
    static string PlateLabel(ProjectInfo p, int i) => p.PlateLabel(i);

    /// <summary>
    /// "Add to queue" in a plate's window: the plate waits at the end of this printer's queue, printed with these
    /// toolheads. Nothing starts: the printer's card asks you to clear the bed and start it. Returns how many plates
    /// wait for that printer.
    /// </summary>
    public int Enqueue(ProjectInfo project, int plate, string printer, IReadOnlyDictionary<int, int>? moves, string? process = null,
                       IReadOnlyList<int>? fineTools = null, int? fineHead = null, PrintOptionPick? options = null)
    {
        var run = RunOrNew(project);
        var rp = run.Plates.FirstOrDefault(x => x.Plate == plate && x.Status == "queued");
        if (rp == null) run.Plates.Add(rp = new RunPlate { Plate = plate });
        if (rp.For != printer || rp.Order == 0) rp.Order = NextOrder();
        rp.For = printer;
        rp.StartAt = null;
        rp.Again = project.IsAsPrinted;
        rp.Moves = moves is { Count: > 0 } ? new(moves) : null;
        rp.Process = string.IsNullOrWhiteSpace(process) ? null : process;
        rp.FineTools = fineTools is { Count: > 0 } ? fineTools.Distinct().Order().ToList() : null;
        rp.FineHead = fineTools is { Count: > 0 } ? fineHead : null;
        rp.Options = options;
        Save(run);
        return WaitingFor(printer);
    }

    /// <summary>"Bed is clear, start next" on a printer, from this PC or a client. Returns the file started, or null if nothing waits.</summary>
    public async Task<string?> StartNextOnAsync(PrinterViewModel printer, string origin)
    {
        if (NextFor(printer.Name) is not { } next) { printer.SetNextUp(null, null, null); return null; }
        try
        {
            if (!printer.CanStartPrint) throw new MoonrakerException($"{printer.Name} isn't ready (it's {printer.StatusText.ToLowerInvariant()})");
            printer.SetNextUp("Starting the next plate…", null, null);
            return (await StartPlateAsync(next.Run, next.Plate, printer, origin)).Remote;
        }
        catch
        {
            RefreshBanners();
            throw;
        }
    }

    /// <summary>The banner's "Bed is clear, start next" on this PC.</summary>
    public async void StartNextOn(PrinterViewModel printer)
    {
        try { await StartNextOnAsync(printer, JobOrigins.Server); }
        catch (Exception e) { printer.RaiseAlert(AlertKind.Problem, $"{printer.Name}: couldn't start the next plate", e.Message); }
    }

    /// <summary>This printer stops taking plates from the pools it's in (its own queue stays). Kept for older clients.</summary>
    public void LeavePool(PrinterViewModel printer)
    {
        foreach (var r in _runs.Where(r => r.Printers.Contains(printer.Name)).ToList())
        {
            r.Printers.Remove(printer.Name);
            Save(r);
        }
    }

    /// <summary>Remove plates that haven't started from a project's run.</summary>
    public void CancelQueued(string folder)
    {
        var r = RunFor(folder);
        if (r == null) return;
        r.Plates.RemoveAll(x => x.Status == "queued");
        if (r.Plates.Count == 0 || r.Plates.All(x => x.Status == "done")) r.Plates.ForEach(x => x.Status = "done");
        Save(r);
    }

    /// <summary>
    /// Make a queue recorded by another PC this PC's own: only the PC that keeps the Gallery runs queues, so one found
    /// in its Gallery (a folder copied over from another PC) belongs to it.
    /// </summary>
    public RunInfo? TakeOver(string folder)
    {
        var r = Load(folder);
        if (r == null) return null;
        r.Owner = Environment.MachineName;
        _runs.RemoveAll(x => x.Folder == folder);
        FillOrder(r);
        _runs.Add(r);
        Save(r);
        return r;
    }

    // ---- the Queue tab -------------------------------------------------------------------------

    /// <summary>Every plate waiting or printing, in queue order.</summary>
    public List<QueueItem> Snapshot()
    {
        var items = new List<QueueItem>();
        foreach (var r in _runs)
        {
            var project = ProjectStore.Load(r.Folder);
            if (project == null) continue;
            foreach (var p in r.Plates.Where(p => p.Status != "done" && p.Plate < project.Plates.Count))
            {
                var pl = project.Plates[p.Plate];
                var moves = p.Moves is { Count: > 0 } own ? own
                          : p.Status == "printing" || p.For == null ? null
                          : MovesFor(r, p, p.For, project);
                items.Add(new QueueItem(Path.GetFileName(r.Folder), project.Title, project.Number, p.Plate,
                    project.Plates.Count > 1 ? project.PlateLabel(p.Plate) : project.Title, project.Plates.Count > 1,
                    p.Status, p.For, p.Printer, r.Printers.ToList(),
                    moves == null ? "" : string.Join(", ", moves.Select(kv => $"T{kv.Key}→T{kv.Value}")),
                    pl.EstimatedSeconds, pl.WeightG, pl.Filaments.Select(f => f.Color).ToList(),
                    Path.GetRelativePath(project.Folder, project.PlateThumbnail(p.Plate)), p.Order, p.Started, p.Status == "queued" ? p.StartAt : null));
            }
        }
        return items.OrderBy(i => i.Status == "printing" ? 0 : 1).ThenBy(i => i.StartAt == null).ThenBy(i => i.Order).ToList();
    }

    /// <summary>What every waiting plate, and the rest of the printing ones, still needs of each filament (the shopping list).</summary>
    public List<ShopNeed> Needs()
    {
        var list = new List<ShopNeed>();
        foreach (var r in _runs)
        {
            if (ProjectStore.Load(r.Folder) is not { } project) continue;
            foreach (var p in r.Plates.Where(p => p.Status != "done" && p.Plate < project.Plates.Count))
            {
                var vm = _printers.FirstOrDefault(x => x.Name == (p.Status == "printing" ? p.Printer : p.For));
                var moves = p.Moves is { Count: > 0 } own ? own : p.Status == "printing" || p.For == null ? null : MovesFor(r, p, p.For, project);
                var part = p.Status == "printing" ? 1 - Math.Clamp(vm?.Progress ?? 0, 0, 1) : 1;
                var label = project.Plates.Count > 1 ? $"{project.Title}, {project.PlateLabel(p.Plate)}" : project.Title;
                foreach (var f in project.Plates[p.Plate].Filaments)
                    list.Add(new ShopNeed(f.Type, SlicerProfiles.Pretty(f.Name), f.Color, f.WeightG * part, label,
                                          vm?.SpoolCodeFor(moves != null && moves.TryGetValue(f.Tool, out var to) ? to : f.Tool)));
            }
        }
        return list;
    }

    (RunInfo Run, RunPlate Plate) Find(string folder, int plate)
    {
        var run = _runs.FirstOrDefault(r => Path.GetFileName(r.Folder) == folder)
                  ?? throw new InvalidOperationException("That project has nothing in the queue any more.");
        var rp = run.Plates.FirstOrDefault(p => p.Plate == plate && p.Status == "queued")
                 ?? throw new InvalidOperationException("That plate isn't waiting any more (it may have started).");
        return (run, rp);
    }

    /// <summary>
    /// Moves a plate one place up (-1) or down (+1) among the plates waiting for the same printer (or the same pool).
    /// A plate with a start time is always first (<see cref="NextFor"/>), so nothing passes it.
    /// </summary>
    public void MoveInQueue(string folder, int plate, int delta)
    {
        var (run, rp) = Find(folder, plate);
        // A printer's queue spans projects; a project's pool ("any free printer") is its own list.
        var group = _runs.Where(r => rp.For != null || r == run)
                         .SelectMany(r => r.Plates.Where(p => p.Status == "queued" && p.For == rp.For).Select(p => (Run: r, Plate: p)))
                         .OrderBy(x => x.Plate.StartAt == null).ThenBy(x => x.Plate.Order).ToList();
        var i = group.FindIndex(x => x.Plate == rp);
        var j = i + Math.Sign(delta);
        if (i < 0 || j < 0 || j >= group.Count) return;
        var other = group[j];
        if (rp.StartAt != null || other.Plate.StartAt != null) return;   // a plate with a start time stays first
        (rp.Order, other.Plate.Order) = (other.Plate.Order, rp.Order);
        if (rp.Order == other.Plate.Order) rp.Order += Math.Sign(delta) * 0.5;
        Save(run);
        if (other.Run != run) Save(other.Run);
    }

    /// <summary>Gives a plate to another printer (null = any free printer of its project's pool): it goes to the end of
    /// that queue. Toolhead picks were made for the old printer's spools, so they're dropped.</summary>
    public void Reassign(string folder, int plate, string? printer)
    {
        var (run, rp) = Find(folder, plate);
        if (rp.For == printer) return;
        if (printer == null && run.Printers.Count == 0)
            throw new InvalidOperationException("No printers take plates from this project's pool. Pick a printer instead.");
        rp.For = printer;
        rp.StartAt = null;
        rp.Moves = null;
        rp.Order = NextOrder();
        Save(run);
    }

    /// <summary>Takes a waiting plate off the queue.</summary>
    public void RemoveFromQueue(string folder, int plate)
    {
        var (run, rp) = Find(folder, plate);
        run.Plates.Remove(rp);
        if (run.Plates.All(x => x.Status == "done")) run.Plates.ForEach(x => x.Status = "done");
        Save(run);
    }

    /// <summary>Starts this waiting plate on the printer now (the Queue tab's Start now, after the bed check).</summary>
    public async Task<string> StartNowAsync(string folder, int plate, PrinterViewModel printer, string origin)
    {
        var (run, rp) = Find(folder, plate);
        if (!printer.CanStartPrint) throw new MoonrakerException($"{printer.Name} isn't ready (it's {printer.StatusText.ToLowerInvariant()})");
        if (rp.For != null && rp.For != printer.Name) { rp.For = printer.Name; rp.Moves = null; }
        printer.SetNextUp("Starting…", null, null);
        try { return (await StartPlateAsync(run, rp, printer, origin)).Remote; }
        catch { RefreshBanners(); throw; }
    }

    // ---- a print ended ----------------------------------------------------------------------

    bool OnJobEnded(PrinterViewModel printer, string file, string state, double seconds, double filamentMm)
    {
        foreach (var run in _runs)
        {
            var rp = run.Plates.FirstOrDefault(x => x.Status == "printing" && x.Printer == printer.Name
                                                    && string.Equals(x.RemoteFile, file, StringComparison.OrdinalIgnoreCase));
            if (rp == null) continue;

            var project = ProjectStore.Load(run.Folder);
            var plateName = project == null ? $"Plate {rp.Plate + 1}"
                          : project.Plates.Count > 1 ? PlateLabel(project, rp.Plate) : project.Name;
            var projectName = project?.Name ?? Path.GetFileName(run.Folder);

            if (state == "complete")
            {
                rp.Status = "done";
                if (ProjectStore.RecordPrint(run.Folder, rp.Plate, printer.Name, seconds, filamentMm, Path.GetFileName(file), rp))
                {
                    // Its printer's card asks: keep these settings for the Library? (newest last; one ask per plate)
                    App.Settings.KeepAsks.RemoveAll(a => a.Folder == run.Folder && a.Plate == rp.Plate);
                    App.Settings.KeepAsks.Add(new KeepAsk { Folder = run.Folder, Plate = rp.Plate, Printer = printer.Name });
                }
                Save(run);
                var left = WaitingFor(printer.Name);
                var runLeft = run.Queued + run.Plates.Count(x => x.Status == "printing");
                if (left > 0)
                    printer.RaiseAlert(AlertKind.PlateDone, $"{plateName} done on {printer.Name}",
                        $"{projectName}: saved in its history. {left} plate{(left == 1 ? "" : "s")} waiting for {printer.Name}: clear the bed, then start the next one.");
                else if (runLeft == 0 && project?.Plates.Count > 1 && !rp.Single)
                    printer.RaiseAlert(AlertKind.Finished, $"{projectName} is done!", $"Every queued plate printed. The last one finished on {printer.Name}.");
                else
                    printer.RaiseAlert(AlertKind.Finished, $"{plateName} finished",
                        $"Done on {printer.Name}. Printed well? Keep its settings on {printer.Name}'s card.");
            }
            else if (rp.Single)
            {
                // Printed straight from its window: nothing to go back to.
                rp.Status = "done";
                Save(run);
                if (state == "cancelled")
                    printer.RaiseAlert(AlertKind.Cancelled, $"{plateName} was cancelled", $"On {printer.Name}.");
                else
                    printer.RaiseAlert(AlertKind.Failed, $"{plateName} failed", $"On {printer.Name}.");
            }
            else
            {
                // From the queue: back at the front of that printer's queue (remove it in the Queue tab if it shouldn't be).
                (rp.Status, rp.Printer, rp.RemoteFile, rp.Started) = ("queued", null, "", null);
                rp.For ??= run.Printers.Contains(printer.Name) ? null : printer.Name;
                rp.Order = FrontOrder();
                Save(run);
                var where = rp.For == null ? $"{projectName}'s pool" : $"{printer.Name}'s queue";
                if (state == "cancelled")
                    printer.RaiseAlert(AlertKind.Cancelled, $"{plateName} was cancelled", $"On {printer.Name}. It's back at the front of {where}.");
                else
                    printer.RaiseAlert(AlertKind.Failed, $"{plateName} failed", $"On {printer.Name}. It's back at the front of {where}.");
            }
            return true;
        }
        return false;
    }

    /// <summary>Printer cards: "Next: Plate 6 · Nutcracker (3h 47m) · 2 more waiting" for idle printers with plates waiting.</summary>
    public void RefreshBanners()
    {
        if (App.Settings.IsClient) return;   // a client shows the server's banners (App.SyncStatusAsync)
        RefreshKeepAsks();
        foreach (var p in _printers)
        {
            var next = NextFor(p.Name);
            if (next == null || p.PrintState is "printing" or "paused") { p.SetNextUp(null, null, null); continue; }
            var project = ProjectStore.Load(next.Value.Run.Folder);
            var plate = next.Value.Plate.Plate;
            var what = project == null ? $"plate {plate + 1}"
                     : project.Plates.Count > 1 && plate < project.Plates.Count ? $"{project.PlateLabel(plate)} · {project.Title}"
                     : project.Title;
            var secs = project != null && plate < project.Plates.Count ? project.Plates[plate].EstimatedSeconds : 0;
            var more = WaitingFor(p.Name) - 1;
            var picture = project != null && plate < project.Plates.Count ? Picture(project.PlateThumbnail(plate)) : null;
            if (next.Value.Plate.StartAt is { } at)
            {
                p.SetNextUp($"Starts {StartLater.Say(at, DateTime.Now)}: {what}" + (secs > 0 ? $" ({Dur(secs)})" : "") + ". Keep the bed clear.",
                    () => StartNextOn(p), OpenQueue, picture);
                continue;
            }
            p.SetNextUp($"Next: {what}" + (secs > 0 ? $" ({Dur(secs)})" : "") + (more > 0 ? $" · {more} more waiting" : "")
                        + ". Clear the bed, then start it.",
                () => StartNextOn(p), OpenQueue, picture,
                // A plate of the pool has no printer of its own yet: the Queue gives it one.
                next.Value.Plate.For == p.Name ? anchor => Views.StartLaterPopup.Show(anchor, p.Name, secs, at =>
                {
                    try { SetStart(Path.GetFileName(next.Value.Run.Folder), plate, at); }
                    catch (Exception e) { p.RaiseAlert(AlertKind.Problem, $"{p.Name}: no start time was set", PlainError.Text(e)); }
                    RefreshBanners();
                }) : null);
        }
    }

    readonly Dictionary<string, (DateTime Written, System.Windows.Media.ImageSource? Image)> _pictures = new();

    /// <summary>A plate's picture for the printer card, read once.</summary>
    System.Windows.Media.ImageSource? Picture(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var written = File.GetLastWriteTimeUtc(path);
            if (_pictures.TryGetValue(path, out var known) && known.Written == written) return known.Image;
            var b = new System.Windows.Media.Imaging.BitmapImage();
            b.BeginInit();
            b.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            b.StreamSource = new MemoryStream(File.ReadAllBytes(path));
            b.DecodePixelWidth = 256;
            b.EndInit();
            b.Freeze();
            _pictures[path] = (written, b);
            return b;
        }
        catch { return null; }
    }

    /// <summary>
    /// Each printer's card asks about its newest Library print that finished well: Keep its settings (Print again uses
    /// them, and a click on its Library card opens the print window) or Don't keep. Asks whose print no longer waits go.
    /// </summary>
    public void RefreshKeepAsks()
    {
        if (App.Settings.IsClient) return;
        var items = KeepItems(App.Settings, _printers, out var changed);
        if (changed) App.Settings.Save();
        foreach (var p in _printers)
        {
            if (items.FirstOrDefault(i => i.Printer == p.Name) is not { } item) { p.SetKeepAsk(null, null, null); continue; }
            p.SetKeepAsk(item.Text, () => Answer(item.Folder, item.Plate, keep: true), () => Answer(item.Folder, item.Plate, keep: false));
        }
    }

    /// <summary>The asks to show on the printers' cards now (newest per printer), for the server's status. Drops asks whose print went.</summary>
    public List<KeepItem> KeepList()
    {
        if (App.Settings.IsClient) return new();
        var items = KeepItems(App.Settings, _printers, out var changed);
        if (changed) App.Settings.Save();
        return items;
    }

    /// <summary>The asks still waiting: drops ones whose project, plate or waiting print is gone (changed = any dropped).</summary>
    internal static List<KeepAsk> LiveKeepAsks(AppSettings s, out bool changed)
    {
        var asks = s.KeepAsks;
        var gone = asks.Where(a => ProjectStore.Load(a.Folder) is not { } pr || a.Plate >= pr.Plates.Count || pr.Plates[a.Plate].ToKeep == null).ToList();
        foreach (var a in gone) asks.Remove(a);
        changed = gone.Count > 0;
        return asks;
    }

    /// <summary>One item per printer with a waiting ask: its newest, with the card's line (project title only, never a path).</summary>
    internal static List<KeepItem> KeepItems(AppSettings s, IEnumerable<PrinterViewModel> printers, out bool changed)
    {
        var asks = LiveKeepAsks(s, out changed);
        var items = new List<KeepItem>();
        foreach (var p in printers)
        {
            var mine = asks.Where(a => a.Printer == p.Name).ToList();
            if (mine.Count == 0) continue;
            var ask = mine[^1];
            var project = ProjectStore.Load(ask.Folder)!;
            var what = project.Plates.Count > 1 ? $"{project.PlateLabel(ask.Plate)} · {project.Title}" : project.Title;
            var more = mine.Count - 1;
            items.Add(new KeepItem(p.Name, $"Printed well? Keep the settings {what} printed with" + (more > 0 ? $" · {more} more waiting" : ""),
                Path.GetFileName(ask.Folder), ask.Plate));
        }
        return items;
    }

    /// <summary>Keep or Don't keep the print waiting on that project's plate, or drop the ask; false when none waits for it.</summary>
    public bool Answer(string folder, int plate, bool keep)
    {
        if (!AnswerKeep(App.Settings, folder, plate, keep)) return false;
        RefreshKeepAsks();
        Changed?.Invoke(folder);
        return true;
    }

    /// <summary>The answer itself with no cards touched: folder is the project's folder name. False when no ask waits for it.</summary>
    internal static bool AnswerKeep(AppSettings s, string folder, int plate, bool keep, bool save = true)
    {
        var ask = s.KeepAsks.FirstOrDefault(a => string.Equals(Path.GetFileName(a.Folder), folder, StringComparison.OrdinalIgnoreCase) && a.Plate == plate);
        if (ask == null) return false;
        try
        {
            if (keep) { ProjectStore.KeepPrint(ask.Folder, ask.Plate); JournalKept(ask); }
            else ProjectStore.DontKeepPrint(ask.Folder, ask.Plate);
        }
        catch (Exception e) { Log.Warn($"{Path.GetFileName(ask.Folder)}: couldn't {(keep ? "keep" : "drop")} what plate {ask.Plate + 1} printed with", e); }
        s.KeepAsks.Remove(ask);
        if (save) s.Save();
        return true;
    }

    /// <summary>Keeping a print's settings says it came out well: the journal's thumb goes up.</summary>
    static void JournalKept(KeepAsk ask)
    {
        if (App.Journal != null && ProjectStore.Load(ask.Folder)?.History.LastOrDefault(h => h.Plate == ask.Plate) is { } h) App.Journal.Rated(h.Printer, h.Gcode, h.Date, 5, null);
    }

    static void OpenQueue()
    {
        if (System.Windows.Application.Current.MainWindow is MainWindow main) main.ShowQueue();
    }

    static string Dur(double s)
    {
        var t = TimeSpan.FromSeconds(s);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m";
    }
}
