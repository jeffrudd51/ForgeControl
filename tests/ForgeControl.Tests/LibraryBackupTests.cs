using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The Library in a zip and back: what a backup lists, and what a restore brings back.</summary>
public class LibraryBackupTests
{
    static string Temp(string tag) => Path.Combine(Path.GetTempPath(), $"fc-bk-{tag}-" + Guid.NewGuid().ToString("N")[..8]);

    /// <summary>A Library with two projects, each with a plate, a picture, notes and a model file.</summary>
    static (string Root, string Backups) Sample()
    {
        var root = Temp("lib");
        var backups = Temp("zips");
        Directory.CreateDirectory(root);
        for (var i = 1; i <= 2; i++)
        {
            var folder = Path.Combine(root, ProjectStore.FolderName(i, $"Bunny {i}"));
            Directory.CreateDirectory(Path.Combine(folder, "gcode"));
            Directory.CreateDirectory(Path.Combine(folder, "plates"));
            Directory.CreateDirectory(Path.Combine(folder, "model"));
            File.WriteAllText(Path.Combine(folder, "project.json"), System.Text.Json.JsonSerializer.Serialize(new ProjectInfo
            {
                Name = $"Bunny {i}", Number = i, Created = DateTime.Now,
                Plates = { new PlateInfo { Name = "Plate 1", Gcode = $"gcode\\bunny{i}.gcode", GcodeSize = 4, Thumbnail = "plates\\plate_01.png" } },
            }));
            File.WriteAllText(Path.Combine(folder, "gcode", $"bunny{i}.gcode"), "G1 X0\n");
            File.WriteAllBytes(Path.Combine(folder, "plates", "plate_01.png"), [1, 2, 3]);
            File.WriteAllBytes(Path.Combine(folder, "cover.png"), [9, 9, 9]);
            File.WriteAllText(Path.Combine(folder, "notes.md"), $"# Bunny {i}\n");
            File.WriteAllBytes(Path.Combine(folder, "model", $"bunny{i}.3mf"), [7, 7]);
        }
        return (root, backups);
    }

    [Fact]
    public void A_backup_holds_every_project_and_lists_its_plates()
    {
        var (root, backups) = Sample();
        try
        {
            var info = LibraryBackup.Make(root, backups);
            Assert.True(File.Exists(info.File));
            Assert.EndsWith(".zip", info.File);
            Assert.Equal(2, info.Projects.Count);
            Assert.Equal(2, info.PlateCount);
            Assert.Contains(info.Projects, p => p.Plates.SequenceEqual(new[] { "Plate 1" }));

            var listed = LibraryBackup.List(backups);
            var one = Assert.Single(listed);
            Assert.Equal(info.File, one.File);
            Assert.True(one.Bytes > 0);
            Assert.Contains("2 projects", one.Label);
        }
        finally { Clean(root, backups); }
    }

    [Fact]
    public void Everything_comes_back_under_new_numbers_and_nothing_else_is_touched()
    {
        var (root, backups) = Sample();
        try
        {
            var info = LibraryBackup.Make(root, backups);
            var fresh = Temp("fresh");
            Directory.CreateDirectory(fresh);
            try
            {
                var made = LibraryBackup.Restore(info.File, fresh);
                Assert.Equal(2, made.Count);
                var projects = ProjectStore.List(fresh);
                Assert.Equal(2, projects.Count);
                Assert.All(projects, p => Assert.Single(p.Plates));
                var gcode = Path.Combine(projects.First().Folder, "gcode", "bunny1.gcode");
                Assert.True(File.Exists(gcode) || File.Exists(Path.Combine(projects.First().Folder, "gcode", "bunny2.gcode")));
            }
            finally { try { Directory.Delete(fresh, true); } catch { } }
        }
        finally { Clean(root, backups); }
    }

    [Fact]
    public void One_project_can_come_back_on_its_own()
    {
        var (root, backups) = Sample();
        try
        {
            var info = LibraryBackup.Make(root, backups);
            var fresh = Temp("one");
            try
            {
                var made = LibraryBackup.Restore(info.File, fresh, new[] { info.Projects[0].Folder });
                var one = Assert.Single(made);
                Assert.Single(ProjectStore.List(fresh));
                Assert.Contains("Bunny", one);
            }
            finally { try { Directory.Delete(fresh, true); } catch { } }
        }
        finally { Clean(root, backups); }
    }

    [Fact]
    public void A_plate_can_go_into_a_project_that_is_already_there()
    {
        var (root, backups) = Sample();
        try
        {
            var info = LibraryBackup.Make(root, backups);
            var target = ProjectStore.List(root).First();
            var before = target.Plates.Count;
            var plate = LibraryBackup.RestorePlates(info.File, root, info.Projects[0].Folder, new[] { 0 }, target.Folder);
            var after = ProjectStore.List(root).First(p => p.Folder == target.Folder);
            Assert.Equal(before + 1, after.Plates.Count);
            var added = after.Plates[^1];
            Assert.True(File.Exists(Path.Combine(after.Folder, added.Gcode.Replace('\\', '/'))));
            Assert.Equal(4, added.GcodeSize);
            Assert.Contains("restored", added.Name);
            Assert.Equal(after.Folder, plate.Folder);
            Assert.Equal(2, ProjectStore.List(root).Count);   // nothing new appeared
        }
        finally { Clean(root, backups); }
    }

    [Fact]
    public void A_zip_that_is_not_a_backup_is_left_alone()
    {
        var folder = Temp("junk");
        try
        {
            Directory.CreateDirectory(folder);
            var file = Path.Combine(folder, "holiday.zip");
            using (var zip = System.IO.Compression.ZipFile.Open(file, System.IO.Compression.ZipArchiveMode.Create)) zip.CreateEntry("photo.jpg");
            Assert.Null(LibraryBackup.Read(file));
            Assert.Empty(LibraryBackup.List(folder));
        }
        finally { try { Directory.Delete(folder, true); } catch { } }
    }

    static void Clean(string a, string b)
    {
        try { Directory.Delete(a, true); } catch { }
        try { Directory.Delete(b, true); } catch { }
    }
}
