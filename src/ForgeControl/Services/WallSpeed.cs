using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>One wall speed tower block: printed from <c>From</c> to <c>To</c> mm with its outer wall at <c>Speed</c> mm/s.</summary>
public sealed record SpeedBand(double From, double To, int Speed);

/// <summary>
/// What a wall speed tower says about a printer: the outer wall speeds to skip (between <c>Min</c> and <c>Max</c>, which are
/// both clean), or none (<c>On</c> false).
/// </summary>
public sealed record WallSpeedResult(bool On, int Min, int Max, string Shown);

/// <summary>
/// The wall speed test: a hollow tower whose outer wall prints 10 mm/s faster each block up. At some speeds a printer's
/// motors and belts leave fine upright lines on a wall. The blocks that show them become the range the slicer keeps outer
/// walls out of (the printer profile's resonance avoidance), so it holds for every filament and print profile.
/// </summary>
public static class WallSpeed
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const double Band = 5, Size = 70, Cut = 40;
    const int From = 30, To = 150, Step = 10;

    /// <summary>The range's top when the fastest block is bad too: nothing faster was seen, so walls always go to the bottom end.</summary>
    public const int NoTop = 500;

    /// <summary>The speeds to print, slowest (the bottom block) first: up to what this filament melts cleanly (mm³/s; 0 = not known).</summary>
    public static List<int> Speeds(double maxFlow)
    {
        var area = ProcessWizard.LineArea(0.42, 0.2);
        var list = Enumerable.Range(0, (To - From) / Step + 1).Select(i => From + i * Step)
                             .Where(s => maxFlow <= 0 || s * area <= maxFlow * 0.9).ToList();
        if (list.Count < 7)
            throw new InvalidOperationException("This filament melts too slowly to try enough speeds. Load a PLA for this test: the result holds for every filament.");
        return list;
    }

    public static List<SpeedBand> Bands(IReadOnlyList<int> speeds) =>
        speeds.Select((s, i) => new SpeedBand(i * Band, (i + 1) * Band, s)).ToList();

    /// <summary>
    /// The tower: walls along X and along Y, and one across the corner (there a single motor does the work, and its lines show
    /// most). Each block has its speed raised at the left of the front.
    /// </summary>
    public static Mesh Model(IReadOnlyList<int> speeds)
    {
        var mesh = new Mesh().Prism(new[] { (0.0, 0.0), (Size, 0.0), (Size, Size - Cut), (Size - Cut, Size), (0.0, Size) }, 0, speeds.Count * Band);
        for (var i = 0; i < speeds.Count; i++) mesh.FrontNumber(speeds[i].ToString(Inv), 4, i * Band + 0.8, 3.4, 0.8, 0.6);
        return mesh;
    }

    /// <summary>The speed for a height, or null on the first layer (it prints as a first layer should).</summary>
    public static double? SpeedAt(List<SpeedBand> bands, double z) =>
        z < 0.3 || bands.Count == 0 ? null : (bands.FirstOrDefault(b => z > b.From + 1e-6 && z <= b.To + 0.001) ?? bands[^1]).Speed;

    /// <summary>
    /// The range to skip for the blocks that show lines: from the clean speed under the slowest of them to the clean one over
    /// the fastest. Throws, in plain words, when a range can't help.
    /// </summary>
    public static WallSpeedResult Work(IReadOnlyList<SpeedBand> bands, IReadOnlyCollection<int> bad)
    {
        var speeds = bands.Select(b => b.Speed).Order().ToList();
        var first = speeds.FindIndex(bad.Contains);
        var last = speeds.FindLastIndex(bad.Contains);
        if (first < 0) return new(false, speeds[0], speeds[^1], $"no speeds to skip: outer walls print at the speed the print profile asks for");
        if (speeds.All(bad.Contains))
            throw new InvalidOperationException("Every block shows lines, so no speed avoids them. Look for a loose belt or pulley, or try a different filament, then print it again.");
        // Every block tried up to here is bad: a little slower than the slowest one is the best guess there is.
        var min = first == 0 ? speeds[0] - Step : speeds[first - 1];
        if (last == speeds.Count - 1) return new(true, min, NoTop, $"outer walls print at {min} mm/s or slower (every faster block showed lines)");
        var max = speeds[last + 1];
        return new(true, min, max, $"outer walls skip the speeds between {min} and {max} mm/s" +
                                   (first == 0 ? $" ({min} wasn't tried: the slowest block showed lines too)" : ""));
    }

    /// <summary>Puts the range in the printer's profile.</summary>
    public static void Write(JsonObject machine, WallSpeedResult r)
    {
        Put("resonance_avoidance", r.On ? "1" : "0");
        if (!r.On) return;
        Put("min_resonance_avoidance_speed", r.Min.ToString(Inv));
        Put("max_resonance_avoidance_speed", r.Max.ToString(Inv));

        void Put(string key, string value) =>
            machine[key] = machine[key] is JsonArray a && a.Count > 0 ? new JsonArray(a.Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray()) : JsonValue.Create(value);
    }

    /// <summary>The range a flattened printer profile skips now, or null when it skips none.</summary>
    public static (int Min, int Max)? BandOf(JsonObject machine)
    {
        double? Num(string key) => double.TryParse((machine[key] is JsonArray a ? a.FirstOrDefault() : machine[key])?.ToString(), NumberStyles.Float, Inv, out var v) ? v : null;
        return Num("resonance_avoidance") == 1 && Num("min_resonance_avoidance_speed") is { } lo && Num("max_resonance_avoidance_speed") is { } hi && hi > lo
            ? ((int)Math.Round(lo), (int)Math.Round(hi)) : null;
    }

    /// <summary>
    /// The range the process wizard keeps a new preset's outer walls out of: wide enough for all your printers, as a print
    /// profile is used on each of them. Null when no printer profile can be read.
    /// </summary>
    public static (int Min, int Max)? BandForAll()
    {
        try
        {
            var all = SlicerProfiles.MachineProfiles().Select(m => BandOf(SlicerProfiles.Flatten("machine", m.Name))).OfType<(int Min, int Max)>().ToList();
            return all.Count == 0 ? null : (all.Min(b => b.Min), all.Max(b => b.Max));
        }
        catch (Exception e) { Log.Warn("Process wizard: couldn't read the printers' wall speeds", e); return null; }
    }

    /// <summary>Saves a tower's result in the printer profile it was printed with. Returns what it saved.</summary>
    public static WallSpeedResult Save(CalibrationJob job, IReadOnlyCollection<int> bad)
    {
        var result = Work(job.Speeds, bad);
        if (job.Machine is not { } name) throw new InvalidOperationException("This test doesn't know its printer profile.");
        SlicerProfiles.Reload();
        var file = SlicerProfiles.FileOf("machine", name) ?? throw new InvalidOperationException($"The printer profile \"{name}\" isn't there any more.");
        var preset = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? throw new InvalidDataException("The printer profile can't be read.");
        Write(preset, result);
        Calibration.WritePreset(file, preset);
        SlicerProfiles.Reload();
        job.Saved = DateTime.Now;
        job.SavedAs = name;
        Calibration.Save(job);
        Log.Info($"Calibration: wall speeds saved in \"{name}\": {result.Shown} (wall speed test on {job.Printer})");
        return result;
    }
}
