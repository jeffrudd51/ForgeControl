using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>
/// The Make window's small decisions, apart from the window so they can be tested: which process a make starts with,
/// what a filament preset still needs calibrated, and how tall a lithophane comes out.
/// </summary>
public static class MakeChoices
{
    public const string StandardProcess = "0.20 Standard @Snapmaker U1 (0.4 nozzle)";

    /// <summary>
    /// The process to pick when the window opens: the last one used for this make (when it is still installed), else
    /// fine for a lithophane (0.12, or 0.16 when that is what this PC has) and standard for everything else.
    /// </summary>
    public static string FirstProcess(GeneratorKind kind, IEnumerable<string> names, string? last)
    {
        var all = names.ToList();
        if (last is { Length: > 0 } && all.Contains(last)) return last;
        if (kind == GeneratorKind.Lithophane)
        {
            // The app's own Help says 0.2 mm shows a picture well; 0.08 Extra Fine takes 5½ hours for a 120 mm panel.
            var fine = all.FirstOrDefault(n => n.StartsWith("0.12", StringComparison.Ordinal))
                       ?? all.FirstOrDefault(n => n.StartsWith("0.16", StringComparison.Ordinal));
            if (fine != null) return fine;
        }
        // The card sets its own layers; the finest process's careful speeds suit them.
        if (kind == GeneratorKind.ColorCard && all.FirstOrDefault(n => n.StartsWith("0.08", StringComparison.Ordinal)) is { } finest) return finest;
        // Yours, or ForgeControl's own "0.20 Standard" (the first in the list is 0.08 Extra Fine: hours longer).
        return all.Contains(StandardProcess) ? StandardProcess
            : all.FirstOrDefault(n => n.StartsWith("0.20 Standard", StringComparison.Ordinal))
              ?? all.FirstOrDefault(n => n.StartsWith("0.20", StringComparison.Ordinal)) ?? all.FirstOrDefault() ?? StandardProcess;
    }

    /// <summary>
    /// What a filament preset has not had calibrated yet, for the line under it: "Not calibrated: flow, pressure
    /// advance." An empty text when every required step is done.
    /// </summary>
    public static string NotCalibratedText(HashSet<WizardStep> done)
    {
        var missing = CalibrationWizard.Steps
            .Where(s => !CalibrationWizard.Optional(s) && !done.Contains(s))
            .Select(s => CalibrationWizard.Title(s).ToLowerInvariant())
            .ToList();
        return missing.Count == 0 ? "" : "Not calibrated: " + string.Join(", ", missing) + ".";
    }

    /// <summary>
    /// A lithophane's height for a picture of this shape, using the same limits as <c>Lithophane.Make</c>: 40 to
    /// 260 mm tall, keeping the picture's proportions.
    /// </summary>
    public static double PanelHeight(double widthMm, int pictureWidth, int pictureHeight)
    {
        if (pictureWidth <= 0 || pictureHeight <= 0) return 0;
        double w = widthMm, h = widthMm * pictureHeight / pictureWidth;
        if (h > 260) { w *= 260 / h; h = 260; }
        if (h < 40) { w *= 40 / h; h = 40; }
        if (w > 300) { h *= 300 / w; w = 300; }
        return h;
    }
}
