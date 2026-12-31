using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>One colour of a project to convert: its slot in the project, colour, material and the preset it used.</summary>
public sealed record ConvertColour(int Index, string Colour, string Type, string OriginalPreset);

/// <summary>What a project file is (read before converting).</summary>
public sealed record ConvertSource(string File, string Printer, string PrinterModel, string Process, double LayerHeight,
                                   List<ConvertColour> Colours, List<string> PlateNames)
{
    public bool IsU1 => PrinterModel.Contains("U1", StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// The converted project (kept with the Gallery project, for the slicer) and one sliced file per plate.
/// <paramref name="Problem"/>: what to put right in the slicer (a model too big, or off its plate); those plates have no
/// sliced file. Null when every plate sliced.
/// </summary>
public sealed record ConvertResult(string Project, List<string> Gcodes, List<string> PlateNames, string? Problem = null);

/// <summary>
/// Converts a slicer project (.3mf from Bambu Studio / MakerWorld, OrcaSlicer, Snapmaker Orca…) for the U1 and slices
/// every plate, with your own the slicer presets:
/// <list type="number">
/// <item>The objects are moved from the designer's bed onto the U1's plates, and the designer's settings are left out
/// of the copy the slicer gets (its command line crashes converting some other printers' settings). The slicer's command line
/// loads your U1 profile onto that copy and saves the project.</item>
/// <item>The U1 process and your filament presets go into the project's settings (one per colour, colours kept), and
/// the designer's own changes that suit any printer come along (supports, infill, walls, brim…; not speeds, line
/// widths or layer height, which belong to the printer).</item>
/// <item>the slicer slices every plate. The plate pictures from the project go into each file (the command line can't draw
/// them), so the printer's screen and the Gallery show the model.</item>
/// </list>
/// </summary>
public static class ProjectConverter
{
    internal static string WorkRoot => Path.Combine(AppSettings.LocalFolder, "convert");

    /// <summary>A project file to convert: a .3mf with a project in it but no sliced plates.</summary>
    public static bool IsUnslicedProject(string file)
    {
        if (!file.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".gcode.3mf", StringComparison.OrdinalIgnoreCase)) return false;
        try
        {
            using var zip = ZipFile.OpenRead(file);
            return zip.GetEntry("3D/3dmodel.model") != null
                   && !zip.Entries.Any(e => Regex.IsMatch(e.FullName, @"^Metadata/plate_\d+\.gcode$", RegexOptions.IgnoreCase));
        }
        catch { return false; }
    }

    /// <summary>How far along a conversion is (0 to 1) from the status it reports; null for a status that doesn't say.
    /// Slicing is most of the time, so it takes most of the bar, plate by plate.</summary>
    public static double? ProgressOf(string status)
    {
        if (Regex.Match(status, @"^Slicing plate (\d+) of (\d+)") is { Success: true } m)
            return 0.2 + 0.75 * (int.Parse(m.Groups[1].Value) - 1) / Math.Max(1, int.Parse(m.Groups[2].Value));
        return status switch
        {
            _ when status.StartsWith("Moving the project") => 0.03,
            _ when status.StartsWith("Setting the U1") => 0.1,
            _ when status.StartsWith("Re-arranging") => 0.15,
            _ when status.StartsWith("Finishing") => 0.95,
            _ when status.StartsWith("Adding the plate pictures") => 0.97,
            _ => null,
        };
    }

    /// <summary>How many models are on the project's plates (build items).</summary>
    internal static int CountModels(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        return Regex.Matches(ReadText(zip, "3D/3dmodel.model") ?? "", @"<(\w+:)?item\b").Count;
    }

    /// <summary>The project has at least one model on its build plate (some downloads are only settings saved as a .3mf).</summary>
    public static bool HasModels(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var model = ReadText(zip, "3D/3dmodel.model") ?? "";
            return Regex.IsMatch(model, @"<(\w+:)?item\b");
        }
        catch { return true; }   // unreadable here: let the slicer have its say
    }

    public static ConvertSource Inspect(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        var cfg = ReadJson(zip, "Metadata/project_settings.config") ?? new JsonObject();
        var colours = Arr(cfg["filament_colour"]);
        var types = Arr(cfg["filament_type"]);
        var presets = Arr(cfg["filament_settings_id"]);
        var n = Math.Max(colours.Count, presets.Count);
        var list = Enumerable.Range(0, Math.Max(1, n)).Select(i => new ConvertColour(i,
            NormColour(i < colours.Count ? colours[i] : "#FFFFFF"), i < types.Count ? types[i] : "PLA", i < presets.Count ? presets[i] : "")).ToList();
        double.TryParse(S(cfg["layer_height"]), NumberStyles.Float, CultureInfo.InvariantCulture, out var layer);
        return new ConvertSource(file, S(cfg["printer_settings_id"]), S(cfg["printer_model"]), S(cfg["print_settings_id"]),
                                 layer > 0 ? layer : 0.2, list, PlateNames(zip));
    }

    /// <summary>Plate names from the project ("Plate 3" where it has none).</summary>
    static List<string> PlateNames(ZipArchive zip)
    {
        var xml = ReadText(zip, "Metadata/model_settings.config") ?? "";
        var names = new List<string>();
        foreach (Match m in Regex.Matches(xml, @"<plate>(.*?)</plate>", RegexOptions.Singleline))
        {
            var id = Regex.Match(m.Value, @"key=""plater_id"" value=""(\d+)""").Groups[1].Value;
            var name = Regex.Match(m.Value, @"key=""plater_name"" value=""([^""]*)""").Groups[1].Value;
            names.Add(System.Net.WebUtility.HtmlDecode(name).Trim() is { Length: > 0 } nm ? nm : $"Plate {(id.Length > 0 ? id : (names.Count + 1).ToString())}");
        }
        return names;
    }

    // ---- choices -----------------------------------------------------------------------------

    /// <summary>Your own U1 printer profiles.</summary>
    public static List<string> Printers() => SlicerProfiles.MachineProfiles().Select(m => m.Name)
        .Where(n => SafeFlat("machine", n) is { } j && S(j["printer_model"]).Contains("U1", StringComparison.OrdinalIgnoreCase))
        .OrderBy(n => n, StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>Your U1 process presets (only presets you made are offered).</summary>
    public static List<string> Processes() =>
        SlicerProfiles.UserNames("process").Where(n =>
            SafeFlat("process", n) is { } j && (S(j["compatible_printers"]).Length == 0 || j["compatible_printers"]!.ToJsonString().Contains("U1"))).ToList();

    /// <summary>The U1 process nearest this layer height (Standard first).</summary>
    public static string DefaultProcess(double layer, List<string> choices)
    {
        double LayerOf(string n) => Regex.Match(n, @"^(\d+\.\d+)") is { Success: true } m
            && double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : 99;
        // ForgeControl's own ("0.20 Standard") have no "@Snapmaker U1" in their names: leaving them out picked the first, 0.08.
        return choices.Where(n => LayerOf(n) < 99)
                      .OrderBy(n => Math.Abs(LayerOf(n) - layer)).ThenBy(n => n.Contains("Standard") ? 0 : 1).FirstOrDefault()
               ?? choices.FirstOrDefault() ?? "";
    }

    /// <summary>
    /// Your filament presets for the U1. Until you have one of your own for both PLA and PETG, the slicer's generic ones
    /// come after yours for the materials you have none of: someone new could pick nothing, so nothing could be sliced.
    /// </summary>
    public static List<string> Filaments()
    {
        // Yours that can be built in this slicer (one based on another slicer's built-in preset can't).
        var mine = SlicerProfiles.UserNames("filament").Where(n => SafeFlat("filament", n) != null).ToList();
        var have = mine.Select(n => MaterialOf(SlicerProfiles.FilamentType(n))).ToHashSet();
        if (have.Contains("PLA") && have.Contains("PETG")) return mine;
        foreach (var n in new[] { "PLA", "PETG", "TPU" }.Where(m => !have.Contains(m)).Select(m => $"Generic {m} @U1 0.4 nozzle"))
            if (SafeFlat("filament", n) != null) mine.Add(n);
        return mine;
    }

    /// <summary>Material of each choice (for picking one that matches a colour).</summary>
    public static Dictionary<string, string> FilamentTypes(IEnumerable<string> names) =>
        names.ToDictionary(n => n, n => MaterialOf(SlicerProfiles.FilamentType(n)));

    /// <summary>The preset for a colour: the same material with all of the designer's filament's features (else the
    /// most), the fewest extra ones, yours before built-in ones; else a PLA one, else the first.</summary>
    public static string DefaultFilament(ConvertColour c, List<string> choices, Dictionary<string, string> types, ISet<string> mine)
    {
        var want = MaterialOf(c.Type);
        // The designer's filament's features where you have them ("Bambu PLA Matte" → your "… PLA Matte").
        var features = FeaturesOf(c.OriginalPreset);
        return choices.Where(n => types.TryGetValue(n, out var t) && t == want)
                      .OrderBy(n => Missing(features, FeaturesOf(n))).ThenBy(n => Extra(features, FeaturesOf(n)))
                      .ThenBy(n => mine.Contains(n) ? 0 : 1)
                      .FirstOrDefault()
               ?? choices.Where(n => types.TryGetValue(n, out var t) && t == "PLA").OrderBy(n => mine.Contains(n) ? 0 : 1).FirstOrDefault()
               ?? choices.FirstOrDefault() ?? "";
    }

    /// <summary>The words that say what a filament is beyond its material. One filament can have several:
    /// "HS PETG Metallic" is High Speed and Metal; an Aurora is Glitter and a little Silk.</summary>
    static readonly (string Feature, string Pattern)[] Features =
    {
        ("High Speed", @"\bHS\b|\bHF\b|High[ -]?Speed|Hyper|Rapid"),
        ("Matte", @"\bMatte?\b"),
        ("Silk", @"Silk|Satin|Aurora"),
        ("Metal", @"Metal"),                                        // Metal, Metallic
        ("Glitter", @"Glitter|Sparkle|Galaxy|Aurora|Starry|Shimmer"),
        ("Marble", @"Marble"),
        ("Glow", @"Glow|Luminous"),
        ("Wood", @"\bWood"),
        ("Translucent", @"Translucent|Transparent|\bClear\b"),
    };

    /// <summary>"Flashforge HS PETG Metallic Gold" → High Speed, Metal. Empty for a plain (Basic) filament.</summary>
    public static IReadOnlySet<string> FeaturesOf(string name) =>
        Features.Where(f => Regex.IsMatch(name, f.Pattern, RegexOptions.IgnoreCase)).Select(f => f.Feature).ToHashSet();

    /// <summary>Features wanted that a preset doesn't have (0: it has them all).</summary>
    public static int Missing(IReadOnlySet<string> want, IReadOnlySet<string> have) => want.Count(f => !have.Contains(f));

    /// <summary>Features a preset has that weren't asked for (a Silk preset for plain PLA: 1).</summary>
    public static int Extra(IReadOnlySet<string> want, IReadOnlySet<string> have) => have.Count(f => !want.Contains(f));

    /// <summary>"PLA-CF" / "Support For PLA/PETG" → the material a U1 preset is filed under.</summary>
    internal static string MaterialOf(string type)
    {
        var t = type.ToUpperInvariant().Trim();
        if (t == "PET") return "PETG";   // Snapmaker's Generic PETG @U1 files itself as "PET"
        foreach (var m in new[] { "PETG", "PLA", "ABS", "ASA", "TPU", "PC", "PA", "PVA", "HIPS" })
            if (t.StartsWith(m)) return m;
        return t.Length > 0 ? t : "PLA";
    }

    // ---- converting ----------------------------------------------------------------------------

    /// <summary>Converts and slices; the files are in a work folder until the Gallery takes them.</summary>
    public static async Task<ConvertResult> ConvertAsync(ConvertSource src, string machine, string process, IReadOnlyList<string> filaments,
                                                          IProgress<string>? status = null, CancellationToken ct = default,
                                                          JsonObject? changes = null, IReadOnlyList<Nozzle?>? nozzles = null)
    {
        if (SlicerProfiles.Exe is null) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't installed on this PC.");
        // Filament or process settings saved as a .3mf (no model in it): nothing to convert.
        if (!HasModels(src.File))
            throw new InvalidOperationException($"{Path.GetFileName(src.File)} has no models in it, only print settings, so there's nothing to convert. " +
                $"To use its settings, open it in {SlicerProfiles.SlicerName} and save them as presets.");
        SlicerProfiles.Reload();
        CleanupOld();
        var work =Path.Combine(WorkRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(work);
        var machineFile = Path.Combine(work, "machine.json");
        var flatMachine = MachineFor(machine, nozzles);
        await File.WriteAllTextAsync(machineFile, flatMachine.ToJsonString(), ct);

        // 0. The objects and plates alone, laid out for your bed (see FixPlateLayout: the slicer never sees the designer's settings).
        var input = Path.Combine(work, "layout.3mf");
        var moved = await Task.Run(() => FixPlateLayout(src.File, input, flatMachine), ct);
        Log.Info($"Converting {Path.GetFileName(src.File)} ({src.PrinterModel}): " +
                 (src.PrinterModel.Contains("Snapmaker U1", StringComparison.OrdinalIgnoreCase) ? "U1 project, its settings kept" : "designer's settings left out") +
                 $", {moved} object(s) placed on your bed's plates");

        var name = Path.GetFileNameWithoutExtension(src.File);
        var converted = Path.Combine(work, $"{name} (U1).3mf");
        JsonObject original;
        using (var zip = ZipFile.OpenRead(src.File)) original = ReadJson(zip, "Metadata/project_settings.config") ?? new JsonObject();

        // 1. The printer: the slicer moves the objects onto the U1's plates and saves the project.
        // 2. Process and filaments.
        // With arrange, the slicer then lays the plates out afresh for the U1's bed: used when the designer's layout doesn't fit.
        async Task PrepareAsync(bool arrange)
        {
            status?.Report($"Moving the project onto {SlicerProfiles.Pretty(machine)}'s plates…");
            var step1 = Path.Combine(work, "step1.3mf");
            if (File.Exists(step1)) File.Delete(step1);
            await RunSlicerAsync("moving the project onto the U1's plates", work, ct,
                "--load-settings", machineFile, "--export-3mf", "step1.3mf", "--outputdir", work, input);
            if (!File.Exists(step1)) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't save the converted project.");
            // The slicer drops a model it can't put on a plate without a word: never slice a project with parts missing.
            if (CountModels(step1) is var got && CountModels(input) is var had && got < had)
                throw new InvalidOperationException($"{SlicerProfiles.SlicerName} left out {had - got} of the project's {had} models while moving it onto " +
                                                    $"the U1's plates, so it wasn't sliced. Its log (00000.log) is in {work}.");
            status?.Report("Setting the U1 print settings and your filaments…");
            await Task.Run(() => ApplyPresets(step1, converted, original, machine, process, filaments, changes: changes, nozzles: nozzles), ct);
            if (!arrange) return;
            // Arranged with the settings in, so the slicer leaves room for the prime tower (arranged before them, it packs a
            // plate full and the tower lands on a model).
            status?.Report($"Re-arranging the plates for {SlicerProfiles.Pretty(machine)}'s bed…");
            var arranged = Path.Combine(work, "arranged.3mf");
            if (File.Exists(arranged)) File.Delete(arranged);
            await RunSlicerAsync("arranging the plates", work, ct, "--arrange", "1", "--export-3mf", "arranged.3mf", "--outputdir", work, converted);
            if (!File.Exists(arranged)) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't save the arranged project.");
            if (CountModels(arranged) < CountModels(converted))
                throw new InvalidOperationException($"{SlicerProfiles.SlicerName} couldn't fit every model on the plates.");
            File.Move(arranged, converted, overwrite: true);
        }
        // A model too big for the bed, or hanging off its plate, never stops it: the project goes into the Library with
        // what can be sliced, and the rest is put right in the slicer before it prints.
        string? problem = null;
        try { await PrepareAsync(arrange: false); }
        catch (InvalidOperationException ex)
        {
            Log.Warn($"Converting {Path.GetFileName(src.File)}: the slicer won't move it onto the plates, so it's kept as it's laid out", ex);
            problem = Reason(src.File, flatMachine, ex, work);
            status?.Report("Setting the U1 print settings and your filaments…");
            try { await KeepLayoutAsync(); }
            catch (InvalidOperationException e2) { Log.Warn($"Converting {Path.GetFileName(src.File)}: keeping its layout failed too", e2); throw ex; }
        }

        // The U1's settings on the project with every model where it is: the settings come from a small block the slicer does move.
        async Task KeepLayoutAsync()
        {
            var kept = input;
            // (Another printer's project has no settings left by now, only its bed size.)
            if (!src.IsU1)
            {
                var block = Path.Combine(work, "block.stl");
                await File.WriteAllTextAsync(block, BlockStl(20), ct);
                await RunSlicerAsync("reading the U1's settings", work, ct,
                    "--load-settings", machineFile, "--export-3mf", "block.3mf", "--outputdir", work, block);
                kept = Path.Combine(work, "kept.3mf");
                File.Copy(input, kept, overwrite: true);
                using var from = ZipFile.OpenRead(Path.Combine(work, "block.3mf"));
                var settings = ReadBytes(from, "Metadata/project_settings.config") ?? throw new InvalidOperationException($"{SlicerProfiles.SlicerName} saved no settings.");
                using var to = ZipFile.Open(kept, ZipArchiveMode.Update);
                to.GetEntry("Metadata/project_settings.config")?.Delete();
                using var w = to.CreateEntry("Metadata/project_settings.config").Open();
                w.Write(settings);
            }
            await Task.Run(() => ApplyPresets(kept, converted, original, machine, process, filaments, changes: changes, nozzles: nozzles), ct);
        }

        // 3. Slice every plate.
        var outDir = Path.Combine(work, "plates");
        Directory.CreateDirectory(outDir);
        // (Models that ran into each other may have gone on plates added for them.)
        int total;
        using (var zip = ZipFile.OpenRead(converted)) total = Math.Max(1, Math.Max(src.PlateNames.Count, PlateNames(zip).Count));
        status?.Report($"Slicing plate 1 of {total} with {SlicerProfiles.SlicerName}…");
        var asLaidOut = Path.Combine(work, "as-laid-out.3mf");
        if (problem == null) try
        {
            using (var watch = new Timer(_ =>
                   {
                       // The slicer writes plate_N.gcode.tmp while slicing plate N.
                       var done = Directory.GetFiles(outDir, "plate_*.gcode").Length;
                       status?.Report(done >= total ? "Finishing…" : $"Slicing plate {done + 1} of {total} with {SlicerProfiles.SlicerName}…");
                   }, null, 2000, 2000))
            {
                // The prime tower where the designer left it can sit on top of a model once the objects are on the U1's
                // plates. The slicer's app moves it when you slice; its command line just stops ("found slicing result
                // conflict"). Move it to a free spot on that plate and slice again.
                var moves = new Dictionary<int, int>();
                var arranged = false;
                for (var attempt = 0; ; attempt++)
                {
                    try
                    {
                        await RunSlicerAsync("slicing", work, ct, "--slice", "0", "--load-settings", machineFile, "--outputdir", outDir, converted);
                        break;
                    }
                    // Laid out for a bigger bed (objects off or hanging over the U1's plate), or objects running into each other:
                    // let the slicer arrange each plate for the U1 once, as its app's Arrange does, and slice again.
                    catch (InvalidOperationException) when (!arranged && NeedsArrange(ReadLogTail(work)))
                    {
                        arranged = true;
                        Log.Info($"Converting {Path.GetFileName(src.File)}: the designer's layout doesn't fit {machine}'s bed, arranging the plates");
                        foreach (var f in Directory.GetFiles(outDir)) File.Delete(f);
                        File.Copy(converted, asLaidOut, overwrite: true);
                        await PrepareAsync(arrange: true);
                    }
                    catch (InvalidOperationException) when (attempt < 8 && TowerConflictPlate(work) is int plate
                                                            && (moves[plate] = moves.GetValueOrDefault(plate) + 1) <= 3
                                                            && MovePrimeTower(converted, plate, flatMachine, moves[plate]))
                    {
                        Log.Info($"Converting {Path.GetFileName(src.File)}: plate {plate}'s prime tower was on a model, moved it (try {moves[plate]})");
                        status?.Report($"Moving plate {plate}'s prime tower off the model and slicing again…");
                    }
                }
            }
        }
        catch (InvalidOperationException ex)
        {
            Log.Warn($"Converting {Path.GetFileName(src.File)}: not every plate sliced, trying them one by one", ex);
            problem = Reason(src.File, flatMachine, ex, work);
            // Arranging didn't help, and it may have put everything on one plate: back to the designer's plates.
            if (File.Exists(asLaidOut))
            {
                File.Copy(asLaidOut, converted, overwrite: true);
                foreach (var f in Directory.GetFiles(outDir)) File.Delete(f);
                using var zip = ZipFile.OpenRead(converted);
                total = Math.Max(1, Math.Max(src.PlateNames.Count, PlateNames(zip).Count));
            }
        }
        if (problem != null)
        {
            // The slicer stops at the first plate it can't slice: the others on their own.
            var stuck = new List<(int Plate, string Why)>();
            for (var n = 1; n <= total; n++)
            {
                if (File.Exists(Path.Combine(outDir, $"plate_{n}.gcode"))) continue;
                status?.Report($"Slicing plate {n} of {total} with {SlicerProfiles.SlicerName}…");
                try
                {
                    try { File.Delete(Path.Combine(work, "00000.log")); } catch { }   // its reasons are for this plate only
                    await RunSlicerAsync("slicing", work, ct, "--slice", n.ToString(), "--load-settings", machineFile, "--outputdir", outDir, converted);
                }
                catch (InvalidOperationException ex)
                {
                    Log.Info($"Converting {Path.GetFileName(src.File)}: plate {n} needs the slicer: {ex.Message}");
                    stuck.Add((n, Reason(src.File, flatMachine, ex, work)));
                    continue;
                }
                if (!File.Exists(Path.Combine(outDir, $"plate_{n}.gcode"))) stuck.Add((n, problem));
            }
            problem = stuck.Count == 0 ? null
                : total == 1 ? stuck[0].Why
                : string.Join(" ", stuck.GroupBy(x => x.Why).Select(g => $"Plate{(g.Count() == 1 ? "" : "s")} {string.Join(", ", g.Select(x => x.Plate))} of {total}: {g.Key}"));
        }
        var gcodes = Directory.GetFiles(outDir, "plate_*.gcode")
            .OrderBy(f => int.Parse(Regex.Match(Path.GetFileName(f), @"plate_(\d+)").Groups[1].Value)).ToList();
        if (gcodes.Count == 0)
            problem ??= $"{SlicerProfiles.SlicerName} sliced no plates." +
                (SlicerReason(work) is { } why ? $" It said: \"{why}\"." : " The plates may be empty.");
        // Never hand over a file that would print onto a cold bed or with a cold nozzle.
        foreach (var g in gcodes.ToList())
            if (TemperatureProblem(GcodeSettings(g)) is { } cold)
            {
                Log.Warn($"Converting {Path.GetFileName(src.File)}: {Path.GetFileName(g)} refused: {cold}");
                throw new InvalidOperationException(cold);
            }

        // The pictures: the printer's screen and the Gallery read them from the file.
        status?.Report("Adding the plate pictures…");
        var sizes = ThumbnailSizes(SlicerProfiles.Flatten("machine", machine));
        await Task.Run(() =>
        {
            using var zip = ZipFile.OpenRead(converted);
            foreach (var g in gcodes)
            {
                var n = Regex.Match(Path.GetFileName(g), @"plate_(\d+)").Groups[1].Value;
                if (ReadBytes(zip, $"Metadata/plate_{n}.png") is { } png) AddThumbnails(g, png, sizes);
            }
        }, ct);

        List<string> names;
        using (var z = ZipFile.OpenRead(converted)) names = PlateNames(z);
        var plateNames = gcodes.Select(g => int.Parse(Regex.Match(Path.GetFileName(g), @"plate_(\d+)").Groups[1].Value))
                               .Select(i => i - 1 < names.Count ? names[i - 1] : $"Plate {i}").ToList();
        Log.Info($"Converted {Path.GetFileName(src.File)} ({src.PrinterModel}) for {machine}: {gcodes.Count} plates, process {process}, " +
                 $"filaments {string.Join(", ", filaments.Select(SlicerProfiles.Pretty))}" + (problem != null ? $". To fix in the slicer: {problem}" : ""));
        return new ConvertResult(converted, gcodes, plateNames, problem);
    }

    /// <summary>What's wrong, in a few words: a model bigger than the bed, one off its plate, or what the slicer said.</summary>
    static string Reason(string file, JsonObject machine, Exception ex, string work) =>
        TooBigMessage(file, machine) is { } big && (ex is not OffPlateException o || big.Contains(o.Model, StringComparison.OrdinalIgnoreCase)) ? big
        : ex is OffPlateException off ? $"\"{off.Model}\" sticks out past the edge of its plate."
        : Plainly(SlicerReason(work)) ?? ex.Message.Split(" Its log (")[0];

    /// <summary>The slicer's reason in plain words, where it has a common one.</summary>
    internal static string? Plainly(string? said) =>
        said == null ? null
        : said.Contains("Nothing to be sliced", StringComparison.OrdinalIgnoreCase) || said.Contains("no object is fully inside", StringComparison.OrdinalIgnoreCase)
            ? "nothing on it is fully on the plate."
        : said.Contains("conflict", StringComparison.OrdinalIgnoreCase) ? "its models are too close together, or on the prime tower."
        : $"{SlicerName} said: \"{said}\".";

    /// <summary>A model hangs over the edge of its plate.</summary>
    sealed class OffPlateException(string message, string model) : InvalidOperationException(message)
    {
        public string Model => model;
    }

    /// <summary>A cube as an STL file's text.</summary>
    static string BlockStl(double s)
    {
        var sb = new StringBuilder("solid block\n");
        void Quad(params (double X, double Y, double Z)[] q)
        {
            foreach (var t in new[] { new[] { 0, 1, 2 }, [0, 2, 3] })
            {
                sb.Append("facet normal 0 0 0\nouter loop\n");
                foreach (var i in t) sb.Append(CultureInfo.InvariantCulture, $"vertex {q[i].X * s} {q[i].Y * s} {q[i].Z * s}\n");
                sb.Append("endloop\nendfacet\n");
            }
        }
        Quad((0, 0, 0), (0, 1, 0), (1, 1, 0), (1, 0, 0));
        Quad((0, 0, 1), (1, 0, 1), (1, 1, 1), (0, 1, 1));
        Quad((0, 0, 0), (1, 0, 0), (1, 0, 1), (0, 0, 1));
        Quad((1, 0, 0), (1, 1, 0), (1, 1, 1), (1, 0, 1));
        Quad((1, 1, 0), (0, 1, 0), (0, 1, 1), (1, 1, 1));
        Quad((0, 1, 0), (0, 0, 0), (0, 0, 1), (0, 1, 1));
        return sb.Append("endsolid block\n").ToString();
    }

    internal static async Task RunSlicerAsync(string step, string work, CancellationToken ct, params string[] args)
    {
        // The slicer's log (00000.log) goes into the work folder.
        using var proc = Slicers.Start(work, args);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromMinutes(30));
        try { await proc.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException)
        {
            try { proc.Kill(true); } catch { }
            throw ct.IsCancellationRequested ? new OperationCanceledException(ct) : new TimeoutException($"{SlicerProfiles.SlicerName} took over 30 minutes.");
        }
        if (proc.ExitCode != 0)
        {
            // Large negative codes are Windows crash codes (0xC0000005 access violation, 0xE06D7363 C++ exception…).
            // The commonest reason is in the project itself: an object hanging off its plate. The slicer's log names it.
            var off = ReadLogTail(work).Select(l => Regex.Match(l, @"plate (\d+): Found Object (.+?) partly inside")).LastOrDefault(m => m.Success);
            if (off != null)
                throw new OffPlateException($"On plate {off.Groups[1].Value}, \"{off.Groups[2].Value}\" sticks out past the edge of the plate in this " +
                    $"project, so it can't be sliced. Open the project in {SlicerProfiles.SlicerName}, move it fully onto the plate (or use Arrange), and save.", off.Groups[2].Value);
            var crashed = proc.ExitCode < -1000;
            var what = crashed ? $"{SlicerProfiles.SlicerName} crashed while {step} (0x{proc.ExitCode:X8})" : $"{SlicerProfiles.SlicerName} stopped while {step} (code {proc.ExitCode}{Reslicer.ExitHint(proc.ExitCode)})";
            var why = SlicerReason(work);
            Log.Warn($"{what}{(why != null ? $" ({why})" : "")}; log in {work}");
            throw new InvalidOperationException($"{what}." + (why != null ? $" {SlicerProfiles.SlicerName} said: \"{why}\"." : "") + $" Its log (00000.log) is in {work}.");
        }
    }

    // ---- step 0: every object inside the plate it belongs to ------------------------------------

    /// <summary>
    /// The slicer's command line puts objects on plates by where they are, on a grid of plates (the slicer's: as many columns as
    /// the square root of the plate count, rounded up; plates 1.2 bed widths apart, rows going towards -Y). Some
    /// converters lay the plates out differently, so an object sits correctly within its plate but in another
    /// plate's cell. The project's own list says which plate each object is on: move each one into that plate's cell,
    /// keeping its spot within the plate. Writes <paramref name="outFile"/> and returns how many objects moved (0: the
    /// layout was already right, nothing written).
    /// </summary>
    /// <summary>A printer's bed from its printable_area ("0.5x1, 270.5x1, 270.5x271, 0.5x271"): corner and size.</summary>
    internal static (double X, double Y, double W, double D)? Bed(JsonNode? printableArea)
    {
        var pts = Arr(printableArea).Select(p => p.Split('x')).Where(p => p.Length == 2)
            .Select(p => (Ok: double.TryParse(p[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                            & double.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var y), X: x, Y: y))
            .Where(p => p.Ok).ToList();
        if (pts.Count < 3) return null;
        var (minX, minY) = (pts.Min(p => p.X), pts.Min(p => p.Y));
        return (minX, minY, pts.Max(p => p.X) - minX, pts.Max(p => p.Y) - minY);
    }

    /// <summary>
    /// The copy the slicer opens: the objects and plates only. The designer's print settings are left out (the slicer's command
    /// line crashes on some while converting them to the U1: other printers' settings, Bambu's layout), so the slicer starts
    /// from your printer alone; the project's own values that matter are carried over from the original in step 2.
    /// Because the slicer then lays plates out for the U1's bed, every object is moved from its plate on the designer's bed to
    /// the same plate on yours, at the same spot (centred if the beds differ in size). Returns how many objects moved.
    /// </summary>
    static int FixPlateLayout(string file, string outFile, JsonObject machine)
    {
        using var zip = ZipFile.OpenRead(file);
        var settings = ReadText(zip, "Metadata/model_settings.config") ?? "";
        var model = ReadText(zip, "3D/3dmodel.model") ?? throw new InvalidDataException("The project has no 3D model in it.");
        var cfg = ReadJson(zip, "Metadata/project_settings.config");
        // A project already made for a U1 (Snapmaker Orca, Meshory, MakerWorld's U1 files) keeps its settings: the slicer
        // has nothing to convert in them, and they carry the plate type and the four toolheads' lists. Only other
        // printers' settings are left out.
        var keepSettings = cfg != null && S(cfg["printer_model"]).Contains("Snapmaker U1", StringComparison.OrdinalIgnoreCase);

        // Their bed (as the designer saved it; else assume it's the same as yours) and yours. Plates sit 1.2 beds apart.
        var to = Bed(machine["printable_area"]) ?? (0, 0, 270, 270);
        var from = (cfg != null ? Bed(cfg["printable_area"]) : null) ?? to;
        var (sx, sy) = (from.W * 1.2, from.D * 1.2);
        var (tx, ty) = (to.W * 1.2, to.D * 1.2);

        // Which plate each object is on (model_settings), in plate order.
        var plates = Regex.Matches(settings, @"<plate>(.*?)</plate>", RegexOptions.Singleline).Select(m => m.Value).ToList();
        var cols = (int)Math.Ceiling(Math.Sqrt(Math.Max(1, plates.Count)));
        var plateOf = new Dictionary<string, int>();
        for (var i = 0; i < plates.Count; i++)
            foreach (Match m in Regex.Matches(plates[i], @"key=""object_id"" value=""(\d+)"""))
                plateOf.TryAdd(m.Groups[1].Value, i);

        // Build items: <item objectid="23" transform="m00 … m22 tx ty tz" …/>. Where each goes first, then write it: its
        // plate, and its spot on that plate (from the plate's corner on your grid).
        var items = Regex.Matches(model, @"<item\b[^>]*>").ToList();
        var ids = items.Select(it => Regex.Match(it.Value, @"objectid=""(\d+)""").Groups[1].Value).ToList();
        var place = new (double X, double Y, int Plate, int Col, int Row, double LX, double LY)?[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var tm = Regex.Match(items[i].Value, @"transform=""([^""]+)""");
            if (!tm.Success) continue;
            var v = tm.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (v.Length != 12 || !double.TryParse(v[9], NumberStyles.Float, CultureInfo.InvariantCulture, out var x)
                               || !double.TryParse(v[10], NumberStyles.Float, CultureInfo.InvariantCulture, out var y)) continue;
            // The cell it's in now (a plate plus half the gap around it, so a part hanging a little off its own plate
            // still counts as on it); its spot within that plate; then the same spot on its plate in your grid.
            var (gx, gy) = ((sx - from.W) / 2, (sy - from.D) / 2);
            var (col, row) = ((int)Math.Floor((x - from.X + gx) / sx), (int)Math.Floor((from.Y + from.D + gy - y) / sy));
            var plate = plateOf.TryGetValue(ids[i], out var p) ? p : plates.Count <= 1 ? 0 : -1;
            var (lx, ly) = (x - from.X - col * sx, y - from.Y + row * sy);
            place[i] = (x, y, plate, col, row, lx + (to.W - from.W) / 2, ly + (to.D - from.D) / 2);
        }

        // A plate laid out for a bigger bed can hang off yours. Fix each such plate on its own (the slicer's Arrange, the last
        // resort, redoes every plate): slide its models together back onto your plate when the group fits; else lay them
        // out in rows, and what doesn't fit goes on a new plate after the others.
        var extraPlates = new List<(int From, List<int> Items)>();
        // Models that run into each other on a plate (overlapping, or under a millimetre apart) can't be sliced either: that
        // plate is laid out afresh too.
        if (plates.Count > 0 && place.All(pl => pl == null || pl.Value.Plate >= 0))
        {
            List<(double X0, double Y0, double X1, double Y1)?> boxes;
            try { boxes = SplitToFit.ItemBoxes(zip); }
            catch (Exception e) { Log.Warn($"Converting {Path.GetFileName(file)}: couldn't read the model sizes", e); boxes = new(); }
            const double inset = 2;
            var (slid, packed, apart) = (0, 0, 0);
            // A footprint on its plate, from the plate's corner.
            (double X0, double Y0, double X1, double Y1) Local(int i)
            {
                var (b, pl) = (boxes[i]!.Value, place[i]!.Value);
                return (b.X0 - pl.X + pl.LX + to.X, b.Y0 - pl.Y + pl.LY + to.Y, b.X1 - pl.X + pl.LX + to.X, b.Y1 - pl.Y + pl.LY + to.Y);
            }
            // Only models seen once can move to another plate (the plate lists objects, not each copy).
            var once = ids.GroupBy(x => x).Where(g => g.Count() == 1).Select(g => g.Key).ToHashSet();
            foreach (var group in Enumerable.Range(0, items.Count).Where(i => place[i] != null).GroupBy(i => place[i]!.Value.Plate))
            {
                var on = group.Where(i => i < boxes.Count && boxes[i] != null).ToList();
                if (on.Count == 0) continue;
                double x0 = on.Min(i => Local(i).X0), x1 = on.Max(i => Local(i).X1), y0 = on.Min(i => Local(i).Y0), y1 = on.Max(i => Local(i).Y1);
                var touching = false;
                if (on.Count > 1)
                    try { touching = SplitToFit.Touching(zip, on.Select(i => (i, Local(i).X0 - boxes[i]!.Value.X0, Local(i).Y0 - boxes[i]!.Value.Y0)).ToList(), boxes); }
                    catch (Exception e) { Log.Warn($"Converting {Path.GetFileName(file)}: couldn't check plate {group.Key + 1} for models running into each other", e); }
                if (touching) apart++;
                else if (x0 >= to.X && x1 <= to.X + to.W && y0 >= to.Y && y1 <= to.Y + to.D) continue;   // already on
                else if (x1 - x0 <= to.W - 2 * inset && y1 - y0 <= to.D - 2 * inset)
                {
                    // Up to 5 mm in from the edge where there's room (a brim needs it).
                    double Fit(double lo, double hi, double min, double max)
                    {
                        var e = Math.Min(5, Math.Max(inset, (max - min - (hi - lo)) / 2));
                        return lo < min + e ? min + e - lo : hi > max - e ? max - e - hi : 0;
                    }
                    var (dx, dy) = (Fit(x0, x1, to.X, to.X + to.W), Fit(y0, y1, to.Y, to.Y + to.D));
                    slid++;
                    foreach (var i in group) place[i] = place[i]!.Value with { LX = place[i]!.Value.LX + dx, LY = place[i]!.Value.LY + dy };
                    continue;
                }
                // Rows: as many as fit here, the rest on new plates. A model bigger than the bed stays put (for Arrange).
                var left = on.Where(i => { var b = Local(i); return b.X1 - b.X0 <= to.W - 2 && b.Y1 - b.Y0 <= to.D - 2; }).ToList();
                var target = -1;   // -1: this plate; then the new ones
                while (left.Count > 0)
                {
                    var sizes = left.Select(i => (I: i, W: Local(i).X1 - Local(i).X0, D: Local(i).Y1 - Local(i).Y0)).ToList();
                    var spots = PackRows(sizes, to.W, to.D, partial: true)!;
                    if (spots.Count == 0) break;
                    List<int>? newPlate = null;
                    if (target >= 0)
                    {
                        spots = spots.Where(s => once.Contains(ids[s.I])).ToList();
                        if (spots.Count == 0) break;
                        newPlate = new List<int>();
                        extraPlates.Add((group.Key, newPlate));
                    }
                    foreach (var (i, px, py) in spots)
                    {
                        var b = Local(i);
                        place[i] = place[i]!.Value with { LX = place[i]!.Value.LX + (to.X + px - b.X0), LY = place[i]!.Value.LY + (to.Y + py - b.Y0) };
                        if (newPlate != null) { newPlate.Add(i); place[i] = place[i]!.Value with { Plate = plates.Count + extraPlates.Count - 1 }; }
                    }
                    left = left.Except(spots.Select(s => s.I)).ToList();
                    target++;
                }
                packed++;
            }
            if (slid + packed > 0)
                Log.Info($"Converting {Path.GetFileName(file)}: {slid} plate(s) slid back onto your bed, {packed} laid out afresh " +
                         $"({apart} because models ran into each other), {extraPlates.Count} plate(s) added");
        }

        // The new plates in the project's list: their models taken off the plate they came from.
        if (extraPlates.Count > 0)
        {
            var blocks = Regex.Matches(settings, @"<plate>.*?</plate>", RegexOptions.Singleline).Select(m => m.Value).ToList();
            var edited = blocks.ToList();
            var added = new StringBuilder();
            foreach (var (fromPlate, list) in extraPlates)
            {
                var instances = new StringBuilder();
                foreach (var i in list)
                {
                    var inst = Regex.Match(edited[fromPlate], $@"[ \t]*<model_instance>\s*<metadata key=""object_id"" value=""{ids[i]}""/>.*?</model_instance>\r?\n?", RegexOptions.Singleline);
                    if (!inst.Success) continue;
                    edited[fromPlate] = edited[fromPlate].Replace(inst.Value, "");
                    instances.Append(inst.Value.TrimEnd() + "\n");
                }
                var name = Regex.Match(blocks[fromPlate], @"key=""plater_name"" value=""([^""]*)""").Groups[1].Value;
                var no = plates.Count + added.ToString().Split("<plate>").Length;
                added.Append($"  <plate>\n    <metadata key=\"plater_id\" value=\"{no}\"/>\n    <metadata key=\"plater_name\" value=\"{(name.Length > 0 ? name + " 2" : "")}\"/>\n" +
                             $"    <metadata key=\"locked\" value=\"false\"/>\n{instances}  </plate>\n");
            }
            for (var b = 0; b < blocks.Count; b++) settings = settings.Replace(blocks[b], edited[b]);
            var end = settings.LastIndexOf("</plate>", StringComparison.Ordinal) + "</plate>".Length;
            settings = settings.Insert(end, "\n" + added.ToString().TrimEnd('\n'));
        }

        // Positions on your grid of plates (as many columns as the square root of the plate count, rounded up).
        var finalCols = (int)Math.Ceiling(Math.Sqrt(Math.Max(1, plates.Count + extraPlates.Count)));
        var moved = 0;
        var k = 0;
        var newModel = Regex.Replace(model, @"<item\b[^>]*>", item =>
        {
            var at = place[k++];
            if (at is not { } a) return item.Value;
            var (c, r) = a.Plate >= 0 ? (a.Plate % finalCols, a.Plate / finalCols) : (a.Col, a.Row);
            var (nx, ny) = (to.X + c * tx + a.LX, to.Y - r * ty + a.LY);
            if (Math.Abs(nx - a.X) < 1e-6 && Math.Abs(ny - a.Y) < 1e-6) return item.Value;
            var tm = Regex.Match(item.Value, @"transform=""([^""]+)""");
            var v = tm.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            moved++;
            v[9] = nx.ToString("R", CultureInfo.InvariantCulture);
            v[10] = ny.ToString("R", CultureInfo.InvariantCulture);
            return item.Value.Replace(tm.Value, $"transform=\"{string.Join(' ', v)}\"");
        });
        // Objects sharing one mesh file (Meshory does this for repeated parts): the slicer's command line reads each file
        // once, so the second object comes out empty and is dropped. Give every object its own copy.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var copies = new List<(string From, string To)>();
        newModel = Regex.Replace(newModel, @"(<component\b[^>]*?\bp:path="")([^""]+)("")", m =>
        {
            var path = m.Groups[2].Value;
            if (seen.Add(path)) return m.Value;
            var to = $"/3D/Objects/fc_copy_{copies.Count + 1}_{Path.GetFileName(path)}";
            copies.Add((path, to));
            return m.Groups[1].Value + to + m.Groups[3].Value;
        });
        // Who made it: the slicer's command line keeps a project's plates only for files from Bambu Studio or OrcaSlicer; from
        // any other program (Snapmaker Orca, Anycubic Slicer Next…, all the same format) it loads the objects alone and
        // packs them onto as few plates as fit. The slicer's app writes itself as Bambu Studio when it saves, which is why
        // opening and saving a project there "fixes" it: do the same.
        var app = Regex.Match(newModel, @"<metadata name=""Application"">([^<]*)</metadata>");
        var rebadged = false;
        if (app.Success && !Regex.IsMatch(app.Groups[1].Value, @"^(BambuStudio|OrcaSlicer)", RegexOptions.IgnoreCase))
        {
            newModel = newModel.Replace(app.Value, @"<metadata name=""Application"">BambuStudio-02.08.01.55</metadata>");
            rebadged = true;
        }
        var rels = ReadText(zip, "3D/_rels/3dmodel.model.rels");
        if (copies.Count > 0 && rels != null)
            rels = rels.Replace("</Relationships>", string.Concat(copies.Select((c, i) =>
                $" <Relationship Target=\"{c.To}\" Id=\"rel-fc-{i + 1}\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/>\n")) + "</Relationships>");

        // A copy with the objects moved and without the designer's settings (everything else unchanged).
        if (File.Exists(outFile)) File.Delete(outFile);
        using var dst = ZipFile.Open(outFile, ZipArchiveMode.Create);
        // In their place, only your bed: with no settings at all the slicer takes the project for one from its default 200 mm
        // bed and moves everything again.
        if (!keepSettings)
            using (var s = dst.CreateEntry("Metadata/project_settings.config", CompressionLevel.Optimal).Open())
                s.Write(Encoding.UTF8.GetBytes(new JsonObject
                {
                    ["printable_area"] = machine["printable_area"]?.DeepClone(),
                    ["curr_bed_type"] = YourBed,
                }.ToJsonString()));
        foreach (var e in zip.Entries)
        {
            if (e.FullName == "Metadata/project_settings.config" && !keepSettings) continue;
            var o = dst.CreateEntry(e.FullName, CompressionLevel.Optimal);
            using var w2 = o.Open();
            if (e.FullName == "3D/3dmodel.model") w2.Write(Encoding.UTF8.GetBytes(newModel));
            else if (e.FullName == "3D/_rels/3dmodel.model.rels" && rels != null) w2.Write(Encoding.UTF8.GetBytes(rels));
            else if (e.FullName == "Metadata/model_settings.config" && extraPlates.Count > 0) w2.Write(Encoding.UTF8.GetBytes(settings));
            else { using var r = e.Open(); r.CopyTo(w2); }
        }
        foreach (var (copyFrom, copyTo) in copies)
        {
            if (zip.GetEntry(copyFrom.TrimStart('/')) is not { } srcEntry) continue;
            using var w3 = dst.CreateEntry(copyTo.TrimStart('/'), CompressionLevel.Optimal).Open();
            using var r3 = srcEntry.Open();
            r3.CopyTo(w3);
        }
        if (copies.Count > 0 || rebadged)
            Log.Info($"Converting {Path.GetFileName(file)}: {copies.Count} shared mesh(es) copied{(rebadged ? ", marked as Bambu Studio format" : "")}");
        return moved;
    }

    /// <summary>
    /// "Sign board (412 × 180 × 6 mm) is too big for…": the models bigger than the printer's build area,
    /// or null when everything fits (or the sizes couldn't be read).
    /// </summary>
    internal static string? TooBigMessage(string file, JsonObject machine)
    {
        List<TooBigPart> big;
        try { big = SplitToFit.Find(file, machine); }
        catch (Exception e) { Log.Warn($"Couldn't check the model sizes in {Path.GetFileName(file)}", e); return null; }
        if (big.Count == 0) return null;
        var bed = SplitToFit.BedOf(machine);
        var names = string.Join(", ", big.Take(3).Select(p => $"{p.Name} ({p.Size})")) + (big.Count > 3 ? $" and {big.Count - 3} more" : "");
        return (big.Count == 1 ? $"{names} is" : $"{names} are") + $" too big for the U1's {bed[0]:0} × {bed[1]:0} × {bed[2]:0} mm build area. " +
               $"Cut or shrink it in {SlicerName}.";
    }

    static string SlicerName => SlicerProfiles.SlicerName;

    /// <summary>
    /// Footprints laid out in rows on a bed (tallest first, 6 mm apart, 5 mm in from the edge for a brim, 1 mm when a model
    /// needs the room): each one's corner, or null when they don't all fit. Tries widest-first rows too.
    /// </summary>
    public static List<(int I, double X, double Y)>? PackRows(List<(int I, double W, double D)> sizes, double bedW, double bedD, bool partial = false)
    {
        const double gap = 6;
        var edge = sizes.All(s => s.W <= bedW - 10 && s.D <= bedD - 10) ? 5.0 : 1.0;
        // Partial: as many as fit (biggest first), skipping the rest.
        if (partial)
        {
            var placed = new List<(int, double, double)>();
            double px = edge, py = edge, pRow = 0;
            foreach (var (i, w, d) in sizes.OrderByDescending(s => s.W * s.D))
            {
                var (cx, cy, cRow) = (px, py, pRow);
                if (cx + w > bedW - edge && cx > edge) { cy += cRow + gap; cx = edge; cRow = 0; }
                if (cx + w > bedW - edge || cy + d > bedD - edge) continue;
                placed.Add((i, cx, cy));
                (px, py, pRow) = (cx + w + gap, cy, Math.Max(cRow, d));
            }
            return placed;
        }
        foreach (var order in new[] { sizes.OrderByDescending(s => s.D).ToList(), sizes.OrderByDescending(s => s.W).ToList() })
        {
            var spots = new List<(int, double, double)>();
            double x = edge, y = edge, rowD = 0;
            var ok = true;
            foreach (var (i, w, d) in order)
            {
                if (x + w > bedW - edge && x > edge) { y += rowD + gap; x = edge; rowD = 0; }
                if (x + w > bedW - edge || y + d > bedD - edge) { ok = false; break; }
                spots.Add((i, x, y));
                x += w + gap;
                rowD = Math.Max(rowD, d);
            }
            if (ok) return spots;
        }
        return null;
    }

    /// <summary>The slicer stopped because the layout doesn't suit the bed: nothing fully inside it, an object hanging over its
    /// edge, or toolpaths of objects running into each other (not the prime tower: that one is moved instead).</summary>
    public static bool NeedsArrange(IEnumerable<string> log)
    {
        var lines = log.ToList();
        if (lines.Any(l => l.Contains("conflicts found between WipeTower", StringComparison.OrdinalIgnoreCase))) return false;
        return lines.Any(l => Regex.IsMatch(l, @"Nothing to be sliced|no object is fully inside|partly inside|found slicing result conflict|path conflict",
                                            RegexOptions.IgnoreCase));
    }

    // ---- the prime tower -------------------------------------------------------------------------

    /// <summary>The plate (1-based) the slicer refused because its prime tower runs into a model or off the bed, from its log; else null.</summary>
    internal static int? TowerConflictPlate(string work)
    {
        var tail = ReadLogTail(work);
        // With thin layers the tower grows after the slicer has given it its place.
        if (tail.Any(l => l.Contains("wipe tower footprint", StringComparison.OrdinalIgnoreCase) && l.Contains("leaves printable", StringComparison.OrdinalIgnoreCase)))
            return tail.Select(l => Regex.Match(l, @"error for partplate (\d+)")).LastOrDefault(x => x.Success) is { } off ? int.Parse(off.Groups[1].Value) : 1;
        if (!tail.Any(l => l.Contains("conflicts found between WipeTower", StringComparison.OrdinalIgnoreCase))) return null;
        var m = tail.Select(l => Regex.Match(l, @"plate (\d+): found slicing result conflict")).LastOrDefault(x => x.Success);
        return m != null ? int.Parse(m.Groups[1].Value) : null;
    }

    /// <summary>
    /// Puts plate <paramref name="plate"/>'s prime tower on the free spot nearest where it was: clear of every object's
    /// footprint on that plate (with room around it) and inside the bed. Each further <paramref name="attempt"/>
    /// allows for a deeper tower. False when there's no free spot.
    /// </summary>
    internal static bool MovePrimeTower(string project, int plate, JsonObject machine, int attempt)
    {
        var bed = Bed(machine["printable_area"]) ?? (0, 0, 270, 270);
        JsonObject cfg;
        List<(double X0, double Y0, double X1, double Y1)> boxes;
        using (var zip = ZipFile.OpenRead(project))
        {
            cfg = ReadJson(zip, "Metadata/project_settings.config") ?? new JsonObject();
            boxes = PlateFootprints(zip, plate - 1, bed);
        }
        if (boxes.Count == 0) return false;
        double Num(string key, double fallback) =>
            double.TryParse(S(cfg[key]), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : fallback;
        var brim = Num("prime_tower_brim_width", 3);
        var w = Num("prime_tower_width", 35) + 2 * brim;
        var d = Math.Max(w, 40 + 20 * attempt) + 2 * brim;   // its depth depends on how much it purges: allow more each time
        if (S(cfg["wipe_tower_wall_type"]) == "rib") w = Math.Max(w, d);   // one with ribs comes out about square
        const double gap = 6, edge = 1;
        var xs = Arr(cfg["wipe_tower_x"]);
        var ys = Arr(cfg["wipe_tower_y"]);
        double At(List<string> list, double fallback) =>
            plate - 1 < list.Count && double.TryParse(list[plate - 1], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) ? v : fallback;
        var (ox, oy) = (At(xs, bed.W / 2), At(ys, bed.D / 2));

        // Every spot on a 5 mm grid that fits; the nearest to the old one wins.
        (double X, double Y)? best = null;
        var bestDist = double.MaxValue;
        for (var x = bed.X + edge + brim; x + w - brim <= bed.X + bed.W - edge; x += 5)
            for (var y = bed.Y + edge + brim; y + d - brim <= bed.Y + bed.D - edge; y += 5)
            {
                var (x0, y0, x1, y1) = (x - brim - gap, y - brim - gap, x - brim + w + gap, y - brim + d + gap);
                if (boxes.Any(b => b.X0 < x1 && b.X1 > x0 && b.Y0 < y1 && b.Y1 > y0)) continue;
                var dist = (x - ox) * (x - ox) + (y - oy) * (y - oy);
                if (dist < bestDist) (best, bestDist) = ((x, y), dist);
            }
        if (best is not { } spot) return false;

        // One entry per plate.
        var count = Math.Max(plate, Math.Max(xs.Count, ys.Count));
        JsonArray Set(List<string> list, double value, double fallback) => new(Enumerable.Range(0, count).Select(i =>
            (JsonNode?)JsonValue.Create(i == plate - 1 ? value.ToString("0.###", CultureInfo.InvariantCulture)
                : i < list.Count ? list[i] : fallback.ToString("0.###", CultureInfo.InvariantCulture))).ToArray());
        cfg["wipe_tower_x"] = Set(xs, spot.X, ox);
        cfg["wipe_tower_y"] = Set(ys, spot.Y, oy);
        ReplaceEntry(project, "Metadata/project_settings.config",
            Encoding.UTF8.GetBytes(cfg.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true })));
        return true;
    }

    /// <summary>Rewrites one file inside a .3mf.</summary>
    internal static void ReplaceEntry(string zipFile, string name, byte[] content)
    {
        using var zip = ZipFile.Open(zipFile, ZipArchiveMode.Update);
        zip.GetEntry(name)?.Delete();
        using var s = zip.CreateEntry(name, CompressionLevel.Optimal).Open();
        s.Write(content);
    }

    /// <summary>
    /// Where the objects on one plate (0-based) stand, in that plate's own coordinates: each object's bounding box seen
    /// from above (its meshes' corners through every transform on the way).
    /// </summary>
    static List<(double X0, double Y0, double X1, double Y1)> PlateFootprints(ZipArchive zip, int plate, (double X, double Y, double W, double D) bed) =>
        PlateObjects(zip, plate, bed).Select(o => (o.X0, o.Y0, o.X1, o.Y1)).ToList();

    /// <summary>A plate's lower left corner on the slicer's field of plates (0-based, as many columns as the square root).</summary>
    internal static (double X, double Y) PlateCorner(int plate, int plates, (double X, double Y, double W, double D) bed)
    {
        var cols = (int)Math.Ceiling(Math.Sqrt(Math.Max(1, plates)));
        return (bed.X + (plate % cols) * bed.W * 1.2, bed.Y - (plate / cols) * bed.D * 1.2);
    }

    /// <summary><see cref="PlateFootprints"/> with each object's id.</summary>
    internal static List<(string Id, double X0, double Y0, double X1, double Y1)> PlateObjects(ZipArchive zip, int plate, (double X, double Y, double W, double D) bed)
    {
        var result = new List<(string, double, double, double, double)>();
        var settings = ReadText(zip, "Metadata/model_settings.config") ?? "";
        var plates = Regex.Matches(settings, @"<plate>(.*?)</plate>", RegexOptions.Singleline).Select(m => m.Value).ToList();
        if (plate >= Math.Max(1, plates.Count)) return result;
        var ids = plates.Count == 0 ? null
            : Regex.Matches(plates[plate], @"key=""object_id"" value=""(\d+)""").Select(m => m.Groups[1].Value).ToHashSet();
        var (cx, cy) = PlateCorner(plate, plates.Count, bed);

        var main = ReadText(zip, "3D/3dmodel.model") ?? "";
        var files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { ["/3D/3dmodel.model"] = main };
        string FileText(string path) => files.TryGetValue(path, out var t) ? t : files[path] = ReadText(zip, path.TrimStart('/')) ?? "";

        // Corners of an object's meshes (in its own coordinates), following components into other files.
        List<double[]> Corners(string file, string id, int depth)
        {
            var text = FileText(file);
            var obj = Regex.Match(text, $@"<object\b[^>]*\bid=""{id}""[^>]*>(.*?)</object>", RegexOptions.Singleline);
            var pts = new List<double[]>();
            if (!obj.Success || depth > 4) return pts;
            if (Regex.Match(obj.Groups[1].Value, @"<vertices>(.*?)</vertices>", RegexOptions.Singleline) is { Success: true } verts)
            {
                double x0 = double.MaxValue, y0 = double.MaxValue, z0 = double.MaxValue, x1 = double.MinValue, y1 = double.MinValue, z1 = double.MinValue;
                foreach (Match v in Regex.Matches(verts.Groups[1].Value, @"x=""([^""]+)""\s+y=""([^""]+)""\s+z=""([^""]+)"""))
                {
                    var (x, y, z) = (P(v.Groups[1].Value), P(v.Groups[2].Value), P(v.Groups[3].Value));
                    (x0, y0, z0, x1, y1, z1) = (Math.Min(x0, x), Math.Min(y0, y), Math.Min(z0, z), Math.Max(x1, x), Math.Max(y1, y), Math.Max(z1, z));
                }
                if (x0 <= x1)
                    foreach (var x in new[] { x0, x1 }) foreach (var y in new[] { y0, y1 }) foreach (var z in new[] { z0, z1 }) pts.Add(new[] { x, y, z });
            }
            foreach (Match c in Regex.Matches(obj.Groups[1].Value, @"<component\b[^>]*>"))
            {
                var cid = Regex.Match(c.Value, @"objectid=""(\d+)""").Groups[1].Value;
                var path = Regex.Match(c.Value, @"p:path=""([^""]+)""") is { Success: true } pm ? pm.Groups[1].Value : file;
                var t = Regex.Match(c.Value, @"transform=""([^""]+)""");
                pts.AddRange(Corners(path, cid, depth + 1).Select(p => t.Success ? Apply(t.Groups[1].Value, p) : p));
            }
            return pts;
        }

        foreach (Match item in Regex.Matches(main, @"<item\b[^>]*>"))
        {
            var id = Regex.Match(item.Value, @"objectid=""(\d+)""").Groups[1].Value;
            if (ids != null && !ids.Contains(id)) continue;
            var t = Regex.Match(item.Value, @"transform=""([^""]+)""");
            var pts = Corners("/3D/3dmodel.model", id, 0).Select(p => t.Success ? Apply(t.Groups[1].Value, p) : p).ToList();
            if (pts.Count == 0) continue;
            result.Add((id, pts.Min(p => p[0]) - cx + bed.X, pts.Min(p => p[1]) - cy + bed.Y, pts.Max(p => p[0]) - cx + bed.X, pts.Max(p => p[1]) - cy + bed.Y));
        }
        return result;

        static double P(string s) => double.Parse(s, NumberStyles.Float, CultureInfo.InvariantCulture);
        // 3MF transform: "m00 m01 m02 m10 m11 m12 m20 m21 m22 tx ty tz" (row vectors: p' = p·M + t).
        static double[] Apply(string transform, double[] p)
        {
            var m = transform.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(P).ToArray();
            if (m.Length != 12) return p;
            return new[]
            {
                p[0] * m[0] + p[1] * m[3] + p[2] * m[6] + m[9],
                p[0] * m[1] + p[1] * m[4] + p[2] * m[7] + m[10],
                p[0] * m[2] + p[1] * m[5] + p[2] * m[8] + m[11],
            };
        }
    }

    /// <summary>The slicer's own words for why it stopped: the last error-like line of its log in <paramref name="work"/>
    /// ("Nothing to be sliced", "found slicing result conflict", an exception…), without the code-location prefix. Null when
    /// the log has none.</summary>
    public static string? SlicerReason(string work) => SlicerReason(ReadLogTail(work));

    public static string? SlicerReason(IEnumerable<string> lines)
    {
        var line = lines.Select(l => l.Trim()).LastOrDefault(l =>
            Regex.IsMatch(l, @"error|fail|exception|conflict|nothing to be sliced|can ?not|invalid|empty", RegexOptions.IgnoreCase)
            && !Regex.IsMatch(l, @"~PrintObject|update_slice_result_valid_state|can not find system preset file|error_(code|message)\s*=\s*0", RegexOptions.IgnoreCase));
        if (line == null) return null;
        // "Slic3r::CLI::run:3456, found slicing or export error for partplate 1" → "found slicing or export error for partplate 1"
        line = Regex.Replace(line, @"^(\[[^\]]*\]\s*)*([\w:~]+::[\w~]+(:\d+)?,?\s*)", "").Trim();
        return line.Length == 0 ? null : line.Length > 200 ? line[..200] + "…" : line;
    }

    /// <summary>The last lines of the slicer's log in the work folder (it can be tens of MB).</summary>
    static List<string> ReadLogTail(string work)
    {
        try
        {
            var log = Path.Combine(work, "00000.log");
            if (!File.Exists(log)) return new();
            using var fs = new FileStream(log, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            fs.Seek(Math.Max(0, fs.Length - 256 * 1024), SeekOrigin.Begin);
            using var r = new StreamReader(fs);
            return r.ReadToEnd().Split('\n').ToList();
        }
        catch { return new(); }
    }

    // ---- step 2: the U1 process and your filaments into the project ------------------------------

    /// <summary>Settings that name or describe a preset rather than set something.</summary>
    static readonly HashSet<string> Identity = new(StringComparer.Ordinal)
    {
        "name", "from", "inherits", "setting_id", "instantiation", "version", "type", "description", "is_custom_defined",
        "compatible_printers", "compatible_printers_condition", "compatible_prints", "compatible_prints_condition",
        "filament_settings_id", "print_settings_id", "printer_settings_id", "filament_colour", "default_filament_colour",
    };

    /// <summary>The designer's changes that suit any printer (the rest, like speeds and line widths, belong to the printer).</summary>
    static readonly string[] Portable =
    {
        "enable_support", "support_", "tree_support_", "raft_", "brim_", "skirt_", "draft_shield", "sparse_infill_density",
        "sparse_infill_pattern", "infill_direction", "wall_loops", "top_shell_layers", "bottom_shell_layers", "top_shell_thickness",
        "bottom_shell_thickness", "top_surface_pattern", "bottom_surface_pattern", "ironing", "fuzzy_skin", "seam_position",
        "only_one_wall_", "detect_thin_wall", "print_sequence", "spiral_mode", "independent_support_layer_height",
        "wall_sequence", "infill_combination", "minimum_sparse_infill_area", "solid_infill_filament", "wall_filament", "sparse_infill_filament",
    };

    /// <summary>Filament settings kept once per nozzle-type row (filament_self_index says which filament a row is), as a
    /// U1 project made in the slicer has them; every other filament setting is once per filament.</summary>
    static readonly HashSet<string> PerVariant = new(StringComparer.Ordinal)
    {
        "activate_air_filtration", "activate_air_filtration_during_print", "activate_air_filtration_on_completion", "adaptive_pressure_advance",
        "adaptive_pressure_advance_bridges", "adaptive_pressure_advance_model", "adaptive_pressure_advance_overhangs", "additional_cooling_fan_speed",
        "complete_print_exhaust_fan_speed", "during_print_exhaust_fan_speed", "enable_pressure_advance", "fan_max_speed", "fan_min_speed",
        "filament_adaptive_volumetric_speed", "filament_bridge_speed", "filament_cooling_before_tower", "filament_deretraction_speed",
        "filament_enable_overhang_speed", "filament_extruder_variant", "filament_flow_ratio", "filament_flush_temp", "filament_flush_volumetric_speed",
        "filament_ironing_flow", "filament_ironing_inset", "filament_ironing_spacing", "filament_ironing_speed", "filament_long_retractions_when_cut",
        "filament_max_volumetric_speed", "filament_minimal_purge_on_wipe_tower", "filament_multitool_ramming", "filament_multitool_ramming_flow",
        "filament_multitool_ramming_volume", "filament_overhang_1_4_speed", "filament_overhang_2_4_speed", "filament_overhang_3_4_speed",
        "filament_overhang_4_4_speed", "filament_overhang_totally_speed", "filament_pre_cooling_temperature", "filament_pre_cooling_temperature_nc",
        "filament_preheat_temperature_delta", "filament_ramming_travel_time", "filament_ramming_travel_time_nc", "filament_ramming_volumetric_speed",
        "filament_ramming_volumetric_speed_nc", "filament_retract_after_wipe", "filament_retract_before_wipe", "filament_retract_length_nc",
        "filament_retract_length_toolchange", "filament_retract_lift_above", "filament_retract_lift_below", "filament_retract_lift_enforce",
        "filament_retract_restart_extra", "filament_retract_restart_extra_toolchange", "filament_retract_when_changing_layer",
        "filament_retraction_distances_when_cut", "filament_retraction_length", "filament_retraction_minimum_travel", "filament_retraction_speed",
        "filament_scarf_gap", "filament_scarf_height", "filament_scarf_length", "filament_scarf_seam_type", "filament_wipe", "filament_wipe_distance",
        "filament_z_hop", "filament_z_hop_types", "long_retractions_when_ec", "nozzle_temperature", "nozzle_temperature_initial_layer",
        "nozzle_temperature_range_high", "nozzle_temperature_range_low", "override_process_overhang_speed", "pressure_advance",
        "retraction_distances_when_ec", "volumetric_speed_coefficients",
    };

    /// <summary>Per-filament settings a U1 project keeps that filament presets don't carry (fans, tower, colours…).</summary>
    static readonly string[] PerFilamentOther =
    {
        "additional_fan_full_speed_layer", "chamber_minimal_temperature", "close_additional_fan_first_x_layers", "cooling_perimeter_transition_distance",
        "cooling_slowdown_logic", "filament_change_extrusion_role_gcode", "filament_change_length_nc", "filament_colour_type",
        "filament_extruder_compatibility", "filament_flush_temp_fast", "filament_ids", "filament_is_mixed", "filament_metal_stickiness",
        "filament_mixed_components", "filament_mixed_gradient", "filament_mixed_gradient_curve", "filament_mixed_gradient_per_part",
        "filament_mixed_gradient_range", "filament_mixed_sublayer_ratios", "filament_tower_interface_pre_extrusion_dist",
        "filament_tower_interface_pre_extrusion_length", "filament_tower_interface_print_temp", "filament_tower_interface_purge_volume",
        "filament_tower_ironing_area", "first_x_layer_fan_speed", "initial_layer_fan_speed", "internal_bridge_fan_speed", "ironing_fan_speed",
        "pre_start_fan_time", "slow_down_recovery_layers", "filament_prime_volume", "filament_prime_volume_nc",
    };

    /// <summary>Each build plate and the filament setting with its bed temperature (0 or none: not for that plate).</summary>
    static readonly Dictionary<string, string> PlateTemp = new(StringComparer.OrdinalIgnoreCase)
    {
        ["Textured PEI Plate"] = "textured_plate_temp", ["High Temp Plate"] = "hot_plate_temp", ["Engineering Plate"] = "eng_plate_temp",
        ["Textured Cool Plate"] = "textured_cool_plate_temp", ["Supertack Plate"] = "supertack_plate_temp", ["Cool Plate"] = "cool_plate_temp",
    };

    /// <summary>The bed type when nothing else was picked in the slicer.</summary>
    public const string YourBed = "Textured PEI Plate";

    /// <summary>
    /// The bed type to slice with: the one <paramref name="picked"/> in a project of yours, else the one selected in the
    /// slicer for this printer, else Textured PEI. Never a designer's. Another one only when a filament has no temperature
    /// for it: the slicer refuses that ("Cool Plate does not support filament 1").
    /// </summary>
    public static string BedType(string picked, string machine, IReadOnlyList<JsonObject> filaments)
    {
        bool AllCanUse(string plate) => PlateTemp.TryGetValue(plate, out var key) &&
            filaments.All(f => double.TryParse(S(f[key]), NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && t > 0);
        return new[] { picked, Slicers.BedFor(machine) ?? "", YourBed }.Concat(PlateTemp.Keys).FirstOrDefault(AllCanUse) ?? YourBed;
    }

    /// <summary>A plate's own bed type, in a project's model_settings.config.</summary>
    static readonly Regex PlateBed = new(@"[ \t]*<metadata key=""bed_type"" value=""[^""]*""\s*/>\r?\n?", RegexOptions.Compiled);

    /// <summary>
    /// A project converted before 0.1.0-alpha.55 has its designer's bed type: this puts yours in (in the copy that's about to
    /// open in the slicer; saving there keeps it). See <see cref="ProjectStore.HasDesignersBed"/>.
    /// </summary>
    public static void UseYourBed(string file)
    {
        const string settings = "Metadata/project_settings.config", plates = "Metadata/model_settings.config";
        JsonObject? cfg;
        string? model;
        using (var zip = ZipFile.OpenRead(file)) (cfg, model) = (ReadJson(zip, settings), ReadText(zip, plates));
        if (cfg == null) return;
        var n = Arr(cfg["filament_settings_id"]).Count;
        var filaments = Enumerable.Range(0, n).Select(i => new JsonObject(PlateTemp.Values.Select(k =>
            KeyValuePair.Create(k, (JsonNode?)JsonValue.Create(Arr(cfg[k]) is var t && i < t.Count ? t[i] : "0"))))).ToList();
        var bed = BedType("", S(cfg["printer_settings_id"]), filaments);
        var own = model != null && PlateBed.IsMatch(model);
        if (S(cfg["curr_bed_type"]) == bed && !own) return;
        cfg["curr_bed_type"] = bed;
        using var to = ZipFile.Open(file, ZipArchiveMode.Update);
        void Put(string name, string text)
        {
            to.GetEntry(name)!.Delete();
            using var w = to.CreateEntry(name, CompressionLevel.Optimal).Open();
            w.Write(Encoding.UTF8.GetBytes(text));
        }
        Put(settings, cfg.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        if (own) Put(plates, PlateBed.Replace(model!, ""));
    }

    /// <summary>
    /// A preset that sets a plate's temperature for later layers but not the first (or the other way round) inherits the
    /// slicer's base value, 0, for the other: the bed is then never heated for the first layer. Each missing one takes
    /// the plate's other temperature.
    /// </summary>
    public static void FillBedTemps(JsonObject filament)
    {
        foreach (var later in PlateTemp.Values)
        {
            var first = later + "_initial_layer";
            var a = Arr(filament[later]);
            var b = Arr(filament[first]);
            if (a.Count == 0 && b.Count == 0) continue;
            var count = Math.Max(a.Count, b.Count);
            string At(List<string> l, int i) => l.Count == 0 ? "0" : l[Math.Min(i, l.Count - 1)];
            bool Hot(string v) => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out var t) && t > 0;
            var na = new List<string>(); var nb = new List<string>();
            for (var i = 0; i < count; i++)
            {
                var (x, y) = (At(a, i), At(b, i));
                na.Add(Hot(x) ? x : Hot(y) ? y : x);
                nb.Add(Hot(y) ? y : Hot(x) ? x : y);
            }
            JsonNode? Like(JsonNode? shape, List<string> v) => shape is JsonValue ? JsonValue.Create(v[0]) : new JsonArray(v.Select(s => (JsonNode?)JsonValue.Create(s)).ToArray());
            filament[later] = Like(filament[later], na);
            filament[first] = Like(filament[first], nb);
        }
    }

    /// <summary>
    /// What's wrong with a sliced file's temperatures, read from the settings the slicer writes at its end; null when
    /// they're fine. Every filament must heat the bed on the plate in use (first and later layers) and the nozzle
    /// (at least 150 °C): a file that would print onto a cold bed or with a cold nozzle is never handed over.
    /// </summary>
    public static string? TemperatureProblem(IReadOnlyDictionary<string, string> settings)
    {
        string[] List(string key) => settings.TryGetValue(key, out var v) ? v.Split(',', StringSplitOptions.TrimEntries) : Array.Empty<string>();
        static double Num(string s) => double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var t) ? t : 0;
        // Written as "A";"B" (names may hold commas).
        var names = (settings.TryGetValue("filament_settings_id", out var ids) ? ids.Split("\";\"") : Array.Empty<string>())
                    .Select(s => SlicerProfiles.Pretty(s.Trim('"'))).ToArray();
        string Who(int i) => i < names.Length && names[i].Length > 0 ? names[i] : $"filament {i + 1}";
        // Only filaments the file prints: a colour it never uses may well have no temperature for this plate.
        var grams = List("filament used [g]");
        bool Used(int i) => grams.Length == 0 || i >= grams.Length || Num(grams[i]) > 0;
        var plate = settings.TryGetValue("curr_bed_type", out var p) ? p : "";
        if (PlateTemp.TryGetValue(plate, out var key))
            foreach (var k in new[] { key + "_initial_layer", key })
            {
                var temps = List(k);
                for (var i = 0; i < temps.Length; i++)
                    if (Used(i) && Num(temps[i]) <= 0)
                        return $"{Who(i)} has no bed temperature for the {plate}{(k.EndsWith("_initial_layer") ? " on the first layer" : "")}, so the bed wouldn't be heated. " +
                               $"Set one in its preset ({SlicerProfiles.SlicerName}'s filament settings), then convert again.";
            }
        foreach (var k in new[] { "nozzle_temperature_initial_layer", "nozzle_temperature" })
        {
            var temps = List(k);
            for (var i = 0; i < temps.Length; i++)
                if (Used(i) && Num(temps[i]) < 150)
                    return $"A nozzle temperature of {temps[i]} °C is set for {Who(i)}, which is too cold to print. Check its preset, then convert again.";
        }
        return null;
    }

    /// <summary>The settings block the slicer writes at the end of a G-code file ("; key = value").</summary>
    public static Dictionary<string, string> GcodeSettings(string gcode)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        using var fs = File.OpenRead(gcode);
        fs.Seek(Math.Max(0, fs.Length - 4_000_000), SeekOrigin.Begin);
        using var r = new StreamReader(fs);
        while (r.ReadLine() is { } line)
            if (line.StartsWith("; ", StringComparison.Ordinal) && line.IndexOf(" = ", StringComparison.Ordinal) is var eq and > 2)
                d[line[2..eq]] = line[(eq + 3)..];
        return d;
    }

    /// <summary>A list the project keeps made <paramref name="count"/> long: what it has, the last entry repeated after.</summary>
    static void Resize(JsonObject cfg, string key, int count)
    {
        if (cfg[key] is not JsonArray list || list.Count == count) return;
        var values = list.Select(x => x?.ToString() ?? "").ToList();
        if (values.Count == 0) values.Add("");
        cfg[key] = new JsonArray(Enumerable.Range(0, count).Select(i => (JsonNode?)JsonValue.Create(values[Math.Min(i, values.Count - 1)])).ToArray());
    }

    /// <summary>A value in the shape the project keeps it: a list as long as the project's, or a single value.</summary>
    static JsonNode? Shaped(JsonNode value, JsonNode have) => (value, have) switch
    {
        (JsonArray v, JsonArray h) when v.Count == h.Count => v.DeepClone(),
        (JsonArray v, JsonArray h) when v.Count > 0 => new JsonArray(Enumerable.Range(0, h.Count).Select(i => v[Math.Min(i, v.Count - 1)]?.DeepClone()).ToArray()),
        (JsonArray v, _) => v.Count > 0 ? v[0]?.DeepClone() : have.DeepClone(),
        (_, JsonArray h) => new JsonArray(Enumerable.Range(0, Math.Max(1, h.Count)).Select(_ => value.DeepClone()).ToArray()),
        _ => value.DeepClone(),
    };

    static bool Differs(JsonNode v, JsonNode have) => Shaped(v, have)?.ToJsonString() != have.ToJsonString();

    static bool IsPortable(string key) => Portable.Any(p => p.EndsWith('_') ? key.StartsWith(p, StringComparison.Ordinal) : key == p);

    /// <summary>The flattened printer preset with each known head's real nozzle (Job 13's per-head path).</summary>
    internal static JsonObject MachineFor(string machine, IReadOnlyList<Nozzle?>? nozzles)
    {
        var flat = SlicerProfiles.Flatten("machine", machine);
        NozzleSetup.Apply(flat, nozzles);
        return flat;
    }

    public static void ApplyPresets(string step1, string outFile, JsonObject original, string machine, string process, IReadOnlyList<string> filaments,
                                    bool doProcess = true, bool doFilaments = true, Func<string, bool>? onlyKeys = null,
                                    JsonObject? changes = null, bool keepBed = false, IReadOnlyList<Nozzle?>? nozzles = null)
    {
        using var src = ZipFile.OpenRead(step1);
        var cfg = ReadJson(src, "Metadata/project_settings.config") ?? throw new InvalidDataException("The project has no settings.");

        // Printer: your profile's own settings as they are (the file may carry lists for a printer with other heads).
        var machineFlat = MachineFor(machine, nozzles);
        foreach (var (k, v) in machineFlat)
            if (!Identity.Contains(k) && v != null && cfg[k] != null && !(v is JsonValue sv && sv.ToString().Length == 0)) cfg[k] = v.DeepClone();
        // A Bambu printer's own setting, left in by a designer's project. On any other printer the slicer stops with "Unknown
        // label object id!" at the first filament change when exclude_object is on too (GCode.cpp keeps no label list for it),
        // and saves no plates. This is why turning labels on once seemed to lose every object.
        if (cfg["support_object_skip_flush"] != null) cfg["support_object_skip_flush"] = "0";
        // The per-toolhead lists (extruder_type, nozzle_volume_type…) stay as the slicer wrote them in step 1: making
        // nozzle_volume_type one per head leaves the slicer's command line with "nothing to print" (found by bisecting).

        // Process: the U1 preset, then the designer's portable changes. Only settings the project has (presets also carry
        // old names), in the project's own shape: some are one value per nozzle type in the project but one in a preset.
        // (Not touched at all when only the filaments change: a project's process may be one of its own, not a preset.)
        if (doProcess)
        {
            var processFlat = SlicerProfiles.Flatten("process", process);
            foreach (var (k, v) in processFlat)
                if ((onlyKeys?.Invoke(k) ?? true) && !Identity.Contains(k) && v != null && cfg[k] is { } have && Differs(v, have)) cfg[k] = Shaped(v, have);
            // New slices carry per-object labels, so the U1 can skip a part if a print goes wrong. The toolpaths stay the same.
            if ((onlyKeys?.Invoke("exclude_object") ?? true) && cfg["exclude_object"] is null && processFlat["exclude_object"] is { } ex) cfg["exclude_object"] = ex.DeepClone();
            var changedByDesigner = Arr(original["different_settings_to_system"]).FirstOrDefault() ?? "";
            foreach (var k in changedByDesigner.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (IsPortable(k) && original[k] is { } v && cfg[k] is { } have) cfg[k] = Shaped(v, have);
            cfg["print_settings_id"] = process;
            // Changes asked for this slice only (supports, infill…), over the preset and the designer's.
            ClaudeSlicer.ApplyChanges(cfg, changes, knownNames: true);
        }

        // Filaments: one preset per colour; per-filament settings are lists with one entry (or one per nozzle type) each.
        // As many as the designer's project has colours (the slicer saw none of them: the settings were taken out first).
        var n = Math.Max(1, filaments.Count);
        var flats = Enumerable.Range(0, n).Select(i => SlicerProfiles.Flatten("filament", filaments[Math.Min(i, filaments.Count - 1)])).ToList();
        foreach (var f in flats) FillBedTemps(f);
        // Each filament has a row per nozzle type it supports ("Direct Drive Standard", "… High Flow"): per-row settings
        // (temperatures, retraction, pressure advance…) have one value per row, filament_self_index says whose row it is.
        var rows = flats.Select(f => Math.Max(1, Arr(f["filament_extruder_variant"]).Count)).ToList();
        foreach (var key in flats.SelectMany(f => f.Select(kv => kv.Key)).Distinct().Where(k => doFilaments && (onlyKeys?.Invoke(k) ?? true) && !Identity.Contains(k)))
        {
            var parts = flats.Select(f => f[key] switch { JsonArray a => a.Select(x => x?.DeepClone()).ToList(), null => null, var v => new List<JsonNode?> { v.DeepClone() } }).ToList();
            if (parts.Any(p => p == null || p.Count == 0)) continue;
            if (cfg[key] is not JsonArray && !(cfg[key] is JsonValue && n == 1)) continue;   // not a setting the project keeps
            if (PerVariant.Contains(key))
                // One value per row: the preset's own per-row values, or its one value for each row.
                cfg[key] = new JsonArray(parts.SelectMany((p, i) => p!.Count == rows[i] ? p! : Enumerable.Repeat(p![0], rows[i]).Select(x => x?.DeepClone()).ToList()).ToArray());
            else if (cfg[key] is JsonArray)
                // One value per filament, whatever length the project had (some converters write a single entry for a
                // many-colour project, and the slicer then can't place colours 2 and up).
                cfg[key] = new JsonArray(parts.Select(p => p![0]).ToArray());
            else cfg[key] = parts[0]![0];
        }
        cfg["filament_self_index"] = new JsonArray(rows.SelectMany((r, i) => Enumerable.Repeat((JsonNode?)JsonValue.Create((i + 1).ToString()), r)
                                                                    .Select(x => x?.DeepClone())).ToArray());
        // The project's own per-filament lists (which head, nozzle, volume): one entry per filament too.
        foreach (var key in new[] { "filament_map", "filament_nozzle_map", "filament_volume_map" })
            if (cfg[key] is JsonArray list && list.Count != n)
            {
                var fill = key == "filament_map" ? "1" : "0";
                cfg[key] = new JsonArray(Enumerable.Range(0, n).Select(i => (JsonNode?)JsonValue.Create(i < list.Count ? list[i]?.ToString() ?? fill : fill)).ToArray());
            }
        cfg["filament_settings_id"] = new JsonArray(Enumerable.Range(0, n).Select(i => (JsonNode?)JsonValue.Create(filaments[Math.Min(i, filaments.Count - 1)])).ToArray());

        // The bed type: yours, not the designer's. A project of your own (keepBed) keeps the one picked in the slicer.
        cfg["curr_bed_type"] = BedType(keepBed ? S(original["curr_bed_type"]) : "", machine, flats);

        // The designer's colours, and every other per-colour / per-nozzle-type list at the right length (the presets
        // don't carry these; the slicer's defaults are for one filament).
        var colours = Arr(original["filament_colour"]);
        if (colours.Count == 0) colours = Arr(cfg["filament_colour"]);
        JsonArray ColourList() => new(Enumerable.Range(0, n).Select(i => (JsonNode?)JsonValue.Create(colours.Count == 0 ? "#FFFFFF" : colours[Math.Min(i, colours.Count - 1)])).ToArray());
        cfg["filament_colour"] = ColourList();
        if (cfg["filament_multi_colour"] is JsonArray) cfg["filament_multi_colour"] = ColourList();
        var totalRows = rows.Sum();
        foreach (var key in PerFilamentOther) Resize(cfg, key, n);
        foreach (var key in PerVariant) Resize(cfg, key, totalRows);
        // Flush volumes: per toolhead, a colour × colour table (0 on the diagonal). The designer's own table when it fits.
        var heads = Math.Max(1, Arr(cfg["nozzle_diameter"]).Count);
        var theirs = Arr(original["flush_volumes_matrix"]);
        var table = new List<string>(n * n);
        for (var a = 0; a < n; a++)
            for (var b = 0; b < n; b++)
                table.Add(a == b ? "0" : theirs.Count >= n * n && theirs.Count % (n * n) == 0 ? theirs[a * n + b] : "140");
        if (cfg["flush_volumes_matrix"] is JsonArray)
            cfg["flush_volumes_matrix"] = new JsonArray(Enumerable.Range(0, heads).SelectMany(_ => table).Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
        // The slicer counts the toolheads in the table by these lists: with one value for four heads, every project with
        // two or more colours stops with "Flush volumes matrix do not match to the correct size!".
        foreach (var key in new[] { "flush_multiplier", "flush_multiplier_fast" }) Resize(cfg, key, heads);

        // Which presets these came from, so the slicer shows them by name (process, filaments…, printer).
        var groups = new List<string> { SlicerProfiles.ParentOf("process", process) };
        groups.AddRange(Enumerable.Range(0, n).Select(i => SlicerProfiles.ParentOf("filament", filaments[Math.Min(i, filaments.Count - 1)])));
        groups.Add(SlicerProfiles.ParentOf("machine", machine));
        cfg["inherits_group"] = new JsonArray(groups.Select(g => (JsonNode?)JsonValue.Create(g)).ToArray());
        cfg["different_settings_to_system"] = new JsonArray(groups.Select(_ => (JsonNode?)JsonValue.Create("")).ToArray());

        // A copy of the project with the new settings (everything else as the slicer saved it).
        if (File.Exists(outFile)) File.Delete(outFile);
        using var dst = ZipFile.Open(outFile, ZipArchiveMode.Create);
        foreach (var e in src.Entries)
        {
            var o = dst.CreateEntry(e.FullName, CompressionLevel.Optimal);
            using var w = o.Open();
            if (e.FullName == "Metadata/project_settings.config")
            {
                var bytes = Encoding.UTF8.GetBytes(cfg.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
                w.Write(bytes);
            }
            else if (e.FullName == "Metadata/model_settings.config" && !keepBed)
                w.Write(Encoding.UTF8.GetBytes(PlateBed.Replace(ReadText(src, e.FullName) ?? "", "")));   // nor a plate's own
            else
            {
                using var r = e.Open();
                r.CopyTo(w);
            }
        }
    }

    // ---- pictures --------------------------------------------------------------------------------

    /// <summary>The picture sizes the printer profile asks for ("48x48/PNG, 300x300/PNG").</summary>
    internal static List<(int W, int H)> ThumbnailSizes(JsonObject machine)
    {
        var sizes = new List<(int, int)>();
        foreach (Match m in Regex.Matches(S(machine["thumbnails"]) + "," + machine["thumbnails"]?.ToJsonString(), @"(\d+)x(\d+)"))
            if (int.TryParse(m.Groups[1].Value, out var w) && int.TryParse(m.Groups[2].Value, out var h) && !sizes.Contains((w, h))) sizes.Add((w, h));
        if (sizes.Count == 0) sizes.AddRange(new[] { (48, 48), (300, 300) });
        return sizes;
    }

    /// <summary>Writes the plate picture into the gcode's header, in each size, the way the slicer does.</summary>
    internal static void AddThumbnails(string gcode, byte[] png, List<(int W, int H)> sizes)
    {
        var block = new StringBuilder();
        foreach (var (w, h) in sizes)
        {
            var b64 = Convert.ToBase64String(Resize(png, w, h));
            block.Append("; THUMBNAIL_BLOCK_START\n").Append($"; thumbnail begin {w}x{h} {b64.Length}\n");
            for (var i = 0; i < b64.Length; i += 78) block.Append("; ").Append(b64, i, Math.Min(78, b64.Length - i)).Append('\n');
            block.Append("; thumbnail end\n; THUMBNAIL_BLOCK_END\n\n");
        }
        var tmp = gcode + ".part";
        using (var r = new StreamReader(gcode))
        using (var wr = new StreamWriter(tmp, false, new UTF8Encoding(false)) { NewLine = "\n" })
        {
            string? line;
            var placed = false;
            while ((line = r.ReadLine()) != null)
            {
                wr.WriteLine(line);
                if (!placed && line.StartsWith("; HEADER_BLOCK_END")) { wr.WriteLine(); wr.Write(block.ToString()); placed = true; }
            }
        }
        File.Move(tmp, gcode, true);
    }

    static byte[] Resize(byte[] png, int w, int h)
    {
        var src = new BitmapImage();
        src.BeginInit();
        src.CacheOption = BitmapCacheOption.OnLoad;
        src.StreamSource = new MemoryStream(png);
        src.EndInit();
        var scale = Math.Min((double)w / src.PixelWidth, (double)h / src.PixelHeight);
        var scaled = new TransformedBitmap(src, new System.Windows.Media.ScaleTransform(scale, scale));
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(scaled));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }

    // ---- helpers -----------------------------------------------------------------------------

    /// <summary>Work folders older than two days are cleared out.</summary>
    static void CleanupOld()
    {
        if (!Directory.Exists(WorkRoot)) return;
        foreach (var d in Directory.EnumerateDirectories(WorkRoot))
            try { if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-2)) Directory.Delete(d, true); } catch { }
    }

    static JsonObject? SafeFlat(string type, string name) { try { return SlicerProfiles.Flatten(type, name); } catch { return null; } }

    internal static string? ReadText(ZipArchive zip, string name)
    {
        var e = zip.GetEntry(name);
        if (e == null) return null;
        using var r = new StreamReader(e.Open());
        return r.ReadToEnd();
    }

    internal static byte[]? ReadBytes(ZipArchive zip, string name)
    {
        var e = zip.GetEntry(name);
        if (e == null) return null;
        using var s = e.Open();
        using var ms = new MemoryStream();
        s.CopyTo(ms);
        return ms.ToArray();
    }

    internal static JsonObject? ReadJson(ZipArchive zip, string name) =>
        ReadText(zip, name) is { } t ? JsonNode.Parse(t) as JsonObject : null;

    internal static string S(JsonNode? n) => n switch { JsonArray a => a.Count > 0 ? a[0]?.ToString() ?? "" : "", null => "", _ => n.ToString() };

    internal static List<string> Arr(JsonNode? n) => n switch
    {
        JsonArray a => a.Select(x => x?.ToString() ?? "").ToList(),
        null => new(),
        _ => new() { n.ToString() },
    };

    /// <summary>"#00000000" (transparent) and "#RRGGBBAA" → "#RRGGBB".</summary>
    static string NormColour(string c) => c.Length == 9 && c.StartsWith('#') ? c[..7].ToUpperInvariant() : c.ToUpperInvariant();
}
