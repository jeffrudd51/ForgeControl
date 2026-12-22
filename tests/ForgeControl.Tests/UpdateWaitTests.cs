using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Job 25 part 1: an update waits for unsaved work in the Slicer tab instead of closing it.</summary>
[Collection("settings files")]
public class UpdateWaitTests
{
    [Theory]
    [InlineData("*Cube.3mf - ForgeControl Slicer", true)]
    [InlineData("*Untitled - OrcaSlicer", true)]
    [InlineData("Cube.3mf - ForgeControl Slicer", false)]
    [InlineData("Slicer", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void The_title_starts_with_a_star_while_the_project_has_unsaved_changes(string? title, bool unsaved) =>
        Assert.Equal(unsaved, UpdateWait.Unsaved(title));

    [Fact]
    public void The_wait_line_and_the_recheck_interval_are_as_specified()
    {
        Assert.Equal("Save or close your work in the Slicer tab; the update installs as soon as you do.", UpdateWait.Line);
        Assert.Equal(TimeSpan.FromSeconds(30), SlicerWait.CheckInterval);
    }

    [Fact]
    public void The_status_file_says_an_update_is_waiting_and_goes_again()
    {
        UpdateWait.ClearWaiting();
        try
        {
            Assert.False(UpdateWait.IsWaiting);
            UpdateWait.MarkWaiting();
            Assert.True(UpdateWait.IsWaiting);
            UpdateWait.ClearWaiting();
            Assert.False(UpdateWait.IsWaiting);
        }
        finally { UpdateWait.ClearWaiting(); }
    }

    sealed class Fake
    {
        public bool Unsaved = true, InstallerAlive = true;
        public int Shown, Hidden, Proceeded;
        public readonly List<string> Log = new();
    }

    static (SlicerWait Wait, Fake Fake) Make(Fake f) =>
        new(new SlicerWait(() => f.Unsaved, () => f.InstallerAlive, () => f.Shown++, () => f.Hidden++, () => f.Proceeded++, f.Log.Add), f);

    [Fact]
    public void With_no_unsaved_work_the_installer_is_not_waited_for()
    {
        var f = new Fake { Unsaved = false };
        var (wait, _) = Make(f);
        Assert.False(wait.Request());
        Assert.False(wait.Waiting);
        Assert.Equal(0, f.Shown);
        wait.Check();
        Assert.Equal(0, wait.Checks);
        Assert.Equal(0, f.Proceeded);
    }

    [Fact]
    public void With_unsaved_work_it_waits_shows_the_line_once_and_keeps_waiting_while_unsaved()
    {
        var f = new Fake();
        var (wait, _) = Make(f);
        Assert.True(wait.Request());
        Assert.True(wait.Waiting);
        Assert.Equal(1, f.Shown);
        // A second request (another signal from the installer) does not show it twice.
        Assert.True(wait.Request());
        Assert.Equal(1, f.Shown);

        wait.Check();
        wait.Check();
        Assert.Equal(2, wait.Checks);
        Assert.True(wait.Waiting);
        Assert.Equal(0, f.Hidden);
        Assert.Equal(0, f.Proceeded);
        Assert.Equal(1, f.Shown);
    }

    [Fact]
    public void Once_the_work_is_saved_or_the_slicer_closed_it_goes_on_and_the_line_goes()
    {
        var f = new Fake();
        var (wait, _) = Make(f);
        Assert.True(wait.Request());
        f.Unsaved = false;   // saved, or the slicer was closed
        wait.Check();
        Assert.False(wait.Waiting);
        Assert.Equal(1, f.Hidden);
        Assert.Equal(1, f.Proceeded);
        // The timer may tick once more: nothing happens then.
        wait.Check();
        Assert.Equal(1, f.Proceeded);
        Assert.Equal(1, wait.Checks);
    }

    [Fact]
    public void An_edited_preset_title_keeps_the_update_waiting_until_it_is_saved()
    {
        // The slicer's patch puts a '*' on the title when a preset is edited but not saved, as for an edited project.
        var f = new Fake { Unsaved = UpdateWait.Unsaved("*Cube.3mf - ForgeControl Slicer") };
        var (wait, _) = Make(f);
        Assert.True(wait.Request());
        wait.Check();
        Assert.True(wait.Waiting);                       // the preset is still unsaved
        f.Unsaved = UpdateWait.Unsaved("Cube.3mf - ForgeControl Slicer");   // saved the preset
        wait.Check();
        Assert.False(wait.Waiting);
        Assert.Equal(1, f.Proceeded);
    }

    [Fact]
    public void If_the_installer_gives_up_first_the_wait_ends_and_nothing_exits_later()
    {
        var f = new Fake();
        var (wait, _) = Make(f);
        Assert.True(wait.Request());
        f.InstallerAlive = false;
        wait.Check();
        Assert.False(wait.Waiting);
        Assert.Equal(1, f.Hidden);
        Assert.Equal(0, f.Proceeded);

        // The user saves later: no exit without an installer.
        f.Unsaved = false;
        wait.Check();
        Assert.Equal(0, f.Proceeded);
        Assert.Equal(1, f.Hidden);

        // A later update asks again: still unsaved? (it is saved now) nothing to wait for.
        Assert.False(wait.Request());
        Assert.Equal(1, f.Shown);
    }

    [Fact]
    public void If_the_installer_gives_up_while_saved_it_still_does_not_exit_this_copy()
    {
        // Both happen between two checks: no installer and the work is saved. The installer is gone, so do not exit.
        var f = new Fake();
        var (wait, _) = Make(f);
        Assert.True(wait.Request());
        f.InstallerAlive = false;
        f.Unsaved = false;
        wait.Check();
        Assert.False(wait.Waiting);
        Assert.Equal(0, f.Proceeded);
    }

    [Fact]
    public void After_a_cancelled_wait_a_new_update_shows_the_line_again()
    {
        var f = new Fake();
        var (wait, _) = Make(f);
        Assert.True(wait.Request());
        f.InstallerAlive = false;
        wait.Check();
        Assert.Equal(1, f.Hidden);

        f.InstallerAlive = true;
        f.Unsaved = true;
        Assert.True(wait.Request());
        Assert.True(wait.Waiting);
        Assert.Equal(2, f.Shown);
        f.Unsaved = false;
        wait.Check();
        Assert.Equal(1, f.Proceeded);
    }
}
