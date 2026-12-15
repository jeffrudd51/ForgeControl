using System.IO;
using System.Text;

namespace ForgeControl.Services;

/// <summary>
/// What the printer does with the filament when a print finishes, picked in the Print window: leave it, unload the
/// toolheads (the spools stay in the ACE), or eject every spool (locked ones stay). It's MultiACE's own after-print
/// step: one command after the end of the print, before the slicer's EXECUTABLE_BLOCK_END line, so it runs only when
/// the print finishes (not when it's cancelled).
/// </summary>
public static class AfterPrint
{
    public const string Leave = "leave", Unload = "unload", Eject = "eject";

    /// <summary>The lines to add, or null for "leave".</summary>
    public static string? Block(string? after) => after switch
    {
        Unload => "; ForgeControl: unload the toolheads after the print\nACE_UNLOAD_ALL_HEADS\n",
        Eject => "; ForgeControl: eject the spools after the print (locked ones stay)\nACE_EJECT_ALL\n",
        _ => null,
    };

    /// <summary>What the Print window and the log call it.</summary>
    public static string Describe(string? after) => after switch
    {
        Unload => "unload the toolheads",
        Eject => "eject all spools (locked ones stay)",
        _ => "leave the filament in",
    };

    const string EndMarker = "EXECUTABLE_BLOCK_END";

    /// <summary>
    /// Where the block goes in <paramref name="path"/>: the start of the "; EXECUTABLE_BLOCK_END" line (the slicer's
    /// end of the printing part; its settings follow), else the end of the file. Returns the byte offset and the
    /// bytes to insert there (with a line break first when the file doesn't end with one).
    /// </summary>
    public static (byte[] Insert, long At)? Placement(string path, string? after)
    {
        if (Block(after) is not { } block) return null;
        using var f = File.OpenRead(path);
        var at = FindEnd(f);
        if (at < 0)
        {
            at = f.Length;
            if (f.Length > 0)
            {
                f.Position = f.Length - 1;
                if (f.ReadByte() != '\n') block = "\n" + block;
            }
        }
        return (Encoding.UTF8.GetBytes(block), at);
    }

    /// <summary>The offset of the last line that is "; EXECUTABLE_BLOCK_END" (spaces allowed), or -1. Only the end of
    /// the file is read: the marker sits just before the slicer's settings block.</summary>
    static long FindEnd(Stream f)
    {
        const int window = 4 * 1024 * 1024;
        var start = Math.Max(0, f.Length - window);
        f.Position = start;
        var bytes = new byte[f.Length - start];
        f.ReadExactly(bytes);
        var text = Encoding.Latin1.GetString(bytes);   // one char per byte, so an index is a byte offset
        for (var i = text.LastIndexOf(EndMarker, StringComparison.Ordinal); i >= 0;
             i = i == 0 ? -1 : text.LastIndexOf(EndMarker, i - 1, StringComparison.Ordinal))
        {
            var lineStart = text.LastIndexOf('\n', i) + 1;
            if (lineStart == 0 && start > 0) continue;          // the line began before what was read
            if (text[lineStart..i].Trim() == ";") return start + lineStart;
        }
        return -1;
    }
}
