using System.Globalization;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class PowerUseTests
{
    [Fact]
    public void A_ten_hour_print_is_about_one_and_a_quarter_kilowatt_hours()
    {
        Assert.Equal(1.27, PowerUse.Kwh(36000), 3);
        Assert.Equal(0.2794, PowerUse.Cost(36000, 0.22)!.Value, 4);
        Assert.Null(PowerUse.Cost(36000, 0));
        Assert.Equal(0, PowerUse.Kwh(-5));
    }

    [Theory]
    [InlineData("0.205", 0.205), InlineData("$0.22", 0.22), InlineData("0,31", 0.31), InlineData("22 ¢", 0.22), InlineData("22", 0.22), InlineData("20.5c", 0.205), InlineData("", 0.0), InlineData("1.10", 1.1)]
    public void A_price_is_read_the_way_people_write_it(string text, double price) =>
        Assert.Equal(price, PowerUse.ParsePrice(text, CultureInfo.GetCultureInfo("en-US"))!.Value, 6);

    [Fact]
    public void Yen_stay_yen_and_words_are_no_price()
    {
        Assert.Equal(31, PowerUse.ParsePrice("31", CultureInfo.GetCultureInfo("ja-JP")));
        Assert.Null(PowerUse.ParsePrice("cheap"));
        Assert.Null(PowerUse.ParsePrice("-0.2"));
    }

    static readonly DateTime Now = new(2026, 12, 20, 12, 0, 0);

    /// <summary>Readings every 10 minutes for this many hours up to now.</summary>
    static List<HumidityPoint> Run(double hours, double rh, bool drying = true) =>
        Enumerable.Range(0, (int)(hours * 6) + 1).Select(i => new HumidityPoint(Now.AddMinutes(-10 * i), rh, 45, drying)).Reverse().ToList();

    [Fact]
    public void A_dryer_that_cannot_reach_its_stop_point_is_told_once_a_day_has_passed()
    {
        Assert.Null(DryerWatch.Say("Forge's ACE", Run(23, 24), 20, Now));
        var say = DryerWatch.Say("Forge's ACE", Run(30, 24), 20, Now)!.Value;
        Assert.Equal("Forge's ACE has been drying for 30 hours", say.Title);
        Assert.Contains("stops at 20%", say.Body);
        Assert.Contains("Stopping at 26%", say.Body);
        Assert.Contains("6 days", DryerWatch.Say("ACE", Run(144, 24), 20, Now)!.Value.Title);
        // Drying by hand has no stop point to suggest.
        Assert.DoesNotContain("Stopping at", DryerWatch.Say("ACE", Run(30, 24), null, Now)!.Value.Body);
    }

    [Fact]
    public void A_run_starts_after_a_rest_or_a_gap_in_the_readings()
    {
        Assert.Null(DryerWatch.Since([]));
        Assert.Null(DryerWatch.Since(Run(30, 24, drying: false)));
        var points = Run(30, 24);
        points[60] = points[60] with { Drying = false };
        Assert.Equal(points[61].At, DryerWatch.Since(points));
        // Two hours with no readings: ForgeControl was off, so nobody knows whether it kept drying.
        var gap = Run(30, 24);
        gap.RemoveRange(50, 12);
        Assert.Equal(gap[50].At, DryerWatch.Since(gap));
    }
}
