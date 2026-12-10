using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class NameCleanerTests
{
    [Theory]
    [InlineData("Cube_PLA_7.9g_13m58s", "Cube")]
    [InlineData("Not so XL Female Nutcracker snapmaker-orca PLA 296.3g 8h51m", "Not so XL Female Nutcracker")]
    [InlineData("PETG Spool Holder", "PETG Spool Holder")]
    [InlineData("7mm Spacing Tool_0.2mm", "7mm Spacing Tool")]
    [InlineData("cone (1)", "cone")]
    [InlineData("VaultTecCoaster (AMS)", "VaultTecCoaster (AMS)")]
    public void Clean_removes_what_the_slicer_added(string raw, string expected) =>
        Assert.Equal(expected, NameCleaner.Clean(raw));

    [Fact]
    public void JobName_adds_the_plate_and_drops_toolhead_moves() =>
        Assert.Equal("Not So XL Male Nutcracker 2026 · Plate 10",
            NameCleaner.JobName("Not_So_XL_Male_Nutcracker_2026_plate_10_T1toT2.gcode"));

    [Fact]
    public void SuffixNote_describes_toolhead_moves() =>
        Assert.Equal("T1→T2, T3→T0", NameCleaner.SuffixNote("Grips_T1toT2_T3toT0.gcode"));

    [Fact]
    public void For_suffix_only_counts_for_known_printers()
    {
        // No printers are set up in the tests, so "_for_bike" stays part of the name.
        var (stem, forPrinter, _) = NameCleaner.SplitSuffixes("Hook_for_bike.gcode");
        Assert.Equal("Hook_for_bike", stem);
        Assert.Null(forPrinter);
    }
}
