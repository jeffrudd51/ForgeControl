using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using Xunit;
using static ForgeControl.Tests.NewMakersTests;

namespace ForgeControl.Tests;

/// <summary>
/// The makes that start from a picture's shapes, and the vases, hooks, box lids and drawer rows. Set
/// FORGECONTROL_TOOL_SHOTS to a folder to save a picture of each one.
/// </summary>
public class NewToolsTests
{
    // ---- pictures drawn here ----------------------------------------------------------------------------

    internal static PictureColors.Image Draw(int w, int h, Action<DrawingContext> draw) => TextMesh.OnSta(() =>
    {
        var v = new DrawingVisual();
        using (var dc = v.RenderOpen()) draw(dc);
        var bmp = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(v);
        var flat = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
        var px = new byte[w * h * 4];
        flat.CopyPixels(px, w * 4, 0);
        return new PictureColors.Image(px, w, h);
    });

    static readonly Color Ink = Color.FromRgb(0x1E, 0x26, 0x33), Sun = Color.FromRgb(0xF2, 0x8C, 0x28), Leaf = Color.FromRgb(0x2E, 0x8B, 0x6F), Snow = Color.FromRgb(0xF4, 0xF1, 0xE8);

    /// <summary>A badge: mountains and a sun in a dark ring, four flat colors on white paper.</summary>
    internal static PictureColors.Image Badge(int size = 640, bool paper = true) => Draw(size, size, dc =>
    {
        var k = size / 640.0;
        SolidColorBrush B(Color c) { var b = new SolidColorBrush(c); b.Freeze(); return b; }
        Geometry G(string path) { var g = Geometry.Parse(path).Clone(); g.Transform = new ScaleTransform(k, k); return g; }
        if (paper) dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, size, size));
        dc.DrawEllipse(B(Ink), null, new Point(320 * k, 320 * k), 290 * k, 290 * k);
        dc.DrawEllipse(B(Snow), null, new Point(320 * k, 320 * k), 258 * k, 258 * k);
        dc.PushClip(new EllipseGeometry(new Point(320 * k, 320 * k), 246 * k, 246 * k));
        dc.DrawEllipse(B(Sun), null, new Point(320 * k, 262 * k), 104 * k, 104 * k);
        dc.DrawGeometry(B(Ink), null, G("M 20,520 L 235,215 L 330,350 L 400,262 L 640,560 L 640,640 L 20,640 Z"));
        dc.DrawGeometry(B(Snow), null, G("M 235,215 L 282,282 L 252,300 L 232,276 L 208,300 L 184,287 Z"));
        dc.DrawGeometry(B(Snow), null, G("M 400,262 L 442,314 L 416,324 L 398,306 L 380,322 L 360,312 Z"));
        dc.DrawGeometry(B(Leaf), null, G("M 0,470 C 140,400 250,470 340,440 C 440,405 520,440 660,430 L 660,660 L 0,660 Z"));
        dc.DrawGeometry(B(Snow), null, G("M 300,660 C 330,590 240,560 300,520 C 340,495 330,470 320,447 L 332,444 C 350,475 372,500 340,530 C 300,566 400,590 390,660 Z"));
        dc.Pop();
    });

    /// <summary>A bear's face in dark lines on brown, for a cookie.</summary>
    internal static PictureColors.Image Bear() => Draw(600, 600, dc =>
    {
        var fur = new SolidColorBrush(Color.FromRgb(0xC9, 0x8A, 0x4B));
        var pale = new SolidColorBrush(Color.FromRgb(0xF0, 0xD9, 0xB5));
        var line = new Pen(new SolidColorBrush(Color.FromRgb(0x2A, 0x1C, 0x14)), 14) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 600, 600));
        foreach (var x in new[] { 140.0, 460 }) { dc.DrawEllipse(fur, line, new Point(x, 150), 80, 80); dc.DrawEllipse(pale, line, new Point(x, 150), 36, 36); }
        dc.DrawEllipse(fur, line, new Point(300, 320), 230, 210);
        dc.DrawEllipse(pale, line, new Point(300, 400), 100, 78);
        foreach (var x in new[] { 210.0, 390 }) dc.DrawEllipse(line.Brush, null, new Point(x, 280), 20, 24);
        dc.DrawEllipse(line.Brush, null, new Point(300, 366), 34, 24);
        dc.DrawGeometry(null, line, Geometry.Parse("M 300,390 L 300,420 M 250,425 C 262,452 294,450 300,420 C 306,450 338,452 350,425"));
    });

    /// <summary>
    /// A wrench on a Letter sheet on a dark table, as a phone sees it: turned, leaning away, lit from one side, a soft
    /// shadow beside the wrench. The wrench is 160 mm between its heads' middles.
    /// </summary>
    internal static PictureColors.Image ToolPhoto()
    {
        const double pw = 279.4, ph = 215.9;
        (double X, double Y)[] at = [(212, 190), (1420, 262), (1494, 1140), (118, 1066)];
        var from = ToolTray.Straighten(at, [(0, ph), (pw, ph), (pw, 0), (0, 0)]);
        const int w = 1600, h = 1300;
        var px = new byte[w * h * 4];
        var noise = new Random(3);
        double Wrench(double x, double y)
        {
            // Lying at 20° across the sheet.
            double c = Math.Cos(0.35), s = Math.Sin(0.35), u = (x - 140) * c + (y - 108) * s, v = (y - 108) * c - (x - 140) * s;
            var bar = Math.Max(Field.Bar(u, v, -80, 0, 80, 0, 7), Math.Max(Field.Disc(-80, 0, 16)(u, v), Field.Disc(80, 0, 18)(u, v)));
            // One end open, the other a ring.
            var jaw = Math.Min(8 - Math.Abs(v), -u - 82);
            return Math.Min(bar, Math.Min(-jaw, -Field.Disc(80, 0, 9)(u, v)));
        }
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                double r = 0, g = 0, b = 0;
                for (var k = 0; k < 4; k++)
                {
                    var (mx, my) = from(x + (k % 2) * 0.5, y + k / 2 * 0.5);
                    double lr = 92, lg = 66, lb = 48;                     // the table
                    if (mx is >= 0 and <= pw && my is >= 0 and <= ph)
                    {
                        var light = 236 - 60 * mx / pw - 22 * my / ph;
                        light *= 1 - 0.16 * Math.Clamp((Wrench(mx - 2.5, my + 2.5) + 3) / 5, 0, 1);
                        (lr, lg, lb) = (light, light * 0.985, light * 0.95);
                        if (Wrench(mx, my) > 0) (lr, lg, lb) = Math.Abs(Wrench(mx, my) - 3) < 0.7 ? (190, 192, 196) : (88, 92, 100);
                    }
                    r += lr / 4; g += lg / 4; b += lb / 4;
                }
                var i = (y * w + x) * 4;
                var n = noise.Next(-5, 6);
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)Math.Clamp(b + n, 0, 255), (byte)Math.Clamp(g + n, 0, 255), (byte)Math.Clamp(r + n, 0, 255), 255);
            }
        return new(px, w, h);
    }

    static void Shot(string name, IReadOnlyList<GeneratedPart> parts, IReadOnlyList<PictureColors.Rgb>? look = null)
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_TOOL_SHOTS") is not { Length: > 0 } folder) return;
        var colors = (look ?? [new(0x3C, 0x8D, 0xD0)]).Select(c => Color.FromRgb(c.R, c.G, c.B)).ToList();
        var filaments = parts.Select(p => p.Filament).Distinct().Order().ToList();
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), Generators.Preview(parts.Select(p => p with { Filament = filaments.IndexOf(p.Filament) + 1 }).ToList(), colors));
    }

    static double Volume(IEnumerable<Mesh> meshes) => meshes.Sum(m => m.Faces.Sum(t =>
        (double)t[0].X * ((double)t[1].Y * t[2].Z - (double)t[1].Z * t[2].Y) - (double)t[0].Y * ((double)t[1].X * t[2].Z - (double)t[1].Z * t[2].X)
        + (double)t[0].Z * ((double)t[1].X * t[2].Y - (double)t[1].Y * t[2].X)) / 6);

    static (double X, double Y, double Z) SizeOf(Mesh m)
    {
        var v = m.Faces.SelectMany(f => f).ToList();
        return (v.Max(p => p.X) - v.Min(p => p.X), v.Max(p => p.Y) - v.Min(p => p.Y), v.Max(p => p.Z) - v.Min(p => p.Z));
    }

    // ---- the shape grid -----------------------------------------------------------------------------------

    [Fact]
    public void A_shape_grows_shrinks_and_keeps_its_hole()
    {
        var g = Field.Grid.Around(-30, -30, 30, 30, 0.1);
        var ring = Field.Of(g, Field.Disc(0, 0, 20)).Cut(Field.Of(g, Field.Disc(0, 0, 8)));
        var s = Assert.Single(ring.Loops());
        Assert.Single(s.Holes);
        Assert.Equal(Math.PI * (400 - 64), s.Area, 1.0);
        var measured = Field.FromMask(g, i => ring.V[i] > 0);
        var wide = Assert.Single(measured.Grow(2).Loops());
        Assert.Equal(Math.PI * (22 * 22 - 36), wide.Area, 6.0);
        var m = new Mesh().Raise(measured, 1, 4);
        Closed(m);
        Assert.InRange(Volume([m]), 3 * Math.PI * 336 * 0.99, 3 * Math.PI * 336 * 1.01);
        // Two discs a little apart become one when they grow into each other, and the gap closes for good.
        var two = Field.FromMask(g, i => Math.Max(Field.Disc(-11, 0, 10)(g.Px(i % g.W), g.Py(i / g.W)), Field.Disc(11, 0, 10)(g.Px(i % g.W), g.Py(i / g.W))) > 0);
        Assert.Equal(2, two.Loops().Count);
        Assert.Single(two.Soften(2.5).Loops());
    }

    // ---- pictures ------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(640, true)]
    [InlineData(120, true)]      // a small one off a web page
    [InlineData(640, false)]     // see-through round it
    public void A_logo_keeps_its_four_colors_and_loses_its_paper(int size, bool paper)
    {
        var p = PictureShapes.Read(Badge(size, paper), 4, true);
        Assert.Equal(4, p.Colors.Count);
        foreach (var want in new[] { Ink, Sun, Leaf, Snow })
            Assert.Contains(p.Colors, c => PictureColors.Difference(c, new(want.R, want.G, want.B)) < 8);
        // The disc is 580 of 640 across: what is left is that disc and nothing else.
        var share = p.Slot.Count(s => s >= 0) / (double)p.Slot.Length;
        Assert.InRange(share, Math.PI * 0.25 * Math.Pow(580 / 640.0, 2) * 0.98, Math.PI * 0.25 * Math.Pow(580 / 640.0, 2) * 1.03);
    }

    [Fact]
    public void The_logo_window_asks_only_for_the_filaments_its_picture_needs()
    {
        var file = Path.Combine(Path.GetTempPath(), $"forge-logo-{Guid.NewGuid():N}.png");
        try
        {
            PrinterCardUiTests.UiHost.RunWaiting(() =>
            {
                foreach (var (img, colors) in new[] { (Badge(), 4), (Draw(300, 300, dc => { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 300, 300)); dc.DrawEllipse(Brushes.Navy, null, new Point(150, 150), 120, 120); dc.DrawEllipse(Brushes.Orange, null, new Point(150, 150), 60, 60); }), 2) })
                {
                    var enc = new PngBitmapEncoder();
                    enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(img.Width, img.Height, 96, 96, PixelFormats.Bgra32, null, img.Bgra, img.Width * 4)));
                    using (var f = File.Create(file)) enc.Save(f);
                    var maker = new ForgeControl.Views.Makers.LogoMaker(new GeneratorMakerTests.FakeHost());
                    maker.AddRows();
                    maker.ShowPicked();
                    Assert.Equal("Choose a picture first.", maker.Missing);
                    maker.Use(file);
                    Assert.Null(maker.Missing);
                    var parts = maker.Parts();
                    // Numbered from 1 without a gap, and a color for each.
                    Assert.Equal(Enumerable.Range(1, colors), parts.Select(p => p.Filament).Distinct().Order());
                    Assert.Equal(colors, maker.FilamentColors!.Count);
                    Assert.Contains("mm", maker.MakeNote());
                }
            });
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void A_logo_sign_is_closed_as_wide_as_asked_and_its_colors_lie_side_by_side()
    {
        var pic = PictureShapes.Read(Badge(), 4, true);
        var made = Signs.Make(new(pic, 90, Shape: "follow", Margin: 3, Thick: 3, Raise: 0.8, Colors: 4));
        Shot("logo", made.Parts, made.Look);
        foreach (var p in made.Parts) Closed(p.Mesh);
        Assert.Equal(4, made.Parts.Select(p => p.Filament).Distinct().Count());
        Assert.Equal(90 * 580 / 640.0 + 6, made.Wide, 1.0);
        // The plate shows between the shapes: their areas together are less than the plate's, and none lies over another.
        var raised = made.Parts.Skip(1).Sum(p => Volume([p.Mesh])) / 0.8;
        Assert.InRange(raised, 1000, Math.PI * 44 * 44);
        foreach (var behind in new[] { Signs.Back.BigMagnets, Signs.Back.Screws })
        {
            var back = Signs.Make(new(pic, 90, Shape: "round", Margin: 3, Border: true, Raise: 0.8, Colors: 4, Behind: behind));
            foreach (var p in back.Parts) Closed(p.Mesh);
            Assert.Contains(behind == Signs.Back.Screws ? "two screws" : "each hole", back.Note);
            Shot("logo-" + behind, back.Parts.Select(p => p with { Mesh = p.Mesh.Turned((x, y, z) => (-x, y, 10 - z)) }).ToList(), back.Look);
        }
    }

    [Theory]
    [InlineData("rounded")]
    [InlineData("pill")]
    [InlineData("round")]
    [InlineData("heart")]
    [InlineData("follow")]
    public void Keyrings_and_plates_hold_their_words_in_every_shape(string shape)
    {
        var pic = PictureShapes.Read(Badge(), 4, true);
        foreach (var picture in new[] { null, pic })
        {
            var made = Signs.Make(new(picture, 28, "Keys", "", "Segoe UI", 10, shape, shape == "follow" ? 2.4 : 5, Loop: true, Thick: 2.4, Colors: picture == null ? 2 : 4));
            Shot($"key-{shape}{(picture == null ? "" : "-pic")}", made.Parts, made.Look);
            foreach (var p in made.Parts) Closed(p.Mesh);
            // Everything raised stands on the plate: no part of it is wider than the plate.
            var plate = Field.Grid.Around(-made.Wide, -made.High, made.Wide, made.High, 0.5);
            Assert.Equal(picture == null ? 2 : 4, made.Parts.Count);
            var bottom = made.Parts[0].Mesh.Faces.SelectMany(f => f).ToList();
            var top = made.Parts.Skip(1).SelectMany(p => p.Mesh.Faces).SelectMany(f => f).ToList();
            Assert.True(top.Min(v => v.X) >= bottom.Min(v => v.X) && top.Max(v => v.X) <= bottom.Max(v => v.X) && top.Min(v => v.Y) >= bottom.Min(v => v.Y));
        }
        var name = Signs.Make(new(pic, 30, "Your Name", "Workshop", "Segoe UI", 12, shape, 6, true, Colors: 4, Behind: Signs.Back.SmallMagnets));
        Shot($"plate-{shape}", name.Parts, name.Look);
        foreach (var p in name.Parts) Closed(p.Mesh);
    }

    [Fact]
    public void A_name_sign_is_one_piece_and_stands_in_its_foot()
    {
        // The dot of the i and the gap between the words join the same outline.
        var made = Signs.Make(new(null, 0, "Mini Mia", "", "Segoe UI", 35, "follow", 7, Thick: 4, Raise: 4, Middle: true, Colors: 3, Foot: true));
        Shot("name-desk", made.Parts, made.Look);
        foreach (var p in made.Parts) Closed(p.Mesh);
        Assert.Equal(4, made.Parts.Count);
        Assert.Equal(new[] { 1, 2, 3, 1 }, made.Parts.Select(p => p.Filament));
        var script = Signs.Make(new(null, 0, "Forge", "", "Segoe Script", 40, "follow", 7, Thick: 4, Raise: 4, Middle: true, Colors: 3, Behind: Signs.Back.Screws));
        Shot("name-wall", script.Parts, script.Look);
        foreach (var p in script.Parts) Closed(p.Mesh);
        Assert.Throws<InvalidOperationException>(() => Signs.Make(new(Line1: " ")));
        Assert.Throws<InvalidOperationException>(() => Signs.Make(new(Line1: "A very long name indeed", Cap: 60)));
    }

    // ---- cookie cutters ------------------------------------------------------------------------------------

    [Fact]
    public void A_picture_makes_a_cutter_and_a_stamp_that_fits_through_it()
    {
        var pic = PictureShapes.Read(Bear(), 4, true);
        foreach (var stamp in new[] { "lines", "edges" })
        {
            var (parts, note) = CookieCutters.Make(pic, new(80, Stamp: stamp));
            Shot("cookie-" + stamp, parts);
            foreach (var p in parts) Closed(p.Mesh);
            Assert.Equal(new[] { "cookie cutter", "stamp", "stamp handle" }, parts.Select(p => p.Name));
            var (cw, cd, ch) = SizeOf(parts[0].Mesh);
            var (sw, sd, _) = SizeOf(parts[1].Mesh);
            Assert.Equal(20, ch, 2);
            Assert.Equal(80 + 2 * (1.2 + 2.5), cw, 0.8);
            Assert.InRange(80 - sw, 1.2, 2.2);          // 0.8 mm of play all round
            Assert.True(sd < cd - 8);
            Assert.Contains("80 ×", note);
        }
        // A plain dark shape has nothing to stamp, and says so.
        var blob = PictureShapes.Read(Draw(400, 400, dc => { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 400, 400)); dc.DrawEllipse(Brushes.Black, null, new Point(200, 200), 150, 120); }), 4, true);
        var (only, why) = CookieCutters.Make(blob, new());
        Assert.Single(only);
        Assert.Contains("no dark lines", why);
    }

    // ---- the tool holder -----------------------------------------------------------------------------------

    [Fact]
    public void A_tools_size_is_read_from_a_leaning_photo()
    {
        var photo = ToolPhoto();
        // The ring reaches 18 mm past its middle; the open end's tips 13.9 mm (its jaw takes the rest). The ring is 36 mm across.
        foreach (var pick in new[] { 30.0, 50, 70 })
        {
            var tool = ToolTray.Read(photo, "letter", pick);
            Assert.InRange(tool.Long, 190.4, 193.4);
            Assert.InRange(tool.Across, 35, 37.5);
        }
        var read = ToolTray.Read(photo, "letter", 50);
        foreach (var bin in new[] { true, false })
        {
            var (parts, note) = ToolTray.Make(read, new(Gridfinity: bin));
            Shot(bin ? "tool-bin" : "tool-plain", parts);
            Closed(Assert.Single(parts).Mesh);
            Assert.Contains("ruler", note);
            if (bin) Assert.Equal(5 * 42 - 0.5, SizeOf(parts[0].Mesh).X, 1);
        }
        // A sheet that isn't all there can't give a size.
        var half = new PictureColors.Image(photo.Bgra.Take(1600 * 700 * 4).ToArray(), 1600, 700);
        Assert.Contains("corners", Assert.Throws<InvalidOperationException>(() => ToolTray.Read(half, "letter", 50)).Message);
    }

    // ---- vases and planters ---------------------------------------------------------------------------------

    public static TheoryData<string, string> VaseKinds()
    {
        var d = new TheoryData<string, string>();
        foreach (var l in Vases.Looks) d.Add(l.Tag, "belly");
        foreach (var o in Vases.Outlines.Skip(1)) d.Add("twist", o.Tag);
        return d;
    }

    [Theory]
    [MemberData(nameof(VaseKinds))]
    public void Vases_are_closed_and_never_lean_out_too_far(string look, string outline)
    {
        foreach (var (wide, high) in new[] { (100.0, 160.0), (180, 60), (50, 220) })
        {
            var spec = new Vases.Spec(look, outline, wide, high);
            var vase = Assert.Single(Vases.Make(spec)).Mesh;
            if (wide == 100) Shot($"vase-{look}-{outline}", [new("vase", vase)]);
            Closed(vase);
            Assert.InRange(SizeOf(vase).X, wide * 0.6, wide + 0.1);
            // Faces that look down lean no more than 55° from upright, the bottom apart.
            double steep = 0, all = 0;
            foreach (var t in vase.Faces)
            {
                if (t.All(v => v.Z < 0.01)) continue;
                double ax = t[1].X - t[0].X, ay = t[1].Y - t[0].Y, az = t[1].Z - t[0].Z, bx = t[2].X - t[0].X, by = t[2].Y - t[0].Y, bz = t[2].Z - t[0].Z;
                double nx = ay * bz - az * by, ny = az * bx - ax * bz, nz = ax * by - ay * bx, area = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                all += area;
                if (area > 0 && nz / area < -0.82) steep += area;
            }
            Assert.True(steep < all * 0.002, $"{look} {outline} {wide}x{high}: {steep / all:P1} leans out too far");
            var pot = Vases.Make(spec with { Planter = true });
            Assert.Equal(2, pot.Count);
            foreach (var p in pot) Closed(p.Mesh);
            if (wide == 180) Shot($"planter-{look}-{outline}", pot);
        }
    }

    // ---- hooks ------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("hook", 45, 20)]
    [InlineData("hook", 120, 30)]
    [InlineData("hook", 25, 14)]
    [InlineData("coat", 60, 20)]
    [InlineData("cradle", 90, 35)]
    [InlineData("bracket", 150, 25)]
    [InlineData("bracket", 220, 30)]
    [InlineData("scroll", 150, 25)]
    [InlineData("scroll", 220, 25)]
    [InlineData("web", 150, 25)]
    public void Hooks_are_closed_and_their_screws_have_room(string kind, double reach, double wide)
    {
        var m = Assert.Single(WallHooks.Make(new(kind, reach, wide))).Mesh;
        Shot($"{kind}-{reach:0}", [new("hook", m)]);
        Closed(m);
        var (x, _, z) = SizeOf(m);
        Assert.InRange(x, reach - 3, reach + 3);
        Assert.Equal(wide, z, 1);
        Assert.Equal(0, m.Faces.SelectMany(f => f).Min(v => v.X), 1);       // flat on the wall
    }

    // ---- boxes and trays -----------------------------------------------------------------------------------------

    [Fact]
    public void A_latch_catches_and_clears_the_front()
    {
        var parts = Generators.Box(60, 40, 30, "Bits", "Segoe UI", false, hinged: true, latch: true, across: 3, back: 2);
        Shot("box-latch", parts);
        var lid = parts.Single(p => p.Name == "lid").Mesh.Faces.SelectMany(f => f).ToList();
        // The tongue hangs 13 mm under the lid's plate; turned over to print, it points up.
        Assert.Equal(2.4 + 13, lid.Max(v => v.Z), 1);
        Assert.Throws<InvalidOperationException>(() => Generators.Box(60, 40, 12, "", "Segoe UI", false, true, true));
        Assert.Throws<InvalidOperationException>(() => Generators.Box(60, 40, 30, "", "Segoe UI", false, across: 8));
    }

    [Fact]
    public void A_sliding_lid_fits_its_groove_with_play_all_round()
    {
        const double w = 60, wall = 3.4, sill = 32;
        var parts = Generators.SlidingBox(w, 40, 30, "Bits", "Segoe UI", false, 2, 1);
        Shot("box-slide", parts);
        var lid = parts.Single(p => p.Name == "lid").Mesh;
        Closed(new Mesh().Merge(lid));
        // The groove's side at a height over its floor: 1.8 mm into the wall, then sloping in to 0.2 mm short of the inside.
        double Groove(double z) => z <= 0.6 ? wall - 1.8 : wall - 1.8 + (z - 0.6) / 2.0 * 2.0;
        foreach (var v in lid.Faces.SelectMany(f => f).Where(v => v.Z < 2.5))
            Assert.True(v.X >= Groove(v.Z) + 0.1 && v.X <= w + 2 * wall - Groove(v.Z) - 0.1, $"the lid touches at x {v.X:0.00}, z {v.Z:0.00}");
        // It is too wide to lift out: at its bottom it is wider than the groove's top.
        Assert.True(SizeOf(lid).X > w + 2 * wall - 2 * Groove(2.6) + 2);
        Assert.Equal(sill + 2.6, SizeOf(parts[0].Mesh).Z, 2);
    }

    [Fact]
    public void A_trays_rows_are_what_was_typed()
    {
        Assert.Equal(new[] { new Organizers.TrayRow(1, 2), new Organizers.TrayRow(4) }, Organizers.Rows("1x2, 4"));
        foreach (var bad in new[] { "", "a", "1x", "0, 2", "99" }) Assert.Throws<InvalidOperationException>(() => Organizers.Rows(bad));
        var plan = Organizers.Plan(200, 150);
        foreach (var sideways in new[] { false, true })
        {
            var tray = Assert.Single(Organizers.Tray(plan, 40, Organizers.Rows("1x2, 4, 2"), sideways)).Mesh;
            Shot(sideways ? "tray-columns" : "tray-rows", [new("tray", tray)]);
            Assert.Equal(plan.TrayWide, SizeOf(tray).X, 2);
            Assert.Equal(plan.TrayDeep, SizeOf(tray).Y, 2);
        }
        Assert.Throws<InvalidOperationException>(() => Organizers.Tray(Organizers.Plan(60, 60), 30, Organizers.Rows("9"), false));
    }
}
