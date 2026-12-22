using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>PLA+ in the slot's Material list, told to the printer as PLA with a type.</summary>
public class SlotMaterialTests
{
    [Theory]
    [InlineData("PLA+ 2.0", "", "PLA", "Plus 2.0")]
    [InlineData("PLA+ 2.0", "Basic", "PLA", "Plus 2.0")]
    [InlineData("PLA+ 2.0", "Plus", "PLA", "Plus 2.0")]
    [InlineData("PLA+", "Plus 2.0", "PLA", "Plus")]
    [InlineData("pla 2.0+", "", "PLA", "Plus 2.0")]
    [InlineData("PLA Plus 2.0", "", "PLA", "Plus 2.0")]
    [InlineData("PLA+ 2.0", "Go", "PLA", "Plus 2.0")]   // the last spool's type
    [InlineData("PLA", "Matte", "PLA", "Matte")]
    [InlineData("PLA-CF", "", "PLA-CF", "")]
    [InlineData("PETG", "Basic", "PETG", "Basic")]
    public void Plus_becomes_the_type(string material, string subtype, string wantMaterial, string wantSubtype) =>
        Assert.Equal((wantMaterial, wantSubtype), SlotMaterial.Split(material, subtype));

    [Fact]
    public void Listed_right_after_PLA_and_once()
    {
        Assert.Equal(new[] { "PLA", "PLA+", "PLA+ 2.0", "PETG" }, SlotMaterial.WithPlus(new[] { "PLA", "PETG" }));
        Assert.Equal(new[] { "PLA", "PLA+", "PLA+ 2.0", "PETG" }, SlotMaterial.WithPlus(SlotMaterial.WithPlus(new[] { "PLA", "PETG" })));
    }

    [Fact]
    public void A_Sunlu_plus_spool_gets_its_own_preset_not_the_high_speed_one()
    {
        var choices = new[] { "Sunlu PLA High Speed", "Sunlu PLA Plus 2.0", "Anycubic PLA" }.Select(n => (n, FilamentPicks.OfPreset(n, "PLA")));
        var spool = new LoadedFilament(0, 0, false, "PLA", "Sunlu PLA Plus 2.0", null);
        Assert.Equal("Sunlu PLA Plus 2.0", FilamentPicks.Best(FilamentPicks.Of(spool), choices, new HashSet<string>()));
    }
}
