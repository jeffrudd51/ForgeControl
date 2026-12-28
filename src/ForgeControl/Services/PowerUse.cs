using System.Globalization;

namespace ForgeControl.Services;

/// <summary>
/// What the printers' electricity comes to. An estimate from the hours printed: Snapmaker gives about 127 W for a U1 while
/// it prints. A hot bed or a chamber takes more, a small PLA print less. The ACEs' dryers aren't in it: nothing measures them.
/// </summary>
public static class PowerUse
{
    public const double PrintingWatts = 127;

    public static double Kwh(double printSeconds) => Math.Max(0, printSeconds) / 3600 * PrintingWatts / 1000;

    /// <summary>The electricity's cost, or null while no price is set.</summary>
    public static double? Cost(double printSeconds, double perKwh) => perKwh > 0 ? Kwh(printSeconds) * perKwh : null;

    public static string KwhText(double kwh) => kwh >= 100 ? $"{kwh:N0} kWh" : kwh >= 10 ? $"{kwh:0} kWh" : $"{kwh:0.0} kWh";

    /// <summary>
    /// "0.205", "$0.22", "0,31 €", "22 ¢": a price per kWh typed in; 0 when it was emptied, null when it isn't a price. A
    /// bare 22 in dollars, euros or pounds is cents: no one pays 22 dollars.
    /// </summary>
    public static double? ParsePrice(string text, CultureInfo? culture = null)
    {
        var t = text.Trim();
        if (t.Length == 0) return 0;
        var cents = t.Contains('¢') || t.EndsWith("ct", StringComparison.OrdinalIgnoreCase) || t.EndsWith("c", StringComparison.OrdinalIgnoreCase) || t.EndsWith("cents", StringComparison.OrdinalIgnoreCase);
        var number = new string(t.Where(c => char.IsDigit(c) || c is '.' or ',').ToArray()).Replace(',', '.');
        if (!double.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v) || t.Contains('-')) return null;
        if (cents || (v > 3 && (culture ?? CultureInfo.CurrentCulture).NumberFormat.CurrencySymbol is "$" or "€" or "£")) v /= 100;
        return v;
    }
}

/// <summary>
/// Notices an ACE that has been drying for a day or more without getting to its stop point: in a damp room it may never
/// get there, and it uses power and wears the whole time. Said once for each such run, in the alerts, never as a bar.
/// </summary>
public static class DryerWatch
{
    public static readonly TimeSpan TooLong = TimeSpan.FromHours(24);
    static readonly TimeSpan Gap = TimeSpan.FromHours(1);

    /// <summary>Since when it has been drying without a stop, from its readings (oldest first), or null when it isn't.</summary>
    public static DateTime? Since(IReadOnlyList<HumidityPoint> points)
    {
        if (points.Count == 0 || !points[^1].Drying) return null;
        var i = points.Count - 1;
        while (i > 0 && points[i - 1].Drying && points[i].At - points[i - 1].At <= Gap) i--;
        return points[i].At;
    }

    /// <summary>The alert for a run that is too long, or null when there is nothing to say.</summary>
    /// <param name="stopAt">The humidity it stops at, when it dries by itself.</param>
    public static (string Title, string Body)? Say(string ace, IReadOnlyList<HumidityPoint> points, double? stopAt, DateTime now)
    {
        if (Since(points) is not { } since || now - since < TooLong) return null;
        var hours = (now - since).TotalHours;
        var time = hours >= 48 ? $"{hours / 24:0} days" : $"{hours:0} hours";
        var run = points.Where(p => p.At >= since && p.At >= now.AddDays(-2)).ToList();
        double lowest = run.Min(p => p.Humidity), at = points[^1].Humidity;
        var body = stopAt is { } stop && lowest > stop
            ? $"It is at {at:0}% and stops at {stop:0}%. The lowest it got is {lowest:0}%, so it may never stop. Stopping at {Math.Ceiling(lowest) + 2:0}% would let it rest: press Dryer on the printer's card."
            : $"It is at {at:0}%. If the filament is dry by now, stop the dryer to save power: press Dryer on the printer's card.";
        return ($"{ace} has been drying for {time}", body);
    }
}
