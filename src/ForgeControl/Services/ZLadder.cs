using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// The first-layer (Z offset) test: one 150 × 150 mm sheet, a single layer at the printer profile's own height, in the
/// middle of the bed. Seeing the whole area at once shows both things: how the layer looks overall (that is the Z offset)
/// and whether one part of it differs from the rest, a corner or an edge (that is the bed or its mesh, not the offset).
/// Nothing is changed in the gcode; the pick list says how the sheet looks, and each look has its change.
/// </summary>
public static class ZLadder
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>The sheet's side and height, in mm.</summary>
    public const double Side = 150, Height = 0.2;

    /// <summary>How the sheet can look, nozzle too high first, and the Z offset change each look calls for (mm).</summary>
    public static readonly (double Change, string Look)[] Looks =
    {
        (-0.08, "Lines apart, the plate shows between them everywhere, lines round like string"),
        (-0.04, "Thin gaps between some lines, lines still round on top"),
        (-0.02, "Lines touch but each one still stands out, a little round"),
        (0,     "Smooth and flat, lines joined with no gaps and no ridges"),
        (0.02,  "Slightly rough, faint ridges along the lines"),
        (0.04,  "Ridges or waves, plastic pushed up beside the lines"),
        (0.08,  "Very rough or see-through thin, the nozzle scraping"),
    };

    public static Mesh Model() => new Mesh().Box(0, 0, 0, Side, Side, Height);

    // ---- the bed mesh ---------------------------------------------------------------------------

    /// <summary>
    /// The mesh in words: how much higher or lower each corner area is than the middle (positive = the bed is higher
    /// there, so the nozzle comes closer). Rows run front to back, as Klipper lists them.
    /// </summary>
    public static string MeshSummary(List<List<double>> rows)
    {
        if (rows.Count < 2 || rows[0].Count < 2) return "";
        var mid = rows[rows.Count / 2][rows[0].Count / 2];
        string D(double v) => (v - mid >= 0 ? "+" : "−") + Math.Abs(v - mid).ToString("0.00", Inv);
        var all = rows.SelectMany(r => r).ToList();
        return $"front-left {D(rows[0][0])}, front-right {D(rows[0][^1])}, back-left {D(rows[^1][0])}, back-right {D(rows[^1][^1])} mm " +
               $"against the middle; {(all.Max() - all.Min()).ToString("0.00", Inv)} mm from lowest to highest point";
    }

    // ---- saving ---------------------------------------------------------------------------------

    /// <summary>Puts the new Z offset in the printer profile (your slicer machine preset). Returns the new value.</summary>
    public static double Save(CalibrationJob job, double change)
    {
        if (job.Machine is not { } name) throw new InvalidOperationException("This test doesn't know its printer profile.");
        SlicerProfiles.Reload();
        var file = SlicerProfiles.FileOf("machine", name) ?? throw new InvalidOperationException($"The printer profile \"{name}\" isn't there any more.");
        var preset = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? throw new InvalidDataException("The printer profile can't be read.");
        var value = Math.Round(job.BaseZ + change, 3);
        if (Math.Abs(value) > 0.5) throw new InvalidOperationException($"That would make the Z offset {value:0.###} mm. More than 0.5 mm points to something else: check the bed and nozzle first.");
        var text = value.ToString("0.###", Inv);
        preset["z_offset"] = preset["z_offset"] is JsonArray a && a.Count > 0
            ? new JsonArray(a.Select(_ => (JsonNode?)JsonValue.Create(text)).ToArray())
            : JsonValue.Create(text);
        File.WriteAllText(file, preset.ToJsonString(new JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        SlicerProfiles.Reload();
        job.Saved = DateTime.Now;
        job.SavedAs = name;
        Calibration.Save(job);
        Log.Info($"Calibration: z_offset {job.BaseZ:0.###} → {text} saved in \"{name}\" (first-layer test on {job.Printer})");
        return value;
    }
}
