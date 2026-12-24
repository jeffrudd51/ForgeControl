using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// A slicer printer preset for each Snapmaker U1 set up in ForgeControl that has none sending to its address yet,
/// "&lt;printer&gt; (0.4 nozzle)" on Snapmaker's own U1 preset. Without one the slicer opens with no printer, and nothing
/// (the makers, calibration, converting, slicing from a phone) can slice for it.
/// <para>A preset of yours is never changed. One made here follows its printer to a new address.</para>
/// </summary>
public static class U1Printers
{
    public const string Base = "Snapmaker U1 (0.4 nozzle)";

    /// <summary>Preset name → the address it was made for, for the presets made here.</summary>
    static string MarkFile => Path.Combine(Slicers.DataDir, "forge-u1-printers.json");

    static readonly JsonSerializerOptions Written = new()
    {
        WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The preset's name for this printer: only what the slicer allows in one (it's also the file's name).</summary>
    public static string NameFor(string printer)
    {
        var bad = Path.GetInvalidFileNameChars().Concat("[]<>:/\\|?*\"@").ToHashSet();
        var clean = new string(printer.Select(c => bad.Contains(c) ? '-' : c).ToArray()).Trim(' ', '.');
        return $"{(clean.Length == 0 ? "Snapmaker U1" : clean)} (0.4 nozzle)";
    }

    /// <summary>The preset file's settings, given the base's full settings.</summary>
    public static JsonObject Build(string name, string host, JsonObject flatBase, string version)
    {
        var o = new JsonObject
        {
            ["type"] = "machine",
            ["name"] = name,
            ["inherits"] = Base,
            ["from"] = "User",
            ["printer_settings_id"] = name,
            ["print_host"] = host,
            ["print_host_webui"] = host,
            ["version"] = version,
        };
        foreach (var k in new[] { "printer_extruder_id", "printer_extruder_variant" })
            if (flatBase[k] is { } v) o[k] = v.DeepClone();
        U1Tuning.Tune(o, flatBase, []);
        return o;
    }

    /// <summary>Adds the missing presets. Safe to call often. Returns how many it added or readdressed.</summary>
    public static int Ensure(IEnumerable<PrinterConfig> printers)
    {
        try
        {
            var u1s = printers.Where(p => PrinterKind.IsU1(PrinterKind.Normalize(p.Kind)) && p.Host.Trim().Length > 0).ToList();
            if (u1s.Count == 0 || Slicers.Exe == null) return 0;
            SlicerProfiles.Reload();
            var made = ReadMarks();
            var changed = 0;
            foreach (var p in u1s)
            {
                var host = p.Host.Trim();
                var have = SlicerProfiles.MachineProfiles();
                if (have.Any(m => m.Host.Equals(host, StringComparison.OrdinalIgnoreCase))) continue;
                var name = NameFor(p.Name);
                var mine = have.FirstOrDefault(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
                if (mine.Name != null && made.TryGetValue(mine.Name, out var was) && was.Equals(mine.Host, StringComparison.OrdinalIgnoreCase)
                    && !u1s.Any(o => o.Host.Trim().Equals(was, StringComparison.OrdinalIgnoreCase)))
                {
                    // Made here for this printer, which has a new address now: everything else in it stays.
                    if (SlicerProfiles.FileOf("machine", mine.Name) is not { } old || JsonNode.Parse(File.ReadAllText(old)) is not JsonObject own) continue;
                    own["print_host"] = host;
                    own["print_host_webui"] = host;
                    File.WriteAllText(old, own.ToJsonString(Written));
                    made[mine.Name] = host;
                    Log.Info($"Slicer: the printer preset \"{mine.Name}\" follows its printer to its new address");
                }
                else
                {
                    for (var n = 2; have.Any(m => m.Name.Equals(name, StringComparison.OrdinalIgnoreCase)); n++) name = NameFor($"{p.Name} {n}");
                    var flat = SlicerProfiles.Flatten("machine", Base);
                    var dir = Path.Combine(SlicerUserFiles.Dir, "machine");
                    Directory.CreateDirectory(dir);
                    var file = Path.Combine(dir, name + ".json");
                    File.WriteAllText(file, Build(name, host, flat, ForgePresets.VendorVersion()).ToJsonString(Written));
                    File.WriteAllText(Path.ChangeExtension(file, ".info"),
                        $"sync_info = update\nuser_id = \nsetting_id = \nbase_id = {flat["setting_id"]}\nupdated_time = 0\n");
                    made[name] = host;
                    Log.Info($"Slicer: added the printer preset \"{name}\" (built on \"{Base}\")");
                }
                changed++;
                SlicerProfiles.Reload();
            }
            if (changed > 0) File.WriteAllText(MarkFile, JsonSerializer.Serialize(made, Written));
            return changed;
        }
        catch (Exception e) { Log.Warn("Slicer: adding the printer presets failed", e); return 0; }
    }

    static Dictionary<string, string> ReadMarks()
    {
        try
        {
            if (File.Exists(MarkFile) && JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(MarkFile)) is { } m)
                return new(m, StringComparer.OrdinalIgnoreCase);
        }
        catch { }
        return new(StringComparer.OrdinalIgnoreCase);
    }
}
