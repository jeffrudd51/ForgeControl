using System.IO;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The color card: a photo made from known filaments must give those filaments back.</summary>
[Collection("color card")]   // the kept colors are one file
public class ColorCardTests
{
    // Per mm, red green blue. On white: in and out again, ending at the filament's own color.
    static readonly double[][] TrueLog = [[-6.5, -1.6, -0.5], [-1.2, -7.5, -2.8], [-0.2, -0.7, -9]];
    static readonly double[][] TrueEnd = [[0.02, 0.45, 0.72], [0.70, 0.08, 0.38], [0.95, 0.80, 0.06]];
    static readonly double[][] LitLog = [[-3.4, -0.8, -0.3], [-0.6, -3.9, -1.5], [-0.1, -0.4, -4.4]];
    const double LitWhite = 0.9;
    // As a real card measured: a magenta that hides the cyan under it, so the frame isn't blue any more.
    static readonly double[][] StrongLog = [[-15.4, -8.4, -5.0], [-4.0, -11.3, -8.1], [-6.1, -5.0, -30]];
    static readonly double[][] StrongEnd = [[0.08, 0.66, 0.81], [0.95, 0.32, 0.52], [1.00, 0.91, 0.47]];

    static double[] Patch(ColorCard.Cell cell, bool lit, bool strong = false) => [.. Enumerable.Range(0, 3).Select(c =>
    {
        if (cell.White > 0) return lit ? Math.Exp(-cell.White / LitWhite / 2.2) : 1;
        var v = 1.0;
        for (var k = 0; k < 3; k++)
        {
            var mm = cell.Of(k) * ColorCard.Layer;
            var end = lit ? 0 : (strong ? StrongEnd : TrueEnd)[k][c];
            if (mm > 0) v = end + (v - end) * Math.Exp((lit ? LitLog : strong ? StrongLog : TrueLog)[k][c] * mm);
        }
        return v;
    })];

    /// <summary>What is on the card at a spot, taken from the parts that print, against the white.</summary>
    internal static Func<double, double, double[]> CardFrom(bool lit, bool strong = false)
    {
        var parts = ColorCard.Make();
        // The boxes of each color, back from their triangles: 12 to a box.
        var boxes = parts.SelectMany(p => p.Mesh.Faces.Chunk(12).Select(b => (p.Filament, X0: b.Min(f => f.Min(v => v.X)), X1: b.Max(f => f.Max(v => v.X)),
            Y0: b.Min(f => f.Min(v => v.Y)), Y1: b.Max(f => f.Max(v => v.Y)), Z: b.Max(f => f.Max(v => v.Z)) - b.Min(f => f.Min(v => v.Z))))).Skip(1).ToList();
        return (x, y) =>
        {
            double px = x - ColorCard.Wide / 2, py = ColorCard.High / 2 - y;
            var n = new int[4];
            var white = 0.0;
            foreach (var b in boxes)
                if (px >= b.X0 && px < b.X1 && py >= b.Y0 && py < b.Y1)
                    if (b.Filament == 1) white = b.Z; else n[b.Filament - 1] = (int)Math.Round(b.Z / ColorCard.Layer);
            return Patch(new(n[1], n[2], n[3], white), lit, strong);
        };
    }

    /// <summary>A photo of the card: turned, seen at a slant, in warm light that falls off to one side, with grain.</summary>
    static string Photo(string dir, bool lit, double degrees, double slant = 0.0006, double bright = 0.75, double size = 6.2, bool strong = false)
    {
        const int w = 1200, h = 1000;
        var card = CardFrom(lit, strong);
        var px = new byte[w * h * 4];
        var (cos, sin) = (Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));
        double[] warm = [1, 0.93, 0.80];
        Parallel.For(0, h, r =>
        {
            var grain = new Random(r);
            for (var c = 0; c < w; c++)
            {
                double u = c - w / 2.0, v = r - h / 2.0, d = (1 + slant * u) * size;
                double x = (u * cos + v * sin) / d + ColorCard.Wide / 2, y = (-u * sin + v * cos) / d + ColorCard.High / 2;
                var on = x >= 0 && y >= 0 && x < ColorCard.Wide && y < ColorCard.High;
                var see = on ? card(x, y) : [0.96, 0.96, 0.96];
                var light = bright * (1 - 0.25 * c / w - 0.1 * r / h);
                for (var k = 0; k < 3; k++)
                {
                    var lin = Math.Pow(see[k], 2.2) * light * warm[k];
                    var s = lin <= 0.0031308 ? lin * 12.92 : 1.055 * Math.Pow(lin, 1 / 2.4) - 0.055;
                    px[(r * w + c) * 4 + 2 - k] = (byte)Math.Clamp(Math.Round(s * 255 + (grain.NextDouble() - 0.5) * 8), 0, 255);
                }
                px[(r * w + c) * 4 + 3] = 255;
            }
        });
        var file = Path.Combine(dir, $"card-{lit}-{degrees}-{bright}-{size}.png");
        File.WriteAllBytes(file, Lithophane.Png(new Lithophane.Picture(px, w, h), 1200));
        return file;
    }

    static string Dir() => Directory.CreateTempSubdirectory("color-card").FullName;

    [Theory]
    [InlineData(false, 0)]
    [InlineData(false, 37)]
    [InlineData(false, 95)]
    [InlineData(false, 180)]
    [InlineData(true, -80)]
    [InlineData(true, 8)]
    public void A_photo_gives_the_filaments_back_whichever_way_the_card_lies(bool lit, double degrees)
    {
        var dir = Dir();
        try
        {
            var r = ColorCard.Read(Photo(dir, lit, degrees), lit);
            Assert.True(r.Off < 0.02, $"off by {r.Off:0.000}");
            for (var i = 0; i < ColorCard.Cells.Count; i++)
            {
                var want = Patch(ColorCard.Cells[i], lit);
                for (var c = 0; c < 3; c++) Assert.True(Math.Abs(r.Seen[i].Worked[c] - want[c]) < 0.045, $"patch {i}, channel {c}: {r.Seen[i].Worked[c]:0.00}, was {want[c]:0.00}");
            }
            if (lit) Assert.InRange(r.WhiteLit, LitWhite * 0.88, LitWhite * 1.12);
            // Every patch shows in the picture of what was found.
            Assert.Equal([0x89, 0x50, 0x4E, 0x47], ColorCard.Picture(r).Take(4));
        }
        finally { if (Environment.GetEnvironmentVariable("CARD_KEEP") is { Length: > 0 } keep) foreach (var f in Directory.GetFiles(dir)) File.Copy(f, Path.Combine(keep, Path.GetFileName(f)), true); Directory.Delete(dir, true); }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(180)]
    [InlineData(-52)]
    public void A_card_whose_magenta_hides_the_cyan_is_found_too(double degrees)
    {
        var dir = Dir();
        try
        {
            var r = ColorCard.Read(Photo(dir, false, degrees, strong: true), false);
            Assert.True(r.Off < 0.03, $"off by {r.Off:0.000}");
            for (var i = 0; i < ColorCard.Cells.Count; i++)
            {
                var want = Patch(ColorCard.Cells[i], false, true);
                for (var c = 0; c < 3; c++) Assert.True(Math.Abs(r.Seen[i].Worked[c] - want[c]) < 0.06, $"patch {i}, channel {c}: {r.Seen[i].Worked[c]:0.00}, was {want[c]:0.00}");
            }
        }
        finally { Directory.Delete(dir, true); }
    }

    /// <summary>CARD_READ=folder: reads the photos of a real card in it and saves what was found beside them.</summary>
    [Fact]
    public void Read_real_photos()
    {
        if (Environment.GetEnvironmentVariable("CARD_READ") is not { Length: > 0 } folder) return;
        var said = new List<string>();
        foreach (var f in Directory.GetFiles(folder, "card-*.jpg"))
            try
            {
                var r = ColorCard.Read(f, false);
                File.WriteAllBytes(Path.ChangeExtension(f, ".found.png"), ColorCard.Picture(r));
                string All(double[][] v) => string.Join(" | ", v.Select(x => string.Join(" ", x.Select(n => n.ToString("0.00")))));
                said.Add($"{Path.GetFileName(f)}: off {r.Off:0.000}\n  log {All(r.Log)}\n  end {All(r.Floor)}\n" + string.Join("\n", ColorCard.Cells.Select((c, i) => $"   {c.C} {c.M} {c.Y} {c.White}: {All([r.Seen[i].Photo, r.Seen[i].Worked])}")));
            }
            catch (Exception e) { said.Add($"{Path.GetFileName(f)}: {e.Message}"); }
        File.WriteAllLines(Path.Combine(folder, "found.txt"), said);
    }

    [Fact]
    public void A_photo_that_cant_be_used_says_what_to_do()
    {
        var dir = Dir();
        try
        {
            string Says(string file, bool lit) => Assert.ThrowsAny<InvalidOperationException>(() => ColorCard.Read(file, lit)).Message;
            Assert.Contains("too bright", Says(Photo(dir, false, 3, bright: 1.9), false));
            Assert.Contains("too dark", Says(Photo(dir, false, 3, bright: 0.05), false));
            Assert.Contains("isn't lit from behind", Says(Photo(dir, false, 3), true));
            Assert.Contains("whole card in it", Says(Photo(dir, false, 37, size: 9), false));
            var plain = Path.Combine(dir, "plain.png");
            File.WriteAllBytes(plain, Lithophane.Png(new Lithophane.Picture([.. Enumerable.Repeat((byte)200, 400 * 300 * 4)], 400, 300)));
            Assert.Contains("frame wasn't found", Says(plain, false));
        }
        finally { if (Environment.GetEnvironmentVariable("CARD_KEEP") is { Length: > 0 } keep) foreach (var f in Directory.GetFiles(dir)) File.Copy(f, Path.Combine(keep, Path.GetFileName(f)), true); Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_card_is_solid_and_its_colors_are_whole_layers()
    {
        var parts = ColorCard.Make();
        Assert.Equal([1, 2, 3, 4], parts.Select(p => p.Filament));
        var top = Stack.Z(9, ColorCard.Layer, Stack.FirstLayer);
        foreach (var p in parts.Skip(1))
        foreach (var z in p.Mesh.Faces.SelectMany(f => f.Select(v => (double)v.Z)).Distinct())
        {
            var n = (z - top) / ColorCard.Layer;
            Assert.True(z > top - 1e-4 && Math.Abs(n - Math.Round(n)) < 1e-3, $"{p.Name} at {z}");
        }
    }

    [Fact]
    public void Measured_filaments_are_kept_by_preset_and_color_and_each_photo_keeps_the_others_values()
    {
        var dir = Dir();
        var was = FilamentColors.FilePath;
        try
        {
            FilamentColors.FilePath = Path.Combine(dir, "colors.json");
            Color cyan = Color.FromRgb(0, 163, 224), white = Colors.White;
            (string, Color)[] four = [("Brand PLA", white), ("Brand PLA", cyan), ("Brand PLA", Color.FromRgb(197, 46, 121)), ("Brand PLA", Color.FromRgb(255, 241, 63))];
            Assert.Null(FilamentColors.For("Brand PLA", cyan));
            FilamentColors.Keep(four, new(TrueLog, TrueEnd, 0, 0, []), false);
            FilamentColors.Keep(four, new(LitLog, TrueEnd, LitWhite, 0, []), true);
            FilamentColors.FilePath = FilamentColors.FilePath;   // read again from the file
            var c = FilamentColors.For("brand pla", Color.FromRgb(3, 160, 226))!;
            Assert.Equal(TrueLog[0], c.OnWhite!);
            Assert.Equal(TrueEnd[0], c.End!);
            Assert.Equal(LitLog[0], c.Lit!);
            Assert.Equal(LitWhite, FilamentColors.For("Brand PLA", white)!.WhiteLit);
            Assert.Null(FilamentColors.For("Other PLA", cyan));
            Assert.Null(FilamentColors.For("Brand PLA", Colors.Red));
        }
        finally { FilamentColors.FilePath = was; Directory.Delete(dir, true); }
    }

    /// <summary>A soft picture of skin, sky, leaves and grays, whose print is then looked at with the true filaments.</summary>
    [Fact]
    public void A_color_photo_comes_out_nearer_with_measured_filaments()
    {
        var dir = Dir();
        try
        {
            const int w = 240, h = 160;
            byte[][] shades = [[214, 170, 140], [120, 160, 205], [96, 130, 70], [128, 128, 128], [190, 70, 60], [230, 200, 120], [90, 70, 60], [200, 200, 205]];
            var px = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var s = shades[y / 80 * 4 + x / 60];
                for (var c = 0; c < 3; c++) px[(y * w + x) * 4 + 2 - c] = s[c];
                px[(y * w + x) * 4 + 3] = 255;
            }
            var file = Path.Combine(dir, "photo.png");
            File.WriteAllBytes(file, Lithophane.Png(new Lithophane.Picture(px, w, h)));
            Color[] spools = [Color.FromRgb(0, 163, 224), Color.FromRgb(197, 46, 121), Color.FromRgb(255, 241, 63)];
            ColorPhoto.Spec Spec(bool known) => new(120, 0, 0.08, 0.48, [.. spools.Select((s, k) => new FilamentPainting.Filament(s, 1.2, known ? new(TrueLog[k], TrueEnd[k]) : null))],
                new(Colors.White, 1), false, 0.8, 0.8, false);
            double Off(ColorPhoto.Plan plan)
            {
                // How each shade's middle really looks, on average: the eye blends the dots.
                var all = new List<double>();
                for (var s = 0; s < shades.Length; s++)
                {
                    var sum = new double[3];
                    var n = 0;
                    for (var r = (int)(plan.Rows * (s / 4 * 0.5 + 0.1)); r < plan.Rows * (s / 4 * 0.5 + 0.4); r++)
                    for (var c = (int)(plan.Cols * (s % 4 * 0.25 + 0.05)); c < plan.Cols * (s % 4 * 0.25 + 0.2); c++, n++)
                    {
                        var v = Patch(new(plan.ColorLayers[0][r, c], plan.ColorLayers[1][r, c], plan.ColorLayers[2][r, c]), false);
                        for (var k = 0; k < 3; k++) sum[k] += v[k];
                    }
                    all.Add(Math.Sqrt(Enumerable.Range(0, 3).Sum(k => Math.Pow(sum[k] / n - shades[s][k] / 255.0, 2))));
                }
                return all.Average();
            }
            double guessed = Off(ColorPhoto.Work(file, Spec(false))), measured = Off(ColorPhoto.Work(file, Spec(true)));
            Assert.True(measured < 0.1 && measured < guessed * 0.4, $"measured {measured:0.000}, guessed {guessed:0.000}");
        }
        finally { if (Environment.GetEnvironmentVariable("CARD_KEEP") is { Length: > 0 } keep) foreach (var f in Directory.GetFiles(dir)) File.Copy(f, Path.Combine(keep, Path.GetFileName(f)), true); Directory.Delete(dir, true); }
    }
}
