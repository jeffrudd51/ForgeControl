namespace ForgeControl.Services;

/// <summary>What to do with a plate that waits for a time.</summary>
public enum StartNow { Wait, Start, Busy, Missed }

/// <summary>
/// Start later: a queued plate that starts by itself at a time you set. Setting it says the bed is clear, so it holds only
/// while nothing else prints on that printer first, and it never starts long after its time.
/// </summary>
public static class StartLater
{
    /// <summary>Later than this (the PC slept, the printer was off) it doesn't start any more: nobody expects it then.</summary>
    public static readonly TimeSpan Late = TimeSpan.FromMinutes(30);
    public static readonly TimeSpan Furthest = TimeSpan.FromDays(7);

    public static StartNow Judge(DateTime at, DateTime now, bool online, bool free) =>
        now < at ? StartNow.Wait
        : now - at > Late ? StartNow.Missed
        : free ? StartNow.Start
        : online ? StartNow.Busy
        : StartNow.Wait;   // offline: it may come back in time

    /// <summary>Why this time can't be used, or null.</summary>
    public static string? Problem(DateTime at, DateTime now) =>
        at <= now ? "That time has passed. Pick a later one."
        : at - now > Furthest ? "Pick a time within a week." : null;

    /// <summary>The times to offer for a day, every 30 minutes; today's start at least 10 minutes from now.</summary>
    public static List<DateTime> Times(DateTime day, DateTime now) =>
        Enumerable.Range(0, 48).Select(i => day.Date.AddMinutes(i * 30)).Where(t => t >= now.AddMinutes(10)).ToList();

    /// <summary>"11:30 PM", "tomorrow 6:00 AM" or "Wed 6:00 AM".</summary>
    public static string Say(DateTime at, DateTime now) =>
        at.Date == now.Date ? $"{at:h:mm tt}" : at.Date == now.Date.AddDays(1) ? $"tomorrow {at:h:mm tt}" : $"{at:ddd h:mm tt}";
}
