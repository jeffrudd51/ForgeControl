using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// Reads our slicer's presets straight from disk: your own (%APPDATA%\ForgeControl\slicer\user\…) and the slicer's
/// built-in ones (resources\profiles). User presets only store what differs from their parent, so <see cref="Flatten"/>
/// walks the "inherits" chain to build the full setting list the command-line slicer needs. (The name is from when
/// this was the slicer; the slicer itself isn't read any more.)
/// </summary>
public static class SlicerProfiles
{
    /// <summary>The slicer's settings folder (<see cref="Slicers.DataDir"/>).</summary>
    public static string AppData => Slicers.DataDir;

    /// <summary>orca-slicer.exe, or null when the slicer isn't set up.</summary>
    public static string? Exe => Slicers.Exe;

    /// <summary>What messages call the slicer.</summary>
    public const string SlicerName = "ForgeControl Slicer";

    /// <summary>The Library card menu's "Open in the slicer".</summary>
    public const string OpenInLabel = "Open in ForgeControl Slicer";

    static string? ResourcesDir => Exe is { } e ? Path.Combine(Path.GetDirectoryName(e)!, "resources", "profiles") : null;

    /// <summary>Your own preset folders (user\default\filament, user\&lt;account&gt;\filament …).</summary>
    static IEnumerable<string> UserDirs(string type)
    {
        var user = Path.Combine(AppData, "user");
        if (!Directory.Exists(user)) yield break;
        foreach (var d in Directory.EnumerateDirectories(user))
        {
            var t = Path.Combine(d, type);
            if (Directory.Exists(t)) yield return t;
        }
    }

    // Your own presets are few and change: read them all, again after Reload. The slicer's built-in ones are ~15,000 files
    // that only change when the slicer is updated: list their file names once and read a file only when a chain needs it.
    static readonly object Gate = new();
    static readonly Dictionary<string, Dictionary<string, (JsonObject Json, string File)>> UserIndex = new();
    static string? _builtInRoot;
    static readonly Dictionary<string, Dictionary<string, List<string>>> BuiltInByStem = new();   // type → file name → files
    static readonly Dictionary<string, Dictionary<string, (JsonObject Json, string File)>> BuiltInByName = new();   // full read, only if needed
    static readonly Dictionary<string, JsonObject?> Parsed = new(StringComparer.OrdinalIgnoreCase);

    static JsonObject? Parse(string file)
    {
        if (Parsed.TryGetValue(file, out var j)) return j;
        try { j = JsonNode.Parse(File.ReadAllText(file)) as JsonObject; } catch { j = null; }
        return Parsed[file] = j;
    }

    static string? NameOf(JsonObject? j) => j?["name"] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length > 0 ? s : null;

    static Dictionary<string, (JsonObject Json, string File)> User(string type)
    {
        if (UserIndex.TryGetValue(type, out var map)) return map;
        map = new(StringComparer.Ordinal);
        foreach (var f in UserDirs(type).SelectMany(d => Directory.EnumerateFiles(d, "*.json")))
        {
            try
            {
                if (JsonNode.Parse(File.ReadAllText(f)) is JsonObject j && NameOf(j) is { } n && !map.ContainsKey(n)) map[n] = (j, f);
            }
            catch { /* not a preset */ }
        }
        return UserIndex[type] = map;
    }

    /// <summary>Built-in files of a type (vendor\filament\x.json, OrcaFilamentLibrary\filament\SUNLU\x.json) by file name.</summary>
    static Dictionary<string, List<string>> Stems(string type)
    {
        var res = ResourcesDir;
        if (res != _builtInRoot) { BuiltInByStem.Clear(); BuiltInByName.Clear(); Parsed.Clear(); _builtInRoot = res; }
        if (BuiltInByStem.TryGetValue(type, out var stems)) return stems;
        stems = new(StringComparer.Ordinal);
        if (res != null && Directory.Exists(res))
        {
            var marker = $"{Path.DirectorySeparatorChar}{type}{Path.DirectorySeparatorChar}";
            foreach (var f in Directory.EnumerateFiles(res, "*.json", SearchOption.AllDirectories).Where(f => f.Contains(marker, StringComparison.OrdinalIgnoreCase)))
            {
                var stem = Path.GetFileNameWithoutExtension(f);
                if (!stems.TryGetValue(stem, out var list)) stems[stem] = list = new();
                list.Add(f);
            }
        }
        return BuiltInByStem[type] = stems;
    }

    /// <summary>The filaments every maker's presets can build on.</summary>
    const string Library = "OrcaFilamentLibrary";

    /// <summary>The maker a built-in file belongs to: its first folder under resources\profiles. Null for a preset of yours.</summary>
    static string? VendorOf(string? file)
    {
        if (file == null || ResourcesDir is not { } res || !file.StartsWith(res + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return null;
        return file[(res.Length + 1)..].Split(Path.DirectorySeparatorChar)[0];
    }

    /// <summary>
    /// A preset by name: yours first (they win), then the slicer's built-in ones. Many makers have a base of the same
    /// name (fdm_filament_pla, fdm_process_common), so the parent of a built-in preset (<paramref name="child"/>, its
    /// file) is looked for with its own maker first, then in the shared library, as the slicer does.
    /// </summary>
    static (JsonObject Json, string File)? Find(string type, string name, string? child = null)
    {
        lock (Gate)
        {
            if (User(type).TryGetValue(name, out var u)) return u;
            var vendor = VendorOf(child);
            // Built-in files are almost always named after their preset.
            if (Stems(type).TryGetValue(name, out var files))
                foreach (var f in vendor == null ? files : files.OrderBy(f => VendorOf(f) is var v && v == vendor ? 0 : v == Library ? 1 : 2).ToList())
                    if (Parse(f) is { } j && NameOf(j) == name) return (j, f);
            // Otherwise read them all, once (kept until the slicer changes).
            if (!BuiltInByName.TryGetValue(type, out var all))
            {
                all = new(StringComparer.Ordinal);
                foreach (var f in Stems(type).Values.SelectMany(x => x))
                    if (Parse(f) is { } j && NameOf(j) is { } n && !all.ContainsKey(n)) all[n] = (j, f);
                BuiltInByName[type] = all;
            }
            return all.TryGetValue(name, out var b) ? b : null;
        }
    }

    /// <summary>Forget your presets as read, so edits made in the slicer are picked up (the built-in ones stay).</summary>
    public static void Reload() { Slicers.Refresh(); lock (Gate) UserIndex.Clear(); }

    /// <summary>The preset's file (for cache keys: a changed file means a new slice).</summary>
    public static string? FileOf(string type, string name) => Find(type, name)?.File;

    /// <summary>Every setting of a preset, parents first, the preset's own values on top.</summary>
    public static JsonObject Flatten(string type, string name)
    {
        var chain = new List<JsonObject>();
        string? child = null;
        for (var n = name; !string.IsNullOrEmpty(n);)
        {
            if (Find(type, n, child) is not { } p) throw new InvalidOperationException($"{SlicerName} {type} profile \"{n}\" wasn't found.");
            chain.Insert(0, p.Json);
            if (chain.Count > 20) break;
            child = p.File;
            n = p.Json["inherits"]?.GetValue<string>();
        }
        var full = new JsonObject();
        foreach (var p in chain)
            foreach (var (k, v) in p)
            {
                // An empty list (the slicer's own window can save "default_filament_colour": []) crashes its command line:
                // keep the parent's value, or leave it out so the slicer uses its default.
                if (v is JsonArray { Count: 0 }) continue;
                full[k] = type == "filament" ? v?.DeepClone() : FillNil(v, full[k]);
            }
        full.Remove("inherits");
        full["name"] = name;
        full["from"] = "User";
        // Saved presets leave the type out: without it the slicer's command line loads every saved preset to work it out,
        // and one broken preset anywhere then stops the whole job.
        full["type"] = type;
        return full;
    }

    /// <summary>
    /// A value changed for one nozzle in the slicer's window is saved with "nil" for the others: theirs is still the
    /// parent's. The command-line slicer doesn't look that up and prints them at the machine's top speed, so it's filled
    /// in here. Not for filaments, where "nil" is a value: use the printer's own.
    /// </summary>
    static JsonNode? FillNil(JsonNode? value, JsonNode? parent)
    {
        if (value is not JsonArray list || !list.Any(x => x?.ToString() == "nil")) return value?.DeepClone();
        var from = parent switch { JsonArray a => a.Select(x => x?.ToString()).ToList(), null => [], _ => [parent.ToString()] };
        return new JsonArray(list.Select((x, i) => x?.ToString() != "nil" ? x?.DeepClone()
            : JsonValue.Create(i < from.Count ? from[i] : from.FirstOrDefault() ?? "nil")).ToArray());
    }

    static string Str(JsonNode? n) => n switch
    {
        JsonArray a => a.Count > 0 ? a[0]?.ToString() ?? "" : "",
        null => "",
        _ => n.ToString(),
    };

    // ---- printers --------------------------------------------------------------------------

    /// <summary>Your slicer printer profile whose print host is this printer ("Work - Snapmaker U1 (0.4 nozzle)" ↔ 100.64.0.3).</summary>
    public static string? MachineFor(string host)
    {
        var matches = MachineProfiles().Where(m => m.Host.Equals(host, StringComparison.OrdinalIgnoreCase)).Select(m => m.Name)
                                       .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
        if (matches.Count > 1 && Warned.Add(host + "|" + string.Join("|", matches)))
            Log.Warn($"Slicer: {matches.Count} printer profiles send to {host} ({string.Join(", ", matches)}); using \"{matches[0]}\". " +
                     "Keep one per printer so its Z offset is the one used.");
        return matches.FirstOrDefault();
    }

    /// <summary>
    /// The slicer printer profile for this printer. A U1: your profile whose print host is its address.
    /// A Kobra: your own copy of its preset with its address in, when it's for the nozzle that's fitted; else the
    /// built-in one, from what the printer reports (see <see cref="KobraMachine"/>).
    /// </summary>
    public static string? MachineFor(PrinterViewModel printer)
    {
        var mine = MachineFor(printer.Host);
        return !printer.IsKobra || mine != null && FitsKobra(mine, printer) ? mine : printer.KobraMachine;
    }

    /// <summary>Is this preset of yours for the Kobra's model and the nozzle it has now?</summary>
    static bool FitsKobra(string machine, PrinterViewModel printer)
    {
        try
        {
            var flat = Flatten("machine", machine);
            return KobraCheck.ModelProblem(Str(flat["printer_model"]), printer.KobraModel) == null
                && double.TryParse(Str(flat["nozzle_diameter"]), NumberStyles.Float, CultureInfo.InvariantCulture, out var size)
                && printer.Tools.FirstOrDefault()?.Nozzle is { } nozzle && Math.Abs(nozzle.Size - size) < 0.01;
        }
        catch (Exception e)
        {
            if (Warned.Add("kobra|" + machine)) Log.Warn($"Slicer: the printer profile \"{machine}\" can't be used for {printer.Name}", e);
            return false;
        }
    }

    /// <summary>
    /// A Kobra's machine preset: "&lt;printer model&gt; &lt;size&gt; nozzle" (e.g. "Anycubic Kobra S1 0.4 nozzle"). The model
    /// is printer.info's device_type, else the printer part of virtual_sdcard.printer_settings_id (the last file's:
    /// "Anycubic Kobra S1 0.2 Nozzle-PLA" → "Anycubic Kobra S1"); the fitted nozzle sets the size.
    /// Null when either the model or the nozzle isn't known.
    /// </summary>
    public static string? KobraMachine(string? deviceType, string? printerSettingsId, double? nozzleSize)
    {
        if (nozzleSize is not > 0) return null;
        var model = KobraModel(deviceType, printerSettingsId);
        return model == null ? null : $"{model} {nozzleSize.Value.ToString("0.##", CultureInfo.InvariantCulture)} nozzle";
    }

    /// <summary>printer.info's device_type, else the model part of virtual_sdcard.printer_settings_id.</summary>
    public static string? KobraModel(string? deviceType, string? printerSettingsId)
    {
        // What the printer says it is comes first: printer_settings_id is only what the last file was sliced for.
        if ((deviceType ?? "").Trim() is { Length: > 0 } device) return device;
        var part = (printerSettingsId ?? "").Split('-')[0].Trim();
        // "Anycubic Kobra S1 0.2 Nozzle" / "Anycubic Kobra S1 0.4 nozzle" → "Anycubic Kobra S1"
        part = System.Text.RegularExpressions.Regex.Replace(part, @"\s+\d+(?:\.\d+)?\s*nozzle$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase).Trim();
        return part.Length > 0 ? part : null;
    }

    static readonly HashSet<string> Warned = new();

    /// <summary>Your own the slicer printer profiles and the address each one sends prints to.</summary>
    public static List<(string Name, string Host)> MachineProfiles()
    {
        var list = new List<(string, string)>();
        foreach (var dir in UserDirs("machine"))
            foreach (var f in Directory.EnumerateFiles(dir, "*.json"))
            {
                try
                {
                    if (JsonNode.Parse(File.ReadAllText(f)) is not JsonObject j || j["name"]?.GetValue<string>() is not { Length: > 0 } n) continue;
                    var ph = (j["print_host"]?.GetValue<string>() ?? "").Replace("http://", "").Replace("https://", "").Split('/', ':')[0];
                    list.Add((n, ph));
                }
                catch (Exception e) { if (Warned.Add(f)) Log.Warn($"Slicer: the printer profile {Path.GetFileName(f)} can't be read", e); }
            }
        return list;
    }

    public static double ZOffset(string machine)
    {
        try { return double.TryParse(Str(Flatten("machine", machine)["z_offset"]), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var z) ? z : 0; }
        catch { return 0; }
    }

    // ---- choices for converting a project ---------------------------------------------------

    /// <summary>Names of your own presets of a type.</summary>
    public static List<string> UserNames(string type)
    {
        lock (Gate) return User(type).Keys.OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>The preset it's built on ("Snapmaker PLA Basic @U1"), or "" for a built-in one.</summary>
    public static string ParentOf(string type, string name) => Find(type, name)?.Json["inherits"]?.ToString() ?? "";

    /// <summary>A filament preset's material ("PLA", "PETG"), "" if it can't be read.</summary>
    public static string FilamentType(string name)
    {
        try { return Str(Flatten("filament", name)["filament_type"]); } catch { return ""; }
    }

    // ---- filaments -------------------------------------------------------------------------

    /// <summary>
    /// Snapmaker's own filament presets for the U1 with a 0.4 nozzle ("Snapmaker PLA Silk @U1", "Generic PETG @U1 0.4
    /// nozzle"): the ones a new preset of yours is built on. Not the "base" ones (not selectable) or other nozzles.
    /// </summary>
    public static List<string> U1Filaments()
    {
        if (ResourcesDir is not { } res) return new();
        var dir = Path.Combine(res, "Snapmaker", "filament");
        if (!Directory.Exists(dir)) return new();
        return Directory.EnumerateFiles(dir, "*@U1*.json").Select(Path.GetFileNameWithoutExtension).OfType<string>()
            .Where(n => !n.EndsWith(" base", StringComparison.OrdinalIgnoreCase) && (!n.Contains(" nozzle") || n.EndsWith("0.4 nozzle")))
            .Where(n => Find("filament", n) != null)
            .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>"Sunlu PETG (Claude 2026-11-02)" → "Sunlu PETG"; the slicer's "Generic PLA @U1 0.4 nozzle" → "Generic PLA".</summary>
    public static string Pretty(string name) =>
        System.Text.RegularExpressions.Regex.Replace(name, @"\s*\((Claude|AI)[^)]*\)\s*$", "").Replace(" @System", "").Replace(" @U1 0.4 nozzle", "").Trim();
}
