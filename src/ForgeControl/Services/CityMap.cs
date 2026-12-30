using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// The buildings, streets, water, grass and trees round a place. The map comes from OpenStreetMap when the user asks for a
/// place, with the buildings and heights it hasn't got from Overture Maps (<see cref="OvertureBuildings"/>), and is
/// credited where it is shown. <see cref="MapModel"/> makes the model.
/// </summary>
public static class CityMap
{
    public const string Credit = "Map data © OpenStreetMap contributors, " + OvertureBuildings.Credit;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };

    /// <summary>A shape on the map in metres from the middle (X east, Y north): its outlines, holes among them.</summary>
    /// <param name="Known">The map gives its height; otherwise it is a guess.</param>
    /// <param name="Part">A piece of a building that is already counted (a tower's steps).</param>
    /// <param name="RoofHigh">How much of the height is its roof, or 0.</param>
    /// <param name="Facing">The field that stands on one side only look at.</param>
    public sealed record Building(List<List<Point>> Rings, double Height, bool Known = true, bool Part = false,
                                  MapRoofs.Top Roof = MapRoofs.Top.Flat, double RoofHigh = 0, List<Point>? Facing = null);
    public sealed record Street(List<Point> Line, double Wide);

    /// <summary>The map round a place, <paramref name="Meters"/> across.</summary>
    public sealed record Area(string Name, double Meters, List<Building> Buildings, List<Street> Streets, List<List<List<Point>>> Water)
    {
        /// <summary>Parks, grass, fields and woods; the woods again by themselves, to stand trees in.</summary>
        public List<List<List<Point>>> Green { get; } = new();
        public List<List<List<Point>>> Woods { get; } = new();
        /// <summary>Rivers and streams the map has as a line.</summary>
        public List<Street> Rivers { get; } = new();
        public List<Point> Trees { get; } = new();
        public List<MapRoofs.Pitch> Pitches { get; } = new();
    }

    // ---- the map ------------------------------------------------------------------------------------

    /// <summary>Finds a place from "latitude, longitude" or a name looked up on OpenStreetMap.</summary>
    public static async Task<(double Lat, double Lon)> LocateAsync(string place, IProgress<string>? status, CancellationToken ct)
    {
        place = place.Trim();
        if (place.Length == 0) throw new InvalidOperationException("Type a place: an address, a town, or a latitude and longitude.");
        if (Coordinates(place) is { } at) return at;
        status?.Report("Finding the place…");
        using var found = JsonDocument.Parse(await Get(new(HttpMethod.Get, "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=1&q=" + Uri.EscapeDataString(place)), ct));
        if (found.RootElement.GetArrayLength() == 0) throw new InvalidOperationException("OpenStreetMap doesn't know that place. Try adding the town or the country.");
        var hit = found.RootElement[0];
        return (double.Parse(hit.GetProperty("lat").GetString()!, Inv), double.Parse(hit.GetProperty("lon").GetString()!, Inv));
    }

    /// <summary>The same, with how many metres across the place is on the map (0: a spot).</summary>
    public static async Task<(double Lat, double Lon, double Meters)> LocateAreaAsync(string place, CancellationToken ct)
    {
        place = place.Trim();
        if (place.Length == 0) throw new InvalidOperationException("Type a place: an address, a town, or a latitude and longitude.");
        if (Coordinates(place) is { } at) return (at.Lat, at.Lon, 0);
        using var found = JsonDocument.Parse(await Get(new(HttpMethod.Get, "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=1&q=" + Uri.EscapeDataString(place)), ct));
        if (found.RootElement.GetArrayLength() == 0) throw new InvalidOperationException("OpenStreetMap doesn't know that place. Try adding the town or the country.");
        var hit = found.RootElement[0];
        double lat = double.Parse(hit.GetProperty("lat").GetString()!, Inv), lon = double.Parse(hit.GetProperty("lon").GetString()!, Inv), wide = 0;
        if (hit.TryGetProperty("boundingbox", out var b) && b.GetArrayLength() == 4)
        {
            var v = b.EnumerateArray().Select(x => double.Parse(x.GetString()!, Inv)).ToList();   // south, north, west, east
            wide = Math.Max((v[1] - v[0]) * PerDegree, (v[3] - v[2]) * PerDegree * Math.Cos(lat * Math.PI / 180));
        }
        // A peak is a spot on the map: show the mountain it is on.
        if (hit.TryGetProperty("type", out var kind) && kind.GetString() is "peak" or "volcano") wide = Math.Max(wide, 10_000);
        return (lat, lon, wide);
    }

    /// <summary>Finds a place (an address, a name, or "latitude, longitude") and gets the map round it.</summary>
    public static async Task<Area> FetchAsync(string place, double meters, IProgress<string>? status, CancellationToken ct)
    {
        place = place.Trim();
        if (place.Length == 0) throw new InvalidOperationException("Type a place: an address, a town, or a latitude and longitude.");
        var (lat, lon) = await LocateAsync(place, status, ct);
        var area = await FetchAtAsync(lat, lon, meters, place, status, ct);
        if (area.Buildings.Count + area.Streets.Count == 0)
            throw new InvalidOperationException("The map is empty there. Try a place in a town, or show more of it.");
        return area;
    }

    /// <summary>Up to this many metres across, every building and street is asked for; past it, only what a print that small can show.</summary>
    public const double Everything = 3000, WithBuildings = 6000, WithSmallRoads = 14000;

    /// <summary>The map round a spot, any size; it may be empty.</summary>
    public static async Task<Area> FetchAtAsync(double lat, double lon, double meters, string name, IProgress<string>? status, CancellationToken ct)
    {
        status?.Report("Getting the map… (up to a minute)");
        double dy = meters / 2 / PerDegree, dx = dy / Math.Cos(lat * Math.PI / 180);
        var box = string.Format(Inv, "{0:0.#######},{1:0.#######},{2:0.#######},{3:0.#######}", lat - dy, lon - dx, lat + dy, lon + dx);
        var ask = $"[out:json][timeout:60][bbox:{box}];(" + (meters <= Everything
            ? "way[building];relation[building][type=multipolygon];way[\"building:part\"];relation[\"building:part\"];way[highway];" +
              "way[natural];relation[natural][type=multipolygon];way[waterway];relation[waterway=riverbank];node[natural=tree];" +
              "way[leisure];relation[leisure][type=multipolygon];way[landuse];relation[landuse][type=multipolygon];"
            : meters <= WithSmallRoads
            ? $"way[highway~\"^(motorway|trunk|primary|secondary|tertiary{(meters <= WithBuildings ? "|residential|unclassified" : "")})(_link)?$\"];" +
              "way[natural~\"^(water|coastline)$\"];relation[natural=water][type=multipolygon];way[waterway~\"^(river|canal)$\"];relation[waterway=riverbank];"
            : "way[highway~\"^(motorway|trunk|primary)$\"];way[natural=coastline];relation[natural=water][type=multipolygon];way[waterway=river];") + ");out geom qt;";
        var json = "";
        for (var wait = 10; json.Length == 0; wait *= 2)
            try
            {
                json = await Get(new(HttpMethod.Post, "https://overpass-api.de/api/interpreter")
                    { Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["data"] = ask }) }, ct);
            }
            catch (BusyException) when (wait <= 40)
            {
                // It is free and shared, and asks to be tried again after a wait that doubles.
                status?.Report($"OpenStreetMap's free map server is busy. Trying again in {wait} seconds…");
                await Task.Delay(TimeSpan.FromSeconds(wait), ct);
            }
        var area = await Task.Run(() => Parse(json, name, lat, lon, meters), ct);
        if (meters > WithBuildings) return area;
        status?.Report("Getting more buildings and their heights…");
        try
        {
            var more = await OvertureBuildings.FetchAsync(lat, lon, meters, ct);
            await Task.Run(() => AddBuildings(area, more), ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { Log.Warn("City map: no buildings from Overture Maps, so only OpenStreetMap's", e); }
        return area;
    }

    sealed class BusyException() : InvalidOperationException("OpenStreetMap's free map server is busy. Try again in a few minutes.");

    static async Task<string> Get(HttpRequestMessage request, CancellationToken ct)
    {
        request.Headers.UserAgent.ParseAdd("ForgeControl");
        HttpResponseMessage answer;
        try { answer = await Http.SendAsync(request, ct); }
        catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("OpenStreetMap didn't answer. Check the internet connection, or try again in a minute.", e);
        }
        using (answer)
        {
            if (answer.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout or HttpStatusCode.ServiceUnavailable)
                throw new BusyException();
            if (!answer.IsSuccessStatusCode) throw new InvalidOperationException($"OpenStreetMap refused the request ({(int)answer.StatusCode}).");
            return await answer.Content.ReadAsStringAsync(ct);
        }
    }

    internal static (double Lat, double Lon)? Coordinates(string text)
    {
        var p = text.Split(',', StringSplitOptions.TrimEntries);
        return p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, Inv, out var lat) && double.TryParse(p[1], NumberStyles.Float, Inv, out var lon)
               && Math.Abs(lat) <= 85 && Math.Abs(lon) <= 180 ? (lat, lon) : null;
    }

    internal const double PerDegree = 111_195;

    /// <summary>Reads the map server's answer.</summary>
    public static Area Parse(string json, string name, double lat, double lon, double meters)
    {
        var east = PerDegree * Math.Cos(lat * Math.PI / 180);
        var area = new Area(name, meters, new(), new(), new());
        using var doc = JsonDocument.Parse(json);
        List<Point> Line(JsonElement way) => !way.TryGetProperty("geometry", out var g) ? new() : g.EnumerateArray()
            .Where(p => p.ValueKind == JsonValueKind.Object)
            .Select(p => new Point((p.GetProperty("lon").GetDouble() - lon) * east, (p.GetProperty("lat").GetDouble() - lat) * PerDegree)).ToList();
        var coast = new List<List<Point>>();
        var towers = new List<Building>();
        var stadiums = new List<int>();
        var grounds = new List<List<Point>>();
        foreach (var e in doc.RootElement.GetProperty("elements").EnumerateArray())
        {
            if (!e.TryGetProperty("tags", out var tags)) continue;
            if (e.GetProperty("type").GetString() == "node")
            {
                area.Trees.Add(new((e.GetProperty("lon").GetDouble() - lon) * east, (e.GetProperty("lat").GetDouble() - lat) * PerDegree));
                continue;
            }
            string Tag(string key) => tags.TryGetProperty(key, out var v) ? v.GetString() ?? "" : "";
            var rings = e.GetProperty("type").GetString() == "way"
                ? new List<List<Point>> { Line(e) }
                : !e.TryGetProperty("members", out var members) ? new()
                : Rings(members.EnumerateArray().Where(m => m.GetProperty("type").GetString() == "way").Select(Line).ToList());
            rings.RemoveAll(r => r.Count < 2);
            if (rings.Count == 0) continue;
            if (Tag("leisure") == "stadium") grounds.AddRange(rings.Where(r => r.Count > 3));
            if (Tag("building") is { Length: > 0 } kind)
            {
                if (kind == "no" || Tag("location") == "underground") continue;
                rings.RemoveAll(r => r.Count < 4);
                if (rings.Count == 0) continue;
                if (kind is "stadium" or "grandstand" || Tag("leisure") == "stadium") stadiums.Add(area.Buildings.Count);
                area.Buildings.Add(new(rings, HeightOf(kind, Tag("height"), Tag("building:levels")), Tag("height") + Tag("building:levels") != "",
                    Roof: MapRoofs.Named(Tag("roof:shape")), RoofHigh: Number(Tag("roof:height"))));
            }
            else if (Tag("building:part") is { Length: > 0 } part)
            {
                rings.RemoveAll(r => r.Count < 4);
                if (part != "no" && rings.Count > 0 && Tag("height") + Tag("building:levels") != "")
                    towers.Add(new(rings, HeightOf(part, Tag("height"), Tag("building:levels")), Part: true,
                        Roof: MapRoofs.Named(Tag("roof:shape")), RoofHigh: Number(Tag("roof:height"))));
            }
            else if (Tag("highway") is { Length: > 0 } road)
            {
                if (Tag("tunnel") is "" or "no" && Tag("area") != "yes" && WidthOf(road) is > 0 and var wide) area.Streets.Add(new(rings[0], wide));
            }
            else if (Tag("natural") == "coastline") coast.AddRange(rings);
            else if (Tag("waterway") is { Length: > 0 } flow && flow != "riverbank")
            {
                var wide = flow switch { "river" => 14.0, "canal" => 9, "stream" => 3, _ => 0 };
                if (wide > 0 && Tag("tunnel") is "" or "no") area.Rivers.Add(new(rings[0], wide));
            }
            else
            {
                rings.RemoveAll(r => r.Count < 4);
                if (rings.Count == 0) continue;
                if (Tag("natural") == "water" || Tag("waterway") == "riverbank") { area.Water.Add(rings); continue; }
                if (Tag("leisure") == "pitch") area.Pitches.AddRange(rings.Select(r => new MapRoofs.Pitch(r, MapRoofs.Played(Tag("sport")))));
                var wood = Tag("natural") == "wood" || Tag("landuse") == "forest";
                if (wood) area.Woods.Add(rings);
                if (wood || Tag("natural") is "scrub" or "grassland" or "heath" or "wetland"
                    || Tag("leisure") is "park" or "garden" or "pitch" or "golf_course" or "playground" or "dog_park" or "common"
                    || Tag("landuse") is "grass" or "meadow" or "recreation_ground" or "village_green" or "cemetery" or "orchard" or "vineyard" or "farmland" or "allotments")
                    area.Green.Add(rings);
            }
        }
        if (Sea(coast, meters / 2) is { Count: > 0 } sea) area.Water.Add(sea);
        MapRoofs.FindStands(area, stadiums, grounds, towers);
        AddTowers(area, towers);
        return area;
    }

    static double Size(List<List<Point>> rings) => rings.Max(r => Math.Abs(Signed(r)));
    internal static double Signed(List<Point> r)
    {
        double a = 0;
        for (var i = 0; i < r.Count; i++) a += r[i].X * r[(i + 1) % r.Count].Y - r[(i + 1) % r.Count].X * r[i].Y;
        return a / 2;
    }
    internal static Rect Bounds(List<List<Point>> rings)
    {
        double x0 = double.MaxValue, y0 = x0, x1 = double.MinValue, y1 = x1;
        foreach (var r in rings) foreach (var p in r) (x0, y0, x1, y1) = (Math.Min(x0, p.X), Math.Min(y0, p.Y), Math.Max(x1, p.X), Math.Max(y1, p.Y));
        return new(new Point(x0, y0), new Point(x1, y1));
    }
    static Point Middle(List<List<Point>> rings)
    {
        var r = rings.MaxBy(r => Math.Abs(Signed(r)))!;
        return new(r.Average(p => p.X), r.Average(p => p.Y));
    }
    internal static bool Inside(List<List<Point>> rings, Point at)
    {
        var inside = false;
        foreach (var r in rings)
            for (int i = 0, j = r.Count - 1; i < r.Count; j = i++)
                if (r[i].Y > at.Y != r[j].Y > at.Y && at.X < (r[j].X - r[i].X) * (at.Y - r[i].Y) / (r[j].Y - r[i].Y) + r[i].X) inside = !inside;
        return inside;
    }

    /// <summary>
    /// A building the map also has in pieces, each with its own height, is those pieces: its outline goes down to the
    /// lowest of them, so a tower keeps its steps. Pieces that leave much of it uncovered only add to it.
    /// </summary>
    static void AddTowers(Area area, List<Building> towers)
    {
        if (towers.Count == 0) return;
        var at = towers.Select(t => (Tower: t, Middle: Middle(t.Rings))).ToList();
        for (var i = 0; i < area.Buildings.Count; i++)
        {
            var b = area.Buildings[i];
            var box = Bounds(b.Rings);
            var mine = at.Where(t => box.Contains(t.Middle) && Inside(b.Rings, t.Middle)).Select(t => t.Tower).ToList();
            if (mine.Count > 0 && mine.Sum(t => Size(t.Rings)) > Size(b.Rings) * 0.7)
                area.Buildings[i] = b with { Height = Math.Min(mine.Min(t => t.Height), b.Known ? b.Height : 1e9), Known = true };
        }
        area.Buildings.AddRange(towers);
    }

    /// <summary>Adds the buildings the map hasn't got, and the heights of those it has without one.</summary>
    internal static void AddBuildings(Area area, IReadOnlyList<OvertureBuildings.Found> more)
    {
        var have = area.Buildings.Select((b, i) => (Index: i, b.Rings, Box: Bounds(b.Rings), Middle: Middle(b.Rings))).Where(b => !area.Buildings[b.Index].Part).ToList();
        foreach (var m in more)
        {
            var box = Bounds(m.Rings);
            var middle = Middle(m.Rings);
            var same = false;
            foreach (var h in have)
            {
                if (!h.Box.IntersectsWith(box)) continue;
                var both = Rect.Intersect(h.Box, box);
                double shared = both.Width * both.Height, all = h.Box.Width * h.Box.Height + box.Width * box.Height - shared;
                // A big one that the edge of a tile cut in two has its middle elsewhere, but lies on the same outline.
                if (shared < all * 0.5 && !Inside(h.Rings, middle) && !Inside(m.Rings, h.Middle)
                    && m.Rings.SelectMany(r => r).Count(p => Inside(h.Rings, p) || MapRoofs.Away(h.Rings, p) < 2) < 0.8 * m.Rings.Sum(r => r.Count)) continue;
                same = true;
                if (!area.Buildings[h.Index].Known && m.Height > 0) area.Buildings[h.Index] = area.Buildings[h.Index] with { Height = Math.Clamp(m.Height, 2.5, 900), Known = true };
            }
            // The tiles reach past the map.
            if (!same && Math.Abs(middle.X) < area.Meters / 2 && Math.Abs(middle.Y) < area.Meters / 2) area.Buildings.Add(new(m.Rings, m.Height > 0 ? Math.Clamp(m.Height, 2.5, 900) : Size(m.Rings) < 60 ? 3.5 : 7, m.Height > 0));
        }
    }

    /// <summary>
    /// The sea on a square map, <paramref name="half"/> metres from its middle to each edge, from the pieces of coastline
    /// there (which always have the sea on their right). Islands come as rings of their own inside it.
    /// </summary>
    internal static List<List<Point>> Sea(List<List<Point>> coast, double half)
    {
        static bool Same(Point a, Point b) => (a - b).LengthSquared < 0.01;
        // End to start, keeping the way each one runs.
        var pieces = coast.Where(c => c.Count > 1).Select(c => c.ToList()).ToList();
        for (var i = 0; i < pieces.Count; i++)
            for (var j = 0; j < pieces.Count && !Same(pieces[i][0], pieces[i][^1]); j++)
                if (j != i && Same(pieces[i][^1], pieces[j][0]))
                {
                    pieces[i].AddRange(pieces[j].Skip(1));
                    pieces.RemoveAt(j);
                    if (j < i) i--;
                    j = -1;
                }
        // The stretches of coast on the map, each from the edge it comes in at to the edge it leaves by.
        var loops = new List<List<Point>>();
        var runs = new List<(double In, double Out, List<Point> Line)>();
        double Edge(Point p) =>   // how far round the edge, against the clock from the bottom left corner: 0 to 4
            Math.Abs(p.Y + half) < 1e-6 * half ? (p.X + half) / (2 * half) : Math.Abs(p.X - half) < 1e-6 * half ? 1 + (p.Y + half) / (2 * half)
            : Math.Abs(p.Y - half) < 1e-6 * half ? 2 + (half - p.X) / (2 * half) : 3 + (half - p.Y) / (2 * half);
        foreach (var piece in pieces)
        {
            var closed = Same(piece[0], piece[^1]);
            if (closed && piece.All(p => Math.Abs(p.X) < half && Math.Abs(p.Y) < half)) { loops.Add(piece); continue; }
            var line = piece;
            if (closed)
            {
                // Start outside, so no stretch is cut in two.
                var from = piece.FindIndex(p => Math.Abs(p.X) >= half || Math.Abs(p.Y) >= half);
                line = piece.Skip(from).Concat(piece.Skip(1).Take(from)).ToList();
            }
            List<Point>? run = null;
            for (var i = 0; i + 1 < line.Count; i++)
            {
                var (a, d) = (line[i], line[i + 1] - line[i]);
                double t0 = 0, t1 = 1;
                bool Side(double p, double q)
                {
                    if (Math.Abs(p) < 1e-12) return q >= 0;
                    var t = q / p;
                    if (p < 0) t0 = Math.Max(t0, t); else t1 = Math.Min(t1, t);
                    return t0 < t1;
                }
                if (!(Side(-d.X, a.X + half) && Side(d.X, half - a.X) && Side(-d.Y, a.Y + half) && Side(d.Y, half - a.Y))) { run = null; continue; }
                if (t0 > 0) run = [a + d * t0];
                else if (i == 0) run = null;   // it starts in the middle of the map: a piece is missing
                run?.Add(a + d * t1);
                if (t1 >= 1 || run == null) continue;
                runs.Add((Edge(run[0]), Edge(run[^1]), run));
                run = null;
            }
        }
        var sea = new List<List<Point>>();
        var left = runs.ToList();
        while (left.Count > 0)
        {
            var first = left[0];
            var ring = new List<Point>();
            for (var now = first; ;)
            {
                left.Remove(now);
                ring.AddRange(now.Line);
                // With the clock along the edge to the next stretch, which may be the first one again.
                double Ahead(double t) => ((now.Out - t) % 4 + 4) % 4;
                var next = left.Append(first).MinBy(r => Ahead(r.In));
                for (double way = Ahead(next.In), c = Math.Ceiling(now.Out) - 1; Ahead(((c % 4) + 4) % 4) is var far && far < way && now.Out - c <= 4; c--)
                    ring.Add(((((int)c % 4) + 4) % 4) switch { 0 => new Point(-half, -half), 1 => new Point(half, -half), 2 => new Point(half, half), _ => new Point(-half, half) });
                if (next == first) break;
                now = next;
            }
            sea.Add(ring);
        }
        // An island with no other coast in sight: the sea is all round it. (Round a lagoon the coast runs the other way.)
        if (sea.Count == 0 && loops.Count > 0 && Signed(loops.MaxBy(l => Math.Abs(Signed(l)))!) > 0)
            sea.Add([new(-half, -half), new(-half, half), new(half, half), new(half, -half)]);
        sea.AddRange(loops);
        return sea;
    }

    static double Number(string s)
    {
        s = s.Trim();
        var feet = s.EndsWith("ft", StringComparison.OrdinalIgnoreCase) || s.EndsWith('\'');
        var digits = new string(s.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
        return double.TryParse(digits, NumberStyles.Float, Inv, out var v) ? feet ? v * 0.3048 : v : 0;
    }

    /// <summary>In metres: what the map says, else three a floor, else what that kind of building usually is.</summary>
    internal static double HeightOf(string kind, string height, string floors)
    {
        var h = Number(height) is > 0 and var m ? m : Number(floors) is > 0 and var f ? f * 3 + 1 : kind switch
        {
            "garage" or "garages" or "shed" or "carport" or "roof" or "hut" => 3,
            "house" or "detached" or "semidetached_house" or "terrace" or "bungalow" => 7,
            "church" or "cathedral" => 18,
            "stadium" => 20,
            "apartments" or "office" or "hotel" or "hospital" or "commercial" => 14,
            _ => 8,
        };
        return Math.Clamp(h, 2.5, 900);
    }

    static double WidthOf(string road) => road switch
    {
        "motorway" or "trunk" => 16,
        "primary" => 13,
        "secondary" => 11,
        "tertiary" or "motorway_link" or "trunk_link" or "primary_link" => 9,
        "residential" or "unclassified" or "living_street" or "secondary_link" or "tertiary_link" => 7,
        "pedestrian" => 6,
        "service" => 4,
        _ => 0,   // paths and steps are too thin to print
    };

    /// <summary>Joins the pieces a big shape's outline comes in, end to end, into closed rings.</summary>
    static List<List<Point>> Rings(List<List<Point>> pieces)
    {
        static bool Same(Point a, Point b) => (a - b).LengthSquared < 0.01;
        pieces.RemoveAll(p => p.Count < 2);
        var rings = new List<List<Point>>();
        while (pieces.Count > 0)
        {
            var ring = pieces[0].ToList();
            pieces.RemoveAt(0);
            while (!Same(ring[0], ring[^1]))
            {
                var i = pieces.FindIndex(p => Same(p[0], ring[^1]) || Same(p[^1], ring[^1]));
                if (i < 0) break;   // the rest is off the map: it closes straight across
                var next = pieces[i];
                pieces.RemoveAt(i);
                if (!Same(next[0], ring[^1])) next.Reverse();
                ring.AddRange(next.Skip(1));
            }
            rings.Add(ring);
        }
        return rings;
    }

    // ---- shapes to print ----------------------------------------------------------------------------------

    const double Tolerance = 0.01;

    /// <summary>One tree: upright to a third of its height, then in to a blunt top.</summary>
    internal static void Tree(Mesh m, double x, double y, double r, double z0, double z1)
    {
        const int Sides = 8;
        (double Z, double R)[] rings = [(z0, r), (z0 + (z1 - z0) * 0.35, r), (z0 + (z1 - z0) * 0.75, r * 0.7), (z1, r * 0.35)];
        (double, double, double) P(int ring, int k) => (x + rings[ring].R * Math.Cos(k * 2 * Math.PI / Sides), y + rings[ring].R * Math.Sin(k * 2 * Math.PI / Sides), rings[ring].Z);
        for (var k = 0; k < Sides; k++)
        {
            var next = (k + 1) % Sides;
            m.Triangle((x, y, z0), P(0, next), P(0, k)).Triangle((x, y, z1), P(3, k), P(3, next));
            for (var i = 0; i < 3; i++) m.Triangle(P(i, k), P(i, next), P(i + 1, next)).Triangle(P(i, k), P(i + 1, next), P(i + 1, k));
        }
    }

    /// <summary>A shape's outlines, each turned the way that fills it and leaves the holes in it, also among other shapes.</summary>
    internal static StreamGeometry Shape(List<List<Point>> rings, Func<Point, Point> at)
    {
        var g = new StreamGeometry { FillRule = FillRule.Nonzero };
        using (var c = g.Open())
            foreach (var ring in rings)
            {
                var r = ring;
                // On the middle of its first side, so a corner two outlines share doesn't decide.
                var on = new Point((r[0].X + r[1].X) / 2, (r[0].Y + r[1].Y) / 2);
                var hole = rings.Count > 1 && rings.Count(o => o != ring && Math.Abs(Signed(o)) > Math.Abs(Signed(ring)) && Inside([o], on)) % 2 == 1;
                if (Signed(r) > 0 == hole) r = Enumerable.Reverse(r).ToList();
                c.BeginFigure(at(r[0]), true, true);
                c.PolyLineTo(r.Skip(1).Select(at).ToList(), true, false);
            }
        g.Freeze();
        return g;
    }

    internal static PathGeometry Mix(Geometry a, Geometry b, GeometryCombineMode how) => Geometry.Combine(a, b, how, null, Tolerance, ToleranceType.Absolute);

    /// <summary>Stands a flat shape up: its outlines sorted into outsides and the holes in each.</summary>
    /// <param name="least">Pieces smaller than this, in square millimetres, are left out.</param>
    internal static void Stand(Mesh m, Geometry shape, double z0, double z1, double least = 0.02)
    {
        var flat = shape.GetOutlinedPathGeometry(Tolerance, ToleranceType.Absolute).GetFlattenedPathGeometry(Tolerance, ToleranceType.Absolute);
        var loops = new List<(List<(double X, double Y)> Points, Rect Box, double Area)>();
        foreach (var f in flat.Figures)
        {
            var pts = new List<(double X, double Y)> { (f.StartPoint.X, f.StartPoint.Y) };
            foreach (var seg in f.Segments)
                if (seg is PolyLineSegment poly) pts.AddRange(poly.Points.Select(p => (p.X, p.Y)));
                else if (seg is LineSegment line) pts.Add((line.Point.X, line.Point.Y));
            // Points closer than the printer can show only make it slow.
            var kept = new List<(double X, double Y)>();
            foreach (var p in pts)
                if (kept.Count == 0 || Far(kept[^1], p)) kept.Add(p);
            while (kept.Count > 1 && !Far(kept[0], kept[^1])) kept.RemoveAt(kept.Count - 1);
            var size = Math.Abs(Solids.Area(kept));
            if (kept.Count < 3 || size < 0.02) continue;
            loops.Add((kept, new Rect(new Point(kept.Min(p => p.X), kept.Min(p => p.Y)), new Point(kept.Max(p => p.X), kept.Max(p => p.Y))), size));
        }
        static bool Far((double X, double Y) a, (double X, double Y) b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y) > 0.0009;

        // A loop inside an odd number of others is a hole, in the smallest of them.
        var order = loops.OrderByDescending(l => l.Area).ToList();
        var holes = order.ToDictionary(l => l.Points, _ => new List<List<(double X, double Y)>>());
        var isHole = new bool[order.Count];
        for (var i = 0; i < order.Count; i++)
        {
            var parent = -1;
            for (var j = i - 1; j >= 0; j--)
                if (order[j].Box.Contains(order[i].Box) && Holds(order[j].Points, order[i].Points)) { parent = j; break; }
            if (parent < 0 || isHole[parent]) continue;
            isHole[i] = true;
            holes[order[parent].Points].Add(order[i].Points);
        }
        for (var i = 0; i < order.Count; i++)
            if (!isHole[i] && order[i].Area >= least) m.Upright(order[i].Points, holes[order[i].Points], z0, z1);
    }

    /// <summary>Is the loop inside this outline? Judged by most of a few of its points: one may lie on the line.</summary>
    static bool Holds(List<(double X, double Y)> outline, List<(double X, double Y)> loop)
    {
        int step = Math.Max(1, loop.Count / 5), yes = 0, all = 0;
        for (var k = 0; k < loop.Count; k += step)
        {
            var (x, y) = ((loop[k].X + loop[(k + 1) % loop.Count].X) / 2, (loop[k].Y + loop[(k + 1) % loop.Count].Y) / 2);
            var inside = false;
            for (int i = 0, j = outline.Count - 1; i < outline.Count; j = i++)
                if (outline[i].Y > y != outline[j].Y > y && x < (outline[j].X - outline[i].X) * (y - outline[i].Y) / (outline[j].Y - outline[i].Y) + outline[i].X) inside = !inside;
            all++;
            if (inside) yes++;
        }
        return yes * 2 > all;
    }
}
