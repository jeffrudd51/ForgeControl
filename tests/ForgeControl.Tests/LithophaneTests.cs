using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>A photo as a thin panel: its shape, its thickness, its frame and the flange that makes it stand.</summary>
public class LithophaneTests
{
    static T OnSta<T>(Func<T> f)
    {
        T result = default!;
        Exception? error = null;
        var t = new Thread(() => { try { result = f(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
        return result;
    }

    /// <summary>A 64 × 64 picture: the left half black, the right half white.</summary>
    static string HalfAndHalf(string dir)
    {
        var file = Path.Combine(dir, "card.png");
        OnSta(() =>
        {
            const int size = 64;
            var px = new byte[size * size * 4];
            for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var i = (y * size + x) * 4;
                var v = (byte)(x < size / 2 ? 0 : 255);
                px[i] = px[i + 1] = px[i + 2] = v;
                px[i + 3] = 255;
            }
            var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, px, size * 4);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(file);
            enc.Save(f);
            return 0;
        });
        return file;
    }

    static List<(float X, float Y, float Z)> Vertices(Mesh m) =>
        m.Faces.SelectMany(t => t).Select(v => (v.X, v.Y, v.Z)).ToList();

    [Fact]
    public void The_panel_is_the_asked_width_and_the_pictures_height_on_the_bed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-litho-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var parts = Lithophane.Make(HalfAndHalf(dir), 100, 0.8, 3, frame: true);
            var m = Assert.Single(parts).Mesh;
            var v = Vertices(m);
            Assert.InRange(v.Max(p => p.X), 99.5, 100.5);
            Assert.InRange(v.Max(p => p.Z), 99.5, 100.5);   // a square picture
            Assert.Equal(0, v.Min(p => p.Z), 3);             // on the bed
            Assert.Equal(-4, v.Min(p => p.Y), 3);            // the flange comes forward
            Assert.Equal(4, v.Max(p => p.Y), 3);             // the flat back, plus the flange
            Assert.True(m.Triangles > 1000);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Dark_parts_are_thicker_than_light_parts()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-litho-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var m = Lithophane.Make(HalfAndHalf(dir), 100, 0.8, 3, frame: false)[0].Mesh;
            // The picture's face is at y = thickness - max: the black left half reaches y = 0, the white right half not.
            double Front(double x) => Vertices(m).Where(p => Math.Abs(p.X - x) < 0.75 && Math.Abs(p.Z - 50) < 0.75).Min(p => p.Y);
            var dark = Front(25);
            var light = Front(75);
            Assert.InRange(dark, -0.01, 0.01);
            Assert.InRange(light, 2.1, 2.3);   // 3 - 0.8
            Assert.True(dark < light - 1);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void The_frame_is_the_full_thickness_all_round()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-litho-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var m = Lithophane.Make(HalfAndHalf(dir), 100, 0.8, 3, frame: true)[0].Mesh;
            var v = Vertices(m);
            var edge = v.Where(p => p.X < 0.6 && p.Z > 10 && p.Z < 90).ToList();
            Assert.NotEmpty(edge);
            Assert.Equal(0, edge.Min(p => p.Y), 3);   // thick: the picture's face is at 0
            // The frame is 4 mm wide: at 94 mm the white picture is thin; at 97 mm the frame is full thickness.
            double Front(double x) => Vertices(m).Where(p => Math.Abs(p.X - x) < 0.6 && Math.Abs(p.Z - 50) < 0.6).Min(p => p.Y);
            Assert.InRange(Front(94), 2.1, 2.3);
            Assert.Equal(0, Front(97), 3);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_missing_picture_says_so()
    {
        var e = Assert.Throws<InvalidOperationException>(() =>
            Lithophane.Make(Path.Combine(Path.GetTempPath(), "not-here-" + Guid.NewGuid().ToString("N") + ".png"), 100, 0.8, 3, true));
        Assert.Contains("no picture", e.Message);
    }
}
