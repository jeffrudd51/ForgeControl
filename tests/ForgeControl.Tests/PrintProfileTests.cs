using ForgeControl.Services;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Picking another print profile in the print window (Draft now, 0.20 mm later).</summary>
public class PrintProfileTests
{
    [Fact]
    public void The_profile_list_offers_your_others_after_the_one_it_was_sliced_with()
    {
        var mine = new[] { "0.28 Draft", "0.20 Standard", "0.12 Fine", "0.20 Standard", " " };
        // The sliced one is the first choice already ("… (as sliced)"), so it isn't listed twice; no blanks or repeats.
        Assert.Equal(["0.12 Fine", "0.28 Draft"], PrintProjectWindow.ProcessList("0.20 Standard", mine));
        // Not known (a client without the gcode): every profile is offered.
        Assert.Equal(["0.12 Fine", "0.20 Standard", "0.28 Draft"], PrintProjectWindow.ProcessList("", mine));
    }

    [Fact]
    public void A_second_Print_right_after_the_first_is_ignored()
    {
        var done = new DateTime(2026, 12, 13, 11, 56, 12);
        // Seen 2026-12-13: Print sent straight to Wadsworth at 11:56:12, then a second Print arrived the same second,
        // made project #117 and opened the print window over the print just sent.
        Assert.True(SlicerView.PrintIsRepeat(true, DateTime.MinValue, done));
        Assert.True(SlicerView.PrintIsRepeat(false, done, done.AddSeconds(1)));
        Assert.False(SlicerView.PrintIsRepeat(false, done, done.AddSeconds(30)));
        Assert.False(SlicerView.PrintIsRepeat(false, DateTime.MinValue, done));
    }

    [Fact]
    public void A_queued_plate_keeps_its_print_profile()
    {
        // RunPlate is what the queue saves (run.json): the profile must survive the round trip, or a queued Draft print
        // would start as sliced.
        var rp = new RunPlate { Plate = 2, For = "Codsworth", Process = "0.28 Draft" };
        var back = System.Text.Json.JsonSerializer.Deserialize<RunPlate>(System.Text.Json.JsonSerializer.Serialize(rp))!;
        Assert.Equal("0.28 Draft", back.Process);
        // A queue saved before this change has no Process: it prints as sliced.
        Assert.Null(System.Text.Json.JsonSerializer.Deserialize<RunPlate>("""{"Plate":1,"Status":"queued"}""")!.Process);
    }
}
