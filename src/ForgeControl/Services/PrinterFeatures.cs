namespace ForgeControl.Services;

/// <summary>The kind of printer: a Snapmaker U1 (MultiACE) or an Anycubic Kobra on Rinkhals.</summary>
public static class PrinterKind
{
    public const string U1 = "u1";
    public const string Kobra = "kobra";

    public static bool IsKobra(string? kind) => string.Equals(kind, Kobra, StringComparison.OrdinalIgnoreCase);
    public static bool IsU1(string? kind) => !IsKobra(kind);

    public static string Normalize(string? kind) => IsKobra(kind) ? Kobra : U1;

    /// <summary>The name the settings editor and the printer report show.</summary>
    public static string Label(string? kind) => IsKobra(kind) ? "Anycubic Kobra (Rinkhals)" : "Snapmaker U1 (MultiACE)";
}

/// <summary>What a printer offers, from its kind and the objects it lists once the link is up.</summary>
public sealed record PrinterFeatures(bool MultiAce, bool Ace, bool WebRtcCamera, bool Calibration, bool NozzleCheck,
                                     bool Console, bool Macros, bool Files, bool History, bool ExcludeObject)
{
    public static PrinterFeatures From(string? kind, IEnumerable<string>? objects)
    {
        var u1 = PrinterKind.IsU1(kind);
        var set = objects as IReadOnlySet<string> ?? new HashSet<string>(objects ?? Array.Empty<string>(), StringComparer.Ordinal);
        return new(
            // A U1 whose object list isn't known yet (or couldn't be read) keeps MultiACE, as before Job 16.
            MultiAce: u1 && (objects == null || set.Contains("ace")),
            Ace: !u1 && set.Contains("mmu"),
            WebRtcCamera: u1,
            Calibration: u1,
            NozzleCheck: true,   // Job 17: a Kobra checks the plate's nozzle too (the S1 stops a 0.2 file on a 0.4)
            Console: true,
            Macros: true,
            Files: true,
            History: true,
            // Klipper's exclude_object (skipping a part of a running print): a U1 that lists it (a Kobra gets no skip button).
            ExcludeObject: u1 && objects != null && set.Contains("exclude_object"));
    }
}
