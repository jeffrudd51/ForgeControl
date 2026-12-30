using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Words on a model: its size and place on the bed, the words on top or in front, and the model left as it was.</summary>
public class TextOnModelTests
{
    static (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) Bounds(Mesh m)
    {
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (var t in m.Faces)
            foreach (var v in t)
            {
                minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X);
                minY = Math.Min(minY, v.Y); maxY = Math.Max(maxY, v.Y);
                minZ = Math.Min(minZ, v.Z); maxZ = Math.Max(maxZ, v.Z);
            }
        return (minX, minY, minZ, maxX, maxY, maxZ);
    }

    static string Box(string dir)
    {
        var file = Path.Combine(dir, "box.stl");
        new Mesh().Box(0, 0, 0, 60, 40, 30).WriteStl(file);
        return file;
    }

    [Fact]
    public void The_model_is_scaled_to_the_height_and_stood_on_the_bed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-words-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var mesh = TextOnModel.Load(Box(dir), 20);
            var b = Bounds(mesh);
            Assert.Equal(0, b.MinZ, 3);
            Assert.Equal(20, b.MaxZ, 3);
            Assert.Equal(0, b.MinY, 3);
            Assert.Equal(0, b.MinX + b.MaxX, 3);          // centred left–right
            Assert.Equal(40, b.MaxX - b.MinX, 2);         // 60 mm wide at 2/3 size
            Assert.Equal(26.67, b.MaxY, 2);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_3mf_and_an_obj_load_like_an_stl_with_every_part_in_its_place()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-words-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            // The same tetrahedron twice, the second moved 30 mm to the right and 20 mm up, in a file counted in centimetres.
            const string mesh = "<vertices><vertex x=\"0\" y=\"0\" z=\"0\"/><vertex x=\"1\" y=\"0\" z=\"0\"/><vertex x=\"0\" y=\"1\" z=\"0\"/><vertex x=\"0\" y=\"0\" z=\"2\"/></vertices>" +
                "<triangles><triangle v1=\"0\" v2=\"2\" v3=\"1\"/><triangle v1=\"0\" v2=\"1\" v3=\"3\"/><triangle v1=\"1\" v2=\"2\" v3=\"3\"/><triangle v1=\"0\" v2=\"3\" v3=\"2\"/></triangles>";
            var file = Path.Combine(dir, "two.3mf");
            using (var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create))
            using (var w = new StreamWriter(zip.CreateEntry("3D/3dmodel.model").Open()))
                w.Write("<model unit=\"centimeter\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\"><resources><object id=\"1\" type=\"model\"><mesh>" + mesh + "</mesh></object>" +
                    "<object id=\"2\" type=\"model\"><components><component objectid=\"1\"/><component objectid=\"1\" transform=\"1 0 0 0 1 0 0 0 1 3 0 2\"/></components></object></resources><build><item objectid=\"2\"/></build></model>");
            var made = TextOnModel.Load(file, 40);
            var b = Bounds(made);
            Assert.Equal(8, made.Faces.Count);
            Assert.Equal((40, 40, 10), (Math.Round(b.MaxX - b.MinX, 3), Math.Round(b.MaxZ, 3), Math.Round(b.MaxY, 3)));

            var obj = Path.Combine(dir, "one.obj");
            File.WriteAllText(obj, "v 0 0 0\nv 10 0 0\nv 0 10 0\nv 0 0 20\nf 1 3 2\nf 1 2 4\nf 2 3 4\nf 1 4 3\n");
            Assert.Equal(20, Bounds(TextOnModel.Load(obj, 40)).MaxX * 2, 3);

            File.WriteAllText(Path.Combine(dir, "note.txt"), "hello");
            Assert.Contains("STL, 3MF or OBJ", Assert.Throws<InvalidOperationException>(() => TextOnModel.Load(Path.Combine(dir, "note.txt"), 40)).Message);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_stl_with_a_few_extra_bytes_at_the_end_still_loads()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-words-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var file = Box(dir);
            File.AppendAllBytes(file, new byte[8]);   // some exporters pad the end of a binary STL
            Assert.Equal(12, TextOnModel.Load(file, 20).Faces.Count);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Place_separate_returns_the_model_and_the_words_as_two_parts_on_filament_2()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-words-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var model = TextOnModel.Load(Box(dir), 20);
            var parts = TextOnModel.Place(model, "Hi", "Segoe UI", 6, front: false, x: 5, y: 5, proud: 1, separate: true);
            Assert.Equal(2, parts.Count);
            Assert.Equal(parts[0].Group, parts[1].Group);
            Assert.Equal(1, parts[0].Filament);
            Assert.Equal(2, parts[1].Filament);
            Assert.Equal(20, Bounds(parts[0].Mesh).MaxZ, 3);     // the model has no words
            var words = Bounds(parts[1].Mesh);
            Assert.InRange(words.MaxZ, 20.9, 21.1);               // the words stand proud as before
            Assert.Equal(12, model.Faces.Count);                  // the loaded model is unchanged
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Separate_words_on_a_stepped_front_reach_back_to_the_deeper_face()
    {
        // The left half's front is at y = 0, the right half's 2 mm further back: words across both must reach y = 2, or
        // the letters over the right half would hang 2 mm in front of it.
        var model = new Mesh();
        model.Box(-20, 0, 0, 0, 10, 20);
        model.Box(0, 2, 0, 20, 10, 20);
        var parts = TextOnModel.Place(model, "HHHH", "Segoe UI", 6, front: true, x: -8, y: 5, proud: 1, separate: true);
        var b = Bounds(parts[1].Mesh);
        Assert.InRange(b.MinX, -8.5, 0);                  // the words do cross the step
        Assert.True(b.MaxX > 1);
        Assert.InRange(b.MaxY, 1.99, 2.01);               // back to the deeper face, no further
        Assert.InRange(b.MinY, -1.01, -0.99);             // 1 mm proud of the front-most face
    }

    [Fact]
    public void Separate_words_start_at_the_surface_of_a_flat_top_and_of_the_front()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-words-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var model = TextOnModel.Load(Box(dir), 20);
            var top = TextOnModel.Place(model, "Hi", "Segoe UI", 6, front: false, x: 5, y: 5, proud: 1, separate: true);
            var tb = Bounds(top[1].Mesh);
            Assert.InRange(tb.MinZ, 19.99, 20.01);        // the model's top itself, not 0.4 mm below it
            Assert.InRange(tb.MaxZ, 20.9, 21.1);

            var front = TextOnModel.Place(model, "Hi", "Segoe UI", 6, front: true, x: 5, y: 5, proud: 1, separate: true);
            var fb = Bounds(front[1].Mesh);
            Assert.InRange(fb.MinY, -1.01, -0.99);        // 1 mm in front
            Assert.InRange(fb.MaxY, -0.001, 0.001);       // at the surface, not 0.3–0.4 mm inside
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Words_on_top_stand_proud_and_leave_the_model_alone()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-words-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var model = TextOnModel.Load(Box(dir), 20);
            var parts = TextOnModel.Place(model, "Hi", "Segoe UI", 6, front: false, x: 5, y: 5, proud: 1);
            var b = Bounds(parts.Single().Mesh);
            Assert.InRange(b.MaxZ, 20.9, 21.1);           // 1 mm above the top
            Assert.Equal(0, b.MinZ, 3);                   // the model still stands on the bed
            Assert.Equal(12, model.Faces.Count);          // the loaded model is unchanged
            Assert.Equal(20, Bounds(model).MaxZ, 3);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Words_on_a_slope_reach_the_model()
    {
        // A sloped top: 0 mm high at x = 0 and 20 mm at x = 60. The words go on the low, left part of it.
        var ramp = new Mesh();
        ramp.Triangle((0, 0, 0), (60, 0, 20), (60, 40, 20));
        ramp.Triangle((0, 0, 0), (60, 40, 20), (0, 40, 0));
        var mesh = TextOnModel.Place(ramp, "Hi", "Segoe UI", 6, front: false, x: 5, y: 5, proud: 1).Single().Mesh;
        var words = mesh.Faces.Skip(2).SelectMany(t => t).ToList();   // the ramp's two triangles come first
        Assert.NotEmpty(words);
        // The slope under the words is about 1.7 to 4.7 mm high: the letters start just below its lowest point there.
        // Before, they started at the model's highest point (20 mm) and the rest of them hung in the air.
        Assert.InRange(words.Min(v => v.Z), 1.1, 1.6);
        Assert.InRange(words.Max(v => v.Z), 5.1, 5.5);   // 1 mm above the highest point under them (about 4.3), not the ramp's 20
    }

    [Fact]
    public void Words_on_a_closed_model_start_at_its_top_not_below_the_bed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-words-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var model = TextOnModel.Load(Box(dir), 20);
            var mesh = TextOnModel.Place(model, "Hi", "Segoe UI", 6, front: false, x: 5, y: 5, proud: 1).Single().Mesh;
            var words = mesh.Faces.Skip(model.Faces.Count).SelectMany(t => t).ToList();
            Assert.InRange(words.Min(v => v.Z), 19.5, 19.7);   // 0.4 mm into the top, not below the bed
            Assert.InRange(words.Max(v => v.Z), 20.9, 21.1);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Words_start_at_the_surface_you_see_not_one_below_an_overhang()
    {
        // A wide cap on a narrow stem. The words go on the cap's top, over the middle, so the stem's top is under them
        // too, 8 mm lower down.
        var mushroom = new Mesh();
        void Top(double r, double z)
        {
            mushroom.Triangle((-r, -r, z), (r, -r, z), (r, r, z));
            mushroom.Triangle((-r, -r, z), (r, r, z), (-r, r, z));
        }
        Top(10, 12);   // the stem's top
        Top(20, 20);   // the cap's top
        var mesh = TextOnModel.Place(mushroom, "Hi", "Segoe UI", 6, front: false, x: 0, y: 0, proud: 1).Single().Mesh;
        var words = mesh.Faces.Skip(4).SelectMany(t => t).ToList();
        Assert.InRange(words.Min(v => v.Z), 19.5, 19.7);   // 0.4 mm into the cap, not into the stem
        Assert.InRange(words.Max(v => v.Z), 20.9, 21.1);
    }

    [Fact]
    public void Words_on_the_front_stand_out_in_front_of_y_zero()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-words-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        try
        {
            var model = TextOnModel.Load(Box(dir), 20);
            var b = Bounds(TextOnModel.Place(model, "Hi", "Segoe UI", 6, front: true, x: 5, y: 5, proud: 1.2).Single().Mesh);
            Assert.InRange(b.MinY, -1.21, -1.19);         // 1.2 mm in front
            Assert.Equal(26.67, b.MaxY, 2);               // the back of the model does not move
            Assert.Equal(12, model.Faces.Count);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static Sculpt.Mesh BuildMeshAt(string stl, double detail)
    {
        var json = $"[{{\"type\":\"mesh\",\"file\":\"{stl.Replace("\\", "/")}\"}}]";
        var m = Sculpt.Parse((JsonArray)JsonNode.Parse(json)!, 0, false, detail);
        return Sculpt.Build(m);
    }

    static void AssertClosed(Sculpt.Mesh mesh, string what)
    {
        var edges = new Dictionary<(int, int), int>();
        foreach (var (a, b, c) in mesh.Triangles)
            foreach (var e in new[] { (a, b), (b, c), (c, a) })
                edges[e] = edges.GetValueOrDefault(e) + 1;
        Assert.All(edges, e =>
        {
            Assert.True(e.Value == 1, $"{what}: an edge is used twice the same way");
            Assert.True(edges.ContainsKey((e.Key.Item2, e.Key.Item1)), $"{what}: open edge");
        });
    }

    [Fact]
    public void Words_on_a_box_and_a_ball_build_as_one_closed_piece()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-words-closed-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(dir);
        Sculpt.MeshFile.Allowed.Add(dir);
        try
        {
            // The model files: a box 60 x 40 x 30, and a ball 20 mm across.
            var boxFile = Path.Combine(dir, "box.stl");
            new Mesh().Box(0, 0, 0, 60, 40, 30).WriteStl(boxFile);
            var ballFile = Path.Combine(dir, "ball.stl");
            var ball = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse(
                """[{"type":"sphere","center":[0,0,10],"radius":10}]""")!, 0, false, 0.4));
            Sculpt.WriteStl(ball, ballFile, "ball");

            const double proud = 1.0;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var (name, stl) in new[] { ("box", boxFile), ("ball", ballFile) })
            {
                var model = TextOnModel.Load(stl, 20);
                var (width, depth) = TextMesh.Measure("Hi", 6, "Segoe UI");
                var b = Bounds(model);
                var x = (b.MinX + b.MaxX - width) / 2;
                var y = (b.MinY + b.MaxY - depth) / 2;
                var words = TextOnModel.Place(model, "Hi", "Segoe UI", 6, front: false, x, y, proud).Single().Mesh;

                var plainFile = Path.Combine(dir, name + "-plain.stl");
                var wordsFile = Path.Combine(dir, name + "-words.stl");
                model.WriteStl(plainFile);
                words.WriteStl(wordsFile);
                var without = BuildMeshAt(plainFile, 0.6);
                var with = BuildMeshAt(wordsFile, 0.6);

                // One closed piece, the same count as without the words.
                AssertClosed(without, name + " without words");
                AssertClosed(with, name + " with words");
                Assert.Single(without.Pieces());
                Assert.Equal(without.Pieces().Count, with.Pieces().Count);

                // The words stand out the asked depth, within 0.2 mm.
                var depthOut = with.Max.Z - without.Max.Z;
                Assert.InRange(depthOut, proud - 0.2, proud + 0.2);
                Console.WriteLine(string.Format(inv, "{0} with words: one closed piece, words stand out {1:0.00} mm (asked {2:0.0})", name, depthOut, proud));
            }
        }
        finally
        {
            Sculpt.MeshFile.Allowed.Remove(dir);
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    [Fact]
    public void Bad_sizes_and_no_words_are_refused()
    {
        var model = new Mesh().Box(0, 0, 0, 20, 20, 20);
        Assert.Throws<InvalidOperationException>(() => TextOnModel.Place(model, "  ", "Segoe UI", 6, false, 0, 0, 1));
        Assert.Throws<InvalidOperationException>(() => TextOnModel.Place(model, "Hi", "Segoe UI", 1, false, 0, 0, 1));
        Assert.Throws<InvalidOperationException>(() => TextOnModel.Place(model, "Hi", "Segoe UI", 70, false, 0, 0, 1));
        Assert.Throws<InvalidOperationException>(() => TextOnModel.Place(model, "Hi", "Segoe UI", 6, false, 0, 0, 0.1));
        Assert.Throws<InvalidOperationException>(() => TextOnModel.Place(model, "Hi", "Segoe UI", 6, false, 0, 0, 5));
        Assert.Throws<InvalidOperationException>(() => TextOnModel.Load("no-such-file.stl", 20));
        var notAStl = Path.GetTempFileName();
        try { Assert.Throws<InvalidOperationException>(() => TextOnModel.Load(notAStl, 20)); }
        finally { try { File.Delete(notAStl); } catch { } }
    }
}
