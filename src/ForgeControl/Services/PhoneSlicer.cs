using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

// ---- What the phone's Slice tab reads and sends --------------------------------------------------------
/// <summary>A colour of the model: for a project, the designer's colour, material and preset; a plain model has one.</summary>
public sealed record PhoneSliceColour(int Index, string Colour, string Type, string Original);
/// <summary>A sliced plate: its name, time, weight and colours (its picture is at /api/phone/slice/plate/{index}).</summary>
public sealed record PhoneSlicePlate(int Index, string Name, double Seconds, double Grams, List<string> Colors);
/// <summary>
/// The Slice tab's state. State: "empty" (no model yet), "ready" (a model to slice), "slicing", "sliced" or "failed".
/// Kind: "project" (a slicer project, converted as Bulk import does) or "model" (an STL and the like, laid out and sliced).
/// </summary>
public sealed record PhoneSliceView(int Rev, string State, string Status, string? Error, string File, string Kind, string Name,
                                    string? Source, string? SourceName, List<PhoneSliceColour> Colours, List<string> PlateNames,
                                    string Process, List<PhoneSlicePlate> Plates, string? Printer, string? Saved);
/// <summary>A toolhead to slice for: what's loaded there and the filament preset that goes with it.</summary>
public sealed record PhoneSliceHead(int Head, string Loaded, string? Color, string Type, string? Preset);
public sealed record PhoneSlicePrinter(string Name, string? Why, List<PhoneSliceHead> Heads);
/// <summary>What the Slice tab offers: the printers (with why one can't be sliced for), print profiles and filament presets.</summary>
public sealed record PhoneSliceOptions(List<PhoneSlicePrinter> Printers, List<string> Processes, List<string> Filaments,
                                       Dictionary<string, string> Types);
/// <summary>A Library project with a model the server can slice.</summary>
public sealed record PhoneSliceModel(string Folder, int Number, string Name, string File, int Plates);
/// <summary>A colour's toolhead (-1: none, matched when printing) and filament preset.</summary>
public sealed record PhoneSliceUse(int Head, string Preset);
/// <summary>Slice it. Supports: "off", "normal", "tree", "fins" or null (the profile's own); Brim: "off", "on" or null.</summary>
public sealed record PhoneSliceStart(string Printer, string Process, List<PhoneSliceUse> Colours, string? Supports = null,
                                     int? Infill = null, int? Walls = null, string? Brim = null);
public sealed record PhoneSliceChoose(string Folder);
/// <summary>Save the plates: as a new project with this name, or added to the Library project the model came from.</summary>
public sealed record PhoneSliceSave(string? Name, bool AddToSource = false);

/// <summary>
/// The phone's Slice tab: a model sent up from the phone (or one from the Library) is sliced here on the server, with a
/// printer's own printer preset, a print profile and a filament per colour, then saved to the Library, where the phone
/// prints it as any other plate (with the usual filament check and bed question). Nothing is sent to a printer here.
/// One slice at a time for the whole server; the state lives on the UI thread, like <see cref="PhoneChat"/>.
/// </summary>
public static class PhoneSlicer
{
    static string Root => Path.Combine(AppSettings.LocalFolder, "phone-slices");
    static App TheApp => (App)Application.Current;

    static int _rev;
    static string _state = "empty", _status = "", _file = "", _kind = "model", _name = "", _process = "";
    static string? _error, _source, _sourceName, _printer, _saved, _work, _project;
    static List<PhoneSliceColour> _colours = new();
    static List<string> _plateNames = new();
    static List<ImportedPlate> _plates = new();
    static CancellationTokenSource? _cts;

    public static PhoneSliceView View() => new(_rev, _state, _status, _error, Path.GetFileName(_file), _kind, _name, _source, _sourceName,
        _colours, _plateNames, _process,
        _plates.Select((p, i) => new PhoneSlicePlate(i, p.Name, p.EstimatedSeconds, p.WeightG, p.Filaments.OrderBy(f => f.Tool).Select(f => f.Color).ToList())).ToList(),
        _printer, _saved);

    static void Changed() => _rev++;

    public static byte[]? Picture(int plate) => plate >= 0 && plate < _plates.Count ? _plates[plate].Thumbnail : null;

    /// <summary>Files the slicer can slice from here: models and slicer projects (not sliced files: those go into the Library as they are).</summary>
    public static string? FileProblem(string name)
    {
        var ext = Path.GetExtension(name).ToLowerInvariant();
        if (name.EndsWith(".gcode.3mf", StringComparison.OrdinalIgnoreCase) || ext == ".gcode")
            return "That file is already sliced, so there's nothing to slice. Add it to the Library from a PC instead.";
        return ClaudeSlicer.Models.Contains(ext) ? null : $"The slicer takes {string.Join(", ", ClaudeSlicer.Models)} files.";
    }

    // ---- choosing the model -------------------------------------------------------------------------------

    /// <summary>A new folder for a model coming up from the phone. Old ones (not the current one) are removed.</summary>
    public static string NewFolder()
    {
        Directory.CreateDirectory(Root);
        foreach (var d in Directory.EnumerateDirectories(Root))
            try { if (d != _work && Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-2)) Directory.Delete(d, true); } catch { }
        var dir = Path.Combine(Root, $"{DateTime.Now:yyyyMMdd-HHmmss}-{Guid.NewGuid().ToString("N")[..6]}");
        Directory.CreateDirectory(dir);
        return dir;
    }

    public static bool Busy => _state == "slicing";

    /// <summary>Reads the model (off the UI thread) and makes it the one to slice. Null, or why it can't be used.</summary>
    public static async Task<string?> ChooseAsync(string file, string? sourceFolder, string? sourceName, string? who)
    {
        if (Busy) return "A slice is running. Stop it or wait for it first.";
        if (FileProblem(file) is { } why) return why;
        var isProject = file.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase);
        ConvertSource? src = null;
        try
        {
            if (isProject)
            {
                if (ProjectStore.IsSlicedExport(file)) return "That file is already sliced, so there's nothing to slice. Add it to the Library from a PC instead.";
                src = await Task.Run(() => ProjectConverter.Inspect(file));
                if (!await Task.Run(() => ProjectConverter.HasModels(file))) return "That project has print settings in it but no models.";
            }
        }
        catch (Exception e) { return "That file can't be read: " + e.Message; }

        Reset();
        _file = file;
        _work = Path.GetDirectoryName(file);
        _kind = isProject ? "project" : "model";
        _source = sourceFolder;
        _sourceName = sourceName;
        _name = sourceName ?? PlateImporter.NameFromFile(file);
        _colours = src?.Colours.Select(c => new PhoneSliceColour(c.Index, c.Colour, c.Type, c.OriginalPreset)).ToList()
                   ?? new List<PhoneSliceColour> { new(0, "", "", "") };
        _plateNames = src?.PlateNames ?? new List<string>();
        _process = src != null ? ProjectConverter.DefaultProcess(src.LayerHeight, await Task.Run(ProjectConverter.Processes)) : "";
        _state = "ready";
        Log.Info($"Phone ({who}): chose {Path.GetFileName(file)} to slice" + (sourceFolder != null ? $" (from {sourceFolder})" : ""));
        Changed();
        return null;
    }

    /// <summary>A Library project's model: its slicer project, else a model file in its model folder.</summary>
    public static string? ModelOf(ProjectInfo p)
    {
        if (ProjectStore.SlicerProjectFile(p) is { } f) return f;
        var dir = Path.Combine(p.Folder, "model");
        if (!Directory.Exists(dir)) return null;
        return Directory.EnumerateFiles(dir).Where(x => FileProblem(x) == null && !ProjectStore.IsSlicedExport(x))
                        .OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    /// <summary>Library projects with a model to slice, newest number first.</summary>
    public static List<PhoneSliceModel> Models(string root) =>
        ProjectStore.List(root).Select(p => (p, f: ModelOf(p))).Where(x => x.f != null)
            .OrderByDescending(x => x.p.Number)
            .Select(x => new PhoneSliceModel(x.p.FolderName, x.p.Number, x.p.Title, Path.GetFileName(x.f!), x.p.Plates.Count)).ToList();

    static void Reset()
    {
        _cts?.Cancel();
        _cts = null;
        _state = "empty"; _status = ""; _error = null; _file = ""; _name = ""; _process = "";
        _source = _sourceName = _printer = _saved = _project = null;
        _colours = new(); _plateNames = new(); _plates = new();
    }

    public static void Clear()
    {
        Reset();
        Changed();
    }

    // ---- the options ---------------------------------------------------------------------------------------

    /// <summary>Printers (read here, on the UI thread) and the presets (read off it: flattening them takes a moment).</summary>
    public static async Task<PhoneSliceOptions> OptionsAsync()
    {
        SlicerProfiles.Reload();
        var printers = TheApp.Printers.Select(p =>
        {
            var count = p.Tools.Count > 0 ? p.Tools.Count : 4;
            var heads = Enumerable.Range(0, count).Select(h =>
            {
                var l = FilamentCheck.LoadedFor(p, h);
                return new PhoneSliceHead(h, l.Empty ? "" : l.Text, Hex(l.Color), l.Empty ? "" : l.Type, l.Empty ? null : FilamentPicks.PresetFor(l));
            }).ToList();
            var why = SlicerProfiles.Exe is null ? $"{SlicerProfiles.SlicerName} isn't set up on the server."
                : SlicerProfiles.MachineFor(p) is null ? $"No printer preset in {SlicerProfiles.SlicerName} sends to {p.Name}." : null;
            return new PhoneSlicePrinter(p.Name, why, heads);
        }).ToList();
        var (processes, filaments, types) = await Task.Run(() =>
        {
            if (SlicerProfiles.Exe is null) return (new List<string>(), new List<string>(), new Dictionary<string, string>());
            var f = ProjectConverter.Filaments();
            // The presets the loaded spools use, even built-in ones.
            foreach (var h in printers.SelectMany(p => p.Heads))
                if (h.Preset is { } pr && !f.Contains(pr)) f.Add(pr);
            return (ProjectConverter.Processes(), f, ProjectConverter.FilamentTypes(f));
        });
        return new PhoneSliceOptions(printers, processes, filaments, types);
    }

    static string? Hex(System.Windows.Media.Brush? b) =>
        b is System.Windows.Media.SolidColorBrush s ? $"#{s.Color.R:X2}{s.Color.G:X2}{s.Color.B:X2}" : null;

    /// <summary>The slice's changes to the print profile, in the slicer's own setting names.</summary>
    public static JsonObject Changes(PhoneSliceStart r)
    {
        var c = new JsonObject();
        switch (r.Supports)
        {
            case "off": c["enable_support"] = "0"; c["support_fins"] = "0"; break;
            case "normal": c["enable_support"] = "1"; c["support_type"] = "normal(auto)"; break;
            case "tree": c["enable_support"] = "1"; c["support_type"] = "tree(auto)"; break;
            case "fins": c["enable_support"] = "0"; c["support_fins"] = "1"; break;
        }
        if (r.Infill is { } infill) c["sparse_infill_density"] = $"{Math.Clamp(infill, 0, 100)}%";
        if (r.Walls is { } walls) c["wall_loops"] = Math.Clamp(walls, 1, 20).ToString();
        switch (r.Brim)
        {
            case "off": c["brim_type"] = "no_brim"; break;
            case "on": c["brim_type"] = "outer_only"; break;
        }
        return c;
    }

    /// <summary>"Supports off, 15% infill": what the changes say, for the log and the Library notes.</summary>
    public static string Describe(PhoneSliceStart r)
    {
        var parts = new List<string>();
        if (r.Supports is "off") parts.Add("no supports");
        if (r.Supports is "normal" or "tree") parts.Add($"{r.Supports} supports");
        if (r.Supports is "fins") parts.Add("support fins");
        if (r.Infill is { } i) parts.Add($"{Math.Clamp(i, 0, 100)}% infill");
        if (r.Walls is { } w) parts.Add($"{Math.Clamp(w, 1, 20)} walls");
        if (r.Brim is "off") parts.Add("no brim");
        if (r.Brim is "on") parts.Add("brim");
        return string.Join(", ", parts);
    }

    // ---- slicing -------------------------------------------------------------------------------------------

    /// <summary>Starts the slice (it runs on). Null, or why it can't start.</summary>
    public static string? Start(PhoneSliceStart r, string? who)
    {
        if (_state is "empty" || _kind == "make") return "Choose a model first.";
        if (Busy) return "It's slicing already.";
        if (TheApp.Printers.FirstOrDefault(x => x.Name == r.Printer) is not { } printer) return $"There's no printer called {r.Printer}.";
        if (SlicerProfiles.Exe is null) return $"{SlicerProfiles.SlicerName} isn't set up on the server.";
        if (SlicerProfiles.MachineFor(printer) is null) return $"No printer preset in {SlicerProfiles.SlicerName} sends to {printer.Name}.";
        if (string.IsNullOrWhiteSpace(r.Process)) return "Pick a print profile.";
        if (r.Colours.Count != _colours.Count || r.Colours.Any(c => string.IsNullOrWhiteSpace(c.Preset)))
            return "Pick a filament for each color.";
        var heads = printer.Tools.Count > 0 ? printer.Tools.Count : 4;
        var used = r.Colours.Where(c => c.Head >= 0).Select(c => c.Head).ToList();
        if (used.Any(h => h >= heads)) return $"{printer.Name} has toolheads T0 to T{heads - 1}.";
        if (used.Distinct().Count() != used.Count) return "Two colors can't print from the same toolhead.";
        if (_kind == "model" && r.Colours[0].Head < 0) return "Pick the toolhead to print it from.";

        var cts = _cts = new CancellationTokenSource();
        _state = "slicing"; _error = null; _plates = new(); _saved = null; _project = null;
        _printer = printer.Name; _process = r.Process;
        _status = "Starting the slicer…";
        Log.Info($"Phone ({who}): slicing {Path.GetFileName(_file)} for {printer.Name}, \"{r.Process}\", " +
                 string.Join(", ", r.Colours.Select((c, i) => $"{(c.Head >= 0 ? "T" + c.Head : "color " + (i + 1))} {c.Preset}")) +
                 (Describe(r) is { Length: > 0 } d ? "; " + d : ""));
        Changed();
        _ = RunAsync(printer, r, cts);
        return null;
    }

    /// <summary>Something made on the phone (<see cref="PhoneMaker"/>): sliced by <paramref name="slice"/>, then shown and saved like any slice.</summary>
    public static string? StartMade(string title, string printer, string process, string? who, Func<IProgress<string>, CancellationToken, Task<GeneratedPrint>> slice)
    {
        if (Busy) return "A slice is running. Stop it or wait for it first.";
        Reset();
        var cts = _cts = new CancellationTokenSource();
        (_kind, _name, _file, _printer, _process, _state, _status) = ("make", title, title, printer, process, "slicing", "Making the model…");
        Log.Info($"Phone ({who}): making \"{title}\" for {printer}, \"{process}\"");
        Changed();
        _ = RunMadeAsync(title, slice, cts);
        return null;
    }

    static async Task RunMadeAsync(string title, Func<IProgress<string>, CancellationToken, Task<GeneratedPrint>> slice, CancellationTokenSource cts)
    {
        try
        {
            var made = await slice(new Progress<string>(s => { if (_cts == cts) { _status = s; Changed(); } }), cts.Token);
            var plates = await Task.Run(() => PlateImporter.Read([made.Gcode]), cts.Token);
            if (plates.Count == 0) throw new InvalidOperationException("The slicer made no plates.");
            if (_cts != cts) return;
            (_plates, _project, _state, _status) = (plates, made.Project, "sliced", "");
        }
        catch (Exception e)
        {
            if (_cts != cts) return;
            if (e is not OperationCanceledException) Log.Warn($"Phone: couldn't make \"{title}\"", e);
            (_state, _status, _error) = ("failed", "", e is OperationCanceledException ? "Stopped." : e.Message);
        }
        finally
        {
            if (_cts == cts) { _cts = null; Changed(); }
            cts.Dispose();
        }
    }

    /// <summary>A project sliced for the phone, with each known head's real nozzle (Job 13's per-head path).</summary>
    internal static Task<ConvertResult> ConvertForPhoneAsync(ConvertSource src, PrinterViewModel printer, string process, IReadOnlyList<string> filaments,
                                                              IProgress<string>? progress, CancellationToken ct, JsonObject? changes,
                                                              Func<ConvertSource, string, string, IReadOnlyList<string>, IProgress<string>?, CancellationToken, JsonObject?, IReadOnlyList<Nozzle?>?, Task<ConvertResult>>? convert = null)
    {
        var machine = SlicerProfiles.MachineFor(printer)!;
        return (convert ?? ProjectConverter.ConvertAsync)(src, machine, process, filaments, progress, ct, changes, NozzleSetup.Of(printer));
    }

    static async Task RunAsync(PrinterViewModel printer, PhoneSliceStart r, CancellationTokenSource cts)
    {
        var file = _file;
        try
        {
            var progress = new Progress<string>(s => { if (_cts == cts) { _status = s; Changed(); } });
            List<string> gcodes, names;
            string project;
            // Colour i is sliced as T(i), then moved to the head picked for it (the rest are matched when printing).
            var moves = r.Colours.Select((c, i) => (c, i)).Where(x => x.c.Head >= 0).ToDictionary(x => x.i, x => x.c.Head);
            var heads = printer.Tools.Count > 0 ? printer.Tools.Count : 4;
            var perm = moves.Count > 0 ? GcodeRemap.Permutation(moves, Math.Max(4, heads)) : null;
            if (_kind == "project")
            {
                var src = await Task.Run(() => ProjectConverter.Inspect(file));
                var result = await ConvertForPhoneAsync(src, printer, r.Process, r.Colours.Select(c => c.Preset.Trim()).ToList(),
                                                         progress, cts.Token, Changes(r));
                // The phone prints it there and then: a plate that needs the slicer can't be put right on it.
                if (result.Problem is { } problem) throw new InvalidOperationException($"{problem} Put it right in {SlicerProfiles.SlicerName} on the PC first.");
                (gcodes, names, project) = (result.Gcodes, result.PlateNames, result.Project);
                if (perm != null)
                {
                    if (_cts == cts) { _status = "Moving the colors to their toolheads…"; Changed(); }
                    await Task.Run(() =>
                    {
                        foreach (var g in gcodes)
                        {
                            var tmp = g + ".remap";
                            GcodeRemap.Apply(g, tmp, perm);
                            File.Move(tmp, g, true);
                        }
                    }, cts.Token);
                }
            }
            else
            {
                ((IProgress<string>)progress).Report("Laying it out and slicing…");
                var result = await ClaudeSlicer.SliceAsync(printer, file, r.Process, [r.Colours[0].Preset.Trim()], [r.Colours[0].Head],
                                                           Changes(r), cts.Token, supportsForMade: false, knownNames: true);
                (gcodes, names, project) = (result.Plates.Select(p => p.Gcode).ToList(), new List<string>(), result.Project);
            }
            var plates = await Task.Run(() => PlateImporter.Read(gcodes), cts.Token);
            if (plates.Count == 0) throw new InvalidOperationException("The slicer made no plates.");
            for (var i = 0; i < plates.Count && i < names.Count; i++) plates[i].Name = names[i];
            if (perm != null)
                for (var i = 0; i < plates.Count; i++) HeadsFromMoves(plates[i], perm, ListLength(gcodes[Math.Min(i, gcodes.Count - 1)]));
            if (_cts != cts) return;
            _plates = plates;
            _project = project;
            _state = "sliced";
            _status = "";
            Log.Info($"Phone slice of {Path.GetFileName(file)} done: {plates.Count} plate(s)");
        }
        catch (OperationCanceledException)
        {
            if (_cts != cts) return;
            _state = "ready"; _status = ""; _error = "Stopped.";
        }
        catch (Exception e)
        {
            if (_cts != cts) return;
            Log.Warn($"Phone slice of {Path.GetFileName(file)} failed", e);
            _state = "failed"; _status = ""; _error = e.Message;
        }
        finally
        {
            if (_cts == cts) { _cts = null; Changed(); }
            cts.Dispose();
        }
    }

    /// <summary>
    /// The plate's filaments on the heads they print from. The move renumbers the gcode's tool changes, but its
    /// per-filament lists only when they have an entry for every head (a 1- to 3-colour slice has fewer), so the plate
    /// read from it would still say T0 for a model that prints from T2: the print check would then look at the wrong head.
    /// </summary>
    public static void HeadsFromMoves(ImportedPlate plate, int[] perm, int listLength)
    {
        if (listLength >= perm.Length) return;   // the lists were moved with the gcode
        foreach (var f in plate.Filaments)
            if (f.Tool >= 0 && f.Tool < perm.Length) f.Tool = perm[f.Tool];
        plate.Filaments.Sort((a, b) => a.Tool.CompareTo(b.Tool));
    }

    /// <summary>How many filaments the gcode's lists name (filament_settings_id).</summary>
    public static int ListLength(string gcode) =>
        ProjectConverter.GcodeSettings(gcode).TryGetValue("filament_settings_id", out var ids) ? Math.Max(1, ids.Split(';').Length) : 1;

    public static void Stop()
    {
        if (!Busy) return;
        _cts?.Cancel();
    }

    // ---- saving --------------------------------------------------------------------------------------------

    /// <summary>Puts the sliced plates in the Library. Returns the project folder's name, or throws with why not.</summary>
    public static async Task<string> SaveAsync(PhoneSliceSave r, string root, string? who)
    {
        if (_state != "sliced" || _plates.Count == 0) throw new InvalidOperationException("There's nothing sliced to save.");
        if (_saved != null) throw new InvalidOperationException("It's in the Library already.");
        var plates = _plates;
        var notes = $"{(_kind == "make" ? "Made" : "Sliced")} on the server from the phone: {_printer}, \"{_process}\".";
        ProjectInfo project;
        if (r.AddToSource && _source != null)
        {
            var existing = ProjectStore.Load(Path.Combine(root, _source)) ?? throw new InvalidOperationException("That Library project isn't there any more.");
            await Task.Run(() =>
            {
                ProjectStore.AddPlates(existing, plates);
                File.AppendAllText(Path.Combine(existing.Folder, "notes.md"), $"\n- {DateTime.Now:yyyy-MM-dd HH:mm}: {plates.Count} plate(s) added. {notes}\n");
            });
            project = ProjectStore.Load(existing.Folder) ?? existing;
        }
        else
        {
            var name = r.Name?.Trim() ?? "";
            if (ProjectStore.SafeName(name).Length == 0) throw new InvalidOperationException("Give it a name.");
            // The model and the slicer project it became, so the plates can be sliced again from the PC.
            var models = new List<string>();
            if (_project != null) models.Add(_project);
            if (_kind == "model" && _source == null) models.Add(_file);
            project = await Task.Run(() => ProjectStore.CreateFromPlates(root, name, plates, models, notes));
        }
        _saved = project.FolderName;
        Log.Info($"Phone ({who}): saved the slice of {Path.GetFileName(_file)} as {project.FolderName}");
        Changed();
        return project.FolderName;
    }

    public static void Shutdown() => _cts?.Cancel();
}
