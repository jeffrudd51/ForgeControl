using System.IO;
using System.Text;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Gridfinity, drawer trays, QR signs and city maps: closed shapes, the right sizes, a code that reads.</summary>
public class NewMakersTests
{
    internal static (double X0, double X1, double Y0, double Y1, double Z0, double Z1) Box(Mesh m)
    {
        var v = m.Faces.SelectMany(t => t).ToList();
        return (v.Min(p => p.X), v.Max(p => p.X), v.Min(p => p.Y), v.Max(p => p.Y), v.Min(p => p.Z), v.Max(p => p.Z));
    }

    /// <summary>Every edge is walked once each way: no holes in the skin, and no face turned inside out.</summary>
    internal static void Closed(Mesh m)
    {
        var edges = new Dictionary<((float, float, float), (float, float, float)), int>();
        foreach (var t in m.Faces)
            for (var i = 0; i < 3; i++)
            {
                var (a, b) = (t[i], t[(i + 1) % 3]);
                if (a == b) continue;
                edges[(a, b)] = edges.GetValueOrDefault((a, b)) + 1;
            }
        var open = edges.Where(e => e.Value != edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1))).Take(3).ToList();
        Assert.True(open.Count == 0, $"open edges: {string.Join("; ", open.Select(o => o.Key))}");
        Assert.True(Volume(m) > 0);
    }

    static double Volume(Mesh m) => m.Faces.Sum(t =>
        (double)t[0].X * ((double)t[1].Y * t[2].Z - (double)t[1].Z * t[2].Y) - (double)t[0].Y * ((double)t[1].X * t[2].Z - (double)t[1].Z * t[2].X)
        + (double)t[0].Z * ((double)t[1].X * t[2].Y - (double)t[1].Y * t[2].X)) / 6;

    // ---- shapes -------------------------------------------------------------------------------------

    [Fact]
    public void Any_flat_shape_is_filled_exactly()
    {
        // An L with two square holes, one of them in each arm.
        var outline = new List<(double X, double Y)> { (0, 0), (30, 0), (30, 10), (10, 10), (10, 30), (0, 30) };
        var holes = new List<List<(double X, double Y)>> { new() { (3, 20), (6, 20), (6, 24), (3, 24) }, new() { (18, 3), (24, 3), (24, 6), (18, 6) } };
        var m = new Mesh().Upright(outline, holes, 1, 3);
        Closed(m);
        Assert.Equal((500 - 12 - 18) * 2, Volume(m), 3);
        // The other way round gives the same.
        outline.Reverse();
        holes[0].Reverse();
        Assert.Equal((500 - 12 - 18) * 2, Volume(new Mesh().Upright(outline, holes, 1, 3)), 3);
    }

    [Fact]
    public void A_shape_with_many_holes_is_filled_exactly()
    {
        var random = new Random(5);
        var holes = new List<List<(double X, double Y)>>();
        double gone = 0;
        for (var i = 0; i < 20; i++)
            for (var j = 0; j < 20; j++)
            {
                var hole = Solids.Circle(i * 5 + 2.5 + random.NextDouble(), j * 5 + 2.5 + random.NextDouble(), 0.5 + random.NextDouble(), 3 + random.Next(9));
                holes.Add(hole);
                gone += Solids.Area(hole);
            }
        var m = new Mesh().Upright(new List<(double, double)> { (0, 0), (110, 0), (110, 110), (0, 110) }, holes, 0, 1);
        Closed(m);
        Assert.Equal(110 * 110 - gone, Volume(m), 1);
    }

    // ---- organizers ---------------------------------------------------------------------------------

    [Theory]
    [InlineData(1, 1, false)]
    [InlineData(3, 2, true)]
    public void A_bin_has_gridfinitys_sizes(int wide, int deep, bool magnets)
    {
        var m = Organizers.Bin(new(wide, deep, 6, Magnets: magnets)).Single().Mesh;
        Closed(m);
        var b = Box(m);
        Assert.Equal(wide * 42 - 0.5, b.X1 - b.X0, 2);
        Assert.Equal(deep * 42 - 0.5, b.Y1 - b.Y0, 2);
        Assert.Equal(0, b.Z0, 3);
        Assert.Equal(6 * 7 + 4.15, b.Z1, 2);   // six steps and the rim for the bin above
        // The foot that goes into the baseplate: 35.6 mm at the bottom.
        var bottom = m.Faces.SelectMany(t => t).Where(v => v.Z == 0 && v.X < 42).ToList();
        Assert.Equal(35.6, bottom.Max(v => v.X) - bottom.Min(v => v.X), 2);
    }

    [Fact]
    public void A_bin_stands_in_a_baseplate_and_in_another_bin_with_play()
    {
        // Half widths at a height, from the middle of a square: the foot must be smaller than the hole all the way up.
        static double Foot(double z) => 20.75 - (z < 0.8 ? 2.95 - z : z < 2.6 ? 2.15 : 2.15 - (z - 2.6));
        var plate = Organizers.Baseplate(1, 1).Single().Mesh;
        Closed(plate);
        var hole = Profile(plate);
        var bin = Organizers.Bin(new(1, 1, 3)).Single().Mesh;
        Assert.All(new[] { 0.0, 0.8, 2.6, 4.75 }, z => Assert.Contains(bin.Faces.SelectMany(t => t), v => Math.Abs(v.Z - z) < 1e-4 && Math.Abs(v.X - (20.75 + Foot(z))) < 1e-3));
        foreach (var (z, half) in hole) Assert.InRange(half - Foot(Math.Min(z, 4.75)), 0.1, 0.6);

        // The inside of the plate's opening on the middle line, where the side is straight.
        static List<(double Z, double Half)> Profile(Mesh m) => m.Faces.SelectMany(t => t).Where(v => v.X is > 22 and < 41.99f && v.Y > 21)
            .GroupBy(v => Math.Round(v.Z, 3)).Select(g => (g.Key, g.Max(v => (double)v.X) - 21)).Where(x => x.Item2 < 20.9).ToList();
    }

    [Fact]
    public void Dividers_a_shelf_and_a_curve_stay_inside_the_bin()
    {
        var plain = Box(Organizers.Bin(new(2, 2, 5)).Single().Mesh);
        var m = Organizers.Bin(new(2, 2, 5, 3, 2, true, true)).Single().Mesh;
        Closed(m);
        Assert.Equal(plain, Box(m));
        Assert.Throws<InvalidOperationException>(() => Organizers.Bin(new(7, 1, 3)));
        Assert.Throws<InvalidOperationException>(() => Organizers.Baseplate(0, 1));
    }

    [Fact]
    public void Baseplate_squares_join_into_one_plate()
    {
        var b = Box(Organizers.Baseplate(3, 2).Single().Mesh);
        Assert.Equal((126, 84), (Math.Round(b.X1 - b.X0, 2), Math.Round(b.Y1 - b.Y0, 2)));
        Assert.Equal(4.4, b.Z1, 2);
    }

    [Fact]
    public void A_big_drawer_is_filled_with_equal_trays_that_fit_the_bed()
    {
        var small = Organizers.Plan(200, 150);
        Assert.Equal(1, small.Count);
        Assert.Contains("One tray", small.Text);

        var big = Organizers.Plan(600, 400);
        Assert.Equal((3, 2), (big.Across, big.Back));
        Assert.True(big.TrayWide <= 240 && big.TrayDeep <= 240);
        Assert.InRange(600 - big.Across * big.TrayWide, 0.5, 3);   // fills it, and still lifts out
        Assert.Contains("6 times", big.Text);

        var m = Organizers.Tray(big, 50, 3, 2).Single().Mesh;
        Closed(m);
        var b = Box(m);
        Assert.Equal(big.TrayWide, b.X1 - b.X0, 2);
        Assert.Equal(50, b.Z1, 2);
        Assert.Throws<InvalidOperationException>(() => Organizers.Tray(Organizers.Plan(60, 60), 30, 9, 1));
    }

    // ---- QR codes -----------------------------------------------------------------------------------

    [Fact]
    public void The_codes_own_checks_match_the_standards_examples()
    {
        // ISO/IEC 18004's worked example: the correction bytes of "01234567" in a 1-M code.
        var data = Convert.FromHexString("10200C566180EC11EC11EC11EC11EC11");
        Assert.Equal("A524D4C1ED36C7872C55", Convert.ToHexString(QrCode.Correction(data, 10)));
        // And its format and version examples: M with mask 5, and version 7.
        Assert.Equal("100000011001110", Convert.ToString(QrCode.FormatBits(5), 2).PadLeft(15, '0'));
        Assert.Equal("000111110010010100", Convert.ToString(QrCode.VersionBits(7), 2).PadLeft(18, '0'));
        // How many bytes each size holds, from its table: versions 1, 2, 7, 14 and 20.
        Assert.Equal(new[] { 26, 44, 196, 581, 1085 }, new[] { 1, 2, 7, 14, 20 }.Select(QrCode.AllBytes));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(14)]
    [InlineData(60)]
    [InlineData(150)]
    [InlineData(300)]
    [InlineData(660)]
    public void A_code_reads_back_as_the_text_it_was_made_from(int length)
    {
        var text = string.Concat(Enumerable.Range(0, length).Select(i => (char)('!' + i * 7 % 90)));
        Assert.Equal(text, Read(QrCode.Make(text)));
    }

    [Fact]
    public void Accents_and_wifi_names_survive()
    {
        Assert.Equal("Café ☕ 東京", Read(QrCode.Make("Café ☕ 東京")));
        Assert.Equal(@"WIFI:T:WPA;S:My\;Net;P:a\:b\\c\""d;;", QrCode.WiFi("My;Net ", "a:b\\c\"d"));
        Assert.Equal("WIFI:T:nopass;S:Guest;;", QrCode.WiFi("Guest", ""));
        Assert.Throws<InvalidOperationException>(() => QrCode.Make(""));
        Assert.Throws<InvalidOperationException>(() => QrCode.Make(new string('x', 900)));
    }

    /// <summary>
    /// Reads a code the way a phone does, from the squares alone: the corner squares, the format, the mask, the bytes in
    /// their order, and the correction bytes, which must leave nothing over.
    /// </summary>
    static string Read(bool[,] m)
    {
        int n = m.GetLength(0), version = (n - 17) / 4;
        foreach (var (r, c) in new[] { (0, 0), (0, n - 7), (n - 7, 0) })
            for (var y = 0; y < 7; y++)
                for (var x = 0; x < 7; x++)
                    Assert.Equal(x is 0 or 6 || y is 0 or 6 || x is >= 2 and <= 4 && y is >= 2 and <= 4, m[r + y, c + x]);
        Assert.True(m[n - 8, 8]);

        // The format, read along row 8 and column 8 from the corner, first bit first.
        var format = "";
        foreach (var c in new[] { 0, 1, 2, 3, 4, 5, 7, 8 }) format += m[8, c] ? '1' : '0';
        foreach (var r in new[] { 7, 5, 4, 3, 2, 1, 0 }) format += m[r, 8] ? '1' : '0';
        // The standard's own table for correction M.
        var mask = Array.IndexOf(new[] { "101010000010010", "101000100100101", "101111001111100", "101101101001011", "100010111111001", "100000011001110", "100111110010111", "100101010100000" }, format);
        Assert.True(mask >= 0, format);

        // The centres of the small squares, from the standard's table.
        int[][] centres =
        {
            [], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50], [6, 30, 54], [6, 32, 58], [6, 34, 62],
            [6, 26, 46, 66], [6, 26, 48, 70], [6, 26, 50, 74], [6, 30, 54, 78], [6, 30, 56, 82], [6, 30, 58, 86], [6, 34, 62, 90],
        };
        bool Fixed(int r, int c)
        {
            if (r == 6 || c == 6 || r < 9 && c < 9 || r < 9 && c >= n - 8 || r >= n - 8 && c < 9) return true;
            if (version >= 7 && (r < 6 && c >= n - 11 || c < 6 && r >= n - 11)) return true;
            var at = centres[version - 1];
            return at.Any(y => at.Any(x => Math.Abs(r - y) <= 2 && Math.Abs(c - x) <= 2 && !(y == 6 && x == 6) && !(y == 6 && x == at[^1]) && !(y == at[^1] && x == 6)));
        }
        var bits = new List<bool>();
        var up = true;
        for (var right = n - 1; right > 0; right -= 2)
        {
            if (right == 6) right--;
            for (var k = 0; k < n; k++)
                foreach (var c in new[] { right, right - 1 })
                {
                    var r = up ? n - 1 - k : k;
                    if (!Fixed(r, c)) bits.Add(m[r, c] ^ QrCode.Mask(mask, r, c));
                }
            up = !up;
        }
        var all = QrCode.AllBytes(version);
        Assert.InRange(bits.Count - all * 8, 0, 7);
        var bytes = Enumerable.Range(0, all).Select(i => (byte)Enumerable.Range(0, 8).Aggregate(0, (v, b) => v << 1 | (bits[i * 8 + b] ? 1 : 0))).ToArray();

        // Gather the blocks again, and check each: at every root of the code its value is nothing.
        int blocks = QrCode.BlockCount(version), ecc = QrCode.EccBytes(version), data = all - blocks * ecc, small = data / blocks, longer = data % blocks;
        var block = Enumerable.Range(0, blocks).Select(_ => new List<byte>()).ToArray();
        var at = 0;
        for (var i = 0; i <= small; i++)
            for (var b = 0; b < blocks; b++)
                if (i < small || b >= blocks - longer) block[b].Add(bytes[at++]);
        for (var i = 0; i < ecc; i++) for (var b = 0; b < blocks; b++) block[b].Add(bytes[at++]);
        foreach (var b in block)
        {
            byte root = 1;
            for (var i = 0; i < ecc; i++)
            {
                byte sum = 0;
                foreach (var v in b) sum = (byte)(QrCode.Times(sum, root) ^ v);
                Assert.Equal(0, sum);
                root = QrCode.Times(root, 2);
            }
        }
        var message = block.SelectMany(b => b.Take(b.Count - ecc)).ToArray();
        int Take(int from, int count) => Enumerable.Range(from, count).Aggregate(0, (v, i) => v << 1 | message[i / 8] >> 7 - i % 8 & 1);
        Assert.Equal(4, Take(0, 4));
        var wide = version < 10 ? 8 : 16;
        var length = Take(4, wide);
        return Encoding.UTF8.GetString(Enumerable.Range(0, length).Select(i => (byte)Take(4 + wide + i * 8, 8)).ToArray());
    }

    [Fact]
    public void A_sign_has_the_code_standing_on_the_plate_the_right_way_round()
    {
        const string link = "https://example.com";
        var parts = QrSigns.QrSign(link, "Scan me", "Segoe UI", 90, true);
        Assert.Equal(new[] { 1, 2 }, parts.Select(p => p.Filament));
        var plate = Box(parts[0].Mesh);
        var code = Box(parts[1].Mesh);
        Assert.Equal(90, plate.X1 - plate.X0, 2);
        Assert.True(plate.Y1 > 95);            // room for the words
        Assert.Equal(plate.Z1, code.Z0, 3);    // on the plate, not in it: two parts must not overlap

        // Look down on it: the raised squares are the code, its top at the back.
        var want = QrCode.Make(link);
        int n = want.GetLength(0);
        double cell = 90.0 / (n + 8), strip = plate.Y1 - 90;
        var tops = parts[1].Mesh.Faces.Where(t => t.All(v => Math.Abs(v.Z - code.Z1) < 1e-3)).ToList();
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                double x = (4 + c + 0.5) * cell, y = strip + (4 + n - r - 0.5) * cell;
                Assert.Equal(want[r, c], tops.Any(t => Covers(t, x + 0.01, y + 0.013)));
            }
        Assert.Throws<InvalidOperationException>(() => QrSigns.QrSign(new string('x', 400), "", "Segoe UI", 50, true));
    }

    static bool Covers((float X, float Y, float Z)[] t, double x, double y)
    {
        double Side((float X, float Y, float Z) p, (float X, float Y, float Z) q) => (q.X - p.X) * (y - p.Y) - (q.Y - p.Y) * (x - p.X);
        double a = Side(t[0], t[1]), b = Side(t[1], t[2]), c = Side(t[2], t[0]);
        return a >= 0 && b >= 0 && c >= 0 || a <= 0 && b <= 0 && c <= 0;
    }

    [Fact]
    public void A_dark_plate_under_a_light_code_is_pointed_out()
    {
        var (white, black, grey) = (System.Windows.Media.Colors.White, System.Windows.Media.Colors.Black, System.Windows.Media.Colors.Silver);
        Assert.Equal("", QrSigns.ColorNote(white, black));
        Assert.Contains("darker", QrSigns.ColorNote(black, white));
        Assert.Contains("close", QrSigns.ColorNote(white, grey));
    }

    // ---- maps ---------------------------------------------------------------------------------------

    // Round (51, 0): a 40 × 40 m tower with a courtyard, a house half off the map, a crossroads, a path and a pond.
    static string Town()
    {
        static string P(double x, double y) => FormattableString.Invariant($"{{\"lat\":{51 + y / 111195:0.00000000},\"lon\":{x / (111195 * Math.Cos(51 * Math.PI / 180)):0.00000000}}}");
        static string Line(params (double X, double Y)[] p) => "[" + string.Join(",", p.Select(v => P(v.X, v.Y))) + "]";
        static string Square(double x0, double y0, double x1, double y1) => Line((x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0, y0));
        return "{\"elements\":[" + string.Join(",",
            "{\"type\":\"relation\",\"tags\":{\"building\":\"yes\",\"height\":\"60 m\"},\"members\":[" +
                "{\"type\":\"way\",\"role\":\"outer\",\"geometry\":" + Line((30, 30), (70, 30), (70, 70)) + "}," +
                "{\"type\":\"way\",\"role\":\"outer\",\"geometry\":" + Line((30, 30), (30, 70), (70, 70)) + "}," +
                "{\"type\":\"way\",\"role\":\"inner\",\"geometry\":" + Square(40, 40, 60, 60) + "}]}",
            "{\"type\":\"way\",\"tags\":{\"building\":\"house\"},\"geometry\":" + Square(-210, -80, -190, -60) + "}",
            "{\"type\":\"way\",\"tags\":{\"highway\":\"residential\"},\"geometry\":" + Line((-300, 0), (300, 0)) + "}",
            "{\"type\":\"way\",\"tags\":{\"highway\":\"primary\"},\"geometry\":" + Line((0, -300), (0, 300)) + "}",
            "{\"type\":\"way\",\"tags\":{\"highway\":\"footway\"},\"geometry\":" + Line((10, 10), (90, 90)) + "}",
            "{\"type\":\"way\",\"tags\":{\"natural\":\"water\"},\"geometry\":" + Square(-120, -120, -40, -40) + "}") + "]}";
    }

    [Fact]
    public void A_map_is_read_with_its_heights_courtyards_and_streets()
    {
        var area = CityMap.Parse(Town(), "Town", 51, 0, 400);
        Assert.Equal(2, area.Buildings.Count);
        Assert.Equal(60, area.Buildings[0].Height);
        Assert.Equal(2, area.Buildings[0].Rings.Count);   // joined from two pieces, and the courtyard
        Assert.Equal(new[] { 7.0, 13 }, area.Streets.Select(s => s.Wide).Order());   // the footpath is left out
        Assert.Single(area.Water);
        Assert.Equal(new[] { 60, 13, 30.48, 7, 8 }, new[]
        {
            CityMap.HeightOf("yes", "60", "3"), CityMap.HeightOf("yes", "", "4"), CityMap.HeightOf("yes", "100 ft", ""), CityMap.HeightOf("house", "", ""), CityMap.HeightOf("yes", "tall", ""),
        }.Select(h => Math.Round(h, 2)));
        Assert.Equal((51.5, -0.12), CityMap.Coordinates("51.5, -0.12"));
        Assert.Null(CityMap.Coordinates("Paris, France"));
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    public void A_map_is_to_scale_and_cut_off_at_the_plates_edge(bool two, bool round)
    {
        var parts = CityMap.Make(CityMap.Parse(Town(), "Town", 51, 0, 400), new(100, 400, 1, round, "", "Segoe UI", two));
        Assert.Equal(two ? 2 : 1, parts.Count);
        foreach (var p in parts) Closed(p.Mesh);
        var b = Box(parts[0].Mesh);
        Assert.Equal(100, b.X1 - b.X0, 1);
        Assert.Equal(100, b.Y1 - b.Y0, 1);
        Assert.Equal(2 + 60 * 0.25, b.Z1, 1);   // 60 m at 1:4000

        // Over the courtyard there is no roof; on the tower's side there is.
        bool Roof(double x, double y) => parts[0].Mesh.Faces.Any(t => t.All(v => v.Z > 16) && Covers(t, x, y));
        Assert.True(Roof(8.8, 12.4));
        Assert.False(Roof(12.5, 12.4));
        if (!two) return;
        var s = Box(parts[1].Mesh);
        Assert.Equal(2.6, s.Z1, 2);
        Assert.True(s.X0 >= -50.01 && s.X1 <= 50.01);
    }

    [Fact]
    public void A_map_needs_a_place_it_has()
    {
        var area = CityMap.Parse(Town(), "Town", 51, 0, 400);
        Assert.Throws<InvalidOperationException>(() => CityMap.Make(area, new(100, 900, 1, false, "", "Segoe UI", false)));
        var named = Box(CityMap.Make(area, new(100, 400, 1, false, "TOWN", "Segoe UI", false))[0].Mesh);
        Assert.True(named.Y0 < -55);   // the name's strip is in front of the map
    }
}
