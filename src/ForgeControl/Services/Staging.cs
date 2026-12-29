using System.Collections.Concurrent;
using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace ForgeControl.Services;

public sealed class FilamentInfo
{
    public int Tool { get; set; }
    public string Type { get; set; } = "";
    public string Color { get; set; } = "";
    public string Name { get; set; } = "";
    public double WeightG { get; set; }
    /// <summary>What to show: the slicer profile without its "(Claude 2026-11-03)" tag ("Anycubic PLA"), or the material.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public string Label => Name.Length > 0 ? SlicerProfiles.Pretty(Name) : Type;
}

/// <summary>What we know about one print job (job.json in its staging folder).</summary>
public sealed class JobInfo
{
    public string Printer { get; set; } = "";
    public string Host { get; set; } = "";
    public int MoonrakerPort { get; set; } = 7125;
    public string File { get; set; } = "";
    public string JobId { get; set; } = "";
    public DateTime Started { get; set; }
    public DateTime? Ended { get; set; }
    /// <summary>printing, finished (waiting for Save / Don't save).</summary>
    public string Status { get; set; } = "printing";
    public double PrintSeconds { get; set; }
    public double FilamentMm { get; set; }
    public long GcodeSize { get; set; }
    public bool GcodeComplete { get; set; }
    public string Slicer { get; set; } = "";
    public double EstimatedSeconds { get; set; }
    public double LayerHeight { get; set; }
    public double ObjectHeight { get; set; }
    public List<FilamentInfo> Filaments { get; set; } = new();
}

/// <summary>A print's files on this PC until you save it to the Gallery (or don't).</summary>
public sealed class StagedJob
{
    public required string Folder { get; init; }
    public required JobInfo Info { get; init; }

    /// <summary>
    /// Saved, dismissed or failed: the print no longer waits for Save / Don't save, so its job.json must never be
    /// written again. Without this, a gcode download that ended after the discard put the print back on the card.
    /// </summary>
    public bool Discarded { get; set; }

    public string GcodePath => Path.Combine(Folder, Path.GetFileName(Info.File.Replace('/', '\\')));
    public string CoverPath => Path.Combine(Folder, "cover.png");
    /// <summary>The print's name without what the slicer added ("Cube_PLA_7.9g_13m58s" → "Cube").</summary>
    public string DisplayName => NameCleaner.Clean(Path.GetFileName(Info.File));

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public void Save()
    {
        // Another copy of this print (loaded elsewhere) was discarded too: Staging keeps the list of folders by path.
        if (Discarded || Staging.IsDiscarded(Folder)) return;
        try { File.WriteAllText(Path.Combine(Folder, "job.json"), JsonSerializer.Serialize(Info, Json)); }
        catch (Exception e) { Log.Warn($"Couldn't save the details of {Info.File} for Save to Library", e); }
    }

    public static StagedJob? Load(string folder)
    {
        try
        {
            var info = JsonSerializer.Deserialize<JobInfo>(File.ReadAllText(Path.Combine(folder, "job.json")), Json);
            return info == null ? null : new StagedJob { Folder = folder, Info = info };
        }
        catch { return null; }
    }
}

public static class Staging
{
    public static string Root => Path.Combine(AppSettings.LocalFolder, "staging");

    /// <summary>
    /// One of ForgeControl's calibration tests, by the name it gives them on the printer (so also one another PC sent):
    /// its result goes into the preset, and the print is never offered for the Library.
    /// </summary>
    public static bool IsTest(string file) => file.Replace('\\', '/').StartsWith("ForgeControl/Calibration_", StringComparison.OrdinalIgnoreCase);

    static readonly HttpClient Download = new() { Timeout = TimeSpan.FromMinutes(30) };

    static string Safe(string s) => new(s.Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' ? c : '-').ToArray());

    /// <summary>
    /// Starts (or picks up again) staging for the print that's running: details and preview now,
    /// the gcode in the background.
    /// </summary>
    public static async Task<StagedJob?> BeginAsync(MoonrakerClient mr, string printer, int port, string file)
    {
        var meta = await mr.CallAsync("server.files.metadata", new JsonObject { ["filename"] = file }) as JsonObject;
        var jobId = meta?["job_id"]?.ToString();
        var started = meta?["print_start_time"] is JsonValue sv && sv.TryGetValue<double>(out var st)
            ? DateTimeOffset.FromUnixTimeMilliseconds((long)(st * 1000)).LocalDateTime : DateTime.Now;
        if (string.IsNullOrEmpty(jobId)) jobId = started.ToString("yyyyMMdd-HHmmss");

        var folder = Path.Combine(Root, $"{Safe(printer)}-{Safe(jobId)}");
        if (StagedJob.Load(folder) is { } existing) return existing;
        // Picked up again after the printer was renamed: its folder still has the old name.
        if (All().FirstOrDefault(j => j.Info.JobId == jobId && string.Equals(j.Info.Host, mr.Host, StringComparison.OrdinalIgnoreCase)) is { } renamed)
        {
            if (renamed.Info.Printer != printer) { renamed.Info.Printer = printer; renamed.Save(); }
            return renamed;
        }

        Directory.CreateDirectory(folder);
        var info = new JobInfo
        {
            Printer = printer,
            Host = mr.Host,
            MoonrakerPort = port,
            File = file,
            JobId = jobId,
            Started = started,
            GcodeSize = (long)(Num(meta?["size"]) ?? 0),
            Slicer = $"{meta?["slicer"]} {meta?["slicer_version"]}".Trim(),
            EstimatedSeconds = Num(meta?["estimated_time"]) ?? 0,
            LayerHeight = Num(meta?["layer_height"]) ?? 0,
            ObjectHeight = Num(meta?["object_height"]) ?? 0,
            Filaments = Filaments(meta),
        };
        var job = new StagedJob { Folder = folder, Info = info };
        job.Save();

        // Preview: the largest thumbnail the slicer embedded.
        try
        {
            var best = (meta?["thumbnails"] as JsonArray)?.OfType<JsonObject>()
                .OrderByDescending(t => Num(t["width"]) ?? 0).FirstOrDefault();
            if (PrinterFiles.ThumbnailPath(Path.GetDirectoryName(file)?.Replace('\\', '/') ?? "", best?["relative_path"]?.ToString()) is { } path)
            {
                var bytes = await MoonrakerClient.Http.GetByteArrayAsync(mr.GcodeFileUrl(path));
                await File.WriteAllBytesAsync(job.CoverPath, bytes);
            }
            else Log.Warn($"{file} has no picture on the printer (Save to Library will have no cover)");
        }
        catch (Exception e) { Log.Warn($"Couldn't get the picture of {file} for Save to Library", e); }

        _ = EnsureGcodeAsync(job);
        return job;
    }

    static double? Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : null;

    /// <summary>The filaments the print actually uses (grams &gt; 0), per toolhead, from the slicer's metadata.</summary>
    static List<FilamentInfo> Filaments(JsonObject? meta)
    {
        string[] Split(string key) => (meta?[key]?.ToString() ?? "").Split(';').Select(s => s.Trim('"', ' ')).ToArray();
        var types = Split("filament_type");
        var colors = Split("filament_colour");
        var names = (meta?["filament_name"]?.ToString() ?? "").Split("\";\"").Select(s => s.Trim('"', ' ')).ToArray();
        var weights = (meta?["filament_weight"] as JsonArray)?.Select(x => Num(x) ?? 0).ToArray() ?? Array.Empty<double>();
        var count = Math.Max(types.Length, weights.Length);
        var list = new List<FilamentInfo>();
        for (var i = 0; i < count; i++)
        {
            var w = i < weights.Length ? weights[i] : 0;
            if (weights.Length > 0 && w <= 0) continue;
            list.Add(new FilamentInfo
            {
                Tool = i,
                Type = i < types.Length ? types[i] : "",
                Color = i < colors.Length ? colors[i] : "",
                Name = i < names.Length ? names[i] : "",
                WeightG = Math.Round(w, 1),
            });
        }
        return list;
    }

    static readonly SemaphoreSlim DownloadLock = new(2, 2);

    static int _busy;

    /// <summary>True while a gcode is being downloaded: a backup should wait, not fight for the same disk.</summary>
    public static bool IsBusy => Volatile.Read(ref _busy) > 0;

    /// <summary>Makes sure the gcode is fully on disk (downloads it from the printer if needed).</summary>
    public static async Task<bool> EnsureGcodeAsync(StagedJob job)
    {
        if (job.Info.GcodeComplete && File.Exists(job.GcodePath)) return true;
        await DownloadLock.WaitAsync();
        Interlocked.Increment(ref _busy);
        try
        {
            if (job.Info.GcodeComplete && File.Exists(job.GcodePath)) return true;
            var escaped = string.Join('/', job.Info.File.Split('/').Select(Uri.EscapeDataString));
            var url = $"http://{job.Info.Host}:{job.Info.MoonrakerPort}/server/files/gcodes/{escaped}";
            var tmp = job.GcodePath + ".part";
            using (var resp = await Download.GetAsync(url, HttpCompletionOption.ResponseHeadersRead))
            {
                resp.EnsureSuccessStatusCode();
                await using var src = await resp.Content.ReadAsStreamAsync();
                await using var dst = File.Create(tmp);
                await src.CopyToAsync(dst);
            }
            File.Move(tmp, job.GcodePath, overwrite: true);
            job.Info.GcodeComplete = true;
            job.Save();
            return true;
        }
        catch { return false; }
        finally { Interlocked.Decrement(ref _busy); DownloadLock.Release(); }
    }

    // Read on a background thread (a download's Save after its await) while the UI thread adds to it: a plain HashSet
    // could throw or answer wrongly then.
    static readonly ConcurrentDictionary<string, byte> DiscardedFolders = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>True once this print's folder was discarded: no copy of it may write job.json again.</summary>
    public static bool IsDiscarded(string folder) => DiscardedFolders.ContainsKey(folder);

    /// <summary>
    /// Removes a staged print: saved, dismissed, or failed. job.json goes first, so the print stops waiting for Save /
    /// Don't save even when a file in the folder is still open (a copy in progress, or a virus check on a fresh gcode):
    /// before, the folder stayed, and the card asked about a print that had just been saved. CleanupOld removes what is
    /// left, as it does for any folder without a job.json.
    /// </summary>
    public static void Discard(StagedJob? job)
    {
        if (job == null) return;
        job.Discarded = true;
        DiscardedFolders.TryAdd(job.Folder, 0);
        var info = Path.Combine(job.Folder, "job.json");
        try { File.Delete(info); } catch (Exception e) { Log.Warn($"Couldn't remove {info}", e); }
        // Windows can keep the gcode locked for a moment; try a few times, then leave it to CleanupOld.
        for (var i = 0; i < 3; i++)
        {
            try { Directory.Delete(job.Folder, recursive: true); return; }
            catch (Exception e)
            {
                if (i == 2) Log.Warn($"Couldn't remove all of {job.Folder} yet; it is cleaned up later", e);
                else Thread.Sleep(120);
            }
        }
    }

    public static IEnumerable<StagedJob> All()
    {
        if (!Directory.Exists(Root)) yield break;
        foreach (var dir in Directory.EnumerateDirectories(Root))
            if (StagedJob.Load(dir) is { } j) yield return j;
    }

    /// <summary>A printer was renamed: its prints here (printing, or waiting to be saved) go by the new name.</summary>
    public static void RenamePrinter(string from, string to)
    {
        foreach (var j in All().Where(j => j.Info.Printer == from).ToList())
        {
            j.Info.Printer = to;
            j.Save();
        }
    }

    /// <summary>Finished prints still waiting for Save / Don't save, newest first.</summary>
    public static List<StagedJob> Pending(string printer) =>
        All().Where(j => j.Info.Printer == printer && j.Info.Status == "finished" && !IsTest(j.Info.File))
             .OrderByDescending(j => j.Info.Ended ?? j.Info.Started).ToList();

    /// <summary>Unsaved prints are kept for 7 days; folders without a readable job.json are removed.</summary>
    public static void CleanupOld()
    {
        // Discarded folders that are gone now need not be remembered: the list stays as long as one session's discards.
        foreach (var folder in DiscardedFolders.Keys)
            if (!Directory.Exists(folder)) DiscardedFolders.TryRemove(folder, out _);
        if (!Directory.Exists(Root)) return;
        foreach (var dir in Directory.EnumerateDirectories(Root))
        {
            var j = StagedJob.Load(dir);
            var when = j?.Info.Ended ?? j?.Info.Started ?? Directory.GetCreationTime(dir);
            if (j == null || when < DateTime.Now.AddDays(-7))
                try { Directory.Delete(dir, true); } catch { }
        }
    }
}
