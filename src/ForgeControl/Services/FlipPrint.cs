using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ForgeControl.Services;

/// <summary>The two plates and the numbers the stitch needs for a flip print ("print it upright, then flip it").</summary>
public sealed record FlipPlan(Mesh Plate1, Mesh Plate2Body, Mesh Plate2Words,
                              double FlippedTop, double Plate1Top, double Plate2Top,
                              double StopsCenterX, double StopsCenterY);

/// <summary>What the stitcher needs to know about the two slices.</summary>
public sealed record StitchOptions(double Plate1Top, double Plate2Top, double FlippedTop,
                                   string EndGcodeFirstLine, double ShiftX, double ShiftY);

/// <summary>The stitched gcode lines, and what was done to them.</summary>
public sealed record StitchResult(List<string> Lines, double Lift, double ShiftX, double ShiftY,
                                  double PauseMinutes, double TotalMinutes, int TotalLayers);

/// <summary>
/// Print a model upright, pause, turn it onto its back between two printed L stops, and print the words on top:
/// pure geometry for the flip and the stops, plus a stitcher that joins the two slices' text with a pause.
/// </summary>
public static class FlipPrint
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    public const double StopHeight = 4.5, Play = 0.25, Wall = 3, Arm = 15;
    public const double RibWidth = 0.6, RibReach = 0.35, RibBottom = 0.6;
    public const double MinFootprint = 20, ModelGap = 10;
    static readonly double[] RibAt = { 4.0, 9.5 };

    // ---- geometry --------------------------------------------------------------------------------

    static (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) Bounds(Mesh m)
    {
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (var t in m.Faces)
            foreach (var v in t)
            {
                minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X);
                minY = Math.Min(minY, v.Y); maxY = Math.Max(maxY, v.Y);
                minZ = Math.Min(minZ, v.Z); maxZ = Math.Max(maxZ, v.Z);
            }
        return (minX, minY, minZ, maxX, maxY, maxZ);
    }

    /// <summary>The model turned so its front (−Y) faces up: (x, y, z) → (x, z, −y), then stood on z = 0.</summary>
    public static Mesh Flip(Mesh model)
    {
        if (model.Faces.Count == 0) throw new InvalidOperationException("The model has no triangles.");
        var turned = new Mesh();
        foreach (var t in model.Faces)
        {
            (double X, double Y, double Z) At((float X, float Y, float Z) v) => (v.X, v.Z, -v.Y);
            turned.Triangle(At(t[0]), At(t[1]), At(t[2]));
        }
        // (x, z, -y) puts the front (y = 0) at z = 0; lift it so the back is on the bed and the front is the top.
        var (_, _, minTurnedZ, _, _, _) = Bounds(turned);
        return Moved(turned, 0, 0, -minTurnedZ);
    }

    /// <summary>
    /// The stop boxes around a footprint (the flipped model's X/Y box): two L's at opposite corners, 4.5 mm tall,
    /// 0.25 mm play, 3 mm walls, 15 mm arms, two 0.6 mm ribs per arm reaching 0.35 mm into the gap from 0.6 mm up.
    /// The two bars of each L touch on a face and do not overlap. Refuses a footprint under 20 × 20 mm or bigger
    /// than the bed.
    /// </summary>
    public static List<(double X0, double Y0, double Z0, double X1, double Y1, double Z1)> StopBoxes(
        double minX, double minY, double maxX, double maxY, double bedWidth = 270, double bedDepth = 270)
    {
        var width = maxX - minX;
        var depth = maxY - minY;
        if (width < MinFootprint - 1e-9 || depth < MinFootprint - 1e-9)
            throw new InvalidOperationException(
                $"The model's footprint is {width.ToString("0.#", Inv)} × {depth.ToString("0.#", Inv)} mm; the flip needs at least 20 × 20 mm.");
        if (width > bedWidth + 1e-9 || depth > bedDepth + 1e-9)
            throw new InvalidOperationException(
                $"The model's footprint is {width.ToString("0.#", Inv)} × {depth.ToString("0.#", Inv)} mm; the bed takes {bedWidth.ToString("0", Inv)} × {bedDepth.ToString("0", Inv)} mm.");

        var boxes = new List<(double X0, double Y0, double Z0, double X1, double Y1, double Z1)>();
        void Box(double x0, double y0, double z0, double x1, double y1, double z1) => boxes.Add((x0, y0, z0, x1, y1, z1));

        // Corner at the small X/Y side: arms run along +X and +Y.
        var (ax, ay) = (minX - Play, minY - Play);
        // Horizontal arm and vertical arm touch on the face x = ax, y in [ay - Wall, ay].
        Box(ax, ay - Wall, 0, ax + Arm, ay, StopHeight);
        Box(ax - Wall, ay - Wall, 0, ax, ay + Arm, StopHeight);
        foreach (var p in RibAt)
        {
            // Two ribs on each arm's inner face, reaching into the gap (and a hair past the model's edge).
            Box(ax + p, ay, RibBottom, ax + p + RibWidth, ay + RibReach, StopHeight);
            Box(ax, ay + p, RibBottom, ax + RibReach, ay + p + RibWidth, StopHeight);
        }

        // Corner at the big X/Y side: arms run along −X and −Y.
        var (bx, by) = (maxX + Play, maxY + Play);
        // Horizontal arm and vertical arm touch on the face x = bx, y in [by, by + Wall].
        Box(bx - Arm, by, 0, bx, by + Wall, StopHeight);
        Box(bx, by - Arm, 0, bx + Wall, by + Wall, StopHeight);
        foreach (var p in RibAt)
        {
            Box(bx - p - RibWidth, by - RibReach, RibBottom, bx - p, by, StopHeight);
            Box(bx - RibReach, by - p - RibWidth, RibBottom, bx, by - p, StopHeight);
        }
        return boxes;
    }

    /// <summary>The stops as one mesh (boxes that only touch, never overlap).</summary>
    public static Mesh Stops(double minX, double minY, double maxX, double maxY, double bedWidth = 270, double bedDepth = 270)
    {
        var m = new Mesh();
        foreach (var b in StopBoxes(minX, minY, maxX, maxY, bedWidth, bedDepth)) m.Box(b.X0, b.Y0, b.Z0, b.X1, b.Y1, b.Z1);
        return m;
    }

    static Mesh Moved(Mesh m, double dx, double dy, double dz)
    {
        var moved = new Mesh();
        foreach (var t in m.Faces)
        {
            (double X, double Y, double Z) At((float X, float Y, float Z) v) => (v.X + dx, v.Y + dy, v.Z + dz);
            moved.Triangle(At(t[0]), At(t[1]), At(t[2]));
        }
        return moved;
    }

    /// <summary>
    /// The two plates for a flip print. Plate 1: the stops and the model upright, 10 mm behind them, as one mesh.
    /// Plate 2: the stops and the flipped model (filament 1) and the words on its top (filament 2, a separate mesh
    /// in the same coordinate frame). Refuses a small or too-big model.
    /// </summary>
    public static FlipPlan Plan(Mesh model, string text, string font, double capMm, double proud,
                                double bedWidth = 270, double bedDepth = 270, double bedHeight = 270)
    {
        if (model.Faces.Count == 0) throw new InvalidOperationException("The model has no triangles.");
        var mb = Bounds(model);
        var uprightTall = mb.MaxZ - mb.MinZ;
        if (uprightTall > bedHeight + 1e-9)
            throw new InvalidOperationException(
                $"The model is {uprightTall.ToString("0.#", Inv)} mm tall; the bed takes {bedHeight.ToString("0", Inv)} mm.");
        var flipped = Flip(model);
        var fb = Bounds(flipped);
        var flippedTall = fb.MaxZ - fb.MinZ;
        if (flippedTall > bedHeight + 1e-9)
            throw new InvalidOperationException(
                $"The model is {flippedTall.ToString("0.#", Inv)} mm tall after the flip; the bed takes {bedHeight.ToString("0", Inv)} mm.");
        var stopBoxes = StopBoxes(fb.MinX, fb.MinY, fb.MaxX, fb.MaxY, bedWidth, bedDepth);
        var stopMesh = new Mesh();
        foreach (var b in stopBoxes) stopMesh.Box(b.X0, b.Y0, b.Z0, b.X1, b.Y1, b.Z1);

        // Plate 1: the stops, and the upright model 10 mm behind them (+Y), as one mesh.
        var stopMinX = stopBoxes.Min(b => b.X0); var stopMaxX = stopBoxes.Max(b => b.X1);
        var stopMaxY = stopBoxes.Max(b => b.Y1);
        var upright = Moved(model, 0, stopMaxY + ModelGap - mb.MinY, 0);
        var plate1 = new Mesh().Merge(stopMesh).Merge(upright);

        // Words on the flipped model's top (its original front), centred, fitted the same way as words on a front.
        text = text.Trim();
        if (text.Length == 0) throw new InvalidOperationException("Type the words.");
        var (tw, th) = TextMesh.Measure(text, capMm, font);
        if (tw <= 0) throw new InvalidOperationException("Type the words.");
        var maxW = Math.Max(2, (fb.MaxX - fb.MinX) * 0.9);
        if (tw > maxW)
        {
            capMm *= maxW / tw;
            (tw, th) = TextMesh.Measure(text, capMm, font);
        }
        var x = (fb.MinX + fb.MaxX) / 2 - tw / 2;
        var y = (fb.MinY + fb.MaxY) / 2 - th / 2;
        var parts = TextOnModel.Place(flipped, text, font, capMm, front: false, x, y, proud, separate: true);
        var plate2Body = new Mesh().Merge(parts[0].Mesh).Merge(stopMesh);
        var words = parts[1].Mesh;
        var b1 = Bounds(plate1);
        var b2 = Bounds(plate2Body);
        var bw = Bounds(words);
        return new FlipPlan(plate1, plate2Body, words,
            FlippedTop: fb.MaxZ,
            Plate1Top: b1.MaxZ,
            Plate2Top: Math.Max(b2.MaxZ, bw.MaxZ),
            StopsCenterX: (stopMinX + stopMaxX) / 2,
            StopsCenterY: (stopBoxes.Min(b => b.Y0) + stopBoxes.Max(b => b.Y1)) / 2);
    }

    // ---- positions from the two projects and the first layer ------------------------------------

    /// <summary>The first build item's X/Y translation in a 3mf project.</summary>
    public static (double X, double Y) ItemTranslation(string project)
    {
        using var zip = ZipFile.OpenRead(project);
        var entry = zip.GetEntry("3D/3dmodel.model") ?? throw new InvalidDataException("The project has no 3D model.");
        using var s = entry.Open();
        var doc = XDocument.Load(s);
        var item = doc.Root?.Descendants().FirstOrDefault(e => e.Name.LocalName == "item")
                   ?? throw new InvalidDataException("The project has no build item.");
        var t = ((string?)item.Attribute("transform") ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (t.Length != 12) return (0, 0);
        return (double.Parse(t[9], NumberStyles.Float, Inv), double.Parse(t[10], NumberStyles.Float, Inv));
    }

    /// <summary>
    /// The X/Y shift that puts plate 2's stops on plate 1's: plate 1's object position minus plate 2's, using the
    /// stops' place in each mesh (the same in both here).
    /// </summary>
    public static (double X, double Y) ShiftFromProjects(string plate1Project, string plate2Project,
                                                         (double X, double Y) stopsInPlate1Mesh,
                                                         (double X, double Y) stopsInPlate2Mesh)
    {
        var t1 = ItemTranslation(plate1Project);
        var t2 = ItemTranslation(plate2Project);
        return ((t1.X + stopsInPlate1Mesh.X) - (t2.X + stopsInPlate2Mesh.X),
                (t1.Y + stopsInPlate1Mesh.Y) - (t2.Y + stopsInPlate2Mesh.Y));
    }

    /// <summary>The X/Y edges of the first layer's extrusion moves: min X, max X and min Y.</summary>
    public static (double MinX, double MaxX, double MinY)? FirstLayerEdges(IReadOnlyList<string> lines)
    {
        var inLayer = false;
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue;
        for (var i = 0; i < lines.Count; i++)
        {
            var l = lines[i];
            if (l.Trim() == ";LAYER_CHANGE")
            {
                if (inLayer) break;
                inLayer = true;
                continue;
            }
            if (!inLayer || l.Length == 0 || l[0] == ';') continue;
            if (MoveXY(l, out var x, out var y, out _))
            {
                minX = Math.Min(minX, x); maxX = Math.Max(maxX, x); minY = Math.Min(minY, y);
            }
        }
        return minX == double.MaxValue ? null : (minX, maxX, minY);
    }

    // ---- the stitch ------------------------------------------------------------------------------

    static bool MoveXY(string line, out double x, out double y, out bool extrusion)
    {
        x = y = 0; extrusion = false;
        var t = line.TrimStart();
        if (t.Length < 2 || t[0] != 'G' || t[1] is not ('0' or '1' or '2' or '3')) return false;
        var code = t[1..].Split(' ', ';')[0];
        if (code.Length > 0 && code.Any(c => !char.IsDigit(c) && c != '.')) return false;
        var hasX = false; var hasY = false;
        foreach (var part in Tokens(line))
        {
            if (part.Key == 'X' && double.TryParse(part.Value, NumberStyles.Float, Inv, out var vx)) { x = vx; hasX = true; }
            else if (part.Key == 'Y' && double.TryParse(part.Value, NumberStyles.Float, Inv, out var vy)) { y = vy; hasY = true; }
            else if (part.Key == 'E') extrusion = true;
        }
        return hasX || hasY;
    }

    /// <summary>A command line's word-address tokens (X12.5, E-.3 …), before any comment.</summary>
    static IEnumerable<(char Key, string Value)> Tokens(string line)
    {
        var end = line.IndexOf(';');
        var s = end >= 0 ? line[..end] : line;
        foreach (Match m in Regex.Matches(s, @"([A-Za-z])([-+]?(?:\d+\.?\d*|\.\d+))"))
            yield return (char.ToUpperInvariant(m.Groups[1].Value[0]), m.Groups[2].Value);
    }

    static bool IsCommand(string line) => line.Length > 0 && line[0] != ';' && line.Trim().Length > 0;

    static double? ParseZ(string line)
    {
        foreach (var (key, value) in Tokens(line))
            if (key == 'Z' && double.TryParse(value, NumberStyles.Float, Inv, out var z)) return z;
        return null;
    }

    static bool IsMotion(string line)
    {
        var t = line.TrimStart();
        if (t.Length < 2 || t[0] != 'G') return false;
        return (t[1] is '0' or '1' or '2' or '3') && (t.Length == 2 || t[2] == ' ' || t[2] == ';');
    }

    static bool IsMToken(string line, string token, bool prefix = false)
    {
        if (!IsCommand(line)) return false;
        var t = line.TrimStart();
        if (prefix) return t.StartsWith(token, StringComparison.OrdinalIgnoreCase);
        return Regex.IsMatch(t, $@"^(?:{Regex.Escape(token)})(?:\s|;|$)");
    }

    static double ParseSeconds(IReadOnlyList<string> lines)
    {
        const string key = "; estimated printing time (normal mode) = ";
        double seconds = 0;
        foreach (var l in lines)
            if (l.StartsWith(key, StringComparison.Ordinal))
            {
                seconds = 0;
                foreach (Match m in Regex.Matches(l[key.Length..], @"(\d+)([dhms])"))
                    seconds += int.Parse(m.Groups[1].Value, Inv) * m.Groups[2].Value switch
                    {
                        "d" => 86400,
                        "h" => 3600,
                        "m" => 60,
                        _ => 1,
                    };
            }
        return seconds;
    }

    static string TimeText(double seconds)
    {
        var total = (int)Math.Round(Math.Max(0, seconds));
        var h = total / 3600; var m = total % 3600 / 60; var s = total % 60;
        return h > 0 ? $"{h}h {m}m {s}s" : $"{m}m {s}s";
    }

    static string F(double v) => v.ToString("0.###", Inv);

    static int? M73P(string line)
    {
        var m = Regex.Match(line.TrimStart(), @"^M73\s+P(\d+)");
        return m.Success ? int.Parse(m.Groups[1].Value, Inv) : null;
    }

    /// <summary>
    /// Joins two slices' text lines: plate 1 up to its machine end gcode, a lift and a pause (notice before
    /// <c>M600</c>), then plate 2 from the first layer above the flipped model's top to its end gcode, shifted
    /// onto plate 1's stops, with EXCLUDE_OBJECT lines dropped, layer numbers carried on, M73 progress for the
    /// whole job and the footer time updated. Throws a plain sentence when the two slices don't line up or when
    /// plate 2 has a homing, probing, start or purge command, or a move below the flipped model's top.
    /// </summary>
    public static StitchResult Stitch(IReadOnlyList<string> plate1, IReadOnlyList<string> plate2, StitchOptions options)
    {
        // Check the shift against the first layer's edges before anything else.
        var e1 = FirstLayerEdges(plate1) ?? throw new InvalidOperationException("The first slice has no first layer to check the stops against.");
        var e2 = FirstLayerEdges(plate2) ?? throw new InvalidOperationException("The second slice has no first layer to check the stops against.");
        var dx = e1.MinX - e2.MinX;
        var dy = e1.MinY - e2.MinY;
        var offX = Math.Max(Math.Abs((e2.MinX + options.ShiftX) - e1.MinX), Math.Abs((e2.MaxX + options.ShiftX) - e1.MaxX));
        var offY = Math.Abs((e2.MinY + options.ShiftY) - e1.MinY);
        if (offX > 0.05 || offY > 0.05 || Math.Abs(dx - options.ShiftX) > 0.05 || Math.Abs(dy - options.ShiftY) > 0.05)
            throw new InvalidOperationException(
                $"The two slices don't line up: their stops are {Math.Max(offX, offY).ToString("0.##", Inv)} mm apart. Nothing was prepared to print.");

        var plate1Lines = plate1;
        var plate2Lines = plate2;

        // Plate 1: up to the last ;TYPE:Custom before the machine end gcode (found by the preset's first line).
        var endFirst = options.EndGcodeFirstLine.Trim();
        if (endFirst.Length == 0) throw new InvalidOperationException("The machine preset has no end gcode.");
        var endIdx = -1;
        for (var i = plate1Lines.Count - 1; i >= 0; i--)
            if (plate1Lines[i].Trim() == endFirst) { endIdx = i; break; }
        if (endIdx < 0)
            throw new InvalidOperationException("The first slice doesn't have the printer's end gcode, so there's nowhere to pause. Nothing was prepared.");
        var cut1 = -1;
        for (var i = endIdx - 1; i >= 0; i--)
            if (plate1Lines[i].Trim() == ";TYPE:Custom") { cut1 = i; break; }
        if (cut1 < 0)
            throw new InvalidOperationException("The first slice has no ;TYPE:Custom before its end gcode, so there's nowhere to pause. Nothing was prepared.");
        var execEnd1 = -1;
        for (var i = endIdx; i < plate1Lines.Count; i++)
            if (plate1Lines[i].StartsWith("; EXECUTABLE_BLOCK_END", StringComparison.Ordinal)) { execEnd1 = i; break; }
        if (execEnd1 < 0)
            throw new InvalidOperationException("The first slice has no settings block to keep. Nothing was prepared.");

        // Plate 2: from the first ;LAYER_CHANGE whose ;Z: is above the flipped model's top + 0.01.
        var cut2 = -1;
        for (var i = 0; i < plate2Lines.Count; i++)
        {
            if (plate2Lines[i].Trim() != ";LAYER_CHANGE") continue;
            var z = (double?)null;
            for (var j = i + 1; j < plate2Lines.Count && j < i + 5; j++)
            {
                var l = plate2Lines[j].Trim();
                if (l.StartsWith(";Z:", StringComparison.Ordinal) &&
                    double.TryParse(l[3..], NumberStyles.Float, Inv, out var zz)) { z = zz; break; }
                if (l == ";LAYER_CHANGE") break;
            }
            if (z is { } value && value > options.FlippedTop + 0.01) { cut2 = i; break; }
        }
        if (cut2 < 0)
            throw new InvalidOperationException("The second slice has no layers above the flipped model's top. Nothing was prepared.");
        int execEnd2 = -1;
        for (var i = cut2; i < plate2Lines.Count; i++)
            if (plate2Lines[i].StartsWith("; EXECUTABLE_BLOCK_END", StringComparison.Ordinal) ||
                plate2Lines[i].StartsWith("; CONFIG_BLOCK_START", StringComparison.Ordinal)) { execEnd2 = i; break; }
        if (execEnd2 < 0) execEnd2 = plate2Lines.Count;

        // Refusals in plate 2's kept part; absolute mode and the cut layer's Z.
        var absolute = true;
        for (var i = 0; i < cut2; i++)
        {
            var l = plate2Lines[i];
            if (!IsCommand(l)) continue;
            var t = l.TrimStart();
            if (t.StartsWith("G90", StringComparison.Ordinal)) absolute = true;
            else if (t.StartsWith("G91", StringComparison.Ordinal)) absolute = false;
        }
        double currentZ = options.FlippedTop;
        for (var i = cut2 + 1; i < plate2Lines.Count && i < cut2 + 6; i++)
            if (plate2Lines[i].Trim() is var l && l.StartsWith(";Z:", StringComparison.Ordinal) &&
                double.TryParse(l[3..], NumberStyles.Float, Inv, out var cutZ2)) { currentZ = cutZ2; break; }
        for (var i = cut2; i < execEnd2; i++)
        {
            var l = plate2Lines[i];
            if (l.StartsWith("EXCLUDE_OBJECT", StringComparison.Ordinal)) continue;
            if (!IsCommand(l)) continue;
            var t = l.TrimStart();
            if (Regex.IsMatch(t, @"^(?:\S*\s+)*G28(?:\s|;|$)", RegexOptions.IgnoreCase) ||
                Regex.IsMatch(t, @"^(?:\S*\s+)*G29(?:\s|;|$)", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("The second slice homes the printer after the flip, which would hit the model. Nothing was prepared.");
            if (t.Contains("BED_MESH", StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("The second slice probes the bed after the flip, which would hit the model. Nothing was prepared.");
            if (Regex.IsMatch(t, @"(?:^|\s)PRINT_START(?:\s|;|$)", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("The second slice runs the printer's start gcode after the flip, which would hit the model. Nothing was prepared.");
            if (Regex.IsMatch(t, @"(?:^|\s)(?:[A-Z0-9_]*PURGE[A-Z0-9_]*|PRIME_LINE)(?:\s|;|$)", RegexOptions.IgnoreCase))
                throw new InvalidOperationException("The second slice lays a purge line after the flip, which would land on the model. Nothing was prepared.");
            if (t.StartsWith("G90", StringComparison.Ordinal)) { absolute = true; continue; }
            if (t.StartsWith("G91", StringComparison.Ordinal)) { absolute = false; continue; }
            if (!IsMotion(l)) continue;
            if (ParseZ(l) is { } mz)
            {
                var ended = absolute ? mz : currentZ + mz;
                if (ended < options.FlippedTop - 0.001)
                    throw new InvalidOperationException(
                        $"The second slice moves down to Z {F(ended)} mm, below the top of the flipped model ({F(options.FlippedTop)} mm). Nothing was prepared.");
                currentZ = ended;
            }
            if (absolute && currentZ < options.FlippedTop - 0.001 && Tokens(l).Any(x => x.Key is 'X' or 'Y'))
                throw new InvalidOperationException(
                    $"The second slice moves below the top of the flipped model (Z {F(currentZ)} mm). Nothing was prepared.");
        }

        // Times, progress and layer numbers.
        var t1 = ParseSeconds(plate1Lines);
        var t2 = ParseSeconds(plate2Lines);
        var pCut = 0;
        for (var i = 0; i < cut2; i++)
            if (M73P(plate2Lines[i]) is { } pp) pCut = pp;
        var keptFraction = Math.Clamp((100.0 - pCut) / 100.0, 0.0, 1.0);
        var t2Kept = t2 * keptFraction;
        var printed = t1 + t2Kept;
        var total = printed + 120;   // the reheat and purge after the pause
        if (printed <= 0) printed = 1;

        int? total1 = null, total2 = null, firstKept = null;
        foreach (var l in plate1Lines)
            if (Regex.Match(l, @"SET_PRINT_STATS_INFO\s+TOTAL_LAYER=(\d+)") is { Success: true } m1 && total1 == null)
                total1 = int.Parse(m1.Groups[1].Value, Inv);
        foreach (var l in plate2Lines)
            if (Regex.Match(l, @"SET_PRINT_STATS_INFO\s+TOTAL_LAYER=(\d+)") is { Success: true } m2 && total2 == null)
                total2 = int.Parse(m2.Groups[1].Value, Inv);
        for (var i = cut2; i < execEnd2 && firstKept == null; i++)
            if (Regex.Match(plate2Lines[i], @"SET_PRINT_STATS_INFO\s+TOTAL_LAYER=\d+\s+CURRENT_LAYER=(\d+)") is { Success: true } mk)
                firstKept = int.Parse(mk.Groups[1].Value, Inv);
        var n1 = total1 ?? 0;
        var n2 = total2 ?? 0;
        var k0 = firstKept ?? 1;
        var keptLayers = Math.Max(1, n2 - k0 + 1);
        var newTotal = n1 + keptLayers;

        // The lift: from the last absolute Z before the pause up to max(the two tops) + 10, in relative mode.
        var cutZ = options.Plate1Top;
        var abs1 = true;
        for (var i = 0; i < cut1; i++)
        {
            var l = plate1Lines[i];
            if (!IsCommand(l)) continue;
            var t = l.TrimStart();
            if (t.StartsWith("G90", StringComparison.Ordinal)) abs1 = true;
            else if (t.StartsWith("G91", StringComparison.Ordinal)) abs1 = false;
            else if (IsMotion(l) && ParseZ(l) is { } z)
                cutZ = abs1 ? z : cutZ + z;
        }
        var targetZ = Math.Max(options.Plate1Top, options.Plate2Top) + 10;
        var lift = targetZ - cutZ;
        if (lift <= 0) lift = 10;

        var output = new List<string>(plate1Lines.Count + plate2Lines.Count + 8);
        int ToolOf(string line)
        {
            var m = Regex.Match(line.TrimStart(), @"^T(\d+)(?:\s|;|$)");
            return m.Success ? int.Parse(m.Groups[1].Value, Inv) : -1;
        }
        var lastTool1 = -1;
        for (var i = 0; i < cut1; i++)
            if (ToolOf(plate1Lines[i]) is var ta && ta >= 0) lastTool1 = ta;
        var lastTool2 = -1;
        for (var i = 0; i < cut2; i++)
            if (ToolOf(plate2Lines[i]) is var tb && tb >= 0) lastTool2 = tb;
        string FixStats(string line, int current)
        {
            var m = Regex.Match(line, @"^(SET_PRINT_STATS_INFO\s+)TOTAL_LAYER=\d+(\s+)CURRENT_LAYER=(\d+)(.*)$");
            if (!m.Success) return line;
            return $"{m.Groups[1].Value}TOTAL_LAYER={newTotal}{m.Groups[2].Value}CURRENT_LAYER={current}{m.Groups[4].Value}";
        }

        // Plate 1 prefix: layer total and progress for the whole job.
        for (var i = 0; i < cut1; i++)
        {
            var l = plate1Lines[i];
            if (l.StartsWith("; total layer number:", StringComparison.Ordinal))
            {
                output.Add($"; total layer number: {newTotal}");
                continue;
            }
            if (l.StartsWith("SET_PRINT_STATS_INFO", StringComparison.Ordinal))
            {
                var m = Regex.Match(l, @"CURRENT_LAYER=(\d+)");
                output.Add(FixStats(l, m.Success ? int.Parse(m.Groups[1].Value, Inv) : 0));
                continue;
            }
            if (M73P(l) is { } p)
            {
                var elapsed = t1 * p / 100.0;
                var prog = (int)Math.Round(Math.Clamp(elapsed / printed, 0, 1) * 100);
                var rem = (int)Math.Round(Math.Max(0, printed - elapsed) / 60.0);
                output.Add($"M73 P{prog} R{rem}");
                continue;
            }
            output.Add(l);
        }

        // The pause.
        output.Add("G91");
        output.Add($"G1 Z{F(lift)} F600");
        output.Add("G90");
        output.Add("M400");
        output.Add("_NTFY_PAUSE_REASON MSG=\"Flip the model onto its back between the two stops, then press Resume.\"");
        output.Add("M600");
        if (lastTool2 >= 0 && lastTool2 != lastTool1) output.Add($"T{lastTool2}");

        // Plate 2 kept part: shifted, without EXCLUDE_OBJECT, layer numbers and progress carried on.
        var p2CutTime = t2 * pCut / 100.0;
        for (var i = cut2; i < execEnd2; i++)
        {
            var l = plate2Lines[i];
            if (l.StartsWith("EXCLUDE_OBJECT", StringComparison.Ordinal)) continue;
            if (l.StartsWith("SET_PRINT_STATS_INFO", StringComparison.Ordinal))
            {
                var m = Regex.Match(l, @"CURRENT_LAYER=(\d+)");
                var k = m.Success ? int.Parse(m.Groups[1].Value, Inv) : k0;
                output.Add(FixStats(l, n1 + Math.Max(0, k - k0) + 1));
                continue;
            }
            if (M73P(l) is { } p2)
            {
                var elapsed2 = t2 * p2 / 100.0;
                var global = t1 + Math.Clamp(elapsed2 - p2CutTime, 0, t2Kept);
                var prog = (int)Math.Round(Math.Clamp(global / printed, 0, 1) * 100);
                var rem = (int)Math.Round(Math.Max(0, printed - global) / 60.0);
                output.Add($"M73 P{prog} R{rem}");
                continue;
            }
            output.Add(ShiftLine(l, options.ShiftX, options.ShiftY));
        }

        // Plate 1's tail: its end marker and settings block (so the header's nozzles are plate 1's), with the time.
        var totalText = TimeText(total);
        var wroteTime = false;
        for (var i = execEnd1; i < plate1Lines.Count; i++)
        {
            var l = plate1Lines[i];
            if (l.StartsWith("; estimated printing time (normal mode) = ", StringComparison.Ordinal))
            {
                output.Add("; estimated printing time (normal mode) = " + totalText);
                wroteTime = true;
            }
            else if (l.StartsWith("; total layers count = ", StringComparison.Ordinal))
                output.Add($"; total layers count = {newTotal}");
            else
                output.Add(l);
        }
        if (!wroteTime) output.Add("; estimated printing time (normal mode) = " + totalText);

        return new StitchResult(output, lift, options.ShiftX, options.ShiftY, t1 / 60.0, total / 60.0, newTotal);
    }

    static string ShiftLine(string line, double dx, double dy)
    {
        if (!IsMotion(line)) return line;
        var t = line.TrimStart();
        var leading = line[..(line.Length - t.Length)];
        var commentAt = t.IndexOf(';');
        var code = commentAt >= 0 ? t[..commentAt] : t;
        var comment = commentAt >= 0 ? t[commentAt..] : "";
        var tokens = Regex.Split(code.TrimEnd(), @"\s+").Where(s => s.Length > 0).ToList();
        for (var i = 1; i < tokens.Count; i++)
        {
            var tok = tokens[i];
            if (tok.Length < 2 || (tok[0] != 'X' && tok[0] != 'Y')) continue;
            if (!double.TryParse(tok[1..], NumberStyles.Float, Inv, out var v)) continue;
            var nv = v + (tok[0] == 'X' ? dx : dy);
            tokens[i] = tok[0] + F(nv);
        }
        return leading + string.Join(" ", tokens) + (comment.Length > 0 ? " " + comment : "");
    }

    // ---- slicing and stitching files -------------------------------------------------------------

    /// <summary>The first line of a machine preset's end gcode (what identifies the end gcode in a slice).</summary>
    public static string EndGcodeFirstLine(string machineName)
    {
        var machine = SlicerProfiles.Flatten("machine", machineName);
        var text = machine["machine_end_gcode"]?.ToString() ?? "";
        text = text.Replace("\\n", "\n");
        foreach (var line in text.Split('\n'))
            if (line.Trim().Length > 0) return line.Trim();
        return "";
    }

    /// <summary>
    /// Slices both plates through <see cref="Generators.SliceAsync"/>'s path and stitches them. Plate 1 has the
    /// upright model and the stops; plate 2 has the stops, the flipped model and the words on filament 2. When the
    /// words go on a smaller nozzle, the process gets percentage widths, height caps and a thin-layer range over
    /// the words. No prime tower on either plate.
    /// </summary>
    public static async Task<GeneratedPrint> SliceAsync(string title, Mesh model, string text, string font, double capMm, double proud,
        string machineName, string processName, IReadOnlyList<string> filamentPresets, IReadOnlyList<int> heads,
        IReadOnlyList<Nozzle?>? nozzles, IProgress<string>? status, CancellationToken ct,
        IReadOnlyList<System.Windows.Media.Color>? colors = null, IReadOnlyList<string>? filamentColours = null,
        string? workRoot = null)
    {
        if (filamentPresets.Count != 2 || heads.Count != 2) throw new ArgumentException("The flip needs two filaments and two toolheads (the model and the words).");
        if (heads[0] == heads[1]) throw new InvalidOperationException("The words need another toolhead than the model.");
        var plan = Plan(model, text, font, capMm, proud);
        var headCount = Math.Max(4, nozzles?.Count ?? 0);
        var moves = new Dictionary<int, int> { [0] = heads[0], [1] = heads[1] };
        var perm = GcodeRemap.Permutation(moves, headCount);
        var slicing = FineDetail.SlicingNozzles(nozzles, perm);
        var modelNozzle = NozzleSetup.At(nozzles, heads[0]);
        var wordsNozzle = NozzleSetup.At(nozzles, heads[1]);
        var fine = modelNozzle != null && wordsNozzle != null && wordsNozzle.Size < modelNozzle.Size - 1e-6;
        var thin = fine ? wordsNozzle!.Size / 2 : 0.1;

        void Tweak(JsonObject p)
        {
            p["enable_prime_tower"] = "0";
            if (fine) FineDetail.ApplyProcess(p, slicing);
        }

        var plate1Parts = new List<GeneratedPart> { new("plate1", plan.Plate1, 1, "plate1") };
        var plate2Parts = new List<GeneratedPart> { new("plate2", plan.Plate2Body, 1, "plate2"), new("words", plan.Plate2Words, 2, "plate2") };

        void Plate2AfterJoin(string project)
        {
            if (!fine) return;
            var span = FineDetail.Read(project, 1, new[] { 1 });
            using var zip = ZipFile.Open(project, ZipArchiveMode.Update);
            FineDetail.ApplyModelSettings(zip, slicing);
            FineDetail.WriteRanges(zip, span.Ranges, thin);
        }

        var p1 = await Generators.SliceAsync(title + " plate 1", plate1Parts, machineName, processName,
            filamentPresets, heads, headCount, Tweak, status, ct, colors, filamentColours, slicing, null, workRoot);
        var p2 = await Generators.SliceAsync(title + " plate 2", plate2Parts, machineName, processName,
            filamentPresets, heads, headCount, Tweak, status, ct, colors, filamentColours, slicing, Plate2AfterJoin, workRoot);

        var stops1 = (X: plan.StopsCenterX, Y: plan.StopsCenterY);
        var shift = ShiftFromProjects(p1.Project, p2.Project, stops1, stops1);
        var lines1 = File.ReadAllLines(p1.Gcode).ToList();
        var lines2 = File.ReadAllLines(p2.Gcode).ToList();
        var endFirst = EndGcodeFirstLine(machineName);
        var stitched = Stitch(lines1, lines2, new StitchOptions(plan.Plate1Top, plan.Plate2Top, plan.FlippedTop, endFirst, shift.X, shift.Y));

        var safe = ProjectStore.SafeName(title) is { Length: > 0 } s ? s : "Flip";
        var dir = Path.GetDirectoryName(p2.Gcode)!;
        var final = Path.Combine(dir, safe + " flip.gcode");
        await File.WriteAllLinesAsync(final, stitched.Lines, new UTF8Encoding(false), ct);

        var grams1 = Generators.Estimates(p1.Gcode).Grams;
        var grams2 = Generators.Estimates(p2.Gcode).Grams;
        var minutes = stitched.TotalMinutes;
        Log.Info($"Flip print {title}: plate 1 {p1.Minutes:0} min, plate 2 kept {stitched.TotalMinutes - stitched.PauseMinutes - 2:0.0} min, total {minutes:0.0} min, lift {stitched.Lift:0.#} mm, shift {stitched.ShiftX:0.##},{stitched.ShiftY:0.##} mm");
        return new GeneratedPrint(title, final, p2.Project, minutes, Math.Round(grams1 + grams2 * 0.5, 1), stitched.PauseMinutes);
    }
}
