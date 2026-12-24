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
                    if (p.Filament != 1) Assert.True(p.Mesh.Faces.SelectMany(t => t).Min(v => v.Z) > 0.2 - 1e-4, $"{p.Name} on the plate, backlit {backlit}");
                }
                if (!backlit)
                {
                    // In ordinary light the face is flat, a whole number of layers above a 0.2 mm first one, and every color
                    // reaches up to it; where a color has a cell's worth, its underside is a whole number of layers down.
                    var face = ColorPhoto.Thickness(plan, spec);
                    var layers = (face - 0.2) / spec.LayerHeight;
                    Assert.Equal(Math.Round(layers), layers, 2);
                    foreach (var p in parts.Where(p => p.Filament != 1))
                    {
                        Assert.Equal(face, p.Mesh.Faces.SelectMany(t => t).Max(v => v.Z), 3);
                        var deep = (face - p.Mesh.Faces.SelectMany(t => t).Min(v => v.Z)) / spec.LayerHeight;
                        Assert.Equal(Math.Round(deep), deep, 2);
                    }
                }
                // The white on the plate covers the whole picture.
                var floor = parts.Where(p => p.Filament == 1).SelectMany(p => p.Mesh.Faces).Where(t => t.All(v => Math.Abs(v.Z) < 1e-4))
                    .Sum(t => Math.Abs((t[1].X - t[0].X) * (t[2].Y - t[0].Y) - (t[2].X - t[0].X) * (t[1].Y - t[0].Y)) / 2);
                Assert.Equal(plan.Width * plan.Height, floor, 0);
                Assert.Equal(ColorPhoto.Thickness(plan, spec), parts.SelectMany(p => p.Mesh.Faces).SelectMany(t => t).Max(v => v.Z), 3);
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Seen on a print: "the color looked very pixelated and the detail was rough compared to the first one".</summary>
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
            for (var c = At(2); c < At(46); c++) Assert.InRange(top[r, c + 1] - top[r, c], -0.05, 0.05);
            // The thin line is there, in the white; the colors under it stay soft.
            Assert.True(top[r, At(50.4)] - top[r, At(47)] > 0.4, "the line shows");
            foreach (var color in plan.Smooth.ColorTops)
                for (var c = 0; c < plan.Cols - 1; c++) Assert.InRange(color[r, c + 1] - color[r, c], -0.2, 0.2);
            // The white is listed first and is the whole panel, so each color takes its share out of it; none sticks out.
            Assert.Equal(("white", 1), (parts[0].Name, parts[0].Filament));
            Assert.True(parts.Count > 1);
            for (var rr = 0; rr < plan.Rows; rr++)
            for (var c = 0; c < plan.Cols; c++)
                Assert.True(top[rr, c] > plan.Smooth.ColorTops[2][rr, c] + 0.2, "white over every color");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    /// <summary>Tonight's print would have shown pinkish and yellowish patches on the faces: colour one whole layer at a time.</summary>
    [Fact]
    public void Between_two_layers_a_back_lit_color_is_blended_in_fine_lines()
    {
        var dir = TempDir();
        try
        {
            // One even skin tone, 100 x 50 mm: its colours fall between whole layers.
            var file = Path.Combine(dir, "skin.png");
            TextMesh.OnSta(() =>
            {
                const int w = 400, h = 200;
                var px = new byte[w * h * 4];
                for (var i = 0; i < px.Length; i += 4) { px[i] = 128; px[i + 1] = 158; px[i + 2] = 205; px[i + 3] = 255; }
                var enc = new PngBitmapEncoder();
                enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
                using var f = File.Create(file);
                enc.Save(f);
                return 0;
            });
            var spec = Spec(true, 100);
            var plan = ColorPhoto.Work(file, spec);
            var absorb = spec.Colors.Select(f => new double[] { f.Color.R, f.Color.G, f.Color.B }.Select(v => Math.Log(Math.Max(v, 8) / 255) / f.SeeThrough).ToArray()).ToArray();
            var dark = 0.05 * 255;
            var want = ColorPhoto.Fit(absorb, new[] { 1, (158 + dark) / (205 + dark), (128 + dark) / (205 + dark) }, spec.Depth, 1);
            var lines = 0;
            for (var k = 0; k < 3; k++)
            {
                var cells = plan.ColorLayers[k].Cast<int>().ToList();
                // At most two thicknesses, one layer apart, and on average the colour that was asked for.
                Assert.InRange(cells.Max() - cells.Min(), 0, 1);
                Assert.InRange(cells.Average() * spec.LayerHeight - want[k], -0.25 * spec.LayerHeight, 0.25 * spec.LayerHeight);
                // The lines run along the longer side, all the way: nothing changes along them.
                for (var c = 1; c < plan.Cols; c++) Assert.Equal(plan.ColorLayers[k][20, 0], plan.ColorLayers[k][20, c]);
                if (cells.Max() > cells.Min()) lines++;
            }
            Assert.True(lines > 0, "the tone falls between layers");
            // The white evens out the light the lines take: its own thickness changes with them, by no more than about a layer.
            var white = Enumerable.Range(10, plan.Rows - 20).Select(r => plan.Smooth!.Top[r, 50]).ToList();
            Assert.InRange(white.Max() - white.Min(), 0, 2 * spec.LayerHeight);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Back_lit_skin_gets_as_little_magenta_and_yellow_as_real_filament_needs()
    {
        // With every color at 1.2 mm a cheek got 0.16 mm of magenta and of yellow, and printed red and dark.
        var see = ColorPhoto.LitSeeThrough;
        var fils = new[] { Color.FromRgb(0, 163, 224), Color.FromRgb(197, 46, 121), Color.FromRgb(255, 241, 63) };
        var absorb = fils.Select((c, i) => new double[] { c.R, c.G, c.B }.Select(v => Math.Log(Math.Max(v, 8) / 255) / see[i + 1]).ToArray()).ToArray();
        // One 0.1 mm layer, lit: magenta lets about 0.63 to 0.69 of the green through, yellow 0.52 to 0.63 of the blue,
        // cyan 0.53 to 0.57 of the red (the published colors of one and of two layers).
        Assert.InRange(Math.Exp(absorb[1][1] * 0.1), 0.60, 0.70);
        Assert.InRange(Math.Exp(absorb[2][2] * 0.1), 0.50, 0.64);
        Assert.InRange(Math.Exp(absorb[0][0] * 0.1), 0.50, 0.60);
        var cheek = ColorPhoto.Fit(absorb, [1, 0.80, 0.66], 0.8, 1);
        Assert.InRange(cheek[1], 0.02, 0.08);
        Assert.InRange(cheek[2], 0.02, 0.09);
        Assert.True(cheek[0] < 0.01);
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
    public void In_ordinary_light_a_big_photo_keeps_fine_cells_and_colors_share_the_dark_instead_of_stacking()
    {
        var dir = TempDir();
        try
        {
            // One even grey-pink all over: between two whole layers of more than one color.
            var photo = Path.Combine(dir, "even.png");
            const int n = 200;
            var px = Enumerable.Range(0, n * n).SelectMany(_ => new byte[] { 196, 186, 214, 255 }).ToArray();
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(n, n, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, n * 4)));
            using (var f = File.Create(photo)) enc.Save(f);
            var (_, plan) = ColorPhoto.Build(photo, Spec(false, 210));
            Assert.InRange(plan.Width / plan.Cols, 0.74, 0.82);   // it was 1.7 mm on a photo this size
            var small = ColorPhoto.Work(photo, Spec(false, 100));
            Assert.InRange(small.Width / small.Cols, 0.57, 0.63);
            // Cyan and magenta dots avoid each other: together less often than chance would have it.
            var (c, m) = (plan.ColorLayers[0], plan.ColorLayers[1]);
            double cells = plan.Rows * plan.Cols, low = c.Cast<int>().Min(), lowM = m.Cast<int>().Min();
            double cs = 0, ms = 0, both = 0;
            for (var r = 0; r < plan.Rows; r++)
            for (var k = 0; k < plan.Cols; k++)
            {
                bool a = c[r, k] > low, b = m[r, k] > lowM;
                if (a) cs++; if (b) ms++; if (a && b) both++;
            }
            Assert.True(cs > cells * 0.05 && ms > cells * 0.05, $"nothing to blend: {cs}, {ms} of {cells}");
            Assert.True(both < 0.8 * cs * ms / cells, $"{both} together, {cs * ms / cells:0} by chance");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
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
