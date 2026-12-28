using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// One piece of a generated model and the filament (1-based, in the order given) it prints with. Pieces of the same
/// <c>Group</c> are one object (letters on their plate); different groups print as separate objects (a box and its lid).
/// </summary>
public sealed record GeneratedPart(string Name, Mesh Mesh, int Filament = 1, string Group = "main")
{
    /// <summary>
    /// It adds no plastic: whatever of its group's other parts lies inside it prints with its filament (the slicer's
    /// modifier). Its group needs an ordinary part before it. A photo on puzzle pieces is made this way, so the colour
    /// needn't be cut along every piece and can't fill the gaps between them.
    /// </summary>
    public bool Paints { get; init; }
}

/// <summary>A generated model, sliced and ready: the gcode for the printer, the slicer project to tweak it, the estimates.
/// <paramref name="PauseMinutes"/> is when a stitched flip print pauses to let the user turn the model over.</summary>
public sealed record GeneratedPrint(string Title, string Gcode, string Project, double Minutes, double Grams, double PauseMinutes = 0)
{
    /// <summary>The objects that didn't fit beside the others: they are on the project's next plate, not in the gcode.</summary>
    public IReadOnlyList<string> LeftOut { get; init; } = [];

    /// <summary>What to tell the user about them, or "".</summary>
    public string LeftOutNote => LeftOut.Count == 0 ? ""
        : $" Not in this print: {string.Join(", ", LeftOut.Take(4))}{(LeftOut.Count > 4 ? $" and {LeftOut.Count - 4} more" : "")}. " +
          "It didn't all fit on one plate. Open it in the slicer to print the rest, or make it smaller.";
}

/// <summary>
/// The Tools generators and the filament swatch: models made in code, laid out and sliced by the slicer's command line with
/// your presets (several filaments for a two-color piece), then renumbered to the toolheads chosen.
/// </summary>
public static class Generators
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static string Root => Path.Combine(AppSettings.LocalFolder, "generators");

    /// <summary>
    /// Slices the parts with your printer profile, a process preset and one filament preset per color; heads[i] is the
    /// toolhead filament i+1 prints from. <paramref name="tweak"/> changes the process for this print only (vase mode…).
    /// <paramref name="filamentColours"/> ("#RRGGBB", one per filament) shows each filament in that colour, as a downloaded
    /// multi-colour project does: colour parts take the picture's colours, and the print window picks the spools.
    /// </summary>
    /// <summary>The flattened printer preset with each known head's real nozzle (Job 13's per-head path).</summary>
    internal static JsonObject MachineFor(string machineName, IReadOnlyList<Nozzle?>? nozzles)
    {
        var machine = SlicerProfiles.Flatten("machine", machineName);
        NozzleSetup.Apply(machine, nozzles);
        return machine;
    }

    public static async Task<GeneratedPrint> SliceAsync(string title, IReadOnlyList<GeneratedPart> parts, string machineName, string processName,
                                                       IReadOnlyList<string> filaments, IReadOnlyList<int> heads, int headCount,
                                                       Action<JsonObject>? tweak, IProgress<string>? status, CancellationToken ct,
                                                       IReadOnlyList<System.Windows.Media.Color>? colors = null,
                                                       IReadOnlyList<string>? filamentColours = null,
                                                       IReadOnlyList<Nozzle?>? nozzles = null, Action<string>? afterJoin = null,
                                                       string? workRoot = null, byte[]? screen = null)
    {
        if (SlicerProfiles.Exe is null) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't installed on this PC.");
        if (filaments.Count == 0 || filaments.Count != heads.Count) throw new ArgumentException("One toolhead per filament.");
        SlicerProfiles.Reload();
        var work = Path.Combine(workRoot ?? Root, DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N")[..4]);
        Directory.CreateDirectory(work);
        if (workRoot == null) Cleanup();

        var machine = MachineFor(machineName, nozzles);
        var process = SlicerProfiles.Flatten("process", processName);
        // The process is used with your own printer profile, not the one it was made for.
        process["compatible_printers"] = new JsonArray(JsonValue.Create(machineName));
        process["compatible_printers_condition"] = "";
        tweak?.Invoke(process);
        var files = new List<string>();
        void Write(string name, JsonObject o) { var f = Path.Combine(work, name); File.WriteAllText(f, o.ToJsonString()); files.Add(f); }
        var filFiles = new List<string>();
        var flats = new List<JsonObject>();
        for (var i = 0; i < filaments.Count; i++)
        {
            var f = Path.Combine(work, $"filament_{i + 1}.json");
            var flat = SlicerProfiles.Flatten("filament", filaments[i]);
            if (filamentColours != null && i < filamentColours.Count) flat["filament_colour"] = new JsonArray(filamentColours[i]);
            flats.Add(flat);
            await File.WriteAllTextAsync(f, flat.ToJsonString(), ct);
            filFiles.Add(f);
        }
        // Without a bed type the slicer uses its own default, Cool Plate.
        machine["curr_bed_type"] = ProjectConverter.BedType("", machineName, flats);
        Write("machine.json", machine);
        Write("process.json", process);
        var stls = new List<string>();
        foreach (var p in parts)
        {
            var f = Path.Combine(work, p.Name + ".stl");
            p.Mesh.WriteStl(f);
            stls.Add(f);
        }

        // 1. Lay it out as a slicer project (what Open in slicer opens), parts joined into one object when there are several.
        status?.Report($"Laying out {title}…");
        var safe = ProjectStore.SafeName(title) is { Length: > 0 } s ? s : "Generated";
        var project = Path.Combine(work, safe + ".3mf");
        var args = new List<string> { "--load-settings", $"{files[0]};{files[1]}", "--load-filaments", string.Join(";", filFiles),
                                      "--arrange", "1", "--export-3mf", Path.GetFileName(project), "--outputdir", work };
        args.AddRange(stls);
        await RunAsync("laying it out", work, ct, args.ToArray());
        if (!File.Exists(project)) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} didn't lay it out. Its log is in {work}.");
        // Joined parts and separate objects both get their filament here: the command line puts every object on filament 1.
        if (parts.GroupBy(p => p.Group).Any(g => g.Count() > 1) || parts.Any(p => p.Filament != 1))
        {
            var byName = parts.ToDictionary(p => p.Name + ".stl", p => p, StringComparer.OrdinalIgnoreCase);
            var order = parts.Select((p, i) => (Name: p.Name + ".stl", i)).ToDictionary(x => x.Name, x => x.i, StringComparer.OrdinalIgnoreCase);
            Slicer3mf.JoinAsParts(project, n => byName.TryGetValue(n, out var p) ? p.Group : n, n => byName.TryGetValue(n, out var p) ? p.Filament : 1,
                n => order.GetValueOrDefault(n, int.MaxValue), n => byName.TryGetValue(n, out var p) && p.Paints);
        }
        afterJoin?.Invoke(project);
        // Only the first plate is printed, so everything goes on it if it can.
        var leftOut = OnePlate.OnOtherPlates(project);
        if (leftOut.Count > 0 && OnePlate.Fit(project, machine)) leftOut.Clear();
        else if (OnePlate.Spread(project, machine)) leftOut = OnePlate.OnOtherPlates(project);
        // Joining the parts can put a tab where the slicer had laid the stand: lay those out again, or set the stand aside.
        if (OnePlate.Touching(project, machine) is [var smallest, ..] && !OnePlate.Fit(project, machine, firstPlateOnly: leftOut.Count > 0)
            && OnePlate.SetAside(project, machine, smallest))
        {
            OnePlate.Fit(project, machine, firstPlateOnly: true);
            leftOut = OnePlate.OnOtherPlates(project);
        }
        if (leftOut.Count > 0) Log.Info($"Generated {title}: not on the first plate: {string.Join(", ", leftOut)}");

        // 2. Slice it. A prime tower the slicer left on the model is moved, as when converting.
        status?.Report($"Slicing {title} with {SlicerProfiles.SlicerName}…");
        var outDir = Path.Combine(work, "out");
        Directory.CreateDirectory(outDir);
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                // What is on other plates isn't printed from here, so it isn't sliced here either.
                await RunAsync("slicing", work, ct, "--slice", leftOut.Count > 0 ? "1" : "0", "--load-settings", files[0], "--outputdir", outDir, project);
                break;
            }
            catch (InvalidOperationException) when (attempt <= 3 && ProjectConverter.TowerConflictPlate(work) is int plate
                                                    && (ProjectConverter.MovePrimeTower(project, plate, machine, attempt)
                                                        || (plate == 1 && OnePlate.Fit(project, machine, attempt, firstPlateOnly: leftOut.Count > 0))))
            {
                status?.Report("Moving the prime tower off the model and slicing again…");
            }
        }
        var sliced = Directory.EnumerateFiles(outDir, "*.gcode").OrderBy(f => f.Length).ThenBy(f => f, StringComparer.OrdinalIgnoreCase).FirstOrDefault()
                     ?? throw new InvalidOperationException($"{SlicerProfiles.SlicerName} sliced nothing. Its log is in {work}.");

        // 3. The picture for the printer's screen (drawn here: the slicer's was made before the parts were joined), and the toolheads chosen.
        var picture = screen ?? Preview(parts, colors);
        if (picture.Length > 0) ProjectConverter.AddThumbnails(sliced, picture, ProjectConverter.ThumbnailSizes(machine));
        else
            using (var zip = ZipFile.OpenRead(project))
                if (ProjectConverter.ReadBytes(zip, "Metadata/plate_1.png") is { } png)
                    ProjectConverter.AddThumbnails(sliced, png, ProjectConverter.ThumbnailSizes(machine));
        var final = Path.Combine(work, safe + ".gcode");
        var moves = heads.Select((h, i) => (i, h)).ToDictionary(x => x.i, x => x.h);
        if (GcodeRemap.Permutation(moves, Math.Max(4, headCount)) is { } perm)
            await Task.Run(() => GcodeRemap.Apply(sliced, final, perm), ct);
        else File.Copy(sliced, final, true);

        var (minutes, grams) = Estimates(final);
        Log.Info($"Generated {title}: {parts.Count} part(s), {filaments.Count} filament(s), {minutes:0} min, {grams:0.#} g");
        return new GeneratedPrint(title, final, project, minutes, grams) { LeftOut = leftOut };
    }

    /// <summary>The slicer's command line now and then crashes on a run that works the next time: one more try before giving up.</summary>
    static async Task RunAsync(string step, string work, CancellationToken ct, params string[] args)
    {
        try { await ProjectConverter.RunSlicerAsync(step, work, ct, args); }
        catch (InvalidOperationException e) when (e.Message.Contains("crashed"))
        {
            Log.Warn($"Generators: {SlicerProfiles.SlicerName} crashed while {step}; trying once more");
            await ProjectConverter.RunSlicerAsync(step, work, ct, args);
        }
    }

    /// <summary>The last preview drawn: its parts, laid out, and the picture, so a window showing that picture can turn the model.</summary>
    public sealed record PreviewScene(IReadOnlyList<(Mesh Mesh, System.Windows.Media.Color Color, double OffsetX)> Parts, byte[] Png);

    static volatile PreviewScene? _last;
    public static PreviewScene? Last { get => _last; private set => _last = value; }

    /// <summary>A picture of the parts in their filaments' colors; separate objects (box, lid) side by side.</summary>
    public static byte[] Preview(IReadOnlyList<GeneratedPart> parts, IReadOnlyList<System.Windows.Media.Color>? colors)
    {
        try
        {
            var list = new List<(Mesh, System.Windows.Media.Color, double)>();
            double x = 0;
            foreach (var group in parts.GroupBy(p => p.Group))
            {
                var minX = group.SelectMany(p => p.Mesh.Faces).SelectMany(t => t).Select(v => (double)v.X).DefaultIfEmpty(0).Min();
                var maxX = group.SelectMany(p => p.Mesh.Faces).SelectMany(t => t).Select(v => (double)v.X).DefaultIfEmpty(0).Max();
                foreach (var p in group)
                {
                    var c = colors != null && p.Filament - 1 < colors.Count ? colors[p.Filament - 1]
                          : p.Filament == 1 ? System.Windows.Media.Color.FromRgb(0xE0, 0x6C, 0x48) : System.Windows.Media.Color.FromRgb(0xF2, 0xF2, 0xF2);
                    list.Add((p.Mesh, c, x - minX));
                }
                x += maxX - minX + 10;
            }
            return PreviewOf(list);
        }
        catch (Exception e)
        {
            Log.Warn("Generators: couldn't draw the preview", e);
            return Array.Empty<byte>();
        }
    }

    /// <summary>A picture of meshes already laid out and coloured (and kept as <see cref="Last"/>, so it can be turned).</summary>
    public static byte[] PreviewOf(IReadOnlyList<(Mesh Mesh, System.Windows.Media.Color Color, double OffsetX)> list)
    {
        try
        {
            var png = ModelPreview.Render(list);
            Last = new(list, png);
            return png;
        }
        catch (Exception e)
        {
            Log.Warn("Generators: couldn't draw the preview", e);
            return Array.Empty<byte>();
        }
    }

    internal static (double Minutes, double Grams) Estimates(string gcode)
    {
        double minutes = 0, grams = 0;
        foreach (var l in File.ReadLines(gcode))
        {
            if (l.StartsWith("; total filament used [g] = ")) double.TryParse(l[(l.IndexOf('=') + 1)..].Trim(), NumberStyles.Float, Inv, out grams);
            else if (l.StartsWith("; estimated printing time (normal mode) = ") && minutes == 0)
                foreach (Match m in Regex.Matches(l, @"(\d+)([dhms])"))
                    minutes += int.Parse(m.Groups[1].Value, Inv) * m.Groups[2].Value switch { "d" => 1440, "h" => 60, "m" => 1, _ => 1 / 60.0 };
        }
        return (Math.Round(minutes), grams);
    }

    static void Cleanup()
    {
        try
        {
            foreach (var d in Directory.EnumerateDirectories(Root))
                if (Directory.GetLastWriteTimeUtc(d) < DateTime.UtcNow.AddDays(-7))
                    try { Directory.Delete(d, true); } catch { }
        }
        catch { }
    }

    internal static void Set(JsonObject o, string key, string value) =>
        o[key] = o[key] is JsonArray a && a.Count > 0 ? new JsonArray(a.Select(_ => (JsonNode?)JsonValue.Create(value)).ToArray()) : JsonValue.Create(value);

    // ---- the models -----------------------------------------------------------------------------

    /// <summary>A name plate: rounded plate, the text raised on it, an optional raised border, in one or two colors.</summary>
    public static List<GeneratedPart> NamePlate(string line1, string line2, string font, double capHeight, bool border, bool twoColors)
    {
        const double margin = 6, thick = 3, raise = 1.2;
        // Two colors: the letters sit exactly on the plate (separate parts mustn't overlap); one color: sunk in a little.
        var z0 = twoColors ? thick : thick - 0.2;
        var (w1, h1) = TextMesh.Measure(line1, capHeight, font);
        var (w2, h2) = line2.Trim().Length > 0 ? TextMesh.Measure(line2, capHeight * 0.6, font) : (0, 0);
        var textW = Math.Max(w1, w2);
        var textH = h1 + (h2 > 0 ? h2 + capHeight * 0.35 : 0);
        double W = textW + 2 * margin + (border ? 4 : 0), H = textH + 2 * margin + (border ? 4 : 0);
        var plate = new Mesh().Prism(Mesh.RoundedRect(0, 0, W, H, 4), 0, thick);
        var text = new Mesh();
        var top = H - margin - (border ? 2 : 0);
        text.AddText(line1, (W - w1) / 2, top - h1, z0, thick + raise, capHeight, font);
        if (h2 > 0) text.AddText(line2, (W - w2) / 2, top - h1 - capHeight * 0.35 - h2, z0, thick + raise, capHeight * 0.6, font);
        if (border)
        {
            // A raised frame 1.6 mm wide, 2 mm in from the edge.
            double b = 2, bw = 1.6;
            text.Box(b, b, z0, W - b, b + bw, thick + raise).Box(b, H - b - bw, z0, W - b, H - b, thick + raise)
                .Box(b, b, z0, b + bw, H - b, thick + raise).Box(W - b - bw, b, z0, W - b, H - b, thick + raise);
        }
        return twoColors
            ? new() { new("plate", plate, 1), new("lettering", text, 2) }
            : new() { new("plate", plate.Merge(text), 1) };
    }

    /// <summary>The hinge: knuckles 7 mm across around a hole for a 1.75 mm filament pin, 0.4 mm apart along the hinge.</summary>
    public const double HingeOuter = 3.5, HingeHole = 1.1, HingeGap = 0.4;

    /// <summary>
    /// A box and its lid, side by side: inside size given, 2 mm walls and floor. The lid either has a lip that drops
    /// inside the walls, or (<paramref name="hinged"/>) a hinge along the back: knuckles on the box and the lid take
    /// turns, and a piece of 1.75 mm filament pushed through them is the pin. <paramref name="latch"/> adds a tongue on
    /// the hinged lid that snaps under a ridge on the front. <paramref name="across"/> and <paramref name="back"/> are the
    /// compartments inside. A lid that slides is <see cref="SlidingBox"/>.
    /// </summary>
    public static List<GeneratedPart> Box(double w, double d, double h, string label, string font, bool twoColors, bool hinged = false,
                                          bool latch = false, int across = 1, int back = 1)
    {
        const double wall = 2, floor = 2, fit = 0.25, lidTop = 2.4, lip = 5;
        double W = w + 2 * wall, D = d + 2 * wall, top = floor + h;
        // Box: floor plus four walls (boxes overlap at the corners; the slicer joins them).
        var box = new Mesh().Box(0, 0, 0, W, D, floor)
            .Box(0, 0, 0, W, wall, top).Box(0, D - wall, 0, W, D, top)
            .Box(0, 0, 0, wall, D, top).Box(W - wall, 0, 0, W, D, top);
        // A lid with a lip needs the dividers to stop under it.
        BoxDividers(box, wall, wall, w, d, across, back, floor, hinged ? top - 0.4 : top - lip - 0.4);
        latch &= hinged;
        if (latch && h < LatchLeast) throw new InvalidOperationException($"A latch needs a box at least {LatchLeast:0} mm deep inside. Make it higher, or untick the latch.");
        Mesh lid;
        if (!hinged)
        {
            // Made upside down (top on the plate): a plate, and a lip that drops inside the box walls.
            double lx0 = wall + fit, ly0 = wall + fit, lx1 = W - wall - fit, ly1 = D - wall - fit;
            lid = new Mesh().Box(0, 0, 0, W, D, lidTop)
                .Box(lx0, ly0, 0, lx1, ly0 + 1.6, lidTop + lip).Box(lx0, ly1 - 1.6, 0, lx1, ly1, lidTop + lip)
                .Box(lx0, ly0, 0, lx0 + 1.6, ly1, lidTop + lip).Box(lx1 - 1.6, ly0, 0, lx1, ly1, lidTop + lip);
        }
        else
        {
            // Drawn closed, in the box's own coordinates. The hinge runs along X just behind the back wall, a little
            // under the rim. Box knuckles stand on ribs down the back wall; lid knuckles hang from the lid, so the lid
            // can be printed top-down with its knuckles pointing up. Lid parts stay in front of (or over) the hinge
            // line, so it swings up and back freely.
            const double r = HingeOuter, hole = HingeHole, gap = HingeGap;
            double yc = D + 0.3 + r, zc = top - r - 0.5;
            var closed = new Mesh().Box(0, 0, top, W, yc + r * 0.5, top + lidTop);
            var tab = Math.Min(10, W / 2 - 3);
            if (!latch) closed.Box(W / 2 - tab, -4, top, W / 2 + tab, 0.5, top + lidTop);   // a tab to lift it by
            else
            {
                // A tongue down the front, 0.9 mm clear of it, thin and long enough to bend; the hook at its end goes
                // 0.5 mm behind the ridge. Slopes on both, so it snaps shut, pulls open, and prints without supports.
                closed.Box(W / 2 - tab, -2.3, top - 11.5, W / 2 + tab, -0.9, top + lidTop)
                      .Box(W / 2 - tab, -2.3, top, W / 2 + tab, 0.5, top + lidTop)
                      .AlongX(W / 2 - tab, W / 2 + tab, (-1, top - 11.5), (-0.8, top - 11.5), (-0.2, top - 10.6), (-0.2, top - 10.2), (-0.9, top - 9.5), (-1, top - 9.5))
                      .AlongX(W / 2 - tab, W / 2 + tab, (-4.3, top - 13), (-0.9, top - 13), (-0.9, top - 11.3), (-2.3, top - 11.3));   // a lip for a fingernail
                box.AlongX(W / 2 - tab - 1, W / 2 + tab + 1, (0.2, top - 9.9), (0, top - 9.9), (-0.7, top - 9.2), (-0.7, top - 8.8), (0, top - 7.6), (0.2, top - 7.6));
            }
            var n = W >= 80 ? 7 : 5;
            const double margin = 3;
            var seg = (W - 2 * margin - (n - 1) * gap) / n;
            for (var k = 0; k < n; k++)
            {
                double x0 = margin + k * (seg + gap), x1 = x0 + seg;
                if (k % 2 == 0)
                    box.Tube(x0, x1, yc, zc, r, hole).Box(x0, D - 1, 0, x1, yc + r * 0.5, zc - hole - 0.3);
                else
                    closed.Tube(x0, x1, yc, zc, r, hole).Box(x0, D + 0.3, zc + hole + 0.3, x1, yc + r * 0.5, top + 0.2);
            }
            // Turned over (180° about the hinge's direction) to print top-down; the slicer places it.
            lid = closed.Rotated180X(top + lidTop);
        }
        var parts = new List<GeneratedPart> { new("box", box, 1, "box") };
        if (label.Trim().Length > 0)
        {
            // Printed upside down, so the label is cut into the lid's top face, mirrored to read right way up: here it
            // simply stands on the box's front instead (always readable, no supports).
            // Under a latch there is less room.
            var room = latch ? h - 13 : h;
            var cap = Math.Min(10, room * (latch ? 0.7 : 0.4));
            var (lw, _) = TextMesh.Measure(label, cap, font);
            if (lw > W - 6) cap *= (W - 6) / lw;
            var (tw, _) = TextMesh.Measure(label, cap, font);
            var text = new Mesh();
            text.AddTextFront(label, (W - tw) / 2, floor + (room - cap) / 2, cap, font);
            if (twoColors) parts.Add(new("label", text, 2, "box")); else parts[0] = new("box", box.Merge(text), 1, "box");
        }
        parts.Add(new("lid", lid, 1, "lid"));
        return parts;
    }

    /// <summary>The least height inside for a lid with a latch.</summary>
    public const double LatchLeast = 18;

    static void BoxDividers(Mesh box, double x, double y, double w, double d, int across, int back, double z0, double z1)
    {
        const double thick = 1.2;
        if (across < 1 || back < 1 || (w - (across - 1) * thick) / across < 8 || (d - (back - 1) * thick) / back < 8)
            throw new InvalidOperationException("Those compartments are under 8 mm wide; use fewer.");
        // Into the walls and the floor a little, so it is all one piece.
        for (var i = 1; i < across; i++) { var at = x + w * i / across; box.Box(at - thick / 2, y - 0.2, z0 - 0.2, at + thick / 2, y + d + 0.2, z1); }
        for (var i = 1; i < back; i++) { var at = y + d * i / back; box.Box(x - 0.2, at - thick / 2, z0 - 0.2, x + w + 0.2, at + thick / 2, z1); }
    }

    /// <summary>
    /// A box whose lid slides in from the front, held down by the sloped sides of its groove. Nothing needs supports:
    /// the slopes are 45°. The lid prints beside it, wide side down.
    /// </summary>
    public static List<GeneratedPart> SlidingBox(double w, double d, double h, string label, string font, bool twoColors, int across = 1, int back = 1)
    {
        // The groove is 1.8 mm into 3.4 mm walls; the lid is 0.25 mm smaller all round.
        const double wall = 3.4, floor = 2, into = 1.8, high = 2.6, play = 0.25;
        double W = w + 2 * wall, D = d + 2 * wall, sill = floor + h, top = sill + high;
        var box = new Mesh().Box(0, 0, 0, W, D, floor).Box(0, 0, 0, W, wall, sill).Box(0, D - wall, 0, W, D, top);
        // Left side: up the outside, over the top, down the groove's slope, and out again to the inside. In (z, x), along y.
        List<(double Z, double X)> side = [(0, 0), (top, 0), (top, wall + 0.2), (sill + 0.6, wall - into), (sill, wall - into), (sill, wall), (0, wall)];
        Mesh Side(bool right)
        {
            var flat = new Mesh().Upright(side.Select(p => (p.Z, right ? W - p.X : p.X)).ToList(), [], 0, D);
            return flat.Turned((z, x, y) => (x, y, z));
        }
        box.Merge(Side(false)).Merge(Side(true));
        BoxDividers(box, wall, wall, w, d, across, back, floor, sill - 0.3);

        // The lid: as long as from the front to the back wall, wide side down, with ridges for a thumb.
        double L = D - wall - play, x0 = wall - into + play, x1 = wall + 0.2 + play * 1.4;
        List<(double Z, double X)> section = [(0, x0), (0, W - x0), (0.6 - play, W - x0), (high - play, W - x1), (high - play, x1), (0.6 - play, x0)];
        var lid = new Mesh().Upright(section, [], 0, L).Turned((z, x, y) => (x, y, z));
        var grip = Math.Min(14, (W - 2 * x1) / 2 - 3);
        for (var i = 0; i < 3; i++) lid.AlongX(W / 2 - grip, W / 2 + grip, (5 + i * 3, high - play - 0.2), (6.6 + i * 3, high - play - 0.2), (6.6 + i * 3, high - play + 0.2), (5.8 + i * 3, high - play + 1), (5 + i * 3, high - play + 0.2));
        var parts = new List<GeneratedPart> { new("box", box, 1, "box") };
        if (label.Trim().Length > 0)
        {
            var cap = Math.Min(10, h * 0.4);
            var (lw, _) = TextMesh.Measure(label, cap, font);
            if (lw > W - 6) cap *= (W - 6) / lw;
            var (tw, _) = TextMesh.Measure(label, cap, font);
            var text = new Mesh();
            text.AddTextFront(label, (W - tw) / 2, floor + (h - cap) / 2, cap, font);
            if (twoColors) parts.Add(new("label", text, 2, "box")); else parts[0] = new("box", box.Merge(text), 1, "box");
        }
        parts.Add(new("lid", lid, 1, "lid"));
        return parts;
    }

    /// <summary>
    /// A filament swatch: an 80 × 40 card with the filament's name and settings raised on top, and a strip of steps
    /// (0.4 to 2 mm) along the bottom that shows how see-through it is. Printed with ironing on, at this filament's
    /// own ironing flow when it has been calibrated.
    /// </summary>
    public static (List<GeneratedPart> Parts, List<string> Lines) Swatch(string preset)
    {
        var flat = SlicerProfiles.Flatten("filament", preset);
        string V(string k)
        {
            var n = flat[k];
            var s = n is JsonArray a ? a.FirstOrDefault()?.ToString() ?? "" : n?.ToString() ?? "";
            return s == "nil" ? "" : s;
        }
        var lines = new List<string> { SlicerProfiles.Pretty(preset) };
        var l2 = new List<string>();
        if (V("nozzle_temperature") is { Length: > 0 } t) l2.Add($"{t}°C");
        if (V("hot_plate_temp") is { Length: > 0 } b) l2.Add($"bed {b}°");
        if (V("filament_flow_ratio") is { Length: > 0 } f) l2.Add($"flow {f}");
        lines.Add(string.Join("  ", l2));
        var l3 = new List<string>();
        if (V("enable_pressure_advance") == "1" && V("pressure_advance") is { Length: > 0 } pa) l3.Add($"PA {pa}");
        if (V("filament_retraction_length") is { Length: > 0 } r) l3.Add($"retract {r}");
        if (V("filament_ironing_flow") is { Length: > 0 } ir) l3.Add($"iron {ir}");
        if (V("filament_max_volumetric_speed") is { Length: > 0 } mv) l3.Add($"max {mv}");
        if (l3.Count > 0) lines.Add(string.Join("  ", l3));

        const double W = 80, H = 40, thick = 2.0, raise = 0.6, font = 5.0, small = 3.0;
        var card = new Mesh().Prism(Mesh.RoundedRect(0, 10, W, H, 3), 0, thick);
        // Five steps, 0.4 → 2.0 mm, under the card.
        for (var i = 0; i < 5; i++) card.Box(i * 16, 0.5, 0, (i + 1) * 16, 10.2, 0.4 * (i + 1));
        var text = new Mesh();
        var y = H - 4.5 - font;
        var sizes = new[] { font, small, small };
        for (var i = 0; i < lines.Count; i++)
        {
            var cap = sizes[i];
            var (w, _) = TextMesh.Measure(lines[i], cap);
            if (w > W - 8) { cap *= (W - 8) / w; (w, _) = TextMesh.Measure(lines[i], cap); }
            if (w > 0) text.AddText(lines[i], 4, y, thick - 0.2, thick + raise, cap);
            y -= (i == 0 ? font : small) + 3.2;
        }
        return (new() { new("swatch", card.Merge(text), 1) }, lines);
    }

    /// <summary>
    /// Process changes for a lithophane: solid all through, no solid skins (the picture is the thickness), and a brim
    /// so the tall panel holds on to the bed.
    /// </summary>
    public static void LithophaneProcess(JsonObject p)
    {
        Set(p, "brim_type", "outer_only");
        Set(p, "brim_width", "8");
        Set(p, "sparse_infill_density", "100%");
        Set(p, "top_shell_layers", "0");
        Set(p, "bottom_shell_layers", "0");
        Set(p, "ironing_type", "no ironing");
    }

    /// <summary>
    /// Process changes for a model made from a picture, or a sculpt: tree supports, so the parts that face down print
    /// on something, and a brim for a figure standing on small feet. Two changes make the supports come off a figure
    /// without damage (an AI fox lost its tail when they came off): the gap to the model is a whole number of layers,
    /// at least 0.2 mm, and 0.8 mm at the side, so a branch never hugs a thin leg or tail. The angle is 35°, so slopes
    /// up to 35° print bare: the preset's own 25° would support nearly everything.
    /// </summary>
    public static void ModelProcess(JsonObject p)
    {
        Set(p, "enable_support", "1");
        Set(p, "support_type", "tree(auto)");
        Set(p, "support_threshold_angle", "35");
        Set(p, "support_on_build_plate_only", "0");
        // Whole layers, so the support starts on the layer above the model's: 0.12 mm layers give 0.24, 0.2 gives 0.2.
        var layer = 0.2;
        if (double.TryParse(p["layer_height"]?.ToString(), NumberStyles.Float, Inv, out var read) && read > 0) layer = read;
        var gap = (Math.Ceiling(0.2 / layer - 1e-6) * layer).ToString("0.###", Inv);
        Set(p, "support_top_z_distance", gap);
        Set(p, "support_bottom_z_distance", gap);
        Set(p, "support_object_xy_distance", "0.8");
        Set(p, "brim_type", "outer_only");
        Set(p, "brim_width", "5");
    }

    /// <summary>Process changes for a swatch: ironed top, solid, no brim.</summary>
    public static void SwatchProcess(JsonObject p)
    {
        Set(p, "ironing_type", "top");
        Set(p, "top_shell_layers", "4");
        Set(p, "sparse_infill_density", "100%");
        Set(p, "brim_type", "no_brim");
    }
}
