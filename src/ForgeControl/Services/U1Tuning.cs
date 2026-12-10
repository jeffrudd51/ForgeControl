using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// Tune-ups for your U1 printer presets in the slicer, made once per preset (a change you make afterwards stays):
/// <list type="bullet">
/// <item>The start code gets only the toolheads the print uses ready. Snapmaker's start code heats, feeds and
/// flow-checks all four on every print, even a one-colour one.</item>
/// <item>Resonance avoidance goes back on where a preset turned it off (Snapmaker's U1 preset has it on), so outer walls
/// skip the speeds that make the U1 ring.</item>
/// </list>
/// </summary>
public static class U1Tuning
{
    /// <summary>Raise when a new tune-up is added: presets tuned at an older one get the new one too.</summary>
    public const int Version = 1;

    static string MarkFile => Path.Combine(Slicers.DataDir, "forge-u1-tuned.json");

    // Snapmaker's start code: "SM_PRINT_EXTRUDER_PREHEAT EXTRUDER=1 TEMP=140", "SM_PRINT_AUTO_FEED EXTRUDER=0",
    // "SM_PRINT_FLOW_CALIBRATE EXTRUDER=0" for each head in turn.
    static readonly Regex HeadLine = new(@"^(?<cmd>SM_PRINT_(?:EXTRUDER_PREHEAT|AUTO_FEED|FLOW_CALIBRATE))\s+EXTRUDER=(?<n>[0-3])\b.*$",
                                         RegexOptions.Multiline | RegexOptions.CultureInvariant);

    /// <summary>
    /// Start code whose per-head preparing lines run only for the toolheads the print uses ("{if is_extruder_used[2]}…{endif}").
    /// Lines already wrapped are left alone. Null when there's nothing to change.
    /// </summary>
    public static string? OnlyUsedHeads(string gcode)
    {
        var changed = false;
        var result = HeadLine.Replace(gcode, m =>
        {
            changed = true;
            var line = m.Value.TrimEnd('\r');
            return $"{{if is_extruder_used[{m.Groups["n"].Value}]}}{line}{{endif}}" + (m.Value.EndsWith('\r') ? "\r" : "");
        });
        return changed ? result : null;
    }

    static bool IsU1(string machine)
    {
        try
        {
            var flat = SlicerProfiles.Flatten("machine", machine);
            var model = flat["printer_model"]?.ToString() ?? "";
            return model.Contains("U1", StringComparison.OrdinalIgnoreCase) ||
                   (flat["inherits"]?.ToString() ?? SlicerProfiles.ParentOf("machine", machine)).Contains("U1", StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>The tune-ups for one preset's own settings, given its full (flattened) settings. True when it changed.</summary>
    public static bool Tune(JsonObject own, JsonObject flat, List<string> done)
    {
        var changed = false;
        var start = (own["machine_start_gcode"] ?? flat["machine_start_gcode"])?.ToString();
        if (start != null && OnlyUsedHeads(start) is { } tuned)
        {
            own["machine_start_gcode"] = tuned;
            done.Add("only the toolheads used get ready");
            changed = true;
        }
        if (own["resonance_avoidance"]?.ToString() == "0")
        {
            own.Remove("resonance_avoidance");
            done.Add("resonance avoidance on");
            changed = true;
        }
        return changed;
    }

    /// <summary>Tunes each of your U1 printer presets not tuned at this <see cref="Version"/> yet. Safe to call often.</summary>
    public static void ApplyOnce()
    {
        try
        {
            if (Slicers.Exe == null) return;
            var marks = ReadMarks();
            var dirty = false;
            SlicerProfiles.Reload();
            foreach (var (name, _) in SlicerProfiles.MachineProfiles())
            {
                if (marks.TryGetValue(name, out var v) && v >= Version) continue;
                if (SlicerProfiles.FileOf("machine", name) is not { } file || !IsU1(name)) { marks[name] = Version; dirty = true; continue; }
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject own) continue;
                    var flat = SlicerProfiles.Flatten("machine", name);
                    var done = new List<string>();
                    if (Tune(own, flat, done))
                    {
                        // Readable as the slicer writes it: no \u escapes for quotes, "<", "+" or the Chinese comments.
                        File.WriteAllText(file, own.ToJsonString(new JsonSerializerOptions
                        {
                            WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
                        }));
                        Log.Info($"Slicer: tuned the printer preset \"{name}\" for the U1 ({string.Join(", ", done)})");
                    }
                    marks[name] = Version;
                    dirty = true;
                }
                catch (Exception e) { Log.Warn($"Slicer: couldn't tune the printer preset \"{name}\"", e); }
            }
            if (dirty) File.WriteAllText(MarkFile, JsonSerializer.Serialize(marks, new JsonSerializerOptions { WriteIndented = true }));
            SlicerProfiles.Reload();
        }
        catch (Exception e) { Log.Warn("Slicer: U1 tune-ups failed", e); }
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
