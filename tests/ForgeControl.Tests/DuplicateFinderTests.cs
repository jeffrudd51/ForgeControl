using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The copy finder: projects made from the same file (a model file kept, or a noted source).</summary>
public class DuplicateFinderTests
{
    static string Root(string tag) => Path.Combine(Path.GetTempPath(), $"fc-dup-{tag}-" + Guid.NewGuid().ToString("N")[..8]);

    static ProjectInfo Make(string root, string name, byte[] model)
    {
        var folder = Path.Combine(root, ProjectStore.FolderName(ProjectStore.NextNumber(root), name));
        Directory.CreateDirectory(Path.Combine(folder, "model"));
        File.WriteAllBytes(Path.Combine(folder, "model", name + ".3mf"), model);
        var p = new ProjectInfo { Name = name, Number = ProjectStore.NextNumber(root), Created = DateTime.Now, Folder = folder };
        File.WriteAllText(Path.Combine(folder, "project.json"), System.Text.Json.JsonSerializer.Serialize(p));
        return p;
    }

    [Fact]
    public void The_same_model_file_in_two_projects_makes_one_group_and_the_oldest_is_first_to_keep()
    {
        var root = Root("two");
        try
        {
            Directory.CreateDirectory(root);
            var a = Make(root, "Bunny A", [1, 2, 3]);
            var b = Make(root, "Bunny B", [1, 2, 3]);
            Make(root, "Other", [9, 9, 9]);

            var groups = DuplicateFinder.Find(root);
            var group = Assert.Single(groups);
            Assert.Equal(2, group.Projects.Count);
            Assert.Contains(group.Projects, p => p.Folder == a.Folder);
            Assert.Contains(group.Projects, p => p.Folder == b.Folder);
            Assert.Contains("Bunny", group.What);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void Projects_made_from_different_files_are_left_alone()
    {
        var root = Root("none");
        try
        {
            Directory.CreateDirectory(root);
            Make(root, "One", [1, 2]);
            Make(root, "Two", [3, 4]);
            Assert.Empty(DuplicateFinder.Find(root));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    /// <summary>A project with its gcode plates and its prints, saved as project.json.</summary>
    static ProjectInfo Printed(string root, string name, SourceFile source, (string Gcode, string Text)[] plates, double[] printMm)
    {
        var p = Make(root, name, [1, 2, 3]);
        p.Sources.Add(source);
        var dir = Path.Combine(p.Folder, "gcode");
        Directory.CreateDirectory(dir);
        foreach (var (gcode, text) in plates)
        {
            File.WriteAllText(Path.Combine(dir, gcode), text);
            p.Plates.Add(new PlateInfo { Gcode = $"gcode\\{gcode}", GcodeSize = new FileInfo(Path.Combine(dir, gcode)).Length });
        }
        for (var i = 0; i < printMm.Length; i++)
            p.History.Add(new HistoryEntry { Date = DateTime.Now.AddDays(-i), FilamentMm = printMm[i], Plate = i });
        File.WriteAllText(Path.Combine(p.Folder, "project.json"),
            System.Text.Json.JsonSerializer.Serialize(p, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        return p;
    }

    [Fact]
    public void Merging_a_copy_moves_its_prints_and_plates_into_the_one_kept()
    {
        var root = Root("merge");
        try
        {
            Directory.CreateDirectory(root);
            var source = new SourceFile("Bunny.3mf", 3, "AAAABBBBCCCCDDDD");
            var keep = Printed(root, "Bunny Keep", source, [("bunny.gcode", "AAA")], [100]);
            // The copy printed the same plate, and one the kept project hasn't got.
            var copy = Printed(root, "Bunny Copy", source, [("bunny.gcode", "AAA"), ("ears.gcode", "EEE")], [200, 300]);
            // The files they were made from, one under a name the kept project already uses.
            Directory.CreateDirectory(Path.Combine(keep.Folder, "model"));
            File.WriteAllText(Path.Combine(keep.Folder, "model", "fox.3mf"), "KEEP");
            Directory.CreateDirectory(Path.Combine(copy.Folder, "model"));
            File.WriteAllText(Path.Combine(copy.Folder, "model", "fox.3mf"), "COPY");
            // A gcode name the kept project already uses, so the copy's plate gets a new one, and a print that names it.
            File.WriteAllText(Path.Combine(keep.Folder, "gcode", "ears.gcode"), "OLD");
            copy.History[^1].Gcode = "gcode\\ears.gcode";
            File.WriteAllText(Path.Combine(copy.Folder, "project.json"),
                System.Text.Json.JsonSerializer.Serialize(copy, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));

            var merged = ProjectStore.MergeInto(keep, copy);

            Assert.Equal(2, merged.Plates.Count);
            Assert.Equal(new[] { 0, 0, 1 }, merged.History.Select(h => h.Plate).ToArray());   // both first prints name plate 1
            Assert.Equal(300, merged.History[^1].FilamentMm);
            Assert.Equal("EEE", File.ReadAllText(Path.Combine(merged.Folder, "gcode", "ears_2.gcode")));
            // The print follows its plate's new file name, not the one the copy had.
            Assert.Equal("gcode\\ears_2.gcode", merged.History[^1].Gcode);
            // The copy's model file came too, under a free name, so it did not go to the Recycle Bin with its folder.
            Assert.Equal("KEEP", File.ReadAllText(Path.Combine(merged.Folder, "model", "fox.3mf")));
            Assert.Equal("COPY", File.ReadAllText(Path.Combine(merged.Folder, "model", "fox (2).3mf")));
            Assert.False(Directory.Exists(copy.Folder));   // its folder went to the Recycle Bin
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void A_noted_source_file_counts_too()
    {
        var root = Root("source");
        try
        {
            Directory.CreateDirectory(root);
            var a = Make(root, "One", [1, 2]);
            var b = Make(root, "Two", [3, 4]);
            var source = new SourceFile("Kit.3mf", 4, "ABCDEF0123456789");
            ProjectStore.AddSources(a, new[] { source });
            ProjectStore.AddSources(b, new[] { source });
            var group = Assert.Single(DuplicateFinder.Find(root));
            Assert.Equal("Kit.3mf", group.What);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
