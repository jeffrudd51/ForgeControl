using System.IO;

namespace ForgeControl.Services;

/// <summary>Projects made from the same file: one of them is a copy.</summary>
public sealed record DuplicateGroup(string What, List<ProjectInfo> Projects);

/// <summary>
/// Finds Library projects that were made from the same file. Two projects count as the same when they share a
/// fingerprint: a file they were imported or printed from (<see cref="ProjectInfo.Sources"/>), or a model file they keep
/// (which is how projects made before the Slicer tab noted its files are found). Same rule as
/// <see cref="ProjectStore.FindBySource"/>.
/// </summary>
public static class DuplicateFinder
{
    public static List<DuplicateGroup> Find(string root, IProgress<string>? progress = null)
    {
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return new();
        var projects = ProjectStore.List(root);
        var byPrint = new Dictionary<string, List<(ProjectInfo Project, string What)>>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < projects.Count; i++)
        {
            var p = projects[i];
            progress?.Report($"Looking at {p.Title} ({i + 1} of {projects.Count})…");
            foreach (var (fingerprint, what) in Prints(p))
            {
                if (!byPrint.TryGetValue(fingerprint, out var list)) byPrint[fingerprint] = list = new();
                list.Add((p, what));
            }
        }

        var groups = new List<DuplicateGroup>();
        foreach (var (_, list) in byPrint)
        {
            var distinct = list.Select(x => x.Project).Distinct().ToList();
            if (distinct.Count < 2) continue;
            var what = list.First(x => distinct.Count > 1).What;
            if (groups.Any(g => g.Projects.SequenceEqual(distinct))) continue;   // the same projects by another file
            groups.Add(new DuplicateGroup(what, distinct.OrderByDescending(p => p.Number).ToList()));
        }
        return groups.OrderByDescending(g => g.Projects.Count).ThenBy(g => g.What).ToList();
    }

    /// <summary>A project's fingerprints: the files it was made from, and the model files it keeps.</summary>
    static IEnumerable<(string Fingerprint, string What)> Prints(ProjectInfo p)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var s in p.Sources ?? new())
            if (s.Fingerprint.Length > 0 && seen.Add(s.Fingerprint)) yield return (s.Fingerprint, s.Name);

        var model = Path.Combine(p.Folder, "model");
        if (!Directory.Exists(model)) yield break;
        IEnumerable<string> files;
        try { files = Directory.EnumerateFiles(model, "*.3mf").ToList(); } catch { yield break; }
        foreach (var f in files)
        {
            SourceFile s;
            try { s = ProjectStore.Fingerprint(f); } catch { continue; }
            if (seen.Add(s.Fingerprint)) yield return (s.Fingerprint, Path.GetFileName(f));
        }
    }
}
