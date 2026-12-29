using System.IO;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;
using static ForgeControl.Tests.NewMakersTests;

namespace ForgeControl.Tests;

public class BricksTests
{
    /// <summary>Whether plastic is at a point: the skins above it, by the way they face.</summary>
    static bool Solid(Mesh m, double x, double y, double z)
    {
        (x, y) = (x + 0.0037, y + 0.0021);
        var turns = 0;
        foreach (var t in m.Faces)
        {
            double S(int a, int b) => (t[b].X - t[a].X) * (y - t[a].Y) - (t[b].Y - t[a].Y) * (x - t[a].X);
            double p = S(0, 1), q = S(1, 2), r = S(2, 0), all = p + q + r;
            if (!(p > 0 && q > 0 && r > 0) && !(p < 0 && q < 0 && r < 0)) continue;
            if ((q * t[0].Z + r * t[1].Z + p * t[2].Z) / all > z) turns += all > 0 ? 1 : -1;
        }
        return turns > 0;
    }

    [Theory]
    [InlineData("brick", 4, 2), InlineData("brick", 1, 1), InlineData("brick", 1, 4), InlineData("brick", 6, 1), InlineData("plate", 4, 4), InlineData("plate", 1, 2), InlineData("tile", 2, 2)]
    [InlineData("slope", 1, 2), InlineData("slope", 4, 2), InlineData("round", 1, 1), InlineData("round", 2, 2), InlineData("roundplate", 1, 1), InlineData("base", 8, 8)]
    public void A_brick_is_closed_in_size_and_takes_the_studs_of_the_one_below(string kind, int across, int deep)
    {
        var p = new Bricks.Part(kind, across, deep);
        var m = Bricks.Make(p, 0.06);
        Closed(m);
        var b = Box(m);
        Assert.Equal(across * 8 - 0.2, b.X1 - b.X0, 0.05);
        Assert.Equal(deep * 8 - 0.2, b.Y1 - b.Y0, 0.05);
        Assert.Equal(0, b.Z0, 3);
        Assert.Equal(p.High + (kind == "tile" ? 0 : 1.7), b.Z1, 2);
        if (Environment.GetEnvironmentVariable("FORGECONTROL_TOOL_SHOTS") is { Length: > 0 } folder)
        {
            File.WriteAllBytes(Path.Combine(folder, $"brick-{kind}-{across}x{deep}.png"), Generators.Preview([new("b", m)], [Color.FromRgb(0xE0, 0x5A, 0x20)]));
            File.WriteAllBytes(Path.Combine(folder, $"under-{kind}-{across}x{deep}.png"), Generators.Preview([new("b", m.Turned((x, y, z) => (x, -y, 12 - z)))], [Color.FromRgb(0xE0, 0x5A, 0x20)]));
        }
        if (kind == "base") return;

        // Every stud of a brick below goes in, and is held from at least three sides.
        for (var i = 0; i < across; i++)
            for (var j = 0; j < deep; j++)
            {
                double x = (i - (across - 1) / 2.0) * 8, y = (j - (deep - 1) / 2.0) * 8;
                var held = 0;
                for (var a = 0; a < 48; a++)
                {
                    double c = Math.Cos(a * Math.PI / 24), s = Math.Sin(a * Math.PI / 24);
                    foreach (var z in new[] { 0.15, 1.5 }) Assert.False(Solid(m, x + 2.38 * c, y + 2.38 * s, z), $"{p.Name} stud {i},{j} hits at {a * 7.5} degrees, {z} mm up");
                    if (Solid(m, x + 2.56 * c, y + 2.56 * s, 1.0) && !Solid(m, x + 2.56 * Math.Cos((a - 1) * Math.PI / 24), y + 2.56 * Math.Sin((a - 1) * Math.PI / 24), 1.0)) held++;
                }
                Assert.True(held >= 3 || across == 1 && deep == 1, $"stud {i},{j} is held {held} times");
            }
    }

    [Fact]
    public void A_looser_fit_grips_less() =>
        Assert.True(Volume(Bricks.Make(new("brick", 4, 2), 0.2)) < Volume(Bricks.Make(new("brick", 4, 2), 0)));

    static double Volume(Mesh m) => m.Faces.Sum(t => (double)t[0].X * (t[1].Y * t[2].Z - t[1].Z * t[2].Y) - (double)t[0].Y * (t[1].X * t[2].Z - t[1].Z * t[2].X) + (double)t[0].Z * (t[1].X * t[2].Y - t[1].Y * t[2].X)) / 6;

    [Fact]
    public void A_parts_list_gives_the_plain_parts_by_color_and_counts_the_rest()
    {
        var list = Bricks.Read(new StringReader("Part,Color,Quantity,Is Spare\n3001,4,10,False\n\"3001\",4,2,False\n3070b,0,3,False\n973c01,4,5,False\n3040b,15,4,False\n3024,0,1,True\nnonsense\n"));
        Assert.Equal((24, 5, 19), (list.Pieces, list.Other, list.Can));
        Assert.Equal(12, list.Lines.Single(l => l.Part == new Bricks.Part("brick", 4, 2)).Count);
        Assert.Equal("15", list.Lines.Single(l => l.Part.Kind == "slope").Color);
        Assert.Contains("Quantity", Assert.Throws<InvalidOperationException>(() => Bricks.Read(new StringReader("Name,Price\nx,1\n"))).Message);
        Assert.Null(Bricks.OfNumber("3626c"));   // a head
        Assert.Equal(new Bricks.Part("plate", 8, 4), Bricks.OfNumber("3035"));
    }

    [Fact]
    public void Bricks_go_on_as_many_plates_as_they_need_and_none_touch()
    {
        var parts = Bricks.SetOut([(new("brick", 4, 2), 100), (new("plate", 1, 1), 30)], 0.06, plate: 120);
        Assert.True(parts.Count > 1);
        Assert.Equal(parts.Count, parts.Select(p => p.Group).Distinct().Count());
        var one = Bricks.Make(new("brick", 4, 2)).Triangles * 100 + Bricks.Make(new("plate", 1, 1)).Triangles * 30;
        Assert.Equal(one, parts.Sum(p => p.Mesh.Triangles));
        foreach (var p in parts) { var b = Box(p.Mesh); Assert.True(b.X1 - b.X0 <= 120 && b.Y1 - b.Y0 <= 120); }
    }
}
