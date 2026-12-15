using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// MultiACE's own web API on the printer (port 80, /multiace/api/...). It only accepts changes that look
/// like they come from its own page, so every request carries the printer's address as its Origin,
/// the way a reverse proxy in front of the printer would.
/// </summary>
public sealed class MultiAceApi(string host, int webPort)
{
    readonly Uri _base = new($"http://{host}:{webPort}/multiace/api/");
    readonly string _origin = webPort == 80 ? $"http://{host}" : $"http://{host}:{webPort}";

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(45) };

    HttpRequestMessage Request(HttpMethod method, string path, JsonNode? body = null)
    {
        var r = new HttpRequestMessage(method, new Uri(_base, path));
        r.Headers.TryAddWithoutValidation("Origin", _origin);
        r.Headers.Referrer = new Uri(_origin + "/multiace/");
        if (body != null) r.Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json");
        return r;
    }

    async Task<JsonNode?> SendAsync(HttpRequestMessage req, CancellationToken ct = default)
    {
        using var resp = await Http.SendAsync(req, ct);
        var text = await resp.Content.ReadAsStringAsync(ct);
        if (!resp.IsSuccessStatusCode) throw new MoonrakerException(ErrorText(text, (int)resp.StatusCode));
        try { return text.Length > 0 ? JsonNode.Parse(text) : null; } catch { return null; }
    }

    /// <summary>Keeps Klipper's own sentence ("Error on 'ACE_DRY': …" → "…").</summary>
    static string ErrorText(string body, int status)
    {
        string detail = $"HTTP {status}";
        try
        {
            var j = JsonNode.Parse(body);
            detail = j?["detail"]?.ToString() ?? j?["error"]?["message"]?.ToString() ?? detail;
        }
        catch { if (body.Length is > 0 and < 300) detail = body; }
        var m = Regex.Match(detail, @"[Ee]rror on '[^']*':\s*(.*)", RegexOptions.Singleline);
        var s = m.Success ? m.Groups[1].Value : detail;
        return s.Length > 240 ? s[..240] + "…" : s;
    }

    /// <summary>Runs one of MultiACE's macros through its queue (so it waits behind anything MultiACE is doing).</summary>
    public Task<JsonNode?> MacroAsync(string name, IDictionary<string, object> args, CancellationToken ct = default)
    {
        var a = new JsonObject();
        foreach (var (k, v) in args) a[k] = JsonValue.Create(v);
        return SendAsync(Request(HttpMethod.Post, "macro", new JsonObject { ["name"] = name, ["args"] = a }), ct);
    }

    public Task<JsonNode?> StateAsync() => SendAsync(Request(HttpMethod.Get, "state"));

    /// <summary>MultiACE's filament list and its brand → subtype database per material.</summary>
    public async Task<(List<string> Materials, JsonObject? Db)> MaterialsAsync()
    {
        var j = await SendAsync(Request(HttpMethod.Get, "materials"));
        var list = (j?["materials"] as JsonArray)?.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList() ?? new();
        return (list, j?["db"] as JsonObject);
    }

    /// <summary>Sets what's in a slot by hand (used when there's no readable RFID tag).</summary>
    public Task SaveSlotAsync(int ace, int slot, string material, string brand, string subtype, string colorHex) =>
        SendAsync(Request(HttpMethod.Post, "slot-override", new JsonObject
        {
            ["ace"] = ace, ["slot"] = slot, ["material"] = material, ["brand"] = brand,
            ["subtype"] = subtype, ["color"] = colorHex.ToLowerInvariant(),
        }));

    // ---- MultiACE updates (the install goes through FirmwareConfigApi) --------------------------------

    /// <summary>The installed and latest MultiACE versions (the printer asks GitHub), and whether an update is there.</summary>
    public async Task<(string? Current, string? Latest, bool Available, string Status)> UpdateCheckAsync()
    {
        var j = await SendAsync(Request(HttpMethod.Get, "update/check"));
        return ParseUpdate(j);
    }

    /// <summary>"current=1.97 latest=v1.98 …", "update_available" / "up_to_date" lines, as MultiACE's own page reads them.</summary>
    public static (string? Current, string? Latest, bool Available, string Status) ParseUpdate(JsonNode? j)
    {
        string? cur = null, lat = null, status = "";
        var available = false;
        foreach (var line in (j?["status_lines"] as JsonArray)?.Select(l => l?.ToString() ?? "") ?? Enumerable.Empty<string>())
        {
            if (Regex.Match(line, @"current=(\S+)") is { Success: true } c) cur = c.Groups[1].Value;
            if (Regex.Match(line, @"latest=(\S+)") is { Success: true } l) lat = l.Groups[1].Value;
            if (Regex.Match(line, @"to=(\S+)") is { Success: true } t) lat = t.Groups[1].Value;
            if (line.StartsWith("update_available")) available = true;
            if (line.StartsWith("up_to_date") || line.StartsWith("done") || line.StartsWith("refusing_downgrade")) available = false;
            status = line;
        }
        return (cur, lat?.TrimStart('v', 'V'), available, status);
    }


    // ---- printer settings (the ones MultiACE's slicer plugin offers before sending) ----------------

    /// <summary>
    /// Lasting printer settings, as MultiACE's own send window shows them: on/off switches ("airprint", "quad",
    /// "replenish", "noodle", "clean_bed", "led_off") and detection sensitivities ("noodle_sens", "clean_bed_sens":
    /// "high" or "low"). A key the printer doesn't report is left out.
    /// </summary>
    public async Task<JsonObject> OptionsAsync() =>
        await SendAsync(Request(HttpMethod.Get, "orca/options")) as JsonObject ?? new JsonObject();

    /// <summary>Changes one printer setting (MultiACE sends only what differs). Returns the settings as they are now.</summary>
    public async Task<JsonObject> SetOptionAsync(string key, JsonNode value) =>
        await SendAsync(Request(HttpMethod.Post, "orca/options", new JsonObject { [key] = value })) as JsonObject ?? new JsonObject();

    // ---- Send to multiACE (its preflight inbox) ----------------------------------------------------

    /// <summary>No overall limit: a big gcode over a slow link takes minutes. Each read must still move (see InboxSendAsync).</summary>
    static readonly HttpClient SlowHttp = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>
    /// What waits in MultiACE's inbox: a file sent for its preflight that its page hasn't picked up yet (one at a time;
    /// a new one replaces it). Null name when nothing is waiting.
    /// </summary>
    public async Task<string?> InboxWaitingAsync()
    {
        var j = await SendAsync(Request(HttpMethod.Get, "preflight/inbox"));
        return j?["pending"]?.GetValue<bool>() == true ? j["name"]?.ToString() ?? "a file" : null;
    }

    /// <summary>
    /// Puts a gcode in MultiACE's inbox, the way its slicer plugin's "Send to multiACE" does. Nothing prints: MultiACE's
    /// page picks it up, runs its preflight (which spool on which head, swaps when there are more colours than heads)
    /// on the computer it's open on, and prints from there. Send the slicer's own gcode, never one MultiACE already
    /// processed.
    /// </summary>
    public async Task InboxSendAsync(string path, string name, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        await using var file = File.OpenRead(path);
        var length = file.Length;
        // A minute with nothing sent ends it (a dead link would otherwise wait for ever); the answer gets 5 minutes.
        using var stall = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stall.CancelAfter(TimeSpan.FromSeconds(60));
        await using var counted = new CountingStream(file, read =>
        {
            stall.CancelAfter(read >= length ? TimeSpan.FromMinutes(5) : TimeSpan.FromSeconds(60));
            progress?.Report(length == 0 ? 1 : (double)read / length);
        });
        using var form = new MultipartFormDataContent();
        var part = new StreamContent(counted, 1 << 20);
        part.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("text/plain");
        part.Headers.ContentLength = length;
        form.Add(part, "file", name);
        var req = Request(HttpMethod.Post, "preflight/inbox");
        req.Content = form;
        try
        {
            using var resp = await SlowHttp.SendAsync(req, stall.Token);
            var text = await resp.Content.ReadAsStringAsync(stall.Token);
            if (!resp.IsSuccessStatusCode) throw new MoonrakerException(ErrorText(text, (int)resp.StatusCode));
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            throw new MoonrakerException("the printer stopped answering while the file was being sent");
        }
    }

    /// <summary>Reports how much of the file has been read (sent).</summary>
    sealed class CountingStream(Stream inner, Action<long> read) : Stream
    {
        long _done;
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => inner.Length;
        public override long Position { get => _done; set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => Count(inner.Read(buffer, offset, count));
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            Count(await inner.ReadAsync(buffer, ct));
        int Count(int n) { _done += n; read(_done); return n; }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
    // ---- filament path calibration (MultiACE's measuring session) ---------------------------------

    /// <summary>Starts a session for one route (ACE, slot → head). Scope "slot": its lengths are saved for that slot.</summary>
    public Task<JsonNode?> CalibrationStartAsync(int ace, int slot, int head, string scope = "slot") =>
        SendAsync(Request(HttpMethod.Post, "calibration/start", new JsonObject { ["ace"] = ace, ["slot"] = slot, ["head"] = head, ["scope"] = scope }));

    /// <summary>One step of the session: feed, retract / feed_jog (Length mm), mark_swap, mark_undo, return_park, stop, reset.</summary>
    public Task<JsonNode?> CalibrationActionAsync(string action, int sessionId, double? length = null) =>
        SendAsync(Request(HttpMethod.Post, "calibration/action", new JsonObject
        {
            ["action"] = action, ["length"] = length is { } l ? JsonValue.Create(l) : null, ["session_id"] = sessionId,
        }));

    /// <summary>ace.cfg as MultiACE has it, with the checksum a write must name (so a change made meanwhile isn't lost).</summary>
    public async Task<(string Content, string Sha1)> ConfigAsync()
    {
        var j = await SendAsync(Request(HttpMethod.Get, "config"));
        return (j?["content"]?.ToString() ?? throw new MoonrakerException("MultiACE sent no config"), j?["sha1"]?.ToString() ?? "");
    }

    /// <summary>Writes ace.cfg (no restart). Fails if it changed since <paramref name="baseSha1"/> was read.</summary>
    public Task PutConfigAsync(string content, string baseSha1) =>
        SendAsync(Request(HttpMethod.Put, "config", new JsonObject { ["content"] = content, ["restart_klipper"] = false, ["base_sha1"] = baseSha1 }));

    /// <summary>Removes a hand-set slot so it follows its RFID tag again.</summary>
    public Task ClearSlotAsync(int ace, int slot) => SendAsync(Request(HttpMethod.Delete, $"slot-override/{ace}/{slot}"));
}
