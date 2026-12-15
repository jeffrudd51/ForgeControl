using System.IO;

namespace ForgeControl.Services;

/// <summary>Our slicer as set up on this PC: its program and its settings folder.</summary>
public sealed record InstalledSlicer(string Exe)
{
    public string AppData => Slicers.DataDir;
}

/// <summary>
/// Finds our slicer (our own OrcaSlicer build, the one in the Slicer tab), the slicer ForgeControl converts and
/// re-slices with, and starts its command line. Forca isn't used: its presets are copied in once (<see cref="ImportForcaOnce"/>).
/// </summary>
public static class Slicers
{
    static InstalledSlicer? _current;
    static long _checkedAt;

    /// <summary>
    /// orca-slicer.exe: FORGECONTROL_SLICER_EXE, else the copy in a "slicer" folder next to ForgeControl. Null when
    /// neither is there (then there's no Slicer tab, and converting and re-slicing aren't offered).
    /// </summary>
    public static string? Exe => Current?.Exe;

    /// <summary>
    /// The slicer's own settings folder (presets, printers, its settings): %APPDATA%\ForgeControl\slicer, next to
    /// ForgeControl's. FORGECONTROL_SLICER_DATADIR overrides it (tests).
    /// </summary>
    public static string DataDir =>
        Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR") is { Length: > 0 } d ? d : Path.Combine(AppSettings.Folder, "slicer");

    /// <summary>The slicer, or null when it isn't there. Looked up again every 30 s.</summary>
    public static InstalledSlicer? Current
    {
        get
        {
            var now = Environment.TickCount64;
            if (_checkedAt != 0 && now - _checkedAt < 30_000) return _current;
            _current = Find();
            _checkedAt = now;
            return _current;
        }
    }

    static InstalledSlicer? Find()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_EXE") is { Length: > 0 } p)
            return File.Exists(p) ? new InstalledSlicer(p) : null;
        var bundled = Path.Combine(AppContext.BaseDirectory, "slicer", "orca-slicer.exe");
        return File.Exists(bundled) ? new InstalledSlicer(bundled) : null;
    }

    /// <summary>How long the slicer's own log files are kept, and how much of them in all.</summary>
    public static readonly TimeSpan LogsKeptFor = TimeSpan.FromDays(7);
    public const long LogsMaxBytes = 150L * 1024 * 1024;

    /// <summary>
    /// The slicer writes a new log in its settings folder's "log" each time it starts, about 6 MB an hour while it
    /// runs, and never removes one. Deletes logs older than <see cref="LogsKeptFor"/>, then the oldest until the rest
    /// fit in <see cref="LogsMaxBytes"/>. A log still open (the running slicer's) is skipped. Returns the bytes freed.
    /// </summary>
    public static long TrimLogs(string folder, DateTime now, TimeSpan keep, long maxBytes)
    {
        if (!Directory.Exists(folder)) return 0;
        var files = new DirectoryInfo(folder).GetFiles().OrderBy(f => f.LastWriteTime).ToList();
        long total = files.Sum(f => f.Length), freed = 0;
        foreach (var f in files)
        {
            if (f.LastWriteTime >= now - keep && total <= maxBytes) break;
            var size = f.Length; // read first: a deleted FileInfo can't say its size
            try { f.Delete(); total -= size; freed += size; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return freed;
    }

    /// <summary><see cref="TrimLogs(string, DateTime, TimeSpan, long)"/> on this PC's slicer logs; logs what it freed.</summary>
    public static void TrimLogs()
    {
        try
        {
            var freed = TrimLogs(Path.Combine(DataDir, "log"), DateTime.Now, LogsKeptFor, LogsMaxBytes);
            if (freed > 0) Log.Info($"Slicer: removed old log files ({freed / (1024 * 1024)} MB)");
        }
        catch (Exception ex) { Log.Warn($"Slicer: couldn't tidy its log files: {ex.Message}"); }
    }

    /// <summary>Looks for the slicer again now.</summary>
    public static void Refresh() => _checkedAt = 0;

    /// <summary>Starts the slicer's command line in <paramref name="work"/>, hidden, on its own settings folder. It writes its log there.</summary>
    public static System.Diagnostics.Process Start(string work, IEnumerable<string> args)
    {
        var slicer = Current ?? throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't set up on this PC.");
        var psi = new System.Diagnostics.ProcessStartInfo(slicer.Exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden, WorkingDirectory = work,
        };
        Directory.CreateDirectory(DataDir);
        psi.ArgumentList.Add("--datadir");
        psi.ArgumentList.Add(DataDir);
        // Projects saved by a newer Bambu Studio (2.7…) are otherwise refused outright: "File Version 2.7.1.62 not
        // supported by current cli version 2.5.3".
        psi.ArgumentList.Add("--allow-newer-file");
        foreach (var a in args) psi.ArgumentList.Add(a);
        return System.Diagnostics.Process.Start(psi) ?? throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't start.");
    }

    /// <summary>Forca's settings folder, read only by <see cref="ImportForcaOnce"/>.</summary>
    static string ForcaFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ForcaSlicer");

    /// <summary>Marks the slicer's folder as having had Forca's presets copied in.</summary>
    static string ImportedMark => Path.Combine(DataDir, "imported-from-forca.txt");

    /// <summary>
    /// The first time: copies your presets (and which printers and presets were picked) from Forca into the slicer's
    /// own folder, so nothing set up in Forca is lost. After that Forca is never read again; nothing in it is changed.
    /// </summary>
    public static void ImportForcaOnce()
    {
        try
        {
            if (File.Exists(ImportedMark)) return;
            Directory.CreateDirectory(DataDir);
            var copied = 0;
            var from = Path.Combine(ForcaFolder, "user");
            if (Directory.Exists(from))
                foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                {
                    if (file.EndsWith(".cereal", StringComparison.OrdinalIgnoreCase)) continue;
                    var to = Path.Combine(DataDir, "user", Path.GetRelativePath(from, file));
                    if (File.Exists(to) && File.GetLastWriteTimeUtc(to) >= File.GetLastWriteTimeUtc(file)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(file, to, true);
                    copied++;
                }
            var conf = Path.Combine(DataDir, "OrcaSlicer.conf");
            if (!File.Exists(conf) && File.Exists(Path.Combine(ForcaFolder, "OrcaSlicer.conf")))
            {
                File.Copy(Path.Combine(ForcaFolder, "OrcaSlicer.conf"), conf);
                copied++;
            }
            File.WriteAllText(ImportedMark, $"Forca's presets were copied in on {DateTime.Now:yyyy-MM-dd HH:mm} ({copied} file(s)). Delete this file to copy them again.\r\n");
            Log.Info($"Slicer: copied {copied} file(s) of Forca's presets into {DataDir} (once)");
        }
        catch (Exception ex) { Log.Warn("Slicer: couldn't copy Forca's presets", ex); }
    }
}
