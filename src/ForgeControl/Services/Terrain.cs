using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>
/// A piece of real land with its hills: the ground is a height grid from the US Geological Survey where it has one (down
/// to a metre in much of the US), else from Mapzen's free terrain tiles (Terrarium PNGs), scaled to the size asked, on a
/// flat base. Contours can be raised every so many metres, and contours or everything above a height (snow) can print in
/// a second colour; or the ground, the green, the water and the snow each in their own, painted on where the satellite
/// saw them (<see cref="LandCover"/>).
/// </summary>
public static class Terrain
{
    public const string Credit = "Elevation data: Mapzen Terrain Tiles (USGS, SRTM and others)";
    public const string UsgsCredit = "Elevation data: US Geological Survey 3DEP";
    public enum SecondColor { None, Contours, Snow, Land }
    /// <summary>What the ground is, for <see cref="SecondColor.Land"/>, in the order of its colours.</summary>
    public enum Cover : byte { Ground, Green, Water, Snow }

    /// <summary>The map round a place: <see cref="Elevations"/> is a square grid (row 0 north, column 0 west) over
    /// <see cref="Km"/> km of ground, in metres above sea level.</summary>
    public sealed record Area(string Name, double Lat, double Lon, double Km, double[,] Elevations)
    {
        /// <summary>What covers the ground, over the same square; null when it couldn't be had.</summary>
        public Cover[,]? Covers { get; init; }
        public string Source { get; init; } = Credit;
    }

    /// <summary>
    /// The model: <paramref name="Size"/> mm wide, showing <paramref name="Km"/> km across, heights times
    /// <paramref name="HeightScale"/>, on a base <paramref name="Base"/> mm thick. Contour lines are raised every
    /// <paramref name="ContourEvery"/> metres when that is above 0; with <paramref name="Second"/> the lines or the
    /// ground above <paramref name="SnowAbove"/> metres print in filament 2. With <see cref="SecondColor.Land"/> the ground,
    /// green, water and snow get a colour each (<see cref="Paint"/>), and SnowAbove adds snow to what the satellite saw.
    /// </summary>
    public sealed record Spec(double Size, double Km, double HeightScale, bool Round, string Words, string Font,
                              SecondColor Second = SecondColor.None, double Base = 3.0, double ContourEvery = 0, double SnowAbove = double.NaN);

    const double PerDegree = 111_195, CellMm = 0.4, ContourRaised = 0.4, ContourWidth = 0.8, WaterLow = 0.6;
    const int Samples = 801, MaxTiles = 4;
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(60) };

    // ---- tiles and the place -----------------------------------------------------------------------

    /// <summary>A Terrarium pixel's height in metres: R×256 + G + B/256 − 32768.</summary>
    public static double HeightOf(byte r, byte g, byte b) => r * 256 + g + b / 256.0 - 32768;

    /// <summary>The tile holding a latitude and longitude at a zoom level.</summary>
    public static (int X, int Y) TileOf(double lat, double lon, int zoom)
    {
        var n = 1 << zoom;
        var rad = Math.Clamp(lat, -85.05112878, 85.05112878) * Math.PI / 180;
        var x = (int)Math.Floor((lon + 180) / 360 * n);
        var y = (int)Math.Floor((1 - Math.Log(Math.Tan(rad) + 1 / Math.Cos(rad)) / Math.PI) / 2 * n);
        return (Math.Clamp(x, 0, n - 1), Math.Clamp(y, 0, n - 1));
    }

    /// <summary>The zoom and tile range for an area of <paramref name="km"/> km across: at most 4 tiles each way.</summary>
    public static (int Zoom, int X0, int Y0, int X1, int Y1) TileWindow(double lat, double lon, double km)
    {
        double dLat = km * 1000 / 2 / PerDegree;
        double dLon = dLat / Math.Max(0.1, Math.Cos(lat * Math.PI / 180));
        for (var z = 18; z >= 1; z--)
        {
            var (x0, y0) = TileOf(lat + dLat, lon - dLon, z);
            var (x1, y1) = TileOf(lat - dLat, lon + dLon, z);
            if (x1 - x0 + 1 <= MaxTiles && y1 - y0 + 1 <= MaxTiles) return (z, x0, y0, x1, y1);
        }
        return (1, 0, 0, 1, 1);
    }

    /// <summary>
    /// Finds a place as the City map does and gets the elevation tiles round it. The place is sent to OpenStreetMap
    /// and the tiles are fetched only from this call, with the generic ForgeControl user agent; nothing is kept on
    /// disk. <paramref name="download"/> replaces the HTTP call (for tests with saved tiles).
    /// </summary>
    public static async Task<Area> FetchAsync(string place, double km, IProgress<string>? status, CancellationToken ct,
                                              Func<string, CancellationToken, Task<byte[]>>? download = null)
    {
        place = place.Trim();
        if (place.Length == 0) throw new InvalidOperationException("Type a place: an address, a town, or a latitude and longitude.");
        if (km is < 1 or > 50) throw new InvalidOperationException("The area is 1 to 50 km across.");
        double lat, lon;
        if (CityMap.Coordinates(place) is { } at) (lat, lon) = at;
        else
        {
            status?.Report("Finding the place…");
            (lat, lon) = await CityMap.LocateAsync(place, status, ct);
        }
        var w = TileWindow(lat, lon, km);
        status?.Report("Getting the height map…");
        var fetch = new Dictionary<(int X, int Y), Task<byte[]>>();
        for (var y = w.Y0; y <= w.Y1; y++)
            for (var x = w.X0; x <= w.X1; x++)
                fetch[(x, y)] = GetTileAsync(w.Zoom, x, y, download, status, ct);
        await Task.WhenAll(fetch.Values);
        var area = BuildArea(lat, lon, km, w.Zoom, place, (z, x, y) => fetch[(x, y)].Result);
        if (download != null) return area;

        double dLat = km * 1000 / 2 / PerDegree, dLon = dLat / Math.Max(0.1, Math.Cos(lat * Math.PI / 180));
        if (InUsa(lat, lon))
            try
            {
                status?.Report("Getting the sharper US heights…");
                if (Sharpen(area.Elevations, await UsgsAsync(lat, lon, dLat, dLon, ct))) area = area with { Source = UsgsCredit };
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { Log.Warn("Terrain map: no heights from USGS, so the coarser ones", e); }
        try
        {
            status?.Report("Getting what covers the ground…");
            var covers = CoversOf(await LandCover.FetchAsync(lat, lon, dLat, dLon, Samples, ct), area.Elevations);
            FlattenSea(area.Elevations, covers);
            area = area with { Covers = covers };
        }
        catch (Exception e) when (!ct.IsCancellationRequested) { Log.Warn("Terrain map: no land cover, so one color for the ground", e); }
        return area;
    }

    /// <summary>The United States and its islands, roughly: outside them USGS is not asked.</summary>
    static bool InUsa(double lat, double lon) =>
        lat is > 24 and < 50 && lon is > -125.5 and < -66 || lat is > 51 && lon is < -129 || lat is > 18 and < 23 && lon is > -161 and < -154
        || lat is > 17 and < 19 && lon is > -68 and < -64;

    /// <summary>The US Geological Survey's heights over the area, the best it has there: a 32-bit TIFF, one value a point.</summary>
    static async Task<float[]> UsgsAsync(double lat, double lon, double dLat, double dLon, CancellationToken ct)
    {
        // The grid's first and last points lie on the edges; a picture's lie half a pixel in.
        double h = dLat * Samples / (Samples - 1), w = dLon * Samples / (Samples - 1);
        var url = "https://elevation.nationalmap.gov/arcgis/rest/services/3DEPElevation/ImageServer/exportImage?f=image&format=tiff&pixelType=F32" +
                  "&interpolation=RSP_BilinearInterpolation&bboxSR=4326&imageSR=4326&adjustAspectRatio=false" +
                  string.Format(Inv, "&size={0},{0}&bbox={1:0.########},{2:0.########},{3:0.########},{4:0.########}", Samples, lon - w, lat - h, lon + w, lat + h);
        var bytes = await One(url, null, ct);
        return Floats(bytes, Samples);
    }

    /// <summary>
    /// The values in a plain 32-bit TIFF, <paramref name="n"/> points each way. USGS leaves out the squares with nothing in
    /// them (the sea), which Windows' own reader doesn't take; they come back as NaN.
    /// </summary>
    internal static float[] Floats(byte[] b, int n)
    {
        if (b.Length < 8 || b[0] != 'I' || b[1] != 'I' || b[2] != 42) throw new InvalidDataException("The height map isn't a picture.");
        var at = BitConverter.ToInt32(b, 4);
        var tags = new Dictionary<int, (int Kind, int Count, int Where)>();
        for (var i = 0; i < BitConverter.ToUInt16(b, at); i++)
        {
            var p = at + 2 + i * 12;
            tags[BitConverter.ToUInt16(b, p)] = (BitConverter.ToUInt16(b, p + 2), BitConverter.ToInt32(b, p + 4), p + 8);
        }
        int[] Many(int tag)
        {
            if (!tags.TryGetValue(tag, out var t)) return [];
            var size = t.Kind == 3 ? 2 : 4;
            var from = t.Count * size <= 4 ? t.Where : BitConverter.ToInt32(b, t.Where);
            return Enumerable.Range(0, t.Count).Select(i => size == 2 ? BitConverter.ToUInt16(b, from + i * 2) : BitConverter.ToInt32(b, from + i * 4)).ToArray();
        }
        int One(int tag, int without) => Many(tag) is [var v, ..] ? v : without;
        if (One(256, 0) != n || One(257, 0) != n || One(258, 0) != 32 || One(259, 1) != 1 || One(339, 1) != 3 || One(277, 1) != 1)
            throw new InvalidDataException("The height map has another layout.");
        // Squares, or strips as wide as the picture.
        int w = One(322, n), h = One(323, One(278, n)), across = (n + w - 1) / w;
        var offsets = Many(tags.ContainsKey(324) ? 324 : 273);
        var all = new float[n * n];
        Array.Fill(all, float.NaN);
        for (var k = 0; k < offsets.Length; k++)
        {
            if (offsets[k] == 0) continue;
            int x0 = k % across * w, y0 = k / across * h;
            for (var y = y0; y < Math.Min(y0 + h, n); y++)
                Buffer.BlockCopy(b, offsets[k] + (y - y0) * w * 4, all, (y * n + x0) * 4, Math.Min(w, n - x0) * 4);
        }
        return all;
    }

    /// <summary>The sea is its surface, not its floor. Land below the sea stays as it is.</summary>
    internal static void FlattenSea(double[,] heights, Cover[,] covers)
    {
        for (var r = 0; r < heights.GetLength(0); r++)
            for (var c = 0; c < heights.GetLength(1); c++)
                if (covers[r, c] == Cover.Water && heights[r, c] < 0) heights[r, c] = 0;
    }

    /// <summary>Puts the sharper heights in where there are any (none out at sea); false when there are next to none.</summary>
    internal static bool Sharpen(double[,] grid, float[] sharp)
    {
        int n = grid.GetLength(0);
        static bool Real(float v) => float.IsFinite(v) && v is > -500 and < 9000;
        if (sharp.Count(Real) <= sharp.Length / 50) return false;
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                if (Real(sharp[r * n + c])) grid[r, c] = sharp[r * n + c];
        return true;
    }

    /// <summary>The satellite's classes as the four colours: scrub, bare ground and towns are ground.</summary>
    internal static Cover[,] CoversOf(byte[,] seen, double[,] heights)
    {
        int n = seen.GetLength(0);
        var map = new Cover[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                map[r, c] = seen[r, c] switch
                {
                    LandCover.Water => Cover.Water,
                    0 => heights[r, c] <= 0.5 ? Cover.Water : Cover.Ground,   // not seen: far out at sea
                    LandCover.Snow => Cover.Snow,
                    LandCover.Trees or LandCover.Grass or LandCover.Crops or LandCover.Wetland or LandCover.Mangroves or LandCover.Moss => Cover.Green,
                    _ => Cover.Ground,
                };
        return map;
    }

    /// <summary>A saved copy of terrarium tiles in <paramref name="folder"/>, named {zoom}_{x}_{y}.png: no network.</summary>
    public static Area FromSavedTiles(string folder, double lat, double lon, double km, string name = "")
    {
        var w = TileWindow(lat, lon, km);
        return BuildArea(lat, lon, km, w.Zoom, name, (z, x, y) =>
        {
            var file = Path.Combine(folder, $"{z}_{x}_{y}.png");
            if (!File.Exists(file)) throw new InvalidOperationException($"The saved tiles have no {z}_{x}_{y}.png in {folder}.");
            return File.ReadAllBytes(file);
        });
    }

    /// <summary>An area from tiles supplied by a function, at a zoom level (for tests, with no network).</summary>
    public static Area FromTiles(double lat, double lon, double km, int zoom, Func<int, int, int, byte[]> tile, string name = "") =>
        BuildArea(lat, lon, km, zoom, name, tile);

    sealed class BusyException() : InvalidOperationException("The elevation server is busy. Try again in a few minutes.");

    static async Task<byte[]> GetTileAsync(int z, int x, int y, Func<string, CancellationToken, Task<byte[]>>? download,
                                           IProgress<string>? status, CancellationToken ct)
    {
        var url = $"https://s3.amazonaws.com/elevation-tiles-prod/terrarium/{z}/{x}/{y}.png";
        for (var wait = 10; ; wait *= 2)
            try { return await One(url, download, ct); }
            catch (BusyException) when (wait <= 40)
            {
                status?.Report($"The elevation server is busy. Trying again in {wait} seconds…");
                await Task.Delay(TimeSpan.FromSeconds(wait), ct);
            }
    }

    static async Task<byte[]> One(string url, Func<string, CancellationToken, Task<byte[]>>? download, CancellationToken ct)
    {
        try
        {
            if (download != null) return await download(url, ct);
            using var request = new HttpRequestMessage(HttpMethod.Get, url);
            request.Headers.UserAgent.ParseAdd("ForgeControl");
            using var answer = await Http.SendAsync(request, ct);
            if (answer.StatusCode is HttpStatusCode.TooManyRequests or HttpStatusCode.BadGateway or HttpStatusCode.GatewayTimeout or HttpStatusCode.ServiceUnavailable)
                throw new BusyException();
            if (!answer.IsSuccessStatusCode) throw new InvalidOperationException($"The elevation server refused the request ({(int)answer.StatusCode}).");
            return await answer.Content.ReadAsByteArrayAsync(ct);
        }
        catch (InvalidOperationException) { throw; }
        catch (Exception e) when (e is HttpRequestException || e is TaskCanceledException && !ct.IsCancellationRequested)
        {
            throw new InvalidOperationException("The elevation data didn't answer. Check the internet connection, or try again in a minute.", e);
        }
    }

    static Area BuildArea(double lat, double lon, double km, int zoom, string name, Func<int, int, int, byte[]> tile) => TextMesh.OnSta(() =>
    {
        double dLat = km * 1000 / 2 / PerDegree;
        double dLon = dLat / Math.Max(0.1, Math.Cos(lat * Math.PI / 180));
        var (x0, y0) = TileOf(lat + dLat, lon - dLon, zoom);
        var (x1, y1) = TileOf(lat - dLat, lon + dLon, zoom);
        int tw = x1 - x0 + 1, th = y1 - y0 + 1;
        int pw = tw * 256, ph = th * 256;
        var mosaic = new double[ph, pw];
        for (var ty = 0; ty < th; ty++)
            for (var tx = 0; tx < tw; tx++)
            {
                var tileHeights = DecodeTile(tile(zoom, x0 + tx, y0 + ty));
                int hh = Math.Min(256, ph - ty * 256), ww = Math.Min(256, pw - tx * 256);
                for (var r = 0; r < hh; r++)
                    for (var c = 0; c < ww; c++)
                        mosaic[ty * 256 + r, tx * 256 + c] = tileHeights[r, c];
            }

        // Sample the area into a square grid (row 0 north, column 0 west), 385 points each way.
        var grid = new double[Samples, Samples];
        for (var r = 0; r < Samples; r++)
        {
            var latAt = lat + dLat - 2 * dLat * r / (Samples - 1);
            var py = WorldY(latAt, zoom) - y0 * 256;
            for (var c = 0; c < Samples; c++)
            {
                var lonAt = lon - dLon + 2 * dLon * c / (Samples - 1);
                var px = WorldX(lonAt, zoom) - x0 * 256;
                grid[r, c] = Bilinear(mosaic, px, py);
            }
        }
        return new Area(name, lat, lon, km, grid);
    });

    static double WorldX(double lon, int zoom) => (lon + 180) / 360 * 256 * (1 << zoom);

    static double WorldY(double lat, int zoom)
    {
        var rad = Math.Clamp(lat, -85.05112878, 85.05112878) * Math.PI / 180;
        return (1 - Math.Log(Math.Tan(rad) + 1 / Math.Cos(rad)) / Math.PI) / 2 * 256 * (1 << zoom);
    }

    /// <summary>A point on the pixel grid, as the average of the four pixels round it.</summary>
    static double Bilinear(double[,] h, double x, double y)
    {
        int rows = h.GetLength(0), cols = h.GetLength(1);
        x = Math.Clamp(x - 0.5, 0, cols - 1);
        y = Math.Clamp(y - 0.5, 0, rows - 1);
        int x0 = (int)Math.Floor(x), y0 = (int)Math.Floor(y);
        int x1 = Math.Min(x0 + 1, cols - 1), y1 = Math.Min(y0 + 1, rows - 1);
        double tx = x - x0, ty = y - y0;
        return h[y0, x0] * (1 - tx) * (1 - ty) + h[y0, x1] * tx * (1 - ty) + h[y1, x0] * (1 - tx) * ty + h[y1, x1] * tx * ty;
    }

    static double[,] DecodeTile(byte[] png)
    {
        if (png.Length == 0) throw new InvalidOperationException("An elevation tile came back empty.");
        try
        {
            using var ms = new MemoryStream(png);
            var frame = BitmapDecoder.Create(ms, BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
            var bmp = new FormatConvertedBitmap(frame, System.Windows.Media.PixelFormats.Bgra32, null, 0);
            int w = bmp.PixelWidth, h = bmp.PixelHeight;
            var px = new byte[w * h * 4];
            bmp.CopyPixels(px, w * 4, 0);
            var hts = new double[h, w];
            for (var r = 0; r < h; r++)
                for (var c = 0; c < w; c++)
                {
                    var i = (r * w + c) * 4;
                    hts[r, c] = HeightOf(px[i + 2], px[i + 1], px[i]);
                }
            return hts;
        }
        catch (Exception e) { throw new InvalidOperationException("An elevation tile couldn't be read.", e); }
    }

    // ---- the model ---------------------------------------------------------------------------------

    /// <summary>The ground height at a point (x east, y north, mm from the middle) of the model. When the model
    /// shows less ground than the fetched area, it takes the middle of the area.</summary>
    static double At(Area area, Spec s, double x, double y)
    {
        int n = area.Elevations.GetLength(0);
        var part = s.Km / area.Km;
        var gx = Math.Clamp((x / s.Size * part + 0.5) * (n - 1), 0, n - 1);
        var gy = Math.Clamp((0.5 - y / s.Size * part) * (n - 1), 0, n - 1);
        int x0 = (int)Math.Floor(gx), y0 = (int)Math.Floor(gy);
        int x1 = Math.Min(x0 + 1, n - 1), y1 = Math.Min(y0 + 1, n - 1);
        double tx = gx - x0, ty = gy - y0;
        var e = area.Elevations;
        return e[y0, x0] * (1 - tx) * (1 - ty) + e[y0, x1] * tx * (1 - ty) + e[y1, x0] * (1 - tx) * ty + e[y1, x1] * tx * ty;
    }

    public static List<GeneratedPart> Make(Area area, Spec s) => TextMesh.OnSta(() =>
    {
        if (s.Size is < 80 or > 240) throw new InvalidOperationException("The map is 80 to 240 mm wide.");
        if (s.Km is < 1 or > 50) throw new InvalidOperationException("The area is 1 to 50 km across.");
        if (s.Km > area.Km + 1e-6) throw new InvalidOperationException("That shows more than the map you got: click Get the map again.");
        if (s.HeightScale is < 1 or > 5) throw new InvalidOperationException("Height scale is 1 to 5 times.");
        if (s.Base is < 1 or > 10) throw new InvalidOperationException("The base is 1 to 10 mm.");
        if (s.ContourEvery < 0) throw new InvalidOperationException("Contour lines go every so many metres (above 0).");
        if (s.Second == SecondColor.Contours && s.ContourEvery <= 0) throw new InvalidOperationException("Choose how often the contour lines go (in metres).");
        if (s.Second == SecondColor.Snow && double.IsNaN(s.SnowAbove)) throw new InvalidOperationException("Pick the height for the snow.");

        double span = s.Km * 1000, half = s.Size / 2;
        double vertical = s.Size / span * s.HeightScale;
        var raw = SampleGrid(area, s, out var x0, out var y0, out var cell, out var n);
        double minElev = double.MaxValue, maxElev = double.MinValue;
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                // The round plate only uses points inside its circle.
                if (s.Round && (x0 + c * cell) * (x0 + c * cell) + (y0 + r * cell) * (y0 + r * cell) > half * half + 1e-6) continue;
                minElev = Math.Min(minElev, raw[r, c]);
                maxElev = Math.Max(maxElev, raw[r, c]);
            }
        if (minElev == double.MaxValue) minElev = 0;
        double Z(double elevation) => s.Base + (elevation - minElev) * vertical - (elevation <= 0 ? WaterLow : 0);

        // Snow: the ground above this elevation is filament 2; the main part stops at the snow line.
        double snowZ = double.NaN;
        if (s.Second == SecondColor.Snow)
        {
            snowZ = Z(s.SnowAbove);
            double lowest = Z(minElev), highest = Z(maxElev);
            snowZ = Math.Clamp(snowZ, lowest, highest);
        }

        var m = new Mesh();
        Mesh? second = null;
        // A colour ends where its triangles do, so the big flat ones are cut along its edge.
        var painter = s.Second == SecondColor.Land ? Painter(area, s) : null;
        if (!s.Round)
        {
            var top = new double[n, n];
            for (var r = 0; r < n; r++)
                for (var c = 0; c < n; c++)
                {
                    var z = Z(raw[r, c]);
                    top[r, c] = s.Second == SecondColor.Snow ? Math.Min(z, snowZ) : z;
                }
            BuildGridMesh(m, top, x0, y0, cell, n, painter == null ? null : (r, c) => (int)painter(x0 + (c + 0.5) * cell, y0 + (r + 0.5) * cell));
            if (s.Second == SecondColor.Snow)
            {
                var snow = new Mesh();
                var vertices = new Dictionary<int, (double X, double Y, double Z)>();
                var cells = new List<int[]>();
                for (var r = 0; r < n - 1; r++)
                    for (var c = 0; c < n - 1; c++)
                    {
                        if (raw[r, c] <= s.SnowAbove || raw[r, c + 1] <= s.SnowAbove || raw[r + 1, c + 1] <= s.SnowAbove || raw[r + 1, c] <= s.SnowAbove) continue;
                        int[] ids = { r * n + c, r * n + c + 1, (r + 1) * n + c + 1, (r + 1) * n + c };
                        foreach (var id in ids)
                        {
                            int rr = id / n, cc = id % n;
                            if (!vertices.ContainsKey(id)) vertices[id] = (x0 + cc * cell, y0 + rr * cell, Z(raw[rr, cc]));
                        }
                        cells.Add(ids);
                    }
                if (cells.Count > 0)
                {
                    SolidFromCells(snow, vertices, cells, snowZ);
                    second = snow;
                }
            }
        }
        else
        {
            // A round plate: a polar grid, cut at the circle, so the edge is smooth.
            int rings = Math.Clamp((int)Math.Round(half / 0.5), 8, 240);
            int seg = Math.Clamp((int)Math.Round(2 * Math.PI * half / 0.8), 48, 600);
            var vertices = new Dictionary<int, (double X, double Y, double Z)>();
            var topAll = new Dictionary<int, double>();
            int Id(int ring, int s) => ring == 0 ? 0 : 1 + (ring - 1) * seg + ((s % seg + seg) % seg);
            var centre = Z(At(area, s, 0, 0));
            var topCentre = s.Second == SecondColor.Snow ? Math.Min(centre, snowZ) : centre;
            vertices[0] = (0, 0, topCentre);
            for (var ring = 1; ring <= rings; ring++)
            {
                var rad = half * ring / rings;
                for (var k = 0; k < seg; k++)
                {
                    var a = 2 * Math.PI * k / seg;
                    var x = rad * Math.Cos(a);
                    var y = rad * Math.Sin(a);
                    var z = Z(At(area, s, x, y));
                    var id = Id(ring, k);
                    vertices[id] = (x, y, s.Second == SecondColor.Snow ? Math.Min(z, snowZ) : z);
                    topAll[id] = z;
                }
            }
            var cells = new List<int[]>();
            for (var k = 0; k < seg; k++) cells.Add(new[] { 0, Id(1, k), Id(1, k + 1) });
            for (var ring = 2; ring <= rings; ring++)
                for (var k = 0; k < seg; k++)
                    cells.Add(new[] { Id(ring - 1, k), Id(ring, k), Id(ring, k + 1), Id(ring - 1, k + 1) });
            SolidFromCells(m, vertices, cells, 0);
            if (s.Second == SecondColor.Snow)
            {
                var snow = new Mesh();
                var snowVerts = new Dictionary<int, (double X, double Y, double Z)>();
                var snowCells = new List<int[]>();
                double zThreshold = Z(s.SnowAbove);
                bool Above(int id) => id == 0 ? centre > zThreshold : topAll[id] > zThreshold;
                void Keep(int[] cell)
                {
                    if (!cell.All(Above)) return;
                    foreach (var id in cell)
                    {
                        if (snowVerts.ContainsKey(id)) continue;
                        if (id == 0) { snowVerts[id] = (0, 0, centre); continue; }
                        var (vx, vy, _) = vertices[id];
                        snowVerts[id] = (vx, vy, topAll[id]);
                    }
                    snowCells.Add(cell);
                }
                for (var k = 0; k < seg; k++) Keep(new[] { 0, Id(1, k), Id(1, k + 1) });
                for (var ring = 2; ring <= rings; ring++)
                    for (var k = 0; k < seg; k++)
                        Keep(new[] { Id(ring - 1, k), Id(ring, k), Id(ring, k + 1), Id(ring - 1, k + 1) });
                if (snowCells.Count > 0)
                {
                    SolidFromCells(snow, snowVerts, snowCells, snowZ);
                    second = snow;
                }
            }
        }

        // Contour lines: raised 0.4 mm along every level; in filament 2 when asked, else part of the main colour.
        Mesh? contours = null;
        if (s.ContourEvery > 0)
        {
            // On painted ground they are a part of their own, so they stay the ground's colour and stand out.
            var target = s.Second is SecondColor.Contours or SecondColor.Land ? (contours = new Mesh()) : m;
            // The grid gives a piece of line per 0.5 mm square: joined into whole lines and straightened within 0.1 mm
            // (the line is 0.8 mm wide), a few long pieces each, instead of tens of thousands of tiny ones.
            foreach (var seg in Lines(Contours(raw, x0, y0, cell, s.ContourEvery), LineTol))
            {
                if (s.Round)
                {
                    double mr = half - ContourWidth;
                    if (seg.A.X * seg.A.X + seg.A.Y * seg.A.Y > mr * mr || seg.B.X * seg.B.X + seg.B.Y * seg.B.Y > mr * mr) continue;
                    double mx = (seg.A.X + seg.B.X) / 2, my = (seg.A.Y + seg.B.Y) / 2;
                    if (mx * mx + my * my > mr * mr) continue;
                }
                Ribbon(target, seg.A, seg.B, (x, y) => Z(SurfaceAt(raw, n, x0, y0, cell, x, y)),
                    s.Round ? null : (x0, x0 + (n - 1) * cell, y0, y0 + (n - 1) * cell));
            }
        }

        // The name strip in front, like the city map's.
        double strip = 0, cap = 0, tw = 0, th = 0;
        Mesh? name = null;
        var words = (s.Words ?? "").Trim();
        if (words.Length > 0)
        {
            cap = s.Size * 0.06;
            (tw, th) = TextMesh.Measure(words, cap, s.Font);
            if (tw > s.Size * 0.9) { cap *= s.Size * 0.9 / tw; (tw, th) = TextMesh.Measure(words, cap, s.Font); }
            if (cap < 3) throw new InvalidOperationException("The name is too long for this size; use a shorter one.");
            strip = th + 6;
            double w = s.Round ? Math.Max(tw + 12, s.Size * 0.4) : s.Size;
            double back = s.Round ? -half + w * w / (4 * s.Size) + 4 : -half + 0.2;
            var plate = painter == null ? m : name = new Mesh();
            plate.Box(-w / 2, -half - strip, 0, w / 2, back, s.Base);
            plate.AddText(words, -tw / 2, -half - strip + 3, s.Base - 0.2, s.Base + 0.6, cap, s.Font);
        }

        var parts = new List<GeneratedPart> { new("terrain", m, 1, "terrain") };
        if (s.Second == SecondColor.Snow && second is { Triangles: > 0 }) parts.Add(new("snow", second, 2, "terrain"));
        else if (s.Second == SecondColor.Contours && contours is { Triangles: > 0 }) parts.Add(new("contours", contours, 2, "terrain"));
        else if (painter != null)
        {
            if (contours is { Triangles: > 0 }) parts.Add(new("contours", contours, 1, "terrain"));
            if (name != null) parts.Add(new("name", name, 1, "terrain"));
        }
        return parts;
    });

    // ---- painted ground ----------------------------------------------------------------------------

    /// <summary>
    /// What the ground is at a point of the model. The satellite's squares become smooth shapes, and patches too small
    /// to print well join what's round them.
    /// </summary>
    internal static Func<double, double, Cover> Painter(Area area, Spec s)
    {
        if (area.Covers is not { } covers) throw new InvalidOperationException("What covers the ground couldn't be found. Click Get the map again, or pick fewer colors.");
        const double Cell = 0.4, Least = 4;   // mm, mm²
        int n = (int)Math.Ceiling(s.Size / Cell), from = covers.GetLength(0), kinds = Enum.GetValues<Cover>().Length;
        double step = s.Size / n, part = s.Km / area.Km;
        var map = new byte[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                double x = -s.Size / 2 + (c + 0.5) * step, y = -s.Size / 2 + (r + 0.5) * step;
                int gx = (int)Math.Round((x / s.Size * part + 0.5) * (from - 1)), gy = (int)Math.Round((0.5 - y / s.Size * part) * (from - 1));
                var kind = covers[Math.Clamp(gy, 0, from - 1), Math.Clamp(gx, 0, from - 1)];
                if (kind != Cover.Water && At(area, s, x, y) > s.SnowAbove) kind = Cover.Snow;   // never, when it is NaN
                map[r, c] = (byte)kind;
            }
        // Each kind blurred over at least one of the satellite's 10 m squares; the strongest at a point is what's there.
        var radius = Math.Max(1, (int)Math.Round(Math.Max(0.5, 10 / (s.Km * 1000) * s.Size * 0.8) / step));
        var best = new float[n, n];
        var smooth = new byte[n, n];
        for (var k = 0; k < kinds; k++)
        {
            var on = new float[n, n];
            for (var r = 0; r < n; r++) for (var c = 0; c < n; c++) on[r, c] = map[r, c] == k ? 1 : 0;
            for (var pass = 0; pass < 2; pass++) on = Blur(on, radius);
            for (var r = 0; r < n; r++) for (var c = 0; c < n; c++) if (on[r, c] > best[r, c]) (best[r, c], smooth[r, c]) = (on[r, c], (byte)k);
        }
        Join(smooth, (int)(Least / (step * step)));
        return (x, y) => (Cover)smooth[Math.Clamp((int)((y + s.Size / 2) / step), 0, n - 1), Math.Clamp((int)((x + s.Size / 2) / step), 0, n - 1)];
    }

    static float[,] Blur(float[,] a, int radius)
    {
        int n = a.GetLength(0);
        for (var turn = 0; turn < 2; turn++)   // along the rows, then (turned) along the columns
        {
            var b = new float[n, n];
            for (var r = 0; r < n; r++)
            {
                double sum = 0;
                for (var c = -radius; c <= radius; c++) sum += a[r, Math.Clamp(c, 0, n - 1)];
                for (var c = 0; c < n; c++)
                {
                    b[c, r] = (float)(sum / (2 * radius + 1));
                    sum += a[r, Math.Min(c + radius + 1, n - 1)] - a[r, Math.Max(c - radius, 0)];
                }
            }
            a = b;
        }
        return a;
    }

    /// <summary>Gives every patch smaller than <paramref name="least"/> squares to the neighbour it touches most.</summary>
    static void Join(byte[,] map, int least)
    {
        int n = map.GetLength(0);
        var seen = new bool[n, n];
        var patch = new List<(int R, int C)>();
        for (var r0 = 0; r0 < n; r0++)
            for (var c0 = 0; c0 < n; c0++)
            {
                if (seen[r0, c0]) continue;
                var kind = map[r0, c0];
                var round = new int[256];
                patch.Clear();
                patch.Add((r0, c0));
                seen[r0, c0] = true;
                for (var i = 0; i < patch.Count; i++)
                    foreach (var (dr, dc) in new[] { (0, 1), (1, 0), (0, -1), (-1, 0) })
                    {
                        int r = patch[i].R + dr, c = patch[i].C + dc;
                        if (r < 0 || c < 0 || r >= n || c >= n) continue;
                        if (map[r, c] != kind) round[map[r, c]]++;
                        else if (!seen[r, c]) { seen[r, c] = true; patch.Add((r, c)); }
                    }
                if (patch.Count >= least || round.Max() == 0) continue;
                var into = (byte)Array.IndexOf(round, round.Max());
                foreach (var (r, c) in patch) map[r, c] = into;
            }
    }

    /// <summary>The filament of each triangle of the ground: its top in the colour of what's there, its sides and bottom in the first.</summary>
    /// <param name="used">What is on the map, in the order of the filaments. The ground is always the first.</param>
    public static int[] Paint(Mesh ground, Area area, Spec s, out List<Cover> used)
    {
        var painter = Painter(area, s);
        var kinds = ground.Faces.Select(t =>
        {
            double up = (t[1].X - t[0].X) * (double)(t[2].Y - t[0].Y) - (t[1].Y - t[0].Y) * (double)(t[2].X - t[0].X);
            return up > 1e-7 ? painter((t[0].X + t[1].X + t[2].X) / 3, (t[0].Y + t[1].Y + t[2].Y) / 3) : Cover.Ground;
        }).ToList();
        var there = kinds.Distinct().Append(Cover.Ground).Distinct().Order().ToList();
        used = there;
        return kinds.Select(k => there.IndexOf(k) + 1).ToArray();
    }

    /// <summary>The painted ground as a mesh for each filament, for its picture (they aren't solids).</summary>
    public static List<(int Filament, Mesh Mesh)> ByFilament(Mesh ground, int[] paint)
    {
        var all = new Dictionary<int, Mesh>();
        for (var i = 0; i < paint.Length; i++)
        {
            if (!all.TryGetValue(paint[i], out var m)) all[paint[i]] = m = new Mesh();
            var t = ground.Faces[i];
            m.Triangle(t[0], t[1], t[2]);
        }
        return all.OrderBy(x => x.Key).Select(x => (x.Key, x.Value)).ToList();
    }

    internal static double[,] SampleGrid(Area area, Spec s, out double x0, out double y0, out double cell, out int n)
    {
        if (s.Round)
        {
            // Contours use a regular square grid over the plate; the round mesh samples the ground directly.
            n = Math.Clamp((int)Math.Ceiling(s.Size / 0.75) + 1, 32, 241);
            cell = s.Size / (n - 1);
            x0 = y0 = -s.Size / 2;
            var g = new double[n, n];
            for (var r = 0; r < n; r++)
                for (var c = 0; c < n; c++)
                    g[r, c] = At(area, s, x0 + c * cell, y0 + r * cell);
            return g;
        }
        n = Math.Clamp((int)Math.Ceiling(s.Size / CellMm) + 1, 8, 481);
        cell = s.Size / (n - 1);
        x0 = y0 = -s.Size / 2;
        var grid = new double[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                grid[r, c] = At(area, s, x0 + c * cell, y0 + r * cell);
        return grid;
    }

    const double FlatTol = 0.03;   // mm a thinned leaf may be off the full grid before it is split

    /// <summary>
    /// The top and sides of a square height grid, closed underneath at z = 0. The top is adaptive: a quadtree leaf
    /// stays whole where its bilinear surface is within <see cref="FlatTol"/> of the full grid, and is split where the
    /// ground curves. Neighbouring leaves of different sizes meet through a fan from the leaf's centre. The outer
    /// edge keeps every grid point, so the walls and the bottom meet it edge for edge.
    /// </summary>
    static void BuildGridMesh(Mesh m, double[,] top, double x0, double y0, double cell, int n, Func<int, int, int>? kind = null)
    {
        int cells = n - 1;
        var kinds = new int[cells, cells];
        if (kind != null) for (var r = 0; r < cells; r++) for (var c = 0; c < cells; c++) kinds[r, c] = kind(r, c);
        bool OneKind(int r0, int r1, int c0, int c1)
        {
            if (kind == null) return true;
            for (var r = r0; r < r1; r++) for (var c = c0; c < c1; c++) if (kinds[r, c] != kinds[r0, c0]) return false;
            return true;
        }
        double x1 = x0 + cells * cell, y1 = y0 + cells * cell;
        var leaves = new List<(int R0, int R1, int C0, int C1)>();
        void Fit(int r0, int r1, int c0, int c1)
        {
            if ((r1 - r0 == 1 && c1 - c0 == 1) || (OneKind(r0, r1, c0, c1) && Deviation(top, r0, r1, c0, c1) <= FlatTol))
            {
                leaves.Add((r0, r1, c0, c1));
                return;
            }
            int w = c1 - c0, h = r1 - r0;
            if (w >= h && w > 1)
            {
                int cm = c0 + w / 2;
                Fit(r0, r1, c0, cm);
                Fit(r0, r1, cm, c1);
            }
            else
            {
                int rm = r0 + h / 2;
                Fit(r0, rm, c0, c1);
                Fit(rm, r1, c0, c1);
            }
        }
        Fit(0, cells, 0, cells);
        // Every leaf corner is a vertex on its two grid lines; a bigger neighbour picks them up as points along its side.
        var rowPts = new Dictionary<int, SortedSet<int>>();
        var colPts = new Dictionary<int, SortedSet<int>>();
        void AddCorner(int r, int c)
        {
            if (!rowPts.TryGetValue(r, out var cols)) rowPts[r] = cols = new SortedSet<int>();
            if (!colPts.TryGetValue(c, out var rows)) colPts[c] = rows = new SortedSet<int>();
            cols.Add(c);
            rows.Add(r);
        }
        foreach (var (r0, r1, c0, c1) in leaves)
        {
            AddCorner(r0, c0); AddCorner(r0, c1); AddCorner(r1, c0); AddCorner(r1, c1);
        }

        // The top: each leaf as two triangles, or a fan from its centre when a neighbour's corners fall along its side.
        foreach (var (r0, r1, c0, c1) in leaves)
        {
            var pts = new List<(int R, int C)>();
            foreach (var c in rowPts[r0].Where(c => c >= c0 && c <= c1)) pts.Add((r0, c));
            foreach (var r in colPts[c1].Where(r => r > r0 && r <= r1)) pts.Add((r, c1));
            foreach (var c in rowPts[r1].Where(c => c >= c0 && c < c1).Reverse()) pts.Add((r1, c));
            foreach (var r in colPts[c0].Where(r => r > r0 && r < r1).Reverse()) pts.Add((r, c0));
            var v = pts.Select(p => (X: x0 + p.C * cell, Y: y0 + p.R * cell, Z: top[p.R, p.C])).ToList();
            if (v.Count == 4)
            {
                m.Triangle(v[0], v[1], v[2]);
                m.Triangle(v[0], v[2], v[3]);
            }
            else
            {
                var cx = x0 + (c0 + c1) / 2.0 * cell;
                var cy = y0 + (r0 + r1) / 2.0 * cell;
                // On the leaf's own diagonal (r0,c0)-(r1,c1), so the fan matches the two-triangle leaf surface.
                var cz = (top[r0, c0] + top[r1, c1]) / 2;
                for (var i = 0; i < v.Count; i++) m.Triangle((cx, cy, cz), v[i], v[(i + 1) % v.Count]);
            }
        }

        // Walls on the outer edge, split at every leaf corner there.
        var south = rowPts[0].ToList();
        var north = rowPts[cells].ToList();
        var west = colPts[0].ToList();
        var east = colPts[cells].ToList();
        for (var i = 0; i + 1 < south.Count; i++)
        {
            double ax = x0 + south[i] * cell, bx = x0 + south[i + 1] * cell;
            double za = top[0, south[i]], zb = top[0, south[i + 1]];
            m.Triangle((ax, y0, 0), (bx, y0, 0), (bx, y0, zb));
            m.Triangle((ax, y0, 0), (bx, y0, zb), (ax, y0, za));
        }
        for (var i = 0; i + 1 < north.Count; i++)
        {
            double ax = x0 + north[i] * cell, bx = x0 + north[i + 1] * cell;
            double za = top[cells, north[i]], zb = top[cells, north[i + 1]];
            m.Triangle((ax, y1, 0), (bx, y1, zb), (bx, y1, 0));
            m.Triangle((ax, y1, 0), (ax, y1, za), (bx, y1, zb));
        }
        for (var i = 0; i + 1 < west.Count; i++)
        {
            double ay = y0 + west[i] * cell, by = y0 + west[i + 1] * cell;
            double za = top[west[i], 0], zb = top[west[i + 1], 0];
            m.Triangle((x0, ay, 0), (x0, ay, za), (x0, by, zb));
            m.Triangle((x0, ay, 0), (x0, by, zb), (x0, by, 0));
        }
        for (var i = 0; i + 1 < east.Count; i++)
        {
            double ay = y0 + east[i] * cell, by = y0 + east[i + 1] * cell;
            double za = top[east[i], cells], zb = top[east[i + 1], cells];
            m.Triangle((x1, ay, 0), (x1, by, 0), (x1, by, zb));
            m.Triangle((x1, ay, 0), (x1, by, zb), (x1, ay, za));
        }

        // Bottom: a fan from the middle to the outer edge (walked the other way round, to face down).
        var (mx, my) = (x0 + cells * cell / 2, y0 + cells * cell / 2);
        void Floor(double px, double py, double qx, double qy) => m.Triangle((mx, my, 0), (px, py, 0), (qx, qy, 0));
        for (var i = south.Count - 1; i > 0; i--)
            Floor(x0 + south[i] * cell, y0, x0 + south[i - 1] * cell, y0);
        for (var i = east.Count - 1; i > 0; i--)
            Floor(x1, y0 + east[i] * cell, x1, y0 + east[i - 1] * cell);
        for (var i = 0; i + 1 < north.Count; i++)
            Floor(x0 + north[i] * cell, y1, x0 + north[i + 1] * cell, y1);
        for (var i = 0; i + 1 < west.Count; i++)
            Floor(x0, y0 + west[i] * cell, x0, y0 + west[i + 1] * cell);
    }

    /// <summary>
    /// How far the full grid's surface is from the leaf's own flat-pair (two triangles along its diagonal) at the grid
    /// points, cell centres and cell edge midpoints. The leaf's surface is what it will add to the mesh, so a leaf that
    /// passes stays within <see cref="FlatTol"/> of the full grid everywhere, not just where the grid is sampled.
    /// </summary>
    static double Deviation(double[,] top, int r0, int r1, int c0, int c1)
    {
        double za = top[r0, c0], zb = top[r0, c1], zd = top[r1, c0], zc = top[r1, c1];
        double dr = r1 - r0, dc = c1 - c0;
        double Leaf(double u, double v) => u >= v
            ? za + u * (zb - za) + v * (zc - zb)
            : za + v * (zd - za) + u * (zc - zd);
        double worst = 0;
        bool Worse(double d)
        {
            if (d <= worst) return false;
            worst = d;
            return worst > FlatTol;
        }
        for (var r = r0; r <= r1; r++)
        {
            double v = (r - r0) / dr;
            for (var c = c0; c <= c1; c++)
                if (Worse(Math.Abs(top[r, c] - Leaf((c - c0) / dc, v)))) return worst;
        }
        for (var r = r0; r < r1; r++)
            for (var c = c0; c < c1; c++)
            {
                double u0 = (c - c0) / dc, u1 = (c + 1 - c0) / dc;
                double v0 = (r - r0) / dr, v1 = (r + 1 - r0) / dr;
                if (Worse(Math.Abs((top[r, c] + top[r + 1, c + 1]) / 2 - Leaf((u0 + u1) / 2, (v0 + v1) / 2)))) return worst;
                if (Worse(Math.Abs((top[r, c] + top[r, c + 1]) / 2 - Leaf((u0 + u1) / 2, v0)))) return worst;
                if (Worse(Math.Abs((top[r + 1, c] + top[r + 1, c + 1]) / 2 - Leaf((u0 + u1) / 2, v1)))) return worst;
                if (Worse(Math.Abs((top[r, c] + top[r + 1, c]) / 2 - Leaf(u0, (v0 + v1) / 2)))) return worst;
                if (Worse(Math.Abs((top[r, c + 1] + top[r + 1, c + 1]) / 2 - Leaf(u1, (v0 + v1) / 2)))) return worst;
            }
        return worst;
    }

    /// <summary>
    /// A closed solid from flat cells (each a counter-clockwise loop of vertex ids seen from above): top faces
    /// through the vertices' heights, a flat bottom, and walls on every edge no other cell shares.
    /// </summary>
    static void SolidFromCells(Mesh m, Dictionary<int, (double X, double Y, double Z)> top, List<int[]> cells, double bottomZ)
    {
        var edges = new HashSet<(int, int)>();
        foreach (var cell in cells)
            for (var i = 0; i < cell.Length; i++) edges.Add((cell[i], cell[(i + 1) % cell.Length]));
        foreach (var cell in cells)
        {
            var v0 = top[cell[0]];
            for (var i = 1; i < cell.Length - 1; i++)
            {
                var va = top[cell[i]];
                var vb = top[cell[i + 1]];
                m.Triangle((v0.X, v0.Y, v0.Z), (va.X, va.Y, va.Z), (vb.X, vb.Y, vb.Z));
                m.Triangle((v0.X, v0.Y, bottomZ), (vb.X, vb.Y, bottomZ), (va.X, va.Y, bottomZ));
            }
            for (var i = 0; i < cell.Length; i++)
            {
                int a = cell[i], b = cell[(i + 1) % cell.Length];
                if (edges.Contains((b, a))) continue;
                var va = top[a];
                var vb = top[b];
                m.Triangle((va.X, va.Y, bottomZ), (vb.X, vb.Y, bottomZ), (vb.X, vb.Y, vb.Z));
                m.Triangle((va.X, va.Y, bottomZ), (vb.X, vb.Y, vb.Z), (va.X, va.Y, va.Z));
            }
        }
    }

    // ---- contours ----------------------------------------------------------------------------------

    /// <summary>
    /// Where the ground crosses each level (a multiple of <paramref name="every"/> metres) on a square grid: row 0
    /// is at y0, column 0 at x0; one point of the grid every <paramref name="cell"/> mm.
    /// </summary>
    public static List<(double Level, (double X, double Y) A, (double X, double Y) B)> Contours(
        double[,] elevations, double x0, double y0, double cell, double every)
    {
        var result = new List<(double, (double, double), (double, double))>();
        if (every <= 0) return result;
        int n = elevations.GetLength(0);
        for (var r = 0; r < n - 1; r++)
            for (var c = 0; c < n - 1; c++)
            {
                double e0 = elevations[r, c], e1 = elevations[r, c + 1], e2 = elevations[r + 1, c + 1], e3 = elevations[r + 1, c];
                double lo = Math.Min(Math.Min(e0, e1), Math.Min(e2, e3)), hi = Math.Max(Math.Max(e0, e1), Math.Max(e2, e3));
                int first = (int)Math.Ceiling(lo / every - 1e-9), last = (int)Math.Floor(hi / every + 1e-9);
                for (var k = first; k <= last; k++)
                {
                    double L = k * every;
                    var hits = new List<(double X, double Y)>();
                    void Edge(double xa, double ya, double ea, double xb, double yb, double eb)
                    {
                        if (!((ea < L && eb >= L) || (eb < L && ea >= L))) return;
                        var t = (L - ea) / (eb - ea);
                        hits.Add((xa + (xb - xa) * t, ya + (yb - ya) * t));
                    }
                    Edge(x0 + c * cell, y0 + r * cell, e0, x0 + (c + 1) * cell, y0 + r * cell, e1);
                    Edge(x0 + (c + 1) * cell, y0 + r * cell, e1, x0 + (c + 1) * cell, y0 + (r + 1) * cell, e2);
                    Edge(x0 + (c + 1) * cell, y0 + (r + 1) * cell, e2, x0 + c * cell, y0 + (r + 1) * cell, e3);
                    Edge(x0 + c * cell, y0 + (r + 1) * cell, e3, x0 + c * cell, y0 + r * cell, e0);
                    if (hits.Count == 2) result.Add((L, hits[0], hits[1]));
                    else if (hits.Count == 4)
                    {
                        result.Add((L, hits[0], hits[1]));
                        result.Add((L, hits[2], hits[3]));
                    }
                }
            }
        return result;
    }

    const double LineTol = 0.1;   // mm a straightened contour line may be off the one the grid gives

    /// <summary>
    /// Contour pieces joined end to end into lines (one level at a time) and straightened by Douglas–Peucker within
    /// <paramref name="tol"/> mm, given back as pieces again: the same lines, in far fewer, longer pieces.
    /// </summary>
    internal static List<(double Level, (double X, double Y) A, (double X, double Y) B)> Lines(
        List<(double Level, (double X, double Y) A, (double X, double Y) B)> pieces, double tol)
    {
        var result = new List<(double, (double, double), (double, double))>();
        static (long, long) Key((double X, double Y) p) => ((long)Math.Round(p.X * 1e5), (long)Math.Round(p.Y * 1e5));
        foreach (var level in pieces.GroupBy(p => p.Level))
        {
            var segs = level.ToList();
            var used = new bool[segs.Count];
            var at = new Dictionary<(long, long), List<int>>();
            for (var i = 0; i < segs.Count; i++)
                foreach (var k in new[] { Key(segs[i].A), Key(segs[i].B) })
                {
                    if (!at.TryGetValue(k, out var l)) at[k] = l = new List<int>();
                    l.Add(i);
                }
            int? Next((double X, double Y) p)
            {
                foreach (var j in at[Key(p)]) if (!used[j]) return j;
                return null;
            }
            for (var i = 0; i < segs.Count; i++)
            {
                if (used[i]) continue;
                used[i] = true;
                var line = new LinkedList<(double X, double Y)>(new[] { segs[i].A, segs[i].B });
                // Grow the line at its end, then at its start.
                for (var j = Next(line.Last!.Value); j is { } jj; j = Next(line.Last!.Value))
                {
                    used[jj] = true;
                    line.AddLast(Key(segs[jj].A) == Key(line.Last!.Value) ? segs[jj].B : segs[jj].A);
                }
                for (var j = Next(line.First!.Value); j is { } jj; j = Next(line.First!.Value))
                {
                    used[jj] = true;
                    line.AddFirst(Key(segs[jj].A) == Key(line.First!.Value) ? segs[jj].B : segs[jj].A);
                }
                var pts = line.ToList();
                var keep = Straighten(pts, tol);
                for (var k = 0; k + 1 < keep.Count; k++) result.Add((level.Key, keep[k], keep[k + 1]));
            }
        }
        return result;
    }

    /// <summary>Douglas–Peucker: the points of a line to keep so no dropped point is more than tol off it.</summary>
    static List<(double X, double Y)> Straighten(List<(double X, double Y)> pts, double tol)
    {
        if (pts.Count < 3) return pts;
        var keep = new bool[pts.Count];
        keep[0] = keep[^1] = true;
        var stack = new Stack<(int, int)>();
        stack.Push((0, pts.Count - 1));
        while (stack.Count > 0)
        {
            var (a, b) = stack.Pop();
            if (b - a < 2) continue;
            double ax = pts[a].X, ay = pts[a].Y, dx = pts[b].X - ax, dy = pts[b].Y - ay;
            var len = Math.Sqrt(dx * dx + dy * dy);
            int worst = -1;
            double far = tol;
            for (var i = a + 1; i < b; i++)
            {
                double d = len < 1e-9
                    ? Math.Sqrt((pts[i].X - ax) * (pts[i].X - ax) + (pts[i].Y - ay) * (pts[i].Y - ay))
                    : Math.Abs((pts[i].X - ax) * dy - (pts[i].Y - ay) * dx) / len;
                if (d > far) { far = d; worst = i; }
            }
            if (worst < 0) continue;
            keep[worst] = true;
            stack.Push((a, worst));
            stack.Push((worst, b));
        }
        return pts.Where((_, i) => keep[i]).ToList();
    }

    /// <summary>The ground height at a point between the grid's rows and columns, as a smooth sheet.</summary>
    static double SurfaceAt(double[,] grid, int n, double x0, double y0, double cell, double x, double y)
    {
        var gx = Math.Clamp((x - x0) / cell, 0, n - 1);
        var gy = Math.Clamp((y - y0) / cell, 0, n - 1);
        int x1 = (int)Math.Floor(gx), y1 = (int)Math.Floor(gy);
        int x2 = Math.Min(x1 + 1, n - 1), y2 = Math.Min(y1 + 1, n - 1);
        double tx = gx - x1, ty = gy - y1;
        return grid[y1, x1] * (1 - tx) * (1 - ty) + grid[y1, x2] * tx * (1 - ty) + grid[y2, x1] * (1 - tx) * ty + grid[y2, x2] * tx * ty;
    }

    /// <summary>A raised contour line, 0.8 mm wide and 0.4 mm proud of the ground, as one closed prism.</summary>
    static void Ribbon(Mesh m, (double X, double Y) a, (double X, double Y) b, Func<double, double, double> ground,
                       (double MinX, double MaxX, double MinY, double MaxY)? bounds = null)
    {
        double dx = b.X - a.X, dy = b.Y - a.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        if (len < 1e-6) return;
        dx /= len; dy /= len;
        double hw = ContourWidth / 2, extend = hw * 0.4;
        double ax = a.X - dx * extend, ay = a.Y - dy * extend, bx = b.X + dx * extend, by = b.Y + dy * extend;
        double nx = -dy * hw, ny = dx * hw;
        // The corners round the ribbon, counter-clockwise seen from above, kept on the plate.
        (double X, double Y) Fit(double x, double y) => bounds is { } e
            ? (Math.Clamp(x, e.MinX, e.MaxX), Math.Clamp(y, e.MinY, e.MaxY))
            : (x, y);
        var corners = new (double X, double Y)[]
        {
            Fit(ax - nx, ay - ny), Fit(bx - nx, by - ny), Fit(bx + nx, by + ny), Fit(ax + nx, ay + ny),
        };
        var bottom = corners.Select(p => (p.X, p.Y, ground(p.X, p.Y) - 0.03)).ToArray();
        var top = corners.Select(p => (p.X, p.Y, ground(p.X, p.Y) + ContourRaised)).ToArray();
        m.Triangle(top[0], top[1], top[2]); m.Triangle(top[0], top[2], top[3]);
        m.Triangle(bottom[0], bottom[2], bottom[1]); m.Triangle(bottom[0], bottom[3], bottom[2]);
        for (var i = 0; i < 4; i++)
        {
            int j = (i + 1) % 4;
            m.Triangle(bottom[i], bottom[j], top[j]);
            m.Triangle(bottom[i], top[j], top[i]);
        }
    }
}
