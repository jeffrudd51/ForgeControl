using System.Globalization;

namespace ForgeControl.Services;

/// <summary>What a waiting plate needs of one filament. Spool: the tag code of the spool it will print from, when that's known.</summary>
public sealed record ShopNeed(string Material, string Name, string Color, double Grams, string Plate, string? Spool = null);

/// <summary>State: "buy" (not enough for the queue), "soon" (running low) or "unknown" (no tracked spool of it).</summary>
public sealed record ShopRow(string State, string Name, string Material, string Brand, string Subtype, string Color, double Need, double Have, string Why, List<string> Plates);

public sealed record ShopList(List<ShopRow> Rows, double Needed, int Plates);

/// <summary>The shopping list: what the queue will use against what's left on the tracked spools, by brand, material and color.</summary>
public static class ShoppingList
{
    /// <summary>One filament, however many spools of it there are.</summary>
    sealed class Kind
    {
        public required SpoolRecord First;
        public readonly List<SpoolRecord> Spools = new();
        public readonly List<ShopNeed> Needs = new();
        public double Have => Spools.Sum(s => s.Grams);
    }

    public static ShopList Build(IReadOnlyList<ShopNeed> needs, IReadOnlyList<SpoolRecord> spools)
    {
        var kinds = new List<Kind>();
        foreach (var s in spools)
        {
            var k = kinds.FirstOrDefault(k => Same(k.First, s));
            if (k == null) kinds.Add(k = new Kind { First = s });
            k.Spools.Add(s);
        }
        var unknown = new List<List<ShopNeed>>();
        foreach (var n in needs.Where(n => n.Grams > 0))
        {
            var k = (n.Spool != null ? kinds.FirstOrDefault(k => k.Spools.Any(s => string.Equals(s.Code, n.Spool, StringComparison.OrdinalIgnoreCase))) : null) ?? Nearest(kinds, n);
            if (k != null) { k.Needs.Add(n); continue; }
            var u = unknown.FirstOrDefault(u => Material(u[0].Material) == Material(n.Material) && u[0].Name == n.Name && Gap(u[0].Color, n.Color) < Close);
            if (u == null) unknown.Add([n]); else u.Add(n);
        }

        var rows = new List<ShopRow>();
        foreach (var k in kinds)
        {
            double need = k.Needs.Sum(n => n.Grams), left = k.Have - need;
            var one = k.First;
            string? state = null, why = "";
            if (left < 0) (state, why) = ("buy", $"The queue needs about {G(need)} and {G(k.Have)} is left: {G(-left)} short.");
            else if (need > 0 && left < one.SizeG * 0.1) (state, why) = ("soon", $"The queue leaves about {G(left)}.");
            else if (k.Spools.All(s => s.Low)) (state, why) = ("soon", $"{G(k.Have)} left{(need > 0 ? $", and the queue uses {G(need)} of it" : "")}.");
            if (state != null) rows.Add(new(state, one.Name, one.Material, one.Brand, one.Subtype, Hash(one.Color), need, k.Have, why, Plates(k.Needs)));
        }
        foreach (var u in unknown)
            rows.Add(new("unknown", u[0].Name.Length > 0 ? u[0].Name : u[0].Material, u[0].Material, "", "", Hash(u[0].Color), u.Sum(n => n.Grams), 0,
                $"The queue needs about {G(u.Sum(n => n.Grams))}, and no tracked spool matches it.", Plates(u)));
        return new(rows.OrderBy(r => r.State switch { "buy" => 0, "unknown" => 1, _ => 2 }).ThenByDescending(r => r.Need - r.Have).ToList(),
                   needs.Sum(n => n.Grams), needs.Select(n => n.Plate).Distinct().Count());
    }

    static List<string> Plates(List<ShopNeed> needs) => needs.Select(n => n.Plate).Distinct().ToList();

    static bool Same(SpoolRecord a, SpoolRecord b) =>
        SpoolBook.FilamentKey(a.Brand, a.Material, a.Subtype) == SpoolBook.FilamentKey(b.Brand, b.Material, b.Subtype) && Gap(a.Color, b.Color) < 12;

    const double Close = 60;

    /// <summary>The filament of that material whose color is nearest, if it's near at all.</summary>
    static Kind? Nearest(List<Kind> kinds, ShopNeed n) =>
        kinds.Where(k => Material(k.First.Material) == Material(n.Material)).Select(k => (k, Gap(k.First.Color, n.Color)))
             .Where(x => x.Item2 < Close).OrderBy(x => x.Item2).ThenByDescending(x => x.k.Have).Select(x => x.k).FirstOrDefault();

    static string Material(string t) => ProjectConverter.MaterialOf(t);

    static double Gap(string a, string b)
    {
        static int[]? Rgb(string h) => h.TrimStart('#') is { Length: >= 6 } s && int.TryParse(s[..6], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)
            ? [v >> 16, v >> 8 & 255, v & 255] : null;
        return Rgb(a) is { } x && Rgb(b) is { } y ? Math.Sqrt(x.Zip(y, (p, q) => (double)(p - q) * (p - q)).Sum()) : 999;
    }

    static string Hash(string c) => c.StartsWith('#') ? c : "#" + c;
    static string G(double g) => g >= 1000 ? $"{g / 1000:0.0#} kg" : $"{g:0} g";

    /// <summary>The list as plain text, to paste into a message or a note.</summary>
    public static string Text(ShopList list) => string.Join("\n", list.Rows.Select(r =>
        $"{(r.State == "soon" ? "Soon: " : "")}{r.Name} ({r.Color}): {r.Why}"));
}
