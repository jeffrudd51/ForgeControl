using ForgeControl.Services;
using Xunit;
using static ForgeControl.Tests.NewMakersTests;

namespace ForgeControl.Tests;

public class ShelfLegsTests
{
    [Theory]
    [InlineData("braces"), InlineData("cross"), InlineData("honeycomb"), InlineData("scroll")]
    public void The_board_slides_through_and_the_leg_is_one_piece(string look)
    {
        foreach (var b in ShelfLegs.Boards.Where(b => b.Tag.Length > 0))
            foreach (var high in new[] { 90.0, 125, 200 })
            {
                var made = ShelfLegs.Make(new(b.Thick, b.Deep, high, look));
                Assert.Equal(2 * (high + 7) + 6 <= 262 ? 2 : 1, made.Count);
                Assert.Equal(made.Count, made.Parts.Select(p => p.Group).Distinct().Count());
                foreach (var p in made.Parts) Closed(p.Mesh);
                var box = Box(made.Parts[0].Mesh);
                Assert.Equal((0.0, 25.0), (Math.Round(box.Z0, 3), Math.Round(box.Z1, 3)));
                Assert.InRange(made.Across, b.Deep + 14, 266);
                // The board's top is where the shelf height says, its slot goes right through, and something carries it below.
                bool Solid(double x, double y) => Through(made.Parts[0].Mesh, x, y);
                foreach (var x in new[] { -b.Deep / 2 + 0.3, 0.1, b.Deep / 2 - 0.3 })
                {
                    foreach (var y in new[] { high - 0.4, high - b.Thick / 2, high - b.Thick + 0.1 }) Assert.False(Solid(x, y), $"{look} {b.Tag} {high}: {x} {y}");
                    Assert.True(Solid(x, high - b.Thick - 3)); Assert.True(Solid(x, high + 4));
                }
                Assert.True(Solid(0.1, 4));
                // One piece: nothing of it stands loose.
                Assert.Equal(1, Pieces(made.Parts[0].Mesh));
            }
    }

    [Theory]
    [InlineData(480, 184, false), InlineData(700, 140, true), InlineData(200, 235, true)]
    public void A_printed_boards_pieces_lock_together_inside_a_leg(double length, double deep, bool inlay)
    {
        var count = ShelfLegs.Pieces(length);
        Assert.Equal((int)Math.Ceiling(length / 240), count);
        var all = Enumerable.Range(0, count).Select(i => ShelfLegs.MakeBoard(new(length, deep, 19, i, inlay))).ToList();
        double one = length / count;
        for (var i = 0; i < count; i++)
        {
            Assert.Equal(inlay ? 2 : 1, all[i].Count);
            foreach (var p in all[i]) Closed(p.Mesh);
            var box = Box(all[i][0].Mesh);
            Assert.Equal(19, box.Z1, 2); Assert.InRange(box.Y1 - box.Y0, deep - 0.1, deep + 0.1);
            // It fits the bed, and only a piece with a next one has dovetails.
            Assert.InRange(box.X1, one - 0.1, 250); Assert.Equal(i < count - 1, box.X1 > one + 8);
        }
        // Side by side at the joint no point is in both, and little is in neither: they fit, and can't pull apart.
        for (var i = 0; i + 1 < count; i++)
        {
            int neither = 0, points = 0, caught = 0;
            for (var y = -deep / 2 + 1; y < deep / 2 - 1; y += 1.3)
                for (var x = -1.0; x < 11; x += 1.1)
                {
                    bool a = Through(all[i][0].Mesh, one + x, y), b = Through(all[i + 1][0].Mesh, x, y);
                    Assert.False(a && b, $"both at {x} {y}");
                    points++; if (!a && !b) neither++; if (a && x > 8) caught++;
                }
            Assert.True(neither < points * 0.06 && caught > 0, $"{neither} of {points}");
        }
        // The joint and its dovetails are inside the leg's width.
        Assert.True(new ShelfLegs.Spec().Wide >= 2 * 9 + 6);
    }

    [Fact]
    public void Sizes_that_cannot_work_are_refused()
    {
        Assert.Throws<InvalidOperationException>(() => ShelfLegs.Make(new(Deep: 260)));
        Assert.Throws<InvalidOperationException>(() => ShelfLegs.Make(new(High: 40)));
        Assert.Throws<InvalidOperationException>(() => ShelfLegs.Make(new(High: 270)));
    }

    /// <summary>Whether a line up through the leg meets it (it is the same all the way up).</summary>
    static bool Through(Mesh m, double x, double y)
    {
        (x, y) = (x + 0.0137, y + 0.0071);
        return m.Faces.Any(t =>
        {
            double S(int a, int b) => (t[b].X - t[a].X) * (y - t[a].Y) - (t[b].Y - t[a].Y) * (x - t[a].X);
            double p = S(0, 1), q = S(1, 2), r = S(2, 0);
            return (p > 0 && q > 0 && r > 0) || (p < 0 && q < 0 && r < 0);
        });
    }

    static int Pieces(Mesh m)
    {
        var up = new Dictionary<(float, float, float), (float, float, float)>();
        (float, float, float) Root((float, float, float) v) { while (up.TryGetValue(v, out var p) && p != v) v = p; return v; }
        var faces = m.Faces.ToList();
        foreach (var t in faces) for (var k = 0; k < 3; k++) { var (a, b) = (Root(t[0]), Root(t[k])); up.TryAdd(a, a); up.TryAdd(b, b); if (a != b) up[b] = a; }
        // Its walls in the middle slab; a hole's wall is joined to the outline by the flat faces.
        return faces.Where(t => t.Max(v => v.Z) - t.Min(v => v.Z) > 1).Select(t => Root(t[0])).Distinct().Count();
    }
}
