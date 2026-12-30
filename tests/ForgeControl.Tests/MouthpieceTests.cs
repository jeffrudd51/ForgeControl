using System.IO;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;
using static ForgeControl.Tests.NewMakersTests;

namespace ForgeControl.Tests;

public class MouthpieceTests
{
    /// <summary>Whether plastic is at a point: the skins above it, by the way they face, looked up in 1 mm columns.</summary>
    sealed class Probe
    {
        readonly Dictionary<(int, int), List<(float X, float Y, float Z)[]>> _at = [];
        public Probe(Mesh m)
        {
            foreach (var t in m.Faces)
                for (var x = (int)Math.Floor(t.Min(v => v.X)); x <= (int)Math.Floor(t.Max(v => v.X)); x++)
                    for (var y = (int)Math.Floor(t.Min(v => v.Y)); y <= (int)Math.Floor(t.Max(v => v.Y)); y++)
                        (_at.TryGetValue((x, y), out var list) ? list : _at[(x, y)] = []).Add(t);
        }
        public bool Solid(double x, double y, double z)
        {
            (x, y) = (x + 0.0037, y + 0.0021);
            var turns = 0;
            foreach (var t in _at.GetValueOrDefault(((int)Math.Floor(x), (int)Math.Floor(y))) ?? [])
            {
                double S(int a, int b) => (t[b].X - t[a].X) * (y - t[a].Y) - (t[b].Y - t[a].Y) * (x - t[a].X);
                double p = S(0, 1), q = S(1, 2), r = S(2, 0), all = p + q + r;
                if (!(p > 0 && q > 0 && r > 0) && !(p < 0 && q < 0 && r < 0)) continue;
                if ((q * t[0].Z + r * t[1].Z + p * t[2].Z) / all > z) turns += all > 0 ? 1 : -1;
            }
            return turns > 0;
        }
    }

    static void Shot(string name, Mesh m)
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_TOOL_SHOTS") is not { Length: > 0 } folder) return;
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), Generators.Preview([new("m", m)], [Color.FromRgb(0x50, 0x58, 0x66)]));
    }

    /// <summary>How much faces down flatter than prints without supports, off the bed.</summary>
    static double Hangs(Mesh m) => m.Faces.Sum(t =>
    {
        double ux = t[1].X - t[0].X, uy = t[1].Y - t[0].Y, uz = t[1].Z - t[0].Z, vx = t[2].X - t[0].X, vy = t[2].Y - t[0].Y, vz = t[2].Z - t[0].Z;
        double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, size = Math.Sqrt(nx * nx + ny * ny + nz * nz);
        return size > 0 && -nz / size > Math.Sin(50 * Math.PI / 180) && t.Min(v => v.Z) > 0.4 ? size / 2 : 0;
    });

    [Theory]
    [InlineData("soprano", "even"), InlineData("alto", "even"), InlineData("alto", "warm"), InlineData("alto", "bright"), InlineData("tenor", "even"), InlineData("bari", "bright")]
    public void A_sax_mouthpiece_takes_the_neck_and_the_reed_and_is_open_right_through(string horn, string sound)
    {
        var s = Mouthpieces.Saxes.Single(x => x.Tag == horn);
        var m = Mouthpieces.Make(s, sound);
        Closed(m);
        var b = Box(m);
        Assert.Equal(0, b.Z0, 0.05);
        Assert.Equal(s.Long, b.Z1, 0.1);

        var probe = new Probe(m);
        Shot($"sax-{horn}-{sound}", m);
        if (sound == "even") Shot($"saxback-{horn}", m.Turned((x, y, z) => (-x, -y, z)));
        if (sound == "even") Shot($"saxcut-{horn}", Half(m));

        // The neck goes in, and there is a wall round it.
        var deep = Mouthpieces.SaxBore(s);
        foreach (var z in new[] { 2, deep / 2, deep - 1 })
            for (var a = 0; a < 12; a++)
            {
                double c = Math.Cos(a * Math.PI / 6), n = Math.Sin(a * Math.PI / 6);
                Assert.False(probe.Solid((s.Shank / 2 - 0.05) * c, (s.Shank / 2 - 0.05) * n, z));
                Assert.True(probe.Solid((s.Shank / 2 + 0.6) * c, (s.Shank / 2 + 0.6) * n, z), $"no wall at {a * 30} degrees, {z:0} mm up");
            }

        // The table is flat where the reed lies, then curves away to the tip opening asked for.
        double Face(double x, double z) => Enumerable.Range(0, 3000).Select(i => -s.Shank / 2 - 6 + i * 0.01).First(y => probe.Solid(x, y, z));
        var rail = s.Reed / 2 - 0.6;
        double flat = Face(0, s.Long - s.Facing * 2), near = Face(rail - 0.4, s.Long - s.Facing - 1), tip = Face(0, s.Long - 0.4);
        Assert.Equal(flat, near, 0.05);
        Assert.Equal(s.Tip, tip - flat, 0.12);
        // Rails beside the window, a rail at the tip, and nothing between them.
        var mid = s.Long - s.Facing * 0.7;
        Assert.True(probe.Solid(rail, Face(rail, mid) + 0.5, mid) && probe.Solid(-rail, Face(-rail, mid) + 0.5, mid));
        Assert.False(probe.Solid(0, flat + 1, mid));
        // Air goes from the window to the neck.
        for (var z = 1.0; z < s.Long - 6; z += 1.5) Assert.False(probe.Solid(0, z > s.Long * 0.6 ? flat + s.Tip + 1.2 : 0, z), $"blocked {z} mm up");

        Assert.True(Hangs(m) < 25, $"{Hangs(m):0} mm2 hangs");
    }

    /// <summary>The faces on one side only, to look in.</summary>
    static Mesh Half(Mesh m) { var h = new Mesh(); foreach (var t in m.Faces) if (t.All(v => v.X < 0.2)) h.Triangle((t[0].Y, -t[0].X, t[0].Z), (t[1].Y, -t[1].X, t[1].Z), (t[2].Y, -t[2].X, t[2].Z)); return h; }

    [Theory]
    [InlineData("trumpet"), InlineData("cornet"), InlineData("horn"), InlineData("trombone"), InlineData("trombonelarge"), InlineData("tuba")]
    public void A_brass_mouthpiece_has_the_cup_throat_and_shank_asked_for(string horn)
    {
        var h = Mouthpieces.Horns.Single(x => x.Tag == horn);
        var m = Mouthpieces.Make(h);
        Closed(m);
        var b = Box(m);
        Assert.Equal(h.Long, b.Z1, 0.02);
        Assert.Equal(h.Cup + 2 * h.Rim, b.X1 - b.X0, 0.05);
        var v = m.Faces.SelectMany(t => t).ToList();
        Assert.Equal(h.Shank / 2, v.Where(p => p.Z < 0.01).Max(p => Math.Sqrt(p.X * p.X + p.Y * p.Y)), 0.01);
        Assert.Equal(h.Throat / 2, v.Min(p => Math.Sqrt(p.X * p.X + p.Y * p.Y)), 0.01);
        // The shank widens by 1 in 20, and the wall is never thinner than prints well.
        Assert.Equal(h.Shank / 2 + 0.0246 * 15, v.Where(p => Math.Abs(p.Z - 15) < 0.01).Max(p => Math.Sqrt(p.X * p.X + p.Y * p.Y)), 0.01);
        foreach (var z in v.Select(p => p.Z).Distinct().Where(z => z < h.Long - h.Rim))
        {
            var r = v.Where(p => p.Z == z).Select(p => Math.Sqrt(p.X * p.X + p.Y * p.Y)).ToList();
            Assert.True(r.Max() - r.Min() > 1.15, $"{r.Max() - r.Min():0.00} mm wall {z:0} mm up");
        }
        Assert.True(Hangs(m) < 5, $"{Hangs(m):0} mm2 hangs");
        Shot("brass-" + horn, m);
    }

    [Fact]
    public void The_test_pieces_come_in_three_sizes()
    {
        foreach (var brass in new[] { false, true })
        {
            var parts = Mouthpieces.Test(16, brass);
            Assert.Equal(3, parts.Select(p => p.Group).Distinct().Count());
            foreach (var p in parts) Closed(p.Mesh);
            Shot("test-" + (brass ? "brass" : "sax"), parts.Aggregate(new Mesh(), (m, p) => m.Merge(p.Mesh)));
        }
    }

    [Fact]
    public void Every_starting_size_makes_a_mouthpiece()
    {
        foreach (var tag in Mouthpieces.Saxes.Select(s => s.Tag).Concat(Mouthpieces.Horns.Select(h => h.Tag))) Assert.InRange(Mouthpieces.Sizes.Count(s => s.For == tag), 2, 4);
        Parallel.ForEach(Mouthpieces.Sizes, z =>
        {
            var m = Mouthpieces.Saxes.FirstOrDefault(s => s.Tag == z.For) is { } sax ? Mouthpieces.Make(sax with { Tip = z.Tip, Facing = z.Facing }, "even", 0.6)
                : Mouthpieces.Make(Mouthpieces.Horns.Single(h => h.Tag == z.For) with { Cup = z.Cup, Deep = z.Deep, Throat = z.Throat, Rim = z.Rim });
            Assert.True(m.Faces.Count > 1000, z.Name);
        });
    }
}
