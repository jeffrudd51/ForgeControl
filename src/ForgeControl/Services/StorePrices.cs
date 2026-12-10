namespace ForgeControl.Services;

/// <summary>
/// A spool's "Find price": Amazon searched for that filament in the browser, so today's price is one look away.
/// </summary>
public static class StorePrices
{
    /// <summary>Amazon's search for this filament ("Anycubic PLA Silk filament 1.75mm"), or null without a material.</summary>
    public static string? SearchUrl(string brand, string material, string subtype)
    {
        if (string.IsNullOrWhiteSpace(material)) return null;
        var b = brand.Trim() is { Length: > 0 } x && !x.Equals("Generic", StringComparison.OrdinalIgnoreCase) ? x + " " : "";
        var kind = subtype.Trim() is { Length: > 0 } k && !k.Equals("Basic", StringComparison.OrdinalIgnoreCase) ? " " + k : "";
        return "https://www.amazon.com/s?k=" + Uri.EscapeDataString($"{b}{material.Trim()}{kind} filament 1.75mm");
    }
}
