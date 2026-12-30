using System.Globalization;
using System.Windows;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Stadiums, domes and sloping roofs on the Map tool's model.</summary>
public class MapRoofsTests
{
    static string Ring(double x0, double y0, double x1, double y1)
    {
        string At(double x, double y) => string.Create(CultureInfo.InvariantCulture, $"{{\"lat\":{y / CityMap.PerDegree:0.#########},\"lon\":{x / CityMap.PerDegree:0.#########}}}");
        return $"\"geometry\":[{At(x0, y0)},{At(x1, y0)},{At(x1, y1)},{At(x0, y1)},{At(x0, y0)}]";
    }

    static string Way(string tags, double x0, double y0, double x1, double y1) => $"{{\"type\":\"way\",\"id\":1,\"tags\":{{{tags}}},{Ring(x0, y0, x1, y1)}}}";
    static string Pitch(double x0, double y0, double x1, double y1) => Way("\"leisure\":\"pitch\",\"sport\":\"american_football\"", x0, y0, x1, y1);
    const string Bowl = "\"building\":\"stadium\",\"type\":\"multipolygon\"";
    static string Opened(double wide, double deep, double holeWide, double holeDeep) =>
        $"{{\"type\":\"relation\",\"id\":2,\"tags\":{{{Bowl}}},\"members\":[{{\"type\":\"way\",\"role\":\"outer\",{Ring(-wide / 2, -deep / 2, wide / 2, deep / 2)}}}," +
        $"{{\"type\":\"way\",\"role\":\"inner\",{Ring(-holeWide / 2, -holeDeep / 2, holeWide / 2, holeDeep / 2)}}}]}}";

    static CityMap.Area Read(params string[] things) => CityMap.Parse($"{{\"elements\":[{string.Join(",", things)}]}}", "Here", 0, 0, 600);

    static Mesh Up(CityMap.Building b, double cell = 0.25)
    {
        var m = new Mesh();
        MapRoofs.Raise(m, b, p => new(p.X * 0.3, p.Y * 0.3), (_, _) => 99, -0.5, 0, 0.5, (0.3, 0.3), cell);
        MapModelTests.Closed(m, "building");
        return m;
    }

    /// <summary>How high the solid is at a spot, in metres.</summary>
    static double High(Mesh m, double x, double y)
    {
        var top = 0.0;
        (x, y) = (x * 0.3 + 0.013, y * 0.3 + 0.017);
        foreach (var f in m.Faces)
        {
            double d = (f[1].Y - f[2].Y) * (f[0].X - f[2].X) + (f[2].X - f[1].X) * (f[0].Y - f[2].Y);
            if (Math.Abs(d) < 1e-9) continue;
            double a = ((f[1].Y - f[2].Y) * (x - f[2].X) + (f[2].X - f[1].X) * (y - f[2].Y)) / d, b = ((f[2].Y - f[0].Y) * (x - f[2].X) + (f[0].X - f[2].X) * (y - f[2].Y)) / d;
            if (a >= -1e-6 && b >= -1e-6 && a + b <= 1 + 1e-6) top = Math.Max(top, (a * f[0].Z + b * f[1].Z + (1 - a - b) * f[2].Z) / 0.3);
        }
        return top;
    }

    [Fact]
    public void Stands_go_up_from_the_field_to_a_rim_all_round()
    {
        var area = Read(Opened(150, 220, 70, 125), Pitch(-25, -55, 25, 55));
        var b = area.Buildings.Single();
        Assert.Equal((MapRoofs.Top.Stands, 20.0), (b.Roof, Math.Round(b.Height, 1)));   // half of the 40 m the stands are deep
        var m = Up(b);
        Assert.Equal(0, High(m, 0, 0));   // the field is open
        foreach (var (x, y) in new[] { (1.0, 0.0), (-1.0, 0.0), (0.0, 1.0), (0.0, -1.0) })
        {
            double In(double t) => High(m, x * (35 + 39 * t), y * (62.5 + 46 * t));
            Assert.InRange(In(0.06), 2, 7);
            Assert.True(In(0.06) < In(0.4) && In(0.4) < In(0.75) && In(0.75) < In(1));
            Assert.InRange(In(1), 19.9, 20.1);
        }
    }

    [Fact]
    public void An_outline_that_covers_its_field_is_opened_over_it()
    {
        var b = Read(Way("\"building\":\"stadium\",\"height\":\"30\"", -80, -110, 80, 110), Pitch(-25, -55, 25, 55)).Buildings.Single();
        Assert.Equal((MapRoofs.Top.Stands, 30.0, 2), (b.Roof, b.Height, b.Rings.Count));
        Assert.Equal(0, High(Up(b), 0, 40));
        // A sports hall with a field in it has a roof.
        var hall = Read(Way("\"building\":\"yes\",\"leisure\":\"sports_centre\"", -80, -110, 80, 110), Pitch(-25, -55, 25, 55)).Buildings.Single();
        Assert.Equal((MapRoofs.Top.Flat, 1), (hall.Roof, hall.Rings.Count));
    }

    [Fact]
    public void A_stand_on_one_side_faces_its_field()
    {
        var area = Read(Pitch(-25, -55, 25, 55), Way(Bowl, 35, -50, 55, 50));
        var b = area.Buildings.Single();
        Assert.Equal(MapRoofs.Top.Stands, b.Roof);
        var m = Up(b);
        Assert.True(High(m, 36, 0) < High(m, 45, 0) && High(m, 45, 0) < High(m, 54, 0));
    }

    [Fact]
    public void A_hall_against_the_back_of_a_stadium_keeps_its_flat_roof()
    {
        var area = Read(Opened(80, 140, 60, 118), Pitch(-25, -55, 25, 55), Way(Bowl, 42, -50, 60, 50));
        Assert.Equal([MapRoofs.Top.Stands, MapRoofs.Top.Flat], area.Buildings.Select(b => b.Roof));
        Assert.Equal(20, area.Buildings[1].Height);
    }

    [Fact]
    public void Domes_are_round_and_hipped_roofs_slope()
    {
        var b = Read(Way("\"building:part\":\"yes\",\"height\":\"22\",\"roof:shape\":\"dome\",\"roof:height\":\"12\"", -40, -40, 40, 40)).Buildings.Single();
        var dome = Up(b);
        Assert.InRange(High(dome, 0, 0), 21.8, 22.1);
        Assert.InRange(High(dome, 20, 0), 20, 21.5);   // rounder than a slope, which would be at 16
        Assert.InRange(High(dome, 39, 0), 9.9, 14.5);
        var hip = Up(b with { Roof = MapRoofs.Named("hipped") });
        Assert.InRange(High(hip, 20, 0), 15.5, 17);
        Assert.Equal(MapRoofs.Top.Flat, MapRoofs.Named("flat"));
    }

    [Fact]
    public void A_football_field_has_a_line_every_ten_yards_when_there_is_room()
    {
        var pitch = Read(Pitch(-25, -55, 25, 55)).Pitches.Single();
        List<(Point A, Point B)> Lines(double mm, string sport = "american_football") => MapRoofs.Lines(pitch with { Sport = sport }, p => new(p.X * mm, p.Y * mm), mm);
        Assert.Equal(4 + 11, Lines(0.2).Count);
        Assert.Equal(4 + 3, Lines(0.13).Count);   // too close together: the goal lines and the middle
        Assert.Empty(Lines(0.05));
        Assert.Empty(Lines(0.2, "tennis"));
        Assert.All(Lines(0.2).Skip(4), l => Assert.Equal(10, (l.B - l.A).Length, 1));
        Assert.Equal(4 + 1 + 24, Lines(0.2, "soccer").Count);
    }

    [Fact]
    public void Pieces_on_a_stadiums_ground_are_its_stands_unless_they_are_narrow()
    {
        string Piece(double x0, double x1) => Way("\"building:part\":\"yes\",\"height\":\"40\"", x0, -50, x1, 50);
        var area = Read(Way("\"leisure\":\"stadium\"", -100, -120, 100, 120), Pitch(-25, -55, 25, 55), Piece(-70, -40), Piece(40, 48), Piece(130, 160));
        Assert.Equal([MapRoofs.Top.Stands, MapRoofs.Top.Flat, MapRoofs.Top.Flat], area.Buildings.Select(b => b.Roof));
        var m = Up(area.Buildings[0]);
        Assert.True(High(m, -42, 0) < 15 && High(m, -69, 0) > 39);
        Assert.Equal("soccer", MapRoofs.Played("lacrosse; soccer"));
    }

    [Fact]
    public void Half_of_a_stadium_from_the_other_map_is_not_put_on_top_of_it()
    {
        var area = Read(Opened(150, 220, 70, 125), Pitch(-25, -55, 25, 55));
        static List<Point> R(params double[] v) => Enumerable.Range(0, v.Length / 2).Select(i => new Point(v[2 * i], v[2 * i + 1])).ToList();
        // Cut off a little past the field, as the edge of a map tile does.
        var piece = R(-75, 20, -35, 20, -35, 62.5, 35, 62.5, 35, 20, 75, 20, 75, 110, -75, 110, -75, 20);
        CityMap.AddBuildings(area, [new([piece], 15), new([R(100, 0, 120, 0, 120, 20, 100, 20, 100, 0)], 9)]);
        Assert.Equal([15.0, 9.0], area.Buildings.Select(b => b.Height));
        Assert.Equal(MapRoofs.Top.Stands, area.Buildings[0].Roof);
    }
}
