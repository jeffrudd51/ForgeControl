using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Windows.Threading;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>A filament a print used: the toolhead, its slicer preset, the spool's tag code when known, and the preset's own numbers.</summary>
public sealed class JournalFilament
{
    public int Head { get; set; }
    public string Preset { get; set; } = "";
    public string Type { get; set; } = "";
    public string Color { get; set; } = "";
    public double Grams { get; set; }
    public string? Spool { get; set; }
    /// <summary>The filament settings it printed with, by the slicer's names (nozzle_temperature, filament_flow_ratio…).</summary>
    public Dictionary<string, string> Settings { get; set; } = new();
}

/// <summary>One print in the journal.</summary>
public sealed class JournalEntry
{
    public string Id { get; set; } = "";
    public string Printer { get; set; } = "";
    /// <summary>The printer's own number for the job.</summary>
    public string Job { get; set; } = "";
    public string Title { get; set; } = "";
    public string File { get; set; } = "";
    public DateTime Started { get; set; }
    public double Seconds { get; set; }
    /// <summary>completed, cancelled or failed.</summary>
    public string Outcome { get; set; } = "";
    public string Process { get; set; } = "";
    /// <summary>The print settings that show in the result, by the slicer's names. Empty when the file was gone.</summary>
    public Dictionary<string, string> Settings { get; set; } = new();
    public List<JournalFilament> Filaments { get; set; } = new();
    /// <summary>One of ForgeControl's test prints: kept, but never counted in what works best.</summary>
    public bool Test { get; set; }
    /// <summary>File names of the camera pictures, in the journal's folder.</summary>
    public string? Picture { get; set; }
    public string? FirstLayerPicture { get; set; }
    /// <summary>What the first layer check said, when it ran.</summary>
    public string? FirstLayer { get; set; }
    /// <summary>Your thumb: true up, false down, null not said.</summary>
    public bool? Good { get; set; }
    public string Note { get; set; } = "";

    [JsonIgnore] public double Grams => Filaments.Sum(f => f.Grams);
    [JsonIgnore] public bool Finished => Outcome == "completed";
}

/// <summary>A thumb or a note from the Journal tab, a phone or another PC. Good: "up", "down", "none" or null (as it is).</summary>
public sealed record JournalEdit(string Id, string? Good = null, string? Note = null);

/// <summary>Part of the journal, newest first, for the filter asked for: how many there are in all, the filaments to pick from,
/// and what the picked filament's good prints share (Lesson; Need: thumbs up still missing for that).</summary>
public sealed record JournalPage(List<JournalEntry> Entries, int Total, List<string> Filaments, JournalLesson? Lesson, int Need);

/// <summary>What worked for a filament: the settings its good prints share, beside what the bad ones had.</summary>
public sealed record JournalLesson(string Filament, int Good, int Bad, List<string> Lines);

/// <summary>
/// The print journal, on the server (or a single PC): every print each printer ends goes in with its camera picture, the
/// settings from its file, its filaments and your thumb. The printers' own history is where the prints come from, so one
/// that ended while ForgeControl was closed is there too. One small file per print, and its pictures beside it.
/// </summary>
public sealed class PrintJournal
{
    public static string Folder => Path.Combine(AppSettings.LocalFolder, "journal");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    /// <summary>The settings kept with a print, with the words shown for them.</summary>
    public static readonly (string Key, string Name, string Unit)[] PrintKeys =
    [
        ("layer_height", "Layer height", "mm"), ("wall_loops", "Walls", ""), ("sparse_infill_density", "Infill", ""),
        ("sparse_infill_pattern", "Infill pattern", ""), ("outer_wall_speed", "Outer wall speed", "mm/s"),
        ("inner_wall_speed", "Inner wall speed", "mm/s"), ("outer_wall_acceleration", "Outer wall acceleration", "mm/s²"),
        ("initial_layer_speed", "First layer speed", "mm/s"), ("wall_generator", "Wall style", ""), ("seam_position", "Seam", ""),
        ("ironing_type", "Ironing", ""), ("enable_support", "Supports", ""), ("support_fins", "Support fins", ""),
        ("brim_type", "Brim", ""), ("spiral_mode", "Spiral vase", ""), ("curr_bed_type", "Plate", ""),
    ];
    public static readonly (string Key, string Name, string Unit)[] FilamentKeys =
    [
        ("nozzle_temperature", "Nozzle", "°C"), ("nozzle_temperature_initial_layer", "Nozzle, first layer", "°C"), ("bed", "Bed", "°C"),
        ("filament_flow_ratio", "Flow", ""), ("pressure_advance", "Pressure advance", ""),
        ("filament_max_volumetric_speed", "Max flow", "mm³/s"), ("filament_retraction_length", "Retraction", "mm"),
        ("fan_max_speed", "Fan", "%"), ("overhang_fan_speed", "Overhang fan", "%"),
    ];

    readonly ObservableCollection<PrinterViewModel>? _printers;
    readonly List<JournalEntry> _entries = new();
    readonly Dictionary<PrinterViewModel, (string State, bool Online)> _last = new();
    readonly HashSet<string> _busy = new();
    readonly SemaphoreSlim _one = new(1, 1);

    /// <summary>Raised on the UI thread when a print was added or changed.</summary>
    public event Action? Changed;

    public PrintJournal(ObservableCollection<PrinterViewModel>? printers)
    {
        Load();
        _printers = printers;
        if (printers == null) return;
        foreach (var p in printers) Watch(p);
        printers.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add) foreach (PrinterViewModel p in e.NewItems!) Watch(p);
        };
    }

    /// <summary>Newest first.</summary>
    public IReadOnlyList<JournalEntry> All => _entries;
    public JournalEntry? Find(string id) => _entries.FirstOrDefault(e => e.Id == id);

    // ---- following the printers ----------------------------------------------------------------------

    void Watch(PrinterViewModel p) => p.Changed += () =>
    {
        if (App.Settings.IsClient) return;
        var now = (p.PrintState, p.IsOnline);
        var had = _last.TryGetValue(p, out var was);
        if (had && was == now) return;
        _last[p] = now;
        if (!now.IsOnline) return;
        var ended = had && was.State is "printing" or "paused" && now.PrintState is not ("printing" or "paused");
        // Just connected: whatever ended while nobody was looking. A print that just ended: once the printer wrote it down.
        if (!had || !was.Online || ended) _ = SyncSoonAsync(p, ended);
    };

    async Task SyncSoonAsync(PrinterViewModel p, bool ended)
    {
        // The first look after connecting runs once; a print that just ended is always looked at (one at a time).
        if (!ended && !_busy.Add(p.Name)) return;
        try
        {
            // Read now: the next print starts these over, and a spool can be swapped while the printer writes its history.
            var picture = ended && p.FinishPicture is { } f && DateTime.Now - f.At < TimeSpan.FromMinutes(10) ? f.Bytes : null;
            var spools = ended ? Enumerable.Range(0, Math.Max(4, p.Tools.Count)).ToDictionary(h => h, h => p.SpoolCodeFor(h)) : null;
            if (ended && picture == null) picture = (await p.CameraPicturesAsync()).Select(x => x.Bytes).FirstOrDefault();
            await Task.Delay(ended ? 6000 : 20000);
            await SyncAsync(p, picture, spools);
        }
        catch (Exception e) { Log.Warn($"Journal: couldn't read {p.Name}'s prints", e); }
        finally { if (!ended) _busy.Remove(p.Name); }
    }

    /// <summary>Adds the printer's ended prints the journal hasn't got. The picture and spools belong to the newest one.</summary>
    async Task SyncAsync(PrinterViewModel p, byte[]? picture, Dictionary<int, string?>? spools)
    {
        await _one.WaitAsync();
        try
        {
            var jobs = await PrinterFiles.HistoryAsync(p.Moonraker, 60);
            var added = 0;
            var newest = jobs.Where(j => OutcomeOf(j.Status) != null).MaxBy(j => j.Started);
            foreach (var j in jobs.OrderBy(j => j.Started))
            {
                if (OutcomeOf(j.Status) is not { } outcome || j.Id.Length == 0) continue;
                // Stopped before anything was printed: nothing to learn from.
                if (outcome != "completed" && j.PrintSeconds < 60) continue;
                var id = IdOf(p.Name, j);
                // By the printer's number and time, not the id: a renamed printer's prints keep the id they were given.
                if (_entries.Any(e => e.Printer == p.Name && e.Job == j.Id && Math.Abs((e.Started - j.Started).TotalSeconds) < 5)) continue;
                var settings = j.Exists && await p.FileTailAsync(j.File, 160 * 1024) is { } tail ? Read(tail) : new();
                var entry = Make(id, p.Name, j, outcome, settings);
                if (j == newest)
                {
                    if (spools != null) foreach (var f in entry.Filaments) f.Spool = spools.GetValueOrDefault(f.Head);
                    if (picture != null) entry.Picture = Keep(id + ".jpg", picture);
                    if (_first.Remove(p.Name, out var first) && first.File == j.File)
                    {
                        (entry.FirstLayer, entry.FirstLayerPicture) = (first.Verdict, first.Picture is { } b ? Keep(id + "-first.jpg", b) : null);
                    }
                }
                _entries.Add(entry);
                Sort();   // the first look takes a minute, and the list can be on screen
                Save(entry);
                added++;
            }
            if (added == 0) return;
            Log.Info($"Journal: {added} print{(added == 1 ? "" : "s")} added from {p.Name}");
            Changed?.Invoke();
        }
        finally { _one.Release(); }
    }

    static string? OutcomeOf(string status) => status switch
    {
        "completed" => "completed",
        "cancelled" => "cancelled",
        "error" or "klippy_shutdown" or "klippy_disconnect" or "server_exit" or "interrupted" => "failed",
        _ => null,   // still printing
    };

    static string IdOf(string printer, PrinterJob j) =>
        $"{j.Started:yyyyMMdd-HHmmss}-{ProjectStore.SafeName(printer).Replace(' ', '_')}-{ProjectStore.SafeName(j.Id)}";

    /// <summary>The settings a sliced file ends with ("; layer_height = 0.2").</summary>
    public static Dictionary<string, string> Read(string tail)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var raw in tail.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            if (line.StartsWith("; ", StringComparison.Ordinal) && line.IndexOf(" = ", StringComparison.Ordinal) is var eq and > 2) d[line[2..eq]] = line[(eq + 3)..];
        }
        return d;
    }

    /// <summary>The preset's name as you know it: a project opened from a file adds that file's name to its own copy.</summary>
    public static string PresetName(string id) => SlicerProfiles.Pretty(Regex.Replace(id, @"\s*\(((?!\bClaude\b|\bAI\b)[^()]*(\([^()]*\)[^()]*)*)\.3mf\)\s*$", ""));

    /// <summary>One value of a per-toolhead list ("220,220,245", or "PLA;PLA;PETG"); a single value stands for every head.</summary>
    public static string At(Dictionary<string, string> s, string key, int head)
    {
        if (!s.TryGetValue(key, out var v)) return "";
        // Names are quoted and split by ";", numbers by ",".
        var parts = v.Contains(';') || v.Contains('"') ? v.Split(';') : v.Split(',');
        return (parts.Length == 1 ? parts[0] : head < parts.Length ? parts[head] : "").Trim().Trim('"');
    }

    static double Num(string s) => double.TryParse(s.TrimEnd('%'), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 0;

    public static JournalEntry Make(string id, string printer, PrinterJob j, string outcome, Dictionary<string, string> s)
    {
        var e = new JournalEntry
        {
            Id = id, Printer = printer, Job = j.Id, File = j.File, Started = j.Started, Seconds = Math.Round(j.PrintSeconds), Outcome = outcome,
            Title = TitleOf(j.File), Test = Path.GetFileName(j.File).StartsWith("Calibration_", StringComparison.OrdinalIgnoreCase),
            Process = SlicerProfiles.Pretty(At(s, "print_settings_id", 0)),
        };
        if (s.Count == 0) return e;
        var grams = s.GetValueOrDefault("filament used [g]", "").Split(',').Select(x => Num(x.Trim())).ToList();
        for (var h = 0; h < grams.Count; h++)
        {
            if (grams[h] <= 0) continue;
            var f = new JournalFilament
            {
                Head = h, Grams = grams[h], Preset = PresetName(At(s, "filament_settings_id", h)),
                Type = At(s, "filament_type", h), Color = At(s, "filament_colour", h),
            };
            foreach (var (key, _, _) in FilamentKeys)
                if (At(s, key == "bed" ? BedKey(s.GetValueOrDefault("curr_bed_type", "")) : key, h) is { Length: > 0 } v && v != "nil") f.Settings[key] = v;
            e.Filaments.Add(f);
        }
        // The walls' speeds have a value per toolhead: the one that printed most.
        var main = e.Filaments.MaxBy(f => f.Grams)?.Head ?? 0;
        foreach (var (key, _, _) in PrintKeys)
            if (At(s, key, main) is { Length: > 0 } v) e.Settings[key] = v;
        return e;
    }

    static string BedKey(string plate) =>
        plate.Contains("Textured", StringComparison.OrdinalIgnoreCase) ? "textured_plate_temp"
        : plate.Contains("Engineering", StringComparison.OrdinalIgnoreCase) ? "eng_plate_temp"
        : plate.Contains("Cool", StringComparison.OrdinalIgnoreCase) ? "cool_plate_temp" : "hot_plate_temp";

    /// <summary>"ForgeControl/closet-divider_plate_01_T3toT2.gcode" → "closet-divider, plate 1".</summary>
    public static string TitleOf(string file)
    {
        var n = Path.GetFileNameWithoutExtension(file.Replace('/', '\\'));
        n = Regex.Replace(n, @"(_T\d+toT\d+)+$", "");
        var plate = Regex.Match(n, @"_plate_0*(\d+)$");
        if (plate.Success) n = n[..plate.Index];
        n = Regex.Replace(n.Replace('+', ' ').Replace('_', ' '), @"\s+", " ").Trim();
        return plate.Success && plate.Groups[1].Value != "1" ? $"{n}, plate {plate.Groups[1].Value}" : n;
    }

    // ---- the first layer, seen while it prints ----------------------------------------------------------

    readonly Dictionary<string, (string File, string? Verdict, byte[]? Picture)> _first = new();

    /// <summary>The first layer check's picture and words, kept until the print ends and goes in the journal.</summary>
    public void NoteFirstLayer(string printer, string file, string? verdict, byte[]? picture) => _first[printer] = (file, verdict, picture);

    // ---- your thumb --------------------------------------------------------------------------------

    public string Edit(JournalEdit r)
    {
        if (Find(r.Id) is not { } e) throw new InvalidOperationException("That print isn't in the journal any more.");
        if (r.Good != null) e.Good = r.Good switch { "up" => true, "down" => false, _ => null };
        if (r.Note != null) e.Note = r.Note.Trim() is { Length: > 500 } l ? l[..500] : r.Note.Trim();
        Save(e);
        Changed?.Invoke();
        return "Saved.";
    }

    /// <summary>
    /// Stars given in the Library, or "Keep its settings" on a card (5 stars): 4 and 5 are a thumb up, 1 and 2 a thumb down.
    /// A thumb you gave in the journal stays as it is.
    /// </summary>
    public void Rated(string printer, string gcode, DateTime ended, int stars, string? note)
    {
        static string Name(string f) => Path.GetFileName(f.Replace('/', '\\'));
        if (stars == 3) return;
        var e = _entries.FirstOrDefault(x => x.Printer == printer && x.Finished && x.Started <= ended.AddMinutes(2)
                                             && Name(x.File).Equals(Name(gcode), StringComparison.OrdinalIgnoreCase));
        if (e is { Good: null }) Edit(new JournalEdit(e.Id, stars > 3 ? "up" : "down", e.Note.Length == 0 ? note : null));
    }

    public void RenamePrinter(string from, string to)
    {
        var any = false;
        foreach (var e in _entries.Where(e => e.Printer == from)) { e.Printer = to; Save(e); any = true; }
        if (any) Changed?.Invoke();
    }

    /// <param name="show">"good", "bad", "unrated" or null for all of them.</param>
    public JournalPage Page(string? filament, string? show, int skip, int take)
    {
        var mine = _entries.Where(e => (string.IsNullOrEmpty(filament) || e.Filaments.Any(f => f.Preset == filament))
            && show switch { "good" => e.Good == true, "bad" => e.Good == false, "unrated" => e is { Good: null, Finished: true, Test: false }, _ => true }).ToList();
        var lesson = string.IsNullOrEmpty(filament) ? null : Learn(_entries, filament);
        var need = string.IsNullOrEmpty(filament) || lesson != null ? 0
            : Math.Max(0, Enough - _entries.Count(e => !e.Test && e.Good == true && e.Settings.Count > 0 && e.Filaments.Any(f => f.Preset == filament)));
        return new(mine.Skip(skip).Take(take).ToList(), mine.Count, FilamentNames(_entries), lesson, need);
    }

    // ---- what works best --------------------------------------------------------------------------------

    public const int Enough = 3;

    /// <summary>The filaments with prints that count, most printed first.</summary>
    public static List<string> FilamentNames(IEnumerable<JournalEntry> all) =>
        all.Where(e => !e.Test).SelectMany(e => e.Filaments.Select(f => f.Preset).Where(n => n.Length > 0).Distinct())
           .GroupBy(n => n).OrderByDescending(g => g.Count()).ThenBy(g => g.Key).Select(g => g.Key).ToList();

    /// <summary>
    /// What a filament's good prints have in common. Only your own thumbs count, never "it finished", and only once there
    /// are three good ones; null before that. A setting the bad prints had differently is pointed out: it's a hint, not proof.
    /// </summary>
    public static JournalLesson? Learn(IEnumerable<JournalEntry> all, string filament)
    {
        var mine = all.Where(e => !e.Test && e.Settings.Count > 0 && e.Filaments.Any(f => f.Preset == filament)).ToList();
        var good = mine.Where(e => e.Good == true).ToList();
        var bad = mine.Where(e => e.Good == false).ToList();
        if (good.Count < Enough) return null;
        var lines = new List<string>();
        void Compare(string name, string unit, Func<JournalEntry, string?> of)
        {
            var g = good.Select(of).OfType<string>().Where(v => v.Length > 0).ToList();
            if (g.Count < Enough) return;
            var best = g.GroupBy(v => v).OrderByDescending(x => x.Count()).First();
            // Good prints all over the place: this setting didn't matter much.
            if (best.Count() * 2 <= g.Count) return;
            var b = bad.Select(of).OfType<string>().Where(v => v.Length > 0).ToList();
            var other = b.Count > 0 ? b.GroupBy(v => v).OrderByDescending(x => x.Count()).First() : null;
            lines.Add($"{name}: {Say(best.Key, unit)} in {best.Count()} of {g.Count} good prints" +
                      (other != null && other.Key != best.Key && other.Count() * 2 > b.Count ? $" ({Say(other.Key, unit)} in {other.Count()} of {b.Count} bad ones)" : ""));
        }
        Compare("Print profile", "", e => e.Process);
        foreach (var (key, name, unit) in PrintKeys) Compare(name, unit, e => e.Settings.GetValueOrDefault(key));
        foreach (var (key, name, unit) in FilamentKeys)
            Compare(name, unit, e => e.Filaments.Where(f => f.Preset == filament).MaxBy(f => f.Grams)?.Settings.GetValueOrDefault(key));
        // Where the bad ones differed comes first: that's what's worth a look.
        return new JournalLesson(filament, good.Count, bad.Count, lines.OrderBy(l => l.Contains("bad ones") ? 0 : 1).ToList());
    }

    /// <summary>A setting's value in plain words: "0.2 mm", "off", "three top surfaces".</summary>
    public static string Say(string value, string unit) => value switch
    {
        "0" when unit.Length == 0 => "off",
        "no ironing" or "no_brim" => "off",
        "auto_brim" => "automatic",
        "topmost" => "topmost surface only",
        _ => value.Replace('_', ' ') + (unit.Length > 0 && !value.EndsWith('%') ? (unit is "%" ? "" : " ") + unit : ""),
    };

    /// <summary>Everything known about a print, in plain lines (for Claude).</summary>
    public static string Describe(JournalEntry e)
    {
        var lines = new List<string>
        {
            $"Print: {e.Title} on {e.Printer}, started {e.Started:yyyy-MM-dd HH:mm}, {e.Outcome} after {TimeSpan.FromSeconds(e.Seconds):h\\:mm}.",
            e.Settings.Count == 0 ? "The sliced file was gone, so its settings aren't known." :
                $"Print profile \"{e.Process}\". " + string.Join("; ", PrintKeys.Where(k => e.Settings.ContainsKey(k.Key)).Select(k => $"{k.Name} {SayPlain(k.Key, e.Settings[k.Key], k.Unit)}")) + ".",
        };
        foreach (var f in e.Filaments)
            lines.Add($"T{f.Head}: {f.Preset} ({f.Type}), {f.Grams:0.#} g. " +
                      string.Join("; ", FilamentKeys.Where(k => f.Settings.ContainsKey(k.Key)).Select(k => $"{k.Name} {f.Settings[k.Key]}{(k.Unit.Length > 0 ? " " + k.Unit : "")}")) + ".");
        if (e.FirstLayer is { Length: > 0 } fl) lines.Add("First layer check: " + fl);
        if (e.Good is { } g) lines.Add("The person's verdict: " + (g ? "good" : "bad") + (e.Note.Length > 0 ? $", \"{e.Note}\"" : "") + ".");
        else if (e.Note.Length > 0) lines.Add($"The person's note: \"{e.Note}\".");
        return string.Join("\n", lines);
    }

    public static string SayPlain(string key, string value, string unit) =>
        key is "enable_support" or "support_fins" or "spiral_mode" ? (value == "1" ? "on" : "off") : key == "wall_loops" ? value : Say(value, unit);

    // ---- the files ----------------------------------------------------------------------------------

    static string? Keep(string name, byte[] bytes)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            File.WriteAllBytes(Path.Combine(Folder, name), bytes);
            return name;
        }
        catch (Exception e) { Log.Warn("Journal: couldn't keep the picture", e); return null; }
    }

    /// <summary>A picture's bytes, only ever from an entry's own names.</summary>
    public static byte[]? Picture(JournalEntry e, bool first)
    {
        if ((first ? e.FirstLayerPicture : e.Picture) is not { Length: > 0 } name) return null;
        try { return File.ReadAllBytes(PathOf(name)); } catch { return null; }
    }

    public static string PathOf(string name) => Path.Combine(Folder, Path.GetFileName(name));

    static void Save(JournalEntry e)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var path = Path.Combine(Folder, e.Id + ".json");
            File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(e, Json));
            File.Move(path + ".tmp", path, overwrite: true);
        }
        catch (Exception x) { Log.Warn($"Journal: couldn't save {e.Id}", x); }
    }

    void Sort() => _entries.Sort((a, b) => b.Started.CompareTo(a.Started));

    void Load()
    {
        if (!Directory.Exists(Folder)) return;
        foreach (var f in Directory.EnumerateFiles(Folder, "*.json"))
            try { if (JsonSerializer.Deserialize<JournalEntry>(File.ReadAllText(f), Json) is { Id.Length: > 0 } e) _entries.Add(e); }
            catch (Exception x) { Log.Warn($"Journal: couldn't read {Path.GetFileName(f)}", x); }
        Sort();
    }
}
