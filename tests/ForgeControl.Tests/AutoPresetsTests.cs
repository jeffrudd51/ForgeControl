using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class AutoPresetsTests
{
    static FilamentPicks.Kind K(string material, string brand, params string[] features) => new(material, features.ToHashSet(), brand);

    [Fact]
    public void The_name_is_brand_material_features() =>
        Assert.Equal("Sunlu PLA Silk", AutoPresets.NameFor(K("PLA", "Sunlu", "Silk")));

    [Fact]
    public void No_brand_no_preset() => Assert.Null(AutoPresets.NameFor(K("PLA", "")));

    [Fact]
    public void A_preset_of_yours_with_the_brand_material_and_features_is_enough()
    {
        var mine = new[] { K("PLA", "Flashforge", "High Speed", "Aurora"), K("PETG", "Sunlu") };
        Assert.False(AutoPresets.Needs(K("PLA", "Flashforge", "High Speed"), mine));
        Assert.False(AutoPresets.Needs(K("PETG", "Sunlu"), mine));
        Assert.True(AutoPresets.Needs(K("PLA", "Sunlu", "Silk"), mine));    // another brand's silk doesn't count
        Assert.True(AutoPresets.Needs(K("PLA", "Flashforge", "Silk"), mine));
    }

    [Fact]
    public void The_makers_numbers_come_from_the_json_in_claudes_answer()
    {
        var m = AutoPresets.Parse("Found it on sunlu.com.\n{\"nozzle_min\":200,\"nozzle_max\":230,\"nozzle\":215,\"bed_min\":50,\"bed_max\":65,\"bed\":60,\"source\":\"https://sunlu.com/x\"}");
        Assert.Equal(new MakerNumbers(200, 230, 215, 50, 65, 60, "https://sunlu.com/x"), m);
    }

    [Fact]
    public void Nonsense_or_nothing_found_is_ignored()
    {
        Assert.Null(AutoPresets.Parse("{\"none\":true}"));
        Assert.Null(AutoPresets.Parse("{\"nozzle_min\":260,\"nozzle_max\":200,\"bed_min\":50,\"bed_max\":60}"));
        Assert.Null(AutoPresets.Parse("no json here"));
    }

    [Fact]
    public void A_missing_single_value_is_the_middle_of_the_range()
    {
        var m = AutoPresets.Parse("{\"nozzle_min\":190,\"nozzle_max\":220,\"bed_min\":50,\"bed_max\":60}")!;
        Assert.Equal(205, m.Nozzle);
        Assert.Equal(55, m.Bed);
    }

    [Fact]
    public void Build_inherits_and_sets_nozzle_per_nozzle_type_and_bed_once()
    {
        var flat = new JsonObject
        {
            ["version"] = "2.4.0.19",
            ["filament_extruder_variant"] = new JsonArray("Direct Drive Standard", "Direct Drive High Flow"),
        };
        var o = AutoPresets.Build("Sunlu PLA Silk", "Snapmaker PLA Silk @U1", flat, "Sunlu", new MakerNumbers(200, 230, 215, 50, 65, 60, "x"));
        Assert.Equal("Snapmaker PLA Silk @U1", o["inherits"]!.ToString());
        Assert.Equal("User", o["from"]!.ToString());
        Assert.Equal("2.4.0.19", o["version"]!.ToString());
        Assert.Equal(2, ((JsonArray)o["nozzle_temperature"]!).Count);
        Assert.Equal("220", ((JsonArray)o["nozzle_temperature_initial_layer"]!)[0]!.ToString());
        Assert.Single((JsonArray)o["textured_plate_temp"]!);
        Assert.Equal("65", ((JsonArray)o["textured_plate_temp_initial_layer"]!)[0]!.ToString());
        Assert.Contains("Not calibrated yet", o["filament_notes"]!.ToJsonString());
    }
}
