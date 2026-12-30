using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Xml;

namespace ForgeControl.Services;

/// <summary>
/// Any piece of the world as a model: its hills, with the buildings, streets, water, green and snow lying on them, and a
/// trail walked there. The heights come from <see cref="Terrain"/>, the town from <see cref="CityMap"/>. Each colour is a
/// part that reaches into the ground under it; the parts overlap, and the slicer gives the shared room to the later one.
/// </summary>
public static class MapModel
{
    public const double Smallest = 300, Largest = 50_000, LargestSize = 720;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    public enum Shape { Square, Rectangle, Round, Hexagon, Octagon }

    /// <summary>What each colour is, in the order the parts cover each other.</summary>
    public enum Role { Land, Green, Water, Snow, Contours, Streets, Buildings, Trail, Frame, Name }

    /// <summary>A piece of ground by its middle, in metres each way.</summary>
    public sealed record Place(string Name, double Lat, double Lon, double Across, double Deep)
    {
        public double Longest => Math.Max(Across, Deep);
    }

    /// <param name="Town">Null when it couldn't be had: then there are no streets or buildings.</param>
    public sealed record Map(Place At, Terrain.Area Land, CityMap.Area? Town);

    /// <param name="Size">The longest side of the map, in mm. Past <paramref name="Piece"/> it comes in pieces that lie side by side.</param>
    /// <param name="Hills">Heights times this; 0 is flat.</param>
    /// <param name="Tall">Building heights times this.</param>
    /// <param name="Base">Under the lowest spot.</param>
    /// <param name="Border">A plate behind the map, showing this much all round.</param>
    /// <param name="Words">On the plate, in front of the map.</param>
    /// <param name="Every">Metres between contour lines, or 0.</param>
    /// <param name="SnowAbove">Snow from this height as well as where the satellite saw it, or NaN.</param>
    /// <param name="Magnet">Holes underneath for round magnets, across and deep; 0 for none.</param>
    /// <param name="Draft">Coarser, for the picture on screen.</param>
    public sealed record Spec(double Size, Shape Shape, double Hills = 1, double Tall = 1, bool Buildings = true, bool Trees = true, double Base = 2,
                              double Border = 0, string Words = "", string Font = "Segoe UI", double TrailWide = 1.6, double Every = 0,
                              double SnowAbove = double.NaN, double Magnet = 0, double MagnetDeep = 0, double Piece = 220, bool Draft = false);

    public sealed record Part(Role Role, Mesh Mesh, int Panel);
    public sealed record Made(List<Part> Parts, int Across, int Down, double Wide, double Deep)
    {
        public int Panels => Parts.Select(p => p.Panel).Distinct().Count();
    }

    // ---- the place ------------------------------------------------------------------------------------

    public static async Task<Map> FetchAsync(Place at, IProgress<string>? status, CancellationToken ct)
    {
        if (at.Longest is < Smallest - 1 or > Largest + 1) throw new InvalidOperationException("A map shows 300 m to 50 km across.");
        var town = CityMap.FetchAtAsync(at.Lat, at.Lon, at.Longest, at.Name, status, ct);
        // The heights are always worth having; without the streets it is still a map.
        Terrain.Area land;
        try { land = await Terrain.FetchAtAsync(at.Lat, at.Lon, at.Longest / 1000, at.Name, status, ct); }
        catch { _ = town.ContinueWith(t => t.Exception, TaskContinuationOptions.OnlyOnFaulted); throw; }
        status?.Report("Getting the streets, water and buildings…");
        try { return new(at, land, await town); }
        catch (Exception e) when (!ct.IsCancellationRequested) { Log.Warn("Map: no streets or buildings, so only the land", e); }
        return new(at, land, null);
    }

    /// <summary>Who made the map, for the line under the picture.</summary>
    public static string CreditOf(Map m) => string.Join(". ", new[]
    {
        m.Town == null ? "" : m.At.Longest <= CityMap.WithBuildings ? CityMap.Credit : "Map data © OpenStreetMap contributors", m.Land.Source, m.Land.Covers == null ? "" : LandCover.Credit,
    }.Where(s => s != ""));

    /// <summary>How much to raise the hills so they show: real heights where there are buildings or mountains, up to 3 times where it is gentle.</summary>
    public static double HillsFor(Map m)
    {
        var e = m.Land.Elevations;
        double lo = double.MaxValue, hi = double.MinValue;
        foreach (var v in e) (lo, hi) = (Math.Min(lo, v), Math.Max(hi, v));
        if (m.At.Longest <= CityMap.Everything || hi - lo < 20) return 1;
        return Math.Round(Math.Clamp(0.12 * m.At.Longest / (hi - lo), 1, 3), 1);
    }

    // ---- a trail ----------------------------------------------------------------------------------------

    /// <summary>The tracks in a GPX file, as latitude and longitude; its routes when it has no track.</summary>
    public static List<List<(double Lat, double Lon)>> ReadTrail(string file)
    {
        try
        {
            using var stream = File.OpenRead(file);
            return ReadTrail(stream);
        }
        catch (XmlException e) { throw new InvalidOperationException("That file isn't a GPX trail.", e); }
    }

    internal static List<List<(double Lat, double Lon)>> ReadTrail(Stream stream)
    {
        List<List<(double, double)>> tracks = new(), routes = new();
        using var x = XmlReader.Create(stream, new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreComments = true });
        while (x.Read())
        {
            if (x.NodeType != XmlNodeType.Element) continue;
            if (x.LocalName == "trkseg") tracks.Add(new());
            else if (x.LocalName == "rte") routes.Add(new());
            else if (x.LocalName is "trkpt" or "rtept")
            {
                var into = x.LocalName == "trkpt" ? tracks : routes;
                if (into.Count == 0) into.Add(new());
                if (double.TryParse(x.GetAttribute("lat"), NumberStyles.Float, Inv, out var lat) && double.TryParse(x.GetAttribute("lon"), NumberStyles.Float, Inv, out var lon)
                    && Math.Abs(lat) <= 85 && Math.Abs(lon) <= 180) into[^1].Add((lat, lon));
            }
        }
        var found = tracks.Any(t => t.Count > 1) ? tracks : routes;
        found.RemoveAll(t => t.Count < 2);
        return found.Count > 0 ? found : throw new InvalidOperationException("There is no trail in that file. Export it from your watch or app as GPX.");
    }

    /// <summary>The ground a trail needs, with some room round it.</summary>
    public static Place Round(List<List<(double Lat, double Lon)>> trail, string name)
    {
        var all = trail.SelectMany(t => t).ToList();
        double south = all.Min(p => p.Lat), north = all.Max(p => p.Lat), west = all.Min(p => p.Lon), east = all.Max(p => p.Lon), lat = (south + north) / 2;
        double Sized(double m) => Math.Clamp(m * 1.25, Smallest, Largest);
        return new(name, lat, (west + east) / 2, Sized((east - west) * CityMap.PerDegree * Math.Cos(lat * Math.PI / 180)), Sized((north - south) * CityMap.PerDegree));
    }

    // ---- the model --------------------------------------------------------------------------------------

    const double Recess = 0.5, Deep = 0.8, Letters = 0.8;
    static double Lift(Role r) => r switch { Role.Water => 0.1, Role.Contours => 0.45, Role.Streets => 0.4, Role.Trail => 0.9, _ => 0.2 };

    public static Made Make(Map map, Spec s, IReadOnlyList<List<(double Lat, double Lon)>>? trail = null)
    {
        if (s.Size is < 60 or > LargestSize) throw new InvalidOperationException($"The map is 60 to {LargestSize:0} mm.");
        if (s.Base is < 1 or > 20) throw new InvalidOperationException("The base is 1 to 20 mm.");
        var at = map.At;
        double scale = s.Size / at.Longest, half = at.Longest * scale / 2;
        var rectangle = s.Shape == Shape.Rectangle;
        double w = rectangle ? at.Across * scale : s.Size, h = rectangle ? at.Deep * scale : s.Size;
        var outline = Outline(s.Shape, w, h);
        var foot = s.Shape == Shape.Hexagon ? -h / 2 * Math.Cos(Math.PI / 6) : -h / 2;

        // The plate behind it, with room in front for the name.
        var words = (s.Words ?? "").Trim();
        double cap = 0, tw = 0, th = 0, strip = 0;
        if (words.Length > 0)
        {
            cap = Math.Min(14, w * 0.06);
            (tw, th) = TextMesh.Measure(words, cap, s.Font);
            if (tw > w * 0.9) { cap *= w * 0.9 / tw; (tw, th) = TextMesh.Measure(words, cap, s.Font); }
            if (cap < 3) throw new InvalidOperationException("The name is too long for this size; use a shorter one.");
            strip = th + 7;
        }
        var framed = s.Border > 0 || strip > 0;
        var behind = !framed ? outline : (x, y) => outline(x, y) + s.Border;
        double front = foot - s.Border - strip;
        if (strip > 0)
        {
            var pw = s.Shape is Shape.Square or Shape.Rectangle ? w + 2 * s.Border : Math.Max(tw + 14, w * 0.35);
            var top = front + strip;
            while (top < 0 && outline(pw / 2, top) + s.Border < 0.5) top += 0.5;
            var (plaque, all) = (Field.Rect(0, (front + top) / 2, pw, top - front, 2.5), behind);
            behind = (x, y) => Math.Max(all(x, y), plaque(x, y));
        }
        double right = w / 2 + s.Border / (s.Shape == Shape.Hexagon ? Math.Cos(Math.PI / 6) : 1), back = -foot + s.Border;
        int across = Math.Max(1, (int)Math.Ceiling((2 * right - 0.5) / s.Piece)), down = Math.Max(1, (int)Math.Ceiling((back - front - 0.5) / s.Piece));
        double pieceW = 2 * right / across, pieceH = (back - front) / down;

        var holes = s.Magnet > 0 ? s.MagnetDeep : 0;
        double plate = framed ? Math.Max(2, holes > 0 ? holes + 0.8 : 0) : 0;
        double under = framed ? s.Base : Math.Max(s.Base, holes > 0 ? holes + 1 : 0);

        // Heights, from the lowest spot on the map.
        var ground = map.Land.Elevations;
        int n = ground.GetLength(0);
        double Meters(double x, double y)
        {
            double gx = Math.Clamp((x / (2 * half) + 0.5) * (n - 1), 0, n - 1.001), gy = Math.Clamp((0.5 - y / (2 * half)) * (n - 1), 0, n - 1.001);
            int c = (int)gx, r = (int)gy;
            double u = gx - c, v = gy - r;
            return (ground[r, c] * (1 - u) + ground[r, c + 1] * u) * (1 - v) + (ground[r + 1, c] * (1 - u) + ground[r + 1, c + 1] * u) * v;
        }
        var lowest = double.MaxValue;
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                if (outline((c / (n - 1.0) - 0.5) * 2 * half, (0.5 - r / (n - 1.0)) * 2 * half) >= 0) lowest = Math.Min(lowest, ground[r, c]);
        double Z(double meters) => plate + under + (meters - lowest) * scale * s.Hills;

        Point Mm(Point p) => new(p.X * scale, p.Y * scale);
        var town = map.Town;
        var seen = Seen(map, scale, half);
        var close = at.Longest <= CityMap.Everything;
        // A town's own parks and lakes where they are drawn; else what the satellite saw.
        var parks = close && town != null && town.Green.Sum(g => Math.Abs(CityMap.Signed(g.MaxBy(r => Math.Abs(CityMap.Signed(r)))!))) > 0.15 * at.Longest * at.Longest;
        var lakes = town != null && at.Longest <= CityMap.WithSmallRoads;
        var lines = new List<(Point A, Point B)>();
        if (s.Every > 0 && s.Hills > 0)
        {
            var m = Math.Min(481, (int)(2 * half / 0.5) + 1);
            var grid = new double[m, m];
            double cell = 2 * half / (m - 1);
            for (var r = 0; r < m; r++) for (var c = 0; c < m; c++) grid[r, c] = Meters(-half + c * cell, -half + r * cell);
            lines.AddRange(Terrain.Lines(Terrain.Contours(grid, -half, -half, cell, s.Every), 0.1).Select(l => (new Point(l.A.X, l.A.Y), new Point(l.B.X, l.B.Y))));
        }
        var walked = (trail ?? []).Select(t => Thin(t.Select(p => new Point((p.Lon - at.Lon) * CityMap.PerDegree * Math.Cos(at.Lat * Math.PI / 180) * scale,
                                                                          (p.Lat - at.Lat) * CityMap.PerDegree * scale)))).Where(t => t.Count > 1).ToList();

        var parts = new List<Part>[across * down];
        Parallel.For(0, parts.Length, new ParallelOptions { MaxDegreeOfParallelism = 2 }, i => parts[i] = TextMesh.OnSta(() => Panel(i % across, i / across)));
        var made = parts.SelectMany(p => p).ToList();
        if (made.Count == 0) throw new InvalidOperationException("There is nothing on that piece of map.");
        return new(made, across, down, 2 * right, back - front);

        List<Part> Panel(int px, int py)
        {
            double x0 = -right + px * pieceW, y0 = front + py * pieceH, x1 = x0 + pieceW, y1 = y0 + pieceH;
            // Only the sides that meet another piece cut anything.
            double Within(double x, double y) => Math.Min(Math.Min(px > 0 ? x - x0 : 99, px < across - 1 ? x1 - x : 99), Math.Min(py > 0 ? y - y0 : 99, py < down - 1 ? y1 - y : 99));
            double Edge(double x, double y) => Math.Min(outline(x, y), Within(x, y));
            double cell = s.Draft ? 0.4 : 0.25;
            var on = Field.Grid.Around(x0, y0, x1, y1, cell, 1);
            var edge = Field.Of(on, Edge);
            if (!edge.V.Any(v => v > 0) && !framed) return [];
            var list = new List<Part>();

            // ---- where each colour lies ----
            Field Empty() { var v = new float[on.Count]; Array.Fill(v, -9f); return new(on, v); }
            var fields = new Dictionary<Role, Field>();
            var water = lakes ? Empty() : Field.Of(on, seen(Terrain.Cover.Water));
            var streets = Empty();
            if (town != null)
            {
                foreach (var x in town.Water) Fill(water, x.Select(r => r.Select(Mm).ToList()).ToList());
                Tidy(water, 1.2);
                foreach (var x in town.Rivers) Line(water, x.Line.Select(Mm).ToList(), Math.Max(1.2, x.Wide * scale) / 2);
                foreach (var x in town.Streets) Line(streets, x.Line.Select(Mm).ToList(), Math.Max(close ? 0.9 : x.Wide >= 16 ? 1.4 : x.Wide >= 13 ? 1.1 : 0.8, x.Wide * scale) / 2);
            }
            else Tidy(water, 1.2);
            var green = parks ? Empty() : Field.Of(on, seen(Terrain.Cover.Green));
            if (parks) foreach (var x in town!.Green) Fill(green, x.Select(r => r.Select(Mm).ToList()).ToList());
            // A field is green whatever the satellite saw, with its lines on it.
            if (close && town != null)
                foreach (var x in town.Pitches.Where(x => MapRoofs.Marked(x.Sport)))
                {
                    Fill(green, [x.Ring.Select(Mm).ToList()]);
                    foreach (var (a, b) in MapRoofs.Lines(x, Mm, scale)) Bar(streets, a, b, 0.25);
                }
            var white = seen(Terrain.Cover.Snow);
            var snow = double.IsNaN(s.SnowAbove) ? Field.Of(on, white) : Field.Of(on, (x, y) => Math.Max(white(x, y), (Meters(x, y) - s.SnowAbove) * scale));
            Tidy(green, 1.2);
            Tidy(snow, 1.2);
            // Under the water and the snow only as far as their edges need: past the map's side it would show as a line.
            for (var i = 0; i < green.V.Length; i++) green.V[i] = Math.Min(green.V[i], 0.4f - Math.Max(water.V[i], snow.V[i]));
            var contours = Empty();
            foreach (var (a, b) in lines) Bar(contours, a, b, 0.4);
            var path = Empty();
            foreach (var t in walked)
            {
                Line(path, t, s.TrailWide / 2);
                foreach (var end in new[] { t[0], t[^1] }) Bar(path, end, end, Math.Max(1.4, s.TrailWide));
            }

            // ---- the ground, lower under the water ----
            var land = Field.Grid.Around(x0, y0, x1, y1, s.Draft ? 0.6 : 0.5, 1);
            var top = Field.Of(land, (x, y) => Z(Meters(x, y)) - Recess * Math.Clamp(water.At(x, y) / 0.6 + 0.5, 0, 1));
            var low = new float[land.Count];
            Array.Fill(low, (float)(framed ? plate : holes));
            list.Add(new(Role.Land, new Mesh().Drape(Field.Of(land, Edge), top.V, low), 0));
            double Slope(double x, double y) =>
                Math.Sqrt(Math.Pow(top.At(x + 0.5, y) - top.At(x - 0.5, y), 2) + Math.Pow(top.At(x, y + 0.5) - top.At(x, y - 0.5), 2));
            void Lay(Role role, Field f)
            {
                var v = new float[on.Count];
                for (var i = 0; i < v.Length; i++) v[i] = Math.Min(f.V[i], edge.V[i]);
                if (!v.Any(d => d > 0)) return;
                var (high, deep) = (new float[on.Count], new float[on.Count]);
                Parallel.For(0, on.H, r =>
                {
                    for (var c = 0; c < on.W; c++)
                    {
                        double x = on.Px(c), y = on.Py(r), z = top.At(x, y);
                        high[r * on.W + c] = (float)(z + Lift(role));
                        // Deeper on a steep side, so the colour is as thick seen from there.
                        deep[r * on.W + c] = (float)Math.Max(plate + 0.2, z - Deep - 0.9 * Math.Min(Slope(x, y), 4));
                    }
                });
                var mesh = new Mesh().Drape(new(on, v), high, deep, s.Draft ? 0.05 : 0.03);
                if (mesh.Triangles > 0) list.Add(new(role, mesh, 0));
            }
            Lay(Role.Green, green);
            Lay(Role.Water, water);
            Lay(Role.Snow, snow);
            Lay(Role.Contours, contours);
            Lay(Role.Streets, streets);

            // ---- buildings, and trees between them ----
            var built = Empty();
            if (town != null && s.Buildings)
            {
                var mesh = new Mesh();
                Geometry? clip = null;
                foreach (var b in town.Buildings)
                {
                    var box = CityMap.Bounds(b.Rings);
                    var spot = new Rect(Mm(box.TopLeft), Mm(box.BottomRight));
                    if (spot.Right < x0 || spot.Left > x1 || spot.Bottom < y0 || spot.Top > y1 || spot.Width * spot.Height < 0.6) continue;
                    Geometry shape = CityMap.Shape(b.Rings, Mm);
                    var whole = shape.GetArea();
                    if (whole < 0.6) continue;
                    // The outline has no dents: with all four corners of its box inside, the building is too.
                    if (new[] { spot.TopLeft, spot.TopRight, spot.BottomLeft, spot.BottomRight }.Any(p => Edge(p.X, p.Y) < 0))
                    {
                        shape = CityMap.Mix(shape, clip ??= Clip(), GeometryCombineMode.Intersect);
                        var left = shape.IsEmpty() ? 0 : shape.GetArea();
                        // The sliver of a building that the edge leaves would snap off.
                        if (left < Math.Max(3, whole * 0.25)) continue;
                    }
                    double z0 = double.MaxValue, z1 = double.MinValue;
                    foreach (var p in b.Rings.SelectMany(r => r).Select(Mm))
                        if (top.At(Math.Clamp(p.X, x0, x1), Math.Clamp(p.Y, y0, y1)) is var z) (z0, z1) = (Math.Min(z0, z), Math.Max(z1, z));
                    var bottom = Math.Max(plate + 0.2, z0 - 0.6);
                    if (b.Roof == MapRoofs.Top.Flat) CityMap.Stand(mesh, shape, bottom, Math.Max(z1 + 0.8, (z0 + z1) / 2 + b.Height * scale * s.Tall));
                    else MapRoofs.Raise(mesh, b, Mm, Edge, bottom, (z0 + z1) / 2, z1 + 0.8, (scale, scale * s.Tall), s.Draft ? 0.4 : 0.2);
                    if (s.Trees && close) Fill(built, b.Rings.Select(r => r.Select(Mm).ToList()).ToList());
                }
                if (mesh.Triangles > 0) list.Add(new(Role.Buildings, mesh, 0));
            }
            if (town != null && s.Trees && close) Plant();
            Lay(Role.Trail, path);

            // ---- the plate behind, the name on it, and the holes for magnets ----
            if (framed || holes > 0)
            {
                double Plate(double x, double y) => Math.Min(framed ? behind(x, y) : outline(x, y), Within(x, y));
                var flat = Field.Of(on, Plate);
                var solid = new Mesh();
                var role = framed ? Role.Frame : Role.Land;
                if (holes > 0)
                {
                    var spots = new List<Func<double, double, double>>();
                    foreach (var (dx, dy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                        for (var t = 0.98; t > 0.3; t -= 0.01)
                            if ((x0 + x1) / 2 + dx * t * (x1 - x0) / 2 is var x && (y0 + y1) / 2 + dy * t * (y1 - y0) / 2 is var y && Math.Min(Plate(x, y), Edge(x, y) + 2) >= s.Magnet / 2 + 3)
                            {
                                spots.Add(Field.Disc(x, y, s.Magnet / 2 + 0.1));
                                break;
                            }
                    solid.Raise(Field.Of(on, (x, y) => spots.Aggregate(Plate(x, y), (v, hole) => Math.Min(v, -hole(x, y)))), 0, holes);
                }
                if (framed) solid.Raise(flat, holes, plate);
                if (solid.Triangles > 0) list.Add(new(role, solid, 0));
            }
            if (strip > 0)
            {
                var text = TextMesh.Geometry(words, cap, s.Font, true);
                var b = text.Bounds;
                // Drawn ten to a millimetre, and down the page.
                const double k = 1 / TextMesh.CellsPerMm;
                text.Transform = new MatrixTransform(k, 0, 0, -k, -(b.Left + b.Width / 2) * k, front + 3.5 + b.Bottom * k);
                var name = new Mesh();
                CityMap.Stand(name, CityMap.Mix(text, new RectangleGeometry(new Rect(new Point(x0, y0), new Point(x1, y1))), GeometryCombineMode.Intersect), plate - 0.2, plate + Letters);
                if (name.Triangles > 0) list.Add(new(Role.Name, name, 0));
            }
            return list.Where(p => p.Mesh.Triangles > 0).Select(p => p with { Panel = py * across + px }).ToList();

            Geometry Clip()
            {
                Geometry whole = s.Shape switch
                {
                    Shape.Round => new EllipseGeometry(new Point(0, 0), w / 2, h / 2),
                    Shape.Hexagon => Sides(6, w / 2, 0),
                    Shape.Octagon => Sides(8, w / 2 / Math.Cos(Math.PI / 8), Math.PI / 8),
                    _ => new RectangleGeometry(new Rect(-w / 2, -h / 2, w, h)),
                };
                return CityMap.Mix(whole, new RectangleGeometry(new Rect(new Point(px > 0 ? x0 : -999, py > 0 ? y0 : -999), new Point(px < across - 1 ? x1 : 999, py < down - 1 ? y1 : 999))), GeometryCombineMode.Intersect);
            }

            // As big as a nozzle can print well, not to scale, off each other and off everything that isn't open ground.
            void Plant()
            {
                double r = Math.Clamp(3.5 * scale, 0.9, 2.5), high = Math.Clamp(9 * scale * s.Tall, 1.4, 6), apart = r * 2.3;
                var woods = Empty();
                foreach (var x in town!.Woods) Fill(woods, x.Select(l => l.Select(Mm).ToList()).ToList());
                var mesh = new Mesh();
                var near = new Dictionary<(int, int), List<Point>>();
                void Try(Point p)
                {
                    if (mesh.Triangles > 400_000 || p.X < x0 || p.X > x1 || p.Y < y0 || p.Y > y1 || Edge(p.X, p.Y) < r + 0.3) return;
                    if (Math.Max(Math.Max(streets.At(p.X, p.Y), water.At(p.X, p.Y)), Math.Max(built.At(p.X, p.Y), path.At(p.X, p.Y))) > -r - 0.1) return;
                    var (gx, gy) = ((int)Math.Floor(p.X / apart), (int)Math.Floor(p.Y / apart));
                    for (var x = gx - 1; x <= gx + 1; x++)
                        for (var y = gy - 1; y <= gy + 1; y++)
                            if (near.TryGetValue((x, y), out var some) && some.Any(q => (q - p).LengthSquared < apart * apart)) return;
                    if (!near.TryGetValue((gx, gy), out var here)) near[(gx, gy)] = here = new();
                    here.Add(p);
                    var z = top.At(p.X, p.Y);
                    CityMap.Tree(mesh, p.X, p.Y, r, z - 0.3 - r * Slope(p.X, p.Y), z + 0.4 + high * (0.85 + 0.3 * (((gx * 7 + gy * 13) % 5 + 5) % 5) / 4));
                }
                foreach (var t in town.Trees) Try(Mm(t));
                if (town.Woods.Count > 0)
                {
                    var random = new Random(1);   // the same trees every time
                    for (var y = y0; y < y1; y += apart * 1.1)
                        for (var x = x0; x < x1; x += apart * 1.1)
                            if (new Point(x + random.NextDouble() * apart * 0.6, y + random.NextDouble() * apart * 0.6) is var p && woods.At(p.X, p.Y) > 0) Try(p);
                }
                if (mesh.Triangles > 0) list.Add(new(Role.Green, mesh, 0));
            }
        }
    }

    // ---- shapes as distances ------------------------------------------------------------------------------

    internal static Func<double, double, double> Outline(Shape shape, double w, double h)
    {
        // How far inside the nearest of its straight sides.
        Func<double, double, double> Flat(int sides, double r)
        {
            var out_ = Enumerable.Range(0, sides).Select(k => (X: Math.Cos((k + 0.5) * 2 * Math.PI / sides), Y: Math.Sin((k + 0.5) * 2 * Math.PI / sides))).ToArray();
            return (x, y) =>
            {
                var least = double.MaxValue;
                foreach (var a in out_) least = Math.Min(least, r - x * a.X - y * a.Y);
                return least;
            };
        }
        return shape switch
        {
            Shape.Round => Field.Disc(0, 0, w / 2),
            Shape.Hexagon => Flat(6, w / 2 * Math.Cos(Math.PI / 6)),
            // Flat in front as well: its sides are square to the page and halfway between.
            Shape.Octagon => (x, y) => Math.Min(w / 2 - Math.Max(Math.Abs(x), Math.Abs(y)), w / 2 - (Math.Abs(x) + Math.Abs(y)) / Math.Sqrt(2)),
            _ => Field.Rect(0, 0, w, h, 1.5),
        };
    }

    static PathGeometry Sides(int n, double r, double turn) => new([new PathFigure(new Point(r * Math.Cos(turn), r * Math.Sin(turn)),
        [new PolyLineSegment(Enumerable.Range(1, n - 1).Select(k => new Point(r * Math.Cos(turn + k * 2 * Math.PI / n), r * Math.Sin(turn + k * 2 * Math.PI / n))), true)], true)]);

    /// <summary>One part to print for each colour of each piece (the grass and the trees are one), named apart.</summary>
    public static List<GeneratedPart> ToPrint(Made made, Func<Role, string> name, Func<Role, int> filament) =>
        made.Parts.GroupBy(p => (p.Panel, p.Role)).Select(g =>
        {
            var (piece, group) = made.Panels > 1 ? ($" {g.Key.Panel + 1}", $"map {g.Key.Panel + 1}") : ("", "map");
            return new GeneratedPart(name(g.Key.Role) + piece, g.Skip(1).Aggregate(g.First().Mesh, (all, p) => new Mesh().Merge(all).Merge(p.Mesh)), filament(g.Key.Role), group);
        }).ToList();

    /// <summary>What the satellite saw, as smooth shapes: for each kind, above 0 where it is the most common round there.</summary>
    static Func<Terrain.Cover, Func<double, double, double>> Seen(Map map, double scale, double half)
    {
        if (map.Land.Covers is not { } covers) return _ => (_, _) => -9;
        int from = covers.GetLength(0), n = Math.Clamp((int)(2 * half / 0.4), 100, 801), kinds = Enum.GetValues<Terrain.Cover>().Length;
        var step = 2 * half / n;
        var radius = Math.Max(1, (int)Math.Round(Math.Max(0.5, 8 * scale) / step));
        var on = new float[kinds][,];
        Parallel.For(0, kinds, k =>
        {
            var a = new float[n, n];
            for (var r = 0; r < n; r++)
                for (var c = 0; c < n; c++) a[r, c] = (int)covers[(int)((n - 1 - r + 0.5) / n * from), (int)((c + 0.5) / n * from)] == k ? 1 : 0;
            for (var pass = 0; pass < 2; pass++) a = Terrain.Blur(a, radius);
            on[k] = a;
        });
        var grid = new Field.Grid(-half + step / 2, -half + step / 2, n, n, step);
        return kind =>
        {
            var v = new float[n * n];
            for (var r = 0; r < n; r++)
                for (var c = 0; c < n; c++)
                {
                    var most = 0f;
                    for (var k = 0; k < kinds; k++) if (k != (int)kind) most = Math.Max(most, on[k][r, c]);
                    v[r * n + c] = (on[(int)kind][r, c] - most) * (float)(radius * step);
                }
            return new Field(grid, v).At;
        };
    }

    static List<Point> Thin(IEnumerable<Point> line)
    {
        var kept = new List<Point>();
        Point last = default;
        foreach (var p in line) { if (kept.Count == 0 || (p - kept[^1]).LengthSquared > 0.04) kept.Add(p); last = p; }
        if (kept.Count == 1) kept.Add(last);
        return kept;
    }

    static void Line(Field f, List<Point> line, double half) { for (var i = 0; i + 1 < line.Count; i++) Bar(f, line[i], line[i + 1], half); }

    /// <summary>Adds a line with round ends.</summary>
    static void Bar(Field f, Point a, Point b, double half)
    {
        var g = f.On;
        var reach = half + 3;   // trees and the like want to know how far off it is
        int c0 = Math.Max(0, (int)((Math.Min(a.X, b.X) - reach - g.X) / g.Cell)), c1 = Math.Min(g.W - 1, (int)((Math.Max(a.X, b.X) + reach - g.X) / g.Cell) + 1);
        int r0 = Math.Max(0, (int)((Math.Min(a.Y, b.Y) - reach - g.Y) / g.Cell)), r1 = Math.Min(g.H - 1, (int)((Math.Max(a.Y, b.Y) + reach - g.Y) / g.Cell) + 1);
        double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
        for (var r = r0; r <= r1; r++)
            for (var c = c0; c <= c1; c++)
            {
                double x = g.Px(c) - a.X, y = g.Py(r) - a.Y, t = length < 1e-12 ? 0 : Math.Clamp((x * dx + y * dy) / length, 0, 1);
                x -= t * dx;
                y -= t * dy;
                var v = (float)(half - Math.Sqrt(x * x + y * y));
                if (v > f.V[r * g.W + c]) f.V[r * g.W + c] = v;
            }
    }

    /// <summary>Adds a filled shape, its holes among its outlines. The distance is exact near its edge, which is all that is needed.</summary>
    static void Fill(Field f, List<List<Point>> rings)
    {
        var g = f.On;
        const double near = 3;
        double x0 = double.MaxValue, y0 = x0, x1 = double.MinValue, y1 = x1;
        foreach (var r in rings) foreach (var p in r) (x0, y0, x1, y1) = (Math.Min(x0, p.X), Math.Min(y0, p.Y), Math.Max(x1, p.X), Math.Max(y1, p.Y));
        int c0 = Math.Max(0, (int)Math.Floor((x0 - near - g.X) / g.Cell)), c1 = Math.Min(g.W - 1, (int)Math.Ceiling((x1 + near - g.X) / g.Cell));
        int r0 = Math.Max(0, (int)Math.Floor((y0 - near - g.Y) / g.Cell)), r1 = Math.Min(g.H - 1, (int)Math.Ceiling((y1 + near - g.Y) / g.Cell));
        if (c1 < c0 || r1 < r0) return;
        int w = c1 - c0 + 1, h = r1 - r0 + 1;
        var away = new float[w * h];
        Array.Fill(away, (float)near);
        var crossings = new List<double>[h];
        foreach (var ring in rings)
            for (var i = 0; i < ring.Count; i++)
            {
                Point a = ring[i], b = ring[(i + 1) % ring.Count];
                if (a == b) continue;
                // Rows the side crosses, for what is inside.
                double lo = Math.Min(a.Y, b.Y), hi = Math.Max(a.Y, b.Y);
                for (var r = Math.Max(0, (int)Math.Ceiling((lo - g.Y) / g.Cell) - r0); r < h && g.Py(r + r0) < hi; r++)
                    if (g.Py(r + r0) is var y && y >= lo) (crossings[r] ??= new()).Add(a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X));
                // Points near it.
                int cc0 = Math.Max(c0, (int)((Math.Min(a.X, b.X) - near - g.X) / g.Cell)), cc1 = Math.Min(c1, (int)((Math.Max(a.X, b.X) + near - g.X) / g.Cell) + 1);
                int rr0 = Math.Max(r0, (int)((lo - near - g.Y) / g.Cell)), rr1 = Math.Min(r1, (int)((hi + near - g.Y) / g.Cell) + 1);
                double dx = b.X - a.X, dy = b.Y - a.Y, length = dx * dx + dy * dy;
                for (var r = rr0; r <= rr1; r++)
                    for (var c = cc0; c <= cc1; c++)
                    {
                        double x = g.Px(c) - a.X, y = g.Py(r) - a.Y, t = Math.Clamp((x * dx + y * dy) / length, 0, 1);
                        x -= t * dx;
                        y -= t * dy;
                        var d = (float)Math.Sqrt(x * x + y * y);
                        if (d < away[(r - r0) * w + c - c0]) away[(r - r0) * w + c - c0] = d;
                    }
            }
        for (var r = 0; r < h; r++)
        {
            var cross = crossings[r];
            cross?.Sort();
            var k = 0;
            for (var c = 0; c < w; c++)
            {
                var x = g.Px(c + c0);
                while (cross != null && k < cross.Count && cross[k] < x) k++;
                var v = k % 2 == 1 ? away[r * w + c] : -away[r * w + c];
                var i = (r + r0) * g.W + c + c0;
                if (v > f.V[i]) f.V[i] = v;
            }
        }
    }

    /// <summary>Takes out patches too small to print well.</summary>
    static void Tidy(Field f, double least)
    {
        var sizes = f.Pieces(i => f.V[i] > 0, out var label);
        var few = least / (f.On.Cell * f.On.Cell);
        for (var i = 0; i < f.V.Length; i++) if (label[i] >= 0 && sizes[label[i]] < few) f.V[i] = (float)-f.On.Cell;
    }
}
