using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>One bridge on the fit test: the slicer's bridge flow and speed it is sliced with.</summary>
public sealed record BridgeTry(double Flow, int Speed);

/// <summary>What the calipers say (mm): the block near its top both ways, its two holes, and its bottom edge left to right.</summary>
public sealed record FitReadings(double Width, double Depth, double SmallHole, double LargeHole, double Bottom);

/// <summary>What the test sets: the slicer's hole, outside and first layer corrections (mm), and the best bridge.</summary>
public sealed record FitResult(double Hole, double Outside, double FirstLayer, double BridgeFlow, int BridgeSpeed)
{
    static string Mm(double v) => v.ToString("0.00", CultureInfo.InvariantCulture);
    static string Way(double v, string more, string less) => v == 0 ? "unchanged" : $"{Mm(Math.Abs(v) * 2)} mm {(v > 0 ? more : less)}";

    /// <summary>In words, for the person who measured.</summary>
    public string Shown =>
        $"Holes {Way(Hole, "wider", "narrower")}, outsides {Way(Outside, "bigger", "smaller")}, " +
        $"first layer drawn in {Mm(FirstLayer)} mm, bridges at {BridgeSpeed} mm/s with {(BridgeFlow * 100).ToString("0", CultureInfo.InvariantCulture)}% flow";
}

/// <summary>
/// The fit and bridge test: a block to measure with calipers and nine numbered bridges. The block is sliced with no
/// corrections, so what is measured is the whole error, whatever the profiles hold now. The slicer keeps these settings
/// in process presets only, so the result goes into the ones picked, and a note in the filament preset keeps the
/// numbers for profiles made later (<see cref="ProcessWizard"/>).
/// </summary>
public static class FitTest
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public const double Side = 30, Height = 8, SmallHole = 8, LargeHole = 12, Span = 30;
    /// <summary>Further off than this is a slip of the calipers (or inches), not a printer.</summary>
    const double MaxOff = 0.8;
    /// <summary>Two readings of the same thing should agree this well.</summary>
    const double MaxApart = 0.25;

    /// <summary>The note's key in the filament preset, which also marks the wizard's step done.</summary>
    public const string NoteKey = "fit_and_bridges";

    /// <summary>Bridges 1–9: flow 80, 90 and 100%, each at 20, 35 and 50 mm/s. The last is the U1's stock setting.</summary>
    public static readonly BridgeTry[] Bridges =
        new[] { 0.8, 0.9, 1.0 }.SelectMany(f => new[] { 20, 35, 50 }.Select(s => new BridgeTry(f, s))).ToArray();

    // ---- the parts -----------------------------------------------------------------------------

    /// <summary>The block: 30 × 30 × 8 mm with an 8 mm hole at the front left and a 12 mm one at the back right.</summary>
    public static Mesh Block()
    {
        const double a = 2, b = 12, c = 14, d = 28;   // the two holes' squares; the boxes round them overlap by 1 mm
        return new Mesh()
            .Box(0, 0, 0, a + 1, Side, Height).Box(d - 1, 0, 0, Side, Side, Height)
            .Box(0, 0, 0, Side, a + 1, Height).Box(0, d - 1, 0, Side, Side, Height)
            .Box(a, c - 1, 0, b + 1, d, Height).Box(c - 1, a, 0, d, b + 1, Height)
            .SquareWithHole(a, a, c, SmallHole / 2, 0, Height)
            .SquareWithHole(b, b, d, LargeHole / 2, 0, Height);
    }

    /// <summary>One bridge: a flat strip across a 30 mm gap between two posts, its number on the left post.</summary>
    public static Mesh Bridge(int number)
    {
        const double post = 7, wide = 10, under = 3, top = 4;
        var t = number.ToString(Inv);
        return new Mesh()
            .Box(0, 0, 0, post, wide, top).Box(post + Span, 0, 0, 2 * post + Span, wide, top)
            .Box(0, 0, under, 2 * post + Span, wide, top)
            .Number(t, post / 2 - Mesh.NumberWidth(t) / 2, 3, top - 0.2, top + 0.6);
    }

    /// <summary>
    /// Writes the parts and the slicer's list of them, in which every bridge has its own flow and speed: a lower flow
    /// also moves the lines closer together, so the gcode can't just be scaled afterwards. Returns the list and the parts.
    /// </summary>
    public static (string List, List<string> Models) Write(string folder)
    {
        var objects = new JsonArray();
        var models = new List<string>();
        void Add(string name, Mesh mesh, JsonObject settings)
        {
            var f = Path.Combine(folder, name);
            mesh.WriteStl(f);
            models.Add(f);
            objects.Add(new JsonObject { ["path"] = f, ["count"] = 1, ["filaments"] = new JsonArray(1), ["print_params"] = settings });
        }
        Add("fit_block.stl", Block(), new JsonObject());
        for (var i = 0; i < Bridges.Length; i++)
            Add($"bridge_{i + 1}.stl", Bridge(i + 1), new JsonObject
            {
                ["bridge_flow"] = Bridges[i].Flow.ToString("0.##", Inv), ["bridge_speed"] = Bridges[i].Speed.ToString(Inv),
            });
        var list = Path.Combine(folder, "parts.json");
        File.WriteAllText(list, new JsonObject
        {
            ["plates"] = new JsonArray(new JsonObject { ["plate_name"] = "fit", ["need_arrange"] = true, ["objects"] = objects }),
        }.ToJsonString(), new UTF8Encoding(false));
        return (list, models);
    }

    // ---- the numbers ---------------------------------------------------------------------------

    /// <summary>A caliper reading as typed ("7,85" and "7.85 mm" too), or null.</summary>
    public static double? Parse(string? text)
    {
        var t = Regex.Replace(text ?? "", @"\s*mm\s*$", "", RegexOptions.IgnoreCase).Trim().Replace(',', '.');
        return double.TryParse(t, NumberStyles.AllowDecimalPoint, Inv, out var v) && v > 0 ? v : null;
    }

    /// <summary>What is wrong with the readings, in words, or null when they make sense.</summary>
    public static string? Problem(FitReadings r)
    {
        foreach (var (name, read, real) in new[]
                 {
                     ("Left to right", r.Width, Side), ("Front to back", r.Depth, Side), ("The small hole", r.SmallHole, SmallHole),
                     ("The large hole", r.LargeHole, LargeHole), ("The bottom edge", r.Bottom, Side),
                 })
            if (Math.Abs(read - real) > MaxOff)
                return $"{name} should be close to {real.ToString("0", Inv)} mm, not {read.ToString("0.##", Inv)}. " +
                       (Math.Abs(read * 25.4 - real) < MaxOff ? "Are the calipers set to inches?" : "Measure it again.");
        if (Math.Abs(r.Width - r.Depth) > MaxApart)
            return $"The block's two sides are {Math.Abs(r.Width - r.Depth).ToString("0.00", Inv)} mm apart. Measure both again near the top, away from the corners.";
        if (Math.Abs((r.SmallHole - SmallHole) - (r.LargeHole - LargeHole)) > MaxApart)
            return "One hole is much further off than the other. Measure both again, turning the calipers to the widest reading.";
        if (r.Bottom < r.Width - 0.1)
            return "The bottom edge can't be narrower than the block above it. Measure both again.";
        return null;
    }

    /// <summary>
    /// The corrections. The slicer moves every edge by the value, so a size changes by twice as much. Under 0.02 mm is
    /// less than calipers can tell, so it is left at nothing.
    /// </summary>
    public static FitResult Work(FitReadings r, BridgeTry bridge)
    {
        static double Edge(double v) => Math.Abs(v) < 0.02 ? 0 : Math.Round(v, 2, MidpointRounding.AwayFromZero);
        return new FitResult(
            Hole: Edge(((SmallHole - r.SmallHole) + (LargeHole - r.LargeHole)) / 4),
            Outside: Edge((2 * Side - r.Width - r.Depth) / 4),
            FirstLayer: Edge(Math.Max(0, (r.Bottom - r.Width) / 2)),
            bridge.Flow, bridge.Speed);
    }

    // ---- keeping them --------------------------------------------------------------------------

    static string Values(FitResult r) => FormattableString.Invariant(
        $"hole {r.Hole:0.00}, outside {r.Outside:0.00}, first layer {r.FirstLayer:0.00}, bridge {r.BridgeFlow:0.00} at {r.BridgeSpeed}");

    /// <summary>The filament preset's note line for a result.</summary>
    public static string Note(FitResult r, string source) => $"{NoteKey}: {Values(r)} ({source})";

    /// <summary>A result read back from a filament preset's notes, or null when it was never tested.</summary>
    public static FitResult? Of(JsonObject? filament)
    {
        var n = filament?["filament_notes"];
        var m = Regex.Match((n is JsonArray a ? a.FirstOrDefault() : n)?.ToString() ?? "",
                            "^" + NoteKey + @": hole (-?[\d.]+), outside (-?[\d.]+), first layer ([\d.]+), bridge ([\d.]+) at (\d+)", RegexOptions.Multiline);
        if (!m.Success) return null;
        double D(int i) => double.Parse(m.Groups[i].Value, Inv);
        return new FitResult(D(1), D(2), D(3), D(4), int.Parse(m.Groups[5].Value, Inv));
    }

    /// <summary>The process settings a result sets.</summary>
    public static List<(string Key, string Value)> Settings(FitResult r) => new()
    {
        ("xy_hole_compensation", r.Hole.ToString("0.##", Inv)),
        ("xy_contour_compensation", r.Outside.ToString("0.##", Inv)),
        ("elefant_foot_compensation", r.FirstLayer.ToString("0.##", Inv)),
        ("bridge_flow", r.BridgeFlow.ToString("0.##", Inv)),
        ("bridge_speed", r.BridgeSpeed.ToString(Inv)),
    };

    const string ProfileNote = "Fit and bridges: measured with ";

    /// <summary>The filament a process preset's fit numbers came from, or null when it has none.</summary>
    public static string? MeasuredWith(JsonObject? process) =>
        Regex.Match(process?["notes"]?.ToString() ?? "", "^" + ProfileNote + @"(.+?) \(", RegexOptions.Multiline) is { Success: true } m ? m.Groups[1].Value : null;

    /// <summary>Puts a result into a process preset, with a note of which filament it was measured with.</summary>
    public static void Apply(JsonObject preset, JsonObject flat, FitResult r, string filament)
    {
        foreach (var (key, value) in Settings(r))
            // Speeds are kept per nozzle type; the rest is one number for the print.
            preset[key] = key == "bridge_speed" && (preset["print_extruder_variant"] ?? flat["print_extruder_variant"]) is JsonArray { Count: > 0 } variants
                ? new JsonArray(variants.Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray())
                : value;
        foreach (var k in new[] { "print_extruder_variant", "print_extruder_id" })
            if (preset[k] == null && flat[k] is { } v) preset[k] = v.DeepClone();
        var notes = (flat["notes"]?.ToString() ?? "").Split('\n').Where(l => l.Trim().Length > 0 && !l.StartsWith(ProfileNote)).ToList();
        notes.Add($"{ProfileNote}{filament} ({DateTime.Now.ToString("yyyy-MM-dd", Inv)})");
        preset["notes"] = string.Join("\n", notes);
    }

    /// <summary>
    /// Your process presets, and whether each should take this filament's numbers unless you say otherwise: yes, except
    /// one already measured with another material (a PETG result must not replace PLA's).
    /// </summary>
    public static List<(string Name, string? From, bool Take)> Profiles(string filament)
    {
        var list = new List<(string, string?, bool)>();
        SlicerProfiles.Reload();
        foreach (var name in SlicerProfiles.UserNames("process").Order(StringComparer.OrdinalIgnoreCase))
            try
            {
                var from = MeasuredWith(SlicerProfiles.Flatten("process", name));
                list.Add((name, from, from == null || SameMaterial(from, filament)));
            }
            catch (Exception ex) { Log.Warn($"Fit test: couldn't read the process preset {name}", ex); }
        return list;
    }

    static bool SameMaterial(string a, string b)
    {
        if (a == b) return true;
        try { return ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(a)) == ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(b)); }
        catch { return false; }   // the filament is gone: ask by leaving it unticked
    }

    /// <summary>Writes a result into one of your process presets, keeping the one before beside it (.bak).</summary>
    public static void Save(string process, FitResult r, string filament)
    {
        var file = SlicerProfiles.FileOf("process", process) ?? throw new InvalidOperationException($"\"{process}\" isn't there any more.");
        var preset = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? throw new InvalidDataException($"\"{process}\" can't be read.");
        Apply(preset, SlicerProfiles.Flatten("process", process), r, filament);
        Calibration.WritePreset(file, preset);
        Log.Info($"Fit test: {Values(r)} saved in the process preset \"{process}\" (measured with {filament})");
    }
}
