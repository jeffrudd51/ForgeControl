using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

public class PhoneSlicerTests
{
    [Fact]
    public void The_slice_settings_become_the_slicers_own_setting_names()
    {
        var c = PhoneSlicer.Changes(new PhoneSliceStart("P", "x", new(), Supports: "tree", Infill: 15, Walls: 3, Brim: "off"));
        Assert.Equal("1", c["enable_support"]!.ToString());
        Assert.Equal("tree(auto)", c["support_type"]!.ToString());
        Assert.Equal("15%", c["sparse_infill_density"]!.ToString());
        Assert.Equal("3", c["wall_loops"]!.ToString());
        Assert.Equal("no_brim", c["brim_type"]!.ToString());

        // Nothing picked: the print profile's own settings, untouched.
        Assert.Empty(PhoneSlicer.Changes(new PhoneSliceStart("P", "x", new())));
        // Supports off, and numbers kept in range.
        var off = PhoneSlicer.Changes(new PhoneSliceStart("P", "x", new(), Supports: "off", Infill: 250, Walls: 0, Brim: "on"));
        Assert.Equal("0", off["enable_support"]!.ToString());
        Assert.Equal("0", off["support_fins"]!.ToString());
        // Fins instead of supports, never both.
        var fins = new PhoneSliceStart("P", "x", new(), Supports: "fins");
        Assert.Equal("""{"enable_support":"0","support_fins":"1"}""", PhoneSlicer.Changes(fins).ToJsonString());
        Assert.Equal("support fins", PhoneSlicer.Describe(fins));
        // A profile from before fins has no such setting: it is added. Any other unknown name is still refused.
        var old = new JsonObject { ["enable_support"] = "1" };
        ClaudeSlicer.ApplyChanges(old, PhoneSlicer.Changes(fins));
        Assert.Equal("""{"enable_support":"0","support_fins":"1"}""", old.ToJsonString());
        Assert.Throws<InvalidOperationException>(() => ClaudeSlicer.ApplyChanges(old, new JsonObject { ["support_fin"] = "1" }));
        Assert.False(off.ContainsKey("support_type"));
        Assert.Equal("100%", off["sparse_infill_density"]!.ToString());
        Assert.Equal("1", off["wall_loops"]!.ToString());
        Assert.Equal("outer_only", off["brim_type"]!.ToString());
        Assert.Equal("no supports, 100% infill, 1 walls, brim",
            PhoneSlicer.Describe(new PhoneSliceStart("P", "x", new(), Supports: "off", Infill: 250, Walls: 0, Brim: "on")));
    }

    [Fact]
    public void Only_models_and_slicer_projects_can_be_sliced()
    {
        Assert.Null(PhoneSlicer.FileProblem("stand.STL"));
        Assert.Null(PhoneSlicer.FileProblem("dragon.3mf"));
        Assert.Null(PhoneSlicer.FileProblem("part.step"));
        Assert.Contains("already sliced", PhoneSlicer.FileProblem("dragon.gcode.3mf"));
        Assert.Contains("already sliced", PhoneSlicer.FileProblem("dragon.gcode"));
        Assert.NotNull(PhoneSlicer.FileProblem("photo.jpg"));
    }

    [Fact]
    public void The_changes_go_into_a_projects_settings_in_its_own_shape()
    {
        // A project's settings: some are one value, some a list (one per nozzle type).
        var cfg = new JsonObject
        {
            ["enable_support"] = "0",
            ["support_type"] = "normal(auto)",
            ["sparse_infill_density"] = "20%",
            ["wall_loops"] = new JsonArray("2", "2"),
            ["brim_type"] = "auto_brim",
        };
        var done = ClaudeSlicer.ApplyChanges(cfg, PhoneSlicer.Changes(new PhoneSliceStart("P", "x", new(), Supports: "tree", Infill: 15, Walls: 4)));
        Assert.Equal("1", cfg["enable_support"]!.ToString());
        Assert.Equal("tree(auto)", cfg["support_type"]!.ToString());
        Assert.Equal("15%", cfg["sparse_infill_density"]!.ToString());
        Assert.Equal("""["4","4"]""", cfg["wall_loops"]!.ToJsonString());
        Assert.Equal("auto_brim", cfg["brim_type"]!.ToString());
        Assert.Contains("sparse_infill_density: 20% → 15%", done);
    }

    /// <summary>
    /// Slices FORGECONTROL_PHONESLICE_3MF for FORGECONTROL_PHONESLICE_MACHINE with FORGECONTROL_PHONESLICE_PROCESS and
    /// FORGECONTROL_PHONESLICE_FILAMENT and the phone's settings, with the slicer and settings folder set by
    /// FORGECONTROL_SLICER_EXE / FORGECONTROL_SLICER_DATADIR (skipped without them), and reads them back from the gcode.
    /// </summary>
    [Fact]
    public async Task A_project_sliced_from_the_phone_has_the_settings_asked_for()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_PHONESLICE_3MF") is not { Length: > 0 } file ||
            Environment.GetEnvironmentVariable("FORGECONTROL_PHONESLICE_MACHINE") is not { Length: > 0 } machine) return;
        var process = Environment.GetEnvironmentVariable("FORGECONTROL_PHONESLICE_PROCESS")!;
        var filament = Environment.GetEnvironmentVariable("FORGECONTROL_PHONESLICE_FILAMENT")!;
        var src = ProjectConverter.Inspect(file);
        var ask = new PhoneSliceStart("P", process, new(), Supports: "tree", Infill: 15, Walls: 3, Brim: "off");
        var r = await ProjectConverter.ConvertAsync(src, machine, process, src.Colours.Select(_ => filament).ToList(),
                                                    changes: PhoneSlicer.Changes(ask));
        Assert.NotEmpty(r.Gcodes);
        foreach (var g in r.Gcodes)
        {
            var s = ProjectConverter.GcodeSettings(g);
            Assert.Equal("1", s["enable_support"]);
            Assert.Equal("tree(auto)", s["support_type"]);
            Assert.Equal("15%", s["sparse_infill_density"]);
            Assert.Equal("3", s["wall_loops"]);
            Assert.Equal("no_brim", s["brim_type"]);
        }
        var plates = PlateImporter.Read(r.Gcodes);
        Assert.Equal(r.Gcodes.Count, plates.Count);
        Assert.All(plates, p => Assert.True(p.EstimatedSeconds > 0 && p.Thumbnail is { Length: > 0 }));
    }

    /// <summary>
    /// Slices FORGECONTROL_PHONESLICE_STL as the phone does: for a printer at FORGECONTROL_PHONESLICE_HOST (a printer
    /// preset in the test settings folder sends there; use an address with no printer), from T2, with
    /// FORGECONTROL_PHONESLICE_PROCESS and FORGECONTROL_PHONESLICE_STL_FILAMENT. A PETG preset with no Cool Plate
    /// temperature checks the plate is picked for the filament. Skipped without them.
    /// </summary>
    [Fact]
    public async Task A_model_sliced_from_the_phone_uses_its_toolhead_plate_and_settings()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_PHONESLICE_STL") is not { Length: > 0 } file ||
            Environment.GetEnvironmentVariable("FORGECONTROL_PHONESLICE_HOST") is not { Length: > 0 } host) return;
        var process = Environment.GetEnvironmentVariable("FORGECONTROL_PHONESLICE_PROCESS")!;
        var filament = Environment.GetEnvironmentVariable("FORGECONTROL_PHONESLICE_STL_FILAMENT")!;
        var printer = new ForgeControl.ViewModels.PrinterViewModel(new PrinterConfig { Name = "Phone test", Host = host });
        var ask = new PhoneSliceStart("Phone test", process, new(), Infill: 25, Brim: "off");
        var r = await ClaudeSlicer.SliceAsync(printer, file, process, [filament], [2], PhoneSlicer.Changes(ask), supportsForMade: false, knownNames: true);
        var g = Assert.Single(r.Plates).Gcode;
        var s = ProjectConverter.GcodeSettings(g);
        Assert.Equal("25%", s["sparse_infill_density"]);
        Assert.Equal("no_brim", s["brim_type"]);
        Assert.NotEqual("Cool Plate", s["curr_bed_type"]);
        // Sliced as T0, moved to T2: the gcode changes to T2 and never uses T0 for the model.
        var text = File.ReadAllText(g);
        Assert.Matches(@"(?m)^T2\s*$", text);
        // The plate the Library keeps says T2 too, as the phone's slice records it.
        var plate = Assert.Single(PlateImporter.Read([g]));
        PhoneSlicer.HeadsFromMoves(plate, GcodeRemap.Permutation(new Dictionary<int, int> { [0] = 2 })!, PhoneSlicer.ListLength(g));
        Assert.Equal(2, Assert.Single(plate.Filaments).Tool);
    }

    [Fact]
    public void A_plate_is_recorded_on_the_heads_it_prints_from()
    {
        var perm = GcodeRemap.Permutation(new Dictionary<int, int> { [0] = 3, [1] = 1, [2] = 0 })!;
        ImportedPlate Plate() => new() { Filaments = { new() { Tool = 0, Type = "PLA" }, new() { Tool = 1, Type = "PLA" }, new() { Tool = 2, Type = "PETG" } } };

        // Three filaments: the gcode's lists couldn't be moved, so the plate's heads come from the move.
        var three = Plate();
        PhoneSlicer.HeadsFromMoves(three, perm, listLength: 3);
        Assert.Equal(new[] { (0, "PETG"), (1, "PLA"), (3, "PLA") }, three.Filaments.Select(f => (f.Tool, f.Type)));

        // Lists with an entry per head were moved with the gcode, so the plate read from it is right as it is.
        var four = Plate();
        PhoneSlicer.HeadsFromMoves(four, perm, listLength: 4);
        Assert.Equal(new[] { 0, 1, 2 }, four.Filaments.Select(f => f.Tool));
    }
}
