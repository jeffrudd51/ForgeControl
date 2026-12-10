using System.IO;

namespace ForgeControl.Services;

/// <summary>
/// Moves the whole Library (every project, the slicer profiles master copy, queue files) to another folder. On the same
/// drive it's one rename. To another drive everything is copied, checked (every file there, same sizes), and only then
/// is the old folder sent to the Recycle Bin, so nothing is lost if the copy fails part way.
/// </summary>
public static class LibraryMover
{
    /// <summary>Why the Library can't be moved to <paramref name="to"/> now, or null.</summary>
    public static string? Problem(string from, string to)
    {
        var a = Full(from);
        var b = Full(to);
        if (string.Equals(a, b, StringComparison.OrdinalIgnoreCase)) return "That's where the Library is now.";
        if (b.StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase)) return "The new folder can't be inside the current Library.";
        if (a.StartsWith(b + "\\", StringComparison.OrdinalIgnoreCase)) return "The new folder already contains the current Library. Choose an empty or new folder.";
        if (Directory.Exists(b) && Directory.EnumerateFileSystemEntries(b).Any()) return "The new folder isn't empty. Choose an empty or new folder to move the Library into.";
        if (App.Runs?.HasActive == true) return "Plates are waiting or printing from the queue. Move the Library once the queue is empty.";
        return null;
    }

    static string Full(string p) => Path.GetFullPath(p).TrimEnd('\\');

    /// <summary>Moves it; progress reports a line for the window. Throws with a reason if it can't.</summary>
    public static void Move(string from, string to, IProgress<string>? progress)
    {
        var (a, b) = (Full(from), Full(to));
        if (string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase))
        {
            // Same drive: one rename (instant, all or nothing). The target folder may exist but is empty.
            progress?.Report("Moving the Library…");
            if (Directory.Exists(b)) Directory.Delete(b);
            Directory.CreateDirectory(Path.GetDirectoryName(b)!);
            Directory.Move(a, b);
            Log.Info($"Library moved from {a} to {b}");
            return;
        }

        // Another drive: copy, check, then the old one to the Recycle Bin.
        var files = Directory.EnumerateFiles(a, "*", SearchOption.AllDirectories).ToList();
        var total = files.Sum(f => new FileInfo(f).Length);
        long done = 0;
        var lastReport = 0L;
        Directory.CreateDirectory(b);
        foreach (var dir in Directory.EnumerateDirectories(a, "*", SearchOption.AllDirectories))
            Directory.CreateDirectory(Path.Combine(b, Path.GetRelativePath(a, dir)));
        for (var i = 0; i < files.Count; i++)
        {
            var target = Path.Combine(b, Path.GetRelativePath(a, files[i]));
            File.Copy(files[i], target, overwrite: true);
            done += new FileInfo(files[i]).Length;
            if (Environment.TickCount64 - lastReport > 250 || i == files.Count - 1)
            {
                lastReport = Environment.TickCount64;
                progress?.Report($"Copying the Library… {done / (1024 * 1024):N0} of {total / (1024 * 1024):N0} MB ({i + 1:N0} of {files.Count:N0} files)");
            }
        }
        progress?.Report("Checking the copy…");
        foreach (var f in files)
        {
            var target = Path.Combine(b, Path.GetRelativePath(a, f));
            if (!File.Exists(target) || new FileInfo(target).Length != new FileInfo(f).Length)
                throw new IOException($"{Path.GetRelativePath(a, f)} didn't copy correctly. The Library stays where it was; the partial copy is in {b}.");
        }
        progress?.Report("Sending the old folder to the Recycle Bin…");
        try
        {
            Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(a, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs,
                Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        }
        catch (Exception e) { Log.Warn($"Library copied to {b}, but the old folder {a} couldn't go to the Recycle Bin", e); }
        Log.Info($"Library moved from {a} to {b} ({files.Count} files, {total / (1024 * 1024)} MB)");
    }
}
