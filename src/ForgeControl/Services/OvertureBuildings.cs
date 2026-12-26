using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Windows;

namespace ForgeControl.Services;

/// <summary>
/// Buildings from Overture Maps: OpenStreetMap's, and the many it hasn't got, traced from the air by Microsoft, Google
/// and Esri, most with a height. They are read from the release's map tiles (one big PMTiles file, asked for in pieces).
/// </summary>
public static class OvertureBuildings
{
    public const string Credit = "Overture Maps Foundation";
    const string Catalog = "https://stac.overturemaps.org/catalog.json";
    static readonly HttpClient Http = MakeHttp();
    static string? _release;

    /// <summary>A building in metres from the middle (X east, Y north). Height 0: not known.</summary>
    public sealed record Found(List<List<Point>> Rings, double Height);

    static HttpClient MakeHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("ForgeControl");
        return http;
    }

    /// <summary>The buildings round a place, <paramref name="meters"/> across.</summary>
    public static async Task<List<Found>> FetchAsync(double lat, double lon, double meters, CancellationToken ct)
    {
        if (_release == null)
        {
            using var doc = JsonDocument.Parse(await Http.GetStringAsync(Catalog, ct));
            _release = doc.RootElement.GetProperty("latest").GetString();
        }
        var url = $"https://tiles.overturemaps.org/{_release}/buildings.pmtiles";
        async Task<byte[]> Range(long from, long length)
        {
            using var ask = new HttpRequestMessage(HttpMethod.Get, url);
            ask.Headers.Range = new RangeHeaderValue(from, from + length - 1);
            using var answer = await Http.SendAsync(ask, ct);
            // Anything but a piece would be the whole file, hundreds of gigabytes.
            if (answer.StatusCode != HttpStatusCode.PartialContent) throw new InvalidOperationException($"Overture Maps refused the request ({(int)answer.StatusCode}).");
            return await answer.Content.ReadAsByteArrayAsync(ct);
        }
        var file = await PmTiles.OpenAsync(Range);
        double dLat = meters / 2 / PerDegree, dLon = dLat / Math.Cos(lat * Math.PI / 180);
        var (x0, y0) = Terrain.TileOf(lat + dLat, lon - dLon, file.MaxZoom);
        var (x1, y1) = Terrain.TileOf(lat - dLat, lon + dLon, file.MaxZoom);
        var all = new List<Found>();
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
                if (await file.TileAsync(file.MaxZoom, x, y) is { } tile)
                    all.AddRange(Read(tile, file.MaxZoom, x, y, lat, lon));
        return all;
    }

    const double PerDegree = 111_195;

    // ---- one tile (a Mapbox vector tile) ------------------------------------------------------------

    /// <summary>The buildings of one tile, cut off at its edges so a building on two tiles is not there twice.</summary>
    internal static List<Found> Read(byte[] tile, int zoom, int tx, int ty, double lat, double lon)
    {
        var found = new List<Found>();
        double n = 1L << zoom, east = PerDegree * Math.Cos(lat * Math.PI / 180);
        foreach (var layer in Fields(tile).Where(f => f.Number == 3))
        {
            var parts = Fields(layer.Bytes).ToList();
            if (Encoding.UTF8.GetString(parts.First(p => p.Number == 1).Bytes.Span) != "building") continue;
            var keys = parts.Where(p => p.Number == 3).Select(p => Encoding.UTF8.GetString(p.Bytes.Span)).ToList();
            var values = parts.Where(p => p.Number == 4).Select(p => Fields(p.Bytes).Select(Number).FirstOrDefault()).ToList();
            var extent = parts.Where(p => p.Number == 5).Select(p => (double)p.Value).DefaultIfEmpty(4096).First();
            Point At((double X, double Y) p)
            {
                var la = Math.Atan(Math.Sinh(Math.PI * (1 - 2 * (ty + p.Y / extent) / n))) * 180 / Math.PI;
                var lo = (tx + p.X / extent) / n * 360 - 180;
                return new Point((lo - lon) * east, (la - lat) * PerDegree);
            }
            foreach (var feature in parts.Where(p => p.Number == 2))
            {
                double height = 0, floors = 0;
                var under = false;
                var rings = new List<List<(double X, double Y)>>();
                foreach (var f in Fields(feature.Bytes))
                    if (f.Number == 2)
                    {
                        var tags = Packed(f.Bytes);
                        for (var i = 0; i + 1 < tags.Count; i += 2)
                            if (keys[(int)tags[i]] is var key && values[(int)tags[i + 1]] is var v)
                                (height, floors, under) = key switch { "height" => (v, floors, under), "num_floors" => (height, v, under), "is_underground" => (height, floors, v != 0), _ => (height, floors, under) };
                    }
                    else if (f.Number == 4) rings = Rings(Packed(f.Bytes));
                if (under) continue;
                var cut = rings.Select(r => Clip(r, extent)).Where(r => r.Count >= 3).Select(r => r.Append(r[0]).Select(At).ToList()).ToList();
                if (cut.Count > 0) found.Add(new(cut, height > 0 ? height : floors > 0 ? floors * 3 + 1 : 0));
            }
        }
        return found;
    }

    /// <summary>A shape's outlines from the tile's move, line and close commands.</summary>
    static List<List<(double X, double Y)>> Rings(List<ulong> cmds)
    {
        var rings = new List<List<(double X, double Y)>>();
        long x = 0, y = 0;
        static long Zig(ulong v) => (long)(v >> 1) ^ -(long)(v & 1);
        for (var i = 0; i < cmds.Count;)
        {
            var (what, count) = ((int)(cmds[i] & 7), (int)(cmds[i] >> 3));
            i++;
            if (what == 7) continue;
            for (var k = 0; k < count && i + 1 < cmds.Count; k++, i += 2)
            {
                x += Zig(cmds[i]);
                y += Zig(cmds[i + 1]);
                if (what == 1) rings.Add(new());
                if (rings.Count > 0) rings[^1].Add((x, y));
            }
        }
        return rings;
    }

    /// <summary>The part of an outline inside the tile (Sutherland–Hodgman).</summary>
    static List<(double X, double Y)> Clip(List<(double X, double Y)> ring, double size)
    {
        for (var side = 0; side < 4 && ring.Count > 0; side++)
        {
            double In((double X, double Y) p) => side switch { 0 => p.X, 1 => size - p.X, 2 => p.Y, _ => size - p.Y };
            var next = new List<(double X, double Y)>();
            for (var i = 0; i < ring.Count; i++)
            {
                var (a, b) = (ring[i], ring[(i + 1) % ring.Count]);
                double da = In(a), db = In(b);
                if (da >= 0) next.Add(a);
                if (da >= 0 != db >= 0) next.Add((a.X + (b.X - a.X) * da / (da - db), a.Y + (b.Y - a.Y) * da / (da - db)));
            }
            ring = next;
        }
        return ring;
    }

    // ---- protocol buffers, as much as a tile needs --------------------------------------------------

    readonly record struct Field(int Number, int Kind, ulong Value, ReadOnlyMemory<byte> Bytes);

    static double Number(Field f) => (f.Number, f.Kind) switch
    {
        (2, 5) => BitConverter.UInt32BitsToSingle((uint)f.Value),
        (3, 1) => BitConverter.UInt64BitsToDouble(f.Value),
        (6, 0) => (long)(f.Value >> 1) ^ -(long)(f.Value & 1),
        (_, 0) => f.Value,
        _ => 0,
    };

    static ulong Varint(ReadOnlySpan<byte> b, ref int p)
    {
        ulong v = 0;
        for (var shift = 0; shift < 64; shift += 7)
        {
            if (p >= b.Length) throw new InvalidDataException("The map tile is cut short.");
            var c = b[p++];
            v |= (ulong)(c & 127) << shift;
            if (c < 128) return v;
        }
        throw new InvalidDataException("The map tile can't be read.");
    }

    static List<ulong> Packed(ReadOnlyMemory<byte> bytes)
    {
        var (list, p) = (new List<ulong>(), 0);
        while (p < bytes.Length) list.Add(Varint(bytes.Span, ref p));
        return list;
    }

    static List<Field> Fields(ReadOnlyMemory<byte> bytes)
    {
        var (list, p) = (new List<Field>(), 0);
        var b = bytes.Span;
        while (p < b.Length)
        {
            var key = Varint(b, ref p);
            var (number, kind) = ((int)(key >> 3), (int)(key & 7));
            var size = kind switch { 0 => 0, 1 => 8, 2 => (int)Varint(b, ref p), 5 => 4, _ => throw new InvalidDataException("The map tile can't be read.") };
            if (size < 0 || p + size > b.Length) throw new InvalidDataException("The map tile is cut short.");
            list.Add(kind switch
            {
                0 => new(number, 0, Varint(b, ref p), default),
                1 => new(number, 1, BitConverter.ToUInt64(b[p..]), default),
                5 => new(number, 5, BitConverter.ToUInt32(b[p..]), default),
                _ => new(number, 2, 0, bytes.Slice(p, size)),
            });
            p += size;
        }
        return list;
    }

    // ---- the file the tiles are in ------------------------------------------------------------------

    /// <summary>A PMTiles file (version 3): a directory of tiles, then the tiles, read in pieces.</summary>
    internal sealed class PmTiles
    {
        readonly record struct Entry(ulong Id, ulong Run, ulong Length, ulong Offset);
        Func<long, long, Task<byte[]>> _range = null!;
        List<Entry> _root = null!;
        ulong _leaves, _data;
        public int MaxZoom { get; private set; }

        public static async Task<PmTiles> OpenAsync(Func<long, long, Task<byte[]>> range)
        {
            var head = await range(0, 16384);
            if (head.Length < 127 || Encoding.ASCII.GetString(head, 0, 7) != "PMTiles" || head[7] != 3) throw new InvalidDataException("Overture Maps' tiles have changed.");
            ulong At(int i) => BitConverter.ToUInt64(head, i);
            // Directories and tiles are gzip (2); nothing else is used.
            if (head[97] != 2 || head[98] != 2) throw new InvalidDataException("Overture Maps' tiles have changed.");
            return new() { _range = range, _leaves = At(40), _data = At(56), MaxZoom = head[101], _root = Directory(head.AsSpan((int)At(8), (int)At(16)).ToArray()) };
        }

        public async Task<byte[]?> TileAsync(int zoom, int x, int y)
        {
            var id = TileId(zoom, x, y);
            var dir = _root;
            for (var depth = 0; depth < 4; depth++)
            {
                var i = dir.FindLastIndex(e => e.Id <= id);
                if (i < 0) return null;
                var e = dir[i];
                if (e.Run > 0) return id < e.Id + e.Run ? Unzip(await _range((long)(_data + e.Offset), (long)e.Length)) : null;
                dir = Directory(await _range((long)(_leaves + e.Offset), (long)e.Length));
            }
            return null;
        }

        static byte[] Unzip(byte[] b)
        {
            using var z = new GZipStream(new MemoryStream(b), CompressionMode.Decompress);
            using var o = new MemoryStream();
            z.CopyTo(o);
            return o.ToArray();
        }

        static List<Entry> Directory(byte[] zipped)
        {
            var (b, p) = (Unzip(zipped), 0);
            var n = (int)Varint(b, ref p);
            var (id, run, len) = (new ulong[n], new ulong[n], new ulong[n]);
            for (var i = 0; i < n; i++) id[i] = Varint(b, ref p) + (i > 0 ? id[i - 1] : 0);
            for (var i = 0; i < n; i++) run[i] = Varint(b, ref p);
            for (var i = 0; i < n; i++) len[i] = Varint(b, ref p);
            var list = new List<Entry>(n);
            for (var i = 0; i < n; i++)
            {
                var o = Varint(b, ref p);
                list.Add(new(id[i], run[i], len[i], o == 0 && i > 0 ? list[^1].Offset + list[^1].Length : o - 1));
            }
            return list;
        }

        /// <summary>A tile's number: its place on a Hilbert curve, after all the smaller zooms.</summary>
        internal static ulong TileId(int zoom, int x, int y)
        {
            ulong before = 0;
            for (var z = 0; z < zoom; z++) before += 1UL << (2 * z);
            ulong d = 0;
            for (long s = (1L << zoom) / 2; s > 0; s /= 2)
            {
                int rx = (x & s) > 0 ? 1 : 0, ry = (y & s) > 0 ? 1 : 0;
                d += (ulong)(s * s * ((3 * rx) ^ ry));
                if (ry != 0) continue;
                if (rx == 1) (x, y) = ((int)(s - 1 - (x & (s - 1))), (int)(s - 1 - (y & (s - 1))));
                (x, y) = (y, x);
            }
            return before + d;
        }
    }
}
