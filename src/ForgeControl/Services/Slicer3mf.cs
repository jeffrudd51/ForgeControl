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
    /// </summary>
    public static void JoinAsParts(string file, Func<string, string> groupFor, Func<string, int> extruderFor)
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
            Join(model, settings, group.OrderBy(x => onFirst.Contains(x.Obj.Attribute("id")?.Value) ? 0 : 1).Select(x => x.Obj).ToList(), cfgObjects, extruderFor, file);
        // Parts laid out apart can land on a plate of their own (two 150 mm parts don't fit side by side): once they are
        // joined, that plate is empty, and the slicer refuses to slice an empty plate.
        foreach (var plate in settings.Root!.Elements("plate").Skip(1).Where(p => !p.Elements("model_instance").Any()).ToList()) plate.Remove();

        Save(zip, "3D/3dmodel.model", model);
        Save(zip, "Metadata/model_settings.config", settings);
    }

    static void Join(XDocument model, XDocument settings, List<XElement> objects, List<XElement> cfgObjects, Func<string, int> extruderFor, string file)
    {
        var keep = objects[0];
        var keepId = keep.Attribute("id")!.Value;
        var build = model.Root!.Element(Core + "build")!;
        var keepCfg = cfgObjects.First(o => o.Attribute("id")!.Value == keepId);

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

        // Each part's filament; the object takes the first part's (a one-part object is listed with the object's).
        string? first = null;
        foreach (var part in keepCfg.Elements("part"))
        {
            var name = part.Elements("metadata").FirstOrDefault(m => m.Attribute("key")?.Value == "name")?.Attribute("value")?.Value ?? "";
            var ext = Math.Max(1, extruderFor(name)).ToString();
            first ??= ext;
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
