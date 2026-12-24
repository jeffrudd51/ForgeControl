using System.Globalization;

namespace ForgeControl.Services;

/// <summary>
/// Printers, gcode and slicer presets only understand numbers with a point. On a PC set to German, say, .NET writes
/// "0,026", and a calibration test then set no pressure advance at all. So the whole app writes numbers the plain way,
/// and keeps the person's own dates, language and currency.
/// </summary>
public static class Numbers
{
    /// <summary>For every thread; called before anything else in the app.</summary>
    public static void Pin()
    {
        var c = Plain(CultureInfo.CurrentCulture);
        CultureInfo.CurrentCulture = c;
        CultureInfo.DefaultThreadCurrentCulture = c;
    }

    internal static CultureInfo Plain(CultureInfo mine)
    {
        var c = (CultureInfo)mine.Clone();
        var (n, plain) = (c.NumberFormat, CultureInfo.InvariantCulture.NumberFormat);
        n.NumberDecimalSeparator = plain.NumberDecimalSeparator;
        n.NumberGroupSeparator = plain.NumberGroupSeparator;
        n.NumberGroupSizes = plain.NumberGroupSizes;
        n.NumberNegativePattern = plain.NumberNegativePattern;
        n.NegativeSign = plain.NegativeSign;   // Swedish has its own minus
        n.PercentDecimalSeparator = plain.PercentDecimalSeparator;
        // Dates go into file names and project files too: 2026 has to be 2026 (it's 2569 in Thailand), and 14:30 not 14.30.
        if (c.DateTimeFormat.Calendar is not GregorianCalendar) c.DateTimeFormat = (DateTimeFormatInfo)CultureInfo.InvariantCulture.DateTimeFormat.Clone();
        c.DateTimeFormat.TimeSeparator = ":";
        return c;
    }
}
