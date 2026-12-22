using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The "don't put new spools in yet" note: from MultiACE's own console lines, and from the queue.</summary>
public class EjectWatchTests
{
    static readonly DateTime Day = new(2026, 12, 22, 0, 0, 0, DateTimeKind.Utc);
    static DateTime At(string time) => Day + TimeSpan.Parse(time);

    [Fact]
    public void An_eject_all_counts_from_its_first_line_to_its_last_without_a_gap()
    {
        // A real Eject all, started outside the queue.
        var lines = new (string At, string Line)[]
        {
            ("07:25:28", "msg.eject_unload_head"), ("07:28:06", "msg.eject_start"), ("07:28:15", "msg.eject_done"),
            ("07:28:15", "msg.eject_unload_head"), ("07:30:27", "msg.eject_start"), ("07:30:41", "msg.eject_done"),
            ("07:30:41", "msg.eject_unload_head"), ("07:33:52", "msg.eject_start"), ("07:34:02", "msg.eject_done"),
            ("07:34:02", "msg.eject_unload_head"), ("07:36:45", "msg.eject_start"), ("07:36:53", "msg.eject_done"),
        };
        var w = new EjectWatch();
        Assert.False(w.Running(At("07:25:27")));
        var next = 0;
        for (var t = At("07:25:28"); t <= At("07:36:53"); t += TimeSpan.FromSeconds(1))
        {
            while (next < lines.Length && At(lines[next].At) <= t) Assert.True(w.Line(lines[next++].Line, t));
            Assert.True(w.Running(t), $"not ejecting at {t:HH:mm:ss}");
        }
        Assert.True(w.Line("msg.eject_all_done", At("07:36:53")));
        Assert.False(w.Running(At("07:36:53")));
    }

    [Fact]
    public void One_spool_ends_shortly_after_its_done()
    {
        var w = new EjectWatch();
        w.Line("// msg.eject_start", At("08:00:00"));
        w.Line("msg.eject_done", At("08:00:10"));
        Assert.False(w.Running(At("08:00:20")));
    }

    [Fact]
    public void An_eject_that_never_says_done_ends_by_itself()
    {
        var w = new EjectWatch();
        w.Line("msg.eject_start", At("08:00:00"));
        Assert.True(w.Running(At("08:05:00")));
        Assert.False(w.Running(At("08:06:01")));
    }

    [Fact]
    public void The_queues_own_eject_counts_and_its_end_ends_it()
    {
        var w = new EjectWatch();
        w.Queue(true);
        Assert.True(w.Running(At("08:00:00")));
        w.Line("msg.eject_start", At("08:00:05"));   // then it fails: no "done"
        w.Queue(false);
        Assert.False(w.Running(At("08:00:06")));
    }

    [Theory]
    [InlineData("[multiACE] Unloading head 2 (ACE 1 / Slot 2)...")]
    [InlineData("[multiACE] eject MMU 0 slot 1: empty after 402 mm")]
    [InlineData("echo: msg.eject_start was sent")]
    [InlineData("")]
    public void Other_lines_are_not_an_eject(string line)
    {
        var w = new EjectWatch();
        Assert.False(w.Line(line, At("08:00:00")));
        Assert.False(w.Running(At("08:00:00")));
    }
}
