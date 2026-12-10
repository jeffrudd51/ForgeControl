using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

public class ConvertTemperatureTests
{
    [Fact]
    public void A_missing_first_layer_bed_temperature_takes_the_plates_other_one()
    {
        // Anycubic PETG: 75 °C on Textured PEI from layer 2, nothing set for the first layer (inherited 0).
        var f = new JsonObject
        {
            ["textured_plate_temp"] = new JsonArray("75"),
            ["textured_plate_temp_initial_layer"] = new JsonArray("0"),
            ["hot_plate_temp"] = new JsonArray("0"),
            ["hot_plate_temp_initial_layer"] = new JsonArray("60"),
            ["cool_plate_temp"] = new JsonArray("0"),
            ["cool_plate_temp_initial_layer"] = new JsonArray("0"),
        };
        ProjectConverter.FillBedTemps(f);
        Assert.Equal("[\"75\"]", f["textured_plate_temp_initial_layer"]!.ToJsonString());
        Assert.Equal("[\"60\"]", f["hot_plate_temp"]!.ToJsonString());
        // A plate the filament can't use stays unusable.
        Assert.Equal("[\"0\"]", f["cool_plate_temp"]!.ToJsonString());
        Assert.Equal("[\"0\"]", f["cool_plate_temp_initial_layer"]!.ToJsonString());
    }

    static Dictionary<string, string> Settings(string firstBed, string bed = "75,75", string nozzle = "235,235") => new()
    {
        ["curr_bed_type"] = "Textured PEI Plate",
        ["filament_settings_id"] = "\"Anycubic PETG (Claude 2026-10-31)\";\"Sunlu PETG (Claude 2026-10-31)\"",
        ["textured_plate_temp_initial_layer"] = firstBed,
        ["textured_plate_temp"] = bed,
        ["nozzle_temperature_initial_layer"] = nozzle,
        ["nozzle_temperature"] = nozzle,
    };

    [Fact]
    public void A_file_with_a_cold_bed_on_the_first_layer_is_refused_and_names_the_filament()
    {
        var problem = ProjectConverter.TemperatureProblem(Settings("75,0"));
        Assert.NotNull(problem);
        Assert.Contains("Sunlu PETG", problem);
        Assert.Contains("first layer", problem);
    }

    [Fact]
    public void A_cold_nozzle_is_refused()
    {
        Assert.NotNull(ProjectConverter.TemperatureProblem(Settings("75,75", nozzle: "235,0")));
    }

    [Fact]
    public void A_colour_the_file_never_prints_may_have_no_bed_temperature()
    {
        // Desk Goose: filament 1 (no Cool Plate temperature) isn't used; the bed is heated for the others.
        var s = Settings("0,60", "0,60", "220,245");
        s["filament used [g]"] = "0.00, 13.04";
        Assert.Null(ProjectConverter.TemperatureProblem(s));
        s["filament used [g]"] = "0.50, 13.04";
        Assert.NotNull(ProjectConverter.TemperatureProblem(s));
    }

    [Fact]
    public void Sound_temperatures_pass()
    {
        Assert.Null(ProjectConverter.TemperatureProblem(Settings("75,75")));
    }
}
