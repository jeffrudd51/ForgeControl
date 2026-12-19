using System.Globalization;
using System.Text.Json.Nodes;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>One toolhead's nozzle: its diameter, whether it is a High Flow nozzle, and whether it is hardened steel.</summary>
public sealed record Nozzle(double Size, bool HighFlow, bool Hardened = false)
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>"0.4", "0.4 HF", "0.4 HS" or "0.8".</summary>
    public string Text => Size.ToString("0.##", Inv) + (HighFlow ? " HF" : Hardened ? " HS" : "");

    /// <summary>The same nozzle with its type, for a sentence: "0.4", "High Flow 0.4".</summary>
    public string Name => (HighFlow ? "High Flow " : "") + Size.ToString("0.##", Inv);

    /// <summary>The value the slicer's machine preset and gcode use.</summary>
    public string VolumeType => HighFlow ? "High Flow" : "Standard";

    /// <summary>The extruder variant that goes with this nozzle type.</summary>
    public string Variant => HighFlow ? "Direct Drive High Flow" : "Direct Drive Standard";

    public bool SameSize(Nozzle? other) =>
        other != null && Math.Abs(Size - other.Size) < 0.0005;

    public bool Same(Nozzle? other) => SameSize(other) && HighFlow == other!.HighFlow;

    /// <summary>
    /// Reads the nozzle from a printer's extruder object; null until the printer reports its size. GoKlipper on a Kobra
    /// writes <c>Nozzle_diameter</c> and <c>Nozzle_material</c> with a capital N; both spellings are read.
    /// </summary>
    public static Nozzle? Read(JsonObject? extruder)
    {
        if (extruder == null || !TrySize(extruder["nozzle_diameter"] ?? extruder["Nozzle_diameter"], out var size)) return null;
        var type = (extruder["nozzle_volume_type"] ?? extruder["Nozzle_volume_type"] ?? extruder["nozzle_type"])?.ToString() ?? "";
        type = type.Trim().Trim('"');
        var material = (extruder["nozzle_material"] ?? extruder["Nozzle_material"])?.ToString() ?? "";
        material = material.Trim().Trim('"');
        var hardened = material.Contains("hardened", StringComparison.OrdinalIgnoreCase) || string.Equals(material, "HS", StringComparison.OrdinalIgnoreCase);
        return new Nozzle(size, string.Equals(type, "high_flow", StringComparison.OrdinalIgnoreCase), hardened);
    }

    static bool TrySize(JsonNode? node, out double size)
    {
        size = 0;
        if (node is JsonValue v)
        {
            if (!v.TryGetValue<double>(out size) && v.TryGetValue<string>(out var s))
                double.TryParse(s.Trim().Trim('"'), NumberStyles.Float, Inv, out size);
        }
        return size > 0 && double.IsFinite(size);
    }
}

/// <summary>Reads and writes the real nozzles of a printer: never guesses a missing one.</summary>
public static class NozzleSetup
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public static List<Nozzle?> Of(PrinterViewModel p) => p.Tools.Select(t => t.Nozzle).ToList();

    public static Nozzle? At(IReadOnlyList<Nozzle?>? nozzles, int head) =>
        nozzles != null && head >= 0 && head < nozzles.Count ? nozzles[head] : null;

    /// <summary>A known head may print a filament sliced for the same nozzle size. Standard gcode may go on a High
    /// Flow head of that size, but High Flow gcode needs a High Flow head. Unknown on either side is left as before.</summary>
    public static bool CanMove(Nozzle? sliced, Nozzle? head) =>
        sliced == null || head == null || (sliced.SameSize(head) && (!sliced.HighFlow || head.HighFlow));

    /// <summary>
    /// Puts each known head's real nozzle into a flattened machine preset. Unknown heads keep what the preset had.
    /// The slicer picks the matching extruder variant ("Direct Drive Standard" / "Direct Drive High Flow") from
    /// nozzle_volume_type; its printer_extruder_variant list stays the profile's own columns.
    /// </summary>
    public static void Apply(JsonObject machine, PrinterViewModel printer) => Apply(machine, Of(printer));

    public static void Apply(JsonObject machine, IReadOnlyList<Nozzle?>? nozzles)
    {
        if (nozzles == null) return;
        var diam = Values(machine["nozzle_diameter"], nozzles.Count, "");
        var types = Values(machine["nozzle_volume_type"] ?? machine["default_nozzle_volume_type"], nozzles.Count, "Standard");
        for (var i = 0; i < nozzles.Count; i++)
        {
            if (nozzles[i] is not { } n) continue;
            if (i >= diam.Count) diam.Add("");
            if (i >= types.Count) types.Add("Standard");
            diam[i] = n.Size.ToString("0.##", Inv);
            types[i] = n.VolumeType;
        }
        machine["nozzle_diameter"] = new JsonArray(diam.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
        machine["nozzle_volume_type"] = new JsonArray(types.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
        machine["default_nozzle_volume_type"] = new JsonArray(types.Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
    }

    static List<string> Values(JsonNode? node, int count, string fallback)
    {
        var list = new List<string>();
        if (node is JsonArray a)
            foreach (var v in a) list.Add(v?.ToString() ?? "");
        else if (node != null) list.Add(node.ToString());
        while (list.Count < count) list.Add(fallback);
        if (list.Count == 0) list.Add(fallback);
        return list;
    }

    /// <summary>A short key for cache keys: changes when the printer's nozzles change.</summary>
    public static string Key(IReadOnlyList<Nozzle?>? nozzles) =>
        nozzles == null ? "" : string.Join(",", nozzles.Select(n => n?.Text ?? "?"));
}

/// <summary>The nozzles a gcode file was sliced for, read from its settings block.</summary>
public sealed class GcodeNozzles
{
    readonly List<Nozzle?> _nozzles;
    readonly int[]? _map;

    GcodeNozzles(List<Nozzle?> nozzles, int[]? map) { _nozzles = nozzles; _map = map; }

    public int Count => _nozzles.Count;

    public static GcodeNozzles Read(string gcode) =>
        !System.IO.File.Exists(gcode) ? Empty() : Read(ProjectConverter.GcodeSettings(gcode));

    static GcodeNozzles Empty() => new(new List<Nozzle?>(), null);

    static List<string> Split(string? value, char sep) =>
        value == null ? new() : value.Split(sep, StringSplitOptions.TrimEntries).Select(s => s.Trim().Trim('"')).ToList();

    static bool IsHighFlow(string s) =>
        s.Replace('_', ' ').Trim().Contains("High Flow", StringComparison.OrdinalIgnoreCase);

    public static GcodeNozzles Read(IReadOnlyDictionary<string, string> settings)
    {
        var diam = Split(settings.GetValueOrDefault("nozzle_diameter"), ',');
        List<bool>? types = null;
        if (settings.TryGetValue("nozzle_volume_type", out var nv))
            types = Split(nv, ',').Select(IsHighFlow).ToList();
        else if (settings.TryGetValue("printer_extruder_variant", out var pv))
            types = Split(pv, ';').Select(IsHighFlow).ToList();
        else if (settings.TryGetValue("filament_volume_type", out var fv))
            types = Split(fv, ',').Select(IsHighFlow).ToList();
        var nozzles = new List<Nozzle?>();
        for (var i = 0; i < diam.Count; i++)
        {
            var parsed = double.TryParse(diam[i], NumberStyles.Float, CultureInfo.InvariantCulture, out var size) && size > 0;
            nozzles.Add(parsed && types != null && i < types.Count && diam[i].Length > 0 ? new Nozzle(size, types[i]) : null);
        }
        int[]? map = null;
        if (settings.TryGetValue("filament_nozzle_map", out var fm))
        {
            var parts = Split(fm, ',');
            var values = new List<int>();
            foreach (var p in parts)
                if (int.TryParse(p, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) && n >= 0) values.Add(n);
                else values.Add(-1);
            if (values.Count > 0) map = values.ToArray();
        }
        return new GcodeNozzles(nozzles, map);
    }

    /// <summary>The nozzle the file was sliced for on tool/filament <paramref name="tool"/>; null when it doesn't say.</summary>
    public Nozzle? ForTool(int tool)
    {
        if (tool < 0) return null;
        var idx = tool;
        if (_map != null)
        {
            if (tool >= _map.Length) return null;
            idx = _map[tool];
        }
        return idx >= 0 && idx < _nozzles.Count ? _nozzles[idx] : null;
    }

    /// <summary>True when the head may print the tool's filament: different known nozzles are refused.</summary>
    public bool CanMove(int tool, PrinterViewModel printer, int head) =>
        head >= 0 && head < printer.Tools.Count && NozzleSetup.CanMove(ForTool(tool), printer.Tools[head].Nozzle);

    /// <summary>The moves that still pick a head with the same nozzle as sliced for; null when none are left.</summary>
    public Dictionary<int, int>? FitMoves(IReadOnlyDictionary<int, int>? moves, PrinterViewModel printer)
    {
        if (moves is not { Count: > 0 }) return null;
        var kept = moves.Where(kv => CanMove(kv.Key, printer, kv.Value)).ToDictionary(kv => kv.Key, kv => kv.Value);
        return kept.Count == 0 ? null : kept;
    }
}
