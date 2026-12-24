using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Makers name their base profiles alike: a preset builds on its own maker's, then the shared library's.</summary>
[Collection("settings files")]
public class ProfileBaseTests
{
    [Fact]
    public void A_preset_builds_on_its_own_makers_base()
    {
        var oldExe = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_EXE");
        var oldData = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR");
        var dir = Directory.CreateTempSubdirectory("forge-bases").FullName;
        try
        {
            var exe = Path.Combine(dir, "orca-slicer.exe");
            File.WriteAllText(exe, "");
            void Put(string path, string json)
            {
                var f = Path.Combine(dir, path);
                Directory.CreateDirectory(Path.GetDirectoryName(f)!);
                File.WriteAllText(f, json);
            }
            const string Base = "\"name\":\"fdm_filament_pla\"";
            Put(@"resources\profiles\Anycubic\filament\fdm_filament_pla.json", $$"""{{{Base}},"filament_flow_ratio":["1"],"only_anycubic":["1"]}""");
            Put(@"resources\profiles\OrcaFilamentLibrary\filament\base\fdm_filament_pla.json", $$"""{{{Base}},"filament_flow_ratio":["0.98"]}""");
            Put(@"resources\profiles\OrcaFilamentLibrary\filament\Test PLA @System.json", """{"name":"Test PLA @System","inherits":"fdm_filament_pla"}""");
            Put(@"resources\profiles\Snapmaker\filament\fdm_filament_pla.json", $$"""{{{Base}},"filament_flow_ratio":["0.97"]}""");
            Put(@"resources\profiles\Snapmaker\filament\Test PLA @U1.json", """{"name":"Test PLA @U1","inherits":"Test PLA @System"}""");
            Put(@"resources\profiles\Snapmaker\filament\Test Basic @U1.json", """{"name":"Test Basic @U1","inherits":"fdm_filament_pla"}""");
            Put(@"resources\profiles\Zed\filament\Test Zed.json", """{"name":"Test Zed","inherits":"fdm_filament_pla"}""");
            Put(@"data\user\default\filament\Mine.json", """{"name":"Mine","inherits":"Test PLA @U1","pressure_advance":["0.03"]}""");
            Put(@"resources\profiles\Snapmaker\process\Test 0.20.json", """{"name":"Test 0.20","top_surface_speed":["200","300","210","310"],"initial_layer_speed":"50"}""");
            Put(@"data\user\default\process\My 0.20.json", """{"name":"My 0.20","inherits":"Test 0.20","top_surface_speed":["80","nil","nil","nil"],"initial_layer_speed":["nil","30","30","30"]}""");
            Put(@"data\user\default\filament\Own.json", """{"name":"Own","inherits":"Mine","filament_z_hop":["nil","0.4"]}""");
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", exe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", Path.Combine(dir, "data"));
            SlicerProfiles.Reload();

            string Flow(string preset) => SlicerProfiles.Flatten("filament", preset)["filament_flow_ratio"]![0]!.ToString();
            Assert.Equal("0.97", Flow("Test Basic @U1"));   // its own maker's
            Assert.Equal("0.98", Flow("Test PLA @U1"));     // through the library: the library's
            Assert.Equal("0.98", Flow("Test Zed"));         // no base of its own: the library's
            var mine = SlicerProfiles.Flatten("filament", "Mine");
            Assert.Equal("0.98", mine["filament_flow_ratio"]![0]!.ToString());
            Assert.Equal("0.03", mine["pressure_advance"]![0]!.ToString());
            Assert.Null(mine["only_anycubic"]);

            // Changed for one nozzle: the others keep the parent's value, never "nil".
            var process = SlicerProfiles.Flatten("process", "My 0.20");
            Assert.Equal("""["80","300","210","310"]""", process["top_surface_speed"]!.ToJsonString());
            Assert.Equal("""["50","30","30","30"]""", process["initial_layer_speed"]!.ToJsonString());
            // In a filament "nil" is a value: the printer's own.
            Assert.Equal("""["nil","0.4"]""", SlicerProfiles.Flatten("filament", "Own")["filament_z_hop"]!.ToJsonString());
        }
        finally
        {
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", oldExe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", oldData);
            SlicerProfiles.Reload();
            Directory.Delete(dir, true);
        }
    }
}
