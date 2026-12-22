using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>What a slot should say for a spool of this slicer filament preset.</summary>
public sealed record SlotLabel(string Material, string Brand, string Subtype, string? Color);

/// <summary>
/// Turns a slicer filament preset into the slot's label (material, brand, type, colour), so what the printer says is in a
/// slot matches what you slice with: "Flashforge HS PLA Aurora (Claude 2026-11-03)" → PLA · Flashforge · High Speed
/// Aurora. The colour only when the preset has one.
/// </summary>
public static class PresetLabel
{
    public static SlotLabel For(string preset)
    {
        var flat = SlicerProfiles.Flatten("filament", preset);
        static string? First(JsonNode? n) => n is JsonArray a ? a.FirstOrDefault()?.ToString() : n?.ToString();
        var material = ProjectConverter.MaterialOf(First(flat["filament_type"]) ?? SlicerProfiles.FilamentType(preset));
        var brand = First(flat["filament_vendor"]) is { Length: > 0 } v ? v : "Generic";
        var color = new[] { First(flat["filament_colour"]), First(flat["default_filament_colour"]) }
            .FirstOrDefault(c => c is { Length: >= 7 } && c.StartsWith('#'));
        return new SlotLabel(material, brand, Subtype(SlicerProfiles.Pretty(preset), brand, material), color?[..7].ToUpperInvariant());
    }

    /// <summary>The type from the preset's name: without the brand, the material, notes in brackets and "@printer";
    /// "HS" spelled out. Nothing left = Basic.</summary>
    public static string Subtype(string name, string brand, string material)
    {
        var s = Regex.Replace(name, @"\([^)]*\)", " ");                       // (Claude 2026-11-03)
        s = Regex.Replace(s, @"@.*$", " ");                                  // @U1 0.4 nozzle
        foreach (var word in brand.Split(' ', StringSplitOptions.RemoveEmptyEntries).Append("Generic"))
            s = Regex.Replace(s, $@"\b{Regex.Escape(word)}\b", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, $@"\b{Regex.Escape(material)}\+", " Plus ", RegexOptions.IgnoreCase);   // PLA+ 2.0 → Plus 2.0
        s = Regex.Replace(s, $@"\b{Regex.Escape(material)}\b", " ", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\bHS\b", "High Speed", RegexOptions.IgnoreCase);
        s = Regex.Replace(s, @"\s+", " ").Trim(' ', '-', '_');
        return s.Length > 0 ? s : "Basic";
    }
}
