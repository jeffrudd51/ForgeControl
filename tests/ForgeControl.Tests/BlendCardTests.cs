using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class BlendCardTests
{
    // Light each filament gives back, and one that is stronger in a blend than its share.
    static readonly double[][] Solid = [[1, 1, 1], [0.05, 0.28, 0.72], [0.78, 0.14, 0.25], [0.98, 0.90, 0.20]];
    static readonly double[] Pull = [0, 1.4, 1.2, 0.9];

    static double[] True(int a, int b, double share) => [.. Enumerable.Range(0, 3).Select(c =>
    {
        double wa = share * Pull[a] + (a == 0 ? share : 0), wb = (1 - share) * Pull[b] + (b == 0 ? 1 - share : 0);
        return a == b ? Solid[a][c] : Math.Exp((wa * Math.Log(Solid[a][c]) + wb * Math.Log(Solid[b][c])) / (wa + wb));
    })];

    /// <summary>What a side of the strip shows at a spot, taken from the parts that print. <paramref name="lean"/>: cyan sticks out on the front and hides on the back.</summary>
    static Func<double, double, double[]> From(bool front, double lean)
    {
        var boxes = BlendCard.Make().SelectMany(p => p.Mesh.Faces.Chunk(12).Select(b => (F: p.Filament - 1, X0: b.Min(f => f.Min(v => v.X)), X1: b.Max(f => f.Max(v => v.X)),
            Z0: b.Min(f => f.Min(v => v.Z)), Z1: b.Max(f => f.Max(v => v.Z))))).ToList();
        var cache = new Dictionary<int, double[]>();
        return (x, y) =>
        {
            var px = (front ? x : BlendCard.Wide - x) - BlendCard.Wide / 2;
            var z = BlendCard.High - y;
            var key = (int)(px * 10 + 5000) * 1000 + (int)(z * 10);
            if (cache.TryGetValue(key, out var got)) return got;
            // The eye sees the turns of thin layers as one: the shares within 0.36 mm.
            var share = new double[4];
            var here = boxes.Where(b => px >= b.X0 && px < b.X1).ToList();
            var thin = here.Any(b => b.Z1 - b.Z0 < 0.05 && z >= b.Z0 - 0.02 && z < b.Z1 + 0.02);
            foreach (var b in here)
                share[b.F] += thin ? b.Z1 - b.Z0 < 0.05 ? b.Z1 - b.Z0 : 0 : z >= b.Z0 && z < b.Z1 ? 1 : 0;
            var on = Enumerable.Range(0, 4).Where(f => share[f] > 0).ToList();
            var v = on.Count == 0 ? Solid[0] : on.Count == 1 ? Solid[on[0]]
                : True(on[0], on[1], Math.Clamp(share[on[0]] / share.Sum() + (on[0] == 1 ? 1 : on[1] == 1 ? -1 : 0) * (front ? lean : -lean), 0, 1));
            return cache[key] = v;
        };
    }

    static string Photo(string dir, bool front, double degrees, double lean = 0, double bright = 0.75, double wall = 0)
    {
        const int w = 2000, h = 1500;
        var see = From(front, lean);
        var px = new byte[w * h * 4];
        var (cos, sin) = (Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));
        double[] warm = [1, 0.93, 0.80];
        var grain = new Random(5);
        for (var r = 0; r < h; r++)
        for (var c = 0; c < w; c++)
        {
            double u = c - w / 2.0, v = r - h / 2.0, d = (1 + 0.00008 * u) * (Math.Abs(cos) > 0.75 ? 14 : 11);
            double x = (u * cos + v * sin) / d + BlendCard.Wide / 2, y = (-u * sin + v * cos) / d + BlendCard.High / 2;
            var on = x >= 0 && y >= 0 && x < BlendCard.Wide && y < BlendCard.High ? see(x, y)
                : x >= 0 && x < BlendCard.Wide && y >= 0 && y < BlendCard.High + wall ? Solid[1] : [0.96, 0.96, 0.96];
            var light = bright * (1 - 0.25 * c / w - 0.1 * r / h);
            for (var k = 0; k < 3; k++)
            {
                var lin = on[k] * light * warm[k];
                var s = lin <= 0.0031308 ? lin * 12.92 : 1.055 * Math.Pow(lin, 1 / 2.4) - 0.055;
                px[(r * w + c) * 4 + 2 - k] = (byte)Math.Clamp(Math.Round(s * 255 + (grain.NextDouble() - 0.5) * 6), 0, 255);
            }
            px[(r * w + c) * 4 + 3] = 255;
        }
        var file = Path.Combine(dir, $"blend-{front}-{degrees}-{lean}-{bright}-{wall}.png");
        File.WriteAllBytes(file, Lithophane.Png(new Lithophane.Picture(px, w, h), w));
        return file;
    }

    static string Dir() => Directory.CreateTempSubdirectory("blend-card").FullName;

    static double Root(double v) => Math.Pow(v, 1 / 2.2);

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    [InlineData(-9)]
    [InlineData(90)]
    [InlineData(-141)]
    [InlineData(180)]
    [InlineData(38)]
    public void Both_sides_are_told_apart_and_give_the_colors_back(double degrees)
    {
        var dir = Dir();
        try
        {
            var front = BlendCard.Read(Photo(dir, true, degrees));
            var back = BlendCard.Read(Photo(dir, false, degrees + 3));
            Assert.True(front.Front);
            Assert.False(back.Front);
            var r = BlendCard.Work([front, back]);
            for (var f = 1; f < 4; f++)
            for (var c = 0; c < 3; c++) Assert.InRange(Root(r.Solid[f][c]) - Root(Solid[f][c]), -0.03, 0.03);
            foreach (var cell in BlendCard.Cells.Where(k => k.A != k.B))
            {
                var share = new double[4];
                (share[cell.A], share[cell.B]) = (cell.Thirds, 3 - cell.Thirds);
                var (got, want) = (BlendCard.Blend(r, share), True(cell.A, cell.B, cell.Thirds / 3.0));
                for (var c = 0; c < 3; c++) Assert.InRange(Root(got[c]) - Root(want[c]), -0.03, 0.03);
            }
            // A share that wasn't on the strip.
            var half = BlendCard.Blend(r, 0, 1, 0, 1);
            for (var c = 0; c < 3; c++) Assert.InRange(Root(half[c]) - Root(True(1, 3, 0.5)[c]), -0.03, 0.03);
            Assert.InRange(r.Apart!.Value, 0, BlendCard.TooFarApart / 2);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void Toolheads_out_of_line_show_as_blends_that_differ_between_the_sides()
    {
        var dir = Dir();
        try
        {
            var r = BlendCard.Work([BlendCard.Read(Photo(dir, true, 0, 0.2)), BlendCard.Read(Photo(dir, false, 0, 0.2))]);
            Assert.True(r.Apart > BlendCard.TooFarApart, $"{r.Apart:0.000}");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData(0.8)]
    [InlineData(1.6)]
    public void The_side_wall_in_the_photo_doesnt_change_the_colors(double wall)
    {
        var dir = Dir();
        try
        {
            var side = BlendCard.Read(Photo(dir, true, 0.5, wall: wall));
            for (var i = 0; i < BlendCard.Cells.Count; i++)
            {
                var (a, b, thirds) = BlendCard.Cells[i];
                for (var c = 0; c < 3; c++) Assert.InRange(Root(side.Light[i][c]) - Root(True(a, b, thirds / 3.0)[c]), -0.03, 0.03);
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void One_side_is_enough_to_start_with()
    {
        var dir = Dir();
        try { Assert.Null(BlendCard.Work([BlendCard.Read(Photo(dir, false, 2))]).Apart); }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_photo_without_the_strip_or_washed_out_says_so()
    {
        var dir = Dir();
        try
        {
            Assert.Contains("too bright", Assert.Throws<InvalidOperationException>(() => BlendCard.Read(Photo(dir, true, 0, 0, 1.6))).Message);
            var px = new byte[800 * 600 * 4];
            Array.Fill(px, (byte)230);
            var blank = Path.Combine(dir, "blank.png");
            File.WriteAllBytes(blank, Lithophane.Png(new Lithophane.Picture(px, 800, 600), 800));
            Assert.Contains("wasn't found", Assert.Throws<ColorCard.UnseenException>(() => BlendCard.Read(blank)).Message);
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>CARD_READ=folder: reads the photos of a real strip in it (strip-*.jpg) and saves what was found beside them.</summary>
    [Fact]
    public void Read_real_photos()
    {
        if (Environment.GetEnvironmentVariable("CARD_READ") is not { Length: > 0 } folder) return;
        var said = new List<string>();
        var sides = new List<BlendCard.Side>();
        string Row(double[] v) => string.Join(" ", v.Select(n => ((int)Math.Round(255 * Root(n))).ToString().PadLeft(3)));
        foreach (var f in Directory.GetFiles(folder, "strip-*.jpg").Order())
            try
            {
                sides.Add(BlendCard.Read(f));
                said.Add($"{Path.GetFileName(f)}: {(sides[^1].Front ? "front" : "back")}");
            }
            catch (Exception e) { said.Add($"{Path.GetFileName(f)}: {e.Message}"); }
        if (sides.Count > 0)
        {
            var r = BlendCard.Work(sides);
            File.WriteAllBytes(Path.Combine(folder, "found.png"), BlendCard.Picture(r));
            said.Add($"apart {r.Apart:0.000}");
            said.AddRange(BlendCard.Cells.Select((c, i) => $"{c.A}{c.B} {c.Thirds}: {string.Join("  |  ", sides.Select(s => Row(s.Light[i])))}"));
        }
        File.WriteAllLines(Path.Combine(folder, "strips.txt"), said);
    }

    [Fact]
    public void Every_layer_of_the_strip_is_filled_once()
    {
        var boxes = BlendCard.Make().SelectMany(p => p.Mesh.Faces.Chunk(12).Select(b => (X: b.Max(f => f.Max(v => v.X)) - b.Min(f => f.Min(v => v.X)), Z: b.Max(f => f.Max(v => v.Z)) - b.Min(f => f.Min(v => v.Z)))));
        Assert.Equal(BlendCard.Wide * BlendCard.High, boxes.Sum(b => b.X * b.Z), 3);
    }
}

[Collection("color card")]
public class SharedFilamentColorsTests
{
    static readonly (string Preset, Color Color)[] Four =
        [("W", Colors.White), ("C", Color.FromRgb(0, 160, 224)), ("M", Color.FromRgb(197, 46, 121)), ("Y", Color.FromRgb(255, 241, 63))];

    static BlendCard.Reading Reading(double cyan) => new([[1, 1, 1], [cyan, 0.28, 0.72], [0.78, 0.14, 0.25], [0.98, 0.9, 0.2]],
        [new(1, 3, [0.1, 0.2, 0.3], [0, 0, 0.5])], null, []);

    [Fact]
    public void The_slicer_gets_the_measured_blends_and_another_pc_gets_them_too()
    {
        var was = FilamentColors.FilePath;
        string a = Directory.CreateTempSubdirectory("colors-a").FullName, b = Directory.CreateTempSubdirectory("colors-b").FullName;
        try
        {
            FilamentColors.FilePath = Path.Combine(a, "filament-colors.json");
            FilamentColors.Keep(Four, new ColorCard.Reading([[-1, -2, -3], [-4, -5, -6], [-7, -8, -9]], [[0, 0, 0], [0, 0, 0], [0, 0, 0]], 0, 0, []), false);
            FilamentColors.Keep(Four, Reading(0.05));
            var said = JsonNode.Parse(File.ReadAllText(Path.Combine(a, "forge-blends.json")))!;
            var pair = said["pairs"]!.AsArray().Single()!;
            Assert.Equal("#00A0E0", (string?)said["filaments"]![(int)pair["a"]!]!["color"]);
            Assert.Equal("#FFF13F", (string?)said["filaments"]![(int)pair["b"]!]!["color"]);
            Assert.Equal(4, said["filaments"]!.AsArray().Count);
            var mine = FilamentColors.Share();

            // Another PC, with an older blend card of its own and light from behind.
            FilamentColors.FilePath = Path.Combine(b, "filament-colors.json");
            var old = DateTime.UtcNow.AddDays(-3);
            FilamentColors.Merge(new([new("C", "#FF00A0E0", new(Lit: [-1, -1, -1], Solid: [0.5, 0.5, 0.5]), old)], []));
            FilamentColors.Merge(mine);
            var cyan = FilamentColors.For("C", Four[1].Color)!;
            Assert.Equal(0.05, cyan.Solid![0]);
            Assert.Equal(-1, cyan.Lit![0]);
            Assert.Equal(-2, cyan.OnWhite![1]);
            Assert.Single(FilamentColors.Share().Blends);
            Assert.True(File.Exists(Path.Combine(b, "forge-blends.json")));

            // The older one doesn't come back over the newer.
            FilamentColors.Merge(new([new("C", "#FF00A0E0", new(Solid: [0.5, 0.5, 0.5]), old)], []));
            Assert.Equal(0.05, FilamentColors.For("C", Four[1].Color)!.Solid![0]);
        }
        finally
        {
            FilamentColors.FilePath = was;
            Directory.Delete(a, true);
            Directory.Delete(b, true);
        }
    }
}
