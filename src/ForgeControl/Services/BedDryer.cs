using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>A spool drying on a printer's bed.</summary>
public sealed class BedDry
{
    public string Printer { get; set; } = "";
    public int Temp { get; set; }
    public DateTime Started { get; set; }
    public DateTime Until { get; set; }
}

public enum BedStep { Keep, Done, Printing, Changed, TooHot }

/// <summary>
/// Dries a spool on a U1's bed: the bed heats, nothing moves. A U1 turns its heaters off by itself after 5 idle minutes
/// (Klipper's idle_timeout), so the temperature is asked for again every minute. That is also the safety net: when
/// ForgeControl, the PC or the network stops, the bed goes cold on its own. Runs on the server (or a single PC).
/// </summary>
public sealed class BedDryer
{
    public const int Coolest = 35, Hottest = 70, LongestHours = 12, ChamberLimit = 60;
    static readonly TimeSpan Every = TimeSpan.FromMinutes(1), Settle = TimeSpan.FromMinutes(2);

    readonly ObservableCollection<PrinterViewModel> _printers;
    readonly System.Windows.Threading.DispatcherTimer _timer;

    public BedDryer(ObservableCollection<PrinterViewModel> printers)
    {
        _printers = printers;
        _timer = new() { Interval = Every };
        _timer.Tick += (_, _) => _ = TickAsync(DateTime.Now);
        // ForgeControl restarted (an update, say): carry on. A longer gap shows as a bed that's off, and ends it.
        if (App.Settings.BedDries.Count > 0) _timer.Start();
        Show();
    }

    static List<BedDry> Runs => App.Settings.BedDries;
    public BedDry? For(string printer) => Runs.FirstOrDefault(r => r.Printer == printer);

    /// <summary>The suggestion for a material: the ACE's temperature, and longer, as only one side of the spool is heated.</summary>
    public static (int Temp, int Hours) Advise(string material)
    {
        var a = DryingGuide.Advise([material])!;
        return (Math.Min(a.Temp, Hottest), Math.Min(a.Hours * 2, LongestHours));
    }

    /// <summary>What to do with a run now, from what the printer reports.</summary>
    public static BedStep Next(BedDry run, DateTime now, string printState, double target, double? chamber) =>
        printState is "printing" or "paused" ? BedStep.Printing
        : now >= run.Until ? BedStep.Done
        : chamber >= ChamberLimit ? BedStep.TooHot
        : now - run.Started > Settle && Math.Abs(target - run.Temp) > 1 ? BedStep.Changed
        : BedStep.Keep;

    static string Heat(int temp) => $"SET_HEATER_TEMPERATURE HEATER=heater_bed TARGET={temp}";

    public async Task StartAsync(string printer, int temp, int hours)
    {
        var p = _printers.FirstOrDefault(x => x.Name == printer) ?? throw new InvalidOperationException($"There is no printer called {printer}.");
        if (!p.IsU1) throw new InvalidOperationException("Drying on the bed works on the Snapmaker U1 only.");
        if (temp is < Coolest or > Hottest) throw new InvalidOperationException($"The bed dries at {Coolest} to {Hottest} °C.");
        if (hours is < 1 or > LongestHours) throw new InvalidOperationException($"The bed dries for 1 to {LongestHours} hours.");
        if (For(printer) != null) throw new InvalidOperationException($"{printer} is already drying a spool.");
        if (!p.CanStartPrint) throw new InvalidOperationException($"{printer} isn't free (it's {p.StatusText.ToLowerInvariant()}).");
        if (p.Moves.Any(m => m.Status is "waiting" or "running")) throw new InvalidOperationException($"{printer} still has filament moves waiting.");
        App.Runs?.DropTimed(printer, "a spool is drying on its bed");   // its bed isn't clear any more
        await p.GcodeAsync(Heat(temp), 30);
        var now = DateTime.Now;
        Runs.Add(new BedDry { Printer = printer, Temp = temp, Started = now, Until = now.AddHours(hours) });
        Log.Info($"{printer}: drying a spool on the bed at {temp} °C for {hours} h");
        Kept();
        _timer.Start();
    }

    public async Task StopAsync(string printer)
    {
        if (For(printer) is not { } run) return;
        // Off first: if the printer can't be told, it still shows as drying (and turns itself off within minutes).
        if (_printers.FirstOrDefault(x => x.Name == printer) is { IsOnline: true } p) await p.GcodeAsync(Heat(0), 30);
        Runs.Remove(run);
        Log.Info($"{printer}: drying on the bed stopped");
        Kept();
    }

    public void RenamePrinter(string from, string to)
    {
        foreach (var r in Runs.Where(r => r.Printer == from)) r.Printer = to;
        Show();
    }

    internal async Task TickAsync(DateTime now)
    {
        // Runs from when this PC was the server: the server dries now. The clock goes on, in case this PC is the server again.
        if (App.Settings.IsClient) return;
        foreach (var run in Runs.ToList())
        {
            var p = _printers.FirstOrDefault(x => x.Name == run.Printer);
            if (p == null) { End(run); continue; }
            if (!p.IsOnline)
            {
                // Can't be reached: it turns its bed off by itself. Past its time there is nothing left to say but that.
                if (now >= run.Until) { End(run); p.RaiseAlert(AlertKind.Problem, $"Drying on {p.Name} ended", "The printer was offline at the end, so check the spool."); }
                continue;
            }
            var step = Next(run, now, p.PrintState, J.Num(p.Obj("heater_bed")?["target"]) ?? 0, J.Num(p.Obj("temperature_sensor cavity")?["temperature"]));
            try
            {
                switch (step)
                {
                    case BedStep.Keep:
                        await p.GcodeAsync(Heat(run.Temp), 30);
                        break;
                    case BedStep.Printing:   // the bed is the print's now
                        End(run);
                        p.RaiseAlert(AlertKind.Problem, $"Drying on {p.Name} stopped", "A print started there. Check that the spool is off the bed!");
                        break;
                    case BedStep.Changed:
                        End(run);
                        p.RaiseAlert(AlertKind.Problem, $"Drying on {p.Name} stopped early", "The bed was turned off or set to another temperature.");
                        break;
                    default:
                        await p.GcodeAsync(Heat(0), 30);
                        End(run);
                        if (step == BedStep.Done) p.RaiseAlert(AlertKind.Finished, $"The spool on {p.Name} is dry", "The bed is off. Take the spool off before you print.");
                        else p.RaiseAlert(AlertKind.Problem, $"Drying on {p.Name} stopped", $"It got over {ChamberLimit} °C inside the printer, so the bed is off.");
                        break;
                }
            }
            catch (Exception e) { Log.Warn($"{p.Name}: couldn't set the bed for drying", e); }   // next minute again
        }
        if (Runs.Count == 0) _timer.Stop();
        Show();
    }

    void End(BedDry run) { Runs.Remove(run); Kept(); }

    void Kept() { App.Settings.Save(); Show(); }

    /// <summary>"Spool on the bed: 50° · 3 h 20 min left" for a card, or "".</summary>
    public static string Line(BedDry? run, DateTime now)
    {
        if (run == null) return "";
        var left = run.Until - now;
        if (left < TimeSpan.FromMinutes(1)) return $"Drying on the bed: {run.Temp}° · nearly done";
        return $"Drying on the bed: {run.Temp}° · " + (left.TotalHours >= 1 ? $"{(int)left.TotalHours} h {left.Minutes} min left" : $"{left.Minutes} min left");
    }

    void Show()
    {
        if (App.Settings.IsClient) return;   // a client shows the server's (App.SyncStatusAsync)
        foreach (var p in _printers) p.BedDryText = Line(For(p.Name), DateTime.Now);
    }
}
