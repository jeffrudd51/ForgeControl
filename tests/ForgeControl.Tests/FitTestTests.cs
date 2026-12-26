using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The fit and bridge test: caliper readings become the slicer's corrections, and land in the right presets.</summary>
public class FitTestTests
{
    static readonly BridgeTry Stock = new(1, 50);

    [Fact]
    public void A_perfect_block_changes_nothing()
    {
        var r = FitTest.Work(new(30, 30, 8, 12, 30), Stock);
        Assert.Equal(new FitResult(0, 0, 0, 1, 50), r);
        Assert.Equal(0, FitTest.Work(new(30.03, 30.02, 7.98, 11.98, 30.04), Stock).Hole);   // less than calipers can tell
    }

    [Fact]
    public void Every_correction_is_half_the_error_and_the_right_way()
    {
        // Holes 0.2 too small, the outside 0.1 too big, and a lip of 0.12 a side at the bottom.
        var r = FitTest.Work(new(30.1, 30.1, 7.8, 11.8, 30.34), new(0.9, 35));
        Assert.Equal(0.10, r.Hole);          // plus makes holes bigger
        Assert.Equal(-0.05, r.Outside);      // minus makes the outside smaller
        Assert.Equal(0.12, r.FirstLayer);
        Assert.Equal((0.9, 35), (r.BridgeFlow, r.BridgeSpeed));
        Assert.Contains("Holes 0.20 mm wider, outsides 0.10 mm smaller", r.Shown);
        Assert.Contains("90% flow", r.Shown);
    }

    [Theory]
    [InlineData(30, 30, 8, 12, 30, null)]
    [InlineData(33, 30, 8, 12, 30, "Left to right")]
    [InlineData(1.18, 30, 8, 12, 30, "inches")]
    [InlineData(30, 30.4, 8, 12, 30, "two sides")]
    [InlineData(30, 30, 7.4, 12, 30, "One hole")]
    [InlineData(30, 30, 12, 8, 30, "small hole")]
    [InlineData(30.2, 30.2, 8, 12, 30, "bottom edge")]
    public void A_slip_of_the_calipers_is_caught(double w, double d, double s, double l, double b, string? says)
    {
        var p = FitTest.Problem(new(w, d, s, l, b));
        if (says == null) Assert.Null(p); else Assert.Contains(says, p);
    }

    [Theory]
    [InlineData("7,85", 7.85)]
    [InlineData(" 7.85 mm", 7.85)]
    [InlineData("", null)]
    [InlineData("-3", null)]
    [InlineData("abc", null)]
    public void Readings_are_read_as_typed(string text, double? value) => Assert.Equal(value, FitTest.Parse(text));

    [Fact]
    public void The_filaments_note_gives_the_numbers_back()
    {
        var r = new FitResult(0.1, -0.05, 0.12, 0.9, 35);
        var f = new JsonObject { ["filament_notes"] = new JsonArray("pressure_advance: 0.02 (test)\n" + FitTest.Note(r, "fit test, on A T0")) };
        Assert.Equal(r, FitTest.Of(f));
        Assert.Contains(WizardStep.Fit, CalibrationStatus.Done("x", f, new()));
        Assert.Null(FitTest.Of(new JsonObject()));
        Assert.Null(FitTest.Of(null));
    }

    [Fact]
    public void A_profile_takes_the_numbers_and_remembers_the_filament()
    {
        var variants = new JsonArray("Direct Drive Standard", "Direct Drive High Flow");
        var flat = new JsonObject { ["print_extruder_variant"] = variants, ["bridge_speed"] = "50", ["notes"] = "mine" };
        var preset = new JsonObject { ["name"] = "0.20 Quality", ["wall_loops"] = "3" };
        FitTest.Apply(preset, flat, new(0.1, -0.05, 0.12, 0.9, 35), "Biqu PLA Go");
        Assert.Equal("0.1", preset["xy_hole_compensation"]!.ToString());
        Assert.Equal("-0.05", preset["xy_contour_compensation"]!.ToString());
        Assert.Equal("0.12", preset["elefant_foot_compensation"]!.ToString());
        Assert.Equal("0.9", preset["bridge_flow"]!.ToString());
        Assert.Equal(new[] { "35", "35" }, preset["bridge_speed"]!.AsArray().Select(v => v!.ToString()));
        Assert.Equal("3", preset["wall_loops"]!.ToString());
        Assert.StartsWith("mine\n", preset["notes"]!.ToString());
        Assert.Equal("Biqu PLA Go", FitTest.MeasuredWith(preset));
        // Again with another: the old note goes, the person's own stays.
        FitTest.Apply(preset, preset, new(0, 0, 0, 1, 50), "Sunlu PETG");
        Assert.Equal("Sunlu PETG", FitTest.MeasuredWith(preset));
        Assert.Equal(2, preset["notes"]!.ToString().Split('\n').Length);
    }

    [Fact]
    public void It_is_an_optional_step_after_the_others()
    {
        Assert.Equal(WizardStep.Fit, CalibrationWizard.Steps[^1]);
        Assert.True(CalibrationWizard.Optional(WizardStep.Fit));
        Assert.Equal(9, CalibrationWizard.JobChoices(new CalibrationJob { Kind = CalibrationKind.Fit, Bridges = FitTest.Bridges.ToList() }).Count);
        Assert.Equal(Stock, FitTest.Bridges[^1]);
    }

    /// <summary>
    /// Makes and slices the real test (FORGECONTROL_FIT_OUT = a folder; FORGECONTROL_SLICER_EXE and _DATADIR as usual), then
    /// saves a result into the copied data folder's presets.
    /// </summary>
    [Fact]
    public async Task Live_the_test_slices_and_saves()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_FIT_OUT") is not { Length: > 0 } dir) return;
        Assert.DoesNotContain(@"AppData\Roaming\ForgeControl", SlicerProfiles.AppData);   // a copy, never the real profiles
        var machine = SlicerProfiles.MachineProfiles().First().Name;
        foreach (var head in new[] { 0, 2 })
        {
            var job = await Calibration.PrepareAsync(CalibrationKind.Fit, "Test", machine, head, 4, "spool", "Biqu PLA Go", null, null, null, default);
            File.Copy(job.Gcode, Path.Combine(dir, $"fit-T{head}.gcode"), true);
            if (head == 0) continue;
            var profiles = FitTest.Profiles("Biqu PLA Go");
            Assert.NotEmpty(profiles);
            Calibration.SaveFit(job, new(0.1, -0.05, 0.12, 0.9, 35), profiles.Select(p => p.Name));
            foreach (var p in profiles)
            {
                var flat = SlicerProfiles.Flatten("process", p.Name);
                Assert.Equal("0.1", flat["xy_hole_compensation"]!.ToString());
                Assert.Equal("Biqu PLA Go", FitTest.MeasuredWith(flat));
                File.WriteAllText(Path.Combine(dir, p.Name + ".json"), flat.ToJsonString());
            }
            Assert.Equal(0.1, ProcessWizard.FitOf("Biqu PLA Go")!.Hole);
            Assert.All(FitTest.Profiles("Sunlu PETG"), p => Assert.False(p.Take));
            Assert.All(FitTest.Profiles("Anycubic PLA"), p => Assert.True(p.Take));
        }
    }
}
