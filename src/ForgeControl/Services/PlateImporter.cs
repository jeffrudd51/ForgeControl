using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ForgeControl.Services;

/// <summary>One plate read from a sliced file, ready to become part of a project.</summary>
public sealed class ImportedPlate
{
    public string Name { get; set; } = "";
    public string SourceFile { get; set; } = "";
    /// <summary>Where the gcode is on disk now (the original .gcode, or extracted from a .gcode.3mf into a temp folder).</summary>
    public string GcodePath { get; set; } = "";
    public byte[]? Thumbnail { get; set; }
    public double EstimatedSeconds { get; set; }
    public double WeightG { get; set; }
    public double LayerHeight { get; set; }
    public double ObjectHeight { get; set; }
    public string PrinterModel { get; set; } = "";
    public string Slicer { get; set; } = "";
    public List<FilamentInfo> Filaments { get; set; } = new();
}

/// <summary>
/// Reads plates from slicer output: a .gcode.3mf ("Export plate sliced file" / "Export all sliced file", one or
/// many plates inside) or plain .gcode files. Picture, time, weight and filaments come from the file itself.
/// </summary>
public static class PlateImporter
{
    public static string TempRoot => Path.Combine(AppSettings.LocalFolder, "import");

    public static List<ImportedPlate> Read(IEnumerable<string> files)
    {
        var plates = new List<ImportedPlate>();
        foreach (var f in files)
        {
            if (f.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)) plates.AddRange(Read3mf(f));
            else plates.Add(ReadGcode(f, f, Path.GetFileNameWithoutExtension(f)));
        }
        return plates;
    }

    /// <summary>Does this plate look like it was sliced for a different kind of printer than a Snapmaker U1?</summary>
    public static bool LooksForeign(ImportedPlate p) =>
        p.PrinterModel.Length > 0 && !p.PrinterModel.Contains("U1", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The warning line for a plate sliced for another printer than the one picked in the Print window, or null when it
    /// suits it. A U1 keeps its old wording; a Kobra names itself instead of "Snapmaker U1".
    /// </summary>
    public static string? ForeignWarning(string plateModel, bool kobra, string? kobraModel)
    {
        if (plateModel.Length == 0) return null;
        if (kobra)
        {
            var name = string.IsNullOrWhiteSpace(kobraModel) ? "Anycubic Kobra" : kobraModel!;
            if (string.Equals(plateModel.Trim(), name.Trim(), StringComparison.OrdinalIgnoreCase)) return null;   // not "S1 Max" on an S1
            return $"\n⚠ Sliced for {Article(plateModel)}, not {Article(name)}.";
        }
        return plateModel.Contains("U1", StringComparison.OrdinalIgnoreCase)
            ? null
            : $"\n⚠ Sliced for a {plateModel}, not a Snapmaker U1.";
    }

    static string Article(string name) =>
        (name.Length > 0 && "AEIOUaeiou".Contains(name[0]) ? "an " : "a ") + name;

    // ---- .gcode.3mf ------------------------------------------------------------------------

    static string Stem(string path)
    {
        var stem = Path.GetFileName(path);
        foreach (var suffix in new[] { ".gcode.3mf", ".3mf" })
            if (stem.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) return stem[..^suffix.Length];
        return stem;
    }

    /// <summary>The name a single unnamed plate of this file gets (from the file's name).</summary>
    public static string NameFromFile(string path) => NameCleaner.Clean(Stem(path)).Replace('_', ' ').Trim();

    static IEnumerable<ImportedPlate> Read3mf(string path)
    {
        using var zip = ZipFile.OpenRead(path);
        string? Text(string name)
        {
            var e = zip.GetEntry(name);
            if (e == null) return null;
            using var r = new StreamReader(e.Open());
            return r.ReadToEnd();
        }
        byte[]? Bytes(string name)
        {
            var e = zip.GetEntry(name);
            if (e == null) return null;
            using var s = e.Open();
            using var ms = new MemoryStream();
            s.CopyTo(ms);
            return ms.ToArray();
        }

        // Printer and slicer, from the project settings.
        string printerModel = "", slicer = "";
        try
        {
            var ps = JsonNode.Parse(Text("Metadata/project_settings.config") ?? "{}");
            printerModel = ps?["printer_model"]?.ToString() ?? "";
        }
        catch { }

        // Plate names from model_settings.config (often blank).
        var names = new Dictionary<int, string>();
        try
        {
            var ms = XDocument.Parse(Text("Metadata/model_settings.config") ?? "<config/>");
            foreach (var plate in ms.Descendants("plate"))
            {
                var meta = plate.Elements("metadata").ToDictionary(m => (string?)m.Attribute("key") ?? "", m => (string?)m.Attribute("value") ?? "");
                if (int.TryParse(meta.GetValueOrDefault("plater_id"), out var id) && meta.GetValueOrDefault("plater_name") is { Length: > 0 } n)
                    names[id] = n;
            }
        }
        catch { }

        // Per-plate time, weight and filaments from slice_info.config.
        var info = new Dictionary<int, XElement>();
        try
        {
            var si = XDocument.Parse(Text("Metadata/slice_info.config") ?? "<config/>");
            var ver = si.Descendants("header_item").FirstOrDefault(h => (string?)h.Attribute("key") == "X-BBL-Client-Version");
            if (ver != null) slicer = $"Slicer {(string?)ver.Attribute("value")}";
            foreach (var plate in si.Descendants("plate"))
            {
                var idx = plate.Elements("metadata").FirstOrDefault(m => (string?)m.Attribute("key") == "index");
                if (idx != null && int.TryParse((string?)idx.Attribute("value"), out var i)) info[i] = plate;
            }
        }
        catch { }

        var stem = Stem(path);

        var gcodeEntries = zip.Entries
            .Select(e => (e, m: Regex.Match(e.FullName, @"^Metadata/plate_(\d+)\.gcode$", RegexOptions.IgnoreCase)))
            .Where(x => x.m.Success)
            .OrderBy(x => int.Parse(x.m.Groups[1].Value))
            .ToList();

        var dir = Path.Combine(TempRoot, Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var single = gcodeEntries.Count == 1;
        foreach (var (entry, m) in gcodeEntries)
        {
            var n = int.Parse(m.Groups[1].Value);
            var gpath = Path.Combine(dir, $"plate_{n}.gcode");
            entry.ExtractToFile(gpath, overwrite: true);

            // Single-plate exports are usually named "<project>_plate_3": use that.
            var name = names.GetValueOrDefault(n) ?? (single ? NameCleaner.Clean(stem) : $"Plate {n}");
            var p = ReadGcode(gpath, path, name);
            p.Thumbnail = Bytes($"Metadata/plate_{n}.png") ?? Bytes($"Metadata/plate_{n}_small.png") ?? p.Thumbnail;
            if (printerModel.Length > 0) p.PrinterModel = printerModel;
            if (p.Slicer.Length == 0) p.Slicer = slicer;

            if (info.TryGetValue(n, out var pi))
            {
                string? Meta(string key) => (string?)pi.Elements("metadata").FirstOrDefault(x => (string?)x.Attribute("key") == key)?.Attribute("value");
                if (Num(Meta("prediction")) is { } t and > 0) p.EstimatedSeconds = t;
                if (Num(Meta("weight")) is { } w and > 0) p.WeightG = w;
                var fil = pi.Elements("filament").Select(f => new FilamentInfo
                {
                    Tool = (int)(Num((string?)f.Attribute("id")) ?? 1) - 1,
                    Type = (string?)f.Attribute("type") ?? "",
                    Color = ((string?)f.Attribute("color") ?? "").ToUpperInvariant(),
                    WeightG = Math.Round(Num((string?)f.Attribute("used_g")) ?? 0, 1),
                }).Where(f => f.WeightG > 0 || p.Filaments.Count == 0).ToList();
                if (fil.Count > 0)
                {
                    // slice_info numbers filaments as the project does (a 7-color project has 1…7), but with more
                    // filaments than heads the gcode may put filament 5 on T0: the gcode's numbers are what prints.
                    // Keep the filament names the gcode knows (slice_info has only type and color).
                    if (!MatchTools(fil, p.Filaments))
                        foreach (var f in fil) f.Name = p.Filaments.FirstOrDefault(g => g.Tool == f.Tool)?.Name ?? "";
                    p.Filaments = fil;
                }
            }
            yield return p;
        }
    }

    /// <summary>The filaments a gcode file prints with, numbered by the toolhead it uses them on.</summary>
    public static List<FilamentInfo> GcodeFilaments(string gcodePath) => ReadGcode(gcodePath, gcodePath, "").Filaments;

    /// <summary>
    /// Gives <paramref name="saved"/> the toolhead numbers the gcode really uses (and the gcode's filament names), when
    /// they differ. Each saved filament is paired with the gcode filament closest in weight. Returns true if anything
    /// changed. Leaves them alone when the two can't be paired one to one.
    /// </summary>
    public static bool MatchTools(List<FilamentInfo> saved, List<FilamentInfo> gcode)
    {
        if (saved.Count == 0 || gcode.Count != saved.Count) return false;
        if (saved.Select(f => f.Tool).Order().SequenceEqual(gcode.Select(f => f.Tool).Order())) return false;
        var left = gcode.ToList();
        var pairs = new List<(FilamentInfo Saved, FilamentInfo Gcode)>();
        foreach (var f in saved.OrderByDescending(f => f.WeightG))
        {
            var g = left.OrderBy(x => Math.Abs(x.WeightG - f.WeightG)).First();
            left.Remove(g);
            pairs.Add((f, g));
        }
        foreach (var (f, g) in pairs)
        {
            f.Tool = g.Tool;
            if (g.Name.Length > 0) f.Name = g.Name;
        }
        saved.Sort((a, b) => a.Tool.CompareTo(b.Tool));
        return true;
    }

    // ---- plain gcode -------------------------------------------------------------------------

    static ImportedPlate ReadGcode(string gcodePath, string source, string name)
    {
        var p = new ImportedPlate { Name = name.Replace('_', ' ').Trim(), SourceFile = source, GcodePath = gcodePath };
        using var fs = File.OpenRead(gcodePath);

        // Header: thumbnails, layer count, height.
        var head = ReadChunk(fs, 0, 256 * 1024);
        p.Thumbnail = LargestThumbnail(head);
        if (Regex.Match(head, @"^; max_z_height: ([\d.]+)", RegexOptions.Multiline) is { Success: true } mz) p.ObjectHeight = Num(mz.Groups[1].Value) ?? 0;
        if (Regex.Match(head, @"^; (Bambu\w*|OrcaSlicer|Orca\w*|Forca\w*|Snapmaker\w*) ([\d.]+)", RegexOptions.Multiline) is { Success: true } sl) p.Slicer = $"{sl.Groups[1].Value} {sl.Groups[2].Value}";

        // Tail: config block, filament use, estimated time.
        var tailStart = Math.Max(0, fs.Length - 1024 * 1024);
        var tail = ReadChunk(fs, tailStart, (int)(fs.Length - tailStart));
        var text = head + "\n" + tail;

        string? Setting(string key) =>
            Regex.Match(text, $@"^; {Regex.Escape(key)} = (.*)$", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value.Trim() : null;

        p.PrinterModel = Setting("printer_model") ?? "";
        p.LayerHeight = Num(Setting("layer_height")) ?? 0;
        if (Regex.Match(text, @"^; estimated printing time \(normal mode\) = (.+)$", RegexOptions.Multiline) is { Success: true } et)
            p.EstimatedSeconds = ParseDuration(et.Groups[1].Value);
        else if (Regex.Match(text, @"total estimated time: (.+)$", RegexOptions.Multiline) is { Success: true } bt)
            p.EstimatedSeconds = ParseDuration(bt.Groups[1].Value);

        var types = Split(Setting("filament_type"));
        var colors = Split(Setting("filament_colour"));
        var names = (Setting("filament_settings_id") ?? "").Split("\";\"").Select(s => s.Trim('"', ' ')).ToArray();
        var grams = (Setting("filament used [g]") ?? "").Split(',').Select(s => Num(s.Trim()) ?? 0).ToArray();
        var count = Math.Max(types.Length, grams.Length);
        for (var i = 0; i < count; i++)
        {
            var g = i < grams.Length ? grams[i] : 0;
            if (grams.Length > 0 && g <= 0) continue;
            p.Filaments.Add(new FilamentInfo
            {
                Tool = i,
                Type = i < types.Length ? types[i] : "",
                Color = (i < colors.Length ? colors[i] : "").ToUpperInvariant(),
                Name = i < names.Length ? names[i] : "",
                WeightG = Math.Round(g, 1),
            });
        }
        p.WeightG = Math.Round(grams.Sum(), 1);
        return p;
    }

    static string[] Split(string? s) => (s ?? "").Split(';').Select(x => x.Trim('"', ' ')).Where(x => x.Length > 0).ToArray();

    static string ReadChunk(FileStream fs, long offset, int length)
    {
        length = (int)Math.Min(length, fs.Length - offset);
        if (length <= 0) return "";
        var buf = new byte[length];
        fs.Position = offset;
        fs.ReadExactly(buf);
        return Encoding.UTF8.GetString(buf);
    }

    /// <summary>The biggest "; thumbnail begin WxH n" … "; thumbnail end" PNG block in the header.</summary>
    static byte[]? LargestThumbnail(string head)
    {
        byte[]? best = null;
        var bestArea = 0;
        foreach (Match m in Regex.Matches(head, @"^; thumbnail(?:_PNG)? begin (\d+)x(\d+) \d+\r?\n(.*?)^; thumbnail(?:_PNG)? end", RegexOptions.Multiline | RegexOptions.Singleline))
        {
            var area = int.Parse(m.Groups[1].Value) * int.Parse(m.Groups[2].Value);
            if (area <= bestArea) continue;
            var b64 = Regex.Replace(m.Groups[3].Value, @"^; ?|\s", "", RegexOptions.Multiline);
            try { best = Convert.FromBase64String(b64); bestArea = area; } catch { }
        }
        return best;
    }

    static double ParseDuration(string s)
    {
        double total = 0;
        foreach (Match m in Regex.Matches(s, @"(\d+)\s*([dhms])"))
            total += int.Parse(m.Groups[1].Value) * m.Groups[2].Value switch { "d" => 86400, "h" => 3600, "m" => 60, _ => 1 };
        return total;
    }

    static double? Num(string? s) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : null;

    public static void CleanupTemp()
    {
        try { if (Directory.Exists(TempRoot)) Directory.Delete(TempRoot, true); } catch { }
    }
}
