using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using Xunit;

namespace ForgeControl.Tests;

public class NozzleTests
{
    static PrinterViewModel Printer(params Nozzle?[] nozzles)
    {
        var p = new PrinterViewModel(new PrinterConfig { Name = "Test U1", Host = "127.0.0.1" });
        for (var i = 0; i < nozzles.Length && i < p.Tools.Count; i++)
        {
            if (nozzles[i] is not { } n) continue;
            var ex = new JsonObject
            {
                ["nozzle_diameter"] = n.Size,
                ["nozzle_volume_type"] = n.HighFlow ? "high_flow" : "standard",
            };
            p.Tools[i].Update(ex, false, null, i);
        }
        return p;
    }

    static string Gcode(string diameters, string? volumeTypes, params string[] tools)
    {
        var path = Path.GetTempFileName();
        var lines = new List<string> { $"; nozzle_diameter = {diameters}" };
        if (volumeTypes != null) lines.Add($"; nozzle_volume_type = {volumeTypes}");
        lines.Add("G28");
        lines.AddRange(tools);
        lines.Add("G1 X1 Y1");
        File.WriteAllLines(path, lines);
        return path;
    }

    static Nozzle Std(double size) => new(size, false);
    static Nozzle Hf(double size) => new(size, true);

    [Fact]
    public void Reads_the_nozzle_size_and_type_or_leaves_it_unknown()
    {
        var standard = Nozzle.Read(new JsonObject { ["nozzle_diameter"] = 0.4, ["nozzle_volume_type"] = "standard" });
        Assert.NotNull(standard);
        Assert.Equal(0.4, standard!.Size);
        Assert.False(standard.HighFlow);
        Assert.Equal("0.4", standard.Text);
        Assert.Equal("Standard", standard.VolumeType);
        Assert.Equal("Direct Drive Standard", standard.Variant);

        var highFlow = Nozzle.Read(new JsonObject { ["nozzle_diameter"] = "0.4", ["nozzle_volume_type"] = "high_flow" });
        Assert.NotNull(highFlow);
        Assert.True(highFlow!.HighFlow);
        Assert.Equal("0.4 HF", highFlow.Text);
        Assert.Equal("High Flow", highFlow.VolumeType);
        Assert.Equal("Direct Drive High Flow", highFlow.Variant);

        var noType = Nozzle.Read(new JsonObject { ["nozzle_diameter"] = 0.8 });
        Assert.NotNull(noType);
        Assert.False(noType!.HighFlow);
        Assert.Equal("0.8", noType.Text);

        // Never guess a nozzle the printer didn't report.
        Assert.Null(Nozzle.Read(null));
        Assert.Null(Nozzle.Read(new JsonObject()));
        Assert.Null(Nozzle.Read(new JsonObject { ["nozzle_volume_type"] = "high_flow" }));
    }

    [Fact]
    public void The_toolhead_shows_its_nozzle_text_and_updates_it()
    {
        var tool = new ToolViewModel("T0");
        var changed = new List<string>();
        tool.PropertyChanged += (_, e) => { if (e.PropertyName != null) changed.Add(e.PropertyName); };
        Assert.Equal("", tool.NozzleText);

        tool.Update(new JsonObject { ["nozzle_diameter"] = 0.8, ["nozzle_volume_type"] = "high_flow" }, false, null, 0);
        Assert.Equal(0.8, tool.Nozzle!.Size);
        Assert.True(tool.Nozzle.HighFlow);
        Assert.Equal("0.8 HF", tool.NozzleText);
        Assert.Contains(nameof(ToolViewModel.NozzleText), changed);

        tool.Update(new JsonObject(), false, null, 0);
        Assert.Null(tool.Nozzle);
        Assert.Equal("", tool.NozzleText);
    }

    [Fact]
    public void Refuses_a_used_head_with_a_different_nozzle_size()
    {
        var p = Printer(Std(0.4), Std(0.4), Std(0.4), Std(0.4));
        var file = Gcode("0.8,0.8,0.8,0.8", "Standard,Standard,Standard,Standard", "T3");
        try
        {
            var v = NozzleCheck.Check(file, p);
            Assert.Equal("This was sliced for a 0.8 nozzle on T3, but T3 has a 0.4. Re-slice it, or change the nozzle.", v.Refusal);
            Assert.Null(v.Warning);
        }
        finally { File.Delete(file); }

        // A size difference stays refused on a High Flow head too.
        var hf = Printer(Std(0.4), Std(0.4), Std(0.4), Hf(0.4));
        var big = Gcode("0.8,0.8,0.8,0.8", "Standard,Standard,Standard,Standard", "T3");
        try
        {
            Assert.Equal("This was sliced for a 0.8 nozzle on T3, but T3 has a High Flow 0.4. Re-slice it, or change the nozzle.",
                NozzleCheck.Check(big, hf).Refusal);
        }
        finally { File.Delete(big); }
    }

    [Fact]
    public void An_unused_head_with_another_nozzle_does_not_count()
    {
        var p = Printer(Std(0.4), Std(0.4), Std(0.4), Std(0.4));
        var file = Gcode("0.4,0.4,0.4,0.8", "Standard,Standard,Standard,Standard", "T0");
        try
        {
            var v = NozzleCheck.Check(file, p);
            Assert.Null(v.Refusal);
            Assert.Null(v.Warning);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void High_Flow_gcode_on_a_Standard_head_is_refused_and_Standard_gcode_on_a_High_Flow_head_gets_a_note()
    {
        var p = Printer(Std(0.4), Std(0.4), Std(0.4), Std(0.4));
        var file = Gcode("0.4,0.4,0.4,0.4", "Standard,Standard,Standard,High Flow", "T3");
        try
        {
            var v = NozzleCheck.Check(file, p);
            Assert.Equal("This was sliced for a High Flow 0.4 nozzle on T3, but T3 has a 0.4. Re-slice it, or change the nozzle.", v.Refusal);
            Assert.Null(v.Warning);
        }
        finally { File.Delete(file); }

        var hf = Printer(Std(0.4), Std(0.4), Std(0.4), Hf(0.4));
        var file2 = Gcode("0.4,0.4,0.4,0.4", "Standard,Standard,Standard,Standard", "T3");
        try
        {
            var v = NozzleCheck.Check(file2, hf);
            Assert.Null(v.Refusal);
            Assert.Equal("T3 has a High Flow 0.4 nozzle and this was sliced for a Standard 0.4. That's fine; it just won't print any faster.", v.Warning);
        }
        finally { File.Delete(file2); }
    }

    [Fact]
    public void Unknown_on_either_side_lets_it_through_with_a_warning()
    {
        var p = Printer(Std(0.4), Std(0.4), Std(0.4), Std(0.4));

        var noDiameter = Gcode("", null, "T0");
        File.WriteAllLines(noDiameter, new[] { "G28", "T0", "G1 X1 Y1" });
        try
        {
            var v = NozzleCheck.Check(noDiameter, p);
            Assert.Null(v.Refusal);
            Assert.NotNull(v.Warning);
        }
        finally { File.Delete(noDiameter); }

        var noType = Gcode("0.4,0.4,0.4,0.4", null, "T0");
        try
        {
            var v = NozzleCheck.Check(noType, p);
            Assert.Null(v.Refusal);
            Assert.NotNull(v.Warning);
        }
        finally { File.Delete(noType); }

        var unknownPrinter = Printer();
        var file = Gcode("0.4,0.4,0.4,0.4", "Standard,Standard,Standard,Standard", "T0");
        try
        {
            var v = NozzleCheck.Check(file, unknownPrinter);
            Assert.Null(v.Refusal);
            Assert.NotNull(v.Warning);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Remapping_never_picks_a_head_with_another_nozzle()
    {
        var p = Printer(Std(0.4), Std(0.4), Std(0.8), Hf(0.4));
        var file = Gcode("0.4,0.4,0.8,0.4", "Standard,Standard,Standard,High Flow", "T0");
        try
        {
            var gn = GcodeNozzles.Read(file);
            Assert.Equal("0.4", gn.ForTool(0)!.Text);
            Assert.False(gn.CanMove(0, p, 2));   // 0.8, another size
            Assert.True(gn.CanMove(0, p, 3));    // Standard 0.4 on a High Flow 0.4 head: allowed with a note
            Assert.True(gn.CanMove(0, p, 1));    // 0.4 Standard, the same nozzle
            Assert.True(gn.CanMove(3, p, 3));    // High Flow 0.4 on a High Flow 0.4 head
            Assert.False(gn.CanMove(3, p, 1));   // High Flow 0.4 gcode on a Standard 0.4 head: refused

            var fitted = gn.FitMoves(new Dictionary<int, int> { [0] = 2, [1] = 1 }, p);
            Assert.NotNull(fitted);
            Assert.Equal(1, Assert.Single(fitted!).Key);
            Assert.Equal(1, fitted[1]);

            // T4 (a 5th+ colour) was sliced for nozzle 0 by filament_nozzle_map; it may only use a matching head too.
            var fifth = Path.GetTempFileName();
            File.WriteAllLines(fifth, new[]
            {
                "; nozzle_diameter = 0.4,0.4,0.8,0.4",
                "; nozzle_volume_type = Standard,Standard,Standard,High Flow",
                "; filament_nozzle_map = 0,1,2,3,0",
                "T4",
            });
            try
            {
                var g5 = GcodeNozzles.Read(fifth);
                Assert.Equal("0.4", g5.ForTool(4)!.Text);
                Assert.False(g5.CanMove(4, p, 2));
                Assert.True(g5.CanMove(4, p, 1));
            }
            finally { File.Delete(fifth); }
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Standard_gcode_may_move_to_a_High_Flow_head_of_the_same_size_not_the_other_way()
    {
        var p = Printer(Std(0.4), Hf(0.4), Std(0.4), Hf(0.4));
        var stdFile = Gcode("0.4,0.4,0.4,0.4", "Standard,Standard,Standard,Standard", "T0");
        var hfFile = Gcode("0.4,0.4,0.4,0.4", "High Flow,High Flow,High Flow,High Flow", "T1");
        try
        {
            var std = GcodeNozzles.Read(stdFile);
            Assert.True(std.CanMove(0, p, 1));
            Assert.True(std.CanMove(0, p, 2));
            var fitted = std.FitMoves(new Dictionary<int, int> { [0] = 1 }, p);
            Assert.Equal(1, fitted![0]);

            var hf = GcodeNozzles.Read(hfFile);
            Assert.True(hf.CanMove(1, p, 1));
            Assert.False(hf.CanMove(1, p, 0));
            Assert.False(hf.CanMove(1, p, 2));
            Assert.Null(hf.FitMoves(new Dictionary<int, int> { [1] = 0 }, p));
        }
        finally { File.Delete(stdFile); File.Delete(hfFile); }
    }

    [Fact]
    public void A_two_colour_nozzle_map_is_padded_and_moved_with_the_tools()
    {
        var p = Printer(Std(0.4), Std(0.4), Std(0.8), Std(0.8));
        var src = Path.GetTempFileName();
        var toT2 = Path.GetTempFileName();
        var toT1 = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(src, new[]
            {
                "; nozzle_diameter = 0.4,0.4,0.8,0.8",
                "; nozzle_volume_type = Standard,Standard,Standard,Standard",
                "; CONFIG_BLOCK_START",
                "; filament_nozzle_map = 0,1",
                "; CONFIG_BLOCK_END",
                "T0",
                "T1",
            });

            GcodeRemap.Apply(src, toT2, GcodeRemap.Permutation(new Dictionary<int, int> { [0] = 2 })!);
            Assert.Contains("; filament_nozzle_map = 2,1,0,3", File.ReadAllLines(toT2));
            // T0's 0.4 filament moved to head 2, which has a 0.8 nozzle: refused (it used to only warn).
            Assert.Equal("This was sliced for a 0.4 nozzle on T2, but T2 has a 0.8. Re-slice it, or change the nozzle.",
                NozzleCheck.Check(toT2, p).Refusal);

            GcodeRemap.Apply(src, toT1, GcodeRemap.Permutation(new Dictionary<int, int> { [0] = 1 })!);
            Assert.Contains("; filament_nozzle_map = 1,0,2,3", File.ReadAllLines(toT1));
            Assert.Null(NozzleCheck.Check(toT1, p).Refusal);
        }
        finally { File.Delete(src); File.Delete(toT2); File.Delete(toT1); }
    }

    [Fact]
    public void Unknown_nozzles_do_not_block_moves_before_the_printer_reports_them()
    {
        var p = Printer();
        var file = Gcode("0.4,0.4,0.4,0.4", "Standard,Standard,Standard,Standard", "T0");
        try
        {
            var gn = GcodeNozzles.Read(file);
            Assert.True(gn.CanMove(0, p, 2));
            var fitted = gn.FitMoves(new Dictionary<int, int> { [0] = 2 }, p);
            Assert.NotNull(fitted);
            Assert.Equal(2, fitted![0]);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void The_flattened_machine_preset_gets_each_heads_real_nozzle()
    {
        var machine = new JsonObject
        {
            ["nozzle_diameter"] = new JsonArray("0.4", "0.4", "0.4", "0.4"),
            ["default_nozzle_volume_type"] = new JsonArray("Standard", "Standard", "Standard", "Standard"),
            ["printer_extruder_variant"] = new JsonArray(
                "Direct Drive Standard", "Direct Drive High Flow", "Direct Drive Standard", "Direct Drive High Flow",
                "Direct Drive Standard", "Direct Drive High Flow", "Direct Drive Standard", "Direct Drive High Flow"),
        };
        var p = Printer(Std(0.4), Hf(0.4), Std(0.8), Hf(0.8));
        NozzleSetup.Apply(machine, p);

        Assert.Equal(["0.4", "0.4", "0.8", "0.8"],
            ((JsonArray)machine["nozzle_diameter"]!).Select(v => v!.ToString()));
        Assert.Equal(["Standard", "High Flow", "Standard", "High Flow"],
            ((JsonArray)machine["nozzle_volume_type"]!).Select(v => v!.ToString()));
        Assert.Equal(["Standard", "High Flow", "Standard", "High Flow"],
            ((JsonArray)machine["default_nozzle_volume_type"]!).Select(v => v!.ToString()));
        // The variant columns stay as the profile has them; nozzle_volume_type picks the right one per head.
        Assert.Equal(8, ((JsonArray)machine["printer_extruder_variant"]!).Count);
    }

    [Fact]
    public void A_head_with_no_reported_nozzle_keeps_the_preset_value()
    {
        var machine = new JsonObject
        {
            ["nozzle_diameter"] = new JsonArray("0.6", "0.6", "0.6", "0.6"),
            ["default_nozzle_volume_type"] = new JsonArray("Standard", "Standard", "High Flow", "Standard"),
        };
        var p = Printer(Std(0.4), null, Hf(0.8), null);
        NozzleSetup.Apply(machine, p);

        Assert.Equal(["0.4", "0.6", "0.8", "0.6"],
            ((JsonArray)machine["nozzle_diameter"]!).Select(v => v!.ToString()));
        Assert.Equal(["Standard", "Standard", "High Flow", "Standard"],
            ((JsonArray)machine["nozzle_volume_type"]!).Select(v => v!.ToString()));
    }

    // ---- mixed nozzles in the phone's project conversion and Make something (Job 26 part 3) ----------

    /// <summary>A throw-away slicer data folder with a printer, process and filament preset of the app's own JSON shape.</summary>
    static string SlicerData(string dir)
    {
        void Put(string type, string name, JsonObject preset)
        {
            var folder = Path.Combine(dir, "user", "default", type);
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, name + ".json"), preset.ToJsonString());
        }
        Put("machine", "Test U1", new JsonObject
        {
            ["name"] = "Test U1", ["type"] = "machine", ["print_host"] = "127.0.0.1",
            ["nozzle_diameter"] = new JsonArray("0.4", "0.4", "0.4", "0.4"),
            ["default_nozzle_volume_type"] = new JsonArray("Standard", "Standard", "Standard", "Standard"),
            ["printer_extruder_variant"] = new JsonArray(
                "Direct Drive Standard", "Direct Drive High Flow", "Direct Drive Standard", "Direct Drive High Flow",
                "Direct Drive Standard", "Direct Drive High Flow", "Direct Drive Standard", "Direct Drive High Flow"),
        });
        Put("process", "Test process", new JsonObject { ["name"] = "Test process", ["type"] = "process", ["layer_height"] = "0.2" });
        Put("filament", "Test PLA", new JsonObject
        {
            ["name"] = "Test PLA", ["type"] = "filament", ["filament_type"] = new JsonArray("PLA"),
            ["filament_colour"] = new JsonArray("#FF0000"), ["hot_plate_temp"] = new JsonArray("60"), ["textured_plate_temp"] = new JsonArray("60"),
        });
        return dir;
    }

    static T WithSlicerData<T>(string dir, Func<T> what)
    {
        var old = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR");
        Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", dir);
        try { SlicerProfiles.Reload(); return what(); }
        finally
        {
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", old);
            SlicerProfiles.Reload();
        }
    }

    [Fact]
    public void Make_something_slices_for_each_heads_real_nozzle()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-nozzle-gen-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            SlicerData(dir);
            var p = Printer(Std(0.4), Std(0.2), Hf(0.4), Std(0.8));
            var machine = WithSlicerData(dir, () => Generators.MachineFor("Test U1", NozzleSetup.Of(p)));
            Assert.Equal(["0.4", "0.2", "0.4", "0.8"], ((JsonArray)machine["nozzle_diameter"]!).Select(v => v!.ToString()));
            Assert.Equal(["Standard", "Standard", "High Flow", "Standard"], ((JsonArray)machine["nozzle_volume_type"]!).Select(v => v!.ToString()));
            // Without nozzles (older callers): the preset's own values stay.
            var plain = WithSlicerData(dir, () => Generators.MachineFor("Test U1", null));
            Assert.Equal(["0.4", "0.4", "0.4", "0.4"], ((JsonArray)plain["nozzle_diameter"]!).Select(v => v!.ToString()));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Project_conversion_writes_each_heads_real_nozzle_into_the_project()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-nozzle-conv-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            SlicerData(dir);
            var from = Path.Combine(dir, "from.3mf");
            var to = Path.Combine(dir, "to.3mf");
            var cfg = new JsonObject
            {
                ["nozzle_diameter"] = new JsonArray("0.4", "0.4", "0.4", "0.4"),
                ["nozzle_volume_type"] = new JsonArray("Standard", "Standard", "Standard", "Standard"),
                ["default_nozzle_volume_type"] = new JsonArray("Standard", "Standard", "Standard", "Standard"),
                ["filament_colour"] = new JsonArray("#FF0000"), ["filament_type"] = new JsonArray("PLA"),
                ["filament_settings_id"] = new JsonArray("Test PLA"), ["print_settings_id"] = "Test process",
                ["different_settings_to_system"] = new JsonArray("", ""), ["filament_self_index"] = new JsonArray("1"),
            };
            using (var zip = ZipFile.Open(from, ZipArchiveMode.Create))
            using (var w = new StreamWriter(zip.CreateEntry("Metadata/project_settings.config").Open(), new UTF8Encoding(false)))
                w.Write(cfg.ToJsonString());
            var p = Printer(Std(0.4), Std(0.2), Hf(0.4), Std(0.8));
            WithSlicerData(dir, () =>
            {
                ProjectConverter.ApplyPresets(from, to, cfg, "Test U1", "Test process", ["Test PLA"],
                                              doProcess: false, doFilaments: false, nozzles: NozzleSetup.Of(p));
                return 0;
            });
            using var made = ZipFile.OpenRead(to);
            using var r = new StreamReader(made.GetEntry("Metadata/project_settings.config")!.Open());
            var got = (JsonObject)JsonNode.Parse(r.ReadToEnd())!;
            Assert.Equal(["0.4", "0.2", "0.4", "0.8"], ((JsonArray)got["nozzle_diameter"]!).Select(v => v!.ToString()));
            Assert.Equal(["Standard", "Standard", "High Flow", "Standard"], ((JsonArray)got["nozzle_volume_type"]!).Select(v => v!.ToString()));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public async Task The_phones_project_conversion_asks_for_the_printers_real_nozzles()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-nozzle-phone-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            SlicerData(dir);
            var p = Printer(Std(0.4), Std(0.2), Hf(0.4), Std(0.8));
            var src = new ConvertSource("x.3mf", "Some U1", "Snapmaker U1", "P", 0.2, new(), new());
            string? machine = null;
            IReadOnlyList<Nozzle?>? nozzles = null;
            Task<ConvertResult> Fake(ConvertSource s, string m, string process, IReadOnlyList<string> f, IProgress<string>? progress,
                                     CancellationToken ct, JsonObject? changes, IReadOnlyList<Nozzle?>? n)
            {
                machine = m; nozzles = n;
                return Task.FromResult(new ConvertResult("p.3mf", new(), new()));
            }
            var result = await WithSlicerData(dir, () => PhoneSlicer.ConvertForPhoneAsync(src, p, "Test process", ["Test PLA"], null, default, null, Fake));
            Assert.Equal("Test U1", machine);
            Assert.Equal(new double?[] { 0.4, 0.2, 0.4, 0.8 }, nozzles!.Select(n => n?.Size));
            Assert.Equal(new[] { false, false, true, false }, nozzles!.Select(n => n!.HighFlow));
            Assert.Equal("p.3mf", result.Project);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
