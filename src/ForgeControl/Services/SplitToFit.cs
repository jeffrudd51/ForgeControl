using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Security;
using System.Text;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml;

namespace ForgeControl.Services;

/// <summary>A model in a project that's bigger than the printer's build area. <see cref="CantSplit"/> says why it can't
/// be cut automatically (null when it can).</summary>
public sealed record TooBigPart(string ObjectId, string Name, int Plate, double X, double Y, double Z, string? CantSplit)
{
    public string Size => $"{X:0} × {Y:0} × {Z:0} mm";
}

/// <summary>What <see cref="SplitToFit.Split"/> did: a line per model, and how many were cut.</summary>
public sealed record SplitResult(int Cut, List<string> Lines);

/// <summary>
/// Models too big for the bed, cut into pieces that fit (<see cref="MeshSplit"/>): a copy of the project with each piece
/// as its own object, the first where the model was and the rest on new plates, plus a plate of pins for the pin holes.
/// Only for projects saved by Bambu Studio / OrcaSlicer / the slicer (one mesh file per object), and models that are a single
/// closed part in a single colour; anything else is left for the slicer's own Cut tool.
/// </summary>
public static class SplitToFit
{
    /// <summary>Room kept round each piece on the bed: the slicer's Arrange needs space round a part (its spacing, a brim,
    /// the bed's edge), and it leaves a part that won't go off the plate.</summary>
    public const double Margin = 30;

    const string ProductionNs = "http://schemas.microsoft.com/3dmanufacturing/production/2015/06";
    static readonly double[] Identity = { 1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0 };

    /// <summary>The build volume of a printer profile: width, depth, height.</summary>
    public static double[] BedOf(JsonObject machine)
    {
        var b = ProjectConverter.Bed(machine["printable_area"]) ?? (0, 0, 270, 270);
        var h = double.TryParse(ProjectConverter.S(machine["printable_height"]), NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : 270;
        return new[] { b.W, b.D, h };
    }

    // ---- reading -----------------------------------------------------------------------------------

    internal sealed class Obj
    {
        public string Id = "";
        public bool HasMesh;
        public bool Painted;
        public readonly List<double[]> V = new();
        public readonly List<int[]> T = new();
        /// <summary>The paint code of each triangle, in the same order as <see cref="T"/>: null when it isn't painted.</summary>
        public readonly List<string?> Paint = new();
        public readonly List<(string? Path, string Id, double[] M)> Comps = new();
    }

    internal sealed class ModelFile
    {
        public string Unit = "millimeter";
        public readonly Dictionary<string, Obj> Objects = new();
        public readonly List<(string Id, double[] M)> Items = new();
    }

    /// <summary>From a 3MF's unit name to millimetres (1 for a model already in mm).</summary>
    internal static double UnitScale(string unit) => unit switch
    {
        "micron" => 0.001,
        "centimeter" => 10,
        "inch" => 25.4,
        "foot" => 304.8,
        "meter" => 1000,
        _ => 1,
    };

    internal static ModelFile Read(ZipArchive zip, string path, bool triangles)
    {
        var entry = zip.GetEntry(path.TrimStart('/')) ?? throw new InvalidDataException($"The project is missing {path}.");
        using var s = entry.Open();
        using var r = XmlReader.Create(s, new XmlReaderSettings { IgnoreWhitespace = true, IgnoreComments = true, DtdProcessing = DtdProcessing.Prohibit });
        var file = new ModelFile();
        Obj? cur = null;
        while (r.Read())
        {
            if (r.NodeType != XmlNodeType.Element) continue;
            switch (r.LocalName)
            {
                case "model": file.Unit = r.GetAttribute("unit") ?? "millimeter"; break;
                case "object": cur = new Obj { Id = r.GetAttribute("id") ?? "" }; file.Objects[cur.Id] = cur; break;
                case "mesh": if (cur != null) cur.HasMesh = true; break;
                case "vertex": cur?.V.Add(new[] { D(r.GetAttribute("x")), D(r.GetAttribute("y")), D(r.GetAttribute("z")) }); break;
                case "triangle":
                    if (cur == null) break;
                    string? code = null;
                    for (var a = 0; a < r.AttributeCount && code == null; a++)
                    {
                        r.MoveToAttribute(a);
                        if (r.LocalName is "paint_color" or "mmu_segmentation") code = r.Value;
                    }
                    r.MoveToElement();
                    if (!string.IsNullOrEmpty(code)) cur.Painted = true;
                    if (triangles)
                    {
                        cur.T.Add(new[] { I(r.GetAttribute("v1")), I(r.GetAttribute("v2")), I(r.GetAttribute("v3")) });
                        cur.Paint.Add(string.IsNullOrEmpty(code) ? null : code);
                    }
                    break;
                case "component":
                    cur?.Comps.Add((r.GetAttribute("path", ProductionNs), r.GetAttribute("objectid") ?? "", M(r.GetAttribute("transform"))));
                    break;
                case "item": file.Items.Add((r.GetAttribute("objectid") ?? "", M(r.GetAttribute("transform")))); break;
            }
        }
        return file;

        static double D(string? s) => double.Parse(s ?? "0", NumberStyles.Float, CultureInfo.InvariantCulture);
        static int I(string? s) => int.Parse(s ?? "0", CultureInfo.InvariantCulture);
    }

    /// <summary>A 3MF transform ("m00 m01 m02 m10 m11 m12 m20 m21 m22 tx ty tz"; row vectors: p' = p·M + t).</summary>
    internal static double[] M(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return Identity;
        var v = s.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                 .Select(x => double.Parse(x, NumberStyles.Float, CultureInfo.InvariantCulture)).ToArray();
        return v.Length == 12 ? v : Identity;
    }

    /// <summary>First <paramref name="a"/>, then <paramref name="b"/>.</summary>
    internal static double[] Then(double[] a, double[] b)
    {
        var r = new double[12];
        for (var i = 0; i < 3; i++)
            for (var j = 0; j < 3; j++)
                r[i * 3 + j] = a[i * 3] * b[j] + a[i * 3 + 1] * b[3 + j] + a[i * 3 + 2] * b[6 + j];
        for (var j = 0; j < 3; j++) r[9 + j] = a[9] * b[j] + a[10] * b[3 + j] + a[11] * b[6 + j] + b[9 + j];
        return r;
    }

    internal static double[] Apply(double[] m, double[] p) => new[]
    {
        p[0] * m[0] + p[1] * m[3] + p[2] * m[6] + m[9],
        p[0] * m[1] + p[1] * m[4] + p[2] * m[7] + m[10],
        p[0] * m[2] + p[1] * m[5] + p[2] * m[8] + m[11],
    };

    internal static double Det(double[] m) =>
        m[0] * (m[4] * m[8] - m[5] * m[7]) - m[1] * (m[3] * m[8] - m[5] * m[6]) + m[2] * (m[3] * m[7] - m[4] * m[6]);

    internal sealed class Loader(ZipArchive zip, bool triangles, bool cornersOnly = false)
    {
        readonly Dictionary<string, ModelFile> _files = new(StringComparer.OrdinalIgnoreCase);
        public ModelFile File(string path)
        {
            if (_files.TryGetValue(path, out var f)) return f;
            f = Read(zip, path, triangles);
            // Only each mesh's box corners kept (for footprints: quick, and light on memory for big projects).
            if (cornersOnly)
                foreach (var o in f.Objects.Values.Where(o => o.V.Count > 8))
                {
                    var (mn, mx) = (new[] { o.V.Min(v => v[0]), o.V.Min(v => v[1]), o.V.Min(v => v[2]) }, new[] { o.V.Max(v => v[0]), o.V.Max(v => v[1]), o.V.Max(v => v[2]) });
                    o.V.Clear();
                    foreach (var x in new[] { mn[0], mx[0] }) foreach (var y in new[] { mn[1], mx[1] }) foreach (var z in new[] { mn[2], mx[2] }) o.V.Add(new[] { x, y, z });
                }
            return _files[path] = f;
        }

        /// <summary>An object's meshes in place (through every transform on the way) into one mesh.</summary>
        public void Add(string path, string id, double[] m, TriMesh into, ref bool painted, int depth = 0)
        {
            if (depth > 6 || !File(path).Objects.TryGetValue(id, out var o)) return;
            painted |= o.Painted;
            if (o.HasMesh)
            {
                var b = into.V.Count;
                foreach (var v in o.V) { var p = Apply(m, v); into.Add(p[0], p[1], p[2]); }
                var flip = Det(m) < 0;
                foreach (var t in o.T) into.T.Add(flip ? new[] { b + t[0], b + t[2], b + t[1] } : new[] { b + t[0], b + t[1], b + t[2] });
            }
            foreach (var (cp, cid, cm) in o.Comps) Add(cp ?? path, cid, Then(cm, m), into, ref painted, depth + 1);
        }
    }

    static (double[] Min, double[] Max) VertexBounds(TriMesh m)
    {
        var min = new[] { double.MaxValue, double.MaxValue, double.MaxValue };
        var max = new[] { double.MinValue, double.MinValue, double.MinValue };
        foreach (var v in m.V)
            for (var a = 0; a < 3; a++) { min[a] = Math.Min(min[a], v[a]); max[a] = Math.Max(max[a], v[a]); }
        return (min, max);
    }

    static List<string> PlateBlocks(string settings) =>
        Regex.Matches(settings, @"<plate>.*?</plate>", RegexOptions.Singleline).Select(m => m.Value).ToList();

    internal static string? ObjectBlock(string settings, string id) =>
        Regex.Match(settings, $@"<object id=""{id}""[^>]*>.*?</object>", RegexOptions.Singleline) is { Success: true } m ? m.Value : null;

    internal static string NameOf(string settings, string id) =>
        ObjectBlock(settings, id) is { } b && Regex.Match(b, @"<metadata key=""name"" value=""([^""]*)""") is { Success: true } n
            ? WebUtility(n.Groups[1].Value) : $"Object {id}";

    static string WebUtility(string s) => System.Net.WebUtility.HtmlDecode(s).Trim();

    /// <summary>One object of a project as it stands on the bed, welded (for checking a mesh).</summary>
    public static TriMesh MeshOf(string file, string objectId)
    {
        using var zip = ZipFile.OpenRead(file);
        var loader = new Loader(zip, triangles: true);
        var item = loader.File("/3D/3dmodel.model").Items.First(i => i.Id == objectId);
        var mesh = new TriMesh();
        var painted = false;
        loader.Add("/3D/3dmodel.model", objectId, item.M, mesh, ref painted);
        return MeshSplit.Weld(mesh);
    }

    /// <summary>Each build item's footprint on the bed (min X, min Y, max X, max Y), in build order; null for an empty one.
    /// From every vertex, so a turned part's is exact.</summary>
    internal static List<(double X0, double Y0, double X1, double Y1)?> ItemBoxes(ZipArchive zip)
    {
        var loader = new Loader(zip, triangles: false);
        var main = loader.File("/3D/3dmodel.model");
        var list = new List<(double, double, double, double)?>();
        foreach (var (id, m) in main.Items)
        {
            var mesh = new TriMesh();
            var painted = false;
            loader.Add("/3D/3dmodel.model", id, m, mesh, ref painted);
            if (mesh.V.Count == 0) { list.Add(null); continue; }
            var (mn, mx) = VertexBounds(mesh);
            list.Add((mn[0], mn[1], mx[0], mx[1]));
        }
        return list;
    }

    /// <summary>Whether any two of these build items (index in build order, each moved by its offset) overlap on the bed
    /// or come within <paramref name="near"/> mm of each other: by their real outlines, so parts nested in each other's
    /// gaps (an arm beside a curve) don't count, but parts run into each other do. The slicer won't slice those.</summary>
    internal static bool Touching(ZipArchive zip, IList<(int I, double Dx, double Dy)> items,
                                  IList<(double X0, double Y0, double X1, double Y1)?> boxes, double near = 1)
    {
        const double cell = 0.5;
        Loader? loader = null;
        // Each model's outline seen from above, once: the cells it covers on a grid from its own box's corner.
        var rasters = new Dictionary<int, bool[,]>();
        bool[,] RasterOf(int i)
        {
            if (rasters.TryGetValue(i, out var g)) return g;
            loader ??= new Loader(zip, triangles: true);
            var (id, t) = loader.File("/3D/3dmodel.model").Items[i];
            var m = new TriMesh();
            var painted = false;
            loader.Add("/3D/3dmodel.model", id, t, m, ref painted);
            var b = boxes[i]!.Value;
            return rasters[i] = Raster(m, 0, 0, b.X0, b.Y0, (int)Math.Ceiling((b.X1 - b.X0) / cell) + 1, (int)Math.Ceiling((b.Y1 - b.Y0) / cell) + 1);
        }
        // The cells a mesh covers seen from above, within a window.
        bool[,] Raster(TriMesh m, double dx, double dy, double x0, double y0, int nx, int ny)
        {
            var g = new bool[nx, ny];
            void Mark(double x, double y) { var (i, j) = ((int)Math.Floor((x - x0) / cell), (int)Math.Floor((y - y0) / cell)); if (i >= 0 && j >= 0 && i < nx && j < ny) g[i, j] = true; }
            foreach (var t in m.T)
            {
                var (a, b, c) = (m.V[t[0]], m.V[t[1]], m.V[t[2]]);
                double ax = a[0] + dx, ay = a[1] + dy, bx = b[0] + dx, by = b[1] + dy, cx = c[0] + dx, cy = c[1] + dy;
                Mark(ax, ay); Mark(bx, by); Mark(cx, cy);
                int i0 = Math.Max(0, (int)Math.Floor((Math.Min(ax, Math.Min(bx, cx)) - x0) / cell)), i1 = Math.Min(nx - 1, (int)Math.Floor((Math.Max(ax, Math.Max(bx, cx)) - x0) / cell));
                int j0 = Math.Max(0, (int)Math.Floor((Math.Min(ay, Math.Min(by, cy)) - y0) / cell)), j1 = Math.Min(ny - 1, (int)Math.Floor((Math.Max(ay, Math.Max(by, cy)) - y0) / cell));
                for (var i = i0; i <= i1; i++)
                for (var j = j0; j <= j1; j++)
                {
                    double px = x0 + (i + .5) * cell, py = y0 + (j + .5) * cell;
                    double s1 = (bx - ax) * (py - ay) - (by - ay) * (px - ax), s2 = (cx - bx) * (py - by) - (cy - by) * (px - bx), s3 = (ax - cx) * (py - cy) - (ay - cy) * (px - cx);
                    if ((s1 >= 0 && s2 >= 0 && s3 >= 0) || (s1 <= 0 && s2 <= 0 && s3 <= 0)) g[i, j] = true;
                }
            }
            return g;
        }
        var r = (int)Math.Ceiling(near / cell);
        for (var p = 0; p < items.Count; p++)
        for (var q = p + 1; q < items.Count; q++)
        {
            var (a, b) = (items[p], items[q]);
            if (a.I >= boxes.Count || b.I >= boxes.Count || boxes[a.I] is not { } ba || boxes[b.I] is not { } bb) continue;
            var (A, B) = ((X0: ba.X0 + a.Dx, Y0: ba.Y0 + a.Dy, X1: ba.X1 + a.Dx, Y1: ba.Y1 + a.Dy), (X0: bb.X0 + b.Dx, Y0: bb.Y0 + b.Dy, X1: bb.X1 + b.Dx, Y1: bb.Y1 + b.Dy));
            if (A.X0 > B.X1 + near || B.X0 > A.X1 + near || A.Y0 > B.Y1 + near || B.Y0 > A.Y1 + near) continue;
            var (ga, gb) = (RasterOf(a.I), RasterOf(b.I));
            // B's grid from A's, in cells (rounded: half a cell either way is within the margin).
            int oi = (int)Math.Round((B.X0 - A.X0) / cell), oj = (int)Math.Round((B.Y0 - A.Y0) / cell);
            // Only where they could meet.
            int i0 = Math.Max(0, oi - r), i1 = Math.Min(ga.GetLength(0) - 1, oi + gb.GetLength(0) - 1 + r);
            int j0 = Math.Max(0, oj - r), j1 = Math.Min(ga.GetLength(1) - 1, oj + gb.GetLength(1) - 1 + r);
            for (var i = i0; i <= i1; i++)
            for (var j = j0; j <= j1; j++)
            {
                if (!ga[i, j]) continue;
                for (var di = -r; di <= r; di++)
                for (var dj = -r; dj <= r; dj++)
                {
                    var (u, v) = (i + di - oi, j + dj - oj);
                    if (u >= 0 && v >= 0 && u < gb.GetLength(0) && v < gb.GetLength(1) && gb[u, v] && di * di + dj * dj <= r * r) return true;
                }
            }
        }
        return false;
    }

    // ---- finding ------------------------------------------------------------------------------------

    /// <summary>Models in the project bigger than <paramref name="machine"/>'s build area (empty when everything fits).</summary>
    public static List<TooBigPart> Find(string file, JsonObject machine)
    {
        using var zip = ZipFile.OpenRead(file);
        return Find(zip, BedOf(machine));
    }

    static List<TooBigPart> Find(ZipArchive zip, double[] bed)
    {
        var list = new List<TooBigPart>();
        var settings = ProjectConverter.ReadText(zip, "Metadata/model_settings.config");
        var loader = new Loader(zip, triangles: false);
        var main = loader.File("/3D/3dmodel.model");
        var scale = main.Unit switch { "micron" => 0.001, "centimeter" => 10, "inch" => 25.4, "foot" => 304.8, "meter" => 1000, _ => 1 };
        var plates = settings != null ? PlateBlocks(settings) : new();
        foreach (var (id, m) in main.Items)
        {
            var mesh = new TriMesh();
            var painted = false;
            loader.Add("/3D/3dmodel.model", id, m, mesh, ref painted);
            if (mesh.V.Count == 0) continue;
            var (min, max) = VertexBounds(mesh);
            var size = Enumerable.Range(0, 3).Select(a => (max[a] - min[a]) * scale).ToArray();
            if (size[0] <= bed[0] + 0.01 && size[1] <= bed[1] + 0.01 && size[2] <= bed[2] + 0.01) continue;

            var top = main.Objects.GetValueOrDefault(id);
            var plate = plates.FindIndex(p => Regex.IsMatch(p, $@"key=""object_id"" value=""{id}"""));
            string? why =
                settings == null || top == null || top.HasMesh ? "the project wasn't saved by Bambu Studio or an OrcaSlicer-based slicer"
                : main.Unit != "millimeter" ? "the project isn't in millimetres"
                : top.Comps.Count > 1 ? $"it's made of {top.Comps.Count} parts"
                : painted ? "it's painted in more than one colour"
                : main.Items.Count(i => i.Id == id) > 1 ? "it's on the plates more than once"
                : null;
            list.Add(new TooBigPart(id, settings != null ? NameOf(settings, id) : $"Object {id}", Math.Max(0, plate), size[0], size[1], size[2], why));
        }
        return list;
    }

    // ---- cutting -------------------------------------------------------------------------------------

    /// <summary>
    /// Writes <paramref name="outFile"/>: <paramref name="file"/> with every model that's too big and can be cut, cut into
    /// pieces that fit <paramref name="machine"/>'s bed. The first piece takes the model's place; the others go on new
    /// plates after the project's own ("Name part 2"…), and the pins on a "Connector pins" plate at the end.
    /// </summary>
    public static SplitResult Split(string file, string outFile, JsonObject machine)
    {
        var bed = BedOf(machine);
        using var zip = ZipFile.OpenRead(file);
        var parts = Find(zip, bed);
        var lines = new List<string>();
        foreach (var p in parts.Where(p => p.CantSplit != null)) lines.Add($"{p.Name} wasn't cut: {p.CantSplit}.");

        var model = ProjectConverter.ReadText(zip, "3D/3dmodel.model")!;
        var settings = ProjectConverter.ReadText(zip, "Metadata/model_settings.config") ?? "";
        var rels = ProjectConverter.ReadText(zip, "3D/_rels/3dmodel.model.rels");
        var cfg = ProjectConverter.ReadJson(zip, "Metadata/project_settings.config");
        var loader = new Loader(zip, triangles: true);
        var main = loader.File("/3D/3dmodel.model");

        // Cut each one first: how many new plates there'll be sets where they go.
        var cuts = new List<(TooBigPart Part, List<TriMesh> Pieces, double[] Centre)>();
        var pinCount = 0;
        foreach (var p in parts.Where(p => p.CantSplit == null))
        {
            var item = main.Items.First(i => i.Id == p.ObjectId);
            var mesh = new TriMesh();
            var painted = false;
            loader.Add("/3D/3dmodel.model", p.ObjectId, item.M, mesh, ref painted);
            mesh = MeshSplit.Weld(mesh);
            if (!MeshSplit.IsSolid(mesh)) { lines.Add($"{p.Name} wasn't cut: its surface has gaps in it, so it can't be cut cleanly."); continue; }
            var pieces = MeshSplit.Split(mesh, bed, Margin, out var pins, out var why);
            if (pieces == null) { lines.Add($"{p.Name} wasn't cut: {why}."); continue; }
            var (min, max) = mesh.Bounds();
            cuts.Add((p, pieces, new[] { (min[0] + max[0]) / 2, (min[1] + max[1]) / 2 }));
            pinCount += pins;
            lines.Add($"{p.Name} was cut into {pieces.Count} pieces" + (pins > 0 ? $" with {pins} pin{(pins == 1 ? "" : "s")} across the cuts." : " (no room for pins: glue the cut faces)."));
        }
        if (cuts.Count == 0)
            throw new InvalidOperationException(lines.Count > 0 ? string.Join(" ", lines) : "Nothing in this project is too big for the bed.");

        var plates = PlateBlocks(settings);
        // A project with no plates listed has one: list it, so the new ones come after it.
        if (plates.Count == 0)
        {
            var all = string.Concat(main.Items.Select((it, k) => Instance(it.Id, 800000 + k)));
            var first = $"  <plate>\n    <metadata key=\"plater_id\" value=\"1\"/>\n    <metadata key=\"plater_name\" value=\"\"/>\n    <metadata key=\"locked\" value=\"false\"/>\n{all}  </plate>\n";
            settings = settings.Contains("</config>") ? settings.Replace("</config>", first + "</config>") : $"<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<config>\n{first}</config>\n";
            plates = PlateBlocks(settings);
        }
        var totalPlates = plates.Count + cuts.Sum(c => c.Pieces.Count - 1) + (pinCount > 0 ? 1 : 0);
        var from = (cfg != null ? ProjectConverter.Bed(cfg["printable_area"]) : null) ?? ProjectConverter.Bed(machine["printable_area"]) ?? (0, 0, 270, 270);
        var cols = (int)Math.Ceiling(Math.Sqrt(totalPlates));
        // The middle of a plate (0-based) on the project's grid of beds, 1.2 beds apart (as the slicers lay them out).
        (double X, double Y) PlateMiddle(int plate) =>
            (from.X + plate % cols * from.W * 1.2 + from.W / 2, from.Y - plate / cols * from.D * 1.2 + from.D / 2);

        // Ids for the new objects and the meshes inside them: past every id in use (the slicers key the meshes in
        // all the files by id alone, so a repeat would load another object's mesh).
        var nextId = main.Objects.Keys.Concat(main.Objects.Values.SelectMany(o => o.Comps.Select(c => c.Id)))
                         .Select(k => int.TryParse(k, out var n) ? n : 0).DefaultIfEmpty(0).Max() + 1;
        var newFiles = new List<(string Path, int Id, TriMesh Mesh)>();
        var newObjects = new StringBuilder();
        var newItems = new StringBuilder();
        var newSettings = new StringBuilder();
        var newPlates = new StringBuilder();
        var plateNo = plates.Count;
        var identify = 900000;

        string Component(TriMesh mesh)
        {
            var path = $"/3D/Objects/fc_split_{newFiles.Count + 1}.model";
            var meshId = nextId++;
            newFiles.Add((path, meshId, mesh));
            return $"<component p:path=\"{path}\" objectid=\"{meshId}\" transform=\"1 0 0 0 1 0 0 0 1 0 0 0\"/>";
        }

        // A piece's mesh centred on its middle and standing on the bed, and where to put it.
        static TriMesh Centred(TriMesh m)
        {
            var (min, max) = m.Bounds();
            m.Translate(-(min[0] + max[0]) / 2, -(min[1] + max[1]) / 2, -min[2]);
            return m;
        }

        void AddObject(string name, TriMesh mesh, (double X, double Y) at, string objectMeta)
        {
            var component = Component(Centred(mesh));
            var id = nextId++;
            newObjects.Append($"  <object id=\"{id}\" type=\"model\">\n   <components>\n    {component}\n   </components>\n  </object>\n");
            newItems.Append($"  <item objectid=\"{id}\" transform=\"1 0 0 0 1 0 0 0 1 {F(at.X)} {F(at.Y)} 0\" printable=\"1\"/>\n");
            newSettings.Append($"  <object id=\"{id}\">\n    <metadata key=\"name\" value=\"{X(name)}\"/>\n{objectMeta}" +
                               $"    <part id=\"1\" subtype=\"normal_part\">\n      <metadata key=\"name\" value=\"{X(name)}\"/>\n" +
                               "      <metadata key=\"matrix\" value=\"1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1\"/>\n    </part>\n  </object>\n");
            newPlates.Append($"  <plate>\n    <metadata key=\"plater_id\" value=\"{++plateNo}\"/>\n    <metadata key=\"plater_name\" value=\"{X(name)}\"/>\n" +
                             $"    <metadata key=\"locked\" value=\"false\"/>\n{Instance(id.ToString(CultureInfo.InvariantCulture), identify++)}  </plate>\n");
        }

        string pinsMeta = "";
        foreach (var (part, pieces, centre) in cuts)
        {
            var id = part.ObjectId;
            var block = ObjectBlock(settings, id) ?? "";
            // The object's own settings (colour, infill…) go with every piece: the lines before its first part.
            var head = block.Contains("<part") ? block[..block.IndexOf("<part", StringComparison.Ordinal)] : block;
            var meta = string.Concat(Regex.Matches(head, @"[ \t]*<metadata key=""(?!name"")[^""]*"" value=""[^""]*""\s*/>\r?\n?")
                                         .Select(m => m.Value.TrimEnd() + "\n"));
            if (pinsMeta.Length == 0) pinsMeta = string.Concat(Regex.Matches(meta, @"[ \t]*<metadata key=""extruder"" value=""[^""]*""\s*/>\n").Select(m => m.Value));

            // Piece 1 takes the model's place: same object and plate, its mesh swapped for the piece's.
            var component1 = Component(Centred(pieces[0]));
            model = Regex.Replace(model, $@"(<object\b[^>]*\bid=""{id}""[^>]*>\s*)<components>.*?</components>",
                m => m.Groups[1].Value + $"<components>\n    {component1}\n   </components>",
                RegexOptions.Singleline);
            model = Regex.Replace(model, $@"<item\b[^>]*\bobjectid=""{id}""[^>]*>", m =>
            {
                var item = m.Value;
                var t = $"transform=\"1 0 0 0 1 0 0 0 1 {F(centre[0])} {F(centre[1])} 0\"";
                return Regex.IsMatch(item, @"transform=""[^""]*""") ? Regex.Replace(item, @"transform=""[^""]*""", t) : item.Replace("<item", $"<item {t}");
            });
            if (block.Length > 0)
            {
                var name1 = $"{part.Name} part 1";
                var newBlock = Regex.Replace(head, @"(<metadata key=""name"" value="")[^""]*("")", m => m.Groups[1].Value + X(name1) + m.Groups[2].Value)
                               + $"<part id=\"1\" subtype=\"normal_part\">\n      <metadata key=\"name\" value=\"{X(name1)}\"/>\n" +
                                 "      <metadata key=\"matrix\" value=\"1 0 0 0 0 1 0 0 0 0 1 0 0 0 0 1\"/>\n    </part>\n  </object>";
                settings = settings.Replace(block, newBlock);
            }

            for (var k = 1; k < pieces.Count; k++)
                AddObject($"{part.Name} part {k + 1}", pieces[k], PlateMiddle(plateNo), meta);
        }
        if (pinCount > 0) AddObject("Connector pins", MeshSplit.Pins(pinCount), PlateMiddle(plateNo), pinsMeta);

        model = model.Replace("</resources>", newObjects + " </resources>");
        model = Regex.Replace(model, @"</build>", newItems + " </build>");
        // The new objects go with the others (before the plates), the new plates after the project's own.
        var lastPlate = settings.LastIndexOf("</plate>", StringComparison.Ordinal);
        settings = settings.Insert(lastPlate + "</plate>".Length, "\n" + newPlates.ToString().TrimEnd('\n'));
        var firstPlate = settings.IndexOf("<plate>", StringComparison.Ordinal);
        var lineStart = settings.LastIndexOf('\n', firstPlate) + 1;
        settings = settings.Insert(lineStart, newSettings.ToString());
        if (rels != null)
            rels = rels.Replace("</Relationships>", string.Concat(newFiles.Select((f, i) =>
                $" <Relationship Target=\"{f.Path}\" Id=\"rel-fc-split-{i + 1}\" Type=\"http://schemas.microsoft.com/3dmanufacturing/2013/01/3dmodel\"/>\n")) + "</Relationships>");

        if (File.Exists(outFile)) File.Delete(outFile);
        using (var dst = ZipFile.Open(outFile, ZipArchiveMode.Create))
        {
            foreach (var e in zip.Entries)
            {
                var o = dst.CreateEntry(e.FullName, CompressionLevel.Optimal);
                using var w = o.Open();
                if (e.FullName == "3D/3dmodel.model") w.Write(Encoding.UTF8.GetBytes(model));
                else if (e.FullName == "Metadata/model_settings.config") w.Write(Encoding.UTF8.GetBytes(settings));
                else if (e.FullName == "3D/_rels/3dmodel.model.rels" && rels != null) w.Write(Encoding.UTF8.GetBytes(rels));
                else { using var r = e.Open(); r.CopyTo(w); }
            }
            if (zip.GetEntry("Metadata/model_settings.config") == null)
                using (var w = dst.CreateEntry("Metadata/model_settings.config", CompressionLevel.Optimal).Open()) w.Write(Encoding.UTF8.GetBytes(settings));
            foreach (var (path, meshId, mesh) in newFiles)
            {
                using var w = new StreamWriter(dst.CreateEntry(path.TrimStart('/'), CompressionLevel.Optimal).Open(), new UTF8Encoding(false));
                WriteMesh(w, meshId, mesh);
            }
        }
        Log.Info($"Split to fit {Path.GetFileName(file)}: " + string.Join(" ", lines));
        return new SplitResult(cuts.Count, lines);
    }

    static string Instance(string objectId, int identify) =>
        $"    <model_instance>\n      <metadata key=\"object_id\" value=\"{objectId}\"/>\n      <metadata key=\"instance_id\" value=\"0\"/>\n" +
        $"      <metadata key=\"identify_id\" value=\"{identify}\"/>\n    </model_instance>\n";

    static void WriteMesh(TextWriter w, int id, TriMesh m)
    {
        w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>\n<model unit=\"millimeter\" xml:lang=\"en-US\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\" " +
                "xmlns:BambuStudio=\"http://schemas.bambulab.com/package/2021\" xmlns:p=\"http://schemas.microsoft.com/3dmanufacturing/production/2015/06\" requiredextensions=\"p\">\n" +
                " <metadata name=\"BambuStudio:3mfVersion\">1</metadata>\n <resources>\n  <object id=\"" + id + "\" type=\"model\">\n   <mesh>\n    <vertices>\n");
        foreach (var v in m.V) w.Write($"     <vertex x=\"{F(v[0])}\" y=\"{F(v[1])}\" z=\"{F(v[2])}\"/>\n");
        w.Write("    </vertices>\n    <triangles>\n");
        foreach (var t in m.T) w.Write($"     <triangle v1=\"{t[0]}\" v2=\"{t[1]}\" v3=\"{t[2]}\"/>\n");
        w.Write("    </triangles>\n   </mesh>\n  </object>\n </resources>\n <build/>\n</model>\n");
    }

    static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
    static string X(string s) => SecurityElement.Escape(s) ?? "";
}
