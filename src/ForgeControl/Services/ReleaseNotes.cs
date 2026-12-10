using System.IO;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>One release: "0.9.47", its title ("phone page and collections", or ""), and its points.</summary>
public sealed record Release(AppVersion Version, string Title, List<string> Points);

/// <summary>
/// The release notes, from the CHANGELOG built into the app ("## 0.9.47: title" then "- point" lines, continued on
/// indented lines; an entry may have "###" parts, such as Highlights, which are skipped). What the What's new window
/// shows after an update.
/// </summary>
public static class ReleaseNotes
{
    static List<Release>? _all;

    public static List<Release> All => _all ??= Load();

    static List<Release> Load()
    {
        try
        {
            using var s = typeof(ReleaseNotes).Assembly.GetManifestResourceStream("CHANGELOG.md");
            if (s == null) return new();
            using var r = new StreamReader(s);
            return Parse(r.ReadToEnd());
        }
        catch (Exception e) { Log.Warn("Couldn't read the release notes: " + e.Message); return new(); }
    }

    public static List<Release> Parse(string text)
    {
        var list = new List<Release>();
        Release? current = null;
        foreach (var raw in text.Replace("\r", "").Split('\n'))
        {
            var line = raw.TrimEnd();
            if (Regex.Match(line, @"^##\s+(\d+\.\d+(?:\.\d+)?(?:-[0-9A-Za-z.-]+)?)\s*(?::\s*(.*))?$") is { Success: true } h)
            {
                current = AppVersion.TryParse(h.Groups[1].Value, out var v) ? new Release(v, h.Groups[2].Value.Trim(), new()) : null;
                if (current != null) list.Add(current);
            }
            else if (line.StartsWith("###")) continue;        // a part of an entry ("### Highlights"): its points follow
            else if (line.StartsWith('#')) current = null;   // the file's own title
            else if (current == null) continue;
            else if (line.StartsWith("- ")) current.Points.Add(line[2..].Trim());
            else if (line.Length > 0 && char.IsWhiteSpace(raw[0]) && current.Points.Count > 0)
                current.Points[^1] += " " + line.Trim();
        }
        return list;
    }

    /// <summary>The releases after <paramref name="since"/> up to and including <paramref name="upTo"/>, newest first.</summary>
    public static List<Release> Between(AppVersion since, AppVersion upTo) =>
        All.Where(r => r.Version > since && r.Version <= upTo).OrderByDescending(r => r.Version).ToList();

    /// <summary>The latest <paramref name="count"/> releases up to this version, newest first.</summary>
    public static List<Release> Latest(int count) =>
        All.Where(r => r.Version <= Current).OrderByDescending(r => r.Version).Take(count).ToList();

    public static AppVersion Current => AppVersion.TryParse(Installer.Version, out var v) ? v : default;
}
