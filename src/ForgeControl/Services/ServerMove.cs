using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace ForgeControl.Services;

public sealed record MoveFile(string Path, long Size);
public sealed record MoveManifest(string Hub, List<MoveFile> Files);
public sealed record MoveFinish(string Address, string Name, string Key);

/// <summary>
/// "Make this PC the server": a paired client takes over from the server.
/// 1. It copies the server's Gallery folder (projects, the slicer profiles master, queues) over Tailscale, and its settings
///    (printers, paired PCs, pop-up PCs, alerts).
/// 2. It tells the old server to become a client of it. The old server then answers every other client with
///    "moved to …" (HTTP 410 + headers) for two weeks, and they switch to the new address by themselves.
/// 3. It becomes the server. Paired PCs keep their keys (the list of paired PCs moved with the settings).
/// The old server's Gallery folder is left where it was, as a backup.
/// </summary>
public static class ServerMove
{
    public const string MovedHeader = "X-ForgeControl-Moved-To";
    public const string MovedNameHeader = "X-ForgeControl-Moved-Name";
    static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    // ---- the old server's side ----------------------------------------------------------------

    public static void Map(WebApplication app, AppSettings s)
    {
        app.MapGet("/api/move/manifest", () =>
        {
            var root = s.ProjectsFolder;
            if (!s.IsHub || string.IsNullOrEmpty(root) || !Directory.Exists(root))
                return Results.Json(new HubError("This server has no Library folder to move."), statusCode: 409);
            var files = Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories)
                .Select(f => new MoveFile(Path.GetRelativePath(root, f), SafeLength(f))).ToList();
            return Results.Json(new MoveManifest(HubServer.HubName, files));
        });

        app.MapGet("/api/move/file", (string path) =>
        {
            var root = s.ProjectsFolder;
            if (!s.IsHub || string.IsNullOrEmpty(root)) return Results.NotFound();
            var full = Path.GetFullPath(Path.Combine(root, path));
            var inside = Path.GetFullPath(root).TrimEnd('\\') + "\\";
            if (!full.StartsWith(inside, StringComparison.OrdinalIgnoreCase) || !File.Exists(full)) return Results.NotFound();
            return Results.File(new FileStream(full, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete), "application/octet-stream");
        });

        // The settings that belong to "the server" (not to this PC): printers, paired PCs, pop-ups, alerts.
        app.MapGet("/api/move/settings", () =>
        {
            if (!s.IsHub) return Results.Json(new HubError("This PC isn't the server."), statusCode: 409);
            var copy = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!;
            copy.ClaudeSessionId = null;
            copy.HubKey = null;
            return Results.Text(JsonSerializer.Serialize(copy), "application/json");
        });

        // The new server is ready: this PC becomes its client and points the others there.
        app.MapPost("/api/move/finish", (MoveFinish f, HttpContext ctx) =>
        {
            if (!s.IsHub) return Results.Json(new HubError("This PC isn't the server."), statusCode: 409);
            System.Windows.Application.Current.Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(500);   // let the answer go out first
                App.Runs.ForgetAll();    // the queues are run by the new server now
                s.Role = "client";
                s.HubAddress = f.Address;
                s.HubName = f.Name;
                s.HubKey = f.Key;
                s.HubVersion = null;
                s.MovedTo = f.Address;
                s.MovedToName = f.Name;
                s.MovedAt = DateTime.Now;
                s.Save();
                await App.ApplyRoleAsync();
                (System.Windows.Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
                App.Notify("ForgeControl Server moved", $"{f.Name} is the server now. This PC is its client; the Library folder here is kept as a backup.");
            });
            return Results.Json(new SaveReply("", "ok"));
        });
    }

    static long SafeLength(string f) { try { return new FileInfo(f).Length; } catch { return 0; } }

    /// <summary>The old server, for two weeks after a move: tells clients where the server went.</summary>
    public static bool Forwarding(AppSettings s) =>
        s.Role != "hub" && !string.IsNullOrEmpty(s.MovedTo) && s.MovedAt is { } at && DateTime.Now - at < TimeSpan.FromDays(14);

    /// <summary>A client heard "moved": use the new address from now on.</summary>
    public static bool Follow(HttpResponseMessage r)
    {
        if (r.StatusCode != System.Net.HttpStatusCode.Gone || !r.Headers.TryGetValues(MovedHeader, out var to)) return false;
        var address = to.FirstOrDefault();
        if (string.IsNullOrWhiteSpace(address)) return false;
        var name = r.Headers.TryGetValues(MovedNameHeader, out var n) ? n.FirstOrDefault() : null;
        System.Windows.Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            var s = App.Settings;
            if (s.HubAddress == address) return;
            s.HubAddress = address;
            if (!string.IsNullOrEmpty(name)) s.HubName = name;
            s.Save();
            App.Notify("ForgeControl Server moved", $"The server is {name ?? address} now. This PC follows it.");
        });
        return true;
    }

    // ---- the new server's side ------------------------------------------------------------------

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromMinutes(30) };

    static HttpRequestMessage Req(HttpMethod m, string path, HttpContent? body = null)
    {
        var s = App.Settings;
        var req = new HttpRequestMessage(m, new Uri(HubClient.BaseUri(s.HubAddress!), path)) { Content = body };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.HubKey);
        req.Headers.Add(HubServer.VersionHeader, Installer.Version);
        return req;
    }

    static async Task<HttpResponseMessage> Send(HttpRequestMessage req, HttpCompletionOption opt = HttpCompletionOption.ResponseContentRead)
    {
        var r = await Http.SendAsync(req, opt);
        if (r.IsSuccessStatusCode) return r;
        string msg;
        try { msg = (await r.Content.ReadFromJsonAsync<HubError>(Web))?.Error ?? $"The server answered {(int)r.StatusCode}."; }
        catch { msg = $"The server answered {(int)r.StatusCode}."; }
        throw new HubClient.HubException(msg);
    }

    /// <summary>
    /// Copies everything here and takes over. <paramref name="dest"/>: this PC's new Gallery folder.
    /// Files already there with the same size are skipped, so an interrupted move can simply be run again.
    /// </summary>
    public static async Task MoveHereAsync(string dest, IProgress<(string Text, double Part)> progress)
    {
        var s = App.Settings;
        if (!s.IsClient) throw new InvalidOperationException("Pair this PC with the server first.");
        var oldName = s.HubName ?? "the server";
        var port = s.HubPort;
        var myIp = (Environment.GetEnvironmentVariable("FORGECONTROL_HUB_LOOPBACK") == "1" ? "127.0.0.1" : null)
                   ?? HubServer.TailscaleAddresses().FirstOrDefault()?.ToString()
                   ?? throw new InvalidOperationException("Tailscale isn't connected on this PC, so the other PCs couldn't reach it as the server.");

        progress.Report(($"Asking {oldName} what to copy…", 0));
        var manifest = await (await Send(Req(HttpMethod.Get, "/api/move/manifest"))).Content.ReadFromJsonAsync<MoveManifest>(Web)
                       ?? throw new HubClient.HubException("The server sent an empty answer.");
        var oldSettingsJson = await (await Send(Req(HttpMethod.Get, "/api/move/settings"))).Content.ReadAsStringAsync();
        var old = JsonSerializer.Deserialize<AppSettings>(oldSettingsJson) ?? throw new HubClient.HubException("The server's settings couldn't be read.");

        // 1. The Gallery.
        Directory.CreateDirectory(dest);
        var total = Math.Max(1, manifest.Files.Sum(f => f.Size));
        long done = 0;
        var i = 0;
        foreach (var f in manifest.Files)
        {
            i++;
            var target = Path.GetFullPath(Path.Combine(dest, f.Path));
            if (!target.StartsWith(Path.GetFullPath(dest).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) continue;
            if (File.Exists(target) && new FileInfo(target).Length == f.Size) { done += f.Size; continue; }
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            progress.Report(($"Copying {i} of {manifest.Files.Count}: {f.Path}", (double)done / total));
            using var r = await Send(Req(HttpMethod.Get, "/api/move/file?path=" + Uri.EscapeDataString(f.Path)), HttpCompletionOption.ResponseHeadersRead);
            var tmp = target + ".part";
            await using (var src = await r.Content.ReadAsStreamAsync())
            await using (var dst = File.Create(tmp))
            {
                var buf = new byte[1 << 16];
                int n;
                var last = DateTime.MinValue;
                while ((n = await src.ReadAsync(buf)) > 0)
                {
                    await dst.WriteAsync(buf.AsMemory(0, n));
                    done += n;
                    if (DateTime.Now - last > TimeSpan.FromMilliseconds(250))
                    {
                        last = DateTime.Now;
                        progress.Report(($"Copying {i} of {manifest.Files.Count}: {f.Path}  ({done / 1048576.0:0} of {total / 1048576.0:0} MB)", (double)done / total));
                    }
                }
            }
            File.Move(tmp, target, true);
        }

        // 2. The slicer: the master presets go into this PC's slicer first, so nothing looks deleted when it takes over.
        progress.Report(("Putting the slicer presets into this PC's slicer…", 1));
        var master = new[] { ProfileHub.FolderName, ProfileHub.OldFolderName }
            .Select(n => Path.Combine(dest, n, "current")).FirstOrDefault(Directory.Exists) ?? "";
        if (Directory.Exists(master))
        {
            var mine = SlicerUserFiles.Scan(SlicerUserFiles.Dir);
            foreach (var (pk, (hash, _)) in SlicerUserFiles.Scan(master))
                if (!mine.TryGetValue(pk, out var m) || m.Hash != hash)
                    if (SlicerUserFiles.Read(master, pk) is { } file) SlicerUserFiles.Write(SlicerUserFiles.Dir, file);
        }

        // 3. Hand over: a key for the old server (it becomes a client of this PC), then tell it.
        var key = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        var clients = old.Clients.Where(c => !string.Equals(c.Name, Environment.MachineName, StringComparison.OrdinalIgnoreCase)
                                             && !string.Equals(c.Name, oldName, StringComparison.OrdinalIgnoreCase)).ToList();
        clients.Add(new PairedClient { Name = oldName, KeyHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))), Paired = DateTime.Now, LastSeen = DateTime.Now });
        var address = $"{myIp}:{port}";
        progress.Report(($"Telling {oldName} to hand over…", 1));
        await Send(Req(HttpMethod.Post, "/api/move/finish", JsonContent.Create(new MoveFinish(address, Environment.MachineName, key), options: Web)));

        // 4. This PC is the server now.
        s.Clients = clients;
        s.PopupPc = old.PopupPc ?? new();
        s.JobOrigins = old.JobOrigins ?? new();
        s.Notifications = old.Notifications ?? s.Notifications;

        s.ProjectsFolder = dest;
        s.Role = "hub";
        s.HubKey = null;
        s.HubName = null;
        s.HubAddress = null;
        s.HubVersion = null;
        s.MovedTo = null;
        s.MovedToName = null;
        s.MovedAt = null;
        // The queues: this PC runs them now.
        s.ActiveRuns.Clear();
        foreach (var run in Directory.EnumerateFiles(dest, "run.json", SearchOption.AllDirectories))
        {
            try
            {
                var text = File.ReadAllText(run);
                var r = JsonSerializer.Deserialize<RunInfo>(text);
                if (r == null || r.Plates.All(p => p.Status == "done")) continue;
                r.Owner = Environment.MachineName;
                File.WriteAllText(run, JsonSerializer.Serialize(r, new JsonSerializerOptions { WriteIndented = true }));
                s.ActiveRuns.Add(Path.GetDirectoryName(run)!);
            }
            catch (Exception e) { Log.Warn($"Server move: couldn't take over the queue in {run}", e); }
        }
        s.Save();
        if (old.Printers is { Count: > 0 }) ((App)System.Windows.Application.Current).ApplyPrinters(old.Printers);
        App.Runs.AdoptActive();
        await App.ApplyRoleAsync();
        (System.Windows.Application.Current.MainWindow as MainWindow)?.RefreshGalleryIfShown();
        progress.Report(($"This PC is the server now ({address}). {oldName} and the other PCs connect here by themselves.", 1));
    }
}
