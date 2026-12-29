using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

// New kinds go at the end: saved jobs store the number.
public enum CalibrationKind { Flow, PressureAdvance, Temperature, MaxFlow, Retraction, Ironing, ZOffset, FlowFine, Cooling, Fit, WallSpeed }

/// <summary>One temperature tower band: printed from <c>From</c> to <c>To</c> mm at <c>Temp</c> °C.</summary>
public sealed record TempBand(double From, double To, int Temp);

/// <summary>One cooling tower band: printed from <c>From</c> to <c>To</c> mm with the part fan at <c>Percent</c>.</summary>
public sealed record FanBand(double From, double To, int Percent);

/// <summary>One retraction tower band: printed from <c>From</c> to <c>To</c> mm, retracting <c>Length</c> mm.</summary>
public sealed record RetractBand(double From, double To, double Length);

/// <summary>A calibration print: what was made, for which spool and preset, and what it needs to turn a result into a value.</summary>
public sealed class CalibrationJob
{
    public string Id { get; set; } = DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4];
    public CalibrationKind Kind { get; set; }
    public string Printer { get; set; } = "";
    public int Head { get; set; }
    public string Spool { get; set; } = "";
    public string Filament { get; set; } = "";
    /// <summary>MultiACE's spool on that head when the test was made, and the printer's nozzle key ("0.4_standard"):
    /// a pressure-advance result is stored on that spool too, so MultiACE uses the same value when it loads.</summary>
    public string? SpoolId { get; set; }
    public string? NozzleKey { get; set; }
    public string Gcode { get; set; } = "";
    public double Minutes { get; set; }
    public double Grams { get; set; }
    public DateTime Made { get; set; } = DateTime.Now;
    public DateTime? Printed { get; set; }
    public DateTime? Saved { get; set; }
    public string? SavedAs { get; set; }
    /// <summary>Set aside: kept in the list a while so another paired PC lets go of it too, and never shown.</summary>
    public bool Gone { get; set; }

    /// <summary>Made by the slicer's own test for the calibration wizard (its mode: "temp", "flow", "pa_pattern"), or null.</summary>
    public string? SlicerMode { get; set; }
    /// <summary>The slicer test's range: first value, last value and step (what the numbers on the part say).</summary>
    public double TestStart { get; set; }
    public double TestEnd { get; set; }
    public double TestStep { get; set; }

    /// <summary>Flow: each patch's multiplier (patch 1 first) on <see cref="BaseFlow"/>.</summary>
    public List<double> Factors { get; set; } = new();
    public double BaseFlow { get; set; } = 1;
    /// <summary>Pressure advance and max flow: the value at height <see cref="FromZ"/>, and how much it rises per mm.</summary>
    public double Start { get; set; }
    public double PerMm { get; set; }
    public double FromZ { get; set; }
    public double TopZ { get; set; }
    /// <summary>Pressure advance: how many towers (one for PLA, three side by side for PETG and others, to cool).</summary>
    public int Copies { get; set; } = 1;
    /// <summary>Pressure advance and max flow: the heights (mm) with a number printed on the front, so nothing needs measuring.</summary>
    public List<double> Marks { get; set; } = new();
    /// <summary>Pressure advance: the value the ACE had stored on this spool for this nozzle, and the preset's, when made.</summary>
    public double? SpoolPa { get; set; }
    public double? PresetPa { get; set; }
    public List<TempBand> Bands { get; set; } = new();
    public List<FanBand> Fans { get; set; } = new();
    public List<RetractBand> Retracts { get; set; } = new();
    /// <summary>Ironing: each patch's ironing flow in % (patch 1 first).</summary>
    public List<double> IroningFlows { get; set; } = new();
    /// <summary>The preset's nozzle temperature minus its first-layer one, kept when a new temperature is saved.</summary>
    public int FirstLayerExtra { get; set; } = 5;

    /// <summary>Z offset: each pick's change in mm (the sheet's looks, or an older test's ladder squares), the printer profile and its Z offset when made.</summary>
    public List<double> ZSteps { get; set; } = new();
    /// <summary>Z offset: true for the 150 mm sheet (picked by how it looks); false for an older test's numbered squares.</summary>
    public bool Sheet { get; set; }
    public string? Machine { get; set; }
    public double BaseZ { get; set; }
    /// <summary>Z offset: the bed mesh the printer measured for the test (rows front to back), and the area it covers.</summary>
    public List<List<double>>? Mesh { get; set; }
    public double[]? MeshMin { get; set; }
    public double[]? MeshMax { get; set; }

    /// <summary>Fit and bridges: what each numbered bridge was sliced with (bridge 1 first).</summary>
    public List<BridgeTry> Bridges { get; set; } = new();

    /// <summary>Wall speed: each block's outer wall speed (bottom block first).</summary>
    public List<SpeedBand> Speeds { get; set; } = new();

    public string Title => Kind switch
    {
        CalibrationKind.Fit => "Fit and bridges",
        CalibrationKind.WallSpeed => "Wall speed",
        CalibrationKind.Flow => "Flow",
        CalibrationKind.FlowFine => "Fine flow",
        CalibrationKind.Cooling => "Cooling",
        CalibrationKind.PressureAdvance => "Pressure advance",
        CalibrationKind.Temperature => "Temperature",
        CalibrationKind.Retraction => "Retraction",
        CalibrationKind.Ironing => "Ironing",
        CalibrationKind.ZOffset => "First layer",
        _ => "Max flow",
    };
}

/// <summary>
/// Filament calibration: builds a test print for one spool on one toolhead with its slicer preset, sliced by the slicer's
/// command line, then adjusted line by line (flow per patch, pressure advance or temperature per layer, speed by height),
/// so it works with any printer firmware and no special macros. The result goes back into the preset.
/// </summary>
public static class Calibration
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const string BaseProcess = "0.20 Standard @Snapmaker U1 (0.4 nozzle)";
    static string Root => Path.Combine(AppSettings.LocalFolder, "calibration");
    static string JobsFile => Path.Combine(Root, "jobs.json");

    /// <summary>Where a test's files are kept (cleared a week after its result is saved).</summary>
    public static string JobFolder(CalibrationJob job) => Path.Combine(Root, job.Id);

    /// <summary>A sliced test's time and filament, from the gcode's own notes.</summary>
    public static (double Minutes, double Grams) EstimatesOf(string gcode) => Estimates(gcode);

    // ---- what each test is ------------------------------------------------------------------

    /// <summary>
    /// The order to run them in: each builds on the ones before. Temperature changes everything; the fan is tuned at
    /// that temperature (overhangs and bridges need both); flow is measured at that temperature, coarse then fine;
    /// pressure advance assumes the flow is right; it also cuts oozing, so retraction comes after it; max flow at the
    /// final temperature; ironing (looks only, depends on flow) last.
    /// Fit and bridges is not here (its caliper readings are typed into the calibration wizard), nor is wall speed (the
    /// wizard's printer side: several blocks can be ticked).
    /// </summary>
    public static readonly CalibrationKind[] Order =
    {
        CalibrationKind.ZOffset,   // a first layer at the wrong height spoils every other test
        CalibrationKind.Temperature, CalibrationKind.Cooling, CalibrationKind.Flow, CalibrationKind.FlowFine,
        CalibrationKind.PressureAdvance, CalibrationKind.Retraction, CalibrationKind.MaxFlow, CalibrationKind.Ironing,
    };

    /// <summary>The tests whose result was saved into this preset (or made it, for a built-in one), and when.</summary>
    public static Dictionary<CalibrationKind, DateTime> DoneFor(string preset) =>
        Jobs().Where(j => j.Saved != null && (j.SavedAs == preset || j.Filament == preset))
              .GroupBy(j => j.Kind).ToDictionary(g => g.Key, g => g.Max(j => j.Saved!.Value));

    public static string Describe(CalibrationKind k) => k switch
    {
        CalibrationKind.Flow => "Nine square patches, each with a little more or less filament (−8% to +8%). Pick the one with the " +
                                "smoothest top: no gaps between lines, no ridges or rough patches. Sets the preset's flow ratio.",
        CalibrationKind.FlowFine => "After Flow ratio: nine more patches only 0.5% apart (−2% to +2%) around the flow you saved, to get " +
                                    "top surfaces just right. Sets the preset's flow ratio.",
        CalibrationKind.Cooling => "A tower like the temperature one, at your saved temperature, with the part fan stronger each block up " +
                                   "and its fan % on the front. Pick the block with the best overhang point and bridge whose layers still " +
                                   "hold together. Sets the fan for overhangs and bridges, and the top fan speed.",
        CalibrationKind.PressureAdvance => "A thin-walled square tower (three for PETG, ABS and ASA, so each cools; a slow one with a wider " +
                                           "range for TPU); pressure advance rises with height, with heights numbered on the front. Find the " +
                                           "number where the corners are sharpest (no bulge at the corner, no gap after it). Sets pressure " +
                                           "advance in the preset and on the spool in the ACE.",
        CalibrationKind.Temperature => "A tower of blocks, 5 °C cooler each block up, each with its temperature on the front, a point sticking " +
                                       "out to the left (overhang), a bridge, and a spike under the bridge (stringing). Pick the coolest block that " +
                                       "still looks good. Claude can look at it with you. Sets the nozzle temperature.",
        CalibrationKind.Retraction => "Two thin towers the nozzle jumps between every layer; the retraction gets longer every 4 mm, each " +
                                      "step labeled. Pick the shortest that leaves no strings between them. Sets the retraction length.",
        CalibrationKind.Ironing => "Nine numbered patches with ironed tops, each with a little more ironing flow. Pick the smoothest, " +
                                   "shiniest top without ridges or rough spots. Sets this filament's ironing flow.",
        CalibrationKind.ZOffset => "One 150 × 150 mm sheet, a single layer at your current height. How it looks overall sets the Z offset; " +
                                   "a corner or edge that looks different from the rest points to the bed or its mesh instead. " +
                                   "Claude can look at it with you. Sets the Z offset in your printer profile.",
        CalibrationKind.Fit => "For parts that fit together and clean undersides. A small block with two holes to measure with calipers, " +
                               "and nine numbered bridges to pick the cleanest from. ForgeControl works out the corrections and puts them " +
                               "in the print profiles you choose. Do it after flow: too much or too little plastic changes every size.",
        CalibrationKind.WallSpeed => "At some speeds a printer's motors and belts leave fine upright lines on a wall. This hollow tower prints " +
                                     "its outer wall 10 mm/s faster each block up, with the speed on the front. Tick the blocks that show lines, and " +
                                     "every print on this printer skips those speeds, whatever the filament. A dark or shiny PLA shows them best.",
        _ => "A single-wall vase that prints faster as it goes up, with heights numbered on the front. Find the number where the " +
             "wall first goes rough, thin or gappy. Sets the max volumetric speed (how fast this filament can melt).",
    };

    /// <summary>The part-fan speeds (%) a cooling tower tries, bottom block first, by material.</summary>
    public static List<int> FanSpeeds(string material) => material.ToUpperInvariant() switch
    {
        "PLA" => new() { 50, 60, 70, 80, 90, 100 },
        "PETG" => new() { 10, 20, 30, 40, 50, 60 },
        "ABS" or "ASA" or "PC" => new() { 0, 10, 20, 30, 40, 50 },
        "TPU" or "TPE" => new() { 30, 40, 50, 60, 70, 80 },
        _ => new() { 20, 30, 40, 50, 60, 70 },
    };

    /// <summary>The temperatures a tower tries around the preset's own: two steps hotter, three cooler.</summary>
    public static List<int> TowerTemps(int presetTemp, int hotter = 10, int cooler = 15, int step = 5)
    {
        var list = new List<int>();
        for (var t = presetTemp + hotter; t >= presetTemp - cooler; t -= step) list.Add(t);
        return list;
    }

    const double TowerBand = 8;

    /// <summary>
    /// The temperature tower (and the cooling tower, labelled with fan %): one 8 mm block per value, the first at the
    /// bottom, on a 0.6 mm base.
    /// </summary>
    public static Mesh TempTower(IReadOnlyList<int> temps)
    {
        var mesh = new Mesh().Box(-2, -2, 0, 38, 12, 0.6);   // a base to hold it down
        for (var i = 0; i < temps.Count; i++)
        {
            double z0 = 0.6 + i * TowerBand, z1 = z0 + TowerBand;
            // A column with the temperature on its front, a bridge over to a thin pillar, and a floor under both;
            // a 45° point sticking out to the left (overhang); and a spike under the bridge, so the nozzle
            // jumps column → spike → pillar each layer (stringing).
            mesh.Box(0, 0, z0, 36, 10, z0 + 1)
                .Box(0, 0, z0, 14, 10, z1)
                .Box(32, 0, z0, 36, 10, z1 - 2)
                .Box(14, 0, z1 - 2, 36, 10, z1)
                .LeftWedge(0, 0, 10, z0 + 2, z1, z1 - z0 - 2)
                .Cone(23, 5, z0 + 0.8, z1 - 3, 2.2);
            var t = temps[i].ToString(Inv);
            mesh.FrontNumber(t, 7 - Mesh.NumberWidth(t, 5, 0.9) / 2, z0 + 1.6);
        }
        return mesh;
    }

    /// <summary>Max flow range by material (mm³/s at the bottom and top of the vase).</summary>
    public static (double From, double To) FlowRange(string material, bool highSpeed) => (material.ToUpperInvariant(), highSpeed) switch
    {
        ("PLA", true) => (10, 35),
        ("PLA", false) => (5, 25),
        ("PETG", true) => (8, 30),
        ("PETG", false) => (4, 20),
        ("ABS" or "ASA", _) => (5, 25),
        ("TPU", _) => (1, 8),
        _ => (4, 20),
    };

    // ---- making the test print ----------------------------------------------------------------

    /// <summary>Your slicer printer profile for this printer, or why there isn't one.</summary>
    public static string MachineFor(PrinterViewModel printer) =>
        SlicerProfiles.MachineFor(printer)
        ?? throw new InvalidOperationException($"No {SlicerProfiles.SlicerName} printer profile sends to {printer.Name} ({printer.Host}). " +
                                               $"Set its address as the profile's print host in {SlicerProfiles.SlicerName}.");

    /// <summary>
    /// Writes the printer's nozzles into the flattened machine preset for a test print. The test is always sliced for
    /// T0 and then moved to <paramref name="head"/>, so T0's place gets the tested head's nozzle (the other places stay
    /// as the printer has them). The tests are made for 0.4 mm nozzles only.
    /// </summary>
    public static void ApplyTestNozzles(JsonObject machine, string printerName, IReadOnlyList<Nozzle?>? nozzles, int head)
    {
        if (Num(machine["nozzle_diameter"]) is { } nd && Math.Abs(nd - 0.4) > 0.01)
            throw new InvalidOperationException($"The calibration prints are made for a 0.4 mm nozzle; {printerName}'s profile has {nd:0.0#} mm.");
        var headNozzle = NozzleSetup.At(nozzles, head);
        if (headNozzle is { } hn && Math.Abs(hn.Size - 0.4) > 0.01)
            throw new InvalidOperationException($"The calibration prints are made for a 0.4 mm nozzle; T{head} on {printerName} has {hn.Size:0.0#} mm.");
        var sliced = nozzles?.ToList();
        if (sliced != null && headNozzle != null)
        {
            if (sliced.Count == 0) sliced.Add(headNozzle);
            else sliced[0] = headNozzle;
        }
        NozzleSetup.Apply(machine, sliced);
    }

    /// <summary>Builds and slices the test for this spool and head with the printer's slicer profile. Nothing is sent to the printer.</summary>
    public static async Task<CalibrationJob> PrepareAsync(CalibrationKind kind, string printerName, string machineName, int head, int heads,
                                                         string spool, string filament, IReadOnlyList<int>? temps, (double From, double To)? flowRange,
                                                         IProgress<string>? status, CancellationToken ct, double maxSpeed = 500,
                                                         double? spoolPa = null, IReadOnlyList<Nozzle?>? nozzles = null)
    {
        if (SlicerProfiles.Exe is null) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't installed on this PC.");
        SlicerProfiles.Reload();
        var machine = SlicerProfiles.Flatten("machine", machineName);
        ApplyTestNozzles(machine, printerName, nozzles, head);
        var fil = SlicerProfiles.Flatten("filament", filament);
        // These two depend on how the outer wall is printed, so they print the way a good-looking part does.
        var process = kind is CalibrationKind.Fit or CalibrationKind.WallSpeed ? QualityProcess(fil) : SlicerProfiles.Flatten("process", BaseProcess);
        // Without a bed type the slicer uses its own default, Cool Plate.
        machine["curr_bed_type"] = ProjectConverter.BedType("", machineName, new[] { fil });

        var job = new CalibrationJob
        {
            Kind = kind, Printer = printerName, Head = head, Filament = filament, Spool = spool,
            BaseFlow = Num(fil["filament_flow_ratio"]) ?? 1,
        };
        if (Num(fil["nozzle_temperature"]) is { } nt && Num(fil["nozzle_temperature_initial_layer"]) is { } ni)
            job.FirstLayerExtra = (int)Math.Round(ni - nt);
        job.SpoolPa = spoolPa;
        job.PresetPa = Num(fil["enable_pressure_advance"]) == 1 ? Num(fil["pressure_advance"]) : null;
        // The ACE sets the spool's own pressure advance when it loads, but the slicer's line from the preset comes after
        // it and wins. The other tests should print the way the spool really will, so they use the spool's value.
        if (spoolPa is { } spa && kind != CalibrationKind.PressureAdvance)
        {
            Set(fil, "enable_pressure_advance", "1");
            Set(fil, "pressure_advance", spa.ToString("0.####", Inv));
        }

        var work = Path.Combine(Root, job.Id);
        Directory.CreateDirectory(work);
        CleanupOld();

        // Every test: one object or a few on a clean plate, nothing extra printed around them.
        Set(process, "skirt_loops", "0");
        Set(process, "brim_type", "no_brim");
        Set(process, "enable_arc_fitting", "0");
        Set(process, "enable_prime_tower", "0");
        Set(process, "exclude_object", "1");
        Set(process, "ironing_type", "no ironing");
        Set(process, "enable_support", "0");

        var models = new List<string>();
        string? partsList = null;
        switch (kind)
        {
            case CalibrationKind.Fit:
                job.Bridges = FitTest.Bridges.ToList();
                // No corrections at all: what the calipers find is then the whole error, whatever the profiles hold.
                foreach (var key in new[] { "xy_hole_compensation", "xy_contour_compensation", "elefant_foot_compensation" }) process[key] = "0";
                (partsList, models) = FitTest.Write(work);
                break;

            case CalibrationKind.Flow or CalibrationKind.FlowFine:
                // Coarse: −8% to +8% in 2% steps. Fine: −2% to +2% in 0.5% steps, around the flow saved from the coarse one.
                job.Factors = kind == CalibrationKind.Flow
                    ? Enumerable.Range(0, 9).Select(i => Math.Round(0.92 + 0.02 * i, 3)).ToList()
                    : Enumerable.Range(0, 9).Select(i => Math.Round(0.98 + 0.005 * i, 4)).ToList();
                for (var i = 1; i <= job.Factors.Count; i++)
                {
                    // A 24 mm patch (2 mm: three bottom and five top layers) with its number on a tab in front.
                    var label = i.ToString(Inv);
                    var m = new Mesh().Box(0, 8, 0, 24, 32, 2.0).Box(0, 0, 0, 24, 8.5, 1.0)
                        .Number(label, 12 - Mesh.NumberWidth(label) / 2, 1, 0.8, 1.6);
                    var f = Path.Combine(work, $"patch_{i}.stl");
                    m.WriteStl(f);
                    models.Add(f);
                }
                Set(process, "top_shell_layers", "5");
                Set(process, "bottom_shell_layers", "3");
                break;

            case CalibrationKind.PressureAdvance:
            {
                // Value = Start + PerMm × height over a 40 mm tower: PLA 0 → 0.08; PETG and the rest need more, 0 → 0.12;
                // flexibles squash in the extruder and need much more, 0 → 0.24.
                var material = ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(filament));
                var pla = material == "PLA";
                var flex = material is "TPU" or "TPE";
                (job.Start, job.PerMm, job.FromZ, job.TopZ) = (0, flex ? 0.006 : pla ? 0.002 : 0.003, 0, 40);
                // A thin wall printed fast takes about a second a layer. PLA copes; PETG (less fan) goes soft and its
                // corners sag. Three smaller towers side by side give each about three seconds to cool, at the same speed.
                // TPU prints slowly anyway (about 4 s a layer), so one tower.
                job.Copies = pla || flex ? 1 : 3;
                var size = job.Copies == 1 ? 40 : 30;
                // Heights numbered on the front (5, 10 … 35 mm), in the middle away from the corners being judged.
                job.Marks = new() { 5, 10, 15, 20, 25, 30, 35 };
                for (var c = 1; c <= job.Copies; c++)
                {
                    var tower = Path.Combine(work, $"pa_tower_{c}.stl");
                    HeightMarks(new Mesh().Box(0, 0, 0, size, size, job.TopZ), job.Marks, size / 2.0, centered: true).WriteStl(tower);
                    models.Add(tower);
                }
                Set(process, "wall_loops", "1");
                Set(process, "top_shell_layers", "0");
                Set(process, "bottom_shell_layers", "2");
                Set(process, "sparse_infill_density", "0%");
                Set(process, "seam_position", "back");
                // TPU at a steady 40 mm/s, inside what its preset allows, so every layer runs at the same speed.
                Set(process, "outer_wall_speed", flex ? "40" : pla ? "150" : "120");
                Set(fil, "enable_pressure_advance", "0");
                Set(fil, "adaptive_pressure_advance", "0");
                Set(fil, "slow_down_for_layer_cooling", "0");
                break;
            }

            case CalibrationKind.Temperature:
            {
                var list = temps is { Count: > 1 } ? temps.ToList() : TowerTemps((int)(Num(fil["nozzle_temperature"]) ?? 210));
                for (var i = 0; i < list.Count; i++)
                    job.Bands.Add(new TempBand(i == 0 ? 0 : 0.6 + i * TowerBand, 0.6 + (i + 1) * TowerBand, list[i]));
                job.TopZ = 0.6 + list.Count * TowerBand;
                var file = Path.Combine(work, "temp_tower.stl");
                TempTower(list).WriteStl(file);
                models.Add(file);
                Set(fil, "nozzle_temperature", list[0].ToString(Inv));
                Set(fil, "nozzle_temperature_initial_layer", list[0].ToString(Inv));
                Set(process, "wall_loops", "2");
                Set(process, "sparse_infill_density", "15%");
                break;
            }

            case CalibrationKind.Cooling:
            {
                // The temperature tower's shape, all at the preset's temperature, the part fan stronger each block up.
                var fans = FanSpeeds(ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(filament)));
                for (var i = 0; i < fans.Count; i++)
                    job.Fans.Add(new FanBand(i == 0 ? 0 : 0.6 + i * TowerBand, 0.6 + (i + 1) * TowerBand, fans[i]));
                job.TopZ = 0.6 + fans.Count * TowerBand;
                var file = Path.Combine(work, "cooling_tower.stl");
                TempTower(fans).WriteStl(file);
                models.Add(file);
                Set(process, "wall_loops", "2");
                Set(process, "sparse_infill_density", "15%");
                break;
            }

            case CalibrationKind.MaxFlow:
            {
                var material = SlicerProfiles.FilamentType(filament);
                var (from, to) = flowRange ?? FlowRange(ProjectConverter.MaterialOf(material), ProjectConverter.FeaturesOf(filament).Contains("High Speed"));
                // Faster than the printer can move can't be tested: about 0.07 mm² of line (0.42 × 0.2 mm) at its top speed.
                to = Math.Min(to, Math.Floor(maxSpeed * 0.07));
                (job.FromZ, job.TopZ) = (1.0, 51.0);
                job.Start = from;
                job.PerMm = (to - from) / (job.TopZ - job.FromZ);
                var vase = Path.Combine(work, "flow_vase.stl");
                // Heights numbered at the left of the front (5 … 45 mm); the rest of the wall is plain, to judge.
                job.Marks = new() { 5, 10, 15, 20, 25, 30, 35, 40, 45 };
                HeightMarks(new Mesh().Box(0, 0, 0, 50, 20, job.TopZ), job.Marks, 3, centered: false).WriteStl(vase);
                models.Add(vase);
                Set(process, "spiral_mode", "1");
                Set(process, "wall_loops", "1");
                Set(process, "top_shell_layers", "0");
                Set(process, "bottom_shell_layers", "3");
                Set(process, "sparse_infill_density", "0%");
                Set(fil, "filament_max_volumetric_speed", "60");   // the speed is set by height below, not capped by the preset
                Set(process, "outer_wall_acceleration", "10000");   // reach full speed along each side
                Set(fil, "slow_down_for_layer_cooling", "0");
                break;
            }

            case CalibrationKind.Retraction:
            {
                // Two 12 mm towers 50 mm apart on one base: the nozzle travels across the gap every layer, retracting
                // the band's length. 0 → 2 mm in 0.2 mm steps (flexibles 0 → 3 mm in 0.3), each step labelled on the left tower.
                var flex = ProjectConverter.MaterialOf(SlicerProfiles.FilamentType(filament)) is "TPU" or "TPE";
                var step = flex ? 0.3 : 0.2;
                const double bandH = 4, baseH = 0.6;
                var mesh = new Mesh().Box(-2, -2, 0, 64, 14, baseH).Box(0, 0, 0, 12, 12, baseH + 11 * bandH).Box(50, 0, 0, 62, 12, baseH + 11 * bandH);
                for (var i = 0; i < 11; i++)
                {
                    double z0 = baseH + i * bandH, len = Math.Round(i * step, 2);
                    job.Retracts.Add(new RetractBand(i == 0 ? 0 : z0, z0 + bandH, len));
                    var t = len.ToString("0.0", Inv);
                    mesh.FrontNumber(t, 6 - Mesh.NumberWidth(t, 3.2, 0.8) / 2, z0 + 0.4, 3.2, 0.8, 0.6);
                }
                job.TopZ = baseH + 11 * bandH;
                var file = Path.Combine(work, "retraction_towers.stl");
                mesh.WriteStl(file);
                models.Add(file);
                // Plain retractions only: no wipe, nothing extra pushed back, so each move is exactly the band's length.
                Set(fil, "filament_wipe", "0");
                Set(fil, "filament_retract_restart_extra", "0");
                Set(fil, "filament_retraction_minimum_travel", "1");
                Set(fil, "filament_retract_when_changing_layer", "1");
                Set(machine, "wipe", "0");
                Set(machine, "retract_restart_extra", "0");
                Set(process, "wall_loops", "2");
                Set(process, "sparse_infill_density", "15%");
                break;
            }

            case CalibrationKind.Ironing:
            {
                // The flow patches again, with ironed tops: 10% ironing flow as sliced, scaled per patch.
                job.IroningFlows = new List<double> { 4, 6, 8, 10, 12, 15, 18, 22, 26 };
                for (var i = 1; i <= job.IroningFlows.Count; i++)
                {
                    var label = i.ToString(Inv);
                    var m = new Mesh().Box(0, 8, 0, 24, 32, 2.0).Box(0, 0, 0, 24, 8.5, 1.0)
                        .Number(label, 12 - Mesh.NumberWidth(label) / 2, 1, 0.8, 1.6);
                    var f = Path.Combine(work, $"patch_{i}.stl");
                    m.WriteStl(f);
                    models.Add(f);
                }
                Set(process, "top_shell_layers", "5");
                Set(process, "bottom_shell_layers", "3");
                Set(process, "ironing_type", "top");
                Set(process, "ironing_flow", "10%");
                fil.Remove("filament_ironing_flow");   // the test sets it, not an earlier result
                break;
            }
        }

        if (kind == CalibrationKind.WallSpeed)
        {
            var speeds = WallSpeed.Speeds(ProcessWizard.MaxFlowOf(fil).Limit);
            job.Speeds = WallSpeed.Bands(speeds);
            job.TopZ = speeds.Count * WallSpeed.Band;
            job.Machine = machineName;
            var file = Path.Combine(work, "wall_speed.stl");
            WallSpeed.Model(speeds).WriteStl(file);
            models.Add(file);
            Set(process, "layer_height", "0.2");
            Set(process, "wall_loops", "2");
            Set(process, "top_shell_layers", "0");
            Set(process, "bottom_shell_layers", "2");
            Set(process, "sparse_infill_density", "0%");
            Set(process, "seam_position", "back");
            // The blocks' average, so the slicer's time is about right (each gets its own speed afterwards).
            Set(process, "outer_wall_speed", Math.Round(speeds.Count / speeds.Sum(s => 1.0 / s)).ToString(Inv));
            // Every block at exactly the speed on its front: nothing slows a layer down, and nothing is skipped yet.
            Set(fil, "slow_down_for_layer_cooling", "0");
            Set(machine, "resonance_avoidance", "0");
        }

        if (kind == CalibrationKind.ZOffset)
        {
            // One 150 mm sheet, one layer at the profile's own height, centred on the bed: the whole area at once.
            job.ZSteps = ZLadder.Looks.Select(l => l.Change).ToList();
            job.Sheet = true;
            job.Machine = machineName;
            job.BaseZ = Num(machine["z_offset"]) ?? 0;
            var file = Path.Combine(work, "first_layer.stl");
            ZLadder.Model().WriteStl(file);
            models.Add(file);
            Set(process, "top_shell_layers", "1");
            Set(process, "bottom_shell_layers", "1");
            Set(process, "sparse_infill_density", "0%");
        }

        status?.Report($"Slicing the {job.Title.ToLowerInvariant()} test with {SlicerProfiles.Pretty(filament)}…");
        var machineFile = Path.Combine(work, "machine.json");
        var processFile = Path.Combine(work, "process.json");
        var filamentFile = Path.Combine(work, "filament.json");
        await File.WriteAllTextAsync(machineFile, machine.ToJsonString(), ct);
        await File.WriteAllTextAsync(processFile, process.ToJsonString(), ct);
        await File.WriteAllTextAsync(filamentFile, fil.ToJsonString(), ct);
        var outDir = Path.Combine(work, "out");
        Directory.CreateDirectory(outDir);
        var args = new List<string> { "--load-settings", $"{machineFile};{processFile}", "--load-filaments", filamentFile,
                                      "--slice", "0", "--outputdir", outDir };
        if (partsList != null) args.AddRange(new[] { "--load-assemble-list", partsList });   // the list asks for arranging itself
        else
        {
            args.AddRange(new[] { "--arrange", "1" });
            args.AddRange(models);
        }
        await ProjectConverter.RunSlicerAsync("slicing the test print", work, ct, args.ToArray());
        var sliced = Directory.EnumerateFiles(outDir, "*.gcode").FirstOrDefault()
                     ?? throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't slice the test print. Its log (00000.log) is in {work}.");
        AddPicture(sliced, models, fil, machine);

        status?.Report("Setting the test values…");
        var safe = ProjectStore.SafeName($"Calibration {job.Title} {SlicerProfiles.Pretty(filament)} T{head}");
        var adjusted = Path.Combine(work, "adjusted.gcode");
        var lines = File.ReadLines(sliced);
        IEnumerable<string> result = kind switch
        {
            CalibrationKind.Cooling => FanPerLayer(lines, z => FanAt(job.Fans, z)),
            CalibrationKind.Flow or CalibrationKind.FlowFine => ScaleFlow(lines, name => PatchIndex(name) is int i && i >= 1 && i <= job.Factors.Count ? job.Factors[i - 1] : null),
            CalibrationKind.PressureAdvance => PerLayer(lines, z => $"SET_PRESSURE_ADVANCE ADVANCE={Math.Max(0, job.Start + job.PerMm * z).ToString("0.####", Inv)}",
                                                        dropExisting: "SET_PRESSURE_ADVANCE"),
            CalibrationKind.Temperature => PerLayer(lines, z => $"M104 S{BandAt(job.Bands, z).Temp}"),
            CalibrationKind.Retraction => Retractions(lines, z => RetractAt(job.Retracts, z)),
            CalibrationKind.Ironing => ScaleIroning(lines, name => PatchIndex(name) is int i && i >= 1 && i <= job.IroningFlows.Count ? job.IroningFlows[i - 1] / 10 : null),
            CalibrationKind.ZOffset or CalibrationKind.Fit => lines,
            CalibrationKind.WallSpeed => OuterWallSpeed(lines, z => WallSpeed.SpeedAt(job.Speeds, z), maxSpeed),
            _ => RampSpeed(lines, z => job.Start + job.PerMm * Math.Max(0, z - job.FromZ), job.FromZ, maxSpeed),
        };
        await Task.Run(() => File.WriteAllLines(adjusted, result), ct);

        // Sliced for the first head: renumber to the one asked for (the moves stay the same; the printer applies its offsets).
        var final = Path.Combine(work, safe + ".gcode");
        if (head == 0) File.Move(adjusted, final, true);
        else
        {
            var perm = GcodeRemap.Permutation(new Dictionary<int, int> { [0] = head }, Math.Max(4, heads))!;
            await Task.Run(() => GcodeRemap.Apply(adjusted, final, perm), ct);
        }
        job.Gcode = final;
        (job.Minutes, job.Grams) = Estimates(final);
        Save(job);
        Log.Info($"Calibration: {job.Title} test for {SlicerProfiles.Pretty(filament)} on {printerName} T{head} made ({job.Minutes:0} min, {job.Grams:0.#} g)");
        return job;
    }

    /// <summary>The process wizard's best-looking 0.20 mm settings for a filament, flattened.</summary>
    static JsonObject QualityProcess(JsonObject filament)
    {
        var (preset, flat) = ProcessWizard.Build("fit test", new ProcessChoices(0.20, ProcessGoal.Quality, ProcessStrength.Standard, false,
                                                 BrimChoice.Off, false, "this filament", ProcessWizard.MaxFlowOf(filament).Limit));
        foreach (var (key, value) in preset)
            if (key != "inherits") flat[key] = value?.DeepClone();
        return flat;
    }

    /// <summary>
    /// The slicer's command line can't draw the plate picture, so the printer's screen would show its rabbit: draw the
    /// test's models side by side in the filament's colour and put that in the header. A failure only costs the picture.
    /// </summary>
    public static void AddPicture(string gcode, List<string> models, JsonObject filament, JsonObject machine)
    {
        try
        {
            var color = System.Windows.Media.Color.FromRgb(0xE8, 0x8A, 0x3C);
            var hex = (filament["filament_colour"] as JsonArray)?.FirstOrDefault()?.ToString() ?? filament["filament_colour"]?.ToString();
            if (hex is { Length: >= 7 } && hex[0] == '#' && uint.TryParse(hex[1..7], NumberStyles.HexNumber, Inv, out var rgb))
                color = System.Windows.Media.Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
            var parts = new List<(Mesh, System.Windows.Media.Color, double)>();
            double x = 0;
            foreach (var file in models)
            {
                var mesh = Mesh.ReadStl(file);
                var xs = mesh.Faces.SelectMany(t => t).Select(v => (double)v.X).DefaultIfEmpty(0).ToList();
                parts.Add((mesh, color, x - xs.Min()));
                x += xs.Max() - xs.Min() + 5;
            }
            var png = ModelPreview.Render(parts);
            if (png.Length > 0) ProjectConverter.AddThumbnails(gcode, png, ProjectConverter.ThumbnailSizes(machine));
        }
        catch (Exception e) { Log.Warn("Calibration: no picture for the printer's screen", e); }
    }

    // ---- gcode adjustments (pure, so they can be tested) ---------------------------------------

    static readonly Regex Word = new(@"(?<=\s)([XYZEF])(-?\d*\.?\d+)", RegexOptions.Compiled);

    static bool IsMove(string line) => line.StartsWith("G1 ") || line.StartsWith("G0 ") || line.StartsWith("G2 ") || line.StartsWith("G3 ");

    /// <summary>"patch_3.stl_id_2_copy_0" → 3.</summary>
    public static int? PatchIndex(string objectName) =>
        Regex.Match(objectName, @"patch_(\d+)\.stl") is { Success: true } m ? int.Parse(m.Groups[1].Value, Inv) : null;

    /// <summary>Flow test: inside each labelled object, every extruding move gets that object's multiplier on its E.</summary>
    public static IEnumerable<string> ScaleFlow(IEnumerable<string> lines, Func<string, double?> factorFor)
    {
        double? factor = null;
        foreach (var line in lines)
        {
            if (line.StartsWith("EXCLUDE_OBJECT_START NAME="))
                factor = factorFor(line["EXCLUDE_OBJECT_START NAME=".Length..].Trim());
            else if (line.StartsWith("EXCLUDE_OBJECT_END")) factor = null;
            else if (factor is { } f && IsMove(line) && (line.Contains(" X") || line.Contains(" Y")))
            {
                yield return Word.Replace(line, m => m.Groups[1].Value == "E" && double.TryParse(m.Groups[2].Value, NumberStyles.Float, Inv, out var e) && e > 0
                    ? "E" + (e * f).ToString("0.#####", Inv) : m.Value);
                continue;
            }
            yield return line;
        }
    }

    /// <summary>
    /// After each layer change, the command for that layer's height (only when it changes). Lines starting with
    /// <paramref name="dropExisting"/> that slicer wrote are left out, so nothing overrides the test.
    /// </summary>
    public static IEnumerable<string> PerLayer(IEnumerable<string> lines, Func<double, string> commandAt, string? dropExisting = null)
    {
        double z = 0;
        string? last = null;
        var started = false;
        foreach (var line in lines)
        {
            if (dropExisting != null && line.StartsWith(dropExisting)) continue;
            yield return line;
            if (line.StartsWith(";Z:") && double.TryParse(line[3..], NumberStyles.Float, Inv, out var lz)) z = lz;
            else if (line.StartsWith(";AFTER_LAYER_CHANGE")) started = true;
            if (started && line.StartsWith(";AFTER_LAYER_CHANGE"))
            {
                var cmd = commandAt(z);
                if (cmd != last) { yield return cmd; last = cmd; }
            }
        }
    }

    /// <summary>
    /// Cooling test: the slicer's own part-fan commands (M106 S…) during the layers are left out, and each layer gets the
    /// fan for its height (0–100%). The base prints with the fan off, as a first layer should; the fan goes off again
    /// where the end gcode starts. Other fans (M106 P…) are left as the slicer set them.
    /// </summary>
    public static IEnumerable<string> FanPerLayer(IEnumerable<string> lines, Func<double, int?> percentAt)
    {
        double z = 0;
        var started = false;
        var ended = false;
        string? last = null;
        foreach (var line in lines)
        {
            if (started && !ended && line.StartsWith("; MACHINE_END_GCODE_START"))
            {
                ended = true;
                yield return "M106 S0";
            }
            if (started && !ended && line.StartsWith("M106 S")) continue;
            if (line.StartsWith("M107") && !line.Contains(" P")) last = null;   // fan off: set it again next layer
            yield return line;
            if (line.StartsWith(";Z:") && double.TryParse(line[3..], NumberStyles.Float, Inv, out var lz)) z = lz;
            else if (line.StartsWith(";AFTER_LAYER_CHANGE") && !ended)
            {
                started = true;
                var pct = percentAt(z);
                var cmd = $"M106 S{((Math.Clamp(pct ?? 0, 0, 100) * 255 + 50) / 100).ToString(Inv)}";   // % → 0–255, rounded
                if (cmd != last) { yield return cmd; last = cmd; }
            }
        }
    }

    /// <summary>The fan % for a height: off on the base, then the band's.</summary>
    public static int? FanAt(List<FanBand> bands, double z) =>
        z <= 0.65 ? 0 : (bands.FirstOrDefault(b => z > b.From && z <= b.To + 0.001) ?? bands.LastOrDefault())?.Percent;

    /// <summary>
    /// Raised height numbers on a front face (y = 0), each centred on its height: around <paramref name="x"/> when
    /// <paramref name="centered"/>, else starting there.
    /// </summary>
    public static Mesh HeightMarks(Mesh mesh, IEnumerable<double> marks, double x, bool centered)
    {
        const double h = 4, bar = 0.8;
        foreach (var m in marks)
        {
            var t = m.ToString("0", Inv);
            mesh.FrontNumber(t, centered ? x - Mesh.NumberWidth(t, h, bar) / 2 : x, m - h / 2, h, bar, 0.6);
        }
        return mesh;
    }

    const double FilamentArea = Math.PI * 1.75 * 1.75 / 4;

    /// <summary>
    /// Max flow test: from <paramref name="fromZ"/> up, each extruding move is given the feed rate that melts
    /// <paramref name="flowAt"/>(height) mm³/s. The slicer's own speed comes back on the next move it didn't set one for.
    /// </summary>
    public static IEnumerable<string> RampSpeed(IEnumerable<string> lines, Func<double, double> flowAt, double fromZ, double maxMmPerS = 500) =>
        // Never past the printer's top speed (the vase's first and last turns taper the flow to nothing).
        SetSpeed(lines, (_, z, dist, e) => z >= fromZ ? Math.Min(dist * flowAt(z) / (e * FilamentArea), maxMmPerS) : null);

    /// <summary>Wall speed test: each outer wall move gets the speed for its height (mm/s; null keeps the slicer's).</summary>
    public static IEnumerable<string> OuterWallSpeed(IEnumerable<string> lines, Func<double, double?> speedAt, double maxMmPerS = 500) =>
        SetSpeed(lines, (type, z, _, _) => type == "Outer wall" && speedAt(z) is { } v ? Math.Min(v, maxMmPerS) : null);

    /// <summary>
    /// Gives extruding moves a speed of their own (mm/s, or null to keep the slicer's), from the line's type, its height, its
    /// length and the filament it pushes. The slicer's own speed comes back on the next move it didn't set one for.
    /// </summary>
    static IEnumerable<string> SetSpeed(IEnumerable<string> lines, Func<string, double, double, double, double?> speedFor)
    {
        var type = "";
        double x = 0, y = 0, z = 0;
        string slicerF = "";
        var changed = false;
        var relative = false;   // G91 in the start gcode: positions are steps until G90
        foreach (var raw in lines)
        {
            var line = raw;
            if (line.StartsWith("G91")) relative = true;
            else if (line.StartsWith("G90")) relative = false;
            if (line.StartsWith(";TYPE:")) type = line[6..].Trim();
            if (!IsMove(line)) { yield return line; continue; }
            double? nx = null, ny = null, nz = null, e = null;
            string? f = null;
            foreach (Match m in Word.Matches(line))
            {
                var v = double.Parse(m.Groups[2].Value, Inv);
                switch (m.Groups[1].Value)
                {
                    case "X": nx = v; break;
                    case "Y": ny = v; break;
                    case "Z": nz = v; break;
                    case "E": e = v; break;
                    case "F": f = m.Groups[2].Value; break;
                }
            }
            if (f != null) slicerF = f;
            var (px, py, pz) = (x, y, z);
            (x, y, z) = relative ? (x + (nx ?? 0), y + (ny ?? 0), z + (nz ?? 0)) : (nx ?? x, ny ?? y, nz ?? z);
            var dist = Math.Sqrt((x - px) * (x - px) + (y - py) * (y - py) + (z - pz) * (z - pz));
            if (line.StartsWith("G1 ") && e is > 0 && dist > 0 && speedFor(type, z, dist, e.Value) is { } speed)
            {
                var feed = speed * 60;   // mm/min
                var noF = Regex.Replace(line, @"\sF-?\d*\.?\d+", "");
                var comment = noF.IndexOf(';');
                line = comment < 0 ? $"{noF} F{feed.ToString("0", Inv)}" : $"{noF[..comment].TrimEnd()} F{feed.ToString("0", Inv)} {noF[comment..]}";
                changed = true;
            }
            else if (changed && f == null && slicerF.Length > 0)
            {
                // This move relied on the speed set before: give it the slicer's own back.
                var comment = line.IndexOf(';');
                line = comment < 0 ? $"{line} F{slicerF}" : $"{line[..comment].TrimEnd()} F{slicerF} {line[comment..]}";
                changed = false;
            }
            else if (f != null) changed = false;
            yield return line;
        }
    }

    /// <summary>Ironing test: inside each labelled object, only the ironing passes get that object's multiplier on their E.</summary>
    public static IEnumerable<string> ScaleIroning(IEnumerable<string> lines, Func<string, double?> factorFor)
    {
        double? factor = null;
        var ironing = false;
        foreach (var line in lines)
        {
            if (line.StartsWith("EXCLUDE_OBJECT_START NAME=")) factor = factorFor(line["EXCLUDE_OBJECT_START NAME=".Length..].Trim());
            else if (line.StartsWith("EXCLUDE_OBJECT_END")) factor = null;
            else if (line.StartsWith(";TYPE:")) ironing = line.StartsWith(";TYPE:Ironing");
            else if (ironing && factor is { } f && IsMove(line) && (line.Contains(" X") || line.Contains(" Y")))
            {
                yield return Word.Replace(line, m => m.Groups[1].Value == "E" && double.TryParse(m.Groups[2].Value, NumberStyles.Float, Inv, out var e) && e > 0
                    ? "E" + (e * f).ToString("0.#####", Inv) : m.Value);
                continue;
            }
            yield return line;
        }
    }

    static readonly Regex EOnly = new(@"^G1 E(-?)(\d*\.?\d+)(\s+F\d+(\.\d+)?)?\s*$", RegexOptions.Compiled);

    /// <summary>
    /// Retraction test: from the first layer on, every plain retraction (G1 E-…) and the push back that follows it
    /// (G1 E…) become the length for that height. Needs wipe off and no extra restart, so they come in exact pairs.
    /// </summary>
    public static IEnumerable<string> Retractions(IEnumerable<string> lines, Func<double, double> lengthAt)
    {
        double z = 0;
        var started = false;
        double? pending = null;   // what the last retraction pulled back, pushed back by the next E-only move
        foreach (var line in lines)
        {
            if (line.StartsWith(";LAYER_CHANGE")) started = true;
            else if (line.StartsWith(";Z:") && double.TryParse(line[3..], NumberStyles.Float, Inv, out var lz)) z = lz;
            var m = started ? EOnly.Match(line) : Match.Empty;
            if (m.Success)
            {
                var feed = m.Groups[3].Value;
                if (m.Groups[1].Value == "-")
                {
                    var len = lengthAt(z);
                    pending = len;
                    yield return $"G1 E-{len.ToString("0.###", Inv)}{feed}";
                    continue;
                }
                if (pending is { } back)
                {
                    pending = null;
                    yield return $"G1 E{back.ToString("0.###", Inv)}{feed}";
                    continue;
                }
            }
            yield return line;
        }
    }

    public static double RetractAt(List<RetractBand> bands, double z) =>
        (bands.FirstOrDefault(b => z > b.From && z <= b.To + 0.001) ?? (z <= 0 || bands.Count == 0 ? bands.FirstOrDefault() : bands[^1]))?.Length ?? 0.8;

    public static TempBand BandAt(List<TempBand> bands, double z) =>
        bands.FirstOrDefault(b => z > b.From && z <= b.To + 0.001) ?? (z <= 0 || bands.Count == 0 ? bands.FirstOrDefault() ?? new TempBand(0, 0, 210) : bands[^1]);

    // ---- results ------------------------------------------------------------------------------

    /// <summary>The new flow ratio from the smoothest patch (1–9).</summary>
    public static double FlowFor(CalibrationJob j, int patch) => Math.Round(j.BaseFlow * j.Factors[patch - 1], 3);

    /// <summary>Pressure advance or max flow at a measured height (mm from the bed).</summary>
    public static double ValueAt(CalibrationJob j, double heightMm) =>
        j.Kind == CalibrationKind.PressureAdvance
            ? Math.Round(Math.Max(0, j.Start + j.PerMm * heightMm), 4)
            : Math.Round(j.Start + j.PerMm * Math.Max(0, heightMm - j.FromZ), 1);

    /// <summary>What to save as max flow: a little under where it failed, so it never prints at the edge.</summary>
    public static double SafeMaxFlow(double failedAt) => Math.Round(failedAt * 0.9, 1);

    /// <summary>
    /// Saves a calibrated value into the filament preset: one of yours is changed in place (and synced to your other
    /// PCs); a built-in one gets a new preset of yours built on it. Returns the preset's name.
    /// </summary>
    public static string SaveResult(CalibrationJob job, string key, string value, string note, string? extraKey = null, string? extraValue = null)
    {
        var (file, name, preset) = PresetFor(job.Filament, key, extraKey);

        WriteValue(preset, key, value, note, extraKey, extraValue);
        // Fine flow saves flow's key: its own note line marks it done on another PC, and a flow result makes the fine
        // one out of date (that range was measured around the flow before it).
        if (key == "filament_flow_ratio") WriteFlowFineNote(preset, job, value, note);
        if (key == "overhang_fan_speed" && double.TryParse(value, NumberStyles.Float, Inv, out var fan))
        {
            // The cooling result: overhang and bridge fan on, and the lowest fan never above the new top one.
            var count = Math.Max(1, (preset["filament_extruder_variant"] as JsonArray)?.Count ?? 1);
            SetList(preset, "enable_overhang_bridge_fan", "1", count);
            if (Num(SlicerProfiles.Flatten("filament", job.Filament)["fan_min_speed"]) is { } min && min > fan)
                SetList(preset, "fan_min_speed", value, count);
        }
        WritePreset(file, preset);
        SlicerProfiles.Reload();
        FilamentPicks.Forget();   // a copy of a built-in was made (or a preset changed): the spool picks it now
        job.Saved = DateTime.Now;
        job.SavedAs = name;
        Save(job);
        Log.Info($"Calibration: {key} = {value} saved in \"{name}\" ({note})");
        return name;
    }

    /// <summary>
    /// Saves a fit test: into the process presets picked, and as a note in the filament preset, which marks the step done
    /// and gives the numbers to process presets made later. Returns the filament preset's name.
    /// </summary>
    public static string SaveFit(CalibrationJob job, FitResult result, IEnumerable<string> processes)
    {
        foreach (var p in processes) FitTest.Save(p, result, job.Filament);
        var (file, name, preset) = PresetFor(job.Filament);
        EditNotes(preset, FitTest.NoteKey, FitTest.Note(result, $"fit test, on {job.Printer} T{job.Head}, {DateTime.Now:yyyy-MM-dd}"));
        WritePreset(file, preset);
        SlicerProfiles.Reload();
        FilamentPicks.Forget();
        job.Saved = DateTime.Now;
        job.SavedAs = name;
        Save(job);
        return name;
    }

    /// <summary>Puts a value in a preset (every per-extruder entry) and its source in filament_notes, replacing an older note for it.</summary>
    public static void WriteValue(JsonObject preset, string key, string value, string note, string? extraKey = null, string? extraValue = null)
    {
        var count = Math.Max(1, (preset["filament_extruder_variant"] as JsonArray)?.Count ?? 1);
        SetList(preset, key, value, count);
        if (extraKey != null && extraValue != null) SetList(preset, extraKey, extraValue, count);
        if (key == "pressure_advance") SetList(preset, "enable_pressure_advance", "1", count);

        WriteNote(preset, key, value, note);
    }

    /// <summary>
    /// Fine flow's own note line. It saves the same setting as flow, and a plain note under that key is flow's, so
    /// without this line a tested fine flow would look undone on another PC (see <see cref="CalibrationStatus.NoteKeyOf"/>).
    /// </summary>
    public static void WriteFineFlowNote(JsonObject preset, string value, string note) =>
        WriteNote(preset, CalibrationStatus.NoteKeyOf(WizardStep.FlowFine), value, note);

    /// <summary>
    /// The fine-flow note for a flow result: a fine-flow result writes it, and any other flow result drops it, because
    /// fine flow is a range around the flow that was saved when it ran. A kept value changes no flow, so it keeps it.
    /// </summary>
    public static void WriteFlowFineNote(JsonObject preset, CalibrationJob job, string value, string note)
    {
        if (job.Kind == CalibrationKind.FlowFine) WriteFineFlowNote(preset, value, note);
        else DropFineFlowNote(preset);
    }

    /// <summary>Removes fine flow's note line: the flow it was measured around has changed.</summary>
    public static void DropFineFlowNote(JsonObject preset) =>
        EditNotes(preset, CalibrationStatus.NoteKeyOf(WizardStep.FlowFine), null);

    /// <summary>Replaces the note for a setting in filament_notes (what says which test set it). The value is not changed.</summary>
    static void WriteNote(JsonObject preset, string key, string value, string note) =>
        EditNotes(preset, key, $"{key}: {value} ({note})");

    /// <summary>Replaces a key's note line in filament_notes, or removes it when <paramref name="line"/> is null.</summary>
    static void EditNotes(JsonObject preset, string key, string? line)
    {
        var notes = (preset["filament_notes"] as JsonArray)?.FirstOrDefault()?.ToString() ?? preset["filament_notes"]?.ToString() ?? "";
        var kept = notes.Split('\n').Where(l => l.Trim().Length > 0 && !l.StartsWith(key + ":")).ToList();
        if (line != null) kept.Add(line);
        preset["filament_notes"] = new JsonArray(JsonValue.Create(string.Join("\n", kept)));
    }

    /// <summary>
    /// Marks a test done without running it, keeping the value the preset has now. The note is the record: it is what
    /// marks the step done, here and on another PC. No value changes. A built-in preset gets a copy of yours, as a
    /// saved result does. Returns the preset's name.
    /// </summary>
    public static string KeepValue(string preset, string key, string value)
    {
        var (file, name, kept) = PresetFor(preset);
        return MarkDone(file, name, kept, key, value);
    }

    /// <summary>
    /// <see cref="KeepValue(string,string,string)"/> for a preset file in another folder. The tests use a temp folder,
    /// so they never write a real preset.
    /// </summary>
    public static string KeepValue(string preset, string key, string value, string folder)
    {
        var file = Directory.EnumerateFiles(folder, "*.json")
                            .FirstOrDefault(f => ReadName(f) == preset)
                   ?? Path.Combine(folder, preset + ".json");
        var kept = JsonNode.Parse(File.ReadAllText(file)) as JsonObject
                   ?? throw new InvalidDataException("The preset can't be read.");
        return MarkDone(file, preset, kept, key, value);
    }

    /// <summary>The last part of KeepValue, once the preset is known: the note, a safe write, and the news to the app.</summary>
    static string MarkDone(string file, string name, JsonObject preset, string key, string value)
    {
        WriteNote(preset, key, value, $"kept the preset's value, marked done {DateTime.Now:yyyy-MM-dd}");
        WritePreset(file, preset);
        SlicerProfiles.Reload();
        FilamentPicks.Forget();   // a copy of a built-in was made (or a preset changed): the spool picks it now
        // The printer card's calibration line follows Changed, so it shows the new count at once, not at the next poll.
        Changed?.Invoke();
        Log.Info($"Calibration: {key} = {value} kept in \"{name}\" (marked done without a test)");
        return name;
    }

    /// <summary>The "name" a preset file gives itself, or null if the file isn't a preset.</summary>
    static string? ReadName(string file)
    {
        try { return (JsonNode.Parse(File.ReadAllText(file)) as JsonObject)?["name"]?.ToString(); }
        catch { return null; }
    }

    /// <summary>
    /// Writes a filament preset safely: the new text goes to a temp file first, then swaps in over the old one, which
    /// stays beside it as <c>.bak</c>. A crash or a full disk in the middle can't leave a half-written preset, which
    /// would lose the calibration for every spool that uses it.
    /// </summary>
    internal static void WritePreset(string file, JsonObject preset)
    {
        var json = preset.ToJsonString(new JsonSerializerOptions { WriteIndented = true });
        var tmp = file + ".tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        if (File.Exists(file)) File.Replace(tmp, file, file + ".bak", ignoreMetadataErrors: true);
        else File.Move(tmp, file);
    }

    /// <summary>The preset to change: one of yours in place, or a new one of yours built on a built-in.</summary>
    static (string File, string Name, JsonObject Preset) PresetFor(string preset, params string?[] copy)
    {
        SlicerProfiles.Reload();
        if (SlicerProfiles.UserNames("filament").Contains(preset))
        {
            var mine = SlicerProfiles.FileOf("filament", preset)!;
            return (mine, preset, JsonNode.Parse(File.ReadAllText(mine)) as JsonObject
                    ?? throw new InvalidDataException("The preset can't be read."));
        }
        var flat = SlicerProfiles.Flatten("filament", preset);
        var dir = Path.Combine(SlicerProfiles.AppData, "user", "default", "filament");
        Directory.CreateDirectory(dir);
        var stem = Regex.Replace(SlicerProfiles.Pretty(preset), @"\s*@\S+.*$", "").Trim();
        var name = $"{stem} (calibrated {DateTime.Now:yyyy-MM-dd})";
        for (var n = 2; File.Exists(Path.Combine(dir, name + ".json")); n++) name = $"{stem} (calibrated {DateTime.Now:yyyy-MM-dd} {n})";
        var file = Path.Combine(dir, name + ".json");
        var created = new JsonObject
        {
            ["from"] = "User", ["inherits"] = preset, ["name"] = name, ["filament_settings_id"] = name,
            ["version"] = flat["version"]?.DeepClone() ?? "2.4.0.20",
            ["filament_extruder_variant"] = flat["filament_extruder_variant"]?.DeepClone(),
        };
        foreach (var k in copy.Append("filament_notes").OfType<string>().Distinct())
            if (flat[k] is { } v) created[k] = v.DeepClone();
        File.WriteAllText(Path.ChangeExtension(file, ".info"),
            $"sync_info = \nuser_id = \nsetting_id = \nbase_id = {flat["setting_id"]?.ToString() ?? ""}\nupdated_time = {DateTimeOffset.UtcNow.ToUnixTimeSeconds()}\n");
        // The caller writes the preset file, then calls FilamentPicks.Forget. Forgetting here, before the file is on
        // disk, made the next pick read the folder without the copy and keep that list for up to two minutes.
        return (file, name, created);
    }

    static void SetList(JsonObject o, string key, string value, int count)
    {
        o[key] = o[key] is JsonArray a && a.Count > 0
            ? new JsonArray(a.Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray())
            : new JsonArray(Enumerable.Range(0, count).Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray());
    }

    // ---- helpers ------------------------------------------------------------------------------

    /// <summary>Sets a flattened setting: every entry of a per-extruder list, or the plain value.</summary>
    static void Set(JsonObject o, string key, string value)
    {
        o[key] = o[key] is JsonArray a && a.Count > 0
            ? new JsonArray(a.Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray())
            : JsonValue.Create(value);
    }

    static double? Num(JsonNode? n)
    {
        var s = n is JsonArray a ? a.FirstOrDefault()?.ToString() : n?.ToString();
        return double.TryParse(s?.TrimEnd('%'), NumberStyles.Float, Inv, out var v) ? v : null;
    }

    static (double Minutes, double Grams) Estimates(string gcode)
    {
        double minutes = 0, grams = 0;
        foreach (var l in File.ReadLines(gcode))
        {
            if (l.StartsWith("; total filament used [g] = ")) double.TryParse(l[(l.IndexOf('=') + 1)..].Trim(), NumberStyles.Float, Inv, out grams);
            else if (l.StartsWith("; estimated printing time (normal mode) = ") && minutes == 0)
                foreach (Match m in Regex.Matches(l, @"(\d+)([dhms])"))
                    minutes += int.Parse(m.Groups[1].Value, Inv) * m.Groups[2].Value switch { "d" => 1440, "h" => 60, "m" => 1, _ => 1 / 60.0 };
        }
        return (Math.Round(minutes), grams);
    }

    // ---- the jobs list (so a result can be entered after the print, even after a restart) --------

    public static List<CalibrationJob> Jobs() => All().Where(j => !j.Gone).ToList();

    static List<CalibrationJob> All()
    {
        try { return File.Exists(JobsFile) ? JsonSerializer.Deserialize<List<CalibrationJob>>(File.ReadAllText(JobsFile)) ?? new() : new(); }
        catch (Exception e) { Log.Warn("Calibration: the list of test prints can't be read", e); return new(); }
    }

    static readonly object JobsGate = new();

    public static void Save(CalibrationJob job)
    {
        lock (JobsGate)
        {
            Write(All().Where(j => j.Id != job.Id).Append(job));
        }
        Changed?.Invoke();
    }

    public static void Forget(CalibrationJob job)
    {
        lock (JobsGate)
        {
            // One that printed may be on another paired PC's list too: it is kept as set aside, so it goes there as well.
            var others = All().Where(j => j.Id != job.Id);
            job.Gone = true;
            Write(job.Printed != null ? others.Append(job) : others);
        }
        Changed?.Invoke();
    }

    static void Write(IEnumerable<CalibrationJob> jobs)
    {
        Directory.CreateDirectory(Root);
        var file = JobsFile;
        File.WriteAllText(file + ".tmp", JsonSerializer.Serialize(jobs.OrderByDescending(j => j.Made).Take(40), new JsonSerializerOptions { WriteIndented = true }));
        File.Move(file + ".tmp", file, overwrite: true);
    }

    /// <summary>The tests other paired PCs should know: the ones that printed, with their results.</summary>
    public static List<CalibrationJob> Shared() => All().Where(j => j.Printed != null).ToList();

    /// <summary>
    /// Takes over tests from another paired PC. The same test in both lists: the one further along counts (set aside,
    /// then saved, then printed). True when something changed here.
    /// </summary>
    public static bool Merge(IEnumerable<CalibrationJob> theirs)
    {
        static int Stage(CalibrationJob j) => j.Gone ? 3 : j.Saved != null ? 2 : j.Printed != null ? 1 : 0;
        var changed = false;
        lock (JobsGate)
        {
            var all = All();
            foreach (var j in theirs.Where(j => j is { Printed: not null, Id.Length: > 0 }))
            {
                var mine = all.FindIndex(x => x.Id == j.Id);
                if (mine >= 0 && Stage(all[mine]) >= Stage(j)) continue;
                // Older than everything a full list keeps: it would be dropped again at once.
                if (mine < 0 && all.Count >= 40 && j.Made < all.Min(x => x.Made)) continue;
                if (mine >= 0) all[mine] = j; else all.Add(j);
                changed = true;
            }
            if (changed) Write(all);
        }
        if (changed) Changed?.Invoke();
        return changed;
    }

    /// <summary>
    /// Marks tests the printer's history shows as printed. A print carries on after ForgeControl closes, so without
    /// this the test would still say "not printed yet" and only offer to print it again. Returns true if a job changed.
    /// </summary>
    public static bool MarkPrinted(IEnumerable<CalibrationJob> jobs, IEnumerable<(string File, DateTime Started)> prints)
    {
        var printed = prints.ToList();
        var changed = false;
        foreach (var j in jobs.Where(j => j.Printed == null && WasPrinted(j, printed)).ToList())
        {
            j.Printed = DateTime.Now;
            Save(j);
            changed = true;
        }
        return changed;
    }

    /// <summary>
    /// True when the printer's history has this test's file, started after the test was made (it printed without the
    /// app). The file name alone is not enough: a test made again has the same name as an older one, and that older
    /// print is often still in the history.
    /// </summary>
    public static bool WasPrinted(CalibrationJob job, IEnumerable<(string File, DateTime Started)> prints)
    {
        if (job.Gcode.Length == 0) return false;
        var name = Path.GetFileName(job.Gcode);
        // A minute of slack: the print's start time is the printer's clock and Made is this PC's, so a U1 that runs a
        // little behind would otherwise hide its own print. An older print of the same name is hours or days older.
        return prints.Any(p => string.Equals(Path.GetFileName(p.File), name, StringComparison.OrdinalIgnoreCase)
                               && p.Started >= job.Made.AddMinutes(-2));
    }

    public static event Action? Changed;

    /// <summary>Work folders of tests older than a week (their gcode is only needed to print them).</summary>
    static void CleanupOld()
    {
        try
        {
            var keep = Jobs().Where(j => j.Saved == null).Select(j => j.Id).ToHashSet();
            foreach (var d in Directory.EnumerateDirectories(Root))
                if (!keep.Contains(Path.GetFileName(d)) && Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-7))
                    try { Directory.Delete(d, true); } catch { }
        }
        catch { }
    }
}
