using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class UiWatchTests
{
    [Fact]
    public void QuickWaitsAreNotNoted() => Assert.Null(UiWatch.Note(TimeSpan.FromMilliseconds(400)));

    [Theory]
    [InlineData(2.0, 0.3, 0.5, 0, "its own work")]
    [InlineData(0.1, 0.99, 0.5, 0, "the PC was too busy")]
    [InlineData(0.1, 0.99, 0.97, 0, "the PC is out of memory")]
    [InlineData(0.1, 0.3, 0.5, 2.0, "tidying its memory")]
    [InlineData(0.1, 0.3, 0.5, 0, "it was waiting for something")]
    public void TheNoteSaysWhy(double work, double pc, double memory, double gc, string cause)
    {
        var note = UiWatch.Note(TimeSpan.FromSeconds(2.5), new UiWatch.Why(TimeSpan.FromSeconds(work), pc, memory, TimeSpan.FromSeconds(gc), "X.Y", TimeSpan.FromSeconds(1.5)));
        Assert.StartsWith($"The window didn't respond for 2.5 s: {cause} (", note);
        Assert.Contains("longest job 1.5 s: X.Y", note);
    }

    [Theory]
    [InlineData(510, 0)]
    [InlineData(1400, 0)]
    [InlineData(20500, 20000)]
    public void A_stalled_PC_is_not_a_stopped_camera(long sinceLastLook, long held) => Assert.Equal(held, WebRtcSession.HeldUp(sinceLastLook));

    [Fact]
    public void LongWaitsAreNoted() =>
        Assert.Equal("The window didn't respond for 2.5 s", UiWatch.Note(TimeSpan.FromSeconds(2.5)));
}
