using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class GcodeRemapTests
{
    [Fact]
    public void Nothing_moved_gives_no_permutation() =>
        Assert.Null(GcodeRemap.Permutation(new Dictionary<int, int> { [1] = 1 }));

    [Fact]
    public void A_move_swaps_with_the_freed_head() =>
        Assert.Equal(new[] { 0, 1, 3, 2 }, GcodeRemap.Permutation(new Dictionary<int, int> { [2] = 3 }));

    [Fact]
    public void A_fifth_colour_moves_onto_a_free_head() =>
        // T4 (a 5th filament) prints on head 2; T2's number is pushed past the heads, so it isn't used.
        Assert.Equal(new[] { 0, 1, 4, 3, 2 }, GcodeRemap.Permutation(new Dictionary<int, int> { [4] = 2 }));

    [Fact]
    public void Two_filaments_on_one_head_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => GcodeRemap.Permutation(new Dictionary<int, int> { [0] = 2, [1] = 2 }));

    [Fact]
    public void A_head_the_printer_lacks_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => GcodeRemap.Permutation(new Dictionary<int, int> { [0] = 4 }));

    [Fact]
    public void Apply_renumbers_tools_temperatures_and_filament_lists_but_not_moves()
    {
        var src = Path.GetTempFileName();
        var dst = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(src, new[]
            {
                "; filament: 1,3",
                "T2",
                "M104 S220 T2",
                "G1 X10 Y10 E2 ; T2 stays in a comment on a move",
                "; CONFIG_BLOCK_START",
                "; filament_type = PLA;PLA;PETG;PLA",
                "; CONFIG_BLOCK_END",
            });

            var used = GcodeRemap.Apply(src, dst, new[] { 0, 1, 3, 2 });

            Assert.Equal(new HashSet<int> { 2 }, used);
            Assert.Equal(new[]
            {
                "; filament: 1,4",
                "T3",
                "M104 S220 T3",
                "G1 X10 Y10 E2 ; T2 stays in a comment on a move",
                "; CONFIG_BLOCK_START",
                "; filament_type = PLA;PLA;PLA;PETG",
                "; CONFIG_BLOCK_END",
            }, File.ReadAllLines(dst));
        }
        finally
        {
            File.Delete(src);
            File.Delete(dst);
        }
    }

    [Fact]
    public void Apply_moves_the_start_codes_head_preparation_and_pressure_advance_too()
    {
        var src = Path.GetTempFileName();
        var dst = Path.GetTempFileName();
        try
        {
            // A plate sliced for T0 only: the start code prepares just that head.
            File.WriteAllLines(src, new[]
            {
                "SM_PRINT_AUTO_FEED EXTRUDER=0",
                "SM_PRINT_FLOW_CALIBRATE EXTRUDER=0",
                "SM_PRINT_EXTRUDER_PREHEAT EXTRUDER=0 TEMP=140",
                "SET_PRESSURE_ADVANCE ADVANCE=0.02 EXTRUDER=extruder; Override pressure advance value",
                "T0",
            });

            GcodeRemap.Apply(src, dst, GcodeRemap.Permutation(new Dictionary<int, int> { [0] = 2 })!);

            Assert.Equal(new[]
            {
                "SM_PRINT_AUTO_FEED EXTRUDER=2",
                "SM_PRINT_FLOW_CALIBRATE EXTRUDER=2",
                "SM_PRINT_EXTRUDER_PREHEAT EXTRUDER=2 TEMP=140",
                "SET_PRESSURE_ADVANCE ADVANCE=0.02 EXTRUDER=extruder2; Override pressure advance value",
                "T2",
            }, File.ReadAllLines(dst));
        }
        finally
        {
            File.Delete(src);
            File.Delete(dst);
        }
    }
}
