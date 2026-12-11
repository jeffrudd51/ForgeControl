using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

public class OverhangTests
{
    /// <summary>A "T": a stem with a crossbar over it, so the crossbar's underside prints in the air.</summary>
    static Mesh T() => new Mesh().Box(0, 0, 0, 10, 10, 20).Box(0, 0, 20, 40, 10, 30);

    [Fact]
    public void A_model_with_a_big_overhang_needs_supports()
    {
        Assert.True(Overhang.DownFacing(T()) >= 0.01, $"the T's down-facing surface is {Overhang.DownFacing(T()):P1} of it");
        Assert.True(Overhang.NeedsSupports(T()));
        Assert.Contains("tree supports", Overhang.Line(T()));
    }

    [Fact]
    public void A_plain_box_needs_none()
    {
        var box = new Mesh().Box(0, 0, 0, 20, 20, 20);
        Assert.True(Overhang.DownFacing(box) < 0.01, $"the box's down-facing surface is {Overhang.DownFacing(box):P1} of it");
        Assert.False(Overhang.NeedsSupports(box));
        Assert.Equal("No supports needed.", Overhang.Line(box));
    }

    [Fact]
    public void A_model_is_sliced_with_tree_supports()
    {
        var process = new JsonObject();
        Generators.ModelProcess(process);
        Assert.Equal("1", process["enable_support"]?.ToString());
        Assert.Equal("tree(auto)", process["support_type"]?.ToString());
        Assert.Equal("45", process["support_threshold_angle"]?.ToString());
        Assert.Equal("0", process["support_on_build_plate_only"]?.ToString());
        Assert.Equal("outer_only", process["brim_type"]?.ToString());
        Assert.Equal("5", process["brim_width"]?.ToString());
    }
}
