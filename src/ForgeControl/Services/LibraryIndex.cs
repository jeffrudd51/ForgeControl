using System.IO;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// What's already in the Library, to skip files that were imported before: by content (the fingerprints recorded with
/// each project since 0.9.40, and on the PC that keeps the Library the files in each project's model folder, which for
/// a sliced import is the original), else by file name, else by project name ("probably").
/// </summary>
public sealed class LibraryIndex
{
    readonly Dictionary<string, string> _byPrint = new();
    readonly Dictionary<string, string> _byFile = new(StringComparer.OrdinalIgnoreCase);
    readonly Dictionary<string, string> _byName = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>"#4 Wall Panels"</summary>
    static string Label(ProjectInfo p) => $"#{p.Number} {p.Title}";

    public static async Task<LibraryIndex> BuildAsync()
    {
        var index = new LibraryIndex();
        if (App.Settings.IsClient)
        {
            foreach (var hp in await HubClient.ProjectsAsync()) index.Add(hp.Project, null);
            return index;
        }
        var root = App.Settings.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) return index;
        await Task.Run(() => { foreach (var p in ProjectStore.List(root)) index.Add(p, p.Folder); });
        return index;
    }

    void Add(ProjectInfo p, string? folder)
    {
        var label = Label(p);
        foreach (var s in p.Sources)
        {
            _byPrint.TryAdd(s.Fingerprint, label);
            _byFile.TryAdd(s.Name, label);
        }
        if (Key(p.Title) is { Length: > 0 } k) _byName.TryAdd(k, label);
        if (folder == null) return;
        // Files kept with the project (the original .gcode.3mf of a sliced import, the "… (U1).3mf" of a conversion).
        var model = Path.Combine(folder, "model");
        if (!Directory.Exists(model)) return;
        foreach (var f in Directory.EnumerateFiles(model).Where(f => f.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)))
        {
            var name = Path.GetFileName(f);
            _byFile.TryAdd(name, label);
            _byFile.TryAdd(Regex.Replace(name, @" \(U1\)(?=\.3mf$)", "", RegexOptions.IgnoreCase), label);   // converted from "name.3mf"
            try { _byPrint.TryAdd(ProjectStore.Fingerprint(f).Fingerprint, label); } catch { }
        }
    }

    /// <summary>Names compared without case, spaces, "+", "_" or "-".</summary>
    static string Key(string name) => Regex.Replace(name, @"[\s+_\-.]+", "").ToLowerInvariant();

    /// <summary>The project it's already in ("#4 Wall Panels", or "probably #4 …" when only the name matches), or null.</summary>
    public string? Find(SourceFile file, string suggestedName)
    {
        if (_byPrint.TryGetValue(file.Fingerprint, out var p)) return p;
        if (_byFile.TryGetValue(file.Name, out p)) return p;
        if (Key(suggestedName) is { Length: > 0 } k && _byName.TryGetValue(k, out p)) return "probably " + p;
        return null;
    }
}
