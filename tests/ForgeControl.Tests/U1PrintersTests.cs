using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// A new owner's slicer opened with no printer and no U1 profiles, so nothing could be sliced (found 2026-12-24):
/// each U1 now gets its own printer preset, and yours are left alone.
/// </summary>
public sealed class U1PrintersTests : IDisposable
{
    readonly string _dir = Directory.CreateTempSubdirectory("fc-u1p-").FullName;
    readonly string? _exe = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_EXE"),
                     _data = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR"),
                     _user = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_USER");
    string Machines => Path.Combine(_dir, "data", "user", "default", "machine");

    public U1PrintersTests()
    {
        var sys = Path.Combine(_dir, "app", "resources", "profiles", "Snapmaker", "machine");
        Directory.CreateDirectory(sys);
        File.WriteAllText(Path.Combine(_dir, "app", "orca-slicer.exe"), "");
        File.WriteAllText(Path.Combine(_dir, "app", "resources", "profiles", "Snapmaker.json"), """{ "version": "02.04.00.2022" }""");
        File.WriteAllText(Path.Combine(sys, U1Printers.Base + ".json"), """
            { "type": "machine", "name": "Snapmaker U1 (0.4 nozzle)", "from": "system", "setting_id": "BASE1", "printer_model": "Snapmaker U1",
              "printer_variant": "0.4", "printer_extruder_id": ["1","1"], "printer_extruder_variant": ["Direct Drive Standard","Direct Drive High Flow"],
              "machine_start_gcode": "G28\nSM_PRINT_AUTO_FEED EXTRUDER=2\n" }
            """);
        Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", Path.Combine(_dir, "app", "orca-slicer.exe"));
        Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", Path.Combine(_dir, "data"));
        Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_USER", null);
        Directory.CreateDirectory(Path.Combine(_dir, "data"));
        SlicerProfiles.Reload();
    }

    public void Dispose()
    {
        Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", _exe);
        Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", _data);
        Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_USER", _user);
        SlicerProfiles.Reload();
        try { Directory.Delete(_dir, true); } catch { }
    }

    static PrinterConfig P(string name, string host, string kind = PrinterKind.U1) => new() { Name = name, Host = host, Kind = kind };
    JsonNode Read(string name) => JsonNode.Parse(File.ReadAllText(Path.Combine(Machines, name + ".json")))!;

    [Fact]
    public void A_new_printer_gets_a_preset_the_slicer_opens_on()
    {
        Assert.Equal(1, U1Printers.Ensure([P("Garage: left", "10.0.0.5"), P("Kobra", "10.0.0.9", "kobra")]));
        var j = Read("Garage- left (0.4 nozzle)");
        Assert.Equal("10.0.0.5", j["print_host"]!.ToString());
        Assert.Equal(U1Printers.Base, j["inherits"]!.ToString());
        Assert.Equal("2.4.0.2022", j["version"]!.ToString());                     // without one the slicer skips it
        Assert.Contains("{if is_extruder_used[2]}", j["machine_start_gcode"]!.ToString());
        Assert.Contains("base_id = BASE1", File.ReadAllText(Path.Combine(Machines, "Garage- left (0.4 nozzle).info")));
        Assert.Equal("Garage- left (0.4 nozzle)", SlicerProfiles.MachineFor("10.0.0.5"));
        Assert.Equal(0, U1Printers.Ensure([P("Garage: left", "10.0.0.5")]));      // once

        Slicers.FitToForgeControl();
        var text = File.ReadAllText(Path.Combine(_dir, "data", "OrcaSlicer.conf"));
        var conf = JsonNode.Parse(text[..(text.LastIndexOf('}') + 1)])!;
        Assert.Equal("Garage- left (0.4 nozzle)", conf["presets"]!["machine"]!.ToString());
        Assert.Equal("Snapmaker U1", conf["models"]![0]!["model"]!.ToString());
    }

    [Fact]
    public void Your_own_presets_are_left_alone()
    {
        Directory.CreateDirectory(Machines);
        const string yours = """{ "name": "My U1", "inherits": "Snapmaker U1 (0.4 nozzle)", "print_host": "http://10.0.0.5/", "z_offset": "0.02" }""";
        const string sameName = """{ "name": "Shed (0.4 nozzle)", "print_host": "10.0.0.77" }""";
        File.WriteAllText(Path.Combine(Machines, "My U1.json"), yours);
        File.WriteAllText(Path.Combine(Machines, "Shed (0.4 nozzle).json"), sameName);
        Assert.Equal(1, U1Printers.Ensure([P("Garage", "10.0.0.5"), P("Shed", "10.0.0.6")]));
        Assert.Equal(yours, File.ReadAllText(Path.Combine(Machines, "My U1.json")));
        Assert.Equal(sameName, File.ReadAllText(Path.Combine(Machines, "Shed (0.4 nozzle).json")));
        Assert.Equal("Shed 2 (0.4 nozzle)", SlicerProfiles.MachineFor("10.0.0.6"));
        Assert.False(File.Exists(Path.Combine(Machines, "Garage (0.4 nozzle).json")));
    }

    [Fact]
    public void A_preset_made_here_follows_its_printer_to_a_new_address()
    {
        U1Printers.Ensure([P("Garage", "10.0.0.5")]);
        var file = Path.Combine(Machines, "Garage (0.4 nozzle).json");
        var j = Read("Garage (0.4 nozzle)"); j["z_offset"] = "0.03"; File.WriteAllText(file, j.ToJsonString());
        Assert.Equal(1, U1Printers.Ensure([P("Garage", "10.0.0.50")]));
        Assert.Equal("10.0.0.50", Read("Garage (0.4 nozzle)")["print_host"]!.ToString());
        Assert.Equal("0.03", Read("Garage (0.4 nozzle)")["z_offset"]!.ToString());
        Assert.Single(Directory.GetFiles(Machines, "*.json"));
    }

    [Fact]
    public void A_printer_picked_in_the_slicer_stays_picked()
    {
        const string mine = """{ "presets": { "machine": "Shed (0.4 nozzle)" } }""";
        Assert.Same(mine, Slicers.SelectPrinter(mine, "Garage (0.4 nozzle)"));
        Assert.Contains("Garage", Slicers.SelectPrinter("""{ "presets": { "machine": "Default Printer", "process": "x" } }""", "Garage (0.4 nozzle)"));
        Assert.Same(mine, Slicers.SelectPrinter(mine, null));
    }
}
