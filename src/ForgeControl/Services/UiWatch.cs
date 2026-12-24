using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Threading;

namespace ForgeControl.Services;

/// <summary>
/// Notes in the log whenever the window stops responding for a second or more (a click would have waited that long),
/// and why: its own work, or a PC too busy or too short of memory to let it run. Runs on its own thread and only asks
/// the window "are you there?" four times a second.
/// </summary>
public static class UiWatch
{
    /// <summary>How long the window may be busy before it's noted.</summary>
    public static readonly TimeSpan Limit = TimeSpan.FromSeconds(1);

    const int MaxNotesPerHour = 40;   // enough to find a pattern, never filling the log

    /// <summary>What went on during a wait.</summary>
    /// <param name="Work">Processor time the window's thread really used.</param>
    /// <param name="PcBusy">How busy the whole PC's processor was, 0 to 1.</param>
    /// <param name="Memory">How full the PC's memory was, 0 to 1.</param>
    /// <param name="Gc">Time ForgeControl stood still to tidy its memory.</param>
    /// <param name="Job">The longest job the window did meanwhile, and how long it took.</param>
    public sealed record Why(TimeSpan Work, double PcBusy, double Memory, TimeSpan Gc, string Job, TimeSpan JobTime);

    static volatile Longest _longest = new(null, 0);
    static long _startedAt;

    sealed record Longest(DispatcherOperation? Op, long Ticks);

    public static void Start(Dispatcher ui)
    {
        ui.Hooks.OperationStarted += (_, _) => _startedAt = Stopwatch.GetTimestamp();
        ui.Hooks.OperationCompleted += (_, e) =>
        {
            var ticks = Stopwatch.GetTimestamp() - _startedAt;
            if (ticks > _longest.Ticks) _longest = new(e.Operation, ticks);
        };
        var thread = new Thread(() => Run(ui)) { IsBackground = true, Name = "UiWatch", Priority = ThreadPriority.AboveNormal };
        thread.Start();
    }

    static void Run(Dispatcher ui)
    {
        var uiThread = IntPtr.Zero;
        try { uiThread = OpenThread(0x0800 /* query limited information */, false, ui.Invoke(GetCurrentThreadId)); }
        catch (TaskCanceledException) { return; }
        int notes = 0, skipped = 0;
        var hour = DateTime.UtcNow;
        while (!ui.HasShutdownStarted)
        {
            _longest = new(null, 0);
            var clock = Stopwatch.StartNew();
            var (work, idle, total, gc) = (ThreadTime(uiThread), IdleTime(out var t0), t0, GC.GetTotalPauseDuration());
            // Input priority: queued where a click would be
            var ping = ui.BeginInvoke(DispatcherPriority.Input, () => { });
            ping.Wait(TimeSpan.FromMinutes(2));
            var waited = clock.Elapsed;
            if (waited >= Limit)
            {
                if (DateTime.UtcNow - hour > TimeSpan.FromHours(1))
                {
                    if (skipped > 0) Log.Warn($"The window didn't respond {skipped} more time{(skipped == 1 ? "" : "s")} in that hour");
                    (hour, notes, skipped) = (DateTime.UtcNow, 0, 0);
                }
                if (notes++ >= MaxNotesPerHour) skipped++;
                else
                {
                    var idleNow = IdleTime(out var totalNow);
                    var span = Math.Max(1, totalNow - total);
                    var longest = _longest;
                    Log.Warn(Note(waited, new Why(ThreadTime(uiThread) - work, Math.Clamp(1 - (double)(idleNow - idle) / span, 0, 1), MemoryUsed(),
                        GC.GetTotalPauseDuration() - gc, JobName(longest.Op), Stopwatch.GetElapsedTime(0, longest.Ticks)))!);
                }
            }
            Thread.Sleep(250);
        }
        if (uiThread != IntPtr.Zero) CloseHandle(uiThread);
    }

    /// <summary>The log line for a wait this long, or null when it was quick enough.</summary>
    public static string? Note(TimeSpan waited, Why? why = null)
    {
        if (waited < Limit) return null;
        var text = $"The window didn't respond for {waited.TotalSeconds:0.0} s";
        if (why == null) return text;
        var cause = why.Work >= waited * 0.5 ? "its own work"
            : why.Gc >= waited * 0.5 ? "tidying its memory"
            : why.Memory >= 0.95 ? "the PC is out of memory"
            : why.PcBusy >= 0.9 ? "the PC was too busy"
            : "it was waiting for something";
        return $"{text}: {cause} (worked {why.Work.TotalSeconds:0.0} s, PC {why.PcBusy * 100:0}% busy, memory {why.Memory * 100:0}% full" +
               (why.JobTime.TotalSeconds >= 0.2 ? $", longest job {why.JobTime.TotalSeconds:0.0} s: {why.Job}" : "") + ")";
    }

    /// <summary>The code behind a job of the window's: a timer's own handler, else the method it was given.</summary>
    static string JobName(DispatcherOperation? op)
    {
        try
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
            if (op == null || typeof(DispatcherOperation).GetField("_method", any)?.GetValue(op) is not Delegate d) return "unknown";
            var timer = d.Target as DispatcherTimer ?? typeof(DispatcherOperation).GetField("_args", any)?.GetValue(op) as DispatcherTimer
                ?? d.Target?.GetType().GetFields(any).Select(f => f.GetValue(d.Target)).OfType<DispatcherTimer>().FirstOrDefault();
            if (timer != null && typeof(DispatcherTimer).GetField("Tick", any)?.GetValue(timer) is Delegate tick) d = tick;
            return $"{d.Method.DeclaringType?.FullName}.{d.Method.Name}";
        }
        catch { return "unknown"; }
    }

    static TimeSpan ThreadTime(IntPtr thread) =>
        thread != IntPtr.Zero && GetThreadTimes(thread, out _, out _, out var kernel, out var user) ? TimeSpan.FromTicks(kernel + user) : TimeSpan.Zero;

    static long IdleTime(out long total)
    {
        if (!GetSystemTimes(out var idle, out var kernel, out var user)) { total = 0; return 0; }
        total = kernel + user;   // the kernel's time includes the idle time
        return idle;
    }

    static double MemoryUsed()
    {
        var m = new MEMORYSTATUSEX { Length = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        return GlobalMemoryStatusEx(ref m) ? m.Load / 100.0 : 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MEMORYSTATUSEX { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }

    [DllImport("kernel32.dll")] static extern int GetCurrentThreadId();
    [DllImport("kernel32.dll")] static extern IntPtr OpenThread(uint access, bool inherit, int id);
    [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] static extern bool GetThreadTimes(IntPtr thread, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long idle, out long kernel, out long user);
    [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX m);
}
