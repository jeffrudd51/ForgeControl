using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// A piece of a town as a model: its buildings at their heights, streets, water, grass and trees on a plate, in up to
/// four colours. The map comes from OpenStreetMap when the user asks for a place, with the buildings and heights it
/// hasn't got from Overture Maps (<see cref="OvertureBuildings"/>), and is credited where it is shown.
/// </summary>
public static class CityMap
{
    public const string Credit = "Map data © OpenStreetMap contributors, " + OvertureBuildings.Credit;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };

    /// <summary>A shape on the map in metres from the middle (X east, Y north): its outlines, holes among them.</summary>
    /// <param name="Known">The map gives its height; otherwise it is a guess.</param>
    /// <param name="Part">A piece of a building that is already counted (a tower's steps).</param>
    public sealed record Building(List<List<Point>> Rings, double Height, bool Known = true, bool Part = false);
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
    }

    /// <param name="Size">How wide the model is, in mm.</param>
    /// <param name="Meters">How much of the map it shows.</param>
    /// <param name="Taller">Heights times this.</param>
    /// <param name="Words">A name along the front, or "".</param>
    /// <param name="TwoColors">Streets and water are a part of their own, on filament 2.</param>
    /// <param name="FourColors">Streets, water and green are a part each, on filaments of their own; what the place hasn't got is left out.</param>
    /// <param name="Trees">With four colours: little trees where the map has them, and in the woods.</param>
    public sealed record Spec(double Size, double Meters, double Taller, bool Round, string Words, string Font, bool TwoColors,
                              bool FourColors = false, bool Trees = true);

    /// <summary>The parts' names: what each colour is. The first is always there.</summary>
    public const string Ground = "map", StreetPart = "streets", WaterPart = "water", GreenPart = "green";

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

    /// <summary>Finds a place (an address, a name, or "latitude, longitude") and gets the map round it.</summary>
    public static async Task<Area> FetchAsync(string place, double meters, IProgress<string>? status, CancellationToken ct)
    {
        place = place.Trim();
        if (place.Length == 0) throw new InvalidOperationException("Type a place: an address, a town, or a latitude and longitude.");
        var (lat, lon) = await LocateAsync(place, status, ct);
        var name = place;
        status?.Report("Getting the map… (up to a minute)");
        double dy = meters / 2 / PerDegree, dx = dy / Math.Cos(lat * Math.PI / 180);
        var box = string.Format(Inv, "{0:0.#######},{1:0.#######},{2:0.#######},{3:0.#######}", lat - dy, lon - dx, lat + dy, lon + dx);
        var ask = $"[out:json][timeout:60][bbox:{box}];(way[building];relation[building][type=multipolygon];way[\"building:part\"];relation[\"building:part\"];way[highway];" +
                  "way[natural];relation[natural][type=multipolygon];way[waterway];relation[waterway=riverbank];node[natural=tree];" +
                  "way[leisure];relation[leisure][type=multipolygon];way[landuse];relation[landuse][type=multipolygon];);out geom qt;";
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
        status?.Report("Getting more buildings and their heights…");
        try
        {
            var more = await OvertureBuildings.FetchAsync(lat, lon, meters, ct);
            await Task.Run(() => AddBuildings(area, more), ct);
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { Log.Warn("City map: no buildings from Overture Maps, so only OpenStreetMap's", e); }
        if (area.Buildings.Count + area.Streets.Count == 0)
            throw new InvalidOperationException("The map is empty there. Try a place in a town, or show more of it.");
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

    const double PerDegree = 111_195;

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
            if (Tag("building") is { Length: > 0 } kind)
            {
                if (kind == "no" || Tag("location") == "underground") continue;
                rings.RemoveAll(r => r.Count < 4);
                if (rings.Count > 0) area.Buildings.Add(new(rings, HeightOf(kind, Tag("height"), Tag("building:levels")), Tag("height") + Tag("building:levels") != ""));
            }
            else if (Tag("building:part") is { Length: > 0 } part)
            {
                rings.RemoveAll(r => r.Count < 4);
                if (part != "no" && rings.Count > 0 && Tag("height") + Tag("building:levels") != "")
                    towers.Add(new(rings, HeightOf(part, Tag("height"), Tag("building:levels")), Part: true));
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
                var wood = Tag("natural") == "wood" || Tag("landuse") == "forest";
                if (wood) area.Woods.Add(rings);
                if (wood || Tag("natural") is "scrub" or "grassland" or "heath" or "wetland"
                    || Tag("leisure") is "park" or "garden" or "pitch" or "golf_course" or "playground" or "nature_reserve" or "dog_park" or "common"
                    || Tag("landuse") is "grass" or "meadow" or "recreation_ground" or "village_green" or "cemetery" or "orchard" or "vineyard" or "farmland" or "allotments")
                    area.Green.Add(rings);
            }
        }
        if (Sea(coast, meters / 2) is { Count: > 0 } sea) area.Water.Add(sea);
        AddTowers(area, towers);
        return area;
    }

    static double Size(List<List<Point>> rings) => rings.Max(r => Math.Abs(Signed(r)));
    static double Signed(List<Point> r)
    {
        double a = 0;
        for (var i = 0; i < r.Count; i++) a += r[i].X * r[(i + 1) % r.Count].Y - r[(i + 1) % r.Count].X * r[i].Y;
        return a / 2;
    }
    static Rect Bounds(List<List<Point>> rings)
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
    static bool Inside(List<List<Point>> rings, Point at)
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
                if (shared < all * 0.5 && !Inside(h.Rings, middle) && !Inside(m.Rings, h.Middle)) continue;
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

    /// <summary>In metres: what the map says, else three a floor, else what that kind of building usually is.</summary>
    internal static double HeightOf(string kind, string height, string floors)
    {
        static double Number(string s)
        {
            s = s.Trim();
            var feet = s.EndsWith("ft", StringComparison.OrdinalIgnoreCase) || s.EndsWith('\'');
            var digits = new string(s.TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
            return double.TryParse(digits, NumberStyles.Float, Inv, out var v) ? feet ? v * 0.3048 : v : 0;
        }
        var h = Number(height) is > 0 and var m ? m : Number(floors) is > 0 and var f ? f * 3 + 1 : kind switch
        {
            "garage" or "garages" or "shed" or "carport" or "roof" or "hut" => 3,
            "house" or "detached" or "semidetached_house" or "terrace" or "bungalow" => 7,
            "church" or "cathedral" => 18,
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

    // ---- the model ----------------------------------------------------------------------------------

    const double Under = 1.2, Plate = 2.0, Raised = 0.6, Tolerance = 0.01;

    public static List<GeneratedPart> Make(Area area, Spec s) => TextMesh.OnSta(() =>
    {
        if (s.Size is < 60 or > 250) throw new InvalidOperationException("The map is 60 to 250 mm wide.");
        if (s.Meters > area.Meters + 1) throw new InvalidOperationException("That shows more than the map you got: click Get the map again.");
        double scale = s.Size / s.Meters, half = s.Size / 2;
        Point At(Point p) => new(p.X * scale, p.Y * scale);
        Geometry land = s.Round ? new EllipseGeometry(new Point(0, 0), half, half) : new RectangleGeometry(new Rect(-half, -half, s.Size, s.Size));
        land.Freeze();

        // Lines drawn as wide as the street or the river is (two nozzle lines at least), then all of them as one shape.
        Geometry Lines(IEnumerable<Street> all)
        {
            var shapes = new GeometryGroup { FillRule = FillRule.Nonzero };
            foreach (var wide in all.GroupBy(x => Math.Max(0.9, x.Wide * scale)))
            {
                var lines = new StreamGeometry();
                using (var c = lines.Open())
                    foreach (var street in wide)
                    {
                        c.BeginFigure(At(street.Line[0]), false, false);
                        c.PolyLineTo(street.Line.Skip(1).Select(At).ToList(), true, true);
                    }
                var pen = new Pen(Brushes.Black, wide.Key) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                var line = lines.GetWidenedPathGeometry(pen, Tolerance, ToleranceType.Absolute);
                line.FillRule = FillRule.Nonzero;
                shapes.Children.Add(line);
            }
            return shapes;
        }
        Geometry Shapes(IEnumerable<List<List<Point>>> all)
        {
            var shapes = new GeometryGroup { FillRule = FillRule.Nonzero };
            foreach (var x in all) shapes.Children.Add(Shape(x, At));
            return shapes;
        }
        var road = Mix(Lines(area.Streets), land, GeometryCombineMode.Intersect);
        var flat = new GeometryGroup { FillRule = FillRule.Nonzero, Children = { Shapes(area.Water), Lines(area.Rivers) } };
        var water = Mix(Mix(flat, land, GeometryCombineMode.Intersect), road, GeometryCombineMode.Exclude);

        // Buildings: each on its own, cut off at the edge of the plate. Too small to print is left out.
        var ground = new Mesh();
        var footprints = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var b in area.Buildings)
        {
            var shape = Shape(b.Rings, At);
            var bounds = shape.Bounds;
            if (bounds.IsEmpty || bounds.Left > half || bounds.Right < -half || bounds.Top > half || bounds.Bottom < -half) continue;
            var inside = land.FillContainsWithDetail(shape);
            if (inside == IntersectionDetail.Empty) continue;
            Geometry cut = inside == IntersectionDetail.FullyContains ? shape : Mix(shape, land, GeometryCombineMode.Intersect);
            var size = cut.GetArea();
            // The sliver of a building that the edge leaves would be a thin wall, and snap off.
            if (size < 0.6 || inside != IntersectionDetail.FullyContains && size < Math.Max(3, shape.GetArea() * 0.25)) continue;
            footprints.Children.Add(cut);
            Stand(ground, cut, Under - 0.2, Plate + Math.Max(0.8, b.Height * scale * s.Taller));
        }

        // The plate: whole underneath, with the water left out of its top so it lies lower.
        double strip = 0, cap = 0, tw = 0, th = 0;
        var words = (s.Words ?? "").Trim();
        if (words.Length > 0)
        {
            cap = s.Size * 0.06;
            (tw, th) = TextMesh.Measure(words, cap, s.Font);
            if (tw > s.Size * 0.9) { cap *= s.Size * 0.9 / tw; (tw, th) = TextMesh.Measure(words, cap, s.Font); }
            if (cap < 3) throw new InvalidOperationException("The name is too long for this size; use a shorter one.");
            strip = th + 6;
        }
        if (s.Round) ground.Prism(Solids.Circle(0, 0, half, 180), 0, Under);
        else ground.Box(-half, -half, 0, half, half, Under);
        Stand(ground, Mix(land, water, GeometryCombineMode.Exclude), Under - 0.2, Plate);
        if (strip > 0)
        {
            // Under a round map the name's plate reaches back under the circle.
            var w = s.Round ? Math.Max(tw + 12, s.Size * 0.4) : s.Size;
            ground.Box(-w / 2, -half - strip, 0, w / 2, s.Round ? -half + w * w / (4 * s.Size) + 4 : -half + 0.2, s.Round ? Under : Plate);
            if (s.Round) ground.Box(-w / 2, -half - strip, 0, w / 2, -half - 0.3, Plate);
        }

        var apart = s.TwoColors || s.FourColors;
        var second = apart ? new Mesh() : ground;
        var third = s.FourColors ? new Mesh() : second;
        // In their own colour the streets lie on the plate and round the buildings; in one colour they just run into both.
        Stand(second, apart ? Mix(road, footprints, GeometryCombineMode.Exclude) : road, apart ? Plate : Plate - 0.2, Plate + Raised, apart ? 0.3 : 0.02);
        if (apart) Stand(third, Mix(water, footprints, GeometryCombineMode.Exclude), Under, Under + 0.4, s.FourColors ? 0.5 : 0.02);
        if (strip > 0) second.AddText(words, -tw / 2, -half - strip + 3, apart ? Plate : Plate - 0.2, Plate + Raised, cap, s.Font);

        var green = new Mesh();
        if (s.FourColors)
        {
            var taken = new GeometryGroup { FillRule = FillRule.Nonzero, Children = { road, water, footprints } };
            Stand(green, Mix(Mix(Shapes(area.Green), land, GeometryCombineMode.Intersect), taken, GeometryCombineMode.Exclude), Plate, Plate + Lawn, 0.8);
            if (s.Trees) Plant(green, area, taken, Shapes(area.Woods), scale, half, s);
        }
        // Filaments in the order of the parts, with none kept for what isn't there.
        var parts = new List<GeneratedPart> { new(Ground, ground, 1) };
        void Add(string name, Mesh m) { if (m.Triangles > 0) parts.Add(new(name, m, parts.Count + 1)); }
        if (apart) Add(StreetPart, second);
        if (s.FourColors) { Add(WaterPart, third); Add(GreenPart, green); }
        return parts;
    });

    const double Lawn = 0.4;

    /// <summary>
    /// Trees as little rounded cones: those on the map, and more over the woods. They are as big as a nozzle can print
    /// well, not to scale, so they keep off each other and off everything that isn't open ground.
    /// </summary>
    static void Plant(Mesh m, Area area, Geometry taken, Geometry woods, double scale, double half, Spec s)
    {
        double r = Math.Clamp(3.5 * scale, 0.9, 2.5), high = Math.Clamp(9 * scale * s.Taller, 1.4, 6), apart = r * 2.3;
        // What's where, drawn at 8 points a millimetre: asking the shapes themselves takes minutes for a whole town.
        const double Dots = 8;
        var n = (int)Math.Ceiling(2 * half * Dots);
        byte[] Draw(Geometry g)
        {
            var visual = new DrawingVisual();
            using (var c = visual.RenderOpen())
            {
                c.PushTransform(new MatrixTransform(Dots, 0, 0, Dots, half * Dots, half * Dots));
                c.DrawGeometry(Brushes.White, null, g);
            }
            var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap(n, n, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(visual);
            var px = new byte[n * n * 4];
            bmp.CopyPixels(px, n * 4, 0);
            return px;
        }
        var no = Draw(taken);
        bool On(byte[] map, double x, double y) =>
            (int)((x + half) * Dots) is var i && (int)((y + half) * Dots) is var j && i >= 0 && j >= 0 && i < n && j < n && map[(j * n + i) * 4 + 3] > 40;
        var near = new Dictionary<(int, int), List<Point>>();
        var count = 0;
        void Try(Point p)
        {
            var edge = half - r - 0.3;
            if (count >= 4000 || (s.Round ? p.X * p.X + p.Y * p.Y > edge * edge : Math.Abs(p.X) > edge || Math.Abs(p.Y) > edge)) return;
            if (On(no, p.X, p.Y)) return;
            for (var k = 0; k < 12; k++)
                if (On(no, p.X + (r + 0.1) * Math.Cos(k * Math.PI / 6), p.Y + (r + 0.1) * Math.Sin(k * Math.PI / 6))) return;
            var (gx, gy) = ((int)Math.Floor(p.X / apart), (int)Math.Floor(p.Y / apart));
            for (var x = gx - 1; x <= gx + 1; x++)
                for (var y = gy - 1; y <= gy + 1; y++)
                    if (near.TryGetValue((x, y), out var some) && some.Any(q => (q - p).LengthSquared < apart * apart)) return;
            if (!near.TryGetValue((gx, gy), out var here)) near[(gx, gy)] = here = new();
            here.Add(p);
            count++;
            Tree(m, p.X, p.Y, r, Plate, Plate + Lawn + high * (0.85 + 0.3 * (((gx * 7 + gy * 13) % 5 + 5) % 5) / 4));
        }
        foreach (var t in area.Trees) Try(new(t.X * scale, t.Y * scale));
        if (area.Woods.Count == 0) return;
        var wood = Draw(woods);
        var random = new Random(1);   // the same trees every time
        for (var y = -half; y < half; y += apart * 1.1)
            for (var x = -half; x < half; x += apart * 1.1)
                if (new Point(x + random.NextDouble() * apart * 0.6, y + random.NextDouble() * apart * 0.6) is var p && On(wood, p.X, p.Y)) Try(p);
    }

    /// <summary>One tree: upright to a third of its height, then in to a blunt top.</summary>
    static void Tree(Mesh m, double x, double y, double r, double z0, double z1)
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
    static StreamGeometry Shape(List<List<Point>> rings, Func<Point, Point> at)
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
