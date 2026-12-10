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
        Assert.Equal("60", changes["outer_wall_speed"]);
        Assert.DoesNotContain(ProcessWizard.Changes(C(0.12, ProcessGoal.Quality), new JsonObject()), c => c.Key == "outer_wall_speed");   // its HQ base does that
    }

    [Theory]
    [InlineData(BrimChoice.Off, "no_brim")]
    [InlineData(BrimChoice.Auto, "auto_brim")]
    [InlineData(BrimChoice.Always, "outer_only")]
    public void Brim_choices(BrimChoice b, string value) =>
        Assert.Equal(value, ProcessWizard.Changes(C(0.20, brim: b), new JsonObject()).Single(c => c.Key == "brim_type").Value);
}
