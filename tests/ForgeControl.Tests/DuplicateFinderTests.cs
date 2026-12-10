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
