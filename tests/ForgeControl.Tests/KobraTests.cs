using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Job 17: the Kobra's ACE slots, nozzle, error and filament check, from the friend's recorded S1 files.</summary>
[Collection("settings files")]
public class KobraTests
{
    static string DataFile(string name) => Path.Combine(AppContext.BaseDirectory, "Data", "kobra-s1", name);

    static JsonNode Recorded(string name) => JsonNode.Parse(File.ReadAllText(DataFile(name)).TrimStart('\uFEFF'))!;

    static void SetGate(JsonObject status, int gate)
    {
        var mmu = (JsonObject)status["mmu"]!;
        var map = (JsonArray)mmu["ttg_map"]!;
        map[0] = JsonValue.Create(gate);
    }

    /// <summary>The recorded S1 state (all seven objects of the query file), with optional changes.</summary>
    static PrinterViewModel FromRecorded(Action<JsonObject>? editStatus = null)
    {
        var status = (JsonObject)Recorded("4-printer_objects_query.txt")["result"]!["status"]!.DeepClone()!;
        editStatus?.Invoke(status);
        var objects = Recorded("3-printer_objects_list.txt")["result"]!["objects"]!.AsArray().Select(o => o!.ToString()).ToList();
        var device = Recorded("2-printer_info.txt")["result"]!["device_type"]!.ToString();
        var state = new Dictionary<string, JsonObject>();
        foreach (var (name, value) in status)
            if (value is JsonObject obj) state[name] = (JsonObject)obj.DeepClone();
        var p = new PrinterViewModel(new PrinterConfig { Name = "S1", Host = "10.0.0.50", Kind = PrinterKind.Kobra });
        p.Moonraker.InjectForTests(LinkState.Online, state, objects, device);
        p.RefreshForTests();
        return p;
    }

    [Fact]
    public void The_recorded_S1_has_Ace_and_eight_read_only_slots_in_two_units()
    {
        var p = FromRecorded();
        Assert.True(p.Features.Ace);
        Assert.False(p.Features.MultiAce);
        Assert.False(p.Features.Calibration);
        Assert.True(p.Features.NozzleCheck);
        Assert.Null(p.Ace);                       // no MultiACE object: never the U1's slot code
        Assert.NotNull(p.Mmu);
        Assert.Equal(8, p.Mmu!.NumGates);
        Assert.Equal(2, p.AceUnits.Count);
        Assert.All(p.AceUnits, u => Assert.Equal(4, u.Slots.Count));
        Assert.Equal("ACE 1", p.AceUnits[0].TempText);
        Assert.Equal("ACE 2", p.AceUnits[1].TempText);

        // Gate 0 is empty, even though the recorded object still lists a material and colour for it.
        var g0 = p.AceUnits[0].Slots[0];
        Assert.True(g0.IsEmpty);
        Assert.Equal("Empty", g0.Material);
        Assert.Null(g0.ColorBrush);

        // Gate 1 (ACE 1 slot 2): Anycubic Highspeed PLA, colour 658946 (alpha dropped).
        var g1 = p.AceUnits[0].Slots[1];
        Assert.False(g1.IsEmpty);
        Assert.False(g1.Unknown);
        Assert.Equal("Anycubic Highspeed PLA", g1.Material);
        Assert.Equal("Anycubic", g1.Detail);
        Assert.Equal("PLA", g1.Type);
        Assert.Equal(Color.FromRgb(0x65, 0x89, 0x46), Assert.IsType<SolidColorBrush>(g1.ColorBrush).Color);

        // Gate 3 (ACE 1 slot 4): PLA Silk, colour 009CBD.
        var g3 = p.AceUnits[0].Slots[3];
        Assert.Equal("PLA Silk", g3.Material);
        Assert.Equal("PLA", g3.Type);
        Assert.Equal("Silk", g3.Subtype);
        Assert.Equal(Color.FromRgb(0x00, 0x9C, 0xBD), Assert.IsType<SolidColorBrush>(g3.ColorBrush).Color);

        // Gate 7 (ACE 2 slot 4): PETG, colour 212721.
        var g7 = p.AceUnits[1].Slots[3];
        Assert.Equal("PETG", g7.Material);
        Assert.Equal("PETG", g7.Type);
        Assert.Equal(Color.FromRgb(0x21, 0x27, 0x21), Assert.IsType<SolidColorBrush>(g7.ColorBrush).Color);

        // T0 points at gate 0; the other seven gates are listed read-only.
        Assert.Equal("T0 → ACE 1 slot 1", p.Mmu.TtgText(0));
        Assert.Equal("T0 → ACE 1 slot 1", p.AceUnits[0].TtgText);
        Assert.Equal("", p.AceUnits[1].TtgText);
        Assert.Same(g0, p.Tools[0].Slot);
        Assert.Equal("ACE 1 · slot 1", p.Tools[0].SlotLabel);
        Assert.Equal("T0 → ACE 1 slot 1", g0.FeedsText);
        Assert.Equal(7, p.ExtraSlots.Count);
        Assert.True(p.HasExtraSlots);
        Assert.DoesNotContain(g0, p.ExtraSlots);
        Assert.Contains("ACE 2 · slot 4", p.ExtraSlots.Select(s => s.Label));
    }

    [Fact]
    public void A_gate_status_other_than_0_or_1_is_unknown()
    {
        var p = FromRecorded(s => ((JsonArray)((JsonObject)s["mmu"]!)["gate_status"]!)[1] = JsonValue.Create(2));
        var g1 = p.AceUnits[0].Slots[1];
        Assert.False(g1.IsEmpty);
        Assert.True(g1.Unknown);
        Assert.Contains("Unknown", g1.Material);
        Assert.Null(g1.ColorBrush);
        Assert.True(p.Mmu!.Gates[1].UnknownStatus);
    }

    [Fact]
    public void The_recorded_S1_nozzle_is_0_4_hardened_steel_and_never_High_Flow()
    {
        var p = FromRecorded();
        Assert.Single(p.Tools);
        var nozzle = Assert.IsType<Nozzle>(p.Tools[0].Nozzle);
        Assert.Equal(0.4, nozzle.Size);
        Assert.True(nozzle.Hardened);
        Assert.False(nozzle.HighFlow);
        Assert.Equal("0.4 HS", p.Tools[0].NozzleText);
        Assert.Equal("0.4", nozzle.Name);         // the nozzle check's sentence says "a 0.4"

        // GoKlipper's capital N, and no volume type: hardened steel, never High Flow.
        var capital = Nozzle.Read(new JsonObject { ["Nozzle_diameter"] = 0.4, ["Nozzle_material"] = "hardened_steel" });
        Assert.NotNull(capital);
        Assert.True(capital!.Hardened);
        Assert.False(capital.HighFlow);

        // The lower-case spelling still works, and High Flow is only when the printer says so.
        var lower = Nozzle.Read(new JsonObject { ["nozzle_diameter"] = 0.4, ["nozzle_volume_type"] = "high_flow" });
        Assert.NotNull(lower);
        Assert.True(lower!.HighFlow);
        Assert.False(lower.Hardened);

        // Even a High Flow type on a Kobra is ignored: a Kobra's nozzle is never High Flow.
        var hf = FromRecorded(s => ((JsonObject)s["extruder"]!)["Nozzle_volume_type"] = JsonValue.Create("high_flow"));
        var hfNozzle = Assert.IsType<Nozzle>(hf.Tools[0].Nozzle);
        Assert.False(hfNozzle.HighFlow);
        Assert.True(hfNozzle.Hardened);
        Assert.Equal("0.4 HS", hf.Tools[0].NozzleText);
    }

    [Fact]
    public void The_recorded_S1_error_shows_its_message_for_both_kinds()
    {
        var p = FromRecorded();
        Assert.Equal("Error", p.StatusText);
        Assert.Equal("Stopped with an error", p.JobTitle);
        Assert.Equal("nozzle diameter mismatch", p.JobSubtitle);

        // The same on a U1: print_stats.message goes under the error.
        var u1 = new PrinterViewModel(new PrinterConfig { Name = "U1", Host = "10.0.0.51" });
        var ps = new JsonObject { ["state"] = "error", ["filename"] = "", ["message"] = "nozzle diameter mismatch" };
        u1.Moonraker.InjectForTests(LinkState.Online, new Dictionary<string, JsonObject> { ["print_stats"] = ps },
            new[] { "print_stats", "extruder", "ace" });
        u1.RefreshForTests();
        Assert.Equal("Error", u1.StatusText);
        Assert.Equal("nozzle diameter mismatch", u1.JobSubtitle);
    }

    [Fact]
    public void The_report_finds_the_S1_model_in_device_type()
    {
        var printer = Recorded("2-printer_info.txt")["result"];
        var server = Recorded("1-server_info.txt")["result"];
        var list = Recorded("3-printer_objects_list.txt")["result"];
        var query = Recorded("4-printer_objects_query.txt")["result"];
        var text = PrinterReport.Build(PrinterKind.Kobra, server, printer, null, list, query, new[] { "ok" },
            host: "10.0.0.50", hostName: null);
        Assert.Contains("Anycubic Kobra (Rinkhals)", text);
        Assert.Contains("Model: Anycubic Kobra S1", text);
        Assert.DoesNotContain("10.0.0.50", text);
    }

    [Fact]
    public void A_0_2_gcode_is_refused_on_the_0_4_nozzle_and_a_0_4_gcode_passes()
    {
        var p = FromRecorded();
        var dir = Path.Combine(Path.GetTempPath(), "ForgeControl-kobra-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var bad = Path.Combine(dir, "sliced-0.2.gcode");
            File.WriteAllLines(bad, new[] { "; nozzle_diameter = 0.2", "; nozzle_volume_type = Standard", "T0", "G1 X1 Y1 E1" });
            var refusal = NozzleCheck.Check(bad, p.Name, NozzleSetup.Of(p));
            Assert.Equal("This was sliced for a 0.2 nozzle on T0, but T0 has a 0.4. Re-slice it, or change the nozzle.", refusal.Refusal);

            var good = Path.Combine(dir, "sliced-0.4.gcode");
            File.WriteAllLines(good, new[] { "; nozzle_diameter = 0.4", "; nozzle_volume_type = Standard", "T0", "G1 X1 Y1 E1" });
            var ok = NozzleCheck.Check(good, p.Name, NozzleSetup.Of(p));
            Assert.Null(ok.Refusal);
            Assert.Null(ok.Warning);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_filament_check_follows_ttg_map_0_and_reads_the_gate()
    {
        var p = FromRecorded();
        var pla = new FilamentInfo { Tool = 0, Type = "PLA", Color = "#FFFFFF" };

        // Recorded ttg_map starts 0,1,2,...: T0 points at ACE 1 slot 1, which is empty.
        var empty = FilamentCheck.Compare(p, pla);
        Assert.False(empty.Ok);
        Assert.Equal("T0 points at ACE 1 slot 1, which is empty. Load it, or point T0 at another slot on the printer.", empty.Verdict);
        Assert.Equal(0, empty.Loaded.Ace);
        Assert.Equal(0, empty.Loaded.Slot);
        Assert.True(empty.Loaded.Empty);

        // Point T0 at gate 1 (ACE 1 slot 2): Anycubic Highspeed PLA, loaded.
        var loaded = FromRecorded(s => SetGate(s, 1));
        Assert.Equal(1, loaded.Mmu!.GateForTool(0));
        var ok = FilamentCheck.Compare(loaded, pla);
        Assert.True(ok.Ok, ok.Verdict);
        Assert.Contains("✓ PLA", ok.Verdict);
        Assert.Contains("T0 points at ACE 1 slot 2", ok.Verdict);
        Assert.Equal(0, ok.Loaded.Ace);
        Assert.Equal(1, ok.Loaded.Slot);
        Assert.Equal("PLA", ok.Loaded.Type);
        Assert.Contains("Anycubic Highspeed PLA", ok.Loaded.Text);
        Assert.Same(loaded.AceUnits[0].Slots[1], loaded.Tools[0].Slot);

        // A PETG plate on that PLA gate is a different material.
        var petg = FilamentCheck.Compare(loaded, new FilamentInfo { Tool = 0, Type = "PETG", Color = "#FFFFFF" });
        Assert.False(petg.Ok);
        Assert.Contains("different material (PETG needed)", petg.Verdict);

        // Gate 7 is PETG: a PETG plate passes on it.
        var onPetg = FromRecorded(s => SetGate(s, 7));
        var petgOk = FilamentCheck.Compare(onPetg, new FilamentInfo { Tool = 0, Type = "PETG", Color = "#FFFFFF" });
        Assert.True(petgOk.Ok);
        Assert.Contains("T0 points at ACE 2 slot 4", petgOk.Verdict);
        Assert.Equal(1, petgOk.Loaded.Ace);
        Assert.Equal(3, petgOk.Loaded.Slot);
    }

    [Fact]
    public void A_Kobra_stays_read_only_at_the_view_model()
    {
        var p = FromRecorded();
        p.EnqueueLoad(0, 0, 0);
        p.EnqueueUnload(0);
        p.EnqueueEject(0, 0);
        p.UnloadAll();
        p.EjectAll(0);
        p.AceUnits[0].DryerCommand.Execute(null);
        Assert.Empty(p.Moves);
        Assert.Equal("This printer doesn't offer that.", p.ErrorText);
        p.AceUnits[0].UnloadAllCommand.Execute(null);
        p.AceUnits[0].EjectAllCommand.Execute(null);
        Assert.Empty(p.Moves);
        Assert.False(p.AceUnits[0].ShowControls);
        Assert.False(p.AceUnits[0].ShowUnloadAll);
        Assert.False(p.AceUnits[0].ShowEjectAll);
        Assert.Throws<InvalidOperationException>(() => p.SaveSlotAsync(0, 0, "PLA", "Generic", "Basic", "#FFFFFF").GetAwaiter().GetResult());
        Assert.Throws<InvalidOperationException>(() => p.SetEjectLockAsync(0, 0, true).GetAwaiter().GetResult());
    }

    [Fact]
    public void The_Kobra_machine_preset_comes_from_device_type_else_printer_settings_id_and_the_nozzle()
    {
        // Recorded: virtual_sdcard.printer_settings_id = "Anycubic Kobra S1 0.2 Nozzle-PLA", device_type "Anycubic Kobra S1", nozzle 0.4.
        Assert.Equal("Anycubic Kobra S1 0.4 nozzle", SlicerProfiles.KobraMachine("Anycubic Kobra S1", "Anycubic Kobra S1 0.2 Nozzle-PLA", 0.4));
        Assert.Equal("Anycubic Kobra S1 0.4 nozzle", SlicerProfiles.KobraMachine("Anycubic Kobra S1", "Anycubic Kobra S1 0.4 nozzle", 0.4));
        Assert.Equal("Anycubic Kobra S1 0.4 nozzle", SlicerProfiles.KobraMachine("Anycubic Kobra S1", null, 0.4));
        Assert.Equal("Anycubic Kobra S1 0.6 nozzle", SlicerProfiles.KobraMachine("Anycubic Kobra S1", "", 0.6));
        // The last file was sliced for something else: the printer is still what it says it is.
        Assert.Equal("Anycubic Kobra S1 0.4 nozzle", SlicerProfiles.KobraMachine("Anycubic Kobra S1", "Anycubic Kobra S1 Max 0.4 nozzle-PLA", 0.4));
        Assert.Equal("Anycubic Kobra S1 0.4 nozzle", SlicerProfiles.KobraMachine("", "Anycubic Kobra S1 0.2 Nozzle-PLA", 0.4));
        Assert.Null(SlicerProfiles.KobraMachine("Anycubic Kobra S1", "Anycubic Kobra S1 0.4 nozzle", null));

        var p = FromRecorded();
        Assert.Equal("Anycubic Kobra S1", p.Moonraker.DeviceType);
        Assert.Equal("Anycubic Kobra S1", p.KobraModel);
        Assert.Equal("Anycubic Kobra S1 0.4 nozzle", p.KobraMachine);
        Assert.Equal("Anycubic Kobra S1 0.4 nozzle", SlicerProfiles.MachineFor(p));
    }

    [Fact]
    public void A_plate_sliced_for_another_printer_warns_with_the_Kobras_name()
    {
        // A U1 plate on a Kobra: the usual warning, with the Kobra's name instead of "Snapmaker U1".
        Assert.Equal("\n⚠ Sliced for a Snapmaker U1, not an Anycubic Kobra S1.",
            PlateImporter.ForeignWarning("Snapmaker U1", kobra: true, "Anycubic Kobra S1"));
        // A Kobra plate on a Kobra: no warning.
        Assert.Null(PlateImporter.ForeignWarning("Anycubic Kobra S1", kobra: true, "Anycubic Kobra S1"));
        // A Kobra plate on a U1: the U1 warning stays as it was.
        Assert.Equal("\n⚠ Sliced for a Anycubic Kobra S1, not a Snapmaker U1.",
            PlateImporter.ForeignWarning("Anycubic Kobra S1", kobra: false, null));
        Assert.Null(PlateImporter.ForeignWarning("Snapmaker U1", kobra: false, null));
        Assert.Null(PlateImporter.ForeignWarning("", kobra: true, "Anycubic Kobra S1"));
        // A bigger Kobra's plate is foreign too, though its name starts the same.
        Assert.NotNull(PlateImporter.ForeignWarning("Anycubic Kobra S1 Max", kobra: true, "Anycubic Kobra S1"));
    }

    static string Gcode(string dir, string name, string? model, string nozzle, params string[] lines)
    {
        var file = Path.Combine(dir, name);
        var settings = new List<string> { $"; nozzle_diameter = {nozzle}" };   // no flow type: Anycubic's slicer may leave it out
        if (model != null) settings.Add($"; printer_model = {model}");
        File.WriteAllLines(file, lines.Concat(settings));
        return file;
    }

    [Fact]
    public void A_Kobra_is_only_sent_its_own_models_single_colour_gcode_for_its_nozzle()
    {
        var p = FromRecorded();
        var dir = Path.Combine(Path.GetTempPath(), "ForgeControl-kobra-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            string? Refusal(string file) => KobraCheck.Check(file, p.KobraModel, p.Tools[0].Nozzle).Refusal;
            var s1 = "Anycubic Kobra S1";
            var good = KobraCheck.Check(Gcode(dir, "good.gcode", s1, "0.4", "T0", "G1 X1 E1"), p.KobraModel, p.Tools[0].Nozzle);
            Assert.Null(good.Refusal);
            Assert.Null(good.Warning);
            Assert.Contains("sliced for the Snapmaker U1", Refusal(Gcode(dir, "u1.gcode", "Snapmaker U1", "0.4,0.4,0.4,0.4", "T0")));
            Assert.Contains("sliced for the Anycubic Kobra S1 Max", Refusal(Gcode(dir, "max.gcode", "Anycubic Kobra S1 Max", "0.4", "T0")));
            Assert.Contains("doesn't say which printer", Refusal(Gcode(dir, "unknown.gcode", null, "0.4", "T0")));
            Assert.Equal(KobraCheck.OneColour, Refusal(Gcode(dir, "two.gcode", s1, "0.4", "T0", "G1 X1 E1", "T1", "G1 X2 E1")));
            // One nozzle behind every tool: a 0.2 file on T3 is refused as well.
            Assert.Contains("sliced for a 0.2 nozzle, but the printer has a 0.4", Refusal(Gcode(dir, "small.gcode", s1, "0.2", "T3")));
            // The preset's name gives the model when printer_model is missing.
            Assert.Equal(s1, KobraCheck.ModelOf(new Dictionary<string, string> { ["printer_settings_id"] = "\"Anycubic Kobra S1 0.4 nozzle\"" }));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public async Task Starting_a_U1_gcode_on_a_Kobra_is_refused_before_anything_is_sent()
    {
        var p = FromRecorded();
        var dir = Path.Combine(Path.GetTempPath(), "ForgeControl-kobra-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var file = Gcode(dir, "u1.gcode", "Snapmaker U1", "0.4,0.4,0.4,0.4", "T0");
            var e = await Assert.ThrowsAsync<InvalidOperationException>(() => PrintService.StartAsync(p, file));
            Assert.Contains("sliced for the Snapmaker U1, not the Anycubic Kobra S1", e.Message);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_U1_plate_is_never_planned_for_a_Kobra_with_its_Z_moved()
    {
        var p = FromRecorded();
        var dir = Path.Combine(Path.GetTempPath(), "ForgeControl-kobra-test-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            ProjectInfo Project(string name, string model) => new()
            {
                Folder = dir, Plates = { new PlateInfo { Gcode = Path.GetFileName(Gcode(dir, name, model, "0.4", "T0")) } },
            };
            Assert.Contains("sliced for the Snapmaker U1", Reslicer.Plan(Project("u1.gcode", "Snapmaker U1"), 0, p).Problem);
            var own = Reslicer.Plan(Project("s1.gcode", "Anycubic Kobra S1"), 0, p);
            Assert.Null(own.Problem);
            Assert.Equal(ReslicePlan.Mode.AsSliced, own.Action);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>A real command-line slice with Anycubic's own S1 presets, in a throwaway folder (skipped without a slicer that has them).</summary>
    [Fact]
    public async Task A_real_slice_for_the_S1_passes_the_Kobra_check_and_is_refused_on_an_S1_Max()
    {
        var dir = Path.Combine(Path.GetTempPath(), "ForgeControl-kobra-slice-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var oldExe = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_EXE");
        var oldData = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR");
        try
        {
            SlicerProfiles.Reload();
            var exe = SlicerProfiles.Exe is { Length: > 0 } e && File.Exists(e) ? e
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ForgeControl", "slicer", "orca-slicer.exe");
            const string machine = "Anycubic Kobra S1 0.4 nozzle";
            if (!File.Exists(exe) || !File.Exists(Path.Combine(Path.GetDirectoryName(exe)!, "resources", "profiles", "Anycubic", "machine", machine + ".json"))) return;
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", exe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", Path.Combine(dir, "data"));
            Directory.CreateDirectory(Path.Combine(dir, "data"));
            SlicerProfiles.Reload();

            var parts = Generators.NamePlate("Hi", "", "Segoe UI", 8, border: false, twoColors: false);
            var made = await Generators.SliceAsync("Kobra check", parts, machine, "0.20mm Standard @Anycubic Kobra S1 0.4 nozzle",
                new[] { "Anycubic PLA @Anycubic Kobra S1 0.4 nozzle" }, new[] { 0 }, 1, null, null, CancellationToken.None, workRoot: dir);

            var settings = ProjectConverter.GcodeSettings(made.Gcode);
            Assert.Equal("Anycubic Kobra S1", KobraCheck.ModelOf(settings));
            Assert.True(made.Minutes > 0);
            var p = FromRecorded();
            var verdict = KobraCheck.Check(made.Gcode, p.KobraModel, p.Tools[0].Nozzle);
            Assert.Null(verdict.Refusal);
            Assert.Null(verdict.Warning);
            Assert.NotNull(KobraCheck.Check(made.Gcode, "Anycubic Kobra S1 Max", p.Tools[0].Nozzle).Refusal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", oldExe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", oldData);
            SlicerProfiles.Reload();
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
