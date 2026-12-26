using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Xml.Linq;

namespace ForgeControl.Services;

/// <summary>
/// Small edits to a 3MF project that slicer's command line wrote: joining separate models into one object made of
/// parts, each part with its own filament (raised letters in a second color on a plate).
/// </summary>
public static class Slicer3mf
{
    static readonly XNamespace Core = "http://schemas.microsoft.com/3dmanufacturing/core/2015/02";

    /// <summary>
    /// Joins the objects of each group (<paramref name="groupFor"/>(the STL's name)) into the group's first one, as
    /// parts in the same places they were made in (each STL keeps its own coordinates), and gives each part a filament:
    /// <paramref name="extruderFor"/>(the STL's name) → 1-based. Objects of other groups stay separate.
    /// The parts go in the order of <paramref name="orderFor"/>: where two overlap, the slicer gives the plastic to the
    /// later one. A part that <paramref name="paints"/> only colours what's inside it (a modifier).
    /// </summary>
    public static void JoinAsParts(string file, Func<string, string> groupFor, Func<string, int> extruderFor,
                                   Func<string, int>? orderFor = null, Func<string, bool>? paints = null)
    {
        using var zip = ZipFile.Open(file, ZipArchiveMode.Update);
        var model = Load(zip, "3D/3dmodel.model");
        var settings = Load(zip, "Metadata/model_settings.config");

        var resources = model.Root!.Element(Core + "resources")!;
        var cfgObjects = settings.Root!.Elements("object").ToList();
        string NameOf(XElement cfg) => cfg.Elements("metadata").FirstOrDefault(m => m.Attribute("key")?.Value == "name")?.Attribute("value")?.Value ?? "";
        var objects = resources.Elements(Core + "object").Where(o => o.Element(Core + "components") != null)
            .Select(o => (Obj: o, Cfg: cfgObjects.FirstOrDefault(c => c.Attribute("id")?.Value == o.Attribute("id")?.Value)))
            .Where(x => x.Cfg != null).ToList();
        // The joined object keeps the place of its first part, so that is one already on the first plate.
        var onFirst = settings.Root!.Elements("plate").FirstOrDefault()?.Elements("model_instance")
            .SelectMany(mi => mi.Elements("metadata")).Where(m => m.Attribute("key")?.Value == "object_id")
            .Select(m => m.Attribute("value")?.Value).ToHashSet() ?? new HashSet<string?>();
        foreach (var group in objects.GroupBy(x => groupFor(NameOf(x.Cfg!))))
            Join(model, settings, group.OrderBy(x => onFirst.Contains(x.Obj.Attribute("id")?.Value) ? 0 : 1).Select(x => x.Obj).ToList(), cfgObjects, extruderFor, file, orderFor, paints);
        // Parts laid out apart can land on a plate of their own (two 150 mm parts don't fit side by side): once they are
        // joined, that plate is empty, and the slicer refuses to slice an empty plate.
        foreach (var plate in settings.Root!.Elements("plate").Skip(1).Where(p => !p.Elements("model_instance").Any()).ToList()) plate.Remove();

        Save(zip, "3D/3dmodel.model", model);
        Save(zip, "Metadata/model_settings.config", settings);
    }

    static void Join(XDocument model, XDocument settings, List<XElement> objects, List<XElement> cfgObjects, Func<string, int> extruderFor, string file,
                     Func<string, int>? orderFor, Func<string, bool>? paints)
    {
        var keep = objects[0];
        var keepId = keep.Attribute("id")!.Value;
        var build = model.Root!.Element(Core + "build")!;
        var keepCfg = cfgObjects.First(o => o.Attribute("id")!.Value == keepId);

        // The slicer set each one down on the plate by itself, so one that starts higher up (the colours on a puzzle) was
        // lowered: joined, they all take the place of the lowest, or the rest would go through the plate.
        XElement? ItemOf(XElement o) => build.Elements(Core + "item").FirstOrDefault(i => i.Attribute("objectid")?.Value == o.Attribute("id")!.Value);
        static double? Height(XElement? item) => item?.Attribute("transform")?.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries) is { Length: 12 } t
            && double.TryParse(t[11], NumberStyles.Float, CultureInfo.InvariantCulture, out var z) ? z : null;
        if (objects.Max(o => Height(ItemOf(o))) is { } up && ItemOf(keep) is { } own && Height(own) is { } was && up > was)
        {
            var t = own.Attribute("transform")!.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            t[11] = up.ToString("R", CultureInfo.InvariantCulture);
            own.SetAttributeValue("transform", string.Join(' ', t));
        }

        foreach (var other in objects.Skip(1))
        {
            var id = other.Attribute("id")!.Value;
            foreach (var c in other.Element(Core + "components")!.Elements(Core + "component").ToList())
            {
                c.Remove();
                keep.Element(Core + "components")!.Add(c);
            }
            other.Remove();
            build.Elements(Core + "item").Where(i => i.Attribute("objectid")?.Value == id).Remove();

            if (cfgObjects.FirstOrDefault(o => o.Attribute("id")!.Value == id) is { } cfg)
            {
                foreach (var part in cfg.Elements("part").ToList()) { part.Remove(); keepCfg.Add(part); }
                cfg.Remove();
            }
            settings.Root!.Descendants("model_instance")
                .Where(mi => mi.Elements("metadata").Any(md => md.Attribute("key")?.Value == "object_id" && md.Attribute("value")?.Value == id))
                .Remove();
        }

        static string NameOf(XElement part) => part.Elements("metadata").FirstOrDefault(m => m.Attribute("key")?.Value == "name")?.Attribute("value")?.Value ?? "";
        // The one that was on the first plate gave the object its place; the parts themselves go in the order asked.
        if (orderFor != null && objects.Count > 1)
        {
            var parts = keepCfg.Elements("part").OrderBy(p => orderFor(NameOf(p))).ToList();
            parts.Remove();
            keepCfg.Add(parts);
            var rank = parts.Select((p, i) => (Id: p.Attribute("id")?.Value ?? "", i)).GroupBy(x => x.Id).ToDictionary(g => g.Key, g => g.First().i);
            var all = keep.Element(Core + "components")!;
            var components = all.Elements(Core + "component").OrderBy(c => rank.GetValueOrDefault(c.Attribute("objectid")?.Value ?? "", int.MaxValue)).ToList();
            components.Remove();
            all.Add(components);
        }

        // Each part's filament; the object takes the first part's (a one-part object is listed with the object's).
        string? first = null;
        foreach (var part in keepCfg.Elements("part"))
        {
            var name = NameOf(part);
            var ext = Math.Max(1, extruderFor(name)).ToString();
            if (paints?.Invoke(name) == true) part.SetAttributeValue("subtype", "modifier_part");
            else first ??= ext;
            SetExtruder(part, ext);
        }
        if (first != null) SetExtruder(keepCfg, first);
        if (objects.Count > 1 && keepCfg.Elements("metadata").FirstOrDefault(m => m.Attribute("key")?.Value == "name") is { } objName)
            objName.SetAttributeValue("value", Path.GetFileNameWithoutExtension(file));
    }

    static void SetExtruder(XElement e, string ext)
    {
        e.Elements("metadata").Where(m => m.Attribute("key")?.Value == "extruder").Remove();
        e.Add(new XElement("metadata", new XAttribute("key", "extruder"), new XAttribute("value", ext)));
    }

    /// <summary>
    /// Sets the object's own layer height and first layer height in Metadata/model_settings.config, so the object's
    /// layers fall at exactly these heights (filament painting's colour bands must fall on whole layers).
    /// </summary>
    public static void SetObjectLayerHeight(string file, double height, double first)
    {
        var text = height.ToString("0.####", CultureInfo.InvariantCulture);
        var firstText = first.ToString("0.####", CultureInfo.InvariantCulture);
        using var zip = ZipFile.Open(file, ZipArchiveMode.Update);
        var settings = Load(zip, "Metadata/model_settings.config");
        foreach (var obj in settings.Root!.Elements("object"))
        {
            SetMeta(obj, "layer_height", text);
            SetMeta(obj, "initial_layer_print_height", firstText);
        }
        Save(zip, "Metadata/model_settings.config", settings);
    }

    /// <summary>
    /// Gives the objects with this name (their STL's, or a part's) their own process settings, over the print's.
    /// </summary>
    public static void SetObjectSettings(string file, string stl, IReadOnlyDictionary<string, string> settings)
    {
        using var zip = ZipFile.Open(file, ZipArchiveMode.Update);
        var doc = Load(zip, "Metadata/model_settings.config");
        static string? NameOf(XElement e) => e.Elements("metadata").FirstOrDefault(m => m.Attribute("key")?.Value == "name")?.Attribute("value")?.Value;
        foreach (var obj in doc.Root!.Elements("object").Where(o => o.Elements("part").Prepend(o).Any(e => string.Equals(NameOf(e), stl, StringComparison.OrdinalIgnoreCase))))
            foreach (var (key, value) in settings) SetMeta(obj, key, value);
        Save(zip, "Metadata/model_settings.config", doc);
    }

    /// <summary>
    /// Paints the project's copy of a mesh as the slicer's colour painting does: <paramref name="paint"/> has a filament
    /// for each of its triangles. The slicer may have moved the mesh and put its triangles in another order, so each
    /// one is found by where it is.
    /// </summary>
    public static void Paint(string file, Mesh mesh, IReadOnlyList<int> paint)
    {
        static (long, long, long) Key(double x, double y, double z) => ((long)Math.Round(x * 100), (long)Math.Round(y * 100), (long)Math.Round(z * 100));
        double Low(Func<(float X, float Y, float Z), float> of) => mesh.Faces.Min(t => Math.Min(of(t[0]), Math.Min(of(t[1]), of(t[2]))));
        var (mx, my, mz) = (Low(v => v.X), Low(v => v.Y), Low(v => v.Z));
        var colors = new Dictionary<(long, long, long), int>();
        for (var i = 0; i < paint.Count; i++)
        {
            var t = mesh.Faces[i];
            if (paint[i] > 1) colors[Key((t[0].X + t[1].X + t[2].X) / 3.0 - mx, (t[0].Y + t[1].Y + t[2].Y) / 3.0 - my, (t[0].Z + t[1].Z + t[2].Z) / 3.0 - mz)] = paint[i];
        }
        if (colors.Count == 0) return;
        using var zip = ZipFile.Open(file, ZipArchiveMode.Update);
        foreach (var entry in zip.Entries.Where(e => e.FullName.EndsWith(".model", StringComparison.OrdinalIgnoreCase)).Select(e => e.FullName).ToList())
        {
            var doc = Load(zip, entry);
            var found = doc.Descendants(Core + "mesh").FirstOrDefault(m => Math.Abs(m.Element(Core + "triangles")!.Elements().Count() - mesh.Triangles) <= mesh.Triangles / 50);
            if (found == null) continue;
            double N(XElement e, string a) => double.Parse(e.Attribute(a)!.Value, CultureInfo.InvariantCulture);
            var v = found.Element(Core + "vertices")!.Elements().Select(e => (X: N(e, "x"), Y: N(e, "y"), Z: N(e, "z"))).ToList();
            var (x0, y0, z0) = (v.Min(p => p.X), v.Min(p => p.Y), v.Min(p => p.Z));
            var painted = 0;
            foreach (var t in found.Element(Core + "triangles")!.Elements())
            {
                var (a, b, c) = (v[(int)N(t, "v1")], v[(int)N(t, "v2")], v[(int)N(t, "v3")]);
                var (kx, ky, kz) = Key((a.X + b.X + c.X) / 3 - x0, (a.Y + b.Y + c.Y) / 3 - y0, (a.Z + b.Z + c.Z) / 3 - z0);
                // Rounded in the file: it may be a hundredth off.
                var color = 0;
                for (var i = 0; i < 27 && color == 0; i++) colors.TryGetValue((kx + (i + 1) % 3 - 1, ky + (i / 3 + 1) % 3 - 1, kz + (i / 9 + 1) % 3 - 1), out color);
                if (color <= 1) continue;
                t.SetAttributeValue("paint_color", PictureColors.PaintCode(color));
                painted++;
            }
            if (painted < colors.Count * 0.95) throw new InvalidDataException($"Only {painted} of {colors.Count} painted triangles were found in the project.");
            Save(zip, entry, doc);
            return;
        }
        throw new InvalidDataException("The model to paint isn't in the project.");
    }

    static void SetMeta(XElement e, string key, string value)
    {
        var md = e.Elements("metadata").FirstOrDefault(m => m.Attribute("key")?.Value == key);
        if (md != null) md.SetAttributeValue("value", value);
        else e.Add(new XElement("metadata", new XAttribute("key", key), new XAttribute("value", value)));
    }

    static XDocument Load(ZipArchive zip, string entry)
    {
        using var s = zip.GetEntry(entry)?.Open() ?? throw new InvalidDataException($"The project has no {entry}.");
        return XDocument.Load(s);
    }

    static void Save(ZipArchive zip, string entry, XDocument doc)
    {
        zip.GetEntry(entry)?.Delete();
        using var s = zip.CreateEntry(entry, CompressionLevel.Optimal).Open();
        doc.Save(s);
    }
}
