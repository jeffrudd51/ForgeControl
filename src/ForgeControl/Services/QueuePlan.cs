namespace ForgeControl.Services;

/// <summary>A printer as the queue's timeline needs it: what it prints now (if anything), and when that ends.</summary>
public sealed record PlanPrinter(string Name, bool Online, DateTime? Started = null, DateTime? Ends = null);

/// <summary>One plate on the timeline. <see cref="Item"/> is null for a print that didn't come from the queue.</summary>
public sealed record PlanBlock(string Printer, QueueItem? Item, DateTime From, DateTime To, bool Printing, DateTime? BedWaits = null);

/// <summary>
/// When every waiting plate is likely to print: each printer's own plates in order, then the pools' plates on whichever
/// printer is free first. Somebody has to clear the bed between plates, so a plate that comes up at night starts in the
/// morning, unless it was given a time. A guess to plan with: nothing here starts a print.
/// </summary>
public static class QueuePlan
{
    /// <summary>Nobody clears a bed between these hours.</summary>
    public const int NightFrom = 23, NightTo = 7;

    public static bool IsNight(DateTime t) => t.Hour is >= NightFrom or < NightTo;

    /// <summary>The first moment someone is there to clear the bed.</summary>
    public static DateTime Awake(DateTime t) => !IsNight(t) ? t : (t.Hour >= NightFrom ? t.Date.AddDays(1) : t.Date).AddHours(NightTo);

    public static List<PlanBlock> Build(DateTime now, IReadOnlyList<PlanPrinter> printers, IEnumerable<QueueItem> items)
    {
        var blocks = new List<PlanBlock>();
        var free = new Dictionary<string, DateTime>();
        var touched = new HashSet<string>();   // printers with a plate on the bed by then
        var all = items.ToList();
        foreach (var p in printers)
        {
            free[p.Name] = now;
            if (p.Ends is not { } ends) continue;
            if (ends < now) ends = now;
            blocks.Add(new PlanBlock(p.Name, all.FirstOrDefault(i => i.Status == "printing" && i.Printer == p.Name), p.Started ?? now, ends, true));
            free[p.Name] = ends;
            touched.Add(p.Name);
        }

        void Put(string printer, QueueItem i)
        {
            var ready = free[printer];
            var from = i.StartAt?.ToLocalTime() is { } at && at > ready ? at : touched.Contains(printer) ? Awake(ready) : ready;
            // Only a wait that a night makes is worth a word.
            DateTime? waits = i.StartAt == null && from > ready ? ready : null;
            blocks.Add(new PlanBlock(printer, i, from, from.AddSeconds(Math.Max(60, i.Seconds)), false, waits));
            free[printer] = from.AddSeconds(Math.Max(60, i.Seconds));
            touched.Add(printer);
        }

        var queued = all.Where(i => i.Status == "queued").ToList();
        foreach (var p in printers)
            foreach (var i in queued.Where(i => i.For == p.Name).OrderBy(i => i.StartAt == null).ThenBy(i => i.Order)) Put(p.Name, i);
        foreach (var i in queued.Where(i => i.For == null).OrderBy(i => i.Order))
            if (printers.Where(p => i.PoolPrinters.Contains(p.Name)).OrderBy(p => !p.Online).ThenBy(p => touched.Contains(p.Name) ? Awake(free[p.Name]) : free[p.Name]).FirstOrDefault() is { } first)
                Put(first.Name, i);
        return blocks;
    }
}
