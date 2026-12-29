using System.IO;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;
using static ForgeControl.Tests.NewMakersTests;

namespace ForgeControl.Tests;

/// <summary>
/// Photo wall tiles, clickers, ornaments, bearings, the lithophane shapes and the bolt heads: every one is a closed solid
/// on the bed, in the sizes it says. FORGECONTROL_TOOL_SHOTS (a folder) saves a picture of each.
/// </summary>
public class MoreMakesTests
{
    static readonly Color White = Color.FromRgb(0xF4, 0xF4, 0xF0), Black = Color.FromRgb(0x1C, 0x1C, 0x20), Orange = Color.FromRgb(0xE4, 0x5A, 0x2A), Blue = Color.FromRgb(0x2F, 0x7F, 0xD0);

    static void Shot(string name, IReadOnlyList<GeneratedPart> parts, params Color[] colors)
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_TOOL_SHOTS") is not { Length: > 0 } folder) return;
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), Generators.Preview(parts, colors.Length > 0 ? colors : [Color.FromRgb(0x3C, 0x8D, 0xD0), White]));
    }

    static void Good(IReadOnlyList<GeneratedPart> parts)
    {
        Assert.NotEmpty(parts);
        foreach (var p in parts) Closed(p.Mesh);
        foreach (var g in parts.GroupBy(p => p.Group)) Assert.Equal(0, g.Min(p => Box(p.Mesh).Z0), 3);
    }

    /// <summary>A sunset with a dark hill: light, dark and color, wider than it is high.</summary>
    internal static Lithophane.Picture Sunset(int w = 480, int h = 320)
    {
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                double u = (double)x / w, v = (double)y / h, sun = Math.Sqrt(Math.Pow((u - 0.62) * w / h, 2) + Math.Pow(v - 0.42, 2));
                var hill = v > 0.66 + 0.12 * Math.Sin(u * 7) - 0.18 * Math.Exp(-Math.Pow((u - 0.25) * 6, 2));
                var c = hill ? (R: 24.0, G: 30.0, B: 40.0) : sun < 0.17 ? (R: 255.0, G: 240.0, B: 205.0) : (R: 60 + 190 * v * 1.2, G: 90 + 60 * v, B: 190 - 150 * v);
                var i = (y * w + x) * 4;
                (px[i], px[i + 1], px[i + 2], px[i + 3]) = ((byte)Math.Clamp(c.B, 0, 255), (byte)Math.Clamp(c.G, 0, 255), (byte)Math.Clamp(c.R, 0, 255), 255);
            }
        return new(px, w, h);
    }

    // ---- photo wall --------------------------------------------------------------------------------------

    [Fact]
    public void Photo_wall_tiles_are_closed_and_lock_together()
    {
        var spec = new PhotoWall.Spec(80, 3, 2, 4, [White, Black, Orange]);
        var dots = PhotoWall.Work(Sunset(), spec);
        Assert.Equal((60, 40), (dots.Cols, dots.Rows));
        var parts = PhotoWall.Tiles(dots, spec);
        Good(parts);
        Assert.Equal(6, parts.Select(p => p.Group).Distinct().Count());
        Assert.Equal(new[] { 1, 2, 3 }, parts.Select(p => p.Filament).Distinct().Order());
        // The dots are only in the first two layers; the back is one color.
        Assert.All(parts.Where(p => p.Filament > 1), p => Assert.Equal(PhotoWall.Deep, Box(p.Mesh).Z1, 3));
        Assert.All(parts.Where(p => p.Filament == 1), p => Assert.Equal(2.4, Box(p.Mesh).Z1, 3));
        // A tile with a neighbor on its right and below reaches out 6 mm to both; the last one doesn't.
        var first = Box(parts.First(p => p.Name == "tile 1-1").Mesh);
        var last = Box(parts.First(p => p.Name == "tile 2-3").Mesh);
        Assert.Equal(86, first.X1 - first.X0, 0.3);
        Assert.Equal(86, first.Y1 - first.Y0, 0.3);
        Assert.Equal(80, last.X1 - last.X0, 0.3);
        Assert.Equal(80, last.Y1 - last.Y0, 0.3);
        Shot("photowall-parts", parts, White, Black, Orange);
        if (Environment.GetEnvironmentVariable("FORGECONTROL_TOOL_SHOTS") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(Path.Combine(folder, "photowall-3.png"), Lithophane.Png(PhotoWall.Picture(dots, spec)));
            var four = new PhotoWall.Spec(120, 3, 2, 4, [White, Black, Orange, Blue]);
            File.WriteAllBytes(Path.Combine(folder, "photowall-4.png"), Lithophane.Png(PhotoWall.Picture(PhotoWall.Work(Sunset(), four), four)));
            var two = new PhotoWall.Spec(120, 3, 2, 4, [White, Black]);
            File.WriteAllBytes(Path.Combine(folder, "photowall-2.png"), Lithophane.Png(PhotoWall.Picture(PhotoWall.Work(Sunset(), two), two)));
        }
    }

    [Fact]
    public void Photo_wall_dots_are_bigger_where_the_photo_is_darker_on_white_and_the_other_way_on_black()
    {
        var px = new byte[200 * 100 * 4];
        for (var i = 0; i < 200 * 100; i++) { var v = (byte)(i % 200 * 255 / 199); (px[i * 4], px[i * 4 + 1], px[i * 4 + 2], px[i * 4 + 3]) = (v, v, v, 255); }
        var ramp = new Lithophane.Picture(px, 200, 100);
        var onWhite = PhotoWall.Work(ramp, new(100, 2, 1, 5, [White, Black]));
        var onBlack = PhotoWall.Work(ramp, new(100, 2, 1, 5, [Black, White]));
        Assert.True(onWhite.R[5, 1] > onWhite.R[5, 20] && onWhite.R[5, 20] > onWhite.R[5, 38]);
        Assert.True(onBlack.R[5, 1] < onBlack.R[5, 20] && onBlack.R[5, 20] < onBlack.R[5, 38]);
        // A dot covers the share it should, also when dots run into each other.
        Assert.Equal(5 * Math.Sqrt(0.5 / Math.PI), PhotoWall.RadiusFor(0.5, 5), 6);
        Assert.InRange(PhotoWall.RadiusFor(0.9, 5), 2.5, 5 * Math.Sqrt(0.5));
        Assert.Throws<InvalidOperationException>(() => PhotoWall.Work(ramp, new(100, 2, 1, 5, [White])));
    }

    // ---- clicker -----------------------------------------------------------------------------------------

    [Theory]
    [InlineData("FC", 2, true), InlineData("", 1, false), InlineData("NORA", 4, true)]
    public void A_clicker_has_a_case_a_lid_and_its_buttons(string letters, int buttons, bool loop)
    {
        var parts = Clickers.Make(new(letters, buttons, Loop: loop));
        Good(parts);
        Assert.Equal(2 + buttons, parts.Select(p => p.Group).Distinct().Count());
        Assert.Equal(letters.Length, parts.Count(p => p.Filament == 2));
        var body = Box(parts[0].Mesh);
        Assert.Equal(24, body.Y1 - body.Y0, 0.3);
        Assert.Equal(Clickers.Plate + Clickers.Under, body.Z1, 3);
        // Nothing lies on top of something else on the plate.
        var boxes = parts.GroupBy(p => p.Group).Select(g => Box(g.First().Mesh)).ToList();
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
                Assert.True(boxes[i].X1 < boxes[j].X0 || boxes[j].X1 < boxes[i].X0 || boxes[i].Y1 < boxes[j].Y0 || boxes[j].Y1 < boxes[i].Y0, $"{i} and {j} overlap");
        Shot($"clicker-{buttons}", parts, Color.FromRgb(0x2B, 0x33, 0x40), Orange);
    }

    [Fact]
    public void A_clickers_letters_read_the_right_way_from_the_top()
    {
        // An F is heavier on its left: on the bed, seen from below, that is the +X side.
        var mark = Clickers.Make(new("F", 1)).Single(p => p.Filament == 2).Mesh;
        var b = Box(mark);
        double mid = (b.X0 + b.X1) / 2, left = 0, right = 0;
        foreach (var t in mark.Faces)
        {
            double a = ((t[1].X - t[0].X) * (t[2].Y - t[0].Y) - (t[1].Y - t[0].Y) * (t[2].X - t[0].X)) / 2, x = (t[0].X + t[1].X + t[2].X) / 3;
            if (t.Any(v => v.Z < 0.1) || a <= 0) continue;
            if (x > mid) right += a * (x - mid); else left += a * (mid - x);
        }
        Assert.True(right > left);
    }

    // ---- ornaments ---------------------------------------------------------------------------------------

    [Theory]
    [InlineData("round"), InlineData("star"), InlineData("tree"), InlineData("heart"), InlineData("snowflake"), InlineData("bell"), InlineData("tag")]
    public void An_ornament_carries_its_name_inside_its_shape(string shape)
    {
        var made = Ornaments.Make(new(shape, "Emma", "2026"));
        Good(made.Parts.Take(1).ToList());
        Closed(made.Parts[1].Mesh);
        Assert.Equal(2, made.Parts[1].Filament);
        Assert.InRange(made.Letters, 4, 30);
        Assert.InRange(made.High, 70, 100);
        var (plate, name) = (Box(made.Parts[0].Mesh), Box(made.Parts[1].Mesh));
        Assert.True(name.X0 > plate.X0 && name.X1 < plate.X1 && name.Y0 > plate.Y0 && name.Y1 < plate.Y1);
        Shot("ornament-" + shape, made.Parts, Color.FromRgb(0xB0, 0x24, 0x2C), White);
    }

    [Fact]
    public void A_long_name_gets_smaller_letters_and_one_that_cannot_fit_says_so()
    {
        Assert.True(Ornaments.Make(new("round", "Christopher")).Letters < Ornaments.Make(new("round", "Al")).Letters);
        Assert.Contains("too long", Assert.Throws<InvalidOperationException>(() => Ornaments.Make(new("star", "Bartholomew-Alexander the Third", Size: 50))).Message);
        Assert.Single(Ornaments.Make(new("tree", "", Trim: false)).Parts);
    }

    // ---- bearings ----------------------------------------------------------------------------------------

    public static TheoryData<string> BearingSizes() => new(Bearings.Sizes.Select(s => s.Name));

    [Theory, MemberData(nameof(BearingSizes))]
    public void A_bearing_has_its_size_and_its_rollers_stay_in_but_touch_nothing(string name)
    {
        var s = Bearings.Named(name);
        var m = Assert.Single(Bearings.Make(s, 0.2)).Mesh;
        Closed(m);
        var b = Box(m);
        Assert.Equal(s.Outside, b.X1 - b.X0, 0.05);
        Assert.Equal(s.Wide, b.Z1 - b.Z0, 3);
        var (ring, roller, bulge, count) = Bearings.Plan(s, 0.2);
        Assert.True(count >= 6 && roller > 1);
        // The gap to both rings, and to the next roller, at the middle.
        Assert.True(2 * ring * Math.Sin(Math.PI / count) >= 2 * (roller + bulge) + 0.15);
        // They can't slide out: the groove is narrower at the ends than the rollers are in the middle.
        Assert.True(roller + bulge > roller + 0.2 + 0.25);
        Assert.True(ring - roller - bulge - 0.2 - s.Bore / 2 > 0.9 && s.Outside / 2 - ring - roller - bulge - 0.2 > 0.9);
        // No side leans more than 45 degrees.
        Assert.True(bulge <= s.Wide / 2 - 1.3 + 1e-9);
        if (name.StartsWith("608") || name.StartsWith("6203")) Shot("bearing-" + name[..3], [new("bearing", m)]);
    }

    // ---- lithophane shapes -------------------------------------------------------------------------------

    [Theory]
    [InlineData("curved", 120), InlineData("lamp", 80), InlineData("heart", 90), InlineData("round", 80)]
    public void Lithophane_shapes_are_closed_and_as_big_as_asked(string shape, double wide)
    {
        var parts = LithophaneShapes.Make(Sunset(), new LithophaneShapes.Spec(shape, wide, 90, 0.8, 3));
        Good(parts);
        var b = Box(parts[0].Mesh);
        if (shape == "curved") { Assert.Equal(80, b.Z1, 0.6); Assert.True(b.X1 - b.X0 < wide); }
        else Assert.Equal(wide, b.X1 - b.X0, 0.3);
        if (shape == "lamp") { Assert.Equal(90, b.Z1, 0.01); Assert.Equal(2, parts.Count); }
        if (shape is "heart" or "round") Assert.Equal(3, b.Z1, 0.01);
        // The loop's hole goes right through: nothing of the shape is in it.
        if (shape is "heart" or "round")
        {
            var v = parts[0].Mesh.Faces.SelectMany(t => t).ToList();
            double top = shape == "round" ? 40 : 14;
            Assert.Contains(Enumerable.Range(0, 200).Select(i => top + i * 0.1), hole => !v.Any(p => Math.Sqrt(p.X * p.X + (p.Y - hole) * (p.Y - hole)) < 2.3)
                && v.Any(p => Math.Abs(p.X) < 0.2 && p.Y > hole && p.Y < hole + 6));
        }
        Shot("litho-" + shape, parts, White);
    }

    [Theory]
    [InlineData("ball", 110, 0), InlineData("column", 80, 180), InlineData("six", 90, 160), InlineData("box", 90, 90)]
    public void A_lamp_with_photos_round_it_is_closed_and_as_big_as_asked(string shape, double wide, double high)
    {
        // Light and dark, in turn round it.
        static Lithophane.Picture One(byte v) => new([.. Enumerable.Range(0, 400).SelectMany(_ => new byte[] { v, v, v, 255 })], 20, 20);
        var parts = LithophaneShapes.Round([One(255), One(0)], new(shape, wide, high, 0.8, 3));
        Good(parts);
        Assert.Equal(2, parts.Count);
        var b = Box(parts[0].Mesh);
        Assert.Equal(0, b.Z0, 3);
        Assert.Equal(wide, b.Y1 - b.Y0, shape == "ball" ? 4.5 : 0.5);   // a ball is widest where its photo may be thin
        if (high > 0) Assert.Equal(high, b.Z1, 3);
        // The front one, at the middle of its height, is the first or the second whole: thin or thick, not between.
        var h = b.Z1 * (shape == "ball" ? 0.42 : 0.5) + (shape == "ball" ? 0 : 6);
        var front = parts[0].Mesh.Faces.SelectMany(t => t).Where(v => Math.Abs(v.X) < 1 && v.Y < 0 && Math.Abs(v.Z - h) < 1).ToList();
        var thick = front.Max(v => -v.Y) - front.Min(v => -v.Y);
        Assert.True(Math.Abs(thick - 0.8) < 0.25 || Math.Abs(thick - 3) < 0.25, $"{thick:0.00}");
        // The base fits: its ring goes inside.
        Assert.True(Box(parts[1].Mesh).Z1 == 8);

        Shot("litho-" + shape, LithophaneShapes.Round([Sunset(), Sunset(320, 320)], new(shape, wide, high, 0.8, 3)), White);
        Assert.Throws<InvalidOperationException>(() => LithophaneShapes.Round(Enumerable.Repeat(One(9), 5).ToList(), new(shape, wide, 100, 0.8, 3)));
    }

    [Fact]
    public void A_lithophanes_dark_parts_are_thick_and_the_picture_is_not_mirrored()
    {
        // Dark on the left, light on the right.
        var px = new byte[200 * 200 * 4];
        for (var i = 0; i < 40000; i++) { var v = (byte)(i % 200 < 100 ? 0 : 255); (px[i * 4], px[i * 4 + 1], px[i * 4 + 2], px[i * 4 + 3]) = (v, v, v, 255); }
        var pic = new Lithophane.Picture(px, 200, 200);
        // Lying down with the picture up: left is -X.
        var round = LithophaneShapes.Make(pic, new LithophaneShapes.Spec("round", 80, 0, 0.8, 3))[0].Mesh;
        double Up(double x0, double x1) => round.Faces.SelectMany(t => t).Where(v => v.X > x0 && v.X < x1 && Math.Abs(v.Y) < 15 && v.Z > 0.5).Average(v => v.Z);
        Assert.True(Up(-30, -5) > 2.9 && Up(5, 30) < 0.9);
        // Standing, seen from the front (-Y): left is -X, and dark reaches further from the middle of the curve.
        var curved = LithophaneShapes.Make(pic, new LithophaneShapes.Spec("curved", 100, 0, 0.8, 3))[0].Mesh;
        double Out(bool left) => curved.Faces.SelectMany(t => t).Where(v => v.Z is > 20 and < 60 && (left ? v.X is < -10 and > -30 : v.X is > 10 and < 30)).Max(v => Math.Sqrt(v.X * v.X + v.Y * v.Y));
        Assert.True(Out(true) > Out(false) + 2);
    }

    // ---- bolts -------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("M4"), InlineData("M8"), InlineData("M20")]
    public void Every_bolt_head_and_nut_is_closed_and_in_size(string size)
    {
        var s = Mechanical.Size(size);
        foreach (var (_, head) in Mechanical.Heads)
        {
            var m = Mechanical.Bolt(s, 40, 0.2, head);
            Closed(m);
            var b = Box(m);
            var (high, wide) = Mechanical.HeadOf(s, head);
            Assert.Equal(0, b.Z0, 3);
            // A countersunk bolt's length is all of it, the others' is under the head.
            Assert.Equal(head == "flat" ? 40 : 40 + high, b.Z1, 0.01);
            Assert.True(b.X1 - b.X0 >= wide - 0.3, head);
            Shot($"bolt-{size}-{head}", [new("bolt", m)]);
        }
        foreach (var (_, nut) in Mechanical.NutKinds)
        {
            var m = Mechanical.Nut(s, 0.2, nut);
            Closed(m);
            Assert.Equal(0, Box(m).Z0, 3);
            Shot($"nut-{size}-{nut}", [new("nut", m)]);
        }
    }

    [Fact]
    public void Every_heads_thread_turns_the_same_way_as_the_hex_bolts()
    {
        // At one height, the angle where the thread is highest moves the same way as you go up.
        double Turn(Mesh m, double from)
        {
            double At(double z)
            {
                var v = m.Faces.SelectMany(t => t).Where(p => Math.Abs(p.Z - z) < 0.06).MaxBy(p => p.X * p.X + p.Y * p.Y);
                return Math.Atan2(v.Y, v.X);
            }
            var s = Mechanical.Size("M20");
            double a = 0, step = s.Pitch / 12;
            for (var i = 0; i < 4; i++) { var d = At(from + (i + 1) * step) - At(from + i * step); a += Math.Atan2(Math.Sin(d), Math.Cos(d)); }
            return a;
        }
        var hex = Mechanical.Size("M20");
        var want = Math.Sign(Turn(Mechanical.Bolt(hex, 40, 0.2), hex.HeadHigh + 8 * hex.Pitch));
        foreach (var head in new[] { "socket", "button", "thumb" })
            Assert.Equal(want, Math.Sign(Turn(Mechanical.Bolt(hex, 40, 0.2, head), Mechanical.HeadOf(hex, head).High + 40 - 8 * hex.Pitch)));
    }

    [Fact]
    public void A_set_of_wide_heads_and_wing_nuts_does_not_overlap()
    {
        var parts = Mechanical.Fasteners("set", "M8", 30, 0.2, 2, "thumb", "wing");
        var x = parts.Select(p => Box(p.Mesh)).OrderBy(b => b.X0).ToList();
        for (var i = 1; i < x.Count; i++) Assert.True(x[i].X0 > x[i - 1].X1);
        Shot("bolt-set", parts);
    }
}
