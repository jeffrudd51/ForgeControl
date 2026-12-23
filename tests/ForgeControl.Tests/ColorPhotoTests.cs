using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The color photo and the color lithophane: closed solids, the right size each way round, colors where the photo has them.</summary>
public class ColorPhotoTests
{
    static readonly FilamentPainting.Filament White = new(Color.FromRgb(245, 245, 240), 0.8);
    static readonly FilamentPainting.Filament[] Cmy =
    {
        new(Color.FromRgb(0, 168, 224), 1.2), new(Color.FromRgb(224, 30, 140), 1.2), new(Color.FromRgb(248, 224, 16), 1.2),
    };

    static ColorPhoto.Spec Spec(bool backlit, double size = 60, int turn = 0, bool stand = false) =>
        new(size, turn, 0.08, backlit ? 0.8 : 0.48, Cmy, White, backlit, backlit ? 0.6 : 0.8, backlit ? 2.4 : 0.8, stand);

    /// <summary>A picture: four bands across (red, green, blue, black), <paramref name="w"/> by <paramref name="h"/> pixels.</summary>
    static string Bands(string dir, int w, int h)
    {
        var file = Path.Combine(dir, $"bands{w}x{h}.png");
        TextMesh.OnSta(() =>
        {
            var px = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                var band = x * 4 / w;
                (byte r, byte g, byte b) = band switch { 0 => ((byte)230, (byte)20, (byte)20), 1 => ((byte)20, (byte)200, (byte)40), 2 => ((byte)20, (byte)40, (byte)220), _ => ((byte)10, (byte)10, (byte)10) };
                px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255;
            }
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
            using var f = File.Create(file);
            enc.Save(f);
            return 0;
        });
        return file;
    }

    static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-color-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    static double Volume(Mesh m) => m.Faces.Sum(t =>
        ((double)t[0].X * ((double)t[1].Y * t[2].Z - (double)t[1].Z * t[2].Y) - (double)t[0].Y * ((double)t[1].X * t[2].Z - (double)t[1].Z * t[2].X)
         + (double)t[0].Z * ((double)t[1].X * t[2].Y - (double)t[1].Y * t[2].X)) / 6);

    /// <summary>Every edge is used once each way: the mesh is closed, with no cracks and no T-junctions.</summary>
    static void AssertClosed(Mesh m, string what)
    {
        var edges = new Dictionary<(long, long, long, long, long, long), int>();
        static (long, long, long) K((float X, float Y, float Z) p) => ((long)Math.Round(p.X * 1e4), (long)Math.Round(p.Y * 1e4), (long)Math.Round(p.Z * 1e4));
        foreach (var t in m.Faces)
            for (var i = 0; i < 3; i++)
            {
                var (a, b) = (K(t[i]), K(t[(i + 1) % 3]));
                var key = (a.Item1, a.Item2, a.Item3, b.Item1, b.Item2, b.Item3);
                edges[key] = edges.GetValueOrDefault(key) + 1;
            }
        foreach (var (e, n) in edges)
        {
            var back = (e.Item4, e.Item5, e.Item6, e.Item1, e.Item2, e.Item3);
            Assert.True(edges.GetValueOrDefault(back) == n, $"{what}: an edge without its partner at ({e.Item1 / 1e4}, {e.Item2 / 1e4}, {e.Item3 / 1e4})");
        }
    }

    [Fact]
    public void A_stack_with_a_changing_bottom_and_top_is_closed_and_holds_its_cells()
    {
        var rnd = new Random(7);
        const int rows = 9, cols = 11;
        var lo = new int[rows, cols];
        var hi = new int[rows, cols];
        double cells = 0;
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
        {
            lo[r, c] = rnd.Next(0, 5);
            hi[r, c] = lo[r, c] + (rnd.Next(4) == 0 ? 0 : rnd.Next(1, 6));   // some cells empty
            cells += hi[r, c] - lo[r, c];
        }
        var m = Stack.Solid(lo, hi, rows, cols, 0.5, -2, -2, 0.1);
        AssertClosed(m, "random stack");
        Assert.Equal(cells * 0.5 * 0.5 * 0.1, Volume(m), 6);
    }

    [Fact]
    public void Landscape_and_portrait_photos_keep_their_shape_and_a_turn_swaps_them()
    {
        var dir = TempDir();
        try
        {
            var wide = ColorPhoto.Work(Bands(dir, 80, 40), Spec(false, 100));
            Assert.Equal(100, wide.Width, 3);
            Assert.Equal(50, wide.Height, 3);
            var tall = ColorPhoto.Work(Bands(dir, 40, 80), Spec(false, 100));
            Assert.Equal(50, tall.Width, 3);
            Assert.Equal(100, tall.Height, 3);
            var turned = ColorPhoto.Work(Bands(dir, 80, 40), Spec(false, 100, turn: 1));
            Assert.Equal(50, turned.Width, 3);
            Assert.Equal(100, turned.Height, 3);
            // The lithophane's shape follows the turn too, read from the file's header.
            Assert.Equal((40, 80), Lithophane.ShapeOf(Bands(dir, 80, 40), 1));
            Assert.Equal((80, 40), Lithophane.ShapeOf(Bands(dir, 80, 40), 2));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Each_color_goes_where_the_photo_has_it()
    {
        var dir = TempDir();
        try
        {
            foreach (var backlit in new[] { false, true })
            {
                var s = Spec(backlit, 80);
                var plan = ColorPhoto.Work(Bands(dir, 80, 40), s);
                int At(int k, int band) => plan.ColorLayers[k][plan.Rows / 2, (int)((band + 0.5) * plan.Cols / 4)];
                // Red is magenta and yellow with little cyan; green is cyan and yellow; blue is cyan and magenta.
                Assert.True(At(1, 0) > At(0, 0) && At(2, 0) > At(0, 0), $"red, backlit {backlit}");
                Assert.True(At(0, 1) > At(1, 1) && At(2, 1) > At(1, 1), $"green, backlit {backlit}");
                Assert.True(At(0, 2) > At(2, 2) && At(1, 2) > At(2, 2), $"blue, backlit {backlit}");
                // The look worked out from the layers keeps the photo's colors in order.
                var look = ColorPhoto.Looks(plan, s);
                byte Ch(int band, int ch) => look.Rgba[((plan.Rows / 2) * plan.Cols + (int)((band + 0.5) * plan.Cols / 4)) * 4 + ch];
                Assert.True(Ch(0, 0) > Ch(0, 1) && Ch(0, 0) > Ch(0, 2), $"red looks red, backlit {backlit}");
                Assert.True(Ch(1, 1) > Ch(1, 0) && Ch(1, 1) > Ch(1, 2), $"green looks green, backlit {backlit}");
                Assert.True(Ch(2, 2) > Ch(2, 0), $"blue looks blue, backlit {backlit}");
                if (backlit)
                {
                    // Back-lit, the white is thick where the photo is black and thinner where it is bright.
                    Assert.True(plan.WhiteLayers[plan.Rows / 2, plan.Cols * 7 / 8] > plan.WhiteLayers[plan.Rows / 2, plan.Cols / 8]);
                }
                else
                {
                    // Front-lit, black is all three colors, thick.
                    Assert.True(Enumerable.Range(0, 3).Sum(k => At(k, 3)) > Enumerable.Range(0, 3).Sum(k => At(k, 0)));
                }
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void The_parts_are_closed_on_four_toolheads_and_the_stand_fits_the_panel()
    {
        var dir = TempDir();
        try
        {
            // Front-lit: white at the back, the colors on top; the face is flat.
            var front = ColorPhoto.Make(Bands(dir, 40, 60), Spec(false, 60, stand: true));
            var picture = front.Where(p => p.Group == "picture").ToList();
            Assert.Equal(new[] { 1, 2, 3, 4 }, picture.Where(p => p.Name != "tab").Select(p => p.Filament).OrderBy(f => f));
            foreach (var p in front) { AssertClosed(p.Mesh, p.Name); Assert.True(Volume(p.Mesh) > 0, p.Name); }
            var all = picture.SelectMany(p => p.Mesh.Faces).SelectMany(t => t).ToList();
            var topZ = all.Max(v => v.Z);
            var face = picture.Where(p => p.Name != "tab").SelectMany(p => p.Mesh.Faces).Where(t => t.All(v => v.Z > topZ - 1e-4)).ToList();
            Assert.NotEmpty(face);
            Assert.Equal(0, all.Min(v => v.Z), 4);
            // A portrait photo 60 mm tall: the stand is as wide as the panel (40 mm + play + walls), with a foot behind, not a shelf.
            var stand = Assert.Single(front, p => p.Group == "stand").Mesh.Faces.SelectMany(t => t).ToList();
            var spanX = stand.Max(v => v.X) - stand.Min(v => v.X);
            var spanY = stand.Max(v => v.Y) - stand.Min(v => v.Y);
            Assert.True(Math.Abs(Math.Max(spanX, spanY) - 50.4) < 0.05, $"stand {spanX} x {spanY}");
            Assert.True(Math.Min(spanX, spanY) < 45, $"a foot, not a tea light shelf: {spanX} x {spanY}");

            // Back-lit: the colors on the bed, the white lithophane on top, and a stand with a shelf for a tea light.
            var back = ColorPhoto.Make(Bands(dir, 80, 40), Spec(true, 80, stand: true));
            foreach (var p in back) AssertClosed(p.Mesh, "back-lit " + p.Name);
            var shelf = Assert.Single(back, p => p.Group == "stand").Mesh.Faces.SelectMany(t => t).ToList();
            Assert.True(Math.Min(shelf.Max(v => v.X) - shelf.Min(v => v.X), shelf.Max(v => v.Y) - shelf.Min(v => v.Y)) > 45);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Only_white_touches_the_plate_and_the_first_layer_is_thick_enough_to_stick()
    {
        var dir = TempDir();
        try
        {
            foreach (var backlit in new[] { false, true })
            {
                var spec = Spec(backlit, 80);
                var (parts, plan) = ColorPhoto.Build(Bands(dir, 80, 40), spec);
                foreach (var p in parts)
                {
                    AssertClosed(p.Mesh, p.Name);
                    if (backlit) { if (p.Filament != 1) Assert.True(p.Mesh.Faces.SelectMany(t => t).Min(v => v.Z) > 0.2 - 1e-4, $"{p.Name} on the plate"); }
                    else foreach (var v in p.Mesh.Faces.Where(t => t[0].Z == t[1].Z && t[1].Z == t[2].Z).SelectMany(t => t))
                    {
                        // On the plate, or on a whole layer above a 0.2 mm first one; the colors never lower than that.
                        var layers = (v.Z - 0.2) / spec.LayerHeight;
                        Assert.True(Math.Abs(v.Z) < 1e-4 || v.Z > 0.2 - 1e-4 && Math.Abs(layers - Math.Round(layers)) < 1e-2, $"{p.Name} at {v.Z}");
                        if (p.Filament != 1) Assert.True(v.Z > 0.2 - 1e-4, $"{p.Name} on the plate, backlit {backlit}");
                    }
                }
                // The white on the plate covers the whole picture.
                var floor = parts.Where(p => p.Filament == 1).SelectMany(p => p.Mesh.Faces).Where(t => t.All(v => Math.Abs(v.Z) < 1e-4))
                    .Sum(t => Math.Abs((t[1].X - t[0].X) * (t[2].Y - t[0].Y) - (t[2].X - t[0].X) * (t[1].Y - t[0].Y)) / 2);
                Assert.Equal(backlit ? plan.Width * plan.Height : plan.Width * plan.Rows * plan.Width / plan.Cols, floor, 0);
                Assert.Equal(ColorPhoto.Thickness(plan, spec), parts.SelectMany(p => p.Mesh.Faces).SelectMany(t => t).Max(v => v.Z), 3);
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Jeff: "the color looked very pixelated and the detail was rough compared to the first one".</summary>
    [Fact]
    public void A_back_lit_picture_is_smooth_with_the_detail_in_the_white()
    {
        var dir = TempDir();
        try
        {
            // A soft slope from light to dark orange, and one thin dark line, 0.8 mm wide on the panel.
            var file = Path.Combine(dir, "slope.png");
            TextMesh.OnSta(() =>
            {
                const int w = 1000, h = 500;
                var px = new byte[w * h * 4];
                for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var (i, v) = ((y * w + x) * 4, x is >= 500 and < 508 ? 0.1 : 1 - 0.6 * x / w);
                    px[i] = (byte)(60 * v); px[i + 1] = (byte)(150 * v); px[i + 2] = (byte)(240 * v); px[i + 3] = 255;
                }
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
                using var f = File.Create(file);
                enc.Save(f);
                return 0;
            });
            var spec = Spec(true, 100);
            var (parts, plan) = ColorPhoto.Build(file, spec);
            var top = plan.Smooth!.Top;
            var r = plan.Rows / 2;
            int At(double mm) => (int)Math.Round(mm / 100 * (plan.Cols - 1));
            // As fine as the plain lithophane, and no steps or speckle: each point is within a hair of the next.
            Assert.True(plan.Width / (plan.Cols - 1) <= 0.45, "0.4 mm points");
            for (var c = At(2); c < At(46); c++) Assert.InRange(top[r, c + 1] - top[r, c], -0.02, 0.03);
            // The thin line is there, in the white; the colors under it stay soft.
            Assert.True(top[r, At(50.4)] - top[r, At(47)] > 0.4, "the line shows");
            foreach (var color in plan.Smooth.ColorTops)
                for (var c = 0; c < plan.Cols - 1; c++) Assert.InRange(color[r, c + 1] - color[r, c], -0.2, 0.2);
            // Whole colors, no single dots: a colour's layers change only a few times across the slope.
            foreach (var k in plan.ColorLayers)
                Assert.InRange(Enumerable.Range(0, plan.Cols - 1).Count(c => k[r, c] != k[r, c + 1]), 0, 24);
            // The white is listed first and is the whole panel, so each color takes its share out of it; none sticks out.
            Assert.Equal(("white", 1), (parts[0].Name, parts[0].Filament));
            Assert.True(parts.Count > 1);
            for (var rr = 0; rr < plan.Rows; rr++)
            for (var c = 0; c < plan.Cols; c++)
                Assert.True(top[rr, c] > plan.Smooth.ColorTops[2][rr, c] + 0.2, "white over every color");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_back_lit_picture_is_printed_solid()
    {
        var p = new System.Text.Json.Nodes.JsonObject { ["sparse_infill_density"] = "15%", ["ironing_type"] = "topmost", ["top_shell_layers"] = "9", ["brim_type"] = "auto_brim" };
        ColorPhoto.BacklitProcess(p);
        Assert.Equal("100%", p["sparse_infill_density"]!.ToString());
        Assert.Equal("no ironing", p["ironing_type"]!.ToString());
        Assert.Equal("0", p["top_shell_layers"]!.ToString());
        Assert.Equal("auto_brim", p["brim_type"]!.ToString());
        Assert.False(p.ContainsKey("brim_width"));
    }

    [Fact]
    public void A_taller_panel_gets_a_deeper_slot()
    {
        Assert.Equal(6, Lithophane.SlotFor(80));
        Assert.Equal(6, Lithophane.SlotFor(100));
        Assert.Equal(8, Lithophane.SlotFor(150));
        Assert.Equal(12, Lithophane.SlotFor(260));
    }
}
