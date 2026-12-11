using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

public class SculptTests
{
    static Sculpt.Model Model(string shapes, bool flat = false, double smooth = 0, double detail = 0.5) =>
        Sculpt.Parse((JsonArray)JsonNode.Parse(shapes)!, smooth, flat, detail);

    [Fact]
    public void A_sphere_comes_out_round_closed_and_facing_out()
    {
        var mesh = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,20],"radius":10}]"""));
        var want = 4.0 / 3 * Math.PI * 1000;
        Assert.InRange(mesh.Volume, want * 0.98, want * 1.02);   // positive: the triangles face outwards
        Assert.InRange((mesh.Max - mesh.Min).X, 19.6, 20.4);
        Assert.Single(mesh.Pieces());
        // Closed: every edge is shared by exactly two triangles, in opposite directions.
        var edges = new Dictionary<(int, int), int>();
        foreach (var (a, b, c) in mesh.Triangles)
            foreach (var e in new[] { (a, b), (b, c), (c, a) })
                edges[e] = edges.GetValueOrDefault(e) + 1;
        Assert.All(edges, e => { Assert.Equal(1, e.Value); Assert.True(edges.ContainsKey((e.Key.Item2, e.Key.Item1))); });
    }

    [Fact]
    public void A_flat_bottom_cuts_at_the_bed()
    {
        var mesh = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,5],"radius":10}]""", flat: true));
        Assert.InRange(mesh.Min.Z, -0.01, 0.05);
        Assert.InRange(mesh.Max.Z, 14.6, 15.4);
    }

    [Fact]
    public void Shapes_apart_are_separate_pieces_and_a_blend_joins_them()
    {
        const string two = """[{"type":"sphere","center":[0,0,20],"radius":5},{"type":"sphere","center":[11,0,20],"radius":5}]""";
        Assert.Equal(2, Sculpt.Build(Model(two)).Pieces().Count);
        Assert.Single(Sculpt.Build(Model(two, smooth: 4)).Pieces());
    }

    [Fact]
    public void Subtracting_carves_and_every_shape_type_builds()
    {
        var hole = Sculpt.Build(Model("""
            [{"type":"box","center":[0,0,10],"size":[20,20,20],"round":2},
             {"type":"cylinder","from":[0,0,-1],"to":[0,0,21],"radius":4,"subtract":true}]
            """));
        var solid = 8000 - 8 * 4 * (4 - Math.PI) - Math.PI * 16 * 20;   // the box (round edges cost a little more) less the hole
        Assert.InRange(hole.Volume, solid * 0.95, solid * 1.03);

        var all = Sculpt.Build(Model("""
            [{"type":"ellipsoid","center":[0,0,20],"radii":[12,8,15],"rotate":[0,20,0]},
             {"type":"capsule","from":[10,0,20],"to":[25,0,30],"radius":4,"radius_to":2},
             {"type":"torus","center":[0,0,40],"radius":6,"thickness":2,"rotate":[90,0,0]}]
            """, smooth: 3));
        Assert.Single(all.Pieces());
        Assert.True(all.Volume > 0);
    }

    [Fact]
    public void Cones_wedges_and_tubes_have_the_right_size()
    {
        var cone = Sculpt.Build(Model("""[{"type":"cone","from":[0,0,5],"to":[0,0,25],"radius":10}]"""));
        Assert.InRange(cone.Volume, Math.PI * 100 * 20 / 3 * 0.97, Math.PI * 100 * 20 / 3 * 1.03);
        Assert.InRange(cone.Max.Z, 24.5, 25.3);

        var wedge = Sculpt.Build(Model("""[{"type":"wedge","center":[0,0,20],"size":[20,10,30]}]"""));
        Assert.InRange(wedge.Volume, 3000 * 0.96, 3000 * 1.04);
        Assert.InRange((wedge.Max - wedge.Min).X, 19.5, 20.5);

        var tube = Sculpt.Build(Model("""[{"type":"tube","points":[[0,0,10],[20,0,10]],"radius":3}]"""));
        var want = Math.PI * 9 * 20 + 4.0 / 3 * Math.PI * 27;
        Assert.InRange(tube.Volume, want * 0.97, want * 1.03);
        // A bent one passes through its middle point and stays one piece.
        var bent = Sculpt.Build(Model("""[{"type":"tube","points":[[0,0,10],[10,0,25],[20,0,10]],"radius":2,"radius_to":1}]"""));
        Assert.Single(bent.Pieces());
        Assert.InRange(bent.Max.Z, 26, 28);
    }

    [Fact]
    public void Mirror_makes_the_matching_pair()
    {
        var m = Sculpt.Build(Model("""[{"type":"sphere","center":[10,0,10],"radius":4,"mirror":true}]"""));
        Assert.Equal(2, m.Pieces().Count);
        Assert.InRange(m.Min.X, -14.3, -13.7);
        Assert.InRange(m.Max.X, 13.7, 14.3);
    }

    [Fact]
    public void A_texture_roughens_the_surface_but_keeps_the_size()
    {
        var smooth = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,20],"radius":10}]""", detail: 0.2));
        foreach (var kind in new[] { "bumps", "stone", "scales", "fur", "grooves" })
        {
            var rough = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,20],"radius":10,"texture":{"type":"KIND","depth":1,"size":2}}]""".Replace("KIND", kind), detail: 0.2));
            Assert.InRange(rough.Volume, smooth.Volume * 0.85, smooth.Volume * 1.15);
            // The surface really moves: some of it is well off the plain sphere.
            var off = rough.Vertices.Max(v => Math.Abs((v - new Sculpt.V(0, 0, 20)).Length - 10));
            Assert.True(off > 0.3, $"{kind}: off by {off:0.00} mm at most");
            Assert.Single(rough.Pieces());
        }
    }

    [Fact]
    public void Colours_split_the_part_without_gaps_or_overlaps()
    {
        // A body, a white eye on its front, a dark pupil on the eye: later shapes paint over earlier ones.
        var m = Model("""
            [{"type":"sphere","center":[0,0,20],"radius":10},
             {"type":"sphere","center":[0,-9,22],"radius":3,"color":3},
             {"type":"sphere","center":[0,-11.5,22],"radius":1.2,"color":2}]
            """, smooth: 1, detail: 0.15);
        Assert.Equal([1, 2, 3], m.Colors);
        var whole = Sculpt.Build(m);
        var pieces = m.Colors.ToDictionary(c => c, c => Sculpt.BuildPiece(m, c));
        Assert.InRange(pieces.Values.Sum(p => p.Volume), whole.Volume * 0.98, whole.Volume * 1.02);
        // The pupil is all there (it paints over the eye), and the eye has the pupil taken out of it.
        Assert.InRange(pieces[2].Volume, 4.0 / 3 * Math.PI * 1.728 * 0.9, 4.0 / 3 * Math.PI * 1.728 * 1.1);
        Assert.True(pieces[3].Volume < 4.0 / 3 * Math.PI * 27);
        Assert.True(pieces[1].Volume < whole.Volume - pieces[3].Volume * 0.9);
    }

    [Fact]
    public void Colours_and_close_ups_are_saved()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var m = Model("""[{"type":"sphere","center":[0,0,10],"radius":10},{"type":"sphere","center":[0,-9,12],"radius":3,"color":2,"mirror":false}]""", flat: true);
            var r = Sculpt.Make("Duo", m, dir, default, [new Sculpt.CloseUp(new Sculpt.V(0, -9, 12), 10, "eye")]);
            Assert.Equal([1, 2], r.ColorStls.Select(c => c.Color));
            Assert.All(r.ColorStls, c => Assert.True(new FileInfo(c.Stl).Length > 1000));
            var (spec, png) = Assert.Single(r.CloseUps);
            Assert.EndsWith("Duo-eye.png", png);
            Assert.True(new FileInfo(png).Length > 1000);
            var text = Sculpt.Describe(r);
            Assert.Contains("Close-up \"eye\"", text);
            Assert.Contains("slot 2:", text);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void Mistakes_are_explained()
    {
        Assert.Contains("unknown type", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"blob"}]""")).Message);
        Assert.Contains("radius", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"sphere","center":[0,0,0],"radius":-1}]""")).Message);
        Assert.Contains("adds material", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"sphere","center":[0,0,0],"radius":1,"subtract":true}]""")).Message);
        Assert.Contains("above the bed", Assert.Throws<InvalidOperationException>(() => Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,-20],"radius":5}]""", flat: true))).Message);
        Assert.Contains("1 to 4", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"sphere","center":[0,0,0],"radius":1,"color":5}]""")).Message);
        Assert.Contains("bumps, stone", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"sphere","center":[0,0,0],"radius":1,"texture":{"type":"plaid"}}]""")).Message);
        Assert.Contains("2 or more", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"tube","points":[[0,0,0]],"radius":1}]""")).Message);
    }

    /// <summary>Sculpts FORGECONTROL_SCULPT_JSON into FORGECONTROL_SCULPT_OUT (skipped without them): for looking at.</summary>
    [Fact]
    public void A_sculpt_from_a_file()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_SCULPT_JSON") is not { Length: > 0 } json ||
            Environment.GetEnvironmentVariable("FORGECONTROL_SCULPT_OUT") is not { Length: > 0 } dir) return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // The shapes, or {"shapes": [...], "smooth": 2, "close_ups": [{"center": [x,y,z], "size": mm, "label": ".."}]}.
        var root = JsonNode.Parse(File.ReadAllText(json))!;
        var shapes = root as JsonArray ?? (JsonArray)root["shapes"]!;
        var smooth = root is JsonObject o && o["smooth"] is { } s ? s.GetValue<double>() : 2;
        var closeUps = ((root as JsonObject)?["close_ups"] as JsonArray ?? []).OfType<JsonObject>().Select(c =>
        {
            var p = c["center"]!.AsArray();
            return new Sculpt.CloseUp(new Sculpt.V(p[0]!.GetValue<double>(), p[1]!.GetValue<double>(), p[2]!.GetValue<double>()),
                                      c["size"]!.GetValue<double>(), c["label"]?.ToString() ?? "");
        }).ToList();
        var r = Sculpt.Make(Path.GetFileNameWithoutExtension(json), Sculpt.Parse(shapes, smooth, true, 0), dir, default, closeUps);
        File.WriteAllText(Path.Combine(dir, "result.txt"), Sculpt.Describe(r) + $"\n{watch.Elapsed.TotalSeconds:0.0} s");
    }

    /// <summary>
    /// FORGECONTROL_SCULPT_MACHINE (and FORGECONTROL_SCULPT_FILAMENT): a two-colour sculpt made into a project by the
    /// slicer: one object, a part per colour, each with its own filament. Skipped without them.
    /// </summary>
    [Fact]
    public async Task Colours_become_one_object_with_a_part_per_filament()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_SCULPT_MACHINE") is not { Length: > 0 } machine) return;
        var filament = Environment.GetEnvironmentVariable("FORGECONTROL_SCULPT_FILAMENT") is { Length: > 0 } f ? f : "Generic PLA @U1 0.4 nozzle";
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var m = Model("""[{"type":"sphere","center":[0,0,10],"radius":10},{"type":"sphere","center":[0,-9,12],"radius":3,"color":2}]""", flat: true);
            var r = Sculpt.Make("Duo", m, dir);
            var project = await ClaudeSlicer.AssembleAsync(machine, "Duo", r.ColorStls, [filament, filament], dir);
            using var zip = System.IO.Compression.ZipFile.OpenRead(project);
            using var settings = new StreamReader(zip.GetEntry("Metadata/model_settings.config")!.Open());
            var xml = System.Xml.Linq.XDocument.Parse(settings.ReadToEnd());
            var obj = Assert.Single(xml.Root!.Elements("object"));
            var parts = obj.Elements("part").ToList();
            Assert.Equal(2, parts.Count);
            var extruders = parts.Select(p => p.Elements("metadata").First(e => (string?)e.Attribute("key") == "extruder").Attribute("value")!.Value).ToList();
            Assert.Equal(["1", "2"], extruders);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void It_saves_an_stl_and_a_preview()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = Sculpt.Make("Test: blob", Model("""[{"type":"sphere","center":[0,0,10],"radius":10}]""", flat: true), dir);
            Assert.EndsWith("Test- blob.stl", r.Stl);
            var stl = File.ReadAllBytes(r.Stl);
            Assert.Equal(84 + 50 * r.Triangles, stl.Length);
            Assert.Equal((uint)r.Triangles, BitConverter.ToUInt32(stl, 80));
            Assert.True(new FileInfo(r.Preview).Length > 1000);
            Assert.Contains("One piece", Sculpt.Describe(r));
            // The Claude panel finds the picture in what the tool says, to show it under the step.
            Assert.Equal(r.Preview, ForgeControl.Views.ClaudePanel.PreviewIn(Sculpt.Describe(r)));
            Assert.Null(ForgeControl.Views.ClaudePanel.PreviewIn("Made it. No picture."));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_model_bigger_than_the_bed_is_told_the_largest_size_that_fits()
    {
        // The check the model tools use before and after making a model (ClaudeTools.BedFit), without a printer preset.
        var bed = (W: 270.0, D: 270.0, H: 270.0);
        Assert.True(ClaudeTools.BedFit(bed, 100, 100, 200).Fits);
        Assert.True(ClaudeTools.BedFit(bed, 270, 270, 270).Fits);
        Assert.False(ClaudeTools.BedFit(bed, 300, 100, 200).Fits);          // too wide
        Assert.InRange(ClaudeTools.BedFit(bed, 300, 100, 200).Largest, 179, 181);   // 200 mm × 270/300
        Assert.False(ClaudeTools.BedFit(bed, 100, 100, 300).Fits);          // too tall
        Assert.Equal(270, ClaudeTools.BedFit(bed, 100, 100, 300).Largest, 3);
        // Turned a quarter, a model may use the bed the other way round.
        Assert.True(ClaudeTools.BedFit((W: 270, D: 300, H: 270), 300, 250, 100).Fits);
    }
}
