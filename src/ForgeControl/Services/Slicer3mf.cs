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
        foreach (var group in objects.GroupBy(x => groupFor(NameOf(x.Cfg!))))
            Join(model, settings, group.Select(x => x.Obj).ToList(), cfgObjects, extruderFor, file);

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
