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
    public void The_first_backup_is_full_and_the_next_saves_changes_only()
    {
        var (root, backups) = Sample();
        try
        {
            var first = LibraryBackup.MakeIncremental(root, backups);
            Assert.NotNull(first);
            Assert.True(first!.IsFull);
            Assert.NotEmpty(first.Files);

            var project = ProjectStore.List(root).First();
            File.AppendAllText(Path.Combine(project.Folder, "notes.md"), "one more note\n");
            var second = LibraryBackup.MakeIncremental(root, backups);
            Assert.NotNull(second);
            Assert.False(second!.IsFull);
            Assert.Equal(first.Name, second.Parent);
            Assert.Equal(first.Name, second.Base);

            // Only the file that changed, and the list of files, go into a change.
            using var zip = System.IO.Compression.ZipFile.OpenRead(second.File);
            Assert.Equal(2, zip.Entries.Count);
            Assert.Contains(zip.Entries, e => e.FullName.EndsWith("notes.md"));
            Assert.Contains(zip.Entries, e => e.FullName == "backup.json");
            Assert.Equal(2, LibraryBackup.Chain(second).Count);
        }
        finally { Clean(root, backups); }
    }

    [Fact]
    public void Nothing_changed_means_there_is_nothing_to_save()
    {
        var (root, backups) = Sample();
        try
        {
            LibraryBackup.MakeIncremental(root, backups);
            Assert.Null(LibraryBackup.MakeIncremental(root, backups));
            Assert.Single(LibraryBackup.List(backups));
        }
        finally { Clean(root, backups); }
    }

    [Fact]
    public void A_change_restores_on_its_own_with_everything_before_it()
    {
        var (root, backups) = Sample();
        try
        {
            LibraryBackup.MakeFull(root, backups);
            var project = ProjectStore.List(root).First();
            File.AppendAllText(Path.Combine(project.Folder, "notes.md"), "written after the full backup\n");
            LibraryBackup.MakeIncremental(root, backups);
            // And one project is deleted since.
            var gone = ProjectStore.List(root).First(p => p.Folder != project.Folder);
            Directory.Delete(gone.Folder, true);
            var newest = LibraryBackup.MakeIncremental(root, backups);
            Assert.NotNull(newest);
            Assert.Contains(newest!.Deleted, d => d.StartsWith(gone.FolderName + "/", StringComparison.OrdinalIgnoreCase));

            var fresh = Temp("chain");
            try
            {
                var made = LibraryBackup.Restore(newest.File, fresh);   // the change alone, no folders named
                var one = Assert.Single(made);
                var restored = ProjectStore.List(fresh);
                Assert.Single(restored);
                Assert.Contains("written after the full backup", File.ReadAllText(Path.Combine(restored[0].Folder, "notes.md")));
                Assert.Single(restored[0].Plates);
                Assert.True(File.Exists(Path.Combine(restored[0].Folder, "gcode", "bunny1.gcode")) ||
                            File.Exists(Path.Combine(restored[0].Folder, "gcode", "bunny2.gcode")));
                Assert.Contains("Bunny", one);
            }
            finally { try { Directory.Delete(fresh, true); } catch { } }
        }
        finally { Clean(root, backups); }
    }

    [Fact]
    public void A_full_backup_can_be_made_again_and_stands_alone()
    {
        var (root, backups) = Sample();
        try
        {
            LibraryBackup.MakeFull(root, backups);
            var project = ProjectStore.List(root).First();
            File.AppendAllText(Path.Combine(project.Folder, "notes.md"), "after\n");
            LibraryBackup.MakeIncremental(root, backups);

            var full = LibraryBackup.MakeFull(root, backups);
            Assert.True(full.IsFull);
            Assert.Null(full.Parent);
            Assert.Single(LibraryBackup.Chain(full));

            var fresh = Temp("again");
            try
            {
                Assert.Equal(2, LibraryBackup.Restore(full.File, fresh).Count);
                var texts = ProjectStore.List(fresh).Select(p => File.ReadAllText(Path.Combine(p.Folder, "notes.md"))).ToList();
                Assert.Contains(texts, t => t.Contains("after"));
            }
            finally { try { Directory.Delete(fresh, true); } catch { } }
        }
        finally { Clean(root, backups); }
    }

    [Fact]
    public void A_newer_backup_from_another_Library_is_not_the_one_it_follows()
    {
        var (root, backups) = Sample();
        var (other, _) = Sample();
        try
        {
            var mine = LibraryBackup.Make(root, backups);
            LibraryBackup.MakeFull(other, backups);   // newer, but a different Library
            var project = ProjectStore.List(root).First();
            File.AppendAllText(Path.Combine(project.Folder, "notes.md"), "changed\n");

            var change = LibraryBackup.MakeIncremental(root, backups);
            Assert.NotNull(change);
            Assert.False(change!.IsFull);
            Assert.Equal(mine.Name, change.Parent);
        }
        finally { Clean(root, backups); Clean(other, ""); }
    }

    [Fact]
    public void A_zip_entry_outside_the_backup_is_ignored()
    {
        var (root, backups) = Sample();
        try
        {
            var info = LibraryBackup.Make(root, backups);
            var marker = "fc-escape-" + Guid.NewGuid().ToString("N")[..8] + ".txt";
            using (var zip = System.IO.Compression.ZipFile.Open(info.File, System.IO.Compression.ZipArchiveMode.Update))
            {
                using var w = new StreamWriter(zip.CreateEntry("../" + marker).Open());
                w.Write("outside");
            }
            var fresh = Temp("escape");
            Directory.CreateDirectory(fresh);
            try
            {
                Assert.Empty(LibraryBackup.Restore(info.File, fresh, new[] { ".." }));
                Assert.False(File.Exists(Path.Combine(Path.GetTempPath(), marker)));
            }
            finally
            {
                try { File.Delete(Path.Combine(Path.GetTempPath(), marker)); } catch { }
                try { Directory.Delete(fresh, true); } catch { }
            }
        }
        finally { Clean(root, backups); }
    }

    [Fact]
    public void A_file_in_use_is_skipped_and_comes_back_next_time()
    {
        var (root, backups) = Sample();
        try
        {
            LibraryBackup.MakeFull(root, backups);
            var project = ProjectStore.List(root).First();
            var notes = Path.Combine(project.Folder, "notes.md");
            File.AppendAllText(notes, "changed while open\n");
            using (var hold = new FileStream(notes, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                var change = LibraryBackup.MakeIncremental(root, backups);
                Assert.NotNull(change);
                var rel = $"{project.FolderName}/notes.md";
                Assert.DoesNotContain(change!.Files, f => f.Rel.Equals(rel, StringComparison.OrdinalIgnoreCase));
                using var zip = System.IO.Compression.ZipFile.OpenRead(change.File);
                Assert.DoesNotContain(zip.Entries, e => e.FullName.Equals(rel, StringComparison.OrdinalIgnoreCase));
            }

            var again = LibraryBackup.MakeIncremental(root, backups);
            Assert.NotNull(again);
            using var zip2 = System.IO.Compression.ZipFile.OpenRead(again!.File);
            Assert.Contains(zip2.Entries, e => e.FullName.Equals($"{project.FolderName}/notes.md", StringComparison.OrdinalIgnoreCase));
        }
        finally { Clean(root, backups); }
    }

    [Fact]
    public void An_old_chain_goes_whole_and_the_newest_three_stay()
    {
        var (root, backups) = Sample();
        try
        {
            var notes = Path.Combine(ProjectStore.List(root).First().Folder, "notes.md");
            for (var i = 0; i < 4; i++)
            {
                LibraryBackup.MakeFull(root, backups, $"Full {i}");
                File.AppendAllText(notes, $"change {i}\n");
                Assert.NotNull(LibraryBackup.MakeIncremental(root, backups));
                System.Threading.Thread.Sleep(60);   // the list goes by when each was made
            }
            Assert.Equal(8, LibraryBackup.List(backups).Count);

            Assert.Equal(2, LibraryBackup.PruneOld(root, backups, keepFull: 3));   // the oldest full and its change
            var left = LibraryBackup.List(backups);
            Assert.Equal(6, left.Count);
            Assert.Equal(3, left.Count(b => b.IsFull));
            // No chain lost a link: every backup left still reads back to its full one.
            foreach (var b in left) Assert.NotEmpty(LibraryBackup.Chain(b));
            Assert.Equal(0, LibraryBackup.PruneOld(root, backups, keepFull: 3));   // nothing more to remove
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
