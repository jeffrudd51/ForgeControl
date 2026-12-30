using System.IO;
using System.Text;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The Map tool's model: closed solids, its shapes, pieces, plate, magnets and trails.</summary>
public class MapModelTests
{
    /// <summary>Every side of every triangle has its partner the other way round: a slicer sees a solid.</summary>
    internal static void Closed(Mesh m, string what)
    {
        var open = new Dictionary<((float, float, float), (float, float, float)), int>();
        foreach (var t in m.Faces)
            for (var i = 0; i < 3; i++)
            {
                var (a, b) = ((t[i].X, t[i].Y, t[i].Z), (t[(i + 1) % 3].X, t[(i + 1) % 3].Y, t[(i + 1) % 3].Z));
                if (a == b) continue;
                open[(a, b)] = open.GetValueOrDefault((a, b)) + 1;
                open[(b, a)] = open.GetValueOrDefault((b, a)) - 1;
            }
        Assert.True(open.Values.All(v => v == 0), $"{what}: {open.Values.Count(v => v != 0)} open sides");
    }

    /// <summary>A hill 400 m high in the middle of 800 m of land, a lake in one corner, woods in another.</summary>
    internal static MapModel.Map Hill(double across = 800, double deep = 800)
    {
        const int n = 201;
        var (h, covers) = (new double[n, n], new Terrain.Cover[n, n]);
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                double x = c / 200.0 - 0.5, y = 0.5 - r / 200.0;
                h[r, c] = 100 + 200 * Math.Exp(-(x * x + y * y) * 12);
                covers[r, c] = x > 0.2 && y > 0.2 ? Terrain.Cover.Water : x < -0.1 && y < 0 ? Terrain.Cover.Green : h[r, c] > 260 ? Terrain.Cover.Snow : Terrain.Cover.Ground;
            }
        var town = CityMap.Parse(NewMakersTests.Town(), "Town", 51, 0, 800);
        return new(new("Hill", 51, 0, across, deep), new Terrain.Area("Hill", 51, 0, 0.8, h) { Covers = covers }, town);
    }

    static MapModel.Spec Plain => new(150, MapModel.Shape.Square);

    [Fact]
    public void Every_shape_makes_closed_solids_that_stay_inside_it()
    {
        foreach (var shape in Enum.GetValues<MapModel.Shape>())
        {
            var made = MapModel.Make(Hill(), Plain with { Shape = shape, Every = 50, SnowAbove = 250 });
            Assert.Contains(made.Parts, p => p.Role == MapModel.Role.Land);
            Assert.Contains(made.Parts, p => p.Role == MapModel.Role.Streets);
            Assert.Contains(made.Parts, p => p.Role == MapModel.Role.Buildings);
            Assert.Contains(made.Parts, p => p.Role == MapModel.Role.Snow);
            Assert.Contains(made.Parts, p => p.Role == MapModel.Role.Contours);
            var inside = MapModel.Outline(shape, 150, 150);
            foreach (var p in made.Parts)
            {
                if (p.Role is not (MapModel.Role.Buildings or MapModel.Role.Green)) Closed(p.Mesh, $"{shape} {p.Role}");
                Assert.All(p.Mesh.Faces.SelectMany(f => f), v => { Assert.True(inside(v.X, v.Y) > -0.15); Assert.True(v.Z >= -0.001); });
            }
        }
    }

    [Fact]
    public void The_hill_is_as_high_as_asked_and_the_thinnest_spot_as_thick()
    {
        var land = MapModel.Make(Hill(), Plain with { Hills = 1.5, Base = 3, Buildings = false }).Parts.First(p => p.Role == MapModel.Role.Land).Mesh;
        var tops = land.Faces.SelectMany(f => f).Where(v => v.Z > 0.01).Select(v => (double)v.Z).ToList();
        Assert.InRange(tops.Min(), 2.4, 3.1);   // up to half a millimetre lower under water
        Assert.InRange(tops.Max(), 3 + 195 * 150 / 800.0 * 1.5, 3 + 201 * 150 / 800.0 * 1.5);
        var flat = MapModel.Make(Hill(), Plain with { Hills = 0, Buildings = false }).Parts.First(p => p.Role == MapModel.Role.Land).Mesh;
        Assert.InRange(flat.Faces.SelectMany(f => f).Max(v => v.Z), 1.9, 2.1);
    }

    [Fact]
    public void A_big_map_comes_in_pieces_that_fit_the_bed()
    {
        var made = MapModel.Make(Hill(), Plain with { Size = 400, Draft = true });
        Assert.Equal((2, 2, 4), (made.Across, made.Down, made.Panels));
        foreach (var g in made.Parts.GroupBy(p => p.Panel))
        {
            var all = g.SelectMany(p => p.Mesh.Faces).SelectMany(f => f).ToList();
            Assert.InRange(all.Max(v => v.X) - all.Min(v => v.X), 199, 201);
            Assert.InRange(all.Max(v => v.Y) - all.Min(v => v.Y), 199, 201);
        }
        Closed(made.Parts.First(p => p.Role == MapModel.Role.Land).Mesh, "a piece's land");
    }

    [Fact]
    public void A_plate_has_room_for_the_name_and_the_magnets()
    {
        foreach (var shape in Enum.GetValues<MapModel.Shape>())
        {
            var made = MapModel.Make(Hill(), Plain with { Shape = shape, Border = 5, Words = "Hill", Magnet = 6, MagnetDeep = 2.2 });
            var plate = made.Parts.Single(p => p.Role == MapModel.Role.Frame).Mesh;
            Closed(plate, $"{shape} plate");
            var v = plate.Faces.SelectMany(f => f).ToList();
            Assert.InRange(v.Max(p => p.X) - v.Min(p => p.X), 159.5, 161.7);   // a six-sided one is wider at its points
            Assert.Equal(3.0, v.Max(p => p.Z), 1);
            // The four holes: corners at their depth that lie well inside the plate.
            Assert.Contains(v, p => p.Z == 0 && Math.Abs(p.X) is > 25 and < 70 && Math.Abs(p.Y) is > 25 and < 70);
            var name = made.Parts.Single(p => p.Role == MapModel.Role.Name).Mesh.Faces.SelectMany(f => f).ToList();
            Assert.True(name.Max(p => p.Y) < -60, "the name is in front of the map");
            Assert.True(name.Min(p => p.Y) > v.Min(p => p.Y) + 2, "the name is on the plate");
            Assert.InRange(name.Average(p => p.X), -2, 2);
        }
    }

    [Fact]
    public void A_trail_is_read_from_gpx_and_lies_on_the_hill()
    {
        const string gpx = "<?xml version=\"1.0\"?><gpx xmlns=\"http://www.topografix.com/GPX/1/1\"><trk><trkseg><trkpt lat=\"50.998\" lon=\"-0.003\"><ele>1</ele></trkpt><trkpt lat=\"51.0\" lon=\"0\"/><trkpt lat=\"51.002\" lon=\"0.004\"/></trkseg></trk></gpx>";
        var trail = MapModel.ReadTrail(new MemoryStream(Encoding.UTF8.GetBytes(gpx)));
        Assert.Equal(3, trail.Single().Count);
        var round = MapModel.Round(trail, "walk");
        Assert.InRange(round.Lat, 50.9999, 51.0001);
        Assert.InRange(round.Deep, 550, 562);   // 445 m and a quarter more
        var made = MapModel.Make(Hill(), Plain, trail);
        var path = made.Parts.Single(p => p.Role == MapModel.Role.Trail).Mesh;
        Closed(path, "trail");
        var land = made.Parts.First(p => p.Role == MapModel.Role.Land).Mesh.Faces.SelectMany(f => f).Max(v => v.Z);
        Assert.InRange(path.Faces.SelectMany(f => f).Max(v => v.Z) - land, 0.6, 1.0);
        Assert.Throws<InvalidOperationException>(() => MapModel.ReadTrail(new MemoryStream(Encoding.UTF8.GetBytes("<gpx/>"))));
    }

    [Fact]
    public void Without_streets_or_a_satellite_there_is_still_land()
    {
        var map = Hill() with { Town = null };
        map = map with { Land = map.Land with { Covers = null } };
        Assert.Equal([MapModel.Role.Land], MapModel.Make(map, Plain).Parts.Select(p => p.Role));
    }

    /// <summary>Real places, for looking at: FORGECONTROL_MAPS=folder, and FORGECONTROL_MAP="lat,lon,across,deep,size,shape,name".</summary>
    [Fact]
    public async Task Draw_real_places()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_MAPS") is not { Length: > 0 } folder) return;
        var f = Environment.GetEnvironmentVariable("FORGECONTROL_MAP")!.Split(',');
        double N(int i) => double.Parse(f[i], System.Globalization.CultureInfo.InvariantCulture);
        var log = new StringBuilder();
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var map = await MapModel.FetchAsync(new(f[6], N(0), N(1), N(2), N(3)), null, CancellationToken.None);
        log.AppendLine($"{f[6]}: fetched {clock.Elapsed.TotalSeconds:0.0} s; {map.Town?.Buildings.Count} buildings, {map.Town?.Streets.Count} streets; {MapModel.CreditOf(map)}");
        var spec = new MapModel.Spec(N(4), Enum.Parse<MapModel.Shape>(f[5]), MapModel.HillsFor(map), Border: 5, Words: f[6], Tall: f.Length > 7 ? N(7) : 1);
        foreach (var draft in new[] { false, true })
        {
            clock.Restart();
            var made = MapModel.Make(map, spec with { Draft = draft });
            log.AppendLine($"draft {draft}: {clock.Elapsed.TotalSeconds:0.0} s, hills x{spec.Hills}, {made.Parts.Sum(p => p.Mesh.Triangles):n0} triangles: {string.Join(", ", made.Parts.Select(p => $"{p.Role} {p.Mesh.Triangles:n0}"))}");
            if (draft) continue;
            clock.Restart();
            File.WriteAllBytes(Path.Combine(folder, f[6] + ".png"), ModelPreview.Render(made.Parts.Select(p => (p.Mesh, Ideal(p.Role), 0.0)).ToList(), 1100));
            log.AppendLine($"drawn {clock.Elapsed.TotalSeconds:0.0} s");
        }
        File.WriteAllText(Path.Combine(folder, f[6] + ".txt"), log.ToString());
    }

    internal static Color Ideal(MapModel.Role r) => (Color)ColorConverter.ConvertFromString(r switch
    {
        MapModel.Role.Land => "#A89A86", MapModel.Role.Green => "#4F7F45", MapModel.Role.Water => "#2F6FC0", MapModel.Role.Snow => "#F6F6F4", MapModel.Role.Contours => "#202020",
        MapModel.Role.Streets => "#383C44", MapModel.Role.Buildings => "#E8E4DA", MapModel.Role.Trail => "#FF6A2B", MapModel.Role.Frame => "#202226", _ => "#F2F0EA",
    });

    [Fact]
    public void Grass_and_trees_print_as_one_part_and_no_two_parts_share_a_name()
    {
        static Mesh Block(double x) => new Mesh().Box(x, 0, 0, x + 5, 5, 5);
        var made = new MapModel.Made([new(MapModel.Role.Land, Block(0), 0), new(MapModel.Role.Green, Block(10), 0), new(MapModel.Role.Green, Block(20), 0), new(MapModel.Role.Green, Block(30), 1)], 2, 1, 400, 200);
        var parts = MapModel.ToPrint(made, r => r.ToString(), r => r == MapModel.Role.Green ? 2 : 1);
        Assert.Equal(["Land 1", "Green 1", "Green 2"], parts.Select(p => p.Name));
        Assert.Equal([1, 2, 2], parts.Select(p => p.Filament));
        Assert.Equal(24, parts[1].Mesh.Triangles);
        Assert.Equal(12, made.Parts[1].Mesh.Triangles);   // what was made is left as it was
    }
}
