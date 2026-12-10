using System.Collections.ObjectModel;
using System.IO;
using System.Windows;

namespace ForgeControl.Services;

/// <summary>
/// Watches the Downloads folder for 3D models and zips, and lists each new one once it has finished downloading, so
/// the Library can offer to add it. Nothing is added without a click. Browsers download to a temporary name
/// (.crdownload, .part) and rename it at the end, so a rename counts as a new file.
/// </summary>
public static class DownloadWatcher
{
    static FileSystemWatcher? _fsw;
    static readonly HashSet<string> Seen = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>New downloads to offer, oldest first. Changed on the UI thread.</summary>
    public static ObservableCollection<string> Pending { get; } = new();

    public static void Apply(AppSettings s)
    {
        if (s.WatchDownloads) Start();
        else Stop();
    }

    static void Start()
    {
        if (_fsw != null) return;
        var dir = DownloadImport.DownloadsFolder;
        if (!Directory.Exists(dir)) { Log.Warn($"Downloads folder {dir} not found; new downloads won't be offered."); return; }
        try
        {
            _fsw = new FileSystemWatcher(dir) { IncludeSubdirectories = false, NotifyFilter = NotifyFilters.FileName | NotifyFilters.Size };
            _fsw.Created += (_, e) => Consider(e.FullPath);
            _fsw.Renamed += (_, e) => Consider(e.FullPath);
            _fsw.EnableRaisingEvents = true;
        }
        catch (Exception e) { Log.Warn($"Can't watch {dir}: {e.Message}"); _fsw = null; }
    }

    static void Stop()
    {
        _fsw?.Dispose();
        _fsw = null;
        Application.Current?.Dispatcher.BeginInvoke(() => Pending.Clear());
    }

    /// <summary>Not offered again (Add to Library or Not this one).</summary>
    public static void Done(string file) => Pending.Remove(file);

    static void Consider(string file)
    {
        var ext = Path.GetExtension(file);
        if (!DownloadImport.Kinds.Contains(ext, StringComparer.OrdinalIgnoreCase)) return;
        lock (Seen) if (!Seen.Add(file)) return;
        _ = Task.Run(async () =>
        {
            // Finished when its size has stayed the same for a few seconds and nothing is writing to it.
            long last = -1;
            for (var i = 0; i < 600; i++)
            {
                await Task.Delay(2000);
                if (!File.Exists(file)) { lock (Seen) Seen.Remove(file); return; }
                long size;
                try { size = new FileInfo(file).Length; } catch { continue; }
                if (size > 0 && size == last && CanRead(file)) break;
                last = size;
            }
            if (!DownloadImport.IsCandidate(file)) return;
            Log.Info($"New download to offer: {Path.GetFileName(file)}");
            Application.Current?.Dispatcher.BeginInvoke(() => { if (!Pending.Contains(file)) Pending.Add(file); });
        });
    }

    static bool CanRead(string file)
    {
        try { using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read); return true; }
        catch { return false; }
    }
}
