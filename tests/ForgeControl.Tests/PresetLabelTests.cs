using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>A slicer preset's name → the slot's type, so the printer's label matches what's sliced.</summary>
public class PresetLabelTests
{
    [Theory]
    [InlineData("Flashforge HS PLA Aurora (Claude 2026-11-03)", "Flashforge", "PLA", "High Speed Aurora")]
    [InlineData("Flashforge HS PETG Metallic Gold (Claude 2026-11-30)", "Flashforge", "PETG", "High Speed Metallic Gold")]
    [InlineData("Anycubic PLA (Claude 2026-11-03)", "Anycubic", "PLA", "Basic")]
    [InlineData("Anycubic PLA Silk (Claude 2026-11-03)", "Anycubic", "PLA", "Silk")]
    [InlineData("Snapmaker PLA Basic @U1", "Snapmaker", "PLA", "Basic")]
    [InlineData("Generic PLA High Speed @U1 0.4 nozzle", "Generic", "PLA", "High Speed")]
    [InlineData("Sunlu PETG (Claude 2026-10-31)", "SUNLU", "PETG", "Basic")]
    [InlineData("Sunlu PLA Plus 2.0", "Sunlu", "PLA", "Plus 2.0")]
    [InlineData("SUNLU PLA+ 2.0 @System", "SUNLU", "PLA", "Plus 2.0")]
    [InlineData("SUNLU Silk PLA+ @System", "SUNLU", "PLA", "Silk Plus")]
    public void Type_from_the_preset_name(string name, string brand, string material, string subtype) =>
        Assert.Equal(subtype, PresetLabel.Subtype(name, brand, material));
}
