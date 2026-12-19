using System.Text.Json.Nodes;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>One gate of a Kobra's ACE, from Rinkhals' Happy Hare <c>mmu</c> object.</summary>
public sealed record MmuGate(int Index, int Unit, int Slot, double Status, string Material, string Sub, string Name, string Vendor, string ColorHex)
{
    /// <summary>gate_status 0.</summary>
    public bool Empty => Status == 0;
    /// <summary>gate_status 1.</summary>
    public bool Loaded => Status == 1;
    /// <summary>gate_status says neither empty nor loaded.</summary>
    public bool UnknownStatus => !Empty && !Loaded;
    public bool HasFilament => Material.Length > 0 || Name.Length > 0;
    /// <summary>The gate's state or filament isn't known: a status other than 0/1, or a spool the printer can't name.</summary>
    public bool Unknown => UnknownStatus || (Loaded && !HasFilament);
    /// <summary>The filament name for people ("Anycubic Highspeed PLA", "PLA Silk").</summary>
    public string Display => Name.Length > 0 ? Name : Material;
}

/// <summary>The ACE gates of an Anycubic Kobra as Rinkhals reports them (the <c>mmu</c> object).</summary>
public sealed class MmuState
{
    public int NumGates { get; init; }
    /// <summary>Tool → gate (Happy Hare's ttg_map).</summary>
    public IReadOnlyList<int> TtgMap { get; init; } = Array.Empty<int>();
    public IReadOnlyList<MmuGate> Gates { get; init; } = Array.Empty<MmuGate>();

    /// <summary>ACE units of 4 gates ("ACE 1", "ACE 2").</summary>
    public int Units => (NumGates + 3) / 4;

    public int? GateForTool(int tool) =>
        tool >= 0 && tool < TtgMap.Count && TtgMap[tool] >= 0 && TtgMap[tool] < NumGates ? TtgMap[tool] : null;

    public static string SlotName(int gate) => $"ACE {gate / 4 + 1} slot {gate % 4 + 1}";

    /// <summary>"T0 → ACE 1 slot 1": where the tool points.</summary>
    public string TtgText(int tool) => GateForTool(tool) is int g ? $"T{tool} → {SlotName(g)}" : "";

    /// <summary>The tool lines for the slots of one unit, for the printer's <paramref name="toolCount"/> toolheads.</summary>
    public string TtgTextForUnit(int unit, int toolCount)
    {
        var lines = new List<string>();
        for (var t = 0; t < Math.Min(TtgMap.Count, toolCount); t++)
            if (GateForTool(t) is int g && g / 4 == unit) lines.Add(TtgText(t));
        return string.Join(", ", lines);
    }

    /// <summary>The tool lines for one gate, e.g. "T0 → ACE 1 slot 1".</summary>
    public string FeedsText(int gate, int toolCount)
    {
        var lines = new List<string>();
        for (var t = 0; t < Math.Min(TtgMap.Count, toolCount); t++)
            if (GateForTool(t) == gate) lines.Add(TtgText(t));
        return string.Join(", ", lines);
    }

    /// <summary>Reads Rinkhals' mmu object; null when it has no gates.</summary>
    public static MmuState? Read(JsonObject? mmu)
    {
        if (mmu == null) return null;
        var status = mmu["gate_status"] as JsonArray;
        var names = mmu["gate_filament_name"] as JsonArray;
        var materials = mmu["gate_material"] as JsonArray;
        var vendors = mmu["gate_vendor"] as JsonArray;
        var colors = mmu["gate_color"] as JsonArray;
        var num = Number(mmu["num_gates"]);
        if (num <= 0) num = status?.Count ?? 0;
        if (num <= 0) return null;

        var ttg = new List<int>();
        if (mmu["ttg_map"] is JsonArray map)
            foreach (var v in map) ttg.Add(v == null ? -1 : Number(v));

        var gates = new List<MmuGate>();
        for (var i = 0; i < num; i++)
        {
            var st = J.At(status, i) is { } stNode ? Number(stNode) : -1;
            var material = J.Str(J.At(materials, i)) ?? "";
            var name = J.Str(J.At(names, i)) ?? "";
            var vendor = J.Str(J.At(vendors, i)) ?? "";
            var hex = ColorHex(J.Str(J.At(colors, i)) ?? "");
            // gate_material can carry the subtype ("PLA Silk"): the first word is the material, the rest the subtype.
            var words = material.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var type = words.Length > 0 ? words[0] : "";
            var sub = words.Length > 1 ? words[1] : "";
            gates.Add(new MmuGate(i, i / 4, i % 4, st, type, sub, name, vendor, hex));
        }
        return new MmuState { NumGates = num, TtgMap = ttg, Gates = gates };
    }

    /// <summary>A JSON number as an int, whatever CLR type it was built from (double, int, parsed element).</summary>
    static int Number(JsonNode? node)
    {
        if (node is not JsonValue v) return -1;
        if (v.TryGetValue<double>(out var d)) return (int)d;
        if (v.TryGetValue<int>(out var i)) return i;
        return int.TryParse(v.ToString(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var p) ? (int)p : -1;
    }

    /// <summary>"RRGGBBAA" → "#RRGGBB" (the last two digits are alpha).</summary>
    static string ColorHex(string raw)
    {
        var s = raw.Trim().TrimStart('#');
        if (s.Length > 6) s = s[..6];
        return s.Length == 6 ? "#" + s.ToUpperInvariant() : "";
    }
}
