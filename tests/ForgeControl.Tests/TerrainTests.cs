using System.IO;
using System.Net.Http;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Job 24: terrain map, hills from real elevation tiles, contours and snow, with no network in the tests.</summary>
public class TerrainTests
{
    static T OnSta<T>(Func<T> f)
    {
        T result = default!;
        Exception? error = null;
        var t = new Thread(() => { try { result = f(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error != null) throw error;
        return result;
    }

    /// <summary>A square area of ground in metres above the sea: row 0 is north, column 0 west.</summary>
    static Terrain.Area Area(double km, int n, Func<double, double, double> elev)
    {
        var e = new double[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                e[r, c] = elev(c / (double)(n - 1), 1 - r / (double)(n - 1));
        return new Terrain.Area("Test land", 51, 0, km, e);
    }

    static Terrain.Area Ramp(double km = 10, int n = 65) => Area(km, n, (u, v) => 100 + 1000 * u);

    static Terrain.Area Hills(double km = 10, int n = 65) =>
        Area(km, n, (u, v) => 500 + 350 * Math.Sin(u * 5.1) * Math.Cos(v * 3.7) + 120 * Math.Sin((u + v) * 9.3));

    static (double X0, double X1, double Y0, double Y1, double Z0, double Z1) Box(Mesh m)
    {
        var v = m.Faces.SelectMany(t => t).ToList();
        return (v.Min(p => p.X), v.Max(p => p.X), v.Min(p => p.Y), v.Max(p => p.Y), v.Min(p => p.Z), v.Max(p => p.Z));
    }

    static byte[] TilePng(Func<int, int, double> elev)
    {
        const int size = 256;
        return OnSta(() =>
        {
            var px = new byte[size * size * 4];
            for (var y = 0; y < size; y++)
                for (var x = 0; x < size; x++)
                {
                    var v = elev(x, y) + 32768;
                    var r = (int)Math.Floor(v / 256);
                    var g = (int)Math.Floor(v - r * 256);
                    var b = (int)Math.Round((v - r * 256 - g) * 256);
                    var i = (y * size + x) * 4;
                    px[i] = (byte)Math.Clamp(b, 0, 255);
                    px[i + 1] = (byte)Math.Clamp(g, 0, 255);
                    px[i + 2] = (byte)Math.Clamp(r, 0, 255);
                    px[i + 3] = 255;
                }
            var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, px, size * 4);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        });
    }

    static string TempDir()
    {
        var dir = Path.Combine(Path.GetTempPath(), "fc-terrain-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(dir);
        return dir;
    }

    // ---- data -----------------------------------------------------------------------------------------

    [Fact]
    public void A_known_terrarium_pixel_decodes_to_its_height()
    {
        Assert.Equal(0, Terrain.HeightOf(128, 0, 0), 6);
        Assert.Equal(-255, Terrain.HeightOf(127, 1, 0), 6);
        Assert.Equal(256, Terrain.HeightOf(129, 0, 0), 6);
        Assert.Equal(-32768, Terrain.HeightOf(0, 0, 0), 6);
        Assert.Equal(-32767.5, Terrain.HeightOf(0, 0, 128), 6);
        Assert.Equal(0.5, Terrain.HeightOf(128, 0, 128), 6);
        Assert.Equal(32767.996, Terrain.HeightOf(255, 255, 255), 3);
        Assert.Equal((511, 340), Terrain.TileOf(51.5074, -0.1278, 10));
    }

    [Fact]
    public void Saved_tiles_give_a_grid_with_their_heights_and_need_no_network()
    {
        var dir = TempDir();
        try
        {
            var bytes = TilePng((x, y) => 500);
            var w = Terrain.TileWindow(51, 0, 10);
            for (var y = w.Y0; y <= w.Y1; y++)
                for (var x = w.X0; x <= w.X1; x++)
                    File.WriteAllBytes(Path.Combine(dir, $"{w.Zoom}_{x}_{y}.png"), bytes);
            var area = Terrain.FromSavedTiles(dir, 51, 0, 10, "Saved");
            Assert.Equal(801, area.Elevations.GetLength(0));
            Assert.All(area.Elevations.Cast<double>(), h => Assert.Equal(500, h, 3));

            // A tile whose height changes across it gives a ground that changes too.
            var varying = TilePng((x, y) => 1000 + x);
            var fromTiles = Terrain.FromTiles(51, 0, 10, w.Zoom, (z, x, y) => varying, "Tiles");
            var all = fromTiles.Elevations.Cast<double>().ToList();
            Assert.InRange(all.Min(), 999.5, 1001);
            Assert.InRange(all.Max(), 1253, 1255.5);
            Assert.True(all.Max() - all.Min() > 20);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public async Task The_map_asks_for_the_tiles_only_when_clicked_and_reports_bad_places_and_no_network()
    {
        var urls = new List<string>();
        var bytes = TilePng((x, y) => 500);
        var area = await Terrain.FetchAsync("51, 0", 10, null, CancellationToken.None, (url, ct) =>
        {
            urls.Add(url);
            return Task.FromResult(bytes);
        });
        Assert.NotEmpty(urls);
        Assert.All(urls, u =>
        {
            Assert.StartsWith("https://s3.amazonaws.com/elevation-tiles-prod/terrarium/", u);
            Assert.DoesNotContain("jeff", u, StringComparison.OrdinalIgnoreCase);
        });
        Assert.All(area.Elevations.Cast<double>(), h => Assert.Equal(500, h, 3));

        Assert.Contains("Type a place", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Terrain.FetchAsync("   ", 10, null, CancellationToken.None, (_, _) => Task.FromResult(bytes)))).Message);
        Assert.Contains("1 to 50 km", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Terrain.FetchAsync("51, 0", 60, null, CancellationToken.None, (_, _) => Task.FromResult(bytes)))).Message);
        Assert.Contains("didn't answer", (await Assert.ThrowsAsync<InvalidOperationException>(() =>
            Terrain.FetchAsync("51, 0", 10, null, CancellationToken.None, (_, _) => throw new HttpRequestException("offline")))).Message);
        var empty = TempDir();
        try
        {
            Assert.Contains("saved tiles have no", Assert.Throws<InvalidOperationException>(() =>
                Terrain.FromSavedTiles(empty, 51, 0, 10)).Message);
        }
        finally { try { Directory.Delete(empty, true); } catch { } }
    }

    // ---- the model ------------------------------------------------------------------------------------

    [Fact]
    public void Contour_lines_are_joined_and_straightened_within_a_tenth_of_a_millimetre()
    {
        // A cone on a 0.5 mm grid: round contour lines, one tiny piece per square.
        const int n = 241;
        var cone = new double[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                cone[r, c] = 1000 - 8 * Math.Sqrt((r - 120.3) * (r - 120.3) + (c - 119.7) * (c - 119.7));
        var pieces = Terrain.Contours(cone, 0, 0, 0.5, 100);
        var lines = Terrain.Lines(pieces, 0.1);
        Assert.True(lines.Count * 4 < pieces.Count, $"{lines.Count} pieces from {pieces.Count}");
        // Every point the grid gave is within 0.1 mm of the straightened line at its level.
        static double Off((double X, double Y) p, (double X, double Y) a, (double X, double Y) b)
        {
            double dx = b.X - a.X, dy = b.Y - a.Y, l2 = dx * dx + dy * dy;
            var t = l2 < 1e-12 ? 0 : Math.Clamp(((p.X - a.X) * dx + (p.Y - a.Y) * dy) / l2, 0, 1);
            double x = a.X + t * dx - p.X, y = a.Y + t * dy - p.Y;
            return Math.Sqrt(x * x + y * y);
        }
        foreach (var p in pieces)
            Assert.True(lines.Where(l => l.Level == p.Level).Min(l => Off(p.A, l.A, l.B)) <= 0.1 + 1e-9);
        // The same levels, and no gaps: every end point inside the map is used twice (a line only ends at the edge).
        Assert.Equal(pieces.Select(p => p.Level).Distinct().Order(), lines.Select(l => l.Level).Distinct().Order());
        static bool Inside((double X, double Y) p) => p.X > 1e-6 && p.Y > 1e-6 && p.X < 120 - 1e-6 && p.Y < 120 - 1e-6;
        foreach (var level in lines.GroupBy(l => l.Level))
            Assert.All(level.SelectMany(l => new[] { l.A, l.B }).Where(Inside).GroupBy(p => (Math.Round(p.X, 4), Math.Round(p.Y, 4))),
                       g => Assert.Equal(0, g.Count() % 2));
    }

    [Fact]
    public async Task The_smallest_map_asks_for_no_tile_there_isnt()
    {
        var asked = new List<string>();
        await Assert.ThrowsAnyAsync<Exception>(() => Terrain.FetchAtAsync(41.7, -86.23, 0.3, "Here", null, CancellationToken.None,
            (url, _) => { lock (asked) asked.Add(url); throw new InvalidOperationException("no"); }));
        Assert.NotEmpty(asked);
        Assert.All(asked, url => Assert.Contains("/terrarium/15/", url));
    }
}
