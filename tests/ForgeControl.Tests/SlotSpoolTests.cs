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

    [Fact]
    public void Basic_and_no_type_are_the_same()
    {
        var spool = Aurora();
        spool["subtype"] = "Basic";
        Assert.False(SlotSpool.MayBeAnother(spool, "", "PLA", "Flashforge", "", "#C12E1F"));
    }
}
