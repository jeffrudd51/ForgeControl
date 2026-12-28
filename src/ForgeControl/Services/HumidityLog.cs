using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Windows.Threading;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>One reading of an ACE: humidity (% RH), its temperature, and whether it was drying.</summary>
public sealed record HumidityPoint(DateTime At, double Humidity, double? Temp, bool Drying);

/// <summary>An ACE's readings over time ("Home U1", ACE 0).</summary>
public sealed record HumiditySeries(string Printer, int Ace, string Label, List<HumidityPoint> Points);

/// <summary>
/// Keeps each ACE's humidity, temperature and drying state every 10 minutes (on the server; a client asks it), for the
/// chart in Stats. One CSV per printer, 60 days kept.
/// </summary>
public sealed class HumidityLog
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string Folder => Path.Combine(AppSettings.LocalFolder, "humidity");
    static readonly TimeSpan Every = TimeSpan.FromMinutes(10);
    const int KeepDays = 60;

    readonly ObservableCollection<PrinterViewModel> _printers;
    readonly DispatcherTimer _timer = new() { Interval = Every };
    readonly Dictionary<string, bool> _lastDrying = new();

    public HumidityLog(ObservableCollection<PrinterViewModel> printers)
    {
        _printers = printers;
        _timer.Tick += (_, _) => Record();
        _timer.Start();
        // A first reading soon after start, and one whenever drying starts or stops (so the chart shows it exactly).
        Dispatcher.CurrentDispatcher.BeginInvoke(async () => { await Task.Delay(TimeSpan.FromSeconds(30)); Record(); });
        foreach (var p in printers) p.Changed += () => DryingChanged(p);
        printers.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add) foreach (PrinterViewModel p in e.NewItems!) p.Changed += () => DryingChanged(p);
        };
    }

    void DryingChanged(PrinterViewModel p)
    {
        if (App.Settings.IsClient) return;
        if ((p.Ace?["aces"] as JsonArray) is not { } aces) return;
        for (var a = 0; a < aces.Count; a++)
        {
            var drying = Drying(aces[a] as JsonObject);
            var key = $"{p.Name}|{a}";
            if (_lastDrying.TryGetValue(key, out var was) && was != drying) Record(p);
            _lastDrying[key] = drying;
        }
    }

    static bool Drying(JsonObject? unit) =>
        J.Bool(unit?["auto_dry_running"]) || (J.Str((unit?["dryer_status"] as JsonObject)?["status"]) ?? "stop") is not ("stop" or "idle" or "");

    void Record()
    {
        if (App.Settings.IsClient) return;
        foreach (var p in _printers) Record(p);
    }

    void Record(PrinterViewModel p)
    {
        if (!p.IsOnline || (p.Ace?["aces"] as JsonArray) is not { Count: > 0 } aces) return;
        try
        {
            Directory.CreateDirectory(Folder);
            var file = FileFor(p.Name);
            var lines = new List<string>();
            for (var a = 0; a < aces.Count; a++)
            {
                if (aces[a] is not JsonObject u || !J.Bool(u["connected"])) continue;
                if ((J.Num(u["humidity_effective"]) ?? J.Num(u["humidity"])) is not { } rh) continue;
                var t = J.Num(u["temp"]);
                lines.Add(string.Join(",", DateTime.Now.ToString("yyyy-MM-ddTHH:mm", Inv), a, rh.ToString("0.#", Inv),
                                      t is { } tv ? tv.ToString("0.#", Inv) : "", Drying(u) ? 1 : 0));
            }
            if (lines.Count == 0) return;
            File.AppendAllLines(file, lines);
            Prune(file);
            WatchDryers(p, aces);
        }
        catch (Exception e) { Log.Warn($"Humidity: couldn't record {p.Name}", e); }
    }

    /// <summary>An ACE drying for a day and more is said once, in the alerts.</summary>
    void WatchDryers(PrinterViewModel p, JsonArray aces)
    {
        for (var a = 0; a < aces.Count; a++)
        {
            var key = $"{p.Name}|{a}";
            var told = App.Settings.LongDrying;
            if (!J.Bool(aces[a]?["connected"])) continue;      // away for a moment: nothing to say, and nothing forgotten
            if (!Drying(aces[a] as JsonObject)) { if (told.Remove(key)) App.Settings.Save(); continue; }
            if (told.ContainsKey(key)) continue;
            var points = Since(DateTime.Now.AddDays(-14)).FirstOrDefault(s => s.Printer == p.Name && s.Ace == a)?.Points ?? [];
            var auto = aces[a]?["auto_dry"] as JsonObject;
            var ace = aces.Count > 1 ? $"{p.Name}'s ACE {a + 1}" : $"{p.Name}'s ACE";
            if (DryerWatch.Say(ace, points, J.Bool(aces[a]?["auto_dry_running"]) ? J.Num(auto?["rh_end"]) : null, DateTime.Now) is not { } say) continue;
            told[key] = DryerWatch.Since(points)!.Value;
            App.Settings.Save();
            p.RaiseAlert(AlertKind.Problem, say.Title, say.Body);
        }
    }

    static string FileFor(string printer) => Path.Combine(Folder, ProjectStore.SafeName(printer) + ".csv");

    /// <summary>A printer was renamed: its readings so far carry on under the new name.</summary>
    public static void RenamePrinter(string from, string to)
    {
        string a = FileFor(from), b = FileFor(to);
        try
        {
            if (!File.Exists(a) || a.Equals(b, StringComparison.OrdinalIgnoreCase)) return;
            if (File.Exists(b)) { File.AppendAllLines(b, File.ReadAllLines(a)); File.Delete(a); }
            else File.Move(a, b);
        }
        catch (Exception e) { Log.Warn($"Humidity: couldn't move {from}'s readings to {to}", e); }
    }

    static DateTime _pruned = DateTime.MinValue;

    /// <summary>Once a day: drop readings older than 60 days.</summary>
    static void Prune(string file)
    {
        if (DateTime.Now - _pruned < TimeSpan.FromHours(24)) return;
        _pruned = DateTime.Now;
        var cutoff = DateTime.Now.AddDays(-KeepDays);
        var kept = File.ReadAllLines(file).Where(l => Parse(l) is { } p && p.Point.At >= cutoff).ToList();
        File.WriteAllLines(file, kept);
    }

    static (int Ace, HumidityPoint Point)? Parse(string line)
    {
        var f = line.Split(',');
        if (f.Length < 5 || !DateTime.TryParseExact(f[0], "yyyy-MM-ddTHH:mm", Inv, DateTimeStyles.None, out var at)
            || !int.TryParse(f[1], out var ace) || !double.TryParse(f[2], NumberStyles.Float, Inv, out var rh)) return null;
        double? t = double.TryParse(f[3], NumberStyles.Float, Inv, out var tv) ? tv : null;
        return (ace, new HumidityPoint(at, rh, t, f[4] == "1"));
    }

    /// <summary>Every ACE's readings since <paramref name="since"/> (on the server; a client asks it with /api/humidity).</summary>
    public List<HumiditySeries> Since(DateTime since)
    {
        var list = new List<HumiditySeries>();
        foreach (var p in _printers)
        {
            var file = FileFor(p.Name);
            if (!File.Exists(file)) continue;
            var units = p.AceUnits.Count;
            foreach (var g in File.ReadLines(file).Select(Parse).OfType<(int Ace, HumidityPoint Point)>()
                                   .Where(x => x.Point.At >= since).GroupBy(x => x.Ace).OrderBy(g => g.Key))
                list.Add(new HumiditySeries(p.Name, g.Key, units > 1 ? $"{p.Name} · ACE {g.Key + 1}" : p.Name,
                                            g.Select(x => x.Point).OrderBy(x => x.At).ToList()));
        }
        return list;
    }
}
