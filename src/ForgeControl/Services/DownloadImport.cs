using System.Collections.Concurrent;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// Gets a downloaded model ready for the Library: a .3mf goes in as it is (converted for the U1 if it's for another
/// printer); a .zip is opened and its projects used, or failing those its bare models; bare models (.stl, .step, .obj)
/// are laid out on U1 plates by the slicer, which makes them a project like any other. Then the usual import takes over.
/// </summary>
public static class DownloadImport
{
    public sealed record Prepared(List<string> Files, string Name);

    static readonly string[] Projects = { ".3mf", ".gcode" };
    static readonly string[] Models = { ".stl", ".step", ".stp", ".obj" };
    /// <summary>What a download may be to be offered: a project, a model, or a zip with one of those in it.</summary>
    public static readonly string[] Kinds = { ".3mf", ".stl", ".step", ".stp", ".obj", ".zip" };

    static string WorkRoot => Path.Combine(AppSettings.LocalFolder, "downloads");

    /// <summary>Text to keep in each project's notes (where it came from, the designer's readme and license), by file.</summary>
    static readonly ConcurrentDictionary<string, string> NotesByFile = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The notes for a project made from these files, or "".</summary>
    public static string NotesFor(IEnumerable<string>? files) =>
        files?.Select(f => NotesByFile.TryGetValue(Path.GetFullPath(f), out var n) ? n : null).FirstOrDefault(n => n != null) ?? "";

    // ---- the Downloads folder ----------------------------------------------------------------------

    [DllImport("shell32.dll")]
    static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid id, uint flags, IntPtr token, out IntPtr path);

    /// <summary>The person's Downloads folder (wherever they moved it).</summary>
    public static string DownloadsFolder
    {
        get
        {
            try
            {
                if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, IntPtr.Zero, out var p) == 0)
                {
                    var s = Marshal.PtrToStringUni(p);
                    Marshal.FreeCoTaskMem(p);
                    if (!string.IsNullOrEmpty(s)) return s;
                }
            }
            catch { }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    /// <summary>A file worth offering: one of <see cref="Kinds"/>, and a zip only with a project or model in it.</summary>
    public static bool IsCandidate(string file)
    {
        var ext = Path.GetExtension(file);
        if (!Kinds.Contains(ext, StringComparer.OrdinalIgnoreCase)) return false;
        if (!ext.Equals(".zip", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var zip = ZipFile.OpenRead(file);
            return zip.Entries.Any(e => !IsJunk(e.FullName) && (Has(e.FullName, Projects) || Has(e.FullName, Models)));
        }
        catch { return false; }
    }

    static bool Has(string name, string[] exts) => exts.Any(x => name.EndsWith(x, StringComparison.OrdinalIgnoreCase));
    static bool IsJunk(string name) => name.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase) || Path.GetFileName(name).StartsWith("._");

    // ---- getting it ready ----------------------------------------------------------------------------

    /// <summary>The files to import (projects, sliced files, or a project the slicer made from bare models) and a name for it.</summary>
    public static async Task<Prepared> PrepareAsync(string download, IProgress<string>? status = null, CancellationToken ct = default)
    {
        var name = NameCleaner.Clean(Regex.Replace(Path.GetFileNameWithoutExtension(download), @"[_+]+", " ").Trim());
        if (name.Length == 0) name = "Download";
        CleanupOld();
        var work = Path.Combine(WorkRoot, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..6]);
        Directory.CreateDirectory(work);

        var notes = new StringBuilder();
        if (SourcePage(download) is { } page) notes.Append($"Downloaded from {page}\n");

        List<string> files;
        if (download.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            status?.Report($"Opening {Path.GetFileName(download)}…");
            var dir = Path.Combine(work, "zip");
            await Task.Run(() => Extract(download, dir), ct);
            files = Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.OrdinalIgnoreCase).ToList();
            AppendReadme(files, notes);
        }
        else files = new List<string> { download };

        // A project keeps the designer's plates, colours and settings: use those when there are any.
        var projects = files.Where(f => Has(f, Projects)).ToList();
        List<string> result;
        if (projects.Count > 0) result = projects;
        else
        {
            var models = files.Where(f => Has(f, Models)).ToList();
            if (models.Count == 0) throw new InvalidOperationException($"There's no 3D model in {Path.GetFileName(download)}.");
            status?.Report(models.Count == 1 ? $"Laying {Path.GetFileName(models[0])} out on a U1 plate…"
                                             : $"Laying {models.Count} models out on U1 plates…");
            result = new List<string> { await ArrangeAsync(models, name, work, ct) };
        }

        var text = notes.ToString().Trim();
        if (text.Length > 0)
            foreach (var f in result) NotesByFile[Path.GetFullPath(f)] = text;
        return new Prepared(result, name);
    }

    const long MaxUnzipped = 4L * 1024 * 1024 * 1024;

    /// <summary>Unzips safely: nothing outside the folder, no Mac resource forks, and a size limit.</summary>
    static void Extract(string zipFile, string dir)
    {
        Directory.CreateDirectory(dir);
        var root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        long total = 0;
        using var zip = ZipFile.OpenRead(zipFile);
        foreach (var e in zip.Entries)
        {
            if (e.FullName.EndsWith('/') || IsJunk(e.FullName)) continue;
            var target = Path.GetFullPath(Path.Combine(dir, e.FullName));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            total += e.Length;
            if (total > MaxUnzipped) throw new InvalidOperationException("That zip unpacks to more than 4 GB.");
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            e.ExtractToFile(target, overwrite: true);
        }
    }

    /// <summary>The designer's readme and license from the zip, so the project credits them.</summary>
    static void AppendReadme(List<string> files, StringBuilder notes)
    {
        var texts = files.Where(f => Regex.IsMatch(Path.GetFileName(f), @"^(readme|license|licence|attribution)[^\\]*\.(txt|md)$|^(readme|license|licence)$",
                                                   RegexOptions.IgnoreCase))
                         .Where(f => new FileInfo(f).Length < 64 * 1024).Take(3);
        foreach (var f in texts)
        {
            var t = File.ReadAllText(f).Replace("\r", "").Trim();
            if (t.Length == 0) continue;
            if (t.Length > 4000) t = t[..4000].TrimEnd() + "\n…";
            notes.Append($"\n## {Path.GetFileName(f)}\n\n{t}\n");
        }
    }

    /// <summary>The page a file was downloaded from, as Windows recorded it (the download's Zone.Identifier), or null.</summary>
    public static string? SourcePage(string file)
    {
        try
        {
            var zone = file + ":Zone.Identifier";
            if (!File.Exists(zone)) return null;
            var lines = File.ReadAllLines(zone);
            string? Value(string key) => lines.Select(l => l.Trim()).FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.OrdinalIgnoreCase))?[(key.Length + 1)..];
            var url = Value("ReferrerUrl") ?? Value("HostUrl");
            return url != null && Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == "https" || u.Scheme == "http")
                ? u.GetLeftPart(UriPartial.Path) : null;   // no query string: it can carry sign-in tokens
        }
        catch { return null; }
    }

    /// <summary>The slicer lays the models out on as many U1 plates as they need and saves that as a project.</summary>
    static async Task<string> ArrangeAsync(List<string> models, string name, string work, CancellationToken ct)
    {
        if (SlicerProfiles.Exe is null) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't installed on this PC.");
        SlicerProfiles.Reload();
        var machine = ProjectConverter.Printers().FirstOrDefault()
                      ?? throw new InvalidOperationException($"There's no U1 printer profile in {SlicerProfiles.SlicerName} on this PC.");
        var machineFile = Path.Combine(work, "machine.json");
        await File.WriteAllTextAsync(machineFile, SlicerProfiles.Flatten("machine", machine).ToJsonString(), ct);
        var file = ProjectStore.SafeName(name) is { Length: > 0 } safe ? safe + ".3mf" : "Models.3mf";
        var args = new List<string> { "--load-settings", machineFile, "--arrange", "1", "--export-3mf", file, "--outputdir", work };
        args.AddRange(models);
        await ProjectConverter.RunSlicerAsync("laying the models out", work, ct, args.ToArray());
        var made = Path.Combine(work, file);
        if (!File.Exists(made)) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't lay the models out.");
        return made;
    }

    static void CleanupOld()
    {
        if (!Directory.Exists(WorkRoot)) return;
        foreach (var d in Directory.EnumerateDirectories(WorkRoot))
            try { if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-2)) Directory.Delete(d, true); } catch { }
    }
}
