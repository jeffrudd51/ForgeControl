using System.Globalization;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>The three lengths of one ACE slot's route to its toolhead (mm).</summary>
public sealed record PathLengths(double Load, double Swap, double Retract);

/// <summary>
/// Filament path calibration, the way MultiACE's own wizard does it: it measures how far a slot feeds to reach its
/// toolhead's sensor (load), how far it pulls back to clear the head or hub (swap), and the way back (retract). The
/// saved values carry MultiACE's margins, and go into ace.cfg for that slot ("[ace 0]" → load_length_2: …).
/// </summary>
public static class PathCalibration
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>What gets saved from a measurement: load + 150 mm (200 without an encoder), swap + 100 mm (150), the
    /// swap kept at least 10 mm short of the full retract.</summary>
    public static PathLengths Proposed(double load, double swap, double retract, bool encoder)
    {
        var s = swap + (encoder ? 100 : 150);
        s = Math.Min(s, Math.Max(swap, retract - 10));
        return new PathLengths(Math.Round(load + (encoder ? 150 : 200)), Math.Round(s), Math.Round(retract));
    }

    /// <summary>The lengths a slot uses now: its own lines in [ace N], else the unit's, else the [ace] defaults.
    /// A swap of 0 means "the full retract".</summary>
    public static PathLengths? Saved(string cfg, int ace, int slot)
    {
        var unit = Section(cfg, $"ace {ace}");
        var main = Section(cfg, "ace");
        double? Get(string key) =>
            Value(unit, $"{key}_{slot}") ?? Value(unit, key) ?? Value(main, key);
        var load = Get("load_length");
        var retract = Get("retract_length");
        if (load == null || retract == null) return null;
        var swap = Get("swap_retract_length") is { } s and > 0 ? s : retract.Value;
        return new PathLengths(load.Value, swap, retract.Value);
    }

    /// <summary>ace.cfg with this slot's three lengths set in its unit's section (made if missing); nothing else changes.</summary>
    public static string WithLengths(string cfg, int ace, int slot, PathLengths v)
    {
        var nl = cfg.Contains("\r\n") ? "\r\n" : "\n";
        var lines = cfg.Replace("\r\n", "\n").Split('\n').ToList();
        var wanted = new (string Key, double Value)[]
        {
            ($"load_length_{slot}", v.Load), ($"retract_length_{slot}", v.Retract), ($"swap_retract_length_{slot}", v.Swap),
        };
        var header = $"[ace {ace}]";
        var start = lines.FindIndex(l => l.Trim().Equals(header, StringComparison.OrdinalIgnoreCase));
        if (start < 0)
        {
            while (lines.Count > 0 && lines[^1].Trim().Length == 0) lines.RemoveAt(lines.Count - 1);
            lines.Add("");
            lines.Add(header);
            foreach (var (k, val) in wanted) lines.Add($"{k}: {val.ToString("0.#", Inv)}");
            lines.Add("");
            return string.Join(nl, lines);
        }
        var end = lines.FindIndex(start + 1, l => Regex.IsMatch(l, @"^\s*\["));
        if (end < 0) end = lines.Count;
        foreach (var (k, val) in wanted)
        {
            var text = $"{k}: {val.ToString("0.#", Inv)}";
            var at = lines.FindIndex(start + 1, end - start - 1, l => Regex.IsMatch(l, $@"^\s*{Regex.Escape(k)}\s*[:=]"));
            if (at >= 0) { lines[at] = text; continue; }
            // After the section's last setting (before the blank lines that end it).
            var last = end - 1;
            while (last > start && lines[last].Trim().Length == 0) last--;
            lines.Insert(last + 1, text);
            end++;
        }
        return string.Join(nl, lines);
    }

    /// <summary>The setting lines of one [section], or empty.</summary>
    static List<string> Section(string cfg, string name)
    {
        var lines = cfg.Replace("\r\n", "\n").Split('\n');
        var i = Array.FindIndex(lines, l => l.Trim().Equals($"[{name}]", StringComparison.OrdinalIgnoreCase));
        var list = new List<string>();
        if (i < 0) return list;
        for (var j = i + 1; j < lines.Length && !Regex.IsMatch(lines[j], @"^\s*\["); j++) list.Add(lines[j]);
        return list;
    }

    static double? Value(List<string> section, string key)
    {
        foreach (var l in section)
        {
            var m = Regex.Match(l, $@"^\s*{Regex.Escape(key)}\s*[:=]\s*([-0-9.]+)");
            if (m.Success && double.TryParse(m.Groups[1].Value, NumberStyles.Float, Inv, out var v)) return v;
        }
        return null;
    }
}
