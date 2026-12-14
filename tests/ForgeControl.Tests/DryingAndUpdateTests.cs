using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Drying what's loaded, and reading MultiACE's update check.</summary>
public class DryingAndUpdateTests
{
    [Fact]
    public void Plain_pla_dries_at_50_for_4_hours()
    {
        var a = DryingGuide.Advise(new[] { "PLA", "PLA Silk", "PLA High Speed" })!;
        Assert.Equal((50, 4), (a.Temp, a.Hours));
        Assert.Null(a.LimitedBy);
        Assert.Equal(new[] { "PLA" }, a.Materials);
    }

    [Fact]
    public void Mixed_materials_take_the_coolest_temperature_and_the_longest_time()
    {
        var a = DryingGuide.Advise(new[] { "PETG Metal", "PLA", "ABS" })!;
        Assert.Equal((50, 6), (a.Temp, a.Hours));   // PLA would soften hotter; PETG/ABS want 6 h
        Assert.Equal("PLA", a.LimitedBy);
    }

    [Fact]
    public void Nothing_loaded_gives_no_advice() => Assert.Null(DryingGuide.Advise(Array.Empty<string>()));

    [Fact]
    public void Update_check_up_to_date()
    {
        var j = JsonNode.Parse("""{"ok":true,"status_lines":["current=1.97 latest=v1.97 published=2026-11-30T16:04:15Z","up_to_date"]}""");
        Assert.Equal(("1.97", "1.97", false), Trim(MultiAceApi.ParseUpdate(j)));
    }

    [Fact]
    public void Update_check_with_a_newer_release()
    {
        var j = JsonNode.Parse("""{"ok":true,"status_lines":["current=1.97 latest=v1.98 published=2026-12-05T10:00:00Z","update_available"]}""");
        Assert.Equal(("1.97", "1.98", true), Trim(MultiAceApi.ParseUpdate(j)));
    }

    [Fact]
    public void Persistent_updates_are_read_from_multiaces_debug_mode()
    {
        // As the printers answer GET /multiace/api/debug-mode (seen 2026-12-13).
        Assert.False(MultiAceApi.ParseEnabled(JsonNode.Parse("""{"enabled":false}""")));
        Assert.True(MultiAceApi.ParseEnabled(JsonNode.Parse("""{"enabled":true}""")));
        Assert.Null(MultiAceApi.ParseEnabled(JsonNode.Parse("""{"detail":"Not Found"}""")));
        Assert.Null(MultiAceApi.ParseEnabled(null));
    }

    [Fact]
    public void An_update_turns_persistent_updates_on_first_when_they_are_off()
    {
        // Off: an installed update would be wiped at the next restart, so the button turns them on first.
        Assert.Equal(ForgeControl.ViewModels.PrinterViewModel.AceUpdateStep.TurnOnPersistence,
                     ForgeControl.ViewModels.PrinterViewModel.NextAceStep(false));
        Assert.Equal(ForgeControl.ViewModels.PrinterViewModel.AceUpdateStep.Install,
                     ForgeControl.ViewModels.PrinterViewModel.NextAceStep(true));
        // An older MultiACE that doesn't say: install, as before.
        Assert.Equal(ForgeControl.ViewModels.PrinterViewModel.AceUpdateStep.Install,
                     ForgeControl.ViewModels.PrinterViewModel.NextAceStep(null));
    }

    [Fact]
    public void Multiace_says_whether_it_can_restart_the_printer()
    {
        Assert.True(MultiAceApi.ParseFlag(JsonNode.Parse("""{"firmware":true,"printer":true}"""), "printer"));
        Assert.False(MultiAceApi.ParseFlag(JsonNode.Parse("""{"firmware":true,"printer":false}"""), "printer"));
        Assert.Null(MultiAceApi.ParseFlag(JsonNode.Parse("""{"detail":"Not Found"}"""), "printer"));
    }

    [Fact]
    public void Only_a_real_restart_ends_the_wait_for_persistent_updates()
    {
        var asked = new DateTime(2026, 12, 13, 12, 0, 0);
        var now = asked.AddMinutes(3);
        // Up for a minute: it started after persistent updates were turned on.
        Assert.True(ForgeControl.ViewModels.PrinterViewModel.RestartedSince(60, now, asked));
        // Up for days: only Klipper restarted, or nothing did.
        Assert.False(ForgeControl.ViewModels.PrinterViewModel.RestartedSince(3 * 86400, now, asked));
        Assert.False(ForgeControl.ViewModels.PrinterViewModel.RestartedSince(null, now, asked));
    }

    [Fact]
    public void A_printer_multiace_cant_restart_is_switched_off_and_on()
    {
        var note = ForgeControl.ViewModels.PrinterViewModel.AceRestartNote("Codsworth", "2.00",
                       ForgeControl.ViewModels.PrinterViewModel.AceRestart.SwitchOffAndOn);
        Assert.Contains("switch it off and on", note);
        Assert.Contains("2.00", note);
        Assert.Contains("is restarting", ForgeControl.ViewModels.PrinterViewModel.AceRestartNote("Wadsworth", "2.00",
                       ForgeControl.ViewModels.PrinterViewModel.AceRestart.Restarting));
    }

    static (string?, string?, bool) Trim((string? Current, string? Latest, bool Available, string Status) r) => (r.Current, r.Latest, r.Available);
}
