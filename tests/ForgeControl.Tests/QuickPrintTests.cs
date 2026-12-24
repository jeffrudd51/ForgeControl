using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Print in the slicer (no window, and a plain reason when it can't start), and what Print again starts from.</summary>
public class QuickPrintTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fc-quick-" + Guid.NewGuid().ToString("N")[..8]);
    public QuickPrintTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    /// <summary>A U1 without an ACE: what each toolhead holds comes from the printer. "" = empty.</summary>
    static PrinterViewModel U1(string state, params (string Type, string Rgba)[] heads)
    {
        var types = new JsonArray(); var colours = new JsonArray(); var exist = new JsonArray();
        for (var i = 0; i < 4; i++)
        {
            var (t, c) = i < heads.Length ? heads[i] : ("", "FFFFFFFF");
            types.Add(t.Length > 0 ? t : "NONE"); colours.Add(c); exist.Add(t.Length > 0);
        }
        var p = new PrinterViewModel(new PrinterConfig { Name = "Forge One", Host = "10.0.0.51" });
        p.Moonraker.InjectForTests(LinkState.Online, new Dictionary<string, JsonObject>
        {
            ["print_stats"] = new() { ["state"] = state },
            ["print_task_config"] = new() { ["filament_type"] = types, ["filament_color_rgba"] = colours, ["filament_exist"] = exist },
        }, new[] { "print_stats", "print_task_config" });
        p.RefreshForTests();
        return p;
    }

    static FilamentInfo Needs(int tool, string type, string colour = "#FF0000", double grams = 10) =>
        new() { Tool = tool, Type = type, Color = colour, Name = type, WeightG = grams };

    string Gcode(string printer, string name = "a.gcode")
    {
        var f = Path.Combine(_dir, name);
        File.WriteAllText(f, $"G28\nT0\nG1 X1\n; CONFIG_BLOCK_START\n; printer_settings_id = {printer}\n; print_settings_id = 0.20 Standard\n; CONFIG_BLOCK_END\n");
        return f;
    }

    [Fact]
    public void Print_in_the_slicer_goes_to_the_printer_picked_there_with_nothing_asked()
    {
        var p = U1("standby", ("PLA", "FF0000FF"));
        var v = QuickPrint.ForSlicer(Gcode("Forge One (0.4 nozzle)"), [Needs(0, "PLA")], [p], _ => "Forge One (0.4 nozzle)");
        Assert.Equal((QuickStop.None, ""), (v.Stop, v.Text));
        Assert.Same(p, v.Printer);
    }

    string Sliced(string name, double first, double height, double grams, string infill, string types = "") => Write(name,
        $"; max_z_height: {height.ToString(System.Globalization.CultureInfo.InvariantCulture)}\nT0\n;TYPE:Internal solid infill\n{types}G1 X1\n; total filament used [g] = {grams}\n" +
        $"; printer_settings_id = Forge One\n; initial_layer_print_height = {first.ToString(System.Globalization.CultureInfo.InvariantCulture)}\n; nozzle_diameter = 0.4,0.4,0.4,0.4\n; sparse_infill_density = {infill}\n");

    string Write(string name, string text) { var f = Path.Combine(_dir, name); File.WriteAllText(f, text); return f; }

    [Fact]
    public void A_plate_that_looks_right_gets_no_note()
    {
        Assert.Empty(PrintAdvice.For(Sliced("fine.gcode", 0.2, 40, 200, "15%")));
        Assert.Empty(PrintAdvice.For(Sliced("lithophane.gcode", 0.2, 2.92, 64, "100%")));               // flat: solid on purpose
        Assert.Empty(PrintAdvice.For(Sliced("small.gcode", 0.2, 30, 20, "100%")));
        Assert.Empty(PrintAdvice.For(Sliced("stand.gcode", 0.2, 13.48, 92, "100%", ";TYPE:Sparse infill\n")));   // its stand isn't solid
        Assert.Empty(PrintAdvice.For(Path.Combine(_dir, "missing.gcode")));
    }

    [Fact]
    public void A_thin_first_layer_and_a_big_solid_part_are_mentioned_and_it_still_prints()
    {
        var g = Sliced("both.gcode", 0.08, 13.48, 114, "100%");
        Assert.Equal(["the first layer is only 0.08 mm, so it may not stick", "it prints solid (100% infill), which takes much longer"], PrintAdvice.For(g));
        var v = QuickPrint.ForSlicer(g, [Needs(0, "PLA")], [U1("standby", ("PLA", "FF0000FF"))], _ => "Forge One");
        Assert.Equal(QuickStop.None, v.Stop);
        Assert.Equal("Note: the first layer is only 0.08 mm, so it may not stick; it prints solid (100% infill), which takes much longer.", v.Text);
    }

    [Fact]
    public void Text_across_two_reads_of_a_big_file_is_found()
    {
        // The sparse line sits right across the 1 MB read.
        var head = "; max_z_height: 20\n;";
        var g = Write("big.gcode", head + new string('x', (1 << 20) - head.Length - 9) + "\n;TYPE:Sparse infill\n" + new string('y', 200) +
            "\n; total filament used [g] = 100\n; initial_layer_print_height = 0.2\n; nozzle_diameter = 0.4\n; sparse_infill_density = 100%\n");
        Assert.Empty(PrintAdvice.For(g));
    }

    [Fact]
    public void Another_colour_of_the_right_material_still_prints_from_the_slicer()
    {
        var p = U1("standby", ("PLA", "0000FFFF"));
        Assert.Equal(QuickStop.None, QuickPrint.Check(p, [Needs(0, "PLA")]).Stop);
    }

    [Fact]
    public void An_empty_or_wrong_toolhead_is_named_and_only_the_ones_it_uses_count()
    {
        var p = U1("standby", ("PLA", "FF0000FF"), ("PETG", "FF0000FF"));
        var v = QuickPrint.Check(p, [Needs(0, "PLA"), Needs(1, "PLA"), Needs(2, "PLA")]);
        Assert.Equal(QuickStop.Filament, v.Stop);
        Assert.Contains("T1 has", v.Text);
        Assert.Contains("T2 is empty", v.Text);
        Assert.DoesNotContain("T0", v.Text);
        Assert.DoesNotContain("T3", v.Text);
    }

    [Fact]
    public void A_busy_printer_offers_the_queue()
    {
        var v = QuickPrint.Check(U1("printing", ("PLA", "FF0000FF")), [Needs(0, "PLA")]);
        Assert.Equal(QuickStop.Busy, v.Stop);
        Assert.Contains("busy", v.Text);
    }

    [Fact]
    public void A_profile_no_printer_or_two_printers_use_is_said_plainly()
    {
        var a = U1("standby", ("PLA", "FF0000FF"));
        var b = U1("standby", ("PLA", "FF0000FF"));
        var g = Gcode("Shared");
        Assert.Equal(QuickStop.Problem, QuickPrint.ForSlicer(g, [Needs(0, "PLA")], [a], _ => "Other").Stop);
        var two = QuickPrint.ForSlicer(g, [Needs(0, "PLA")], [a, b], _ => "Shared");
        Assert.Equal(QuickStop.Problem, two.Stop);
        Assert.Null(two.Printer);
    }

    // ---- what a plate printed with is kept ---------------------------------------------------------

    ProjectInfo Project(string root, string gcode) => ProjectStore.CreateFromPlates(root, "Bunny", PlateImporter.Read([gcode]), [], "");

    static RunPlate Ran(DateTime? at = null, bool again = false) => new() { Started = at ?? DateTime.Now, Again = again };

    /// <summary>A small slicer project: its settings, and a plate with its own bed type.</summary>
    string Model(string file, string bed, string temps = "\"60\"")
    {
        File.Delete(file);
        using var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create);
        foreach (var (name, text) in new[]
        {
            ("Metadata/project_settings.config", $"{{\"printer_settings_id\":\"Forge One\",\"print_settings_id\":\"0.20 Standard\",\"filament_settings_id\":[\"PLA\"],\"curr_bed_type\":\"{bed}\",\"cool_plate_temp\":[\"60\"],\"hot_plate_temp\":[\"60\"],\"textured_plate_temp\":[{temps}]}}"),
            ("Metadata/model_settings.config", "<config>\n  <plate>\n    <metadata key=\"plater_id\" value=\"1\"/>\n    <metadata key=\"bed_type\" value=\"Cool Plate\"/>\n  </plate>\n</config>"),
        })
            using (var w = new StreamWriter(zip.CreateEntry(name).Open())) w.Write(text);
        return file;
    }

    static string Entry(string file, string name)
    {
        using var zip = System.IO.Compression.ZipFile.OpenRead(file);
        using var r = new StreamReader(zip.GetEntry(name)!.Open());
        return r.ReadToEnd();
    }

    [Fact]
    public void Print_again_is_the_plate_as_it_printed_with_what_was_picked()
    {
        var model = Model(Path.Combine(_dir, "bunny.3mf"), "Textured PEI Plate");
        File.SetLastWriteTimeUtc(model, DateTime.UtcNow.AddHours(-3));
        var p = ProjectStore.CreateFromPlates(Path.Combine(_dir, "lib"), "Bunny", PlateImporter.Read([Gcode("Forge One")]), [model], "");
        Assert.Same(p, ProjectStore.AsPrinted(p, 0));                      // never printed: as it is
        var printed = File.ReadAllText(p.PlateGcode(0));
        var ran = Ran();
        (ran.Moves, ran.Process) = (new() { [0] = 2 }, "0.28 Draft");
        ProjectStore.RecordPrint(p.Folder, 0, "Forge One", 100, 100, "x.gcode", ran);
        Assert.True(ProjectStore.KeepPrint(p.Folder, 0));

        // Saved and sliced again in the slicer since, more times than it keeps backups.
        p = ProjectStore.Load(p.Folder)!;
        var file = ProjectStore.SlicerProjectFile(p)!;
        for (var i = 0; i < 7; i++)
        {
            ProjectStore.BackupModel(file);
            Model(file, "High Temp Plate");
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(i + 1));
        }
        p = ProjectStore.ReplacePlate(p, 0, PlateImporter.Read([Gcode("Second", "b.gcode")])[0]);
        p = ProjectStore.Load(p.Folder)!;

        var again = ProjectStore.AsPrinted(p, 0);
        Assert.True(again.IsAsPrinted);
        Assert.Equal(printed, File.ReadAllText(again.PlateGcode(0)));
        Assert.Contains("Textured PEI Plate", Entry(again.PrintedModel!, "Metadata/project_settings.config"));
        Assert.Null(Reslicer.SavedSince(again, 0));
        Assert.Equal(2, again.Plates[0].LastPrint!.Moves![0]);
        Assert.Equal("0.28 Draft", again.Plates[0].LastPrint!.Process);
        Assert.NotEqual(printed, File.ReadAllText(p.PlateGcode(0)));       // the project itself is untouched

        // Printed again on another printer: still the same plate, with the new picks.
        ProjectStore.RecordPrint(p.Folder, 0, "Forge Two", 100, 100, "x.gcode", Ran(again: true));
        Assert.True(ProjectStore.KeepPrint(p.Folder, 0));
        p = ProjectStore.Load(p.Folder)!;
        again = ProjectStore.AsPrinted(p, 0);
        Assert.Equal("Forge Two", p.LastPrinter(0));
        Assert.Equal(printed, File.ReadAllText(again.PlateGcode(0)));
        Assert.Null(again.Plates[0].LastPrint!.Moves);
        Assert.NotNull(again.PrintedModel);

        // The changed version printed: that's the one Print again has from now on.
        ProjectStore.RecordPrint(p.Folder, 0, "Forge One", 100, 100, "x.gcode", Ran(DateTime.Now.AddHours(1)));
        Assert.True(ProjectStore.KeepPrint(p.Folder, 0));
        p = ProjectStore.Load(p.Folder)!;
        again = ProjectStore.AsPrinted(p, 0);
        Assert.Equal(p.PlateGcode(0), again.PlateGcode(0));
        Assert.DoesNotContain("printed\\", p.Plates[0].LastPrint!.Gcode);
    }

    [Fact]
    public void An_older_project_opens_with_your_bed_type_not_the_designers()
    {
        var file = Model(Path.Combine(_dir, "goose.3mf"), "Cool Plate");
        ProjectConverter.UseYourBed(file);
        Assert.Contains("\"Textured PEI Plate\"", Entry(file, "Metadata/project_settings.config"));
        Assert.DoesNotContain("bed_type", Entry(file, "Metadata/model_settings.config"));
        Assert.Contains("plater_id", Entry(file, "Metadata/model_settings.config"));
        // A filament with no temperature for it: one the slicer takes, and Cool Plate last of all.
        ProjectConverter.UseYourBed(Model(file, "Cool Plate", "\"0\""));
        Assert.Contains("\"High Temp Plate\"", Entry(file, "Metadata/project_settings.config"));

        var p = ProjectStore.CreateFromPlates(Path.Combine(_dir, "lib"), "Goose", [], [file], "");
        Assert.False(ProjectStore.HasDesignersBed(ProjectStore.Load(p.Folder)!));   // new ones already have yours
        p.BedChosen = false;
        Assert.True(ProjectStore.HasDesignersBed(p));
        ProjectStore.BackupModel(ProjectStore.SlicerProjectFile(p)!);               // saved from the slicer
        Assert.False(ProjectStore.HasDesignersBed(p));
    }

    [Fact]
    public void The_slicer_starts_on_Prepare_offers_no_other_slicer_and_its_bed_type_is_used()
    {
        var old = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR");
        Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", _dir);
        try
        {
            var conf = Path.Combine(_dir, "OrcaSlicer.conf");
            Slicers.FitToForgeControl();                                    // a brand-new folder: the minimal settings file is written
            Assert.True(File.Exists(conf));
            var fresh = File.ReadAllText(conf);
            var freshJson = fresh[..(fresh.LastIndexOf('}') + 1)];
            var freshNode = JsonNode.Parse(freshJson)!;
            Assert.Equal(new[] { "app" }, freshNode.AsObject().Select(p => p.Key));
            Assert.Equal(new[] { "default_page", "skip_version" }, freshNode["app"]!.AsObject().Select(p => p.Key));
            Assert.Equal("1", freshNode["app"]!["default_page"]!.ToString());
            Assert.Equal("99", freshNode["app"]!["skip_version"]!.ToString());
            var freshSum = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(freshJson)));
            Assert.Equal($"{freshJson}\n# MD5 checksum {freshSum}\n", fresh);
            var stamp = File.GetLastWriteTimeUtc(conf);
            Slicers.FitToForgeControl();                                    // already right: the file is left alone
            Assert.Equal(stamp, File.GetLastWriteTimeUtc(conf));
            Assert.Equal(fresh, File.ReadAllText(conf));
            File.Delete(conf);
            foreach (var page in new[] { "\"default_page\": \"0\",\r\n\t\t\"skip_version\": \"\",\r\n\t\t", "" })
            {
                File.WriteAllText(conf, "{\r\n\t\"app\": {\r\n\t\t" + page + "\"x\": true\r\n\t},\r\n\t\"orca_presets\": [{\"machine\": \"Forge One\", \"curr_bed_type\": \"3\"}]\r\n}\r\n# MD5 checksum 00\r\n");
                Slicers.FitToForgeControl();
                var text = File.ReadAllText(conf);
                var json = text[..(text.LastIndexOf('}') + 1)];
                Assert.Equal("1", JsonNode.Parse(json)!["app"]!["default_page"]!.ToString());
                Assert.Equal("99", JsonNode.Parse(json)!["app"]!["skip_version"]!.ToString());
                Assert.Equal("True", JsonNode.Parse(json)!["app"]!["x"]!.ToString(), ignoreCase: true);
                var sum = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(json.Replace("\r\n", "\n"))));
                Assert.EndsWith($"}}\r\n# MD5 checksum {sum}\r\n", text);
            }
            var pla = new JsonObject { ["hot_plate_temp"] = new JsonArray("60"), ["textured_plate_temp"] = new JsonArray("60") };
            Assert.Equal("High Temp Plate", ProjectConverter.BedType("", "Forge One", [pla]));
            Assert.Equal("Textured PEI Plate", ProjectConverter.BedType("", "Forge Two", [pla]));
        }
        finally { Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", old); }
    }

    [Fact]
    public void A_good_print_keeps_its_gcode_even_when_the_plate_is_sliced_again()
    {
        var root = Path.Combine(_dir, "lib");
        var p = Project(root, Gcode("Forge One"));
        Assert.False(p.WasPrinted(0));
        ProjectStore.RecordPrint(p.Folder, 0, "Forge One", 100, 100, "x.gcode", Ran());
        Assert.True(ProjectStore.KeepPrint(p.Folder, 0));

        p = ProjectStore.Load(p.Folder)!;
        Assert.True(p.WasPrinted(0));
        Assert.Equal("Forge One", p.LastPrinter(0));
        Assert.Equal("", p.Plates[0].LastPrint!.Process);                   // as sliced
        Assert.Equal(p.PlateGcode(0), ProjectStore.PrintedFile(p, 0));      // no second copy while they're the same
        var printed = File.ReadAllText(p.PlateGcode(0));

        // Sliced again twice in the slicer: Print again still has the one that printed.
        foreach (var other in new[] { "Second", "Third" })
            p = ProjectStore.ReplacePlate(p, 0, PlateImporter.Read([Gcode(other, other + ".gcode")])[0]);
        p = ProjectStore.Load(p.Folder)!;
        Assert.NotEqual(printed, File.ReadAllText(p.PlateGcode(0)));
        Assert.Equal(printed, File.ReadAllText(ProjectStore.PrintedFile(p, 0)!));
    }

    [Fact]
    public void A_good_print_waits_for_Keep_and_Dont_keep_leaves_the_kept_one()
    {
        var p = Project(Path.Combine(_dir, "lib"), Gcode("Forge One"));
        var first = File.ReadAllText(p.PlateGcode(0));
        Assert.True(ProjectStore.RecordPrint(p.Folder, 0, "Forge One", 100, 100, "x.gcode", Ran()));
        p = ProjectStore.Load(p.Folder)!;
        Assert.False(p.WasPrinted(0));                                       // waiting: not kept until you say so
        Assert.NotNull(p.Plates[0].ToKeep);
        Assert.Same(p, ProjectStore.AsPrinted(p, 0));
        Assert.True(ProjectStore.KeepPrint(p.Folder, 0));
        p = ProjectStore.Load(p.Folder)!;
        Assert.True(p.WasPrinted(0));
        Assert.Null(p.Plates[0].ToKeep);
        Assert.False(ProjectStore.KeepPrint(p.Folder, 0));                   // nothing waits any more

        // Replaced while it printed again, and printed badly: Don't keep leaves the first one kept.
        File.SetLastWriteTimeUtc(p.PlateGcode(0), DateTime.UtcNow.AddHours(-2));
        var sentAt = DateTime.Now.AddHours(-1);
        p = ProjectStore.ReplacePlate(p, 0, PlateImporter.Read([Gcode("Second", "b.gcode")])[0]);
        Assert.True(ProjectStore.RecordPrint(p.Folder, 0, "Forge Two", 100, 100, "x.gcode", Ran(sentAt)));
        p = ProjectStore.Load(p.Folder)!;
        Assert.NotNull(p.Plates[0].ToKeep);
        var held = Path.Combine(p.Folder, p.Plates[0].ToKeep!.Gcode);
        Assert.True(File.Exists(held));
        ProjectStore.DontKeepPrint(p.Folder, 0);
        p = ProjectStore.Load(p.Folder)!;
        Assert.Null(p.Plates[0].ToKeep);
        Assert.False(File.Exists(held));
        Assert.Equal("Forge One", p.Plates[0].LastPrint!.Printer);
        Assert.Equal(first, File.ReadAllText(ProjectStore.PrintedFile(p, 0)!));
    }

    [Fact]
    public void A_plate_replaced_while_it_printed_keeps_the_one_that_printed()
    {
        var p = Project(Path.Combine(_dir, "lib"), Gcode("Forge One"));
        var printed = File.ReadAllText(p.PlateGcode(0));
        File.SetLastWriteTimeUtc(p.PlateGcode(0), DateTime.UtcNow.AddHours(-2));
        var sentAt = DateTime.Now.AddHours(-1);
        p = ProjectStore.ReplacePlate(p, 0, PlateImporter.Read([Gcode("Second", "b.gcode")])[0]);
        ProjectStore.RecordPrint(p.Folder, 0, "Forge One", 100, 100, "x.gcode", Ran(sentAt));
        Assert.True(ProjectStore.KeepPrint(p.Folder, 0));
        p = ProjectStore.Load(p.Folder)!;
        Assert.Equal(printed, File.ReadAllText(ProjectStore.PrintedFile(p, 0)!));
    }

    [Fact]
    public void A_shared_project_never_carries_what_it_printed_with()
    {
        var p = Project(Path.Combine(_dir, "lib"), Gcode("Forge One"));
        ProjectStore.RecordPrint(p.Folder, 0, "Forge One", 100, 100, "x.gcode", Ran());
        Assert.True(ProjectStore.KeepPrint(p.Folder, 0));
        p = ProjectStore.Load(p.Folder)!;
        var file = Path.Combine(_dir, "bunny" + ProjectShare.Extension);
        ProjectShare.Export(p, null, file);
        Assert.NotNull(p.Plates[0].LastPrint);
        using var zip = System.IO.Compression.ZipFile.OpenRead(file);
        using var r = new StreamReader(zip.GetEntry("project.json")!.Open());
        Assert.DoesNotContain("Forge One", r.ReadToEnd());
    }

    // ---- which plate a slicer plate is --------------------------------------------------------------

    [Fact]
    public void A_plate_from_the_slicer_goes_back_to_its_own_place()
    {
        ProjectInfo With(params string[] names) => new() { Plates = names.Select(n => new PlateInfo { Name = n }).ToList() };
        Assert.Equal(1, SlicerView.PlateIndex(With("Body", "Lid"), "Lid", 1, 5));
        Assert.Equal(1, SlicerView.PlateIndex(With("Body", "Lid"), "Plate 2", 2, 2));       // named in the Library only
        Assert.Equal(1, SlicerView.PlateIndex(With("Same", "Same"), "Same", 2, 2));
        Assert.Equal(0, SlicerView.PlateIndex(With("Plate 2", "Plate 1"), "Plate 2", 2, 2)); // printed in another order
        Assert.Equal(-1, SlicerView.PlateIndex(With("Plate 1"), "Plate 2", 2, 3));           // a new one
        Assert.Equal(-1, SlicerView.PlateIndex(With(), "Plate 1", 1, 1));
    }

    // ---- converted, with something to fix -----------------------------------------------------------

    [Fact]
    public void A_project_with_something_to_fix_is_kept_with_its_picture_and_no_plates()
    {
        var model = Path.Combine(_dir, "sign.3mf");
        using (var zip = System.IO.Compression.ZipFile.Open(model, System.IO.Compression.ZipArchiveMode.Create))
            foreach (var (name, bytes) in new[] { ("Metadata/project_settings.config", "{}"u8.ToArray()), ("Metadata/plate_1.png", new byte[] { 1, 2, 3 }) })
                using (var w = zip.CreateEntry(name).Open()) w.Write(bytes);
        var p = ProjectStore.CreateFromPlates(Path.Combine(_dir, "lib"), "Sign", [], [model], "", "Sign is too big for the plate.");
        p = ProjectStore.Load(p.Folder)!;
        Assert.Equal("Sign is too big for the plate.", p.ToFix);
        Assert.Equal([1, 2, 3], File.ReadAllBytes(p.CoverPath));
        Assert.NotNull(ProjectStore.SlicerProjectFile(p));
    }
}
