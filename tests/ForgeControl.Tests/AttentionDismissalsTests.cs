using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class AttentionDismissalsTests
{
    static readonly DateTime Now = new(2026, 12, 22, 9, 0, 0);

    [Fact]
    public void A_closed_item_stays_hidden_and_a_new_one_shows()
    {
        var closed = new Dictionary<string, DateTime> { ["spool:A"] = Now };
        Assert.False(AttentionDismissals.Prune(closed, ["spool:A", "spool:B"], Now.AddDays(1)));
        Assert.True(AttentionDismissals.Hidden(closed, "spool:A", Now.AddDays(1)));
        Assert.False(AttentionDismissals.Hidden(closed, "spool:B", Now.AddDays(1)));
    }

    [Fact]
    public void Put_right_and_back_again_shows_again()
    {
        var closed = new Dictionary<string, DateTime> { ["offline:One"] = Now };
        Assert.True(AttentionDismissals.Prune(closed, [], Now.AddMinutes(5)));
        Assert.False(AttentionDismissals.Hidden(closed, "offline:One", Now.AddMinutes(6)));
    }

    [Fact]
    public void Shows_again_after_a_week()
    {
        var closed = new Dictionary<string, DateTime> { ["disk"] = Now };
        Assert.False(AttentionDismissals.Hidden(closed, "disk", Now.AddDays(7)));
        Assert.True(AttentionDismissals.Prune(closed, ["disk"], Now.AddDays(7)));
    }

    [Fact]
    public void A_backup_a_day_older_is_the_same_item_and_a_failed_one_is_not()
    {
        var old = AttentionDismissals.BackupKey("The last Library backup is 9 days old");
        Assert.Equal(old, AttentionDismissals.BackupKey("The last Library backup is 10 days old"));
        Assert.NotEqual(old, AttentionDismissals.BackupKey("The last Library backup failed"));
    }
}
