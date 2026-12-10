using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// ForgeControl's log: %APPDATA%\ForgeControl\forgecontrol.log (the newest 2 MB, then forgecontrol.1.log). One line per
/// event: time, level, what happened. Problems that used to be ignored silently are written here, so ⚙ Settings →
/// Diagnostics and the log can say what went wrong. Keys and tokens are never written.
/// </summary>
public static class Log
{
    const long MaxBytes = 2 * 1024 * 1024;
    static readonly object Gate = new();
    static readonly Queue<string> RecentLines = new();
    static readonly Regex Secrets = new(@"(Bearer\s+|key=|token=|""(HubKey|ForcaToken|Key)""\s*:\s*"")[^\s""&]+",
                                        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    public static string FilePath => Path.Combine(AppSettings.Folder, "forgecontrol.log");
    static string OldPath => Path.Combine(AppSettings.Folder, "forgecontrol.1.log");

    public static void Info(string message) => Write("INFO", message);
    public static void Warn(string message, Exception? e = null) => Write("WARN", With(message, e));
    public static void Error(string message, Exception? e = null) => Write("ERROR", With(message, e, full: true));

    /// <summary>The last <paramref name="count"/> lines written this session (for Diagnostics).</summary>
    public static List<string> Recent(int count = 50)
    {
        lock (Gate) return RecentLines.Skip(Math.Max(0, RecentLines.Count - count)).ToList();
    }

    /// <summary>Warnings and errors written this session.</summary>
    public static int Problems { get; private set; }

    static string With(string message, Exception? e, bool full = false) =>
        e == null ? message : full ? $"{message}: {e}" : $"{message}: {e.GetType().Name}: {e.Message}";

    static void Write(string level, string message)
    {
        var line = $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {level,-5} {Secrets.Replace(message, "$1•••").Replace("\r", "").Replace("\n", "\n    ")}";
        lock (Gate)
        {
            if (level != "INFO") Problems++;
            RecentLines.Enqueue(line);
            while (RecentLines.Count > 500) RecentLines.Dequeue();
            try
            {
                Directory.CreateDirectory(AppSettings.Folder);
                if (File.Exists(FilePath) && new FileInfo(FilePath).Length > MaxBytes) File.Move(FilePath, OldPath, overwrite: true);
                File.AppendAllText(FilePath, line + Environment.NewLine, Encoding.UTF8);
            }
            catch { /* the log itself can't be written (disk full?): keep going, the recent lines stay in memory */ }
        }
    }
}
