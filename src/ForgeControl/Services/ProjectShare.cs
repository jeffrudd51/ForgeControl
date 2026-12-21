using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;

namespace ForgeControl.Services;

/// <summary>What's inside a shared project file, besides the project itself.</summary>
public sealed record ShareManifest(int Format, string App, string Name, DateTime Exported, int Plates);

/// <summary>
/// Export and import of Library projects as one file (".forgecontrol", a zip): a whole project, or one plate of it.
/// It carries what's needed to print it again anywhere: the sliced plates, their pictures, the cover and the slicer
/// project (so it can be re-sliced for another printer). The print history, collections, queue and notes stay behind:
/// they're the sender's. Importing makes a new numbered project in the Library.
/// </summary>
public static class ProjectShare
{
    public const string Extension = ".forgecontrol";
    public const int Format = 1;
    const string ManifestName = "forgecontrol-share.json";

    /// <summary>Refuses files that would unpack to something silly (a damaged or hostile file).</summary>
    const long MaxUnpacked = 8L * 1024 * 1024 * 1024;
    const int MaxEntries = 5000;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>"Switch 2 Grips.forgecontrol", or "Nutcracker - Plate 2.forgecontrol" for one plate.</summary>
    public static string FileName(ProjectInfo p, int? plate) =>
        ProjectStore.SafeName(ExportName(p, plate)).Replace('_', ' ') + Extension;

    static string ExportName(ProjectInfo p, int? plate) =>
        plate is { } i && p.Plates.Count > 1 ? $"{p.Title} - {p.PlateLabel(i).Replace(':', ' ')}" : p.Title;

    /// <summary>Writes the project (or one plate of it) to <paramref name="dest"/>. Returns the file's size in bytes.</summary>
    public static long Export(ProjectInfo p, int? plate, string dest)
    {
        if (plate is { } pi && (pi < 0 || pi >= p.Plates.Count)) throw new InvalidOperationException("There's no such plate.");
        var plates = plate is { } only ? new List<int> { only } : Enumerable.Range(0, p.Plates.Count).ToList();
        var missing = plates.Where(i => !File.Exists(p.PlateGcode(i))).Select(i => p.PlateLabel(i)).ToList();
        if (missing.Count > 0) throw new InvalidOperationException($"The gcode of {string.Join(", ", missing)} is missing, so it can't be exported.");

        var copy = new ProjectInfo
        {
            Name = ExportName(p, plate), Created = p.Created,
            Sources = plate == null ? p.Sources : new(),
            // Copies, without what they last printed with: that's your own print history, and it stays here.
            Plates = plates.Select(i => JsonSerializer.Deserialize<PlateInfo>(JsonSerializer.Serialize(p.Plates[i], Json), Json)!).ToList(),
        };
        foreach (var pl in copy.Plates) (pl.LastPrint, pl.ToKeep) = (null, null);
        var tmp = dest + ".part";
        try
        {
            using (var zip = ZipFile.Open(tmp, ZipArchiveMode.Create))
            {
                void Add(string file, string entry, bool compress)
                {
                    if (File.Exists(file)) zip.CreateEntryFromFile(file, entry.Replace('\\', '/'), compress ? CompressionLevel.Optimal : CompressionLevel.NoCompression);
                }
                void AddText(string entry, string text)
                {
                    using var w = new StreamWriter(zip.CreateEntry(entry).Open(), new UTF8Encoding(false));
                    w.Write(text);
                }

                AddText(ManifestName, JsonSerializer.Serialize(new ShareManifest(Format, Installer.Version, copy.Name, DateTime.Now, copy.Plates.Count), Json));
                AddText("project.json", JsonSerializer.Serialize(copy, Json));
                AddText("notes.md", $"# {copy.Name}\n\nShared from ForgeControl on {DateTime.Now:yyyy-MM-dd}.\n\n");

                // One plate: its own picture is the cover.
                var cover = plate is { } c ? p.PlateThumbnail(c) : p.CoverPath;
                Add(cover, "cover.png", false);
                foreach (var i in plates)
                {
                    Add(p.PlateGcode(i), p.Plates[i].Gcode, true);
                    if (p.Plates[i].Thumbnail.Length > 0) Add(Path.Combine(p.Folder, p.Plates[i].Thumbnail), p.Plates[i].Thumbnail, false);
                }
                foreach (var f in ModelFiles(p, plates))
                    Add(f, "model/" + Path.GetFileName(f), !f.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase));
            }
            File.Move(tmp, dest, true);
            Log.Info($"Exported {p.FolderName}{(plate is { } x ? $" plate {x + 1}" : "")} to {Path.GetFileName(dest)}");
            return new FileInfo(dest).Length;
        }
        catch
        {
            try { File.Delete(tmp); } catch { }
            throw;
        }
    }

    /// <summary>
    /// What goes in model\: the slicer project each exported plate re-slices from, and the one Open in slicer opens. Not
    /// older or other versions (they can be as big again), model\backup, or sliced exports. A whole project also takes
    /// its other model files (STL and the like).
    /// </summary>
    static List<string> ModelFiles(ProjectInfo p, List<int> plates)
    {
        var files = new List<string>();
        foreach (var i in plates)
            if (Reslicer.FindProject(p, i, GcodeSettings.Read(p.PlateGcode(i))).Item1 is { } f) files.Add(f);
        if (ProjectStore.SlicerProjectFile(p) is { } open && open.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)) files.Add(open);
        var model = Path.Combine(p.Folder, "model");
        if (plates.Count == p.Plates.Count && Directory.Exists(model))
            files.AddRange(Directory.EnumerateFiles(model).Where(f => !f.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)));
        return files.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Reads a shared file's manifest without unpacking it (null when it isn't one).</summary>
    public static ShareManifest? Peek(string file)
    {
        try
        {
            using var zip = ZipFile.OpenRead(file);
            if (zip.GetEntry(ManifestName) is not { } e) return null;
            using var r = new StreamReader(e.Open());
            return JsonSerializer.Deserialize<ShareManifest>(r.ReadToEnd(), Json);
        }
        catch { return null; }
    }

    /// <summary>Makes a new project in the Library from a shared file. Returns it.</summary>
    public static ProjectInfo Import(string root, string file)
    {
        using var zip = ZipFile.OpenRead(file);
        var manifest = Peek(file) ?? throw new InvalidOperationException("That isn't a shared ForgeControl project.");
        if (manifest.Format > Format)
            throw new InvalidOperationException($"It was shared from a newer ForgeControl ({manifest.App}). Update this one first.");
        if (zip.Entries.Count > MaxEntries || zip.Entries.Sum(e => e.Length) > MaxUnpacked)
            throw new InvalidOperationException("That file is too big to be a ForgeControl project.");

        ProjectInfo shared;
        using (var r = new StreamReader((zip.GetEntry("project.json") ?? throw new InvalidOperationException("The project inside is missing.")).Open()))
            shared = JsonSerializer.Deserialize<ProjectInfo>(r.ReadToEnd(), Json) ?? throw new InvalidOperationException("The project inside can't be read.");
        if (shared.Plates.Count == 0) throw new InvalidOperationException("There are no plates in it.");
        foreach (var pl in shared.Plates)
        {
            if (Safe(pl.Gcode) is not { } g || !g.StartsWith("gcode\\", StringComparison.OrdinalIgnoreCase) || zip.GetEntry(g.Replace('\\', '/')) == null)
                throw new InvalidOperationException("A plate's gcode is missing from the file.");
            if (pl.Thumbnail.Length > 0 && Safe(pl.Thumbnail) == null) pl.Thumbnail = "";
        }

        var name = shared.Name.Trim().Length > 0 ? shared.Name.Trim() : Path.GetFileNameWithoutExtension(file);
        Directory.CreateDirectory(root);
        var number = ProjectStore.NextNumber(root);
        var folder = Path.Combine(root, ProjectStore.FolderName(number, name));
        while (Directory.Exists(folder)) folder = Path.Combine(root, ProjectStore.FolderName(++number, name));
        Directory.CreateDirectory(folder);
        try
        {
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/') || e.FullName == ManifestName || e.FullName == "project.json") continue;
                // Only the project's own parts, and never outside its folder.
                if (Safe(e.FullName) is not { } rel || !Allowed(rel)) continue;
                var target = Path.Combine(folder, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, overwrite: true);
            }
            foreach (var pl in shared.Plates) (pl.LastPrint, pl.ToKeep) = (null, null);   // someone else's print, and a file path we'd open
            var p = new ProjectInfo
            {
                Name = name, Number = number, Created = DateTime.Now, Folder = folder,
                Plates = shared.Plates, Sources = shared.Sources,
            };
            ProjectStore.Write(p);
            if (!File.Exists(Path.Combine(folder, "notes.md")))
                File.WriteAllText(Path.Combine(folder, "notes.md"), $"# {name}\n\nImported {DateTime.Now:yyyy-MM-dd}.\n\n");
            File.AppendAllText(Path.Combine(folder, "notes.md"),
                $"Imported {DateTime.Now:yyyy-MM-dd} from {Path.GetFileName(file)} (shared from ForgeControl {manifest.App}).\n\n");
            Log.Info($"Imported {Path.GetFileName(file)} as {Path.GetFileName(folder)}");
            return ProjectStore.Load(folder) ?? p;
        }
        catch
        {
            try { Directory.Delete(folder, true); } catch { }
            throw;
        }
    }

    /// <summary>A relative path inside the project ("gcode\a.gcode"), or null when it would leave it.</summary>
    static string? Safe(string path)
    {
        var rel = path.Replace('/', '\\').TrimStart('\\');
        if (rel.Length == 0 || Path.IsPathRooted(rel) || rel.Contains(':')) return null;
        var parts = rel.Split('\\');
        if (parts.Any(x => x is "" or "." or ".." || x.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)) return null;
        return rel;
    }

    static bool Allowed(string rel)
    {
        var parts = rel.Split('\\');
        return parts.Length == 1 ? rel is "cover.png" or "notes.md"
             : parts.Length == 2 && parts[0].ToLowerInvariant() is "gcode" or "plates" or "model";
    }
}
