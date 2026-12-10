using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Filament path calibration: MultiACE's margins, and writing one slot's lengths into ace.cfg.</summary>
public class PathCalibrationTests
{
    const string Cfg = """
        [ace]
        load_length: 2100
        retract_length: 1950
        swap_retract_length: 0

        [ace_tipform]
        mode: custom

        [ace 0]
        load_length_0: 1752
        retract_length_0: 1600
        swap_retract_length_1: 140

        [gcode_macro X]
        gcode:
        """;

    [Fact]
    public void Margins_match_multiace()
    {
        // The Home U1, slot 3: measured 1834 load, 40 swap, 1834 back; saved 1984 / 140 / 1834.
        Assert.Equal(new PathLengths(1984, 140, 1834), PathCalibration.Proposed(1834, 40, 1834, encoder: true));
        Assert.Equal(new PathLengths(2034, 190, 1834), PathCalibration.Proposed(1834, 40, 1834, encoder: false));
        // The swap stays 10 mm short of the full retract.
        Assert.Equal(1590, PathCalibration.Proposed(1600, 1550, 1600, encoder: true).Swap);
    }

    [Fact]
    public void Saved_values_fall_back_to_the_defaults()
    {
        Assert.Equal(new PathLengths(1752, 1600, 1600), PathCalibration.Saved(Cfg, 0, 0));   // swap 0 = full retract
        Assert.Equal(new PathLengths(2100, 140, 1950), PathCalibration.Saved(Cfg, 0, 1));
        Assert.Equal(new PathLengths(2100, 1950, 1950), PathCalibration.Saved(Cfg, 1, 2));
    }

    [Fact]
    public void Writing_a_slot_changes_only_its_lines()
    {
        var after = PathCalibration.WithLengths(Cfg, 0, 1, new PathLengths(1913, 140, 1763));
        Assert.Equal(new PathLengths(1913, 140, 1763), PathCalibration.Saved(after, 0, 1));
        Assert.Equal(new PathLengths(1752, 1600, 1600), PathCalibration.Saved(after, 0, 0));
        Assert.Contains("[ace_tipform]\nmode: custom", after.Replace("\r\n", "\n"));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(after, "swap_retract_length_1"));
        // New lines stay inside [ace 0], before the next section.
        var text = after.Replace("\r\n", "\n");
        Assert.True(text.IndexOf("load_length_1: 1913") < text.IndexOf("[gcode_macro X]"));
    }

    [Fact]
    public void A_missing_unit_section_is_added()
    {
        var after = PathCalibration.WithLengths(Cfg, 1, 0, new PathLengths(1800, 120, 1650));
        Assert.Equal(new PathLengths(1800, 120, 1650), PathCalibration.Saved(after, 1, 0));
        Assert.Contains("[ace 1]", after);
    }
}
