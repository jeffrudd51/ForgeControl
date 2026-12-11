using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>A printer's calibration at a glance (the line under its toolheads on the card).</summary>
/// <param name="Text">What's done or still to do, in a few words.</param>
/// <param name="AllGood">Every loaded spool's preset is calibrated, and (on the PC that runs the printers) the first layer and toolheads.</param>
/// <param name="Head">The first toolhead whose spool still needs calibrating, or null.</param>
/// <param name="PrinterSide">Only the printer's own calibration (first layer, toolheads) is left.</param>
public sealed record CalibrationSummary(string Text, bool AllGood, int? Head, bool PrinterSide);

public static class CalibrationStatus
{
    /// <summary>The preset setting each step saves.</summary>
    public static string KeyOf(WizardStep s) => s switch
    {
        WizardStep.Temperature => "nozzle_temperature",
        WizardStep.Flow => "filament_flow_ratio",
        WizardStep.PressureAdvance => "pressure_advance",
        WizardStep.Retraction => "filament_retraction_length",
        // Fine flow sets the same setting as Flow, but is a step of its own: see NoteKeyOf.
        WizardStep.FlowFine => "filament_flow_ratio",
        WizardStep.Ironing => "filament_ironing_flow",
        WizardStep.Cooling => "overhang_fan_speed",
        _ => "filament_max_volumetric_speed",
    };

    /// <summary>
    /// The key a step's note uses in filament_notes. Fine flow saves the same setting as Flow, so it gets a line of its
    /// own: a note under the setting's own key is Flow's, and must not count as fine flow done (nor the other way round).
    /// </summary>
    public static string NoteKeyOf(WizardStep s) =>
        s == WizardStep.FlowFine ? "filament_flow_ratio (fine)" : KeyOf(s);

    /// <summary>
    /// The note a step's saved result or kept value left in the preset (which test, where, when), or null. Flow's
    /// note is not taken for fine flow's, and the other way round (see <see cref="NoteKeyOf"/>).
    /// </summary>
    public static string? NoteOf(WizardStep s, JsonObject? flat) =>
        NotesOf(flat).FirstOrDefault(l => l.StartsWith(NoteKeyOf(s) + ":", StringComparison.Ordinal));

    /// <summary>
    /// A step marked done by keeping the value the preset already had (Mark done), not by a test: its note says so. The
    /// wizard shows "kept" for those, so a kept default is never taken for a tested value.
    /// </summary>
    public static bool Kept(WizardStep s, JsonObject? flat) =>
        NoteOf(s, flat)?.Contains("(kept the preset's value", StringComparison.OrdinalIgnoreCase) == true;

    /// <summary>
    /// The wizard's steps done for this preset: saved on this PC, or noted in the preset itself (so a preset calibrated
    /// on another PC counts too).
    /// </summary>
    /// <param name="saved">The saved results, when the caller already has them (the wizard reads them once per refresh).</param>
    public static HashSet<WizardStep> Done(string preset, JsonObject? flat, Dictionary<CalibrationKind, DateTime>? saved = null)
    {
        var kinds = saved ?? Calibration.DoneFor(preset);
        var notes = NotesOf(flat);
        return CalibrationWizard.Steps.Where(s => kinds.ContainsKey(CalibrationWizard.KindOf(s))
                                                  || notes.Any(l => l.StartsWith(NoteKeyOf(s) + ":", StringComparison.Ordinal)))
                                      .ToHashSet();
    }

    /// <summary>
    /// The first row of the preset's fan setting that switches the overhang and bridge fan off, with the nozzle that row
    /// is for, or null when every row has it on. A kept fan speed would do nothing on a toolhead with that nozzle.
    /// The list has one entry per nozzle type the preset covers ("Direct Drive Standard", "Direct Drive High Flow"),
    /// not one per toolhead, so its row number is not a T number and must not be shown as one. A plain value covers
    /// every nozzle; a missing setting, or an empty list, is on (that is the slicer's own default).
    /// </summary>
    public static (int Row, string Nozzle)? CoolingFanOff(JsonObject? flat)
    {
        var n = flat?["enable_overhang_bridge_fan"];
        if (n == null) return null;
        var a = n as JsonArray;
        if (a is { Count: 0 }) return null;
        if (a == null) return (n.ToString() ?? "").Trim() == "1" ? null : (0, "");   // one value for every nozzle
        for (var i = 0; i < a.Count; i++)
            if ((a[i]?.ToString() ?? "").Trim() != "1") return (i, NozzleName(flat, i));
        return null;
    }

    /// <summary>The nozzle a preset's row is for: "High Flow" from "Direct Drive High Flow", or "" if it isn't named.</summary>
    public static string NozzleName(JsonObject? flat, int row)
    {
        // The names cover one row per nozzle type the preset has; the fan setting can have more rows than that.
        if (row < 0 || flat?["filament_extruder_variant"] is not JsonArray a || row >= a.Count) return "";
        return a[row]?.ToString() is { Length: > 0 } v ? Regex.Replace(v, "^Direct Drive ", "").Trim() : "";
    }

    static string[] NotesOf(JsonObject? flat)
    {
        var n = flat?["filament_notes"];
        var text = n is JsonArray a ? a.FirstOrDefault()?.ToString() : n?.ToString();
        return (text ?? "").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).ToArray();
    }

    /// <summary>The required steps (not the optional ones).</summary>
    public static int Required => CalibrationWizard.Steps.Count(s => !CalibrationWizard.Optional(s));

    /// <summary>
    /// Puts it together. <paramref name="presets"/>: each loaded head with its spool's name and the preset picked for it
    /// (null when none fits), that preset's done steps, and how many of those were kept from the preset rather than
    /// tested. <paramref name="zDone"/> / <paramref name="aligned"/>: null when not known here (a client doesn't run
    /// the printer's own calibration).
    /// </summary>
    public static CalibrationSummary Summarize(IReadOnlyList<(int Head, string Spool, string? Preset, HashSet<WizardStep> Done, int Kept)> presets,
                                               bool? zDone, bool? aligned)
    {
        // One line under the tiles: one spool by name, more as a count with their toolheads.
        var todo = new List<string>();
        var heads = new List<int>();
        foreach (var (h, spool, preset, done, kept) in presets)
        {
            // Kept apart: a value kept from the preset is not a test, so a preset with nothing printed is never
            // called calibrated.
            var tested = done.Count(s => !CalibrationWizard.Optional(s)) - kept;
            if (preset != null && tested >= Required) continue;
            heads.Add(h);
            todo.Add(preset == null ? $"T{h} {spool} (no preset)"
                    : tested == 0 && kept == 0 ? $"T{h} {spool}"
                    : kept == 0 ? $"T{h} {spool} ({tested} of {Required} tested)"
                    : $"T{h} {spool} ({tested} of {Required} tested, {kept} kept)");
        }
        var parts = new List<string>();
        if (todo.Count == 1) parts.Add(todo[0]);
        else if (todo.Count > 1) parts.Add($"{todo.Count} spools ({string.Join(", ", heads.Select(h => $"T{h}"))})");
        if (zDone == false) parts.Add("first layer");
        if (aligned == false) parts.Add("toolheads");

        if (parts.Count == 0)
            return new(presets.Count == 0 ? "Calibrated (no spools loaded)" : "Calibrated: every loaded spool" + (zDone == true ? ", first layer and toolheads" : ""),
                       true, null, false);
        return new("To calibrate: " + string.Join(" · ", parts), false, heads.Count > 0 ? heads[0] : null, todo.Count == 0);
    }

    /// <summary>The printer's summary now.</summary>
    public static CalibrationSummary For(PrinterViewModel p, bool client)
    {
        var heads = new List<(int, string, string?, HashSet<WizardStep>, int)>();
        var count = p.Tools.Count > 0 ? p.Tools.Count : 0;
        for (var h = 0; h < count; h++)
        {
            var loaded = FilamentCheck.LoadedFor(p, h);
            if (loaded.Empty) continue;
            var preset = FilamentPicks.PresetFor(loaded);
            JsonObject? flat = null;
            if (preset != null)
                try { flat = SlicerProfiles.Flatten("filament", preset); }
                catch (Exception e) { Log.Warn($"Calibration: couldn't read the preset {preset}", e); }
            var done = preset != null ? Done(preset, flat) : new HashSet<WizardStep>();
            heads.Add((h, loaded.Text, preset, done, done.Count(s => !CalibrationWizard.Optional(s) && Kept(s, flat))));
        }
        bool? z = client ? null : Calibration.Jobs().Any(j => j.Kind == CalibrationKind.ZOffset && j.Saved != null && j.Printer == p.Name);
        bool? aligned = client ? null : App.Settings.ToolheadsAligned.ContainsKey(p.Name);
        return Summarize(heads, z, aligned);
    }
}
