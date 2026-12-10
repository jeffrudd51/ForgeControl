using System.IO;
using System.IO.Compression;
using System.Text.Json;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public sealed class ProjectShareTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fc-share-" + Guid.NewGuid().ToString("N"));
    string Lib(string name) { var d = Path.Combine(_dir, name); Directory.CreateDirectory(d); return d; }

    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    /// <summary>A two-plate project with history, collections, notes, a slicer project, a backup and a sliced export.</summary>
    ProjectInfo MakeProject(string root)
    {
        var folder = Path.Combine(root, "7-Grips");
        foreach (var d in new[] { "gcode", "plates", "model", @"model\backup" }) Directory.CreateDirectory(Path.Combine(folder, d));
        File.WriteAllText(Path.Combine(folder, @"gcode\Grips_plate_01.gcode"), "; plate 1\nG1 X1\n");
        File.WriteAllText(Path.Combine(folder, @"gcode\Grips_plate_02.gcode"), "; plate 2\nG1 X2\n");
        File.WriteAllBytes(Path.Combine(folder, @"plates\plate_01.png"), new byte[] { 1 });
        File.WriteAllBytes(Path.Combine(folder, @"plates\plate_02.png"), new byte[] { 2 });
        File.WriteAllBytes(Path.Combine(folder, "cover.png"), new byte[] { 9 });
        File.WriteAllText(Path.Combine(folder, @"model\Grips.3mf"), "forca project");
        File.WriteAllText(Path.Combine(folder, @"model\backup\Grips 20260101.3mf"), "old");
        File.WriteAllText(Path.Combine(folder, @"model\Grips_PLA.gcode.3mf"), "sliced export");
        File.WriteAllText(Path.Combine(folder, "notes.md"), "# Grips\n\n## 2026-11-01 · Home U1 · private note\n");
        var p = new ProjectInfo
        {
            Name = "Grips", Number = 7, Created = new DateTime(2026, 11, 1), Folder = folder, Collections = new() { "Gifts" },
            History = new() { new HistoryEntry { Date = DateTime.Now, Printer = "Home U1", Plate = 0 } },
            Plates = new()
            {
                new PlateInfo { Name = "Left", Gcode = @"gcode\Grips_plate_01.gcode", Thumbnail = @"plates\plate_01.png" },
                new PlateInfo { Name = "Right", Gcode = @"gcode\Grips_plate_02.gcode", Thumbnail = @"plates\plate_02.png" },
            },
        };
        File.WriteAllText(Path.Combine(folder, "project.json"), JsonSerializer.Serialize(p));
        return p;
    }

    [Fact]
    public void A_whole_project_comes_back_as_a_new_project_without_the_senders_history()
    {
        var p = MakeProject(Lib("a"));
        var file = Path.Combine(_dir, "Grips.forgecontrol");
        ProjectShare.Export(p, null, file);

        using (var zip = ZipFile.OpenRead(file))
        {
            var names = zip.Entries.Select(e => e.FullName).ToList();
            Assert.Contains("model/Grips.3mf", names);
            Assert.DoesNotContain(names, n => n.Contains("backup") || n.EndsWith(".gcode.3mf"));
        }

        var other = Lib("b");
        File.WriteAllText(Path.Combine(Lib(@"b\3-Something"), "project.json"), "{}");
        var imported = ProjectShare.Import(other, file);

        Assert.Equal(4, imported.Number);
        Assert.Equal("Grips", imported.Name);
        Assert.Equal(2, imported.Plates.Count);
        Assert.Empty(imported.History);
        Assert.Empty(imported.Collections);
        Assert.True(File.Exists(imported.PlateGcode(1)));
        Assert.True(File.Exists(Path.Combine(imported.Folder, @"model\Grips.3mf")));
        Assert.DoesNotContain("private note", File.ReadAllText(Path.Combine(imported.Folder, "notes.md")));
    }

    [Fact]
    public void One_plate_comes_back_as_a_single_plate_project_with_its_picture_as_cover()
    {
        var p = MakeProject(Lib("a"));
        var file = Path.Combine(_dir, ProjectShare.FileName(p, 1));
        Assert.Equal("Grips - Plate 2 Right.forgecontrol", Path.GetFileName(file));
        ProjectShare.Export(p, 1, file);

        var imported = ProjectShare.Import(Lib("b"), file);
        Assert.Single(imported.Plates);
        Assert.Equal("Right", imported.Plates[0].Name);
        Assert.Equal(new byte[] { 2 }, File.ReadAllBytes(imported.CoverPath));
        Assert.EndsWith("plate_02.gcode", imported.Plates[0].Gcode);   // the name still says which plate of the slicer project it is
    }

    [Fact]
    public void A_file_that_tries_to_write_outside_its_folder_is_contained()
    {
        var file = Path.Combine(Lib("evil"), "evil.forgecontrol");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
        {
            void Text(string name, string text) { using var w = new StreamWriter(zip.CreateEntry(name).Open()); w.Write(text); }
            Text("forgecontrol-share.json", JsonSerializer.Serialize(new ShareManifest(1, "1.0.0", "Evil", DateTime.Now, 1)));
            Text("project.json", JsonSerializer.Serialize(new ProjectInfo { Name = "Evil", Plates = { new PlateInfo { Gcode = @"gcode\a.gcode" } } }));
            Text("gcode/a.gcode", "G1");
            Text("../escaped.txt", "nope");
            Text("gcode/../../escaped2.txt", "nope");
            Text("somewhere/else.txt", "nope");
        }
        var lib = Lib("lib");
        var p = ProjectShare.Import(lib, file);
        Assert.False(File.Exists(Path.Combine(_dir, "escaped.txt")));
        Assert.False(File.Exists(Path.Combine(lib, "escaped2.txt")));
        Assert.False(Directory.Exists(Path.Combine(p.Folder, "somewhere")));
        Assert.True(File.Exists(p.PlateGcode(0)));
    }

    [Fact]
    public void Something_that_isnt_a_shared_project_is_refused()
    {
        var file = Path.Combine(Lib("x"), "plain.forgecontrol");
        using (var zip = ZipFile.Open(file, ZipArchiveMode.Create)) zip.CreateEntry("hello.txt");
        Assert.Throws<InvalidOperationException>(() => ProjectShare.Import(Lib("lib"), file));
        Assert.Empty(Directory.EnumerateDirectories(Path.Combine(_dir, "lib")));
    }
}
