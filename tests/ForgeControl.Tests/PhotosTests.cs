using System.Globalization;
using System.IO;
using System.IO.Pipes;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.Views;
using Xunit;

public sealed class PhotosTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("fc-photos-").FullName;
    public void Dispose() => Directory.Delete(_dir, true);

    /// <summary>A camera looking at a flat surface: where a place on it (mm, and mm above it) lands in a 1500 × 1125 photo.</summary>
    static Point See(double x, double y, double above = 0, double lens = Photos.PhoneLens, double tilt = 35, double turn = 20)
    {
        double a = tilt * Math.PI / 180, b = turn * Math.PI / 180, f = lens / 43.2666 * 1875;
        double z = -above;                                                        // towards the camera
        (x, z) = (x * Math.Cos(b) + z * Math.Sin(b), -x * Math.Sin(b) + z * Math.Cos(b));
        (y, z) = (y * Math.Cos(a) - z * Math.Sin(a), y * Math.Sin(a) + z * Math.Cos(a));
        z += 300;
        return new Point(750 + f * x / z, 562.5 + f * y / z);
    }
    static readonly Point[] Plate = [See(-60, -20), See(60, -20), See(60, 25), See(-60, 25)];   // 120 × 45 mm

    [Fact]
    public void Sizes_come_out_right_from_a_slanted_photo_and_one_length()
    {
        var m = Photos.Measure(1500, 1125, Plate, new(Plate[0], Plate[1], "known"), 120, null,
            [new(See(-30, 0), See(10, 0), "slots"), new(See(-20, 5, 13), See(5, 5, 13), "tops", 13)]);
        Assert.Equal(120, m.SideA.Mm, 0.01);
        Assert.Equal(45, m.SideB.Mm, 0.05);
        Assert.Equal(40, m.Sizes[0].Mm, 0.05);
        Assert.Equal(25, m.Sizes[1].Mm, 0.05);      // 13 mm nearer the camera, so it looks bigger than it is
        Assert.True(m.OffSquare < 0.1);
        Assert.True(m.SideB.Low < 45 && m.SideB.High > 45 && m.SideB.High - m.SideB.Low < 5);
        Assert.False(m.LensKnown);
        Assert.DoesNotContain("CHECK", Photos.Describe(m, false));
    }

    [Fact]
    public void A_card_of_known_size_makes_up_for_an_unknown_lens()
    {
        Point C(double x, double y) => See(x, y, lens: 70);
        var m = Photos.Measure(1500, 1125, [C(-42.8, -27), C(42.8, -27), C(42.8, 26.98), C(-42.8, 26.98)], null, 0, (85.6, 53.98),
            [new(C(-60, 30), C(20, 30), "edge")]);
        Assert.Equal(80, m.Sizes[0].Mm, 0.6);
    }

    /// <summary>The corners of a real part read off a real phone photo: 63.6 mm between two places on it, 30.2 mm wide by its owner's tape.</summary>
    [Fact]
    public void A_real_photo_gives_the_width_the_tape_did()
    {
        Point[] rim = [new(1189, 525), new(1685, 502), new(1800, 637), new(1237, 672)];
        var m = Photos.Measure(2000, 1500, rim, new(rim[0], rim[1], "known"), 63.6, null, []);
        Assert.InRange(m.SideB.Mm, 28.7, 31.7);
    }

    [Fact]
    public void A_misplaced_corner_is_noticed()
    {
        var bad = Plate.ToArray();
        bad[2] += new Vector(90, 0);
        var m = Photos.Measure(1500, 1125, bad, new(bad[0], bad[1], "known"), 120, null, []);
        Assert.Contains("CHECK: the rectangle's corner", Photos.Describe(m, false));
        Assert.Throws<InvalidOperationException>(() => Photos.Measure(1500, 1125, [Plate[0], Plate[2], Plate[1], Plate[3]], new(Plate[0], Plate[1], ""), 120, null, []));
        Assert.Throws<InvalidOperationException>(() => Photos.Measure(1500, 1125, Plate, null, 0, null, []));
        Assert.Throws<InvalidOperationException>(() => Photos.Measure(1500, 1125, Plate, new(Plate[0], Plate[1], ""), 120, null, [new(new(10, 10), new(1700, 10), "out")]));
    }

    string Jpeg(int w, int h, ushort note = 1, ushort lens = 0)
    {
        var px = new byte[w * h * 4];
        for (var i = 0; i < px.Length; i += 4) { px[i + 2] = (byte)(i / 4 % w < w / 10 ? 255 : 0); px[i + 3] = 255; }   // red on the left
        var md = new BitmapMetadata("jpg");
        md.SetQuery("/app1/ifd/{ushort=274}", note);
        if (lens > 0) md.SetQuery("/app1/ifd/exif/{ushort=41989}", lens);
        var enc = new JpegBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4), null, md, null));
        var path = Path.Combine(_dir, $"p{w}x{h}-{note}.jpg");
        using var f = File.Create(path);
        enc.Save(f);
        return path;
    }

    [Fact]
    public void A_phone_photo_is_turned_shrunk_and_kept_with_its_original_and_lens()
    {
        var seen = Photos.Keep(Jpeg(3000, 2000, note: 6, lens: 24), Path.Combine(_dir, "kept"));
        var b = Photos.Load(seen);
        Assert.Equal((1000, 1500), (b.PixelWidth, b.PixelHeight));   // upright, 1500 on its long side
        Assert.Equal(24, Photos.LensOf(seen));                       // from the original beside it
        Assert.Equal(2, Directory.GetFiles(Path.Combine(_dir, "kept")).Length);

        var png = Path.Combine(_dir, "look.png");
        Photos.Zoom(seen, 990, 20, 100, png);                        // over the edge: moved inside it
        Assert.Equal(1200, Photos.Load(png).PixelWidth);
        Photos.Zoom(seen, 0, 0, 0, png);
        Assert.Equal((800, 1200), (Photos.Load(png).PixelWidth, Photos.Load(png).PixelHeight));
    }

    [Fact]
    public void A_file_that_isnt_a_picture_says_so()
    {
        var f = Path.Combine(_dir, "x.jpg");
        File.WriteAllText(f, "not a picture");
        Assert.Contains("can't be opened", Assert.Throws<InvalidOperationException>(() => Photos.Keep(f, _dir)).Message);
        Assert.False(Photos.IsPicture("part.stl"));
        Assert.True(Photos.IsPicture("IMG_1.HEIC"));
    }

    [Fact]
    public void Measuring_draws_its_lines_and_names_the_picture()
    {
        var seen = Photos.Keep(Jpeg(1500, 1125), Path.Combine(_dir, "kept"));
        var png = Path.Combine(_dir, "sizes.png");
        var text = Photos.MeasureText(seen, Plate, new(Plate[0], Plate[1], "known"), 120, null, [new(See(-30, 0), See(10, 0), "slots")], null, png);
        Assert.Contains("- slots: 40.0 mm", text);
        Assert.Equal(png, ClaudePanel.PreviewIn(text));
        Assert.True(File.Exists(png));
    }

    [Fact]
    public void A_message_carries_its_photos_and_where_they_are()
    {
        var seen = Photos.Keep(Jpeg(400, 300), Path.Combine(_dir, "kept"));
        var c = ClaudePanel.WithPhotos("What is this?", [seen]);
        Assert.Contains(seen, c[0]!["text"]!.ToString());
        Assert.Equal("image/jpeg", c[1]!["source"]!["media_type"]!.ToString());
        Assert.True(Convert.FromBase64String(c[1]!["source"]!["data"]!.ToString()).Length > 100);
        Assert.Equal("image", Photos.Block(seen, mcp: true)["type"]!.ToString());
    }

    // ---- the design's picture ----

    /// <summary>A stand-in slicer that answers one request.</summary>
    static async Task Slicer(string pipe, Func<JsonNode, JsonNode> answer)
    {
        using var s = new NamedPipeServerStream(pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        await s.WaitForConnectionAsync();
        var r = new StreamReader(s);
        var w = new StreamWriter(s) { AutoFlush = true, NewLine = "\n" };
        var ask = JsonNode.Parse((await r.ReadLineAsync())!)!;
        var reply = answer(ask);
        reply["id"] = (int)ask["id"]!;
        await w.WriteLineAsync(reply.ToJsonString());
        s.WaitForPipeDrain();
    }

    /// <summary>Two boxes in one body: not joined.</summary>
    static void Boxes(string path)
    {
        using var w = new BinaryWriter(File.Create(path));
        w.Write(new byte[80]);
        w.Write(24);
        foreach (var x0 in new[] { 0, 30 })
        {
            double[][] v = [.. from z in new[] { 0, 5 } from y in new[] { 0, 10 } from x in new[] { x0, x0 + 20 } select new double[] { x, y, z }];
            foreach (var t in new[] { (0, 2, 1), (1, 2, 3), (4, 5, 6), (5, 7, 6), (0, 1, 4), (1, 5, 4), (2, 6, 3), (3, 6, 7), (0, 4, 2), (2, 4, 6), (1, 3, 5), (3, 7, 5) })
            {
                w.Write(new byte[12]);
                foreach (var i in new[] { t.Item1, t.Item2, t.Item3 }) foreach (var n in v[i]) w.Write((float)n);
                w.Write((ushort)0);
            }
        }
    }

    [Fact]
    public async Task The_design_comes_back_as_a_picture_with_its_size()
    {
        var pipe = "fc-test-" + Guid.NewGuid().ToString("N");
        var slicer = Slicer(pipe, ask =>
        {
            Assert.Equal("save_meshes", ask["method"]!.ToString());
            var file = ask["params"]!["folder"] + "/body-1.stl";
            Boxes(file);
            return new JsonObject { ["result"] = new JsonObject { ["ok"] = true, ["files"] = new JsonArray(file) } };
        });
        var text = await DesignControl.PictureAsync(Path.Combine(_dir, "design"), null, TimeSpan.FromSeconds(5), pipe);
        await slicer;
        Assert.Contains("50.0 × 10.0 × 5.0 mm, 1 body", text);
        Assert.Contains("CHECK: a body is in separate pieces", text);
        Assert.Equal(960, Photos.Load(ClaudePanel.PreviewIn(text)!).PixelWidth);
    }

    [Fact]
    public async Task An_older_slicer_or_an_empty_design_gives_a_reason_not_a_picture()
    {
        foreach (var reply in new JsonObject[] { new() { ["error"] = new JsonObject { ["code"] = -32601, ["message"] = "unknown method" } },
                                                 new() { ["result"] = new JsonObject { ["ok"] = true, ["files"] = new JsonArray() } } })
        {
            var pipe = "fc-test-" + Guid.NewGuid().ToString("N");
            var slicer = Slicer(pipe, _ => reply);
            await Assert.ThrowsAsync<InvalidOperationException>(() => DesignControl.PictureAsync(Path.Combine(_dir, "design"), null, TimeSpan.FromSeconds(5), pipe));
            await slicer;
        }
    }

    [Fact]
    public void Only_commands_that_change_the_part_bring_a_picture()
    {
        Assert.All(new[] { "extrude", "fillet", "hole", "new_design" }, m => Assert.True(DesignControl.Changes(m)));
        Assert.All(new[] { "describe_scene", "measure", "mass_properties", "query_topology" }, m => Assert.False(DesignControl.Changes(m)));
        var names = ClaudeTools.List().Select(t => t!["name"]!.ToString()).ToList();
        Assert.Contains("measure_photo", names);
        Assert.All(new[] { "design", "design_picture", "photo_zoom", "measure_photo" }, n => { Assert.Contains(n, names); Assert.True(ClaudeTools.ShowsPicture(n)); });
        Assert.False(ClaudeTools.ShowsPicture("print_file"));
    }
}
