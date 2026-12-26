using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The maps in four colours: what the map servers send, and the parts and paint made from it. No network.</summary>
public class MapColorTests
{
    // ---- the town ---------------------------------------------------------------------------------

    static string Way(string tags, params (double X, double Y)[] metres) =>
        $"{{\"type\":\"way\",\"tags\":{{{tags}}},\"geometry\":[" + string.Join(",", metres.Select(p => FormattableString.Invariant($"{{\"lat\":{p.Y / 111195:0.########},\"lon\":{p.X / 111195:0.########}}}"))) + "]}";
    static string Square(string tags, double x0, double y0, double x1, double y1) => Way(tags, (x0, y0), (x1, y0), (x1, y1), (x0, y1), (x0, y0));
    static CityMap.Area Town(params string[] ways) => CityMap.Parse("{\"elements\":[" + string.Join(",", ways) + "]}", "Town", 0, 0, 400);
    static CityMap.Spec Four(bool round = false, bool trees = true) => new(100, 400, 1, round, "", "Segoe UI", false, true, trees);

    static bool Over(Mesh m, double x, double y) => m.Faces.Any(t =>
    {
        double S(int a, int b) => (t[b].X - t[a].X) * (y - t[a].Y) - (t[b].Y - t[a].Y) * (x - t[a].X);
        double p = S(0, 1), q = S(1, 2), r = S(2, 0);
        return p > 0 && q > 0 && r > 0;
    });

    [Fact]
    public void A_town_has_a_part_for_each_color_and_none_for_what_it_has_not_got()
    {
        string house = Square("\"building\":\"house\"", 20, 20, 60, 60), road = Way("\"highway\":\"primary\"", (0, -300), (0, 300)),
               park = Square("\"leisure\":\"park\"", -180, -180, 180, -20), lake = Square("\"natural\":\"water\"", -150, -150, -50, -50);
        var tree = "{\"type\":\"node\",\"tags\":{\"natural\":\"tree\"},\"lat\":-0.0009,\"lon\":0.0009}";   // in the park, 100 m each way

        var all = CityMap.Make(Town(house, road, park, lake, tree), Four());
        Assert.Equal(new[] { "map", "streets", "water", "green" }, all.Select(p => p.Name));
        Assert.Equal(new[] { 1, 2, 3, 4 }, all.Select(p => p.Filament));
        foreach (var p in all) NewMakersTests.Closed(p.Mesh);
        // The lake is a hole in the park, and the road runs through both.
        Assert.True(Over(all[2].Mesh, -25, -25));
        Assert.False(Over(all[3].Mesh, -25, -25));
        Assert.True(Over(all[3].Mesh, 35, -35));
        Assert.False(Over(all[3].Mesh, 0.1, -25));
        Assert.True(all[3].Mesh.Faces.SelectMany(t => t).Max(v => v.Z) > 3.4);   // the tree
        Assert.Equal(2.4, CityMap.Make(Town(house, road, park, lake, tree), Four(trees: false))[3].Mesh.Faces.SelectMany(t => t).Max(v => v.Z), 2);

        // No water: the green takes the third filament, so nothing asks for a blue spool.
        var dry = CityMap.Make(Town(house, road, park), Four(round: true));
        Assert.Equal(new[] { ("map", 1), ("streets", 2), ("green", 3) }, dry.Select(p => (p.Name, p.Filament)));
    }

    [Fact]
    public void An_island_in_a_lake_stays_land()
    {
        string Ring(double r) => "[" + string.Join(",", new[] { (-r, -r), (r, -r), (r, r), (-r, r), (-r, -r) }.Select(p => FormattableString.Invariant($"{{\"lat\":{p.Item2 / 111195:0.########},\"lon\":{p.Item1 / 111195:0.########}}}"))) + "]";
        var lake = "{\"type\":\"relation\",\"tags\":{\"natural\":\"water\"},\"members\":[{\"type\":\"way\",\"role\":\"outer\",\"geometry\":" + Ring(150) + "},{\"type\":\"way\",\"role\":\"inner\",\"geometry\":" + Ring(60) + "}]}";
        var water = CityMap.Make(Town(lake, Square("\"building\":\"yes\"", -20, -20, 20, 20)), Four()).Single(p => p.Name == "water").Mesh;
        Assert.True(Over(water, 25, 0.3));
        Assert.False(Over(water, 10, 0.3));
    }

    [Fact]
    public void The_sea_lies_on_the_right_of_its_coast()
    {
        static double Size(List<List<Point>> sea) => sea.Sum(r => Enumerable.Range(0, r.Count).Sum(i => r[i].X * r[(i + 1) % r.Count].Y - r[(i + 1) % r.Count].X * r[i].Y) / 2);
        // West to east: the south half is sea. The other way: the north half. In two pieces, out of order, the same.
        Point W = new(-500, 0), M = new(10, 0), E = new(500, 0);
        Assert.Equal(20000, Math.Abs(Size(CityMap.Sea([[W, M, E]], 100))), 1);
        Assert.All(CityMap.Sea([[W, M, E]], 100)[0], p => Assert.True(p.Y <= 0.001));
        Assert.All(CityMap.Sea([[E, M, W]], 100)[0], p => Assert.True(p.Y >= -0.001));
        Assert.All(CityMap.Sea([[M, E], [W, M]], 100).Single(), p => Assert.True(p.Y <= 0.001));
        // A strait: land at the top and the bottom, sea between.
        var strait = CityMap.Sea([[new(-500, 40), new(500, 40)], [new(500, -40), new(-500, -40)]], 100);
        Assert.Equal(16000, Math.Abs(Size(strait)), 1);
        // A bay cut into the west side only.
        Assert.Equal(50 * 100, Math.Abs(Size(CityMap.Sea([[new(-200, 50), new(-50, 50), new(-50, -50), new(-200, -50)]], 100))), 1);
        // An island (its coast runs against the clock): sea all round it, and the island a hole in it.
        List<Point> island = [new(-20, -20), new(20, -20), new(20, 20), new(-20, 20), new(-20, -20)];
        Assert.Equal(2, CityMap.Sea([island], 100).Count);
        Assert.Single(CityMap.Sea([Enumerable.Reverse(island).ToList()], 100));   // a lagoon: only itself
        Assert.Empty(CityMap.Sea([], 100));
    }

    [Fact]
    public void A_tower_keeps_its_steps()
    {
        var area = Town(Square("\"building\":\"yes\",\"height\":\"100\"", 0, 0, 40, 40),
            Square("\"building:part\":\"yes\",\"height\":\"20\"", 0, 0, 40, 25), Square("\"building:part\":\"yes\",\"height\":\"100\"", 0, 25, 40, 40),
            Square("\"building\":\"yes\",\"height\":\"30\"", 100, 0, 140, 40), Square("\"building:part\":\"yes\",\"height\":\"50\"", 110, 10, 115, 15));
        Assert.Equal(20, area.Buildings[0].Height);    // the pieces make it up
        Assert.Equal(30, area.Buildings[1].Height);    // one small piece on top only adds to it
        Assert.Equal(new[] { 20.0, 100, 50 }, area.Buildings.Where(b => b.Part).Select(b => b.Height));
    }

    [Fact]
    public void Missing_buildings_and_heights_are_filled_in()
    {
        var area = Town(Square("\"building\":\"yes\"", 0, 0, 20, 20), Square("\"building\":\"yes\",\"height\":\"33\"", 50, 0, 70, 20));
        static List<List<Point>> Box(double x, double y) => [[new(x, y), new(x + 20, y), new(x + 20, y + 20), new(x, y + 20), new(x, y)]];
        CityMap.AddBuildings(area, [new(Box(1, 1), 12), new(Box(51, 1), 99), new(Box(-80, -80), 9), new(Box(-120, -80), 0), new(Box(900, 0), 9)]);
        Assert.Equal(new[] { 12.0, 33, 9, 7 }, area.Buildings.Select(b => b.Height));   // the map's own height stays; one off the map isn't added
        Assert.Equal(new[] { true, true, true, false }, area.Buildings.Select(b => b.Known));
    }

    // ---- the building tiles -----------------------------------------------------------------------

    static byte[] Bytes(params object[] parts)
    {
        var o = new MemoryStream();
        foreach (var p in parts)
            if (p is byte[] b) o.Write(b);
            else if (p is string s) o.Write(Encoding.UTF8.GetBytes(s));
            else for (var v = Convert.ToUInt64(p); ; v >>= 7) { o.WriteByte((byte)((v & 127) | (v > 127 ? 128u : 0))); if (v <= 127) break; }
        return o.ToArray();
    }
    static byte[] Field(int number, byte[] body) => Bytes((number << 3) | 2, body.Length, body);

    [Fact]
    public void Buildings_are_read_from_a_map_tile_and_cut_at_its_edge()
    {
        static ulong Zig(int v) => (ulong)((v << 1) ^ (v >> 31));
        byte[] Shape(int x, int y, int w) => Field(4, Bytes(9, Zig(x), Zig(y), (3 << 3) | 2, Zig(w), Zig(0), Zig(0), Zig(100), Zig(-w), Zig(0), 15));
        var layer = Bytes(Field(1, Bytes("building")), Field(3, Bytes("height")), Field(3, Bytes("is_underground")),
            Field(4, Bytes((3 << 3) | 1, BitConverter.GetBytes(12.5))), Field(4, Bytes(7 << 3, 1)), 5 << 3, 4096,
            Field(2, Bytes(Field(2, Bytes(0, 0)), Shape(2048, 2048, 100))),
            Field(2, Bytes(Field(2, Bytes(1, 1)), Shape(100, 100, 100))),        // underground
            Field(2, Shape(4046, 2048, 100)),                                    // half of it past the edge
            Field(2, Shape(4100, 2048, 50)));                                    // the next tile's
        var found = OvertureBuildings.Read(Field(3, layer), 14, 8192, 8191, 0, 0);
        Assert.Equal(new[] { 12.5, 0 }, found.Select(f => f.Height));
        double Wide(int i) => found[i].Rings[0].Max(p => p.X) - found[i].Rings[0].Min(p => p.X);
        Assert.Equal(2, Wide(0) / Wide(1), 3);
        Assert.Equal(111195 * 360 / 16384.0 / 4096 * 100, Wide(0), 2);
    }

    [Fact]
    public async Task A_tile_is_found_through_the_files_directories()
    {
        // The numbers the format's own description gives.
        Assert.Equal(new ulong[] { 0, 1, 2, 3, 4, 5, 19078479 }, new[] { (0, 0, 0), (1, 0, 0), (1, 0, 1), (1, 1, 1), (1, 1, 0), (2, 0, 0), (12, 3423, 1763) }.Select(t => OvertureBuildings.PmTiles.TileId(t.Item1, t.Item2, t.Item3)));

        static byte[] Zip(byte[] b) { var o = new MemoryStream(); using (var z = new GZipStream(o, CompressionMode.Compress)) z.Write(b); return o.ToArray(); }
        var tile = Zip(Encoding.UTF8.GetBytes("a tile"));
        var leaf = Zip(Bytes(1, 5, 1, tile.Length, 1));       // one tile, number 5, at the start of the data
        var root = Zip(Bytes(1, 5, 0, leaf.Length, 1));       // one entry: the leaf directory
        var file = new byte[20000 + leaf.Length + tile.Length];
        Encoding.ASCII.GetBytes("PMTiles").CopyTo(file, 0);
        file[7] = 3; file[97] = 2; file[98] = 2; file[101] = 2;
        void At(int i, long v) => BitConverter.GetBytes(v).CopyTo(file, i);
        At(8, 127); At(16, root.Length); At(40, 20000); At(56, 20000 + leaf.Length);
        root.CopyTo(file, 127); leaf.CopyTo(file, 20000); tile.CopyTo(file, 20000 + leaf.Length);
        var tiles = await OvertureBuildings.PmTiles.OpenAsync((from, length) => Task.FromResult(file[(int)from..(int)(from + length)]));
        Assert.Equal("a tile", Encoding.UTF8.GetString((await tiles.TileAsync(2, 0, 0))!));
        Assert.Null(await tiles.TileAsync(2, 3, 3));
    }

    // ---- the land ---------------------------------------------------------------------------------

    [Fact]
    public void Heights_with_squares_left_out_are_read()
    {
        // Three points each way in squares of two: the second square is left out.
        var o = new MemoryStream();
        var w = new BinaryWriter(o);
        (int Tag, int Kind, int Count, int Value)[] tags = [(256, 3, 1, 3), (257, 3, 1, 3), (258, 3, 1, 32), (259, 3, 1, 1), (277, 3, 1, 1), (322, 3, 1, 2), (323, 3, 1, 2), (324, 4, 4, 200), (339, 3, 1, 3)];
        w.Write("II"u8); w.Write((short)42); w.Write(8); w.Write((short)tags.Length);
        foreach (var t in tags) { w.Write((short)t.Tag); w.Write((short)t.Kind); w.Write(t.Count); w.Write(t.Value); }
        o.SetLength(200); o.Position = 200;
        foreach (var at in new[] { 300, 0, 316, 332 }) w.Write(at);
        o.SetLength(300); o.Position = 300;
        for (var i = 1; i <= 12; i++) w.Write((float)i);
        var got = Terrain.Floats(o.ToArray(), 3);
        Assert.Equal(new[] { 1, 2, float.NaN, 3, 4, float.NaN, 5, 6, 9 }, got);

        var grid = new double[3, 3];
        Assert.True(Terrain.Sharpen(grid, got));
        Assert.Equal(new double[] { 1, 2, 0, 3, 4, 0, 5, 6, 9 }, grid.Cast<double>());
        Assert.False(Terrain.Sharpen(grid, Enumerable.Repeat(-3.4e38f, 9).ToArray()));
    }

    [Fact]
    public async Task Land_cover_is_read_from_the_right_file_and_open_sea_is_water()
    {
        Assert.Equal("ESA_WorldCover_10m_2021_v200_N36W120_Map.tif", LandCover.FileOf(36, -120));
        Assert.Equal("ESA_WorldCover_10m_2021_v200_S03E009_Map.tif", LandCover.FileOf(-3, 9));

        // One small square picture: grass in the west, trees in the east. There is no file for the sea south of it.
        var px = new byte[16 * 16];
        for (var i = 0; i < px.Length; i++) px[i] = i % 16 < 8 ? LandCover.Grass : LandCover.Trees;
        var packed = new MemoryStream();
        using (var z = new ZLibStream(packed, CompressionMode.Compress, true)) z.Write(px);
        var o = new MemoryStream();
        var w = new BinaryWriter(o);
        (int Tag, int Kind, int Value)[] tags = [(256, 3, 16), (257, 3, 16), (258, 3, 8), (259, 3, 8), (322, 3, 16), (323, 3, 16), (324, 4, 200), (325, 4, (int)packed.Length)];
        w.Write("II"u8); w.Write((short)42); w.Write(8); w.Write((short)tags.Length);
        foreach (var t in tags) { w.Write((short)t.Tag); w.Write((short)t.Kind); w.Write(1); w.Write(t.Value); }
        w.Write(0);
        o.SetLength(200); o.Position = 200; w.Write(packed.ToArray());
        var file = o.ToArray();
        var got = await LandCover.FetchAsync(0, 1.5, 1, 1, 5, CancellationToken.None, (name, from, length) => Task.FromResult<byte[]?>(
            name.Contains("N00E000") ? file[(int)from..(int)Math.Min(file.Length, from + length)] : null));
        Assert.Equal(new[] { LandCover.Grass, LandCover.Trees }, new[] { got[0, 0], got[0, 4] });
        Assert.Equal(LandCover.Water, got[4, 2]);
    }

    static Terrain.Area Land(int n = 101)
    {
        // A slope up to the north: a lake in the south-west, woods in the east, one lone wet square too small to print.
        var heights = new double[n, n];
        var covers = new Terrain.Cover[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                heights[r, c] = 1500 - 10 * r + 40 * Math.Sin(c * 0.3);
                covers[r, c] = r > 60 && c < 40 ? Terrain.Cover.Water : c > 60 ? Terrain.Cover.Green : Terrain.Cover.Ground;
            }
        covers[20, 20] = Terrain.Cover.Water;
        return new("Land", 0, 0, 10, heights) { Covers = covers };
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void The_ground_is_painted_where_the_satellite_saw_it(bool round)
    {
        var area = Land();
        var spec = new Terrain.Spec(100, 10, 1, round, "HILL", "Segoe UI", Terrain.SecondColor.Land, ContourEvery: 200);
        var parts = Terrain.Make(area, spec);
        Assert.Equal(new[] { "terrain", "contours", "name" }, parts.Select(p => p.Name));
        Assert.All(parts, p => Assert.Equal((1, "terrain"), (p.Filament, p.Group)));
        foreach (var p in parts) NewMakersTests.Closed(p.Mesh);
        var paint = Terrain.Paint(parts[0].Mesh, area, spec, out var used);
        Assert.Equal(new[] { Terrain.Cover.Ground, Terrain.Cover.Green, Terrain.Cover.Water }, used);   // no snow here, so no filament for it
        int At(double x, double y) => paint[Enumerable.Range(0, paint.Length).First(i => parts[0].Mesh.Faces[i] is var t && Covers(t, x, y))];
        Assert.Equal((1, 2, 3, 1), (At(0.1, 20.1), At(25.1, 0.1), At(-25.1, -25.1), At(-30.1, 30.1)));
        // Sides and bottom stay the ground's color.
        for (var i = 0; i < paint.Length; i++) if (parts[0].Mesh.Faces[i].All(v => v.Z == 0)) Assert.Equal(1, paint[i]);
        Assert.Equal(parts[0].Mesh.Triangles, Terrain.ByFilament(parts[0].Mesh, paint).Sum(x => x.Mesh.Triangles));

        // Snow above a height joins in, but never on water.
        Terrain.Paint(parts[0].Mesh, area, spec with { SnowAbove = 1200 }, out used);
        Assert.Equal(new[] { Terrain.Cover.Ground, Terrain.Cover.Green, Terrain.Cover.Water, Terrain.Cover.Snow }, used);
        Assert.Contains("Get the map again", Assert.Throws<InvalidOperationException>(() => Terrain.Make(area with { Covers = null }, spec)).Message);
    }

    static bool Covers((float X, float Y, float Z)[] t, double x, double y)
    {
        double S(int a, int b) => (t[b].X - t[a].X) * (y - t[a].Y) - (t[b].Y - t[a].Y) * (x - t[a].X);
        return S(0, 1) >= 0 && S(1, 2) >= 0 && S(2, 0) >= 0 && S(0, 1) + S(1, 2) + S(2, 0) > 1e-6;
    }

    [Fact]
    public void The_sea_is_flat_and_land_below_it_is_not()
    {
        double[,] heights = { { -40, -3 }, { 5, -2 } };
        Terrain.Cover[,] covers = { { Terrain.Cover.Water, Terrain.Cover.Ground }, { Terrain.Cover.Water, Terrain.Cover.Water } };
        Terrain.FlattenSea(heights, covers);
        Assert.Equal(new double[] { 0, -3, 5, 0 }, heights.Cast<double>());
    }

    [Fact]
    public void Paint_finds_its_triangles_in_a_project_that_moved_and_reordered_them()
    {
        var mesh = new Mesh().Box(10, 20, 0, 40, 60, 5);
        var paint = Enumerable.Range(0, mesh.Triangles).Select(i => i % 4 + 1).ToArray();
        var file = Path.Combine(Path.GetTempPath(), $"fc-paint-{Guid.NewGuid():N}.3mf");
        try
        {
            var body = new StringBuilder("<model xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\"><resources><object id=\"1\"><mesh><vertices>");
            var order = Enumerable.Range(0, mesh.Triangles).Reverse().ToList();
            foreach (var i in order) foreach (var v in mesh.Faces[i]) body.Append(FormattableString.Invariant($"<vertex x=\"{v.X - 25}\" y=\"{v.Y - 40}\" z=\"{v.Z - 2.5}\"/>"));
            body.Append("</vertices><triangles>");
            for (var k = 0; k < order.Count; k++) body.Append($"<triangle v1=\"{k * 3}\" v2=\"{k * 3 + 1}\" v3=\"{k * 3 + 2}\"/>");
            body.Append("</triangles></mesh></object></resources></model>");
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            using (var w = new StreamWriter(zip.CreateEntry("3D/Objects/object_1.model").Open())) w.Write(body);
            Slicer3mf.Paint(file, mesh, paint);
            using var made = ZipFile.OpenRead(file);
            using var read = made.GetEntry("3D/Objects/object_1.model")!.Open();
            var codes = System.Xml.Linq.XDocument.Load(read).Descendants().Where(e => e.Name.LocalName == "triangle").Select(e => e.Attribute("paint_color")?.Value ?? "").ToList();
            Assert.Equal(order.Select(i => PictureColors.PaintCode(paint[i])), codes);
        }
        finally { File.Delete(file); }
    }
}
