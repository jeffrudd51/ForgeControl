using System.IO;
using System.Windows.Threading;

namespace ForgeControl.Services;

/// <summary>What a backup run did: the new backup (null when nothing changed) and the line to show.</summary>
public sealed record BackupOutcome(BackupInfo? Info, string Text, bool Ok);

/// <summary>
/// Runs the Library's backups, by itself every day or every week when asked, and keeps the last result in the
/// settings so Settings and the "needs attention" bar can say how it went. One backup runs at a time.
/// </summary>
public static class BackupRunner
{
    static readonly SemaphoreSlim Gate = new(1, 1);
    static DispatcherTimer? _timer;
    static bool _running;

    /// <summary>The folder backups go to: the one picked in Settings, or Documents\ForgeControl\Backups.</summary>
    public static string FolderOf(AppSettings s) =>
        s.BackupFolder is { Length: > 0 } f ? f : LibraryBackup.DefaultFolder();

    /// <summary>Automatic backups are on (never on a client: the Library lives on the server).</summary>
    public static bool IsOn(AppSettings s) => !s.IsClient && s.BackupEvery is "day" or "week";

    /// <summary>True when a backup should run now: one is due, and a failure has waited an hour.</summary>
    public static bool IsDue(AppSettings s, DateTime now)
    {
        if (!IsOn(s) || string.IsNullOrEmpty(s.ProjectsFolder)) return false;
        // A failure is tried again after an hour, not on every look.
        if (s.BackupLastTried is { } tried && !s.BackupLastOk && now - tried < TimeSpan.FromHours(1)) return false;
        if (s.BackupLastAt is not { } last) return true;
        var every = s.BackupEvery == "week" ? TimeSpan.FromDays(7) : TimeSpan.FromDays(1);
        return now - last >= every;
    }

    /// <summary>The Library folder is there and has no project in it.</summary>
    static bool IsEmpty(string folder)
    {
        try { return Directory.Exists(folder) && !Directory.EnumerateFiles(folder, "project.json", new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1 }).Any(); }
        catch { return false; }
    }

    /// <summary>One short line for "needs attention", or null when all is well.</summary>
    public static string? Attention(AppSettings s, DateTime now)
    {
        if (s.IsClient || string.IsNullOrEmpty(s.ProjectsFolder)) return null;
        if (s.BackupLastTried is { } tried && !s.BackupLastOk && now - tried < TimeSpan.FromDays(1))
            return "The last Library backup failed";
        var last = s.BackupLastAt;
        // With the daily backup off and none ever made, there is nothing to put right: say nothing.
        // The same on a new PC with nothing saved yet.
        if (last == null) return IsOn(s) && !IsEmpty(s.ProjectsFolder) ? "No Library backup yet" : null;
        var days = (int)(now - last.Value).TotalDays;
        if (!IsOn(s)) return days >= 14 ? $"The last Library backup is {days} days old" : null;
        var every = s.BackupEvery == "week" ? 7 : 1;
        return days >= every + 1 ? $"The last Library backup is {days} days old" : null;
    }

    /// <summary>Makes a backup (only the changes unless full), records how it went and returns the line to show.</summary>
    public static async Task<BackupOutcome> RunAsync(AppSettings s, bool full, IProgress<string>? progress = null)
    {
        if (!await Gate.WaitAsync(0)) return new(null, "A backup is already running.", false);
        try
        {
            var root = s.ProjectsFolder ?? "";
            if (root.Length == 0 || !Directory.Exists(root))
                return Record(s, null, "Backup failed: there is no Library folder to back up.", false);
            var folder = FolderOf(s);
            var info = await Task.Run(() => full
                ? LibraryBackup.MakeFull(root, folder, progress: progress)
                : LibraryBackup.MakeIncremental(root, folder, progress));
            // Old copies would pile up for ever: keep the newest three whole chains, and say what went.
            var removed = await Task.Run(() => LibraryBackup.PruneOld(root, folder));
            if (removed > 0) Log.Info($"Library backup: removed {removed} old backup{(removed == 1 ? "" : "s")}.");
            var text = info == null
                ? "Nothing changed since the last backup."
                : $"{(info.IsFull ? "Full backup" : "Saved the changes")}: {info.Projects.Count} project{(info.Projects.Count == 1 ? "" : "s")} " +
                  $"({BackupInfo.Size(info.Bytes)}) in {info.Name}." + InUse(info.Skipped);
            return Record(s, info, text, true);
        }
        catch (Exception e)
        {
            Log.Warn("Library backup failed", e);
            return Record(s, null, "Backup failed: " + e.Message, false);
        }
        finally { Gate.Release(); }
    }

    /// <summary>" 2 files in use were left for the next backup.", or nothing when none was left out.</summary>
    static string InUse(int skipped) => skipped switch
    {
        0 => "",
        1 => " 1 file in use was left for the next backup.",
        _ => $" {skipped} files in use were left for the next backup.",
    };

    static BackupOutcome Record(AppSettings s, BackupInfo? info, string text, bool ok)
    {
        s.BackupLastTried = DateTime.Now;
        s.BackupLastOk = ok;
        s.BackupLastResult = text;
        if (ok) s.BackupLastAt = DateTime.Now;
        s.Save();
        return new(info, text, ok);
    }

    /// <summary>
    /// Looks every 10 minutes. The first look is 10 minutes in too, not 20 seconds: a first backup can copy the whole
    /// Library, and the server has just been busy starting the printers.
    /// </summary>
    public static void Start()
    {
        if (_timer != null) return;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(10) };
        _timer.Tick += async (_, _) => await MaybeRunAsync();
        _timer.Start();
    }

    static async Task MaybeRunAsync()
    {
        // Not while a gcode is coming in: the backup would fight a print's download for the same disk.
        if (_running || Staging.IsBusy || !IsDue(App.Settings, DateTime.Now)) return;
        _running = true;
        try
        {
            var outcome = await RunAsync(App.Settings, full: false);
            Log.Info("Automatic backup: " + outcome.Text);
        }
        finally { _running = false; }
    }
}
