using System.IO;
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
