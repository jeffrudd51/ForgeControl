using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// A piece of a town as a model: its buildings at their heights, streets and water on a plate. The map comes from
/// OpenStreetMap when the user asks for a place, and is credited where it is shown.
/// </summary>
public static class CityMap
{
    public const string Credit = "Map data © OpenStreetMap contributors";
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(90) };

    /// <summary>A shape on the map in metres from the middle (X east, Y north): its outlines, holes among them.</summary>
    public sealed record Building(List<List<Point>> Rings, double Height);
    public sealed record Street(List<Point> Line, double Wide);

    /// <summary>The map round a place, <paramref name="Meters"/> across.</summary>
    public sealed record Area(string Name, double Meters, List<Building> Buildings, List<Street> Streets, List<List<List<Point>>> Water);

    /// <param name="Size">How wide the model is, in mm.</param>
    /// <param name="Meters">How much of the map it shows.</param>
    /// <param name="Taller">Heights times this.</param>
    /// <param name="Words">A name along the front, or "".</param>
    /// <param name="TwoColors">Streets and water are a part of their own, on filament 2.</param>
    public sealed record Spec(double Size, double Meters, double Taller, bool Round, string Words, string Font, bool TwoColors);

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
        var ask = $"[out:json][timeout:60][bbox:{box}];(way[building];relation[building][type=multipolygon];way[highway];" +
                  "way[natural=water];relation[natural=water][type=multipolygon];way[waterway=riverbank];);out geom qt;";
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
        foreach (var e in doc.RootElement.GetProperty("elements").EnumerateArray())
        {
            if (!e.TryGetProperty("tags", out var tags)) continue;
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
                if (rings.Count > 0) area.Buildings.Add(new(rings, HeightOf(kind, Tag("height"), Tag("building:levels"))));
            }
            else if (Tag("highway") is { Length: > 0 } road)
            {
                if (Tag("tunnel") is "" or "no" && Tag("area") != "yes" && WidthOf(road) is > 0 and var wide) area.Streets.Add(new(rings[0], wide));
            }
            else
            {
                rings.RemoveAll(r => r.Count < 4);
                if (rings.Count > 0) area.Water.Add(rings);
            }
        }
        return area;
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

        // Streets: each line drawn as wide as the street is (two nozzle lines at least), then all of them as one shape.
        var streets = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var wide in area.Streets.GroupBy(x => Math.Max(0.9, x.Wide * scale)))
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
            streets.Children.Add(line);
        }
        var road = Mix(streets, land, GeometryCombineMode.Intersect);

        var waters = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var w in area.Water) waters.Children.Add(Shape(w, At));
        var water = Mix(Mix(waters, land, GeometryCombineMode.Intersect), road, GeometryCombineMode.Exclude);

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
            if (cut.GetArea() < 0.6) continue;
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

        var second = s.TwoColors ? new Mesh() : ground;
        // In their own colour the streets lie on the plate and round the buildings; in one colour they just run into both.
        Stand(second, s.TwoColors ? Mix(road, footprints, GeometryCombineMode.Exclude) : road, s.TwoColors ? Plate : Plate - 0.2, Plate + Raised);
        if (s.TwoColors) Stand(second, Mix(water, footprints, GeometryCombineMode.Exclude), Under, Under + 0.4);
        if (strip > 0) second.AddText(words, -tw / 2, -half - strip + 3, s.TwoColors ? Plate : Plate - 0.2, Plate + Raised, cap, s.Font);
        return s.TwoColors && second.Triangles > 0
            ? new List<GeneratedPart> { new("map", ground, 1), new("streets", second, 2) }
            : new List<GeneratedPart> { new("map", ground, 1) };
    });

    static StreamGeometry Shape(List<List<Point>> rings, Func<Point, Point> at)
    {
        var g = new StreamGeometry { FillRule = FillRule.EvenOdd };
        using (var c = g.Open())
            foreach (var r in rings)
            {
                c.BeginFigure(at(r[0]), true, true);
                c.PolyLineTo(r.Skip(1).Select(at).ToList(), true, false);
            }
        g.Freeze();
        return g;
    }

    internal static PathGeometry Mix(Geometry a, Geometry b, GeometryCombineMode how) => Geometry.Combine(a, b, how, null, Tolerance, ToleranceType.Absolute);

    /// <summary>Stands a flat shape up: its outlines sorted into outsides and the holes in each.</summary>
    internal static void Stand(Mesh m, Geometry shape, double z0, double z1)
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
            if (!isHole[i]) m.Upright(order[i].Points, holes[order[i].Points], z0, z1);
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
