using ForgeControl.Services;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Will the spool last the plate, and what filament costs.</summary>
public class CostAndSpareTests
{
    [Theory]
    [InlineData(180, 120, true)]    // short outright
    [InlineData(250, 280, true)]    // 30 g to spare on 250 g: under 15%
    [InlineData(250, 299, false)]   // 49 g to spare: enough by the estimate
    [InlineData(100, 125, true)]    // 25 g to spare: under the 30 g floor
    [InlineData(100, 140, false)]   // 40 g to spare
    [InlineData(200, 500, false)]
    [InlineData(0, 10, false)]      // nothing needed
    public void A_spool_that_may_not_last_is_flagged(double need, double left, bool tight) =>
        Assert.Equal(tight, PrintProjectWindow.Tight(need, left));

    [Theory]
    [InlineData(85, 1000, true)]     // under 100 g
    [InlineData(140, 1000, true)]    // 14% of a 1 kg spool
    [InlineData(160, 1000, false)]
    [InlineData(110, 250, false)]    // a small spool: 44% left
    [InlineData(99, 250, true)]
    public void A_spool_running_low_is_flagged(double grams, int size, bool low) =>
        Assert.Equal(low, SpoolRecord.IsLow(grams, size));

    [Fact]
    public void The_warning_says_short_or_tight()
    {
        Assert.Equal("About 120 g left on this spool, and it needs 180 g", PrintProjectWindow.ShortText(180, 120));
        Assert.Contains("only about 30 g to spare", PrintProjectWindow.ShortText(250, 280));
    }

    [Theory]
    [InlineData("$22", 22.0)]
    [InlineData("22.50", 22.5)]
    [InlineData("22,50", 22.5)]
    [InlineData("$1,234.50", 1234.5)]
    [InlineData("19.9", 19.9)]
    public void Prices_are_read_as_typed(string text, double value) => Assert.Equal(value, SpoolsView.ParsePrice(text)!.Value, 3);

    [Theory]
    [InlineData("")]
    [InlineData("free")]
    public void Not_a_price(string text) => Assert.Null(SpoolsView.ParsePrice(text));

    [Fact]
    public void A_spools_price_spreads_over_its_size()
    {
        Assert.Equal(0.025, Costing.PerGram(new SpoolRecord { Price = 25, SizeG = 1000 })!.Value, 6);
        Assert.Null(Costing.PerGram(new SpoolRecord { Price = 0, SizeG = 1000 }));   // none set: the default is used
    }

    [Fact]
    public void Spools_of_the_same_filament_share_a_price()
    {
        Assert.Equal(SpoolBook.FilamentKey("Anycubic", "PLA", "Silk"), SpoolBook.FilamentKey(" anycubic", "pla ", "SILK"));
        Assert.Equal(SpoolBook.FilamentKey("Biqu", "PLA", ""), SpoolBook.FilamentKey("Biqu", "PLA", "Basic"));   // no type = Basic
        Assert.NotEqual(SpoolBook.FilamentKey("Anycubic", "PLA", "Silk"), SpoolBook.FilamentKey("Anycubic", "PLA", "Matte"));
    }

    [Fact]
    public void An_older_plate_without_a_total_weight_adds_up_its_filaments()
    {
        var plate = new PlateInfo { WeightG = 0, Filaments = [new FilamentInfo { WeightG = 43.6 }, new FilamentInfo { WeightG = 43.7 }] };
        Assert.Equal(87.3, Costing.Grams(plate), 3);
        Assert.Equal(50, Costing.Grams(new PlateInfo { WeightG = 50, Filaments = [new FilamentInfo { WeightG = 10 }] }));
    }

    [Fact]
    public void Amazon_is_searched_for_the_filament()
    {
        Assert.Equal("https://www.amazon.com/s?k=Anycubic%20PLA%20Silk%20filament%201.75mm", StorePrices.SearchUrl("Anycubic", "PLA", "Silk"));
        Assert.Equal("https://www.amazon.com/s?k=Biqu%20PLA%20filament%201.75mm", StorePrices.SearchUrl("Biqu", "PLA", "Basic"));   // Basic isn't searched for
        Assert.Equal("https://www.amazon.com/s?k=PETG%20filament%201.75mm", StorePrices.SearchUrl("Generic", "PETG", ""));
        Assert.Null(StorePrices.SearchUrl("Anycubic", "", ""));
    }

    [Fact]
    public void A_print_without_spools_costs_the_default_per_kg()
    {
        var perKg = App.Settings.FilamentPricePerKg;
        var cost = Costing.ForPrint(null, [new FilamentInfo { Tool = 0, WeightG = 100 }, new FilamentInfo { Tool = 1, WeightG = 50 }]);
        Assert.Equal(Math.Round(150 * perKg / 1000, 2), cost, 2);
    }
}
