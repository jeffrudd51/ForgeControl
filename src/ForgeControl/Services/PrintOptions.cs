using System.IO;

namespace ForgeControl.Services;

/// <summary>One print option's value: as the printer is set (the default, sends nothing), on, or off.</summary>
public enum OptionChoice { AsPrinter = 0, On = 1, Off = 2 }

/// <summary>The three U1 print options picked in the Print window, remembered per printer in settings.json.</summary>
public sealed class PrintOptionPrefs
{
    public OptionChoice BedLevel { get; set; }
    public OptionChoice FlowCalibrate { get; set; }
    public OptionChoice TimeLapse { get; set; }
}

/// <summary>The same three choices as the hub sends them (0 as the printer is set, 1 on, 2 off).</summary>
public sealed record PrintOptionPick(int BedLevel, int FlowCalibrate, int TimeLapse);

/// <summary>
/// U1 print preferences (Klipper's print_task_config and SET_PRINT_PREFERENCES): the per-print bed levelling, flow
/// calibration and time-lapse picked in the Print window, and the printer's own settings for light off when done,
/// tangle detection and refilling. The per-print choices go in one SET_PRINT_PREFERENCES line with only the chosen
/// parameters, right before the print starts. Nothing is sent for all-default, a Kobra, a calibration test, or while
/// the printer is printing or paused.
/// </summary>
public static class PrintOptions
{
    public const string Command = "SET_PRINT_PREFERENCES";

    static IReadOnlyList<(string Param, OptionChoice Value)> Chosen(PrintOptionPrefs? p) =>
        p == null ? Array.Empty<(string, OptionChoice)>() : new[]
        {
            ("BED_LEVEL", p.BedLevel),
            ("FLOW_CALIBRATE", p.FlowCalibrate),
            ("TIME_LAPSE_CAMERA", p.TimeLapse),
        }.Where(x => x.Item2 != OptionChoice.AsPrinter).ToList();

    /// <summary>"SET_PRINT_PREFERENCES BED_LEVEL=1 TIME_LAPSE_CAMERA=0" with only the chosen ones, or "" for all-default.</summary>
    public static string OptionsLine(PrintOptionPrefs? prefs)
    {
        var chosen = Chosen(prefs);
        return chosen.Count == 0 ? "" : Command + " " + string.Join(" ", chosen.Select(x => $"{x.Param}={(x.Value == OptionChoice.On ? 1 : 0)}"));
    }

    /// <summary>
    /// Sends the one line (if any) right before the print starts: nothing for all-default, a Kobra, a calibration test,
    /// or a printer that is printing or paused. A line the printer refuses throws, so the start never runs.
    /// </summary>
    internal static async Task BeforeStartAsync(bool isKobra, string state, bool calibration, PrintOptionPrefs? prefs,
                                                Func<string, Task> send, Func<Task> start)
    {
        if (!isKobra && !calibration && state is not ("printing" or "paused") && OptionsLine(prefs) is { Length: > 0 } line)
            await send(line);
        await start();
    }

    /// <summary>The options remembered for a printer (all As the printer is set when none were picked).</summary>
    public static PrintOptionPrefs For(AppSettings s, string printer) =>
        s.PrintOptions is { } d && d.TryGetValue(printer, out var p) ? p : new PrintOptionPrefs();

    /// <summary>Remembers the options for a printer in settings.json.</summary>
    public static void Save(AppSettings s, string printer, PrintOptionPrefs prefs, bool save = true)
    {
        s.PrintOptions ??= new();
        s.PrintOptions[printer] = prefs;
        if (save) s.Save();
    }

    static OptionChoice Clean(int n) => n == 1 ? OptionChoice.On : n == 2 ? OptionChoice.Off : OptionChoice.AsPrinter;

    public static PrintOptionPick PickOf(PrintOptionPrefs p) =>
        new((int)p.BedLevel, (int)p.FlowCalibrate, (int)p.TimeLapse);

    /// <summary>Null stays null (use the printer's remembered options).</summary>
    public static PrintOptionPrefs? FromPick(PrintOptionPick? pick) =>
        pick == null ? null : new PrintOptionPrefs { BedLevel = Clean(pick.BedLevel), FlowCalibrate = Clean(pick.FlowCalibrate), TimeLapse = Clean(pick.TimeLapse) };

    /// <summary>The folded line: "Time-lapse on, the rest as the printer is set" (or "All as the printer is set").</summary>
    public static string Describe(PrintOptionPrefs? p)
    {
        var parts = new List<string>();
        if (p != null)
        {
            if (p.BedLevel != OptionChoice.AsPrinter) parts.Add($"bed levelling {(p.BedLevel == OptionChoice.On ? "on" : "off")}");
            if (p.FlowCalibrate != OptionChoice.AsPrinter) parts.Add($"flow calibration {(p.FlowCalibrate == OptionChoice.On ? "on" : "off")}");
            if (p.TimeLapse != OptionChoice.AsPrinter) parts.Add($"time-lapse {(p.TimeLapse == OptionChoice.On ? "on" : "off")}");
        }
        if (parts.Count == 0) return "All as the printer is set";
        var text = string.Join(", ", parts);
        text = char.ToUpperInvariant(text[0]) + text[1..];
        return parts.Count == 3 ? text : text + ", the rest as the printer is set";
    }

    /// <summary>
    /// Whether this gcode runs SM_PRINT_FLOW_CALIBRATE in its start code (the U1 start code does, wrapped by
    /// U1Tuning so only the used heads get ready). A file without it can't be flow calibrated, so On isn't offered.
    /// A missing file (a remote plate not cached here): can't tell, so true.
    /// </summary>
    public static bool HasFlowCalibrate(string? gcodeFile)
    {
        if (string.IsNullOrEmpty(gcodeFile) || !File.Exists(gcodeFile)) return true;
        try
        {
            using var reader = new StreamReader(gcodeFile);
            long seen = 0;
            while (reader.ReadLine() is { } line)
            {
                if (line.Contains("SM_PRINT_FLOW_CALIBRATE", StringComparison.Ordinal)) return true;
                seen += line.Length + 1;
                if (seen > 2_000_000) break;   // the start code is at the top, above the layers
            }
            return false;
        }
        catch { return true; }
    }

    /// <summary>The same choices with flow calibration left out when the file has no flow-calibration step.</summary>
    public static PrintOptionPrefs ForFile(PrintOptionPrefs prefs, string? gcodeFile) =>
        HasFlowCalibrate(gcodeFile) || prefs.FlowCalibrate == OptionChoice.AsPrinter ? prefs
        : new PrintOptionPrefs { BedLevel = prefs.BedLevel, FlowCalibrate = OptionChoice.AsPrinter, TimeLapse = prefs.TimeLapse };

    // ---- the printer's own settings (printer window → Print preferences tab) ----------------------------

    /// <summary>A printer-level preference: its print_task_config key, the SET_PRINT_PREFERENCES parameter, and its words.</summary>
    public sealed record PrinterPreference(string Key, string Param, string Title, string What, bool NeedsNoMultiAce);

    public static readonly PrinterPreference[] PrinterPreferences =
    [
        new("end_led_turn_off", "END_LED_TURN_OFF", "Light off when done",
            "Turns the chamber light off when a print ends.", false),
        new("filament_entangle_detect", "FILAMENT_ENTANGLE_DETECT", "Tangle detection",
            "Watches for tangled filament while it prints.", false),
        new("auto_replenish_filament", "AUTO_REPLENISH_FILAMENT", "Use another spool when one runs out",
            "When a spool runs out, the printer switches to another toolhead with the same filament, and the print carries on.", true),
        new("replenish_ignore_color", "REPLENISH_IGNORE_COLOR", "Another colour is OK",
            "The spool it switches to may be another colour, as long as the filament is the same.", true),
    ];

    /// <summary>
    /// The printer preferences the printer window shows. With MultiACE, Quad Replenish and stock replenish (MultiACE
    /// tab) handle the spool change, so the two spool-change settings are left out; Help says so.
    /// </summary>
    public static List<PrinterPreference> PrefsFor(bool hasMultiAce) =>
        PrinterPreferences.Where(x => !hasMultiAce || !x.NeedsNoMultiAce).ToList();

    /// <summary>One printer-level preference: "SET_PRINT_PREFERENCES END_LED_TURN_OFF=1".</summary>
    public static string PreferenceLine(string param, bool on) => $"{Command} {param}={(on ? 1 : 0)}";
}
