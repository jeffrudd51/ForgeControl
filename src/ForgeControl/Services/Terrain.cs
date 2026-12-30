using System.Globalization;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>
/// A piece of real land's heights: from the US Geological Survey where it has them (down to a metre in much of the US),
/// else from Mapterhorn (the countries' own open surveys), else from Mapzen's free terrain tiles. With them, what the
/// satellite saw covering the ground (<see cref="LandCover"/>), and the lines of equal height over a grid.
/// </summary>
public static class Terrain
{
    public const string Credit = "Elevation data: Mapzen Terrain Tiles (USGS, SRTM and others)";
    public const string SharpCredit = "Elevation data: © Mapterhorn (mapterhorn.com/attribution)";
    public const string UsgsCredit = "Elevation data: US Geological Survey 3DEP";
    /// <summary>What the ground is.</summary>
    public enum Cover : byte { Ground, Green, Water, Snow }

    /// <summary>The map round a place: <see cref="Elevations"/> is a square grid (row 0 north, column 0 west) over
    /// <see cref="Km"/> km of ground, in metres above sea level.</summary>
    public sealed record Area(string Name, double Lat, double Lon, double Km, double[,] Elevations)
    {
        /// <summary>What covers the ground, over the same square; null when it couldn't be had.</summary>
        public Cover[,]? Covers { get; init; }
        public string Source { get; init; } = Credit;
    }

    const double PerDegree = 111_195;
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
    public static (int Zoom, int X0, int Y0, int X1, int Y1) TileWindow(double lat, double lon, double km, int most = 18)
    {
        double dLat = km * 1000 / 2 / PerDegree;
        double dLon = dLat / Math.Max(0.1, Math.Cos(lat * Math.PI / 180));
        for (var z = most; z >= 1; z--)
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
        var (lat, lon) = await CityMap.LocateAsync(place, status, ct);
        return await FetchAtAsync(lat, lon, km, place, status, ct, download);
    }

    /// <summary>The heights and what covers the ground round a spot, any size: the best of each source there.</summary>
    public static async Task<Area> FetchAtAsync(double lat, double lon, double km, string place, IProgress<string>? status, CancellationToken ct,
                                                Func<string, CancellationToken, Task<byte[]>>? download = null)
    {
        status?.Report("Getting the height map…");
        Area? sharp = null;
        if (download == null)
            try
            {
                // The coarse tiles are 256 pixels, so the same window one zoom out has the same detail in a quarter of the tiles.
                var zoom = Math.Clamp(TileWindow(lat, lon, km).Zoom - 1, 1, 17);
                try { sharp = await SharpAsync(lat, lon, km, zoom, place, ct); }
                // How far in the tiles go differs from place to place; this far they all do, or nearly.
                catch when (zoom > 14 && !ct.IsCancellationRequested) { sharp = await SharpAsync(lat, lon, km, 14, place, ct); }
            }
            catch (Exception e) when (!ct.IsCancellationRequested) { Log.Warn("Map: no heights from Mapterhorn, so the coarser ones", e); }
        var area = sharp ?? await CoarseAsync(lat, lon, km, place, status, ct, download);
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

    /// <summary>The coarse tiles go no further in than this.</summary>
    const int CoarseZoom = 15;

    static async Task<Area> CoarseAsync(double lat, double lon, double km, string place, IProgress<string>? status, CancellationToken ct,
                                        Func<string, CancellationToken, Task<byte[]>>? download)
    {
        var w = TileWindow(lat, lon, km, CoarseZoom);
        var fetch = new Dictionary<(int X, int Y), Task<byte[]>>();
        for (var y = w.Y0; y <= w.Y1; y++)
            for (var x = w.X0; x <= w.X1; x++)
                fetch[(x, y)] = GetTileAsync(w.Zoom, x, y, download, status, ct);
        await Task.WhenAll(fetch.Values);
        return BuildArea(lat, lon, km, w.Zoom, place, (z, x, y) => fetch[(x, y)].Result);
    }

    /// <summary>Mapterhorn's heights: the countries' own laser surveys where they are open, else Copernicus. Its tiles are 512 pixels.</summary>
    static async Task<Area> SharpAsync(double lat, double lon, double km, int zoom, string place, CancellationToken ct)
    {
        double dLat = km * 1000 / 2 / PerDegree, dLon = dLat / Math.Max(0.1, Math.Cos(lat * Math.PI / 180));
        var (x0, y0) = TileOf(lat + dLat, lon - dLon, zoom);
        var (x1, y1) = TileOf(lat - dLat, lon + dLon, zoom);
        var fetch = new Dictionary<(int X, int Y), Task<byte[]>>();
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                fetch[(x, y)] = One($"https://tiles.mapterhorn.com/{zoom}/{x}/{y}.webp", null, ct);
        await Task.WhenAll(fetch.Values);
        return BuildArea(lat, lon, km, zoom, place, (_, x, y) => fetch[(x, y)].Result, 512) with { Source = SharpCredit };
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

    static Area BuildArea(double lat, double lon, double km, int zoom, string name, Func<int, int, int, byte[]> tile, int px = 256) => TextMesh.OnSta(() =>
    {
        double dLat = km * 1000 / 2 / PerDegree;
        double dLon = dLat / Math.Max(0.1, Math.Cos(lat * Math.PI / 180));
        var (x0, y0) = TileOf(lat + dLat, lon - dLon, zoom);
        var (x1, y1) = TileOf(lat - dLat, lon + dLon, zoom);
        int tw = x1 - x0 + 1, th = y1 - y0 + 1;
        int pw = tw * px, ph = th * px;
        var mosaic = new double[ph, pw];
        for (var ty = 0; ty < th; ty++)
            for (var tx = 0; tx < tw; tx++)
            {
                var tileHeights = DecodeTile(tile(zoom, x0 + tx, y0 + ty));
                int hh = Math.Min(px, ph - ty * px), ww = Math.Min(px, pw - tx * px);
                for (var r = 0; r < hh; r++)
                    for (var c = 0; c < ww; c++)
                        mosaic[ty * px + r, tx * px + c] = tileHeights[r, c];
            }

        // Sample the area into a square grid (row 0 north, column 0 west), 801 points each way.
        var grid = new double[Samples, Samples];
        for (var r = 0; r < Samples; r++)
        {
            var latAt = lat + dLat - 2 * dLat * r / (Samples - 1);
            var py = WorldY(latAt, zoom, px) - y0 * px;
            for (var c = 0; c < Samples; c++)
            {
                var lonAt = lon - dLon + 2 * dLon * c / (Samples - 1);
                var across = WorldX(lonAt, zoom, px) - x0 * px;
                grid[r, c] = Bilinear(mosaic, across, py);
            }
        }
        return new Area(name, lat, lon, km, grid);
    });

    static double WorldX(double lon, int zoom, int px) => (lon + 180) / 360 * px * (1 << zoom);

    static double WorldY(double lat, int zoom, int px)
    {
        var rad = Math.Clamp(lat, -85.05112878, 85.05112878) * Math.PI / 180;
        return (1 - Math.Log(Math.Tan(rad) + 1 / Math.Cos(rad)) / Math.PI) / 2 * px * (1 << zoom);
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

    internal static float[,] Blur(float[,] a, int radius)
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

}
