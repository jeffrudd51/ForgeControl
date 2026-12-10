using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

public enum ProcessGoal { Quality, Balanced, Fast }
public enum ProcessStrength { Light, Standard, Strong }
public enum BrimChoice { Off, Auto, Always }

/// <summary>What the process wizard was asked for.</summary>
public sealed record ProcessChoices(double LayerHeight, ProcessGoal Goal, ProcessStrength Strength, bool Supports, BrimChoice Brim, bool Ironing);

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
        (c.Supports ? " Supports" : "") + (c.Ironing ? " Ironed" : "") + " U1";

    /// <summary>The settings it changes from the base (key → value, per-nozzle lists only for the standard nozzle), with a line for each to show.</summary>
    public static List<(string Key, string Value, string Shown)> Changes(ProcessChoices c, JsonObject flatBase)
    {
        var list = new List<(string, string, string)>();
        var h = c.LayerHeight;
        string N(double v) => v.ToString("0.##", Inv);
        int Layers(double mm) => (int)Math.Ceiling(mm / h - 0.001);

        // The quality presets slow the outer wall right down for a clean surface; a quality build at a draft height does the same.
        var hasHq = h <= 0.20;
        if (c.Goal == ProcessGoal.Quality && !hasHq)
        {
            list.Add(("outer_wall_speed", "60", "Outer wall 60 mm/s (clean surface)"));
            list.Add(("inner_wall_speed", "150", "Inner walls 150 mm/s"));
            list.Add(("outer_wall_acceleration", "2000", "Outer wall acceleration 2000 mm/s²"));
        }
        if (c.Goal == ProcessGoal.Fast)
        {
            list.Add(("outer_wall_speed", "250", "Outer wall 250 mm/s"));
            list.Add(("inner_wall_speed", "350", "Inner walls 350 mm/s"));
            list.Add(("sparse_infill_speed", "350", "Infill 350 mm/s"));
        }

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
        if (c.Goal != ProcessGoal.Fast && !(c.Goal == ProcessGoal.Quality && c.LayerHeight > 0.20))
            facts.Add($"Outer wall {S("outer_wall_speed")} mm/s");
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
            else preset[key] = value;
        }
        return (preset, flat);
    }
}
