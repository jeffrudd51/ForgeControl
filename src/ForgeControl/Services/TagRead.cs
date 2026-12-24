using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// Whether a tag read worked. MultiACE 2.01 can answer "no tag read" (tag_op.result) for a read that did find the tag
/// and put it on the slot. Its console names the tag it read, so that and the slot's own tag decide when it says no.
/// </summary>
public sealed partial class TagRead
{
    // "[multiACE] rc522: openspool tag: PLA  (sku -, UID 04A1B2C3D4E5F6)"
    [GeneratedRegex(@"rc522: \S+ tag: .*\bUID ([0-9A-Fa-f]{8,20})\)")]
    private static partial Regex TagLine();

    /// <summary>The tag the console named last since this read began, or null.</summary>
    public string? Uid { get; private set; }

    public void Line(string line)
    {
        if (TagLine().Match(line) is { Success: true } m) Uid = m.Groups[1].Value.ToUpperInvariant();
    }

    /// <summary>True if the tag the console named is the one now on this slot (not a neighbour's, or one from before).</summary>
    public bool IsOn(JsonObject? ace, int unit, int slot)
    {
        if (Uid == null) return false;
        var u = (ace?["aces"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(x => (int)(J.Num(x["idx"]) ?? -1) == unit);
        var s = (u?["slots"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(x => (int)(J.Num(x["index"]) ?? -1) == slot);
        return (int)(J.Num(s?["rfid"]) ?? 0) == 2 && string.Equals(J.Str(s?["uid"]), Uid, StringComparison.OrdinalIgnoreCase);
    }
}
