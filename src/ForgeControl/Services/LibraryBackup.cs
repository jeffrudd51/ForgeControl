using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>One file in a backup's list: where it is in the Library, its size and when it last changed.</summary>
public sealed class BackupFile
{
    public string Rel { get; set; } = "";
    public long Size { get; set; }
    public long Ticks { get; set; }
}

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
    /// <summary>"full": every file. "inc": only what changed since <see cref="Parent"/>.</summary>
    public string Kind { get; set; } = "full";
    public DateTime Created { get; set; }
    public string Library { get; set; } = "";
    /// <summary>The backup just before this one (an incremental's parent), by file name.</summary>
    public string? Parent { get; set; }
    /// <summary>The full backup an incremental belongs to, by file name.</summary>
    public string? Base { get; set; }
    public List<BackupProject> Projects { get; set; } = new();
    /// <summary>Every file the Library had when this backup was made (added, changed and unchanged).</summary>
    public List<BackupFile> Files { get; set; } = new();
    /// <summary>Files that were there in the backup before and are gone now (incremental only).</summary>
    public List<string> Deleted { get; set; } = new();

    /// <summary>Full path of the zip (not inside it).</summary>
    [JsonIgnore] public string File { get; set; } = "";
    [JsonIgnore] public long Bytes { get; set; }
    /// <summary>Files left out because another program had them open; the next backup takes them.</summary>
    [JsonIgnore] public int Skipped { get; set; }
    [JsonIgnore] public string Name => Path.GetFileName(File);
    [JsonIgnore] public bool IsFull => Kind == "full";
    [JsonIgnore] public int PlateCount => Projects.Sum(p => p.Plates.Count);
    /// <summary>"Full · 2026-12-10 13:20 · 6 projects · 12 plates · 1.2 GB" for a list.</summary>
    [JsonIgnore] public string Label =>
        $"{(IsFull ? "Full" : "Changes")} · {Created:yyyy-MM-dd HH:mm} · {Projects.Count} project{(Projects.Count == 1 ? "" : "s")} · " +
        $"{PlateCount} plate{(PlateCount == 1 ? "" : "s")} · " + Size(Bytes);

    public static string Size(long bytes) => bytes >= 1L << 30 ? $"{bytes / (double)(1L << 30):0.#} GB"
        : bytes >= 1L << 20 ? $"{bytes / (double)(1L << 20):0.#} MB" : $"{Math.Max(1, bytes / 1024)} KB";
}

/// <summary>
/// The Library in zips, and back again. The first backup is a full one: every project folder as it was (project.json,
/// notes, covers, plates, model files and gcode) plus backup.json. Every later one holds only the files that changed
/// since the one before, so it is quick and small; a full one can be made again at any time. A restore reads the full
/// backup and then each change in turn, so any backup in a chain restores on its own.
/// </summary>
public static class LibraryBackup
{
    const string Manifest = "backup.json";
    static readonly Regex Numbered = new(@"^(\d+)-", RegexOptions.Compiled);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>Where backups go until another folder is picked: Documents\ForgeControl\Backups.</summary>
    public static string DefaultFolder() =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "ForgeControl", "Backups");

    /// <summary>A full backup of the whole Library (the first one, or one asked for).</summary>
    public static BackupInfo MakeFull(string libraryRoot, string folder, string? label = null, IProgress<string>? progress = null) =>
        Write(libraryRoot, folder, full: true, label, progress)!;   // a full backup always has something in it

    /// <summary>Only what changed since the newest backup, or a full one when there is none yet. Null = nothing changed.</summary>
    public static BackupInfo? MakeIncremental(string libraryRoot, string folder, IProgress<string>? progress = null)
    {
        if (string.IsNullOrEmpty(libraryRoot) || !Directory.Exists(libraryRoot))
            throw new InvalidOperationException("There's no Library folder to back up yet.");
        var previous = Previous(libraryRoot, folder);
        // The first one is a full copy, and so is the next after a backup whose file list we don't know.
        if (previous == null) return Write(libraryRoot, folder, full: true, "First backup", progress);
        var made = Write(libraryRoot, folder, full: false, null, progress);
        if (made == null) progress?.Report("Nothing changed since the last backup.");
        return made;
    }

    /// <summary>A full backup. Kept as the old name so a caller can have either.</summary>
    public static BackupInfo Make(string libraryRoot, string folder, string? label = null, IProgress<string>? progress = null) =>
        MakeFull(libraryRoot, folder, label, progress);

    /// <summary>
    /// The newest backup of this Library in the folder: not one of another Library that shares the folder (the server
    /// and a test copy, or a Library that moved). Null when there is none with a known file list.
    /// </summary>
    public static BackupInfo? Previous(string libraryRoot, string folder) =>
        List(folder).FirstOrDefault(b => Norm(b.Library) == Norm(libraryRoot) && b.Files.Count > 0);

    static string Norm(string path) => path.TrimEnd('\\', '/').ToLowerInvariant();

    /// <summary>
    /// Keeps the newest <paramref name="keepFull"/> full backups of this Library, each with every change that belongs
    /// to it, and removes older chains whole: a change only goes with its full backup, so no chain is ever cut.
    /// Backups of another Library that shares the folder are left alone. Returns how many files it removed.
    /// </summary>
    public static int PruneOld(string libraryRoot, string folder, int keepFull = 3)
    {
        if (keepFull < 1) keepFull = 1;
        var here = List(folder).Where(b => Norm(b.Library) == Norm(libraryRoot)).ToList();   // newest first
        var old = here.Where(b => b.IsFull).Skip(keepFull).Select(b => b.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        if (old.Count == 0) return 0;
        // A full backup names itself as its Base, so each change of an old chain goes with it.
        var removed = 0;
        foreach (var b in here.Where(b => old.Contains(b.Base ?? b.Name)))
        {
            try { File.Delete(b.File); removed++; }
            catch (Exception e) { Log.Warn($"Library backup: couldn't remove the old backup {b.Name}", e); }
        }
        return removed;
    }

    static BackupInfo? Write(string libraryRoot, string folder, bool full, string? label, IProgress<string>? progress)
    {
        if (string.IsNullOrEmpty(libraryRoot) || !Directory.Exists(libraryRoot))
            throw new InvalidOperationException("There's no Library folder to back up yet.");
        var previous = full ? null : Previous(libraryRoot, folder);
        if (!full && previous == null) full = true;   // it was removed while we looked: make a full one instead

        var now = Scan(libraryRoot);
        var entries = now;
        var deleted = new List<string>();
        if (!full)
        {
            var before = previous!.Files.ToDictionary(f => f.Rel, StringComparer.OrdinalIgnoreCase);
            var after = now.ToDictionary(f => f.Rel, StringComparer.OrdinalIgnoreCase);
            entries = now.Where(f => !before.TryGetValue(f.Rel, out var b) || b.Size != f.Size || b.Ticks != f.Ticks).ToList();
            deleted = before.Keys.Where(k => !after.ContainsKey(k)).ToList();
            if (entries.Count == 0 && deleted.Count == 0)
            {
                if (now.Count == 0) throw new InvalidOperationException("The Library has no projects to back up yet.");
                return null;
            }
        }
        if (now.Count == 0) throw new InvalidOperationException("The Library has no projects to back up yet.");

        Directory.CreateDirectory(folder);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd-HHmmss");
        var tidy = string.IsNullOrWhiteSpace(label) ? "" : "-" + ProjectStore.SafeName(label);
        var prefix = full ? "ForgeControl-Full" : "ForgeControl-Changes";
        var file = Path.Combine(folder, $"{prefix}{tidy}-{stamp}.zip");
        for (var n = 2; File.Exists(file); n++) file = Path.Combine(folder, $"{prefix}{tidy}-{stamp}-{n}.zip");

        var info = new BackupInfo
        {
            Format = 2,
            Kind = full ? "full" : "inc",
            Created = DateTime.Now,
            Library = libraryRoot,
            File = file,
            Files = now,
            Deleted = deleted,
            Projects = ProjectsOf(libraryRoot),
            Parent = previous?.Name,
            Base = full ? Path.GetFileName(file) : previous!.IsFull ? previous.Name : previous.Base,
        };

        var partial = file + ".part";
        var skipped = new List<string>();
        try
        {
            using (var zip = ZipFile.Open(partial, ZipArchiveMode.Create))
            {
                for (var i = 0; i < entries.Count; i++)
                {
                    var entry = entries[i];
                    var physical = Path.Combine(libraryRoot, entry.Rel.Replace('/', '\\'));
                    if (!File.Exists(physical)) continue;
                    if (i % 100 == 0) progress?.Report($"{(full ? "Backing up" : "Saving changes")}: {i + 1} of {entries.Count} files…");
                    // Gcode and pictures are already big and dense: store them, which is much quicker.
                    var fast = entry.Rel.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase)
                               || entry.Rel.EndsWith(".png", StringComparison.OrdinalIgnoreCase)
                               || entry.Rel.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)
                               || entry.Rel.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase);
                    try { zip.CreateEntryFromFile(physical, entry.Rel, fast ? CompressionLevel.NoCompression : CompressionLevel.Optimal); }
                    catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                    {
                        // A file in use (a print being saved to the Library, say): leave it for the next backup.
                        skipped.Add(entry.Rel);
                    }
                }
                if (skipped.Count > 0)
                {
                    // It is not in the backup, so the next change must not skip it as "unchanged".
                    info.Files = info.Files.Where(f => !skipped.Contains(f.Rel, StringComparer.OrdinalIgnoreCase)).ToList();
                    Log.Warn($"Backup: skipped {skipped.Count} file{(skipped.Count == 1 ? "" : "s")} in use: " +
                             string.Join(", ", skipped.Take(3)) + (skipped.Count > 3 ? "…" : ""));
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
        info.Skipped = skipped.Count;
        progress?.Report((full
            ? $"Full backup: {info.Projects.Count} project{(info.Projects.Count == 1 ? "" : "s")} ({BackupInfo.Size(info.Bytes)})."
            : $"Saved {entries.Count} change{(entries.Count == 1 ? "" : "s")} ({BackupInfo.Size(info.Bytes)}).")
            + (skipped.Count > 0 ? $" Skipped {skipped.Count} file{(skipped.Count == 1 ? "" : "s")} in use." : ""));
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
            if (info == null || info.Format is < 1 or > 2) return null;
            info.File = file;
            info.Bytes = new FileInfo(file).Length;
            return info;
        }
        catch { return null; }
    }

    /// <summary>The full backup and every change up to this one, oldest first.</summary>
    public static List<BackupInfo> Chain(BackupInfo newest)
    {
        var list = new List<BackupInfo> { newest };
        var current = newest;
        while (!current.IsFull)
        {
            if (current.Kind == "inc" && current.Parent == null)
                throw new InvalidOperationException("This change doesn't say which backup it follows, so it can't be restored.");
            var path = Path.Combine(Path.GetDirectoryName(newest.File)!, current.Parent!);
            current = Read(path) ?? throw new InvalidOperationException(
                $"The backup it follows ({current.Parent}) isn't in this folder any more, so this one can't be restored. " +
                "Restore the full backup it belongs to, or make a new one.");
            list.Add(current);
        }
        list.Reverse();
        return list;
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

        var staging = Stage(info, wanted.Contains, progress);
        var made = new List<string>();
        try
        {
            foreach (var folder in wanted)
            {
                var from = Path.GetFullPath(Path.Combine(staging, folder.Replace('/', '\\')));
                if (!Inside(staging, from))
                {
                    Log.Warn($"Restore: skipped {folder}: it points outside the backup");
                    continue;
                }
                if (!Directory.Exists(from)) continue;   // not in this backup
                var restored = PutInLibrary(libraryRoot, from, folder);
                if (restored != null) made.Add(restored);
            }
        }
        finally { try { Directory.Delete(staging, true); } catch { } }
        progress?.Report($"Restored {made.Count} project{(made.Count == 1 ? "" : "s")}.");
        return made;
    }

    /// <summary>
    /// Plates from one project in a backup into a Library project (its gcode, picture and all its details).
    /// <paramref name="targetFolder"/>: the project to add them to; null makes a new project named after the backup's.
    /// </summary>
    public static ProjectInfo RestorePlates(string backupFile, string libraryRoot, string folderInBackup,
                                            IReadOnlyList<int> plates, string? targetFolder = null)
    {
        if (plates.Count == 0) throw new InvalidOperationException("Nothing is ticked to restore.");
        folderInBackup = folderInBackup.TrimEnd('/');
        var info = Read(backupFile) ?? throw new InvalidOperationException("That file isn't a ForgeControl backup.");
        var staging = Stage(info, f => string.Equals(f, folderInBackup, StringComparison.OrdinalIgnoreCase), null);
        try
        {
            var sourceFolder = Path.GetFullPath(Path.Combine(staging, folderInBackup.Replace('/', '\\')));
            if (!Inside(staging, sourceFolder))
                throw new InvalidOperationException("That project's folder in the backup points outside it.");
            var source = ProjectStore.Load(sourceFolder) ?? throw new InvalidOperationException("That project can't be read in the backup.");
            source.Folder = sourceFolder;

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
                    if (File.Exists(Path.Combine(sourceFolder, f))) File.Copy(Path.Combine(sourceFolder, f), Path.Combine(folder, f));
                ProjectStore.Write(target);
            }

            foreach (var i in plates.Where(i => i >= 0 && i < source.Plates.Count).Distinct().OrderBy(i => i))
                AddPlate(target, source, i);
            MakeCover(target);
            return target;
        }
        finally { try { Directory.Delete(staging, true); } catch { } }
    }

    /// <summary>
    /// The full backup and its changes unpacked into a temporary folder: each layer over the one before, and the files
    /// a change removed are removed too. <paramref name="wanted"/>: which project folders to take.
    /// </summary>
    static string Stage(BackupInfo newest, Func<string, bool> wanted, IProgress<string>? progress)
    {
        var staging = Path.Combine(Path.GetTempPath(), "fc-restore-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(staging);
        try
        {
            foreach (var layer in Chain(newest))
            {
                progress?.Report(layer.IsFull
                    ? $"Reading the full backup of {layer.Created:MMM d, HH:mm}…"
                    : $"Reading the changes of {layer.Created:MMM d, HH:mm}…");
                using (var zip = ZipFile.OpenRead(layer.File))
                {
                    foreach (var e in zip.Entries)
                    {
                        var rel = e.FullName.Replace('\\', '/');
                        if (rel == Manifest || rel.EndsWith('/')) continue;
                        var folder = rel.Split('/')[0];
                        if (!wanted(folder)) continue;
                        var dst = Path.GetFullPath(Path.Combine(staging, rel.Replace('/', '\\')));
                        if (!Inside(staging, dst)) continue;   // an entry that points outside the backup
                        Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                        e.ExtractToFile(dst, overwrite: true);
                    }
                }
                foreach (var gone in layer.Deleted)
                {
                    var rel = gone.Replace('/', '\\');
                    if (!wanted(gone.Split('/')[0])) continue;
                    try
                    {
                        var dst = Path.GetFullPath(Path.Combine(staging, rel));
                        if (Inside(staging, dst) && File.Exists(dst)) File.Delete(dst);
                    }
                    catch (Exception e) { Log.Warn($"Restore: couldn't remove {gone} from the staging copy", e); }
                }
            }
            return staging;
        }
        catch
        {
            try { Directory.Delete(staging, true); } catch { }
            throw;
        }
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
        catch (Exception e) { Log.Warn($"Library: couldn't make a cover for {p.FolderName}", e); }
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
        // What it last printed with stays when that's this same gcode; another kept copy isn't in here.
        if (plate.LastPrint is { } last)
            if (string.Equals(last.Gcode, src.Gcode, StringComparison.OrdinalIgnoreCase)) last.Gcode = plate.Gcode;
            else plate.LastPrint = null;
        plate.ToKeep = null;   // a print waiting for Keep belongs to the project it printed from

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

    /// <summary>Every file in the Library's project folders, with its size and when it last changed.</summary>
    static List<BackupFile> Scan(string libraryRoot)
    {
        var list = new List<BackupFile>();
        foreach (var dir in ProjectFolders(libraryRoot))
        {
            var name = Path.GetFileName(dir);
            foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                FileInfo fi;
                try { fi = new FileInfo(f); } catch { continue; }
                list.Add(new BackupFile
                {
                    Rel = $"{name}/{Path.GetRelativePath(dir, f).Replace('\\', '/')}",
                    Size = fi.Length,
                    Ticks = fi.LastWriteTimeUtc.Ticks,
                });
            }
        }
        return list.OrderBy(f => f.Rel, StringComparer.OrdinalIgnoreCase).ToList();
    }

    static List<BackupProject> ProjectsOf(string root)
    {
        var list = new List<BackupProject>();
        foreach (var dir in ProjectFolders(root))
        {
            var name = Path.GetFileName(dir);
            var p = ProjectStore.Load(dir);
            list.Add(new BackupProject
            {
                Folder = name,
                Name = p?.Name ?? name[Numbered.Match(name).Length..].Replace('_', ' '),
                Plates = p?.Plates.Select(x => x.Name).ToList() ?? new(),
            });
        }
        return list;
    }

    static List<string> ProjectFolders(string root) =>
        Directory.EnumerateDirectories(root)
            .Where(d => Numbered.IsMatch(Path.GetFileName(d)) && File.Exists(Path.Combine(d, "project.json")))
            .OrderBy(d => d, StringComparer.OrdinalIgnoreCase)
            .ToList();

    /// <summary>True when a full path is inside the root folder (not beside it, and not another drive).</summary>
    static bool Inside(string root, string full)
    {
        var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return full.StartsWith(r, StringComparison.OrdinalIgnoreCase);
    }

    static string FreeName(string dir, string name)
    {
        var stem = Path.GetFileNameWithoutExtension(name);
        var ext = Path.GetExtension(name);
        var candidate = name;
        for (var n = 2; File.Exists(Path.Combine(dir, candidate)); n++) candidate = $"{stem}_{n}{ext}";
        return candidate;
    }
}
