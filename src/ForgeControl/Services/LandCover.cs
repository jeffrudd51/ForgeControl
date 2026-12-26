using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;

namespace ForgeControl.Services;

/// <summary>
/// What covers the ground, seen by satellite: ESA WorldCover 2021, one class for every 10 metres of land. Its files are
/// 3 degrees across and far too big to fetch whole, so only the squares of them that are needed are read.
/// </summary>
public static class LandCover
{
    public const string Credit = "Land cover: © ESA WorldCover 2021, contains modified Copernicus Sentinel data";
    public const byte Trees = 10, Shrubs = 20, Grass = 30, Crops = 40, Built = 50, Bare = 60, Snow = 70, Water = 80, Wetland = 90, Mangroves = 95, Moss = 100;
    const int Across = 36000, Degrees = 3;

    static readonly HttpClient Http = MakeHttp();
    static HttpClient MakeHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ForgeControl");
        return http;
    }

    /// <summary>The name of the file with a place in it: its south-west corner, on whole 3 degrees.</summary>
    internal static string FileOf(int south, int west) =>
        $"ESA_WorldCover_10m_2021_v200_{(south < 0 ? 'S' : 'N')}{Math.Abs(south):00}{(west < 0 ? 'W' : 'E')}{Math.Abs(west):000}_Map.tif";

    /// <summary>
    /// The classes over a square of ground, <paramref name="n"/> points each way, row 0 north and column 0 west, the first
    /// and last on its edges. Open sea has no file, and is water.
    /// </summary>
    public static async Task<byte[,]> FetchAsync(double lat, double lon, double dLat, double dLon, int n, CancellationToken ct,
                                                 Func<string, long, long, Task<byte[]?>>? range = null)
    {
        range ??= (file, from, length) => RangeAsync(file, from, length, ct);
        // No finer than the points asked for: the file has smaller copies of itself, each half the one before.
        var level = 0;
        while (level < 6 && Degrees / (double)Across * (2 << level) <= 2 * dLat / (n - 1)) level++;
        var files = new Dictionary<(int S, int W), Task<Tiff?>>();
        var squares = new Dictionary<(int S, int W, int Square), Task<byte[]>>();
        var where = new (int S, int W, int Square, int At)[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                double la = Math.Clamp(lat + dLat - 2 * dLat * r / (n - 1), -89.99, 89.99), lo = lon - dLon + 2 * dLon * c / (n - 1);
                lo = (lo + 540) % 360 - 180;
                int s = (int)Math.Floor(la / Degrees) * Degrees, w = (int)Math.Floor(lo / Degrees) * Degrees;
                if (!files.TryGetValue((s, w), out var file)) files[(s, w)] = file = Tiff.OpenAsync(FileOf(s, w), level, range);
                if (await file is not { } t) { where[r, c] = (s, w, -1, 0); continue; }
                int x = Math.Clamp((int)((lo - w) / Degrees * t.Width), 0, t.Width - 1), y = Math.Clamp((int)((s + Degrees - la) / Degrees * t.Width), 0, t.Width - 1);
                var square = y / t.Tile * t.PerRow + x / t.Tile;
                where[r, c] = (s, w, square, y % t.Tile * t.Tile + x % t.Tile);
                squares.TryAdd((s, w, square), null!);
            }
        foreach (var k in squares.Keys.ToList()) squares[k] = (await files[(k.S, k.W)])!.SquareAsync(k.Square);
        await Task.WhenAll(squares.Values);
        var map = new byte[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                map[r, c] = where[r, c] is { Square: >= 0 } p ? squares[(p.S, p.W, p.Square)].Result[p.At] : Water;
        return map;
    }

    static async Task<byte[]?> RangeAsync(string file, long from, long length, CancellationToken ct)
    {
        using var ask = new HttpRequestMessage(HttpMethod.Get, "https://esa-worldcover.s3.eu-central-1.amazonaws.com/v200/2021/map/" + file);
        ask.Headers.Range = new RangeHeaderValue(from, from + length - 1);
        using var answer = await Http.SendAsync(ask, ct);
        if (answer.StatusCode == HttpStatusCode.NotFound) return null;
        if (answer.StatusCode != HttpStatusCode.PartialContent) throw new InvalidOperationException($"The land cover server refused the request ({(int)answer.StatusCode}).");
        return await answer.Content.ReadAsByteArrayAsync(ct);
    }

    /// <summary>One size of the picture in a file: square pieces, each packed with zlib, one byte a point.</summary>
    sealed class Tiff
    {
        string _file = "";
        Func<string, long, long, Task<byte[]?>> _range = null!;
        uint[] _offsets = [], _lengths = [];
        public int Width, Tile;
        public int PerRow => (Width + Tile - 1) / Tile;

        /// <summary>The copy at a level (0 the full size), or the smallest there is; null when there's no such file.</summary>
        public static async Task<Tiff?> OpenAsync(string file, int level, Func<string, long, long, Task<byte[]?>> range)
        {
            if (await range(file, 0, 65536) is not { } b) return null;
            if (b.Length < 16 || b[0] != 'I' || b[1] != 'I' || b[2] != 42) throw new InvalidDataException("The land cover map can't be read.");
            Tiff? found = null;
            var at = BitConverter.ToUInt32(b, 4);
            for (var k = 0; k <= level && at != 0 && at + 2 < b.Length; k++)
            {
                int count = BitConverter.ToUInt16(b, (int)at);
                var tags = new Dictionary<int, (int Kind, int Count, int Where)>();
                for (var i = 0; i < count; i++)
                {
                    var p = (int)at + 2 + i * 12;
                    tags[BitConverter.ToUInt16(b, p)] = (BitConverter.ToUInt16(b, p + 2), BitConverter.ToInt32(b, p + 4), p + 8);
                }
                uint One(int tag) => tags.TryGetValue(tag, out var t) ? t.Kind == 3 ? BitConverter.ToUInt16(b, t.Where) : BitConverter.ToUInt32(b, t.Where) : 0;
                uint[] Many(int tag)
                {
                    var t = tags[tag];
                    var from = t.Count == 1 ? t.Where : BitConverter.ToInt32(b, t.Where);
                    return Enumerable.Range(0, t.Count).Select(i => BitConverter.ToUInt32(b, from + i * 4)).ToArray();
                }
                if (One(259) != 8 || One(258) != 8 || One(317) > 1 || One(322) != One(323)) throw new InvalidDataException("The land cover map can't be read.");
                found = new() { _file = file, _range = range, Width = (int)One(256), Tile = (int)One(322), _offsets = Many(324), _lengths = Many(325) };
                at = BitConverter.ToUInt32(b, (int)at + 2 + count * 12);
            }
            return found;
        }

        public async Task<byte[]> SquareAsync(int i)
        {
            var all = new byte[Tile * Tile];
            if (_lengths[i] == 0) return all;   // nothing there
            var packed = await _range(_file, _offsets[i], _lengths[i]) ?? throw new InvalidDataException("The land cover map can't be read.");
            using var z = new ZLibStream(new MemoryStream(packed), CompressionMode.Decompress);
            z.ReadExactly(all);
            return all;
        }
    }
}
