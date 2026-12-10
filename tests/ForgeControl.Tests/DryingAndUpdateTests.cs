using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Drying what's loaded, and reading MultiACE's update check.</summary>
public class DryingAndUpdateTests
{
    [Fact]
    public void Plain_pla_dries_at_50_for_4_hours()
    {
        var a = DryingGuide.Advise(new[] { "PLA", "PLA Silk", "PLA High Speed" })!;
        Assert.Equal((50, 4), (a.Temp, a.Hours));
        Assert.Null(a.LimitedBy);
        Assert.Equal(new[] { "PLA" }, a.Materials);
    }

    [Fact]
    public void Mixed_materials_take_the_coolest_temperature_and_the_longest_time()
    {
        var a = DryingGuide.Advise(new[] { "PETG Metal", "PLA", "ABS" })!;
        Assert.Equal((50, 6), (a.Temp, a.Hours));   // PLA would soften hotter; PETG/ABS want 6 h
        Assert.Equal("PLA", a.LimitedBy);
    }

    [Fact]
    public void Nothing_loaded_gives_no_advice() => Assert.Null(DryingGuide.Advise(Array.Empty<string>()));

    [Fact]
    public void Update_check_up_to_date()
    {
        var j = JsonNode.Parse("""{"ok":true,"status_lines":["current=1.97 latest=v1.97 published=2026-11-30T16:04:15Z","up_to_date"]}""");
        Assert.Equal(("1.97", "1.97", false), Trim(MultiAceApi.ParseUpdate(j)));
    }

    [Fact]
    public void Update_check_with_a_newer_release()
    {
        var j = JsonNode.Parse("""{"ok":true,"status_lines":["current=1.97 latest=v1.98 published=2026-12-05T10:00:00Z","update_available"]}""");
        Assert.Equal(("1.97", "1.98", true), Trim(MultiAceApi.ParseUpdate(j)));
    }

    static (string?, string?, bool) Trim((string? Current, string? Latest, bool Available, string Status) r) => (r.Current, r.Latest, r.Available);
}
