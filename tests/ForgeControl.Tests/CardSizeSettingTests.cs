using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Opening and closing ⚙ Settings keeps the printer cards' size (it used to reset a dragged one).</summary>
public class CardSizeSettingTests
{
    static readonly string[] Sizes = ["0", "340", "470", "700"];

    [Theory]
    [InlineData(0)]
    [InlineData(340)]
    [InlineData(470)]
    [InlineData(340.4)]
    [InlineData(612.37)]
    public void Closing_without_a_pick_keeps_the_width(double width)
    {
        var shown = SettingsWindow.CardSizeShown(width, Sizes);
        Assert.Equal(width, SettingsWindow.CardWidthAfter(shown, shown, width));
    }

    [Fact]
    public void A_dragged_width_is_shown_as_your_own()
    {
        Assert.Equal("own", SettingsWindow.CardSizeShown(612.37, Sizes));
        Assert.Equal("own", SettingsWindow.CardSizeShown(340.4, Sizes));
        Assert.Equal("470", SettingsWindow.CardSizeShown(470, Sizes));
        Assert.Equal("0", SettingsWindow.CardSizeShown(0, Sizes));
    }

    [Fact]
    public void A_pick_is_used() => Assert.Equal(700, SettingsWindow.CardWidthAfter("700", "own", 612.37));

    [Fact]
    public void Auto_can_be_picked_over_your_own() => Assert.Equal(0, SettingsWindow.CardWidthAfter("0", "own", 612.37));

    [Fact]
    public void Cards_dragged_while_Settings_is_open_keep_the_new_width() =>
        Assert.Equal(555, SettingsWindow.CardWidthAfter("0", "0", 555));
}
