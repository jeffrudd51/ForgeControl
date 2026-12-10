using System.Globalization;
using System.Text.Json.Nodes;
using System.Windows;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// What filament costs: each tracked spool's price (what it cost, spread over its size), else the default price per kg
/// set on the Spools tab. Prints are costed from the spools they printed from.
/// </summary>
public static class Costing
{
    static List<SpoolRecord> _fromServer = new();

    /// <summary>The spool list: the server's own, or (on a client) the last one it sent.</summary>
    static IEnumerable<SpoolRecord> Spools =>
        App.Settings.IsClient ? _fromServer : (IEnumerable<SpoolRecord>?)App.Spools?.All ?? Array.Empty<SpoolRecord>();

    /// <summary>A client got the spool list from its server: use its prices.</summary>
    public static void Note(List<SpoolRecord> spools) => _fromServer = spools;

    /// <summary>On a client, fetch the spool list (for its prices) if it hasn't been yet.</summary>
    public static async Task EnsureAsync()
    {
        if (!App.Settings.IsClient || _fromServer.Count > 0) return;
        try { _fromServer = await HubClient.SpoolsAsync(); } catch { /* the default price does */ }
    }

    /// <summary>The default price per gram (Spools tab: price per kg for spools without one).</summary>
    public static double DefaultPerGram => Math.Max(0, App.Settings.FilamentPricePerKg) / 1000;

    /// <summary>This spool's price per gram, when it has a price.</summary>
    public static double? PerGram(SpoolRecord? s) => s is { Price: > 0, SizeG: > 0 } ? s.Price / s.SizeG : null;

    /// <summary>Per gram for what's on this toolhead now: its tracked spool's price, else the default.</summary>
    public static double PerGramFor(PrinterViewModel? p, int head)
    {
        if (p?.SpoolCodeFor(head) is { } code
            && PerGram(Spools.FirstOrDefault(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase))) is { } g)
            return g;
        return DefaultPerGram;
    }

    /// <summary>Per gram on average: the priced spools (weighted by size), else the default. For prints with no spool known.</summary>
    public static double AveragePerGram
    {
        get
        {
            var priced = Spools.Where(s => PerGram(s) != null).ToList();
            return priced.Count == 0 ? DefaultPerGram : priced.Sum(s => s.Price) / priced.Sum(s => s.SizeG);
        }
    }

    /// <summary>A print's filament cost, from the spools on the heads it printed on (sliced tool → head in <paramref name="moves"/>).</summary>
    public static double ForPrint(PrinterViewModel? p, IEnumerable<FilamentInfo> filaments, IReadOnlyDictionary<int, int>? moves = null) =>
        Math.Round(filaments.Sum(f => f.WeightG * PerGramFor(p, moves != null && moves.TryGetValue(f.Tool, out var h) ? h : f.Tool)), 2);

    /// <summary>The printer with this name on this PC, or null.</summary>
    public static PrinterViewModel? Printer(string name) =>
        (Application.Current as App)?.Printers.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    /// <summary>"$0.90", "$12.40": money in this PC's currency.</summary>
    public static string Money(double amount) => amount.ToString("C2", CultureInfo.CurrentCulture);

    /// <summary>What a print cost as recorded, or an estimate from its plate's weight at the average price.</summary>
    public static double Of(HistoryEntry h, PlateInfo? plate) => h.Cost ?? Grams(plate) * AveragePerGram;

    /// <summary>A plate's filament weight: its saved total, or (older plates) the sum of its filaments.</summary>
    public static double Grams(PlateInfo? plate) =>
        plate == null ? 0 : plate.WeightG > 0 ? plate.WeightG : plate.Filaments.Sum(f => f.WeightG);
}
