using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;

namespace ForgeControl.Services;

/// <summary>A height range for one object (numbers count from 1 among all 3dmodel build items, every plate).</summary>
public sealed record FineRange(int Object, double MinZ, double MaxZ);

/// <summary>Where a plate's fine-detail parts are: their Z span and the height ranges to make thin layers in.</summary>
public sealed record FineSpan(bool Painted, double Low, double High, List<FineRange> Ranges);

/// <summary>
/// Fine detail on a smaller nozzle: line widths as a percentage of each head's nozzle, layer heights capped to the
/// smallest nozzle, thin layers over the detail only (Metadata/layer_config_ranges.xml), and a plain plan line.
/// </summary>
public static class FineDetail
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    const string ProductionNs = "http://schemas.microsoft.com/3dmanufacturing/production/2015/06";

    /// <summary>The line widths from Snapmaker's own mixed-nozzle process (0.4+0.6), which scale with each nozzle.</summary>
    static readonly (string Key, string Value)[] Widths =
    {
        ("line_width", "105%"),
        ("outer_wall_line_width", "105%"),
        ("inner_wall_line_width", "112%"),
        ("initial_layer_line_width", "125%"),
        ("sparse_infill_line_width", "105%"),
        ("internal_solid_infill_line_width", "105%"),
        ("support_line_width", "105%"),
        ("top_surface_line_width", "105%"),
    };

    /// <summary>
    /// Writes the percentage line widths, bridge_line_width = 0 and layer-height caps (both at most the smallest
    /// nozzle) into a project's process settings. Does nothing unless the printer's known nozzles differ in size.
    /// Returns true when it changed something.
    /// </summary>
    public static bool ApplyProcess(JsonObject cfg, IReadOnlyList<Nozzle?>? nozzles)
    {
        var known = (nozzles ?? Array.Empty<Nozzle?>()).Where(n => n != null).Select(n => n!).ToList();
        if (known.Count < 2) return false;
        var smallest = known.MinBy(n => n.Size)!;
        var largest = known.MaxBy(n => n.Size)!;
        if (largest.SameSize(smallest)) return false;   // 0.4 only: nothing changes

        foreach (var (key, value) in Widths) SetValue(cfg, key, value);
        SetValue(cfg, "bridge_line_width", "0");
        CapHeight(cfg, "layer_height", smallest.Size);
        CapHeight(cfg, "initial_layer_print_height", smallest.Size);
        return true;
    }

    static void SetValue(JsonObject cfg, string key, string value)
    {
        if (cfg[key] is JsonArray arr)
            for (var i = 0; i < arr.Count; i++) arr[i] = value;
        else
            cfg[key] = value;
    }

    static void CapHeight(JsonObject cfg, string key, double cap)
    {
        var formatted = cap.ToString("0.###", Inv);
        if (cfg[key] is JsonArray arr)
        {
            for (var i = 0; i < arr.Count; i++) arr[i] = Capped(arr[i], cap, formatted);
            return;
        }
        if (cfg[key] != null) cfg[key] = Capped(cfg[key], cap, formatted);
        else cfg[key] = formatted;
    }

    static JsonNode Capped(JsonNode? node, double cap, string formatted)
    {
        var s = node?.ToString() ?? "";
        if (double.TryParse(s, NumberStyles.Float, Inv, out var v) && v > 0)
            return v > cap + 1e-9 ? JsonValue.Create(formatted) : node!.DeepClone();
        return JsonValue.Create(formatted);
    }

    /// <summary>
    /// The Z span of the parts whose filament is ticked (0-based sliced tool numbers) in a 3mf project copy.
    /// Parts are measured after their build item's and component's transforms. If no part uses a ticked filament
    /// (it is only painted on), the range covers every object's whole height and <see cref="FineSpan.Painted"/> is true.
    /// </summary>
    public static FineSpan Read(string projectFile, int plate, IReadOnlyList<int> tools)
    {
        var ticked = tools.Select(t => t + 1).ToHashSet();
        using var zip = ZipFile.OpenRead(projectFile);
        var settings = zip.GetEntry("Metadata/model_settings.config") ?? throw new InvalidDataException("The project has no model settings.");
        XDocument doc;
        using (var s = settings.Open()) doc = XDocument.Load(s);
        var root = doc.Root ?? throw new InvalidDataException("The project's model settings can't be read.");

        var plateBlocks = root.Elements("plate").ToList();
        var plateBlock = plateBlocks.FirstOrDefault(p =>
            p.Elements("metadata").Any(m => (string?)m.Attribute("key") == "plater_id" && (string?)m.Attribute("value") == plate.ToString(Inv)))
            ?? (plate >= 1 && plate <= plateBlocks.Count ? plateBlocks[plate - 1] : plateBlocks.FirstOrDefault());
        var plateObjects = plateBlock?.Elements("model_instance")
            .Select(mi => mi.Elements("metadata").FirstOrDefault(md => (string?)md.Attribute("key") == "object_id")?.Attribute("value")?.Value)
            .Where(v => !string.IsNullOrEmpty(v)).Select(v => v!).ToHashSet();

        var objExt = new Dictionary<string, int>();
        var partExt = new Dictionary<string, Dictionary<string, int>>();
        foreach (var obj in root.Elements("object"))
        {
            var id = (string?)obj.Attribute("id") ?? "";
            var defaultExt = ExtruderOf(obj, 1);
            objExt[id] = defaultExt;
            var map = new Dictionary<string, int>();
            foreach (var part in obj.Elements("part"))
                map[(string?)part.Attribute("id") ?? ""] = ExtruderOf(part, defaultExt);
            partExt[id] = map;
        }

        var loader = new Loader(zip);
        var main = loader.File("/3D/3dmodel.model");
        // The slicer numbers objects in the order their first build item comes among ALL build items of the project
        // (every plate), counted from 1. A copy (a second item of the same object) is the same object, so it takes
        // no number (bbs_3mf.cpp adds an object only for an item whose object it hasn't seen). The plate filter below
        // only decides which objects to measure.
        var firstItem = new Dictionary<string, int>();
        foreach (var (itemId, _) in main.Items)
            if (itemId.Length > 0) firstItem.TryAdd(itemId, firstItem.Count + 1);
        var spans = new List<(int Index, double WholeMin, double WholeMax, double MarkedMin, double MarkedMax, bool Marked)>();
        foreach (var (id, itemM) in main.Items)
        {
            if (plateObjects is { Count: > 0 } && !plateObjects.Contains(id)) continue;
            var number = firstItem[id];
            double wholeMin = double.MaxValue, wholeMax = double.MinValue, markedMin = double.MaxValue, markedMax = double.MinValue;
            var marked = false;
            var topExt = objExt.GetValueOrDefault(id, 1);
            var parts = partExt.GetValueOrDefault(id) ?? new();

            void Walk(string path, string oid, double[] m, int? ext, int depth)
            {
                if (depth > 6 || !loader.File(path).Objects.TryGetValue(oid, out var o)) return;
                if (o.HasMesh && o.V.Count > 0)
                {
                    var use = ext ?? topExt;
                    foreach (var v in o.V)
                    {
                        var z = TransformZ(m, v.X, v.Y, v.Z);
                        wholeMin = Math.Min(wholeMin, z);
                        wholeMax = Math.Max(wholeMax, z);
                        if (ticked.Contains(use))
                        {
                            markedMin = Math.Min(markedMin, z);
                            markedMax = Math.Max(markedMax, z);
                            marked = true;
                        }
                    }
                }
                foreach (var c in o.Comps)
                {
                    var ce = depth == 0 && parts.TryGetValue(c.Id, out var pe) ? pe : ext ?? topExt;
                    Walk(c.Path ?? path, c.Id, Then(c.M, m), ce, depth + 1);
                }
            }
            Walk("/3D/3dmodel.model", id, itemM, null, 0);
            if (wholeMin == double.MaxValue) continue;
            spans.Add((number, wholeMin, wholeMax, markedMin, markedMax, marked));
        }

        var anyMarked = spans.Any(s => s.Marked);
        if (!anyMarked)
        {
            var ranges = spans.Select(s => new FineRange(s.Index, s.WholeMin, s.WholeMax)).ToList();
            return new FineSpan(true,
                spans.Count == 0 ? 0 : spans.Min(s => s.WholeMin),
                spans.Count == 0 ? 0 : spans.Max(s => s.WholeMax),
                ranges);
        }
        var detail = spans.Where(s => s.Marked).Select(s =>
            new FineRange(s.Index, Math.Max(0, s.MarkedMin - 0.2), s.MarkedMax)).ToList();
        return new FineSpan(false,
            spans.Where(s => s.Marked).Min(s => s.MarkedMin),
            spans.Where(s => s.Marked).Max(s => s.MarkedMax),
            detail);
    }

    static int ExtruderOf(XElement e, int fallback) =>
        int.TryParse(e.Elements("metadata").FirstOrDefault(m => (string?)m.Attribute("key") == "extruder")?.Attribute("value")?.Value,
            NumberStyles.Integer, Inv, out var v) && v > 0 ? v : fallback;

    // ---- reading the 3mf meshes (the same transforms as SplitToFit) ---------------------------------

    sealed class MeshObj
    {
        public bool HasMesh;
        public readonly List<(double X, double Y, double Z)> V = new();
        public readonly List<(string? Path, string Id, double[] M)> Comps = new();
    }

    sealed class MeshFile
    {
        public readonly Dictionary<string, MeshObj> Objects = new();
        public readonly List<(string Id, double[] M)> Items = new();
    }

    static readonly double[] Identity = { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };

    sealed class Loader(ZipArchive zip)
    {
        readonly Dictionary<string, MeshFile> _files = new(StringComparer.OrdinalIgnoreCase);
        public MeshFile File(string path)
        {
            if (_files.TryGetValue(path, out var f)) return f;
            var entry = zip.GetEntry(path.TrimStart('/')) ?? throw new InvalidDataException($"The project is missing {path}.");
            using var s = entry.Open();
            using var r = XmlReader.Create(s, new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true, DtdProcessing = DtdProcessing.Prohibit });
            f = new MeshFile();
            MeshObj? cur = null;
            while (r.Read())
            {
                if (r.NodeType != XmlNodeType.Element) continue;
                switch (r.LocalName)
                {
                    case "object":
                        cur = new MeshObj();
                        f.Objects[r.GetAttribute("id") ?? ""] = cur;
                        break;
                    case "mesh":
                        if (cur != null) cur.HasMesh = true;
                        break;
                    case "vertex":
                        cur?.V.Add((D(r.GetAttribute("x")), D(r.GetAttribute("y")), D(r.GetAttribute("z"))));
                        break;
                    case "component":
                        cur?.Comps.Add((r.GetAttribute("path", ProductionNs) ?? r.GetAttribute("path"), r.GetAttribute("objectid") ?? "", M(r.GetAttribute("transform"))));
                        break;
                    case "item":
                        f.Items.Add((r.GetAttribute("objectid") ?? "", M(r.GetAttribute("transform"))));
                        break;
                }
            }
            return _files[path] = f;
        }

        static double D(string? s) => double.Parse(s ?? "0", NumberStyles.Float, Inv);
    }

    static double[] M(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Identity;
        var v = s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(x => double.Parse(x, NumberStyles.Float, Inv)).ToArray();
        return v.Length == 12 ? v : Identity;
    }

    static double[] Then(double[] a, double[] b)
    {
        var r = new double[12];
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                r[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
        for (var j = 0; j < 3; j++) r[9 + j] = a[9] * b[j] + a[10] * b[3 + j] + a[11] * b[6 + j] + b[9 + j];
        return r;
    }

    static double TransformZ(double[] m, double x, double y, double z) => x * m[2] + y * m[5] + z * m[8] + m[11];

    /// <summary>
    /// Caps and sets the object/part settings in Metadata/model_settings.config inside a zip when fine detail uses
    /// mixed nozzles: an object's own layer height is capped at the smallest nozzle, and any line-width value it
    /// has becomes the same percentage as the process. Objects and parts without those keys stay untouched.
    /// Returns true when something changed.
    /// </summary>
    public static bool ApplyModelSettings(ZipArchive zip, IReadOnlyList<Nozzle?>? nozzles)
    {
        var entry = zip.GetEntry("Metadata/model_settings.config");
        if (entry == null) return false;
        XDocument doc;
        using (var s = entry.Open()) doc = XDocument.Load(s);
        if (!ApplyModelSettings(doc, nozzles)) return false;
        entry.Delete();
        using var w = zip.CreateEntry("Metadata/model_settings.config", CompressionLevel.Optimal).Open();
        using var xw = XmlWriter.Create(w, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = true,
            NewLineChars = "\n",
        });
        doc.Save(xw);
        return true;
    }

    /// <summary>The same edits on a loaded model_settings.config document (see the zip overload).</summary>
    public static bool ApplyModelSettings(XDocument doc, IReadOnlyList<Nozzle?>? nozzles)
    {
        var known = (nozzles ?? Array.Empty<Nozzle?>()).Where(n => n != null).Select(n => n!).ToList();
        if (known.Count < 2) return false;
        var smallest = known.MinBy(n => n.Size)!;
        var largest = known.MaxBy(n => n.Size)!;
        if (largest.SameSize(smallest)) return false;
        if (doc.Root == null) return false;
        var cap = smallest.Size;
        var capText = cap.ToString("0.###", Inv);
        var widthByKey = Widths.ToDictionary(w => w.Key, w => w.Value);
        var changed = false;
        foreach (var e in doc.Root.Descendants().Where(x => x.Name.LocalName is "object" or "part"))
            foreach (var md in e.Elements().Where(x => x.Name.LocalName == "metadata"))
            {
                var key = (string?)md.Attribute("key");
                if (key == null) continue;
                if (widthByKey.TryGetValue(key, out var percent))
                {
                    if ((string?)md.Attribute("value") != percent)
                    {
                        md.SetAttributeValue("value", percent);
                        changed = true;
                    }
                }
                else if (key is "layer_height" or "initial_layer_print_height")
                {
                    var text = (string?)md.Attribute("value") ?? "";
                    if (double.TryParse(text, NumberStyles.Float, Inv, out var v) && v > cap + 1e-9)
                    {
                        md.SetAttributeValue("value", capText);
                        changed = true;
                    }
                }
            }
        return changed;
    }

    // ---- writing the layer height ranges ---------------------------------------------------------

    readonly record struct RangeEntry(double Min, double Max, List<(string Key, string Value)> Options);

    /// <summary>
    /// Adds the thin-layer height ranges to Metadata/layer_config_ranges.xml inside a zip (creating the file when
    /// missing). Existing ranges for other heights are kept; where they overlap, the thinner layer height wins.
    /// The object id is used as given (1-based among all the project's build items).
    /// </summary>
    public static void WriteRanges(ZipArchive zip, IEnumerable<FineRange> ranges, double layerHeight)
    {
        var list = ranges.Where(r => r.MaxZ > r.MinZ).ToList();
        if (list.Count == 0) return;
        var entry = zip.GetEntry("Metadata/layer_config_ranges.xml");
        XDocument doc;
        if (entry != null)
        {
            using var s = entry.Open();
            doc = XDocument.Load(s);
        }
        else
        {
            doc = new XDocument(new XDeclaration("1.0", "utf-8", null), new XElement("objects"));
        }
        var root = doc.Root ?? throw new InvalidDataException("The layer ranges file can't be read.");
        foreach (var r in list) MergeInto(root, r, layerHeight);

        entry?.Delete();
        var created = zip.CreateEntry("Metadata/layer_config_ranges.xml", CompressionLevel.Optimal);
        using var w = created.Open();
        using var xw = XmlWriter.Create(w, new XmlWriterSettings
        {
            Encoding = new UTF8Encoding(false),
            Indent = true,
            NewLineChars = "\n",
        });
        doc.Save(xw);
    }

    static void MergeInto(XElement root, FineRange range, double layerHeight)
    {
        var id = range.Object.ToString(Inv);
        var obj = root.Elements("object").FirstOrDefault(o => (string?)o.Attribute("id") == id);
        if (obj == null)
        {
            obj = new XElement("object", new XAttribute("id", id));
            root.Add(obj);
        }
        var existing = new List<RangeEntry>();
        foreach (var e in obj.Elements("range"))
        {
            if (!double.TryParse((string?)e.Attribute("min_z"), NumberStyles.Float, Inv, out var mn)) continue;
            if (!double.TryParse((string?)e.Attribute("max_z"), NumberStyles.Float, Inv, out var mx) || mx <= mn) continue;
            var opts = e.Elements("option")
                .Select(o => (Key: (string?)o.Attribute("opt_key") ?? "", Value: o.Value))
                .Where(o => o.Key.Length > 0).ToList();
            existing.Add(new RangeEntry(mn, mx, opts));
        }

        var bounds = existing.SelectMany(r => new[] { r.Min, r.Max })
            .Concat(new[] { range.MinZ, range.MaxZ })
            .OrderBy(x => x).ToList();
        var uniq = new List<double>();
        foreach (var b in bounds)
            if (uniq.Count == 0 || Math.Abs(b - uniq[^1]) > 1e-6) uniq.Add(b);

        var merged = new List<RangeEntry>();
        for (var i = 0; i + 1 < uniq.Count; i++)
        {
            var a = uniq[i];
            var b = uniq[i + 1];
            if (b - a < 1e-6) continue;
            var active = existing.Where(r => r.Min <= a + 1e-6 && r.Max >= b - 1e-6).ToList();
            var activeNew = range.MinZ <= a + 1e-6 && range.MaxZ >= b - 1e-6;
            if (active.Count == 0 && !activeNew) continue;

            var opts = new List<(string Key, string Value)>();
            void Put(string key, string value)
            {
                var at = opts.FindIndex(o => o.Key == key);
                if (at >= 0) opts[at] = (key, value);
                else opts.Add((key, value));
            }
            double? existingLayer = null;
            foreach (var r in active)
                foreach (var (key, value) in r.Options)
                {
                    if (key == "layer_height")
                    {
                        if (double.TryParse(value, NumberStyles.Float, Inv, out var lh))
                        {
                            existingLayer = existingLayer is { } old ? Math.Min(old, lh) : lh;
                            Put(key, existingLayer.Value.ToString("0.####", Inv));
                            continue;
                        }
                    }
                    if (!opts.Any(o => o.Key == key)) opts.Add((key, value));
                }
            if (activeNew && (existingLayer == null || layerHeight < existingLayer.Value - 1e-6))
                Put("layer_height", layerHeight.ToString("0.####", Inv));
            if (opts.Count == 0) continue;
            if (merged.Count > 0 && Math.Abs(merged[^1].Max - a) < 1e-6 && SameOptions(merged[^1].Options, opts))
                merged[^1] = merged[^1] with { Max = b };
            else
                merged.Add(new RangeEntry(a, b, opts));
        }

        obj.Elements("range").Remove();
        foreach (var r in merged)
        {
            var rangeEl = new XElement("range",
                new XAttribute("min_z", r.Min.ToString("0.####", Inv)),
                new XAttribute("max_z", r.Max.ToString("0.####", Inv)));
            foreach (var (key, value) in r.Options)
                rangeEl.Add(new XElement("option", new XAttribute("opt_key", key), value));
            obj.Add(rangeEl);
        }
    }

    static bool SameOptions(List<(string Key, string Value)> a, List<(string Key, string Value)> b) =>
        a.Count == b.Count && a.Zip(b).All(p => p.First.Key == p.Second.Key && p.First.Value == p.Second.Value);

    // ---- plan line and slicing nozzles -----------------------------------------------------------

    /// <summary>The plan line: where the thin layers are, and what the head swaps cost on a tall side.</summary>
    public static string PlanLine(int head, double nozzle, bool painted, double low, double high, double thin)
    {
        var thinText = thin.ToString("0.##", Inv);
        if (painted)
            return $"The detail is painted on, so the whole model prints in {thinText} mm layers: slower.";
        var line = $"Text on T{head} ({nozzle.ToString("0.##", Inv)}): thin layers from {low.ToString("0.0", Inv)} to {high.ToString("0.0", Inv)} mm.";
        var span = high - low;
        if (span > 3 + 1e-9)
        {
            var swaps = (int)Math.Round(span / thin);
            line += $" The text runs up {span.ToString("0.#", Inv)} mm of the side, so the heads swap on every layer there: " +
                    $"about {swaps} swaps. Text on top is much faster.";
        }
        return line;
    }

    /// <summary>
    /// The nozzles the slicer should use for each tool/filament index: the real nozzle of the physical head that
    /// tool prints on after <paramref name="perm"/> (sliced tool → physical head). Null permutation = as they are.
    /// </summary>
    public static List<Nozzle?> SlicingNozzles(IReadOnlyList<Nozzle?>? real, int[]? perm)
    {
        var n = Math.Max(real?.Count ?? 0, perm?.Length ?? 0);
        var list = new List<Nozzle?>(n);
        for (var i = 0; i < n; i++)
        {
            var h = perm != null && i < perm.Length ? perm[i] : i;
            var atHead = real != null && h >= 0 && h < real.Count ? real[h] : null;
            list.Add(atHead ?? (real != null && i < real.Count ? real[i] : null));
        }
        return list;
    }

    /// <summary>The slicer's estimated print time written at the foot of a gcode file, or null.</summary>
    public static TimeSpan? EstimatedTime(string gcode)
    {
        try
        {
            foreach (var l in File.ReadLines(gcode))
                if (l.StartsWith("; estimated printing time (normal mode) = ", StringComparison.Ordinal))
                {
                    var minutes = 0.0;
                    foreach (Match m in Regex.Matches(l, @"(\d+)([dhms])"))
                        minutes += int.Parse(m.Groups[1].Value, Inv) * m.Groups[2].Value switch { "d" => 1440, "h" => 60, "m" => 1, _ => 1 / 60.0 };
                    return TimeSpan.FromMinutes(minutes);
                }
        }
        catch { }
        return null;
    }
}
