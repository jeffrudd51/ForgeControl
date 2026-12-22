using System.IO;

namespace ForgeControl.Services;

/// <summary>
/// An update must never lose unsaved work in the Slicer tab. When the installer asks this copy to quit while the
/// slicer's window title starts with '*' (its project has unsaved changes), this copy stays open, shows a line in the
/// update bar and checks again every 30 s. It exits (and the installer carries on) once the work is saved or the
/// slicer is closed. When the installer is gone first (the publish script gave up), the wait ends and the line goes.
/// </summary>
public static class UpdateWait
{
    /// <summary>The line in the update bar while the update waits for the slicer.</summary>
    public const string Line = "Save or close your work in the Slicer tab; the update installs as soon as you do.";

    /// <summary>Written while an update waits for the slicer: the setup window and the publish script read it.</summary>
    public static string StatusFile => Path.Combine(AppSettings.LocalFolder, "update-waiting-slicer.txt");

    /// <summary>The slicer's title starts with '*' while its project has unsaved changes, or a preset has been edited but not saved (ForgeControl Slicer's patch puts has_current_preset_changes() in the title too).</summary>
    public static bool Unsaved(string? title) => title != null && title.TrimStart().StartsWith('*');

    /// <summary>An update is waiting for the slicer to be saved or closed.</summary>
    public static bool IsWaiting => File.Exists(StatusFile);

    public static void MarkWaiting()
    {
        try
        {
            Directory.CreateDirectory(AppSettings.LocalFolder);
            File.WriteAllText(StatusFile, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        catch { /* the wait itself does not depend on the file */ }
    }

    public static void ClearWaiting()
    {
        try { if (File.Exists(StatusFile)) File.Delete(StatusFile); } catch { }
    }
}

/// <summary>
/// One update's wait for the slicer (<see cref="UpdateWait"/>): the state and its rechecks, without timers or files,
/// so a test can drive it with a fake slicer.
/// </summary>
public sealed class SlicerWait
{
    /// <summary>How often the wait looks again.</summary>
    public static readonly TimeSpan CheckInterval = TimeSpan.FromSeconds(30);

    readonly Func<bool> _unsaved, _installerAlive;
    readonly Action _show, _hide, _proceed;
    readonly Action<string>? _log;

    /// <param name="unsaved">True while the slicer is open and its title starts with '*'.</param>
    /// <param name="installerAlive">True while the installer (setup) that asked this copy to quit is still running.</param>
    /// <param name="show">Show the line in the update bar.</param>
    /// <param name="hide">Hide the line in the update bar.</param>
    /// <param name="proceed">Exit this copy now (the installer carries on).</param>
    public SlicerWait(Func<bool> unsaved, Func<bool> installerAlive, Action show, Action hide, Action proceed, Action<string>? log = null)
    {
        _unsaved = unsaved;
        _installerAlive = installerAlive;
        _show = show;
        _hide = hide;
        _proceed = proceed;
        _log = log;
    }

    /// <summary>The wait is on (the line is shown).</summary>
    public bool Waiting { get; private set; }

    /// <summary>How many rechecks ran.</summary>
    public int Checks { get; private set; }

    /// <summary>
    /// The installer asks this copy to quit. True: wait (the slicer has unsaved work, the line is shown); false: go
    /// on and exit now (there is nothing to lose).
    /// </summary>
    public bool Request()
    {
        if (!_unsaved()) return false;
        if (Waiting) return true;
        Waiting = true;
        _log?.Invoke("the slicer has unsaved work: waiting for it to be saved or closed before the update");
        _show();
        return true;
    }

    /// <summary>
    /// One recheck. Exit once the work is saved or the slicer closed; stop waiting when the installer is gone.
    /// </summary>
    public void Check()
    {
        if (!Waiting) return;
        Checks++;
        if (!_installerAlive())
        {
            Waiting = false;
            _log?.Invoke("the installer is gone: the update stopped waiting for the slicer");
            _hide();
            return;
        }
        if (_unsaved()) return;
        Waiting = false;
        _log?.Invoke("the slicer's work is saved or closed: the update goes on");
        _hide();
        _proceed();
    }
}
