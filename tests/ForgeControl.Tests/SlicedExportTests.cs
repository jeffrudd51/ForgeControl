using System.IO;
using System.IO.Compression;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Sliced exports carry a project's settings, but the slicer's command line aborts on them, so they must never be
/// taken for the slicer project to re-slice or open.</summary>
public class SlicedExportTests
{
    static string MakeZip(string name, params string[] entries)
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, name);
        using (var z = ZipFile.Open(file, ZipArchiveMode.Create))
            foreach (var e in entries) using (var w = new StreamWriter(z.CreateEntry(e).Open())) w.Write("x");
        return file;
    }

    [Fact]
    public void A_gcode_3mf_name_is_a_sliced_export() =>
        Assert.True(ProjectStore.IsSlicedExport(@"C:\nowhere\Cube_PLA_1h.gcode.3mf"));

    [Fact]
    public void Embedded_plate_gcode_marks_a_sliced_export_whatever_its_name()
    {
        var f = MakeZip("Renamed.3mf", "Metadata/project_settings.config", "Metadata/plate_1.gcode");
        try { Assert.True(ProjectStore.IsSlicedExport(f)); }
        finally { Directory.Delete(Path.GetDirectoryName(f)!, true); }
    }

    [Fact]
    public void A_saved_project_is_not_a_sliced_export()
    {
        var f = MakeZip("Project.3mf", "Metadata/project_settings.config", "Metadata/model_settings.config", "3D/3dmodel.model");
        try { Assert.False(ProjectStore.IsSlicedExport(f)); }
        finally { Directory.Delete(Path.GetDirectoryName(f)!, true); }
    }
}
