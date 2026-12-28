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

    [Theory]
    [InlineData(0, 0)] [InlineData(0, 1)] [InlineData(0, 2)] [InlineData(0, 3)]
    [InlineData(1, 1)] [InlineData(2, 2)] [InlineData(3, 3)] [InlineData(2, 0)] [InlineData(1, 3)]
    public void A_test_prints_on_the_picked_head_whichever_it_was_sliced_for(int sliced, int head)
    {
        var src = Path.GetTempFileName();
        var dst = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(src, new[] { $"; filament: {sliced + 1}", $"T{sliced}", $"M104 S240 T{sliced}", $"SM_PRINT_AUTO_FEED EXTRUDER={sliced}", "G1 X1 Y2 E.1" });
            GcodeRemap.OnHead(src, dst, head);
            Assert.Equal(new[] { $"; filament: {head + 1}", $"T{head}", $"M104 S240 T{head}", $"SM_PRINT_AUTO_FEED EXTRUDER={head}", "G1 X1 Y2 E.1" }, File.ReadAllLines(dst));
        }
        finally { File.Delete(src); File.Delete(dst); }
    }

    [Theory]
    [InlineData("T0\nT2\n")]
    [InlineData("G28\n")]
    public void A_test_on_two_heads_or_none_isnt_guessed_at(string gcode)
    {
        var src = Path.GetTempFileName();
        try
        {
            File.WriteAllText(src, gcode);
            Assert.Throws<InvalidOperationException>(() => GcodeRemap.OnHead(src, src + ".out", 1));
            Assert.False(File.Exists(src + ".out"));
        }
        finally { File.Delete(src); }
    }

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
    public void A_one_filament_plate_moved_to_head_2_records_it_on_head_2()
    {
        var src = Path.GetTempFileName();
        var dst = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(src, new[]
            {
                "T0",
                "; CONFIG_BLOCK_START",
                "; filament_type = PLA",
                "; filament_colour = #D9541E",
                "; filament_settings_id = \"Anycubic PLA\"",
                "; nozzle_temperature = 220",
                "; filament used [g] = 12.5",
                "; CONFIG_BLOCK_END",
            });

            GcodeRemap.Apply(src, dst, GcodeRemap.Permutation(new Dictionary<int, int> { [0] = 2 })!, padShortLists: true);

            var lines = File.ReadAllLines(dst);
            Assert.Contains("T2", lines);
            // One entry per head, so the lists move with the tool changes: head 3 holds the filament, the rest nothing.
            Assert.Contains("; filament_type = PLA;PLA;PLA;PLA", lines);
            Assert.Contains("; filament_colour = #D9541E;#D9541E;#D9541E;#D9541E", lines);
            Assert.Contains("; filament_settings_id = \"Anycubic PLA\";\"Anycubic PLA\";\"Anycubic PLA\";\"Anycubic PLA\"", lines);
            Assert.Contains("; nozzle_temperature = 220,220,220,220", lines);
            Assert.Contains("; filament used [g] = 0, 0, 12.5, 0", lines);
            Assert.Equal(2, Assert.Single(Assert.Single(PlateImporter.Read([dst])).Filaments).Tool);
        }
        finally
        {
            File.Delete(src);
            File.Delete(dst);
        }
    }

    [Fact]
    public void A_short_list_stays_as_it_was_unless_padding_is_asked_for()
    {
        var src = Path.GetTempFileName();
        var dst = Path.GetTempFileName();
        try
        {
            File.WriteAllLines(src, new[]
            {
                "T0",
                "; CONFIG_BLOCK_START",
                "; filament_type = PLA",
                "; CONFIG_BLOCK_END",
            });

            GcodeRemap.Apply(src, dst, GcodeRemap.Permutation(new Dictionary<int, int> { [0] = 2 })!);

            Assert.Contains("; filament_type = PLA", File.ReadAllLines(dst));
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
