using System.Globalization;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>One thing the wizard can calibrate for a filament, in the order it runs them.</summary>
public enum WizardStep { Temperature, Flow, PressureAdvance, Retraction, Cooling, MaxFlow, FlowFine, Ironing, Fit }

/// <summary>What the filament is like on the surface: it changes the ranges tried and what to look for.</summary>
public enum Finish { Basic, Silk, Matte }

/// <summary>One of the slicer's own tests, as the wizard asks for it ("calib" message to the Slicer tab).</summary>
public sealed record SlicerTest(string Mode, double Start, double End, double Step);

/// <summary>One answer to "which looks best?": what's shown, and the value it saves.</summary>
public sealed record WizardChoice(string Label, double Value);

/// <summary>
/// The filament calibration wizard's rules: which test each step uses (the slicer's own, whose numbers are printed on
/// the part, or ForgeControl's), the range it tries for this filament, the choices you pick from, and the setting the
/// pick saves. Pure, so it can be tested; the pane beside the Slicer tab drives it.
/// </summary>
public static class CalibrationWizard
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>
    /// The order: temperature first (it changes everything), then flow at that temperature and fine flow around it,
    /// pressure advance once the flow is right, retraction once pressure advance has cut the oozing, ironing on the tops
    /// (it depends on the flow), the fan, how fast it can go, and how parts fit (the last two optional).
    /// </summary>
    public static readonly WizardStep[] Steps =
    {
        WizardStep.Temperature, WizardStep.Flow, WizardStep.FlowFine, WizardStep.PressureAdvance, WizardStep.Retraction,
        WizardStep.Ironing, WizardStep.Cooling, WizardStep.MaxFlow, WizardStep.Fit,
    };

    /// <summary>Steps printed by the slicer in the Slicer tab (its own tests); the others are ForgeControl's.</summary>
    public static bool InSlicer(WizardStep s) => s is WizardStep.Temperature or WizardStep.Flow or WizardStep.PressureAdvance;

    public static bool Optional(WizardStep s) => s is WizardStep.MaxFlow or WizardStep.Fit;

    public static CalibrationKind KindOf(WizardStep s) => s switch
    {
        WizardStep.Temperature => CalibrationKind.Temperature,
        WizardStep.Flow => CalibrationKind.Flow,
        WizardStep.FlowFine => CalibrationKind.FlowFine,
        WizardStep.PressureAdvance => CalibrationKind.PressureAdvance,
        WizardStep.Retraction => CalibrationKind.Retraction,
        WizardStep.Ironing => CalibrationKind.Ironing,
        WizardStep.Cooling => CalibrationKind.Cooling,
        WizardStep.Fit => CalibrationKind.Fit,
        _ => CalibrationKind.MaxFlow,
    };

    public static string Title(WizardStep s) => s switch
    {
        WizardStep.Temperature => "Temperature",
        WizardStep.Flow => "Flow",
        WizardStep.FlowFine => "Fine flow",
        WizardStep.PressureAdvance => "Pressure advance",
        WizardStep.Retraction => "Retraction",
        WizardStep.Ironing => "Ironing",
        WizardStep.Cooling => "Cooling",
        WizardStep.Fit => "Fit and bridges",
        _ => "Max speed",
    };

    /// <summary>Silk (and metal silk) or matte, from the preset's name and type.</summary>
    public static Finish FinishOf(string presetName, string? type = null)
    {
        var s = (presetName + " " + type).ToUpperInvariant();
        if (s.Contains("SILK") || s.Contains("METAL") || s.Contains("SHINY") || s.Contains("GLOSS")) return Finish.Silk;
        if (s.Contains("MATTE") || s.Contains("MATT ")) return Finish.Matte;
        return Finish.Basic;
    }

    // ---- the slicer's tests ------------------------------------------------------------------

    /// <summary>
    /// The slicer test for a step, with the range for this filament. <paramref name="temp"/>: the preset's nozzle
    /// temperature; <paramref name="low"/>/<paramref name="high"/>: its recommended range (0 when unknown).
    /// </summary>
    public static SlicerTest TestFor(WizardStep s, string material, Finish finish, int temp, int low = 0, int high = 0)
    {
        switch (s)
        {
            case WizardStep.Temperature:
            {
                // Silk shines hotter: look further up. Matte is usually best cooler.
                var (up, down) = finish switch { Finish.Silk => (15, 10), Finish.Matte => (5, 20), _ => (10, 15) };
                var start = Round5(temp + up);
                var end = Round5(temp - down);
                if (high > 0 && start > high) start = Math.Max(Round5Down(high), temp);
                if (low > 0 && end < low) end = Math.Min(Round5Up(low), temp);
                // Six blocks at 5 °C apart (25 °C), not five: with five the best block is often the last one tried, and
                // the test then says "cooler" without saying where it stops. The room below matters most, so the range
                // keeps its 25 °C even when that goes under the maker's lowest temperature.
                if (start - end < 25) end = start - 25;
                return new SlicerTest("temp", start, end, 5);
            }
            case WizardStep.Flow:
                return new SlicerTest("flow", -0.05, 0.05, 0.01);
            case WizardStep.PressureAdvance:
                return material.ToUpperInvariant() switch
                {
                    "TPU" or "TPE" => new SlicerTest("pa_pattern", 0, 0.2, 0.02),
                    "PETG" or "ABS" or "ASA" or "PC" or "PA" => new SlicerTest("pa_pattern", 0, 0.1, 0.01),
                    _ => new SlicerTest("pa_pattern", 0, 0.08, 0.008),
                };
            default:
                throw new ArgumentException($"{Title(s)} isn't one of the slicer's tests here.");
        }
    }

    static int Round5(int t) => (int)Math.Round(t / 5.0, MidpointRounding.AwayFromZero) * 5;
    static int Round5Down(int t) => (int)Math.Floor(t / 5.0) * 5;
    static int Round5Up(int t) => (int)Math.Ceiling(t / 5.0) * 5;

    /// <summary>
    /// The message the Slicer tab's slicer takes: it picks the presets and sets up its own test in this toolhead's
    /// filament slot. The other slots keep what they have.
    /// </summary>
    public static string Message(SlicerTest t, string printer, string process, string filament, int head) =>
        string.Join("\n",
            "calib",
            "mode=" + t.Mode,
            "printer=" + OneLine(printer),
            "process=" + OneLine(process),
            "filament=" + OneLine(filament),
            "slot=" + head.ToString(Inv),
            "start=" + t.Start.ToString("0.####", Inv),
            "end=" + t.End.ToString("0.####", Inv),
            "step=" + t.Step.ToString("0.####", Inv));

    static string OneLine(string s) => s.Replace('\n', ' ').Replace('\r', ' ');

    /// <summary>The values a slicer test prints, bottom (or first) to top: what the numbers on the part say.</summary>
    public static List<double> Values(SlicerTest t)
    {
        var list = new List<double>();
        if (t.Step == 0) return list;
        var n = (int)Math.Round(Math.Abs(t.End - t.Start) / Math.Abs(t.Step));
        var dir = t.End >= t.Start ? 1 : -1;
        for (var i = 0; i <= n; i++) list.Add(Math.Round(t.Start + dir * i * Math.Abs(t.Step), 4));
        return list;
    }

    /// <summary>
    /// The choices for a slicer test. Temperature: each block's temperature. Flow: each block's number, and the flow
    /// ratio it gives on top of <paramref name="baseFlow"/>. Pressure advance: each number printed above the pattern.
    /// </summary>
    public static List<WizardChoice> Choices(SlicerTest t, double baseFlow = 1)
    {
        var values = Values(t);
        return t.Mode switch
        {
            // Top block first, the way you hold the tower.
            "temp" => values.Select((v, i) => new WizardChoice(
                $"{v:0} °C{(i == 0 ? "  (bottom)" : i == values.Count - 1 ? "  (top)" : "")}", v)).Reverse().ToList(),
            "flow" or "flow_fine" => values.Select(v => new WizardChoice(
                $"{Signed(v)}  (flow ratio {Math.Round(baseFlow + v, 3).ToString("0.###", Inv)})", Math.Round(baseFlow + v, 3))).ToList(),
            _ => values.Select(v => new WizardChoice(v.ToString("0.###", Inv), v)).ToList(),
        };
    }

    static string Signed(double v) => v == 0 ? "0" : (v > 0 ? "+" : "−") + Math.Abs(v).ToString("0.###", Inv);

    /// <summary>The setting a step saves, and its value as text (and a second one, for temperature's first layer).</summary>
    public static (string Key, string Value, string Shown, string? ExtraKey, string? ExtraValue) Result(WizardStep s, double value, int firstLayerExtra = 5)
    {
        switch (s)
        {
            case WizardStep.Temperature:
            {
                var t = (int)Math.Round(value);
                var first = t + firstLayerExtra;
                return ("nozzle_temperature", t.ToString(Inv), $"Nozzle {t} °C (first layer {first} °C)",
                        "nozzle_temperature_initial_layer", first.ToString(Inv));
            }
            case WizardStep.Flow:
            {
                var v = value.ToString("0.###", Inv);
                return ("filament_flow_ratio", v, $"Flow ratio {v}", null, null);
            }
            case WizardStep.PressureAdvance:
            {
                var v = value.ToString("0.####", Inv);
                return ("pressure_advance", v, $"Pressure advance {v}", null, null);
            }
            default:
                throw new ArgumentException($"{Title(s)} saves from ForgeControl's own test.");
        }
    }

    /// <summary>What a slicer test is and how to read it, for this kind of filament.</summary>
    public static string HowToRead(WizardStep s, SlicerTest t, Finish finish)
    {
        var values = Values(t);
        return s switch
        {
            WizardStep.Temperature =>
                $"A tower of 10 mm blocks, {values.FirstOrDefault():0} °C at the bottom down to {values.LastOrDefault():0} °C at the top, " +
                "each with its temperature on the side. Check each block:\n" +
                "1. Overhangs and the bridge: too hot droops or curls.\n" +
                "2. Strings between the two sides: too hot strings.\n" +
                "3. Layers: too cold looks dull, with gaps, or snaps off when you bend it.\n" +
                finish switch
                {
                    Finish.Silk => "Silk: pick the block with the brightest, most even shine that still bridges cleanly. Silk is " +
                                   "often best a little hotter than its box says; a dull block is too cold.",
                    Finish.Matte => "Matte: pick the block with the smoothest, most even matte face. Too hot turns matte glossy or " +
                                    "blotchy; too cold looks chalky or rough.",
                    _ => "Pick the coolest block that passes all three: cooler strings and droops less.",
                },
            WizardStep.Flow =>
                $"Blocks with flat tops, each with its number (from {Signed(values.FirstOrDefault())} to {Signed(values.LastOrDefault())}) " +
                "added to the flow ratio. Look at the tops at a low angle in good light, and run a fingernail across them:\n" +
                "1. Too little: grooves or gaps between the lines.\n" +
                "2. Too much: ridges, a rough feel, or plastic piling up at the edges.\n" +
                "3. Just right: the smoothest, flattest top, the lines just touching.\n" +
                (finish == Finish.Silk ? "Silk shows every ridge as a streak in the shine: pick the most even shine. " : "") +
                "Between two, take the lower number.",
            WizardStep.PressureAdvance =>
                $"Rows of nested corners, each with its pressure advance printed above it ({values.FirstOrDefault():0.###} to " +
                $"{values.LastOrDefault():0.###}). Look at the corners in good light:\n" +
                "1. Too low: the corner bulges, and the lines get thicker just before it.\n" +
                "2. Too high: a gap or thin spot just after the corner.\n" +
                "3. Just right: a sharp corner, and lines the same width all the way round.\n" +
                "Pick the number over the best one. Between two, take the middle.",
            _ => "",
        };
    }

    // ---- ForgeControl's own tests, run inside the wizard ------------------------------------------

    /// <summary>
    /// The choices for one of ForgeControl's own tests (made with <see cref="Calibration.PrepareAsync"/>), in the order
    /// the part is read: towers from the top block down, like you hold them. Each value is what <see cref="JobResult"/> takes:
    /// a block or look's index, or a height in mm (max flow).
    /// </summary>
    public static List<WizardChoice> JobChoices(CalibrationJob j)
    {
        var list = new List<WizardChoice>();
        switch (j.Kind)
        {
            case CalibrationKind.Retraction:
                for (var i = j.Retracts.Count - 1; i >= 0; i--)
                    list.Add(new($"{j.Retracts[i].Length.ToString("0.0", Inv)} mm{Ends(i, j.Retracts.Count)}", i));
                break;
            // Flow and fine flow: the patches as they are numbered on the print, patch 1 first.
            case CalibrationKind.Flow or CalibrationKind.FlowFine:
                for (var i = 1; i <= j.Factors.Count; i++)
                    list.Add(new($"{i}  ({(j.Factors[i - 1] - 1) * 100:+0.#;−0.#;0}%, flow {Calibration.FlowFor(j, i).ToString("0.###", Inv)})", i));
                break;
            case CalibrationKind.Ironing:
                for (var i = 1; i <= j.IroningFlows.Count; i++)
                    list.Add(new($"{i}  ({j.IroningFlows[i - 1].ToString("0", Inv)}% ironing flow)", i));
                break;
            case CalibrationKind.Cooling:
                for (var i = j.Fans.Count - 1; i >= 0; i--)
                    list.Add(new($"{j.Fans[i].Percent}% fan{Ends(i, j.Fans.Count)}", i));
                break;
            case CalibrationKind.Temperature:
                for (var i = j.Bands.Count - 1; i >= 0; i--)
                    list.Add(new($"{j.Bands[i].Temp} °C{Ends(i, j.Bands.Count)}", i));
                break;
            case CalibrationKind.MaxFlow when j.Marks.Count > 0:
            {
                list.Add(new("It never went bad (all the way up)", j.TopZ));
                var step = j.Marks.Count > 1 ? (j.Marks[1] - j.Marks[0]) / 2 : 2.5;
                var heights = new List<double>();
                for (var h = j.Marks[0] - step; h <= j.Marks[^1] + step + 0.01; h += step)
                    if (h > 0) heights.Add(Math.Round(h, 2));
                heights.Reverse();
                foreach (var h in heights)
                {
                    var at = j.Marks.FirstOrDefault(m => Math.Abs(m - h) < 0.01);
                    var below = j.Marks.LastOrDefault(m => m < h - 0.01);
                    var above = j.Marks.FirstOrDefault(m => m > h + 0.01);
                    var where = at > 0 ? $"At the {at:0} mark" : below > 0 && above > 0 ? $"Between {below:0} and {above:0}"
                        : below > 0 ? $"Above {below:0}" : $"Below {above:0}";
                    list.Add(new($"{where}  ({Calibration.ValueAt(j, h).ToString("0.#", Inv)} mm³/s)", h));
                }
                break;
            }
            case CalibrationKind.Fit:
                for (var i = 1; i <= j.Bridges.Count; i++)
                    list.Add(new($"{i}  ({(j.Bridges[i - 1].Flow * 100).ToString("0", Inv)}% flow, {j.Bridges[i - 1].Speed} mm/s)", i));
                break;
            case CalibrationKind.ZOffset when j.Sheet:
                for (var i = 0; i < j.ZSteps.Count && i < ZLadder.Looks.Length; i++)
                    list.Add(new(ZLadder.Looks[i].Look, i));
                break;
        }
        return list;
    }

    static string Ends(int i, int count) => i == 0 ? "  (bottom)" : i == count - 1 ? "  (top)" : "";

    /// <summary>The setting a pick from <see cref="JobChoices"/> saves (Z offset is the printer's: <see cref="ZLadder.Save"/>).</summary>
    public static (string Key, string Value, string Shown, string? ExtraKey, string? ExtraValue)? JobResult(CalibrationJob j, double v)
    {
        var i = (int)Math.Round(v);
        switch (j.Kind)
        {
            case CalibrationKind.Retraction when i >= 0 && i < j.Retracts.Count:
            {
                var len = j.Retracts[i].Length.ToString("0.0#", Inv);
                return ("filament_retraction_length", len, $"Retraction {len} mm", null, null);
            }
            case CalibrationKind.Flow or CalibrationKind.FlowFine when i >= 1 && i <= j.Factors.Count:
            {
                var flow = Calibration.FlowFor(j, i).ToString("0.###", Inv);
                return ("filament_flow_ratio", flow, $"Flow ratio {flow} (was {j.BaseFlow.ToString("0.###", Inv)})", null, null);
            }
            case CalibrationKind.Ironing when i >= 1 && i <= j.IroningFlows.Count:
            {
                var pct = j.IroningFlows[i - 1].ToString("0.#", Inv) + "%";
                return ("filament_ironing_flow", pct, $"Ironing flow {pct} for this filament", null, null);
            }
            case CalibrationKind.Cooling when i >= 0 && i < j.Fans.Count:
            {
                var pct = j.Fans[i].Percent.ToString(Inv);
                return ("overhang_fan_speed", pct, $"Fan {pct}% for overhangs and bridges, and at most {pct}% elsewhere", "fan_max_speed", pct);
            }
            case CalibrationKind.Temperature when i >= 0 && i < j.Bands.Count:
            {
                var t = j.Bands[i].Temp;
                return ("nozzle_temperature", t.ToString(Inv), $"Nozzle {t} °C (first layer {t + j.FirstLayerExtra} °C)",
                        "nozzle_temperature_initial_layer", (t + j.FirstLayerExtra).ToString(Inv));
            }
            case CalibrationKind.MaxFlow when v > 0:
            {
                var failed = Calibration.ValueAt(j, v);
                var safe = Calibration.SafeMaxFlow(failed).ToString("0.#", Inv);
                return ("filament_max_volumetric_speed", safe, $"Max flow {safe} mm³/s (10% under where it went bad)", null, null);
            }
            case CalibrationKind.ZOffset when i >= 0 && i < j.ZSteps.Count:
            {
                var change = j.ZSteps[i];
                var z = Math.Round(j.BaseZ + change, 3).ToString("0.###", Inv);
                return ("z_offset", z, change == 0 ? $"Z offset stays {z} mm" : $"Z offset {z} mm ({(change > 0 ? "+" : "−")}{Math.Abs(change):0.00} mm)", null, null);
            }
        }
        return null;
    }

    /// <summary>
    /// The preset's own value for a step as the setting is written ("215", "0.98", "0.032"), for a note, or null when
    /// the preset has none (pressure advance that is turned off has none).
    /// </summary>
    public static string? RawText(WizardStep s, JsonObject flat)
    {
        string? F(string key, string format) => Num(flat[key]) is { } v ? v.ToString(format, Inv) : null;
        return s switch
        {
            WizardStep.Temperature => F("nozzle_temperature", "0"),
            WizardStep.Flow => F("filament_flow_ratio", "0.###"),
            WizardStep.PressureAdvance => Num(flat["enable_pressure_advance"]) == 1 ? F("pressure_advance", "0.####") : null,
            WizardStep.Retraction => F("filament_retraction_length", "0.0#"),
            WizardStep.FlowFine => F("filament_flow_ratio", "0.####"),   // the same setting as Flow, to more places
            WizardStep.Ironing => F("filament_ironing_flow", "0.#"),
            WizardStep.Cooling => F("overhang_fan_speed", "0"),
            WizardStep.Fit => null,   // measured, or not known: there is nothing to keep
            _ => F("filament_max_volumetric_speed", "0.#"),
        };
    }

    /// <summary>What the preset has now for a step, shown next to a finished step ("215 °C", "flow 0.98"), or null.</summary>
    public static string? ValueText(WizardStep s, JsonObject flat)
    {
        string? F(string key, string format) => Num(flat[key]) is { } v ? v.ToString(format, Inv) : null;
        return s switch
        {
            WizardStep.Temperature => F("nozzle_temperature", "0") is { } t ? $"{t} °C" : null,
            WizardStep.Flow => F("filament_flow_ratio", "0.###") is { } f ? $"flow {f}" : null,
            WizardStep.PressureAdvance => Num(flat["enable_pressure_advance"]) == 1 && F("pressure_advance", "0.####") is { } pa ? $"PA {pa}" : null,
            WizardStep.Retraction => F("filament_retraction_length", "0.0#") is { } r ? $"{r} mm" : null,
            WizardStep.FlowFine => F("filament_flow_ratio", "0.####") is { } f ? $"flow {f}" : null,
            WizardStep.Ironing => F("filament_ironing_flow", "0.#") is { } i ? $"ironing {i}%" : null,
            WizardStep.Fit => FitTest.Of(flat) is { } fit ? $"holes {(fit.Hole * 2).ToString("+0.00;−0.00;0", Inv)} mm" : null,
            WizardStep.Cooling => F("overhang_fan_speed", "0") is { } c ? $"fan {c}%" : null,
            _ => F("filament_max_volumetric_speed", "0.#") is { } m ? $"{m} mm³/s" : null,
        };
    }

    /// <summary>The nozzle temperature, its range and the first-layer difference from a flattened filament preset.</summary>
    public static (int Temp, int Low, int High, int FirstLayerExtra, double Flow) PresetNumbers(JsonObject flat)
    {
        var temp = (int)(Num(flat["nozzle_temperature"]) ?? 210);
        var first = (int)(Num(flat["nozzle_temperature_initial_layer"]) ?? temp + 5);
        return (temp, (int)(Num(flat["nozzle_temperature_range_low"]) ?? 0), (int)(Num(flat["nozzle_temperature_range_high"]) ?? 0),
                first - temp, Num(flat["filament_flow_ratio"]) ?? 1);
    }

    static double? Num(JsonNode? n)
    {
        var s = n is JsonArray a ? a.FirstOrDefault()?.ToString() : n?.ToString();
        return double.TryParse(s?.TrimEnd('%'), NumberStyles.Float, Inv, out var v) ? v : null;
    }
}
