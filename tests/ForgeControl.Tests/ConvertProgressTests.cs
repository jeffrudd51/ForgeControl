using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class ConvertProgressTests
{
    [Theory]
    [InlineData("Moving the project onto Home U1's plates…", 0.03)]
    [InlineData("Slicing plate 1 of 4 with Forca…", 0.2)]
    [InlineData("Slicing plate 3 of 4 with Forca…", 0.575)]
    [InlineData("Adding the plate pictures…", 0.97)]
    public void A_conversion_says_how_far_along_it_is(string status, double expected) =>
        Assert.Equal(expected, ProjectConverter.ProgressOf(status)!.Value, 3);

    [Fact]
    public void A_status_with_no_step_leaves_the_bar_alone() =>
        Assert.Null(ProjectConverter.ProgressOf("Moving plate 2's prime tower off the model and slicing again…"));
}