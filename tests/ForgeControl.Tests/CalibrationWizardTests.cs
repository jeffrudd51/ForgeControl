using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class CalibrationWizardTests
{
    [Fact]
    public void Own_tests_list_towers_top_first_and_save_the_picked_block()
    {
        var j = new CalibrationJob
        {
            Kind = CalibrationKind.Retraction,
            Retracts = { new RetractBand(0, 4, 0.4), new RetractBand(4, 8, 0.8), new RetractBand(8, 12, 1.2) },
        };
        var choices = CalibrationWizard.JobChoices(j);
        Assert.Equal(new[] { 2.0, 1, 0 }, choices.Select(c => c.Value));
        Assert.Contains("top", choices[0].Label);
        var r = CalibrationWizard.JobResult(j, 1)!.Value;
        Assert.Equal(("filament_retraction_length", "0.8"), (r.Key, r.Value));

        var cool = new CalibrationJob { Kind = CalibrationKind.Cooling, Fans = { new FanBand(0, 8, 50), new FanBand(8, 16, 70) } };
        var c = CalibrationWizard.JobResult(cool, 1)!.Value;
        Assert.Equal(("overhang_fan_speed", "70", "fan_max_speed", "70"), (c.Key, c.Value, c.ExtraKey, c.ExtraValue));
    }

    [Fact]
    public void Fine_flow_and_ironing_list_their_patches_and_save_the_right_setting()
    {
        var fine = new CalibrationJob { Kind = CalibrationKind.FlowFine, BaseFlow = 0.98 };
        fine.Factors.AddRange(Enumerable.Range(0, 9).Select(i => Math.Round(0.98 + 0.005 * i, 4)));
        var patches = CalibrationWizard.JobChoices(fine);
        Assert.Equal(9, patches.Count);
        Assert.StartsWith("1  (−2%", patches[0].Label);
        Assert.Contains("flow 0.98", patches[4].Label);   // patch 5 is the preset as it is
        var f = CalibrationWizard.JobResult(fine, 5)!.Value;
        Assert.Equal(("filament_flow_ratio", "0.98"), (f.Key, f.Value));

        var iron = new CalibrationJob { Kind = CalibrationKind.Ironing };
        iron.IroningFlows.AddRange(new[] { 4.0, 6, 8, 10, 12, 15, 18, 22, 26 });
        Assert.Equal(9, CalibrationWizard.JobChoices(iron).Count);
        Assert.StartsWith("9  (26% ironing flow", CalibrationWizard.JobChoices(iron)[8].Label);
        var i = CalibrationWizard.JobResult(iron, 5)!.Value;
        Assert.Equal(("filament_ironing_flow", "12%"), (i.Key, i.Value));
    }

    [Fact]
    public void Fine_flow_follows_flow_and_ironing_follows_retraction()
    {
        var steps = CalibrationWizard.Steps.ToList();
        Assert.Equal(1, steps.IndexOf(WizardStep.FlowFine) - steps.IndexOf(WizardStep.Flow));
        Assert.Equal(1, steps.IndexOf(WizardStep.Ironing) - steps.IndexOf(WizardStep.Retraction));
        Assert.False(CalibrationWizard.InSlicer(WizardStep.FlowFine));
        Assert.False(CalibrationWizard.InSlicer(WizardStep.Ironing));
        Assert.Equal(CalibrationKind.FlowFine, CalibrationWizard.KindOf(WizardStep.FlowFine));
        Assert.Equal(CalibrationKind.Ironing, CalibrationWizard.KindOf(WizardStep.Ironing));
        Assert.Equal("Fine flow", CalibrationWizard.Title(WizardStep.FlowFine));
    }

    [Fact]
    public void Max_flow_saves_ten_percent_under_where_it_went_bad()
    {
        var j = new CalibrationJob { Kind = CalibrationKind.MaxFlow, Start = 5, PerMm = 0.5, FromZ = 2, TopZ = 42, Marks = { 10, 20, 30, 40 } };
        var choices = CalibrationWizard.JobChoices(j);
        Assert.StartsWith("It never went bad", choices[0].Label);
        Assert.True(choices[1].Value > choices[^1].Value);   // from the top down
        var r = CalibrationWizard.JobResult(j, 20)!.Value;
        Assert.Equal("filament_max_volumetric_speed", r.Key);
        Assert.Equal(Calibration.SafeMaxFlow(Calibration.ValueAt(j, 20)).ToString("0.#", System.Globalization.CultureInfo.InvariantCulture), r.Value);
    }

    [Fact]
    public void First_layer_picks_are_the_sheets_looks()
    {
        var j = new CalibrationJob { Kind = CalibrationKind.ZOffset, Sheet = true, BaseZ = 0.05, ZSteps = ZLadder.Looks.Select(l => l.Change).ToList() };
        var choices = CalibrationWizard.JobChoices(j);
        Assert.Equal(ZLadder.Looks.Length, choices.Count);
        var flat = choices.FindIndex(c => c.Label.StartsWith("Smooth and flat"));
        Assert.Equal("0.05", CalibrationWizard.JobResult(j, flat)!.Value.Value);
        Assert.Equal("0.01", CalibrationWizard.JobResult(j, 1)!.Value.Value);   // gaps: 0.04 closer
    }

    [Fact]
    public void Done_steps_show_the_value_in_the_preset()
    {
        var flat = new System.Text.Json.Nodes.JsonObject
        {
            ["nozzle_temperature"] = new System.Text.Json.Nodes.JsonArray("215", "215"),
            ["filament_flow_ratio"] = new System.Text.Json.Nodes.JsonArray("0.98"),
            ["enable_pressure_advance"] = new System.Text.Json.Nodes.JsonArray("1"),
            ["pressure_advance"] = new System.Text.Json.Nodes.JsonArray("0.032"),
            ["overhang_fan_speed"] = new System.Text.Json.Nodes.JsonArray("80"),
        };
        Assert.Equal("215 °C", CalibrationWizard.ValueText(WizardStep.Temperature, flat));
        Assert.Equal("flow 0.98", CalibrationWizard.ValueText(WizardStep.Flow, flat));
        Assert.Equal("PA 0.032", CalibrationWizard.ValueText(WizardStep.PressureAdvance, flat));
        Assert.Equal("fan 80%", CalibrationWizard.ValueText(WizardStep.Cooling, flat));
        Assert.Null(CalibrationWizard.ValueText(WizardStep.Retraction, flat));
    }

    [Fact]
    public void Silk_tries_hotter_and_matte_cooler()
    {
        var basic = CalibrationWizard.TestFor(WizardStep.Temperature, "PLA", Finish.Basic, 210);
        var silk = CalibrationWizard.TestFor(WizardStep.Temperature, "PLA", Finish.Silk, 210);
        var matte = CalibrationWizard.TestFor(WizardStep.Temperature, "PLA", Finish.Matte, 210);
        Assert.Equal(new SlicerTest("temp", 220, 195, 5), basic);
        Assert.Equal(new SlicerTest("temp", 225, 200, 5), silk);
        Assert.Equal(new SlicerTest("temp", 215, 190, 5), matte);
    }

    [Fact]
    public void The_temperature_range_keeps_six_blocks_even_at_the_makers_edge()
    {
        var t = CalibrationWizard.TestFor(WizardStep.Temperature, "PLA", Finish.Basic, 210, low: 200, high: 215);
        Assert.Equal(215, t.Start);   // the maker's 215 is the top (was 215 before this change too)
        Assert.Equal(190, t.End);     // six blocks, with room below the maker's 200 to see it get worse

        // The case a silk PETG gave five blocks (the maker's top cut the tower short): now six, down to 225.
        var silk = CalibrationWizard.TestFor(WizardStep.Temperature, "PETG", Finish.Silk, 240, low: 230, high: 250);
        Assert.Equal(new SlicerTest("temp", 250, 225, 5), silk);
        Assert.Equal(6, CalibrationWizard.Values(silk).Count);
    }

    [Fact]
    public void Temperature_choices_read_bottom_to_top_hottest_first()
    {
        var choices = CalibrationWizard.Choices(new SlicerTest("temp", 220, 200, 5));
        Assert.Equal(new[] { 200.0, 205, 210, 215, 220 }, choices.Select(c => c.Value));   // top block first
        Assert.StartsWith("200 °C", choices[0].Label);
        Assert.Contains("top", choices[0].Label);
        Assert.Contains("bottom", choices[^1].Label);
    }

    [Fact]
    public void Flow_choices_add_the_blocks_number_to_the_flow_ratio()
    {
        var choices = CalibrationWizard.Choices(CalibrationWizard.TestFor(WizardStep.Flow, "PLA", Finish.Basic, 210), baseFlow: 0.98);
        Assert.Equal(11, choices.Count);
        Assert.Equal(0.93, choices[0].Value);
        Assert.Equal(0.98, choices[5].Value);
        Assert.Equal(1.03, choices[^1].Value);
        Assert.Contains("−0.05", choices[0].Label);
    }

    [Fact]
    public void Pressure_advance_range_depends_on_the_material()
    {
        Assert.Equal(0.08, CalibrationWizard.TestFor(WizardStep.PressureAdvance, "PLA", Finish.Basic, 210).End);
        Assert.Equal(0.1, CalibrationWizard.TestFor(WizardStep.PressureAdvance, "PETG", Finish.Basic, 240).End);
        Assert.Equal(0.2, CalibrationWizard.TestFor(WizardStep.PressureAdvance, "TPU", Finish.Basic, 220).End);
        Assert.Equal(11, CalibrationWizard.Values(CalibrationWizard.TestFor(WizardStep.PressureAdvance, "PLA", Finish.Basic, 210)).Count);
    }

    [Fact]
    public void The_message_names_the_presets_and_the_range_in_plain_numbers()
    {
        var m = CalibrationWizard.Message(new SlicerTest("pa_pattern", 0, 0.08, 0.008), "Garage (0.4 nozzle)", "0.20 Standard @Snapmaker U1 (0.4 nozzle)", "Sunlu PLA Silk", 1);
        Assert.Equal("calib\nmode=pa_pattern\nprinter=Garage (0.4 nozzle)\nprocess=0.20 Standard @Snapmaker U1 (0.4 nozzle)\n" +
                     "filament=Sunlu PLA Silk\nslot=1\nstart=0\nend=0.08\nstep=0.008", m);
    }

    [Fact]
    public void Results_save_the_right_settings()
    {
        var t = CalibrationWizard.Result(WizardStep.Temperature, 215, firstLayerExtra: 5);
        Assert.Equal(("nozzle_temperature", "215", "nozzle_temperature_initial_layer", "220"), (t.Key, t.Value, t.ExtraKey, t.ExtraValue));
        Assert.Equal("0.96", CalibrationWizard.Result(WizardStep.Flow, 0.96).Value);
        Assert.Equal("pressure_advance", CalibrationWizard.Result(WizardStep.PressureAdvance, 0.032).Key);
    }

    [Theory]
    [InlineData("Sunlu PLA Silk", Finish.Silk)]
    [InlineData("Eryone Metal Silk PLA", Finish.Silk)]
    [InlineData("Elegoo PLA Matte", Finish.Matte)]
    [InlineData("Sunlu PETG", Finish.Basic)]
    public void Finish_comes_from_the_name(string name, Finish want) => Assert.Equal(want, CalibrationWizard.FinishOf(name));

    [Fact]
    public void Slicer_steps_and_own_steps()
    {
        Assert.True(CalibrationWizard.InSlicer(WizardStep.Temperature));
        Assert.False(CalibrationWizard.InSlicer(WizardStep.Cooling));
        Assert.Equal(WizardStep.Temperature, CalibrationWizard.Steps[0]);
        Assert.True(CalibrationWizard.Optional(WizardStep.MaxFlow));
    }
}
