using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class U1TuningTests
{
    const string Stock = "SM_PRINT_CHECK_SWITCH_EXTRUDER\n\n" +
                         "SM_PRINT_EXTRUDER_PREHEAT EXTRUDER=1 TEMP=140\nSM_PRINT_AUTO_FEED EXTRUDER=0\nSM_PRINT_FLOW_CALIBRATE EXTRUDER=0\n" +
                         "SM_PRINT_EXTRUDER_PREHEAT EXTRUDER=2 TEMP=140\nSM_PRINT_AUTO_FEED EXTRUDER=1\nSM_PRINT_FLOW_CALIBRATE EXTRUDER=1\n" +
                         "SM_PRINT_EXTRUDER_PREHEAT EXTRUDER=3 TEMP=140\nSM_PRINT_AUTO_FEED EXTRUDER=2\nSM_PRINT_FLOW_CALIBRATE EXTRUDER=2\n" +
                         "SM_PRINT_AUTO_FEED EXTRUDER=3\nSM_PRINT_FLOW_CALIBRATE EXTRUDER=3\nM104 S0 T0 A0\nSM_PRINT_PREEXTRUDE_FILAMENT INDEX={initial_extruder}\n";

    [Fact]
    public void Each_head_is_prepared_only_when_used()
    {
        var t = U1Tuning.OnlyUsedHeads(Stock)!;
        Assert.Contains("{if is_extruder_used[1]}SM_PRINT_EXTRUDER_PREHEAT EXTRUDER=1 TEMP=140{endif}\n", t);
        Assert.Contains("{if is_extruder_used[0]}SM_PRINT_AUTO_FEED EXTRUDER=0{endif}\n", t);
        Assert.Contains("{if is_extruder_used[3]}SM_PRINT_FLOW_CALIBRATE EXTRUDER=3{endif}\n", t);
        Assert.Equal(11, System.Text.RegularExpressions.Regex.Matches(t, @"\{if is_extruder_used").Count);
        // Everything else is left as it was.
        Assert.StartsWith("SM_PRINT_CHECK_SWITCH_EXTRUDER\n", t);
        Assert.Contains("\nM104 S0 T0 A0\nSM_PRINT_PREEXTRUDE_FILAMENT INDEX={initial_extruder}\n", t);
    }

    [Fact]
    public void Tuning_twice_changes_nothing_more()
    {
        var once = U1Tuning.OnlyUsedHeads(Stock)!;
        Assert.Null(U1Tuning.OnlyUsedHeads(once));
        Assert.Null(U1Tuning.OnlyUsedHeads("G28\nM104 S200\n"));
    }

    [Fact]
    public void Windows_line_ends_survive()
    {
        var t = U1Tuning.OnlyUsedHeads("A\r\nSM_PRINT_AUTO_FEED EXTRUDER=2\r\nB\r\n")!;
        Assert.Equal("A\r\n{if is_extruder_used[2]}SM_PRINT_AUTO_FEED EXTRUDER=2{endif}\r\nB\r\n", t);
    }

    [Fact]
    public void Preset_gets_start_code_and_resonance_avoidance()
    {
        var own = new JsonObject { ["name"] = "Codsworth (0.4 nozzle)", ["resonance_avoidance"] = "0", ["z_offset"] = "-0.02" };
        var flat = new JsonObject { ["machine_start_gcode"] = Stock, ["resonance_avoidance"] = "0" };
        var done = new List<string>();
        Assert.True(U1Tuning.Tune(own, flat, done));
        Assert.Contains("is_extruder_used[2]", own["machine_start_gcode"]!.ToString());
        Assert.False(own.ContainsKey("resonance_avoidance"));   // back to Snapmaker's (on)
        Assert.Equal("-0.02", own["z_offset"]!.ToString());
        Assert.Equal(2, done.Count);

        // Tuned already: nothing to do.
        Assert.False(U1Tuning.Tune(own, flat, new List<string>()));
    }

    [Fact]
    public void Forge_presets_set_each_nozzle_and_inherit_snapmakers()
    {
        var fine = ForgePresets.All.Single(p => p.Name == "0.12 Fine");
        var flat = new JsonObject
        {
            ["setting_id"] = "WNWFsx5DJtCRAlFl",
            ["version"] = "2.4.0.19",
            ["outer_wall_speed"] = new JsonArray("60", "500", "60", "500"),
            ["prime_volume"] = "27",
        };
        var o = ForgePresets.Build(fine, flat);
        Assert.Equal("0.12 High Quality @Snapmaker U1 (0.4 nozzle)", o["inherits"]!.ToString());
        Assert.Equal(new[] { "40", "40", "40", "40" }, o["outer_wall_speed"]!.AsArray().Select(x => x!.ToString()));
        Assert.Equal("15", o["prime_volume"]!.ToString());
        Assert.Equal("external", o["seam_slope_type"]!.ToString());
        Assert.Equal("topmost", o["ironing_type"]!.ToString());
        Assert.Equal("2.4.0.19", o["version"]!.ToString());
        // Draft keeps Snapmaker's seams and doesn't iron.
        var draft = ForgePresets.Build(ForgePresets.All[0], flat);
        Assert.False(draft.ContainsKey("seam_slope_type"));
        Assert.False(draft.ContainsKey("ironing_type"));
        Assert.Equal(new[] { "0.28 Draft", "0.20 Standard", "0.20 Quality", "0.16 Quality", "0.12 Fine", "0.08 Extra Fine" },
                     ForgePresets.All.Select(p => p.Name));
        // 0.20 Quality prints at Snapmaker's High Quality speeds, not their Standard ones.
        var q20 = ForgePresets.Build(ForgePresets.All.Single(p => p.Name == "0.20 Quality"), flat);
        Assert.Equal(new[] { "60", "60", "60", "60" }, q20["outer_wall_speed"]!.AsArray().Select(x => x!.ToString()));
        Assert.Equal("topmost", q20["ironing_type"]!.ToString());
    }

    /// <summary>Live: FORGECONTROL_U1TUNE_LIVE=1 with FORGECONTROL_SLICER_EXE and FORGECONTROL_SLICER_DATADIR (a copy!) set.</summary>
    [Fact]
    public void Live_tunes_a_slicer_folder()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_U1TUNE_LIVE") != "1") return;
        U1Tuning.ApplyOnce();
        ForgePresets.AddOnce();
        foreach (var p in ForgePresets.All)
            Assert.Equal("1", SlicerProfiles.Flatten("process", p.Name)["reduce_crossing_wall"]!.ToString());
        foreach (var (name, _) in SlicerProfiles.MachineProfiles())
        {
            var flat = SlicerProfiles.Flatten("machine", name);
            Assert.Contains("is_extruder_used[3]", flat["machine_start_gcode"]!.ToString());
            Assert.Equal("1", flat["resonance_avoidance"]!.ToString());
        }
    }
}
