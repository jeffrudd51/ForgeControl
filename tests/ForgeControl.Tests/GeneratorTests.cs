using System.IO;
using System.IO.Compression;
using System.Xml.Linq;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Generated models: text, the pieces of a box, and parts joined into one object in a slicer project.</summary>
public class GeneratorTests
{
    [Fact]
    public void Text_becomes_solid_boxes_of_the_right_size()
    {
        var (w, h) = TextMesh.Measure("Hi", 10);
        Assert.InRange(h, 9, 13);          // capitals 10 mm, plus the drawing margin
        Assert.InRange(w, 8, 16);
        var m = new Mesh();
        m.AddText("Hi", 0, 0, 0, 1, 10);
        Assert.True(m.Triangles > 0 && m.Triangles % 12 == 0);   // whole boxes only
        Assert.All(m.Faces.SelectMany(t => t), v => Assert.InRange(v.Z, 0, 1));
    }

    [Fact]
    public void A_box_and_its_lid_print_apart_and_the_label_goes_on_the_box()
    {
        var parts = Generators.Box(60, 40, 30, "Screws", "Segoe UI", twoColors: true);
        Assert.Equal(new[] { "box", "label", "lid" }, parts.Select(p => p.Name));
        Assert.Equal(new[] { "box", "box", "lid" }, parts.Select(p => p.Group));
        Assert.Equal(2, parts.Single(p => p.Name == "label").Filament);
    }

    [Fact]
    public void A_hinged_lid_prints_top_down_and_its_knuckles_line_up_with_the_boxs()
    {
        var parts = Generators.Box(60, 40, 30, "", "Segoe UI", twoColors: false, hinged: true);
        Assert.Equal(new[] { "box", "lid" }, parts.Select(p => p.Name));
        var lid = parts[1].Mesh;
        Assert.Equal(0, lid.Faces.SelectMany(t => t).Min(v => v.Z), 3);    // nothing below the plate
        // Turned back over onto the box, the lid's knuckles (behind the back wall, under the rim) are on the box's hinge
        // line: the same furthest point back and the same top.
        var closed = lid.Rotated180X(2 + 30 + 2.4);
        const double backWall = 40 + 4, rim = 2 + 30;
        var boxKnuckles = parts[0].Mesh.Faces.SelectMany(t => t).Where(v => v.Y > backWall + 0.2).ToList();
        var lidKnuckles = closed.Faces.SelectMany(t => t).Where(v => v.Y > backWall + 0.2 && v.Z < rim).ToList();
        Assert.Equal(boxKnuckles.Max(v => v.Y), lidKnuckles.Max(v => v.Y), 2);
        Assert.Equal(boxKnuckles.Max(v => v.Z), lidKnuckles.Max(v => v.Z), 2);
        Assert.True(boxKnuckles.Max(v => v.Z) < rim);   // under the lid, so it closes flat
    }

    [Fact]
    public void Two_color_letters_sit_on_the_plate_without_overlapping_it()
    {
        var parts = Generators.NamePlate("ABC", "", "Segoe UI", 10, border: false, twoColors: true);
        var plateTop = parts[0].Mesh.Faces.SelectMany(t => t).Max(v => v.Z);
        var lettersBottom = parts[1].Mesh.Faces.SelectMany(t => t).Min(v => v.Z);
        Assert.Equal(plateTop, lettersBottom, 3);
    }

    static string Project(string dir)
    {
        // The shape the slicer's command line writes: one object per STL, each a component pointing at its mesh.
        XNamespace c = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
        var model = new XDocument(new XElement(c + "model",
            new XElement(c + "resources",
                new XElement(c + "object", new XAttribute("id", "2"), new XElement(c + "components", new XElement(c + "component", new XAttribute("objectid", "1")))),
                new XElement(c + "object", new XAttribute("id", "4"), new XElement(c + "components", new XElement(c + "component", new XAttribute("objectid", "3")))),
                new XElement(c + "object", new XAttribute("id", "6"), new XElement(c + "components", new XElement(c + "component", new XAttribute("objectid", "5"))))),
            new XElement(c + "build",
                new XElement(c + "item", new XAttribute("objectid", "2")), new XElement(c + "item", new XAttribute("objectid", "4")), new XElement(c + "item", new XAttribute("objectid", "6")))));
        XElement Obj(string id, string name, string partId) => new("object", new XAttribute("id", id),
            new XElement("metadata", new XAttribute("key", "name"), new XAttribute("value", name)),
            new XElement("part", new XAttribute("id", partId), new XElement("metadata", new XAttribute("key", "name"), new XAttribute("value", name))));
        XElement Inst(string id) => new("model_instance", new XElement("metadata", new XAttribute("key", "object_id"), new XAttribute("value", id)));
        var settings = new XDocument(new XElement("config", Obj("2", "box.stl", "1"), Obj("4", "label.stl", "3"), Obj("6", "lid.stl", "5"),
            new XElement("plate", Inst("2"), Inst("4"), Inst("6"))));
        var file = Path.Combine(dir, "Box.3mf");
        using var zip = ZipFile.Open(file, ZipArchiveMode.Create);
        using (var s = zip.CreateEntry("3D/3dmodel.model").Open()) model.Save(s);
        using (var s = zip.CreateEntry("Metadata/model_settings.config").Open()) settings.Save(s);
        return file;
    }

    [Fact]
    public void Joining_keeps_groups_apart_and_gives_each_part_its_filament()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-3mf-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var file = Project(dir);
            var group = new Dictionary<string, string> { ["box.stl"] = "box", ["label.stl"] = "box", ["lid.stl"] = "lid" };
            Slicer3mf.JoinAsParts(file, n => group[n], n => n == "label.stl" ? 2 : 1);

            using var zip = ZipFile.OpenRead(file);
            XNamespace c = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
            var model = XDocument.Load(zip.GetEntry("3D/3dmodel.model")!.Open());
            var objects = model.Root!.Element(c + "resources")!.Elements(c + "object").ToList();
            Assert.Equal(new[] { "2", "6" }, objects.Select(o => o.Attribute("id")!.Value));                       // box (with label) and lid
            Assert.Equal(2, objects[0].Element(c + "components")!.Elements().Count());
            Assert.Equal(2, model.Root.Element(c + "build")!.Elements().Count());

            var cfg = XDocument.Load(zip.GetEntry("Metadata/model_settings.config")!.Open());
            var box = cfg.Root!.Elements("object").Single(o => o.Attribute("id")!.Value == "2");
            string Ext(XElement part) => part.Elements("metadata").Single(m => m.Attribute("key")!.Value == "extruder").Attribute("value")!.Value;
            Assert.Equal(new[] { "1", "2" }, box.Elements("part").Select(Ext));
            Assert.Equal(2, cfg.Root.Descendants("model_instance").Count());
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Joined_parts_go_in_the_order_asked_stand_on_the_plate_and_colouring_ones_add_no_plastic()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-3mf-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var file = Project(dir);
            XNamespace c = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";
            // As the slicer lays them out: the colour (box.stl here, first in the file) starts 2.52 mm up, so it was lowered.
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
            {
                XDocument m;
                using (var s = zip.GetEntry("3D/3dmodel.model")!.Open()) m = XDocument.Load(s);
                foreach (var (item, t) in m.Descendants(c + "item").Zip(["1 0 0 0 1 0 0 0 1 10 20 -2.52", "1 0 0 0 1 0 0 0 1 90 20 0", "1 0 0 0 1 0 0 0 1 50 90 0"]))
                    item.SetAttributeValue("transform", t);
                zip.GetEntry("3D/3dmodel.model")!.Delete();
                using var o = zip.CreateEntry("3D/3dmodel.model").Open();
                m.Save(o);
            }
            Slicer3mf.JoinAsParts(file, n => n == "lid.stl" ? "lid" : "puzzle", n => n == "box.stl" ? 2 : 1, n => n == "label.stl" ? 0 : 1, n => n == "box.stl");

            using var done = ZipFile.OpenRead(file);
            var model = XDocument.Load(done.GetEntry("3D/3dmodel.model")!.Open());
            var joined = model.Descendants(c + "object").Single(o => o.Descendants(c + "component").Count() == 2);
            Assert.Equal(new[] { "3", "1" }, joined.Descendants(c + "component").Select(x => x.Attribute("objectid")!.Value));
            Assert.Equal(new[] { "1 0 0 0 1 0 0 0 1 10 20 0", "1 0 0 0 1 0 0 0 1 50 90 0" }, model.Descendants(c + "item").Select(i => i.Attribute("transform")!.Value));
            var cfg = XDocument.Load(done.GetEntry("Metadata/model_settings.config")!.Open());
            var obj = cfg.Root!.Elements("object").Single(o => o.Elements("part").Count() == 2);
            string Ext(XElement e) => e.Elements("metadata").Single(m => m.Attribute("key")!.Value == "extruder").Attribute("value")!.Value;
            Assert.Equal(new[] { ("3", "1", null), ("1", "2", "modifier_part") }, obj.Elements("part").Select(p => (p.Attribute("id")!.Value, Ext(p), p.Attribute("subtype")?.Value)));
            Assert.Equal("1", Ext(obj));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_front_lit_picture_starts_and_stops_fast_and_is_not_ironed_whatever_the_profile()
    {
        System.Text.Json.Nodes.JsonObject P(string wall, string acc) => new()
        {
            ["ironing_type"] = "top", ["outer_wall_speed"] = new System.Text.Json.Nodes.JsonArray(wall, wall), ["outer_wall_acceleration"] = acc, ["default_acceleration"] = "4000",
        };
        var slow = P("40", "1500");
        ColorPhoto.FrontlitProcess(slow);
        Assert.Equal("no ironing", slow["ironing_type"]!.ToString());
        Assert.Equal(new[] { "150", "150" }, slow["outer_wall_speed"]!.AsArray().Select(v => v!.ToString()));
        Assert.Equal("8000", slow["outer_wall_acceleration"]!.ToString());
        Assert.Equal("10000", slow["default_acceleration"]!.ToString());
        // A profile that is faster already keeps its own.
        var fast = P("200", "9000");
        ColorPhoto.FrontlitProcess(fast);
        Assert.Equal(new[] { "200", "200" }, fast["outer_wall_speed"]!.AsArray().Select(v => v!.ToString()));
        Assert.Equal("9000", fast["outer_wall_acceleration"]!.ToString());
    }

    [Fact]
    public void A_color_pictures_stand_is_not_printed_solid()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-3mf-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            {
                var file = Project(dir);
                using (var zip = ZipFile.Open(file, ZipArchiveMode.Update))
                {
                    XDocument d;
                    using (var s = zip.GetEntry("Metadata/model_settings.config")!.Open()) d = XDocument.Load(s);
                    foreach (var v in d.Descendants().Attributes("value").Where(a => a.Value == "lid.stl")) v.Value = "stand.stl";
                    zip.GetEntry("Metadata/model_settings.config")!.Delete();
                    using var o = zip.CreateEntry("Metadata/model_settings.config").Open();
                    d.Save(o);
                }
                ColorPhoto.Finish(file, 0.08);
                using var done = ZipFile.OpenRead(file);
                var cfg = XDocument.Load(done.GetEntry("Metadata/model_settings.config")!.Open());
                string? Of(string id, string key) => cfg.Root!.Elements("object").Single(x => x.Attribute("id")!.Value == id).Elements("metadata")
                    .SingleOrDefault(m => m.Attribute("key")!.Value == key)?.Attribute("value")!.Value;
                Assert.Equal("15%", Of("6", "sparse_infill_density"));
                Assert.Equal("5", Of("6", "top_shell_layers"));
                Assert.Null(Of("2", "sparse_infill_density"));   // the picture stays solid
                Assert.All(new[] { "2", "4", "6" }, id => Assert.Equal("0.08", Of(id, "layer_height")));
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Separate_colour_parts_each_keep_their_own_filament()
    {
        // Colour parts are separate objects (one group each): the command line put all of them on filament 1, which made a
        // three-colour fox print in one colour.
        var dir = Path.Combine(Path.GetTempPath(), "fc-3mf-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var file = Project(dir);
            var filament = new Dictionary<string, int> { ["box.stl"] = 1, ["label.stl"] = 2, ["lid.stl"] = 3 };
            Slicer3mf.JoinAsParts(file, n => n, n => filament[n]);

            using var zip = ZipFile.OpenRead(file);
            var cfg = XDocument.Load(zip.GetEntry("Metadata/model_settings.config")!.Open());
            string Ext(XElement e) => e.Elements("metadata").Single(m => m.Attribute("key")!.Value == "extruder").Attribute("value")!.Value;
            var objects = cfg.Root!.Elements("object").ToList();
            Assert.Equal(3, objects.Count);                                                  // nothing joined
            Assert.Equal(new[] { "1", "2", "3" }, objects.Select(Ext));                      // the object's own, as the slicer lists it
            Assert.Equal(new[] { "1", "2", "3" }, objects.Select(o => Ext(o.Element("part")!)));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
