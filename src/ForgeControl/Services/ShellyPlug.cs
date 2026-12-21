using System.Net.Http;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// A Shelly smart plug (Gen2 or newer: Plus Plug, Plug S Gen3, Plug M Gen3, Plug US Gen4…) switched over the local
/// network with its own commands: state from GET /rpc/Switch.GetStatus?id=0 ("output"), and
/// GET /rpc/Switch.Set?id=0&amp;on=true|false to switch. Plain HTTP is tried first; HTTPS is used when the address
/// says https://, when the plug redirects to it, or when plain HTTP gets no answer. The plug's own certificate is
/// accepted (it is a local device on the same network, never the internet).
/// </summary>
public sealed class ShellyPlug
{
    static readonly SocketsHttpHandler Handler = new()
    {
        AllowAutoRedirect = true,
        MaxAutomaticRedirections = 3,
        ConnectTimeout = TimeSpan.FromSeconds(3),
        PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    };

    static ShellyPlug()
    {
        Handler.SslOptions.RemoteCertificateValidationCallback = (_, _, _, _) => true;
    }

    static readonly HttpClient Http = new(Handler) { Timeout = TimeSpan.FromSeconds(5) };

    /// <summary>The address as it was typed (for display and settings).</summary>
    public string Address { get; }

    /// <summary>The base addresses tried in order, e.g. http://10.0.0.150/ then https://10.0.0.150/.</summary>
    public IReadOnlyList<Uri> Bases { get; }

    Uri? _working;

    ShellyPlug(string address, IReadOnlyList<Uri> bases) { Address = address; Bases = bases; }

    /// <summary>
    /// Reads a plug's address: "10.0.0.150", "10.0.0.150:8080", "http://…", "https://…" or a host name such as
    /// "shellyplug-a1b2c3.local". Returns null and a message for the user when it isn't one.
    /// </summary>
    public static ShellyPlug? TryCreate(string? text, out string? error)
    {
        error = null;
        var s = (text ?? "").Trim();
        if (s.Length == 0) { error = "Enter the plug's IP address, for example 10.0.0.150."; return null; }
        if (s.Any(char.IsWhiteSpace)) { error = $"\"{s}\" doesn't look like an address. Use the plug's IP address, for example 10.0.0.150."; return null; }
        var explicitScheme = s.Contains("://", StringComparison.Ordinal);
        if (!Uri.TryCreate(explicitScheme ? s : "http://" + s, UriKind.Absolute, out var uri) || uri.Host.Length == 0)
        { error = $"\"{s}\" doesn't look like an address. Use the plug's IP address, for example 10.0.0.150."; return null; }
        var scheme = uri.Scheme.ToLowerInvariant();
        if (scheme is not ("http" or "https"))
        { error = "The address must start with http:// or https://, or be a plain IP address like 10.0.0.150."; return null; }

        var host = uri.Host;
        var given = !uri.IsDefaultPort ? uri.Port : 0;   // a port the user typed
        static Uri Base(string scheme, string host, int port)
        {
            var b = new UriBuilder(scheme, host, port).Uri;
            return b;
        }
        List<Uri> bases;
        if (explicitScheme && scheme == "http") bases = [Base("http", host, given > 0 ? given : 80)];
        else if (explicitScheme && scheme == "https") bases = [Base("https", host, given > 0 ? given : 443)];
        else if (given > 0) bases = [Base("http", host, given), Base("https", host, given)];
        else bases = [Base("http", host, 80), Base("https", host, 443)];
        return new ShellyPlug(s, bases);
    }

    /// <summary>The plug's real state, read from the plug: true when its socket is on.</summary>
    public async Task<bool> GetStateAsync(CancellationToken ct = default)
    {
        var body = await CallAsync("rpc/Switch.GetStatus?id=0", ct);
        bool? on = null;
        if (body?["output"] is JsonValue o && o.TryGetValue<bool>(out var b)) on = b;
        else if (body?["ison"] is JsonValue i && i.TryGetValue<bool>(out var ib)) on = ib;   // some firmware names it ison
        if (on is not { } value)
            throw new InvalidOperationException("The plug's answer didn't say whether it is on. Is it a Shelly plug, Gen2 or newer?");
        return value;
    }

    /// <summary>Switches the plug on or off.</summary>
    public async Task SetAsync(bool on, CancellationToken ct = default) =>
        await CallAsync($"rpc/Switch.Set?id=0&on={(on ? "true" : "false")}", ct);

    async Task<JsonNode?> CallAsync(string relative, CancellationToken ct)
    {
        Exception? last = null;
        // The one that worked last time goes first (a plug on HTTPS answers at once).
        var order = _working == null ? Bases : Bases.OrderBy(b => b == _working ? 0 : 1).ToList();
        foreach (var b in order)
        {
            try
            {
                using var r = await Http.GetAsync(new Uri(b, relative), ct);
                if (!r.IsSuccessStatusCode)
                {
                    last = new InvalidOperationException($"it answered {(int)r.StatusCode} {r.ReasonPhrase}.");
                    continue;
                }
                var text = await r.Content.ReadAsStringAsync(ct);
                var node = string.IsNullOrWhiteSpace(text) ? null : JsonNode.Parse(text);
                _working = b;
                return node;
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception e) { last = e; }
        }
        throw new InvalidOperationException($"No answer from the plug at {Address}: {Clean(last)}", last);
    }

    static string Clean(Exception? e)
    {
        // The inner message is the useful one ("Connection refused", "No such host is known").
        var m = e?.InnerException?.Message ?? e?.Message ?? "no answer";
        return m.TrimEnd('.');
    }
}
