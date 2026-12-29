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

    /// <summary>Enclosed volume in mm³, positive when the triangles face outwards.</summary>
    static double Volume(Mesh m) => m.Faces.Sum(t =>
        ((double)t[0].X * ((double)t[1].Y * t[2].Z - (double)t[1].Z * t[2].Y)
         + (double)t[0].Y * ((double)t[1].Z * t[2].X - (double)t[1].X * t[2].Z)
         + (double)t[0].Z * ((double)t[1].X * t[2].Y - (double)t[1].Y * t[2].X)) / 6);

    /// <summary>The triangles' area, to catch a flat (degenerate) face.</summary>
    static double Area((float X, float Y, float Z)[] t)
    {
        var (ax, ay, az) = (t[1].X - t[0].X, t[1].Y - t[0].Y, t[1].Z - t[0].Z);
        var (bx, by, bz) = (t[2].X - t[0].X, t[2].Y - t[0].Y, t[2].Z - t[0].Z);
        var (cx, cy, cz) = (ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx);
        return Math.Sqrt((double)cx * cx + (double)cy * cy + (double)cz * cz) / 2;
    }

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
            // A foot on both sides: 15% of the height each way, plus the 3 mm ramp.
            var foot = 0.15 * 100 + 3;
            Assert.Equal(-foot, v.Min(p => p.Y), 2);
            Assert.Equal(3 + foot, v.Max(p => p.Y), 2);
            Assert.True(m.Triangles > 1000);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_holder_comes_with_a_slot_that_fits_the_panels_tab()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-litho-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var parts = Lithophane.Make(HalfAndHalf(dir), 100, 0.8, 3, frame: true, holder: true);
            Assert.Equal(2, parts.Count);
            Assert.Equal("holder", parts[1].Group);
            // The panel lies flat: 3 mm thick in Z, 100 wide, the picture's 100 plus the 6 mm tab long, no feet.
            var panel = Vertices(parts[0].Mesh);
            Assert.Equal(0, panel.Min(p => p.Z), 3);
            Assert.InRange(panel.Max(p => p.Z), 2.99, 3.01);
            Assert.InRange(panel.Max(p => p.X) - panel.Min(p => p.X), 99.5, 100.5);
            Assert.InRange(panel.Max(p => p.Y) - panel.Min(p => p.Y), 105.5, 106.5);
            // The tab is the full thickness all the way across.
            var foot = panel.Min(q => q.Y);
            Assert.All(panel.Where(p => p.Y - foot < 5.5 && p.Z > 0.01), p => Assert.InRange(p.Z, 2.99, 3.01));
            // The holder: 5 mm walls round a slot 0.4 mm wider and thicker than the panel, 6 mm deep, on a 3 mm floor.
            var stand = Vertices(parts[1].Mesh);
            Assert.InRange(stand.Max(p => p.X), 110.39, 110.41);                    // 100.4 + 2 x 5
            // 5 + 3.4 / cos 5° + 6 tan 5° + 5 + 45: the slot leans back 5°.
            Assert.InRange(stand.Max(p => p.Y), 58.93, 58.95);
            // The slot's front face leans back: at its top it is further back than at its foot.
            var front = stand.Where(p => p.X > 110.39 && p.Z > 2.99 && p.Y > 4 && p.Y < 6).ToList();
            Assert.InRange(front.Where(p => p.Z > 8.99).Min(p => p.Y) - front.Where(p => p.Z < 3.02).Min(p => p.Y), 0.5, 0.55);
            Assert.InRange(stand.Max(p => p.Z), 8.99, 9.01);
            Assert.Equal(0, stand.Min(p => p.Z), 3);
            // Wider: 185 x 185 mm, so a 9.5 mm slot (a taller panel gets a deeper one) and a 194.5 mm panel: the holder
            // can't go behind it, so it is turned a quarter to stand beside it. 5 + 3.4 / cos 5° + 9.5 tan 5° + 5 + 45 deep.
            var wide = Lithophane.Make(HalfAndHalf(dir), 185, 0.8, 3, frame: true, holder: true);
            var turned = Vertices(wide[1].Mesh);
            Assert.InRange(Vertices(wide[0].Mesh).Max(p => p.Y) - Vertices(wide[0].Mesh).Min(p => p.Y), 194.4, 194.6);
            Assert.InRange(turned.Max(p => p.Z), 12.49, 12.51);
            Assert.InRange(turned.Max(p => p.X) - turned.Min(p => p.X), 59.23, 59.26);
            Assert.InRange(turned.Max(p => p.Y) - turned.Min(p => p.Y), 195.39, 195.41);   // 185.4 + 2 x 5
            Assert.Equal(0, turned.Min(p => p.X), 3);
            Assert.Equal(0, turned.Min(p => p.Y), 3);
            // Too big to share a plate even turned: a plain message, and Just the holder makes it on its own.
            var big = Assert.Throws<InvalidOperationException>(() => Lithophane.Make(HalfAndHalf(dir), 220, 0.8, 3, frame: true, holder: true));
            Assert.Contains("Just the holder", big.Message);
            var alone = Assert.Single(Lithophane.Make(HalfAndHalf(dir), 220, 0.8, 3, frame: true, holderOnly: true));
            Assert.InRange(Vertices(alone.Mesh).Max(p => p.X), 230.39, 230.41);             // fits the 220 mm panel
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
    public void The_footprint_is_deep_enough_to_hold_a_tall_panel_up()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-litho-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var m = Lithophane.Make(HalfAndHalf(dir), 120, 0.8, 3, frame: false)[0].Mesh;
            var v = Vertices(m);
            var height = v.Max(p => p.Z);
            // The bottom 0.5 mm shows the whole footprint: front foot, panel, back foot.
            var bottom = v.Where(p => p.Z < 0.5).ToList();
            var depth = bottom.Max(p => p.Y) - bottom.Min(p => p.Y);
            Assert.True(depth >= 0.25 * height, $"the footprint is {depth:0.0} mm deep under a {height:0.0} mm panel");
            // The foot is a plate, not a second panel: nothing in front of the panel is more than 3 mm tall.
            Assert.InRange(v.Where(p => p.Y < -0.5).Max(p => p.Z), 2.5, 3.5);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_lying_panel_is_flat_on_the_bed()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-litho-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var standing = Vertices(Lithophane.Make(HalfAndHalf(dir), 120, 0.8, 3, frame: false)[0].Mesh);
            var lying = Vertices(Lithophane.Make(HalfAndHalf(dir), 120, 0.8, 3, frame: false, lying: true)[0].Mesh);
            Assert.InRange(lying.Max(p => p.Z), 2.5, 10);                       // thin: the thickness is in Z
            Assert.Equal(0, lying.Min(p => p.Z), 2);                            // on the bed
            Assert.InRange(lying.Max(p => p.X), 119.5, 120.5);                  // as wide as the panel
            Assert.InRange(lying.Max(p => p.Y), standing.Max(p => p.Z) - 1, standing.Max(p => p.Z) + 1);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void The_panel_is_sound_and_faces_out()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-litho-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        try
        {
            var m = Lithophane.Make(HalfAndHalf(dir), 120, 0.8, 3, frame: false)[0].Mesh;
            Assert.All(m.Faces, t => Assert.True(Area(t) > 1e-6));   // no flat faces
            Assert.True(Volume(m) > 1000);                            // the triangles face outwards, and it is solid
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
