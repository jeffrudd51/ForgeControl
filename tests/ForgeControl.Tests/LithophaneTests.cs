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
    public void Without_a_frame_the_picture_stands_above_the_flange()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-litho-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var m = Lithophane.Make(HalfAndHalf(dir), 100, 0.8, 3, frame: false)[0].Mesh;
            var v = Vertices(m);
            // The flange wraps the lowest 3 mm, so the picture starts above it and the panel is 3 mm taller.
            Assert.InRange(v.Max(p => p.Z), 102.5, 103.5);
            // Just above the flange the picture shows: the black half reaches y = 0 there.
            double Front(double z) => v.Where(p => Math.Abs(p.Z - z) < 0.75 && Math.Abs(p.X - 25) < 0.75).Min(p => p.Y);
            Assert.InRange(Front(4), -0.01, 0.01);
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

    /// <summary>
    /// A 64 × 32 picture (left half black), saved with <paramref name="note"/> as its orientation: a TIFF with the
    /// note in it, or a JPEG with the note added in place, the way a phone saves one.
    /// </summary>
    static string Sideways(string dir, ushort note, bool jpeg)
    {
        var file = Path.Combine(dir, jpeg ? "phone.jpg" : "phone.tif");
        OnSta(() =>
        {
            const int w = 64, h = 32;
            var px = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                var v = (byte)(x < w / 2 ? 0 : 255);
                px[i] = px[i + 1] = px[i + 2] = v;
                px[i + 3] = 255;
            }
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);

            if (jpeg)
            {
                using (var f = File.Create(file))
                {
                    var enc = new JpegBitmapEncoder { QualityLevel = 95 };
                    enc.Frames.Add(BitmapFrame.Create(bmp));
                    enc.Save(f);
                }
                AddNote(file, note);
            }
            else
            {
                var md = new BitmapMetadata("tiff");
                md.SetQuery("/ifd/{ushort=274}", note);
                var enc = new TiffBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(bmp, null, md, null));
                using var f = File.Create(file);
                enc.Save(f);
            }
            return 0;
        });
        return file;
    }

    /// <summary>Puts the "turn this way" note into a JPEG as an Exif block, the way a phone does.</summary>
    static void AddNote(string file, ushort note)
    {
        var jpeg = File.ReadAllBytes(file);
        Assert.Equal(0xFF, jpeg[0]);
        Assert.Equal(0xD8, jpeg[1]);
        byte[] app1 =
        [
            0xFF, 0xE1, 0x00, 0x22,                          // an Exif block, 34 bytes
            0x45, 0x78, 0x69, 0x66, 0x00, 0x00,              // "Exif" and two zero bytes
            0x49, 0x49, 0x2A, 0x00, 0x08, 0x00, 0x00, 0x00,  // little endian, the first list at 8
            0x01, 0x00,                                      // one entry in it
            0x12, 0x01, 0x03, 0x00,                          // tag 274 (orientation), a 16-bit number
            0x01, 0x00, 0x00, 0x00,                          // one of them
            (byte)note, (byte)(note >> 8), 0x00, 0x00,       // the value
            0x00, 0x00, 0x00, 0x00,                          // no second list
        ];
        File.WriteAllBytes(file, jpeg.Take(2).Concat(app1).Concat(jpeg.Skip(2)).ToArray());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_phone_photo_is_turned_upright(bool jpeg)
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-litho-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            // A phone saves a tall photo as a wide one with "turn a quarter clockwise" (orientation 6).
            var m = Lithophane.Make(Sideways(dir, 6, jpeg), 100, 0.8, 3, frame: false)[0].Mesh;
            var v = Vertices(m);
            Assert.InRange(v.Max(p => p.X), 99.5, 100.5);
            Assert.InRange(v.Max(p => p.Z), 202, 204);   // tall now (200 mm of picture, 3 mm of flange), not 50
            // The turn puts the black left half at the top: thick there, thin at the bottom.
            double Front(double z) => v.Where(p => Math.Abs(p.Z - z) < 0.75 && Math.Abs(p.X - 50) < 0.75).Min(p => p.Y);
            Assert.InRange(Front(150), 0, 0.3);
            Assert.InRange(Front(50), 1.9, 2.3);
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
