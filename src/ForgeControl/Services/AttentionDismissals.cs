namespace ForgeControl.Services;

/// <summary>
/// What the user closed on the "Needs attention" bar. A closed item stays away until it has been put right (so it shows
/// again if it comes back), or for a week, so a backup that never works isn't forgotten.
/// </summary>
public static class AttentionDismissals
{
    public static readonly TimeSpan Lasts = TimeSpan.FromDays(7);

    public static bool Hidden(IReadOnlyDictionary<string, DateTime> closed, string key, DateTime now) =>
        closed.TryGetValue(key, out var at) && now - at < Lasts;

    /// <summary>Forgets closed items that are over (<paramref name="current"/> no longer has them) or a week old.
    /// True when something was forgotten.</summary>
    public static bool Prune(Dictionary<string, DateTime> closed, IEnumerable<string> current, DateTime now)
    {
        var still = current.ToHashSet();
        var over = closed.Keys.Where(k => !still.Contains(k) || !Hidden(closed, k, now)).ToList();
        foreach (var k in over) closed.Remove(k);
        return over.Count > 0;
    }

    /// <summary>The backup line without its numbers, so "3 days old" tomorrow is the same item.</summary>
    public static string BackupKey(string text) => "backup:" + System.Text.RegularExpressions.Regex.Replace(text, @"\d+", "#");
}
