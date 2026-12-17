using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Fine detail on a smaller nozzle: process percentages and caps, height ranges, the span and plan line.</summary>
public class FineDetailTests
{
    static Nozzle Std(double size) => new(size, false);

    static string WriteProject(string dir, bool painted = false, string? existingRanges = null)
    {
        var file = Path.Combine(dir, painted ? "painted.3mf" : "project.3mf");
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        void Put(string name, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        const string core = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
        Put("3D/3dmodel.model", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <model unit="millimeter" xmlns="{core}" xmlns:p="http://schemas.microsoft.com/3dmanufacturing/production/2015/06" requiredextensions="p">
              <resources>
                <object id="2" type="model">
                  <components>
                    <component p:path="/3D/Objects/body.model" objectid="1" transform="1 0 0 0 1 0 0 0 1 0 0 0"/>
                    <component p:path="/3D/Objects/words.model" objectid="2" transform="1 0 0 0 1 0 0 0 1 0 0 2"/>
                  </components>
                </object>
              </resources>
              <build>
                <item objectid="2" transform="1 0 0 0 1 0 0 0 1 10 20 1.5"/>
              </build>
            </model>
            """);
        Put("3D/Objects/body.model", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <model unit="millimeter" xmlns="{core}">
              <resources>
                <object id="1" type="model">
                  <mesh><vertices>
                    <vertex x="0" y="0" z="0"/><vertex x="10" y="0" z="0"/>
                    <vertex x="0" y="10" z="0"/><vertex x="0" y="0" z="2"/>
                  </vertices></mesh>
                </object>
              </resources>
            </model>
            """);
        Put("3D/Objects/words.model", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <model unit="millimeter" xmlns="{core}">
              <resources>
                <object id="2" type="model">
                  <mesh><vertices>
                    <vertex x="0" y="0" z="0"/><vertex x="10" y="0" z="0"/>
                    <vertex x="0" y="5" z="0"/><vertex x="0" y="0" z="1"/>
                  </vertices></mesh>
                </object>
              </resources>
            </model>
            """);
        Put("Metadata/model_settings.config", painted
            ? """
              <?xml version="1.0" encoding="utf-8"?>
              <config>
                <object id="2" auto_drop="1">
                  <metadata key="name" value="Test"/>
                  <metadata key="extruder" value="1"/>
                  <part id="1" subtype="normal_part">
                    <metadata key="name" value="body"/>
                    <metadata key="extruder" value="1"/>
                  </part>
                </object>
                <plate>
                  <metadata key="plater_id" value="1"/>
                  <model_instance><metadata key="object_id" value="2"/><metadata key="instance_id" value="0"/></model_instance>
                </plate>
              </config>
              """
            : """
              <?xml version="1.0" encoding="utf-8"?>
              <config>
                <object id="2" auto_drop="1">
                  <metadata key="name" value="Test"/>
                  <metadata key="extruder" value="1"/>
                  <part id="1" subtype="normal_part">
                    <metadata key="name" value="body"/>
                    <metadata key="extruder" value="1"/>
                  </part>
                  <part id="2" subtype="normal_part">
                    <metadata key="name" value="words"/>
                    <metadata key="extruder" value="2"/>
                  </part>
                </object>
                <plate>
                  <metadata key="plater_id" value="1"/>
                  <model_instance><metadata key="object_id" value="2"/><metadata key="instance_id" value="0"/></model_instance>
                </plate>
              </config>
              """);
        if (existingRanges != null) Put("Metadata/layer_config_ranges.xml", existingRanges);
        return file;
    }

    static string TempDir(string tag)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"fc-{tag}-{Guid.NewGuid().ToString("N")[..6]}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    [Fact]
    public void A_ticked_part_with_transforms_gives_its_span_at_the_1_based_plate_object_number()
    {
        var dir = TempDir("fine-span");
        try
        {
            var file = WriteProject(dir);
            var span = FineDetail.Read(file, 1, new[] { 1 });   // tool 1 = filament 2 (the words)
            Assert.False(span.Painted);
            // The body: component z 0..2 + build z 1.5 = 1.5..3.5. The words: component z 2 + 1.5 = 3.5..4.5.
            Assert.Equal(3.5, span.Low, 4);
            Assert.Equal(4.5, span.High, 4);
            var range = Assert.Single(span.Ranges);
            Assert.Equal(1, range.Object);        // build item 1, not the 3mf object id 2
            Assert.Equal(3.3, range.MinZ, 4);     // 0.2 mm under the lowest point
            Assert.Equal(4.5, range.MaxZ, 4);

            // Filament 1 is the body: its span starts at the body's lowest point.
            var body = FineDetail.Read(file, 1, new[] { 0 });
            Assert.False(body.Painted);
            Assert.Equal(1.5, body.Low, 4);
            Assert.Equal(3.5, body.High, 4);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_painted_only_filament_covers_the_whole_object_height_and_says_so()
    {
        var dir = TempDir("fine-painted");
        try
        {
            var file = WriteProject(dir, painted: true);
            var span = FineDetail.Read(file, 1, new[] { 1 });
            Assert.True(span.Painted);
            Assert.Equal(1.5, span.Low, 4);
            Assert.Equal(4.5, span.High, 4);
            var range = Assert.Single(span.Ranges);
            Assert.Equal(1, range.Object);
            Assert.Equal(1.5, range.MinZ, 4);
            Assert.Equal(4.5, range.MaxZ, 4);
            Assert.Equal("The detail is painted on, so the whole model prints in 0.1 mm layers: slower.",
                FineDetail.PlanLine(2, 0.2, span.Painted, span.Low, span.High, 0.1));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Existing_ranges_are_kept_and_the_thinner_layer_height_wins_where_they_overlap()
    {
        var dir = TempDir("fine-ranges");
        try
        {
            const string existing = """
                <?xml version="1.0" encoding="utf-8"?>
                <objects>
                  <object id="1">
                    <range min_z="0" max_z="1">
                      <option opt_key="layer_height">0.2</option>
                    </range>
                    <range min_z="3" max_z="4">
                      <option opt_key="layer_height">0.05</option>
                    </range>
                  </object>
                </objects>
                """;
            var file = WriteProject(dir, existingRanges: existing);
            var span = FineDetail.Read(file, 1, new[] { 1 });
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
                FineDetail.WriteRanges(zip, span.Ranges, 0.1);

            using var read = ZipFile.OpenRead(file);
            using var s = read.GetEntry("Metadata/layer_config_ranges.xml")!.Open();
            var doc = XDocument.Load(s);
            var obj = doc.Root!.Elements("object").Single(o => (string?)o.Attribute("id") == "1");
            var ranges = obj.Elements("range").Select(r => new
            {
                Min = double.Parse((string)r.Attribute("min_z")!, System.Globalization.CultureInfo.InvariantCulture),
                Max = double.Parse((string)r.Attribute("max_z")!, System.Globalization.CultureInfo.InvariantCulture),
                Height = double.Parse(r.Elements("option").Single(o => (string?)o.Attribute("opt_key") == "layer_height").Value,
                                      System.Globalization.CultureInfo.InvariantCulture),
            }).ToList();

            Assert.Contains(ranges, r => Math.Abs(r.Min) < 1e-6 && Math.Abs(r.Max - 1) < 1e-6 && Math.Abs(r.Height - 0.2) < 1e-6);
            double LayerAt(double z)
            {
                var hit = ranges.Where(r => z >= r.Min - 1e-6 && z <= r.Max + 1e-6).ToList();
                Assert.NotEmpty(hit);
                return hit.Min(r => r.Height);
            }
            Assert.Equal(0.2, LayerAt(0.5), 6);
            Assert.Equal(0.05, LayerAt(3.5), 6);    // the existing thinner range wins
            Assert.Equal(0.1, LayerAt(4.2), 6);     // the new range covers 4.0..4.5
            Assert.All(ranges.Where(r => 3.5 >= r.Min && 3.5 <= r.Max), r => Assert.Equal(0.05, r.Height, 6));
            Assert.Equal(1, obj.Elements("range").Count(r => Math.Abs(double.Parse((string)r.Attribute("min_z")!, System.Globalization.CultureInfo.InvariantCulture) - 0) < 1e-6));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Percent_widths_and_caps_are_written_for_04_and_02_and_04_only_changes_nothing()
    {
        const string json = """
            {"line_width":"0.42","outer_wall_line_width":"0.42","inner_wall_line_width":"0.45",
             "initial_layer_line_width":"0.5","sparse_infill_line_width":"0.45",
             "internal_solid_infill_line_width":"0.42","support_line_width":"0.42",
             "top_surface_line_width":"0.42","bridge_line_width":"100%",
             "layer_height":"0.25","initial_layer_print_height":"0.25","keep":"x"}
            """;
        var cfg = (JsonObject)JsonNode.Parse(json)!;
        Assert.True(FineDetail.ApplyProcess(cfg, new List<Nozzle?> { Std(0.4), Std(0.2), Std(0.4), Std(0.4) }));
        Assert.Equal("105%", cfg["line_width"]!.GetValue<string>());
        Assert.Equal("105%", cfg["outer_wall_line_width"]!.GetValue<string>());
        Assert.Equal("112%", cfg["inner_wall_line_width"]!.GetValue<string>());
        Assert.Equal("125%", cfg["initial_layer_line_width"]!.GetValue<string>());
        Assert.Equal("105%", cfg["sparse_infill_line_width"]!.GetValue<string>());
        Assert.Equal("105%", cfg["internal_solid_infill_line_width"]!.GetValue<string>());
        Assert.Equal("105%", cfg["support_line_width"]!.GetValue<string>());
        Assert.Equal("105%", cfg["top_surface_line_width"]!.GetValue<string>());
        Assert.Equal("0", cfg["bridge_line_width"]!.GetValue<string>());
        Assert.Equal("0.2", cfg["layer_height"]!.GetValue<string>());
        Assert.Equal("0.2", cfg["initial_layer_print_height"]!.GetValue<string>());
        Assert.Equal("x", cfg["keep"]!.GetValue<string>());

        // A layer height already under the cap stays as it is.
        var lower = (JsonObject)JsonNode.Parse("""{"layer_height":"0.16","initial_layer_print_height":"0.25"}""")!;
        Assert.True(FineDetail.ApplyProcess(lower, new List<Nozzle?> { Std(0.4), Std(0.2) }));
        Assert.Equal("0.16", lower["layer_height"]!.GetValue<string>());
        Assert.Equal("0.2", lower["initial_layer_print_height"]!.GetValue<string>());

        // 0.4 only: nothing changes.
        var only = (JsonObject)JsonNode.Parse(json)!;
        var before = only.ToJsonString();
        Assert.False(FineDetail.ApplyProcess(only, new List<Nozzle?> { Std(0.4), Std(0.4), Std(0.4), Std(0.4) }));
        Assert.Equal(before, only.ToJsonString());
    }

    [Fact]
    public void The_plan_line_names_the_head_and_layers_and_warns_about_swaps_on_a_tall_side()
    {
        Assert.Equal("Text on T2 (0.2): thin layers from 3.0 to 4.0 mm.",
            FineDetail.PlanLine(2, 0.2, false, 3.0, 4.0, 0.1));
        Assert.Equal("Text on T2 (0.2): thin layers from 0.0 to 10.0 mm. " +
                     "The text runs up 10 mm of the side, so the heads swap on every layer there: about 100 swaps. Text on top is much faster.",
            FineDetail.PlanLine(2, 0.2, false, 0.0, 10.0, 0.1));
    }

    [Fact]
    public void Slicing_nozzles_follow_the_head_each_filament_prints_on()
    {
        var real = new List<Nozzle?> { Std(0.4), Std(0.4), Std(0.2), Std(0.4) };
        var toSmall = GcodeRemap.Permutation(new Dictionary<int, int> { [1] = 2 })!;
        var n1 = FineDetail.SlicingNozzles(real, toSmall);
        Assert.Equal(0.4, n1[0]!.Size, 4);
        Assert.Equal(0.2, n1[1]!.Size, 4);    // tool 1 will print on head 2 (the 0.2)
        Assert.Equal(0.4, n1[2]!.Size, 4);    // tool 2 goes to the freed head 1 (the 0.4)
        Assert.Equal(0.4, n1[3]!.Size, 4);

        var bodyToSmall = GcodeRemap.Permutation(new Dictionary<int, int> { [0] = 2 })!;
        var n0 = FineDetail.SlicingNozzles(real, bodyToSmall);
        Assert.Equal(0.2, n0[0]!.Size, 4);
        Assert.Equal(0.4, n0[1]!.Size, 4);
        Assert.Equal(0.4, n0[2]!.Size, 4);
    }

    static string WriteTwoPlateProject(string dir, string name, bool twoOnPlate1, bool copyOnPlate1 = false)
    {
        var file = Path.Combine(dir, name + ".3mf");
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        void Put(string entry, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        const string core = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
        var extraObject = twoOnPlate1 ? """
            <object id="11" type="model">
              <mesh><vertices><vertex x="0" y="0" z="0"/><vertex x="5" y="0" z="0"/>
              <vertex x="0" y="5" z="0"/><vertex x="0" y="0" z="1"/></vertices></mesh>
            </object>
            """ : "";
        var extraItem = (twoOnPlate1 ? """<item objectid="11" transform="1 0 0 0 1 0 0 0 1 20 0 0"/>""" : "") +
                        (copyOnPlate1 ? """<item objectid="10" transform="1 0 0 0 1 0 0 0 1 40 0 0"/>""" : "");
        var extraInstance = (twoOnPlate1 ? """<model_instance><metadata key="object_id" value="11"/><metadata key="instance_id" value="0"/></model_instance>""" : "") +
                            (copyOnPlate1 ? """<model_instance><metadata key="object_id" value="10"/><metadata key="instance_id" value="1"/></model_instance>""" : "");
        var extraCfg = twoOnPlate1 ? """
            <object id="11" auto_drop="1">
              <metadata key="name" value="plate1-b"/>
              <metadata key="extruder" value="1"/>
            </object>
            """ : "";
        Put("3D/3dmodel.model", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <model unit="millimeter" xmlns="{core}" xmlns:p="http://schemas.microsoft.com/3dmanufacturing/production/2015/06" requiredextensions="p">
              <resources>
                <object id="10" type="model">
                  <mesh><vertices><vertex x="0" y="0" z="0"/><vertex x="5" y="0" z="0"/>
                  <vertex x="0" y="5" z="0"/><vertex x="0" y="0" z="1"/></vertices></mesh>
                </object>
                {extraObject}
                <object id="20" type="model">
                  <mesh><vertices><vertex x="0" y="0" z="0"/><vertex x="5" y="0" z="0"/>
                  <vertex x="0" y="5" z="0"/><vertex x="0" y="0" z="1"/></vertices></mesh>
                </object>
                <object id="30" type="model">
                  <components>
                    <component p:path="/3D/Objects/body.model" objectid="1" transform="1 0 0 0 1 0 0 0 1 0 0 0"/>
                    <component p:path="/3D/Objects/words.model" objectid="2" transform="1 0 0 0 1 0 0 0 1 0 0 2"/>
                  </components>
                </object>
              </resources>
              <build>
                <item objectid="10" transform="1 0 0 0 1 0 0 0 1 0 0 0"/>
                {extraItem}
                <item objectid="20" transform="1 0 0 0 1 0 0 0 1 0 60 0"/>
                <item objectid="30" transform="1 0 0 0 1 0 0 0 1 10 0 1.5"/>
              </build>
            </model>
            """);
        Put("3D/Objects/body.model", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <model unit="millimeter" xmlns="{core}">
              <resources>
                <object id="1" type="model">
                  <mesh><vertices>
                    <vertex x="0" y="0" z="0"/><vertex x="10" y="0" z="0"/>
                    <vertex x="0" y="10" z="0"/><vertex x="0" y="0" z="2"/>
                  </vertices></mesh>
                </object>
              </resources>
            </model>
            """);
        Put("3D/Objects/words.model", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <model unit="millimeter" xmlns="{core}">
              <resources>
                <object id="2" type="model">
                  <mesh><vertices>
                    <vertex x="0" y="0" z="0"/><vertex x="10" y="0" z="0"/>
                    <vertex x="0" y="5" z="0"/><vertex x="0" y="0" z="1"/>
                  </vertices></mesh>
                </object>
              </resources>
            </model>
            """);
        Put("Metadata/model_settings.config", $"""
            <?xml version="1.0" encoding="utf-8"?>
            <config>
              <object id="10" auto_drop="1"><metadata key="name" value="plate1-a"/><metadata key="extruder" value="1"/></object>
              {extraCfg}
              <object id="20" auto_drop="1"><metadata key="name" value="plate2-a"/><metadata key="extruder" value="1"/></object>
              <object id="30" auto_drop="1">
                <metadata key="name" value="detail"/>
                <metadata key="extruder" value="1"/>
                <part id="1" subtype="normal_part"><metadata key="name" value="body"/><metadata key="extruder" value="1"/></part>
                <part id="2" subtype="normal_part"><metadata key="name" value="words"/><metadata key="extruder" value="2"/></part>
              </object>
              <plate>
                <metadata key="plater_id" value="1"/>
                <model_instance><metadata key="object_id" value="10"/><metadata key="instance_id" value="0"/></model_instance>
                {extraInstance}
              </plate>
              <plate>
                <metadata key="plater_id" value="2"/>
                <model_instance><metadata key="object_id" value="20"/><metadata key="instance_id" value="0"/></model_instance>
                <model_instance><metadata key="object_id" value="30"/><metadata key="instance_id" value="0"/></model_instance>
              </plate>
            </config>
            """);
        return file;
    }

    [Fact]
    public void On_plate_2_the_range_object_number_counts_all_build_items_of_the_project()
    {
        var dir = TempDir("fine-plates");
        try
        {
            var one = WriteTwoPlateProject(dir, "one", twoOnPlate1: false);
            var span1 = FineDetail.Read(one, 2, new[] { 1 });
            Assert.False(span1.Painted);
            var range1 = Assert.Single(span1.Ranges);
            Assert.Equal(3, range1.Object);   // plate 1 has 1 item; plate 2's second object is item 3
            Assert.Equal(3.3, range1.MinZ, 4);
            Assert.Equal(4.5, range1.MaxZ, 4);

            var two = WriteTwoPlateProject(dir, "two", twoOnPlate1: true);
            var span2 = FineDetail.Read(two, 2, new[] { 1 });
            var range2 = Assert.Single(span2.Ranges);
            Assert.Equal(4, range2.Object);   // plate 1 has 2 items; plate 2's second object is item 4
            Assert.Equal(3.3, range2.MinZ, 4);
            Assert.Equal(4.5, range2.MaxZ, 4);

            // A copy of plate 1's object is the same object to the slicer: it takes no number of its own.
            var copy = WriteTwoPlateProject(dir, "copy", twoOnPlate1: false, copyOnPlate1: true);
            Assert.Equal(3, Assert.Single(FineDetail.Read(copy, 2, new[] { 1 }).Ranges).Object);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Object_settings_in_the_project_copy_are_capped_and_scaled_like_the_process()
    {
        var dir = TempDir("fine-objects");
        try
        {
            var file = Path.Combine(dir, "copy.3mf");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            using (var w = new StreamWriter(zip.CreateEntry("Metadata/model_settings.config").Open(), new UTF8Encoding(false)))
                w.Write("""
                    <?xml version="1.0" encoding="utf-8"?>
                    <config>
                      <object id="1">
                        <metadata key="name" value="A"/>
                        <metadata key="layer_height" value="0.24"/>
                        <metadata key="initial_layer_print_height" value="0.28"/>
                        <metadata key="outer_wall_line_width" value="0.42"/>
                        <metadata key="inner_wall_line_width" value="0.45"/>
                        <part id="1">
                          <metadata key="layer_height" value="0.24"/>
                          <metadata key="top_surface_line_width" value="0.42"/>
                        </part>
                      </object>
                      <object id="2">
                        <metadata key="name" value="B"/>
                        <metadata key="extruder" value="1"/>
                      </object>
                    </config>
                    """);

            using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
                Assert.True(FineDetail.ApplyModelSettings(zip, new List<Nozzle?> { Std(0.4), Std(0.2), Std(0.4), Std(0.4) }));

            using (var zip = ZipFile.OpenRead(file))
            using (var s = zip.GetEntry("Metadata/model_settings.config")!.Open())
            {
                var doc = XDocument.Load(s);
                static string Val(XElement e, string key) =>
                    e.Elements("metadata").Single(m => (string?)m.Attribute("key") == key).Attribute("value")!.Value;
                var a = doc.Root!.Elements("object").Single(o => (string?)o.Attribute("id") == "1");
                Assert.Equal("0.2", Val(a, "layer_height"));
                Assert.Equal("0.2", Val(a, "initial_layer_print_height"));
                Assert.Equal("105%", Val(a, "outer_wall_line_width"));
                Assert.Equal("112%", Val(a, "inner_wall_line_width"));
                var part = a.Elements("part").Single();
                Assert.Equal("0.2", Val(part, "layer_height"));
                Assert.Equal("105%", Val(part, "top_surface_line_width"));

                var b = doc.Root!.Elements("object").Single(o => (string?)o.Attribute("id") == "2");
                Assert.Equal(2, b.Elements("metadata").Count());
                Assert.DoesNotContain(b.Elements("metadata"), m => (string?)m.Attribute("key") is "layer_height" or "outer_wall_line_width");
            }

            // 0.4 only: nothing changes.
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
                Assert.False(FineDetail.ApplyModelSettings(zip, new List<Nozzle?> { Std(0.4), Std(0.4) }));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ---- one real command-line slice in a throwaway folder -------------------------------------

    static async Task<(int Code, string Log)> RunSlicerAsync(string exe, string work, string data, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = work,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--datadir");
        psi.ArgumentList.Add(data);
        psi.ArgumentList.Add("--allow-newer-file");
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("The slicer didn't start.");
        var so = p.StandardOutput.ReadToEndAsync();
        var se = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new TimeoutException("The slicer took over 3 minutes."); }
        return (p.ExitCode, (await so) + "\n" + (await se));
    }

    [Fact]
    public async Task One_real_command_line_slice_puts_the_words_on_T1_at_021_and_thin_layers_only_under_them()
    {
        SlicerProfiles.Reload();
        var exe = SlicerProfiles.Exe;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                        "Programs", "ForgeControl", "slicer", "orca-slicer.exe");
            if (!File.Exists(fallback)) return;   // no slicer installed on this machine
            exe = fallback;
        }

        var dir = TempDir("fine-live");
        var oldExe = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_EXE");
        var oldData = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR");
        try
        {
            var work = Path.Combine(dir, "work");
            var data = Path.Combine(dir, "data");
            var outDir = Path.Combine(work, "out");
            Directory.CreateDirectory(work);
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(outDir);
            // The presets are read from the installed slicer, and every file it writes stays in the throwaway folder.
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", exe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", data);
            SlicerProfiles.Reload();

            // A two-part name plate: body on filament 1, lettering on filament 2.
            var parts = Generators.NamePlate("Hi", "", "Segoe UI", 8, border: false, twoColors: true);
            foreach (var part in parts) part.Mesh.WriteStl(Path.Combine(work, part.Name + ".stl"));

            const string machineName = "Snapmaker U1 (0.4 nozzle)";
            const string processName = "0.20 Standard @Snapmaker U1 (0.4 nozzle)";
            const string filamentName = "Generic PLA @U1 0.4 nozzle";
            var machine = SlicerProfiles.Flatten("machine", machineName);
            var process = SlicerProfiles.Flatten("process", processName);
            process["compatible_printers"] = new JsonArray(machineName);
            process["compatible_printers_condition"] = "";
            machine["curr_bed_type"] = "Textured PEI Plate";
            var fil1 = SlicerProfiles.Flatten("filament", filamentName);
            var fil2 = SlicerProfiles.Flatten("filament", filamentName);
            fil1["filament_colour"] = new JsonArray("#E06C48");
            fil2["filament_colour"] = new JsonArray("#2E86DE");
            var machineFile = Path.Combine(work, "machine.json");
            var processFile = Path.Combine(work, "process.json");
            var fil1File = Path.Combine(work, "fil1.json");
            var fil2File = Path.Combine(work, "fil2.json");
            File.WriteAllText(machineFile, machine.ToJsonString());
            File.WriteAllText(processFile, process.ToJsonString());
            File.WriteAllText(fil1File, fil1.ToJsonString());
            File.WriteAllText(fil2File, fil2.ToJsonString());

            var layout = Stopwatch.StartNew();
            var lay = await RunSlicerAsync(exe, work, data, new[]
            {
                "--load-settings", $"{machineFile};{processFile}",
                "--load-filaments", $"{fil1File};{fil2File}",
                "--arrange", "1",
                "--export-3mf", "FDTest.3mf",
                "--outputdir", work,
                Path.Combine(work, "plate.stl"), Path.Combine(work, "lettering.stl"),
            });
            layout.Stop();
            Assert.True(lay.Code == 0, $"layout failed (code {lay.Code}): {lay.Log}");
            var project = Path.Combine(work, "FDTest.3mf");
            Assert.True(File.Exists(project), "The slicer didn't write the project.");

            Slicer3mf.JoinAsParts(project, _ => "plate", n => n.StartsWith("plate", StringComparison.OrdinalIgnoreCase) ? 1 : 2);

            var nozzles = new List<Nozzle?> { Std(0.4), Std(0.2), Std(0.4), Std(0.4) };
            JsonObject originalCfg;
            using (var zip = ZipFile.OpenRead(project))
            using (var r = new StreamReader(zip.GetEntry("Metadata/project_settings.config")!.Open()))
                originalCfg = (JsonObject)JsonNode.Parse(r.ReadToEnd())!;
            var configured = Path.Combine(work, "configured.3mf");
            ProjectConverter.ApplyPresets(project, configured, originalCfg, machineName, processName,
                                          new[] { filamentName, filamentName }, doProcess: true, doFilaments: true);
            var span = FineDetail.Read(configured, 1, new[] { 1 });
            Assert.False(span.Painted);
            Assert.Equal(3.0, span.Low, 1);
            Assert.Equal(4.2, span.High, 1);
            var range = Assert.Single(span.Ranges);
            Assert.Equal(1, range.Object);
            Assert.Equal(2.8, range.MinZ, 1);   // 0.2 mm under the detail's lowest point
            Assert.Equal(4.2, range.MaxZ, 1);

            using (var zip = ZipFile.Open(configured, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("Metadata/project_settings.config")!;
                JsonObject cfg;
                using (var r = new StreamReader(entry.Open())) cfg = (JsonObject)JsonNode.Parse(r.ReadToEnd())!;
                Assert.True(FineDetail.ApplyProcess(cfg, nozzles));
                entry.Delete();
                using (var w = new StreamWriter(zip.CreateEntry("Metadata/project_settings.config", CompressionLevel.Optimal).Open(), new UTF8Encoding(false)))
                    w.Write(cfg.ToJsonString());
                FineDetail.WriteRanges(zip, span.Ranges, 0.1);
            }

            var fineMachine = SlicerProfiles.Flatten("machine", machineName);
            NozzleSetup.Apply(fineMachine, nozzles);
            var fineMachineFile = Path.Combine(work, "machine_fine.json");
            File.WriteAllText(fineMachineFile, fineMachine.ToJsonString());

            var slice = Stopwatch.StartNew();
            var sliced = await RunSlicerAsync(exe, work, data, new[]
            {
                "--slice", "0",
                "--load-settings", fineMachineFile,
                "--outputdir", outDir,
                configured,
            });
            slice.Stop();
            Assert.True(sliced.Code == 0, $"slice failed (code {sliced.Code}): {sliced.Log}");
            var gcode = Directory.GetFiles(outDir, "*.gcode").FirstOrDefault();
            Assert.NotNull(gcode);
            Console.WriteLine($"Fine detail live slice: layout {layout.Elapsed.TotalSeconds:0.0}s, slice {slice.Elapsed.TotalSeconds:0.0}s");

            int tool = -1;
            double z = 0;
            var t1Widths = new List<double>();
            var t0Widths = new List<double>();
            var thinZ = new List<double>();
            var heightsAtZ = new Dictionary<double, HashSet<double>>();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var line in File.ReadLines(gcode!))
            {
                if (line.Length > 1 && line[0] == 'T' && int.TryParse(line.AsSpan(1), out var t)) tool = t;
                else if (line.StartsWith(";Z:", StringComparison.Ordinal) &&
                         double.TryParse(line[3..], System.Globalization.NumberStyles.Float, inv, out var zz)) z = zz;
                else if (line.StartsWith(";HEIGHT:", StringComparison.Ordinal) &&
                         double.TryParse(line[8..], System.Globalization.NumberStyles.Float, inv, out var h))
                {
                    if (!heightsAtZ.TryGetValue(z, out var hs)) heightsAtZ[z] = hs = new HashSet<double>();
                    hs.Add(h);
                    if (Math.Abs(h - 0.1) < 0.02) thinZ.Add(z);
                }
                else if (line.StartsWith(";WIDTH:", StringComparison.Ordinal) &&
                         double.TryParse(line[7..], System.Globalization.NumberStyles.Float, inv, out var w))
                {
                    if (tool == 1) t1Widths.Add(w);
                    else if (tool == 0) t0Widths.Add(w);
                }
            }
            Assert.NotEmpty(t1Widths);
            Assert.NotEmpty(t0Widths);
            // The words' usual line width is about 0.21 mm (105% of the 0.2 nozzle), not 0.42.
            static double Mode(IEnumerable<double> values, double step) =>
                values.GroupBy(v => Math.Round(v / step)).OrderByDescending(g => g.Count()).First().Key * step;
            Assert.InRange(Mode(t1Widths, 0.01), 0.20, 0.23);
            Assert.InRange(Mode(t0Widths, 0.01), 0.40, 0.44);
            Assert.Contains(t1Widths, w => Math.Abs(w - 0.21) < 0.01);

            // 0.1 mm layers only inside the words' height range (0.2 mm under them to their top).
            Assert.NotEmpty(thinZ);
            Assert.All(thinZ, zz => Assert.InRange(zz, range.MinZ - 0.01, range.MaxZ + 0.01));
            Assert.Contains(thinZ, zz => zz >= span.Low - 0.11 && zz <= span.High + 0.01);
            // Every layer below the range is at 0.2 mm (not 0.1).
            foreach (var (zz, hs) in heightsAtZ.Where(kv => kv.Key < range.MinZ - 0.05))
                Assert.DoesNotContain(hs, h => Math.Abs(h - 0.1) < 0.02);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", oldExe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", oldData);
            SlicerProfiles.Reload();
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    /// <summary>Adds a plain object on plate 1 so the project has two plates and the detail object is build item 2.</summary>
    static void MakeTwoPlateProject(string project)
    {
        using var zip = ZipFile.Open(project, ZipArchiveMode.Update);
        XDocument Load(string name)
        {
            using var s = zip.GetEntry(name)!.Open();
            return XDocument.Load(s);
        }
        void Save(string name, XDocument doc)
        {
            zip.GetEntry(name)?.Delete();
            using var w = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
            doc.Save(w);
        }

        var model = Load("3D/3dmodel.model");
        var root = model.Root!;
        var ns = root.Name.Namespace;
        var resources = root.Elements().First(e => e.Name.LocalName == "resources");
        var build = root.Elements().First(e => e.Name.LocalName == "build");
        var maxId = resources.Elements().Where(e => e.Name.LocalName == "object")
            .Select(o => int.TryParse((string?)o.Attribute("id"), out var v) ? v : 0).DefaultIfEmpty(0).Max();
        var id = (maxId + 1).ToString();
        resources.Add(new XElement(ns + "object", new XAttribute("id", id), new XAttribute("type", "model"),
            new XElement(ns + "mesh",
                new XElement(ns + "vertices",
                    new XElement(ns + "vertex", new XAttribute("x", "0"), new XAttribute("y", "0"), new XAttribute("z", "0")),
                    new XElement(ns + "vertex", new XAttribute("x", "10"), new XAttribute("y", "0"), new XAttribute("z", "0")),
                    new XElement(ns + "vertex", new XAttribute("x", "0"), new XAttribute("y", "10"), new XAttribute("z", "0")),
                    new XElement(ns + "vertex", new XAttribute("x", "0"), new XAttribute("y", "0"), new XAttribute("z", "10"))),
                new XElement(ns + "triangles",
                    new XElement(ns + "triangle", new XAttribute("v1", "0"), new XAttribute("v2", "2"), new XAttribute("v3", "1")),
                    new XElement(ns + "triangle", new XAttribute("v1", "0"), new XAttribute("v2", "1"), new XAttribute("v3", "3")),
                    new XElement(ns + "triangle", new XAttribute("v1", "0"), new XAttribute("v2", "3"), new XAttribute("v3", "2")),
                    new XElement(ns + "triangle", new XAttribute("v1", "1"), new XAttribute("v2", "2"), new XAttribute("v3", "3"))))));
        var items = build.Elements().Where(e => e.Name.LocalName == "item").ToList();
        foreach (var it in items) it.Remove();
        build.Add(new XElement(ns + "item", new XAttribute("objectid", id),
            new XAttribute("transform", "1 0 0 0 1 0 0 0 1 20 20 0")));
        // The project's existing object moves to plate 2: plates sit side by side, 1.2 bed widths apart (270 * 1.2).
        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var it in items)
        {
            var m = ((string?)it.Attribute("transform") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (m.Count == 12 && double.TryParse(m[9], System.Globalization.NumberStyles.Float, inv, out var tx))
            {
                m[9] = (tx + 270 * 1.2).ToString("0.###", inv);
                it.SetAttributeValue("transform", string.Join(" ", m));
            }
            build.Add(it);
        }
        Save("3D/3dmodel.model", model);

        var settings = Load("Metadata/model_settings.config");
        var sr = settings.Root!;
        var firstObj = sr.Elements("object").First();
        firstObj.AddBeforeSelf(new XElement("object", new XAttribute("id", id), new XAttribute("auto_drop", "1"),
            new XElement("metadata", new XAttribute("key", "name"), new XAttribute("value", "dummy")),
            new XElement("metadata", new XAttribute("key", "extruder"), new XAttribute("value", "1"))));
        var oldPlate = sr.Elements("plate").First();
        var newPlate = new XElement(oldPlate);
        void Set(XElement parent, string key, string value)
        {
            var md = parent.Elements("metadata").FirstOrDefault(m => (string?)m.Attribute("key") == key);
            if (md != null) md.SetAttributeValue("value", value);
        }
        Set(oldPlate, "plater_id", "2");
        Set(newPlate, "plater_id", "1");
        foreach (var extra in newPlate.Elements("model_instance").Skip(1).ToList()) extra.Remove();
        foreach (var mi in newPlate.Elements("model_instance"))
        {
            Set(mi, "object_id", id);
            Set(mi, "instance_id", "0");
            Set(mi, "identify_id", "987654321");
        }
        oldPlate.AddBeforeSelf(newPlate);
        Save("Metadata/model_settings.config", settings);
    }

    [Fact]
    public async Task One_real_command_line_slice_of_plate_2_puts_thin_layers_on_the_words_object()
    {
        SlicerProfiles.Reload();
        var exe = SlicerProfiles.Exe;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                        "Programs", "ForgeControl", "slicer", "orca-slicer.exe");
            if (!File.Exists(fallback)) return;
            exe = fallback;
        }

        var dir = TempDir("fine-live2");
        var oldExe = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_EXE");
        var oldData = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR");
        try
        {
            var work = Path.Combine(dir, "work");
            var data = Path.Combine(dir, "data");
            var outDir = Path.Combine(work, "out");
            Directory.CreateDirectory(work);
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(outDir);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", exe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", data);
            SlicerProfiles.Reload();

            var parts = Generators.NamePlate("Hi", "", "Segoe UI", 8, border: false, twoColors: true);
            foreach (var part in parts) part.Mesh.WriteStl(Path.Combine(work, part.Name + ".stl"));

            const string machineName = "Snapmaker U1 (0.4 nozzle)";
            const string processName = "0.20 Standard @Snapmaker U1 (0.4 nozzle)";
            const string filamentName = "Generic PLA @U1 0.4 nozzle";
            var machine = SlicerProfiles.Flatten("machine", machineName);
            var process = SlicerProfiles.Flatten("process", processName);
            process["compatible_printers"] = new JsonArray(machineName);
            process["compatible_printers_condition"] = "";
            machine["curr_bed_type"] = "Textured PEI Plate";
            var fil1 = SlicerProfiles.Flatten("filament", filamentName);
            var fil2 = SlicerProfiles.Flatten("filament", filamentName);
            fil1["filament_colour"] = new JsonArray("#E06C48");
            fil2["filament_colour"] = new JsonArray("#2E86DE");
            var machineFile = Path.Combine(work, "machine.json");
            var processFile = Path.Combine(work, "process.json");
            var fil1File = Path.Combine(work, "fil1.json");
            var fil2File = Path.Combine(work, "fil2.json");
            File.WriteAllText(machineFile, machine.ToJsonString());
            File.WriteAllText(processFile, process.ToJsonString());
            File.WriteAllText(fil1File, fil1.ToJsonString());
            File.WriteAllText(fil2File, fil2.ToJsonString());

            var lay = await RunSlicerAsync(exe, work, data, new[]
            {
                "--load-settings", $"{machineFile};{processFile}",
                "--load-filaments", $"{fil1File};{fil2File}",
                "--arrange", "1",
                "--export-3mf", "FDTest2.3mf",
                "--outputdir", work,
                Path.Combine(work, "plate.stl"), Path.Combine(work, "lettering.stl"),
            });
            Assert.True(lay.Code == 0, $"layout failed (code {lay.Code}): {lay.Log}");
            var project = Path.Combine(work, "FDTest2.3mf");
            Assert.True(File.Exists(project), "The slicer didn't write the project.");
            Slicer3mf.JoinAsParts(project, _ => "plate", n => n.StartsWith("plate", StringComparison.OrdinalIgnoreCase) ? 1 : 2);
            MakeTwoPlateProject(project);

            JsonObject originalCfg;
            using (var zip = ZipFile.OpenRead(project))
            using (var r = new StreamReader(zip.GetEntry("Metadata/project_settings.config")!.Open()))
                originalCfg = (JsonObject)JsonNode.Parse(r.ReadToEnd())!;
            var configured = Path.Combine(work, "configured.3mf");
            ProjectConverter.ApplyPresets(project, configured, originalCfg, machineName, processName,
                                          new[] { filamentName, filamentName }, doProcess: true, doFilaments: true);
            var span = FineDetail.Read(configured, 2, new[] { 1 });
            Assert.False(span.Painted);
            Assert.Equal(3.0, span.Low, 1);
            Assert.Equal(4.2, span.High, 1);
            var range = Assert.Single(span.Ranges);
            Assert.Equal(2, range.Object);   // project-wide build item 2, not plate 2's own 1
            Assert.Equal(2.8, range.MinZ, 1);
            Assert.Equal(4.2, range.MaxZ, 1);

            var nozzles = new List<Nozzle?> { Std(0.4), Std(0.2), Std(0.4), Std(0.4) };
            using (var zip = ZipFile.Open(configured, ZipArchiveMode.Update))
            {
                var entry = zip.GetEntry("Metadata/project_settings.config")!;
                JsonObject cfg;
                using (var r = new StreamReader(entry.Open())) cfg = (JsonObject)JsonNode.Parse(r.ReadToEnd())!;
                Assert.True(FineDetail.ApplyProcess(cfg, nozzles));
                entry.Delete();
                using (var w = new StreamWriter(zip.CreateEntry("Metadata/project_settings.config", CompressionLevel.Optimal).Open(), new UTF8Encoding(false)))
                    w.Write(cfg.ToJsonString());
                FineDetail.ApplyModelSettings(zip, nozzles);
                FineDetail.WriteRanges(zip, span.Ranges, 0.1);
            }

            var fineMachine = SlicerProfiles.Flatten("machine", machineName);
            NozzleSetup.Apply(fineMachine, nozzles);
            var fineMachineFile = Path.Combine(work, "machine_fine.json");
            File.WriteAllText(fineMachineFile, fineMachine.ToJsonString());
            var sliced = await RunSlicerAsync(exe, work, data, new[]
            {
                "--slice", "2",
                "--load-settings", fineMachineFile,
                "--outputdir", outDir,
                configured,
            });
            Assert.True(sliced.Code == 0, $"plate 2 slice failed (code {sliced.Code}): {sliced.Log} / {ProjectConverter.SlicerReason(work)}");
            var gcode = Directory.GetFiles(outDir, "*.gcode").FirstOrDefault();
            Assert.NotNull(gcode);

            double z = 0;
            var thinZ = new List<double>();
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var line in File.ReadLines(gcode!))
            {
                if (line.StartsWith(";Z:", StringComparison.Ordinal) &&
                    double.TryParse(line[3..], System.Globalization.NumberStyles.Float, inv, out var zz)) z = zz;
                else if (line.StartsWith(";HEIGHT:", StringComparison.Ordinal) &&
                         double.TryParse(line[8..], System.Globalization.NumberStyles.Float, inv, out var h) &&
                         Math.Abs(h - 0.1) < 0.02)
                    thinZ.Add(z);
            }
            Assert.NotEmpty(thinZ);
            Assert.All(thinZ, zz => Assert.InRange(zz, range.MinZ - 0.01, range.MaxZ + 0.01));
            Assert.Contains(thinZ, zz => zz >= span.Low - 0.11 && zz <= span.High + 0.01);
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
