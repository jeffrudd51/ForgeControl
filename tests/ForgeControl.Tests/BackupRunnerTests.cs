using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>When the automatic Library backup runs, and when it waits.</summary>
public class BackupRunnerTests
{
    static AppSettings With(string every, DateTime? last = null, bool ok = true, DateTime? tried = null) => new()
    {
        BackupEvery = every,
        ProjectsFolder = @"C:\Library",
        BackupLastAt = last,
        BackupLastOk = ok,
        BackupLastTried = tried,
    };

    [Fact]
    public void A_daily_backup_is_due_a_day_after_the_last_one()
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0);
        Assert.False(BackupRunner.IsDue(With("day", now.AddHours(-23)), now));
        Assert.True(BackupRunner.IsDue(With("day", now.AddHours(-25)), now));
    }

    [Fact]
    public void A_weekly_backup_is_not_due_before_a_week()
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0);
        Assert.False(BackupRunner.IsDue(With("week", now.AddDays(-6)), now));
        Assert.True(BackupRunner.IsDue(With("week", now.AddDays(-7)), now));
    }

    [Fact]
    public void With_no_backup_yet_the_first_one_is_due()
    {
        Assert.True(BackupRunner.IsDue(With("day"), new DateTime(2026, 12, 11, 12, 0, 0)));
    }

    [Fact]
    public void Off_and_a_client_never_back_up()
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0);
        Assert.False(BackupRunner.IsDue(With("off"), now));
        var client = With("day");
        client.Role = "client";
        client.HubKey = "k";
        Assert.False(BackupRunner.IsDue(client, now));
    }

    [Fact]
    public void A_failure_waits_an_hour_before_trying_again()
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0);
        Assert.False(BackupRunner.IsDue(With("day", ok: false, tried: now.AddMinutes(-10)), now));
        Assert.True(BackupRunner.IsDue(With("day", ok: false, tried: now.AddHours(-2)), now));
    }

    [Fact]
    public void With_backups_off_and_none_made_nothing_needs_attention()
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0);
        Assert.Null(BackupRunner.Attention(With("off"), now));
        // Still said while the daily backup is on, so the first one is not forgotten.
        Assert.Equal("No Library backup yet", BackupRunner.Attention(With("week"), now));
    }

    [Fact]
    public void The_attention_line_says_what_is_wrong()
    {
        var now = new DateTime(2026, 12, 11, 12, 0, 0);
        Assert.Equal("No Library backup yet", BackupRunner.Attention(With("day"), now));
        Assert.Equal("The last Library backup failed", BackupRunner.Attention(With("day", ok: false, tried: now.AddHours(-1)), now));
        Assert.Equal("The last Library backup is 9 days old", BackupRunner.Attention(With("day", now.AddDays(-9)), now));
        Assert.Null(BackupRunner.Attention(With("day", now.AddHours(-2)), now));
    }
}
