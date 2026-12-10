namespace ForgeControl.Services;

/// <summary>A drying suggestion: temperature, hours, and the material that set the temperature (when they differ).</summary>
public sealed record DryingAdvice(int Temp, int Hours, string? LimitedBy, IReadOnlyList<string> Materials);

/// <summary>
/// How to dry what's in an ACE. Each material has its usual temperature and time; with several in one unit, the
/// temperature is the lowest of them (a hotter one would soften the others) and the time the longest.
/// </summary>
public static class DryingGuide
{
    static (int Temp, int Hours) For(string material) => ProjectConverter.MaterialOf(material).ToUpperInvariant() switch
    {
        "PLA" => (50, 4),
        "PETG" or "PCTG" or "HIPS" => (60, 6),
        "ABS" or "ASA" => (65, 6),
        "TPU" or "TPE" => (50, 6),
        "PA" or "PC" or "PA6" or "PA12" or "NYLON" or "PET" => (70, 8),
        "PVA" or "BVOH" => (50, 6),
        _ => (50, 4),
    };

    /// <summary>Advice for these loaded materials ("PLA Silk", "PETG"…), or null when there are none.</summary>
    public static DryingAdvice? Advise(IEnumerable<string> materials)
    {
        var mats = materials.Where(m => m.Length > 0).Select(m => ProjectConverter.MaterialOf(m)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (mats.Count == 0) return null;
        var each = mats.Select(m => (Material: m, Value: For(m))).ToList();
        var temp = each.Min(x => x.Value.Temp);
        var hours = each.Max(x => x.Value.Hours);
        var limited = each.Select(x => x.Value.Temp).Distinct().Count() > 1 ? each.First(x => x.Value.Temp == temp).Material : null;
        return new DryingAdvice(temp, hours, limited, mats);
    }
}
