using System.IO;
using ForgeControl.Services;
using Xunit;

public class ConvertLiveTests
{
    /// <summary>
    /// Converts FORGECONTROL_CONVERT_3MF for FORGECONTROL_CONVERT_MACHINE with the slicer and settings folder set by
    /// FORGECONTROL_SLICER_EXE / FORGECONTROL_SLICER_DATADIR (skipped without them).
    /// </summary>
    [Fact]
    public async Task A_project_converts_with_these_presets()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_CONVERT_3MF") is not { Length: > 0 } file ||
            Environment.GetEnvironmentVariable("FORGECONTROL_CONVERT_MACHINE") is not { Length: > 0 } machine) return;
        // FORGECONTROL_CONVERT_STANDALONE: also save the printer preset as one that stands on its own (no parent), with
        // the nozzle count the slicer's window writes into saved printer presets: a preset like that stopped converting.
        if (Environment.GetEnvironmentVariable("FORGECONTROL_CONVERT_STANDALONE") is { Length: > 0 } standalone)
        {
            var flat = SlicerProfiles.Flatten("machine", machine);
            flat.Remove("inherits");
            if (Environment.GetEnvironmentVariable("FORGECONTROL_CONVERT_NOTYPE") is { Length: > 0 }) flat.Remove("type");
            flat["name"] = standalone;
            flat["extruder_nozzle_stats"] = new System.Text.Json.Nodes.JsonArray("Standard#1", "Standard#1", "Standard#1", "Standard#1");
            File.WriteAllText(Path.Combine(SlicerProfiles.AppData, "user", "default", "machine", standalone + ".json"), flat.ToJsonString());
        }
        var src = ProjectConverter.Inspect(file);
        // FORGECONTROL_CONVERT_PROCESS / _FILAMENT: U1 presets for a project from another printer.
        var process = Environment.GetEnvironmentVariable("FORGECONTROL_CONVERT_PROCESS") is { Length: > 0 } p ? p : src.Process;
        var filament = Environment.GetEnvironmentVariable("FORGECONTROL_CONVERT_FILAMENT");
        var r = await ProjectConverter.ConvertAsync(src, machine, process,
            src.Colours.Select(c => filament is { Length: > 0 } ? filament : c.OriginalPreset).ToList());
        Assert.NotEmpty(r.Gcodes);
        Assert.All(r.Gcodes, g => Assert.True(new FileInfo(g).Length > 1000));
    }
}
