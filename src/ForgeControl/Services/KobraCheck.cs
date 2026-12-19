using System.Globalization;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// What a Kobra may be sent. Every print goes through it (Print window, queue, phone, Claude, generator): a gcode for
/// another printer model, for another nozzle or with more than one colour is refused, never sent with a warning.
/// </summary>
public static class KobraCheck
{
    public const string OneColour = "This printer gets single-colour prints only for now: colour changes aren't set up yet.";

    /// <summary>Why a gcode sliced for <paramref name="slicedFor"/> can't print on this Kobra, or null when it's the same model.</summary>
    public static string? ModelProblem(string? slicedFor, string? kobraModel)
    {
        var printer = (kobraModel ?? "").Trim();
        if (printer.Length == 0) return "The printer hasn't said which model it is yet, so this can't be checked against it. Try again when it's connected.";
        var sliced = (slicedFor ?? "").Trim();
        if (sliced.Length == 0) return $"This file doesn't say which printer it was sliced for. Slice it for the {printer} first.";
        // The whole name: "Anycubic Kobra S1 Max" has a bigger bed than "Anycubic Kobra S1".
        return string.Equals(sliced, printer, StringComparison.OrdinalIgnoreCase) ? null
            : $"This was sliced for the {sliced}, not the {printer}. Slice it for the {printer} first.";
    }

    /// <summary>The printer model a gcode was sliced for: its printer_model, else the model in its printer preset's name.</summary>
    public static string? ModelOf(IReadOnlyDictionary<string, string> settings) =>
        (settings.GetValueOrDefault("printer_model") ?? "").Trim().Trim('"') is { Length: > 0 } m ? m
        : SlicerProfiles.KobraModel(null, (settings.GetValueOrDefault("printer_settings_id") ?? "").Trim().Trim('"'));

    /// <summary>Checks a gcode against a Kobra (safe off the UI thread; the model and nozzle are read before).</summary>
    public static NozzleVerdict Check(string gcode, string? kobraModel, Nozzle? nozzle)
    {
        var settings = ProjectConverter.GcodeSettings(gcode);
        if (ModelProblem(ModelOf(settings), kobraModel) is { } other) return new(other, null);
        var used = NozzleCheck.UsedTools(gcode);
        if (used.Count > 1) return new(OneColour, null);
        // One nozzle for every tool (T3 is an ACE slot, not a fourth head), and not every slicer writes its flow type.
        var first = (settings.GetValueOrDefault("nozzle_diameter") ?? "").Split(',')[0].Trim().Trim('"');
        if (!double.TryParse(first, NumberStyles.Float, CultureInfo.InvariantCulture, out var size) || size <= 0)
            return new(null, "The gcode doesn't say which nozzle it was sliced for; check the printer's nozzle before printing.");
        var sliced = new Nozzle(size, false);
        if (nozzle == null) return new(null, $"The printer's nozzle is unknown; check it is the {sliced.Text} the gcode was sliced for.");
        return sliced.SameSize(nozzle) ? new(null, null)
            : new($"This was sliced for a {sliced.Name} nozzle, but the printer has a {nozzle.Name}. Re-slice it, or change the nozzle.", null);
    }

    /// <summary>Why this Library plate can't print on this Kobra as it was sliced (model only), or null. Null for a U1.</summary>
    public static string? PlateProblem(ProjectInfo project, int plate, PrinterViewModel printer)
    {
        if (!printer.IsKobra) return null;
        var gcode = project.PlateGcode(plate);
        return System.IO.File.Exists(gcode) ? ModelProblem(ModelOf(ProjectConverter.GcodeSettings(gcode)), printer.KobraModel) : null;
    }
}
