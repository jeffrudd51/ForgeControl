using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// Turns a sliced file name into a readable print name by removing what the slicer added:
/// "Cube_PLA_7.9g_13m58s" → "Cube", "Not so XL Female Nutcracker snapmaker-orca PLA 296.3g 8h51m" → "Not so XL Female Nutcracker".
/// </summary>
public static class NameCleaner
{
    static readonly string[] Materials =
    {
        "PLA", "PLA+", "PLA-CF", "PETG", "PETG-CF", "PETG-HF", "PCTG", "ABS", "ASA", "TPU", "PA", "PA-CF", "PA6-CF", "PA-GF",
        "PA6-GF", "PC", "PC-ABS", "PVA", "PEBA", "HIPS", "PET", "PPS",
    };

    static readonly Regex Junk = new(
        @"(?<![\w.])(" +
        @"\d+(?:\.\d+)?\s?g" +                                   // weight: 7.9g, 296.3 g
        @"|(?:\d+d)?(?:\d+h)?(?:\d+m)?\d+s" +                     // time with seconds: 13m58s, 1h2m3s
        @"|(?:\d+d)?\d+h(?:\d+m)?" +                              // time: 8h51m, 3h
        @"|\d*\.\d+\s?mm" +                                       // 0.2mm, 0.4 mm (layer or nozzle; "7mm Spacing Tool" keeps its 7mm)
        @"|snapmaker[-_ ]?orca|orca[-_ ]?slicer|forca|bambu[-_ ]?studio|prusaslicer" +
        @"|plate[-_ ]?\d+" +
        @")(?![\w.])",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    static readonly Regex Moves = new(@"(?:_T(\d+)toT(\d+))+$", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// ForgeControl's own additions to a file name: "…_for_Home_U1" (re-sliced or Z-shifted for that printer) and
    /// "…_T1toT2" (toolheads renumbered). Returns the name without them, and what they said ("Home U1", "T1→T2").
    /// "_for_…" only counts when it names one of your printers, so "Hook_for_bike" keeps its name.
    /// </summary>
    public static (string Stem, string? ForPrinter, string? Moved) SplitSuffixes(string fileName)
    {
        var s = StripExtension(PrintService.WithoutPrefix(System.IO.Path.GetFileName(fileName)));
        string? moved = null, forPrinter = null;
        if (Moves.Match(s) is { Success: true } m)
        {
            moved = string.Join(", ", m.Groups[1].Captures.Zip(m.Groups[2].Captures, (a, b) => $"T{a.Value}→T{b.Value}"));
            s = s[..m.Index];
        }
        var printers = (System.Windows.Application.Current as App) is not null ? App.Settings.Printers.Select(p => p.Name) : [];
        foreach (var name in printers)
        {
            var tail = "_for_" + ProjectStore.SafeName(name);
            if (s.EndsWith(tail, StringComparison.OrdinalIgnoreCase)) { forPrinter = name; s = s[..^tail.Length]; break; }
        }
        return (s, forPrinter, moved);
    }

    static readonly Regex PlateNo = new(@"(?<![a-z])plate[-_ ]?(\d+)(?!\d)", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>
    /// A print's name for printer cards, alerts and lists: the cleaned name, plus the plate when the file is one plate of a
    /// project. "Not_So_XL_Male_Nutcracker_2026_plate_10_for_Home_U1_T1toT2.gcode" → "Not So XL Male Nutcracker 2026 · Plate 10".
    /// </summary>
    public static string JobName(string file)
    {
        if (string.IsNullOrEmpty(file)) return "";
        var stem = SplitSuffixes(file).Stem;
        var name = Clean(stem);
        return PlateNo.Match(stem) is { Success: true } m ? $"{name} · Plate {int.Parse(m.Groups[1].Value)}" : name;
    }

    /// <summary>"for Home U1 · T1→T2": what ForgeControl's suffixes on a file name mean, or "".</summary>
    public static string SuffixNote(string file)
    {
        var (_, forPrinter, moved) = SplitSuffixes(file);
        return string.Join(" · ", new[] { forPrinter != null ? $"for {forPrinter}" : "", moved ?? "" }.Where(x => x.Length > 0));
    }

    static string StripExtension(string s)
    {
        foreach (var ext in new[] { ".gcode.3mf", ".3mf", ".gcode", ".bgcode" })
            if (s.EndsWith(ext, StringComparison.OrdinalIgnoreCase)) return s[..^ext.Length];
        return s;
    }

    public static string Clean(string raw)
    {
        var s = SplitSuffixes(raw).Stem.Replace('_', ' ');

        // Remove slicer additions, but never everything: a file that's only "PLA_7g" keeps its name.
        var cleaned = Junk.Replace(s, " ");
        var words = cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
        // Material names only at the end ("Cube PLA") so a "PETG Spool Holder" keeps its first word.
        while (words.Count > 1 && Materials.Contains(words[^1].Trim('-', '.'), StringComparer.OrdinalIgnoreCase)) words.RemoveAt(words.Count - 1);
        cleaned = string.Join(' ', words).Trim(' ', '-', '.');
        // A download's copy number ("cone (1)") goes; brackets otherwise stay whole: only a bracket left without its
        // pair by the clean-up is trimmed ("VaultTecCoaster (AMS)" keeps both).
        cleaned = Regex.Replace(cleaned, @"\s*\(\d+\)$", "");
        while (cleaned.EndsWith('(') || (cleaned.EndsWith(')') && cleaned.Count(c => c == '(') < cleaned.Count(c => c == ')'))) cleaned = cleaned[..^1].TrimEnd(' ', '-', '.');
        while (cleaned.StartsWith(')') || (cleaned.StartsWith('(') && cleaned.Count(c => c == '(') > cleaned.Count(c => c == ')'))) cleaned = cleaned[1..].TrimStart(' ', '-', '.');
        cleaned = Regex.Replace(cleaned, @"\s{2,}", " ");
        return cleaned.Length >= 2 ? cleaned : s.Trim();
    }
}
