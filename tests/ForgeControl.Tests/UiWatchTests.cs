using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class UiWatchTests
{
    [Fact]
    public void QuickWaitsAreNotNoted() => Assert.Null(UiWatch.Note(TimeSpan.FromMilliseconds(400)));

    [Fact]
    public void LongWaitsAreNoted() =>
        Assert.Equal("The window didn't respond for 2.5 s", UiWatch.Note(TimeSpan.FromSeconds(2.5)));
}
