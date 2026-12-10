using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ForgeControl.Services;

/// <summary>latest.json, attached to each GitHub release and signed: latest.json.sig next to it.</summary>
public sealed record UpdateManifest(string Version, string File, string Sha256, long Size, DateTime Published, string? Notes = null);

sealed class GhAsset
{
    [JsonPropertyName("name")] public string Name { get; set; } = "";
    [JsonPropertyName("browser_download_url")] public string BrowserDownloadUrl { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
}

sealed class GhRelease
{
    [JsonPropertyName("tag_name")] public string TagName { get; set; } = "";
    [JsonPropertyName("draft")] public bool Draft { get; set; }
    [JsonPropertyName("assets")] public List<GhAsset> Assets { get; set; } = new();
}

/// <summary>
/// Updates for ForgeControl and ForgeControl Server: once a day they read the releases of
/// github.com/jeffrudd51/ForgeControl (the time of the last check is kept, so restarting doesn't check again;
/// **Check now** in Settings always does). A newer version shows **Update to x.y.z**, also after a restart. The
/// highest version among the releases that carry a setup, a latest.json and its signature is the one offered; the download is installed only
/// when latest.json carries a valid signature from the release key and the file matches its SHA-256 and size. Clients
/// don't check: they take whatever their server runs (so a client is never newer than its server).
/// </summary>
public static class UpdateFeed
{
    /// <summary>The GitHub repo the updates come from.</summary>
    public const string Repo = "jeffrudd51/ForgeControl";

    /// <summary>Its releases, newest first, as GitHub's API gives them.</summary>
    public const string DefaultUrl = "https://api.github.com/repos/" + Repo + "/releases";

    /// <summary>The setup file's name on every release, and the two files that sign it.</summary>
    const string SetupAsset = "ForgeControl-Setup.exe";
    const string ManifestAsset = "latest.json";
    const string SignatureAsset = "latest.json.sig";

    /// <summary>The release key's public half (tools\ReleaseSigner keygen). Only updates signed with it are installed.</summary>
    const string PublicKey = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEwhT7mfEFtZSEhQaXSncdWvC9e+U0ozz4myO/705xgLMyXX4OEV4mbqOSEfk6673nx+IXAX04HZ9xNLIdDNdt0A==";

    // No whole-download cap: a slow link may take as long as it needs (a dead one is caught by the per-read stall
    // below). Each request brings its own limit.
    static readonly HttpClient Http = new() { Timeout = Timeout.InfiniteTimeSpan };
    static readonly TimeSpan Stall = TimeSpan.FromSeconds(60);
    static readonly JsonSerializerOptions Json = new() { PropertyNameCaseInsensitive = true };
    static System.Windows.Threading.DispatcherTimer? _timer;

    static UpdateFeed()
    {
        // GitHub's API asks for a user agent, and this answer's shape is the JSON one.
        Http.DefaultRequestHeaders.UserAgent.ParseAdd("ForgeControl");
        Http.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
    }

    public static bool Enabled => App.Settings.UpdateFeedUrl != "off";

    /// <summary>The newest release GitHub offers, once checked.</summary>
    public static UpdateManifest? Latest { get; private set; }
    public static DateTime? LastCheck { get; private set; }
    public static string? LastError { get; private set; }
    public static event Action? Checked;

    /// <summary>How often GitHub is read by itself.</summary>
    public static readonly TimeSpan Interval = TimeSpan.FromDays(1);

    /// <summary>Drops the address of an older feed (the NAS one, forgecontrol.ruddhq.com): GitHub is the source now.</summary>
    static void ForgetOldFeed()
    {
        if (App.Settings.UpdateFeedUrl is { Length: > 0 } old && old != "off")
        {
            App.Settings.UpdateFeedUrl = null;
            App.Settings.Save();
            Log.Info($"Updates: {old} is no longer used; updates come from GitHub");
        }
    }

    /// <summary>Starts the daily check: 30 s after start if a day has passed since the last one, then looked at hourly.
    /// A check that fails is tried again an hour later.</summary>
    public static void Start()
    {
        ForgetOldFeed();
        if (_timer != null) return;
        LastCheck = App.Settings.UpdateCheckedAt;
        // An update found before a restart is still offered (it's downloaded from GitHub when you click it).
        if (!App.Settings.IsClient && Enabled && App.Settings.UpdateFound is { } found && HubClient.IsNewer(found, Installer.Version))
            App.OfferUpdate(found);
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += async (_, _) =>
        {
            _timer.Interval = TimeSpan.FromHours(1);
            await CheckIfDueAsync();
        };
        _timer.Start();
    }

    /// <summary>Reads GitHub only if a day has passed since the last check that worked.</summary>
    public static Task CheckIfDueAsync() =>
        App.Settings.UpdateCheckedAt is { } last && DateTime.Now - last < Interval && DateTime.Now >= last
            ? Task.CompletedTask
            : CheckAsync();

    /// <summary>Reads GitHub and offers the update if it's newer. Does nothing on a client.</summary>
    public static async Task CheckAsync()
    {
        if (App.Settings.IsClient || !Enabled) return;
        try
        {
            var m = await ReadAsync();
            Latest = m;
            if (LastError != null) Log.Info("Updates: GitHub answers again");
            LastError = null;
            var newer = HubClient.IsNewer(m.Version, Installer.Version);
            if (newer && App.UpdateVersion != m.Version) Log.Info($"Updates: ForgeControl {m.Version} is available");
            App.OfferUpdate(newer ? m.Version : null);
            // Only a check that worked counts as today's: a failed one is tried again in an hour.
            App.Settings.UpdateCheckedAt = DateTime.Now;
            App.Settings.UpdateFound = newer ? m.Version : null;
            App.Settings.Save();
        }
        catch (Exception e)
        {
            if (LastError != e.Message) Log.Warn($"Updates: couldn't check {DefaultUrl}", e);
            LastError = e.Message;
        }
        LastCheck = DateTime.Now;
        Checked?.Invoke();
    }

    static GhAsset? Asset(GhRelease release, string name) =>
        release.Assets.FirstOrDefault(a => string.Equals(a.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The highest version among the releases that have the setup, a signed latest.json and a tag that matches it.
    /// Drafts are skipped, and so is a release with no signature: nothing is offered from it. The version decides,
    /// not GitHub's order, which is by date: an older tag published later must not win.
    /// </summary>
    static async Task<UpdateManifest> ReadAsync()
    {
        var releases = JsonSerializer.Deserialize<List<GhRelease>>(await GetTextAsync(DefaultUrl), Json) ?? new();
        UpdateManifest? best = null;
        foreach (var r in releases)
        {
            if (r.Draft) continue;
            if (Asset(r, SetupAsset) is not { } setup || Asset(r, ManifestAsset) is not { } manifest || Asset(r, SignatureAsset) is not { } sig)
                continue;
            var bytes = await GetBytesAsync(manifest.BrowserDownloadUrl);
            var signature = (await GetTextAsync(sig.BrowserDownloadUrl)).Trim();
            using var key = ECDsa.Create();
            key.ImportSubjectPublicKeyInfo(Convert.FromBase64String(PublicKey), out _);
            if (!key.VerifyData(bytes, Convert.FromBase64String(signature), HashAlgorithmName.SHA256)) continue;
            if (JsonSerializer.Deserialize<UpdateManifest>(bytes, Json) is not { } m) continue;
            // The manifest must belong to this release, and to this setup file.
            if (!string.Equals(m.Version, r.TagName.TrimStart('v', 'V'), StringComparison.OrdinalIgnoreCase)) continue;
            if (m.Size != setup.Size) continue;
            if (best == null || AppVersion.IsNewer(m.Version, best.Version)) best = m with { File = setup.BrowserDownloadUrl };
        }
        return best ?? throw new InvalidDataException("GitHub has no ForgeControl release with a signed latest.json yet, so there was nothing to read.");
    }

    static async Task<string> GetTextAsync(string url)
    {
        using var cts = new CancellationTokenSource(Stall);
        try { return await Http.GetStringAsync(url, cts.Token); }
        catch (OperationCanceledException) { throw new InvalidOperationException("GitHub didn't answer. Try again."); }
    }

    static async Task<byte[]> GetBytesAsync(string url)
    {
        using var cts = new CancellationTokenSource(Stall);
        try { return await Http.GetByteArrayAsync(url, cts.Token); }
        catch (OperationCanceledException) { throw new InvalidOperationException("GitHub didn't answer. Try again."); }
    }

    /// <summary>Downloads the offered release to %TEMP%\ForgeControl-Setup-&lt;version&gt;.exe and checks it against the signed manifest.</summary>
    public static async Task<string> DownloadAsync(IProgress<double>? progress = null)
    {
        // Offered from a check before a restart: read GitHub again for the file and its hash.
        var m = Latest ?? (Latest = await ReadAsync());
        var dir = Path.GetTempPath();
        // Every release used to leave its setup in %TEMP% for good. Remove them first, so a failed try leaves no pile
        // behind; a copy that is still running keeps its name (File.Delete fails, and it is not the file below).
        foreach (var old in Directory.EnumerateFiles(dir, "ForgeControl-Setup-*.exe*"))
            try { System.IO.File.Delete(old); } catch { /* in use: it goes once that copy has closed */ }
        var file = Path.Combine(dir, $"ForgeControl-Setup-{m.Version}.exe");
        var part = file + ".part";
        var uri = Uri.TryCreate(m.File, UriKind.Absolute, out var abs) ? abs : new Uri(new Uri(DefaultUrl + "/"), m.File);
        try
        {
            // GitHub must answer with the headers within a minute: there is no whole-request timeout (a slow download
            // may take as long as it needs), so a host that takes the connection and never answers would otherwise
            // hang here. The token is dropped once the headers are in, so it cannot cut the body short.
            var head = new CancellationTokenSource(Stall);
            HttpResponseMessage answer;
            try { answer = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, head.Token); }
            catch (OperationCanceledException) { throw new InvalidOperationException("GitHub didn't answer. Try again."); }
            finally { head.Dispose(); }
            using (answer)
            {
                answer.EnsureSuccessStatusCode();
                var r = answer;
                await using var src = await r.Content.ReadAsStreamAsync();
                await using var dst = System.IO.File.Create(part);
                var buf = new byte[1 << 16];
                long done = 0;
                using var stall = new CancellationTokenSource();
                while (true)
                {
                    // Each read gets its own minute: a slow link may take as long as it needs, a dead one fails.
                    stall.CancelAfter(Stall);
                    int n;
                    try { n = await src.ReadAsync(buf, stall.Token); }
                    catch (OperationCanceledException) { throw new InvalidOperationException("The download stopped for a minute. Try again."); }
                    if (n <= 0) break;
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (m.Size > 0) progress?.Report((double)done / m.Size);
                }
            }
            await using (var fs = System.IO.File.OpenRead(part))
            {
                var hash = Convert.ToHexString(await SHA256.HashDataAsync(fs));
                if (fs.Length != m.Size || !hash.Equals(m.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("The download doesn't match the signed release (size or SHA-256), so it wasn't installed. Try again.");
            }
            System.IO.File.Move(part, file, true);
            return file;
        }
        catch
        {
            try { System.IO.File.Delete(part); } catch { }
            throw;
        }
    }
}
