using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class SlicerFilamentsTests
{
    [Fact]
    public void The_slicer_gets_each_printers_picks_by_address_with_gaps_kept()
    {
        var json = SlicerFilaments.Json(new[] { ("100.68.0.26", "Work U1", (IReadOnlyList<string?>)new string?[] { "Sunlu PETG (Claude 2026-11-02)", null, "Snapmaker PLA Silk @U1", null }) });
        var p = JsonNode.Parse(json)!["printers"]![0]!;
        Assert.Equal("100.68.0.26", p["host"]!.ToString());
        var slots = p["slots"]!.AsArray();
        Assert.Equal(4, slots.Count);   // slot i is toolhead Ti, so empty ones stay in place
        Assert.Equal("Sunlu PETG (Claude 2026-11-02)", slots[0]!.ToString());
        Assert.Null(slots[1]);
        Assert.Equal("Snapmaker PLA Silk @U1", slots[2]!.ToString());
        Assert.Null(p["colors"]);   // only when there are colours to give
    }

    [Fact]
    public void Each_slot_gets_its_spools_colour_too()
    {
        var json = SlicerFilaments.Json(new[] { ("100.68.0.26", "Work U1", (IReadOnlyList<string?>)new string?[] { "Sunlu PETG", null }) },
                                        new[] { (IReadOnlyList<string?>)new string?[] { "#FF6A2B", null } });
        var colors = JsonNode.Parse(json)!["printers"]![0]!["colors"]!.AsArray();
        Assert.Equal("#FF6A2B", colors[0]!.ToString());
        Assert.Null(colors[1]);
        Assert.Equal("#1A2B3C", SlicerFilaments.Hex(new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0x1A, 0x2B, 0x3C))));
        Assert.Null(SlicerFilaments.Hex(null));
    }
}
