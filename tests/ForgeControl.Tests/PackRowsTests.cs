using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Laying a plate's models out in rows on the U1's bed (for plates made for a bigger printer).</summary>
public class PackRowsTests
{
    [Fact]
    public void Models_that_fit_are_laid_out_without_overlapping()
    {
        var sizes = new List<(int, double, double)> { (0, 240, 150), (1, 25, 35), (2, 25, 35), (3, 120, 80) };
        var spots = ProjectConverter.PackRows(sizes, 270, 270);
        Assert.NotNull(spots);
        Assert.Equal(4, spots!.Count);
        var boxes = spots.Select(s => { var (_, w, d) = sizes[s.I]; return (X0: s.X, Y0: s.Y, X1: s.X + w, Y1: s.Y + d); }).ToList();
        Assert.All(boxes, b => Assert.True(b.X0 >= 0 && b.Y0 >= 0 && b.X1 <= 270 && b.Y1 <= 270));
        for (var a = 0; a < boxes.Count; a++)
            for (var b = a + 1; b < boxes.Count; b++)
                Assert.False(boxes[a].X0 < boxes[b].X1 && boxes[a].X1 > boxes[b].X0 && boxes[a].Y0 < boxes[b].Y1 && boxes[a].Y1 > boxes[b].Y0);
    }

    [Fact]
    public void Models_that_dont_all_fit_are_packed_as_far_as_they_go()
    {
        // Legs and two feet from a plate made for a 350 mm bed: they don't all go on a 270 mm one.
        var sizes = new List<(int, double, double)> { (0, 240, 149), (1, 92, 177), (2, 92, 177) };
        Assert.Null(ProjectConverter.PackRows(sizes, 270, 270));
        var some = ProjectConverter.PackRows(sizes, 270, 270, partial: true)!;
        Assert.InRange(some.Count, 1, 2);
    }

    [Fact]
    public void Models_are_kept_back_from_the_edge_for_a_brim()
    {
        var spots = ProjectConverter.PackRows(new List<(int, double, double)> { (0, 100, 100), (1, 60, 40) }, 270, 270)!;
        Assert.All(spots, s => Assert.True(s.X >= 5 && s.Y >= 5));
    }

    [Fact]
    public void A_model_almost_as_big_as_the_bed_still_fits()
    {
        var spots = ProjectConverter.PackRows(new List<(int, double, double)> { (0, 264.4, 241) }, 270, 270);
        Assert.Single(spots!);
    }
}