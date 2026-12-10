using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Cutting a too-big model into pieces that fit, with pin holes across each cut.</summary>
public class MeshSplitTests
{
    static TriMesh Box(double x0, double y0, double z0, double x1, double y1, double z1, TriMesh? into = null)
    {
        var m = into ?? new TriMesh();
        var b = m.V.Count;
        foreach (var (x, y, z) in new[] { (x0, y0, z0), (x1, y0, z0), (x1, y1, z0), (x0, y1, z0), (x0, y0, z1), (x1, y0, z1), (x1, y1, z1), (x0, y1, z1) })
            m.Add(x, y, z);
        int[][] f = { new[] { 0, 2, 1 }, new[] { 0, 3, 2 }, new[] { 4, 5, 6 }, new[] { 4, 6, 7 }, new[] { 0, 1, 5 }, new[] { 0, 5, 4 },
                      new[] { 1, 2, 6 }, new[] { 1, 6, 5 }, new[] { 2, 3, 7 }, new[] { 2, 7, 6 }, new[] { 3, 0, 4 }, new[] { 3, 4, 7 } };
        foreach (var t in f) m.T.Add(new[] { b + t[0], b + t[1], b + t[2] });
        return m;
    }

    /// <summary>A square tube along X: outer 60 mm (a cut across it has a hole in the middle).</summary>
    static TriMesh Tube(double length, double wall = 15)
    {
        var m = new TriMesh();
        // Outer and inner square rings at both ends.
        double[][] ring = { new[] { 0.0, 0 }, new[] { 60.0, 0 }, new[] { 60.0, 60 }, new[] { 0.0, 60 } };
        double[][] inner = { new[] { wall, wall }, new[] { 60 - wall, wall }, new[] { 60 - wall, 60 - wall }, new[] { wall, 60 - wall } };
        int O(int end, int i) => end * 8 + i;
        int I(int end, int i) => end * 8 + 4 + i;
        foreach (var x in new[] { 0.0, length })
        {
            foreach (var p in ring) m.Add(x, p[0], p[1]);
            foreach (var p in inner) m.Add(x, p[0], p[1]);
        }
        for (var i = 0; i < 4; i++)
        {
            var n = (i + 1) % 4;
            // Outside walls face out, inside walls face in (towards the hole's middle).
            m.T.Add(new[] { O(0, i), O(0, n), O(1, n) }); m.T.Add(new[] { O(0, i), O(1, n), O(1, i) });
            m.T.Add(new[] { I(0, i), I(1, n), I(0, n) }); m.T.Add(new[] { I(0, i), I(1, i), I(1, n) });
            // End faces (ring between outer and inner): x=0 faces -X, x=length faces +X.
            m.T.Add(new[] { O(0, i), I(0, n), O(0, n) }); m.T.Add(new[] { O(0, i), I(0, i), I(0, n) });
            m.T.Add(new[] { O(1, i), O(1, n), I(1, n) }); m.T.Add(new[] { O(1, i), I(1, n), I(1, i) });
        }
        return m;
    }

    static double Volume(TriMesh m) => m.T.Sum(t =>
    {
        var (a, b, c) = (m.V[t[0]], m.V[t[1]], m.V[t[2]]);
        return (a[0] * (b[1] * c[2] - b[2] * c[1]) - a[1] * (b[0] * c[2] - b[2] * c[0]) + a[2] * (b[0] * c[1] - b[1] * c[0])) / 6;
    });

    [Fact]
    public void Test_shapes_are_closed_solids()
    {
        Assert.True(MeshSplit.IsClosed(Box(0, 0, 0, 10, 10, 10)));
        Assert.True(MeshSplit.IsClosed(Tube(100)));
        Assert.True(Volume(Tube(100)) > 0);
    }

    [Fact]
    public void A_long_bar_is_cut_in_two_with_pins()
    {
        var bar = Box(0, 0, 0, 400, 60, 40);
        var pieces = MeshSplit.Split(bar, new[] { 270.0, 270, 270 }, 10, out var pins, out var why);
        Assert.Null(why);
        Assert.NotNull(pieces);
        Assert.Equal(2, pieces!.Count);
        Assert.All(pieces, p => Assert.True(MeshSplit.IsClosed(p)));
        Assert.All(pieces, p => { var (mn, mx) = p.Bounds(); Assert.True(mx[0] - mn[0] <= 270); });
        Assert.InRange(pins, 1, 4);
        // Same solid, less the pin holes.
        // (Each hole is a 24-sided prism, a touch smaller than a true circle.)
        var holes = pins * 2 * 12 * Math.Pow(MeshSplit.HoleD / 2, 2) * Math.Sin(2 * Math.PI / 24) * MeshSplit.PocketDepth;
        Assert.Equal(Volume(bar) - holes, pieces.Sum(Volume), 0);
    }

    [Fact]
    public void A_cut_through_a_tube_keeps_its_hole()
    {
        var tube = Tube(500);
        var pieces = MeshSplit.Split(tube, new[] { 270.0, 270, 270 }, 10, out var pins, out var why);
        Assert.True(why == null, $"[{MeshSplit.LastFailure}] {why}");
        Assert.Equal(2, pieces!.Count);
        Assert.All(pieces, p => Assert.True(MeshSplit.IsClosed(p)));
        // A 15 mm wall has room for pins.
        Assert.InRange(pins, 1, 4);
        var holes = pins * 2 * 12 * Math.Pow(MeshSplit.HoleD / 2, 2) * Math.Sin(2 * Math.PI / 24) * MeshSplit.PocketDepth;
        Assert.Equal(Volume(tube) - holes, pieces.Sum(Volume), 1);
    }

    [Fact]
    public void A_thin_walled_tube_is_cut_without_pins()
    {
        // 8 mm has no room for a 5.4 mm hole with 2.5 mm round it: still a clean cut, just no pins.
        var tube = Tube(500, 8);
        var pieces = MeshSplit.Split(tube, new[] { 270.0, 270, 270 }, 10, out var pins, out var why);
        Assert.True(why == null, $"[{MeshSplit.LastFailure}] {why}");
        Assert.Equal(2, pieces!.Count);
        Assert.All(pieces, p => Assert.True(MeshSplit.IsClosed(p)));
        Assert.Equal(0, pins);
        Assert.Equal(Volume(tube), pieces.Sum(Volume), 1);
    }

    [Fact]
    public void A_block_too_big_every_way_becomes_eight()
    {
        var block = Box(0, 0, 0, 300, 300, 300);
        var pieces = MeshSplit.Split(block, new[] { 270.0, 270, 270 }, 10, out var pins, out var why);
        Assert.Null(why);
        Assert.Equal(8, pieces!.Count);
        Assert.All(pieces, p => Assert.True(MeshSplit.IsClosed(p)));
        Assert.True(pins >= 3);
    }

    [Fact]
    public void Pins_are_closed_cylinders()
    {
        var pins = MeshSplit.Pins(5);
        Assert.True(MeshSplit.IsClosed(pins));
        Assert.True(Volume(pins) > 0);
    }
}
