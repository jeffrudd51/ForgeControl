using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>What <see cref="ClaudeSlicer.SliceAsync"/> made: one gcode per plate, the project, and what it used.</summary>
public sealed record ClaudeSlice(string Project, List<(int Plate, string Gcode, double Minutes, double Grams)> Plates,
                                 string Machine, string Process, List<(int Head, string Preset)> Filaments, List<string> Changed);

/// <summary>
/// Slicing for Claude (ForgeControl's MCP tools <c>slicer_presets</c> and <c>slice_model</c>): a model or project is
/// laid out and sliced in the background by our slicer's command line, with the printer's own printer preset, a
/// process preset and a filament preset per toolhead, the way the Tools generators slice. Nothing is sent to a printer:
/// the gcode is printed afterwards with <c>print_file</c>, which does the usual checks.
/// </summary>
public static class ClaudeSlicer
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string Root => Path.Combine(AppSettings.LocalFolder, "claude-slices");

    /// <summary>Model files the slicer can load.</summary>
    public static readonly string[] Models = { ".stl", ".3mf", ".obj", ".step", ".stp", ".amf" };

    // ---- the presets --------------------------------------------------------------------------------

    /// <summary>The presets there are, and for each printer its printer preset and the filament preset for each loaded spool.</summary>
    public static string PresetsText(IEnumerable<PrinterViewModel> printers)
    {
        SlicerProfiles.Reload();
        var lines = new List<string> { "Printers (printer preset, then the filament preset for each loaded spool):" };
        foreach (var p in printers)
        {
            var machine = SlicerProfiles.MachineFor(p);
            var heads = Enumerable.Range(0, p.Tools.Count > 0 ? p.Tools.Count : 4).Select(h =>
            {
                var l = FilamentCheck.LoadedFor(p, h);
                return $"T{h} {l.Text}" + (FilamentPicks.PresetFor(l) is { } f ? $" → \"{f}\"" : l.Empty ? "" : " → no preset of that material");
            });
            lines.Add($"- {p.Name}: {(machine != null ? $"\"{machine}\"" : $"no printer preset sends to {p.Host}, so it can't be sliced for")}; {string.Join(", ", heads)}");
        }
        lines.Add("");
        lines.Add("Process presets: " + string.Join(" | ", ProjectConverter.Processes()));
        lines.Add("");
        lines.Add("Filament presets: " + string.Join(" | ", ProjectConverter.Filaments()));
        return string.Join("\n", lines);
    }

    // ---- changes for this slice only ------------------------------------------------------------------

    /// <summary>
    /// Puts <paramref name="changes"/> (setting → value) into the process, for this slice only. Only settings the
    /// process has can be changed (a guard against a misspelt name), unless <paramref name="knownNames"/>: then a setting
    /// the preset leaves at the slicer's default is added. A per-toolhead list gets the value for every toolhead.
    /// Returns "setting: old → new" lines.
    /// </summary>
    public static List<string> ApplyChanges(JsonObject process, JsonObject? changes, bool knownNames = false)
    {
        var done = new List<string>();
        if (changes == null) return done;
        foreach (var (key, value) in changes)
        {
            if (key is "name" or "inherits" or "from" or "compatible_printers" or "compatible_printers_condition")
                throw new InvalidOperationException($"\"{key}\" can't be changed here.");
            if (!process.ContainsKey(key) && !knownNames)
                throw new InvalidOperationException($"The process preset has no setting \"{key}\". Use the slicer's own setting names (layer_height, sparse_infill_density, enable_support, wall_loops…).");
            var text = value switch
            {
                JsonValue v when v.TryGetValue<bool>(out var b) => b ? "1" : "0",
                JsonValue v when v.TryGetValue<double>(out var d) => d.ToString(Inv),
                JsonValue v => v.ToString(),
                _ => throw new InvalidOperationException($"\"{key}\" needs a single value."),
            };
            var old = process[key] is JsonArray a ? (a.Count > 0 ? a[0]?.ToString() : "") : process[key]?.ToString();
            process[key] = process[key] is JsonArray arr && arr.Count > 0
                ? new JsonArray(arr.Select(_ => (JsonNode?)JsonValue.Create(text)).ToArray())
                : JsonValue.Create(text);
            done.Add($"{key}: {old} → {text}");
        }
        return done;
    }

    // ---- slicing --------------------------------------------------------------------------------------

    /// <summary>
    /// Lays out and slices <paramref name="model"/> for <paramref name="printer"/>. Filament i (1-based in the model)
    /// prints from toolhead heads[i-1]; with no presets given, each toolhead's loaded spool picks its preset.
    /// </summary>
    public static async Task<ClaudeSlice> SliceAsync(PrinterViewModel printer, string model, string process,
                                                     IReadOnlyList<string>? filamentPresets, IReadOnlyList<int>? heads,
                                                     JsonObject? changes, CancellationToken ct = default, bool supportsForMade = true,
                                                     bool knownNames = false)
    {
        if (SlicerProfiles.Exe is null) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't set up on this PC.");
        if (!File.Exists(model)) throw new InvalidOperationException($"There's no file at {model}.");
        if (!Models.Contains(Path.GetExtension(model).ToLowerInvariant()))
            throw new InvalidOperationException($"{SlicerProfiles.SlicerName} loads {string.Join(", ", Models)} files.");
        SlicerProfiles.Reload();
        var machineName = SlicerProfiles.MachineFor(printer)
            ?? throw new InvalidOperationException($"No printer preset sends to {printer.Name} ({printer.Host}): set one's print host to {printer.Host} in {SlicerProfiles.SlicerName}.");

        // Which toolheads, and the preset for each: as asked, else from the spool loaded there (read here, on the UI thread).
        var headCount = printer.Tools.Count > 0 ? printer.Tools.Count : 4;
        var count = Math.Max(1, Math.Max(filamentPresets?.Count ?? 0, heads?.Count ?? 0));
        var hs = Enumerable.Range(0, count).Select(i => heads != null && i < heads.Count ? heads[i] : i).ToList();
        if (hs.Any(h => h < 0 || h >= headCount)) throw new InvalidOperationException($"{printer.Name} has toolheads T0–T{headCount - 1}.");
        if (hs.Distinct().Count() != hs.Count) throw new InvalidOperationException("Each filament needs its own toolhead.");
        var nozzles = NozzleSetup.Of(printer);
        for (var i = 0; i < count; i++)
        {
            var slicedNozzle = NozzleSetup.At(nozzles, i);
            var headNozzle = NozzleSetup.At(nozzles, hs[i]);
            if (!NozzleSetup.CanMove(slicedNozzle, headNozzle))
                throw new InvalidOperationException($"T{hs[i]} on {printer.Name} has a {headNozzle!.Name} nozzle, but filament {i + 1} would be sliced for T{i}'s {slicedNozzle!.Name} nozzle. Pick a toolhead with the same nozzle.");
        }
        var presets = new List<string>();
        for (var i = 0; i < count; i++)
        {
            if (filamentPresets != null && i < filamentPresets.Count && filamentPresets[i].Trim().Length > 0) { presets.Add(filamentPresets[i].Trim()); continue; }
            var loaded = FilamentCheck.LoadedFor(printer, hs[i]);
            presets.Add(FilamentPicks.PresetFor(loaded)
                        ?? throw new InvalidOperationException($"T{hs[i]} on {printer.Name} holds {(loaded.Empty ? "nothing" : loaded.Text)}: name the filament preset to slice with."));
        }

        Directory.CreateDirectory(Root);
        Cleanup();
        var safe = ProjectStore.SafeName(Path.GetFileNameWithoutExtension(model)) is { Length: > 0 } s ? s : "Model";
        var work = Path.Combine(Root, $"{DateTime.Now:yyyyMMdd-HHmmss}-{safe}");
        Directory.CreateDirectory(work);

        // The settings files (reading the built-in presets the first time can take a moment: off the UI thread).
        var (machine, changed, machineFile, processFile, filFiles) = await Task.Run(() =>
        {
            var m = SlicerProfiles.Flatten("machine", machineName);
            NozzleSetup.Apply(m, nozzles);
            var p = SlicerProfiles.Flatten("process", process);
            p["compatible_printers"] = new JsonArray(JsonValue.Create(machineName));   // used with your printer preset
            p["compatible_printers_condition"] = "";
            // A model Claude made (a sculpt or a picture's model) has overhangs: tree supports, unless it's a project
            // Jeff made himself, which comes with its own settings.
            // (supportsForMade false: someone's own model, sliced with the process as it is.)
            if (supportsForMade && !model.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)) Generators.ModelProcess(p);
            var c = ApplyChanges(p, changes, knownNames);
            var mf = Path.Combine(work, "machine.json");
            var pf = Path.Combine(work, "process.json");
            var flats = presets.Select(f => SlicerProfiles.Flatten("filament", f)).ToList();
            // A plate every filament has a temperature for (the slicer's own default is Cool Plate, which PETG refuses).
            m["curr_bed_type"] = ProjectConverter.BedType("", m["default_bed_type"]?.ToString() ?? "", flats);
            File.WriteAllText(mf, m.ToJsonString());
            File.WriteAllText(pf, p.ToJsonString());
            var ff = flats.Select((f, i) =>
            {
                var path = Path.Combine(work, $"filament_{i + 1}.json");
                File.WriteAllText(path, f.ToJsonString());
                return path;
            }).ToList();
            return (m, c, mf, pf, ff);
        }, ct);

        // 1. Laid out as a project on the U1's plate (what open_in_slicer opens). A project keeps its own layout.
        var project = Path.Combine(work, safe + ".3mf");
        var isProject = model.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase);
        var args = new List<string> { "--load-settings", $"{machineFile};{processFile}", "--load-filaments", string.Join(";", filFiles) };
        if (!isProject) args.AddRange(new[] { "--arrange", "1" });
        args.AddRange(new[] { "--export-3mf", Path.GetFileName(project), "--outputdir", work, model });
        await Run("laying it out", work, ct, args.ToArray());
        if (!File.Exists(project)) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't lay it out. Its log is in {work}.");

        // 2. Sliced, every plate. A prime tower left on the model is moved, as when converting.
        var outDir = Path.Combine(work, "out");
        Directory.CreateDirectory(outDir);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                await Run("slicing", work, ct, "--slice", "0", "--load-settings", machineFile, "--outputdir", outDir, project);
                break;
            }
            catch (InvalidOperationException) when (attempt <= 3 && ProjectConverter.TowerConflictPlate(work) is int plate
                                                    && ProjectConverter.MovePrimeTower(project, plate, machine, attempt)) { }
        }
        var sliced = Directory.EnumerateFiles(outDir, "*.gcode").OrderBy(f => PlateOf(f)).ToList();
        if (sliced.Count == 0) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} sliced nothing. Its log is in {work}.");

        // 3. The printer's screen picture, and filament i moved to the toolhead asked for.
        var plates = new List<(int, string, double, double)>();
        var perm = GcodeRemap.Permutation(hs.Select((h, i) => (i, h)).ToDictionary(x => x.i, x => x.h), Math.Max(4, headCount));
        foreach (var g in sliced)
        {
            var n = PlateOf(g);
            try
            {
                using var zip = ZipFile.OpenRead(project);
                if (ProjectConverter.ReadBytes(zip, $"Metadata/plate_{n}.png") is { } png) ProjectConverter.AddThumbnails(g, png, ProjectConverter.ThumbnailSizes(machine));
            }
            catch (Exception e) { Log.Warn("Claude slice: no picture for the printer's screen", e); }
            var final = Path.Combine(work, sliced.Count > 1 ? $"{safe} plate {n}.gcode" : $"{safe}.gcode");
            if (perm != null) await Task.Run(() => GcodeRemap.Apply(g, final, perm, padShortLists: true), ct);
            else File.Copy(g, final, true);
            var (minutes, grams) = Generators.Estimates(final);
            plates.Add((n, final, minutes, grams));
        }
        Log.Info($"Claude sliced {Path.GetFileName(model)} for {printer.Name}: {plates.Count} plate(s), process \"{process}\", " +
                 $"{string.Join(", ", presets.Select((f, i) => $"T{hs[i]} {f}"))}{(changed.Count > 0 ? $"; changed {string.Join(", ", changed)}" : "")}");
        return new ClaudeSlice(project, plates, machineName, process, presets.Select((f, i) => (hs[i], f)).ToList(), changed);
    }

    /// <summary>
    /// A sculpt's colour pieces as one object with a part per colour, each printed from its filament (slot n = filament
    /// n, the preset given for it), laid on the plate of <paramref name="printer"/>'s printer preset. Returns the project.
    /// </summary>
    public static Task<string> AssembleAsync(PrinterViewModel printer, string name, IReadOnlyList<(int Color, string Stl)> pieces,
                                             IReadOnlyList<string> filamentPresets, string folder, CancellationToken ct = default)
    {
        SlicerProfiles.Reload();
        var machineName = SlicerProfiles.MachineFor(printer)
            ?? throw new InvalidOperationException($"no printer preset sends to {printer.Name}");
        return AssembleAsync(machineName, name, pieces, filamentPresets, folder, ct, NozzleSetup.Of(printer));
    }

    /// <summary>A sculpt's parts as one object each, each object printed from the filament of each of its pieces.</summary>
    public static Task<string> AssembleAsync(PrinterViewModel printer, string name, IReadOnlyList<(int Object, int Color, string Stl)> pieces,
                                             IReadOnlyList<string> filamentPresets, string folder, CancellationToken ct = default)
    {
        SlicerProfiles.Reload();
        var machineName = SlicerProfiles.MachineFor(printer)
            ?? throw new InvalidOperationException($"no printer preset sends to {printer.Name}");
        return AssembleAsync(machineName, name, pieces, filamentPresets, folder, ct, NozzleSetup.Of(printer));
    }

    public static Task<string> AssembleAsync(string machineName, string name, IReadOnlyList<(int Color, string Stl)> pieces,
                                             IReadOnlyList<string> filamentPresets, string folder, CancellationToken ct = default,
                                             IReadOnlyList<Nozzle?>? nozzles = null)
        => AssembleAsync(machineName, name, pieces.Select(p => (1, p.Color, p.Stl)).ToList(), filamentPresets, folder, ct, nozzles);

    /// <summary>
    /// The assemble list: object n is <c>assemble_index</c> n, so all of a part's colours print as one piece. It stays a
    /// pure list, so it can be tested without the slicer.
    /// </summary>
    public static JsonArray AssembleList(IReadOnlyList<(int Object, int Color, string Stl)> pieces) =>
        new(pieces.Select(p => (JsonNode)new JsonObject
        {
            ["path"] = p.Stl,
            ["count"] = 1,
            ["filaments"] = new JsonArray(p.Color),
            ["assemble_index"] = new JsonArray(Math.Max(1, p.Object)),
        }).ToArray());

    public static async Task<string> AssembleAsync(string machineName, string name, IReadOnlyList<(int Object, int Color, string Stl)> pieces,
                                                   IReadOnlyList<string> filamentPresets, string folder, CancellationToken ct = default,
                                                   IReadOnlyList<Nozzle?>? nozzles = null)
    {
        var (safe, work) = await PrepareAsync(machineName, name, filamentPresets, null, folder, ct, nozzles);
        await Task.Run(() =>
        {
            // One plate, one object per part (assemble_index n), in place as sculpted.
            var objects = AssembleList(pieces);
            var list = new JsonObject { ["plates"] = new JsonArray(new JsonObject { ["plate_name"] = "", ["need_arrange"] = true, ["objects"] = objects }) };
            File.WriteAllText(Path.Combine(work, "assemble.json"), list.ToJsonString());
        }, ct);
        var project = Path.Combine(folder, safe + ".3mf");
        if (File.Exists(project)) File.Delete(project);
        await Run("putting the colours together", work, ct,
            "--load-settings", Path.Combine(work, "machine.json"),
            "--load-filaments", string.Join(";", Enumerable.Range(1, filamentPresets.Count).Select(i => Path.Combine(work, $"filament_{i}.json"))),
            "--load-assemble-list", Path.Combine(work, "assemble.json"),
            "--export-3mf", Path.GetFileName(project), "--outputdir", folder);
        if (!File.Exists(project)) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't make the project (its log is in {work})");
        return project;
    }

    /// <summary>
    /// Colour parts on their own plates, one plate per colour, so each plate prints with one filament: the kits' way.
    /// Every part is its own object, printed from the filament of its colour. Returns the project.
    /// </summary>
    public static async Task<string> ColourPlatesAsync(PrinterViewModel printer, string name, IReadOnlyList<(int Colour, IReadOnlyList<string> Stls)> plates,
                                                       IReadOnlyList<string> filamentPresets, IReadOnlyList<string> colours, string folder, CancellationToken ct = default)
    {
        SlicerProfiles.Reload();
        var machineName = SlicerProfiles.MachineFor(printer)
            ?? throw new InvalidOperationException($"no printer preset sends to {printer.Name}");
        return await ColourPlatesAsync(machineName, name, plates, filamentPresets, colours, folder, ct, NozzleSetup.Of(printer));
    }

    /// <summary>Colour parts on their own plates for a printer preset named directly (as <see cref="PaintedProjectAsync"/> has).</summary>
    public static async Task<string> ColourPlatesAsync(string machineName, string name, IReadOnlyList<(int Colour, IReadOnlyList<string> Stls)> plates,
                                                       IReadOnlyList<string> filamentPresets, IReadOnlyList<string> colours, string folder, CancellationToken ct = default,
                                                       IReadOnlyList<Nozzle?>? nozzles = null)
    {
        var (safe, work) = await PrepareAsync(machineName, name, filamentPresets, colours, folder, ct, nozzles);
        await Task.Run(() =>
        {
            var list = new JsonObject
            {
                ["plates"] = new JsonArray(plates.Select((plate, n) => (JsonNode)new JsonObject
                {
                    ["plate_name"] = $"colour {plate.Colour}",
                    ["need_arrange"] = true,
                    ["objects"] = new JsonArray(plate.Stls.Select((stl, i) => (JsonNode)new JsonObject
                    {
                        ["path"] = stl,
                        ["count"] = 1,
                        ["filaments"] = new JsonArray(plate.Colour),
                        ["assemble_index"] = new JsonArray(i + n * 1000 + 1),
                    }).ToArray()),
                }).ToArray()),
            };
            File.WriteAllText(Path.Combine(work, "assemble.json"), list.ToJsonString());
        }, ct);
        var project = Path.Combine(folder, safe + ".3mf");
        if (File.Exists(project)) File.Delete(project);
        await Run("putting the colour plates together", work, ct,
            "--load-settings", Path.Combine(work, "machine.json"),
            "--load-filaments", string.Join(";", Enumerable.Range(1, filamentPresets.Count).Select(i => Path.Combine(work, $"filament_{i}.json"))),
            "--load-assemble-list", Path.Combine(work, "assemble.json"),
            "--export-3mf", Path.GetFileName(project), "--outputdir", folder);
        if (!File.Exists(project)) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't make the project (its log is in {work})");
        return project;
    }

    /// <summary>
    /// A model already painted with filaments (a 3MF from <see cref="PictureColors.Write3mf"/>) as a project for
    /// <paramref name="printer"/>'s printer preset, filament n shown in <paramref name="colors"/>[n-1].
    /// </summary>
    public static Task<string> PaintedProjectAsync(PrinterViewModel printer, string name, string painted3mf, IReadOnlyList<string> filamentPresets,
                                                   IReadOnlyList<string> colors, string folder, CancellationToken ct = default)
    {
        SlicerProfiles.Reload();
        var machineName = SlicerProfiles.MachineFor(printer)
            ?? throw new InvalidOperationException($"no printer preset sends to {printer.Name}");
        return PaintedProjectAsync(machineName, name, painted3mf, filamentPresets, colors, folder, ct, NozzleSetup.Of(printer));
    }

    public static async Task<string> PaintedProjectAsync(string machineName, string name, string painted3mf, IReadOnlyList<string> filamentPresets,
                                                         IReadOnlyList<string> colors, string folder, CancellationToken ct = default,
                                                         IReadOnlyList<Nozzle?>? nozzles = null)
    {
        var (safe, work) = await PrepareAsync(machineName, name, filamentPresets, colors, folder, ct, nozzles);
        var project = Path.Combine(folder, safe + ".3mf");
        if (Path.GetFullPath(project).Equals(Path.GetFullPath(painted3mf), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("the painted model and the project can't be the same file");
        if (File.Exists(project)) File.Delete(project);
        await Run("making the coloured project", work, ct,
            "--load-settings", Path.Combine(work, "machine.json"),
            "--load-filaments", string.Join(";", Enumerable.Range(1, filamentPresets.Count).Select(i => Path.Combine(work, $"filament_{i}.json"))),
            "--arrange", "1",
            "--export-3mf", Path.GetFileName(project), "--outputdir", folder,
            painted3mf);
        if (!File.Exists(project)) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't make the project (its log is in {work})");
        return project;
    }

    /// <summary>A fresh work folder with the printer and filament presets flattened for the command line.</summary>
    static async Task<(string Safe, string Work)> PrepareAsync(string machineName, string name, IReadOnlyList<string> filamentPresets,
                                                               IReadOnlyList<string>? colors, string folder, CancellationToken ct,
                                                               IReadOnlyList<Nozzle?>? nozzles = null)
    {
        if (SlicerProfiles.Exe is null) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't set up on this PC");
        var safe = ProjectStore.SafeName(name) is { Length: > 0 } s ? s : "Sculpt";
        var work = Path.Combine(folder, safe + " colours");
        if (Directory.Exists(work)) Directory.Delete(work, true);
        Directory.CreateDirectory(work);
        await Task.Run(() =>
        {
            var machine = SlicerProfiles.Flatten("machine", machineName);
            NozzleSetup.Apply(machine, nozzles);
            var flats = filamentPresets.Select(f => SlicerProfiles.Flatten("filament", f)).ToList();
            // A build plate every filament has a temperature for (the slicer's default, Cool Plate, often isn't:
            // "Cool Plate does not support filament 1").
            machine["curr_bed_type"] = ProjectConverter.BedType("", machine["default_bed_type"]?.ToString() ?? "", flats);
            File.WriteAllText(Path.Combine(work, "machine.json"), machine.ToJsonString());
            for (var i = 0; i < flats.Count; i++)
            {
                if (colors != null && i < colors.Count) flats[i]["filament_colour"] = new JsonArray(colors[i]);
                File.WriteAllText(Path.Combine(work, $"filament_{i + 1}.json"), flats[i].ToJsonString());
            }
        }, ct);
        return (safe, work);
    }

    /// <summary>The plate number in the slicer's output name ("x_plate_2.gcode"), 1 if none.</summary>
    public static int PlateOf(string gcode) =>
        Regex.Match(Path.GetFileNameWithoutExtension(gcode), @"plate_(\d+)$", RegexOptions.IgnoreCase) is { Success: true } m ? int.Parse(m.Groups[1].Value, Inv) : 1;

    /// <summary>For Claude: where the gcode is, the estimates, and what it was sliced with.</summary>
    public static string Describe(ClaudeSlice r, string printer)
    {
        var lines = r.Plates.Select(p => $"- plate {p.Plate}: {p.Gcode} ({Time(p.Minutes)}, {p.Grams:0.#} g)").ToList();
        lines.Insert(0, $"Sliced for {printer} with \"{r.Machine}\", process \"{r.Process}\", {string.Join(", ", r.Filaments.Select(f => $"T{f.Head} \"{f.Preset}\""))}.");
        if (r.Changed.Count > 0) lines.Add("Changed for this slice only: " + string.Join("; ", r.Changed));
        lines.Add($"Project (for open_in_slicer): {r.Project}");
        lines.Add("Nothing was sent to the printer. To print a plate, use print_file with its gcode path.");
        return string.Join("\n", lines);
    }

    static string Time(double m) => m >= 60 ? $"{(int)(m / 60)} h {(int)(m % 60)} min" : $"{Math.Max(1, m):0} min";

    /// <summary>The command line now and then crashes on a run that works the next time: one more try.</summary>
    static async Task Run(string step, string work, CancellationToken ct, params string[] args)
    {
        try { await ProjectConverter.RunSlicerAsync(step, work, ct, args); }
        catch (InvalidOperationException e) when (e.Message.Contains("crashed"))
        {
            Log.Warn($"Claude slice: {SlicerProfiles.SlicerName} crashed while {step}; trying once more");
            await ProjectConverter.RunSlicerAsync(step, work, ct, args);
        }
    }

    static void Cleanup()
    {
        try
        {
            foreach (var d in Directory.EnumerateDirectories(Root))
                if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(7 * -1))
                    try { Directory.Delete(d, true); } catch { }
        }
        catch { }
    }
}
