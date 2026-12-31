using System.IO;
using System.Windows;
using ForgeControl.ViewModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace ForgeControl.Services;

// ---- Printing and saving from a client -----------------------------------------------------------
public sealed record PlanRequest(string Folder, int Plate, string Printer, Dictionary<int, int>? Moves = null, string? Process = null,
                                  List<int>? FineTools = null, int? FineHead = null, bool Again = false);
public sealed record PlanReply(string Action, string Summary, string? Problem, bool HasProject, bool HasSlicer);
/// <summary>After: what the printer does with the filament when it finishes (AfterPrint: leave, unload, eject; 0.1.0-alpha.50).</summary>
public sealed record PrintRequest(string Folder, int Plate, string Printer, Dictionary<int, int>? Moves = null, string? Process = null,
                                  string? After = null, List<int>? FineTools = null, int? FineHead = null, bool Again = false,
                                  PrintOptionPick? Options = null);
public sealed record PrintReply(string RemoteFile, string Printer);
public sealed record PendingJob(string Id, string Printer, string Name, DateTime Started, DateTime? Ended, double PrintSeconds,
                                string Slicer, double LayerHeight, List<FilamentInfo> Filaments, string? ReprintOf, bool HasCover);
public sealed record SaveRequest(string Mode, string Name, string Notes, string? Project);
public sealed record SaveReply(string Folder, string Message);
public sealed record PrinterRenameRequest(string Host, string Name);
public sealed record PrinterRenameReply(bool Ok, string Message);

// ---- Plate runs, rename and import from a client; one status feed -------------------------------
public sealed record QueueRequest(string Folder, int Plate, string Printer, Dictionary<int, int>? Moves = null, string? Process = null,
                                   List<int>? FineTools = null, int? FineHead = null, bool Again = false, PrintOptionPick? Options = null);
public sealed record QueueReply(int Waiting);
public sealed record PoolRequest(string Folder, List<int> Plates, List<string> Printers, Dictionary<string, Dictionary<int, int>>? Moves = null);
public sealed record PoolReply(List<string> Log, List<PrintReply> Started);
public sealed record PrinterRequest(string Printer);
/// <summary>The Queue tab on a client: "up", "down", "assign" (Printer; null = any free printer) "remove" or "startat" (At; null = no longer).</summary>
public sealed record QueueEditRequest(string Action, string Folder, int Plate, string? Printer = null, DateTime? At = null);
/// <summary>Dry a spool on a printer's bed; Hours 0 stops it.</summary>
public sealed record BedDryRequest(string Printer, int Temp, int Hours);
public sealed record QueueStartRequest(string Folder, int Plate, string Printer);
public sealed record RenameRequest(string Name);
public sealed record MoveRequest(int Number);
public sealed record CollectionsRequest(List<string> Collections);
public sealed record RateRequest(long DateTicks, string Printer, int Plate, int? Rating, string? Note);
public sealed record ImportRequest(string Upload, string? Name, string? AddTo, List<string> Sliced, List<string> Models, List<string> PlateNames,
                                   List<SourceFile>? Sources = null, string? Notes = null, string? ToFix = null);
public sealed record ImportSharedRequest(string Upload, string File);
public sealed record ProjectDetail(HubProject Project, RunInfo? Run);
/// <summary>Per printer: who started what's on it now (null = not the app: the slicer or the printer's screen),
/// which PC gets pop-ups for prints like that, and the "start the next plate" banner.</summary>
public sealed record PrinterStatus(string Name, string? Origin, string PopsUpOn, string? NextUp, string? BedDry = null);
/// <summary>POST /api/keep/answer from a paired PC: the project's folder name, its plate, and Keep (true) or Don't keep.</summary>
public sealed record KeepAnswer(string Folder, int Plate, bool Keep);
public sealed record HubStatus(List<PendingJob> Pending, List<PrinterStatus> Printers, string Version = "", int Queued = 0)
{
    /// <summary>The Keep / Don't keep asks waiting on the printer cards; null from an older server that doesn't send them.</summary>
    public List<KeepItem>? Keep { get; init; }
    /// <summary>The ask for a printer's card, or null (none waiting, or an older server): the client shows nothing, no error.</summary>
    public KeepItem? AskFor(string printer) => Keep?.FirstOrDefault(k => k.Printer == printer);
}

/// <summary>Who started the print now on each printer (a paired PC's name, or "" for the server itself). No entry: not the app.</summary>
public static class JobOrigins
{
    public const string Server = "";
    const char Sep = '\u001f';
    static Dictionary<string, string> Map => App.Settings.JobOrigins;
    /// <summary>Kept with the file started, so an entry left from a print that ended while the app was closed doesn't
    /// claim the next one (the slicer's or the printer screen's).</summary>
    public static void Set(string printer, string origin, string file)
    {
        lock (Map) Map[printer] = origin + Sep + file;
        try { App.Settings.Save(); } catch { }
    }
    public static string? Get(string printer)
    {
        string? v;
        lock (Map) if (!Map.TryGetValue(printer, out v)) return null;
        var i = v.IndexOf(Sep);
        if (i < 0) return v;
        var file = v[(i + 1)..];
        var now = (Application.Current as App)?.Printers.FirstOrDefault(p => p.Name == printer)?.CurrentFile ?? "";
        return now.Length > 0 && !string.Equals(now, file, StringComparison.OrdinalIgnoreCase) ? null : v[..i];
    }
    public static void Clear(string printer)
    {
        bool removed;
        lock (Map) removed = Map.Remove(printer);
        if (removed) try { App.Settings.Save(); } catch { }
    }
    /// <summary>The PC that gets the pop-up for prints not started from the app ("" = the server).</summary>
    public static string PopupPc(string printer) =>
        App.Settings.PopupPc.TryGetValue(printer, out var pc) && App.Settings.Clients.Any(c => c.Name == pc) ? pc : Server;
}

/// <summary>The server does the work clients ask for: plan / re-slice / print, and saving finished prints.</summary>
public static class HubActions
{
    static App TheApp => (App)Application.Current;

    /// <summary>A printer by name, or by a name it had before it was renamed (a PC that hasn't caught up yet).</summary>
    static PrinterViewModel? Find(string? name) =>
        name == null ? null : TheApp.Printers.FirstOrDefault(x => x.Name == name) ?? TheApp.Printers.FirstOrDefault(x => x.Name == App.Settings.CurrentPrinterName(name));

    /// <summary>Runs on the UI thread (printers, the Gallery runs and windows live there).</summary>
    static Task<T> Ui<T>(Func<Task<T>> f) => Application.Current.Dispatcher.InvokeAsync(f).Task.Unwrap();
    static Task<T> Ui<T>(Func<T> f) => Application.Current.Dispatcher.InvokeAsync(f).Task;

    static IResult Fail(string message, int status = 400) => Results.Json(new HubError(message), statusCode: status);

    static ProjectInfo? Project(AppSettings s, string folder)
    {
        var root = s.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || folder.Contains("..") || folder.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
        return ProjectStore.Load(Path.Combine(root, folder));
    }

    public static void Map(WebApplication app, AppSettings s, Func<HttpContext, string> who)
    {
        // The Spools tab on a client: the server's list, and changes to it.
        app.MapGet("/api/spools", () => Ui(() => App.Spools.All.ToList()));
        app.MapPost("/api/spools/edit", async (SpoolEdit e) =>
        {
            try { return Results.Json(new SaveReply("", await Ui(() => App.Spools.EditAsync(e, ((App)Application.Current).Printers)))); }
            catch (Exception ex) { return Fail(ex.Message); }
        });
        app.MapGet("/api/humidity", (int? days) => Ui(() => App.Humidity.Since(DateTime.Now.AddDays(-Math.Clamp(days ?? 7, 1, 60)))));
        // The journal, printer care and the shopping list: the server keeps them, PCs and phones read them here.
        app.MapGet("/api/journal", (string? filament, string? show, int? skip, int? take) =>
            Ui(() => App.Journal.Page(filament, show, Math.Max(0, skip ?? 0), Math.Clamp(take ?? 40, 1, 200))));
        app.MapGet("/api/journal/picture", async (string id, bool? first) =>
            await Ui(() => App.Journal.Find(id)) is { } e && await Task.Run(() => PrintJournal.Picture(e, first == true)) is { } jpg
                ? Results.File(jpg, "image/jpeg") : Results.NotFound());
        app.MapPost("/api/journal/edit", (JournalEdit e) => Ui<IResult>(() =>
        {
            try { return Results.Json(new SaveReply("", App.Journal.Edit(e))); }
            catch (Exception ex) { return Fail(ex.Message, 404); }
        }));
        // Printed calibration tests, so a result can be entered on any paired PC.
        app.MapPost("/api/calibration/tests", (List<CalibrationJob> theirs) => Ui(() => { Calibration.Merge(theirs); return Calibration.Shared(); }));
        // What the color and blend cards measured: every paired PC has all of it.
        app.MapPost("/api/calibration/colors", (FilamentColors.Shared theirs) => { FilamentColors.Merge(theirs); return Results.Json(FilamentColors.Share()); });
        // The toolheads lined up from a print: the server sends the files, so it has to have them.
        app.MapPost("/api/calibration/alignment", (List<ToolheadAlign.Kept> theirs) => { ToolheadAlign.Merge(theirs); return Results.Json(ToolheadAlign.Share()); });
        app.MapGet("/api/care", () => Ui(() => App.Care.View(DateTime.Now)));
        app.MapPost("/api/care/edit", (CareEdit e) => Ui<IResult>(() =>
        {
            try { return Results.Json(new SaveReply("", App.Care.Edit(e, DateTime.Now))); }
            catch (Exception ex) { return Fail(ex.Message); }
        }));
        app.MapGet("/api/shopping", () => Ui(() => ShoppingList.Build(App.Runs.Needs(), App.Spools.All)));

        app.MapPost("/api/spools/size", (SpoolEdit e) => Ui<IResult>(() => { App.Spools.NoteSize(e.Code, e.Size); return Results.Json(new SaveReply("", "")); }));

        app.MapPost("/api/plan", async (PlanRequest r) =>
        {
            if (Project(s, r.Folder) is not { } p || r.Plate >= p.Plates.Count) return Fail("No such project.", 404);
            return await Ui<IResult>(async () =>
            {
                if (Find(r.Printer) is not { } printer) return Fail($"The server has no printer called {r.Printer}.");
                if (r.Again) p = ProjectStore.AsPrinted(p, r.Plate);
                // Changed in the slicer since it was sliced: made again here first, as on the server's own Print window.
                try { if (await Reslicer.UpdateFromSavedAsync(p, r.Plate, printer) is { } fresh) p = fresh; }
                catch (Exception e) { return Results.Json(new PlanReply("AsSliced", "", e.Message, true, SlicerProfiles.Exe != null)); }
                var plan = Reslicer.Plan(p, r.Plate, printer);
                Reslicer.AddPicks(plan, p, r.Plate, printer, r.Moves);
                Reslicer.AddProcess(plan, p, r.Plate, printer, r.Process);
                Reslicer.AddFineDetail(plan, p, r.Plate, printer, r.FineTools, r.FineHead, r.Moves);
                return Results.Json(new PlanReply(plan.Action.ToString(), plan.Summary + (plan.PicksProblem is { } pp ? "\n⚠ " + pp : ""),
                    plan.Problem, plan.SourceProject != null, SlicerProfiles.Exe != null));
            });
        });

        // Print a plate: the server re-slices if needed, uploads and starts it, and records it when it finishes.
        app.MapPost("/api/print", async (PrintRequest r, HttpContext ctx) =>
        {
            if (Project(s, r.Folder) is not { } p || r.Plate >= p.Plates.Count) return Fail("No such project.", 404);
            var from = who(ctx);
            try
            {
                return await Ui<IResult>(async () =>
                {
                    if (Find(r.Printer) is not { } printer) return Fail($"The server has no printer called {r.Printer}.");
                    if (!printer.CanStartPrint) return Fail($"{printer.Name} can't start a print right now ({Views.PrintProjectWindow.PrinterState(printer).ToLowerInvariant()}).", 409);
                    if (r.Again) p = ProjectStore.AsPrinted(p, r.Plate);
                    var plan = Reslicer.Plan(p, r.Plate, printer);
                    if (plan.Problem != null) return Fail(plan.Problem, 409);
                    var remote = await App.Runs.PrintOneAsync(p, r.Plate, printer, null, null, plan, from, r.Moves, r.Process, r.After, r.FineTools, r.FineHead, r.Options);
                    return Results.Json(new PrintReply(remote, printer.Name));
                });
            }
            catch (Exception e) { return Fail("Couldn't start the print: " + e.Message, 500); }
        });

        // Send a plate to MultiACE's preflight on a printer (0.1.0-alpha.50): nothing prints until it's started there.
        app.MapPost("/api/multiace-send", async (PrintRequest r, HttpContext ctx) =>
        {
            if (Project(s, r.Folder) is not { } p || r.Plate >= p.Plates.Count) return Fail("No such project.", 404);
            try
            {
                return await Ui<IResult>(async () =>
                {
                    if (Find(r.Printer) is not { } printer) return Fail($"The server has no printer called {r.Printer}.");
                    if (printer.Ace == null) return Fail($"{printer.Name} has no MultiACE.", 409);
                    if (r.Again) p = ProjectStore.AsPrinted(p, r.Plate);
                    var plan = Reslicer.Plan(p, r.Plate, printer);
                    if (plan.Problem != null) return Fail(plan.Problem, 409);
                    var name = await App.Runs.SendToMultiAceAsync(p, r.Plate, printer, null, null, plan, r.Process, r.FineTools, r.FineHead);
                    return Results.Json(new PrintReply(name, printer.Name));
                });
            }
            catch (Exception e) { return Fail("Couldn't send it to MultiACE: " + e.Message, 500); }
        });

        // A client adds the slicer project a plate was sliced from.
        app.MapPost("/api/projects/{folder}/slicer-project", async (string folder, HttpRequest req) =>
        {
            if (Project(s, folder) is not { } p || p.Plates.Count == 0) return Fail("No such project.", 404);
            var name = Path.GetFileName(req.Query["name"].ToString());
            if (!name.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return Fail("That isn't a .3mf file.");
            var tmp = Path.Combine(Path.GetTempPath(), "ForgeControl-" + Guid.NewGuid().ToString("N") + ".3mf");
            try
            {
                await using (var f = File.Create(tmp)) await req.Body.CopyToAsync(f);
                var plate = Math.Clamp(int.TryParse(req.Query["plate"], out var n) ? n : 0, 0, p.Plates.Count - 1);
                if (Reslicer.CheckProject(tmp, p.PlateGcode(plate)) is { } problem) return Fail(problem, 422);
                var dir = Path.Combine(p.Folder, "model");
                Directory.CreateDirectory(dir);
                File.Copy(tmp, Path.Combine(dir, name), true);
                ProjectStore.SetBedChosen(p.Folder);
                return Results.Json(new SaveReply(p.FolderName, $"Added {name}."));
            }
            finally { try { File.Delete(tmp); } catch { } }
        });

        // ---- finished prints waiting for Save to Gallery / Don't save -------------------------
        app.MapGet("/api/pending", () => Ui(() => PendingList(s)));

        // Everything a client polls for: finished prints to save, who started each print, the next-plate banners.
        app.MapGet("/api/status", () => Ui(() => new HubStatus(PendingList(s),
            TheApp.Printers.Select(pr => new PrinterStatus(pr.Name, JobOrigins.Get(pr.Name), JobOrigins.PopupPc(pr.Name),
                pr.HasNextUp ? pr.NextUpText : null, pr.BedDryText is { Length: > 0 } dry ? dry : null)).ToList(), Installer.Version, App.Runs.TotalWaiting) { Keep = App.Runs.KeepList() }));

        // A paired PC answers Keep / Don't keep on a printer's card: one answer there or here clears it on both PCs.
        app.MapPost("/api/keep/answer", (KeepAnswer r) => Ui<IResult>(() => AnswerKeep(r, App.Runs.Answer)));

        // The ForgeControl this server runs, for paired PCs to update themselves to.
        app.MapGet("/api/update", () => Environment.ProcessPath is { } exe && File.Exists(exe)
            ? Results.File(exe, "application/octet-stream", $"ForgeControl-Setup-{Installer.Version}.exe")
            : Fail("The server can't find its own program file.", 404));

        // ---- multi-plate projects ---------------------------------------------------------------
        app.MapGet("/api/projects/{folder}/detail", (string folder) => Ui<IResult>(() =>
        {
            if (Project(s, folder) is not { } p) return Fail("No such project.", 404);
            var run = App.Runs.RunFor(p.Folder) ?? PlateRuns.Load(p.Folder);
            if (run != null && run.Plates.All(x => x.Status == "done")) run = null;
            return Results.Json(new ProjectDetail(HubServer.Describe(p), run));
        }));

        // Plates shared by several printers: each free printer takes the longest one waiting.
        app.MapPost("/api/pool", async (PoolRequest r, HttpContext ctx) =>
        {
            if (Project(s, r.Folder) is not { } p) return Fail("No such project.", 404);
            var from = who(ctx);
            try
            {
                return await Ui<IResult>(async () =>
                {
                    var printers = r.Printers.Select(n => Find(n)).OfType<PrinterViewModel>().ToList();
                    if (printers.Count == 0) return Fail("None of those printers are on the server.");
                    var plates = r.Plates.Where(i => i >= 0 && i < p.Plates.Count).Distinct().ToList();
                    if (plates.Count == 0) return Fail("No plates chosen.");
                    var started = new List<PrintReply>();
                    var log = await App.Runs.StartPoolAsync(p, plates, printers, null, from, started, r.Moves);
                    return Results.Json(new PoolReply(log, started));
                });
            }
            catch (Exception e) { return Fail("Couldn't start: " + e.Message, 500); }
        });

        // "Add to queue" in a plate's window on a client: the plate waits for that printer.
        app.MapPost("/api/queue", async (QueueRequest r) =>
        {
            if (Project(s, r.Folder) is not { } p || r.Plate < 0 || r.Plate >= p.Plates.Count) return Fail("No such project.", 404);
            if (Find(r.Printer) == null) return Fail($"The server has no printer called {r.Printer}.");
            if (r.Again) p = ProjectStore.AsPrinted(p, r.Plate);
            return await Ui<IResult>(() => Results.Json(new QueueReply(App.Runs.Enqueue(p, r.Plate, r.Printer, r.Moves, r.Process, r.FineTools, r.FineHead, r.Options))));
        });

        // "Bed is clear, start next" / "Stop taking plates" from a client's printer card.
        app.MapPost("/api/runs/next", async (PrinterRequest r, HttpContext ctx) =>
        {
            var from = who(ctx);
            try
            {
                return await Ui<IResult>(async () =>
                {
                    if (Find(r.Printer) is not { } printer) return Fail($"The server has no printer called {r.Printer}.");
                    var remote = await App.Runs.StartNextOnAsync(printer, from);
                    return remote == null ? Fail("No plates are waiting for that printer.", 404) : Results.Json(new PrintReply(remote, printer.Name));
                });
            }
            catch (Exception e) { return Fail("Couldn't start the next plate: " + e.Message, 409); }
        });

        // ---- the Queue tab on a client ----------------------------------------------------------------
        app.MapGet("/api/queue/list", () => Ui(() => App.Runs.Snapshot()));

        app.MapPost("/api/queue/edit", (QueueEditRequest r) => Ui<IResult>(() =>
        {
            try
            {
                switch (r.Action)
                {
                    case "up": App.Runs.MoveInQueue(r.Folder, r.Plate, -1); break;
                    case "down": App.Runs.MoveInQueue(r.Folder, r.Plate, +1); break;
                    case "remove": App.Runs.RemoveFromQueue(r.Folder, r.Plate); break;
                    case "assign":
                        if (r.Printer != null && Find(r.Printer) == null) return Fail($"The server has no printer called {r.Printer}.");
                        App.Runs.Reassign(r.Folder, r.Plate, r.Printer);
                        break;
                    case "startat": App.Runs.SetStart(r.Folder, r.Plate, r.At?.ToLocalTime()); break;
                    default: return Fail("Unknown queue change.");
                }
                return Results.Json(new SaveReply(r.Folder, "Done."));
            }
            catch (InvalidOperationException e) { return Fail(e.Message, 409); }
        }));

        // Dry a spool on a printer's bed, from a client's dryer window.
        app.MapPost("/api/beddry", async (BedDryRequest r) =>
        {
            try
            {
                return await Ui<IResult>(async () =>
                {
                    if (r.Hours == 0) await App.BedDry.StopAsync(r.Printer);
                    else await App.BedDry.StartAsync(r.Printer, r.Temp, r.Hours);
                    return Results.Json(new SaveReply("", "Done."));
                });
            }
            catch (Exception e) { return Fail(e.Message, 409); }
        });

        app.MapPost("/api/queue/start", async (QueueStartRequest r, HttpContext ctx) =>
        {
            var from = who(ctx);
            try
            {
                return await Ui<IResult>(async () =>
                {
                    if (Find(r.Printer) is not { } printer) return Fail($"The server has no printer called {r.Printer}.");
                    var remote = await App.Runs.StartNowAsync(r.Folder, r.Plate, printer, from);
                    return Results.Json(new PrintReply(remote, printer.Name));
                });
            }
            catch (Exception e) { return Fail("Couldn't start it: " + e.Message, 409); }
        });

        // A paired PC renamed a printer: rename it here too (found by its address), so every PC calls it the same.
        app.MapPost("/api/printers/rename", (PrinterRenameRequest r) => Ui<IResult>(() =>
        {
            var why = TheApp.RenameFromClient(r.Host, r.Name);
            return Results.Json(new PrinterRenameReply(why == null, why ?? $"Renamed to {r.Name.Trim()}."));
        }));

        app.MapPost("/api/runs/leave", (PrinterRequest r) => Ui<IResult>(() =>
        {
            if (Find(r.Printer) is not { } printer) return Fail($"The server has no printer called {r.Printer}.");
            App.Runs.LeavePool(printer);
            return Results.Json(new SaveReply("", $"{printer.Name} won't take more plates."));
        }));

        app.MapPost("/api/projects/{folder}/clear-queue", (string folder) => Ui<IResult>(() =>
        {
            if (Project(s, folder) is not { } p) return Fail("No such project.", 404);
            App.Runs.CancelQueued(p.Folder);
            return Results.Json(new SaveReply(p.FolderName, "The waiting plates were taken off the queue."));
        }));

        // ---- rename and new projects from a client ------------------------------------------------
        app.MapPost("/api/projects/{folder}/rename", (string folder, RenameRequest r) => Ui<IResult>(() =>
        {
            if (Project(s, folder) is not { } p) return Fail("No such project.", 404);
            if (ProjectStore.SafeName(r.Name).Length == 0) return Fail("Give it a name.");
            if ((App.Runs.RunFor(p.Folder) ?? PlateRuns.Load(p.Folder)) is { } run && run.Plates.Any(x => x.Status != "done"))
                return Fail("Plates of it are printing or waiting. Rename it when they're done.", 409);
            var renamed = ProjectStore.Rename(p, r.Name.Trim());
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            return Results.Json(new SaveReply(renamed.FolderName, $"Renamed to {renamed.FolderName}."));
        }));

        // "Move to #…" from a client: the project takes that number, the ones between shift by one.
        app.MapPost("/api/projects/{folder}/move", (string folder, MoveRequest r) => Ui<IResult>(() =>
        {
            if (Project(s, folder) is not { } p) return Fail("No such project.", 404);
            try
            {
                var moved = ProjectStore.MoveTo(s.ProjectsFolder!, p.Folder, r.Number);
                Views.ProjectWindow.CloseFor(moved.Select(m => m.From));
                (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
                var mine = moved.FirstOrDefault(m => string.Equals(m.From, p.Folder, StringComparison.OrdinalIgnoreCase)).To ?? p.Folder;
                return Results.Json(new SaveReply(Path.GetFileName(mine), $"Moved to #{r.Number}."));
            }
            catch (InvalidOperationException e) { return Fail(e.Message, 409); }
        }));

        // A client puts a project in collections (Library → right-click → Collections).
        app.MapPost("/api/projects/{folder}/collections", (string folder, CollectionsRequest r) => Ui<IResult>(() =>
        {
            if (Project(s, folder) is not { } p) return Fail("No such project.", 404);
            try
            {
                ProjectStore.SetCollections(p.Folder, r.Collections);
                (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
                return Results.Json(new SaveReply(p.FolderName, "Done."));
            }
            catch (Exception e) { return Fail(e.Message, 409); }
        }));

        // The slicer saved the copy a client opened: it becomes the project's slicer file (the old one goes to modelackup).
        // A client rates a finished print (prints list → stars and note).
        app.MapPost("/api/projects/{folder}/rate", (string folder, RateRequest r) => Ui<IResult>(() =>
        {
            if (Project(s, folder) is not { } p) return Fail("No such project.", 404);
            var h = p.History.FirstOrDefault(x => x.Plate == r.Plate && x.Date.Ticks == r.DateTicks && x.Printer == r.Printer);
            if (h == null) return Fail("That print isn't in this project's history.", 404);
            try
            {
                ProjectStore.SetRating(p, h, r.Rating, r.Note);
                (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
                return Results.Json(new SaveReply(p.FolderName, "Rated."));
            }
            catch (Exception e) { return Fail(e.Message, 409); }
        }));

        app.MapPost("/api/projects/{folder}/slicer-file", async (string folder, HttpRequest req) =>
        {
            if (Project(s, folder) is not { } p) return Fail("No such project.", 404);
            var name = Path.GetFileName(req.Query["name"].ToString());
            if (!name.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return Fail("That isn't a .3mf file.");
            var dir = Path.Combine(p.Folder, "model");
            Directory.CreateDirectory(dir);
            var tmp = Path.Combine(dir, name + ".part");
            await using (var f = File.Create(tmp)) await req.Body.CopyToAsync(f);
            var target = Path.Combine(dir, name);
            ProjectStore.BackupModel(target);
            File.Move(tmp, target, true);
            File.AppendAllText(Path.Combine(p.Folder, "notes.md"), $"\n- {DateTime.Now:yyyy-MM-dd HH:mm}: slicer project {name} saved from another PC.\n");
            return Results.Json(new SaveReply(p.FolderName, $"Saved {name} in {p.FolderName}."));
        });

        // The project's slicer file, for "Open in slicer" on a client.
        app.MapGet("/api/projects/{folder}/slicer-file", (string folder) =>
        {
            if (Project(s, folder) is not { } p || ProjectStore.SlicerProjectFile(p) is not { } f)
                return Fail("This project has no slicer project (.3mf) saved with it.", 404);
            if (!ProjectStore.HasDesignersBed(p)) return Results.File(f, "application/octet-stream", Path.GetFileName(f));
            // With your bed type instead of its designer's, in a copy that goes once it's sent.
            var tmp = Path.Combine(Path.GetTempPath(), "ForgeControl-" + Guid.NewGuid().ToString("N") + ".3mf");
            File.Copy(f, tmp);
            try { ProjectConverter.UseYourBed(tmp); }
            catch (Exception e) { Log.Warn($"{p.FolderName}: couldn't set its bed type", e); File.Copy(f, tmp, true); }
            return Results.File(new FileStream(tmp, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.DeleteOnClose | FileOptions.Asynchronous),
                                "application/octet-stream", Path.GetFileName(f));
        });

        app.MapPost("/api/projects/{folder}/delete", (string folder) => Ui<IResult>(() =>
        {
            if (Project(s, folder) is not { } p) return Fail("No such project.", 404);
            if (App.Runs.RunFor(p.Folder) is { } r && r.Plates.Any(x => x.Status != "done"))
                return Fail("Plates of it are printing or waiting. Delete it when they're done.", 409);
            try { ProjectStore.Delete(p); }
            catch (Exception e) { return Fail("Couldn't delete it: " + e.Message, 409); }
            App.Settings.Save();
            (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
            return Results.Json(new SaveReply(p.FolderName, $"{p.FolderName} is in the Recycle Bin on {Environment.MachineName}."));
        }));

        // Sliced files and models come up one at a time, then /api/import turns them into a project.
        app.MapPost("/api/uploads/{id}", async (string id, HttpRequest req) =>
        {
            if (!IsUploadId(id)) return Fail("Bad upload.");
            var kind = req.Query["kind"].ToString() == "model" ? "model" : "sliced";
            var name = Path.GetFileName(req.Query["name"].ToString());
            if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return Fail("Bad file name.");
            var dir = Path.Combine(UploadRoot(id), kind);
            Directory.CreateDirectory(dir);
            await using (var f = File.Create(Path.Combine(dir, name))) await req.Body.CopyToAsync(f);
            return Results.Json(new SaveReply("", "Received."));
        });

        app.MapPost("/api/import", async (ImportRequest r) =>
        {
            if (!IsUploadId(r.Upload)) return Fail("Bad upload.");
            var root = s.ProjectsFolder;
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return Fail("The server has no Library folder.", 503);
            var dir = UploadRoot(r.Upload);
            try
            {
                string F(string kind, string n) => Path.Combine(dir, kind, Path.GetFileName(n));
                var sliced = r.Sliced.Select(n => F("sliced", n)).ToList();
                var models = r.Models.Select(n => F("model", n)).Where(File.Exists).ToList();
                // Sliced files make plates; a slicer project on its own makes a project with no plates yet.
                if (sliced.Any(f => !File.Exists(f)) || (sliced.Count == 0 && (models.Count == 0 || r.AddTo is { Length: > 0 })))
                    return Fail("Not all the files arrived. Try again.");
                var plates = sliced.Count == 0 ? new List<ImportedPlate>() : await Task.Run(() => PlateImporter.Read(sliced));
                if (sliced.Count > 0 && plates.Count == 0) return Fail("No plates found in those files.");
                if (r.PlateNames.Count == plates.Count)
                    for (var i = 0; i < plates.Count; i++)
                        if (r.PlateNames[i].Trim().Length > 0) plates[i].Name = r.PlateNames[i].Trim();
                ProjectInfo project;
                string message;
                if (r.AddTo is { Length: > 0 } add)
                {
                    if (Project(s, add) is not { } existing) return Fail("No such project.", 404);
                    await Task.Run(() => ProjectStore.AddPlates(existing, plates));
                    project = ProjectStore.Load(existing.Folder) ?? existing;
                    message = $"Added {plates.Count} plate{(plates.Count == 1 ? "" : "s")} to {project.FolderName}.";
                }
                else
                {
                    var name = r.Name?.Trim() ?? "";
                    if (ProjectStore.SafeName(name).Length == 0) return Fail("Give the project a name.");
                    var notes = r.Notes is { Length: > 0 } n ? (n.Length > 20000 ? n[..20000] : n) : "";
                    project = await Task.Run(() => ProjectStore.CreateFromPlates(root, name, plates, models, notes, r.ToFix));
                    message = $"Saved as {project.FolderName}.";
                    if (r.Sources is { Count: > 0 }) await Task.Run(() => ProjectStore.AddSources(project, r.Sources));
                }
                await Ui(() =>
                {
                    (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
                    Views.ProjectWindow.Refresh(project.Folder);
                    return true;
                });
                return Results.Json(new SaveReply(project.FolderName, message));
            }
            catch (Exception e) { return Fail("Couldn't save: " + e.Message, 500); }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        // Export for a client: the shared file is made here and streamed (deleted once sent).
        app.MapGet("/api/projects/{folder}/export", async (string folder, int? plate) =>
        {
            if (Project(s, folder) is not { } p) return Fail("No such project.", 404);
            var dir = Path.Combine(AppSettings.LocalFolder, "exports");
            Directory.CreateDirectory(dir);
            foreach (var old in Directory.EnumerateFiles(dir))
                try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-1)) File.Delete(old); } catch { }
            var file = Path.Combine(dir, Guid.NewGuid().ToString("N") + ProjectShare.Extension);
            try { await Task.Run(() => ProjectShare.Export(p, plate, file)); }
            catch (Exception e) { return Fail(e.Message, 409); }
            var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1 << 16, FileOptions.DeleteOnClose);
            return Results.Stream(stream, "application/zip", ProjectShare.FileName(p, plate));
        });

        // Import from a client: the shared file comes up through /api/uploads first.
        app.MapPost("/api/import-shared", async (ImportSharedRequest r) =>
        {
            if (!IsUploadId(r.Upload)) return Fail("Bad upload.");
            var root = s.ProjectsFolder;
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return Fail("The server has no Library folder.", 503);
            var dir = UploadRoot(r.Upload);
            try
            {
                var file = Path.Combine(dir, "sliced", Path.GetFileName(r.File));
                if (!File.Exists(file)) return Fail("The file didn't arrive. Try again.");
                var project = await Task.Run(() => ProjectShare.Import(root, file));
                await Ui(() => { (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown(); return true; });
                return Results.Json(new SaveReply(project.FolderName, $"Imported as #{project.Number} {project.Title}."));
            }
            catch (Exception e) { return Fail(e.Message, 422); }
            finally { try { Directory.Delete(dir, true); } catch { } }
        });

        app.MapGet("/api/pending/{id}/cover", (string id) =>
            Job(id) is { } j && File.Exists(j.CoverPath) ? Results.File(j.CoverPath, "image/png") : Results.NotFound());

        app.MapPost("/api/pending/{id}/discard", (string id) => Ui<IResult>(() =>
        {
            if (Job(id) is not { } j) return Fail("Already saved or dismissed.", 404);
            Printer(j)?.PendingHandled(j);
            if (Printer(j) == null) Staging.Discard(j);
            return Results.Json(new SaveReply("", "Not saved."));
        }));

        app.MapPost("/api/pending/{id}/save", async (string id, SaveRequest r) =>
        {
            var root = s.ProjectsFolder;
            if (string.IsNullOrEmpty(root)) return Fail("The server has no Library folder.", 503);
            if (Job(id) is not { } j) return Fail("Already saved or dismissed.", 404);
            try
            {
                if (!File.Exists(j.GcodePath) || !j.Info.GcodeComplete)
                    if (!await Staging.EnsureGcodeAsync(j)) return Fail($"Couldn't get the gcode from {j.Info.Printer}. Is it online?", 502);
                string folder, message;
                var existing = r.Project is { Length: > 0 } pf ? Project(s, pf) : null;
                if (r.Mode == "reprint" && existing != null)
                {
                    var plate = Math.Max(0, ProjectStore.PlateIndexOf(existing, j.Info.File, j.Info.GcodeSize));
                    ProjectStore.AddReprint(existing, j, r.Notes, plate);
                    (folder, message) = (existing.Folder, $"Added to {existing.FolderName}. It now has {existing.History.Count} prints.");
                }
                else if (r.Mode == "plate" && existing != null)
                {
                    var index = ProjectStore.AddPlateFromJob(existing, j, r.Notes);
                    (folder, message) = (existing.Folder, $"Added to {existing.FolderName} as plate {index + 1}.");
                }
                else
                {
                    if (ProjectStore.SafeName(r.Name).Length == 0) return Fail("Give it a name.");
                    var p = ProjectStore.SaveNew(root, j, r.Name, r.Notes, Array.Empty<string>());
                    (folder, message) = (p.Folder, $"Saved as {p.FolderName}.");
                }
                await Ui(() => { if (Printer(j) is { } pr) pr.PendingHandled(j); else Staging.Discard(j); return true; });
                return Results.Json(new SaveReply(Path.GetFileName(folder), message));
            }
            catch (Exception e) { return Fail("Couldn't save: " + e.Message, 500); }
        });
    }

    /// <summary>POST /api/keep/answer: keep or drop the settings a good Library print made; 404 when no such ask waits
    /// (answered on the other PC already, or gone).</summary>
    internal static IResult AnswerKeep(KeepAnswer r, Func<string, int, bool, bool> answer) =>
        answer(r.Folder, r.Plate, r.Keep)
            ? Results.Json(new SaveReply("", r.Keep ? "Kept." : "Not kept."))
            : Fail("That print isn't waiting for Keep any more.", 404);

    internal static List<PendingJob> PendingList(AppSettings s)
    {
        var root = s.ProjectsFolder;
        return TheApp.Printers.SelectMany(pr => Staging.Pending(pr.Name)).Select(j => new PendingJob(
            Path.GetFileName(j.Folder), j.Info.Printer, j.DisplayName, j.Info.Started, j.Info.Ended, j.Info.PrintSeconds,
            j.Info.Slicer, j.Info.LayerHeight, j.Info.Filaments,
            string.IsNullOrEmpty(root) ? null : ProjectStore.FindByGcode(root, j.Info.File, j.Info.GcodeSize)?.FolderName,
            File.Exists(j.CoverPath))).ToList();
    }

    static bool IsUploadId(string id) => id.Length == 32 && id.All(Uri.IsHexDigit);
    static string UploadRoot(string id) => Path.Combine(PlateImporter.TempRoot, "upload-" + id);

    static StagedJob? Job(string id) =>
        id.Contains("..") || id.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? null
        : StagedJob.Load(Path.Combine(Staging.Root, id)) is { Info.Status: "finished" } j ? j : null;

    static PrinterViewModel? Printer(StagedJob j) => TheApp.Printers.FirstOrDefault(p => p.Name == j.Info.Printer);
}
