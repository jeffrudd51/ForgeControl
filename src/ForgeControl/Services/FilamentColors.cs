using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// What the color and blend cards found for each filament, the same on every paired PC: the color tools and the slicer
/// use it instead of guessing from the spool's color. A filament is its preset and its color, so any mix of measured
/// spools works together.
/// </summary>
public static class FilamentColors
{
    /// <param name="OnWhite">Seen on white: per channel the log of the light left per mm, in and out again. Null: not measured.</param>
    /// <param name="End">Seen on white: the color thick plastic ends at, 0 to 1.</param>
    /// <param name="Lit">Lit from behind: per channel the log of the light left per mm. Null: not measured.</param>
    /// <param name="WhiteLit">White, lit from behind: the mm that take the light down to a third. 0: not measured.</param>
    /// <param name="Solid">Solid plastic, from the side: the light it gives back against white's, 0 to 1. Null: not measured.</param>
    public sealed record Measured(double[]? OnWhite = null, double[]? End = null, double[]? Lit = null, double WhiteLit = 0, double[]? Solid = null);

    public sealed record Kept(string Preset, string Color, Measured Values, DateTime When);
    /// <summary>What two filaments do together beyond the average of their logs (<see cref="BlendCard.Pair"/>).</summary>
    public sealed record KeptBlend(string PresetA, string ColorA, string PresetB, string ColorB, double[] K, double[] D, DateTime When);
    public sealed record Shared(List<Kept> Colors, List<KeptBlend> Blends);

    static readonly object Gate = new();
    static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };
    static List<Kept>? _all;
    static List<KeptBlend>? _blends;
    static string? _file;
    internal static string FilePath { get => _file ?? Path.Combine(AppSettings.LocalFolder, "calibration", "filament-colors.json"); set { lock (Gate) (_file, _all, _blends) = (value, null, null); } }
    static string BlendsPath => Path.Combine(Path.GetDirectoryName(FilePath)!, "filament-blends.json");
    /// <summary>Where the slicer looks for the blends. A test's own folder stays its own.</summary>
    internal static string SlicerPath => Path.Combine(_file == null ? Slicers.DataDir : Path.GetDirectoryName(_file)!, "forge-blends.json");

    /// <summary>Something new was measured on this PC.</summary>
    public static event Action? Changed;

    static List<T> Load<T>(string file)
    {
        try { return File.Exists(file) ? JsonSerializer.Deserialize<List<T>>(File.ReadAllText(file)) ?? [] : []; }
        catch (Exception ex) { Log.Warn($"The measured filament colors couldn't be read: {ex.Message}"); return []; }
    }

    static List<Kept> All() => _all ??= Load<Kept>(FilePath);
    static List<KeptBlend> Blends() => _blends ??= Load<KeptBlend>(BlendsPath);

    static bool Same(string presetA, string colorA, string presetB, string colorB) =>
        presetA.Equals(presetB, StringComparison.OrdinalIgnoreCase) && ColorConverter.ConvertFromString(colorA) is Color a && ColorConverter.ConvertFromString(colorB) is Color b
        && Math.Abs(a.R - b.R) <= 12 && Math.Abs(a.G - b.G) <= 12 && Math.Abs(a.B - b.B) <= 12;

    static bool Same(Kept k, string preset, Color c) => Same(k.Preset, k.Color, preset, c.ToString());

    /// <summary>What was measured for a filament, or null.</summary>
    public static Measured? For(string? preset, Color color)
    {
        if (preset is not { Length: > 0 }) return null;
        lock (Gate) return All().LastOrDefault(k => Same(k, preset, color))?.Values;
    }

    /// <summary>Keeps what a photo of the card said about its four filaments (white first). The other photo's values stay.</summary>
    public static void Keep(IReadOnlyList<(string Preset, Color Color)> filaments, ColorCard.Reading r, bool lit)
    {
        lock (Gate)
        {
            var all = All().ToList();
            for (var i = 0; i < 4; i++)
                if (i > 0 || lit)
                    Put(all, filaments[i], was => i == 0 ? was with { WhiteLit = r.WhiteLit } : lit ? was with { Lit = r.Log[i - 1] } : was with { OnWhite = r.Log[i - 1], End = r.Floor[i - 1] });
            Save(all, Blends());
        }
        Changed?.Invoke();
    }

    /// <summary>Keeps what the blend card said about its four filaments (white first) and each two of them together, and tells the slicer.</summary>
    public static void Keep(IReadOnlyList<(string Preset, Color Color)> filaments, BlendCard.Reading r)
    {
        lock (Gate)
        {
            var all = All().ToList();
            for (var i = 0; i < 4; i++) Put(all, filaments[i], was => was with { Solid = r.Solid[i] });
            var blends = Blends().ToList();
            foreach (var p in r.Pairs)
            {
                var (a, b) = (filaments[p.A], filaments[p.B]);
                var now = new KeptBlend(a.Preset, a.Color.ToString(), b.Preset, b.Color.ToString(), p.K, p.D, DateTime.UtcNow);
                blends.RemoveAll(k => SamePair(k, now));
                blends.Add(now);
            }
            Save(all, blends);
        }
        Changed?.Invoke();
    }

    static void Put(List<Kept> all, (string Preset, Color Color) filament, Func<Measured, Measured> change)
    {
        var was = all.LastOrDefault(k => Same(k, filament.Preset, filament.Color))?.Values ?? new Measured();
        all.RemoveAll(k => Same(k, filament.Preset, filament.Color));
        all.Add(new(filament.Preset, filament.Color.ToString(), change(was), DateTime.UtcNow));
    }

    static bool SamePair(KeptBlend a, KeptBlend b) =>
        Same(a.PresetA, a.ColorA, b.PresetA, b.ColorA) && Same(a.PresetB, a.ColorB, b.PresetB, b.ColorB) ||
        Same(a.PresetA, a.ColorA, b.PresetB, b.ColorB) && Same(a.PresetB, a.ColorB, b.PresetA, b.ColorA);

    static void Save(List<Kept> all, List<KeptBlend> blends)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        Write(FilePath, all);
        Write(BlendsPath, blends);
        (_all, _blends) = (all, blends);
        TellSlicer();
    }

    static void Write<T>(string file, T what)
    {
        var part = file + ".tmp";
        File.WriteAllText(part, JsonSerializer.Serialize(what, Indented));
        File.Move(part, file, true);
    }

    // ---- the other PCs ---------------------------------------------------------------------------------------------

    public static Shared Share() { lock (Gate) return new([.. All()], [.. Blends()]); }

    /// <summary>Takes in what another PC measured: of the same thing measured twice, the newer one.</summary>
    public static void Merge(Shared theirs)
    {
        lock (Gate)
        {
            var (all, blends, changed) = (All().ToList(), Blends().ToList(), false);
            foreach (var t in theirs.Colors ?? [])
            {
                var i = all.FindIndex(k => Same(k.Preset, k.Color, t.Preset, t.Color));
                if (i < 0) { all.Add(t); changed = true; continue; }
                var (now, was) = t.When.ToUniversalTime() > all[i].When.ToUniversalTime() ? (t, all[i]) : (all[i], t);
                // Each photo says one thing: what the newer one doesn't have, the older one keeps.
                var (n, w) = (now.Values, was.Values);
                var both = now with { Values = new(n.OnWhite ?? w.OnWhite, n.OnWhite != null ? n.End : w.End, n.Lit ?? w.Lit, n.WhiteLit > 0 ? n.WhiteLit : w.WhiteLit, n.Solid ?? w.Solid) };
                if (JsonSerializer.Serialize(both) == JsonSerializer.Serialize(all[i])) continue;
                all[i] = both;
                changed = true;
            }
            foreach (var t in theirs.Blends ?? [])
            {
                var i = blends.FindIndex(k => SamePair(k, t));
                if (i >= 0 && blends[i].When.ToUniversalTime() >= t.When.ToUniversalTime()) continue;
                if (i < 0) blends.Add(t); else blends[i] = t;
                changed = true;
            }
            if (changed) Save(all, blends);
        }
    }

    static bool _noShare;

    /// <summary>On a paired PC: gives the server what was measured here and takes what it has.</summary>
    public static async Task ShareAsync()
    {
        if (!App.Settings.IsClient) return;
        try { Merge(await HubClient.ShareColorsAsync(Share())); _noShare = false; }
        catch (Exception e)
        {
            if (!_noShare) Log.Info("The measured filament colors weren't shared with the server: " + PlainError.Text(e));
            _noShare = true;
        }
    }

    // ---- the slicer ------------------------------------------------------------------------------------------------

    /// <summary>Writes the measured filaments and blends where the slicer reads them. It knows a filament by its color only: of two alike, the one measured last.</summary>
    public static void TellSlicer()
    {
        try
        {
            lock (Gate)
            {
                var list = new List<Kept>();
                foreach (var k in All().Where(k => k.Values.Solid != null).OrderByDescending(k => k.When.ToUniversalTime()))
                    if (!list.Any(l => Same("", l.Color, "", k.Color))) list.Add(k);
                if (list.Count == 0 || !Directory.Exists(Path.GetDirectoryName(SlicerPath))) return;
                int At(string preset, string color) => list.FindIndex(l => Same(l.Preset, l.Color, preset, color));
                var pairs = Blends().Select(b => (A: At(b.PresetA, b.ColorA), B: At(b.PresetB, b.ColorB), b.K, b.D)).Where(p => p.A >= 0 && p.B >= 0);
                var text = JsonSerializer.Serialize(new
                {
                    filaments = list.Select(l => new { color = Hex(l.Color), solid = l.Values.Solid }),
                    pairs = pairs.Select(p => new { a = p.A, b = p.B, k = p.K, d = p.D }),
                }, Indented);
                if (File.Exists(SlicerPath) && File.ReadAllText(SlicerPath) == text) return;
                File.WriteAllText(SlicerPath + ".tmp", text);
                File.Move(SlicerPath + ".tmp", SlicerPath, true);
            }
        }
        catch (Exception e) { Log.Warn($"The measured blends couldn't be given to the slicer: {e.Message}"); }
    }

    static string Hex(string color) => ColorConverter.ConvertFromString(color) is Color c ? $"#{c.R:X2}{c.G:X2}{c.B:X2}" : color;
}
