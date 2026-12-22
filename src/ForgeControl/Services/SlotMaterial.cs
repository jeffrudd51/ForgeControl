using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// PLA+ in the slot's Material list. The printer and MultiACE only know base materials, so "PLA+ 2.0" is told to them as
/// PLA with the type "Plus 2.0": loading, tags and the match with a slicer preset all go by the base material.
/// </summary>
public static class SlotMaterial
{
    /// <summary>The PLA+ choices, listed right after PLA.</summary>
    public static readonly string[] Plus = { "PLA+", "PLA+ 2.0" };

    /// <summary>A material list with the PLA+ choices after PLA.</summary>
    public static List<string> WithPlus(IEnumerable<string> materials)
    {
        var list = materials.Where(m => !Plus.Contains(m, StringComparer.OrdinalIgnoreCase)).ToList();
        var pla = list.FindIndex(m => m.Equals("PLA", StringComparison.OrdinalIgnoreCase));
        list.InsertRange(pla + 1, Plus);
        return list;
    }

    /// <summary>"PLA+ 2.0" (also "PLA 2.0+", "PLA Plus 2.0") → PLA, "Plus 2.0", keeping a type that says more ("Silk").
    /// Any other material is returned as it is.</summary>
    public static (string Material, string Subtype) Split(string material, string subtype)
    {
        material = material.Trim();
        subtype = subtype.Trim();
        var m = Regex.Match(material, @"^PLA\s*(?:(?:\+|PLUS)\s*(?<v>\d+(?:\.\d+)?)?|(?<v>\d+(?:\.\d+)?)\s*(?:\+|PLUS))$", RegexOptions.IgnoreCase);
        if (!m.Success) return (material, subtype);
        var plus = m.Groups["v"].Success ? "Plus " + m.Groups["v"].Value : "Plus";
        // A plain type, or another Plus one, is replaced; "Silk" stays in front.
        var rest = Regex.Replace(subtype, @"\b(?:Basic|Plus(?:\s+\d+(?:\.\d+)?)?)(?=\s|$)", " ", RegexOptions.IgnoreCase);
        rest = Regex.Replace(rest, @"\s+", " ").Trim();
        return ("PLA", rest.Length > 0 ? $"{rest} {plus}" : plus);
    }
}
