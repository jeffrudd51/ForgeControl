using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// A ForgeControl version: "0.1.0-alpha.1", "0.2.0", or one of the old line's "1.0.41".
///
/// Numbering started again at 0.1.0-alpha.1 when the slicer became our own build. Every version of the old line
/// (0.3.0 to 1.0.41, never with a tag) counts as older than any of the new line, so the new line's releases without a
/// tag must stay out of that range: 0.1.0, 0.2.0, then 1.1.0. A tagged version comes before the same number untagged
/// (0.1.0-alpha.2 &lt; 0.1.0-beta.1 &lt; 0.1.0).
/// </summary>
public readonly record struct AppVersion(int Major, int Minor, int Patch, string Tag) : IComparable<AppVersion>
{
    static readonly Regex Pattern = new(@"^\s*v?(\d+)\.(\d+)(?:\.(\d+))?(?:\.\d+)?(?:-([0-9A-Za-z.-]+))?(?:\+.*)?\s*$");

    /// <summary>The old line (before the restart at 0.1.0-alpha.1): untagged 0.3.0 up to 1.0.41.</summary>
    public bool IsOldLine => Tag.Length == 0 && (Major, Minor, Patch).CompareTo((0, 3, 0)) >= 0 && (Major, Minor, Patch).CompareTo((1, 0, 41)) <= 0;

    public static bool TryParse(string? text, out AppVersion version)
    {
        version = default;
        if (text == null || Pattern.Match(text) is not { Success: true } m) return false;
        version = new AppVersion(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value),
                                 m.Groups[3].Success ? int.Parse(m.Groups[3].Value) : 0, m.Groups[4].Value);
        return true;
    }

    public static AppVersion Parse(string text) =>
        TryParse(text, out var v) ? v : throw new FormatException($"\"{text}\" isn't a version.");

    /// <summary>True when <paramref name="other"/> is a version newer than <paramref name="mine"/>.</summary>
    public static bool IsNewer(string? other, string? mine) =>
        TryParse(other, out var o) && TryParse(mine, out var m) && o > m;

    /// <summary>True when <paramref name="text"/> is a version at least <paramref name="minimum"/>.</summary>
    public static bool AtLeast(string? text, string minimum) => TryParse(text, out var v) && v >= Parse(minimum);

    public int CompareTo(AppVersion other)
    {
        // The new line is newer than all of the old one.
        if (IsOldLine != other.IsOldLine) return IsOldLine ? -1 : 1;
        var c = Major.CompareTo(other.Major);
        if (c == 0) c = Minor.CompareTo(other.Minor);
        if (c == 0) c = Patch.CompareTo(other.Patch);
        if (c != 0) return c;
        if (Tag.Length == 0 || other.Tag.Length == 0) return other.Tag.Length.CompareTo(Tag.Length) switch { > 0 => 1, < 0 => -1, _ => 0 };
        var a = Tag.Split('.');
        var b = other.Tag.Split('.');
        for (var i = 0; i < Math.Min(a.Length, b.Length); i++)
        {
            var an = int.TryParse(a[i], out var ai);
            var bn = int.TryParse(b[i], out var bi);
            c = an && bn ? ai.CompareTo(bi) : an ? -1 : bn ? 1 : string.CompareOrdinal(a[i], b[i]);
            if (c != 0) return c;
        }
        return a.Length.CompareTo(b.Length);
    }

    public static bool operator <(AppVersion a, AppVersion b) => a.CompareTo(b) < 0;
    public static bool operator >(AppVersion a, AppVersion b) => a.CompareTo(b) > 0;
    public static bool operator <=(AppVersion a, AppVersion b) => a.CompareTo(b) <= 0;
    public static bool operator >=(AppVersion a, AppVersion b) => a.CompareTo(b) >= 0;

    public override string ToString() => $"{Major}.{Minor}.{Patch}" + (Tag.Length > 0 ? "-" + Tag : "");

    /// <summary>For people: "0.1.0 Alpha 1", "0.2.0".</summary>
    public string Display => Tag.Length == 0 ? $"{Major}.{Minor}.{Patch}"
        : $"{Major}.{Minor}.{Patch} " + string.Join(' ', Tag.Split('.').Select(p => p.Length > 0 && char.IsLetter(p[0]) ? char.ToUpper(p[0]) + p[1..] : p));
}
