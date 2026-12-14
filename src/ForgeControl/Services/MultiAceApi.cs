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

    // ---- updating MultiACE itself -----------------------------------------------------------------

    static readonly HttpClient SlowHttp = new() { Timeout = TimeSpan.FromMinutes(15) };

    /// <summary>The installed and latest MultiACE versions (the printer asks GitHub), and whether an update is there.</summary>
    public async Task<(string? Current, string? Latest, bool Available, string Status)> UpdateCheckAsync()
    {
        var j = await SendAsync(Request(HttpMethod.Get, "update/check"));
        return ParseUpdate(j);
    }

    /// <summary>Downloads and installs the latest MultiACE (takes a few minutes). Reboot = the printer should be restarted.</summary>
    public async Task<(bool Ok, bool Reboot, string? Version, string Status)> UpdateApplyAsync()
    {
        using var resp = await SlowHttp.SendAsync(Request(HttpMethod.Post, "update/apply"));
        var text = await resp.Content.ReadAsStringAsync();
        if (!resp.IsSuccessStatusCode) throw new MoonrakerException(ErrorText(text, (int)resp.StatusCode));
        var j = JsonNode.Parse(text);
        var (_, latest, _, status) = ParseUpdate(j);
        var lines = (j?["status_lines"] as JsonArray)?.Select(l => l?.ToString() ?? "").ToList() ?? new();
        return (j?["ok"]?.GetValue<bool>() == true, lines.Any(l => l.StartsWith("please_reboot")), latest, status);
    }

    /// <summary>
    /// Whether the printer keeps system changes across a restart (MultiACE calls it persistent updates; the U1's debug
    /// mode, /oem/.debug). Off, an installed update is wiped at the next restart, so MultiACE's own page won't install
    /// one. Null when this MultiACE doesn't say (an older one without the call).
    /// </summary>
    public async Task<bool?> PersistentAsync()
    {
        try { return ParseEnabled(await SendAsync(Request(HttpMethod.Get, "debug-mode"))); }
        catch (MoonrakerException) { return null; }
    }

    /// <summary>Turns persistent updates on. It takes effect after the printer restarts. Returns what MultiACE says now.</summary>
    public async Task<bool?> EnablePersistentAsync() =>
        ParseEnabled(await SendAsync(Request(HttpMethod.Post, "debug-mode/enable")));

    /// <summary>
    /// Whether MultiACE can restart the whole printer itself ({"printer": false} on an install where its web service may
    /// not reboot). Null when this MultiACE doesn't say. Moonraker's own machine.reboot doesn't work on the U1: it needs
    /// root, which Moonraker doesn't have there.
    /// </summary>
    public async Task<bool?> CanRestartPrinterAsync()
    {
        try { return ParseFlag(await SendAsync(Request(HttpMethod.Get, "restart")), "printer"); }
        catch (MoonrakerException) { return null; }
    }

    /// <summary>
    /// Restarts the printer through MultiACE (as its own Restart button does). A refusal throws; a connection that drops
    /// before the answer counts as the restart under way.
    /// </summary>
    public async Task RestartPrinterAsync()
    {
        try { await SendAsync(Request(HttpMethod.Post, "restart", new JsonObject { ["behavior"] = "printer" })); }
        catch (HttpRequestException) { }
        catch (TaskCanceledException) { }
    }

    /// <summary>{"name": true|false} → the value; anything else → null.</summary>
    public static bool? ParseFlag(JsonNode? j, string name) =>
        j?[name] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

    /// <summary>{"enabled": true|false} → the value; anything else → null.</summary>
    public static bool? ParseEnabled(JsonNode? j) =>
        j?["enabled"] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : null;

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
