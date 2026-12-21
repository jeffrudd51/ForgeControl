using System.IO;
using System.Text.Json;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>U1 print options (Job 21): the line for every mix, remembering per printer, when it is sent, the printer's own preferences.</summary>
public class PrintOptionsTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fc-printopts-" + Guid.NewGuid().ToString("N")[..8]);
    public PrintOptionsTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void The_line_has_only_the_chosen_settings_for_every_mix()
    {
        foreach (var bed in Enum.GetValues<OptionChoice>())
        foreach (var flow in Enum.GetValues<OptionChoice>())
        foreach (var lapse in Enum.GetValues<OptionChoice>())
        {
            var prefs = new PrintOptionPrefs { BedLevel = bed, FlowCalibrate = flow, TimeLapse = lapse };
            var parts = new List<string>();
            if (bed != OptionChoice.AsPrinter) parts.Add($"BED_LEVEL={(bed == OptionChoice.On ? 1 : 0)}");
            if (flow != OptionChoice.AsPrinter) parts.Add($"FLOW_CALIBRATE={(flow == OptionChoice.On ? 1 : 0)}");
            if (lapse != OptionChoice.AsPrinter) parts.Add($"TIME_LAPSE_CAMERA={(lapse == OptionChoice.On ? 1 : 0)}");
            var expected = parts.Count == 0 ? "" : "SET_PRINT_PREFERENCES " + string.Join(" ", parts);
            Assert.Equal(expected, PrintOptions.OptionsLine(prefs));
        }
        Assert.Equal("", PrintOptions.OptionsLine(null));
    }

    [Fact]
    public void The_folded_line_says_what_is_chosen()
    {
        Assert.Equal("All as the printer is set", PrintOptions.Describe(new PrintOptionPrefs()));
        Assert.Equal("Time-lapse on, the rest as the printer is set",
            PrintOptions.Describe(new PrintOptionPrefs { TimeLapse = OptionChoice.On }));
        Assert.Equal("Bed levelling off, flow calibration on, the rest as the printer is set",
            PrintOptions.Describe(new PrintOptionPrefs { BedLevel = OptionChoice.Off, FlowCalibrate = OptionChoice.On }));
        Assert.Equal("Bed levelling on, flow calibration off, time-lapse on",
            PrintOptions.Describe(new PrintOptionPrefs { BedLevel = OptionChoice.On, FlowCalibrate = OptionChoice.Off, TimeLapse = OptionChoice.On }));
    }

    [Fact]
    public void Print_options_are_remembered_per_printer_and_survive_a_saved_file()
    {
        var s = new AppSettings();
        Assert.Equal(OptionChoice.AsPrinter, PrintOptions.For(s, "Forge One").TimeLapse);
        PrintOptions.Save(s, "Forge One", new PrintOptionPrefs { BedLevel = OptionChoice.On, TimeLapse = OptionChoice.Off }, save: false);
        Assert.Equal("SET_PRINT_PREFERENCES BED_LEVEL=1 TIME_LAPSE_CAMERA=0", PrintOptions.OptionsLine(PrintOptions.For(s, "Forge One")));
        Assert.Equal("", PrintOptions.OptionsLine(PrintOptions.For(s, "Forge Two")));   // another printer keeps its own
        // settings.json is plain JSON: the picks come back with it.
        var back = JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(s))!;
        var prefs = PrintOptions.For(back, "Forge One");
        Assert.Equal((OptionChoice.On, OptionChoice.AsPrinter, OptionChoice.Off), (prefs.BedLevel, prefs.FlowCalibrate, prefs.TimeLapse));
        Assert.Equal(OptionChoice.AsPrinter, PrintOptions.For(back, "Forge Two").BedLevel);
        // A pick sent by a client comes back as the same choice; an unknown number means As the printer is set.
        Assert.Equal(new PrintOptionPick(1, 0, 2), PrintOptions.PickOf(prefs));
        var fromPick = PrintOptions.FromPick(new PrintOptionPick(9, 2, 1))!;
        Assert.Equal((OptionChoice.AsPrinter, OptionChoice.Off, OptionChoice.On), (fromPick.BedLevel, fromPick.FlowCalibrate, fromPick.TimeLapse));
        Assert.Null(PrintOptions.FromPick(null));
    }

    [Fact]
    public async Task The_options_go_once_before_the_start_and_are_skipped_for_kobras_calibration_and_busy_printers()
    {
        var calls = new List<string>();
        Task Send(string line) { calls.Add("send " + line); return Task.CompletedTask; }
        Task Start() { calls.Add("start"); return Task.CompletedTask; }
        var lapse = new PrintOptionPrefs { TimeLapse = OptionChoice.On };

        await PrintOptions.BeforeStartAsync(false, "standby", false, lapse, Send, Start);
        Assert.Equal(new[] { "send SET_PRINT_PREFERENCES TIME_LAPSE_CAMERA=1", "start" }, calls);   // once, before the start

        calls.Clear();
        await PrintOptions.BeforeStartAsync(false, "standby", false, new PrintOptionPrefs(), Send, Start);
        Assert.Equal(new[] { "start" }, calls);                                                   // all-default: nothing sent

        foreach (var (kobra, state, calibration) in new[] { (true, "standby", false), (false, "standby", true), (false, "printing", false), (false, "paused", false) })
        {
            calls.Clear();
            await PrintOptions.BeforeStartAsync(kobra, state, calibration, lapse, Send, Start);
            Assert.Equal(new[] { "start" }, calls);                                               // no line, still starts
        }
    }

    [Fact]
    public async Task A_refused_options_line_stops_the_print()
    {
        var started = false;
        var refused = await Assert.ThrowsAsync<MoonrakerException>(() => PrintOptions.BeforeStartAsync(false, "standby", false,
            new PrintOptionPrefs { BedLevel = OptionChoice.On },
            _ => Task.FromException(new MoonrakerException("Unknown command: BED_LEVEL")), () => { started = true; return Task.CompletedTask; }));
        Assert.Contains("BED_LEVEL", refused.Message);
        Assert.False(started);        // printer.print.start never ran
    }

    [Fact]
    public void Flow_calibration_is_not_offered_or_sent_when_the_gcode_has_none()
    {
        var with = Path.Combine(_dir, "with-flow.gcode");
        File.WriteAllText(with, "G28\n{if is_extruder_used[0]}SM_PRINT_FLOW_CALIBRATE EXTRUDER=0{endif}\nG1 X1\n");
        var without = Path.Combine(_dir, "without-flow.gcode");
        File.WriteAllText(without, "G28\nSM_PRINT_AUTO_FEED EXTRUDER=0\nG1 X1\n");
        Assert.True(PrintOptions.HasFlowCalibrate(with));
        Assert.False(PrintOptions.HasFlowCalibrate(without));
        Assert.True(PrintOptions.HasFlowCalibrate(null));                     // unknown file: can't rule it out

        var pick = new PrintOptionPrefs { BedLevel = OptionChoice.On, FlowCalibrate = OptionChoice.On, TimeLapse = OptionChoice.Off };
        Assert.Equal("SET_PRINT_PREFERENCES BED_LEVEL=1 FLOW_CALIBRATE=1 TIME_LAPSE_CAMERA=0", PrintOptions.OptionsLine(PrintOptions.ForFile(pick, with)));
        Assert.Equal("SET_PRINT_PREFERENCES BED_LEVEL=1 TIME_LAPSE_CAMERA=0", PrintOptions.OptionsLine(PrintOptions.ForFile(pick, without)));
    }

    [Fact]
    public void Printer_preferences_leave_out_the_spool_change_with_MultiACE()
    {
        var withoutMultiAce = PrintOptions.PrefsFor(hasMultiAce: false);
        Assert.Equal(new[] { "END_LED_TURN_OFF", "FILAMENT_ENTANGLE_DETECT", "AUTO_REPLENISH_FILAMENT", "REPLENISH_IGNORE_COLOR" },
            withoutMultiAce.Select(p => p.Param));
        Assert.Equal(new[] { "END_LED_TURN_OFF", "FILAMENT_ENTANGLE_DETECT" }, PrintOptions.PrefsFor(hasMultiAce: true).Select(p => p.Param));
        Assert.Equal("SET_PRINT_PREFERENCES END_LED_TURN_OFF=1", PrintOptions.PreferenceLine("END_LED_TURN_OFF", true));
        Assert.Equal("SET_PRINT_PREFERENCES FILAMENT_ENTANGLE_DETECT=0", PrintOptions.PreferenceLine("FILAMENT_ENTANGLE_DETECT", false));
        Assert.Equal("SET_PRINT_PREFERENCES AUTO_REPLENISH_FILAMENT=1", PrintOptions.PreferenceLine("AUTO_REPLENISH_FILAMENT", true));
        Assert.Equal("SET_PRINT_PREFERENCES REPLENISH_IGNORE_COLOR=0", PrintOptions.PreferenceLine("REPLENISH_IGNORE_COLOR", false));
    }
}
