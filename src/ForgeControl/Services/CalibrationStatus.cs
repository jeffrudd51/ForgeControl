using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>Which of the wizard's steps are done for a filament preset.</summary>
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
        WizardStep.Fit => FitTest.NoteKey,   // a note only: its values live in the process presets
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
}
