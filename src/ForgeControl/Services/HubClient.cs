using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;

namespace ForgeControl.Services;

/// <summary>A client PC talking to its hub over Tailscale.</summary>
public static class HubClient
{
    static readonly HttpClient Http = MakeHttp();

    static HttpClient MakeHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
        h.DefaultRequestHeaders.Add(HubServer.VersionHeader, Installer.Version);
        return h;
    }
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    /// <summary>"100.82.1.2" or "home-pc:7130" → http://100.82.1.2:7130</summary>
    public static Uri BaseUri(string address)
    {
        var a = address.Trim().TrimEnd('/');
        if (!a.Contains("://")) a = "http://" + a;
        var u = new Uri(a);
        return u.IsDefaultPort && !address.Contains(':') ? new UriBuilder(u) { Port = 7130 }.Uri : u;
    }

    public sealed class HubException(string message) : Exception(message);

    static async Task<string> Explain(HttpResponseMessage r)
    {
        ServerMove.Follow(r);   // "the server moved": use its new address from now on
        try { return (await r.Content.ReadFromJsonAsync<HubError>(Json))?.Error ?? $"The server answered {(int)r.StatusCode}."; }
        catch { return $"The server answered {(int)r.StatusCode}."; }
    }

    static string Unreachable(Exception e) => e switch
    {
        TaskCanceledException => "The server didn't answer (is that PC on, with ForgeControl running and Tailscale connected?).",
        HttpRequestException => "Can't reach the server (is that PC on, with ForgeControl running and Tailscale connected?).",
        _ => e.Message,
    };

    public static async Task<HubHello> HelloAsync(string address)
    {
        try
        {
            var h = await Http.GetFromJsonAsync<HubHello>(new Uri(BaseUri(address), "/api/hello"), Json);
            if (h?.App != "ForgeControl") throw new HubException("That address answered, but it isn't a ForgeControl server.");
            return h;
        }
        catch (HubException) { throw; }
        catch (Exception e) { throw new HubException(Unreachable(e)); }
    }

    public static async Task<PairReply> PairAsync(string address, string code, string name)
    {
        HttpResponseMessage r;
        try { r = await Http.PostAsJsonAsync(new Uri(BaseUri(address), "/api/pair"), new PairRequest(code, name), Json); }
        catch (Exception e) { throw new HubException(Unreachable(e)); }
        if (!r.IsSuccessStatusCode) throw new HubException(await Explain(r));
        return await r.Content.ReadFromJsonAsync<PairReply>(Json) ?? throw new HubException("The server sent an empty answer.");
    }

    static async Task<HttpResponseMessage> GetAsync(string path)
    {
        var s = App.Settings;
        if (string.IsNullOrEmpty(s.HubAddress) || string.IsNullOrEmpty(s.HubKey)) throw new HubException("This PC isn't connected to a server.");
        var req = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseUri(s.HubAddress), path));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.HubKey);
        HttpResponseMessage r;
        try { r = await Http.SendAsync(req); }
        catch (Exception e) { throw new HubException(Unreachable(e)); }
        if (!r.IsSuccessStatusCode && r.StatusCode != HttpStatusCode.NotFound) throw new HubException(await Explain(r));
        return r;
    }

    /// <summary>Printing and uploads can take minutes on the server (re-slice, then upload to the printer).</summary>
    static readonly HttpClient SlowHttp = MakeSlowHttp();

    /// <summary>How long a read may bring nothing before the update download is given up on.</summary>
    static readonly TimeSpan StallTimeout = TimeSpan.FromSeconds(60);

    /// <summary>The update download: 231 MB, which can take longer than any fixed limit on a slow link. There is no
    /// whole-download limit; a read that stalls for <see cref="StallTimeout"/> ends it instead.</summary>
    static readonly HttpClient UpdateHttp = MakeUpdateHttp();

    static HttpClient MakeUpdateHttp()
    {
        var h = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        h.DefaultRequestHeaders.Add(HubServer.VersionHeader, Installer.Version);
        return h;
    }

    static HttpClient MakeSlowHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
        h.DefaultRequestHeaders.Add(HubServer.VersionHeader, Installer.Version);
        return h;
    }

    static async Task<T> SendAsync<T>(HttpMethod method, string path, HttpContent? body = null, bool slow = false)
    {
        var s = App.Settings;
        if (string.IsNullOrEmpty(s.HubAddress) || string.IsNullOrEmpty(s.HubKey)) throw new HubException("This PC isn't connected to a server.");
        var req = new HttpRequestMessage(method, new Uri(BaseUri(s.HubAddress), path)) { Content = body };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.HubKey);
        HttpResponseMessage r;
        try { r = await (slow ? SlowHttp : Http).SendAsync(req); }
        catch (Exception e) { throw new HubException(Unreachable(e)); }
        if (!r.IsSuccessStatusCode) throw new HubException(await Explain(r));
        return await r.Content.ReadFromJsonAsync<T>(Json) ?? throw new HubException("The server sent an empty answer.");
    }

    static Task<T> PostAsync<T>(string path, object body, bool slow = false) =>
        SendAsync<T>(HttpMethod.Post, path, JsonContent.Create(body, options: Json), slow);

    static string Seg(string s) => Uri.EscapeDataString(s);

    // ---- printing -----------------------------------------------------------------------------
    public static Task<PlanReply> PlanAsync(string folder, int plate, string printer, Dictionary<int, int>? moves = null, string? process = null,
                                            List<int>? fineTools = null, int? fineHead = null, bool again = false) =>
        PostAsync<PlanReply>("/api/plan", new PlanRequest(folder, plate, printer, moves is { Count: > 0 } ? moves : null, process,
                                                          fineTools is { Count: > 0 } ? fineTools : null, fineTools is { Count: > 0 } ? fineHead : null, again), slow: true);

    /// <summary>The server sends the plate to MultiACE's preflight on that printer (needs a server on 0.1.0-alpha.50).</summary>
    public static Task<PrintReply> SendToMultiAceAsync(string folder, int plate, string printer, string? process = null,
                                                       List<int>? fineTools = null, int? fineHead = null, bool again = false) =>
        PostAsync<PrintReply>("/api/multiace-send", new PrintRequest(folder, plate, printer, null, process, null,
                                                                     fineTools is { Count: > 0 } ? fineTools : null, fineTools is { Count: > 0 } ? fineHead : null, again), slow: true);

    public static Task<PrintReply> PrintAsync(string folder, int plate, string printer, Dictionary<int, int>? moves = null, string? process = null,
                                              string? after = null, List<int>? fineTools = null, int? fineHead = null, bool again = false,
                                              PrintOptionPick? options = null) =>
        PostAsync<PrintReply>("/api/print", new PrintRequest(folder, plate, printer, moves, process, after,
                                                             fineTools is { Count: > 0 } ? fineTools : null, fineTools is { Count: > 0 } ? fineHead : null, again, options), slow: true);

    public static async Task<SaveReply> AddSlicerProjectAsync(string folder, int plate, string file)
    {
        await using var fs = File.OpenRead(file);
        var body = new StreamContent(fs);
        body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return await SendAsync<SaveReply>(HttpMethod.Post,
            $"/api/projects/{Seg(folder)}/slicer-project?plate={plate}&name={Seg(Path.GetFileName(file))}", body, slow: true);
    }

    // ---- finished prints ----------------------------------------------------------------------
    public static Task<List<PendingJob>> PendingAsync() => SendAsync<List<PendingJob>>(HttpMethod.Get, "/api/pending");

    public static async Task<byte[]?> PendingCoverAsync(string id)
    {
        var r = await GetAsync($"/api/pending/{Seg(id)}/cover");
        return r.StatusCode == HttpStatusCode.NotFound ? null : await r.Content.ReadAsByteArrayAsync();
    }

    public static Task<SaveReply> SavePendingAsync(string id, SaveRequest r) => PostAsync<SaveReply>($"/api/pending/{Seg(id)}/save", r, slow: true);
    public static Task<SaveReply> DiscardPendingAsync(string id) => PostAsync<SaveReply>($"/api/pending/{Seg(id)}/discard", new { });

    // ---- Keep / Don't keep on the printer cards (server) -----------------------------------------------
    /// <summary>Keep or drop the settings a good Library print made; the server clears the ask on both PCs.</summary>
    public static Task<SaveReply> AnswerKeepAsync(string folder, int plate, bool keep) =>
        PostAsync<SaveReply>("/api/keep/answer", new KeepAnswer(folder, plate, keep));

    // ---- the slicer profiles ---------------------------------------------------------------------------
    public static async Task<Dictionary<string, ProfileEntry>> SlicerProfilesAsync() =>
        new(await SendAsync<Dictionary<string, ProfileEntry>>(HttpMethod.Get, "/api/profiles"), StringComparer.OrdinalIgnoreCase);
    public static Task<ProfileFile> ProfileFileAsync(string key) => SendAsync<ProfileFile>(HttpMethod.Get, $"/api/profiles/file?key={Seg(key)}");
    public static Task<ProfilePutReply> PutProfileAsync(ProfilePut p) => PostAsync<ProfilePutReply>("/api/profiles/put", p);
    public static Task<ProfilePutReply> DeleteProfileAsync(string key) => PostAsync<ProfilePutReply>("/api/profiles/delete", new ProfileKey(key));

    // ---- spools ---------------------------------------------------------------------------------
    public static Task<List<HumiditySeries>> HumidityAsync(int days) => SendAsync<List<HumiditySeries>>(HttpMethod.Get, $"/api/humidity?days={days}");
    public static Task<JournalPage> JournalAsync(string? filament, string? show, int skip, int take) =>
        SendAsync<JournalPage>(HttpMethod.Get, $"/api/journal?skip={skip}&take={take}{(filament != null ? "&filament=" + Seg(filament) : "")}{(show != null ? "&show=" + Seg(show) : "")}");
    public static async Task<byte[]?> JournalPictureAsync(string id, bool first)
    {
        var r = await GetAsync($"/api/journal/picture?id={Seg(id)}&first={(first ? "true" : "false")}");
        return r.IsSuccessStatusCode ? await r.Content.ReadAsByteArrayAsync() : null;
    }
    public static Task<SaveReply> EditJournalAsync(JournalEdit e) => PostAsync<SaveReply>("/api/journal/edit", e);
    /// <summary>Gives the server this PC's printed calibration tests and gets the ones it has (a server from 0.1.0-alpha.92).</summary>
    public static Task<List<CalibrationJob>> ShareTestsAsync(List<CalibrationJob> mine) => PostAsync<List<CalibrationJob>>("/api/calibration/tests", mine);
    public static Task<FilamentColors.Shared> ShareColorsAsync(FilamentColors.Shared mine) => PostAsync<FilamentColors.Shared>("/api/calibration/colors", mine);
    public static Task<List<ToolheadAlign.Kept>> ShareAlignmentAsync(List<ToolheadAlign.Kept> mine) => PostAsync<List<ToolheadAlign.Kept>>("/api/calibration/alignment", mine);
    public static Task<List<CarePrinter>> CareAsync() => SendAsync<List<CarePrinter>>(HttpMethod.Get, "/api/care");
    public static Task<SaveReply> EditCareAsync(CareEdit e) => PostAsync<SaveReply>("/api/care/edit", e);
    public static Task<ShopList> ShoppingAsync() => SendAsync<ShopList>(HttpMethod.Get, "/api/shopping");
    public static Task<List<SpoolRecord>> SpoolsAsync() => SendAsync<List<SpoolRecord>>(HttpMethod.Get, "/api/spools");
    public static Task<SaveReply> EditSpoolAsync(SpoolEdit e) => PostAsync<SaveReply>("/api/spools/edit", e);
    public static Task SpoolSizeAsync(string code, int size) => PostAsync<SaveReply>("/api/spools/size", new SpoolEdit(code, "size", Size: size));

    // ---- plate runs, projects and status ------------------------------------------------------
    /// <summary>The server's last status (who started each print, which PC gets pop-ups); refreshed every 15 s.</summary>
    public static HubStatus? LastStatus { get; private set; }

    public static async Task<HubStatus> StatusAsync() => LastStatus = await SendAsync<HubStatus>(HttpMethod.Get, "/api/status");

    public static Task<ProjectDetail> DetailAsync(string folder) => SendAsync<ProjectDetail>(HttpMethod.Get, $"/api/projects/{Seg(folder)}/detail");

    public static Task<QueueReply> QueueAsync(string folder, int plate, string printer, Dictionary<int, int>? moves, string? process = null,
                                               List<int>? fineTools = null, int? fineHead = null, bool again = false, PrintOptionPick? options = null) =>
        PostAsync<QueueReply>("/api/queue", new QueueRequest(folder, plate, printer, moves, process,
                                                              fineTools is { Count: > 0 } ? fineTools : null, fineTools is { Count: > 0 } ? fineHead : null, again, options));

    public static Task<PoolReply> StartPoolAsync(string folder, IEnumerable<int> plates, IEnumerable<string> printers,
                                                 Dictionary<string, Dictionary<int, int>>? moves = null) =>
        PostAsync<PoolReply>("/api/pool", new PoolRequest(folder, plates.ToList(), printers.ToList(), moves), slow: true);

    public static Task<PrintReply> StartNextAsync(string printer) => PostAsync<PrintReply>("/api/runs/next", new PrinterRequest(printer), slow: true);
    public static Task<List<QueueItem>> QueueListAsync() => SendAsync<List<QueueItem>>(HttpMethod.Get, "/api/queue/list");
    public static Task<SaveReply> QueueEditAsync(string action, string folder, int plate, string? printer = null, DateTime? at = null) =>
        PostAsync<SaveReply>("/api/queue/edit", new QueueEditRequest(action, folder, plate, printer, at?.ToUniversalTime()));
    public static Task<SaveReply> BedDryAsync(string printer, int temp, int hours) => PostAsync<SaveReply>("/api/beddry", new BedDryRequest(printer, temp, hours));
    public static Task<PrintReply> QueueStartAsync(string folder, int plate, string printer) =>
        PostAsync<PrintReply>("/api/queue/start", new QueueStartRequest(folder, plate, printer), slow: true);
    /// <summary>This PC renamed the printer at <paramref name="host"/>: the server renames it too (or says why not).</summary>
    public static Task<PrinterRenameReply> RenamePrinterAsync(string host, string name) =>
        PostAsync<PrinterRenameReply>("/api/printers/rename", new PrinterRenameRequest(host, name));
    public static Task<SaveReply> LeavePoolAsync(string printer) => PostAsync<SaveReply>("/api/runs/leave", new PrinterRequest(printer));
    public static Task<SaveReply> ClearQueueAsync(string folder) => PostAsync<SaveReply>($"/api/projects/{Seg(folder)}/clear-queue", new { });
    /// <summary>The slicer saved a downloaded copy: send it back as the project's slicer file on the server.</summary>
    public static async Task<SaveReply> SaveSlicerProjectAsync(string folder, string file)
    {
        await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var body = new StreamContent(fs);
        body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
        return await SendAsync<SaveReply>(HttpMethod.Post, $"/api/projects/{Seg(folder)}/slicer-file?name={Seg(Path.GetFileName(file))}", body, slow: true);
    }

    /// <summary>Is the server's version newer than this PC's (0.9.10 &gt; 0.9.9)?</summary>
    public static bool IsNewer(string? server, string mine) =>
        AppVersion.IsNewer(server, mine);

    /// <summary>The server's ForgeControl, saved as %TEMP%\ForgeControl-Setup-&lt;version&gt;.exe (the name makes it run as setup).</summary>
    public static async Task<string> DownloadUpdateAsync(string version, IProgress<double>? progress = null)
    {
        var s = App.Settings;
        if (string.IsNullOrEmpty(s.HubAddress) || string.IsNullOrEmpty(s.HubKey)) throw new HubException("This PC isn't connected to a server.");
        var req = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseUri(s.HubAddress), "/api/update"));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.HubKey);
        HttpResponseMessage r;
        try
        {
            using var start = new CancellationTokenSource(StallTimeout);
            r = await UpdateHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, start.Token);
        }
        catch (OperationCanceledException) { throw new HubException("The server didn't answer. Try again."); }
        catch (Exception e) { throw new HubException(Unreachable(e)); }
        if (!r.IsSuccessStatusCode) throw new HubException(await Explain(r));
        var dir = Path.GetTempPath();
        // Every release used to leave its setup in %TEMP% for good (4.6 GB here after a dozen updates). Remove them
        // before downloading, so a failed try leaves no pile behind; one that is still running keeps its name, and a
        // new name is used below, so it is never in the way.
        foreach (var old in Directory.EnumerateFiles(dir, "ForgeControl-Setup-*.exe*"))
            try { File.Delete(old); } catch { /* in use: it goes once that copy has closed */ }
        // A name that nothing can be holding: the time makes each try its own file (IsSetup only needs "setup").
        var file = Path.Combine(dir, $"ForgeControl-Setup-{version}-{DateTime.Now:HHmmss}.exe");
        var part = file + ".part";
        var total = r.Content.Headers.ContentLength ?? 0;
        try
        {
            await using (var src = await r.Content.ReadAsStreamAsync())
            await using (var dst = File.Create(part))
            {
                var buf = new byte[1 << 16];
                long done = 0;
                using var stall = new CancellationTokenSource();
                while (true)
                {
                    // Each read gets its own minute: a slow link may take as long as it needs, a dead one fails.
                    stall.CancelAfter(StallTimeout);
                    int n;
                    try { n = await src.ReadAsync(buf, stall.Token); }
                    catch (OperationCanceledException) { throw new HubException("The download stopped for a minute. Try again."); }
                    if (n <= 0) break;
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }
            if (total > 0 && new FileInfo(part).Length != total) throw new HubException("The download didn't finish. Try again.");
            File.Move(part, file);
            return file;
        }
        catch
        {
            try { File.Delete(part); } catch { }
            throw;
        }
    }

    /// <summary>A copy of a project's slicer file from the server, in this PC's cache (…\hub\&lt;folder&gt;\forca\name.3mf).</summary>
    public static async Task<string> DownloadSlicerProjectAsync(string folder)
    {
        var s = App.Settings;
        if (string.IsNullOrEmpty(s.HubAddress) || string.IsNullOrEmpty(s.HubKey)) throw new HubException("This PC isn't connected to a server.");
        var req = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseUri(s.HubAddress), $"/api/projects/{Seg(folder)}/slicer-file"));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.HubKey);
        HttpResponseMessage r;
        try { r = await SlowHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead); }
        catch (Exception e) { throw new HubException(Unreachable(e)); }
        if (!r.IsSuccessStatusCode) throw new HubException(await Explain(r));
        var name = Path.GetFileName(r.Content.Headers.ContentDisposition?.FileNameStar ?? r.Content.Headers.ContentDisposition?.FileName?.Trim('"') ?? "project.3mf");
        if (name.Length == 0 || name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) name = "project.3mf";
        var dir = Path.Combine(CacheFolder(folder), "slicer");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name);
        await using (var fs = File.Create(file)) await r.Content.CopyToAsync(fs);
        return file;
    }

    public static Task<SaveReply> DeleteProjectAsync(string folder) => PostAsync<SaveReply>($"/api/projects/{Seg(folder)}/delete", new { });
    public static Task<SaveReply> SetCollectionsAsync(string folder, List<string> collections) =>
        PostAsync<SaveReply>($"/api/projects/{Seg(folder)}/collections", new CollectionsRequest(collections));
    public static Task<SaveReply> MoveProjectAsync(string folder, int number) =>
        PostAsync<SaveReply>($"/api/projects/{Seg(folder)}/move", new MoveRequest(number));
    public static Task<SaveReply> RenameAsync(string folder, string name) => PostAsync<SaveReply>($"/api/projects/{Seg(folder)}/rename", new RenameRequest(name));
    public static Task<SaveReply> RateAsync(string folder, HistoryEntry h, int? rating, string? note) =>
        PostAsync<SaveReply>($"/api/projects/{Seg(folder)}/rate", new RateRequest(h.Date.Ticks, h.Printer, h.Plate, rating, note));

    /// <summary>Sends sliced files (and models) to the server, which makes a new project or adds plates to one.</summary>
    public static async Task<SaveReply> ImportAsync(IReadOnlyList<string> sliced, IReadOnlyList<string> models, string? name, string? addTo,
                                                    IEnumerable<string> plateNames, IProgress<string>? status = null,
                                                    IEnumerable<SourceFile>? sources = null, string? notes = null, string? toFix = null)
    {
        var id = Guid.NewGuid().ToString("N");
        var all = sliced.Select(f => (f, "sliced")).Concat(models.Select(f => (f, "model"))).ToList();
        for (var i = 0; i < all.Count; i++)
        {
            var (file, kind) = all[i];
            status?.Report($"Sending {Path.GetFileName(file)} ({i + 1} of {all.Count})…");
            await using var fs = File.OpenRead(file);
            var body = new StreamContent(fs);
            body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            await SendAsync<SaveReply>(HttpMethod.Post, $"/api/uploads/{id}?kind={kind}&name={Seg(Path.GetFileName(file))}", body, slow: true);
        }
        status?.Report("Saving on the server…");
        return await PostAsync<SaveReply>("/api/import", new ImportRequest(id, name, addTo,
            sliced.Select(f => Path.GetFileName(f)).ToList(), models.Select(f => Path.GetFileName(f)).ToList(), plateNames.ToList(),
            sources?.ToList(), string.IsNullOrWhiteSpace(notes) ? null : notes, toFix), slow: true);
    }

    /// <summary>A project (or one plate) from the server as a shared file, saved to <paramref name="dest"/>.</summary>
    public static async Task ExportAsync(string folder, int? plate, string dest)
    {
        var s = App.Settings;
        if (string.IsNullOrEmpty(s.HubAddress) || string.IsNullOrEmpty(s.HubKey)) throw new HubException("This PC isn't connected to a server.");
        var req = new HttpRequestMessage(HttpMethod.Get, new Uri(BaseUri(s.HubAddress), $"/api/projects/{Seg(folder)}/export" + (plate is { } p ? $"?plate={p}" : "")));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.HubKey);
        HttpResponseMessage r;
        try { r = await SlowHttp.SendAsync(req, HttpCompletionOption.ResponseHeadersRead); }
        catch (Exception e) { throw new HubException(Unreachable(e)); }
        if (!r.IsSuccessStatusCode) throw new HubException(await Explain(r));
        var tmp = dest + ".part";
        await using (var fs = File.Create(tmp)) await r.Content.CopyToAsync(fs);
        if (r.Content.Headers.ContentLength is { } len && new FileInfo(tmp).Length != len)
        {
            File.Delete(tmp);
            throw new HubException("The download didn't finish. Try again.");
        }
        File.Move(tmp, dest, true);
    }

    /// <summary>Sends a shared project file to the server, which adds it to its Library.</summary>
    public static async Task<SaveReply> ImportSharedAsync(string file)
    {
        var id = Guid.NewGuid().ToString("N");
        await using (var fs = File.OpenRead(file))
        {
            var body = new StreamContent(fs);
            body.Headers.ContentType = new MediaTypeHeaderValue("application/octet-stream");
            await SendAsync<SaveReply>(HttpMethod.Post, $"/api/uploads/{id}?kind=sliced&name={Seg(Path.GetFileName(file))}", body, slow: true);
        }
        return await PostAsync<SaveReply>("/api/import-shared", new ImportSharedRequest(id, Path.GetFileName(file)), slow: true);
    }

    /// <summary>A plate's picture from the server, cached (pictures of plates don't change once saved).</summary>
    /// <param name="stamp">The project's cover stamp: when it changes (the project was made again under the same folder
    /// name, e.g. deleted and re-imported) the plate pictures cached for the old one are thrown away.</param>
    public static async Task<string?> PlateThumbAsync(string folder, string relative, long stamp = 0)
    {
        if (relative.Length == 0 || relative.Contains("..") || Path.IsPathRooted(relative)) return null;
        var dir = CacheFolder(folder);
        var file = Path.Combine(dir, relative);
        if (stamp != 0)
        {
            var stampFile = Path.Combine(dir, "plates.stamp");
            try
            {
                if (!File.Exists(stampFile) || File.ReadAllText(stampFile) != stamp.ToString())
                {
                    if (Directory.Exists(Path.Combine(dir, "plates"))) Directory.Delete(Path.Combine(dir, "plates"), true);
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(stampFile, stamp.ToString());
                }
            }
            catch { }
        }
        // An empty file is a download that went wrong: fetch it again.
        if (File.Exists(file) && new FileInfo(file).Length > 0) return file;
        try
        {
            var bytes = await FileAsync(folder, relative.Replace('\\', '/'));
            if (bytes is not { Length: > 0 }) return null;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            await File.WriteAllBytesAsync(file, bytes);
            return file;
        }
        catch { return null; }
    }

    /// <summary>Prints this PC sent through the server (printer → file), so only this PC pops up when they finish.</summary>
    public static readonly Dictionary<string, string> SentByMe = new();

    public static List<PrinterConfig> ToConfigs(IEnumerable<HubPrinter> list) =>
        list.Select(p => new PrinterConfig { Name = p.Name, Host = p.Host, MoonrakerPort = p.MoonrakerPort, WebPort = p.WebPort, UsbCamera = p.UsbCamera, Kind = p.Kind, PlugHost = p.PlugHost }).ToList();

    /// <summary>
    /// Client: this PC's printers made the same as the server's — same printers, same order, same addresses. Names
    /// come from <paramref name="mine"/> where it has the printer (the caller has already settled names with the
    /// server); this PC's own camera choice and photo folder stay; a printer new to this PC takes the server's.
    /// </summary>
    public static List<PrinterConfig> Mirror(IEnumerable<HubPrinter> theirs, IReadOnlyList<PrinterConfig> mine) =>
        theirs.Select(h =>
        {
            var m = mine.FirstOrDefault(c => string.Equals(c.Host, h.Host, StringComparison.OrdinalIgnoreCase));
            return new PrinterConfig
            {
                Name = m?.Name ?? h.Name, Host = h.Host, MoonrakerPort = h.MoonrakerPort, WebPort = h.WebPort,
                UsbCamera = m?.UsbCamera ?? h.UsbCamera, SmallPicture = m?.SmallPicture ?? false, SmallCorner = m?.SmallCorner ?? 2, PhotoFolder = m?.PhotoFolder, Kind = h.Kind,
                // The plug is set on the server when it has one; a plug set only on this PC is kept.
                PlugHost = !string.IsNullOrEmpty(h.PlugHost) ? h.PlugHost : m?.PlugHost,
            };
        }).ToList();

    /// <summary>
    /// Client, a printer whose name differs from the server's: true when it was renamed on this PC since the two last
    /// agreed (so the new name goes to the server). Never agreed — just paired, or just updated — is false: the
    /// server's name wins, since the server is where printers are set up.
    /// </summary>
    public static bool RenamedHere(string mine, string? lastAgreed) => lastAgreed != null && lastAgreed != mine;

    /// <summary>True when two printer lists are the same printers in the same order (names, addresses, ports, camera).</summary>
    public static bool SamePrinters(IReadOnlyList<PrinterConfig> a, IReadOnlyList<PrinterConfig> b) =>
        a.Count == b.Count && a.Zip(b).All(x => x.First.Name == x.Second.Name
            && string.Equals(x.First.Host, x.Second.Host, StringComparison.OrdinalIgnoreCase)
            && x.First.MoonrakerPort == x.Second.MoonrakerPort && x.First.WebPort == x.Second.WebPort
            && x.First.Kind == x.Second.Kind
            && x.First.UsbCamera == x.Second.UsbCamera && x.First.PhotoFolder == x.Second.PhotoFolder
            && x.First.PlugHost == x.Second.PlugHost);

    public static async Task<List<HubPrinter>> PrintersAsync()
    {
        var r = await GetAsync("/api/printers");
        return await r.Content.ReadFromJsonAsync<List<HubPrinter>>(Json) ?? new();
    }

    public static async Task<List<HubProject>> ProjectsAsync()
    {
        var r = await GetAsync("/api/projects");
        return await r.Content.ReadFromJsonAsync<List<HubProject>>(Json) ?? new();
    }

    /// <summary>A file from a project on the hub, or null if it isn't there.</summary>
    public static async Task<byte[]?> FileAsync(string folder, string path)
    {
        var r = await GetAsync($"/api/projects/{Uri.EscapeDataString(folder)}/file?path={Uri.EscapeDataString(path)}");
        return r.StatusCode == HttpStatusCode.NotFound ? null : await r.Content.ReadAsByteArrayAsync();
    }

    /// <summary>Where a client keeps copies of the hub's pictures.</summary>
    public static string CacheFolder(string folder) => Path.Combine(AppSettings.LocalFolder, "hub", folder);

    /// <summary>Downloads a project's cover into the cache when the hub's copy changed; returns the cached path.</summary>
    public static async Task<string?> CoverAsync(HubProject p)
    {
        var dir = CacheFolder(p.Folder);
        var file = Path.Combine(dir, "cover.png");
        var stamp = Path.Combine(dir, "cover.stamp");
        try
        {
            if (p.CoverStamp == 0) return null;
            if (File.Exists(file) && File.Exists(stamp) && File.ReadAllText(stamp) == p.CoverStamp.ToString()) return file;
            var bytes = await FileAsync(p.Folder, "cover.png");
            if (bytes == null) return null;
            Directory.CreateDirectory(dir);
            await File.WriteAllBytesAsync(file, bytes);
            await File.WriteAllTextAsync(stamp, p.CoverStamp.ToString());
            return file;
        }
        catch { return File.Exists(file) ? file : null; }
    }
}
