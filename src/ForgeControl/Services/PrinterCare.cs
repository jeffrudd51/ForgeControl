using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.IO;
using System.Text.Json;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>A care job: every so many days, printing hours, or grams through the printer (one of them; 0 for the others).</summary>
public sealed record CareTask(string Key, string Name, string How, double Days, double Hours, double Grams, string From, int? Head = null);

/// <summary>When a job was last done and what the printer had counted by then. Noted: you said so; otherwise it's when counting began.</summary>
public sealed class CareMark
{
    public DateTime At { get; set; }
    public double Hours { get; set; }
    public double Grams { get; set; }
    public bool Noted { get; set; }
}

public sealed record CareRow(string Printer, string Key, string Name, string How, string Every, string Last, string Used, double Fraction, bool Due, bool Off, string From);
public sealed record CarePrinter(string Name, double Hours, double Grams, List<CareRow> Rows, string Link, bool Known);
/// <summary>Do: "done" (done today), "every" (Every: a new interval in the job's own unit, 0 never, null the usual one).</summary>
public sealed record CareEdit(string Printer, string Key, string Do, double? Every = null);

/// <summary>
/// Printer care, on the server (or a single PC): what each printer needs doing now and then, and when it's due. The jobs
/// and their intervals are the makers' own; only the nozzle one is ours, and says so. Hours and grams come from the
/// printer's own print history. Nothing here is sent to a printer.
/// </summary>
public sealed class PrinterCare
{
    const string Snapmaker = "Snapmaker's care guide", Anycubic = "Anycubic's care guide", Ours = "ForgeControl's suggestion";
    static string FilePath => Path.Combine(AppSettings.LocalFolder, "care.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public sealed class State
    {
        /// <summary>"printer|job" → when it was last done.</summary>
        public Dictionary<string, CareMark> Marks { get; set; } = new();
        /// <summary>"printer|job" → your own interval, in the job's unit; 0: never remind.</summary>
        public Dictionary<string, double> Every { get; set; } = new();
        public Dictionary<string, Counted> Counts { get; set; } = new();
    }
    /// <summary>What a printer's history adds up to: printing hours and grams, in all and per toolhead.</summary>
    public sealed class Counted
    {
        public double Hours { get; set; }
        public double Grams { get; set; }
        public double[] HeadHours { get; set; } = [];
        public double[] HeadGrams { get; set; } = [];
    }

    readonly State _state;
    readonly ObservableCollection<PrinterViewModel>? _printers;
    readonly Dictionary<PrinterViewModel, (string State, bool Online)> _last = new();

    public event Action? Changed;

    public PrinterCare(ObservableCollection<PrinterViewModel>? printers, State? state = null)
    {
        _state = state ?? Load();
        _printers = printers;
        if (printers == null) return;
        foreach (var p in printers) Watch(p);
        printers.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add) foreach (PrinterViewModel p in e.NewItems!) Watch(p);
        };
    }

    // ---- the jobs ---------------------------------------------------------------------------------------

    public static string GuideOf(string? kind) => PrinterKind.IsKobra(kind)
        ? "https://wiki.anycubic.com/en/fdm-3d-printer/kobra-s1-combo/maintenance-recommendations"
        : "https://wiki.snapmaker.com/en/snapmaker_u1/troubleshooting/Core_Components_Maintenance_Guide";

    public static List<CareTask> Tasks(string? kind, int heads)
    {
        var list = PrinterKind.IsKobra(kind)
            ? new List<CareTask>
            {
                new("y-rods", "Y rods", "Wipe them clean and spread a little grease along them. Keep grease off the X rods.", 30, 0, 0, Anycubic),
                new("z-screw", "Z screw", "Wipe it clean and put a little grease along its length, sooner if it's noisy.", 91, 0, 0, Anycubic),
                new("cutter", "Filament cutter", "Take it out and look for wear. Replace it when it's worn.", 0, 0, 4000, Anycubic),
            }
            : new List<CareTask>
            {
                new("shafts", "Linear shafts", "Wipe off the old grease and spread a thin film of white lithium grease.", 30, 0, 0, Snapmaker),
                new("carbon", "X carbon rods", "Wipe with a cloth and isopropyl alcohol. Never put oil or grease on them.", 30, 0, 0, Snapmaker),
                new("belts", "Belts", "See if the printer's screen asks for a belt adjustment, and wipe dust off the teeth.", 30, 0, 0, Snapmaker),
                new("z-screw", "Z screws", "Brush them clean, then a thin layer of white lithium grease along the threads.", 91, 0, 0, Snapmaker),
                new("pins", "Steel pins and balls", "Wipe clean and put a little white lithium grease on the places marked with arrows.", 91, 0, 0, Snapmaker),
                new("pogo", "Toolhead contacts", "Wipe the spring pins one way with a cloth barely damp with alcohol. Let them dry.", 150, 0, 0, Snapmaker),
            };
        for (var h = 0; h < Math.Max(1, heads); h++)
            list.Add(new($"nozzle-{h}", heads > 1 ? $"T{h} nozzle" : "Nozzle", "Look for wear or build-up, and press Done when you put a new one in. Filaments with fibers or glow powder wear it sooner.",
                         0, 500, 0, Ours, h));
        return list;
    }

    // ---- counting ------------------------------------------------------------------------------------------

    void Watch(PrinterViewModel p) => p.Changed += () =>
    {
        if (App.Settings.IsClient) return;
        var now = (p.PrintState, p.IsOnline);
        var had = _last.TryGetValue(p, out var was);
        if (had && was == now) return;
        _last[p] = now;
        if (!now.IsOnline) return;
        if (!had || !was.Online || (was.State is "printing" or "paused" && now.PrintState is not ("printing" or "paused"))) _ = CountSoonAsync(p);
    };

    async Task CountSoonAsync(PrinterViewModel p)
    {
        try
        {
            await Task.Delay(15000);   // the printer writes its history first
            var jobs = await PrinterFiles.HistoryAsync(p.Moonraker, 5000);
            _state.Counts[p.Name] = await Task.Run(() => Count(jobs, Math.Max(1, p.Tools.Count)));
            Begin(p.Name, KindOf(p.Name), Math.Max(1, p.Tools.Count), DateTime.Now);
            Save();
            Changed?.Invoke();
        }
        catch (Exception e) { Log.Warn($"Care: couldn't count {p.Name}'s hours", e); }
    }

    /// <summary>Hours are shared between the toolheads by the filament each used: the printer doesn't time them one by one.</summary>
    public static Counted Count(IEnumerable<PrinterJob> jobs, int heads)
    {
        var c = new Counted { HeadHours = new double[heads], HeadGrams = new double[heads] };
        foreach (var j in jobs)
        {
            c.Hours += j.PrintSeconds / 3600;
            // A stopped print used only part of what its file says.
            var part = j.PlannedMm > 0 && j.FilamentMm > 0 ? Math.Min(1, j.FilamentMm / j.PlannedMm) : j.Status == "completed" ? 1 : 0;
            var total = j.HeadGrams.Sum();
            c.Grams += (total > 0 ? total : j.FilamentGrams) * part;
            if (total <= 0) { if (heads == 1) { c.HeadHours[0] += j.PrintSeconds / 3600; c.HeadGrams[0] += j.FilamentGrams * part; } continue; }
            for (var h = 0; h < Math.Min(heads, j.HeadGrams.Length); h++)
            {
                c.HeadHours[h] += j.PrintSeconds / 3600 * j.HeadGrams[h] / total;
                c.HeadGrams[h] += j.HeadGrams[h] * part;
            }
        }
        return c;
    }

    static string? KindOf(string printer) => App.Settings.Printers.FirstOrDefault(p => p.Name == printer)?.Kind;

    static (double Hours, double Grams) At(Counted? c, CareTask t) => c == null ? (0, 0)
        : t.Head is { } h ? (c.HeadHours.ElementAtOrDefault(h), c.HeadGrams.ElementAtOrDefault(h)) : (c.Hours, c.Grams);

    /// <summary>A job nobody noted is counted from the first time it's seen, so nothing is called overdue on a guess.</summary>
    public void Begin(string printer, string? kind, int heads, DateTime now)
    {
        var c = _state.Counts.GetValueOrDefault(printer);
        foreach (var t in Tasks(kind, heads))
            if (!_state.Marks.ContainsKey($"{printer}|{t.Key}"))
            {
                var (h, g) = At(c, t);
                _state.Marks[$"{printer}|{t.Key}"] = new CareMark { At = now, Hours = h, Grams = g };
            }
    }

    // ---- what's due ---------------------------------------------------------------------------------------

    public List<CarePrinter> View(DateTime now) =>
        (_printers ?? []).Select(p => View(p.Name, KindOf(p.Name), Math.Max(1, p.Tools.Count), now)).ToList();

    public CarePrinter View(string printer, string? kind, int heads, DateTime now)
    {
        var c = _state.Counts.GetValueOrDefault(printer);
        var rows = c == null ? new List<CareRow>() : Tasks(kind, heads).Select(t => Row(printer, t, c, now)).ToList();
        return new(printer, c?.Hours ?? 0, c?.Grams ?? 0, rows, GuideOf(kind), c != null);
    }

    CareRow Row(string printer, CareTask t, Counted c, DateTime now)
    {
        var key = $"{printer}|{t.Key}";
        var mark = _state.Marks.GetValueOrDefault(key) ?? new CareMark { At = now, Hours = At(c, t).Hours, Grams = At(c, t).Grams };
        var every = _state.Every.TryGetValue(key, out var own) ? own : t.Days + t.Hours + t.Grams;   // only one of them is set
        var hours = Math.Max(0, At(c, t).Hours - mark.Hours);
        var grams = Math.Max(0, At(c, t).Grams - mark.Grams);
        var days = Math.Max(0, (now - mark.At).TotalDays);
        var used = t.Days > 0 ? days : t.Hours > 0 ? hours : grams;
        var off = every <= 0;
        return new(printer, t.Key, t.Name, t.How, off ? "No reminder" : EveryText(t, every),
            (mark.Noted ? "Done " : "Not noted yet, counting from ") + mark.At.ToString("MMM d, yyyy"),
            t.Days > 0 ? (days < 1 ? "just started" : $"{days:0} day{(Math.Round(days) == 1 ? "" : "s")} so far")
                : $"{(t.Head != null ? "about " : "")}{hours:0} h, {grams / 1000:0.0} kg",
            off ? 0 : Math.Min(1, used / every), !off && used >= every, off, own > 0 && every != t.Days + t.Hours + t.Grams ? "your own interval" : t.From);
    }

    public static string EveryText(CareTask t, double every) =>
        t.Days > 0 ? every switch { 14 => "Every 2 weeks", 30 => "Every month", 60 => "Every 2 months", 91 => "Every 3 months", 150 => "Every 5 months", 182 => "Every 6 months", 365 => "Every year", _ => $"Every {every:0} days" }
        : t.Hours > 0 ? $"Every {every:0} printing hours" : $"Every {every / 1000:0.#} kg";

    /// <summary>The intervals offered for a job, in its own unit.</summary>
    public static double[] Choices(CareTask t) => t.Days > 0 ? [14, 30, 60, 91, 182, 365] : t.Hours > 0 ? [250, 500, 1000, 2000] : [2000, 4000, 8000];

    public int Due(DateTime now) => View(now).Sum(p => p.Rows.Count(r => r.Due));

    // ---- changes --------------------------------------------------------------------------------------------

    public string Edit(CareEdit e, DateTime now)
    {
        var heads = Math.Max(1, _printers?.FirstOrDefault(p => p.Name == e.Printer)?.Tools.Count ?? 4);
        var t = Tasks(KindOf(e.Printer), heads).FirstOrDefault(t => t.Key == e.Key) ?? throw new InvalidOperationException("There's no such care job.");
        var key = $"{e.Printer}|{e.Key}";
        switch (e.Do)
        {
            case "done":
                var (h, g) = At(_state.Counts.GetValueOrDefault(e.Printer), t);
                _state.Marks[key] = new CareMark { At = now, Hours = h, Grams = g, Noted = true };
                break;
            case "every":
                if (e.Every is { } v && (double.IsNaN(v) || v < 0 || v > 100000)) throw new InvalidOperationException("That interval can't be used.");
                if (e.Every is { } own) _state.Every[key] = own; else _state.Every.Remove(key);
                break;
            default: throw new InvalidOperationException("Unknown change.");
        }
        Save();
        Changed?.Invoke();
        return e.Do == "done" ? $"{t.Name} on {e.Printer}: done today." : "Saved.";
    }

    public void RenamePrinter(string from, string to)
    {
        void Move<T>(Dictionary<string, T> d)
        {
            foreach (var k in d.Keys.Where(k => k.StartsWith(from + "|", StringComparison.Ordinal)).ToList()) { d.Remove(k, out var v); d[to + k[from.Length..]] = v!; }
        }
        Move(_state.Marks);
        Move(_state.Every);
        if (_state.Counts.Remove(from, out var c)) _state.Counts[to] = c;
        Save();
        Changed?.Invoke();
    }

    static State Load()
    {
        try { if (File.Exists(FilePath)) return JsonSerializer.Deserialize<State>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) { Log.Warn("Care: couldn't read what was done", e); }
        return new();
    }

    void Save()
    {
        if (_printers == null) return;   // a test's own
        try
        {
            Directory.CreateDirectory(AppSettings.LocalFolder);
            File.WriteAllText(FilePath + ".tmp", JsonSerializer.Serialize(_state, Json));
            File.Move(FilePath + ".tmp", FilePath, overwrite: true);
        }
        catch (Exception e) { Log.Warn("Care: couldn't save what was done", e); }
    }
}
