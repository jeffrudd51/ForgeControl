using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class OnePlateTests
{
    static void Check(double bed, IReadOnlyList<(double W, double D, bool MayTurn)> sizes, List<OnePlate.Spot> spots)
    {
        var boxes = sizes.Zip(spots, (s, p) => (p.X, p.Y, W: p.Turned ? s.D : s.W, D: p.Turned ? s.W : s.D)).ToList();
        Assert.All(boxes, b => Assert.True(b.X >= 1 && b.Y >= 1 && b.X + b.W <= bed - 1 && b.Y + b.D <= bed - 1));
        for (var i = 0; i < boxes.Count; i++)
            for (var j = i + 1; j < boxes.Count; j++)
            {
                var (a, b) = (boxes[i], boxes[j]);
                Assert.True(a.X + a.W + 5.99 <= b.X || b.X + b.W + 5.99 <= a.X || a.Y + a.D + 5.99 <= b.Y || b.Y + b.D + 5.99 <= a.Y, $"{i} and {j} are too close");
            }
        Assert.All(sizes.Zip(spots), x => Assert.True(x.First.MayTurn || !x.Second.Turned));
    }

    [Theory]
    [InlineData(200, 142, 210, 57)]   // a wide panel and its stand
    [InlineData(133, 208, 143, 57)]   // a tall one: the stand has to turn
    [InlineData(100, 75, 110, 50)]
    public void A_panel_its_stand_and_the_tower_share_the_bed(double w, double d, double standW, double standD)
    {
        var sizes = new List<(double, double, bool)> { (w, d, false), (standW, standD, true), OnePlate.TowerSize(30, 5, true, 1) };
        var spots = OnePlate.Pack(271, 271, sizes);
        Assert.NotNull(spots);
        Check(271, sizes, spots);
    }

    [Fact]
    public void Too_much_for_one_plate_is_said() =>
        Assert.Null(OnePlate.Pack(270, 270, [(220, 220, false), (220, 70, true), (40, 70, false)]));

    [Fact]
    public void Many_small_ones_fit_too()
    {
        var sizes = Enumerable.Repeat((40.0, 40.0, true), 20).ToList();
        Check(270, sizes, OnePlate.Pack(270, 270, sizes)!);
    }

    [Fact]
    public void The_note_names_what_was_left_out()
    {
        var made = new GeneratedPrint("Photo", "", "", 1, 1);
        Assert.Equal("", made.LeftOutNote);
        Assert.StartsWith(" Not in this print: stand.", (made with { LeftOut = ["stand"] }).LeftOutNote);
    }
}
