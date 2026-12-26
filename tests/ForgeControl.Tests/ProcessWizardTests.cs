using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The process wizard: the right Snapmaker preset underneath, a clear name, and only the settings asked for.</summary>
public class ProcessWizardTests
{
    static ProcessChoices C(double h, ProcessGoal g = ProcessGoal.Balanced, ProcessStrength s = ProcessStrength.Standard,
                            bool supports = false, BrimChoice brim = BrimChoice.Auto, bool ironing = false) => new(h, g, s, supports, brim, ironing);

    [Theory]
    [InlineData(0.12, ProcessGoal.Quality, "0.12 High Quality @Snapmaker U1 (0.4 nozzle)")]
    [InlineData(0.12, ProcessGoal.Balanced, "0.12 Fine @Snapmaker U1 (0.4 nozzle)")]
    [InlineData(0.20, ProcessGoal.Quality, "0.20 Quality @Snapmaker U1 (0.4 nozzle)")]
    [InlineData(0.20, ProcessGoal.Fast, "0.20 Standard @Snapmaker U1 (0.4 nozzle)")]
    [InlineData(0.28, ProcessGoal.Quality, "0.28 Extra Draft @Snapmaker U1 (0.4 nozzle)")]
    public void Starts_from_the_closest_snapmaker_preset(double h, ProcessGoal g, string expected) =>
        Assert.Equal(expected, ProcessWizard.BaseFor(C(h, g)));

    [Fact]
    public void Names_say_what_it_is()
    {
        Assert.Equal("0.12 HQ U1", ProcessWizard.SuggestedName(C(0.12, ProcessGoal.Quality)));
        Assert.Equal("0.20 Standard Strong Supports U1", ProcessWizard.SuggestedName(C(0.20, s: ProcessStrength.Strong, supports: true)));
        Assert.Equal("0.08 Fast Light Ironed U1", ProcessWizard.SuggestedName(C(0.08, ProcessGoal.Fast, ProcessStrength.Light, ironing: true)));
    }

    [Fact]
    public void Strong_means_more_walls_infill_and_thick_skins()
    {
        var changes = ProcessWizard.Changes(C(0.12, s: ProcessStrength.Strong), new JsonObject()).ToDictionary(c => c.Key, c => c.Value);
        Assert.Equal("4", changes["wall_loops"]);
        Assert.Equal("30%", changes["sparse_infill_density"]);
        Assert.Equal("10", changes["top_shell_layers"]);      // 1.2 mm at 0.12
        Assert.Equal("9", changes["bottom_shell_layers"]);    // 1.0 mm at 0.12
    }

    [Fact]
    public void Quality_at_a_draft_height_slows_the_outer_wall()
    {
        var changes = ProcessWizard.Changes(C(0.28, ProcessGoal.Quality), new JsonObject()).ToDictionary(c => c.Key, c => c.Value);
        Assert.Equal("40", changes["outer_wall_speed"]);
        // Snapmaker's "0.20 Quality" has the same 200 mm/s outer wall as its Standard: best looking has to slow it itself.
        string Outer(double h, ProcessGoal g) => ProcessWizard.Changes(C(h, g), new JsonObject { ["outer_wall_speed"] = "200" }).Single(c => c.Key == "outer_wall_speed").Value;
        Assert.Equal("40", Outer(0.20, ProcessGoal.Quality));
        Assert.Equal("40", Outer(0.12, ProcessGoal.Quality));
        Assert.Equal("100", Outer(0.20, ProcessGoal.Balanced));
    }

    [Fact]
    public void Speeds_stay_under_what_the_filament_can_melt()
    {
        Assert.Equal(0.0814, ProcessWizard.LineArea(0.45, 0.20), 4);
        Assert.Equal(250, ProcessWizard.SpeedFor(250, 0, 0.75, 0.42, 0.20));   // no filament picked: as asked
        foreach (var h in ProcessWizard.Heights)
            foreach (var g in Enum.GetValues<ProcessGoal>())
                foreach (var limit in new[] { 2.5, 9.5, 18 })
                {
                    var c = C(h, g) with { Filament = "Biqu PLA Go", MaxFlow = limit };
                    var v = ProcessWizard.Changes(c, new JsonObject()).Where(x => x.Key.EndsWith("_speed")).ToDictionary(x => x.Key, x => x.Value);
                    double Flow(string line, double width) => double.Parse(v[line + "_speed"], System.Globalization.CultureInfo.InvariantCulture) * ProcessWizard.LineArea(width, h);
                    Assert.InRange(Flow("outer_wall", 0.42), 0.1, limit * 0.9 + 0.001);
                    Assert.False(double.Parse(v["outer_wall_speed"]) is > 40 and < 90, "the slicer would move it");
                    Assert.InRange(Flow("top_surface", 0.42), 0.1, limit * 0.75 + 0.001);
                    Assert.InRange(Flow("inner_wall", 0.45), 0.1, limit * 0.9 + 0.001);
                    Assert.InRange(Flow("sparse_infill", 0.45), 0.1, limit * 0.9 + 0.001);
                    Assert.InRange(Flow("internal_solid_infill", 0.42), 0.1, limit * 0.9 + 0.001);
                }
        var name = ProcessWizard.SuggestedName(C(0.20, ProcessGoal.Quality) with { Filament = "Biqu PLA Go" });
        Assert.Equal("0.20 HQ for Biqu PLA Go", name);
    }

    [Theory]
    [InlineData(35, true, 35)]
    [InlineData(60, true, 40)]
    [InlineData(70, true, 90)]
    [InlineData(70, false, 40)]
    [InlineData(100, false, 100)]
    public void Outer_walls_keep_out_of_the_resonance_band(int asked, bool topFits, int used) => Assert.Equal(used, ProcessWizard.OutsideBand(asked, topFits));

    [Fact]
    public void A_filaments_limit_counts_as_tested_only_with_a_tests_note()
    {
        var f = new JsonObject { ["filament_max_volumetric_speed"] = new JsonArray("9.5", "20") };
        Assert.Equal((9.5, false), ProcessWizard.MaxFlowOf(f));
        f["filament_notes"] = new JsonArray("filament_max_volumetric_speed: 9.5 (max flow test)");
        Assert.Equal((9.5, true), ProcessWizard.MaxFlowOf(f));
        Assert.Equal((0, false), ProcessWizard.MaxFlowOf(new JsonObject { ["filament_max_volumetric_speed"] = "nil" }));
    }

    /// <summary>Writes every height and goal as full settings, to slice them all (FORGECONTROL_WIZARD_OUT = the folder).</summary>
    [Fact]
    public void Live_every_choice_as_a_file()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_WIZARD_OUT") is not { Length: > 0 } dir) return;
        foreach (var h in ProcessWizard.Heights)
            foreach (var g in Enum.GetValues<ProcessGoal>())
                foreach (var limit in new[] { 0, 9.5 })
                {
                    var (preset, flat) = ProcessWizard.Build("x", C(h, g) with { Filament = limit > 0 ? "Biqu PLA Go" : "", MaxFlow = limit });
                    foreach (var (k, v) in preset) if (k != "inherits") flat[k] = v?.DeepClone();
                    flat.Remove("inherits");
                    File.WriteAllText(Path.Combine(dir, FormattableString.Invariant($"{h:0.00}-{g}-{limit}.json")), flat.ToJsonString());
                }
    }

    [Theory]
    [InlineData(BrimChoice.Off, "no_brim")]
    [InlineData(BrimChoice.Auto, "auto_brim")]
    [InlineData(BrimChoice.Always, "outer_only")]
    public void Brim_choices(BrimChoice b, string value) =>
        Assert.Equal(value, ProcessWizard.Changes(C(0.20, brim: b), new JsonObject()).Single(c => c.Key == "brim_type").Value);
}
