using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// The extended firmware's own Firmware Config page on the printer (port 80, /firmware-config/). Its
/// "Download &amp; Upgrade" box takes a firmware link: the printer downloads the file itself, installs it and
/// restarts. This is the same call that box makes, so an update here is exactly the one done by hand.
/// </summary>
public sealed class FirmwareConfigApi(string host, int webPort)
{
    readonly Uri _upgrade = new($"http://{host}:{webPort}/firmware-config/api/upgrade/url");

    /// <summary>No overall limit: the printer downloads a file of a few hundred MB, then installs it.</summary>
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };

    /// <summary>The page's own rule for the link: http or https.</summary>
    public static bool IsLink(string? url) =>
        Uri.TryCreate(url?.Trim(), UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps);

    public enum Outcome { Installed, Failed, Unknown }

    /// <summary>
    /// The page reads the last line of the printer's answer: "SUCCESS: …" (installed, it restarts) or "ERROR: …".
    /// Anything else, such as a connection that dropped mid-way, is unknown.
    /// </summary>
    public static Outcome Read(IReadOnlyList<string> lines)
    {
        var last = lines.LastOrDefault(l => l.Trim().Length > 0)?.Trim() ?? "";
        return last.StartsWith("SUCCESS:") ? Outcome.Installed : last.StartsWith("ERROR:") ? Outcome.Failed : Outcome.Unknown;
    }

    /// <summary>
    /// Has the printer download and install the firmware at <paramref name="url"/>. Each line of its answer goes to
    /// <paramref name="line"/> as it comes. A read that brings nothing for <paramref name="stall"/> ends it.
    /// </summary>
    public async Task<(Outcome Outcome, List<string> Lines)> UpgradeAsync(string url, Action<string>? line, TimeSpan stall)
    {
        var lines = new List<string>();
        var content = new StringContent(new JsonObject { ["url"] = url.Trim() }.ToJsonString(), Encoding.UTF8);
        content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        using var req = new HttpRequestMessage(HttpMethod.Post, _upgrade) { Content = content };
        try
        {
            using var resp = await Http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead);
            if (!resp.IsSuccessStatusCode)
            {
                lines.Add($"ERROR: the printer answered HTTP {(int)resp.StatusCode}");
                return (Outcome.Failed, lines);
            }
            using var reader = new StreamReader(await resp.Content.ReadAsStreamAsync());
            while (true)
            {
                using var cts = new CancellationTokenSource(stall);
                var next = await reader.ReadLineAsync(cts.Token);
                if (next == null) break;
                lines.Add(next);
                line?.Invoke(next);
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException)
        {
            // The printer restarts as soon as it's done, which may cut the answer short: the last line decides.
            if (Read(lines) == Outcome.Unknown) lines.Add($"(the printer stopped answering: {e.Message})");
        }
        return (Read(lines), lines);
    }
}
