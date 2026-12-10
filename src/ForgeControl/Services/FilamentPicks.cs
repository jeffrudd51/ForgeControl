using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// "Print with" a toolhead whose spool is another filament than the plate was sliced with (PLA Silk instead of PLA
/// Basic): the plate is re-sliced with your slicer preset for that spool, so it prints with that filament's settings
/// (temperatures, flow, speeds, cooling), not just from that toolhead.
/// </summary>
public static class FilamentPicks
{
    /// <summary>A filament's kind: material, features (High Speed, Silk, Metal…; none for plain/Basic) and brand, as far
    /// as each is known.</summary>
    public sealed record Kind(string Material, IReadOnlySet<string> Features, string Brand)
    {
        /// <summary>Same filament for slicing purposes: material and features match, and the brand when both say one.</summary>
        public bool SameAs(Kind o) =>
            Material == o.Material && Features.SetEquals(o.Features) && (Brand.Length == 0 || o.Brand.Length == 0 || Brand == o.Brand);
    }

    static readonly string[] Brands = { "Anycubic", "Bambu", "Biqu", "Elegoo", "eSun", "Flashforge", "Jayo", "Kingroon", "Overture", "Polymaker",
                                        "Prusament", "Sunlu", "Snapmaker", "Creality", "Eryone", "Geeetech", "Inland", "Hatchbox", "Kexcelled" };

    static string BrandIn(string text) => Brands.FirstOrDefault(b => text.Contains(b, StringComparison.OrdinalIgnoreCase)) ?? "";

    /// <summary>What a spool on a toolhead is (MultiACE's material, subtype and brand).</summary>
    public static Kind Of(LoadedFilament l) =>
        new(ProjectConverter.MaterialOf(l.Type), ProjectConverter.FeaturesOf(l.Text), BrandIn(l.Text));

    /// <summary>What a slicer filament preset is ("Anycubic PLA Silk (Claude 2026-11-03)").</summary>
    public static Kind OfPreset(string preset, string material) =>
        new(ProjectConverter.MaterialOf(material), ProjectConverter.FeaturesOf(SlicerProfiles.Pretty(preset)), BrandIn(preset));

    static List<string>? _choices;
    static Dictionary<string, string>? _types;
    static DateTime _readAt;

    /// <summary>A preset of yours was just made: read them again at the next pick.</summary>
    public static void Forget() => _choices = null;

    /// <summary>Your preset for this spool (see <see cref="Best"/>). Null when none is that material.</summary>
    public static string? PresetFor(LoadedFilament l, string? current = null)
    {
        if (l.Empty || l.Type.Length == 0) return null;
        if (_choices == null || DateTime.UtcNow - _readAt > TimeSpan.FromMinutes(2))
        {
            SlicerProfiles.Reload();
            _choices = ProjectConverter.Filaments();
            _types = ProjectConverter.FilamentTypes(_choices);
            _readAt = DateTime.UtcNow;
        }
        var mine = SlicerProfiles.UserNames("filament").ToHashSet();
        return Best(Of(l), _choices.Select(n => (n, OfPreset(n, _types![n]))), mine, current);
    }

    /// <summary>
    /// The preset closest to a spool: the same material; then one with all the spool's features (MultiACE keeps only
    /// one, so "Flashforge PLA High Speed" is all it can say about your Aurora); then the same brand (your HS PLA
    /// Aurora, not a plain built-in High Speed); then the fewest extra features; then the one already in use (no
    /// re-slice for nothing); then yours before the slicer's built-in ones. Null when none is that material.
    /// </summary>
    public static string? Best(Kind want, IEnumerable<(string Name, Kind Kind)> choices, ISet<string> mine, string? current = null) =>
        choices.Where(c => c.Kind.Material == want.Material)
            .OrderBy(c => ProjectConverter.Missing(want.Features, c.Kind.Features))
            .ThenBy(c => want.Brand.Length > 0 && c.Kind.Brand == want.Brand ? 0 : 1)
            .ThenBy(c => ProjectConverter.Extra(want.Features, c.Kind.Features))
            .ThenBy(c => c.Name == current ? 0 : 1)
            .ThenBy(c => mine.Contains(c.Name) ? 0 : 1)
            .Select(c => c.Name).FirstOrDefault();

    /// <summary>One filament to re-slice with: sliced tool <c>Tool</c> prints from <c>Head</c>, with <c>Preset</c>.</summary>
    public sealed record Pick(int Tool, int Head, string Preset, string Was);

    /// <summary>
    /// For each toolhead the plate uses (<paramref name="tools"/>), on the head it prints from this time (moved or not),
    /// the preset to re-slice with when that head's spool is another filament than the one sliced for it. Empty when
    /// every spool is the filament it was sliced for (moving toolheads is then just renumbering).
    /// </summary>
    public static List<Pick> For(string gcode, PrinterViewModel printer, IReadOnlyDictionary<int, int>? moves, IEnumerable<int>? tools = null)
    {
        var picks = new List<Pick>();
        var used = (tools ?? Enumerable.Empty<int>()).Concat(moves?.Keys ?? Enumerable.Empty<int>()).Distinct().ToList();
        if (used.Count == 0) return picks;
        var sliced = GcodeSettings.Read(gcode);
        var types = sliced.Types;
        foreach (var t in used.Order())
        {
            var h = moves != null && moves.TryGetValue(t, out var m) ? m : t;
            if (t >= sliced.Filaments.Count || h < 0 || h >= printer.Tools.Count) continue;
            var loaded = FilamentCheck.LoadedFor(printer, h);
            if (loaded.Empty) continue;
            var was = sliced.Filaments[t];
            var wasKind = OfPreset(was, t < types.Count ? types[t] : loaded.Type);
            if (wasKind.Material != ProjectConverter.MaterialOf(loaded.Type) || wasKind.SameAs(Of(loaded))) continue;
            if (PresetFor(loaded, was) is { } preset && preset != was) picks.Add(new Pick(t, h, preset, was));
        }
        return picks;
    }

    /// <summary>"T1 on T3 with Anycubic PLA Silk": for the Print window and status lines.</summary>
    public static string Describe(IEnumerable<Pick> picks) =>
        string.Join(", ", picks.Select(p => $"T{p.Tool}{(p.Head != p.Tool ? $" on T{p.Head}" : "")} with {SlicerProfiles.Pretty(p.Preset)}"));
}
