using System.Buffers;
using System.Globalization;
using System.IO;
using System.Text;

namespace ForgeControl.Services;

/// <summary>
/// What's worth knowing about a sliced plate before it prints: a first layer too thin to stick, or a big part printed
/// solid. Only ever a note, never a question, and nothing at all for a plate that looks right.
/// </summary>
public static class PrintAdvice
{
    /// <summary>Solid is worth a word from this size: small and flat things (a lithophane) are solid on purpose.</summary>
    const double SolidGrams = 60, SolidHeight = 8;

    static readonly Dictionary<string, IReadOnlyList<string>> Cache = new();

    /// <summary>The notes for a sliced file, worst first; empty when there's nothing to say or it can't be read.</summary>
    public static IReadOnlyList<string> For(string? gcode)
    {
        if (gcode == null) return [];
        try
        {
            var fi = new FileInfo(gcode);
            if (!fi.Exists) return [];
            var key = $"{gcode}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
            lock (Cache) if (Cache.TryGetValue(key, out var known)) return known;
            var notes = Read(gcode);
            lock (Cache) Cache[key] = notes;
            return notes;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return []; }
    }

    static List<string> Read(string gcode)
    {
        double first = 0, nozzle = 0, infill = 0, grams = 0, height = 0;
        using var fs = new FileStream(gcode, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        // The height is in the header, the settings at the end.
        foreach (var line in Lines(fs, 0, 64 * 1024))
            if (line.StartsWith("; max_z_height:")) height = Num(line[15..]);
        foreach (var line in Lines(fs, Math.Max(0, fs.Length - 4 * 1048576), 4 * 1048576))
        {
            if (!line.StartsWith("; ") || line.IndexOf(" = ", StringComparison.Ordinal) is var eq && eq < 0) continue;
            var value = line[(eq + 3)..];
            switch (line[2..eq])
            {
                case "initial_layer_print_height": first = Num(value); break;
                case "nozzle_diameter": nozzle = Num(value); break;
                case "sparse_infill_density": infill = Num(value); break;
                case "total filament used [g]": grams = Num(value); break;
            }
        }
        var notes = new List<string>();
        if (first > 0 && nozzle > 0 && first < nozzle * 0.3 - 1e-6)
            notes.Add($"the first layer is only {first.ToString("0.##", CultureInfo.InvariantCulture)} mm, so it may not stick");
        // A part of its own can have less infill than the print's setting (a lithophane's stand): then it isn't all solid.
        if (infill >= 95 && grams >= SolidGrams && height >= SolidHeight && !Contains(fs, ";TYPE:Sparse infill"u8))
            notes.Add($"it prints solid ({infill:0}% infill), which takes much longer");
        return notes;
    }

    static IEnumerable<string> Lines(FileStream fs, long from, int most)
    {
        fs.Seek(from, SeekOrigin.Begin);
        var bytes = new byte[Math.Min(most, fs.Length - from)];
        fs.ReadExactly(bytes);
        using var r = new StringReader(Encoding.UTF8.GetString(bytes));
        while (r.ReadLine() is { } line) yield return line;
    }

    /// <summary>Whether the file has this text anywhere (a hundred MB takes about a tenth of a second).</summary>
    static bool Contains(FileStream fs, ReadOnlySpan<byte> text)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(1 << 20);
        try
        {
            fs.Seek(0, SeekOrigin.Begin);
            int kept = 0, read;
            while ((read = fs.Read(buffer, kept, buffer.Length - kept)) > 0)
            {
                var filled = kept + read;
                if (buffer.AsSpan(0, filled).IndexOf(text) >= 0) return true;
                kept = Math.Min(text.Length - 1, filled);   // the text may lie across two reads
                buffer.AsSpan(filled - kept, kept).CopyTo(buffer);
            }
            return false;
        }
        finally { ArrayPool<byte>.Shared.Return(buffer); }
    }

    static double Num(string v) =>
        double.TryParse(v.Split(',')[0].Trim().TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
}
