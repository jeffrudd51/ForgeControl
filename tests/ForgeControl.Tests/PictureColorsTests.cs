using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;
using Rgb = ForgeControl.Services.PictureColors.Rgb;

public class PictureColorsTests
{
    static PictureColors.Image Picture(int w, int h, Func<int, int, (byte R, byte G, byte B, byte A)> at)
    {
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        {
            var (r, g, b, a) = at(x, y);
            var i = (y * w + x) * 4;
            px[i] = b; px[i + 1] = g; px[i + 2] = r; px[i + 3] = a;
        }
        return new PictureColors.Image(px, w, h);
    }

    [Fact]
    public void The_main_colours_are_found_and_shading_is_not_a_colour()
    {
        // Orange top half in light and shadow, white bottom, a little black, transparent border.
        var img = Picture(200, 200, (x, y) =>
            x < 20 || x >= 180 ? ((byte)0, (byte)0, (byte)0, (byte)0)
            : y < 100 ? (x < 100 ? ((byte)230, (byte)110, (byte)30, (byte)255) : ((byte)200, (byte)95, (byte)25, (byte)255))
            : y < 180 ? ((byte)240, (byte)240, (byte)235, (byte)255)
            : ((byte)20, (byte)20, (byte)20, (byte)255));
        var main = PictureColors.MainColors(img, 4);
        Assert.Equal(3, main.Count);
        Assert.True(main[0].Color.R > 190 && main[0].Color.B < 40);   // orange, the biggest
        Assert.True(main[1].Color.G > 200);                           // white
        Assert.True(main[2].Color.R < 40);                            // black
    }

    [Fact]
    public void A_ball_is_painted_from_the_front_and_its_back_is_one_colour()
    {
        // A ball; the picture is red on the left half, blue on the right.
        var made = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"sphere","center":[0,0,10],"radius":10}]""")!, 0, false, 0.5));
        var img = Picture(100, 100, (x, y) =>
            (x - 50) * (x - 50) + (y - 50) * (y - 50) > 49 * 49 ? ((byte)0, (byte)0, (byte)0, (byte)0)
            : x < 50 ? ((byte)220, (byte)30, (byte)30, (byte)255) : ((byte)30, (byte)30, (byte)220, (byte)255));
        var slot = PictureColors.Paint(made, img, [new Rgb(220, 30, 30), new Rgb(30, 30, 220)], flatBase: 0);
        var back = new List<int>();
        var front = new HashSet<int>();
        for (var t = 0; t < slot.Length; t++)
        {
            var (a, b, c) = made.Triangles[t];
            Sculpt.V pa = made.Vertices[a], pb = made.Vertices[b], pc = made.Vertices[c];
            var n = (pb - pa).Cross(pc - pa).Normal;
            var x = (pa.X + pb.X + pc.X) / 3;
            // The front follows the picture; the back, which it never saw, is one colour, not patches of both.
            if (n.Y < -0.35 && Math.Abs(x) > 1.5) Assert.Equal(x < 0 ? 1 : 2, slot[t]);
            if (n.Y > 0.35) back.Add(slot[t]);
            else if (n.Y < -0.35) front.Add(slot[t]);
        }
        Assert.Equal(2, front.Count);
        Assert.NotEmpty(back);
        Assert.Single(back.Distinct());
    }

    [Fact]
    public void Specks_too_small_to_print_are_smoothed_away()
    {
        var made = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"sphere","center":[0,0,10],"radius":10}]""")!, 0, false, 0.5));
        var slot = new int[made.Triangles.Count];
        Array.Fill(slot, 1);
        slot[10] = 2;
        PictureColors.Tidy(made, slot, 0.6);
        Assert.All(slot, s => Assert.Equal(1, s));
    }

    [Fact]
    public void A_small_white_stays_apart_from_the_big_orange()
    {
        // 80% orange in light and shade, 8% white below it, the rest dark grey: a white chest on an orange body.
        var img = Picture(200, 200, (x, y) =>
            y < 160 ? (x < 100 ? ((byte)230, (byte)110, (byte)30, (byte)255) : ((byte)200, (byte)95, (byte)25, (byte)255))
            : y < 176 ? ((byte)240, (byte)240, (byte)235, (byte)255)
            : ((byte)20, (byte)20, (byte)20, (byte)255));
        var main = PictureColors.MainColors(img, 3);
        Assert.Equal(3, main.Count);
        Assert.True(main[0].Color.R > 190 && main[0].Color.B < 60, $"the biggest is not orange: {main[0].Color.Hex}");
        var white = Assert.Single(main, m => m.Color.G > 200 && m.Color.B > 180);
        Assert.InRange(white.Share, 0.05, 0.12);   // the small colour keeps its own filament, not merged into the orange
    }

    /// <summary>Orange that fades into its own shadow is one filament; a brown patch with a clean edge on the same orange is two.</summary>
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 2)]
    public void A_colour_and_its_shade_are_one_but_a_marking_is_not(bool fades, int colours)
    {
        var img = Picture(400, 400, (x, y) =>
        {
            if (x < 20 || x >= 380 || y < 20 || y >= 380) return (0, 0, 0, 0);
            var k = fades ? Math.Clamp((x - 140) / 120.0, 0, 1) : x < 200 ? 0 : 1;
            return ((byte)(232 + (143 - 232) * k), (byte)(115 + (60 - 115) * k), (byte)(39 + (33 - 39) * k), 255);
        });
        var main = PictureColors.MainColors(img, 4);
        Assert.Equal(colours, main.Count);
        if (fades) Assert.True(main[0].Color.R > 200, main[0].Color.Hex);   // the colour in the light
    }

    [Fact]
    public void Two_shades_of_white_are_one_colour()
    {
        // The same white chest, half in light and half in shade: one light filament, not two.
        var img = Picture(200, 200, (x, y) =>
            y < 160 ? (x < 100 ? ((byte)230, (byte)110, (byte)30, (byte)255) : ((byte)200, (byte)95, (byte)25, (byte)255))
            : y < 168 ? ((byte)245, (byte)245, (byte)240, (byte)255)
            : y < 176 ? ((byte)205, (byte)205, (byte)200, (byte)255)
            : ((byte)20, (byte)20, (byte)20, (byte)255));
        var main = PictureColors.MainColors(img, 4);
        var whites = main.Where(m => Math.Min(m.Color.R, Math.Min(m.Color.G, m.Color.B)) > 150).ToList();
        var white = Assert.Single(whites);
        Assert.InRange(white.Share, 0.06, 0.12);    // both shades counted as one colour
    }

    [Fact]
    public void A_models_front_view_is_compared_with_the_pictures_outline()
    {
        var made = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"sphere","center":[0,0,10],"radius":10}]""")!, 0, false, 0.5));
        var round = Picture(200, 200, (x, y) =>
            (x - 100) * (x - 100) + (y - 100) * (y - 100) > 80 * 80 ? ((byte)0, (byte)0, (byte)0, (byte)0) : ((byte)200, (byte)200, (byte)200, (byte)255));
        var wide = Picture(200, 200, (x, y) =>
            x < 10 || x >= 190 || y < 75 || y >= 125 ? ((byte)0, (byte)0, (byte)0, (byte)0) : ((byte)200, (byte)200, (byte)200, (byte)255));
        var circle = PictureColors.FrontMatch(made, round);
        var bar = PictureColors.FrontMatch(made, wide);
        Assert.True(circle > 0.9, $"a round model on a round picture: {circle:P0}");
        Assert.True(bar < circle, $"a round model on a wide picture: {bar:P0}");
    }

    /// <summary>A blue body with a red arm to one side and a snout: seen from any angle round it, as a picture would be.</summary>
    static (Sculpt.Mesh Mesh, PictureColors.Image Picture) Seen(double degrees)
    {
        var mesh = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""
            [{"type":"box","center":[0,0,15],"size":[14,10,30]},{"type":"box","center":[14,0,22],"size":[18,6,6],"blend":0},{"type":"box","center":[0,-12,8],"size":[6,16,6],"blend":0}]
            """)!, 0, false, 0.5));
        double c = Math.Cos(degrees * Math.PI / 180), s = Math.Sin(degrees * Math.PI / 180);
        var px = new byte[300 * 300 * 4];
        var near = Enumerable.Repeat(double.MaxValue, 300 * 300).ToArray();
        foreach (var (a, b, d) in mesh.Triangles)
        {
            var p = (mesh.Vertices[a] + mesh.Vertices[b] + mesh.Vertices[d]) * (1 / 3.0);
            double x = p.X * c - p.Y * s, y = p.X * s + p.Y * c;
            for (var i = -4; i <= 4; i++) for (var j = -4; j <= 4; j++)
            {
                int u = (int)(150 + x * 6) + i, v = (int)(280 - p.Z * 8) + j;
                if (y > near[v * 300 + u] + 0.01) continue;
                near[v * 300 + u] = y;
                var at = (v * 300 + u) * 4;
                (px[at], px[at + 1], px[at + 2], px[at + 3]) = p.X > 7.3 ? ((byte)30, (byte)30, (byte)210, (byte)255) : ((byte)200, (byte)90, (byte)30, (byte)255);
            }
        }
        // Drawn 6 wide to 8 tall above, to keep it in the frame; the model gets the same proportions.
        var wide = new Sculpt.Mesh();
        wide.Vertices.AddRange(mesh.Vertices.Select(v => new Sculpt.V(v.X, v.Y, v.Z * 8 / 6)));
        wide.Triangles.AddRange(mesh.Triangles);
        return (wide, new PictureColors.Image(px, 300, 300));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(30)]
    [InlineData(-40)]
    public void A_picture_from_an_angle_puts_its_colours_in_the_right_place(int degrees)
    {
        var (mesh, picture) = Seen(degrees);
        var turn = PictureColors.ViewTurn(mesh, picture);
        Assert.InRange(turn, degrees - 4, degrees + 4);
        List<PictureColors.Rgb> palette = [new(30, 90, 200), new(210, 30, 30)];
        // How much of the arm the picture shows came out red.
        double Red(double from)
        {
            var slot = PictureColors.Paint(mesh, picture, palette, 0, turn: from);
            double r = degrees * Math.PI / 180, red = 0, all = 0;
            for (var t = 0; t < slot.Length; t++)
            {
                var (a, b, c) = mesh.Triangles[t];
                V3(a, b, c, out var mid, out var n);
                if (mid.X < 9 || n.X * -Math.Sin(r) + n.Y * -Math.Cos(r) < 0.5) continue;
                all++;
                if (slot[t] == 2) red++;
            }
            return red / all;
        }
        void V3(int a, int b, int c, out Sculpt.V mid, out Sculpt.V n)
        {
            Sculpt.V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
            mid = (pa + pb + pc) * (1 / 3.0);
            n = (pb - pa).Cross(pc - pa).Normal;
        }
        Assert.True(Red(turn) > 0.9, $"red: {Red(turn):P0}");
    }

    /// <summary>What the picture never saw carries on in the colour it has round its edge, not in the biggest colour of its front.</summary>
    [Fact]
    public void The_unseen_back_takes_the_colour_of_the_sides()
    {
        var ball = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"sphere","center":[0,0,10],"radius":10}]""")!, 0, false, 0.5));
        var img = Picture(200, 200, (x, y) =>
        {
            var r = Math.Sqrt((x - 100) * (x - 100) + (y - 100) * (y - 100));
            return r > 80 ? ((byte)0, (byte)0, (byte)0, (byte)0) : r < 62 ? ((byte)235, (byte)235, (byte)235, (byte)255) : ((byte)230, (byte)110, (byte)30, (byte)255);
        });
        var palette = PictureColors.MainColors(img, 4).Select(c => c.Color).ToList();
        Assert.True(palette[0].B > 150, "the white is the bigger colour");
        var slot = PictureColors.Paint(ball, img, palette, 0);
        var back = Enumerable.Range(0, slot.Length).Where(t => ball.Vertices[ball.Triangles[t].A].Y > 7).ToList();
        Assert.All(back, t => Assert.Equal(2, slot[t]));
    }

    [Fact]
    public void A_round_model_or_a_poor_likeness_is_taken_as_seen_from_the_front()
    {
        var ball = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"sphere","center":[0,0,10],"radius":10}]""")!, 0, false, 0.5));
        Assert.Equal(0, PictureColors.ViewTurn(ball, Picture(200, 200, (x, y) =>
            (x - 100) * (x - 100) + (y - 100) * (y - 100) > 80 * 80 ? ((byte)0, (byte)0, (byte)0, (byte)0) : ((byte)200, (byte)200, (byte)200, (byte)255))));
    }

    /// <summary>A real model and its picture, painted as before and as now (FORGECONTROL_TURN_LIVE = the model's path without .stl; skipped without it).</summary>
    [Fact]
    public void A_real_model_painted_both_ways()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_TURN_LIVE") is not { Length: > 0 } stem) return;
        var mesh = Sculpt.ReadStl(stem + ".stl");
        var cut = PictureColors.Load(stem + "-cutout.png");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var turn = PictureColors.ViewTurn(mesh, cut);
        var text = $"turn {turn} in {watch.ElapsedMilliseconds} ms: match {PictureColors.FrontMatch(mesh, cut):P0} -> {PictureColors.Match(mesh, cut, turn):P0}\n";
        var palette = PictureColors.MainColors(cut, 4).Select(c => c.Color).ToList();
        var o = Environment.GetEnvironmentVariable("FORGECONTROL_TURN_OUT")!;
        List<PictureColors.Rgb> shades = [new(0xE8, 0x78, 0x20), new(0x90, 0x38, 0x20), new(0xE8, 0xE4, 0xE4), new(0x28, 0x26, 0x2A)];
        text += $"palette {string.Join(" ", palette.Select(p => p.Hex))}; orange to its shade {PictureColors.EdgeSharpness(cut, shades, 0, 1):0.00}, " +
                $"orange to white {PictureColors.EdgeSharpness(cut, shades, 0, 2):0.00}, orange to black {PictureColors.EdgeSharpness(cut, shades, 0, 3):0.00}\n";
        foreach (var t in new[] { 0, turn })
        {
            var slot = PictureColors.Paint(mesh, cut, palette, turn: t);
            Sculpt.SavePng(Sculpt.Render(PictureColors.Parts(mesh, slot, palette)), 960, 960, $"{o}-{(t == 0 ? "before" : "after")}.png");
        }
        System.IO.File.WriteAllText(o + ".txt", text);
    }

    [Fact]
    public void A_model_that_is_too_narrow_is_not_a_match_for_a_wide_picture()
    {
        // The same bar in the picture: a model with the bar's proportions matches, a thin one does not.
        var wide = Picture(200, 200, (x, y) =>
            x < 10 || x >= 190 || y < 75 || y >= 125 ? ((byte)0, (byte)0, (byte)0, (byte)0) : ((byte)200, (byte)200, (byte)200, (byte)255));
        var fits = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"box","center":[0,0,5],"size":[36,10,10]}]""")!, 0, false, 1));
        var thin = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"box","center":[0,0,5],"size":[9,10,10]}]""")!, 0, false, 1));
        var good = PictureColors.FrontMatch(fits, wide);
        var bad = PictureColors.FrontMatch(thin, wide);
        Assert.True(good > 0.85, $"a model the picture's width: {good:P0}");
        Assert.True(bad < good - 0.3, $"a model a quarter as wide: {bad:P0} (the right one: {good:P0})");
    }

    [Fact]
    public void A_resized_model_is_the_new_height_and_still_stands_on_the_bed()
    {
        var made = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"box","center":[0,0,10],"size":[10,20,20]}]""")!, 0, false, 1));
        var bigger = Sculpt.Resize(made, 40);
        Assert.Equal(40, bigger.Max.Z - bigger.Min.Z, 0.01);
        Assert.Equal(0, bigger.Min.Z, 3);
        Assert.Equal(0, (bigger.Min.X + bigger.Max.X) / 2, 3);
        Assert.Equal(0, (bigger.Min.Y + bigger.Max.Y) / 2, 3);
        Assert.Equal(made.Triangles.Count, bigger.Triangles.Count);
    }

    [Fact]
    public void Colours_go_in_the_slots_of_the_spools_that_look_like_them()
    {
        Rgb orange = new(225, 105, 30), white = new(240, 240, 235), black = new(25, 25, 25);
        Rgb?[] loaded = [new Rgb(255, 255, 255), null, new Rgb(250, 120, 20), new Rgb(0, 90, 200)];
        var to = PictureColors.MatchSlots([orange, white, black], loaded);
        Assert.Equal([3, 1, 2], to);
    }

    [Fact]
    public void The_painted_3mf_has_the_slicers_paint_codes()
    {
        var made = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"box","center":[0,0,5],"size":[10,10,10]}]""")!, 0, false, 1));
        var slot = Enumerable.Range(0, made.Triangles.Count).Select(t => t % 4 + 1).ToArray();
        var file = Path.Combine(Path.GetTempPath(), $"painted-{Guid.NewGuid():N}.3mf");
        try
        {
            PictureColors.Write3mf(made, slot, file, "box");
            using var zip = ZipFile.OpenRead(file);
            var xml = new StreamReader(zip.GetEntry("3D/3dmodel.model")!.Open()).ReadToEnd();
            Assert.Contains("paint_color=\"8\"", xml);
            Assert.Contains("paint_color=\"0C\"", xml);
            Assert.Contains("paint_color=\"1C\"", xml);
            Assert.Equal(made.Triangles.Count, System.Text.RegularExpressions.Regex.Matches(xml, "<triangle ").Count);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void The_back_of_a_model_is_painted_from_a_picture_of_its_back()
    {
        // A box: the front picture is all red, the back picture all blue. The back faces take the blue.
        var box = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"box","center":[0,0,10],"size":[20,20,20]}]""")!, 0, false, 1));
        var front = Picture(100, 100, (x, y) => ((byte)220, (byte)30, (byte)30, (byte)255));
        var behind = Picture(100, 100, (x, y) => ((byte)30, (byte)30, (byte)220, (byte)255));
        var slot = PictureColors.Paint(box, front, [new Rgb(220, 30, 30), new Rgb(30, 30, 220)], flatBase: 0, back: behind);
        int frontFaces = 0, backFaces = 0;
        for (var t = 0; t < slot.Length; t++)
        {
            var (a, b, c) = box.Triangles[t];
            var ny = (box.Vertices[b] - box.Vertices[a]).Cross(box.Vertices[c] - box.Vertices[a]).Normal.Y;
            if (ny < -0.9) { Assert.Equal(1, slot[t]); frontFaces++; }
            else if (ny > 0.9) { Assert.Equal(2, slot[t]); backFaces++; }
        }
        Assert.True(frontFaces > 0 && backFaces > 0, $"front faces {frontFaces}, back faces {backFaces}");
    }

    static Sculpt.Mesh Ball10() =>
        Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"sphere","center":[0,0,10],"radius":10}]""")!, 0, false, 0.5));

    /// <summary>A picture that is one colour inside a circle and clear outside it.</summary>
    static (byte R, byte G, byte B, byte A) Round(int x, int y, byte r, byte g, byte b) =>
        (x - 50) * (x - 50) + (y - 50) * (y - 50) > 49 * 49
            ? ((byte)0, (byte)0, (byte)0, (byte)0) : (r, g, b, (byte)255);

    [Fact]
    public void A_ball_is_white_on_the_front_and_orange_on_the_back_from_pictures_of_each()
    {
        var ball = Ball10();
        var front = Picture(100, 100, (x, y) => Round(x, y, 240, 240, 240));
        var behind = Picture(100, 100, (x, y) => Round(x, y, 230, 110, 30));
        var slot = PictureColors.Paint(ball, front, [new Rgb(240, 240, 240), new Rgb(230, 110, 30)], flatBase: 0, back: behind);
        int frontFaces = 0, backFaces = 0;
        for (var t = 0; t < slot.Length; t++)
        {
            var (a, b, c) = ball.Triangles[t];
            var n = (ball.Vertices[b] - ball.Vertices[a]).Cross(ball.Vertices[c] - ball.Vertices[a]).Normal;
            if (n.Y < -0.9) { Assert.Equal(1, slot[t]); frontFaces++; }
            else if (n.Y > 0.9) { Assert.Equal(2, slot[t]); backFaces++; }
        }
        Assert.True(frontFaces > 0 && backFaces > 0, $"front faces {frontFaces}, back faces {backFaces}");
    }

    [Fact]
    public void A_side_face_takes_the_colour_of_the_picture_of_that_side()
    {
        var box = Box20();
        var front = Picture(100, 100, (x, y) => Round(x, y, 240, 240, 240));
        // A picture from the model's left is taken from its +X side; one from its right from its -X side.
        var left = Picture(100, 100, (x, y) => ((byte)30, (byte)30, (byte)220, (byte)255));
        var right = Picture(100, 100, (x, y) => ((byte)230, (byte)110, (byte)30, (byte)255));
        var slot = PictureColors.Paint(box, front, [new Rgb(240, 240, 240), new Rgb(30, 30, 220), new Rgb(230, 110, 30)],
                                       flatBase: 0, left: left, right: right);
        int leftFaces = 0, rightFaces = 0;
        for (var t = 0; t < slot.Length; t++)
        {
            var (a, b, c) = box.Triangles[t];
            var n = (box.Vertices[b] - box.Vertices[a]).Cross(box.Vertices[c] - box.Vertices[a]).Normal;
            if (n.X > 0.9) { Assert.Equal(2, slot[t]); leftFaces++; }
            else if (n.X < -0.9) { Assert.Equal(3, slot[t]); rightFaces++; }
        }
        Assert.True(leftFaces > 0 && rightFaces > 0, $"left faces {leftFaces}, right faces {rightFaces}");
    }

    [Fact]
    public void A_ball_painted_from_the_front_only_is_one_colour_on_its_back()
    {
        var ball = Ball10();
        // Red, with a small blue dot on the front: the back, which no picture saw, must not grow specks of it.
        var front = Picture(100, 100, (x, y) =>
            (x - 50) * (x - 50) + (y - 50) * (y - 50) > 49 * 49 ? ((byte)0, (byte)0, (byte)0, (byte)0)
            : (x - 50) * (x - 50) + (y - 50) * (y - 50) < 36 ? ((byte)30, (byte)30, (byte)220, (byte)255)
            : ((byte)220, (byte)30, (byte)30, (byte)255));
        var slot = PictureColors.Paint(ball, front, [new Rgb(220, 30, 30), new Rgb(30, 30, 220)], flatBase: 0);
        var back = new List<int>();
        for (var t = 0; t < slot.Length; t++)
        {
            var (a, b, c) = ball.Triangles[t];
            var n = (ball.Vertices[b] - ball.Vertices[a]).Cross(ball.Vertices[c] - ball.Vertices[a]).Normal;
            if (n.Y > 0.9) back.Add(slot[t]);
        }
        Assert.NotEmpty(back);
        Assert.Single(back.Distinct());
    }

    static Sculpt.Mesh Box20() =>
        Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"box","center":[0,0,10],"size":[20,20,20]}]""")!, 0, false, 1));

    /// <summary>Every edge of a closed solid is used by two triangles, one each way.</summary>
    static bool IsClosed(Sculpt.Mesh mesh)
    {
        var edges = new HashSet<(int, int)>();
        foreach (var (a, b, c) in mesh.Triangles) { edges.Add((a, b)); edges.Add((b, c)); edges.Add((c, a)); }
        return edges.All(e => edges.Contains((e.Item2, e.Item1)));
    }

    [Fact]
    public void The_colour_border_is_made_finer()
    {
        var box = Box20();
        var slot = box.Triangles.Select(t => (box.Vertices[t.A].X + box.Vertices[t.B].X + box.Vertices[t.C].X) / 3 < 0 ? 1 : 2).ToArray();
        var fine = PictureColors.Refine(box, slot);
        Assert.True(IsClosed(fine), "the finer mesh has a hole in it");
        Assert.True(fine.Triangles.Count > box.Triangles.Count);
        // Two levels: no triangle reaches further than a quarter of the box across the border.
        var reach = fine.Triangles
            .Select(t => new[] { fine.Vertices[t.A].X, fine.Vertices[t.B].X, fine.Vertices[t.C].X })
            .Where(xs => xs.Min() < 0 && xs.Max() > 0)
            .Select(xs => xs.Max() - xs.Min())
            .DefaultIfEmpty(0).Max();
        Assert.True(reach <= 5.1, $"a triangle still reaches {reach:0.0} mm across the border");
        Assert.Contains(slot[0], new[] { 1, 2 });
    }

    [Fact]
    public void The_back_picture_is_mirrored_so_its_left_is_the_models_right()
    {
        var box = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""[{"type":"box","center":[0,0,10],"size":[20,20,20]}]""")!, 0, false, 1));
        var front = Picture(200, 200, (x, y) => ((byte)220, (byte)30, (byte)30, (byte)255));
        // Seen from behind, the model's +X side is on the picture's left.
        var behind = Picture(200, 200, (x, y) =>
            x < 100 ? ((byte)30, (byte)30, (byte)220, (byte)255) : ((byte)220, (byte)30, (byte)30, (byte)255));
        var slot = PictureColors.Paint(box, front, [new Rgb(220, 30, 30), new Rgb(30, 30, 220)], flatBase: 0, back: behind);
        int left = 0, right = 0;
        for (var t = 0; t < slot.Length; t++)
        {
            var (a, b, c) = box.Triangles[t];
            var n = (box.Vertices[b] - box.Vertices[a]).Cross(box.Vertices[c] - box.Vertices[a]).Normal;
            var x = (box.Vertices[a].X + box.Vertices[b].X + box.Vertices[c].X) / 3;
            if (n.Y < 0.9 || Math.Abs(x) < 1) continue;   // the back faces, away from the seam
            if (x > 0) { Assert.Equal(2, slot[t]); right++; }
            else { Assert.Equal(1, slot[t]); left++; }
        }
        Assert.True(left > 0 && right > 0, $"left {left}, right {right}");
    }

    [Fact]
    public void A_back_picture_is_compared_with_the_model_seen_from_behind()
    {
        // An L: a tall box with a foot out to the right, 20 mm tall. The same L in a picture, foot right (the front
        // view) and foot left (the back view).
        var made = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""
            [{"type":"box","center":[0,0,10],"size":[20,10,20],"blend":0},
             {"type":"box","center":[13,0,4],"size":[6,10,8],"blend":0}]
            """)!, 0, false, 1));
        static PictureColors.Image L(bool footRight) => Picture(200, 200, (x, y) =>
        {
            var body = x >= 40 && x < 160 && y >= 20 && y < 140;
            var foot = footRight ? x >= 160 && x < 190 && y >= 92 && y < 140 : x >= 10 && x < 40 && y >= 92 && y < 140;
            return body || foot ? ((byte)200, (byte)200, (byte)200, (byte)255) : ((byte)0, (byte)0, (byte)0, (byte)0);
        });
        var front = PictureColors.FrontMatch(made, L(true));
        var back = PictureColors.FrontMatch(made, L(false), fromBehind: true);
        var wrong = PictureColors.FrontMatch(made, L(false));
        Assert.True(front > 0.85, $"the picture of the front: {front:P0}");
        Assert.True(back > 0.85, $"the picture from behind, mirrored: {back:P0}");
        Assert.True(wrong < back - 0.05, $"the picture from behind, not mirrored: {wrong:P0} (mirrored: {back:P0})");
    }

    [Fact]
    public void A_colour_that_is_only_on_the_back_gets_its_own_filament()
    {
        var orangeAndWhite = Picture(100, 100, (x, y) =>
            y < 50 ? ((byte)230, (byte)110, (byte)30, (byte)255) : ((byte)240, (byte)240, (byte)235, (byte)255));
        var blue = Picture(100, 100, (x, y) => ((byte)30, (byte)30, (byte)220, (byte)255));
        var main = PictureColors.Combine(PictureColors.MainColors(orangeAndWhite, 4), PictureColors.MainColors(blue, 4), 4);
        Assert.Contains(main, m => m.Color.B > 180 && m.Color.R < 80);    // the back's blue, a colour of its own
        Assert.Contains(main, m => m.Color.R > 190 && m.Color.B < 60);    // and the front's orange
        Assert.Equal(3, main.Count);                                       // nothing twice: blue, orange, white
    }

    /// <summary>Colours a model the generator made. Only with FORGECONTROL_COLOR_DIR = a folder holding fox.stl and fox-cutout.png.</summary>
    [Fact]
    public void Live_colour_a_generated_model()
    {
        var dir = Environment.GetEnvironmentVariable("FORGECONTROL_COLOR_DIR");
        if (string.IsNullOrEmpty(dir)) return;
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var mesh = Sculpt.ReadStl(Path.Combine(dir, "fox.stl"));
        var cutout = PictureColors.Load(Path.Combine(dir, "fox-cutout.png"));
        var main = PictureColors.MainColors(cutout, 4);
        Console.WriteLine("colours: " + string.Join(", ", main.Select(m => $"{m.Color.Hex} {m.Share:P0}")));
        var palette = main.Select(m => m.Color).ToList();
        var slot = PictureColors.Paint(mesh, cutout, palette);
        // The shipping path: border triangles made finer, then painted again.
        var fine = PictureColors.Refine(mesh, slot);
        var fineSlot = PictureColors.Paint(fine, cutout, palette);
        Console.WriteLine($"painted {mesh.Triangles.Count} -> {fine.Triangles.Count} triangles in {sw.Elapsed.TotalSeconds:0.0} s");
        PictureColors.Write3mf(fine, fineSlot, Path.Combine(dir, "fox-painted.3mf"), "fox");
        Sculpt.SavePng(Sculpt.Render(PictureColors.Parts(fine, fineSlot, palette), 480), 960, 960, Path.Combine(dir, "fox-colours.png"));
        Console.WriteLine($"all done in {sw.Elapsed.TotalSeconds:0.0} s");
    }

    /// <summary>
    /// A real picture model gets finer colour borders near the colours it changes to. Needs FORGECONTROL_FOX_STL (a model
    /// from a picture, with its -cutout.png beside it).
    /// </summary>
    [Fact]
    public void Live_a_picture_model_gets_finer_colour_borders()
    {
        var stl = Environment.GetEnvironmentVariable("FORGECONTROL_FOX_STL");
        if (string.IsNullOrEmpty(stl) || !File.Exists(stl)) return;
        // The cut-out picture, or the picture itself (its white background is then one more colour).
        var cutout = Path.ChangeExtension(stl, null) + "-cutout.png";
        if (!File.Exists(cutout)) cutout = Path.ChangeExtension(stl, ".png");
        if (!File.Exists(cutout)) return;
        var mesh = Sculpt.ReadStl(stl);
        var cut = PictureColors.Load(cutout);
        var palette = PictureColors.MainColors(cut, 4).Select(m => m.Color).ToList();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var slot = PictureColors.Paint(mesh, cut, palette);
        var fine = PictureColors.Refine(mesh, slot);
        var fineSlot = PictureColors.Paint(fine, cut, palette);
        Console.WriteLine($"paint + refine + paint: {watch.Elapsed.TotalSeconds:0.0} s, {mesh.Triangles.Count} -> {fine.Triangles.Count} triangles, {fineSlot.Max()} colours");
        Assert.True(IsClosed(fine), "the finer mesh has a hole in it");
        Assert.True(fine.Triangles.Count > mesh.Triangles.Count);
        Assert.Equal(fineSlot.Max(), slot.Max());   // no colour is lost on the way
        // A two-colour copy of the same model, for the slice check with two filaments.
        var two = Path.Combine(Path.GetDirectoryName(stl)!, "fox-two.3mf");
        var twoSlot = PictureColors.Paint(fine, cut, palette.Take(2).ToList());
        Console.WriteLine("two colours " + string.Join(", ", palette.Take(2).Select(c => c.Hex)) + ": " +
                          string.Join(", ", twoSlot.GroupBy(s => s).OrderBy(g => g.Key).Select(g => $"{g.Key}x{g.Count()}")));
        PictureColors.Write3mf(fine, twoSlot, two, "fox");
        Console.WriteLine("two colours: " + two);
    }

    /// <summary>
    /// The painted 3MF made into a project by the slicer, the paint kept. Needs FORGECONTROL_COLOR_DIR (after the test
    /// above) and FORGECONTROL_SCULPT_MACHINE (a printer preset).
    /// </summary>
    [Fact]
    public async Task Live_painted_project_keeps_the_paint()
    {
        var dir = Environment.GetEnvironmentVariable("FORGECONTROL_COLOR_DIR");
        if (string.IsNullOrEmpty(dir) || Environment.GetEnvironmentVariable("FORGECONTROL_SCULPT_MACHINE") is not { Length: > 0 } machine) return;
        var painted = Path.Combine(dir, "fox-two.3mf");
        if (!File.Exists(painted)) return;
        const string pla = "Generic PLA @U1 0.4 nozzle";
        var project = await ClaudeSlicer.PaintedProjectAsync(machine, "fox project", painted, [pla, pla], ["#BD5B3A", "#E9E7E6"], dir);
        using var zip = ZipFile.OpenRead(project);
        var model = zip.Entries.First(e => e.FullName.StartsWith("3D/Objects/", StringComparison.Ordinal) || e.FullName == "3D/3dmodel.model");
        var xml = new StreamReader(zip.Entries.Where(e => e.FullName.EndsWith(".model", StringComparison.Ordinal)).OrderByDescending(e => e.Length).First().Open()).ReadToEnd();
        // The first colour is left plain (that is filament 1); the second is painted "8" (filament 2).
        Assert.Contains("paint_color=\"8\"", xml);
        Assert.Contains("<triangle v1=", xml);
        var config = new StreamReader(zip.GetEntry("Metadata/project_settings.config")!.Open()).ReadToEnd();
        Assert.Contains("#BD5B3A", config, StringComparison.OrdinalIgnoreCase);
        Console.WriteLine("project: " + project);

        // And it slices with both filaments, switching tools where the colours change.
        var work = Path.Combine(dir, "slice");
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        var process = SlicerProfiles.Flatten("process", "0.12 Fine @Snapmaker U1 (0.4 nozzle)");
        process["compatible_printers"] = new JsonArray(JsonValue.Create(machine));
        process["compatible_printers_condition"] = "";
        File.WriteAllText(Path.Combine(work, "process.json"), process.ToJsonString());
        File.WriteAllText(Path.Combine(work, "machine.json"), SlicerProfiles.Flatten("machine", machine).ToJsonString());
        var fil = Enumerable.Range(1, 2).Select(i => Path.Combine(work, $"f{i}.json")).ToList();
        foreach (var f in fil) File.WriteAllText(f, SlicerProfiles.Flatten("filament", pla).ToJsonString());
        var psi = new System.Diagnostics.ProcessStartInfo(SlicerProfiles.Exe!)
        {
            WorkingDirectory = work, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in new[] { "--datadir", Slicers.DataDir, "--load-settings", $"{Path.Combine(work, "machine.json")};{Path.Combine(work, "process.json")}",
                                  "--load-filaments", string.Join(";", fil), "--slice", "0", "--outputdir", work, project })
            psi.ArgumentList.Add(a);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var output = await p.StandardOutput.ReadToEndAsync() + await p.StandardError.ReadToEndAsync();
        await p.WaitForExitAsync();
        var gcode = Directory.GetFiles(work, "*.gcode").FirstOrDefault();
        Assert.True(gcode != null, "no gcode: " + output[^Math.Min(600, output.Length)..]);
        var tools = File.ReadLines(gcode!).Where(l => System.Text.RegularExpressions.Regex.IsMatch(l, @"^T\d\b")).Select(l => l[..2]).Distinct().ToList();
        Console.WriteLine("tools used: " + string.Join(" ", tools));
        Console.WriteLine(string.Join("\n", File.ReadLines(gcode!).Where(l => l.Contains("estimated printing time") || l.Contains("filament used [g]")).Take(3)));
        Assert.True(tools.Count >= 2, "tools: " + string.Join(" ", tools));
    }
}
