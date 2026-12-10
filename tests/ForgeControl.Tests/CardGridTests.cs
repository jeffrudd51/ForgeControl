using Xunit;

namespace ForgeControl.Tests;

public class CardGridTests
{
    [Fact]
    public void Two_across_when_the_window_is_wide_and_one_when_it_is_not()
    {
        var (width, cols) = MainWindow.CardGrid(1472, 0, 2);
        Assert.Equal(2, cols);
        Assert.Equal((1472 - 32) / 2.0, width, 3);

        var (one, n) = MainWindow.CardGrid(1000, 0, 3);
        Assert.Equal(1, n);
        Assert.Equal(1000 - 16.0, one, 3);
    }

    [Fact]
    public void Narrower_cards_put_three_printers_in_a_row()
    {
        Assert.Equal(3, MainWindow.CardGrid(1472, 470, 3).Columns);
        Assert.Equal(2, MainWindow.CardGrid(1472, 700, 3).Columns);
        Assert.Equal(1, MainWindow.CardGrid(1472, 1400, 3).Columns);
    }

    [Fact]
    public void A_drag_moves_the_width_by_the_pointers_travel_only()
    {
        // The same 100 px of drag gives the same width wherever the grip is: a card further along a row moves its own
        // grip, and summing that movement too made the width jitter and run away.
        Assert.Equal(570, MainWindow.ResizedWidth(470, 300, 400), 3);
        Assert.Equal(570, MainWindow.ResizedWidth(470, 900, 1000), 3);
        // Every card takes the new width, so the second card's grip travels twice as far: half the travel per card
        // keeps the dragged grip under the pointer.
        Assert.Equal(520, MainWindow.ResizedWidth(470, 300, 400, 2), 3);
        Assert.Equal(570, MainWindow.ResizedWidth(470, 300, 500, 2), 3);
        Assert.Equal(MainWindow.MaxCardWidth, MainWindow.ResizedWidth(470, 300, 3000), 3);
        Assert.Equal(MainWindow.MinCardWidth, MainWindow.ResizedWidth(470, 300, -3000), 3);
    }

    [Fact]
    public void A_card_is_never_wider_than_the_row_and_a_window_without_a_size_still_works()
    {
        var (width, cols) = MainWindow.CardGrid(600, 900, 1);
        Assert.Equal(600, width, 3);
        Assert.Equal(1, cols);

        Assert.Equal((600.0, 1), MainWindow.CardGrid(0, 0, 0));
    }
}
