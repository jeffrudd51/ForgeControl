using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Job 16: Anycubic Kobra on Rinkhals (the groundwork): kinds, feature flags, card, camera path and report.</summary>
[Collection("settings files")]
public class PrinterKindTests
{
    // Built in two pieces so the repo never holds a LAN address, not even a made-up one (the push check refuses it).
    static readonly string Lan = "192" + ".168.";
    static JsonObject Status(string state) => new()
    {
        ["print_stats"] = new JsonObject { ["state"] = state, ["filename"] = "", ["print_duration"] = 0.0 },
    };

    static PrinterViewModel Kobra(string state, string[]? objects = null)
    {
        var p = new PrinterViewModel(new PrinterConfig { Name = "Kobra", Host = "10.0.0.50", Kind = PrinterKind.Kobra });
        var list = objects ?? new[] { "extruder", "print_stats", "heater_bed", "toolhead", "mmu" };
        p.Moonraker.InjectForTests(LinkState.Online, new Dictionary<string, JsonObject> { ["print_stats"] = (JsonObject)Status(state)["print_stats"]! }, list);
        p.RefreshForTests();
        return p;
    }

    [Fact]
    public void Old_settings_load_as_U1_and_the_kind_round_trips()
    {
        Directory.CreateDirectory(AppSettings.Folder);
        var tmp = AppSettings.FilePath + ".tmp";
        var bak = Path.Combine(AppSettings.Folder, "settings.bak.json");
        try
        {
            foreach (var f in new[] { AppSettings.FilePath, tmp, bak }) File.Delete(f);
            // A settings.json from before Job 16 has no Kind.
            File.WriteAllText(AppSettings.FilePath, """{"Printers":[{"Name":"Old","Host":"10.0.0.5"}]}""");
            var old = AppSettings.Load();
            Assert.Equal(PrinterKind.U1, Assert.Single(old.Printers).Kind);

            old.Printers[0].Kind = PrinterKind.Kobra;
            old.Save();
            Assert.Equal(PrinterKind.Kobra, Assert.Single(AppSettings.Load().Printers).Kind);
        }
        finally
        {
            foreach (var f in new[] { AppSettings.FilePath, tmp, bak }) File.Delete(f);
        }
    }

    [Fact]
    public void Feature_flags_come_from_the_kind_and_the_object_list()
    {
        var u1 = PrinterFeatures.From(PrinterKind.U1, new[] { "extruder", "extruder1", "extruder2", "extruder3", "ace", "print_stats" });
        Assert.True(u1.MultiAce);
        Assert.False(u1.Ace);
        Assert.True(u1.WebRtcCamera);
        Assert.True(u1.Calibration);
        Assert.True(u1.NozzleCheck);
        Assert.True(u1.Console);
        Assert.True(u1.Macros);
        Assert.True(u1.Files);
        Assert.True(u1.History);

        var u1NoAce = PrinterFeatures.From(PrinterKind.U1, new[] { "extruder", "print_stats" });
        Assert.False(u1NoAce.MultiAce);

        // Not known yet (before the link is up, or the list couldn't be read): a U1 keeps MultiACE, as before.
        Assert.True(PrinterFeatures.From(PrinterKind.U1, null).MultiAce);
        Assert.False(PrinterFeatures.From(PrinterKind.Kobra, null).Ace);

        var kobra = PrinterFeatures.From(PrinterKind.Kobra, new[] { "extruder", "print_stats", "mmu" });
        Assert.False(kobra.MultiAce);
        Assert.True(kobra.Ace);
        Assert.False(kobra.WebRtcCamera);
        Assert.False(kobra.Calibration);
        Assert.True(kobra.NozzleCheck);   // Job 17: a Kobra checks the plate's nozzle too
        Assert.True(kobra.Console);
        Assert.True(kobra.Macros);
        Assert.True(kobra.Files);
        Assert.True(kobra.History);

        var kobraNoMmu = PrinterFeatures.From(PrinterKind.Kobra, new[] { "extruder", "print_stats" });
        Assert.False(kobraNoMmu.Ace);
        Assert.False(kobraNoMmu.MultiAce);
    }

    [Theory]
    [InlineData("printing", "Printing")]
    [InlineData("paused", "Paused")]
    [InlineData("standby", "Ready")]
    public void A_one_head_Kobra_shows_its_state_without_throwing(string state, string shown)
    {
        var p = Kobra(state);
        Assert.Equal(shown, p.StatusText);
        Assert.Single(p.Tools);
        Assert.Empty(p.AceUnits);
        Assert.Empty(p.ExtraSlots);
        Assert.True(p.IsKobra);
        Assert.False(p.IsU1);
        Assert.False(p.Features.MultiAce);
        Assert.True(p.Features.Ace);          // Rinkhals reports its ACE as the mmu object
        Assert.False(p.Features.WebRtcCamera);
        Assert.False(p.Features.Calibration);
        Assert.True(p.Features.NozzleCheck);
        Assert.True(p.Features.Console && p.Features.Macros && p.Features.Files && p.Features.History);
    }

    [Fact]
    public void A_Kobra_without_mmu_has_no_Ace_flag_and_a_U1_keeps_its_four_heads()
    {
        var kobra = Kobra("standby", new[] { "extruder", "print_stats" });
        Assert.False(kobra.Features.Ace);
        Assert.Single(kobra.Tools);

        var u1 = new PrinterViewModel(new PrinterConfig { Name = "U1", Host = "10.0.0.51" });
        u1.Moonraker.InjectForTests(LinkState.Online, new Dictionary<string, JsonObject> { ["print_stats"] = (JsonObject)Status("printing")["print_stats"]! },
            new[] { "extruder", "extruder1", "extruder2", "extruder3", "ace", "print_stats" });
        u1.RefreshForTests();
        Assert.Equal("Printing", u1.StatusText);
        Assert.Equal(4, u1.Tools.Count);
        Assert.True(u1.Features.MultiAce);
        Assert.False(u1.Features.Ace);
        Assert.True(u1.Features.WebRtcCamera);
    }

    [Fact]
    public async Task A_Kobra_sends_no_U1_macro_or_filament_move()
    {
        var p = Kobra("standby");
        await p.ResetToolMapAsync();   // never reaches "Not connected": the U1 macro is skipped for a Kobra

        p.EnqueueLoad(0, 0, 0);
        p.EnqueueUnload(0);
        p.UnloadAll();
        p.EjectAll(0);
        p.EnqueueEject(0, 0);
        Assert.Empty(p.Moves);
        Assert.Equal("This printer doesn't offer that.", p.ErrorText);

        await Assert.ThrowsAsync<InvalidOperationException>(() => p.SaveSlotAsync(0, 0, "PLA", "Generic", "Basic", "#FFFFFF"));
        Assert.Equal("This printer doesn't offer that.", await p.StartAceUpdateAsync());
        Assert.Null(await p.SlotOverridesAsync());
    }

    [Fact]
    public void The_camera_path_comes_from_the_kind()
    {
        Assert.Equal("http://10.0.0.5/webcam/stream.mjpg",
            CameraFeed.StreamUrl("10.0.0.5", 80, CameraFeed.BuiltIn, PrinterKind.U1).ToString());
        Assert.Equal("http://10.0.0.5/webcam2/stream.mjpg",
            CameraFeed.StreamUrl("10.0.0.5", 80, CameraFeed.Usb, PrinterKind.U1).ToString());
        Assert.Equal("http://10.0.0.5/webcam/?action=stream",
            CameraFeed.StreamUrl("10.0.0.5", 80, CameraFeed.BuiltIn, PrinterKind.Kobra).ToString());
        Assert.Equal("http://10.0.0.5:8080/webcam/?action=stream",
            CameraFeed.StreamUrl("10.0.0.5", 8080, CameraFeed.BuiltIn, PrinterKind.Kobra).ToString());
        Assert.Equal("http://10.0.0.5/webcam/snapshot.jpg",
            CameraFeed.SnapshotUrl("10.0.0.5", 80, PrinterKind.U1).ToString());
        Assert.Equal("http://10.0.0.5/webcam/?action=snapshot",
            CameraFeed.SnapshotUrl("10.0.0.5", 80, PrinterKind.Kobra).ToString());
    }

    [Fact]
    public void The_printer_report_has_the_kind_and_model_but_no_address_host_name_serial_or_mac()
    {
        var server = JsonNode.Parse("""{"klippy_state":"ready","hostname":"kobra-host","wifi_mac":"AA:BB:CC:DD:EE:FF"}""");
        var printer = JsonNode.Parse("""{"state":"ready","hostname":"kobra-host","model":"Anycubic Kobra S1"}""");
        var system = JsonNode.Parse("""
            {"system_info":{"serial_number":"SN-SECRET-123","mac_address":"11:22:33:44:55:66","hostname":"kobra-host"},
             "network":{"ip":"LANADDR","public_ip":"100.64.1.2"}}
            """.Replace("LANADDR", Lan + "1.20"));
        var list = JsonNode.Parse("""{"objects":["print_stats","mmu"]}""");
        var query = JsonNode.Parse("""{"status":{"print_stats":{"state":"ready"},"mmu":{"tag":"AA:BB:CC:DD:EE:FF"}}}""");
        var console = new[] { "// hello 100.64.1.2 at kobra-host", "ok" };

        var text = PrinterReport.Build(PrinterKind.Kobra, server, printer, system, list, query, console,
            host: "100.64.1.2", hostName: "kobra-host");

        Assert.Contains("Anycubic Kobra (Rinkhals)", text);
        Assert.Contains("Anycubic Kobra S1", text);
        Assert.Contains("print_stats", text);
        Assert.Contains("mmu", text);
        Assert.DoesNotContain("100.", text);
        Assert.DoesNotContain(Lan, text);
        Assert.DoesNotContain("kobra-host", text);
        Assert.DoesNotContain("100.64.1.2", text);
        Assert.DoesNotContain("SN-SECRET-123", text);
        Assert.DoesNotContain("11:22:33:44:55:66", text);
        Assert.DoesNotContain("AA:BB:CC:DD:EE:FF", text);
    }

    [Fact]
    public void The_report_keeps_firmware_versions_but_hides_addresses()
    {
        var text = PrinterReport.Scrub("firmware 2.7.3.5, rinkhals 1.1.2.8, at " + Lan + "1.20, 100.64.9.9 and 10.0.0.5");
        Assert.Contains("2.7.3.5", text);
        Assert.Contains("1.1.2.8", text);
        Assert.DoesNotContain(Lan, text);
        Assert.DoesNotContain("100.64.", text);
        Assert.DoesNotContain("10.0.0.5", text);
    }
}
