using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

public enum LinkState { Connecting, Online, KlipperNotReady, Offline }

/// <summary>
/// Live link to one printer's Moonraker over its JSON-RPC websocket. Reconnects forever.
/// Status is merged into <see cref="State"/> on the UI thread, then <see cref="StatusChanged"/> fires.
/// </summary>
public sealed class MoonrakerClient : IAsyncDisposable
{
    static readonly string[] SubscribedObjects =
    {
        "webhooks", "print_stats", "display_status", "virtual_sdcard", "pause_resume", "idle_timeout",
        "heater_bed", "extruder", "extruder1", "extruder2", "extruder3", "toolhead",
        "temperature_sensor cavity", "print_task_config", "ace", "exception_manager", "led cavity_led", "mmu", "exclude_object",
    };

    /// <summary>The objects to subscribe to: all of them until the printer's list is known, then only those it has.</summary>
    internal static IEnumerable<string> ObjectsToSubscribe(IReadOnlySet<string>? known) =>
        SubscribedObjects.Where(o => known == null || known.Contains(o));

    public string Host { get; }
    public Uri HttpBase { get; }
    readonly Uri _wsUri;
    readonly SynchronizationContext _ui;
    readonly CancellationTokenSource _cts = new();
    readonly ConcurrentDictionary<int, TaskCompletionSource<JsonNode?>> _pending = new();
    readonly SemaphoreSlim _sendLock = new(1, 1);
    ClientWebSocket? _ws;
    int _nextId;
    Task? _loop;

    public static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(20) };

    /// <summary>Merged printer objects, e.g. State["print_stats"]["state"]. UI thread only.</summary>
    public Dictionary<string, JsonObject> State { get; } = new();
    /// <summary>The objects the printer listed (printer.objects.list), once the link is up; null until known.</summary>
    public IReadOnlySet<string>? KnownObjects { get; private set; }
    /// <summary>What printer.info calls the printer ("Anycubic Kobra S1"), once the link is up; empty until known.</summary>
    public string DeviceType { get; private set; } = "";
    public LinkState Link { get; private set; } = LinkState.Connecting;
    public string KlippyState { get; private set; } = "";

    public event Action? StatusChanged;
    public event Action? LinkChanged;
    /// <summary>A line Klipper printed to its console (replies to commands, macro output, errors). UI thread.</summary>
    public event Action<string>? GcodeResponse;

    public MoonrakerClient(string host, int port)
    {
        Host = host;
        HttpBase = new Uri($"http://{host}:{port}/");
        _wsUri = new Uri($"ws://{host}:{port}/websocket");
        _ui = SynchronizationContext.Current ?? new SynchronizationContext();
    }

    public void Start() => _loop ??= Task.Run(() => RunAsync(_cts.Token));

    async Task RunAsync(CancellationToken ct)
    {
        var delay = TimeSpan.FromSeconds(2);
        while (!ct.IsCancellationRequested)
        {
            SetLink(LinkState.Connecting);
            using var ws = new ClientWebSocket();
            ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(15);
            _ws = ws;
            try
            {
                using (var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    connectCts.CancelAfter(TimeSpan.FromSeconds(8));
                    await ws.ConnectAsync(_wsUri, connectCts.Token);
                }
                var reader = ReadLoopAsync(ws, ct);
                await IdentifyAndSubscribeAsync();
                delay = TimeSpan.FromSeconds(2);
                await reader;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { break; }
            catch (Exception e) { LastError = e is OperationCanceledException ? "no answer within 8 s" : e.Message; /* reconnect below */ }

            FailPending();
            SetLink(LinkState.Offline);
            try { await Task.Delay(delay, ct); } catch { break; }
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 15));
        }
    }

    async Task IdentifyAndSubscribeAsync()
    {
        await CallAsync("server.connection.identify", new JsonObject
        {
            ["client_name"] = "ForgeControl",
            ["version"] = "0.1.0",
            ["type"] = "desktop",
            ["url"] = "https://github.com/",
        });
        var info = await CallAsync("server.info");
        var klippy = info?["klippy_state"]?.GetValue<string>() ?? "";
        KlippyState = klippy;
        if (klippy == "ready") await SubscribeAsync();
        else SetLink(LinkState.KlipperNotReady);
    }

    async Task SubscribeAsync()
    {
        // What this printer has, so a Kobra without the U1's objects subscribes only to what exists. Read again on
        // every subscribe (also after a Klipper restart), so the list is never one from before a firmware change.
        try
        {
            var listed = await CallAsync("printer.objects.list");
            if (listed?["objects"] is JsonArray a)
                KnownObjects = a.Select(o => o?.ToString() ?? "").Where(o => o.Length > 0).ToHashSet(StringComparer.Ordinal);
        }
        catch { /* keep the last list, or none: then every usual object is asked for, as before */ }
        // The model it calls itself. Read here, not on connect: Klipper may still be starting then.
        try
        {
            if ((await CallAsync("printer.info", null, 5))?["device_type"]?.ToString() is { Length: > 0 } device) DeviceType = device;
        }
        catch { /* a slow answer: keep what it said before */ }
        var objs = new JsonObject();
        foreach (var o in ObjectsToSubscribe(KnownObjects)) objs[o] = null;
        // The bed mesh the printer measured (for the first-layer test); just these fields, not its stored profiles.
        if (KnownObjects == null || KnownObjects.Contains("bed_mesh"))
            objs["bed_mesh"] = new JsonArray("probed_matrix", "mesh_min", "mesh_max", "profile_name");
        var result = await CallAsync("printer.objects.subscribe", new JsonObject { ["objects"] = objs });
        var status = result?["status"] as JsonObject;
        _ui.Post(_ =>
        {
            State.Clear();
            if (status != null) Merge(status);
            KlippyState = "ready";
            SetLinkOnUi(LinkState.Online);
            StatusChanged?.Invoke();
        }, null);
    }

    async Task ReadLoopAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[64 * 1024];
        using var ms = new MemoryStream();
        while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested)
        {
            ms.SetLength(0);
            WebSocketReceiveResult r;
            do
            {
                r = await ws.ReceiveAsync(buffer, ct);
                if (r.MessageType == WebSocketMessageType.Close) return;
                ms.Write(buffer, 0, r.Count);
            } while (!r.EndOfMessage);

            JsonNode? msg;
            try { msg = JsonNode.Parse(ms.GetBuffer().AsSpan(0, (int)ms.Length)); }
            catch { continue; }
            if (msg is not JsonObject obj) continue;

            if (obj["id"] is JsonValue idv && idv.TryGetValue<int>(out var id) && _pending.TryRemove(id, out var tcs))
            {
                if (obj["error"] is JsonNode err)
                    tcs.TrySetException(new MoonrakerException(err["message"]?.ToString() ?? err.ToJsonString(),
                        err["code"] is JsonValue cv && cv.TryGetValue<int>(out var code) ? code : 0));
                else
                    tcs.TrySetResult(obj["result"]);
                continue;
            }

            switch (obj["method"]?.GetValue<string>())
            {
                case "notify_status_update":
                    if (obj["params"]?[0] is JsonObject diff)
                    {
                        diff.Parent?.AsArray().Remove(diff);
                        _ui.Post(_ => { Merge(diff); StatusChanged?.Invoke(); }, null);
                    }
                    break;
                case "notify_gcode_response":
                    if (obj["params"]?[0]?.GetValue<string>() is { } line && GcodeResponse != null)
                        _ui.Post(_ => GcodeResponse?.Invoke(line), null);
                    break;
                case "notify_klippy_ready":
                    _ = SubscribeAsync().ContinueWith(_ => { }, TaskScheduler.Default);
                    break;
                case "notify_klippy_shutdown":
                case "notify_klippy_disconnected":
                    KlippyState = "disconnected";
                    SetLink(LinkState.KlipperNotReady);
                    break;
            }
        }
    }

    /// <summary>
    /// Re-reads objects outright and replaces them in <see cref="State"/>. MultiACE edits some of its
    /// status (head_source, slots) in place, so Klipper doesn't always notice and push the change.
    /// </summary>
    public async Task ReloadAsync(params string[] objects)
    {
        if (Link != LinkState.Online || objects.Length == 0) return;
        var objs = new JsonObject();
        foreach (var o in objects) objs[o] = null;
        var result = await CallAsync("printer.objects.query", new JsonObject { ["objects"] = objs });
        if (result?["status"] is not JsonObject status) return;
        var fresh = (JsonObject)status.DeepClone();
        _ui.Post(_ =>
        {
            foreach (var (name, node) in fresh)
                if (node is JsonObject o) State[name] = (JsonObject)o.DeepClone();
            StatusChanged?.Invoke();
        }, null);
    }

    void Merge(JsonObject diff)
    {
        foreach (var (name, node) in diff)
        {
            if (node is not JsonObject incoming) continue;
            if (!State.TryGetValue(name, out var existing))
            {
                State[name] = (JsonObject)incoming.DeepClone();
                continue;
            }
            DeepMerge(existing, incoming);
        }
    }

    static void DeepMerge(JsonObject target, JsonObject source)
    {
        foreach (var (key, value) in source)
        {
            if (value is JsonObject so && target[key] is JsonObject to) DeepMerge(to, so);
            else target[key] = value?.DeepClone();
        }
    }

    public async Task<JsonNode?> CallAsync(string method, JsonObject? parameters = null, int timeoutSeconds = 10)
    {
        var ws = _ws ?? throw new MoonrakerException("Not connected");
        var id = Interlocked.Increment(ref _nextId);
        var tcs = new TaskCompletionSource<JsonNode?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _pending[id] = tcs;
        var req = new JsonObject { ["jsonrpc"] = "2.0", ["method"] = method, ["id"] = id };
        if (parameters != null) req["params"] = parameters;
        var bytes = Encoding.UTF8.GetBytes(req.ToJsonString());

        await _sendLock.WaitAsync();
        try { await ws.SendAsync(bytes, WebSocketMessageType.Text, true, _cts.Token); }
        catch (Exception e)
        {
            _pending.TryRemove(id, out _);
            // A closed socket's own message ("Cannot access a disposed object…") says nothing to a person.
            throw new MoonrakerException(ws.State == WebSocketState.Open ? "Send failed: " + e.Message : "Not connected");
        }
        finally { _sendLock.Release(); }

        var done = await Task.WhenAny(tcs.Task, Task.Delay(TimeSpan.FromSeconds(timeoutSeconds)));
        if (done != tcs.Task)
        {
            _pending.TryRemove(id, out _);
            throw new MoonrakerException($"{method} timed out");
        }
        return await tcs.Task;
    }

    public Task<JsonNode?> GcodeAsync(string script) =>
        CallAsync("printer.gcode.script", new JsonObject { ["script"] = script }, timeoutSeconds: 120);

    /// <summary>URL for a file under Moonraker's gcodes root, path segments escaped.</summary>
    public Uri GcodeFileUrl(string relativePath)
    {
        var escaped = string.Join('/', relativePath.Split('/').Select(Uri.EscapeDataString));
        return new Uri(HttpBase, "server/files/gcodes/" + escaped);
    }

    /// <summary>Tests only: feed a made-up link, state and object list without a printer on the network.</summary>
    internal void InjectForTests(LinkState link, Dictionary<string, JsonObject> state, IEnumerable<string>? objects = null, string? deviceType = null)
    {
        Link = link;
        KnownObjects = objects?.ToHashSet(StringComparer.Ordinal);
        if (deviceType != null) DeviceType = deviceType;
        State.Clear();
        foreach (var (name, obj) in state) State[name] = (JsonObject)obj.DeepClone();
    }

    void FailPending()
    {
        foreach (var (id, tcs) in _pending)
            if (_pending.TryRemove(id, out _)) tcs.TrySetException(new MoonrakerException("Disconnected"));
    }

    void SetLink(LinkState s) => _ui.Post(_ => SetLinkOnUi(s), null);

    /// <summary>Why the last connection attempt or link failed (for Diagnostics).</summary>
    public string LastError { get; private set; } = "";
    /// <summary>When the link last came up or went down.</summary>
    public DateTime LinkSince { get; private set; } = DateTime.Now;
    bool _wasOnline, _reportedUnreachable;

    void SetLinkOnUi(LinkState s)
    {
        if (Link == s) return;
        Link = s;
        // Log going online and losing it, not every retry while it's away.
        if (s == LinkState.Online && !_wasOnline) { Log.Info($"Printer {Host}: connected"); _wasOnline = true; _reportedUnreachable = false; LinkSince = DateTime.Now; LastError = ""; }
        else if (s == LinkState.Offline && !_wasOnline && !_reportedUnreachable)
        {
            // Never reached since start (or since it last dropped): say so once, then keep retrying quietly.
            Log.Warn($"Printer {Host}: can't connect{(LastError.Length > 0 ? $" ({LastError})" : "")}; retrying");
            _reportedUnreachable = true;
        }
        else if (s != LinkState.Online && s != LinkState.Connecting && _wasOnline)
        {
            Log.Warn($"Printer {Host}: {(s == LinkState.KlipperNotReady ? $"Klipper not ready ({KlippyState})" : "connection lost")}{(LastError.Length > 0 ? $" ({LastError})" : "")}");
            _wasOnline = false;
            LinkSince = DateTime.Now;
        }
        LinkChanged?.Invoke();
    }

    public async ValueTask DisposeAsync()
    {
        _cts.Cancel();
        try { _ws?.Abort(); } catch { }
        if (_loop != null) { try { await _loop; } catch { } }
    }
}

public sealed class MoonrakerException(string message, int code = 0) : Exception(message)
{
    /// <summary>The JSON-RPC error code (-32601 = the printer doesn't have that method), or 0.</summary>
    public int Code { get; } = code;
}
