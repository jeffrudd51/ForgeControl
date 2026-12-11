using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace ForgeControl.Services;

// ---- One set of the slicer profiles (DESIGN.md §12) ---------------------------------------------------
public sealed record ProfileEntry(string Hash, DateTime Updated, bool Deleted, string By);
public sealed record ProfileFile(string Key, string Json, string? Info);
public sealed record ProfilePut(string Key, string Json, string? Info, DateTime Modified);
public sealed record ProfilePutReply(string Result, string Hash);
public sealed record ProfileKey(string Key);

/// <summary>
/// Your own slicer presets (printer, filament, process) as files: key "filament/Sunlu PETG" ↔
/// &lt;the slicer's data folder&gt;\user\default\filament\Sunlu PETG.json (+ .info).
/// </summary>
public static class SlicerUserFiles
{
    public static readonly string[] Types = { "machine", "filament", "process" };

    /// <summary>Where this PC's slicer keeps your presets (FORGECONTROL_SLICER_USER overrides it, for testing).</summary>
    public static string Dir
    {
        get
        {
            if (Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_USER") is { Length: > 0 } t) return t;
            var user = Path.Combine(SlicerProfiles.AppData, "user");
            // A slicer signed in to an account keeps presets under user\<id>; otherwise user\default.
            if (Directory.Exists(user))
            {
                var dirs = Directory.EnumerateDirectories(user).Where(d => Types.Any(x => Directory.Exists(Path.Combine(d, x)))).ToList();
                if (dirs.Count == 1) return dirs[0];
            }
            return Path.Combine(user, "default");
        }
    }

    public static bool ValidKey(string key)
    {
        var i = key.IndexOf('/');
        if (i <= 0 || !Types.Contains(key[..i])) return false;
        var name = key[(i + 1)..];
        return name.Length > 0 && name.Length < 200 && !name.Contains("..") && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    public static string JsonPath(string dir, string key) => Path.Combine(dir, key[..key.IndexOf('/')], key[(key.IndexOf('/') + 1)..] + ".json");

    public static string Hash(string json) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(json)))[..20];

    /// <summary>key → (hash, last written) for every preset in a folder.</summary>
    public static Dictionary<string, (string Hash, DateTime Modified)> Scan(string dir)
    {
        var map = new Dictionary<string, (string, DateTime)>(StringComparer.OrdinalIgnoreCase);
        foreach (var t in Types)
        {
            var d = Path.Combine(dir, t);
            if (!Directory.Exists(d)) continue;
            foreach (var f in Directory.EnumerateFiles(d, "*.json"))
            {
                try { map[$"{t}/{Path.GetFileNameWithoutExtension(f)}"] = (Hash(File.ReadAllText(f)), File.GetLastWriteTimeUtc(f)); }
                catch { /* being written: next scan */ }
            }
        }
        return map;
    }

    public static ProfileFile? Read(string dir, string key)
    {
        var f = JsonPath(dir, key);
        if (!File.Exists(f)) return null;
        var info = Path.ChangeExtension(f, ".info");
        return new ProfileFile(key, File.ReadAllText(f), File.Exists(info) ? File.ReadAllText(info) : null);
    }

    public static void Write(string dir, ProfileFile p)
    {
        var f = JsonPath(dir, p.Key);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, p.Json);
        var info = Path.ChangeExtension(f, ".info");
        if (p.Info != null) File.WriteAllText(info, p.Info);
    }

    public static void Delete(string dir, string key)
    {
        var f = JsonPath(dir, key);
        try { File.Delete(f); } catch { }
        try { File.Delete(Path.ChangeExtension(f, ".info")); } catch { }
    }

    /// <summary>The same preset under a new name ("Sunlu PETG (from WORK-PC)"): file name and "name" inside both change.</summary>
    public static ProfileFile Renamed(ProfileFile p, string newName)
    {
        var json = p.Json;
        try
        {
            if (JsonNode.Parse(p.Json) is JsonObject o)
            {
                o["name"] = newName;
                json = o.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
            }
        }
        catch (Exception e) { Log.Warn($"Presets: couldn't rename the copy inside {p.Key}", e); }
        // A copy is a new preset: drop the old one's ids so the slicer doesn't treat them as the same.
        var info = p.Info == null ? null : string.Join("\n", p.Info.Split('\n').Select(l =>
            l.StartsWith("setting_id", StringComparison.Ordinal) ? "setting_id = " : l));
        return new ProfileFile(p.Key[..(p.Key.IndexOf('/') + 1)] + newName, json, info);
    }

    public static bool SlicerRunning()
    {
        try { return SlicerProfiles.Exe is { } exe && System.Diagnostics.Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Length > 0; }
        catch { return false; }
    }
}

/// <summary>
/// The server's master copy: what's in the server's own the slicer, a backup in the Gallery folder
/// ("the slicer profiles\current"), and the last 10 replaced versions of each ("the slicer profiles\history").
/// Clients send their edits here; newest edit wins.
/// </summary>
public static class ProfileHub
{
    static readonly object Gate = new();
    static Dictionary<string, ProfileEntry> _manifest = new(StringComparer.OrdinalIgnoreCase);
    static bool _loaded;
    static System.Threading.Timer? _timer;
    const int Keep = 10;

    /// <summary>The master copy's folder name (in the Library, else in this PC's ForgeControl folder).</summary>
    public const string FolderName = "Slicer presets";
    /// <summary>Its name before 0.1.0: moved to <see cref="FolderName"/> the first time it's needed.</summary>
    public const string OldFolderName = "Forca profiles";

    public static string Root
    {
        get
        {
            var parent = App.Settings.ProjectsFolder is { Length: > 0 } p && Directory.Exists(p) ? p : AppSettings.LocalFolder;
            var root = Path.Combine(parent, FolderName);
            var old = Path.Combine(parent, OldFolderName);
            if (!Directory.Exists(root) && Directory.Exists(old))
                try { Directory.Move(old, root); Log.Info($"Slicer presets: the master copy's folder is now {root}"); }
                catch (Exception e) { Log.Warn($"Slicer presets: couldn't rename {old}; using it as it is", e); return old; }
            return root;
        }
    }
    static string ManifestPath => Path.Combine(Root, "manifest.json");
    static string Current => Path.Combine(Root, "current");
    static string History => Path.Combine(Root, "history");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static int Count { get { lock (Gate) return _manifest.Values.Count(e => !e.Deleted); } }
    public static DateTime? LastChange { get { lock (Gate) return _manifest.Count == 0 ? null : _manifest.Values.Max(e => e.Updated).ToLocalTime(); } }

    /// <summary>A paired PC changed a profile while the slicer is open on this PC (name, PC).</summary>
    public static event Action<string, string>? UpdatedWhileOpen;

    public static void Start()
    {
        _timer ??= new System.Threading.Timer(_ =>
        {
            try { ScanOwn(); _scanError = ""; }
            catch (Exception e)
            {
                if (e.Message != _scanError) Log.Warn("Slicer presets: couldn't read this PC's presets for the master copy", e);
                _scanError = e.Message;
            }
        }, null, TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(30));
    }

    public static void Stop() { _timer?.Dispose(); _timer = null; }

    static string _scanError = "";

    /// <summary>The server's own check of its slicer presets: "" when fine (for Diagnostics).</summary>
    public static string ScanError => _scanError;

    static void Load()
    {
        if (_loaded) return;
        _loaded = true;
        try
        {
            if (File.Exists(ManifestPath))
                _manifest = new(JsonSerializer.Deserialize<Dictionary<string, ProfileEntry>>(File.ReadAllText(ManifestPath)) ?? new(), StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception e) { Log.Warn("Slicer presets: the master copy's list can't be read; it's rebuilt from the files", e); }
    }

    static void SaveManifest()
    {
        Directory.CreateDirectory(Root);
        File.WriteAllText(ManifestPath, JsonSerializer.Serialize(_manifest, Json));
    }

    /// <summary>Keep what's being replaced: history\filament\Sunlu PETG\20261120-140501[ from X].json (last 10).</summary>
    static void Archive(string key, string? note = null, ProfileFile? content = null)
    {
        var old = content ?? SlicerUserFiles.Read(Current, key);
        if (old == null) return;
        var dir = Path.Combine(History, key.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(dir);
        var stem = DateTime.Now.ToString("yyyyMMdd-HHmmss") + (note is { Length: > 0 } ? " " + string.Concat(note.Split(Path.GetInvalidFileNameChars())) : "");
        File.WriteAllText(Path.Combine(dir, stem + ".json"), old.Json);
        if (old.Info != null) File.WriteAllText(Path.Combine(dir, stem + ".info"), old.Info);
        foreach (var f in Directory.EnumerateFiles(dir, "*.json").OrderByDescending(f => f).Skip(Keep))
        {
            try { File.Delete(f); File.Delete(Path.ChangeExtension(f, ".info")); } catch { }
        }
    }

    /// <summary>Edits made in the server's own the slicer become the master copy.</summary>
    public static void ScanOwn()
    {
        if (!App.Settings.IsHub) return;
        var changed = false;
        lock (Gate)
        {
            Load();
            var own = SlicerUserFiles.Scan(SlicerUserFiles.Dir);
            foreach (var (key, (hash, modified)) in own)
            {
                if (_manifest.TryGetValue(key, out var e) && !e.Deleted && e.Hash == hash) continue;
                if (SlicerUserFiles.Read(SlicerUserFiles.Dir, key) is not { } file) continue;
                Archive(key);
                SlicerUserFiles.Write(Current, file);
                _manifest[key] = new ProfileEntry(hash, modified, false, HubServer.HubName);
                changed = true;
            }
            // No presets at all (the slicer reinstalled, or signed in to another folder): don't take that as "delete everything".
            var live = _manifest.Values.Count(e => !e.Deleted);
            var missing = _manifest.Count(kv => !kv.Value.Deleted && !own.ContainsKey(kv.Key));
            var trustDeletes = own.Count > 0 && !(missing > 5 && missing * 2 > live);
            foreach (var (key, e) in _manifest.ToList())
            {
                if (e.Deleted || own.ContainsKey(key) || !trustDeletes) continue;
                Archive(key, "deleted");
                SlicerUserFiles.Delete(Current, key);
                _manifest[key] = e with { Deleted = true, Updated = DateTime.UtcNow, By = HubServer.HubName };
                changed = true;
            }
            if (changed) SaveManifest();
        }
        if (changed) SlicerProfiles.Reload();
    }

    static ProfilePutReply Put(ProfilePut p, string from)
    {
        var hash = SlicerUserFiles.Hash(p.Json);
        lock (Gate)
        {
            Load();
            if (_manifest.TryGetValue(p.Key, out var e) && !e.Deleted)
            {
                if (e.Hash == hash) return new("same", hash);
                if (e.Updated > p.Modified.ToUniversalTime())
                {
                    // Changed here more recently: ours stays, theirs is kept in the history.
                    Archive(p.Key, $"from {from}, not used", new ProfileFile(p.Key, p.Json, p.Info));
                    return new("kept", e.Hash);
                }
            }
            Archive(p.Key);
            var file = new ProfileFile(p.Key, p.Json, p.Info);
            SlicerUserFiles.Write(Current, file);
            SlicerUserFiles.Write(SlicerUserFiles.Dir, file);
            _manifest[p.Key] = new ProfileEntry(hash, p.Modified.ToUniversalTime(), false, from);
            SaveManifest();
        }
        SlicerProfiles.Reload();
        if (SlicerUserFiles.SlicerRunning()) UpdatedWhileOpen?.Invoke(p.Key[(p.Key.IndexOf('/') + 1)..], from);
        return new("saved", hash);
    }

    static void Remove(string key, string from)
    {
        lock (Gate)
        {
            Load();
            if (!_manifest.TryGetValue(key, out var e) || e.Deleted) return;
            Archive(key, $"deleted by {from}");
            SlicerUserFiles.Delete(Current, key);
            SlicerUserFiles.Delete(SlicerUserFiles.Dir, key);
            _manifest[key] = e with { Deleted = true, Updated = DateTime.UtcNow, By = from };
            SaveManifest();
        }
        SlicerProfiles.Reload();
    }

    static IResult Bad(string m, int code = 400) => Results.Json(new HubError(m), statusCode: code);

    public static void Map(WebApplication app, Func<HttpContext, string> who)
    {
        app.MapGet("/api/profiles", () =>
        {
            ScanOwn();
            lock (Gate) return Results.Json(new Dictionary<string, ProfileEntry>(_manifest));
        });
        app.MapGet("/api/profiles/file", (string key) =>
        {
            if (!SlicerUserFiles.ValidKey(key)) return Bad("Bad profile name.");
            lock (Gate) return SlicerUserFiles.Read(Current, key) is { } f ? Results.Json(f) : Bad("No such profile.", 404);
        });
        app.MapPost("/api/profiles/put", (ProfilePut p, HttpContext ctx) =>
        {
            if (!SlicerUserFiles.ValidKey(p.Key)) return Bad("Bad profile name.");
            try { JsonNode.Parse(p.Json); } catch { return Bad("That profile isn't valid JSON."); }
            return Results.Json(Put(p, who(ctx)));
        });
        app.MapPost("/api/profiles/delete", (ProfileKey k, HttpContext ctx) =>
        {
            if (!SlicerUserFiles.ValidKey(k.Key)) return Bad("Bad profile name.");
            Remove(k.Key, who(ctx));
            return Results.Json(new ProfilePutReply("deleted", ""));
        });
    }
}

/// <summary>
/// A client keeps its own the slicer in step with the server's profiles: pulls changes, sends its own edits back.
/// The first time, profiles only on this PC are added to the server; same-named ones that differ are kept as
/// "&lt;name&gt; (from &lt;this PC&gt;)" and the server's version is used.
/// </summary>
public static class ProfileClient
{
    sealed class State
    {
        public string Hub { get; set; } = "";
        public Dictionary<string, string> Synced { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    }

    static readonly SemaphoreSlim Gate = new(1, 1);
    static System.Windows.Threading.DispatcherTimer? _timer;
    static string StatePath => Path.Combine(AppSettings.LocalFolder, "forca-sync.json");

    public static string StatusText { get; private set; } = "";
    static bool _failing;
    public static DateTime? LastSync { get; private set; }
    /// <summary>Profiles changed in this PC's slicer while it was open (the Slicer tab reloads them by itself).</summary>
    public static event Action<int>? UpdatedWhileOpen;
    public static event Action? Changed;

    public static void Start()
    {
        Stop();
        if (!App.Settings.IsClient) return;
        _timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _timer.Tick += async (_, _) => await SyncAsync();
        _timer.Start();
        _ = SyncAsync();
    }

    public static void Stop() { _timer?.Stop(); _timer = null; }

    static State LoadState()
    {
        try { return JsonSerializer.Deserialize<State>(File.ReadAllText(StatePath)) is { } s ? new State { Hub = s.Hub, Synced = new(s.Synced, StringComparer.OrdinalIgnoreCase) } : new(); }
        catch { return new(); }
    }

    static void SaveState(State s)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(StatePath)!);
        File.WriteAllText(StatePath, JsonSerializer.Serialize(s, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static async Task SyncAsync()
    {
        if (!App.Settings.IsClient || !await Gate.WaitAsync(0)) return;
        try
        {
            var dir = SlicerUserFiles.Dir;
            var me = Environment.MachineName;
            var state = LoadState();
            var hubId = App.Settings.HubAddress ?? "";
            var hub = await HubClient.SlicerProfilesAsync();
            var local = await Task.Run(() => SlicerUserFiles.Scan(dir));
            var first = state.Hub != hubId;   // never synced with this server: merge
            // Most presets gone at once (the slicer reinstalled, another folder): merge again rather than delete them everywhere.
            var gone = state.Synced.Keys.Count(k => !local.ContainsKey(k));
            if (gone > 5 && gone * 2 > state.Synced.Count) first = true;
            if (first) state = new State { Hub = hubId };
            int pulled = 0, sent = 0;

            async Task Pull(string key)
            {
                var f = await HubClient.ProfileFileAsync(key);
                SlicerUserFiles.Write(dir, f);
                state.Synced[key] = SlicerUserFiles.Hash(f.Json);
                pulled++;
            }
            async Task<bool> Push(string key, DateTime modified)
            {
                var f = SlicerUserFiles.Read(dir, key);
                if (f == null) return false;
                var r = await HubClient.PutProfileAsync(new ProfilePut(key, f.Json, f.Info, modified));
                if (r.Result == "kept") { await Pull(key); return false; }   // the server's is newer
                state.Synced[key] = r.Hash;
                sent++;
                return true;
            }

            foreach (var key in local.Keys.Union(hub.Keys, StringComparer.OrdinalIgnoreCase).ToList())
            {
                var hasLocal = local.TryGetValue(key, out var l);
                var hasHub = hub.TryGetValue(key, out var h) && !h.Deleted;
                var synced = state.Synced.TryGetValue(key, out var s) ? s : null;

                if (first)
                {
                    if (hasLocal && hasHub && l.Hash != h!.Hash)
                    {
                        // Both have it, different: keep ours as a copy, use the server's.
                        var name = key[(key.IndexOf('/') + 1)..];
                        var copy = SlicerUserFiles.Renamed(SlicerUserFiles.Read(dir, key)!, $"{name} (from {me})");
                        if (!hub.ContainsKey(copy.Key) && !local.ContainsKey(copy.Key))
                        {
                            SlicerUserFiles.Write(dir, copy);
                            var r = await HubClient.PutProfileAsync(new ProfilePut(copy.Key, copy.Json, copy.Info, DateTime.UtcNow));
                            state.Synced[copy.Key] = r.Hash;
                            sent++;
                        }
                        await Pull(key);
                    }
                    else if (hasLocal && hasHub) state.Synced[key] = l.Hash;
                    else if (hasLocal) await Push(key, l.Modified);
                    else if (hasHub) await Pull(key);
                    continue;
                }

                var localChanged = hasLocal ? l.Hash != synced : synced != null;
                var hubChanged = hasHub ? h!.Hash != synced : synced != null;
                if (!localChanged && !hubChanged) continue;

                if (localChanged && !hubChanged)
                {
                    if (hasLocal) await Push(key, l.Modified);
                    else if (synced != null) { await HubClient.DeleteProfileAsync(key); state.Synced.Remove(key); sent++; }
                }
                else if (hubChanged && !localChanged)
                {
                    if (hasHub) await Pull(key);
                    else { SlicerUserFiles.Delete(dir, key); state.Synced.Remove(key); pulled++; }
                }
                else
                {
                    // Changed on both sides. Same content: fine. Otherwise newest wins (the server keeps the other in its history).
                    if (hasLocal && hasHub && l.Hash == h!.Hash) state.Synced[key] = l.Hash;
                    else if (hasLocal) await Push(key, l.Modified);
                    else if (hasHub) await Pull(key);
                    else state.Synced.Remove(key);
                }
            }
            SaveState(state);
            if (pulled > 0) SlicerProfiles.Reload();
            LastSync = DateTime.Now;
            StatusText = $"In step with {App.Settings.HubName ?? "the server"} ({hub.Values.Count(e => !e.Deleted)} profiles), checked {LastSync:h:mm tt}"
                         + (pulled + sent > 0 ? $": {pulled} updated here, {sent} sent." : ".");
            if (pulled > 0 && SlicerUserFiles.SlicerRunning()) UpdatedWhileOpen?.Invoke(pulled);
            if (pulled + sent > 0) Log.Info($"Slicer presets: {pulled} updated from the server, {sent} sent to it");
            if (_failing) { Log.Info("Slicer presets: in step with the server again"); _failing = false; }
        }
        catch (Exception e)
        {
            StatusText = "Slicer presets not synced: " + e.Message;
            if (!_failing) Log.Warn("Slicer presets: sync with the server failed", e);   // once per outage, not every 30 s
            _failing = true;
        }
        finally
        {
            Gate.Release();
            Changed?.Invoke();
        }
    }
}
