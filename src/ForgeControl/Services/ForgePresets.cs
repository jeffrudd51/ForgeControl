using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// ForgeControl's own set of U1 print (process) presets for the 0.4 mm nozzle, from fast to finest: 0.28 Draft,
/// 0.20 Standard, 0.20 Quality, 0.16 Quality, 0.12 Fine and 0.08 Extra Fine. Each is built on Snapmaker's U1 preset of
/// that layer height and changes only what makes U1 prints look better:
/// <list type="bullet">
/// <item>a gentle first layer (30 mm/s, infill 50 mm/s), so it sticks and lies flat;</item>
/// <item>a lean prime tower: each colour has its own nozzle on the U1, so a little priming is enough;</item>
/// <item>travel that keeps off outer walls (fewer blobs and strings on the surface);</item>
/// <item>from Standard up, scarf seams on curved outer walls (the seam fades in instead of leaving a bump; corners keep
/// a plain seam), and inner seams staggered;</item>
/// <item>Quality and finer: slower over curling overhangs, and the top surface ironed smooth;</item>
/// <item>0.20 Quality: Snapmaker's High Quality speeds at 0.20 mm (their own 0.20 Quality is as fast as Standard);</item>
/// <item>Fine and Extra Fine: slower, gentler outer walls.</item>
/// </list>
/// Added once each: one you change keeps your change, and one you delete stays deleted.
/// </summary>
public static class ForgePresets
{
    public sealed record Preset(string Name, string Base, IReadOnlyDictionary<string, string> Set);

    static readonly Dictionary<string, string> Common = new()
    {
        ["initial_layer_speed"] = "30",
        ["initial_layer_infill_speed"] = "50",
        ["prime_volume"] = "15",
        ["prime_tower_brim_width"] = "3",
        ["wipe_tower_wall_type"] = "rectangle",
        ["reduce_crossing_wall"] = "1",
    };

    static readonly Dictionary<string, string> Seams = new()
    {
        ["seam_slope_type"] = "external",
        ["seam_slope_conditional"] = "1",
        ["scarf_angle_threshold"] = "155",
        ["staggered_inner_seams"] = "1",
    };

    static readonly Dictionary<string, string> Finish = new()
    {
        ["slowdown_for_curled_perimeters"] = "1",
        ["ironing_type"] = "topmost",
    };

    // The finest layers: slower, gentler outer walls and top surfaces.
    static readonly Dictionary<string, string> Gentle = new()
    {
        ["outer_wall_speed"] = "40",
        ["outer_wall_acceleration"] = "1500",
        ["top_surface_speed"] = "100",
    };

    static Dictionary<string, string> Merge(params Dictionary<string, string>[] parts)
    {
        var d = new Dictionary<string, string>();
        foreach (var p in parts) foreach (var (k, v) in p) d[k] = v;
        return d;
    }

    /// <summary>The set, fastest first.</summary>
    public static readonly IReadOnlyList<Preset> All =
    [
        new("0.28 Draft", "0.28 Extra Draft @Snapmaker U1 (0.4 nozzle)", Merge(Common)),
        new("0.20 Standard", "0.20 Standard @Snapmaker U1 (0.4 nozzle)", Merge(Common, Seams)),
        // Snapmaker's "0.20 Quality" prints as fast as their Standard: this one takes the speeds of their 0.16 High Quality.
        new("0.20 Quality", "0.20 Quality @Snapmaker U1 (0.4 nozzle)", Merge(Common, Seams, Finish, new()
        {
            ["outer_wall_speed"] = "60",
            ["inner_wall_speed"] = "150",
            ["top_surface_speed"] = "150",
            ["sparse_infill_speed"] = "200",
            ["internal_solid_infill_speed"] = "200",
            ["default_acceleration"] = "4000",
            ["outer_wall_acceleration"] = "2000",
            ["sparse_infill_pattern"] = "gyroid",
            ["precise_outer_wall"] = "1",
            ["overhang_1_4_speed"] = "60",
        })),
        new("0.16 Quality", "0.16 High Quality @Snapmaker U1 (0.4 nozzle)", Merge(Common, Seams, Finish)),
        new("0.12 Fine", "0.12 High Quality @Snapmaker U1 (0.4 nozzle)", Merge(Common, Seams, Finish, Gentle)),
        new("0.08 Extra Fine", "0.08 High Quality @Snapmaker U1 (0.4 nozzle)", Merge(Common, Seams, Finish, Gentle)),
    ];

    /// <summary>Raise when the set changes: a preset not added at this version yet is added (never overwritten).</summary>
    public const int Version = 1;

    static string MarkFile => Path.Combine(Slicers.DataDir, "forge-presets-added.json");

    /// <summary>
    /// The preset file's settings: the base's name to inherit from, and each change. A setting the slicer keeps per
    /// nozzle (a list) gets the value for every nozzle, as long as the base's list.
    /// </summary>
    public static JsonObject Build(Preset p, JsonObject flatBase)
    {
        var o = new JsonObject
        {
            ["type"] = "process",
            ["name"] = p.Name,
            ["inherits"] = p.Base,
            ["from"] = "User",
            ["print_settings_id"] = p.Name,
        };
        // The slicer skips a saved preset without a version ("can not find version, not loading for user preset").
        o["version"] = flatBase["version"]?.ToString() is { Length: > 0 } ver ? ver : VendorVersion();
        foreach (var k in new[] { "print_extruder_id", "print_extruder_variant" })
            if (flatBase[k] is { } v) o[k] = v.DeepClone();
        foreach (var (k, v) in p.Set)
            o[k] = flatBase[k] is JsonArray { Count: > 0 } list ? new JsonArray(list.Select(_ => (JsonNode?)JsonValue.Create(v)).ToArray()) : v;
        return o;
    }

    /// <summary>Snapmaker's preset bundle version ("02.04.00.2022" → "2.4.0.2022"), as the slicer stamps presets it saves.</summary>
    internal static string VendorVersion()
    {
        try
        {
            if (Slicers.Exe is { } exe &&
                JsonNode.Parse(File.ReadAllText(Path.Combine(Path.GetDirectoryName(exe)!, "resources", "profiles", "Snapmaker.json")))?["version"]?.ToString() is { } v)
            {
                var parts = v.Split('.').Select(p => int.TryParse(p, out var n) ? n : -1).ToArray();
                if (parts.Length == 4 && parts.All(n => n >= 0)) return string.Join('.', parts);
            }
        }
        catch { }
        return "2.4.0.19";
    }

    /// <summary>Adds each preset of the set not added on this PC yet. Safe to call often.</summary>
    public static void AddOnce()
    {
        try
        {
            if (Slicers.Exe == null) return;
            var added = ReadMarks();
            var dirty = false;
            SlicerProfiles.Reload();
            var mine = SlicerProfiles.UserNames("process").ToHashSet(StringComparer.Ordinal);
            var dir = Path.Combine(SlicerUserFiles.Dir, "process");
            foreach (var p in All)
            {
                if (added.TryGetValue(p.Name, out var v) && v >= Version) continue;
                if (!mine.Contains(p.Name))
                {
                    JsonObject flat;
                    try { flat = SlicerProfiles.Flatten("process", p.Base); }
                    catch (Exception e) { Log.Warn($"Slicer: can't add the preset \"{p.Name}\": {e.Message}"); continue; }
                    Directory.CreateDirectory(dir);
                    var file = Path.Combine(dir, p.Name + ".json");
                    File.WriteAllText(file, Build(p, flat).ToJsonString(new JsonSerializerOptions
                    {
                        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                    }));
                    var baseId = flat["setting_id"]?.ToString() ?? "";
                    File.WriteAllText(Path.ChangeExtension(file, ".info"),
                        $"sync_info = update\nuser_id = \nsetting_id = \nbase_id = {baseId}\nupdated_time = 0\n");
                    Log.Info($"Slicer: added the print preset \"{p.Name}\" (built on \"{p.Base}\")");
                }
                added[p.Name] = Version;
                dirty = true;
            }
            if (dirty) File.WriteAllText(MarkFile, JsonSerializer.Serialize(added, new JsonSerializerOptions { WriteIndented = true }));
            SlicerProfiles.Reload();
        }
        catch (Exception e) { Log.Warn("Slicer: adding ForgeControl's print presets failed", e); }
    }

    static Dictionary<string, int> ReadMarks()
    {
        try
        {
            if (File.Exists(MarkFile) && JsonSerializer.Deserialize<Dictionary<string, int>>(File.ReadAllText(MarkFile)) is { } m)
                return new(m, StringComparer.Ordinal);
        }
        catch { }
        return new(StringComparer.Ordinal);
    }
}
