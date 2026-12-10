using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class ReleaseNotesTests
{
    [Fact]
    public void Parses_headings_points_and_continued_lines()
    {
        var notes = ReleaseNotes.Parse("""
            # Changelog

            Intro text that isn't part of any release.

            ## 1.2.0: Big Update

            Opening line, not a point.

            ### Highlights

            - **First.** One line
              carried on here.
            - **Second.** Another.

            ### Changes and fixes
            - **Third.** After a part heading.

            ## 1.1.0
            - Only a point.
            """);

        Assert.Equal(2, notes.Count);
        Assert.Equal(AppVersion.Parse("1.2.0"), notes[0].Version);
        Assert.Equal("Big Update", notes[0].Title);
        // "###" lines are parts of an entry (Highlights, Changes), not the end of it: the points after them still count.
        Assert.Equal(new[] { "**First.** One line carried on here.", "**Second.** Another.", "**Third.** After a part heading." }, notes[0].Points);
        Assert.Equal("", notes[1].Title);
        Assert.Single(notes[1].Points);
    }

    [Fact]
    public void Every_release_has_notes_for_its_own_version()
    {
        // The changelog built into the app must have an entry for the version being built, or What's new shows nothing new.
        var newest = ReleaseNotes.All.Max(r => r.Version);
        Assert.Equal(AppVersion.Parse(Installer.Version), newest);
        Assert.NotEmpty(ReleaseNotes.All.First(r => r.Version == newest).Points);
    }

    [Fact]
    public void Latest_lists_newest_first_and_caps_the_count()
    {
        var latest = ReleaseNotes.Latest(10);
        Assert.Equal(10, latest.Count);
        Assert.Equal(latest.OrderByDescending(r => r.Version), latest);
    }
}
