using System.IO;
using System.Reflection;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.Views.Makers;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The frame that lights a lithophane with an LED board: its pieces are solid, and go together.</summary>
public class LightFrameTests
{
    static (double X0, double Y0, double Z0, double X1, double Y1, double Z1) Box(Mesh m)
    {
        var v = m.Faces.SelectMany(f => f).ToList();
        return (v.Min(p => p.X), v.Min(p => p.Y), v.Min(p => p.Z), v.Max(p => p.X), v.Max(p => p.Y), v.Max(p => p.Z));
    }

    /// <summary>Is a point inside the solid? Counts the faces straight above it.</summary>
    static bool Solid(Mesh m, double x, double y, double z)
    {
        var hits = new List<double>();
        foreach (var t in m.Faces)
        {
            double ax = t[0].X, ay = t[0].Y, bx = t[1].X, by = t[1].Y, cx = t[2].X, cy = t[2].Y;
            var d = (by - cy) * (ax - cx) + (cx - bx) * (ay - cy);
            if (Math.Abs(d) < 1e-9) continue;
            var (u, v) = (((by - cy) * (x - cx) + (cx - bx) * (y - cy)) / d, ((cy - ay) * (x - cx) + (ax - cx) * (y - cy)) / d);
            if (u < 0 || v < 0 || u + v > 1) continue;
            var h = u * t[0].Z + v * t[1].Z + (1 - u - v) * t[2].Z;
            if (h > z) hits.Add(h);
        }
        return hits.Count % 2 == 1;
    }

    [Theory]
    [InlineData(144, 108, 3.2, 156, 120)]
    [InlineData(56.3, 100, 3.0, 156, 120)]    // a phone photo: a wide border, hollow inside
    [InlineData(100, 75, 3.0, 120, 156)]      // the board's sides given the other way round
    [InlineData(156, 120, 4.0, 156, 120)]     // as big as the board
    public void The_pieces_are_solid_and_go_together(double w, double h, double thick, double a, double b)
    {
        var s = new LightFrame.Spec(w, h, thick, a, b);
        var parts = LightFrame.Make(s).ToDictionary(p => p.Name, p => p.Mesh);
        Assert.Equal(["back", "front", "posts"], parts.Keys.Order());
        NewMakersTests.Closed(parts["front"]);
        var (front, back, posts) = (Box(parts["front"]), Box(parts["back"]), Box(parts["posts"]));
        var (ow, oh, od) = LightFrame.Outside(s);
        Assert.Equal(ow, front.X1 - front.X0, 3);
        Assert.Equal(oh, front.Y1 - front.Y0, 3);
        Assert.Equal(od, front.Z1 - front.Z0, 3);
        Assert.All(parts.Values, m => Assert.Equal(0, Box(m).Z0, 3));

        bool F(double x, double y, double z) => Solid(parts["front"], x + 0.013, y + 0.017, z);
        // The window shows the picture but for 2 mm each side; the picture drops in behind it and can't fall through.
        Assert.False(F(0, 0, 1));
        Assert.False(F(w / 2 - 2.3, 0, 2));
        Assert.True(F(w / 2 - 1.5, 0, 2));
        Assert.True(F(0, h / 2 - 1.5, 2));
        for (var z = 2.5; z < 2.4 + thick + 16; z += 2) { Assert.False(F(w / 2 + 0.2, 0, z)); Assert.False(F(0, h / 2 + 0.2, z)); Assert.True(F(w / 2 + 0.8, 0, z)); }
        // The board drops in from the back, turned as the picture is, onto the posts just above the ledge.
        var (bw, bh) = w >= h ? (156.0, 120.0) : (120.0, 156.0);
        var ledge = 2.4 + thick + 0.2 + 16;
        for (var z = ledge + 0.1; z < od; z += 3) { Assert.False(F(bw / 2, 0, z)); Assert.False(F(0, bh / 2, z)); }
        Assert.InRange(2.4 + thick + (posts.Z1 - posts.Z0), ledge - 0.05, ledge + 0.05);
        // The back goes inside the walls, gripped by its ribs, flush with the frame.
        var room = (W: ow - 5.2, H: oh - 5.2);
        Assert.InRange(back.X1 - back.X0, room.W, room.W + 0.25);
        Assert.InRange(back.Y1 - back.Y0, room.H, room.H + 0.25);
        Assert.Equal(od, ledge + 1.8 + back.Z1, 3);
        // The cable's gap, through the plate and the rim, at the bottom edge only.
        Assert.False(Solid(parts["back"], 0.013, -room.H / 2 + 2, 1.2));
        Assert.False(Solid(parts["back"], 0.013, -room.H / 2 + 2, 6));
        Assert.True(Solid(parts["back"], 0.013, room.H / 2 - 2, 1.2));
    }

    [Fact]
    public void A_picture_bigger_than_the_board_says_how_big_it_can_be()
    {
        var e = Assert.Throws<InvalidOperationException>(() => LightFrame.Make(new(200, 112.5, 3)));
        Assert.Contains("156 mm or less", e.Message);
        Assert.Contains("120 mm or less", Assert.Throws<InvalidOperationException>(() => LightFrame.Make(new(140, 140, 3))).Message);
    }

    [Fact]
    public void A_big_board_prints_in_two_goes()
    {
        var s = new LightFrame.Spec(190, 140, 3, 192, 144);
        Assert.Contains("one at a time", Assert.Throws<InvalidOperationException>(() => LightFrame.Make(s)).Message);
        Assert.Equal(["front", "posts"], LightFrame.Make(s, LightFrame.Front).Select(p => p.Name));
        Assert.Equal(["back"], LightFrame.Make(s, LightFrame.Back).Select(p => p.Name));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Both_windows_make_a_frame_for_the_picture_they_make(bool color) => PrinterCardUiTests.UiHost.RunWaiting(() =>
    {
        var photo = Path.Combine(Path.GetTempPath(), $"frame-{Guid.NewGuid():N}.png");
        try
        {
            var px = Enumerable.Range(0, 80 * 60 * 4).Select(i => (byte)(i * 7)).ToArray();
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(80, 60, 96, 96, PixelFormats.Bgr32, null, px, 320)));
            using (var f = File.Create(photo)) enc.Save(f);
            Maker maker = color ? new ColorPhotoMaker(new GeneratorMakerTests.FakeHost(), true) : new LithophaneMaker(new GeneratorMakerTests.FakeHost());
            maker.AddRows();
            maker.AfterHeads();
            object Field(string n) => maker.GetType().GetField(n, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(maker)!;
            maker.GetType().GetField("_photo", BindingFlags.NonPublic | BindingFlags.Instance)!.SetValue(maker, photo);
            var what = (ComboBox)Field("_what");
            Assert.NotNull(maker.ProcessTweak);
            var picture = maker.Parts();
            Assert.DoesNotContain(picture, p => p.Name == "back");
            what.SelectedIndex = 1;
            Assert.Equal(["front", "posts", "back"], maker.Parts().Select(p => p.Name));
            Assert.Equal(["front", "posts", "back"], maker.PartsToSliceAsync().GetAwaiter().GetResult().Select(p => p.Name));
            Assert.All(maker.Parts(), p => Assert.Equal(1, p.Filament));
            Assert.Null(maker.ProcessTweak);      // the frame prints as the process says, not in the picture's thin layers
            Assert.Null(maker.AfterJoin);
            Assert.StartsWith("Light frame", maker.TitleFor());
            if (color) Assert.Single(maker.FilamentColors!);
            what.SelectedIndex = 3;
            Assert.Equal("back", Assert.Single(maker.Parts()).Name);
            what.SelectedIndex = 0;
            Assert.NotNull(maker.ProcessTweak);
            if (color) Assert.Equal(4, maker.FilamentColors!.Count);
        }
        finally { File.Delete(photo); }
    });

    /// <summary>Pictures to look at, when FORGECONTROL_FRAME_PICTURES names a folder.</summary>
    [Fact]
    public void Pictures()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_FRAME_PICTURES") is not { Length: > 0 } dir) return;
        foreach (var (name, s) in new[] { ("wide", new LightFrame.Spec(144, 108, 3.2)), ("phone", new LightFrame.Spec(56.3, 100, 3)) })
            File.WriteAllBytes(Path.Combine(dir, name + ".png"), LightFrame.Preview(LightFrame.Make(s), Color.FromRgb(0x50, 0x50, 0x56)));
    }
}
