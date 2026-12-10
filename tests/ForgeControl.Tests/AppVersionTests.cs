using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class AppVersionTests
{
    [Theory]
    [InlineData("0.1.0-alpha.1", "1.0.41")]          // the restart is newer than all of the old line
    [InlineData("0.1.0-alpha.1", "0.9.47")]
    [InlineData("0.1.0-alpha.2", "0.1.0-alpha.1")]
    [InlineData("0.1.0-alpha.10", "0.1.0-alpha.9")]  // tag numbers compare as numbers
    [InlineData("0.1.0-beta.1", "0.1.0-alpha.3")]
    [InlineData("0.1.0", "0.1.0-rc.1")]              // the release is newer than its pre-releases
    [InlineData("0.1.0-alpha.1", "0.3.0")]           // the old line's first releases too
    [InlineData("0.2.0-alpha.1", "0.1.0")]
    [InlineData("1.1.0", "0.2.0")]
    [InlineData("0.2.0", "1.0.41")]
    [InlineData("1.0.41", "1.0.40")]                 // the old line still orders within itself
    public void Newer_versions_compare_newer(string newer, string older)
    {
        Assert.True(AppVersion.IsNewer(newer, older));
        Assert.False(AppVersion.IsNewer(older, newer));
    }

    [Fact]
    public void Reads_tags_and_drops_build_metadata()
    {
        var v = AppVersion.Parse("0.1.0-alpha.1+abc123");
        Assert.Equal("0.1.0-alpha.1", v.ToString());
        Assert.Equal("0.1.0 Alpha 1", v.Display);
        Assert.Equal("1.0.41", AppVersion.Parse("1.0.41").Display);
        Assert.False(AppVersion.TryParse("not a version", out _));
        Assert.False(AppVersion.IsNewer(null, "0.1.0"));
    }

    [Fact]
    public void Feature_checks_against_the_old_line_pass_for_the_new_one()
    {
        // "Does the server have the 0.9.32 feature?" A server on the new line has everything the old line had.
        Assert.True(AppVersion.AtLeast("0.1.0-alpha.1", "0.9.32"));
        Assert.False(AppVersion.AtLeast("0.9.31", "0.9.32"));
        Assert.False(AppVersion.AtLeast(null, "0.9.32"));
    }
}
