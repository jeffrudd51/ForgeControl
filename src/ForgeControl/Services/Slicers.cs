using System.IO;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>Our slicer as set up on this PC: its program and its settings folder.</summary>
public sealed record InstalledSlicer(string Exe)
{
    public string AppData => Slicers.DataDir;
}

/// <summary>
/// Finds our slicer (our own OrcaSlicer build, the one in the Slicer tab), the slicer ForgeControl converts and
/// re-slices with, and starts its command line. Forca isn't used: its presets are copied in once (<see cref="ImportForcaOnce"/>).
/// </summary>
public static class Slicers
{
    static InstalledSlicer? _current;
    static long _checkedAt;

    /// <summary>
    /// orca-slicer.exe: FORGECONTROL_SLICER_EXE, else the copy in a "slicer" folder next to ForgeControl. Null when
    /// neither is there (then there's no Slicer tab, and converting and re-slicing aren't offered).
    /// </summary>
    public static string? Exe => Current?.Exe;

    /// <summary>
    /// The slicer's own settings folder (presets, printers, its settings): %APPDATA%\ForgeControl\slicer, next to
    /// ForgeControl's. FORGECONTROL_SLICER_DATADIR overrides it (tests).
    /// </summary>
    public static string DataDir =>
        Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR") is { Length: > 0 } d ? d : Path.Combine(AppSettings.Folder, "slicer");

    /// <summary>The slicer, or null when it isn't there. Looked up again every 30 s.</summary>
    public static InstalledSlicer? Current
    {
        get
        {
            var now = Environment.TickCount64;
            if (_checkedAt != 0 && now - _checkedAt < 30_000) return _current;
            _current = Find();
            _checkedAt = now;
            return _current;
        }
    }

    static InstalledSlicer? Find()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_EXE") is { Length: > 0 } p)
            return File.Exists(p) ? new InstalledSlicer(p) : null;
        var bundled = Path.Combine(AppContext.BaseDirectory, "slicer", "orca-slicer.exe");
        return File.Exists(bundled) ? new InstalledSlicer(bundled) : null;
    }

    /// <summary>How long the slicer's own log files are kept, and how much of them in all.</summary>
    public static readonly TimeSpan LogsKeptFor = TimeSpan.FromDays(7);
    public const long LogsMaxBytes = 150L * 1024 * 1024;

    /// <summary>
    /// The slicer writes a new log in its settings folder's "log" each time it starts, about 6 MB an hour while it
    /// runs, and never removes one. Deletes logs older than <see cref="LogsKeptFor"/>, then the oldest until the rest
    /// fit in <see cref="LogsMaxBytes"/>. A log still open (the running slicer's) is skipped. Returns the bytes freed.
    /// </summary>
    public static long TrimLogs(string folder, DateTime now, TimeSpan keep, long maxBytes)
    {
        if (!Directory.Exists(folder)) return 0;
        var files = new DirectoryInfo(folder).GetFiles().OrderBy(f => f.LastWriteTime).ToList();
        long total = files.Sum(f => f.Length), freed = 0;
        foreach (var f in files)
        {
            if (f.LastWriteTime >= now - keep && total <= maxBytes) break;
            var size = f.Length; // read first: a deleted FileInfo can't say its size
            try { f.Delete(); total -= size; freed += size; }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return freed;
    }

    /// <summary><see cref="TrimLogs(string, DateTime, TimeSpan, long)"/> on this PC's slicer logs; logs what it freed.</summary>
    public static void TrimLogs()
    {
        try
        {
            var freed = TrimLogs(Path.Combine(DataDir, "log"), DateTime.Now, LogsKeptFor, LogsMaxBytes);
            if (freed > 0) Log.Info($"Slicer: removed old log files ({freed / (1024 * 1024)} MB)");
        }
        catch (Exception ex) { Log.Warn($"Slicer: couldn't tidy its log files: {ex.Message}"); }
    }

    static string Conf => Path.Combine(DataDir, "OrcaSlicer.conf");

    /// <summary>The slicer's settings file without the checksum line after it.</summary>
    static string ConfJson(string text) => text[..(text.LastIndexOf('}') + 1)];

    /// <summary>
    /// The slicer's own settings that have to fit ForgeControl. Call it while the slicer isn't running (it writes this
    /// file as it closes).
    /// <para>default_page: it opens on Prepare. Its start page is Home unless set, and it has no Home tab in here, so it
    /// opened on the first tab instead: Design.</para>
    /// <para>skip_version: it never offers another OrcaSlicer to download ("New version…"). Its updates come with ours.</para>
    /// </summary>
    public static void FitToForgeControl()
    {
        try
        {
            if (!File.Exists(Conf))
            {
                // A brand-new slicer folder: write the smallest settings file the slicer reads, with only the keys set
                // here (missing sections are the slicer's defaults). AppConfig reads this checksum format before first start.
                Directory.CreateDirectory(DataDir);
                var fresh = "{\n  \"app\": {\n    \"default_page\": \"1\",\n    \"skip_version\": \"99\"\n  }\n}";
                fresh = SelectPrinter(KeepPrintersInstalled(fresh, UsedPrinters(Path.Combine(DataDir, "user"), Profiles())), FirstPrinter()).Replace("\r\n", "\n");
                var freshSum = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(fresh)));
                File.WriteAllText(Conf + ".part", $"{fresh}\n# MD5 checksum {freshSum}\n", new System.Text.UTF8Encoding(false));
                File.Move(Conf + ".part", Conf, true);
                return;
            }
            var text = File.ReadAllText(Conf);
            var json = ConfJson(text);
            var now = json;
            foreach (var (key, value) in new[] { ("default_page", "1"), ("skip_version", "99") })
            {
                var have = new Regex($@"(""{key}""\s*:\s*)""[^""]*""");
                now = have.IsMatch(now) ? have.Replace(now, $"$1\"{value}\"", 1)
                    : new Regex(@"""app""\s*:\s*\{").Replace(now, $"$0\n\t\t\"{key}\": \"{value}\",", 1);
            }
            now = SelectPrinter(KeepPrintersInstalled(now, UsedPrinters(Path.Combine(DataDir, "user"), Profiles())), FirstPrinter());
            if (now == json) return;
            System.Text.Json.Nodes.JsonNode.Parse(now);   // never leave it one the slicer can't read
            // The slicer's own ending: a checksum of the settings (with plain line ends).
            var sum = Convert.ToHexString(System.Security.Cryptography.MD5.HashData(System.Text.Encoding.UTF8.GetBytes(now.Replace("\r\n", "\n"))));
            var eol = text.Contains("\r\n") ? "\r\n" : "\n";
            File.WriteAllText(Conf + ".part", $"{now}{eol}# MD5 checksum {sum}{eol}", new System.Text.UTF8Encoding(false));
            File.Move(Conf + ".part", Conf, true);
        }
        catch (Exception ex) { Log.Warn("Slicer: couldn't set its start page and update check", ex); }
    }

    /// <summary>The first of your printer presets that sends to a printer.</summary>
    static string? FirstPrinter()
    {
        SlicerProfiles.Reload();
        return SlicerProfiles.MachineProfiles().Where(m => m.Host.Length > 0).Select(m => m.Name).OrderBy(n => n, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
    }

    /// <summary>
    /// The slicer opens on this printer when none was ever picked in it (a new user would find "Default Printer").
    /// A printer you picked stays.
    /// </summary>
    internal static string SelectPrinter(string json, string? machine)
    {
        if (machine == null || System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject conf) return json;
        var presets = conf["presets"] as System.Text.Json.Nodes.JsonObject;
        if (presets?["machine"]?.ToString() is { Length: > 0 } picked && !picked.StartsWith("Default ", StringComparison.Ordinal)) return json;
        if (presets == null) conf["presets"] = presets = new System.Text.Json.Nodes.JsonObject();
        presets["machine"] = machine;
        return conf.ToJsonString(new System.Text.Json.JsonSerializerOptions
        {
            WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        });
    }

    /// <summary>The slicer's own printer profiles (resources\profiles beside its exe); null when it isn't set up.</summary>
    static string? Profiles() =>
        Exe is { } exe && Path.GetDirectoryName(exe) is { } dir && Directory.Exists(Path.Combine(dir, "resources", "profiles"))
            ? Path.Combine(dir, "resources", "profiles") : null;

    /// <summary>
    /// The printers your own printer presets are built on, as (vendor, model, nozzle): each user preset in
    /// <paramref name="user"/>'s machine folders names the system preset it inherits, and that preset (in
    /// <paramref name="profiles"/>, the slicer's resources) gives its model and nozzle.
    /// </summary>
    internal static List<(string Vendor, string Model, string Nozzle)> UsedPrinters(string user, string? profiles)
    {
        var found = new List<(string, string, string)>();
        if (profiles == null || !Directory.Exists(user)) return found;
        foreach (var file in Directory.EnumerateFiles(user, "*.json", SearchOption.AllDirectories)
                     .Where(f => Path.GetFileName(Path.GetDirectoryName(f)) == "machine"))
        {
            try
            {
                var parent = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(file))?["inherits"]?.ToString();
                if (string.IsNullOrEmpty(parent) || parent.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) continue;
                foreach (var vendor in Directory.EnumerateDirectories(profiles))
                {
                    var sys = Path.Combine(vendor, "machine", parent + ".json");
                    if (!File.Exists(sys)) continue;
                    var p = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(sys));
                    var model = p?["printer_model"]?.ToString();
                    var nozzle = p?["printer_variant"]?.ToString();
                    if (!string.IsNullOrEmpty(model) && !string.IsNullOrEmpty(nozzle))
                        found.Add((Path.GetFileName(vendor), model, nozzle));
                    break;
                }
            }
            catch (Exception ex) { Log.Warn($"Slicer: couldn't read {Path.GetFileName(file)}: {ex.Message}"); }
        }
        return found.Distinct().OrderBy(f => f.Item1).ThenBy(f => f.Item2).ThenBy(f => f.Item3, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Every printer in <paramref name="used"/> listed as installed in the slicer's settings ("models"), with its
    /// nozzle. Without that the slicer drops the printer's system profiles at its next start, your printer presets built
    /// on them don't load, and it opens its first-run Setup Wizard every time (this happened on 2026-12-21). Returns
    /// the settings unchanged when they already list them.
    /// </summary>
    internal static string KeepPrintersInstalled(string json, IEnumerable<(string Vendor, string Model, string Nozzle)> used)
    {
        var need = used.ToList();
        if (need.Count == 0 || System.Text.Json.Nodes.JsonNode.Parse(json) is not System.Text.Json.Nodes.JsonObject conf) return json;
        var models = conf["models"] as System.Text.Json.Nodes.JsonArray ?? new System.Text.Json.Nodes.JsonArray();
        var changed = conf["models"] == null;
        foreach (var (vendor, model, nozzle) in need)
        {
            var entry = models.OfType<System.Text.Json.Nodes.JsonObject>()
                .FirstOrDefault(m => m["vendor"]?.ToString() == vendor && m["model"]?.ToString() == model);
            if (entry == null)
            {
                models.Add(new System.Text.Json.Nodes.JsonObject { ["model"] = model, ["nozzle_diameter"] = nozzle, ["vendor"] = vendor });
                changed = true;
                continue;
            }
            var have = (entry["nozzle_diameter"]?.ToString() ?? "").Split(';', StringSplitOptions.RemoveEmptyEntries).ToList();
            if (have.Contains(nozzle)) continue;
            have.Add(nozzle);
            entry["nozzle_diameter"] = string.Join(';', have);
            changed = true;
        }
        if (!changed) return json;
        conf["models"] = models;
        Log.Info($"Slicer: listed {string.Join(", ", need.Select(n => $"{n.Model} ({n.Nozzle})").Distinct())} as installed again, so its printer profiles load");
        return conf.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true });
    }

    /// <summary>The bed types in the order the slicer numbers them (1 = Cool Plate).</summary>
    static readonly string[] Beds = ["", "Cool Plate", "Engineering Plate", "High Temp Plate", "Textured PEI Plate", "Textured Cool Plate", "Supertack Plate"];

    /// <summary>The bed type selected in the slicer for this printer profile; null when none was.</summary>
    public static string? BedFor(string machine)
    {
        try
        {
            if (machine.Length == 0 || !File.Exists(Conf)) return null;
            using var fs = new FileStream(Conf, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(fs);
            var printers = System.Text.Json.Nodes.JsonNode.Parse(ConfJson(r.ReadToEnd()))?["orca_presets"] as System.Text.Json.Nodes.JsonArray;
            var bed = printers?.FirstOrDefault(p => p?["machine"]?.ToString() == machine)?["curr_bed_type"]?.ToString();
            return int.TryParse(bed, out var n) && n > 0 && n < Beds.Length ? Beds[n] : null;
        }
        catch (Exception ex) { Log.Warn($"Slicer: couldn't read the bed type of {machine}: {ex.Message}"); return null; }
    }

    /// <summary>Looks for the slicer again now.</summary>
    public static void Refresh() => _checkedAt = 0;

    /// <summary>Starts the slicer's command line in <paramref name="work"/>, hidden, on its own settings folder. It writes its log there.</summary>
    public static System.Diagnostics.Process Start(string work, IEnumerable<string> args)
    {
        var slicer = Current ?? throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't set up on this PC.");
        var psi = new System.Diagnostics.ProcessStartInfo(slicer.Exe)
        {
            UseShellExecute = false, CreateNoWindow = true, WindowStyle = System.Diagnostics.ProcessWindowStyle.Hidden, WorkingDirectory = work,
        };
        Directory.CreateDirectory(DataDir);
        psi.ArgumentList.Add("--datadir");
        psi.ArgumentList.Add(DataDir);
        // Projects saved by a newer Bambu Studio (2.7…) are otherwise refused outright: "File Version 2.7.1.62 not
        // supported by current cli version 2.5.3".
        psi.ArgumentList.Add("--allow-newer-file");
        foreach (var a in args) psi.ArgumentList.Add(a);
        var p = System.Diagnostics.Process.Start(psi) ?? throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't start.");
        Priority.Lower(p);
        return p;
    }

    /// <summary>Forca's settings folder, read only by <see cref="ImportForcaOnce"/>.</summary>
    static string ForcaFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ForcaSlicer");

    /// <summary>Marks the slicer's folder as having had Forca's presets copied in.</summary>
    static string ImportedMark => Path.Combine(DataDir, "imported-from-forca.txt");

    /// <summary>
    /// The first time: copies your presets (and which printers and presets were picked) from Forca into the slicer's
    /// own folder, so nothing set up in Forca is lost. After that Forca is never read again; nothing in it is changed.
    /// </summary>
    public static void ImportForcaOnce()
    {
        try
        {
            if (File.Exists(ImportedMark)) return;
            Directory.CreateDirectory(DataDir);
            var copied = 0;
            var from = Path.Combine(ForcaFolder, "user");
            if (Directory.Exists(from))
                foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                {
                    if (file.EndsWith(".cereal", StringComparison.OrdinalIgnoreCase)) continue;
                    var to = Path.Combine(DataDir, "user", Path.GetRelativePath(from, file));
                    if (File.Exists(to) && File.GetLastWriteTimeUtc(to) >= File.GetLastWriteTimeUtc(file)) continue;
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    File.Copy(file, to, true);
                    copied++;
                }
            var conf = Path.Combine(DataDir, "OrcaSlicer.conf");
            if (!File.Exists(conf) && File.Exists(Path.Combine(ForcaFolder, "OrcaSlicer.conf")))
            {
                File.Copy(Path.Combine(ForcaFolder, "OrcaSlicer.conf"), conf);
                copied++;
            }
            File.WriteAllText(ImportedMark, $"Forca's presets were copied in on {DateTime.Now:yyyy-MM-dd HH:mm} ({copied} file(s)). Delete this file to copy them again.\r\n");
            Log.Info($"Slicer: copied {copied} file(s) of Forca's presets into {DataDir} (once)");
        }
        catch (Exception ex) { Log.Warn("Slicer: couldn't copy Forca's presets", ex); }
    }
}
