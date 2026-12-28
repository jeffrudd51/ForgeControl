using System.Windows;
using System.Windows.Media;
using ForgeControl.ViewModels;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace ForgeControl.Services;

// ---- What the phone page reads -------------------------------------------------------------------
/// <summary>A toolhead: its temperature and filament, and the ACE slot feeding it (Ace/Slot null without one) so the
/// phone can set what's in the slot and load or unload it.</summary>
public sealed record PhoneTool(string Label, string Temp, string Target, bool Active, string Filament, string? Color,
                               int? Ace = null, int? Slot = null, string SlotLabel = "", bool SlotEmpty = true,
                               string Type = "", string Brand = "", string Subtype = "", string Grams = "");
/// <summary>A filament move in the printer's queue: waiting, running, done or failed.</summary>
public sealed record PhoneMove(string Label, string Status, string Error);
public sealed record PhonePrinter(string Name, bool Online, string Status, string Job, string JobSub, double Progress, string TimeLeft,
                                  string Eta, string Bed, string Chamber, bool CanPause, bool CanResume, bool CanCancel, bool Busy,
                                  string Error, string? NextUp, bool HasLight, bool LightOn, string Snapshot, string Stream,
                                  List<PhoneTool> Tools, bool CanStart, string? UsbSnapshot = null, string? UsbStream = null,
                                  bool CanMove = false, List<PhoneMove>? Moves = null,
                                  string? Ace = null, string? AceFile = null, bool AceBusy = false, PhoneSkip? Skip = null,
                                  string EjectNote = "");
/// <summary>One part of the running print for the phone's map: name, readable label, state, outline (flat x,y pairs, mm).</summary>
public sealed record PhoneSkipPart(string Name, string Label, bool Printing, bool Skipped, double[] Points);
/// <summary>The running print's parts for the phone (null when the file has no labels): the bed (mm) and which print it is.</summary>
public sealed record PhoneSkip(List<PhoneSkipPart> Parts, double MinX, double MinY, double MaxX, double MaxY, string File, string Start);
public sealed record PhoneSkipRequest(string Printer, string? Part, string? File, string? Start);
public sealed record PhoneStatus(string Server, string Version, List<PhonePrinter> Printers, int Queued, PhoneAlertSetup? Alerts,
                                 List<PendingJob>? Pending = null);
/// <summary>From the phone's filament sheet: "load", "unload", "unloadall" or "save" (with the slot's new filament).</summary>
public sealed record PhoneSlotRequest(string Printer, string Action, int Head, string? Material = null, string? Brand = null,
                                      string? Subtype = null, string? Color = null);
/// <summary>How this phone subscribes to phone alerts (null while they're off): the ntfy server, topic and Android link.</summary>
public sealed record PhoneAlertSetup(string Server, string Topic, string Link);
public sealed record PhoneActionRequest(string Printer, string Action);
public sealed record PhoneCheckRequest(string Folder, int Plate, string Printer, string? Process = null);
/// <summary>One filament a plate needs on a printer: the head it prints from, what's loaded there, ✓ or why not.</summary>
public sealed record PhoneCheckRow(int Tool, int Head, string NeedType, string NeedName, string? NeedColor, string Loaded,
                                   string? LoadedColor, bool Ok, string Verdict);
/// <summary>A plate on a printer before printing: what happens to the file, the filament check, and the toolhead
/// moves to print with (5th+ colours onto a free head with the same material), as the PC's Print window does.</summary>
public sealed record PhoneCheck(string Action, string Summary, string? Problem, List<PhoneCheckRow> Rows, Dictionary<int, int> Moves,
                                int Mismatches, bool CanStart, string State, string Sliced = "", List<string>? Processes = null);

/// <summary>
/// The phone page (<c>http://server:7130/phone</c>): a page for a phone on your Tailscale, paired with the same 6-digit
/// code as a PC (it's listed with the paired PCs and removed the same way). It shows each printer live, its camera,
/// the queue, and the buttons that matter away from a PC: pause, resume, cancel (tapped twice), the light and
/// "Bed is clear, start next". The page itself holds no data; everything it shows needs the phone's key.
/// </summary>
public static class PhoneServer
{
    /// <summary>The page itself: served to anyone who reaches the server (it asks for a pairing code first).</summary>
    public const string PagePath = "/phone";

    /// <summary>The pictures on the Make something cards: part of the app, no data.</summary>
    public const string MakeCards = "/phone/make/";

    /// <summary>On the UI thread; what goes wrong comes back in plain words (410: the make was closed, open it again).</summary>
    static async Task<IResult> Made(Func<IResult> f)
    {
        try { return await Ui(f); }
        catch (KeyNotFoundException e) { return Results.Json(new HubError(e.Message), statusCode: 410); }
        catch (Exception e) { return Results.Json(new HubError(PlainError.Text(e)), statusCode: 409); }
    }

    static App TheApp => (App)Application.Current;
    static Task<T> Ui<T>(Func<T> f) => Application.Current.Dispatcher.InvokeAsync(f).Task;

    public static void Map(WebApplication app, AppSettings s)
    {
        app.MapGet(PagePath, () => Results.Content(PhonePage.Html, "text/html; charset=utf-8"));
        app.MapGet(WallPage.Path, () => Results.Content(WallPage.Html, "text/html; charset=utf-8"));
        app.MapGet("/phone/icon.png", () => Results.File(Icon.Value, "image/png"));
        // Made on the UI thread (WPF drawing), once.
        foreach (var path in TouchIconPaths)
            app.MapGet(path, async () => Results.File(await Ui(() => TouchIcon.Value), "image/png"));

        app.MapGet("/api/phone/status", () => Ui(async Task<PhoneStatus> () =>
        {
            var printers = new List<PhonePrinter>();
            foreach (var p in TheApp.Printers.ToList()) printers.Add(await DescribeAsync(p, s));
            return new PhoneStatus(HubServer.HubName, Installer.Version, printers, App.Runs.TotalWaiting,
                PhoneAlerts.SubscribeLink(s) is { } link ? new PhoneAlertSetup(PhoneAlerts.ServerName(s), s.Notifications.PhoneTopic!, link) : null,
                HubActions.PendingList(s));
        }).Unwrap());

        app.MapPost("/api/phone/skip", (PhoneSkipRequest r, HttpContext ctx) => Ui(async Task<IResult> () =>
        {
            if (TheApp.Printers.FirstOrDefault(x => x.Name == r.Printer) is not { } p)
                return Results.Json(new HubError($"There's no printer called {r.Printer}."), statusCode: 404);
            var why = await SkipAsync(p, r);
            return why != null ? Results.Json(new HubError(why), statusCode: 409) : Results.Json(new SaveReply("", "Done."));
        }).Unwrap());

        app.MapPost("/api/phone/slot", (PhoneSlotRequest r, HttpContext ctx) => Ui(() => Slot(r, (ctx.Items["client"] as PairedClient)?.Name)).Unwrap());

        app.MapPost("/api/phone/check", (PhoneCheckRequest r) => Ui<IResult>(() => Check(r, s)));

        app.MapPost("/api/phone/webrtc/{printer}", (string printer, HttpRequest req) => RelayWebRtc(printer, req, s));

        // The Claude chat: read it (waits up to 25 s for something new after $rev), send, answer a question, stop, start again.
        app.MapGet("/api/phone/chat", async (int? rev) =>
        {
            var (view, waiter) = await Ui(() => (PhoneChat.View(), PhoneChat.Waiter));
            if (rev != view.Rev) return view;
            if (await Task.WhenAny(waiter, Task.Delay(25000)) == waiter) await Task.Delay(150);   // gather a burst of text
            return await Ui(PhoneChat.View);
        });
        app.MapPost("/api/phone/chat", (PhoneChatSend r, HttpContext ctx) => Ui<IResult>(() =>
            PhoneChat.Send(r, Who(ctx)) is { } why ? Results.Json(new HubError(why), statusCode: 409) : Results.Json(PhoneChat.View())));
        app.MapPost("/api/phone/chat/answer", (PhoneChatAnswer r, HttpContext ctx) => Ui<IResult>(() =>
            PhoneChat.Answer(r, Who(ctx)) is { } why ? Results.Json(new HubError(why), statusCode: 409) : Results.Json(PhoneChat.View())));
        app.MapPost("/api/phone/chat/stop", () => Ui(() => { PhoneChat.Stop(); return PhoneChat.View(); }));
        app.MapPost("/api/phone/chat/new", () => Ui(() => { PhoneChat.NewChat(); return PhoneChat.View(); }));

        // The Slice tab: a model goes up (or one is picked from the Library), is sliced here, and its plates saved to the Library.
        app.MapGet("/api/phone/slice", () => Ui(PhoneSlicer.View));
        app.MapGet("/api/phone/slice/options", () => Ui(PhoneSlicer.OptionsAsync).Unwrap());
        app.MapGet("/api/phone/slice/models", async () =>
            string.IsNullOrEmpty(s.ProjectsFolder) ? Results.Json(new List<PhoneSliceModel>())
                : Results.Json(await Task.Run(() => PhoneSlicer.Models(s.ProjectsFolder))));
        app.MapPost("/api/phone/slice/upload", async (HttpRequest req, HttpContext ctx) =>
        {
            var name = System.IO.Path.GetFileName(req.Query["name"].ToString()).Trim();
            if (name.Length == 0 || name.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0)
                return Results.Json(new HubError("Bad file name."), statusCode: 400);
            if (PhoneSlicer.FileProblem(name) is { } bad) return Results.Json(new HubError(bad), statusCode: 415);
            if (await Ui(() => PhoneSlicer.Busy)) return Results.Json(new HubError("A slice is running. Stop it or wait for it first."), statusCode: 409);
            var dir = await Ui(PhoneSlicer.NewFolder);
            var file = System.IO.Path.Combine(dir, name);
            try
            {
                await using (var f = System.IO.File.Create(file + ".part")) await req.Body.CopyToAsync(f, ctx.RequestAborted);
                System.IO.File.Move(file + ".part", file);
            }
            catch (Exception e)
            {
                try { System.IO.Directory.Delete(dir, true); } catch { }
                return Results.Json(new HubError("The file didn't arrive: " + e.Message), statusCode: 400);
            }
            var why = await Ui(() => PhoneSlicer.ChooseAsync(file, null, null, Who(ctx))).Unwrap();
            if (why != null) { try { System.IO.Directory.Delete(dir, true); } catch { } return Results.Json(new HubError(why), statusCode: 409); }
            return Results.Json(await Ui(PhoneSlicer.View));
        });
        app.MapPost("/api/phone/slice/library", async (PhoneSliceChoose r, HttpContext ctx) =>
        {
            var root = s.ProjectsFolder;
            if (string.IsNullOrEmpty(root) || r.Folder.Contains("..") || r.Folder.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0
                || ProjectStore.Load(System.IO.Path.Combine(root, r.Folder)) is not { } p)
                return Results.Json(new HubError("No such project."), statusCode: 404);
            if (PhoneSlicer.ModelOf(p) is not { } model) return Results.Json(new HubError("That project has no model to slice."), statusCode: 409);
            var why = await Ui(() => PhoneSlicer.ChooseAsync(model, p.FolderName, p.Title, Who(ctx))).Unwrap();
            return why != null ? Results.Json(new HubError(why), statusCode: 409) : Results.Json(await Ui(PhoneSlicer.View));
        });
        app.MapPost("/api/phone/slice/start", (PhoneSliceStart r, HttpContext ctx) => Ui<IResult>(() =>
            PhoneSlicer.Start(r, Who(ctx)) is { } why ? Results.Json(new HubError(why), statusCode: 409) : Results.Json(PhoneSlicer.View())));
        app.MapPost("/api/phone/slice/stop", () => Ui(() => { PhoneSlicer.Stop(); return PhoneSlicer.View(); }));
        app.MapPost("/api/phone/slice/clear", () => Ui(() =>
            PhoneSlicer.Busy ? Results.Json(new HubError("Stop the slice first."), statusCode: 409) : Results.Json(Clear())));
        app.MapGet("/api/phone/slice/plate/{n:int}", (int n) => Ui<IResult>(() =>
            PhoneSlicer.Picture(n) is { Length: > 0 } png ? Results.File(png, "image/png") : Results.NotFound()));
        app.MapPost("/api/phone/slice/save", async (PhoneSliceSave r, HttpContext ctx) =>
        {
            var root = s.ProjectsFolder;
            if (string.IsNullOrEmpty(root) || !System.IO.Directory.Exists(root))
                return Results.Json(new HubError("The server has no Library folder."), statusCode: 503);
            try
            {
                var folder = await Ui(() => PhoneSlicer.SaveAsync(r, root, Who(ctx))).Unwrap();
                await Ui(() =>
                {
                    (Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
                    Views.ProjectWindow.Refresh(System.IO.Path.Combine(root, folder));
                    return true;
                });
                return Results.Json(new SaveReply(folder, $"Saved in the Library as {folder}."));
            }
            catch (Exception e) { return Results.Json(new HubError(e.Message), statusCode: 409); }
        });

        // Fix my print: a journal's print goes to the Claude chat with its real settings and the phone's photos.
        app.MapPost("/api/phone/fix", (PhoneFixRequest r, HttpContext ctx) => Ui<IResult>(() =>
            FixPrint.FromPhone(r, App.Journal, Who(ctx)) is { } why ? Results.Json(new HubError(why), statusCode: 409) : Results.Json(PhoneChat.View())));

        // Make something on the phone: the list, then one make's rows and picture as they change, then the slice.
        app.MapGet("/api/phone/make", () => Results.Json(PhoneMaker.Groups()));
        app.MapGet(MakeCards + "{name}", async (string name) => await Ui(() => PhoneMaker.Card(name)) is { } jpg ? Results.File(jpg, "image/jpeg") : Results.NotFound());
        app.MapPost("/api/phone/make/open", (PhoneMakeOpen r) => Made(() => Results.Json(PhoneMaker.Start(r.Kind))));
        app.MapGet("/api/phone/make/view", (string id) => Made(() => Results.Json(PhoneMaker.View(id))));
        app.MapPost("/api/phone/make/set", (PhoneMakeSet r) => Made(() => Results.Json(PhoneMaker.Set(r))));
        app.MapGet("/api/phone/make/picture", (string id) => Made(() => PhoneMaker.Picture(id) is { } png ? Results.File(png, "image/png") : Results.NoContent()));
        app.MapPost("/api/phone/make/file", async (HttpRequest req, HttpContext ctx, string id, int row, string name) =>
        {
            string path;
            try { path = await PhoneMaker.SaveAsync(name, req.Body, ctx.RequestAborted); }
            catch (Exception e) { return Results.Json(new HubError(PlainError.Text(e)), statusCode: 400); }
            return await Made(() => Results.Json(PhoneMaker.Use(id, row, path)));
        });
        app.MapPost("/api/phone/make/start", (string id, HttpContext ctx) => Made(() =>
            PhoneMaker.Slice(id, Who(ctx)) is { } why ? Results.Json(new HubError(why), statusCode: 409) : Results.Json(PhoneSlicer.View())));

        app.MapPost("/api/phone/action", (PhoneActionRequest r, HttpContext ctx) => Ui<IResult>(() =>
        {
            if (TheApp.Printers.FirstOrDefault(x => x.Name == r.Printer) is not { } p)
                return Results.Json(new HubError($"There's no printer called {r.Printer}."), statusCode: 404);
            if (!p.PhoneAction(r.Action))
                return Results.Json(new HubError($"{p.Name} can't {r.Action} right now."), statusCode: 409);
            Log.Info($"Phone ({(ctx.Items["client"] as PairedClient)?.Name}): {r.Action} on {p.Name}");
            return Results.Json(new SaveReply("", "Done."));
        }));

        // The MultiACE update, as the card's button does it on the PC, with the newest firmware image (the phone has no
        // box for a link). It answers once the install has started; the card's line follows it.
        app.MapPost("/api/phone/ace-update", (PhoneActionRequest r, HttpContext ctx) => Ui(async Task<IResult> () =>
        {
            if (TheApp.Printers.FirstOrDefault(x => x.Name == r.Printer) is not { } p)
                return Results.Json(new HubError($"There's no printer called {r.Printer}."), statusCode: 404);
            if (await p.StartAceUpdateAsync() is { } why) return Results.Json(new HubError(why), statusCode: 409);
            Log.Info($"Phone ({Who(ctx)}): firmware update on {p.Name}");
            return Results.Json(new SaveReply("", "Started."));
        }).Unwrap());
    }

    static string? Who(HttpContext ctx) => (ctx.Items["client"] as PairedClient)?.Name;

    static PhoneSliceView Clear() { PhoneSlicer.Clear(); return PhoneSlicer.View(); }

    /// <summary>
    /// The phone's skip: the part name and the print are checked against the printer's state, never the page's word.
    /// Returns null when the printer confirmed, else the reason the page shows.
    /// </summary>
    public static async Task<string?> SkipAsync(PrinterViewModel p, PhoneSkipRequest r)
    {
        var result = await p.SkipPartAsync(r.Part ?? "", new SkipParts.PrintIdentity(r.File ?? "", r.Start ?? ""));
        return result.Ok ? null : result.Message;
    }

    static async Task<PhoneSkip?> SkipInfoAsync(PrinterViewModel p)
    {
        if (!p.HasSkipParts) return null;
        var id = await SkipParts.ShownIdentityAsync(p);
        var bed = p.SkipBed;
        var parts = p.SkipList.Select(x => new PhoneSkipPart(x.Name, x.Label, x.Printing, x.Skipped,
            x.Points.SelectMany(pt => new[] { pt.X, pt.Y }).ToArray())).ToList();
        return new PhoneSkip(parts, bed.MinX, bed.MinY, bed.MaxX, bed.MaxY, id.File, id.Start);
    }

    static async Task<PhonePrinter> DescribeAsync(PrinterViewModel p, AppSettings s)
    {
        var cfg = s.Printers.FirstOrDefault(c => c.Name == p.Name);
        var web = cfg == null ? "" : $"http://{cfg.Host}:{cfg.WebPort}";
        var skip = await SkipInfoAsync(p);
        return new PhonePrinter(p.Name, p.IsOnline, p.StatusText, p.HasJob ? p.JobTitle : "", p.HasJob ? p.JobSubtitle : "",
            p.Progress, p.TimeLeftText, p.EtaText, p.BedText, p.ChamberText, p.CanPause, p.CanResume, p.CanCancel, p.Busy,
            p.ErrorText, p.HasNextUp ? p.NextUpText : null, p.HasLight, p.LightOn,
            cfg == null ? "" : CameraFeed.SnapshotUrl(cfg.Host, cfg.WebPort, cfg.Kind).ToString(),
            cfg == null ? "" : CameraFeed.StreamUrl(cfg.Host, cfg.WebPort, kind: cfg.Kind).ToString(),
            p.Tools.Select(t => new PhoneTool(t.Label, t.TempText, t.TargetText, t.IsActive, t.HasFilament ? t.FilamentText : "",
                t.HasFilament && t.FilamentBrush is SolidColorBrush b ? $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}" : null,
                t.Slot?.AceIndex, t.Slot?.SlotIndex, t.SlotLabel, t.Slot?.IsEmpty ?? true, t.Slot?.Type ?? "", t.Slot?.Brand ?? "",
                t.Slot?.Subtype ?? "", t.FilamentGrams)).ToList(),
            p.CanStartPrint,
            // A USB camera plugged into the printer: the phone offers a switch to it.
            web.Length > 0 && p.IsU1 && p.HasUsbCamera ? web + "/webcam2/snapshot.jpg" : null,
            web.Length > 0 && p.IsU1 && p.HasUsbCamera ? web + "/webcam2/stream.mjpg" : null,
            p.CanMoveFilament, p.Moves.Select(m => new PhoneMove(m.Label, m.Status, m.Error)).ToList(),
            // MultiACE: the card's update line ("MultiACE 2.01 available", "Updating firmware…", a note), and the image it
            // installs, so the phone can ask before it starts.
            p.HasAceUpdate ? p.AceUpdateText : null, p.AceOfferFile, p.AceUpdating, skip, p.EjectNote);
    }

    /// <summary>The phone's filament sheet: set a slot's filament, load or unload a head, unload all. Moves go into the
    /// printer's own move queue, the same one the Filament window and the card show.</summary>
    static async Task<IResult> Slot(PhoneSlotRequest r, string? who)
    {
        if (TheApp.Printers.FirstOrDefault(x => x.Name == r.Printer) is not { } p)
            return Results.Json(new HubError($"There's no printer called {r.Printer}."), statusCode: 404);
        if (!p.IsOnline) return Results.Json(new HubError($"{p.Name} is offline."), statusCode: 409);
        var slot = r.Head >= 0 && r.Head < p.Tools.Count ? p.Tools[r.Head].Slot : null;
        if (r.Action != "unloadall" && slot == null)
            return Results.Json(new HubError($"T{r.Head} isn't fed by an ACE slot."), statusCode: 409);
        if (r.Action is "load" or "unload" or "unloadall" && !p.CanMoveFilament)
            return Results.Json(new HubError("Load and unload work when the print is finished."), statusCode: 409);
        switch (r.Action)
        {
            case "load":
                if (slot!.IsEmpty) return Results.Json(new HubError("There's no spool in that slot."), statusCode: 409);
                p.EnqueueLoad(slot.AceIndex, slot.SlotIndex, r.Head);
                break;
            case "unload": p.EnqueueUnload(r.Head); break;
            case "unloadall": p.UnloadAll(); break;
            case "save":
                try { await p.SaveSlotAsync(slot!.AceIndex, slot.SlotIndex, r.Material ?? "", r.Brand ?? "", r.Subtype ?? "", r.Color ?? ""); }
                catch (Exception e) { return Results.Json(new HubError("Couldn't save: " + e.Message), statusCode: 409); }
                break;
            default: return Results.Json(new HubError("Unknown filament action."), statusCode: 400);
        }
        Log.Info($"Phone ({who}): filament {r.Action} T{r.Head} on {p.Name}");
        return Results.Json(new SaveReply("", "Done."));
    }

    static string? Hex(Brush? b) => b is SolidColorBrush s ? $"#{s.Color.R:X2}{s.Color.G:X2}{s.Color.B:X2}" : null;

    static IResult Check(PhoneCheckRequest r, AppSettings s)
    {
        var root = s.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || r.Folder.Contains("..") || r.Folder.IndexOfAny(System.IO.Path.GetInvalidFileNameChars()) >= 0
            || ProjectStore.Load(System.IO.Path.Combine(root, r.Folder)) is not { } project || r.Plate < 0 || r.Plate >= project.Plates.Count)
            return Results.Json(new HubError("No such project."), statusCode: 404);
        if (TheApp.Printers.FirstOrDefault(x => x.Name == r.Printer) is not { } p)
            return Results.Json(new HubError($"There's no printer called {r.Printer}."), statusCode: 404);

        var needed = project.Plates[r.Plate].Filaments.OrderBy(f => f.Tool).ToList();
        var heads = p.Tools.Count > 0 ? p.Tools.Count : 4;
        var moves = new Dictionary<int, int>();
        static FilamentInfo On(FilamentInfo f, int head) => new() { Tool = head, Color = f.Color, WeightG = f.WeightG, Type = f.Type, Name = f.Name };
        int Target(FilamentInfo f) => moves.TryGetValue(f.Tool, out var h) ? h : f.Tool;
        bool Taken(FilamentInfo f, int h) => needed.Any(o => o != f && Target(o) == h);
        // A 5th+ colour (T4…) has no head of its own: a free head holding that material and nozzle, as the Print window picks.
        var gn = GcodeNozzles.Read(project.PlateGcode(r.Plate));
        foreach (var f in needed.Where(f => f.Tool >= heads))
            if (Enumerable.Range(0, heads).Where(h => !Taken(f, h) && gn.CanMove(f.Tool, p, h) && FilamentCheck.Compare(p, On(f, h)).Ok).Cast<int?>().FirstOrDefault() is { } free)
                moves[f.Tool] = free;
        // A spool that may not last the plate (or is too close to call), as the Print window warns.
        var shortOn = Views.PrintProjectWindow.ShortSpools(p, needed, moves);
        var rows = needed.Select(f =>
        {
            var to = Target(f);
            var m = FilamentCheck.Compare(p, On(f, to));
            var ok = m.Ok && to < heads;
            var verdict = to >= heads ? $"No toolhead with {f.Type} free for it" : m.Verdict;
            if (to < heads && shortOn.TryGetValue(to, out var s))
            {
                var backup = p.RunoutBackup(to);
                verdict += " · ⚠ " + Views.PrintProjectWindow.ShortText(s.Need, s.Left) +
                           (backup != null ? $". {backup} takes over if it runs out." : ", and nothing takes over if it runs out.");
            }
            return new PhoneCheckRow(f.Tool, to, f.Type, SlicerProfiles.Pretty(f.Name), f.Color, to < heads ? m.Loaded.Text : "",
                to < heads ? Hex(m.Loaded.Color) : null, ok, verdict);
        }).ToList();
        var plan = Reslicer.Plan(project, r.Plate, p);
        // Another print profile picked: re-sliced with it, as on the PC's Print window.
        Reslicer.AddProcess(plan, project, r.Plate, p, r.Process);
        List<string> mine;
        try { mine = ProjectConverter.Processes(); } catch { mine = new(); }
        return Results.Json(new PhoneCheck(plan.Action.ToString(), plan.Summary, plan.Problem, rows, moves, rows.Count(x => !x.Ok),
            p.CanStartPrint, Views.PrintProjectWindow.PrinterState(p), plan.Sliced.Process,
            Views.PrintProjectWindow.ProcessList(plan.Sliced.Process, mine)));
    }

    static readonly System.Net.Http.HttpClient Http =new() { Timeout = TimeSpan.FromSeconds(10) };

    /// <summary>
    /// The phone's live camera: WebRTC set-up messages passed to the printer's camera service and its answers back (the
    /// phone's page can't call the printer itself: another address). The video then goes straight from the printer to
    /// the phone over Tailscale: H.264, smooth at a fraction of MJPEG's data.
    /// </summary>
    static async Task<IResult> RelayWebRtc(string printer, HttpRequest req, AppSettings s)
    {
        var cfg = s.Printers.FirstOrDefault(c => c.Name == printer);
        if (cfg == null) return Results.Json(new HubError($"There's no printer called {printer}."), statusCode: 404);
        using var body = new System.IO.StreamReader(req.Body);
        var json = await body.ReadToEndAsync();
        if (json.Length > 64 * 1024) return Results.Json(new HubError("Too big."), statusCode: 413);
        try
        {
            var cam = req.Query["cam"] == "usb" ? "webcam2" : "webcam";
            using var r = await Http.PostAsync($"http://{cfg.Host}:{cfg.WebPort}/{cam}/webrtc",
                new System.Net.Http.StringContent(json, System.Text.Encoding.UTF8, "application/json"));
            var text = await r.Content.ReadAsStringAsync();
            return Results.Content(text.Length > 0 ? text : "{}", "application/json", statusCode: (int)r.StatusCode);
        }
        catch (Exception e) { return Results.Json(new HubError($"{printer}'s camera didn't answer: {e.Message}"), statusCode: 502); }
    }

    /// <summary>The app's icon for the phone's home screen.</summary>
    static readonly Lazy<byte[]> Icon = new(() =>
    {
        try
        {
            var res = Application.GetResourceStream(new Uri("pack://application:,,,/ForgeControl;component/Assets/app.png"));
            using var ms = new System.IO.MemoryStream();
            res!.Stream.CopyTo(ms);
            return ms.ToArray();
        }
        catch { return []; }
    });

    /// <summary>
    /// The home-screen icon for iPhones and iPads: 180×180 and square with no see-through corners (iOS rounds them
    /// itself and turns transparency black). The app icon's own dark background fills the corners.
    /// </summary>
    static readonly Lazy<byte[]> TouchIcon = new(() =>
    {
        try
        {
            if (Icon.Value.Length == 0) return [];
            var src = new System.Windows.Media.Imaging.BitmapImage();
            src.BeginInit();
            src.StreamSource = new System.IO.MemoryStream(Icon.Value);
            src.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            src.EndInit();
            const int size = 180;
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var bg = new LinearGradientBrush(Color.FromRgb(0x17, 0x1B, 0x22), Color.FromRgb(0x0A, 0x0C, 0x10), 90);
                dc.DrawRectangle(bg, null, new Rect(0, 0, size, size));
                dc.DrawImage(src, new Rect(0, 0, size, size));
            }
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var png = new System.Windows.Media.Imaging.PngBitmapEncoder();
            png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var ms = new System.IO.MemoryStream();
            png.Save(ms);
            return ms.ToArray();
        }
        catch (Exception e) { Log.Warn("Couldn't make the phone's home-screen icon", e); return Icon.Value; }
    });

    /// <summary>Where iOS looks for a home-screen icon: the page's link, and the site's root as a fallback.</summary>
    public static readonly string[] TouchIconPaths = { "/phone/apple-touch-icon.png", "/apple-touch-icon.png", "/apple-touch-icon-precomposed.png" };
}
