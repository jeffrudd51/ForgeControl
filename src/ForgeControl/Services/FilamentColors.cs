using System.IO;
using System.Text.Json;
using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// What the color card found for each filament, kept on this PC: the color tools use it instead of guessing from the
/// spool's color. A filament is its preset and its color, so any mix of measured spools works together.
/// </summary>
public static class FilamentColors
{
    /// <param name="OnWhite">Seen on white: per channel the log of the light left per mm, in and out again. Null: not measured.</param>
    /// <param name="End">Seen on white: the color thick plastic ends at, 0 to 1.</param>
    /// <param name="Lit">Lit from behind: per channel the log of the light left per mm. Null: not measured.</param>
    /// <param name="WhiteLit">White, lit from behind: the mm that take the light down to a third. 0: not measured.</param>
    public sealed record Measured(double[]? OnWhite = null, double[]? End = null, double[]? Lit = null, double WhiteLit = 0);

    sealed record Kept(string Preset, string Color, Measured Values, DateTime When);

    static readonly object Gate = new();
    static List<Kept>? _all;
    static string? _file;
    internal static string FilePath { get => _file ?? Path.Combine(AppSettings.LocalFolder, "calibration", "filament-colors.json"); set { lock (Gate) (_file, _all) = (value, null); } }

    static List<Kept> All()
    {
        if (_all != null) return _all;
        try { _all = File.Exists(FilePath) ? JsonSerializer.Deserialize<List<Kept>>(File.ReadAllText(FilePath)) : null; }
        catch (Exception ex) { Log.Warn($"The measured filament colors couldn't be read: {ex.Message}"); }
        return _all ??= [];
    }

    static bool Same(Kept k, string preset, Color c) =>
        k.Preset.Equals(preset, StringComparison.OrdinalIgnoreCase) && ColorConverter.ConvertFromString(k.Color) is Color was
        && Math.Abs(was.R - c.R) <= 12 && Math.Abs(was.G - c.G) <= 12 && Math.Abs(was.B - c.B) <= 12;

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
            {
                if (i == 0 && !lit) continue;
                var (preset, color) = filaments[i];
                var was = all.LastOrDefault(k => Same(k, preset, color))?.Values ?? new Measured();
                all.RemoveAll(k => Same(k, preset, color));
                var now = i == 0 ? was with { WhiteLit = r.WhiteLit } : lit ? was with { Lit = r.Log[i - 1] } : was with { OnWhite = r.Log[i - 1], End = r.Floor[i - 1] };
                all.Add(new(preset, color.ToString(), now, DateTime.Now));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var part = FilePath + ".tmp";
            File.WriteAllText(part, JsonSerializer.Serialize(all, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(part, FilePath, true);
            _all = all;
        }
    }
}
