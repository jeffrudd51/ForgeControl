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
    public void Only_a_real_restart_ends_the_wait_after_a_firmware_update()
    {
        var asked = new DateTime(2026, 12, 13, 12, 0, 0);
        var now = asked.AddMinutes(3);
        // Up for a minute: it started after the firmware was installed.
        Assert.True(ForgeControl.ViewModels.PrinterViewModel.RestartedSince(60, now, asked));
        // Up for days: only Klipper restarted, or nothing did.
        Assert.False(ForgeControl.ViewModels.PrinterViewModel.RestartedSince(3 * 86400, now, asked));
        Assert.False(ForgeControl.ViewModels.PrinterViewModel.RestartedSince(null, now, asked));
    }

    [Fact]
    public void The_firmware_pages_last_line_says_how_the_update_went()
    {
        // The Firmware Config page reads the printer's last line the same way.
        Assert.Equal(FirmwareConfigApi.Outcome.Installed,
                     FirmwareConfigApi.Read(new[] { "Downloading...", "Verifying...", "SUCCESS: Upgrade complete, rebooting", "" }));
        Assert.Equal(FirmwareConfigApi.Outcome.Failed, FirmwareConfigApi.Read(new[] { "Downloading...", "ERROR: bad checksum" }));
        // Cut off mid-way (the printer restarted, or the link dropped): not known, so the card waits for it to come back.
        Assert.Equal(FirmwareConfigApi.Outcome.Unknown, FirmwareConfigApi.Read(new[] { "Downloading..." }));
        Assert.Equal(FirmwareConfigApi.Outcome.Unknown, FirmwareConfigApi.Read(Array.Empty<string>()));
    }

    [Fact]
    public void Only_a_web_link_is_sent_to_the_printer()
    {
        Assert.True(FirmwareConfigApi.IsLink(" https://example.com/download/2803/?tmstv=1 "));
        Assert.True(FirmwareConfigApi.IsLink("http://example.com/fw.bin"));
        Assert.False(FirmwareConfigApi.IsLink("ftp://example.com/fw.bin"));
        Assert.False(FirmwareConfigApi.IsLink(@"C:\fw.bin"));
        Assert.False(FirmwareConfigApi.IsLink(""));
        Assert.False(FirmwareConfigApi.IsLink(null));
    }

    static (string?, string?, bool) Trim((string? Current, string? Latest, bool Available, string Status) r) => (r.Current, r.Latest, r.Available);
}
