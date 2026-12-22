using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace ForgeControl.Services;

/// <summary>
/// ForgeControl Slicer travels inside ForgeControl-Setup.exe: tools\pack-slicer.ps1 appends a zip of it after the program
/// (the .NET bundle doesn't mind what follows it), then a trailer:
/// <c>[zip][64-char hex SHA-256 of the zip][8-byte zip length, little-endian]["FGSLICER"]</c>.
/// Installing unpacks it to &lt;install dir&gt;\slicer when it differs from what's there. The installed exe keeps the
/// zip, so the copy a server hands its clients (/api/update) carries the slicer too.
/// </summary>
public static class SlicerPayload
{
    public static readonly byte[] Magic = Encoding.ASCII.GetBytes("FGSLICER");
    public const int TrailerLength = 64 + 8 + 8;
    const string StampFile = ".forge-payload";

    public record Info(long Offset, long Length, string Hash);

    /// <summary>The zip appended to this file, or null when there's none.</summary>
    public static Info? Find(string exe)
    {
        using var f = File.OpenRead(exe);
        return Find(f);
    }

    public static Info? Find(Stream f)
    {
        if (f.Length < TrailerLength) return null;
        var t = new byte[TrailerLength];
        f.Seek(-TrailerLength, SeekOrigin.End);
        f.ReadExactly(t);
        if (!t.AsSpan(TrailerLength - 8).SequenceEqual(Magic)) return null;
        var length = BitConverter.ToInt64(t, 64);
        var offset = f.Length - TrailerLength - length;
        if (length <= 0 || offset < 0) return null;
        return new Info(offset, length, Encoding.ASCII.GetString(t, 0, 64));
    }

    /// <summary>The slicer folder next to an installed ForgeControl.exe.</summary>
    public static string FolderFor(string installDir) => Path.Combine(installDir, "slicer");

    /// <summary>
    /// Unpacks the slicer carried by <paramref name="exe"/> into &lt;installDir&gt;\slicer, unless the same one is
    /// already there. A setup without a slicer leaves the folder alone. Returns true when it unpacked.
    /// </summary>
    public static bool Install(string exe, string installDir)
    {
        if (Find(exe) is not { } info) return false;
        var dest = FolderFor(installDir);
        var stamp = Path.Combine(dest, StampFile);
        if (File.Exists(Path.Combine(dest, "orca-slicer.exe")) && File.Exists(stamp)
            && File.ReadAllText(stamp).Trim().Equals(info.Hash, StringComparison.OrdinalIgnoreCase))
            return false;

        var started = Stopwatch.StartNew();
        CloseSlicers(dest);
        var fresh = dest + ".new";
        if (Directory.Exists(fresh)) Directory.Delete(fresh, recursive: true);
        using (var f = File.OpenRead(exe))
        using (var zip = new ZipArchive(new SubStream(f, info.Offset, info.Length), ZipArchiveMode.Read))
            zip.ExtractToDirectory(fresh);
        File.WriteAllText(Path.Combine(fresh, StampFile), info.Hash);

        // Swap: the old folder steps aside, the new one moves in. Antivirus often holds freshly unpacked files for a
        // moment, so each move is tried for a while; if the new one still can't move in, the old one goes back
        // (a failed swap once left no slicer at all, and so no Slicer tab).
        var old = dest + ".old";
        try { if (Directory.Exists(old)) Directory.Delete(old, recursive: true); } catch { }
        string? aside = null;
        if (Directory.Exists(dest))
        {
            aside = Directory.Exists(old) ? old + "-" + DateTime.Now.Ticks : old;
            Retry(() => Directory.Move(dest, aside));
        }
        try { Retry(() => Directory.Move(fresh, dest)); }
        catch
        {
            if (aside != null && !Directory.Exists(dest)) try { Directory.Move(aside, dest); } catch { }
            throw;
        }
        foreach (var o in Directory.GetDirectories(installDir, "slicer.old*"))
            try { Directory.Delete(o, recursive: true); } catch { /* still in use: next install */ }
        Log.Info($"ForgeControl Slicer unpacked in {started.Elapsed.TotalSeconds:0.0} s");
        return true;
    }

    /// <summary>Runs a file move, trying again for up to 15 s while something holds the files.</summary>
    static void Retry(Action move)
    {
        for (var i = 0; ; i++)
        {
            try { move(); return; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException && i < 30) { Thread.Sleep(500); }
        }
    }

    /// <summary>
    /// ForgeControl started without its slicer (an install that couldn't put it in place): unpacks it from its own exe,
    /// which still carries it. True when the slicer is there afterwards.
    /// </summary>
    public static bool RepairIfMissing()
    {
        try
        {
            var exe = Environment.ProcessPath;
            var dir = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
            if (exe == null || File.Exists(Path.Combine(FolderFor(dir), "orca-slicer.exe")) || Find(exe) == null) return false;
            Log.Info("ForgeControl Slicer is missing next to ForgeControl: unpacking it again");
            Install(exe, dir);
            return File.Exists(Path.Combine(FolderFor(dir), "orca-slicer.exe"));
        }
        catch (Exception e)
        {
            Log.Warn("Couldn't put ForgeControl Slicer back", e);
            return false;
        }
    }

    /// <summary>Ends any slicer still running from that folder (its files can't be replaced while it runs, and with
    /// ForgeControl closed one still running there is left over: nothing shows it).</summary>
    internal static void CloseSlicers(string folder)
    {
        foreach (var p in Process.GetProcessesByName("orca-slicer"))
        {
            try
            {
                if (p.MainModule?.FileName is { } path && path.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                {
                    p.Kill();
                    p.WaitForExit(10_000);
                }
            }
            catch { }
            finally { p.Dispose(); }
        }
    }

    /// <summary>A read-only window onto part of another stream.</summary>
    sealed class SubStream(Stream inner, long start, long length) : Stream
    {
        long _pos;
        public override bool CanRead => true;
        public override bool CanSeek => true;
        public override bool CanWrite => false;
        public override long Length => length;
        public override long Position { get => _pos; set => _pos = Math.Clamp(value, 0, length); }
        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));
        public override int Read(Span<byte> buffer)
        {
            var n = (int)Math.Min(buffer.Length, length - _pos);
            if (n <= 0) return 0;
            inner.Position = start + _pos;
            n = inner.Read(buffer[..n]);
            _pos += n;
            return n;
        }
        public override long Seek(long offset, SeekOrigin origin) => Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _pos + offset,
            _ => length + offset,
        };
        public override void Flush() { }
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
