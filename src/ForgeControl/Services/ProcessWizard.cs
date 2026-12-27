using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

public enum ProcessGoal { Quality, Balanced, Fast }
public enum ProcessStrength { Light, Standard, Strong }
public enum BrimChoice { Off, Auto, Always }

/// <summary>
/// What the process wizard was asked for. <paramref name="Filament"/> and <paramref name="MaxFlow"/> (mm³/s, 0 when none was
/// picked): the filament the speeds are worked out for.
/// </summary>
public sealed record ProcessChoices(double LayerHeight, ProcessGoal Goal, ProcessStrength Strength, bool Supports, BrimChoice Brim, bool Ironing,
                                    string Filament = "", double MaxFlow = 0, FitResult? Fit = null,
                                    (int Min, int Max)? SkipSpeeds = null);

/// <summary>
/// The process settings wizard: a few plain choices become a slicer process preset of yours, built on the U1's own
/// preset for that layer height (so everything it doesn't change stays as Snapmaker tuned it).
/// </summary>
public static class ProcessWizard
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public static readonly double[] Heights = { 0.08, 0.12, 0.16, 0.20, 0.24, 0.28 };

    /// <summary>The built-in U1 (0.4 nozzle) process it starts from.</summary>
    public static string BaseFor(ProcessChoices c)
    {
        var quality = c.Goal == ProcessGoal.Quality;
        var name = c.LayerHeight switch
        {
            <= 0.08 => quality ? "0.08 High Quality" : "0.08 Extra Fine",
            <= 0.12 => quality ? "0.12 High Quality" : "0.12 Fine",
            <= 0.16 => quality ? "0.16 High Quality" : "0.16 Optimal",
            <= 0.20 => quality ? "0.20 Quality" : "0.20 Standard",
            <= 0.24 => "0.24 Draft",
            _ => "0.28 Extra Draft",
        };
        return name + " @Snapmaker U1 (0.4 nozzle)";
    }

    /// <summary>"0.12 Quality Strong" (the name it suggests).</summary>
    public static string SuggestedName(ProcessChoices c) =>
        $"{c.LayerHeight.ToString("0.00", Inv)} {c.Goal switch { ProcessGoal.Quality => "HQ", ProcessGoal.Fast => "Fast", _ => "Standard" }}" +
        (c.Strength switch { ProcessStrength.Light => " Light", ProcessStrength.Strong => " Strong", _ => "" }) +
        (c.Supports ? " Supports" : "") + (c.Ironing ? " Ironed" : "") + (c.Filament.Length > 0 ? $" for {c.Filament}" : " U1");

    /// <summary>The settings it changes from the base (key → value, per-nozzle lists only for the standard nozzle), with a line for each to show.</summary>
    public static List<(string Key, string Value, string Shown)> Changes(ProcessChoices c, JsonObject flatBase)
    {
        var list = new List<(string, string, string)>();
        var h = c.LayerHeight;
        string N(double v) => v.ToString("0.##", Inv);
        int Layers(double mm) => (int)Math.Ceiling(mm / h - 0.001);

        AddSpeeds(list, c, flatBase);
        if (c.Goal != ProcessGoal.Fast) AddCleanSurface(list, c);

        switch (c.Strength)
        {
            case ProcessStrength.Light:
                list.Add(("wall_loops", "2", "2 walls"));
                list.Add(("sparse_infill_density", "10%", "10% infill"));
                list.Add(("top_shell_layers", Layers(0.6).ToString(Inv), $"{Layers(0.6)} top layers ({N(Layers(0.6) * h)} mm)"));
                list.Add(("bottom_shell_layers", Layers(0.6).ToString(Inv), $"{Layers(0.6)} bottom layers"));
                break;
            case ProcessStrength.Strong:
                list.Add(("wall_loops", "4", "4 walls"));
                list.Add(("sparse_infill_density", "30%", "30% infill"));
                list.Add(("sparse_infill_pattern", "gyroid", "Gyroid infill (strong every way)"));
                list.Add(("top_shell_layers", Layers(1.2).ToString(Inv), $"{Layers(1.2)} top layers ({N(Layers(1.2) * h)} mm)"));
                list.Add(("bottom_shell_layers", Layers(1.0).ToString(Inv), $"{Layers(1.0)} bottom layers ({N(Layers(1.0) * h)} mm)"));
                break;
            default:
                // The base's own walls and infill, but the top and bottom made thick enough at this height.
                list.Add(("top_shell_layers", Layers(0.8).ToString(Inv), $"{Layers(0.8)} top layers ({N(Layers(0.8) * h)} mm)"));
                list.Add(("bottom_shell_layers", Layers(0.6).ToString(Inv), $"{Layers(0.6)} bottom layers ({N(Layers(0.6) * h)} mm)"));
                break;
        }

        list.Add(c.Supports ? ("enable_support", "1", "Supports on (tree, where needed)") : ("enable_support", "0", "No supports"));
        if (c.Supports) list.Add(("support_type", "tree(auto)", ""));
        list.Add(c.Brim switch
        {
            BrimChoice.Off => ("brim_type", "no_brim", "No brim"),
            BrimChoice.Always => ("brim_type", "outer_only", "5 mm brim"),
            _ => ("brim_type", "auto_brim", "Brim only where a part needs it"),
        });
        if (c.Brim == BrimChoice.Always) list.Add(("brim_width", "5", ""));
        list.Add(c.Ironing ? ("ironing_type", "top", "Ironed top surfaces (each filament's own ironing flow if calibrated)")
                           : ("ironing_type", "no ironing", ""));
        return list;   // every key here is a standard the slicer process setting, whether or not the base lists it
    }

    /// <summary>The filament melted per mm of line (mm²): a line is a rectangle with round ends, as the slicer counts it.</summary>
    public static double LineArea(double width, double height) => height * (width - height * (1 - Math.PI / 4));

    /// <summary>The fastest a line can go without melting more than <paramref name="share"/> of the filament's limit, in steps of 5 mm/s.</summary>
    public static int SpeedFor(double wanted, double maxFlow, double share, double width, double height) =>
        maxFlow <= 0 ? (int)wanted : (int)Math.Min(wanted, Math.Max(10, Math.Floor(maxFlow * share / LineArea(width, height) / 5) * 5));

    // Near its melting limit a filament comes out uneven, which shows as dull bands and gaps. What shows (outer walls, top
    // surfaces) stays well under it; the rest may come closer.
    const double SeenShare = 0.75, HiddenShare = 0.9;

    // The U1's resonance avoidance: the slicer moves an outer wall set between these speeds to one end or the other (up to 90
    // from the upper half), so the wizard picks the end itself. These are Snapmaker's; a wall speed test measures the printer's own.
    const int BandBottom = 40, BandTop = 90;

    /// <summary>An outer wall speed the U1 really prints at: the band's top when the filament can take it, otherwise its bottom.</summary>
    public static int OutsideBand(int speed, bool topFits, int bottom = BandBottom, int top = BandTop) =>
        speed <= bottom || speed >= top ? speed : topFits && speed >= (bottom + top) / 2 ? top : bottom;

    static void AddSpeeds(List<(string, string, string)> list, ProcessChoices c, JsonObject flatBase)
    {
        var h = c.LayerHeight;
        var fine = h <= 0.12;
        var (outer, inner, top, solid, infill) = c.Goal switch
        {
            ProcessGoal.Quality => (40, h <= 0.08 ? 120 : 150, 80, 150, h <= 0.08 ? 150 : 200),
            ProcessGoal.Fast => (250, 350, 200, 300, 350),
            _ => (100, 200, 80, 150, 250),
        };
        double Width(string key, double usual) =>
            double.TryParse(flatBase[key + "_line_width"]?.ToString(), NumberStyles.Float, Inv, out var w) && w is > 0.2 and < 2 ? w : usual;
        int Speed(string line, double usual, int wanted, double share) => SpeedFor(wanted, c.MaxFlow, share, Width(line, usual), h);
        var (low, high) = c.SkipSpeeds ?? (BandBottom, BandTop);
        outer = OutsideBand(Speed("outer_wall", 0.42, outer, SeenShare),
            high < WallSpeed.NoTop && c.MaxFlow <= 0 || high * LineArea(Width("outer_wall", 0.42), h) <= c.MaxFlow * HiddenShare, low, high);
        inner = Speed("inner_wall", 0.45, inner, HiddenShare);
        top = Speed("top_surface", 0.42, top, SeenShare);
        solid = Speed("internal_solid_infill", 0.42, solid, HiddenShare);
        infill = Speed("sparse_infill", 0.45, infill, HiddenShare);
        list.Add(("outer_wall_speed", outer.ToString(Inv), $"Outer wall {outer} mm/s, inner walls {inner}, top surface {top}, infill {infill}"));
        list.Add(("inner_wall_speed", inner.ToString(Inv),
            c.MaxFlow > 0 ? $"Speeds {c.Filament} can melt cleanly (its limit is {c.MaxFlow.ToString("0.#", Inv)} mm³/s)" : ""));
        list.Add(("top_surface_speed", top.ToString(Inv), ""));
        list.Add(("internal_solid_infill_speed", solid.ToString(Inv), ""));
        list.Add(("sparse_infill_speed", infill.ToString(Inv), ""));
        list.Add(("gap_infill_speed", Math.Min(inner, 150).ToString(Inv), ""));
        if (c.Goal == ProcessGoal.Fast) return;
        var (ao, ai, a) = c.Goal == ProcessGoal.Quality ? (fine ? 1500 : 2000, fine ? 3000 : 4000, 4000) : (3000, 5000, 6000);
        list.Add(("outer_wall_acceleration", ao.ToString(Inv), "Gentler starts and stops (less ringing by corners)"));
        list.Add(("inner_wall_acceleration", ai.ToString(Inv), ""));
        list.Add(("default_acceleration", a.ToString(Inv), ""));
    }

    /// <summary>What keeps a surface clean whatever the speed: a sloped seam on curves, slow small holes, less oozing across walls.</summary>
    static void AddCleanSurface(List<(string, string, string)> list, ProcessChoices c)
    {
        list.Add(("seam_slope_type", "external", "Seams blended in on round shapes, kept on the corners of the others"));
        list.Add(("seam_slope_conditional", "1", ""));
        list.Add(("scarf_angle_threshold", "155", ""));
        list.Add(("staggered_inner_seams", "1", ""));
        list.Add(("small_perimeter_threshold", "6.5", "Small holes slower, so they come out round"));
        list.Add(("small_perimeter_speed", c.Goal == ProcessGoal.Quality && c.LayerHeight <= 0.12 ? "75%" : "50%", ""));
        list.Add(("precise_outer_wall", "1", ""));
        list.Add(("reduce_crossing_wall", "1", "Travels stay inside the part (fewer strings on the outside)"));
        list.Add(("slowdown_for_curled_perimeters", "1", "Slower where an overhang curls up"));
        if (c.Goal == ProcessGoal.Quality)
        {
            list.Add(("overhang_1_4_speed", "60", ""));
            list.Add(("overhang_2_4_speed", "30", ""));
            list.Add(("overhang_3_4_speed", "10", ""));
        }
        list.Add(("initial_layer_speed", "30", "Slower first layer (sticks better)"));
        list.Add(("initial_layer_infill_speed", "50", ""));
    }

    // Settings the slicer keeps one of per nozzle type, though Snapmaker's preset has a single value or none.
    static readonly HashSet<string> PerNozzle = new()
    {
        "top_surface_speed", "gap_infill_speed", "outer_wall_acceleration", "inner_wall_acceleration", "default_acceleration", "small_perimeter_speed",
        "small_perimeter_threshold", "slowdown_for_curled_perimeters", "overhang_1_4_speed", "overhang_2_4_speed", "overhang_3_4_speed",
        "initial_layer_speed", "initial_layer_infill_speed",
    };

    /// <summary>What the fit and bridge test found for a filament, or null when it wasn't run.</summary>
    public static FitResult? FitOf(string filament)
    {
        if (filament.Length == 0) return null;
        try { return FitTest.Of(SlicerProfiles.Flatten("filament", filament)); }
        catch (Exception ex) { Log.Warn($"Process wizard: couldn't read {filament}", ex); return null; }
    }

    /// <summary>A filament preset's melting limit (mm³/s, 0 when it has none) and whether a test print found it.</summary>
    public static (double Limit, bool Tested) MaxFlowOf(string filament)
    {
        if (filament.Length == 0) return (0, false);
        try { return MaxFlowOf(SlicerProfiles.Flatten("filament", filament)); }
        catch (Exception ex) { Log.Warn($"Process wizard: couldn't read {filament}", ex); return (0, false); }
    }

    public static (double Limit, bool Tested) MaxFlowOf(JsonObject flat)
    {
        static string First(JsonNode? n) => (n is JsonArray a ? a.FirstOrDefault() : n)?.ToString() ?? "";
        var ok = double.TryParse(First(flat["filament_max_volumetric_speed"]), NumberStyles.Float, Inv, out var v) && v > 0;
        return (ok ? v : 0, ok && First(flat["filament_notes"]).Contains("filament_max_volumetric_speed:"));
    }

    /// <summary>What the base preset already gives, for the summary (walls, infill, speeds).</summary>
    public static List<string> BaseFacts(JsonObject flatBase, ProcessChoices c)
    {
        string S(string k) => flatBase[k] is JsonArray a ? a.FirstOrDefault()?.ToString() ?? "" : flatBase[k]?.ToString() ?? "";
        var facts = new List<string> { $"Layer height {c.LayerHeight.ToString("0.00", Inv)} mm" };
        if (c.Strength == ProcessStrength.Standard)
        {
            facts.Add($"{S("wall_loops")} walls");
            facts.Add($"{S("sparse_infill_density")} {S("sparse_infill_pattern")} infill");
        }
        return facts;
    }

    /// <summary>Writes the preset into the slicer's user folder (your other PCs get it). Returns the file.</summary>
    public static string Save(string name, ProcessChoices c)
    {
        name = name.Trim();
        if (name.Length == 0) throw new InvalidOperationException("Give the preset a name.");
        if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) throw new InvalidOperationException("The name can't have \\ / : * ? \" < > | in it.");
        SlicerProfiles.Reload();
        if (SlicerProfiles.UserNames("process").Contains(name, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException($"You already have a process preset called \"{name}\". Pick another name.");
        var (preset, flat) = Build(name, c);
        var baseName = BaseFor(c);
        var dir = Path.Combine(SlicerProfiles.AppData, "user", "default", "process");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name + ".json");
        File.WriteAllText(file, preset.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        File.WriteAllText(Path.ChangeExtension(file, ".info"),
            $"sync_info = \nuser_id = \nsetting_id = \nbase_id = {flat["setting_id"]?.ToString() ?? ""}\nupdated_time = {DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\n");
        SlicerProfiles.Reload();
        Log.Info($"Process wizard: made \"{name}\" on {baseName}");
        return file;
    }

    /// <summary>The preset as it's saved (only what differs from its base), and the base's full settings.</summary>
    public static (JsonObject Preset, JsonObject FlatBase) Build(string name, ProcessChoices c)
    {
        var baseName = BaseFor(c);
        var flat = SlicerProfiles.Flatten("process", baseName);
        var preset = new JsonObject
        {
            ["from"] = "User", ["inherits"] = baseName, ["name"] = name, ["print_settings_id"] = name,
            ["version"] = flat["version"]?.DeepClone() ?? "2.4.0.20",
        };
        var variants = (flat["print_extruder_variant"] as JsonArray)?.Select(v => v?.ToString() ?? "").ToList();
        foreach (var (key, value, _) in Changes(c, flat))
        {
            if (flat[key] is JsonArray a && a.Count > 0)
            {
                // Per-nozzle lists (standard, high-flow, … per toolhead): change the standard nozzle's, keep the rest.
                var copy = a.Select((v, i) => (JsonNode?)JsonValue.Create(
                    variants != null && i < variants.Count && !variants[i].Contains("Standard") ? v?.ToString() ?? value : value)).ToArray();
                preset[key] = new JsonArray(copy);
            }
            else if (PerNozzle.Contains(key) && variants is { Count: > 0 })
                preset[key] = new JsonArray(variants.Select(v =>
                    (JsonNode?)JsonValue.Create(v.Contains("Standard") ? value : flat[key]?.ToString() ?? value)).ToArray());
            else preset[key] = value;
        }
        if (c.Fit != null) FitTest.Apply(preset, flat, c.Fit, c.Filament);
        if (variants is { Count: > 0 }) preset["print_extruder_variant"] = flat["print_extruder_variant"]!.DeepClone();
        if (flat["print_extruder_id"] is { } ids) preset["print_extruder_id"] = ids.DeepClone();
        return (preset, flat);
    }
}
