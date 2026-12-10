using System.IO;
using System.IO.Compression;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>A slicer project saved after a Library plate was sliced is what prints (re-sliced), whatever its process is called.</summary>
public sealed class SavedSinceTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fc-saved-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    static readonly DateTime Sliced = new(2026, 11, 25, 19, 51, 0, DateTimeKind.Utc);

    ProjectInfo Project(DateTime modelSaved, string modelName = "Nutcracker.3mf")
    {
        var folder = Path.Combine(_dir, Guid.NewGuid().ToString("N"), "3-Nutcracker");
        Directory.CreateDirectory(Path.Combine(folder, "gcode"));
        Directory.CreateDirectory(Path.Combine(folder, "model"));
        var p = new ProjectInfo { Name = "Nutcracker", Folder = folder };
        foreach (var n in new[] { 1, 2 })
        {
            var g = $@"gcode\Nutcracker_plate_0{n}.gcode";
            File.WriteAllText(Path.Combine(folder, g), "; print_settings_id = 0.20mm High Quality\n");
            File.SetLastWriteTimeUtc(Path.Combine(folder, g), Sliced);
            p.Plates.Add(new PlateInfo { Gcode = g });
        }
        var model = Path.Combine(folder, "model", modelName);
        using (var z = ZipFile.Open(model, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(z.CreateEntry("Metadata/project_settings.config").Open()))
                w.Write("{\"print_settings_id\": \"0.20 Standard\", \"layer_height\": \"0.2\"}");
            using (var w = new StreamWriter(z.CreateEntry("Metadata/model_settings.config").Open()))
                w.Write("<config><plate></plate><plate></plate></config>");
        }
        File.SetLastWriteTimeUtc(model, modelSaved);
        return p;
    }

    [Fact]
    public void A_project_saved_after_slicing_is_used_even_with_another_process_name()
    {
        var p = Project(Sliced.AddHours(15));
        var hit = Reslicer.SavedSince(p, 1);
        Assert.NotNull(hit);
        Assert.EndsWith("Nutcracker.3mf", hit!.Value.File);
        Assert.Equal(2, hit.Value.Plate);
    }

    [Fact]
    public void A_project_from_before_the_slice_is_not()
    {
        Assert.Null(Reslicer.SavedSince(Project(Sliced.AddHours(-1)), 0));
        Assert.Null(Reslicer.SavedSince(Project(Sliced.AddSeconds(30)), 0));   // copied in with the plates
    }

    [Fact]
    public void A_newer_sliced_export_never_counts()
    {
        Assert.Null(Reslicer.SavedSince(Project(Sliced.AddHours(15), "Nutcracker_PLA.gcode.3mf"), 0));
    }
}
