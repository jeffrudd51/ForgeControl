using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>A project with a model too big for the bed: found, cut, and the pieces put on plates.</summary>
public class SplitToFitTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fc-split-" + Guid.NewGuid().ToString("N")[..8]);

    public SplitToFitTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static readonly JsonObject U1 = new()
    {
        ["printable_area"] = new JsonArray("0x0", "270x0", "270x270", "0x270"),
        ["printable_height"] = "270",
    };

    static string Box(int id, double x0, double y0, double z0, double x1, double y1, double z1)
    {
        var v = new[] { (x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0), (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1) };
        int[][] f = { new[] { 0, 2, 1 }, new[] { 0, 3, 2 }, new[] { 4, 5, 6 }, new[] { 4, 6, 7 }, new[] { 0, 1, 5 }, new[] { 0, 5, 4 },
                      new[] { 1, 2, 6 }, new[] { 1, 6, 5 }, new[] { 2, 3, 7 }, new[] { 2, 7, 6 }, new[] { 3, 0, 4 }, new[] { 3, 4, 7 } };
        var sb = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<model unit=\"millimeter\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\" " +
                                   "xmlns:p=\"http://schemas.microsoft.com/3dmanufacturing/production/2015/06\" requiredextensions=\"p\">\n <resources>\n  <object id=\"" + id + "\" type=\"model\">\n   <mesh>\n    <vertices>\n");
        foreach (var (x, y, z) in v) sb.Append($"     <vertex x=\"{x}\" y=\"{y}\" z=\"{z}\"/>\n");
        sb.Append("    </vertices>\n    <triangles>\n");
        foreach (var t in f) sb.Append($"     <triangle v1=\"{t[0]}\" v2=\"{t[1]}\" v3=\"{t[2]}\"/>\n");
        sb.Append("    </triangles>\n   </mesh>\n  </object>\n </resources>\n <build/>\n</model>\n");
        return sb.ToString();
    }

    /// <summary>A Bambu Studio–style project: a 400 mm bar and a 20 mm cube on plate 1.</summary>
    string Project(bool twoParts = false, bool twoPlates = false)
    {
        var file = Path.Combine(_dir, "bar.3mf");
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        void Put(string name, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        var barComps = "<component p:path=\"/3D/Objects/bar_1.model\" objectid=\"1\" transform=\"1 0 0 0 1 0 0 0 1 0 0 0\"/>" +
                       (twoParts ? "<component p:path=\"/3D/Objects/cube_3.model\" objectid=\"3\" transform=\"1 0 0 0 1 0 0 0 1 0 0 30\"/>" : "");
        Put("3D/3dmodel.model",
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<model unit=\"millimeter\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\" " +
            "xmlns:p=\"http://schemas.microsoft.com/3dmanufacturing/production/2015/06\" requiredextensions=\"p\">\n" +
            " <metadata name=\"Application\">BambuStudio-02.01.00.59</metadata>\n <resources>\n" +
            $"  <object id=\"2\" type=\"model\">\n   <components>\n    {barComps}\n   </components>\n  </object>\n" +
            "  <object id=\"4\" type=\"model\">\n   <components>\n    <component p:path=\"/3D/Objects/cube_3.model\" objectid=\"3\" transform=\"1 0 0 0 1 0 0 0 1 0 0 0\"/>\n   </components>\n  </object>\n" +
            " </resources>\n <build>\n" +
            "  <item objectid=\"2\" transform=\"1 0 0 0 1 0 0 0 1 135 135 20\" printable=\"1\"/>\n" +
            $"  <item objectid=\"4\" transform=\"1 0 0 0 1 0 0 0 1 {(twoPlates ? 459 : 135)} {(twoPlates ? 135 : 220)} 10\" printable=\"1\"/>\n" +
            " </build>\n</model>\n");
        Put("3D/Objects/bar_1.model", Box(1, -200, -30, -20, 200, 30, 20));
        Put("3D/Objects/cube_3.model", Box(3, -10, -10, -10, 10, 10, 10));
        Put("3D/_rels/3dmodel.model.rels",
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">\n" +
            " <Relationship Target=\"/3D/Objects/bar_1.model\" Id=\"rel-1\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/>\n" +
            " <Relationship Target=\"/3D/Objects/cube_3.model\" Id=\"rel-2\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/>\n</Relationships>\n");
        Put("Metadata/model_settings.config",
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<config>\n" +
            "  <object id=\"2\">\n    <metadata key=\"name\" value=\"Bar\"/>\n    <metadata key=\"extruder\" value=\"2\"/>\n    <metadata key=\"sparse_infill_density\" value=\"5%\"/>\n" +
            "    <part id=\"1\" subtype=\"normal_part\">\n      <metadata key=\"name\" value=\"Bar\"/>\n      <metadata key=\"matrix\" value=\"1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1\"/>\n    </part>\n  </object>\n" +
            "  <object id=\"4\">\n    <metadata key=\"name\" value=\"Cube\"/>\n    <metadata key=\"extruder\" value=\"1\"/>\n" +
            "    <part id=\"1\" subtype=\"normal_part\">\n      <metadata key=\"name\" value=\"Cube\"/>\n    </part>\n  </object>\n" +
            "  <plate>\n    <metadata key=\"plater_id\" value=\"1\"/>\n    <metadata key=\"plater_name\" value=\"\"/>\n" +
            "    <model_instance>\n      <metadata key=\"object_id\" value=\"2\"/>\n      <metadata key=\"instance_id\" value=\"0\"/>\n    </model_instance>\n" +
            (twoPlates ? "  </plate>\n  <plate>\n    <metadata key=\"plater_id\" value=\"2\"/>\n    <metadata key=\"plater_name\" value=\"\"/>\n" : "") +
            "    <model_instance>\n      <metadata key=\"object_id\" value=\"4\"/>\n      <metadata key=\"instance_id\" value=\"0\"/>\n    </model_instance>\n" +
            "  </plate>\n</config>\n");
        Put("[Content_Types].xml", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">\n" +
            " <Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>\n" +
            " <Default Extension=\"model\" ContentType=\"application/vnd.ms-package.3dmanufacturing-3dmodel+xml\"/>\n</Types>\n");
        Put("_rels/.rels", "<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">\n" +
            " <Relationship Target=\"/3D/3dmodel.model\" Id=\"rel-1\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/>\n</Relationships>\n");
        Put("Metadata/project_settings.config", "{\"printable_area\":[\"0x0\",\"270x0\",\"270x270\",\"0x270\"],\"printer_model\":\"Bambu Lab X1 Carbon\"}");
        return file;
    }

    [Fact]
    public void Split_to_fit_is_not_offered_while_it_is_switched_off()
    {
        Assert.False(FeatureSwitch.SplitToFit);
        var message = ProjectConverter.TooBigMessage(Project(), U1);
        Assert.Contains("too big for the U1", message);
        Assert.DoesNotContain("Split to fit", message);
        var help = ForgeControl.Views.HelpText.Sections.SelectMany(s => s.Items).ToList();
        Assert.DoesNotContain(help, t => t.Contains("Split to fit") || t.Contains("flip print"));
    }

    /// <summary>
    /// Really converts: a plate with a 400 mm bar on it still goes into the Library (needs the slicer and a throwaway
    /// settings folder: FORGECONTROL_CONVERT_MACHINE, _PROCESS and _FILAMENT as in ConvertLiveTests).
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_model_too_big_for_the_bed_does_not_stop_the_conversion(bool twoPlates)
    {
        string? Env(string n) => Environment.GetEnvironmentVariable("FORGECONTROL_CONVERT_" + n) is { Length: > 0 } v ? v : null;
        if (Env("MACHINE") is not { } machine || Env("PROCESS") is not { } process || Env("FILAMENT") is not { } filament) return;
        var src = ProjectConverter.Inspect(Project(twoPlates: twoPlates));
        var r = await ProjectConverter.ConvertAsync(src, machine, process, [filament, filament]);
        Assert.Contains("Bar", r.Problem);
        Assert.Contains("too big", r.Problem);
        Assert.True(File.Exists(r.Project));
        Assert.Equal(2, ProjectConverter.CountModels(r.Project));      // nothing left out
        Assert.True(ProjectConverter.Inspect(r.Project).IsU1);
        // The good plate is sliced and keeps its own number.
        if (!twoPlates) Assert.Empty(r.Gcodes);
        else
        {
            Assert.Equal("plate_2.gcode", Path.GetFileName(Assert.Single(r.Gcodes)));
            Assert.Equal("Plate 2", Assert.Single(r.PlateNames));
            Assert.StartsWith("Plate 1 of 2: ", r.Problem);
        }
    }

    [Fact]
    public void A_model_too_big_for_the_bed_is_found()
    {
        var found = SplitToFit.Find(Project(), U1);
        var bar = Assert.Single(found);
        Assert.Equal("Bar", bar.Name);
        Assert.Equal(400, bar.X, 3);
        Assert.Null(bar.CantSplit);
    }

    [Fact]
    public void A_model_of_several_parts_is_left_alone()
    {
        var file = Project(twoParts: true);
        var bar = Assert.Single(SplitToFit.Find(file, U1));
        Assert.Contains("2 parts", bar.CantSplit);
        Assert.Throws<InvalidOperationException>(() => SplitToFit.Split(file, Path.Combine(_dir, "out.3mf"), U1));
    }

    [Fact]
    public void The_pieces_go_on_new_plates_and_everything_fits()
    {
        var src = Project();
        var dst = Path.Combine(_dir, "split.3mf");
        var result = SplitToFit.Split(src, dst, U1);
        Assert.Equal(1, result.Cut);

        // Nothing too big any more; plate 1 keeps the first piece and the cube, then part 2, then the pins.
        Assert.Empty(SplitToFit.Find(dst, U1));
        var info = ProjectConverter.Inspect(dst);
        Assert.Equal(new[] { "Plate 1", "Bar part 2", "Connector pins" }, info.PlateNames);

        using var zip = ZipFile.OpenRead(dst);
        var settings = new StreamReader(zip.GetEntry("Metadata/model_settings.config")!.Open()).ReadToEnd();
        Assert.Contains("value=\"Bar part 1\"", settings);
        Assert.Contains("value=\"Cube\"", settings);
        // Every piece keeps the bar's own settings (its colour, its infill).
        Assert.Equal(3, System.Text.RegularExpressions.Regex.Matches(settings, "key=\"extruder\" value=\"2\"").Count);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(settings, "key=\"sparse_infill_density\" value=\"5%\"").Count);
        Assert.NotNull(zip.GetEntry("3D/Objects/fc_split_1.model"));
        var rels = new StreamReader(zip.GetEntry("3D/_rels/3dmodel.model.rels")!.Open()).ReadToEnd();
        Assert.Contains("/3D/Objects/fc_split_3.model", rels);
    }
}
