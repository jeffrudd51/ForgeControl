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
        var process = new JsonObject { ["layer_height"] = "0.12" };
        Generators.ModelProcess(process);
        Assert.Equal("1", process["enable_support"]?.ToString());
        Assert.Equal("tree(auto)", process["support_type"]?.ToString());
        Assert.Equal("0", process["support_on_build_plate_only"]?.ToString());
        Assert.Equal("outer_only", process["brim_type"]?.ToString());
        Assert.Equal("5", process["brim_width"]?.ToString());
    }

    /// <summary>Supports that let go: a gap of whole layers (2 x 0.12 = 0.24), 0.8 mm at the side, and 35 degrees.</summary>
    [Fact]
    public void The_supports_are_loose_enough_to_come_off()
    {
        var fine = new JsonObject { ["layer_height"] = "0.12" };
        Generators.ModelProcess(fine);
        Assert.Equal("35", fine["support_threshold_angle"]?.ToString());
        Assert.Equal("0.24", fine["support_top_z_distance"]?.ToString());
        Assert.Equal("0.24", fine["support_bottom_z_distance"]?.ToString());
        Assert.Equal("0.8", fine["support_object_xy_distance"]?.ToString());

        // 0.2 mm layers need one layer for the same 0.2 mm gap; without a layer height, 0.2 is the least.
        foreach (var layer in new JsonNode[] { JsonValue.Create("0.2"), JsonValue.Create("") })
        {
            var thick = new JsonObject { ["layer_height"] = layer };
            Generators.ModelProcess(thick);
            Assert.Equal("0.2", thick["support_top_z_distance"]?.ToString());
            Assert.Equal("0.2", thick["support_bottom_z_distance"]?.ToString());
        }
    }
}
