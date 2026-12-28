using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// Prints a plate on other toolheads than it was sliced for (e.g. "T2's part on T3, where the black spool is"),
/// by renumbering the toolheads in a copy of its gcode. Only the toolhead numbers change: tool changes (T2),
/// temperatures (M104/M109 … T2), the pre-extrude (INDEX=2), the "Change Tool" notes, and the per-filament
/// lists in the header and settings block (so the printer shows the right filament per head). The moves stay
/// exactly as sliced: the U1's four heads are the same and the printer applies each head's own offsets.
/// </summary>
public static class GcodeRemap
{
    /// <summary>
    /// A full renumbering of the heads from the moves asked for (sliced tool → head). Heads nothing moves to
    /// take the ones that were freed, so every head is still used once (the start gcode warms and parks all four).
    /// Null when nothing actually moves.
    /// </summary>
    public static int[]? Permutation(IReadOnlyDictionary<int, int> moves, int heads = 4)
    {
        if (moves.All(kv => kv.Key == kv.Value)) return null;
        if (moves.Any(kv => kv.Key < 0 || kv.Value < 0 || kv.Value >= heads))
            throw new InvalidOperationException("That toolhead doesn't exist on this printer.");
        if (moves.Values.Distinct().Count() != moves.Count)
            throw new InvalidOperationException("Two filaments can't print from the same toolhead.");
        // The slicer numbers tools by filament (a 7-color project has T0…T6); the U1 has 4 heads.
        var n = Math.Max(heads, moves.Keys.Max() + 1);
        var perm = Enumerable.Repeat(-1, n).ToArray();
        foreach (var (t, h) in moves) perm[t] = h;
        var taken = new HashSet<int>(moves.Values);
        // Tools not moved keep their own number when nothing moved onto it; the rest take the numbers that were freed.
        for (var t = 0; t < n; t++)
            if (perm[t] < 0 && taken.Add(t)) perm[t] = t;
        var free = new Queue<int>(Enumerable.Range(0, n).Where(h => !taken.Contains(h)));
        for (var t = 0; t < n; t++)
            if (perm[t] < 0) perm[t] = free.Dequeue();
        return perm;
    }

    /// <summary>"T2→T3" for names and messages.</summary>
    public static string Describe(int[] perm, IEnumerable<int> used) =>
        string.Join(", ", used.Where(t => t < perm.Length && perm[t] != t).Select(t => $"T{t}→T{perm[t]}"));

    static readonly Regex ToolLine = new(@"^(\s*)T(\d+)(\s*(;.*)?)$", RegexOptions.Compiled);
    static readonly Regex TempTool = new(@"(?<=^\s*M10[49]\b[^;]*?\s)T(\d+)\b", RegexOptions.Compiled);
    static readonly Regex PreExtrude = new(@"^(\s*SM_PRINT_PREEXTRUDE_FILAMENT\b[^;]*?\bINDEX=)(\d+)", RegexOptions.Compiled);
    // The start code's per-head preparation (warm, feed, flow-calibrate), kept only for the heads a plate uses.
    static readonly Regex HeadPrep = new(@"^(\s*SM_PRINT_(?:EXTRUDER_PREHEAT|AUTO_FEED|FLOW_CALIBRATE)\b[^;]*?\bEXTRUDER=)(\d+)", RegexOptions.Compiled);
    static readonly Regex KlipperExtruder = new(@"\bEXTRUDER=extruder(\d*)\b", RegexOptions.Compiled);
    static readonly Regex ChangeNote = new(@"^(\s*;\s*Change Tool)(\d+)( -> Tool)(\d+)", RegexOptions.Compiled);
    static readonly Regex HeaderFilament = new(@"^; filament: ([\d,\s]+)$", RegexOptions.Compiled);
    static readonly Regex Setting = new(@"^; ([a-z_\[\]0-9 ]+?) = (.*)$", RegexOptions.Compiled);
    static readonly Regex HeaderList = new(@"^; (filament_density|filament_diameter): (.*)$", RegexOptions.Compiled);

    /// <summary>
    /// A renumbered copy under LocalAppData\ForgeControl\remap, named for the move ("…_T2toT3.gcode"), so the printer
    /// never mistakes it for the plain file of the same size. Copies older than two days are cleared out.
    /// </summary>
    public static string ApplyCopy(string gcode, int[] perm, IEnumerable<int> used, bool padShortLists = false)
    {
        var dir = Path.Combine(AppSettings.LocalFolder, "remap");
        Directory.CreateDirectory(dir);
        foreach (var old in Directory.EnumerateFiles(dir, "*.gcode"))
            try { if (File.GetLastWriteTimeUtc(old) < DateTime.UtcNow.AddDays(-2)) File.Delete(old); } catch { }
        var tag = string.Join("_", used.Where(t => t < perm.Length && perm[t] != t).Order().Select(t => $"T{t}toT{perm[t]}"));
        var dst = Path.Combine(dir, $"{Path.GetFileNameWithoutExtension(gcode)}_{tag}.gcode");
        var tmp = dst + ".part";
        HashSet<int> seen;
        try { seen = Apply(gcode, tmp, perm, padShortLists: padShortLists); }
        catch { try { File.Delete(tmp); } catch { } throw; }
        // A tool asked to move that the gcode never picks up would print as sliced without a word: say so instead.
        var missing = used.Where(t => t < perm.Length && perm[t] != t && !seen.Contains(t)).Distinct().ToList();
        if (missing.Count > 0)
        {
            try { File.Delete(tmp); } catch { }
            throw new InvalidOperationException(
                $"This plate's gcode doesn't print with {string.Join(", ", missing.Select(t => "T" + t))} " +
                $"(it uses {(seen.Count == 0 ? "no toolhead changes" : string.Join(", ", seen.Order().Select(t => "T" + t)))}), " +
                "so Print with can't move it. Nothing was sent.");
        }
        File.Move(tmp, dst, true);
        return dst;
    }

    /// <summary>The sliced tools a gcode file picks up (its T lines).</summary>
    public static HashSet<int> ToolsUsed(string gcode) =>
        File.ReadLines(gcode).Where(l => l.Length > 1 && l[0] is 'T' or ' ' or '\t').Select(l => ToolLine.Match(l)).Where(m => m.Success)
            .Select(m => int.Parse(m.Groups[2].Value)).ToHashSet();

    /// <summary>
    /// A one-filament test, copied so it prints on this head, whichever tool it was sliced for. The slicer sets a test up in
    /// the head's own slot, an older one in the first, and it can be moved by hand: the file itself says which it was.
    /// </summary>
    public static void OnHead(string src, string dst, int head, int heads = 4)
    {
        var used = ToolsUsed(src);
        if (used.Count != 1)
            throw new InvalidOperationException(used.Count == 0 ? "The test doesn't say which toolhead it prints with. Set it up again."
                : $"The test uses more than one toolhead ({string.Join(", ", used.Order().Select(t => "T" + t))}). Set it up again.");
        if (Permutation(new Dictionary<int, int> { [used.First()] = head }, heads) is { } perm) Apply(src, dst, perm, heads);
        else File.Copy(src, dst, true);
    }

    /// <summary>Writes <paramref name="dst"/>: the gcode with each sliced tool t printed on head perm[t].
    /// Returns the sliced tools the gcode selects (its T lines).
    /// <paramref name="padShortLists"/> gives a 1–3 colour slice's short per-filament lists one entry per head, so the
    /// moved filament lands on the head it prints from (a plate read from the gcode used to say T0 for a model on T2).</summary>
    public static HashSet<int> Apply(string src, string dst, int[] perm, int heads = 4, bool padShortLists = false)
    {
        var seen = new HashSet<int>();
        // A tool number pushed past the heads (its head was taken by a moved tool, e.g. T2 when T4 → T2) isn't used by the
        // plate: only the start gcode's per-head lines name it, and those stay on their own head.
        int Map(int t) => t >= 0 && t < perm.Length && perm[t] < heads ? perm[t] : t;
        string MapS(string s) => int.TryParse(s, out var t) ? Map(t).ToString() : s;

        using var r = new StreamReader(src, Encoding.UTF8, true, 1 << 16);
        using var w = new StreamWriter(dst, false, new UTF8Encoding(false), 1 << 16) { NewLine = "\n" };
        var inConfig = false;
        string? line;
        while ((line = r.ReadLine()) != null)
        {
            if (line.Length > 0 && line[0] == 'G')   // moves: by far the most lines, never a toolhead
            {
                w.WriteLine(line);
                continue;
            }
            if (line.StartsWith("; CONFIG_BLOCK_START")) inConfig = true;
            else if (line.StartsWith("; CONFIG_BLOCK_END")) inConfig = false;

            Match m;
            if ((m = ToolLine.Match(line)).Success)
            {
                if (int.TryParse(m.Groups[2].Value, out var used)) seen.Add(used);
                line = $"{m.Groups[1].Value}T{MapS(m.Groups[2].Value)}{m.Groups[3].Value}";
            }
            else if (line.TrimStart().StartsWith("M104") || line.TrimStart().StartsWith("M109"))
                line = TempTool.Replace(line, x => "T" + MapS(x.Groups[1].Value));
            else if (line.StartsWith("SET_PRESSURE_ADVANCE") && KlipperExtruder.IsMatch(line))
                // "EXTRUDER=extruder" is head 0, "extruder2" head 2 (the slicer's pressure advance test names its head)
                line = KlipperExtruder.Replace(line, x =>
                {
                    var head = Map(x.Groups[1].Value.Length == 0 ? 0 : int.Parse(x.Groups[1].Value));
                    return "EXTRUDER=extruder" + (head == 0 ? "" : head.ToString());
                });
            else if ((m = PreExtrude.Match(line)).Success || (m = HeadPrep.Match(line)).Success)
                line = m.Groups[1].Value + MapS(m.Groups[2].Value) + line[m.Length..];
            else if ((m = ChangeNote.Match(line)).Success)
                line = m.Groups[1].Value + MapS(m.Groups[2].Value) + m.Groups[3].Value + MapS(m.Groups[4].Value) + line[m.Length..];
            else if ((m = HeaderFilament.Match(line)).Success)
                line = "; filament: " + string.Join(",", m.Groups[1].Value.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => int.TryParse(s, out var n) ? (Map(n - 1) + 1).ToString() : s).Order());
            else if ((m = HeaderList.Match(line)).Success)
                line = $"; {m.Groups[1].Value}: {Permute(m.Groups[2].Value, ',', perm, pad: padShortLists)}";
            else if (line.StartsWith("; filament used [") && line.Contains(" = "))
            {
                var i = line.IndexOf(" = ", StringComparison.Ordinal);
                line = line[..(i + 3)] + Permute(line[(i + 3)..], ',', perm, ", ", padShortLists);
            }
            else if (inConfig && (m = Setting.Match(line)).Success && PerFilament(m.Groups[1].Value))
                line = m.Groups[1].Value == "filament_nozzle_map"
                    ? $"; {m.Groups[1].Value} = {NozzleMap(m.Groups[2].Value, perm)}"
                    : $"; {m.Groups[1].Value} = {Permute(m.Groups[2].Value, ';', perm, pad: padShortLists)}";
            w.WriteLine(line);
        }
        return seen;
    }

    /// <summary>Settings that hold one value per filament (the printer reads type, color and name from these).</summary>
    static bool PerFilament(string key) =>
        key.StartsWith("filament_") && !key.EndsWith("_gcode") && key != "filament_map_mode"
        || key is "nozzle_temperature" or "nozzle_temperature_initial_layer" or "default_filament_colour" or "extruder_colour";

    /// <summary>
    /// filament_nozzle_map names the 0-based nozzle (head) each filament was sliced for. A short map (one entry per
    /// filament, e.g. 0,1 for a 2-colour plate) is padded with its own index first (0,1 → 0,1,2,3), so a moved
    /// filament still names the nozzle it was sliced for; then its entries move like the other per-filament lists.
    /// </summary>
    static string NozzleMap(string value, int[] perm)
    {
        var parts = Split(value, ',');
        if (parts.Count < perm.Length)
            while (parts.Count < perm.Length) parts.Add(parts.Count.ToString(System.Globalization.CultureInfo.InvariantCulture));
        var outp = parts.ToArray();
        for (var t = 0; t < perm.Length; t++)
        {
            var to = perm[t];
            if (to >= 0 && to < outp.Length) outp[to] = parts[t].Trim();
        }
        return string.Join(",", outp);
    }

    /// <summary>Moves list entries so entry t ends up at perm[t]. Left as it is if it doesn't have one entry per head,
    /// unless <paramref name="pad"/> asks for one entry per head.</summary>
    static string Permute(string value, char sep, int[] perm, string? joiner = null, bool pad = false)
    {
        var parts = Split(value, sep);
        var asked = sep;
        // Settings lists use ";", but number lists (temperatures, densities) use ",".
        if (parts.Count < perm.Length && sep == ';' && joiner == null) { sep = ','; parts = Split(value, sep); }
        if (parts.Count < perm.Length)
        {
            if (!pad) return value;
            // One entry can't show its separator: a name, type or colour list is joined with ";" as the slicer writes
            // it (a reader splits filament_settings_id on ";"), a number list with ",".
            if (asked == ';' && joiner == null && parts.Count == 1 && !NumberLike(parts[0])) sep = ';';
            // A filament weight list gets 0 for the heads that hold nothing (a plate counts no filament there); the other
            // lists copy their last entry, so every head still names a type, colour and preset.
            var fill = joiner != null ? "0" : parts[^1];
            while (parts.Count < perm.Length) parts.Add(fill);
        }
        var trimmed = joiner != null;
        var outp = parts.ToArray();
        for (var t = 0; t < perm.Length; t++) outp[perm[t]] = parts[t];
        return string.Join(joiner ?? sep.ToString(), trimmed ? outp.Select(s => s.Trim()) : outp);
    }

    /// <summary>A number, a percentage or "nil": an entry of a list the slicer joins with ",".</summary>
    static bool NumberLike(string s)
    {
        var t = s.Trim().TrimEnd('%');
        return t == "nil" || double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);
    }

    /// <summary>Splits on <paramref name="sep"/> outside "quoted" parts (profile names and gcode snippets can hold it).</summary>
    static List<string> Split(string s, char sep)
    {
        var list = new List<string>();
        var sb = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < s.Length; i++)
        {
            var c = s[i];
            if (c == '\\' && quoted && i + 1 < s.Length) { sb.Append(c).Append(s[++i]); continue; }
            if (c == '"') quoted = !quoted;
            if (c == sep && !quoted) { list.Add(sb.ToString()); sb.Clear(); continue; }
            sb.Append(c);
        }
        list.Add(sb.ToString());
        return list;
    }
}
