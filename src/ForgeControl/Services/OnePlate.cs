using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace ForgeControl.Services;

/// <summary>
/// Lays a generated project's objects and its prime tower out on one plate. The slicer arranges the parts before they are
/// joined, so it puts a stand on a second plate, or a big panel in the middle of the bed with no room left for the
/// tower, when everything fits on one plate.
/// </summary>
public static class OnePlate
{
    const double Gap = 6;

    /// <summary>Where a rectangle goes: its lower left corner on the bed, and whether it's turned a quarter.</summary>
    public readonly record struct Spot(double X, double Y, bool Turned);

    /// <summary>
    /// Places every rectangle on the bed, <see cref="Gap"/> apart: one spot per size, in their order, or null when they
    /// don't all fit. Only those marked <c>MayTurn</c> are turned, and only when they need it. The biggest one, the
    /// picture, sits in the middle of the bed with the others round it; when they don't fit like that, they are packed
    /// tight and the whole group is put in the middle.
    /// </summary>
    public static List<Spot>? Pack(double bedW, double bedD, IReadOnlyList<(double W, double D, bool MayTurn)> sizes) =>
        AroundBiggest(bedW, bedD, sizes) ?? Tight(bedW, bedD, sizes);

    static List<Spot>? AroundBiggest(double bedW, double bedD, IReadOnlyList<(double W, double D, bool MayTurn)> sizes)
    {
        const double edge = 5;
        if (sizes.Count == 0) return [];
        var order = Enumerable.Range(0, sizes.Count).OrderByDescending(i => sizes[i].W * sizes[i].D).ToList();
        var spots = new Spot[sizes.Count];
        var placed = new List<(double X0, double Y0, double X1, double Y1)>();
        var steps = 0;
        bool Place(int k)
        {
            if (k == order.Count) return true;
            if (++steps > 200) return false;
            var i = order[k];
            foreach (var turned in sizes[i].MayTurn ? new[] { false, true } : new[] { false })
            {
                var (w, d) = turned ? (sizes[i].D, sizes[i].W) : (sizes[i].W, sizes[i].D);
                var (midX, midY) = ((bedW - w) / 2, (bedD - d) / 2);
                var xs = k == 0 ? [midX] : placed.SelectMany(p => new[] { p.X1 + Gap, p.X0 - Gap - w, p.X0, p.X1 - w }).Append(midX).Distinct().ToList();
                var ys = k == 0 ? [midY] : placed.SelectMany(p => new[] { p.Y1 + Gap, p.Y0 - Gap - d, p.Y0, p.Y1 - d }).Append(midY).Distinct().ToList();
                foreach (var (x, y) in ys.SelectMany(y => xs.Select(x => (x, y))).OrderBy(p => Math.Pow(p.x - midX, 2) + Math.Pow(p.y - midY, 2)))
                {
                    if (x < edge - 1e-6 || y < edge - 1e-6 || x + w > bedW - edge + 1e-6 || y + d > bedD - edge + 1e-6) continue;
                    if (placed.Any(p => x < p.X1 + Gap - 1e-6 && x + w > p.X0 - Gap + 1e-6 && y < p.Y1 + Gap - 1e-6 && y + d > p.Y0 - Gap + 1e-6)) continue;
                    placed.Add((x, y, x + w, y + d));
                    spots[i] = new(x, y, turned);
                    if (Place(k + 1)) return true;
                    placed.RemoveAt(placed.Count - 1);
                }
            }
            return false;
        }
        return Place(0) ? spots.ToList() : null;
    }

    static List<Spot>? Tight(double bedW, double bedD, IReadOnlyList<(double W, double D, bool MayTurn)> sizes)
    {
        foreach (var edge in new[] { 5.0, 1.0 })   // room for a brim if there is any
        {
            var order = Enumerable.Range(0, sizes.Count).OrderByDescending(i => sizes[i].W * sizes[i].D).ToList();
            var spots = new Spot[sizes.Count];
            var placed = new List<(double X0, double Y0, double X1, double Y1)>();
            var steps = 0;
            bool Place(int k)
            {
                if (k == order.Count) return true;
                if (++steps > 20000) return false;
                var i = order[k];
                var xs = placed.Select(p => p.X1 + Gap).Prepend(edge).Distinct().ToList();
                var ys = placed.Select(p => p.Y1 + Gap).Prepend(edge).Distinct().ToList();
                foreach (var turned in sizes[i].MayTurn ? new[] { false, true } : new[] { false })
                {
                    var (w, d) = turned ? (sizes[i].D, sizes[i].W) : (sizes[i].W, sizes[i].D);
                    foreach (var (x, y) in ys.SelectMany(y => xs.Select(x => (x, y))).OrderBy(p => p.y + p.x))
                    {
                        if (x + w > bedW - edge + 1e-6 || y + d > bedD - edge + 1e-6) continue;
                        if (placed.Any(p => x < p.X1 + Gap - 1e-6 && x + w > p.X0 - Gap + 1e-6 && y < p.Y1 + Gap - 1e-6 && y + d > p.Y0 - Gap + 1e-6)) continue;
                        placed.Add((x, y, x + w, y + d));
                        spots[i] = new(x, y, turned);
                        if (Place(k + 1)) return true;
                        placed.RemoveAt(placed.Count - 1);
                    }
                }
                return false;
            }
            if (Place(0))
            {
                if (placed.Count == 0) return [];
                var dx = (bedW - placed.Min(p => p.X0) - placed.Max(p => p.X1)) / 2;
                var dy = (bedD - placed.Min(p => p.Y0) - placed.Max(p => p.Y1)) / 2;
                return spots.Select(s => s with { X = s.X + dx, Y = s.Y + dy }).ToList();
            }
        }
        return null;
    }

    /// <summary>The names of the objects that are not on the first plate.</summary>
    public static List<string> OnOtherPlates(string project)
    {
        using var zip = ZipFile.OpenRead(project);
        if (ProjectConverter.ReadText(zip, "Metadata/model_settings.config") is not { } text) return [];
        var root = XDocument.Parse(text).Root!;
        var ids = root.Elements("plate").Skip(1).SelectMany(ObjectIds).ToHashSet();
        return root.Elements("object").Where(o => ids.Contains(o.Attribute("id")?.Value ?? ""))
            .Select(o => o.Elements("metadata").FirstOrDefault(m => m.Attribute("key")?.Value == "name")?.Attribute("value")?.Value ?? "")
            .Select(n => Path.GetFileNameWithoutExtension(n)).Where(n => n.Length > 0).ToList();
    }

    /// <summary>
    /// The first plate's objects that touch another one or hang over the edge, smallest first. The slicer lays the parts
    /// out one by one; joined into one object they cover other ground, where it may have put a stand.
    /// </summary>
    public static List<string> Touching(string project, JsonObject machine)
    {
        const double room = 2;
        var bed = ProjectConverter.Bed(machine["printable_area"]) ?? (0, 0, 270, 270);
        using var zip = ZipFile.OpenRead(project);
        var on = ProjectConverter.PlateObjects(zip, 0, bed);
        return on.Where((o, i) => o.X0 < bed.X - 0.01 || o.Y0 < bed.Y - 0.01 || o.X1 > bed.X + bed.W + 0.01 || o.Y1 > bed.Y + bed.D + 0.01
                || on.Where((_, j) => j != i).Any(p => o.X0 < p.X1 + room && o.X1 > p.X0 - room && o.Y0 < p.Y1 + room && o.Y1 > p.Y0 - room))
            .OrderBy(o => (o.X1 - o.X0) * (o.Y1 - o.Y0)).Select(o => o.Id).ToList();
    }

    /// <summary>Moves one object of a one-plate project to a second plate, in its middle. False when it isn't that simple.</summary>
    public static bool SetAside(string project, JsonObject machine, string id)
    {
        var bed = ProjectConverter.Bed(machine["printable_area"]) ?? (0, 0, 270, 270);
        string model, settings;
        (string Id, double X0, double Y0, double X1, double Y1) box;
        using (var zip = ZipFile.OpenRead(project))
        {
            model = ProjectConverter.ReadText(zip, "3D/3dmodel.model") ?? "";
            settings = ProjectConverter.ReadText(zip, "Metadata/model_settings.config") ?? "";
            var on = ProjectConverter.PlateObjects(zip, 0, bed);
            if (on.Count < 2 || on.Count(o => o.Id == id) != 1) return false;
            box = on.First(o => o.Id == id);
        }
        var doc = XDocument.Parse(settings);
        if (doc.Root!.Elements("plate").ToList() is not [var plate]) return false;
        var instances = plate.Elements("model_instance").Where(i => i.Elements("metadata")
            .Any(m => m.Attribute("key")?.Value == "object_id" && m.Attribute("value")?.Value == id)).ToList();
        if (instances.Count != 1) return false;
        instances[0].Remove();
        static XElement Meta(string key, string value) => new("metadata", new XAttribute("key", key), new XAttribute("value", value));
        plate.AddAfterSelf(new XElement("plate", Meta("plater_id", "2"), Meta("plater_name", ""), Meta("locked", "false"), instances[0]));

        var (cx, cy) = ProjectConverter.PlateCorner(1, 2, bed);
        var (dx, dy) = (cx + bed.W / 2 - (box.X0 + box.X1) / 2, cy + bed.D / 2 - (box.Y0 + box.Y1) / 2);
        model = Regex.Replace(model, $@"(<item\b[^>]*\bobjectid=""{id}""[^>]*\btransform="")([^""]+)", m =>
        {
            var t = m.Groups[2].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            if (t.Length != 12) return m.Value;
            t[9] += dx;
            t[10] += dy;
            return m.Groups[1].Value + string.Join(' ', t.Select(v => v.ToString("0.######", CultureInfo.InvariantCulture)));
        });
        ProjectConverter.ReplaceEntry(project, "3D/3dmodel.model", Encoding.UTF8.GetBytes(model));
        ProjectConverter.ReplaceEntry(project, "Metadata/model_settings.config", Encoding.UTF8.GetBytes(doc.Declaration + "\n" + doc));
        return true;
    }

    /// <summary>
    /// The room for the tower with its brim. Its depth depends on how much it purges, so each attempt allows more. One with
    /// ribs comes out wider than its set width (about 58 mm for 30 mm), and the slicer pushes it back onto the bed, and
    /// into the model, when that isn't allowed for.
    /// </summary>
    internal static (double W, double D, bool MayTurn) TowerSize(double width, double brim, bool ribs, int attempt) =>
        ((ribs ? Math.Max(width, 50) : width) + 2 * brim, 40 + 20 * attempt + 2 * brim, false);

    /// <summary>
    /// Deals three or more objects that don't all fit on one plate with the prime tower over as many plates as it takes, each
    /// with room for its own tower: the slicer fills a plate first and only then finds the tower has no place. False, with
    /// nothing changed, when they do fit, when there is no tower, or when one doesn't fit even by itself.
    /// </summary>
    public static bool Spread(string project, JsonObject machine)
    {
        var bed = ProjectConverter.Bed(machine["printable_area"]) ?? (0, 0, 270, 270);
        JsonObject cfg;
        string model, settings;
        var objects = new List<(string Id, double X0, double Y0, double X1, double Y1)>();
        using (var zip = ZipFile.OpenRead(project))
        {
            cfg = ProjectConverter.ReadJson(zip, "Metadata/project_settings.config") ?? new JsonObject();
            model = ProjectConverter.ReadText(zip, "3D/3dmodel.model") ?? "";
            settings = ProjectConverter.ReadText(zip, "Metadata/model_settings.config") ?? "";
            var count = Math.Max(1, Regex.Matches(settings, "<plate>").Count);
            for (var p = 0; p < count; p++)
            {
                var (cx, cy) = ProjectConverter.PlateCorner(p, count, bed);
                objects.AddRange(ProjectConverter.PlateObjects(zip, p, bed).Select(o => (o.Id, o.X0 + cx - bed.X, o.Y0 + cy - bed.Y, o.X1 + cx - bed.X, o.Y1 + cy - bed.Y)));
            }
        }
        if (objects.Count < 3 || objects.Select(o => o.Id).Distinct().Count() != objects.Count) return false;
        if (ProjectConverter.Arr(cfg["filament_settings_id"]).Count < 2 || ProjectConverter.Arr(cfg["enable_prime_tower"]).FirstOrDefault() == "0") return false;
        double Num(string key, double fallback) => ProjectConverter.Arr(cfg[key]).FirstOrDefault() is { } s
            && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : fallback;
        var brim = Num("prime_tower_brim_width", 3);
        var tower = TowerSize(Num("prime_tower_width", 35), brim, ProjectConverter.Arr(cfg["wipe_tower_wall_type"]).FirstOrDefault() == "rib", 1);

        List<Spot>? Lay(IEnumerable<int> which) => Pack(bed.W, bed.D, [.. which.Select(i => (objects[i].X1 - objects[i].X0, objects[i].Y1 - objects[i].Y0, false)), tower]);
        var left = Enumerable.Range(0, objects.Count).ToList();
        if (Lay(left) != null) return false;
        var plates = new List<(List<int> On, List<Spot> Spots)>();
        while (left.Count > 0)
        {
            var on = new List<int>();
            List<Spot>? spots = null;
            foreach (var i in left)
                if (Lay(on.Append(i)) is { } with) { on.Add(i); spots = with; }
            if (spots == null) return false;
            plates.Add((on, spots));
            left.RemoveAll(on.Contains);
        }

        static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        var moves = new Dictionary<string, (double Dx, double Dy)>();
        for (var p = 0; p < plates.Count; p++)
        {
            var (cx, cy) = ProjectConverter.PlateCorner(p, plates.Count, bed);
            for (var k = 0; k < plates[p].On.Count; k++)
            {
                var o = objects[plates[p].On[k]];
                moves[o.Id] = (cx + plates[p].Spots[k].X - o.X0, cy + plates[p].Spots[k].Y - o.Y0);
            }
        }
        model = Regex.Replace(model, @"<item\b[^>]*>", item =>
        {
            var t = Regex.Match(item.Value, @"transform=""([^""]+)""");
            if (!t.Success || !moves.TryGetValue(Regex.Match(item.Value, @"objectid=""(\d+)""").Groups[1].Value, out var by)) return item.Value;
            var m = t.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            if (m.Length != 12) return item.Value;
            (m[9], m[10]) = (m[9] + by.Dx, m[10] + by.Dy);
            return item.Value.Replace(t.Value, $"transform=\"{string.Join(' ', m.Select(F))}\"");
        });

        var doc = XDocument.Parse(settings);
        var old = doc.Root!.Elements("plate").ToList();
        var instances = old.SelectMany(p => p.Elements("model_instance")).ToList();
        string IdOf(XElement i) => i.Elements("metadata").FirstOrDefault(m => m.Attribute("key")?.Value == "object_id")?.Attribute("value")?.Value ?? "";
        if (old.Count == 0 || moves.Keys.Any(id => instances.Count(i => IdOf(i) == id) != 1)) return false;
        static XElement Meta(string key, string value) => new("metadata", new XAttribute("key", key), new XAttribute("value", value));
        foreach (var i in instances) i.Remove();
        while (old.Count < plates.Count)
        {
            var extra = new XElement("plate", Meta("plater_id", $"{old.Count + 1}"), Meta("plater_name", ""), Meta("locked", "false"));
            old[^1].AddAfterSelf(extra);
            old.Add(extra);
        }
        for (var p = old.Count - 1; p >= plates.Count; p--) old[p].Remove();
        for (var p = 0; p < plates.Count; p++) old[p].Add(plates[p].On.Select(i => instances.First(x => IdOf(x) == objects[i].Id)));

        JsonArray PerPlate(Func<Spot, double> at) => new(plates.Select(p => (JsonNode?)JsonValue.Create(F(at(p.Spots[^1])))).ToArray());
        cfg["wipe_tower_x"] = PerPlate(s => bed.X + s.X + brim);
        cfg["wipe_tower_y"] = PerPlate(s => bed.Y + s.Y + brim);
        ProjectConverter.ReplaceEntry(project, "3D/3dmodel.model", Encoding.UTF8.GetBytes(model));
        ProjectConverter.ReplaceEntry(project, "Metadata/model_settings.config", Encoding.UTF8.GetBytes(doc.Declaration + "\n" + doc));
        ProjectConverter.ReplaceEntry(project, "Metadata/project_settings.config",
            Encoding.UTF8.GetBytes(cfg.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
        return true;
    }

    static IEnumerable<string> ObjectIds(XElement plate) => plate.Elements("model_instance").SelectMany(i => i.Elements("metadata"))
        .Where(m => m.Attribute("key")?.Value == "object_id").Select(m => m.Attribute("value")?.Value ?? "");

    /// <summary>
    /// Puts all the project's objects on its first plate, clear of each other and of the prime tower (when it has more
    /// than one filament). False, with nothing changed, when they don't all fit. Each further <paramref name="attempt"/>
    /// allows for a deeper tower.
    /// </summary>
    public static bool Fit(string project, JsonObject machine, int attempt = 1, bool firstPlateOnly = false)
    {
        var bed = ProjectConverter.Bed(machine["printable_area"]) ?? (0, 0, 270, 270);
        JsonObject cfg;
        string model, settings;
        var objects = new List<(string Id, double X0, double Y0, double X1, double Y1)>();   // on the slicer's whole field of plates
        using (var zip = ZipFile.OpenRead(project))
        {
            cfg = ProjectConverter.ReadJson(zip, "Metadata/project_settings.config") ?? new JsonObject();
            model = ProjectConverter.ReadText(zip, "3D/3dmodel.model") ?? "";
            settings = ProjectConverter.ReadText(zip, "Metadata/model_settings.config") ?? "";
            var plates = Math.Max(1, Regex.Matches(settings, "<plate>").Count);
            for (var p = 0; p < (firstPlateOnly ? 1 : plates); p++)
            {
                var (cx, cy) = ProjectConverter.PlateCorner(p, plates, bed);
                objects.AddRange(ProjectConverter.PlateObjects(zip, p, bed).Select(o =>
                    (o.Id, o.X0 + cx - bed.X, o.Y0 + cy - bed.Y, o.X1 + cx - bed.X, o.Y1 + cy - bed.Y)));
            }
        }
        // Several copies of one object, or none: leave it to the slicer.
        if (objects.Count == 0 || objects.Select(o => o.Id).Distinct().Count() != objects.Count) return false;

        double Num(string key, double fallback) => ProjectConverter.Arr(cfg[key]).FirstOrDefault() is { } s
            && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : fallback;
        var filaments = ProjectConverter.Arr(cfg["filament_settings_id"]).Count;
        var tower = filaments > 1 && ProjectConverter.Arr(cfg["enable_prime_tower"]).FirstOrDefault() != "0";
        var brim = Num("prime_tower_brim_width", 3);
        var biggest = objects.MaxBy(o => (o.X1 - o.X0) * (o.Y1 - o.Y0)).Id;
        var sizes = objects.Select(o => (o.X1 - o.X0, o.Y1 - o.Y0, o.Id != biggest)).ToList();
        if (tower) sizes.Add(TowerSize(Num("prime_tower_width", 35), brim, ProjectConverter.Arr(cfg["wipe_tower_wall_type"]).FirstOrDefault() == "rib", attempt));
        if (Pack(bed.W, bed.D, sizes) is not { } spots) return false;

        var at = objects.Select((o, i) => (o, Spot: spots[i])).ToDictionary(x => x.o.Id);
        static string F(double v) => v.ToString("0.######", CultureInfo.InvariantCulture);
        model = Regex.Replace(model, @"<item\b[^>]*>", item =>
        {
            var id = Regex.Match(item.Value, @"objectid=""(\d+)""").Groups[1].Value;
            var t = Regex.Match(item.Value, @"transform=""([^""]+)""");
            if (!t.Success || !at.TryGetValue(id, out var a)) return item.Value;
            var m = t.Groups[1].Value.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture)).ToArray();
            if (m.Length != 12) return item.Value;
            var (left, low) = (a.o.X0 - m[9], a.o.Y0 - m[10]);   // the box's corner, seen from the object's own origin
            if (a.Spot.Turned)
            {
                (left, low) = (-(a.o.Y1 - m[10]), a.o.X0 - m[9]);
                for (var r = 0; r < 9; r += 3) (m[r], m[r + 1]) = (-m[r + 1], m[r]);
            }
            m[9] = bed.X + a.Spot.X - left;
            m[10] = bed.Y + a.Spot.Y - low;
            return item.Value.Replace(t.Value, $"transform=\"{string.Join(' ', m.Select(F))}\"");
        });
        ProjectConverter.ReplaceEntry(project, "3D/3dmodel.model", Encoding.UTF8.GetBytes(model));

        if (!firstPlateOnly)
        {
            var doc = XDocument.Parse(settings);
            var plates = doc.Root!.Elements("plate").ToList();
            foreach (var extra in plates.Skip(1))
            {
                foreach (var instance in extra.Elements("model_instance").ToList()) { instance.Remove(); plates[0].Add(instance); }
                extra.Remove();
            }
            if (plates.Count > 1) ProjectConverter.ReplaceEntry(project, "Metadata/model_settings.config", Encoding.UTF8.GetBytes(doc.Declaration + "\n" + doc));
        }
        if (tower)
        {
            // One entry per plate; the others keep theirs.
            JsonArray Set(string key, double value) => new(ProjectConverter.Arr(cfg[key]).Skip(1).Prepend(F(value)).Select(v => (JsonNode?)JsonValue.Create(v)).ToArray());
            cfg["wipe_tower_x"] = Set("wipe_tower_x", bed.X + spots[^1].X + brim);
            cfg["wipe_tower_y"] = Set("wipe_tower_y", bed.Y + spots[^1].Y + brim);
            ProjectConverter.ReplaceEntry(project, "Metadata/project_settings.config",
                Encoding.UTF8.GetBytes(cfg.ToJsonString(new JsonSerializerOptions { WriteIndented = true })));
        }
        return true;
    }
}
