using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>The slicer settings a gcode file records about itself (Orca/the slicer write them at the end).</summary>
public sealed class GcodeSettings
{
    public string Printer = "", Process = "";
    public List<string> Filaments = new();
    /// <summary>Each filament's material ("PLA", "PETG"), in tool order.</summary>
    public List<string> Types = new();

    public static List<string> TypesOf(string gcode) => Read(gcode).Types;
    public double ZOffset, LayerHeight;

    static readonly Dictionary<string, GcodeSettings> Cache = new();

    public static GcodeSettings Read(string gcode)
    {
        var fi = new FileInfo(gcode);
        var key = $"{gcode}|{fi.Length}|{fi.LastWriteTimeUtc.Ticks}";
        lock (Cache) if (Cache.TryGetValue(key, out var c)) return c;

        var s = new GcodeSettings();
        using (var fs = File.OpenRead(gcode))
        {
            // The full config sits at the end; the last few MB hold it even with long G-code templates.
            fs.Seek(Math.Max(0, fs.Length - 4 * 1048576), SeekOrigin.Begin);
            using var r = new StreamReader(fs, Encoding.UTF8);
            string? line;
            while ((line = r.ReadLine()) != null)
            {
                if (!line.StartsWith("; ")) continue;
                var eq = line.IndexOf(" = ", StringComparison.Ordinal);
                if (eq < 0) continue;
                var k = line[2..eq];
                var v = line[(eq + 3)..];
                switch (k)
                {
                    case "printer_settings_id": s.Printer = v.Trim('"'); break;
                    case "print_settings_id": s.Process = v.Trim('"'); break;
                    case "filament_settings_id": s.Filaments = v.Split(';').Select(x => x.Trim().Trim('"')).ToList(); break;
                    case "filament_type": s.Types = v.Split(';').Select(x => x.Trim().Trim('"')).ToList(); break;
                    case "z_offset": s.ZOffset = Num(v); break;
                    case "layer_height": s.LayerHeight = Num(v); break;
                }
            }
        }
        lock (Cache) Cache[key] = s;
        return s;
    }

    static double Num(string v) => double.TryParse(v.Split(',')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;
}

/// <summary>What the Print window will do with a plate on a printer.</summary>
public sealed class ReslicePlan
{
    public enum Mode { AsSliced, Reslice, ShiftZ }
    public Mode Action;
    public GcodeSettings Sliced = new();
    public string? TargetMachine;
    public string? SourceProject;      // the slicer project (.3mf) to re-slice from
    public int SourcePlate = 1;        // 1-based plate inside it
    public double ZDelta;
    public string Summary = "";
    public string? Problem;            // why it can't do what was asked
    /// <summary>Re-slicing a slicer project saved after the plate was sliced: if that fails, nothing is sent (the old
    /// slice is what you changed, so it mustn't quietly print instead).</summary>
    public bool FromNewerSave;
    /// <summary>Filaments to re-slice with another preset (Print with a head whose spool is another filament).</summary>
    public List<FilamentPicks.Pick> Picks = new();
    /// <summary>Another print profile (process) to re-slice with, picked in the print window; null = as sliced.</summary>
    public string? Process;
    /// <summary>The printer's real nozzles per head to write into the flattened machine preset.</summary>
    public List<Nozzle?>? Nozzles;
    /// <summary>Why the picked filaments' settings can't be used (no slicer project to re-slice), or null.</summary>
    public string? PicksProblem;
    /// <summary>Sliced tool → physical head for this print (Print with picks plus the fine-detail moves); affects the nozzles slicing uses.</summary>
    public Dictionary<int, int>? Moves;
    /// <summary>Fine-detail filaments: 0-based sliced tool → the small head it prints on.</summary>
    public Dictionary<int, int> FineDetailMoves = new();
    public int? FineDetailHead;
    public Nozzle? FineDetailNozzle;
    public FineSpan? FineDetailSpan;
    /// <summary>The layer height over the detail: half the small nozzle's size.</summary>
    public double FineDetailLayer;
    /// <summary>The plan line for the fine detail (also kept so it can be replaced when AddFineDetail runs again).</summary>
    public string? FineDetailLine;
    public List<int> FineDetailTools => FineDetailMoves.Keys.OrderBy(t => t).ToList();
    public bool HasFineDetail => FineDetailMoves.Count > 0;
}

/// <summary>
/// Makes a Gallery plate fit the printer you picked (its filaments are always as sliced):
/// - sliced with that printer's slicer profile → the saved gcode as it is;
/// - otherwise, when the real the slicer project is saved with it → re-sliced headless by the slicer's command line with the
///   printer's own profile (the slicer's window isn't touched);
/// - no project → the saved gcode with only the Z offset moved to the printer's.
/// </summary>
public static class Reslicer
{
    static string CacheRoot => Path.Combine(AppSettings.LocalFolder, "reslice");

    /// <summary>Works out what to do with this plate on this printer.</summary>
    public static ReslicePlan Plan(ProjectInfo project, int plate, PrinterViewModel printer)
    {
        var plan = new ReslicePlan { Nozzles = NozzleSetup.Of(printer) };
        var gcode = project.PlateGcode(plate);
        if (!File.Exists(gcode)) { plan.Problem = "The gcode file is missing."; return plan; }
        var s = plan.Sliced = GcodeSettings.Read(gcode);
        plan.TargetMachine = SlicerProfiles.MachineFor(printer);

        var sliced = s.Printer.Length > 0 ? SlicerProfiles.Pretty(s.Printer) : "unknown profile";

        // A Kobra only takes a plate sliced for its own model: never another printer's gcode with its Z moved.
        if (KobraCheck.PlateProblem(project, plate, printer) is { } other) { plan.Problem = other; return plan; }

        // You changed the project in the slicer after this plate was sliced (Open in slicer → Save): print what you saved,
        // re-sliced for this printer, even when it's the printer the plate was sliced for.
        if (plan.TargetMachine != null && SlicerProfiles.Exe != null && SavedSince(project, plate) is { } saved)
        {
            (plan.SourceProject, plan.SourcePlate) = saved;
            plan.Action = ReslicePlan.Mode.Reslice;
            plan.FromNewerSave = true;
            plan.Summary = $"Re-sliced from your {SlicerProfiles.SlicerName} project, saved {File.GetLastWriteTime(saved.File):MMM d, h:mm tt} " +
                           $"(after this plate was sliced), with the {SlicerProfiles.Pretty(plan.TargetMachine)} profile. Takes a few seconds.";
            return plan;
        }

        // (A Kobra plate of the same model is sent as sliced, whatever its printer preset is called.)
        var machineChanged = !printer.IsKobra && plan.TargetMachine != null && s.Printer.Length > 0 && plan.TargetMachine != s.Printer;
        (plan.SourceProject, plan.SourcePlate) = FindProject(project, plate, s);
        var canReslice = plan.SourceProject != null && SlicerProfiles.Exe != null && plan.TargetMachine != null;
        if (!machineChanged)
        {
            plan.Action = ReslicePlan.Mode.AsSliced;
            plan.Summary = printer.IsKobra ? $"Sliced for this printer's model ({sliced}): sent as it is."
                : plan.TargetMachine == null
                ? $"Sent as sliced ({sliced}). No {SlicerProfiles.SlicerName} printer profile has {printer.Host} as its print host, so it can't be matched."
                : $"Sliced with this printer's profile ({sliced}): sent as it is.";
            return plan;
        }
        if (canReslice)
        {
            plan.Action = ReslicePlan.Mode.Reslice;
            plan.Summary = $"Re-sliced by {SlicerProfiles.SlicerName} with the {SlicerProfiles.Pretty(plan.TargetMachine!)} profile (takes a few seconds).";
            return plan;
        }
        // Printer profile differs and no project to re-slice: move only the Z offset.
        plan.Action = ReslicePlan.Mode.ShiftZ;
        plan.ZDelta = Math.Round(SlicerProfiles.ZOffset(plan.TargetMachine!) - s.ZOffset, 3);
        if (Math.Abs(plan.ZDelta) < 0.0005)
        {
            plan.Action = ReslicePlan.Mode.AsSliced;
            plan.Summary = $"Sliced with {sliced}; same Z offset as {SlicerProfiles.Pretty(plan.TargetMachine!)}, so it's sent as it is.";
        }
        else
            plan.Summary = $"Sliced with {sliced}. Without its {SlicerProfiles.SlicerName} project it can't be re-sliced, so only the Z offset is moved " +
                           $"{(plan.ZDelta > 0 ? "+" : "")}{plan.ZDelta:0.###} mm to match {SlicerProfiles.Pretty(plan.TargetMachine!)}.";
        return plan;
    }

    // ---- the slicer project saved with a print ------------------------------------------------

    /// <summary>A .3mf in the project's model folder that is really what this plate was sliced from (same process and layer height).</summary>
    public static (string?, int) FindProject(ProjectInfo project, int plate, GcodeSettings s)
    {
        // Print again: the version that print was sliced from, never one saved since. (One that had none may have got one since.)
        if (project.IsAsPrinted && project.Plates[plate].LastPrint?.ModelSaved != null)
        {
            if (project.PrintedModel is not { } printed || ReadProject(printed) is not { } then) return (null, 1);
            return PlateIn(project, plate, then.Plates) is >= 1 and var at ? (printed, at) : (null, 1);
        }
        var dir = Path.Combine(project.Folder, "model");
        if (!Directory.Exists(dir)) return (null, 1);
        // Sliced exports (.gcode.3mf) carry the same settings, but the slicer's command line aborts on them (code -6).
        foreach (var f in Directory.EnumerateFiles(dir, "*.3mf").Where(f => !ProjectStore.IsSlicedExport(f)).OrderByDescending(File.GetLastWriteTimeUtc))
        {
            var info = ReadProject(f);
            if (info == null || !Matches(info.Value.Process, info.Value.Layer, s)) continue;
            var n = PlateIn(project, plate, info.Value.Plates);
            if (n >= 1) return (f, n);
        }
        return (null, 1);
    }

    /// <summary>
    /// The project's slicer file (the one Open in slicer opens) when it was saved after this plate's gcode, with the plate
    /// to slice in it. Saving in the slicer is how you change a Library project, so the newer save wins over the old slice;
    /// its process may have been renamed or swapped, so it isn't matched by name like <see cref="FindProject"/>.
    /// Copies keep their file times, so a project imported along with its plates (saved before slicing) never counts.
    /// </summary>
    public static (string File, int Plate)? SavedSince(ProjectInfo project, int plate)
    {
        if (project.IsAsPrinted) return null;   // Print again: as it printed, whatever was saved since
        var gcode = project.PlateGcode(plate);
        if (!File.Exists(gcode) || ProjectStore.SlicerProjectFile(project) is not { } file || !file.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)) return null;
        if (File.GetLastWriteTimeUtc(file) <= File.GetLastWriteTimeUtc(gcode).AddMinutes(1)) return null;
        if (ReadProject(file) is not { } info) return null;   // a plain model, not a slicer project
        var n = PlateIn(project, plate, info.Plates);
        return n >= 1 ? (file, n) : null;
    }

    /// <summary>Which plate (1-based) of a slicer project with <paramref name="count"/> plates this Library plate is, or 0.</summary>
    static int PlateIn(ProjectInfo project, int plate, int count) =>
        count <= 1 ? 1
        : Regex.Match(Path.GetFileName(project.Plates[plate].Gcode), @"plate_(\d+)", RegexOptions.IgnoreCase) is { Success: true } m
            && int.Parse(m.Groups[1].Value) is var k && k >= 1 && k <= count ? k
        : project.Plates.Count == count ? plate + 1 : 0;

    static bool Matches(string process, double layer, GcodeSettings s) =>
        s.Process.Length > 0 && process == s.Process && (s.LayerHeight == 0 || Math.Abs(layer - s.LayerHeight) < 0.001);

    /// <summary>Is this .3mf the project this gcode was sliced from? (For "Add the slicer project…".)</summary>
    public static string? CheckProject(string file, string gcode)
    {
        if (ProjectStore.IsSlicedExport(file))
            return $"That's a sliced file, not a project. In {SlicerProfiles.SlicerName}, use File › Save Project (Ctrl+S) and add that .3mf instead.";
        var info = ReadProject(file);
        if (info == null) return "That file isn't an Orca-style project (it has no slicer settings inside).";
        var s = GcodeSettings.Read(gcode);
        if (!Matches(info.Value.Process, info.Value.Layer, s))
            return $"That project uses \"{info.Value.Process}\" ({info.Value.Layer:0.##} mm), but this print was sliced with \"{s.Process}\" ({s.LayerHeight:0.##} mm). " +
                   $"Open the project you printed from in {SlicerProfiles.SlicerName} and save it, then add that file.";
        return null;
    }

    static (string Process, double Layer, int Plates)? ReadProject(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            var e = zip.GetEntry("Metadata/project_settings.config");
            if (e == null) return null;
            using var r = new StreamReader(e.Open());
            if (JsonNode.Parse(r.ReadToEnd()) is not JsonObject j) return null;
            var process = j["print_settings_id"]?.ToString() ?? "";
            double.TryParse(j["layer_height"]?.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var layer);
            var plates = 1;
            if (zip.GetEntry("Metadata/model_settings.config") is { } ms)
            {
                using var mr = new StreamReader(ms.Open());
                plates = Math.Max(1, Regex.Matches(mr.ReadToEnd(), "<plate>").Count);
            }
            return (process, layer, plates);
        }
        catch { return null; }
    }

    // ---- making the file -----------------------------------------------------------------------

    /// <summary>The gcode to send for this plan (the saved one, a re-slice, or a Z-shifted copy).</summary>
    public static async Task<string> PrepareAsync(ProjectInfo project, int plate, ReslicePlan plan, string printerName, IProgress<string>? status = null)
    {
        var original = project.PlateGcode(plate);
        if (plan.Problem != null) throw new InvalidOperationException(plan.Problem);
        switch (plan.Action)
        {
            case ReslicePlan.Mode.AsSliced:
                return original;
            case ReslicePlan.Mode.ShiftZ:
                status?.Report($"Moving the Z offset {(plan.ZDelta > 0 ? "+" : "")}{plan.ZDelta:0.###} mm for {printerName}…");
                return await Task.Run(() => ShiftZ(original, plan.ZDelta, printerName));
            default:
                try { return await ResliceAsync(original, plan, printerName, status); }
                catch (Exception e) when (plan.HasFineDetail)
                {
                    Log.Warn($"{SlicerProfiles.SlicerName} couldn't re-slice {Path.GetFileName(original)} for fine detail", e);
                    throw new InvalidOperationException($"{SlicerProfiles.SlicerName} couldn't re-slice it for fine detail ({e.Message}) Nothing was sent.");
                }
                catch (Exception e) when (plan.Picks.Count > 0)
                {
                    Log.Warn($"{SlicerProfiles.SlicerName} couldn't re-slice {Path.GetFileName(original)} with {FilamentPicks.Describe(plan.Picks)}", e);
                    throw new InvalidOperationException($"{SlicerProfiles.SlicerName} couldn't re-slice it for your picks ({FilamentPicks.Describe(plan.Picks)}): {e.Message} " +
                        "Nothing was sent: pick the toolhead it was sliced for to print it as sliced.");
                }
                catch (Exception e) when (plan.FromNewerSave)
                {
                    Log.Warn($"{SlicerProfiles.SlicerName} couldn't re-slice the saved project {Path.GetFileName(plan.SourceProject)} for {printerName}", e);
                    throw new InvalidOperationException($"{SlicerProfiles.SlicerName} couldn't re-slice your saved project ({e.Message}) Nothing was sent: " +
                        $"open it in {SlicerProfiles.SlicerName} and check it slices there.");
                }
                catch (Exception e) when (plan.TargetMachine != null)
                {
                    Log.Warn($"{SlicerProfiles.SlicerName} couldn't re-slice {Path.GetFileName(original)} for {printerName}; moving only the Z offset", e);
                    // Only the printer differs: the Z offset alone still makes it fit.
                    var delta = Math.Round(SlicerProfiles.ZOffset(plan.TargetMachine) - plan.Sliced.ZOffset, 3);
                    if (Math.Abs(delta) < 0.0005) return original;
                    status?.Report($"{SlicerProfiles.SlicerName} couldn't re-slice it: moving only the Z offset {(delta > 0 ? "+" : "")}{delta:0.###} mm…");
                    return await Task.Run(() => ShiftZ(original, delta, printerName));
                }
        }
    }

    static string OutName(string original, string printerName) =>
        $"{Path.GetFileNameWithoutExtension(original)}_for_{ProjectStore.SafeName(printerName)}.gcode";

    static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..12];

    static string Stamp(string? file) => file != null && File.Exists(file) ? $"{file}@{File.GetLastWriteTimeUtc(file).Ticks}" : "";

    // ---- a plate made again from a newer save ---------------------------------------------------

    /// <summary>
    /// When the project's slicer file was saved after this plate was sliced, makes the Library plate again from it (for
    /// this printer), so the plate, its filaments, time and weight are what you saved. Returns the updated project, or
    /// null when nothing needed updating.
    /// </summary>
    public static async Task<ProjectInfo?> UpdateFromSavedAsync(ProjectInfo project, int plate, PrinterViewModel printer, IProgress<string>? status = null)
    {
        if (SavedSince(project, plate) is not { } saved || SlicerProfiles.Exe == null || SlicerProfiles.MachineFor(printer) is not { } machine) return null;
        if (KobraCheck.PlateProblem(project, plate, printer) is { } other) throw new InvalidOperationException(other);
        var original = project.PlateGcode(plate);
        status?.Report($"Updating this plate from your {SlicerProfiles.SlicerName} project (saved {File.GetLastWriteTime(saved.File):MMM d, h:mm tt})…");
        var plan = new ReslicePlan
        {
            Action = ReslicePlan.Mode.Reslice, TargetMachine = machine, SourceProject = saved.File, SourcePlate = saved.Plate,
            Sliced = GcodeSettings.Read(original), FromNewerSave = true, Nozzles = NozzleSetup.Of(printer),
        };
        string fresh;
        try { fresh = await ResliceAsync(original, plan, printer.Name, status); }
        catch (Exception e)
        {
            Log.Warn($"{SlicerProfiles.SlicerName} couldn't make {Path.GetFileName(original)} again from {Path.GetFileName(saved.File)}", e);
            throw new InvalidOperationException($"{SlicerProfiles.SlicerName} couldn't slice your saved project ({e.Message}) Nothing was sent: " +
                $"open it in {SlicerProfiles.SlicerName} and check it slices there.");
        }
        var updated = await Task.Run(() => ProjectStore.ReplacePlateGcode(project, plate, fresh));
        Log.Info($"{project.FolderName}: {project.PlateLabel(plate)} made again from {Path.GetFileName(saved.File)} (saved after it was sliced)");
        return updated;
    }

    /// <summary>
    /// Toolheads (moved with Print with or not) whose spool is another filament than the plate was sliced with: the plan
    /// re-slices with your preset for each (from the plate's
    /// The slicer project). Without a slicer project the picks only move the toolheads, and <see cref="ReslicePlan.PicksProblem"/> says so.
    /// </summary>
    public static void AddPicks(ReslicePlan plan, ProjectInfo project, int plate, PrinterViewModel printer, IReadOnlyDictionary<int, int>? moves)
    {
        plan.Picks.Clear();
        plan.PicksProblem = null;
        plan.Moves = moves is { Count: > 0 } ? new Dictionary<int, int>(moves) : null;
        var gcode = project.PlateGcode(plate);
        if (!File.Exists(gcode)) return;
        var tools = plate >= 0 && plate < project.Plates.Count ? project.Plates[plate].Filaments.Select(f => f.Tool) : null;
        var picks = FilamentPicks.For(gcode, printer, moves, tools);
        if (picks.Count == 0) return;
        if (plan.TargetMachine == null || SlicerProfiles.Exe == null)
        {
            plan.PicksProblem = $"Your picks ({FilamentPicks.Describe(picks)}) need {SlicerProfiles.SlicerName} and a printer profile for {printer.Name} " +
                                "to use their own settings, so they print with the settings the plate was sliced with.";
            return;
        }
        if (plan.SourceProject == null)
        {
            var (file, n) = FindProject(project, plate, plan.Sliced);
            if (file == null)
            {
                plan.PicksProblem = $"This plate has no {SlicerProfiles.SlicerName} project to re-slice, so your picks ({FilamentPicks.Describe(picks)}) print " +
                                    $"with the settings it was sliced with. Add one with Add {SlicerProfiles.SlicerName} project….";
                return;
            }
            (plan.SourceProject, plan.SourcePlate) = (file, n);
        }
        plan.Action = ReslicePlan.Mode.Reslice;
        plan.Picks = picks;
        plan.Summary = $"Re-sliced for your picks ({FilamentPicks.Describe(picks)}) with the {SlicerProfiles.Pretty(plan.TargetMachine)} profile. Takes a few seconds.";
    }

    /// <summary>
    /// Another print profile picked in the print window (Draft now, 0.20 mm later): re-slices the plate's own slicer
    /// project with it, after <see cref="AddPicks"/>. The Library's plate stays as it was sliced. Null, empty or the
    /// profile it was sliced with: nothing changes. Throws when it can't be done, so nothing prints with the wrong one.
    /// </summary>
    public static void AddProcess(ReslicePlan plan, ProjectInfo project, int plate, PrinterViewModel printer, string? process)
    {
        plan.Process = null;
        if (string.IsNullOrWhiteSpace(process) || process == plan.Sliced.Process || plan.Problem != null) return;
        if (plan.TargetMachine == null || SlicerProfiles.Exe == null)
        {
            plan.Problem = $"Printing with another print profile needs {SlicerProfiles.SlicerName} and a printer profile for {printer.Name}. " +
                           "Pick the profile it was sliced with to print it as it is.";
            return;
        }
        if (plan.SourceProject == null)
        {
            var (file, n) = FindProject(project, plate, plan.Sliced);
            if (file == null)
            {
                plan.Problem = $"This plate has no {SlicerProfiles.SlicerName} project to re-slice, so it can only print with the profile it was " +
                               $"sliced with. Add one with Add {SlicerProfiles.SlicerName} project….";
                return;
            }
            (plan.SourceProject, plan.SourcePlate) = (file, n);
        }
        plan.Action = ReslicePlan.Mode.Reslice;
        plan.Process = process;
        var was = plan.Sliced.Process.Length > 0 ? $" (sliced with {plan.Sliced.Process})" : "";
        var picks = plan.Picks.Count > 0 ? $", for your picks ({FilamentPicks.Describe(plan.Picks)})," : "";
        plan.Summary = $"Re-sliced with {process}{was}{picks} on the {SlicerProfiles.Pretty(plan.TargetMachine)} profile. Takes a minute or so; " +
                       "the Library keeps the plate as it was.";
    }

    /// <summary>
    /// Fine detail on a smaller nozzle, picked in the print window after <see cref="AddProcess"/>: the ticked
    /// filaments (0-based sliced tools) print on the small head, with a thin layer height range over their parts.
    /// Null or empty <paramref name="tools"/> clears it. The plate is re-sliced for the real nozzles, so the move
    /// check of the old gcode doesn't apply.
    /// </summary>
    public static void AddFineDetail(ReslicePlan plan, ProjectInfo project, int plate, PrinterViewModel printer,
                                     IReadOnlyList<int>? tools, int? head = null, IReadOnlyDictionary<int, int>? moves = null)
    {
        // Remove an earlier detail line (AddFineDetail can run again after AddProcess or on a fresh plan).
        if (plan.FineDetailLine is { Length: > 0 } oldLine && plan.Summary.EndsWith(oldLine, StringComparison.Ordinal))
            plan.Summary = plan.Summary[..^oldLine.Length].TrimEnd();
        plan.FineDetailMoves.Clear();
        plan.FineDetailHead = null;
        plan.FineDetailNozzle = null;
        plan.FineDetailSpan = null;
        plan.FineDetailLayer = 0;
        plan.FineDetailLine = null;
        var chosen = (tools ?? Array.Empty<int>()).Where(t => t >= 0).Distinct().OrderBy(t => t).ToList();
        if (chosen.Count == 0) return;
        if (plan.Problem != null) return;
        if (plan.TargetMachine == null || SlicerProfiles.Exe == null)
        {
            plan.Problem = $"Fine detail needs {SlicerProfiles.SlicerName} and a printer profile for {printer.Name}. " +
                           "Pick the profile it was sliced with to print it as it is.";
            return;
        }
        if (plan.SourceProject == null)
        {
            var (file, n) = FindProject(project, plate, plan.Sliced);
            if (file == null)
            {
                plan.Problem = $"This plate has no {SlicerProfiles.SlicerName} project to re-slice, so fine detail can't be used. " +
                               $"Add one with Add {SlicerProfiles.SlicerName} project….";
                return;
            }
            (plan.SourceProject, plan.SourcePlate) = (file, n);
        }
        var nozzles = plan.Nozzles ?? NozzleSetup.Of(printer);
        var known = Enumerable.Range(0, nozzles.Count).Where(i => NozzleSetup.At(nozzles, i) != null)
            .OrderBy(i => NozzleSetup.At(nozzles, i)!.Size).ThenBy(i => i).ToList();
        if (known.Count == 0)
        {
            plan.Problem = $"{printer.Name} hasn't reported its nozzles yet.";
            return;
        }
        var picked = head is { } h && known.Contains(h) ? h : known[0];
        var small = NozzleSetup.At(nozzles, picked)!;
        var smallHeads = known.Where(i => NozzleSetup.At(nozzles, i)!.SameSize(small)).ToList();
        if (!smallHeads.Contains(picked)) smallHeads.Insert(0, picked);

        // Only a head with a smaller nozzle than the ticked filament's sliced nozzle makes sense.
        var oldNozzles = GcodeNozzles.Read(project.PlateGcode(plate));
        var slicedSizes = chosen.Select(t => oldNozzles.ForTool(t)?.Size).Where(s => s is > 0).Select(s => s!.Value).ToList();
        if (slicedSizes.Count > 0 && slicedSizes.All(s => small.Size >= s - 0.0005))
        {
            var was = slicedSizes.Min().ToString("0.##", System.Globalization.CultureInfo.InvariantCulture);
            plan.Problem = $"T{picked} has a {small.Text} nozzle, which is not smaller than the {was} nozzle this plate was sliced for.";
            return;
        }
        var use = new List<int> { picked };
        use.AddRange(smallHeads.Where(x => x != picked));
        if (chosen.Count > use.Count)
        {
            plan.Problem = $"Only {use.Count} head{(use.Count == 1 ? " has" : "s have")} a {small.Size.ToString("0.##", System.Globalization.CultureInfo.InvariantCulture)} nozzle, " +
                           $"so tick no more than {use.Count} detail filament{(use.Count == 1 ? "" : "s")}.";
            return;
        }
        FineSpan span;
        try { span = FineDetail.Read(plan.SourceProject!, plan.SourcePlate < 1 ? 1 : plan.SourcePlate, chosen); }
        catch (Exception e)
        {
            plan.Problem = $"Couldn't read where the detail is in the {SlicerProfiles.SlicerName} project: {e.Message}";
            return;
        }
        if (span.Ranges.Count == 0)
        {
            plan.Problem = $"Couldn't find the detail's height in the {SlicerProfiles.SlicerName} project.";
            return;
        }

        for (var i = 0; i < chosen.Count; i++) plan.FineDetailMoves[chosen[i]] = use[i];
        plan.FineDetailHead = picked;
        plan.FineDetailNozzle = small;
        plan.FineDetailSpan = span;
        plan.FineDetailLayer = Math.Round(small.Size / 2, 4);
        var line = FineDetail.PlanLine(picked, small.Size, span.Painted, span.Low, span.High, plan.FineDetailLayer);
        var baseSummary = plan.Action == ReslicePlan.Mode.Reslice && !plan.Summary.StartsWith("Sliced with this printer", StringComparison.Ordinal)
            ? plan.Summary.TrimEnd() : "";
        plan.Summary = baseSummary.Length > 0 ? baseSummary + "\n" + line : line;
        plan.FineDetailLine = line;
        plan.Action = ReslicePlan.Mode.Reslice;

        // The detail filaments go to their small heads, as moves, overriding any other move there.
        var all = moves != null ? new Dictionary<int, int>(moves) : plan.Moves != null ? new Dictionary<int, int>(plan.Moves) : new();
        foreach (var (t, target) in plan.FineDetailMoves)
        {
            all[t] = target;
            foreach (var other in all.Where(kv => kv.Key != t && kv.Value == target).Select(kv => kv.Key).ToList()) all.Remove(other);
        }
        foreach (var dup in all.GroupBy(kv => kv.Value).Where(g => g.Count() > 1).SelectMany(g => g.Skip(1).Select(kv => kv.Key)).ToList()) all.Remove(dup);
        plan.Moves = all.Count > 0 ? all : null;
    }

    static async Task<string> ResliceAsync(string original, ReslicePlan plan, string printerName, IProgress<string>? status)
    {
        var machine = plan.TargetMachine!;
        // Same project, printer profile, gcode and picked filaments as last time → reuse that slice.
        var pickKey = string.Join(",", plan.Picks.Select(p => $"{p.Tool}={p.Preset}@{Stamp(SlicerProfiles.FileOf("filament", p.Preset))}"));
        var processKey = plan.Process == null ? "" : $"{plan.Process}@{Stamp(SlicerProfiles.FileOf("process", plan.Process))}";
        var fineKey = plan.HasFineDetail
            ? $"{plan.FineDetailLayer:0.###}|{string.Join(",", plan.FineDetailMoves.OrderBy(k => k.Key).Select(k => $"{k.Key}>{k.Value}"))}|" +
              (plan.FineDetailSpan == null ? "" : $"{(plan.FineDetailSpan.Painted ? "p" : $"{plan.FineDetailSpan.Low:0.###}-{plan.FineDetailSpan.High:0.###}")}|" +
                string.Join(";", plan.FineDetailSpan.Ranges.Select(r => $"{r.Object}:{r.MinZ:0.###}-{r.MaxZ:0.###}"))) +
              (plan.Moves is { Count: > 0 } ? "|" + string.Join(",", plan.Moves.OrderBy(kv => kv.Key).Select(kv => $"{kv.Key}>{kv.Value}")) : "")
            : "";
        var key = Hash(string.Join("|", Stamp(plan.SourceProject), plan.SourcePlate.ToString(), Stamp(SlicerProfiles.FileOf("machine", machine)), Stamp(original), pickKey, processKey, NozzleSetup.Key(plan.Nozzles), fineKey));
        var dir = Path.Combine(CacheRoot, key);
        var result = Path.Combine(dir, OutName(original, printerName));
        if (File.Exists(result)) { status?.Report("Using the earlier re-slice (nothing changed since)."); return result; }

        status?.Report($"Re-slicing with {SlicerProfiles.SlicerName} for {printerName}…");
        var work = Path.Combine(dir, "work");
        Directory.CreateDirectory(work);
        try
        {
            SlicerProfiles.Reload();
            var machineFile = Path.Combine(work, "machine.json");
            var flatMachine = SlicerProfiles.Flatten("machine", machine);
            var sliceNozzles = plan.Nozzles;
            if (plan.HasFineDetail)
            {
                // Each filament is sliced for the nozzle of the head it will print on after the moves (detail on the small head).
                var perm = plan.Moves is { Count: > 0 } ? GcodeRemap.Permutation(plan.Moves) : null;
                sliceNozzles = FineDetail.SlicingNozzles(plan.Nozzles, perm);
            }
            NozzleSetup.Apply(flatMachine, sliceNozzles);
            await File.WriteAllTextAsync(machineFile, flatMachine.ToJsonString());
            var outDir = Path.Combine(work, "out");
            Directory.CreateDirectory(outDir);
            var source = plan.SourceProject!;
            if (plan.Picks.Count > 0 || plan.Process != null || plan.HasFineDetail)
            {
                // A copy of the project with the picked filaments' presets in their places (the others as they are), and
                // the picked print profile, the fine-detail process settings and height ranges.
                status?.Report(plan.HasFineDetail ? "Setting up fine detail…"
                    : plan.Process != null ? $"Setting the {plan.Process} print profile…" : $"Setting {FilamentPicks.Describe(plan.Picks)}…");
                source = Path.Combine(work, "picked.3mf");
                await Task.Run(() => WithPresets(plan.SourceProject!, source, machine, plan.Picks, plan.Process, plan));
            }
            var args = new List<string> { "--slice", plan.SourcePlate.ToString(), "--load-settings", machineFile, "--outputdir", outDir, source };

            // The slicer's log (00000.log) goes into the scratch folder.
            using var proc = Slicers.Start(work, args);
            using (var cts = new CancellationTokenSource(TimeSpan.FromMinutes(10)))
            {
                try { await proc.WaitForExitAsync(cts.Token); }
                catch (OperationCanceledException) { try { proc.Kill(true); } catch { } throw new TimeoutException($"{SlicerProfiles.SlicerName} took over 10 minutes to slice."); }
            }
            var produced = Directory.EnumerateFiles(outDir, "*.gcode").FirstOrDefault();
            if (proc.ExitCode != 0 || produced == null)
                throw new InvalidOperationException($"{SlicerProfiles.SlicerName} couldn't slice it (code {proc.ExitCode}){ExitHint(proc.ExitCode)}." +
                                                    (ProjectConverter.SlicerReason(work) is { } why ? $" {SlicerProfiles.SlicerName} said: \"{why}\"" : ""));

            var got = GcodeSettings.Read(produced);
            if (got.Printer != machine) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} sliced it with \"{got.Printer}\" instead of \"{machine}\".");
            // Never a file that would print onto a cold bed or with a cold nozzle.
            if (ProjectConverter.TemperatureProblem(ProjectConverter.GcodeSettings(produced)) is { } problem) throw new InvalidOperationException(problem);

            status?.Report("Adding the preview picture…");
            await Task.Run(() => CopyWithThumbnail(produced, original, result));
            if (plan.HasFineDetail && FineDetail.EstimatedTime(produced) is { } est)
            {
                var time = est.TotalHours >= 1 ? $"{(int)est.TotalHours}h {est.Minutes:00}m" : $"{Math.Max(1, (int)Math.Round(est.TotalMinutes))}m";
                status?.Report($"Sliced with fine detail: about {time}.");
            }
            return result;
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    /// <summary>
    /// A plate re-sliced from a newer save prints on the toolheads that project assigns, with its own filaments (the
    /// Library's filament list and any Print with moves were for the old slice). Checks each toolhead the new gcode
    /// uses has the right material loaded. Null when it does, else what's wrong.
    /// </summary>
    public static string? CheckLoaded(string gcode, PrinterViewModel printer)
    {
        var tools = new SortedSet<int>();
        var types = new List<string>();
        foreach (var line in File.ReadLines(gcode))
        {
            if (line.Length >= 2 && line[0] == 'T' && int.TryParse(line.AsSpan(1).Trim().ToString().Split(' ', ';')[0], out var t)) tools.Add(t);
            else if (line.StartsWith("; filament_type = ")) types = line[18..].Split(';').Select(x => x.Trim().Trim('"')).ToList();
        }
        if (tools.Count == 0) tools.Add(0);
        var bad = new List<string>();
        foreach (var t in tools)
        {
            var type = t < types.Count ? types[t] : "";
            if (type.Length == 0) continue;
            if (t >= printer.Tools.Count) { bad.Add($"T{t} ({type}), which this printer doesn't have"); continue; }
            var m = FilamentCheck.Compare(printer, new FilamentInfo { Tool = t, Type = type });
            if (!m.Ok) bad.Add($"{type} on T{t} (it has {m.Loaded.Text})");
        }
        return bad.Count == 0 ? null
            : $"Your saved {SlicerProfiles.SlicerName} project prints this plate with {string.Join(", ", bad)}. Load that, or change the " +
              $"filaments in {SlicerProfiles.SlicerName} and save. Nothing was sent.";
    }

    /// <summary>
    /// Writes a copy of a slicer project whose filament list has the picked presets in place of the sliced ones, and the
    /// picked print profile (<paramref name="process"/>) in place of its own when one was picked. Only what was picked
    /// changes: no picks leaves the filaments alone, no process leaves the project's own process settings alone.
    /// </summary>
    static void WithPresets(string project, string outFile, string machine, List<FilamentPicks.Pick> picks, string? process, ReslicePlan? plan = null)
    {
        JsonObject cfg;
        using (var zip = ZipFile.OpenRead(project))
        using (var r = new StreamReader(zip.GetEntry("Metadata/project_settings.config")?.Open() ?? throw new InvalidDataException("The project has no settings.")))
            cfg = JsonNode.Parse(r.ReadToEnd()) as JsonObject ?? throw new InvalidDataException("The project's settings can't be read.");
        var names = (cfg["filament_settings_id"] as JsonArray)?.Select(x => x?.ToString() ?? "").ToList() ?? new();
        foreach (var p in picks)
        {
            if (p.Tool >= names.Count) throw new InvalidOperationException($"The project has no filament {p.Tool + 1}.");
            names[p.Tool] = p.Preset;
        }
        ProjectConverter.ApplyPresets(project, outFile, cfg, machine, process ?? cfg["print_settings_id"]?.ToString() ?? "", names,
                                      doProcess: process != null, doFilaments: picks.Count > 0, keepBed: true);
        if (plan is { HasFineDetail: true, FineDetailSpan: { } span })
        {
            using var zip = ZipFile.Open(outFile, ZipArchiveMode.Update);
            var cfgEntry = zip.GetEntry("Metadata/project_settings.config") ?? throw new InvalidDataException("The project has no settings.");
            JsonObject updated;
            using (var r = new StreamReader(cfgEntry.Open())) updated = JsonNode.Parse(r.ReadToEnd()) as JsonObject ?? throw new InvalidDataException("The project's settings can't be read.");
            FineDetail.ApplyProcess(updated, plan.Nozzles);
            cfgEntry.Delete();
            using (var w = new StreamWriter(zip.CreateEntry("Metadata/project_settings.config", CompressionLevel.Optimal).Open(), new UTF8Encoding(false)))
                w.Write(updated.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            FineDetail.ApplyModelSettings(zip, plan.Nozzles);
            FineDetail.WriteRanges(zip, span.Ranges, plan.FineDetailLayer);
        }
    }

    public static string ExitHint(int code) => code switch
    {
        -2 => ": bad options",
        -3 => ": a file wasn't found",
        -5 => ": a profile couldn't be loaded",
        // -50 checked with the slicer 0.1.0-alpha.10: an object pushed off the bed gives it, with "Nothing to be sliced".
        -50 => ": no object is fully inside the printer's build area",
        -51 => ": the settings didn't pass its checks (a filament or setting that doesn't suit this printer)",
        // -52 checked with the slicer 0.1.0-alpha.10: a model bigger than the bed gives it ("Found Object … partly inside").
        -52 => ": a model is only partly inside the printer's build area (too big for the bed, or hanging off it)",
        // The slicer's general "slicing or saving the G-code failed": an empty plate is one cause of many.
        -100 => ": slicing or saving the G-code failed",
        _ => "",
    };

    /// <summary>The command-line slicer leaves out the preview picture: put the original's back so the printer and Gallery show it.</summary>
    static void CopyWithThumbnail(string produced, string original, string result)
    {
        // Every thumbnail block in the original's header (the slicer writes a few sizes).
        var thumb = new List<string>();
        using (var r = new StreamReader(original))
        {
            string? l;
            var inBlock = false;
            var block = new List<string>();
            for (var n = 0; (l = r.ReadLine()) != null && n < 50000; n++)
            {
                if (l.StartsWith("; THUMBNAIL_BLOCK_START")) { inBlock = true; block.Clear(); }
                if (inBlock) block.Add(l);
                if (l.StartsWith("; THUMBNAIL_BLOCK_END")) { inBlock = false; thumb.AddRange(block); thumb.Add(";"); continue; }
                if (!inBlock && l.Length > 0 && !l.StartsWith(";")) break;   // the G-code proper has started
            }
        }
        var tmp = result + ".part";
        using (var r = new StreamReader(produced))
        using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)) { NewLine = "\n" })
        {
            string? l;
            var hasThumb = false;
            var done = thumb.Count == 0;
            while ((l = r.ReadLine()) != null)
            {
                if (!done && l.StartsWith("; THUMBNAIL_BLOCK_START")) hasThumb = true;
                w.WriteLine(l);
                if (!done && l.StartsWith("; HEADER_BLOCK_END"))
                {
                    if (!hasThumb) { w.WriteLine(";"); foreach (var t in thumb) w.WriteLine(t); }
                    done = true;
                }
            }
        }
        File.Move(tmp, result, true);
    }

    static readonly Regex ZWord = new(@"(?<=\s)Z(-?\d*\.?\d+)", RegexOptions.Compiled);

    /// <summary>
    /// A copy with every absolute Z move after the first layer change moved by delta (start G-code and relative
    /// moves untouched), and the recorded z_offset updated.
    /// </summary>
    static string ShiftZ(string original, double delta, string printerName)
    {
        var dir = Path.Combine(CacheRoot, Hash($"{Stamp(original)}|{delta}"));
        Directory.CreateDirectory(dir);
        var result = Path.Combine(dir, OutName(original, printerName));
        if (File.Exists(result)) return result;
        var tmp = result + ".part";
        using (var r = new StreamReader(original))
        using (var w = new StreamWriter(tmp, false, new UTF8Encoding(false)) { NewLine = "\n" })
        {
            string? l;
            bool started = false, relative = false;
            while ((l = r.ReadLine()) != null)
            {
                if (!started && l.StartsWith(";LAYER_CHANGE")) started = true;
                var code = l.Split(';', 2)[0].Trim();
                if (code == "G91") relative = true;
                else if (code == "G90") relative = false;
                else if (started && !relative && code.Length > 2 && code[0] == 'G' && (code.StartsWith("G0 ") || code.StartsWith("G1 ") || code.StartsWith("G2 ") || code.StartsWith("G3 ")))
                {
                    var semi = l.IndexOf(';');
                    var head = semi >= 0 ? l[..semi] : l;
                    var tail = semi >= 0 ? l[semi..] : "";
                    head = ZWord.Replace(head, m => "Z" + Math.Round(double.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) + delta, 3).ToString("0.###", CultureInfo.InvariantCulture));
                    l = head + tail;
                }
                else if (l.StartsWith("; z_offset = "))
                {
                    var old = double.TryParse(l[13..], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ? z : 0;
                    l = "; z_offset = " + Math.Round(old + delta, 3).ToString("0.###", CultureInfo.InvariantCulture);
                }
                w.WriteLine(l);
            }
        }
        File.Move(tmp, result, true);
        return result;
    }

    /// <summary>Removes re-slices older than two weeks.</summary>
    public static void CleanupOld()
    {
        try
        {
            if (!Directory.Exists(CacheRoot)) return;
            foreach (var d in Directory.EnumerateDirectories(CacheRoot))
                if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-14))
                    try { Directory.Delete(d, true); } catch { }
        }
        catch { }
    }
}
