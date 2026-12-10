using System.Diagnostics;
using System.Threading;
using System.Windows.Threading;

namespace ForgeControl.Services;

/// <summary>
/// Notes in the log whenever the window stops responding for a second or more (a click would have waited that long),
/// so slow spots can be found and fixed. Runs on its own thread and only asks the window "are you there?" four times
/// a second.
/// </summary>
public static class UiWatch
{
    /// <summary>How long the window may be busy before it's noted.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    const int MaxNotes = 100;   // per run: enough to find a pattern, never filling the log

    public static void Start(Dispatcher ui)
    {
        var thread = new Thread(() => Run(ui)) { IsBackground = true, Name = "UiWatch", Priority = ThreadPriority.BelowNormal };
        thread.Start();
    }

    static void Run(Dispatcher ui)
    {
        var notes = 0;
        while (!ui.HasShutdownStarted && notes < MaxNotes)
        {
            var clock = Stopwatch.StartNew();
            // Input priority: queued where a click would be
            var ping = ui.BeginInvoke(DispatcherPriority.Input, () => { });
            ping.Wait(TimeSpan.FromMinutes(2));
            if (Note(clock.Elapsed) is { } note) { Log.Warn(note); notes++; }
            Thread.Sleep(250);
        }
    }

    /// <summary>The log line for a wait this long, or null when it was quick enough.</summary>
    public static string? Note(TimeSpan waited) =>
        waited < Limit ? null : $"The window didn't respond for {waited.TotalSeconds:0.0} s";
}
