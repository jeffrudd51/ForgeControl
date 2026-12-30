using System.IO;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;
using static ForgeControl.Tests.NewMakersTests;

namespace ForgeControl.Tests;

public class OrnamentTests
{
    static void Shot(string name, Signs.Made made, bool hang = false)
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_TOOL_SHOTS") is not { Length: > 0 } folder) return;
        var parts = hang ? Baubles.Hanging(made.Parts) : made.Parts;
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), Generators.Preview(parts, made.Look.Select(c => Color.FromRgb(c.R, c.G, c.B)).ToList()));
        // From straight above, painted by what is on top: the scene as it is drawn.
        if (hang) return;
        var b = Box(made.Parts[0].Mesh);
        const double dot = 0.06;
        int w = (int)((b.X1 - b.X0) / dot) + 1, h = (int)((b.Y1 - b.Y0) / dot) + 1;
        var z = new double[w * h];
        var px = new byte[w * h * 4];
        foreach (var p in made.Parts)
            foreach (var t in p.Mesh.Faces)
            {
                double ax = (t[0].X - b.X0) / dot, ay = (t[0].Y - b.Y0) / dot, bx = (t[1].X - b.X0) / dot, by = (t[1].Y - b.Y0) / dot, cx = (t[2].X - b.X0) / dot, cy = (t[2].Y - b.Y0) / dot;
                var area = (bx - ax) * (cy - ay) - (by - ay) * (cx - ax);
                if (area <= 1e-6) continue;
                for (var y = Math.Max(0, (int)Math.Min(ay, Math.Min(by, cy))); y <= Math.Min(h - 1, Math.Max(ay, Math.Max(by, cy))); y++)
                    for (var x = Math.Max(0, (int)Math.Min(ax, Math.Min(bx, cx))); x <= Math.Min(w - 1, Math.Max(ax, Math.Max(bx, cx))); x++)
                    {
                        if ((bx - ax) * (y - ay) - (by - ay) * (x - ax) < 0 || (cx - bx) * (y - by) - (cy - by) * (x - bx) < 0 || (ax - cx) * (y - cy) - (ay - cy) * (x - cx) < 0 || t[0].Z <= z[y * w + x]) continue;
                        z[y * w + x] = t[0].Z;
                        var c = made.Look[p.Filament - 1];
                        var k = 1.0;
                        var i = ((h - 1 - y) * w + x) * 4;
                        (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)(c.B * k), (byte)(c.G * k), (byte)(c.R * k), 255);
                    }
            }
        // Light from the top left: what is higher shades what lies below it, and edges toward the light shine a little.
        const int over = 3;
        int pw = w / over, ph = h / over;
        var small = new byte[pw * ph * 4];
        System.Threading.Tasks.Parallel.For(0, ph, py =>
        {
            for (var px2 = 0; px2 < pw; px2++)
            {
                double r = 0, g = 0, bl = 0, a = 0;
                for (var sy = 0; sy < over; sy++)
                    for (var sx = 0; sx < over; sx++)
                    {
                        int x = px2 * over + sx, y = h - 1 - (py * over + sy);
                        var here = z[y * w + x];
                        var i = ((h - 1 - y) * w + x) * 4;
                        var dark = 0.0;
                        for (var n = 1; n <= 8; n++)
                        {
                            int qx = x - n * 3, qy = y + n * 3;
                            if (qx >= 0 && qy < h && z[qy * w + qx] - here > n * 0.16) dark++;
                        }
                        double Z(int ex, int ey) => ex >= 0 && ey >= 0 && ex < w && ey < h ? z[ey * w + ex] : 0;
                        var edge = Math.Clamp((here - Z(x - 3, y + 3)) * 0.35, 0, 0.22) - Math.Clamp((here - Z(x + 3, y - 3)) * 0.3, 0, 0.18);
                        var k = (1 - 0.07 * dark) * (0.92 + edge);
                        if (here <= 0) { a += 255 * 0.06 * dark; continue; }
                        bl += Math.Min(255, px[i] * k); g += Math.Min(255, px[i + 1] * k); r += Math.Min(255, px[i + 2] * k); a += 255;
                    }
                var o = (py * pw + px2) * 4;
                double all = over * over;
                (small[o], small[o + 1], small[o + 2], small[o + 3]) = ((byte)(bl / all), (byte)(g / all), (byte)(r / all), (byte)Math.Min(255, a / all));
            }
        });
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(System.Windows.Media.Imaging.BitmapSource.Create(pw, ph, 96, 96, PixelFormats.Pbgra32, null, small, pw * 4)));
        using var f = File.Create(Path.Combine(folder, name + "-top.png"));
        enc.Save(f);
    }

    [Theory]
    [InlineData("ball", "flakes", "Riley", "2026", false), InlineData("bow", "flakes", "Brenna", "", true), InlineData("drop", "flakes", "Grace", "", false), InlineData("lantern", "stars", "Samantha", "", false)]
    [InlineData("bell", "stars", "Riley", "", false), InlineData("tree", "flakes", "Grace", "2026", false), InlineData("house", "woods", "Brenna", "", false), InlineData("ball", "woods", "Samantha", "", false), InlineData("ball", "flakes", "Jörg i", "", false)]
    public void A_cut_out_is_one_piece_with_its_name_on_top(string frame, string fill, string name, string more, bool tilt)
    {
        foreach (var colors in new[] { 3, 1 })
        {
            var made = CutOuts.Make(new(frame, fill, name, more, Tilt: tilt, Colors: colors));
            if (colors == 3) Shot($"cut-{frame}-{fill}-{name[0]}", made);
            foreach (var p in made.Parts) Closed(p.Mesh);
            Assert.InRange(made.High, 90, 115);
            // One piece on the bed, with plenty cut out of it.
            var down = OnePiece(made.Parts);
            var area = down.Sum(f => Math.Abs((f[1].X - f[0].X) * (f[2].Y - f[0].Y) - (f[1].Y - f[0].Y) * (f[2].X - f[0].X)) / 2);
            Assert.InRange(area / (made.Wide * made.High), 0.18, 0.6);
            Assert.Equal(3.8, Box(made.Parts.Single(p => p.Name == "name").Mesh).Z1, 3);
        }
    }

    public static TheoryData<string, string> Designs()
    {
        var d = new TheoryData<string, string>();
        foreach (var (f, n) in CutOuts.Fills.Zip(new[] { "Olivia", "Benjamin", "Grace", "Sophia", "Lucas", "Noah", "Mia", "The Rileys", "Riley", "Brenna" })) d.Add(f.Tag, n);
        return d;
    }

    [Theory, MemberData(nameof(Designs))]
    public void Every_design_holds_together_in_every_frame(string fill, string name)
    {
        foreach (var (frame, _) in CutOuts.Frames.Select(f => (f.Tag, 0)))
        {
            var made = CutOuts.Make(new(frame, fill, name, Font: "Script MT Bold", Colors: frame == "ball" ? 3 : 1));
            if (frame == "ball" || fill is "flake" or "holly" or "scrolls") Shot($"design-{fill}-{frame}", made);
            foreach (var p in made.Parts) Closed(p.Mesh);
            OnePiece(made.Parts);
        }
    }

    [Theory]
    [InlineData("Riley, Brenna, Grace", "2026"), InlineData("Liam, Emily, Oliver, Madison, Benjamin", "2026"), InlineData("Al, Bo, Cy, Di, Ed, Flo, Gus, Christopher", ""), InlineData("Samantha", "2026")]
    public void A_family_tree_has_a_row_for_every_name(string names, string year)
    {
        var made = Ornaments.Make(new("family", names, year, Font: "Georgia", Size: 120));
        Shot($"family-{names.Split(',').Length}", made);
        foreach (var p in made.Parts) Closed(p.Mesh);
        Assert.Equal([1, 2, 3, 4], made.Parts.Select(p => p.Filament));
        Assert.Equal(120, made.High, 1.0);
        Assert.Contains("eight", Assert.Throws<InvalidOperationException>(() => Ornaments.Make(new("family", "a,b,c,d,e,f,g,h,i"))).Message);
    }

    [Theory]
    [InlineData("Script MT Bold"), InlineData("Brush Script MT"), InlineData("Lucida Handwriting"), InlineData("Monotype Corsiva"), InlineData("Gabriola"), InlineData("Segoe UI")]
    public void A_cut_out_holds_together_in_every_script(string font)
    {
        foreach (var (name, frame) in new[] { ("Brenna", "bow"), ("Christopher", "drop"), ("Jill", "bell") })
        {
            var made = CutOuts.Make(new(frame, "flakes", name, Font: font, Colors: 3));
            Shot($"font-{font.Replace(" ", "")}-{name}", made);
            foreach (var p in made.Parts) Closed(p.Mesh);
            OnePiece(made.Parts);
        }
    }

    /// <summary>What lies on the bed hangs together.</summary>
    static List<(float X, float Y, float Z)[]> OnePiece(List<GeneratedPart> parts)
    {
        var down = parts[0].Mesh.Faces.Where(f => f.All(v => v.Z == 0)).ToList();
        var root = new Dictionary<(float, float), (float, float)>();
        (float, float) Find((float, float) k) { while (root.TryGetValue(k, out var up) && up != k) k = up; return k; }
        foreach (var f in down) { var a = Find(((float)f[0].X, (float)f[0].Y)); foreach (var v in f) root[Find(((float)v.X, (float)v.Y))] = a; }
        Assert.Single(down.Select(f => Find(((float)f[0].X, (float)f[0].Y))).Distinct());
        return down;
    }

    [Fact]
    public void A_cut_out_says_when_the_name_does_not_fit()
    {
        Assert.Contains("too long", Assert.Throws<InvalidOperationException>(() => CutOuts.Make(new(Name: new string('W', 40), Size: 60))).Message);
        Assert.Contains("Type a name", Assert.Throws<InvalidOperationException>(() => CutOuts.Make(new())).Message);
    }

    public static TheoryData<string> Scenes() => new(Ornaments.Scenes.Select(s => s.Tag));

    [Theory, MemberData(nameof(Scenes))]
    public void Every_scene_is_solid_and_carries_its_name_and_its_back(string scene)
    {
        var made = Ornaments.Make(new(scene, "Samantha", "2026", "From Dad"));
        Shot("orn-" + scene, made);
        foreach (var p in made.Parts) Closed(p.Mesh);
        Assert.InRange(made.High, 80, 110);
        Assert.InRange(made.Wide, 55, 100);
        var plate = Box(made.Parts[0].Mesh);
        Assert.Equal(0, plate.Z0, 3);
        foreach (var p in made.Parts.Skip(1)) { var b = Box(p.Mesh); Assert.True(b.X0 >= plate.X0 && b.X1 <= plate.X1 && b.Y0 >= plate.Y0 && b.Y1 <= plate.Y1); }
        // The back's words are in color 2, on the bed.
        Assert.Contains(made.Parts.Single(p => p.Filament == 2).Mesh.Faces, f => f.All(v => v.Z == 0));
        // Without a name and a second line it is still a whole ornament; in one color it is one part.
        var plain = Assert.Single(Ornaments.Make(new(scene, Colors: 1)).Parts);
        Closed(plain.Mesh);
    }

    [Theory, MemberData(nameof(Scenes))]
    public void It_is_one_piece(string tag)
    {
        {
            var body = Ornaments.Make(new(tag, "Riley")).Parts[0].Mesh;
            // Seen from below there is one outline that isn't a hole, however many holes it has.
            var next = new Dictionary<(float, float), (float, float)>();
            foreach (var f in body.Faces)
            {
                var low = f.Where(v => Math.Abs(v.Z - 0.6f) < 1e-4).ToList();
                if (low.Count == 2 && f.Any(v => Math.Abs(v.Z - 2.4f) < 1e-4)) { int i = Array.FindIndex(f.ToArray(), v => Math.Abs(v.Z - 0.6f) >= 1e-4); var a = f[(i + 1) % 3]; var b = f[(i + 2) % 3]; next[(a.X, a.Y)] = (b.X, b.Y); }
            }
            var outlines = 0;
            while (next.Count > 0)
            {
                double area = 0;
                var at = next.Keys.First();
                while (next.Remove(at, out var to)) { area += at.Item1 * to.Item2 - to.Item1 * at.Item2; at = to; }
                if (area > 1) outlines++;
            }
            Assert.True(outlines == 1, $"{tag}: {outlines} pieces");
        }
    }

    [Theory]
    [InlineData("ball", "snowflakes"), InlineData("ball", "sweater"), InlineData("drop", "swirl"), InlineData("onion", "quilted"), InlineData("lantern", "stars"), InlineData("onion", "gem"), InlineData("drop", "sweater"), InlineData("ball", "gem"), InlineData("ball", "swirl")]
    public void A_bauble_is_hollow_and_stands_on_its_cap_without_supports(string shape, string pattern)
    {
        var made = Baubles.Make(new(shape, pattern, "Riley"));
        Shot($"bauble-{shape}-{pattern}", made, true);
        foreach (var p in made.Parts) Closed(p.Mesh);
        Assert.Equal([1, 2, 3], made.Parts.Select(p => p.Filament));
        Assert.InRange(made.Wide, 69, 73);
        // Nothing big faces down flatter than prints in the air, above the cap.
        double flat = 0;
        foreach (var t in made.Parts[0].Mesh.Faces)
        {
            var (a, b, c) = (t[0], t[1], t[2]);
            double nx = (b.Y - a.Y) * (double)(c.Z - a.Z) - (b.Z - a.Z) * (double)(c.Y - a.Y), ny = (b.Z - a.Z) * (double)(c.X - a.X) - (b.X - a.X) * (double)(c.Z - a.Z), nz = (b.X - a.X) * (double)(c.Y - a.Y) - (b.Y - a.Y) * (double)(c.X - a.X);
            var l = Math.Sqrt(nx * nx + ny * ny + nz * nz);
            if (l > 1e-9 && nz / l < -0.80 && t.Min(v => v.Z) > 7.6) flat += l / 2;
        }
        Assert.True(flat < 40, $"{flat:0} mm2 in the air");
    }

    [Fact]
    public void A_name_that_is_too_long_says_so()
    {
        Assert.Contains("too long", Assert.Throws<InvalidOperationException>(() => Ornaments.Make(new("stocking", "Bartholomew-Alexander the Third"))).Message);
        Assert.Contains("too long", Assert.Throws<InvalidOperationException>(() => Baubles.Make(new(Name: "Bartholomew-Alexander the Third of Somewhere Far Away", Wide: 45))).Message);
        Assert.Equal(2, Ornaments.Make(new("truck", "Al", Colors: 2)).Parts.Count);
    }
}
