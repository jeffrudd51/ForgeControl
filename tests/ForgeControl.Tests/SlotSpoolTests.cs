using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>A save in a slot must not rename the spool that was in it before.</summary>
public class SlotSpoolTests
{
    static JsonObject Aurora(string sku = "04A1B2C3D4E580") => new()
    {
        ["material"] = "PLA", ["vendor"] = "Flashforge", ["subtype"] = "High Speed Aurora", ["color"] = "C12E1F", ["sku"] = sku,
    };

    [Theory]
    [InlineData("", "Sunlu", "Plus 2.0", "#FFF13F", true)]                          // tag not read yet, another filament
    [InlineData("", "Flashforge", "High Speed Aurora", "#c12e1f", false)]           // tag not read yet, the same one
    [InlineData("", "Flashforge", "High Speed Aurora", "#000000", true)]            // the same filament in another colour
    [InlineData("04F6E7D8C9BA80", "Flashforge", "High Speed Aurora", "#C12E1F", true)]   // another chip
    [InlineData("04a1b2c3d4e580", "Sunlu", "Plus 2.0", "#FFF13F", false)]           // its own chip: a correction
    public void The_chip_decides_else_what_the_slot_holds(string chip, string brand, string type, string color, bool another) =>
        Assert.Equal(another, SlotSpool.MayBeAnother(Aurora(), chip, "PLA", brand, type, color));

    [Fact]
    public void A_record_without_a_chip_belongs_to_the_slot()
    {
        Assert.False(SlotSpool.MayBeAnother(Aurora(""), "", "PLA", "Sunlu", "Plus 2.0", "#FFF13F"));
        Assert.False(SlotSpool.MayBeAnother(null, "", "PLA", "Sunlu", "Plus 2.0", "#FFF13F"));
    }

    /// <summary>A new spool's tag was read, and nobody saved the slot: what is loaded is the new spool, not the last one.</summary>
    [Theory]
    [InlineData("04F6E7D8C9BA80", "Sunlu PLA Plus 2.0", "#00A3E0")]          // another spool's tag
    [InlineData("04A1B2C3D4E580", "Flashforge PLA High Speed Aurora", "#C12E1F")]   // the tracked spool's own tag: its record
    [InlineData("", "Flashforge PLA High Speed Aurora", "#C12E1F")]           // no tag read yet
    public void The_new_spools_tag_counts_without_a_save(string chip, string text, string color)
    {
        var p = new ViewModels.PrinterViewModel(new PrinterConfig { Name = "Forge One", Host = "10.0.0.51" });
        var ace = new JsonObject
        {
            ["aces"] = new JsonArray(new JsonObject
            {
                ["idx"] = 0, ["gate_status"] = new JsonArray(1),
                ["slots"] = new JsonArray(new JsonObject { ["index"] = 0, ["material"] = "PLA", ["brand"] = "Sunlu", ["subtype"] = "Plus 2.0", ["color"] = new JsonArray(0, 163, 224), ["uid"] = chip }),
            }),
            ["head_source"] = new JsonObject { ["0"] = new JsonObject { ["ace_index"] = 0, ["slot"] = 0, ["type"] = "PLA", ["subtype"] = "High Speed Aurora", ["brand"] = "Flashforge", ["color"] = "C12E1F" } },
            ["spool_binding"] = new JsonObject { ["0_0"] = "7" },
            ["spools"] = new JsonObject { ["7"] = Aurora() },
        };
        p.Moonraker.InjectForTests(LinkState.Online, new Dictionary<string, JsonObject> { ["ace"] = JsonNode.Parse(ace.ToJsonString())!.AsObject() }, new[] { "ace" });
        var loaded = FilamentCheck.LoadedFor(p, 0);
        Assert.Equal((text, color), (loaded.Text, SlicerFilaments.Hex(loaded.Color)));
    }

    [Fact]
    public void Basic_and_no_type_are_the_same()
    {
        var spool = Aurora();
        spool["subtype"] = "Basic";
        Assert.False(SlotSpool.MayBeAnother(spool, "", "PLA", "Flashforge", "", "#C12E1F"));
    }
}
