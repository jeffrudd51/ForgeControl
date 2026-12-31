using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// Lines the toolheads up from a small print, for when the printer's own calibration can't run (it needs the plate off).
/// T0 prints combs of lines 2 mm apart, each other toolhead a comb 2.05 mm apart against it: the pair that lines up says
/// how far off that toolhead is, side to side and front to back.
/// <para>What was read is kept per printer, on the server too, and every file sent to that printer has the toolhead's
/// moves shifted on the way. Nothing on the printer changes. When the printer's own offsets change (it was calibrated
/// itself), what was read here no longer holds and is dropped.</para>
/// </summary>
public static class ToolheadAlign
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    // ---- the print ---------------------------------------------------------------------------------------------------

    public const int Lines = 21, Middle = 11;
    public const double Step = 0.05, Pitch = 2;
    const double Line = 0.9, Tooth = 6, Spine = 7.5, Gap = 0.15, Base = 0.6, Top = 0.8, Block = 2 * (Spine + Tooth) + Gap, Between = 5;
    const double Reach = (Middle - 1) * (Pitch + Step) + 3.5;

    /// <summary>Where line <paramref name="n"/> (1 to 21) of a comb is, from its middle line.</summary>
    static double At(int n, bool tested) => (n - Middle) * (Pitch + (tested ? Step : 0));

    /// <summary>How far to shift a toolhead whose line <paramref name="n"/> meets T0's.</summary>
    public static double Shift(int n) => Math.Round((n - Middle) * Step, 3);

    /// <summary>
    /// The parts: filament 1 is T0, then each tested toolhead. On the left the combs read side to side (lines counted from
    /// the left), on the right the ones read front to back (counted from the front), a row or column for each toolhead.
    /// </summary>
    public static List<GeneratedPart> Make(int tested)
    {
        if (tested < 1) throw new InvalidOperationException("Load a filament on T0 and at least one other toolhead.");
        var mesh = Enumerable.Range(0, tested + 1).Select(_ => new Mesh()).ToArray();
        for (var t = 1; t <= tested; t++)
        foreach (var side in new[] { true, false })
        {
            // Along the comb (u) and across it (v): u is left to right for side to side, front to back for the other.
            var across = side ? (tested - t) * (Block + Between) : 2 * Reach + 8 + (t - 1) * (Block + Between);
            void Box(int f, double u0, double u1, double v0, double v1, double z0, double z1)
            {
                if (side) mesh[f].Box(u0 + Reach, across + v0, z0, u1 + Reach, across + v1, z1);
                else mesh[f].Box(across + v0, u0 + Reach, z0, across + v1, u1 + Reach, z1);
            }
            const double tip = Spine + Tooth, from = tip + Gap;
            Box(0, -Reach, Reach, 0, Spine, 0, Base);
            Box(t, -Reach, Reach, from + Tooth, Block, 0, Base);
            for (var n = 1; n <= Lines; n++)
            {
                double a = At(n, false), b = At(n, true);
                Box(0, a - Line / 2, a + Line / 2, Spine, tip, 0, Base);
                Box(t, b - Line / 2, b + Line / 2, from, from + Tooth, 0, Base);
                if (n % 5 != 1) continue;
                // Every fifth line's number, on T0's comb in the other color, with a tick to its line.
                Box(t, a - Line / 2, a + Line / 2, Spine - 1.4, Spine, Base, Top);
                const double h = 3.6, bar = 0.8;
                var text = n.ToString(Inv);
                var w = Mesh.NumberWidth(text, h, bar);
                var (x, y) = side ? (a + Reach - w / 2, across + 1.6) : (across + 0.4, a + Reach - h / 2);
                mesh[t].Number(text, x, y, Base, Top, h, bar);
            }
        }
        return mesh.Select((m, f) => new GeneratedPart($"lines_{f + 1}", m, f + 1, "alignment")).ToList();
    }

    /// <summary>Plain thin layers: nothing that moves or smooths an edge.</summary>
    public static void Process(JsonObject p)
    {
        Generators.Set(p, "layer_height", "0.2");
        Generators.Set(p, "initial_layer_print_height", "0.2");
        Generators.Set(p, "ironing_type", "no ironing");
        Generators.Set(p, "enable_support", "0");
        Generators.Set(p, "brim_type", "no_brim");
        Generators.Set(p, "xy_contour_compensation", "0");
        Generators.Set(p, "xy_hole_compensation", "0");
    }

    // ---- what was read -----------------------------------------------------------------------------------------------

    /// <param name="Shifts">Each toolhead's shift in mm, X then Y; T0's is nothing.</param>
    /// <param name="Own">The printer's own offsets when it was read: other ones since, and the shifts no longer hold.</param>
    public sealed record Kept(string Printer, double[][] Shifts, double[][]? Own, DateTime When)
    {
        public bool Any() => Shifts.Any(s => s.Any(v => Math.Abs(v) > 1e-6));
    }

    static readonly object Gate = new();
    static List<Kept>? _all;
    static string? _file;
    internal static string FilePath { get => _file ?? Path.Combine(AppSettings.LocalFolder, "calibration", "toolhead-shifts.json"); set { lock (Gate) (_file, _all) = (value, null); } }

    /// <summary>Something was read or removed on this PC.</summary>
    public static event Action? Changed;

    static List<Kept> All()
    {
        if (_all != null) return _all;
        try { return _all = File.Exists(FilePath) ? JsonSerializer.Deserialize<List<Kept>>(File.ReadAllText(FilePath)) ?? [] : []; }
        catch (Exception e) { Log.Warn($"The toolhead shifts couldn't be read: {e.Message}"); return _all = []; }
    }

    static void Save(List<Kept> all)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(FilePath + ".tmp", FilePath, true);
        _all = all;
    }

    /// <summary>The shifts kept for a printer, or null when there are none.</summary>
    public static Kept? For(string printer)
    {
        lock (Gate) return All().FirstOrDefault(k => k.Printer == printer) is { } k && k.Any() ? k : null;
    }

    static void Put(Kept k)
    {
        lock (Gate) Save([.. All().Where(o => o.Printer != k.Printer), k]);
        Changed?.Invoke();
    }

    /// <summary>
    /// Adds what a print showed to the shifts it was printed with. The printer's own offsets are kept beside them; were
    /// they different last time, the old shifts don't count.
    /// </summary>
    public static Kept Add(string printer, IReadOnlyDictionary<int, (double X, double Y)> read, double[][]? own)
    {
        var was = For(printer) is { } k && SameOwn(k.Own, own) ? k.Shifts : null;
        var shifts = Enumerable.Range(0, Math.Max(read.Keys.Max() + 1, was?.Length ?? 0)).Select(h =>
        {
            var s = was != null && h < was.Length ? was[h] : [0, 0];
            return read.TryGetValue(h, out var r) ? new[] { Math.Round(s[0] + r.X, 3), Math.Round(s[1] + r.Y, 3) } : s;
        }).ToArray();
        if (shifts.Any(s => s.Any(v => Math.Abs(v) > 1)))
            throw new InvalidOperationException("That is more than 1 mm off. Something is loose or a nozzle isn't seated: check the toolheads and run the printer's own calibration.");
        var now = new Kept(printer, shifts, own, DateTime.UtcNow);
        Put(now);
        Log.Info($"Toolhead alignment on {printer}: {Describe(now)}");
        return now;
    }

    /// <summary>Prints go out as sliced again. Kept as nothing rather than removed, so the other PCs hear of it.</summary>
    public static void Clear(string printer)
    {
        if (For(printer) == null) return;
        Put(new(printer, [], null, DateTime.UtcNow));
        Log.Info($"Toolhead alignment on {printer}: removed");
    }

    public static string Describe(Kept k) => string.Join(", ", k.Shifts.Select((s, h) => (s, h)).Where(x => x.s.Any(v => v != 0))
        .Select(x => $"T{x.h} {Mm(x.s[0])} / {Mm(x.s[1])} mm"));

    static string Mm(double v) => v.ToString("+0.00;-0.00;0", Inv);

    static bool SameOwn(double[][]? a, double[][]? b) =>
        a == null || b == null || a.Length == b.Length && a.Zip(b).All(p => p.First.Zip(p.Second).All(v => Math.Abs(v.First - v.Second) < 0.002));

    // ---- the other PCs -----------------------------------------------------------------------------------------------

    public static List<Kept> Share() { lock (Gate) return [.. All()]; }

    /// <summary>Takes in what another PC has: for each printer, the newer one.</summary>
    public static void Merge(List<Kept> theirs)
    {
        lock (Gate)
        {
            var all = All().ToList();
            var changed = false;
            foreach (var t in theirs)
            {
                var i = all.FindIndex(k => k.Printer == t.Printer);
                if (i >= 0 && all[i].When.ToUniversalTime() >= t.When.ToUniversalTime()) continue;
                if (i < 0) all.Add(t); else all[i] = t;
                changed = true;
            }
            if (changed) Save(all);
        }
    }

    /// <summary>On a paired PC: gives the server what was read here and takes what it has.</summary>
    public static async Task ShareAsync()
    {
        if (!App.Settings.IsClient) return;
        try { Merge(await HubClient.ShareAlignmentAsync(Share())); }
        catch (Exception e) { Log.Info("The toolhead shifts weren't shared with the server: " + PlainError.Text(e)); }
    }

    // ---- a file on its way to the printer ----------------------------------------------------------------------------

    /// <summary>The shifts to send a file with, or null. Dropped when the printer was calibrated itself since they were read.</summary>
    public static async Task<Kept?> ForPrintAsync(PrinterViewModel p)
    {
        if (p.IsKobra || For(p.Name) is not { } k) return null;
        if (k.Own == null) return k;
        var own = await p.ToolheadOffsetsAsync() ?? throw new InvalidOperationException($"{p.Name}'s toolhead offsets couldn't be read. Try again in a moment.");
        if (SameOwn(k.Own, own)) return k;
        Log.Info($"{p.Name} was calibrated since its toolheads were lined up from a print: those shifts are dropped");
        Clear(p.Name);
        return null;
    }

    /// <summary>The file's note of the shifts it has, so a copy already on the printer can be checked.</summary>
    public static string Marker(Kept k) => "; ForgeControl: toolheads lined up: " + Describe(k);

    static readonly Regex Tool = new(@"^T(\d+)\s*(;|$)", RegexOptions.Compiled);
    // The U1's bed is 270 mm; right at its edge a move stays as it is rather than leave it.
    const double Low = 1, High = 269;

    /// <summary>
    /// The lines with each toolhead's moves shifted, from the first layer to the end of the print. The start and end code
    /// go to fixed places on the printer and stay as they are.
    /// </summary>
    public static IEnumerable<string> Rewrite(IEnumerable<string> lines, Kept k, Action<int>? moved = null)
    {
        int tool = 0, count = 0;
        bool body = false, relative = false;
        double sx = 0, sy = 0;              // the shift in use
        double? x = null, y = null;         // where the file last went
        bool oweX = false, oweY = false;    // the toolhead changed and this axis hasn't moved since
        foreach (var line in lines)
        {
            if (line.Length > 1)
            {
                if (line[0] == ';')
                {
                    if (line.StartsWith(";LAYER_CHANGE")) body = true;
                    else if (line.StartsWith("; EXECUTABLE_BLOCK_END")) body = false;
                    if (body && !oweX && !oweY && x == null) Use();
                }
                else if (line[0] == 'T' && Tool.Match(line) is { Success: true } t) { tool = int.Parse(t.Groups[1].Value, Inv); if (body) Use(); }
                else if (line.StartsWith("G90")) relative = false;
                else if (line.StartsWith("G91")) relative = true;
                else if (body && !relative && line[0] == 'G' && line[1] is >= '0' and <= '3' && line.Length > 3 && line[2] == ' ' && Move(line) is { } now)
                {
                    count++;
                    yield return now;
                    continue;
                }
            }
            yield return line;
        }
        moved?.Invoke(count);
        yield return Marker(k);

        void Use()
        {
            var s = tool < k.Shifts.Length ? k.Shifts[tool] : [0, 0];
            (oweX, oweY) = (oweX || s[0] != sx, oweY || s[1] != sy);
            (sx, sy) = (s[0], s[1]);
        }

        string? Move(string line)
        {
            var end = line.IndexOf(';');
            if (end < 0) end = line.Length;
            int ix = line.IndexOf('X', 0, end), iy = line.IndexOf('Y', 0, end);
            if (ix < 0 && iy < 0 || sx == 0 && sy == 0 && !oweX && !oweY) { Note(line, ix, ref x); Note(line, iy, ref y); return null; }
            var text = new StringBuilder(line, 0, end, line.Length + 24);
            // The later one first, so the earlier one's place still holds.
            if (ix > iy) { Put(text, line, ix, 'X', sx, ref x, ref oweX); Put(text, line, iy, 'Y', sy, ref y, ref oweY); }
            else { Put(text, line, iy, 'Y', sy, ref y, ref oweY); Put(text, line, ix, 'X', sx, ref x, ref oweX); }
            return text.Append(line, end, line.Length - end).ToString();
        }

        static void Note(string line, int at, ref double? where) { if (at >= 0 && Value(line, at, out _) is { } v) where = v; }

        static void Put(StringBuilder text, string line, int at, char axis, double shift, ref double? where, ref bool owe)
        {
            if (at < 0)
            {
                // The new toolhead moves one way only: the other way it is still where the last one's shift had it.
                if (owe && where is { } still) { while (text.Length > 0 && text[^1] == ' ') text.Length--; text.Append(' ').Append(axis).Append(Num(On(still, shift))).Append(' '); owe = false; }
                return;
            }
            if (Value(line, at, out var length) is not { } v) return;
            text.Remove(at + 1, length).Insert(at + 1, Num(On(v, shift)));
            (where, owe) = (v, false);
        }

        static double On(double v, double shift) => v + shift is >= Low and <= High ? v + shift : v;
        static string Num(double v) => v.ToString("0.###", Inv);

        static double? Value(string line, int at, out int length)
        {
            var i = at + 1;
            while (i < line.Length && (char.IsAsciiDigit(line[i]) || line[i] is '.' or '-' or '+')) i++;
            length = i - at - 1;
            return double.TryParse(line.AsSpan(at + 1, length), NumberStyles.Float, Inv, out var v) ? v : null;
        }
    }

    /// <summary>A copy (same file name, in a temp folder) with the toolheads shifted, or null when the file has no moves this knows.</summary>
    public static string? WriteCopy(string gcode, Kept k)
    {
        var dir = Path.Combine(Path.GetTempPath(), "ForgeControl-align", Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        var copy = Path.Combine(dir, Path.GetFileName(gcode));
        var count = 0;
        using (var w = new StreamWriter(copy, false, new UTF8Encoding(false)) { NewLine = "\n" })
            foreach (var line in Rewrite(File.ReadLines(gcode), k, n => count = n))
                w.WriteLine(line);
        if (count > 0) return copy;
        try { Directory.Delete(dir, true); } catch { /* temp */ }
        return null;
    }
}
