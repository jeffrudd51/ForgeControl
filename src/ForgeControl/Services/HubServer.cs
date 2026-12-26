using System.IO;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace ForgeControl.Services;

// ---- What the server and clients send each other ----------------------------------------------
public sealed record HubHello(string App, string Hub, string Version, int Api);
public sealed record PairRequest(string Code, string Name);
public sealed record PairReply(string Key, string Hub);
public sealed record HubError(string Error);
/// <summary>A printer as the hub has it set up (clients watch the same printers).</summary>
public sealed record HubPrinter(string Name, string Host, int MoonrakerPort, int WebPort, bool UsbCamera = false, string Kind = "u1", string? PlugHost = null);
/// <summary>One Gallery project as the hub sends it: its folder name, project.json, when its cover changed, plates printing.</summary>
public sealed record HubProject(string Folder, ProjectInfo Project, long CoverStamp, int Printing);

/// <summary>
/// ForgeControl Server (the "hub" in code): other PCs (clients) connect to this one over Tailscale. It listens only on
/// this PC's Tailscale address (and localhost), and answers only PCs that were paired with a 6-digit code shown here.
/// Endpoints: the Gallery and its pictures (here), printing, queues and saving (<see cref="HubActions"/>), the slicer
/// profiles (<see cref="ProfileHub"/>), moving the server (<see cref="ServerMove"/>) and updates.
/// </summary>
public sealed class HubServer : IAsyncDisposable
{
    public const int ApiVersion = 1;

    readonly AppSettings _settings;
    readonly object _lock = new();
    readonly Dictionary<string, DateTime> _refused = new();   // address → last logged refusal
    WebApplication? _app;
    System.Threading.Timer? _addressCheck;
    string _bound = "";
    string? _code;
    DateTime _codeExpires;
    int _wrongTries;

    public HubServer(AppSettings settings) => _settings = settings;

    /// <summary>Addresses clients can use ("100.82.1.2:7130"), or the reason the hub isn't running.</summary>
    public List<string> Addresses { get; private set; } = new();
    public string? Error { get; private set; }
    public event Action? Changed;

    public static string HubName => Environment.MachineName;

    /// <summary>This PC's Tailscale addresses (100.64.0.0/10).</summary>
    public static List<IPAddress> TailscaleAddresses()
    {
        var list = new List<IPAddress>();
        try
        {
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (nic.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var a in nic.GetIPProperties().UnicastAddresses)
                {
                    if (a.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    var b = a.Address.GetAddressBytes();
                    if (b[0] == 100 && (b[1] & 0xC0) == 64) list.Add(a.Address);
                }
            }
        }
        catch { }
        return list;
    }

    /// <summary>Testing: FORGECONTROL_HUB_LOOPBACK=1 listens on localhost only (no firewall prompt).</summary>
    static bool LoopbackOnly => Environment.GetEnvironmentVariable("FORGECONTROL_HUB_LOOPBACK") == "1";

    List<IPAddress> WantedAddresses() =>
        LoopbackOnly ? new() { IPAddress.Loopback } : TailscaleAddresses().Append(IPAddress.Loopback).ToList();

    public async Task StartAsync()
    {
        await StopServerAsync();
        var ips = WantedAddresses();
        _bound = string.Join(",", ips);
        try
        {
            var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
            builder.Logging.ClearProviders();
            builder.WebHost.ConfigureKestrel(k =>
            {
                foreach (var ip in ips) k.Listen(ip, _settings.HubPort);
                k.Limits.MaxRequestBodySize = 512L * 1024 * 1024;   // The slicer projects can be large
            });
            var app = builder.Build();
            Map(app);
            await app.StartAsync();
            _app = app;
            Error = ips.Any(ip => !IPAddress.IsLoopback(ip)) || LoopbackOnly ? null
                : "Tailscale isn't connected on this PC, so other PCs can't reach the server yet. It starts by itself once Tailscale is up.";
            Addresses = ips.Where(ip => !IPAddress.IsLoopback(ip) || LoopbackOnly).Select(ip => $"{ip}:{_settings.HubPort}").ToList();
        }
        catch (Exception e)
        {
            Error = e is IOException or SocketException || e.InnerException is SocketException
                ? $"Port {_settings.HubPort} is already in use on this PC." : e.Message;
            Addresses = new();
        }
        // Tailscale may come up (or change address) after the app starts: follow it.
        _addressCheck ??= new System.Threading.Timer(_ =>
        {
            if (string.Join(",", WantedAddresses()) != _bound)
                System.Windows.Application.Current?.Dispatcher.BeginInvoke(async () => { if (_app != null || Error != null) await StartAsync(); });
        }, null, TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
        Changed?.Invoke();
    }

    async Task StopServerAsync()
    {
        if (_app == null) return;
        try { using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2)); await _app.StopAsync(cts.Token); await _app.DisposeAsync(); } catch { }
        _app = null;
    }

    public async ValueTask DisposeAsync()
    {
        _addressCheck?.Dispose();
        _addressCheck = null;
        await StopServerAsync();
    }

    // ---- Pairing -----------------------------------------------------------------------------
    public static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(5);

    /// <summary>A new 6-digit code, valid for 5 minutes or one pairing.</summary>
    public string NewCode()
    {
        lock (_lock)
        {
            _code = RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("000000");
            _codeExpires = DateTime.UtcNow + CodeLifetime;
            _wrongTries = 0;
            return _code;
        }
    }

    public DateTime? CodeExpires { get { lock (_lock) return _code == null ? null : _codeExpires.ToLocalTime(); } }

    public void CancelCode() { lock (_lock) _code = null; }

    static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    IResult Pair(PairRequest r, string clientVersion)
    {
        string key, name;
        lock (_lock)
        {
            if (_code == null || DateTime.UtcNow > _codeExpires)
                return Results.Json(new HubError("There's no pairing code open on the server. On the server: ⚙ Settings → Server and clients → Pair Device."), statusCode: 403);
            var given = new string((r.Code ?? "").Where(char.IsDigit).ToArray());
            if (!CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(given), Encoding.ASCII.GetBytes(_code)))
            {
                if (++_wrongTries >= 5) _code = null;
                return Results.Json(new HubError(_code == null ? "Wrong code too many times. Make a new code on the server." : "That code isn't right."), statusCode: 403);
            }
            _code = null;
            key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            name = string.IsNullOrWhiteSpace(r.Name) ? "PC" : r.Name.Trim();
            if (name.Length > 60) name = name[..60];
        }
        // Added before answering (outside the lock: the UI thread takes it too): the phone page asks for data
        // straight after pairing.
        System.Windows.Application.Current?.Dispatcher.Invoke(() =>
        {
            // A PC that pairs again replaces its old entry. Phones all start out as "Phone" and send no version:
            // a second one gets a name of its own, or it would unpair the first.
            if (clientVersion.Length == 0) name = FreeName(name, _settings.Clients.Select(c => c.Name));
            _settings.Clients.RemoveAll(c => string.Equals(c.Name, name, StringComparison.OrdinalIgnoreCase));
            _settings.Clients.Add(new PairedClient { Name = name, KeyHash = Hash(key), Paired = DateTime.Now, LastSeen = DateTime.Now, Version = clientVersion });
            Log.Info($"Server: paired {name} (ForgeControl {clientVersion}); {_settings.Clients.Count} paired PCs");
            _settings.Save();
            Changed?.Invoke();
        });
        return Results.Json(new PairReply(key, HubName));
    }

    /// <summary>The name, or "name 2", "name 3"… when it's taken.</summary>
    internal static string FreeName(string name, IEnumerable<string> taken)
    {
        var used = taken.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var free = name;
        for (var n = 2; used.Contains(free); n++) free = $"{name} {n}";
        return free;
    }

    public void Remove(PairedClient c)
    {
        Log.Info($"Server: removed paired PC {c.Name}");
        _settings.Clients.Remove(c);
        _settings.Save();
        Changed?.Invoke();
    }

    PairedClient? Authenticate(HttpContext ctx)
    {
        var h = ctx.Request.Headers.Authorization.ToString();
        if (!h.StartsWith("Bearer ", StringComparison.Ordinal)) return null;
        var hash = Hash(h[7..].Trim());
        PairedClient? c;
        lock (_lock) c = _settings.Clients.FirstOrDefault(x => CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(x.KeyHash), Encoding.ASCII.GetBytes(hash)));
        var version = ctx.Request.Headers[VersionHeader].ToString();
        if (c != null && (DateTime.Now - c.LastSeen > TimeSpan.FromMinutes(1) || (version.Length > 0 && version != c.Version)))
            OnUi(() => { c.LastSeen = DateTime.Now; if (version.Length > 0) c.Version = version; _settings.Save(); Changed?.Invoke(); });
        return c;
    }

    /// <summary>Every request from a client says which version of the app it is.</summary>
    public const string VersionHeader = "X-ForgeControl-Version";

    static void OnUi(Action a) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(a);

    // ---- The API -----------------------------------------------------------------------------
    void Map(WebApplication app)
    {
        // Everything except hello and pairing needs a paired PC's key.
        app.Use(async (ctx, next) =>
        {
            var path = ctx.Request.Path.Value ?? "";
            // The phone page and its icon hold no data: anyone who reaches the server gets them (and pairs from there).
            if (path is "/api/hello" or "/api/pair" or PhoneServer.PagePath or "/phone/" or "/phone/icon.png" or WallPage.Path || path.StartsWith(PhoneServer.MakeCards, StringComparison.Ordinal)
                || PhoneServer.TouchIconPaths.Contains(path)) { await next(); return; }
            var client = Authenticate(ctx);
            ctx.Items["client"] = client;
            if (client == null)
            {
                // A PC with no key or one this server doesn't know (removed, or the paired list was lost): worth knowing.
                var from = ctx.Connection.RemoteIpAddress?.ToString() ?? "?";
                lock (_lock)
                    if (!_refused.TryGetValue(from, out var when) || DateTime.Now - when > TimeSpan.FromHours(1))
                    {
                        _refused[from] = DateTime.Now;
                        Log.Warn($"Server: refused a request from {from} ({ctx.Request.Headers[VersionHeader]}): not a paired PC");
                    }
                ctx.Response.StatusCode = 401;
                await ctx.Response.WriteAsJsonAsync(new HubError("This PC isn't paired with the server (or was removed). Pair it again in ⚙ Settings → Server and clients."));
                return;
            }
            if (ServerMove.Forwarding(_settings))
            {
                // The server moved: tell the client where (it switches by itself).
                ctx.Response.StatusCode = 410;
                ctx.Response.Headers[ServerMove.MovedHeader] = _settings.MovedTo;
                ctx.Response.Headers[ServerMove.MovedNameHeader] = _settings.MovedToName ?? "";
                await ctx.Response.WriteAsJsonAsync(new HubError($"The server moved to {_settings.MovedToName ?? _settings.MovedTo}. This PC switches to it by itself."));
                return;
            }
            await next();
        });

        app.MapGet("/api/hello", () => new HubHello("ForgeControl", HubName,
            typeof(HubServer).Assembly.GetName().Version?.ToString(3) ?? "", ApiVersion));
        app.MapPost("/api/pair", (PairRequest r, HttpContext ctx) => Pair(r, ctx.Request.Headers[VersionHeader].ToString()));

        app.MapGet("/api/printers", () => _settings.Printers.Select(p => new HubPrinter(p.Name, p.Host, p.MoonrakerPort, p.WebPort, p.UsbCamera, p.Kind, p.PlugHost)).ToList());

        app.MapGet("/api/projects", () =>
        {
            var root = _settings.ProjectsFolder;
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return Results.Json(new HubError("The server has no Projects folder yet."), statusCode: 503);
            return Results.Json(ProjectStore.List(root).Select(Describe).ToList());
        });

        // A picture or the notes from one project folder.
        HubActions.Map(app, _settings, ctx => (ctx.Items["client"] as PairedClient)?.Name ?? "");
        ProfileHub.Map(app, ctx => (ctx.Items["client"] as PairedClient)?.Name ?? "");
        ServerMove.Map(app, _settings);
        PhoneServer.Map(app, _settings);

        app.MapGet("/api/projects/{folder}/file", (string folder, string path) =>
            ProjectFile(folder, path) is { } f ? Results.File(f, ContentType(f)) : Results.NotFound());
    }

    public static HubProject Describe(ProjectInfo p) => new(
        p.FolderName, p,
        File.Exists(p.CoverPath) ? File.GetLastWriteTimeUtc(p.CoverPath).Ticks : 0,
        PlateRuns.Load(p.Folder)?.Plates.Count(x => x.Status == "printing") ?? 0);

    static readonly string[] Served = { ".png", ".jpg", ".jpeg", ".md" };

    static string ContentType(string f) => Path.GetExtension(f).ToLowerInvariant() switch
    {
        ".png" => "image/png",
        ".jpg" or ".jpeg" => "image/jpeg",
        _ => "text/markdown; charset=utf-8",
    };

    /// <summary>The full path of a file inside a project folder, or null if it's outside it, not served, or missing.</summary>
    string? ProjectFile(string folder, string path)
    {
        var root = _settings.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(path)) return null;
        try
        {
            var rootFull = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            var dir = Path.GetFullPath(Path.Combine(rootFull, folder));
            if (!dir.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase) || Path.GetDirectoryName(dir)?.TrimEnd('\\') + "\\" != rootFull) return null;
            var full = Path.GetFullPath(Path.Combine(dir, path.Replace('/', '\\')));
            if (!full.StartsWith(dir + "\\", StringComparison.OrdinalIgnoreCase)) return null;
            if (!Served.Contains(Path.GetExtension(full).ToLowerInvariant())) return null;
            return File.Exists(full) ? full : null;
        }
        catch { return null; }
    }
}
