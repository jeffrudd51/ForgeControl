using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// The slicer drops a printer's system profiles when its settings stop listing that printer as installed ("models"),
/// and then the printer presets built on them don't load and it opens its Setup Wizard at every start. ForgeControl
/// lists them again before the slicer starts (2026-12-21: an emptied "models" did exactly this on the server).
/// </summary>
public class SlicerInstalledPrintersTests
{
    static string Temp()
    {
        var d = Path.Combine(Path.GetTempPath(), "fc-models-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(d);
        return d;
    }

    static void Write(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
    }

    [Fact]
    public void Your_printers_base_is_found_and_listed_as_installed_again()
    {
        var root = Temp();
        try
        {
            var profiles = Path.Combine(root, "profiles");
            Write(Path.Combine(profiles, "Snapmaker", "machine", "Snapmaker U1 (0.4 nozzle).json"),
                """{ "name": "Snapmaker U1 (0.4 nozzle)", "printer_model": "Snapmaker U1", "printer_variant": "0.4" }""");
            Write(Path.Combine(profiles, "Snapmaker", "machine", "Snapmaker U1 (0.6 nozzle).json"),
                """{ "name": "Snapmaker U1 (0.6 nozzle)", "printer_model": "Snapmaker U1", "printer_variant": "0.6" }""");
            var user = Path.Combine(root, "user");
            Write(Path.Combine(user, "default", "machine", "Wadsworth (0.4 nozzle).json"), """{ "inherits": "Snapmaker U1 (0.4 nozzle)" }""");
            Write(Path.Combine(user, "default", "machine", "Codsworth (0.4 nozzle).json"), """{ "inherits": "Snapmaker U1 (0.4 nozzle)" }""");
            Write(Path.Combine(user, "default", "machine", "Big nozzle.json"), """{ "inherits": "Snapmaker U1 (0.6 nozzle)" }""");
            Write(Path.Combine(user, "default", "machine", "Mine.json"), """{ "inherits": "" }""");          // a printer of your own
            Write(Path.Combine(user, "default", "process", "Fine.json"), """{ "inherits": "Snapmaker U1 (0.4 nozzle)" }"""); // not a printer

            var used = Slicers.UsedPrinters(user, profiles);
            Assert.Equal(2, used.Count);
            Assert.Contains(("Snapmaker", "Snapmaker U1", "0.4"), used);
            Assert.Contains(("Snapmaker", "Snapmaker U1", "0.6"), used);

            // The emptied list gets the U1 back with both nozzles; the rest of the settings stay.
            var emptied = """{ "app": { "default_page": "1" }, "models": [] }""";
            var fixedConf = JsonNode.Parse(Slicers.KeepPrintersInstalled(emptied, used))!;
            var model = Assert.Single(fixedConf["models"]!.AsArray())!;
            Assert.Equal("Snapmaker", model["vendor"]!.ToString());
            Assert.Equal("Snapmaker U1", model["model"]!.ToString());
            Assert.Equal("0.4;0.6", model["nozzle_diameter"]!.ToString());
            Assert.Equal("1", fixedConf["app"]!["default_page"]!.ToString());

            // A list with no models section at all gets one too.
            Assert.Single(JsonNode.Parse(Slicers.KeepPrintersInstalled("""{ "app": {} }""", used))!["models"]!.AsArray());

            // A listed model missing one nozzle gains it, and keeps the ones it had.
            var partly = """{ "models": [ { "model": "Snapmaker U1", "nozzle_diameter": "0.2;0.4", "vendor": "Snapmaker" } ] }""";
            Assert.Equal("0.2;0.4;0.6", JsonNode.Parse(Slicers.KeepPrintersInstalled(partly, used))!["models"]![0]!["nozzle_diameter"]!.ToString());

            // Already right: the text comes back exactly as it was, so the file isn't rewritten.
            var right = """{ "models": [ { "model": "Snapmaker U1", "nozzle_diameter": "0.4;0.6", "vendor": "Snapmaker" } ] }""";
            Assert.Same(right, Slicers.KeepPrintersInstalled(right, used));
            Assert.Same(right, Slicers.KeepPrintersInstalled(right, []));

            // No slicer resources: nothing to go on, nothing changes.
            Assert.Empty(Slicers.UsedPrinters(user, null));
        }
        finally { Directory.Delete(root, true); }
    }
}
