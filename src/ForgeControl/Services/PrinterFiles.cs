using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>A gcode file on a printer, with what Moonraker read from it.</summary>
public sealed class PrinterFile
{
    public string Path { get; init; } = "";               // relative to gcodes/, e.g. "ForgeControl/x.gcode"
    public string Name => System.IO.Path.GetFileNameWithoutExtension(Path);
    public string Folder => System.IO.Path.GetDirectoryName(Path)?.Replace('\\', '/') ?? "";
    public long Size { get; init; }
    public DateTime Modified { get; init; }
    public double EstimatedSeconds { get; set; }
    public double FilamentGrams { get; set; }
    public string Slicer { get; set; } = "";
    public string? ThumbnailPath { get; set; }            // relative to gcodes/
    public bool FromForgeControl => PrintService.IsOurs(Path);
}

/// <summary>One job in the printer's history.</summary>
public sealed class PrinterJob
{
    /// <summary>The printer's own number for the job.</summary>
    public string Id { get; init; } = "";
    public string File { get; init; } = "";
    public string Status { get; init; } = "";             // completed, cancelled, error, klippy_shutdown, in_progress …
    public DateTime Started { get; init; }
    public double PrintSeconds { get; init; }
    public double FilamentMm { get; init; }
    public double FilamentGrams { get; init; }
    /// <summary>What the sliced file says each toolhead uses, in grams (empty when it doesn't say), and the length in all.</summary>
    public double[] HeadGrams { get; init; } = [];
    public double PlannedMm { get; init; }
    public bool Exists { get; init; }
    public string? ThumbnailPath { get; init; }
}

/// <summary>Files, job history, disk space and heaters on one printer (Moonraker's own API).</summary>
public static class PrinterFiles
{
    public static async Task<List<PrinterFile>> ListAsync(MoonrakerClient mr)
    {
        var r = await mr.CallAsync("server.files.list", new JsonObject { ["root"] = "gcodes" }, timeoutSeconds: 30);
        var list = new List<PrinterFile>();
        if (r is JsonArray a)
            foreach (var f in a.OfType<JsonObject>())
            {
                var path = J.Str(f["path"]) ?? J.Str(f["filename"]) ?? "";
                if (!path.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase)) continue;
                list.Add(new PrinterFile
                {
                    Path = path,
                    Size = (long)(J.Num(f["size"]) ?? 0),
                    Modified = DateTimeOffset.FromUnixTimeMilliseconds((long)((J.Num(f["modified"]) ?? 0) * 1000)).LocalDateTime,
                });
            }
        return list.OrderByDescending(f => f.Modified).ToList();
    }

    /// <summary>Fills in print time, filament, slicer and picture from Moonraker's metadata.</summary>
    public static async Task ReadMetadataAsync(MoonrakerClient mr, PrinterFile f)
    {
        var m = await mr.CallAsync("server.files.metadata", new JsonObject { ["filename"] = f.Path });
        f.EstimatedSeconds = J.Num(m?["estimated_time"]) ?? 0;
        f.FilamentGrams = J.Num(m?["filament_weight_total"]) ?? 0;
        f.Slicer = J.Str(m?["slicer"]) ?? "";
        f.ThumbnailPath = BestThumbnail(m?["thumbnails"], f.Folder);
    }

    static string? BestThumbnail(JsonNode? thumbs, string folder)
    {
        JsonObject? best = null;
        if (thumbs is JsonArray a)
            foreach (var t in a.OfType<JsonObject>())
                if (best == null || (J.Num(t["width"]) ?? 0) > (J.Num(best["width"]) ?? 0)) best = t;
        return ThumbnailPath(folder, J.Str(best?["relative_path"]));
    }

    /// <summary>
    /// A thumbnail's path under gcodes/. Standard Moonraker gives it relative to the file's folder (".thumbs/x.png"
    /// for "ForgeControl/x.gcode"), but the U1's Moonraker gives it from the top (".thumbs/ForgeControl/x.png").
    /// </summary>
    public static string? ThumbnailPath(string folder, string? rel)
    {
        if (string.IsNullOrEmpty(rel)) return null;
        if (folder.Length == 0 || rel.StartsWith($".thumbs/{folder}/", StringComparison.OrdinalIgnoreCase)
                               || rel.StartsWith($"{folder}/", StringComparison.OrdinalIgnoreCase)) return rel;
        return $"{folder}/{rel}";
    }

    /// <summary>A copy on the printer itself, both paths relative to gcodes/ (an older copy is replaced).</summary>
    public static Task CopyAsync(MoonrakerClient mr, string from, string to) =>
        mr.CallAsync("server.files.copy", new JsonObject { ["source"] = "gcodes/" + from, ["dest"] = "gcodes/" + to }, timeoutSeconds: 120);

    public static Task DeleteAsync(MoonrakerClient mr, string path) =>
        mr.CallAsync("server.files.delete_file", new JsonObject { ["path"] = "gcodes/" + path }, timeoutSeconds: 30);

    /// <summary>(total, used, free) bytes on the printer's storage.</summary>
    public static async Task<(long Total, long Used, long Free)?> DiskAsync(MoonrakerClient mr)
    {
        var r = await mr.CallAsync("server.files.get_directory", new JsonObject { ["path"] = "gcodes", ["extended"] = false });
        if (r?["disk_usage"] is not JsonObject d) return null;
        return ((long)(J.Num(d["total"]) ?? 0), (long)(J.Num(d["used"]) ?? 0), (long)(J.Num(d["free"]) ?? 0));
    }

    public static async Task<List<PrinterJob>> HistoryAsync(MoonrakerClient mr, int limit = 200)
    {
        var r = await mr.CallAsync("server.history.list", new JsonObject { ["limit"] = limit, ["order"] = "desc" }, timeoutSeconds: 30);
        var list = new List<PrinterJob>();
        if (r?["jobs"] is JsonArray a)
            foreach (var j in a.OfType<JsonObject>())
            {
                var file = J.Str(j["filename"]) ?? "";
                var meta = j["metadata"] as JsonObject;
                list.Add(new PrinterJob
                {
                    Id = j["job_id"]?.ToString() ?? "",
                    File = file,
                    Status = J.Str(j["status"]) ?? "",
                    Started = DateTimeOffset.FromUnixTimeMilliseconds((long)((J.Num(j["start_time"]) ?? 0) * 1000)).LocalDateTime,
                    PrintSeconds = J.Num(j["print_duration"]) ?? 0,
                    FilamentMm = J.Num(j["filament_used"]) ?? 0,
                    FilamentGrams = J.Num(meta?["filament_weight_total"]) ?? 0,
                    HeadGrams = (meta?["filament_weights"] as JsonArray)?.Select(g => J.Num(g) ?? 0).ToArray() ?? [],
                    PlannedMm = (meta?["filament_used_mm"] as JsonArray)?.Sum(m => J.Num(m) ?? 0) ?? J.Num(meta?["filament_total"]) ?? 0,
                    Exists = J.Bool(j["exists"]),
                    ThumbnailPath = BestThumbnail(meta?["thumbnails"], System.IO.Path.GetDirectoryName(file)?.Replace('\\', '/') ?? ""),
                });
            }
        return list;
    }

    // ---- pictures ---------------------------------------------------------------------------

    static readonly Dictionary<string, ImageSource?> Pictures = new();

    /// <summary>A file's picture from the printer (cached per printer and path for this session).</summary>
    public static async Task<ImageSource?> PictureAsync(MoonrakerClient mr, string? relative)
    {
        if (relative == null) return null;
        var key = mr.Host + "|" + relative;
        lock (Pictures) if (Pictures.TryGetValue(key, out var cached)) return cached;
        ImageSource? img = null;
        try
        {
            var bytes = await MoonrakerClient.Http.GetByteArrayAsync(mr.GcodeFileUrl(relative));
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.StreamSource = new MemoryStream(bytes);
            bmp.EndInit();
            bmp.Freeze();
            img = bmp;
        }
        catch { /* no picture: the row shows an empty frame */ }
        lock (Pictures) Pictures[key] = img;
        return img;
    }

    // ---- console and macros -----------------------------------------------------------------

    /// <summary>Klipper's recent console lines (Moonraker keeps a backlog), oldest first: (time, text, was it a command).</summary>
    public static async Task<List<(DateTime Time, string Text, bool Command)>> ConsoleBacklogAsync(MoonrakerClient mr, int count = 200)
    {
        var r = await mr.CallAsync("server.gcode_store", new JsonObject { ["count"] = count }, timeoutSeconds: 20);
        var list = new List<(DateTime, string, bool)>();
        if (r?["gcode_store"] is JsonArray a)
            foreach (var e in a.OfType<JsonObject>())
                list.Add((DateTimeOffset.FromUnixTimeMilliseconds((long)((J.Num(e["time"]) ?? 0) * 1000)).LocalDateTime,
                          J.Str(e["message"]) ?? "", J.Str(e["type"]) == "command"));
        return list;
    }

    /// <summary>The printer's macros (not the hidden ones, whose names start with "_"), with their descriptions.</summary>
    public static async Task<List<(string Name, string Description)>> MacrosAsync(MoonrakerClient mr)
    {
        var objects = await mr.CallAsync("printer.objects.list", timeoutSeconds: 20);
        var names = (objects?["objects"] as JsonArray)?.Select(o => J.Str(o) ?? "")
            .Where(o => o.StartsWith("gcode_macro ", StringComparison.OrdinalIgnoreCase))
            .Select(o => o["gcode_macro ".Length..].Trim())
            .Where(n => n.Length > 0 && !n.StartsWith('_'))
            .ToList() ?? new();
        var descriptions = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var cfg = await mr.CallAsync("printer.objects.query",
                new JsonObject { ["objects"] = new JsonObject { ["configfile"] = new JsonArray("settings") } }, timeoutSeconds: 20);
            if (cfg?["status"]?["configfile"]?["settings"] is JsonObject settings)
                foreach (var (key, val) in settings)
                    if (key.StartsWith("gcode_macro ", StringComparison.OrdinalIgnoreCase) && J.Str(val?["description"]) is { Length: > 0 } d)
                        descriptions[key["gcode_macro ".Length..].Trim()] = d;
        }
        catch { /* descriptions are a nice-to-have */ }
        return names.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(n => (n.ToUpperInvariant(), descriptions.TryGetValue(n, out var d) && d != "G-Code macro" ? d : "")).ToList();
    }

    // ---- heaters ------------------------------------------------------------------------------

    /// <summary>The heaters a printer has: the bed and each toolhead (Klipper object names).</summary>
    public static IEnumerable<(string Object, string Label)> Heaters(PrinterViewModel p)
    {
        yield return ("heater_bed", "Bed");
        for (var i = 0; i < 4; i++)
        {
            var name = i == 0 ? "extruder" : $"extruder{i}";
            if (p.Status(name) != null) yield return (name, $"T{i}");
        }
    }

    public static Task SetTargetAsync(PrinterViewModel p, string heater, double target) =>
        p.GcodeAsync($"SET_HEATER_TEMPERATURE HEATER={heater} TARGET={target:0}", timeoutSeconds: 30);

    public static Task AllOffAsync(PrinterViewModel p) => p.GcodeAsync("TURN_OFF_HEATERS", timeoutSeconds: 30);
}
