using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

public sealed class PlateInfo
{
    public string Name { get; set; } = "";
    public string Gcode { get; set; } = "";          // relative: gcode\name.gcode
    public long GcodeSize { get; set; }
    /// <summary>Relative path of this plate's picture (plates\plate_03.png); empty = the project cover.</summary>
    public string Thumbnail { get; set; } = "";
    public string Slicer { get; set; } = "";
    public string PrinterModel { get; set; } = "";
    public double EstimatedSeconds { get; set; }
    public double WeightG { get; set; }
    public double LayerHeight { get; set; }
    public double ObjectHeight { get; set; }
    public List<FilamentInfo> Filaments { get; set; } = new();
    /// <summary>What it last printed well with (since 0.1.0-alpha.55): Print again in the Library uses it. Null = never, or before that.</summary>
    public PrintedSettings? LastPrint { get; set; }
    /// <summary>
    /// A print that finished well, waiting for you to say Keep (it becomes <see cref="LastPrint"/>) or Don't keep. A failed
    /// or cancelled print never gets here.
    /// </summary>
    public PrintedSettings? ToKeep { get; set; }
    /// <summary>Fields this version doesn't use (e.g. "Versions" from 0.8–0.9.1), kept as they are when project.json is rewritten.</summary>
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
}

/// <summary>
/// A plate's last good print: the plate as it was then (its gcode and slicer project, so all its settings) and what was
/// picked for it. Print again starts from this, on any printer, even when the project was changed or sliced again since.
/// </summary>
public sealed class PrintedSettings
{
    public DateTime Date { get; set; }
    public string Printer { get; set; } = "";
    /// <summary>Relative: the plate's own gcode, or the copy kept in gcode\printed when the plate's differs.</summary>
    public string Gcode { get; set; } = "";
    /// <summary>When the slicer project it was sliced from was saved (UTC): finds that version of it. Null = it had none.</summary>
    public DateTime? ModelSaved { get; set; }
    /// <summary>Another print profile picked for it ("0.28 Draft"); empty = as sliced.</summary>
    public string Process { get; set; } = "";
    public List<FilamentInfo> Filaments { get; set; } = new();
    public double EstimatedSeconds { get; set; }
    public double LayerHeight { get; set; }
    /// <summary>Print with: sliced toolhead → the one it printed from on <see cref="Printer"/>.</summary>
    public Dictionary<int, int>? Moves { get; set; }
    public List<int>? FineTools { get; set; }
    public int? FineHead { get; set; }
}

public sealed class HistoryEntry
{
    public DateTime Date { get; set; }
    public string Printer { get; set; } = "";
    public double PrintSeconds { get; set; }
    public double FilamentMm { get; set; }
    public string Gcode { get; set; } = "";
    /// <summary>Which plate (0-based). Single-plate projects: 0.</summary>
    public int Plate { get; set; }
    /// <summary>Prints from 0.8–0.9.1 only: the filament version printed ("Sunlu PETG"); empty = as sliced.</summary>
    public string Version { get; set; } = "";
    /// <summary>What its filament cost, from the spools it printed from (since 1.0.29; older prints have none).</summary>
    public double? Cost { get; set; }
    /// <summary>Your rating of this print: 1 to 5 stars, or null for none (since 0.1.0-alpha.57).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public int? Rating { get; set; }
    /// <summary>A short note kept with the rating (only with a rating; null for none).</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] public string? RatingNote { get; set; }
}

/// <summary>project.json in a saved project's folder.</summary>
/// <summary>A file a project was made from (imported or converted), so importing it again can be skipped.</summary>
public sealed record SourceFile(string Name, long Size, string Fingerprint);

public sealed class ProjectInfo
{
    public string Name { get; set; } = "";
    public int Number { get; set; }
    public DateTime Created { get; set; }
    public List<PlateInfo> Plates { get; set; } = new();
    public List<HistoryEntry> History { get; set; } = new();
    /// <summary>The files it was imported or converted from (since 0.9.40).</summary>
    public List<SourceFile> Sources { get; set; } = new();
    /// <summary>The Library collections it's in ("Christmas", "Sam's Requests"), since 0.9.47. A project can be in several.</summary>
    public List<string> Collections { get; set; } = new();
    /// <summary>What to put right in the slicer before it can print ("Sign is too big for the plate"), from converting it. Null = nothing.</summary>
    public string? ToFix { get; set; }
    /// <summary>
    /// Its slicer project's bed type is the one picked in the slicer (or your default). False for projects from before
    /// 0.1.0-alpha.55, which were converted with the designer's: see <see cref="ProjectStore.HasDesignersBed"/>.
    /// </summary>
    public bool BedChosen { get; set; }

    /// <summary>Its rating: the stars of its latest rated print (0 = not rated), for the Library sort.</summary>
    [JsonIgnore] public int Rating => History.Where(h => h.Rating is >= 1 and <= 5).OrderByDescending(h => h.Date).Select(h => h.Rating!.Value).FirstOrDefault();

    /// <summary>One plate of it is as it last printed (<see cref="ProjectStore.AsPrinted"/>), not as it is now. Never written back.</summary>
    [JsonIgnore] public bool IsAsPrinted { get; set; }
    /// <summary>With <see cref="IsAsPrinted"/>: the slicer project that plate was sliced from, or null.</summary>
    [JsonIgnore] public string? PrintedModel { get; set; }

    [JsonIgnore] public string Folder { get; set; } = "";
    [JsonIgnore] public string FolderName => Path.GetFileName(Folder);
    /// <summary>What to call it in titles and lists: its Gallery name ("Switch 2 Grips"), or the folder's if it has none.</summary>
    [JsonIgnore] public string Title => Name.Length > 0 ? Name : FolderName;
    [JsonIgnore] public string CoverPath => Path.Combine(Folder, "cover.png");

    public string PlateThumbnail(int i) =>
        i < Plates.Count && Plates[i].Thumbnail.Length > 0 ? Path.Combine(Folder, Plates[i].Thumbnail) : CoverPath;

    public string PlateGcode(int i) => Path.Combine(Folder, Plates[i].Gcode);

    /// <summary>The plate's own name ("Left boot"), or "" when it has none or it's just "Plate 3".</summary>
    public string PlateOwnName(int i) =>
        i < Plates.Count && Plates[i].Name.Trim() is { Length: > 0 } n
        && !System.Text.RegularExpressions.Regex.IsMatch(n, @"^plate[\s_-]*\d+$", System.Text.RegularExpressions.RegexOptions.IgnoreCase) ? n : "";

    /// <summary>"Plate 3", or "Plate 3: Left boot" when the plate has a name of its own.</summary>
    public string PlateLabel(int i) => PlateOwnName(i) is { Length: > 0 } n ? $"Plate {i + 1}: {n}" : $"Plate {i + 1}";

    public string PlateName(int i) =>
        i < Plates.Count && Plates[i].Name.Length > 0 ? Plates[i].Name : Plates.Count > 1 ? $"Plate {i + 1}" : Name;

    /// <summary>Plates printed at least once.</summary>
    [JsonIgnore] public int PrintedPlates => History.Select(h => h.Plate).Distinct().Count(i => i < Plates.Count);

    /// <summary>This plate has printed at least once.</summary>
    /// <summary>The plate has settings you kept after a good print (Print again uses them).</summary>
    public bool WasPrinted(int plate) => plate >= 0 && plate < Plates.Count && Plates[plate].LastPrint != null;

    /// <summary>The printer this plate last printed on, as recorded (it may have been renamed since). Null when it never printed.</summary>
    public string? LastPrinter(int plate) =>
        plate < 0 || plate >= Plates.Count ? null
        : Plates[plate].LastPrint?.Printer ?? History.Where(h => h.Plate == plate).OrderByDescending(h => h.Date).FirstOrDefault()?.Printer;
}

/// <summary>
/// The Gallery on disk: numbered project folders ("3-Switch2_Grips") in the Gallery folder you picked. Only the PC that
/// keeps the Gallery (ForgeControl, or ForgeControl Server) writes here; clients go through the server.
/// </summary>
public static class ProjectStore
{
    static readonly Regex Numbered = new(@"^(\d+)-", RegexOptions.Compiled);
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    public static int NextNumber(string root)
    {
        if (!Directory.Exists(root)) return 1;
        var max = Directory.EnumerateDirectories(root)
            .Select(d => Numbered.Match(Path.GetFileName(d)))
            .Where(m => m.Success)
            .Select(m => int.TryParse(m.Groups[1].Value, out var n) ? n : 0)
            .DefaultIfEmpty(0).Max();
        return max + 1;
    }

    /// <summary>"Switch2 Grips" → "Switch2_Grips": spaces become underscores, characters Windows can't use are dropped.</summary>
    public static string SafeName(string name)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var s = new string(name.Trim().Where(c => !invalid.Contains(c)).ToArray());
        s = Regex.Replace(s, @"\s+", "_").Trim('_', '.', ' ');
        return s.Length > 80 ? s[..80].TrimEnd('_', '.') : s;
    }

    public static string FolderName(int number, string name) => $"{number}-{SafeName(name)}";

    public static List<ProjectInfo> List(string root)
    {
        var list = new List<ProjectInfo>();
        if (!Directory.Exists(root)) return list;
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var m = Numbered.Match(Path.GetFileName(dir));
            if (!m.Success) continue;
            var p = Load(dir) ?? new ProjectInfo { Name = Path.GetFileName(dir)[m.Length..].Replace('_', ' ') };
            p.Folder = dir;
            EnsureCover(p);
            if (p.Number == 0 && int.TryParse(m.Groups[1].Value, out var n)) p.Number = n;
            list.Add(p);
        }
        return list.OrderByDescending(p => p.Number).ToList();
    }

    /// <summary>A project without a cover (e.g. made from a slicer Save As, plates added later) uses its first plate's picture.</summary>
    static void EnsureCover(ProjectInfo p)
    {
        try
        {
            if (File.Exists(p.CoverPath)) return;
            var first = p.Plates.Select(x => x.Thumbnail).FirstOrDefault(t => t.Length > 0 && File.Exists(Path.Combine(p.Folder, t)));
            if (first != null) { File.Copy(Path.Combine(p.Folder, first), p.CoverPath); return; }
            // Nothing sliced yet: the slicer project's own picture.
            if (SlicerProjectFile(p) is not { } file || !file.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)) return;
            using var zip = System.IO.Compression.ZipFile.OpenRead(file);
            var png = zip.GetEntry("Metadata/plate_1.png") ?? zip.GetEntry("Metadata/thumbnail.png") ?? zip.GetEntry("Metadata/plate_1_small.png");
            if (png == null || png.Length == 0) return;
            using var from = png.Open();
            using var to = File.Create(p.CoverPath);
            from.CopyTo(to);
        }
        catch (Exception e) { Log.Warn($"Couldn't make the cover picture for {p.FolderName}", e); }
    }

    public static ProjectInfo? Load(string folder)
    {
        try
        {
            var p = JsonSerializer.Deserialize<ProjectInfo>(File.ReadAllText(Path.Combine(folder, "project.json")), Json);
            if (p != null) { p.Folder = folder; ApplyMirroredRatings(p); }
            return p;
        }
        catch { return null; }
    }

    /// <summary>
    /// Plates imported before 0.9.31 could record a filament under its number in the slicer project ("T4") when the
    /// gcode prints it on another head (T0): Print with then had nothing to move. Puts each plate's toolheads back in
    /// line with its gcode. Returns the plates fixed ("Plate 7"); saves only if there were any.
    /// </summary>
    public static List<string> FixPlateTools(ProjectInfo p)
    {
        var fixedPlates = new List<string>();
        for (var i = 0; i < p.Plates.Count; i++)
        {
            var gcode = p.PlateGcode(i);
            if (gcode == null || !File.Exists(gcode)) continue;
            try
            {
                var before = string.Join(",", p.Plates[i].Filaments.Select(f => "T" + f.Tool));
                if (!PlateImporter.MatchTools(p.Plates[i].Filaments, PlateImporter.GcodeFilaments(gcode))) continue;
                fixedPlates.Add($"{p.PlateLabel(i)} ({before} → {string.Join(",", p.Plates[i].Filaments.Select(f => "T" + f.Tool))})");
            }
            catch (Exception e) { Log.Warn($"Couldn't check the toolheads of {p.Title}, plate {i + 1}", e); }
        }
        if (fixedPlates.Count > 0) Write(p);
        return fixedPlates;
    }

    /// <summary>
    /// A quick fingerprint of a file's contents: SHA-256 of its size and its first and last megabyte. The same download
    /// renamed or moved gives the same fingerprint; it reads at most 2 MB however big the file is.
    /// </summary>
    public static SourceFile Fingerprint(string file)
    {
        using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
        sha.AppendData(BitConverter.GetBytes(fs.Length));
        var buf = new byte[1 << 20];
        var n = fs.Read(buf, 0, buf.Length);
        sha.AppendData(buf, 0, n);
        if (fs.Length > buf.Length)
        {
            fs.Seek(Math.Max(buf.Length, fs.Length - buf.Length), SeekOrigin.Begin);
            n = fs.Read(buf, 0, buf.Length);
            sha.AppendData(buf, 0, n);
        }
        return new SourceFile(Path.GetFileName(file), fs.Length, Convert.ToHexString(sha.GetHashAndReset())[..24]);
    }

    /// <summary>Records the files a project was made from.</summary>
    public static void AddSources(ProjectInfo p, IEnumerable<SourceFile>? sources)
    {
        if (sources == null) return;
        var fresh = ProjectStore.Load(p.Folder) ?? p;
        foreach (var s in sources.Where(s => !fresh.Sources.Any(x => x.Fingerprint == s.Fingerprint))) fresh.Sources.Add(s);
        Write(fresh);
        p.Sources = fresh.Sources;
    }

    /// <summary>
    /// The newest project made from a file with these contents (the same fingerprint the Import window uses), or null.
    /// Finds it after a restart, when the Slicer tab's in-memory notes are gone, so a second print of the same file goes
    /// into its project instead of making a new one.
    /// </summary>
    public static ProjectInfo? FindBySource(string root, string file)
    {
        if (string.IsNullOrEmpty(root) || string.IsNullOrEmpty(file) || !Directory.Exists(root) || !File.Exists(file)) return null;
        SourceFile source;
        try { source = Fingerprint(file); } catch { return null; }
        var best = (Number: 0, Project: (ProjectInfo?)null);
        foreach (var dir in Directory.EnumerateDirectories(root))
        {
            var m = Numbered.Match(Path.GetFileName(dir));
            if (!m.Success || Load(dir) is not { } p) continue;
            if (p.Sources?.Any(s => s.Fingerprint == source.Fingerprint) != true && !KeptModel(p, source)) continue;
            var number = int.TryParse(m.Groups[1].Value, out var n) ? n : 0;
            if (number > best.Number) best = (number, p);
        }
        return best.Project;
    }

    /// <summary>
    /// Projects made before the Slicer tab noted its file: the model it keeps has the same size, and then the same
    /// contents (only files of that size are read, so this stays quick).
    /// </summary>
    static bool KeptModel(ProjectInfo p, SourceFile source)
    {
        var model = Path.Combine(p.Folder, "model");
        if (!Directory.Exists(model)) return false;
        try
        {
            foreach (var f in Directory.EnumerateFiles(model, "*.3mf"))
            {
                if (new FileInfo(f).Length != source.Size) continue;
                try { if (Fingerprint(f).Fingerprint == source.Fingerprint) return true; } catch { }
            }
        }
        catch { }
        return false;
    }

    internal static void Write(ProjectInfo p) =>
        File.WriteAllText(Path.Combine(p.Folder, "project.json"), JsonSerializer.Serialize(p, Json));

    // ---- print ratings (Job 22) -----------------------------------------------------------------------

    /// <summary>The key in a plate's Extra that keeps its prints' ratings and notes.</summary>
    const string RatingsKey = "forge_ratings";
    sealed record RatingMark(DateTime Date, string Printer, int Stars, string? Note);

    /// <summary>
    /// Sets (or clears, with a null rating) the stars and note of one finished print and saves project.json. The rating
    /// is kept in the history entry and mirrored in the plate's Extra: older ForgeControl versions keep Extra as it is
    /// when they rewrite project.json, so an older copy doesn't lose it on save.
    /// </summary>
    public static void SetRating(ProjectInfo p, HistoryEntry h, int? stars, string? note)
    {
        if (stars is < 1 or > 5) throw new ArgumentOutOfRangeException(nameof(stars), "A rating is 1 to 5 stars, or none.");
        note = string.IsNullOrWhiteSpace(note) ? null : note.Trim();
        if (note is { Length: > 160 }) note = note[..160].TrimEnd();
        h.Rating = stars;
        h.RatingNote = stars == null ? null : note;
        if (h.Plate >= 0 && h.Plate < p.Plates.Count)
        {
            var plate = p.Plates[h.Plate];
            var marks = ReadMarks(plate);
            marks.RemoveAll(m => m.Date == h.Date && m.Printer == h.Printer);
            if (h.Rating is { } s) marks.Add(new RatingMark(h.Date, h.Printer, s, h.RatingNote));
            plate.Extra ??= new();
            if (marks.Count > 0) plate.Extra[RatingsKey] = JsonSerializer.SerializeToElement(marks);
            else plate.Extra.Remove(RatingsKey);
            if (plate.Extra.Count == 0) plate.Extra = null;
        }
        Write(p);
        // The journal's thumb follows the stars, unless you gave it one yourself.
        if (stars != null) System.Windows.Application.Current?.Dispatcher.BeginInvoke(() => App.Journal?.Rated(h.Printer, h.Gcode, h.Date, stars.Value, h.RatingNote));
    }

    static List<RatingMark> ReadMarks(PlateInfo plate)
    {
        try
        {
            if (plate.Extra != null && plate.Extra.TryGetValue(RatingsKey, out var e))
                return JsonSerializer.Deserialize<List<RatingMark>>(e.GetRawText(), Json) ?? new();
        }
        catch { }
        return new();
    }

    /// <summary>Brings ratings back when an older ForgeControl rewrote project.json and dropped them from the history.</summary>
    static void ApplyMirroredRatings(ProjectInfo p)
    {
        for (var i = 0; i < p.Plates.Count; i++)
        {
            var marks = ReadMarks(p.Plates[i]);
            if (marks.Count == 0) continue;
            foreach (var h in p.History)
                if (h.Plate == i && h.Rating == null && marks.FirstOrDefault(m => m.Date == h.Date && m.Printer == h.Printer) is { } m)
                { h.Rating = m.Stars; h.RatingNote = m.Note; }
        }
    }

    /// <summary>A saved project that already has exactly this gcode (same name and size): a reprint.</summary>
    public static ProjectInfo? FindByGcode(string root, string gcodeFile, long size)
    {
        var name = Path.GetFileName(gcodeFile.Replace('/', '\\'));
        return List(root).FirstOrDefault(p => p.Plates.Any(pl =>
            string.Equals(Path.GetFileName(pl.Gcode), name, StringComparison.OrdinalIgnoreCase) && (size == 0 || pl.GcodeSize == size)));
    }

    static HistoryEntry History(StagedJob job) => new()
    {
        Date = job.Info.Ended ?? DateTime.Now,
        Printer = job.Info.Printer,
        PrintSeconds = Math.Round(job.Info.PrintSeconds),
        FilamentMm = Math.Round(job.Info.FilamentMm),
        Gcode = Path.GetFileName(job.GcodePath),
        Cost = job.Info.Filaments.Count > 0 ? Costing.ForPrint(Costing.Printer(job.Info.Printer), job.Info.Filaments) : null,
    };

    /// <summary>Creates "N-Name" with the gcode, preview, any model files and notes.</summary>
    public static ProjectInfo SaveNew(string root, StagedJob job, string name, string notes, IEnumerable<string> modelFiles)
    {
        Directory.CreateDirectory(root);
        var number = NextNumber(root);
        var folder = Path.Combine(root, FolderName(number, name));
        while (Directory.Exists(folder)) folder = Path.Combine(root, FolderName(++number, name));
        Directory.CreateDirectory(folder);

        try
        {
            var gcodeDir = Path.Combine(folder, "gcode");
            Directory.CreateDirectory(gcodeDir);
            File.Copy(job.GcodePath, Path.Combine(gcodeDir, Path.GetFileName(job.GcodePath)));
            if (File.Exists(job.CoverPath)) File.Copy(job.CoverPath, Path.Combine(folder, "cover.png"));

            var models = modelFiles.Where(File.Exists).ToList();
            if (models.Count > 0)
            {
                var modelDir = Path.Combine(folder, "model");
                Directory.CreateDirectory(modelDir);
                foreach (var m in models) File.Copy(m, Path.Combine(modelDir, Path.GetFileName(m)), overwrite: true);
            }

            var p = new ProjectInfo
            {
                Name = name.Trim(),
                Number = number,
                Created = DateTime.Now,
                Folder = folder,
                Plates =
                {
                    new PlateInfo
                    {
                        Gcode = $"gcode\\{Path.GetFileName(job.GcodePath)}",
                        GcodeSize = new FileInfo(job.GcodePath).Length,
                        Slicer = job.Info.Slicer,
                        EstimatedSeconds = job.Info.EstimatedSeconds,
                        LayerHeight = job.Info.LayerHeight,
                        ObjectHeight = job.Info.ObjectHeight,
                        Filaments = job.Info.Filaments,
                    }
                },
                History = { History(job) },
            };
            Write(p);
            File.WriteAllText(Path.Combine(folder, "notes.md"), NotesHeader(p) + NoteBlock(job, notes));
            return p;
        }
        catch
        {
            try { Directory.Delete(folder, true); } catch { }
            throw;
        }
    }

    /// <summary>Same project printed again: adds a history line (and your notes), no new folder.</summary>
    public static void AddReprint(ProjectInfo p, StagedJob job, string notes, int plate = 0)
    {
        var h = History(job);
        h.Plate = plate;
        p.History.Add(h);
        Write(p);
        File.AppendAllText(Path.Combine(p.Folder, "notes.md"), NoteBlock(job, notes));
    }


    /// <summary>
    /// A sliced export (the slicer's "Export plate sliced file", .gcode.3mf): it has the slicer settings like a project, but
    /// The slicer only previews it and its command line can't slice it again (it aborts). Never use one as the slicer project.
    /// </summary>
    public static bool IsSlicedExport(string file)
    {
        if (file.EndsWith(".gcode.3mf", StringComparison.OrdinalIgnoreCase)) return true;
        try
        {
            using var z = System.IO.Compression.ZipFile.OpenRead(file);
            return z.Entries.Any(e => e.FullName.StartsWith("Metadata/plate_", StringComparison.OrdinalIgnoreCase)
                                      && e.FullName.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase));
        }
        catch { return false; }
    }

    /// <summary>
    /// The project's slicer file to open: the newest .3mf in model\ that has slicer settings inside (a slicer/Orca project,
    /// not just a downloaded model), else the newest .3mf there. Sliced exports are left out. Null when there's none.
    /// </summary>
    public static string? SlicerProjectFile(ProjectInfo p)
    {
        var dir = Path.Combine(p.Folder, "model");
        if (!Directory.Exists(dir)) return null;
        var files = Directory.EnumerateFiles(dir, "*.3mf").Where(f => !IsSlicedExport(f)).OrderByDescending(File.GetLastWriteTimeUtc).ToList();
        static bool HasSettings(string f)
        {
            try { using var z = System.IO.Compression.ZipFile.OpenRead(f); return z.GetEntry("Metadata/project_settings.config") != null; }
            catch { return false; }
        }
        return files.FirstOrDefault(HasSettings) ?? files.FirstOrDefault();
    }

    /// <summary>You added the slicer project yourself: its bed type is yours.</summary>
    public static void SetBedChosen(string folder)
    {
        if (Load(folder) is not { BedChosen: false } p) return;
        p.BedChosen = true;
        Write(p);
    }

    /// <summary>
    /// Its slicer project still has the bed type its designer used (often Cool Plate): converted before 0.1.0-alpha.55 and
    /// never saved from the slicer since (a save leaves a backup).
    /// </summary>
    public static bool HasDesignersBed(ProjectInfo p)
    {
        if (p.BedChosen) return false;
        var backup = Path.Combine(p.Folder, "model", "backup");
        return !Directory.Exists(backup) || !Directory.EnumerateFiles(backup, "*.3mf").Any();
    }

    /// <summary>Before a slicer file in model\ is replaced: keep it as model\backup\&lt;name&gt; &lt;time&gt;.3mf (last 5).</summary>
    public static void BackupModel(string file)
    {
        if (!File.Exists(file)) return;
        var dir = Path.Combine(Path.GetDirectoryName(file)!, "backup");
        Directory.CreateDirectory(dir);
        var stem = Path.GetFileNameWithoutExtension(file);
        KeepPrintedModel(file);
        File.Copy(file, Path.Combine(dir, $"{stem} {DateTime.Now:yyyyMMdd-HHmmss}.3mf"), true);
        foreach (var old in Directory.EnumerateFiles(dir, stem + " *.3mf").OrderByDescending(f => f).Skip(5))
            try { File.Delete(old); } catch { }
    }
    /// <summary>The project folder goes to the Recycle Bin (on the PC that keeps the Gallery). Not while plates of it print or wait.</summary>
    public static void Delete(ProjectInfo p)
    {
        if (PlateRuns.Load(p.Folder) is { } run && run.Plates.Any(x => x.Status != "done"))
            throw new InvalidOperationException("Plates of it are printing or waiting. Delete it when they're done (or remove the waiting plates first).");
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(p.Folder,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        App.Settings.ActiveRuns.Remove(p.Folder);
    }

    /// <summary>
    /// Moves everything a copy holds into the project you keep, then sends the copy's folder to the Recycle Bin, so no
    /// print or plate is lost. A plate the kept project already has (the same gcode name and size) is not added twice:
    /// the copy's prints of it point at the kept project's plate. Its notes and the files it was made from go too.
    /// Not while plates of either one print or wait.
    /// </summary>
    public static ProjectInfo MergeInto(ProjectInfo keep, ProjectInfo copy)
    {
        var fresh = Load(keep.Folder) ?? throw new InvalidOperationException("That project isn't there any more.");
        var gone = Load(copy.Folder) ?? throw new InvalidOperationException("That copy isn't there any more.");
        if (string.Equals(fresh.Folder, gone.Folder, StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("That is the same project.");
        foreach (var (p, which) in new[] { (fresh, "kept one"), (gone, "copy") })
            if (PlateRuns.Load(p.Folder) is { } run && run.Plates.Any(x => x.Status != "done"))
                throw new InvalidOperationException($"Plates of the {which} are printing or waiting. Merge when they're done (or remove the waiting plates first).");

        // A print names its plate by its number, so each plate of the copy is mapped to the kept project's plate.
        var map = new int[gone.Plates.Count];
        var gcodeDir = Path.Combine(fresh.Folder, "gcode");
        Directory.CreateDirectory(gcodeDir);
        for (var i = 0; i < gone.Plates.Count; i++)
        {
            var plate = gone.Plates[i];
            var same = PlateIndexOf(fresh, plate.Gcode, plate.GcodeSize);
            if (same >= 0) { map[i] = same; continue; }

            var name = FreeGcodeName(fresh.Folder, Path.GetFileName(plate.Gcode.Replace('/', '\\')));
            var source = Path.Combine(gone.Folder, plate.Gcode);
            if (File.Exists(source)) File.Copy(source, Path.Combine(gcodeDir, name));
            map[i] = fresh.Plates.Count;
            fresh.Plates.Add(new PlateInfo
            {
                Name = plate.Name,
                Gcode = $"gcode\\{name}",
                GcodeSize = plate.GcodeSize,
                Thumbnail = CopyPlatePicture(fresh, gone.PlateThumbnail(i), fresh.Plates.Count),
                Slicer = plate.Slicer,
                PrinterModel = plate.PrinterModel,
                EstimatedSeconds = plate.EstimatedSeconds,
                WeightG = plate.WeightG,
                LayerHeight = plate.LayerHeight,
                ObjectHeight = plate.ObjectHeight,
                Filaments = plate.Filaments,
                Extra = plate.Extra,
            });
        }

        foreach (var h in gone.History)
        {
            var plate = h.Plate >= 0 && h.Plate < map.Length ? map[h.Plate] : 0;
            fresh.History.Add(new HistoryEntry
            {
                Date = h.Date,
                Printer = h.Printer,
                PrintSeconds = h.PrintSeconds,
                FilamentMm = h.FilamentMm,
                // Its plate may have a new gcode file name here: the print follows it, not the copy's old name.
                Gcode = plate < fresh.Plates.Count ? fresh.Plates[plate].Gcode : h.Gcode,
                Version = h.Version,
                Cost = h.Cost,
                Plate = plate,
            });
        }

        // The same file still finds the kept project, and it stays in the copy's collections.
        foreach (var s in gone.Sources ?? new())
            if (!fresh.Sources.Any(x => x.Fingerprint == s.Fingerprint)) fresh.Sources.Add(s);
        fresh.Collections = CleanCollections(fresh.Collections.Concat(gone.Collections ?? new()));
        Write(fresh);
        EnsureCover(fresh);

        // The files it was made from (its 3MF, STL and photos) go too, under a name the kept project hasn't got, so the
        // kept project can still be opened in the slicer and printed again.
        var fromModel = Path.Combine(gone.Folder, "model");
        if (Directory.Exists(fromModel))
        {
            var toModel = Path.Combine(fresh.Folder, "model");
            Directory.CreateDirectory(toModel);
            foreach (var file in Directory.EnumerateFiles(fromModel))
            {
                var stem = Path.GetFileNameWithoutExtension(file);
                var name = Path.GetFileName(file);
                for (var n = 2; File.Exists(Path.Combine(toModel, name)); n++) name = $"{stem} ({n}){Path.GetExtension(file)}";
                try { File.Copy(file, Path.Combine(toModel, name)); }
                catch (Exception e) { Log.Warn($"Merge: {file} wasn't copied into #{fresh.Number}", e); }
            }
        }

        // Its notes, under a heading, so a word written there is not lost.
        var notes = Path.Combine(gone.Folder, "notes.md");
        if (File.Exists(notes))
        {
            var text = File.ReadAllText(notes).Trim();
            if (text.Length > 0)
                File.AppendAllText(Path.Combine(fresh.Folder, "notes.md"), $"\n## Notes from #{gone.Number} {gone.Title}\n\n{text}\n");
        }

        // Its prints are in the kept project now. Clear them here first: when the copy's folder can't be recycled (open
        // in Explorer, or gone on a network Library) it stays, and Stats must not count the same prints twice.
        gone.History = [];
        Write(gone);
        Microsoft.VisualBasic.FileIO.FileSystem.DeleteDirectory(gone.Folder,
            Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
        App.Settings.ActiveRuns.Remove(gone.Folder);
        return fresh;
    }

    /// <summary>The copy's plate picture, under a free name in the kept project's plates folder; "" when it has none.</summary>
    static string CopyPlatePicture(ProjectInfo keep, string? from, int index)
    {
        if (from == null || !File.Exists(from)) return "";
        var dir = Path.Combine(keep.Folder, "plates");
        Directory.CreateDirectory(dir);
        var stem = $"plate_{index + 1:00}";
        var name = stem + ".png";
        for (var n = 2; File.Exists(Path.Combine(dir, name)); n++) name = $"{stem}_{n}.png";
        File.Copy(from, Path.Combine(dir, name));
        return $"plates\\{name}";
    }

    /// <summary>
    /// Renames a project: the name in project.json, and the folder too ("2-Cube_PLA_7.9g" → "2-Cube", same number)
    /// unless plates are queued or printing from it, or a file in it is open. Returns the project as it is now.
    /// </summary>
    /// <summary>Puts the project in exactly these collections (names trimmed, no doubles, sorted).</summary>
    public static void SetCollections(string folder, IEnumerable<string> collections)
    {
        var fresh = Load(folder) ?? throw new InvalidOperationException("That project isn't there any more.");
        fresh.Collections = CleanCollections(collections);
        Write(fresh);
    }

    public static List<string> CleanCollections(IEnumerable<string>? collections) =>
        (collections ?? []).Select(c => c.Trim()).Where(c => c.Length > 0).Select(c => c.Length > 40 ? c[..40] : c)
            .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(c => c, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static ProjectInfo Rename(ProjectInfo p, string newName)
    {
        newName = newName.Trim();
        if (SafeName(newName).Length == 0) throw new ArgumentException("Give it a name.");
        var fresh = Load(p.Folder) ?? p;
        fresh.Name = newName;
        Write(fresh);

        var root = Path.GetDirectoryName(fresh.Folder)!;
        var target = Path.Combine(root, FolderName(fresh.Number, newName));
        var busy = File.Exists(Path.Combine(fresh.Folder, "run.json"));
        if (!busy && !string.Equals(target, fresh.Folder, StringComparison.OrdinalIgnoreCase) && !Directory.Exists(target))
        {
            try
            {
                Directory.Move(fresh.Folder, target);
                fresh.Folder = target;
            }
            catch { /* a file in it is open (or syncing): keep the old folder name, the Gallery shows the new name */ }
        }
        return fresh;
    }

    /// <summary>
    /// Gives a project another number ("Move to #12"): the ones in between shift by one, so the numbers stay as they
    /// were otherwise (moving #10 to #12 makes #11 → #10 and #12 → #11). Each project's record and folder name
    /// ("12-Christmas_Grinch") change. Refused while one of them has a queue or a print in progress, or a file in one
    /// is open. Returns each folder that moved (old → new).
    /// </summary>
    public static List<(string From, string To)> MoveTo(string root, string folder, int number)
    {
        var all = List(root).OrderBy(p => p.Number).ToList();
        var p = all.FirstOrDefault(x => string.Equals(Path.GetFullPath(x.Folder), Path.GetFullPath(folder), StringComparison.OrdinalIgnoreCase))
                ?? throw new InvalidOperationException("That project isn't in the Library any more.");
        number = Math.Clamp(number, 1, Math.Max(1, all.Max(x => x.Number)));
        var old = p.Number;
        if (number == old) return new();

        // Who gets which number.
        var renumber = new Dictionary<ProjectInfo, int> { [p] = number };
        foreach (var x in all.Where(x => x != p))
            if (number < old && x.Number >= number && x.Number < old) renumber[x] = x.Number + 1;
            else if (number > old && x.Number > old && x.Number <= number) renumber[x] = x.Number - 1;

        if (renumber.Keys.FirstOrDefault(x => File.Exists(Path.Combine(x.Folder, "run.json"))) is { } busy)
            throw new InvalidOperationException($"#{busy.Number} {busy.Title} has a queue or a print in progress, so the projects between can't be renumbered yet. " +
                                                "Try again once it's done (or clear its queue).");

        // Folders first, in two steps (each keeps a number prefix, so the Library never loses one): to a temporary
        // name, then to the final one. A folder that can't move (a file in it is open) undoes the ones already moved.
        var moves = renumber.Select(kv => (Project: kv.Key, From: kv.Key.Folder, Temp: Path.Combine(root, $"{kv.Value}-{SafeName(kv.Key.Title)}~moving"),
                                           To: Path.Combine(root, FolderName(kv.Value, kv.Key.Title)), Number: kv.Value)).ToList();
        var done = new List<(string From, string Temp)>();
        try
        {
            foreach (var m in moves)
            {
                Directory.Move(m.From, m.Temp);
                done.Add((m.From, m.Temp));
            }
        }
        catch (Exception e)
        {
            foreach (var (from, temp) in done.AsEnumerable().Reverse()) try { Directory.Move(temp, from); } catch { }
            throw new InvalidOperationException("A file in one of these projects is open (the slicer, Explorer, a picture viewer?), so they weren't renumbered. " +
                                                "Close it and try again.", e);
        }
        var result = new List<(string, string)>();
        foreach (var m in moves)
        {
            var final = m.Temp;
            if (!Directory.Exists(m.To))
                try { Directory.Move(m.Temp, m.To); final = m.To; } catch { /* keeps the "~moving" name; its number is right */ }
            var fresh = Load(final) ?? m.Project;
            fresh.Folder = final;
            fresh.Number = m.Number;
            Write(fresh);
            result.Add((m.From, final));
        }
        Log.Info($"Library: {p.Title} moved from #{old} to #{number} ({renumber.Count - 1} other project(s) renumbered)");
        return result;
    }

    /// <summary>Which plate of a project has this gcode (same name and size), or -1.</summary>
    public static int PlateIndexOf(ProjectInfo p, string gcodeFile, long size)
    {
        var name = Path.GetFileName(gcodeFile.Replace('/', '\\'));
        return p.Plates.FindIndex(pl =>
            string.Equals(Path.GetFileName(pl.Gcode), name, StringComparison.OrdinalIgnoreCase) && (size == 0 || pl.GcodeSize == size));
    }

    /// <summary>A gcode file name not yet used in this project's gcode folder.</summary>
    static string FreeGcodeName(string folder, string wanted)
    {
        var dir = Path.Combine(folder, "gcode");
        var stem = Path.GetFileNameWithoutExtension(wanted);
        var name = $"{stem}.gcode";
        for (var i = 2; File.Exists(Path.Combine(dir, name)); i++) name = $"{stem}_{i}.gcode";
        return name;
    }

    static void SaveThumbnail(ProjectInfo p, PlateInfo plate, int index, byte[]? png, string? fromFile = null)
    {
        if (png == null && (fromFile == null || !File.Exists(fromFile))) return;
        var dir = Path.Combine(p.Folder, "plates");
        Directory.CreateDirectory(dir);
        var rel = $"plates\\plate_{index + 1:00}.png";
        if (png != null) File.WriteAllBytes(Path.Combine(p.Folder, rel), png);
        else File.Copy(fromFile!, Path.Combine(p.Folder, rel), overwrite: true);
        plate.Thumbnail = rel;
    }

    /// <summary>A finished print becomes a new plate of an existing project (e.g. plates printed one by one from the slicer).</summary>
    public static int AddPlateFromJob(ProjectInfo p, StagedJob job, string notes)
    {
        var gname = FreeGcodeName(p.Folder, Path.GetFileName(job.GcodePath));
        Directory.CreateDirectory(Path.Combine(p.Folder, "gcode"));
        File.Copy(job.GcodePath, Path.Combine(p.Folder, "gcode", gname));
        var plate = new PlateInfo
        {
            Name = job.DisplayName,
            Gcode = $"gcode\\{gname}",
            GcodeSize = new FileInfo(job.GcodePath).Length,
            Slicer = job.Info.Slicer,
            EstimatedSeconds = job.Info.EstimatedSeconds,
            WeightG = job.Info.Filaments.Sum(f => f.WeightG),
            LayerHeight = job.Info.LayerHeight,
            ObjectHeight = job.Info.ObjectHeight,
            Filaments = job.Info.Filaments,
        };
        var index = p.Plates.Count;
        // The first plate of an older single-plate project shows the project cover; give it its own picture too.
        if (index == 1 && p.Plates[0].Thumbnail.Length == 0) SaveThumbnail(p, p.Plates[0], 0, null, p.CoverPath);
        SaveThumbnail(p, plate, index, null, job.CoverPath);
        p.Plates.Add(plate);
        EnsureCover(p);
        var h = History(job);
        h.Plate = index;
        p.History.Add(h);
        Write(p);
        File.AppendAllText(Path.Combine(p.Folder, "notes.md"), NoteBlock(job, $"Added as plate {index + 1}: {plate.Name}\n{notes}"));
        return index;
    }

    /// <summary>
    /// A plate made again from the project's newer the slicer file: the new gcode takes the old one's place (same file name,
    /// so the history still points at it), and the plate's filaments, time and weight are read from it. The old gcode
    /// is kept in gcode\previous (the last one only). Returns the project as saved.
    /// </summary>
    public static ProjectInfo ReplacePlateGcode(ProjectInfo p, int index, string newGcode)
    {
        var target = p.PlateGcode(index);
        KeepPrinted(p.Folder, index);
        var previous = Path.Combine(p.Folder, "gcode", "previous");
        Directory.CreateDirectory(previous);
        if (File.Exists(target)) File.Copy(target, Path.Combine(previous, Path.GetFileName(target)), overwrite: true);
        File.Copy(newGcode, target, overwrite: true);
        File.SetLastWriteTimeUtc(target, DateTime.UtcNow);   // newer than the slicer file it was made from
        var ip = PlateImporter.Read(new[] { target }).FirstOrDefault() ?? throw new InvalidOperationException("The new plate can't be read.");
        var fresh = Load(p.Folder) ?? p;
        var old = fresh.Plates[index];
        var plate = PlateFrom(ip, old.Gcode);
        plate.Name = old.Name;
        plate.Thumbnail = old.Thumbnail;
        plate.Extra = old.Extra;
        plate.LastPrint = old.LastPrint;
        plate.ToKeep = old.ToKeep;
        fresh.Plates[index] = plate;
        Write(fresh);
        return fresh;
    }

    /// <summary>Where a plate's printed gcode is kept once the plate itself has another one.</summary>
    static string PrintedCopy(PlateInfo plate) => Path.Combine("gcode", "printed", Path.GetFileName(plate.Gcode));

    /// <summary>Where the gcode of a print waiting for Keep / Don't keep is held when the plate has another one.</summary>
    static string WaitingCopy(PlateInfo plate) => Path.Combine("gcode", "printed", "waiting", Path.GetFileName(plate.Gcode));

    static bool IsWaitingCopy(string gcode) =>
        gcode.StartsWith(Path.Combine("gcode", "printed", "waiting") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The plate's gcode is about to be replaced: when it's the one that printed well (kept, or waiting for Keep), it's
    /// copied aside for Print again.
    /// </summary>
    static void KeepPrinted(string folder, int index)
    {
        if (Load(folder) is not { } p || index >= p.Plates.Count) return;
        var plate = p.Plates[index];
        var file = p.PlateGcode(index);
        if (!File.Exists(file)) return;
        var changed = false;
        foreach (var (s, copy) in new[] { (plate.LastPrint, PrintedCopy(plate)), (plate.ToKeep, WaitingCopy(plate)) })
        {
            if (s == null || !string.Equals(s.Gcode, plate.Gcode, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(Path.Combine(folder, copy))!);
            File.Copy(file, Path.Combine(folder, copy), overwrite: true);
            s.Gcode = copy;
            changed = true;
        }
        if (changed) Write(p);
    }

    /// <summary>The same moment, give or take what a file system rounds off.</summary>
    static bool SameTime(DateTime a, DateTime b) => Math.Abs((a - b).TotalSeconds) < 2;

    static string PrintedModelPath(string folder, DateTime saved) =>
        Path.Combine(folder, "model", "printed", $"{saved:yyyyMMdd-HHmmss}.3mf");

    /// <summary>A slicer project in model\ is about to be replaced: when a plate last printed from it, that version is kept.</summary>
    static void KeepPrintedModel(string file)
    {
        try
        {
            var folder = Path.GetDirectoryName(Path.GetDirectoryName(file))!;
            var saved = File.GetLastWriteTimeUtc(file);
            if (Load(folder) is not { } p
                || p.Plates.SelectMany(x => new[] { x.LastPrint?.ModelSaved, x.ToKeep?.ModelSaved }).FirstOrDefault(t => t is { } at && SameTime(at, saved)) is not { } then) return;
            var copy = PrintedModelPath(folder, then);
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(file, copy, overwrite: true);
        }
        catch (Exception e) { Log.Warn($"Couldn't keep the version of {Path.GetFileName(file)} that printed", e); }
    }

    /// <summary>The slicer project saved at that moment: still in model\, or kept when it was replaced.</summary>
    static string? ModelSavedAt(string folder, DateTime saved)
    {
        var dir = Path.Combine(folder, "model");
        if (!Directory.Exists(dir)) return null;
        var kept = PrintedModelPath(folder, saved);
        if (File.Exists(kept)) return kept;
        var backup = Path.Combine(dir, "backup");
        return Directory.EnumerateFiles(dir, "*.3mf").Concat(Directory.Exists(backup) ? Directory.EnumerateFiles(backup, "*.3mf") : [])
            .Where(f => !IsSlicedExport(f)).FirstOrDefault(f => SameTime(File.GetLastWriteTimeUtc(f), saved));
    }

    /// <summary>
    /// The project with this plate as it last printed well (its gcode, filaments and slicer project then), for Print again:
    /// everything that plans and slices a print works on it as on any project. The project itself when nothing was kept
    /// (printed before 0.1.0-alpha.55). <paramref name="remote"/>: a client's view of the server's project (no files here).
    /// </summary>
    public static ProjectInfo AsPrinted(ProjectInfo p, int plate, bool remote = false)
    {
        if (p.IsAsPrinted || plate < 0 || plate >= p.Plates.Count || p.Plates[plate].LastPrint is not { } last) return p;
        if (!remote && PrintedFile(p, plate) == null) return p;
        var view = JsonSerializer.Deserialize<ProjectInfo>(JsonSerializer.Serialize(p, Json), Json)!;
        (view.Folder, view.IsAsPrinted) = (p.Folder, true);
        var pl = view.Plates[plate];
        (pl.Gcode, pl.Filaments) = (last.Gcode, last.Filaments);
        if (last.EstimatedSeconds > 0) pl.EstimatedSeconds = last.EstimatedSeconds;
        if (last.LayerHeight > 0) pl.LayerHeight = last.LayerHeight;
        pl.WeightG = last.Filaments.Sum(f => f.WeightG);
        if (!remote && last.ModelSaved is { } saved) view.PrintedModel = ModelSavedAt(p.Folder, saved);
        return view;
    }

    /// <summary>The gcode a plate last printed well with, or null when it isn't kept (printed before 0.1.0-alpha.55).</summary>
    public static string? PrintedFile(ProjectInfo p, int plate)
    {
        if (plate < 0 || plate >= p.Plates.Count || p.Plates[plate].LastPrint is not { Gcode.Length: > 0 } last) return null;
        var file = Path.Combine(p.Folder, last.Gcode);
        return File.Exists(file) ? file : null;
    }

    /// <summary>
    /// A print of this plate ended well: the plate as it was when it was sent, and what was picked for it, wait in
    /// <see cref="PlateInfo.ToKeep"/> until you say Keep (<see cref="KeepPrint"/>) or Don't keep (<see cref="DontKeepPrint"/>).
    /// Files changed while it printed aren't what printed: the versions before them are looked at, and when they're gone
    /// nothing waits. True when something waits.
    /// </summary>
    internal static bool RememberPrint(ProjectInfo p, int index, string printer, RunPlate ran)
    {
        if (ran.Started is not { } started) return false;
        var sentAt = started.ToUniversalTime();
        var plate = p.Plates[index];
        // Again: the plate stays the one that's kept (a copy, so Don't keep leaves the kept one as it was).
        var last = ran.Again && PrintedFile(p, index) != null && plate.LastPrint != null
            ? JsonSerializer.Deserialize<PrintedSettings>(JsonSerializer.Serialize(plate.LastPrint, Json), Json)
            : null;
        string? waiting = null;
        if (last == null)
        {
            bool AsSent(string f) => File.Exists(f) && File.GetLastWriteTimeUtc(f) <= sentAt;
            var own = p.PlateGcode(index);
            var isOwn = AsSent(own);
            if (!isOwn)
            {
                var previous = Path.Combine(p.Folder, "gcode", "previous", Path.GetFileName(own));
                if (!AsSent(previous)) return false;
                waiting = WaitingCopy(plate);
                var waitingPath = Path.Combine(p.Folder, waiting);
                Directory.CreateDirectory(Path.GetDirectoryName(waitingPath)!);
                File.Copy(previous, waitingPath, overwrite: true);
            }
            var file = waiting == null ? own : Path.Combine(p.Folder, waiting);
            var was = waiting == null ? null : PlateImporter.Read([file]).FirstOrDefault();
            last = new PrintedSettings
            {
                Gcode = waiting ?? plate.Gcode,
                Filaments = was?.Filaments ?? plate.Filaments,
                EstimatedSeconds = was?.EstimatedSeconds ?? plate.EstimatedSeconds,
                LayerHeight = was?.LayerHeight ?? plate.LayerHeight,
                ModelSaved = ModelFor(p, index, file, sentAt),
            };
        }
        if (last == null) return false;
        (last.Date, last.Printer, last.Process) = (DateTime.Now, printer, ran.Process ?? "");
        (last.Moves, last.FineTools, last.FineHead) = (ran.Moves, ran.FineTools, ran.FineHead);
        // An older print still waiting is replaced by this one: its held copy goes unless this one uses it.
        if (plate.ToKeep is { } older && IsWaitingCopy(older.Gcode) && waiting == null)
            try { File.Delete(Path.Combine(p.Folder, older.Gcode)); } catch { }
        plate.ToKeep = last;
        CleanPrintedModels(p);
        return true;
    }

    /// <summary>Keep: the print waiting on this plate becomes the settings Print again uses. False when none waits.</summary>
    public static bool KeepPrint(string folder, int index)
    {
        if (Load(folder) is not { } p || index < 0 || index >= p.Plates.Count || p.Plates[index].ToKeep is not { } keep) return false;
        var plate = p.Plates[index];
        var copy = PrintedCopy(plate);
        if (IsWaitingCopy(keep.Gcode))
        {
            Directory.CreateDirectory(Path.Combine(folder, "gcode", "printed"));
            File.Move(Path.Combine(folder, keep.Gcode), Path.Combine(folder, copy), overwrite: true);
            keep.Gcode = copy;
        }
        else if (string.Equals(keep.Gcode, plate.Gcode, StringComparison.OrdinalIgnoreCase))
        {
            // The plate's own gcode is the one that printed: an older kept copy isn't needed.
            var old = Path.Combine(folder, copy);
            if (File.Exists(old)) try { File.Delete(old); } catch { }
        }
        (plate.LastPrint, plate.ToKeep) = (keep, null);
        CleanPrintedModels(p);
        Write(p);
        return true;
    }

    /// <summary>Don't keep: the print waiting on this plate is forgotten; the settings kept before (if any) stay.</summary>
    public static void DontKeepPrint(string folder, int index)
    {
        if (Load(folder) is not { } p || index < 0 || index >= p.Plates.Count || p.Plates[index].ToKeep is not { } waiting) return;
        if (IsWaitingCopy(waiting.Gcode)) try { File.Delete(Path.Combine(folder, waiting.Gcode)); } catch { }
        p.Plates[index].ToKeep = null;
        CleanPrintedModels(p);
        Write(p);
    }

    /// <summary>Kept slicer projects no plate's kept or waiting print comes from any more.</summary>
    static void CleanPrintedModels(ProjectInfo p)
    {
        var kept = Path.Combine(p.Folder, "model", "printed");
        if (!Directory.Exists(kept)) return;
        var used = p.Plates.SelectMany(x => new[] { x.LastPrint?.ModelSaved, x.ToKeep?.ModelSaved })
                           .OfType<DateTime>().Select(t => PrintedModelPath(p.Folder, t)).ToList();
        foreach (var f in Directory.EnumerateFiles(kept, "*.3mf"))
            if (!used.Any(u => string.Equals(u, f, StringComparison.OrdinalIgnoreCase)))
                try { File.Delete(f); } catch { }
    }

    /// <summary>When the slicer project this gcode was sliced from was saved; one replaced while it printed is kept.</summary>
    static DateTime? ModelFor(ProjectInfo p, int index, string gcode, DateTime sentAt)
    {
        var (file, _) = Reslicer.FindProject(p, index, GcodeSettings.Read(gcode));
        if (file != null && File.GetLastWriteTimeUtc(file) <= sentAt) return File.GetLastWriteTimeUtc(file);
        var backup = Path.Combine(p.Folder, "model", "backup");
        var before = !Directory.Exists(backup) ? null
            : Directory.EnumerateFiles(backup, "*.3mf").Where(f => File.GetLastWriteTimeUtc(f) <= sentAt).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        if (before == null) return null;
        var saved = File.GetLastWriteTimeUtc(before);
        var copy = PrintedModelPath(p.Folder, saved);
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(before, copy, overwrite: true);
        return saved;
    }

    /// <summary>A plate sliced again (Slicer tab): its new gcode as <see cref="ReplacePlateGcode"/>, and its new picture.</summary>
    public static ProjectInfo ReplacePlate(ProjectInfo p, int index, ImportedPlate ip)
    {
        var fresh = ReplacePlateGcode(p, index, ip.GcodePath);
        if (ip.Thumbnail != null)
        {
            SaveThumbnail(fresh, fresh.Plates[index], index, ip.Thumbnail);
            Write(fresh);
        }
        return fresh;
    }

    static PlateInfo PlateFrom(ImportedPlate ip, string gcodeRel) => new()
    {
        Name = ip.Name,
        Gcode = gcodeRel,
        GcodeSize = new FileInfo(ip.GcodePath).Length,
        Slicer = ip.Slicer,
        PrinterModel = ip.PrinterModel,
        EstimatedSeconds = ip.EstimatedSeconds,
        WeightG = ip.WeightG,
        LayerHeight = ip.LayerHeight,
        ObjectHeight = ip.ObjectHeight,
        Filaments = ip.Filaments,
    };

    /// <summary>Adds sliced plates (read by <see cref="PlateImporter"/>) to a project.</summary>
    public static void AddPlates(ProjectInfo p, IReadOnlyList<ImportedPlate> plates)
    {
        Directory.CreateDirectory(Path.Combine(p.Folder, "gcode"));
        if (p.Plates.Count == 1 && p.Plates[0].Thumbnail.Length == 0) SaveThumbnail(p, p.Plates[0], 0, null, p.CoverPath);
        var safe = SafeName(p.Name);
        foreach (var ip in plates)
        {
            var index = p.Plates.Count;
            // Unique, recognisable names: they're also the file names on the printer.
            var gname = FreeGcodeName(p.Folder, $"{safe}_plate_{index + 1:00}");
            File.Copy(ip.GcodePath, Path.Combine(p.Folder, "gcode", gname));
            var plate = PlateFrom(ip, $"gcode\\{gname}");
            SaveThumbnail(p, plate, index, ip.Thumbnail);
            p.Plates.Add(plate);
        }
        EnsureCover(p);
        Write(p);
    }

    /// <summary>A new project made straight from sliced files: nothing has to be printed first.</summary>
    public static ProjectInfo CreateFromPlates(string root, string name, IReadOnlyList<ImportedPlate> plates,
                                               IEnumerable<string> modelFiles, string notes, string? toFix = null)
    {
        Directory.CreateDirectory(root);
        var number = NextNumber(root);
        var folder = Path.Combine(root, FolderName(number, name));
        while (Directory.Exists(folder)) folder = Path.Combine(root, FolderName(++number, name));
        Directory.CreateDirectory(folder);
        try
        {
            var p = new ProjectInfo { Name = name.Trim(), Number = number, Created = DateTime.Now, Folder = folder, BedChosen = true,
                                      ToFix = string.IsNullOrWhiteSpace(toFix) ? null : toFix.Trim() };
            AddPlates(p, plates);
            var models = modelFiles.Where(File.Exists).ToList();
            if (models.Count > 0)
            {
                Directory.CreateDirectory(Path.Combine(folder, "model"));
                foreach (var m in models) File.Copy(m, Path.Combine(folder, "model", Path.GetFileName(m)), overwrite: true);
                EnsureCover(p);
            }
            var sb = new StringBuilder(p.Plates.Count == 0
                ? $"# {p.Name}\n\nMade {DateTime.Now:yyyy-MM-dd} from a slicer project, not sliced yet.\n\n"
                : $"# {p.Name}\n\n{p.Plates.Count} plate{(p.Plates.Count == 1 ? "" : "s")}, imported {DateTime.Now:yyyy-MM-dd}\n\n");
            for (var i = 0; i < p.Plates.Count; i++)
            {
                var pl = p.Plates[i];
                sb.Append($"- Plate {i + 1}: {pl.Name} · {Fmt(pl.EstimatedSeconds)} · {pl.WeightG:0.#} g · ")
                  .Append(string.Join(", ", pl.Filaments.Select(f => $"T{f.Tool} {f.Label} {f.Color}")))
                  .Append('\n');
            }
            if (p.ToFix != null) sb.Append("\nTo fix in the slicer before printing: ").Append(p.ToFix).Append('\n');
            if (!string.IsNullOrWhiteSpace(notes)) sb.Append('\n').Append(notes.Trim()).Append('\n');
            File.WriteAllText(Path.Combine(folder, "notes.md"), sb.Append('\n').ToString());
            return p;
        }
        catch
        {
            try { Directory.Delete(folder, true); } catch { }
            throw;
        }
    }

    /// <summary>
    /// Records a print started from the Gallery (no Save prompt needed: we know which project and plate).
    /// Re-reads project.json first so a change made meanwhile isn't overwritten.
    /// </summary>
    /// <summary>True when the print now waits for Keep / Don't keep (<see cref="PlateInfo.ToKeep"/>).</summary>
    public static bool RecordPrint(string folder, int plate, string printer, double seconds, double filamentMm, string gcode,
                                   RunPlate? ran = null)
    {
        var p = Load(folder);
        if (p == null) return false;
        var fils = plate >= 0 && plate < p.Plates.Count ? (ran is { Again: true } ? p.Plates[plate].LastPrint?.Filaments : null) ?? p.Plates[plate].Filaments : new();
        p.History.Add(new HistoryEntry
        {
            Date = DateTime.Now, Printer = printer, PrintSeconds = Math.Round(seconds),
            FilamentMm = Math.Round(filamentMm), Gcode = gcode, Plate = plate,
            // From the spools it printed from (they're still on those heads as it finishes).
            Cost = fils.Count > 0 ? Costing.ForPrint(Costing.Printer(printer), fils, ran?.Moves) : null,
        });
        var waits = false;
        if (ran != null && plate >= 0 && plate < p.Plates.Count)
            try { waits = RememberPrint(p, plate, printer, ran); }
            catch (Exception e) { Log.Warn($"{p.FolderName}: couldn't hold what plate {plate + 1} printed with", e); }
        Write(p);
        File.AppendAllText(Path.Combine(folder, "notes.md"),
            $"## {DateTime.Now:yyyy-MM-dd} · {printer} · {Fmt(seconds)}\n{(p.Plates.Count > 1 ? p.PlateLabel(plate) + "\n" : "")}\n");
        return waits;
    }

    static string Fmt(double seconds)
    {
        var t = TimeSpan.FromSeconds(seconds);
        return t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m";
    }

    static string NotesHeader(ProjectInfo p)
    {
        var sb = new StringBuilder($"# {p.Name}\n\n");
        var plate = p.Plates[0];
        if (plate.Slicer.Length > 0) sb.Append($"Sliced with {plate.Slicer}");
        if (plate.LayerHeight > 0) sb.Append($", {plate.LayerHeight:0.##} mm layers");
        sb.Append("\n\n");
        foreach (var f in plate.Filaments)
            sb.Append($"- T{f.Tool}: {f.Label} {f.Color} ({f.WeightG:0.#} g)\n");
        return sb.Append('\n').ToString();
    }

    static string NoteBlock(StagedJob job, string notes)
    {
        var t = TimeSpan.FromSeconds(job.Info.PrintSeconds);
        var took = t.TotalHours >= 1 ? $"{(int)t.TotalHours}h {t.Minutes:00}m" : $"{t.Minutes}m";
        var head = $"## {(job.Info.Ended ?? DateTime.Now):yyyy-MM-dd} · {job.Info.Printer} · {took}\n";
        return head + (string.IsNullOrWhiteSpace(notes) ? "" : notes.Trim() + "\n") + "\n";
    }
}
