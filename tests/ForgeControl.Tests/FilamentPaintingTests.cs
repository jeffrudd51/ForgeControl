using System.IO;
using System.IO.Compression;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Job 23: filament painting, a photo in layers of 2 to 4 filaments, one closed part per filament.</summary>
public class FilamentPaintingTests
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

    /// <summary>A test picture: the brightness comes from <paramref name="shade"/> at each pixel.</summary>
    static string Picture(string name, int w, int h, Func<int, int, (byte R, byte G, byte B)> shade)
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-paint-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name);
        OnSta(() =>
        {
            var px = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    var (r, g, b) = shade(x, y);
                    var i = (y * w + x) * 4;
                    px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = 255;
                }
            var bmp = BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var f = File.Create(file);
            enc.Save(f);
            return 0;
        });
        return file;
    }

    static readonly Color Dark = Color.FromRgb(20, 20, 20), White = Color.FromRgb(245, 245, 245), Orange = Color.FromRgb(224, 108, 72), Blue = Color.FromRgb(79, 134, 198);

    static FilamentPainting.Spec Spec(double width = 100, double lh = 0.12, params FilamentPainting.Filament[] fils) =>
        new(width, 0.6, lh, fils);

    static (double X0, double X1, double Y0, double Y1, double Z0, double Z1) Box(Mesh m)
    {
        var v = m.Faces.SelectMany(t => t).ToList();
        return (v.Min(p => p.X), v.Max(p => p.X), v.Min(p => p.Y), v.Max(p => p.Y), v.Min(p => p.Z), v.Max(p => p.Z));
    }

    [Fact]
    public void The_parts_are_closed_and_stack_on_whole_layers_with_no_gap_or_overlap()
    {
        var file = Picture("strip.png", 128, 64, (x, y) => { var v = (byte)(x * 255 / 127); return (v, v, v); });
        try
        {
            var spec = Spec(100, 0.12,
                new FilamentPainting.Filament(White, 3),
                new FilamentPainting.Filament(Dark, 1),
                new FilamentPainting.Filament(Orange, 2));
            var painted = FilamentPainting.Paint(file, spec);
            Assert.Equal(3, painted.Parts.Count);
            var all = painted.Parts.Select(p => Box(p.Mesh)).ToList();
            Assert.Equal(100, all.Max(b => b.X1) - all.Min(b => b.X0), 1);
            Assert.All(painted.Parts, p => NewMakersTests.Closed(p.Mesh));

            // Filaments go dark to light, bottom to top, and every layer starts and ends on a whole layer.
            Assert.Equal(new[] { 1, 2, 0 }, painted.Order);   // indices: Dark, Orange, White
            for (var band = 0; band < 3; band++)
            {
                var part = painted.Parts.First(p => p.Filament == painted.Order[band] + 1);
                var b = Box(part.Mesh);
                Assert.Equal(Stack.Z(painted.Starts[band], painted.LayerHeight, 0.2), b.Z0, 4);
                Assert.Equal(Stack.Z(painted.Ends[band], painted.LayerHeight, 0.2), b.Z1, 4);
                Assert.All(part.Mesh.Faces.SelectMany(t => t), v => { var n = v.Z < 1e-4 ? 0 : 1 + (int)Math.Round((v.Z - 0.2) / painted.LayerHeight); Assert.Equal(Stack.Z(n, painted.LayerHeight, 0.2), v.Z, 3); });
                if (band + 1 < 3) Assert.Equal(painted.Ends[band], painted.Starts[band + 1]);
            }
            Assert.Equal(0, painted.Starts[0]);
            Assert.Equal(painted.TopLayers, painted.Ends[2]);
            Assert.Equal(painted.BaseLayers, painted.HeightLayers.Cast<int>().Min());
            Assert.Equal(painted.TopLayers, painted.HeightLayers.Cast<int>().Max());
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { } }
    }

    [Fact]
    public void Each_band_is_one_closed_shell_instead_of_a_stack_of_slabs()
    {
        // One bright hill on a dark ground, so each band is a single connected shape.
        var file = Picture("hill.png", 96, 72, (x, y) =>
        {
            var dx = (x - 48) / 22.0; var dy = (y - 36) / 18.0;
            var v = (byte)Math.Clamp(70 + 150 * Math.Exp(-(dx * dx + dy * dy)), 0, 255);
            return (v, v, v);
        });
        try
        {
            var spec = Spec(100, 0.12,
                new FilamentPainting.Filament(Dark, 1), new FilamentPainting.Filament(Orange, 1), new FilamentPainting.Filament(White, 3));
            var painted = FilamentPainting.Paint(file, spec);
            Assert.Equal(3, painted.Parts.Count);
            foreach (var part in painted.Parts)
            {
                NewMakersTests.Closed(part.Mesh);
                Assert.Equal(1, Shells(part.Mesh));
            }
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { } }
    }

    /// <summary>How many pieces a mesh has: faces joined when they share a corner.</summary>
    static int Shells(Mesh m)
    {
        var parent = new Dictionary<(float, float, float), (float, float, float)>();
        (float, float, float) Find((float, float, float) v) => parent[v] == v ? v : parent[v] = Find(parent[v]);
        void Add((float, float, float) a, (float, float, float) b)
        {
            if (!parent.ContainsKey(a)) parent[a] = a;
            if (!parent.ContainsKey(b)) parent[b] = b;
            parent[Find(a)] = Find(b);
        }
        foreach (var t in m.Faces) { Add(t[0], t[1]); Add(t[1], t[2]); }
        return parent.Keys.Select(Find).Distinct().Count();
    }

    [Fact]
    public void A_black_to_white_strip_gives_the_expected_heights()
    {
        var file = Picture("strip.png", 128, 32, (x, y) => { var v = (byte)(x * 255 / 127); return (v, v, v); });
        try
        {
            // Whole layers between the base and about 3 mm: 0.1 mm gives 6 base layers and 30 at the top.
            Assert.Equal(6, FilamentPainting.LayerOf(0, 6, 30));
            Assert.Equal(30, FilamentPainting.LayerOf(1, 6, 30));
            Assert.Equal(18, FilamentPainting.LayerOf(0.5, 6, 30));

            var painted = FilamentPainting.Paint(file, Spec(100, 0.1, new FilamentPainting.Filament(Dark, 1), new FilamentPainting.Filament(White, 3)));
            Assert.Equal(6, painted.BaseLayers);
            Assert.Equal(30, painted.TopLayers);
            Assert.Equal(6, painted.HeightLayers[0, 0]);
            Assert.Equal(30, painted.HeightLayers[0, painted.Cols - 1]);
            // The height only rises across the strip from dark to light.
            for (var c = 1; c < painted.Cols; c++) Assert.True(painted.HeightLayers[0, c] >= painted.HeightLayers[0, c - 1]);

            // The top surface of the artwork follows those heights: the darkest column is at the base, the lightest at the top.
            var top = painted.Parts.SelectMany(p => p.Mesh.Faces.SelectMany(t => t)).Max(v => v.Z);
            Assert.Equal(3.1, top, 2);
            // White (filament 2) starts at the picture's middle layer and ends at the top.
            var white = Box(painted.Parts.First(p => p.Filament == 2).Mesh);
            Assert.Equal(Stack.Z(painted.Starts[1], painted.LayerHeight, 0.2), white.Z0, 4);
            Assert.Equal(3.1, white.Z1, 2);
            Assert.Equal(18, painted.Starts[1]);
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { } }
    }

    [Fact]
    public void A_four_color_150_mm_photo_stays_under_the_triangle_limit()
    {
        var random = new Random(7);
        var file = Picture("noise.png", 160, 120, (x, y) =>
        {
            var v = (byte)random.Next(0, 256);
            return ((byte)Math.Clamp(v + (x - 80), 0, 255), (byte)Math.Clamp(v + (y - 60), 0, 255), v);
        });
        try
        {
            var spec = Spec(150, 0.1, new FilamentPainting.Filament(Dark, 1), new FilamentPainting.Filament(Orange, 1),
                new FilamentPainting.Filament(Blue, 1), new FilamentPainting.Filament(White, 3));
            var painted = FilamentPainting.Paint(file, spec);
            Assert.InRange(painted.Parts.Count, 1, 4);
            Assert.True(painted.Parts.Sum(p => p.Mesh.Triangles) < 400_000, $"{painted.Parts.Sum(p => p.Mesh.Triangles)} triangles");
            Assert.All(painted.Parts, p => Assert.True(p.Mesh.Triangles > 0));
            Assert.All(painted.Parts, p => Assert.Equal("painting", p.Group));
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { } }
    }

    [Fact]
    public void An_opaque_filament_shows_its_own_colour_in_the_preview()
    {
        var red = Color.FromRgb(200, 20, 20);
        var blue = Color.FromRgb(30, 160, 230);
        var file = Picture("strip.png", 128, 32, (x, y) => { var v = (byte)(x * 255 / 127); return (v, v, v); });
        try
        {
            Assert.Equal(1.0, FilamentPainting.DefaultSeeThrough(Color.FromRgb(20, 20, 20)));
            Assert.Equal(3.0, FilamentPainting.DefaultSeeThrough(Colors.White));

            // Both filaments do not let light through: the top layer is its own colour, with no blend from below.
            var look = FilamentPainting.Looks(file, Spec(100, 0.12,
                new FilamentPainting.Filament(red, 0), new FilamentPainting.Filament(blue, 0)));
            byte[] Px(int x) { var i = (0 * look.Width + x) * 4; return new[] { look.Rgba[i], look.Rgba[i + 1], look.Rgba[i + 2] }; }
            Assert.Equal(new byte[] { 200, 20, 20 }, Px(0));                      // darkest: only the dark filament
            Assert.Equal(new byte[] { 30, 160, 230 }, Px(look.Width - 1));         // lightest: the light filament on top

            // With see-through, light parts blend with the layers below instead of showing the top colour alone.
            var blend = FilamentPainting.Looks(file, Spec(100, 0.12,
                new FilamentPainting.Filament(red, 1), new FilamentPainting.Filament(blue, 3)));
            var i0 = (0 * blend.Width + 0) * 4;
            Assert.Equal(200, blend.Rgba[i0]);
            var il = (blend.Width - 1) * 4;
            Assert.True(blend.Rgba[il + 2] > 20 && blend.Rgba[il] > 20, "the light filament blends with what is below it");
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { } }
    }

    [Fact]
    public void Each_filament_prints_from_its_own_toolhead_in_the_order_given()
    {
        // The window's rows are passed in its order; the parts keep that filament number so the right toolhead prints each.
        var file = Picture("strip.png", 64, 32, (x, y) => { var v = (byte)(x * 255 / 63); return (v, v, v); });
        try
        {
            var spec = Spec(80, 0.12,
                new FilamentPainting.Filament(White, 3), new FilamentPainting.Filament(Orange, 1), new FilamentPainting.Filament(Dark, 1));
            var painted = FilamentPainting.Paint(file, spec);
            Assert.Equal(new[] { 2, 1, 0 }, painted.Order);
            Assert.All(painted.Parts, p => Assert.Equal("painting", p.Group));
            Assert.Equal(painted.Order.Select(i => i + 1).OrderBy(i => i), painted.Parts.Select(p => p.Filament).OrderBy(i => i));
            Assert.Equal(0, Box(painted.Parts.First(p => p.Filament == 3).Mesh).Z0, 4);   // Dark (row 3) is the bottom, on filament 3
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { } }
    }

    [Fact]
    public void The_painting_refuses_bad_sizes_and_counts()
    {
        var file = Picture("one.png", 32, 32, (x, y) => (120, 120, 120));
        try
        {
            Assert.Contains("width is 40 to 250", Assert.Throws<InvalidOperationException>(() =>
                FilamentPainting.Make(file, Spec(30, 0.12, new FilamentPainting.Filament(Dark, 1), new FilamentPainting.Filament(White, 3)))).Message);
            Assert.Contains("2 to 4 filaments", Assert.Throws<InvalidOperationException>(() =>
                FilamentPainting.Make(file, Spec(100, 0.12, new FilamentPainting.Filament(Dark, 1)))).Message);
            Assert.Contains("layer height is 0.08 to 0.2", Assert.Throws<InvalidOperationException>(() =>
                FilamentPainting.Make(file, Spec(100, 0.3, new FilamentPainting.Filament(Dark, 1), new FilamentPainting.Filament(White, 3)))).Message);
            Assert.Contains("no picture", Assert.Throws<InvalidOperationException>(() =>
                FilamentPainting.Make(file + ".missing", Spec(100, 0.12, new FilamentPainting.Filament(Dark, 1), new FilamentPainting.Filament(White, 3)))).Message);
        }
        finally { try { Directory.Delete(Path.GetDirectoryName(file)!, true); } catch { } }
    }

    [Fact]
    public void The_slicer_project_gets_the_same_layer_height_and_first_layer_on_the_object()
    {
        var file = Path.Combine(Path.GetTempPath(), "fc-3mf-" + Guid.NewGuid().ToString("N")[..8] + ".3mf");
        try
        {
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                var entry = zip.CreateEntry("Metadata/model_settings.config");
                using var w = new StreamWriter(entry.Open());
                w.Write("<config><object id=\"1\"><metadata key=\"name\" value=\"painting\"/></object></config>");
            }
            Slicer3mf.SetObjectLayerHeight(file, 0.12, 0.2);
            using (var zip = ZipFile.OpenRead(file))
            {
                using var r = new StreamReader(zip.GetEntry("Metadata/model_settings.config")!.Open());
                var text = r.ReadToEnd();
                Assert.Contains("key=\"layer_height\" value=\"0.12\"", text);
                Assert.Contains("key=\"initial_layer_print_height\" value=\"0.2\"", text);
                Assert.Contains("key=\"name\" value=\"painting\"", text);
            }
        }
        finally { try { File.Delete(file); } catch { } }
    }
}
