using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Picking a toolhead whose spool is another filament re-slices with that filament's preset; the same filament doesn't.</summary>
public class FilamentPicksTests
{
    static LoadedFilament Spool(string text, string type = "PLA") => new(0, 0, false, type, text, null);

    [Theory]
    [InlineData("Anycubic PLA (Claude 2026-11-03)", "Anycubic PLA Basic", true)]    // Basic is plain PLA
    [InlineData("Biqu PLA Go (Claude 2026-11-03)", "Biqu PLA", true)]
    [InlineData("Anycubic PLA (Claude 2026-11-03)", "Anycubic PLA Silk", false)]    // a finish of its own
    [InlineData("Anycubic PLA Silk (Claude 2026-11-03)", "Biqu PLA Silk", false)]  // another brand
    [InlineData("Generic PLA Silk @U1", "Anycubic PLA Silk", true)]                 // a preset with no brand fits any
    [InlineData("Flashforge HS PLA Aurora (Claude 2026-11-03)", "Sunlu PLA High Speed", false)]
    public void Same_filament_or_not(string preset, string spool, bool same) =>
        Assert.Equal(same, FilamentPicks.OfPreset(preset, "PLA").SameAs(FilamentPicks.Of(Spool(spool))));

    [Fact]
    public void Materials_never_count_as_the_same() =>
        Assert.False(FilamentPicks.OfPreset("Sunlu PETG (Claude 2026-11-02)", "PETG").SameAs(FilamentPicks.Of(Spool("Sunlu PLA", "PLA"))));

    [Theory]
    [InlineData("Flashforge HS PETG Metallic Gold (Claude 2026-11-30)", "High Speed,Metal")]
    [InlineData("Flashforge HS PLA Aurora (Claude 2026-11-03)", "High Speed,Silk,Glitter")]
    [InlineData("Anycubic PLA Silk", "Silk")]
    [InlineData("Anycubic PLA Basic", "")]
    [InlineData("Biqu PLA Go", "")]
    [InlineData("Polymaker Matte PLA", "Matte")]
    public void A_filament_can_have_several_features(string name, string features) =>
        Assert.Equal(features.Split(',', StringSplitOptions.RemoveEmptyEntries).Order(), ProjectConverter.FeaturesOf(name).Order());

    // Your presets, as the slicer names them.
    static readonly string[] Mine =
    {
        "Flashforge HS PETG Metallic Gold (Claude 2026-11-30)", "Sunlu PETG (Claude 2026-10-31)", "Anycubic PETG (Claude 2026-10-31)",
        "Flashforge HS PLA Aurora (Claude 2026-11-03)", "Biqu PLA Go (Claude 2026-11-03)", "Anycubic PLA Silk (Claude 2026-11-03)",
        "Anycubic PLA Metal (Claude 2026-11-01)", "Anycubic PLA Matte (Claude 2026-11-19)", "Anycubic PLA (Claude 2026-11-03)",
    };

    // Some of the slicer's built-in U1 ones.
    static readonly string[] BuiltIn =
    {
        "Generic PLA @U1 0.4 nozzle", "Generic PLA High Speed @U1 0.4 nozzle", "Generic PLA Silk @U1 0.4 nozzle",
        "Generic PETG HF @U1 0.4 nozzle", "Snapmaker PLA Glow @U1", "Snapmaker PLA Silk @U1",
    };

    static string? Best(string spool, string type, string? current = null) =>
        FilamentPicks.Best(FilamentPicks.Of(Spool(spool, type)),
            Mine.Concat(BuiltIn).Select(n => (n, FilamentPicks.OfPreset(n, n.Contains("PETG") ? "PETG" : "PLA"))), Mine.ToHashSet(), current);

    [Theory]
    [InlineData("Flashforge PLA High Speed", "PLA", "Flashforge HS PLA Aurora (Claude 2026-11-03)")]     // what MultiACE says about the Aurora
    [InlineData("Flashforge PETG High Speed", "PETG", "Flashforge HS PETG Metallic Gold (Claude 2026-11-30)")]
    [InlineData("Anycubic PETG Metal", "PETG", "Flashforge HS PETG Metallic Gold (Claude 2026-11-30)")]  // the only metal PETG you have
    [InlineData("Anycubic PLA Silk", "PLA", "Anycubic PLA Silk (Claude 2026-11-03)")]
    [InlineData("Biqu PLA Silk", "PLA", "Anycubic PLA Silk (Claude 2026-11-03)")]                     // another brand's Silk beats Biqu's plain
    [InlineData("Biqu PLA Basic", "PLA", "Biqu PLA Go (Claude 2026-11-03)")]
    [InlineData("Sunlu PETG", "PETG", "Sunlu PETG (Claude 2026-10-31)")]
    [InlineData("Sunlu PLA High Speed", "PLA", "Generic PLA High Speed @U1 0.4 nozzle")]   // not the glittery Aurora
    [InlineData("Anycubic PLA Glow", "PLA", "Snapmaker PLA Glow @U1")]                    // a Glow preset beats your plain Anycubic
    public void A_spool_gets_the_closest_preset(string spool, string type, string preset) =>
        Assert.Equal(preset, Best(spool, type));

    [Fact]
    public void A_tie_keeps_the_preset_it_was_sliced_with() =>
        // A plain PLA of a brand you have no preset for: Anycubic PLA and Biqu PLA Go fit as well, so it isn't re-sliced.
        Assert.Equal("Biqu PLA Go (Claude 2026-11-03)", Best("Elegoo PLA", "PLA", current: "Biqu PLA Go (Claude 2026-11-03)"));

    [Fact]
    public void Converting_picks_by_features_too()
    {
        var types = Mine.ToDictionary(n => n, n => n.Contains("PETG") ? "PETG" : "PLA");
        string For(string designer, string type) => ProjectConverter.DefaultFilament(
            new ConvertColour(0, "#FFFFFF", type, designer), Mine.ToList(), types, Mine.ToHashSet());
        Assert.Equal("Flashforge HS PETG Metallic Gold (Claude 2026-11-30)", For("Bambu PETG HF Metallic", "PETG"));
        Assert.Equal("Anycubic PLA Silk (Claude 2026-11-03)", For("Bambu PLA Silk+", "PLA"));
        Assert.Equal("Anycubic PLA Matte (Claude 2026-11-19)", For("Bambu PLA Matte", "PLA"));
        Assert.Equal("Anycubic PLA Metal (Claude 2026-11-01)", For("Bambu PLA Metal", "PLA"));
    }

    [Fact]
    public void Describe_says_where_and_with_what() =>
        Assert.Equal("T1 on T3 with Anycubic PLA Silk, T0 with Biqu PLA Go",
            FilamentPicks.Describe(new[]
            {
                new FilamentPicks.Pick(1, 3, "Anycubic PLA Silk (Claude 2026-11-03)", "x"),
                new FilamentPicks.Pick(0, 0, "Biqu PLA Go (Claude 2026-11-03)", "x"),
            }));
}
