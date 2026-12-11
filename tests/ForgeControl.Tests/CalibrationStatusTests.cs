using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class CalibrationStatusTests
{
    static HashSet<WizardStep> All => CalibrationWizard.Steps.Where(s => !CalibrationWizard.Optional(s)).ToHashSet();

    [Fact]
    public void Everything_done_reads_calibrated()
    {
        var s = CalibrationStatus.Summarize(new[] { (0, "Biqu PLA Go", (string?)"Biqu PLA", All, 0) }, true, true);
        Assert.True(s.AllGood);
        Assert.StartsWith("Calibrated", s.Text);
        Assert.Null(s.Head);
    }

    [Fact]
    public void A_spool_still_to_tune_comes_first_and_says_how_far()
    {
        var two = new HashSet<WizardStep> { WizardStep.Temperature, WizardStep.Flow };
        var s = CalibrationStatus.Summarize(new[]
        {
            (0, "Biqu PLA Go", (string?)"Biqu PLA", All, 0),
            (2, "Sunlu PETG", (string?)"Sunlu PETG", two, 0),
            (3, "Mystery", (string?)null, new HashSet<WizardStep>(), 0),
        }, false, true);
        Assert.False(s.AllGood);
        Assert.Equal(2, s.Head);
        Assert.Equal("To calibrate: 2 spools (T2, T3) · first layer", s.Text);
        Assert.False(s.PrinterSide);

        var one = CalibrationStatus.Summarize(new[] { (2, "Sunlu PETG", (string?)"Sunlu PETG", two, 0) }, true, true);
        Assert.Equal("To calibrate: T2 Sunlu PETG (2 of 7 tested)", one.Text);
    }

    [Fact]
    public void A_kept_value_is_not_a_test_on_the_card()
    {
        // Every step is done, but two of them were kept: with nothing printed, the card must not say calibrated.
        var s = CalibrationStatus.Summarize(new[] { (2, "Sunlu PETG", (string?)"Sunlu PETG", All, 2) }, true, true);
        Assert.False(s.AllGood);
        Assert.Equal(2, s.Head);
        Assert.Equal("To calibrate: T2 Sunlu PETG (5 of 7 tested, 2 kept)", s.Text);

        // Every step tested: nothing is left to say.
        var tested = CalibrationStatus.Summarize(new[] { (2, "Sunlu PETG", (string?)"Sunlu PETG", All, 0) }, true, true);
        Assert.True(tested.AllGood);
        Assert.StartsWith("Calibrated", tested.Text);
    }

    [Fact]
    public void Only_the_printer_left_opens_printer_mode_and_a_client_leaves_it_out()
    {
        var s = CalibrationStatus.Summarize(new[] { (0, "PLA", (string?)"PLA", All, 0) }, true, false);
        Assert.True(s.PrinterSide);
        Assert.Equal("To calibrate: toolheads", s.Text);
        Assert.True(CalibrationStatus.Summarize(new[] { (0, "PLA", (string?)"PLA", All, 0) }, null, null).AllGood);
    }

    [Fact]
    public void A_note_in_the_preset_counts_as_done()
    {
        var flat = new JsonObject { ["filament_notes"] = new JsonArray("nozzle_temperature: 215 (temperature test, on Codsworth T0)\npressure_advance: 0.032 (measured)") };
        var done = CalibrationStatus.Done("No such preset " + Guid.NewGuid(), flat);
        Assert.Contains(WizardStep.Temperature, done);
        Assert.Contains(WizardStep.PressureAdvance, done);
        Assert.DoesNotContain(WizardStep.Flow, done);
    }

    [Fact]
    public void The_overhang_fan_off_is_named_by_its_nozzle_not_a_toolhead()
    {
        // The fan setting has one entry per nozzle type the preset covers, so a row is not a T number.
        JsonObject Fan(JsonNode? v, params string[] nozzles)
        {
            var o = new JsonObject { ["enable_overhang_bridge_fan"] = v };
            if (nozzles.Length > 0) o["filament_extruder_variant"] = new JsonArray(nozzles.Select(n => (JsonNode?)JsonValue.Create(n)).ToArray());
            return o;
        }
        string[] both = ["Direct Drive Standard", "Direct Drive High Flow"];
        // Every nozzle on: nothing to refuse.
        Assert.Null(CalibrationStatus.CoolingFanOff(Fan(new JsonArray("1", "1"), both)));
        // One nozzle off: that nozzle is what the message may name.
        Assert.Equal((1, "High Flow"), CalibrationStatus.CoolingFanOff(Fan(new JsonArray("1", "0"), both))!.Value);
        Assert.Equal((0, "Standard"), CalibrationStatus.CoolingFanOff(Fan(new JsonArray("0", "1"), both))!.Value);
        // A preset that doesn't name its rows still refuses, with no name to show.
        Assert.Equal((0, ""), CalibrationStatus.CoolingFanOff(Fan(new JsonArray("0", "1")))!.Value);
        // A plain value covers every nozzle.
        Assert.Null(CalibrationStatus.CoolingFanOff(Fan("1", both)));
        Assert.Equal((0, ""), CalibrationStatus.CoolingFanOff(Fan("0", both))!.Value);
        // Nothing to read: the slicer's own default is used, which is on.
        Assert.Null(CalibrationStatus.CoolingFanOff(new JsonObject()));
        Assert.Null(CalibrationStatus.CoolingFanOff(Fan(new JsonArray())));
        // More fan rows than row names: the row without a name is still refused, and nothing is read past the names.
        Assert.Equal((1, ""), CalibrationStatus.CoolingFanOff(Fan(new JsonArray("1", "0"), ["Direct Drive Standard"]))!.Value);
    }

    [Fact]
    public void Fine_flow_counts_on_its_own_and_not_on_the_flows_note()
    {
        // Saving Flow leaves its note under the setting's key: that must not tick Fine flow, which is still to do.
        var flowNote = new JsonObject { ["filament_notes"] = new JsonArray("filament_flow_ratio: 0.98 (flow test, on Codsworth T0)") };
        var afterFlow = CalibrationStatus.Done("No such preset " + Guid.NewGuid(), flowNote);
        Assert.Contains(WizardStep.Flow, afterFlow);
        Assert.DoesNotContain(WizardStep.FlowFine, afterFlow);

        // Marking Fine flow done writes its own line: that must not tick Flow either.
        var fineNote = new JsonObject { ["filament_notes"] = new JsonArray("filament_flow_ratio (fine): 0.98 (kept the preset's value, marked done 2026-12-10)") };
        var afterFine = CalibrationStatus.Done("No such preset " + Guid.NewGuid(), fineNote);
        Assert.Contains(WizardStep.FlowFine, afterFine);
        Assert.DoesNotContain(WizardStep.Flow, afterFine);

        // A fine-flow test saved on this PC counts, though it saves the same key as Flow.
        var saved = new Dictionary<CalibrationKind, DateTime> { [CalibrationKind.FlowFine] = new(2026, 12, 10) };
        var fromJob = CalibrationStatus.Done("No such preset " + Guid.NewGuid(), new JsonObject(), saved);
        Assert.Contains(WizardStep.FlowFine, fromJob);
        Assert.DoesNotContain(WizardStep.Flow, fromJob);
    }

    [Fact]
    public void Each_step_shows_the_note_it_left()
    {
        var flat = new JsonObject
        {
            ["filament_notes"] = new JsonArray(
                "filament_flow_ratio: 0.98 (flow test, on Codsworth T0)\nfilament_flow_ratio (fine): 0.97 (fine flow, patch 5)"),
        };
        Assert.Equal("filament_flow_ratio: 0.98 (flow test, on Codsworth T0)", CalibrationStatus.NoteOf(WizardStep.Flow, flat));
        Assert.Equal("filament_flow_ratio (fine): 0.97 (fine flow, patch 5)", CalibrationStatus.NoteOf(WizardStep.FlowFine, flat));
        Assert.Null(CalibrationStatus.NoteOf(WizardStep.Ironing, flat));
    }

    [Fact]
    public void Each_step_key_is_what_its_result_saves()
    {
        Assert.Equal("pressure_advance", CalibrationStatus.KeyOf(WizardStep.PressureAdvance));
        Assert.Equal("overhang_fan_speed", CalibrationStatus.KeyOf(WizardStep.Cooling));
        Assert.Equal("filament_flow_ratio", CalibrationStatus.KeyOf(WizardStep.Flow));
        Assert.Equal("filament_flow_ratio", CalibrationStatus.KeyOf(WizardStep.FlowFine));
        Assert.Equal("filament_ironing_flow", CalibrationStatus.KeyOf(WizardStep.Ironing));
        // Fine flow writes its own note line, so its note is not taken for Flow's (and the other way round).
        Assert.Equal("filament_flow_ratio (fine)", CalibrationStatus.NoteKeyOf(WizardStep.FlowFine));
        Assert.Equal("filament_flow_ratio", CalibrationStatus.NoteKeyOf(WizardStep.Flow));
        Assert.Equal("filament_ironing_flow", CalibrationStatus.NoteKeyOf(WizardStep.Ironing));
    }
}
