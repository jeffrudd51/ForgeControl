using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class ClaudeSlicerTests
{
    static JsonObject Process() => new()
    {
        ["name"] = "0.20mm Standard @Snapmaker U1 (0.4 nozzle)",
        ["layer_height"] = "0.2",
        ["sparse_infill_density"] = "15%",
        ["enable_support"] = "0",
        ["outer_wall_speed"] = new JsonArray("200", "200"),
    };

    [Fact]
    public void Changes_go_into_the_process_as_the_slicer_writes_them()
    {
        var p = Process();
        var done = ClaudeSlicer.ApplyChanges(p, new JsonObject
        {
            ["layer_height"] = 0.12,
            ["sparse_infill_density"] = "25%",
            ["enable_support"] = true,
            ["outer_wall_speed"] = 150,
        });
        Assert.Equal("0.12", p["layer_height"]!.ToString());
        Assert.Equal("25%", p["sparse_infill_density"]!.ToString());
        Assert.Equal("1", p["enable_support"]!.ToString());
        // A per-toolhead list gets the value for every toolhead.
        Assert.Equal(new[] { "150", "150" }, p["outer_wall_speed"]!.AsArray().Select(x => x!.ToString()));
        Assert.Contains("layer_height: 0.2 → 0.12", done);
        Assert.Equal(4, done.Count);
    }

    [Fact]
    public void Unknown_or_protected_settings_are_refused()
    {
        Assert.Throws<InvalidOperationException>(() => ClaudeSlicer.ApplyChanges(Process(), new JsonObject { ["no_such_setting"] = 1 }));
        Assert.Throws<InvalidOperationException>(() => ClaudeSlicer.ApplyChanges(Process(), new JsonObject { ["name"] = "x" }));
        Assert.Throws<InvalidOperationException>(() => ClaudeSlicer.ApplyChanges(Process(), new JsonObject { ["layer_height"] = new JsonArray(0.1) }));
        Assert.Empty(ClaudeSlicer.ApplyChanges(Process(), null));
    }

    [Theory]
    [InlineData(@"C:\x\out\Benchy_plate_2.gcode", 2)]
    [InlineData(@"C:\x\out\plate_11.gcode", 11)]
    [InlineData(@"C:\x\out\Benchy.gcode", 1)]
    public void Plate_numbers_come_from_the_file_name(string file, int plate) => Assert.Equal(plate, ClaudeSlicer.PlateOf(file));
}
