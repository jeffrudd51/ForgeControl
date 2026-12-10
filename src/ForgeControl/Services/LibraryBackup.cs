using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>A project inside a backup: its folder as it was, its name, and its plates in order.</summary>
public sealed class BackupProject
{
    public string Folder { get; set; } = "";
    public string Name { get; set; } = "";
    public List<string> Plates { get; set; } = new();
}

/// <summary>A backup file: what it holds, read from the backup.json inside it.</summary>
public sealed class BackupInfo
{
    /// <summary>1 = this format.</summary>
    public int Format { get; set; }
    public DateTime Created { get; set; }
    public string Library { get; set; } = "";
    public List<BackupProject> Projects { get; set; } = new();

    /// <summary>Full path of the zip (not inside it).</summary>
    [JsonIgnore] public string File { get; set; } = "";
    [JsonIgnore] public long Bytes { get; set; }
    [JsonIgnore] public string Name => Path.GetFileName(File);
    [JsonIgnore] public int PlateCount => Projects.Sum(p => p.Plates.Count);
    /// <summary>"2026-12-10 13:20 · 6 projects · 12 plates · 1.2 GB" for a list.</summary>
    [JsonIgnore] public string Label =>
        $"{Created:yyyy-MM-dd HH:mm} · {Projects.Count} project{(Projects.Count == 1 ? "" : "s")} · " +
        $"{PlateCount} plate{(PlateCount == 1 ? "" : "s")} · " + Size(Bytes);

    public static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.#} GB"
        : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0.#} MB" : $"{Math.Max(1, bytes / 1024)} KB";
}

/// <summary>
/// The Library in a zip, and back again. One zip holds every project folder as it was (project.json, notes, covers,
/// plates, model files and gcode) plus backup.json, which lists the projects and their plates so a restore can offer
/// plates, projects or everything without unpacking the lot first.
/// </summary>
public static class LibraryBackup
{
    const string Manifest = "backup.json";
    static readonly Regex Numbered = new(@"^(\d+)-", RegexOptions.Compiled);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Where backups go until another folder is picked: Documents\ForgeControl\Backups.</summary>
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ForgeControl", "Backups");

    /// <summary>
    /// Writes a zip of the whole Library into <paramref name="folder"/> and returns it. <paramref name="label"/> goes
    /// into the file name ("Before restoring" → ForgeControl-Backup-Before-restoring-2026-12-10-1320.zip).
    /// </summary>
    public static BackupInfo Make(string libraryRoot, string folder, string? label = null, IProgress<string>? progress = null)
    {
        if (string.IsNullOrEmpty(libraryRoot) || !Directory.Exists(libraryRoot))
            throw new InvalidOperationException("There's no Library folder to back up yet.");
        var projects = ProjectFolders(libraryRoot);
        if (projects.Count == 0)
            throw new InvalidOperationException("The Library has no projects to back up yet.");

        Directory.CreateDirectory(folder);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd-HHmm");
        var tidy = string.IsNullOrWhiteSpace(label) ? "" : "-" + ProjectStore.SafeName(label);
        var file = Path.Combine(folder, $"ForgeControl-Backup{tidy}-{stamp}.zip");
        for (var n = 2; File.Exists(file); n++) file = Path.Combine(folder, $"ForgeControl-Backup{tidy}-{stamp}-{n}.zip");

        var info = new BackupInfo { Format = 1, Created = DateTime.Now, Library = libraryRoot, File = file };
        var partial = file + ".part";
        try
        {
            using (var zip = ZipFile.Open(partial, ZipArchiveMode.Create))
            {
                for (var i = 0; i < projects.Count; i++)
                {
                    var dir = projects[i];
                    var name = Path.GetFileName(dir);
                    var p = ProjectStore.Load(dir);
                    progress?.Report($"Backing up {name} ({i + 1} of {projects.Count})…");
                    info.Projects.Add(new BackupProject
                    {
                        Folder = name,
                        Name = p?.Name ?? name[Numbered.Match(name).Length..].Replace('_', ' '),
                        Plates = p?.Plates.Select(x => x.Name).ToList() ?? new(),
                    });
                    foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                    {
                        var entry = Path.GetRelativePath(libraryRoot, f).Replace('\\', '/');
                        // Gcode and pictures are already big and dense: store them, which is much quicker.
                        var fast = f.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase)
                                   || f.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                                   || f.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                                   || f.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase);
                        zip.CreateEntryFromFile(f, entry, fast ? CompressionLevel.NoCompression : CompressionLevel.Optimal);
                    }
                }
                var manifest = zip.CreateEntry(Manifest, CompressionLevel.Optimal);
                using var w = new StreamWriter(manifest.Open());
                w.Write(JsonSerializer.Serialize(info, Json));
            }
            File.Move(partial, file, overwrite: true);
        }
        catch
        {
            try { File.Delete(partial); } catch { }
            throw;
        }
        info.Bytes = new FileInfo(file).Length;
        progress?.Report($"Backed up {info.Projects.Count} project{(info.Projects.Count == 1 ? "" : "s")} to {file}");
        return info;
    }

    /// <summary>The backups in a folder, newest first. Zips without a backup.json (not ours) are skipped.</summary>
    public static List<BackupInfo> List(string folder)
    {
        var list = new List<BackupInfo>();
        if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return list;
        foreach (var f in Directory.EnumerateFiles(folder, "*.zip"))
        {
            if (Read(f) is { } info) list.Add(info);
        }
        return list.OrderByDescending(b => b.Created).ToList();
    }

    /// <summary>What a backup holds, or null when the file isn't a ForgeControl backup.</summary>
    public static BackupInfo? Read(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            if (zip.GetEntry(Manifest) is not { } entry) return null;
            using var s = entry.Open();
            var info = JsonSerializer.Deserialize<BackupInfo>(s, Json);
            if (info == null || info.Format != 1) return null;
            info.File = file;
            info.Bytes = new FileInfo(file).Length;
            return info;
        }
        catch { return null; }
    }

    /// <summary>
    /// Puts projects from a backup back into the Library, each under a free number so nothing already there is touched.
    /// <paramref name="folders"/>: the folders inside the backup to restore; null = all of them.
    /// Returns the folders it made.
    /// </summary>
    public static List<string> Restore(string backupFile, string libraryRoot, IEnumerable<string>? folders = null,
                                       IProgress<string>? progress = null)
    {
        var info = Read(backupFile) ?? throw new InvalidOperationException("That file isn't a ForgeControl backup.");
        var wanted = (folders ?? info.Projects.Select(p => p.Folder))
            .Select(f => f.TrimEnd('/')).Where(f => f.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (wanted.Count == 0) throw new InvalidOperationException("Nothing is ticked to restore.");
        Directory.CreateDirectory(libraryRoot);

        var made = new List<string>();
        var staging = Path.Combine(Path.GetTempPath(), "fc-restore-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using (var zip = ZipFile.OpenRead(backupFile))
                foreach (var folder in wanted)
                {
                    var name = folder[(folder.LastIndexOf('/') + 1)..];
                    progress?.Report($"Restoring {name}…");
                    var from = Path.Combine(staging, name);
                    Directory.CreateDirectory(from);
                    foreach (var e in zip.Entries.Where(x => x.FullName.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)))
                    {
                        var rel = e.FullName[(folder.Length + 1)..];
                        if (rel.Length == 0 || rel.EndsWith('/')) continue;
                        var dst = Path.Combine(from, rel.Replace('/', '\\'));
                        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                        e.ExtractToFile(dst, overwrite: true);
                    }
                    var restored = PutInLibrary(libraryRoot, from, name);
                    if (restored != null) made.Add(restored);
                    try { Directory.Delete(from, true); } catch { }
                }
        }
        finally { try { Directory.Delete(staging, true); } catch { } }
        progress?.Report($"Restored {made.Count} project{(made.Count == 1 ? "" : "s")}.");
        return made;
    }

    /// <summary>
    /// Plates from one project in a backup into a Library project (its gcode, its picture and all its details).
    /// <paramref name="targetFolder"/>: the project to add them to; null makes a new project named after the backup's.
    /// Returns the project they went into.
    /// </summary>
    public static ProjectInfo RestorePlates(string backupFile, string libraryRoot, string folderInBackup,
                                            IReadOnlyList<int> plates, string? targetFolder = null)
    {
        if (plates.Count == 0) throw new InvalidOperationException("Nothing is ticked to restore.");
        folderInBackup = folderInBackup.TrimEnd('/');
        var staging = Path.Combine(Path.GetTempPath(), "fc-plates-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            using (var zip = ZipFile.OpenRead(backupFile))
            {
                foreach (var e in zip.Entries.Where(x => x.FullName.StartsWith(folderInBackup + "/", StringComparison.OrdinalIgnoreCase)))
                {
                    var rel = e.FullName[(folderInBackup.Length + 1)..];
                    if (rel.Length == 0 || rel.EndsWith('/')) continue;
                    var dst = Path.Combine(staging, rel.Replace('/', '\\'));
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    e.ExtractToFile(dst, overwrite: true);
                }
            }
            var source = ProjectStore.Load(staging) ?? throw new InvalidOperationException("That project can't be read in the backup.");
            source.Folder = staging;

            ProjectInfo target;
            if (targetFolder is { Length: > 0 })
            {
                target = ProjectStore.Load(targetFolder) ?? throw new InvalidOperationException("That Library project can't be read.");
                target.Folder = targetFolder;
            }
            else
            {
                Directory.CreateDirectory(libraryRoot);
                var number = ProjectStore.NextNumber(libraryRoot);
                var folder = Path.Combine(libraryRoot, ProjectStore.FolderName(number, source.Title));
                while (Directory.Exists(folder)) folder = Path.Combine(libraryRoot, ProjectStore.FolderName(++number, source.Title));
                Directory.CreateDirectory(folder);
                target = new ProjectInfo { Name = source.Title, Number = number, Created = DateTime.Now, Folder = folder };
                foreach (var f in new[] { "cover.png", "notes.md" })
                    if (File.Exists(Path.Combine(staging, f))) File.Copy(Path.Combine(staging, f), Path.Combine(folder, f));
                ProjectStore.Write(target);
            }

            foreach (var i in plates.Where(i => i >= 0 && i < source.Plates.Count).Distinct().OrderBy(i => i))
                AddPlate(target, source, i);
            MakeCover(target);
            return target;
        }
        finally { try { Directory.Delete(staging, true); } catch { } }
    }

    /// <summary>A project made from plates alone: its first plate's picture becomes its cover.</summary>
    static void MakeCover(ProjectInfo p)
    {
        try
        {
            if (File.Exists(p.CoverPath)) return;
            var first = p.Plates.Select(x => x.Thumbnail).FirstOrDefault(t => t.Length > 0 && File.Exists(Path.Combine(p.Folder, t.Replace('/', '\\'))));
            if (first != null) File.Copy(Path.Combine(p.Folder, first.Replace('/', '\\')), p.CoverPath, overwrite: true);
        }
        catch { }
    }

    static void AddPlate(ProjectInfo target, ProjectInfo source, int index)
    {
        var src = source.Plates[index];
        var gcodeDir = Path.Combine(target.Folder, "gcode");
        var platesDir = Path.Combine(target.Folder, "plates");
        Directory.CreateDirectory(gcodeDir);
        Directory.CreateDirectory(platesDir);

        var from = Path.Combine(source.Folder, src.Gcode.Replace('/', '\\'));
        if (!File.Exists(from)) throw new InvalidOperationException($"Plate {index + 1} has no gcode in the backup.");
        var gname = FreeName(gcodeDir, Path.GetFileName(from));
        File.Copy(from, Path.Combine(gcodeDir, gname));

        // Every field as it was (filaments, times, slicer, fields this version doesn't use), then its own new paths.
        var plate = JsonSerializer.Deserialize<PlateInfo>(JsonSerializer.Serialize(src, Json), Json)
                    ?? throw new InvalidOperationException("That plate can't be read.");
        plate.Gcode = $"gcode\\{gname}";

        var picture = src.Thumbnail.Length > 0 ? Path.Combine(source.Folder, src.Thumbnail.Replace('/', '\\')) : Path.Combine(source.Folder, "cover.png");
        if (File.Exists(picture))
        {
            var pname = FreeName(platesDir, $"plate_{target.Plates.Count + 1:00}.png");
            File.Copy(picture, Path.Combine(platesDir, pname));
            plate.Thumbnail = $"plates\\{pname}";
        }
        if (target.Plates.Any(x => string.Equals(x.Name, plate.Name, StringComparison.OrdinalIgnoreCase)))
            plate.Name += " (restored)";
        target.Plates.Add(plate);
        ProjectStore.Write(target);
    }

    /// <summary>Moves a project folder that was unpacked into staging into the Library under a free number.</summary>
    static string? PutInLibrary(string libraryRoot, string folder, string oldName)
    {
        if (!File.Exists(Path.Combine(folder, "project.json"))) return null;
        var name = Numbered.Match(oldName).Success ? oldName[Numbered.Match(oldName).Length..] : oldName;
        var number = ProjectStore.NextNumber(libraryRoot);
        var to = Path.Combine(libraryRoot, ProjectStore.FolderName(number, name.Replace('_', ' ')));
        while (Directory.Exists(to)) to = Path.Combine(libraryRoot, ProjectStore.FolderName(++number, name.Replace('_', ' ')));
        Directory.Move(folder, to);
        var p = ProjectStore.Load(to);
        if (p != null)
        {
            p.Number = number;
            p.Folder = to;
            ProjectStore.Write(p);
        }
        return Path.GetFileName(to);
    }

    static List<string> ProjectFolders(string root) =>
        Directory.EnumerateDirectories(root)
            .Where(d => Numbered.IsMatch(Path.GetFileName(d)) && File.Exists(Path.Combine(d, "project.json")))
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .ToList();

    static string FreeName(string dir, string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var candidate = name;
        for (var n = 2; File.Exists(Path.Combine(dir, candidate)); n++) candidate = $"{stem}_{n}{ext}";
        return candidate;
    }
}
