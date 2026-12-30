using System.Text.Json.Nodes;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// MultiACE keeps a slot tied to its last spool until it reads the new one's tag. Until then a save or a "how full" in
/// that slot must not land on the old spool's record.
/// </summary>
public static class SlotSpool
{
    /// <summary>The slot's tag is plainly another spool's than the one the slot is still tied to: both chips are known, and differ.</summary>
    public static bool IsAnother(JsonObject? bound, string? slotChip) =>
        slotChip is { Length: > 0 } && SpoolBook.OwnCode(slotChip)
        && SpoolBook.Codes(J.Str(bound?["sku"])).Where(SpoolBook.OwnCode).ToList() is { Count: > 0 } chips
        && !chips.Contains(slotChip, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// The spool in the slot may be another one than <paramref name="bound"/>. With the slot's chip known, the chips
    /// decide; without it, what the slot is said to hold. A spool record with no chip of its own belongs to the slot.
    /// </summary>
    public static bool MayBeAnother(JsonObject? bound, string slotChip, string material, string brand, string subtype, string color)
    {
        if (bound == null) return false;
        var chips = SpoolBook.Codes(J.Str(bound["sku"])).Where(SpoolBook.OwnCode).ToList();
        if (chips.Count == 0) return false;
        if (slotChip.Length > 0) return !chips.Contains(slotChip, StringComparer.OrdinalIgnoreCase);
        static string Type(string? s) => s?.Trim() is { Length: > 0 } t && !t.Equals("Basic", StringComparison.OrdinalIgnoreCase) ? t : "";
        static bool Same(string? a, string? b) => string.Equals(a?.Trim() ?? "", b?.Trim() ?? "", StringComparison.OrdinalIgnoreCase);
        return !Same(J.Str(bound["material"]), material) || !Same(J.Str(bound["vendor"]), brand)
               || !Same(Type(J.Str(bound["subtype"])), Type(subtype)) || !Same(J.Str(bound["color"])?.TrimStart('#'), color.TrimStart('#'));
    }
}
