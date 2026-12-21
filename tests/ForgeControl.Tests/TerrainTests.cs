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
            Assert.Equal(385, area.Elevations.GetLength(0));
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
    public void A_ten_km_area_at_150_mm_is_in_scale()
    {
        var area = Ramp();
        var parts = Terrain.Make(area, new Terrain.Spec(150, 10, 1, false, "", "Segoe UI"));
        var m = Assert.Single(parts).Mesh;
        NewMakersTests.Closed(m);
        var b = Box(m);
        Assert.Equal(150, b.X1 - b.X0, 2);
        Assert.Equal(150, b.Y1 - b.Y0, 2);
        Assert.Equal(0, b.Z0, 4);
        // 1000 m across 10 km at 150 mm is 15 mm high, on the 3 mm base.
        Assert.Equal(18, b.Z1, 2);
        // The high ground is at the east (x = +75).
        Assert.All(m.Faces.SelectMany(t => t).Where(v => v.Z > 17.98), v => Assert.InRange(v.X, 74.9, 75.1));

        // Twice the height scale doubles the hills only: 3 + 30 mm.
        var tall = Box(Terrain.Make(area, new Terrain.Spec(150, 10, 2, false, "", "Segoe UI"))[0].Mesh);
        Assert.Equal(33, tall.Z1, 2);

        // Showing 5 km of the 10 km area takes the middle: 350 to 850 m across 5 km at 150 mm is still 15 mm of hill.
        var part = Box(Terrain.Make(area, new Terrain.Spec(150, 5, 1, false, "", "Segoe UI"))[0].Mesh);
        Assert.Equal(18, part.Z1, 2);
    }

    [Fact]
    public void Square_round_contours_and_snow_are_closed_solids()
    {
        var area = Hills();
        var all = area.Elevations.Cast<double>().ToList();
        double snow = (all.Min() + all.Max()) / 2;
        var specs = new (string Name, Terrain.Spec Spec, int Parts)[]
        {
            ("square", new(120, 10, 1.5, false, "", "Segoe UI"), 1),
            ("round", new(120, 10, 1.5, true, "", "Segoe UI"), 1),
            ("contours square in color 1", new(120, 10, 1.5, false, "", "Segoe UI", ContourEvery: 200), 1),
            ("contours square in color 2", new(120, 10, 1.5, false, "", "Segoe UI", Terrain.SecondColor.Contours, ContourEvery: 200), 2),
            ("contours round in color 2", new(120, 10, 1.5, true, "", "Segoe UI", Terrain.SecondColor.Contours, ContourEvery: 200), 2),
            ("snow square", new(120, 10, 1.5, false, "", "Segoe UI", Terrain.SecondColor.Snow, SnowAbove: snow), 2),
            ("snow round", new(120, 10, 1.5, true, "", "Segoe UI", Terrain.SecondColor.Snow, SnowAbove: snow), 2),
            ("name strip", new(120, 10, 1.5, false, "HILL", "Segoe UI"), 1),
        };
        foreach (var (name, spec, count) in specs)
        {
            var parts = Terrain.Make(area, spec);
            Assert.True(count == parts.Count, $"{name}: {parts.Count} parts");
            Assert.All(parts, p => Assert.Equal("terrain", p.Group));
            Assert.All(parts, p => NewMakersTests.Closed(p.Mesh));
            var b = Box(parts[0].Mesh);
            if (spec.Round)
            {
                var r = spec.Size / 2;
                Assert.All(parts[0].Mesh.Faces.SelectMany(t => t), v => Assert.True(Math.Sqrt(v.X * v.X + v.Y * v.Y) <= r + 0.01, $"{name}: outside the circle"));
                Assert.Contains(parts[0].Mesh.Faces.SelectMany(t => t), v => Math.Sqrt(v.X * v.X + v.Y * v.Y) > r - 0.5);
            }
            else
            {
                Assert.Equal(spec.Size, b.X1 - b.X0, 2);
                if (spec.Words.Length > 0) Assert.True(b.Y0 < -spec.Size / 2 - 3, "the name strip is in front");
                else Assert.Equal(spec.Size, b.Y1 - b.Y0, 2);
            }
            if (parts.Count == 2)
            {
                Assert.Equal(2, parts[1].Filament);
                Assert.Equal(1, parts[0].Filament);
            }
        }
    }

    [Fact]
    public void Contour_lines_go_at_every_level_asked_and_rise_04_mm()
    {
        const int n = 21;
        var ramp = new double[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                ramp[r, c] = 1000.0 * c / (n - 1);
        var lines = Terrain.Contours(ramp, 0, 0, 1, 200);
        Assert.NotEmpty(lines);
        Assert.All(lines, s => Assert.Equal(0, s.Level % 200, 6));
        Assert.All(lines, s => Assert.Equal(s.A.X, s.B.X, 6));   // the ramp only changes east-west, so its lines run north-south
        var levels = lines.Select(s => s.Level).Distinct().Order().ToList();
        Assert.Contains(200, levels);
        Assert.Contains(400, levels);
        Assert.Contains(600, levels);
        Assert.Contains(800, levels);
        Assert.Empty(Terrain.Contours(ramp, 0, 0, 1, 0));

        // In the model, the contour at 1000 m sits 0.4 mm proud of the ground at that height (not at the peak's 18 mm).
        var area = Ramp();
        var parts = Terrain.Make(area, new Terrain.Spec(150, 10, 1, false, "", "Segoe UI", Terrain.SecondColor.Contours, ContourEvery: 200));
        Assert.Equal(2, parts.Count);
        var contours = Box(parts[1].Mesh);
        Assert.Equal(16.9, contours.Z1, 1);   // 3 + 900 m * 0.015 mm/m + 0.4 mm
        var plain = Box(Terrain.Make(area, new Terrain.Spec(150, 10, 1, false, "", "Segoe UI"))[0].Mesh);
        Assert.Equal(18, plain.Z1, 2);
    }

    [Fact]
    public void A_twenty_km_mountain_is_under_250000_triangles_and_within_005_mm_of_the_full_grid()
    {
        // A Mount Rainier-sized area (20 km across, 240 mm wide, 2x height): a big volcano, ridges and fine detail.
        // It is all above sea level, so the water cut doesn't enter the comparison.
        static double Elev(double u, double v)
        {
            double x = u - 0.5, y = v - 0.5;
            double r = Math.Sqrt(x * x + y * y);
            double mountain = 3600 * Math.Exp(-(r * r) / 0.045) * (0.75 + 0.25 * Math.Cos(5 * Math.Atan2(y, x)));
            double ridge = 450 * Math.Sin(7 * u + 3 * Math.Sin(4 * v)) * Math.Cos(5 * v) + 220 * Math.Sin(17 * u * v + 2);
            double hills = 140 * Math.Sin(31 * u + 7 * v) * Math.Cos(29 * v - 3 * u) + 70 * Math.Sin(67 * u + 43 * v);
            return 1000 + Math.Max(0, mountain) + ridge + hills;   // always above sea level
        }
        var area = Area(20, 385, (u, v) => Elev(u, v));
        var spec = new Terrain.Spec(240, 20, 2, false, "", "Segoe UI");
        var mesh = Assert.Single(Terrain.Make(area, spec)).Mesh;
        NewMakersTests.Closed(mesh);
        Assert.True(mesh.Triangles < 250_000, $"{mesh.Triangles} triangles");

        // The full regular grid, as Make turns it into millimetres (no snow, no water in this area).
        var raw = Terrain.SampleGrid(area, spec, out var gx0, out var gy0, out var cell, out var n);
        double minElev = raw.Cast<double>().Min();
        var vertical = spec.Size / (spec.Km * 1000) * spec.HeightScale;
        var top = new double[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
                top[r, c] = spec.Base + (raw[r, c] - minElev) * vertical;
        double Full(double x, double y)
        {
            var gx = Math.Clamp((x - gx0) / cell, 0, n - 1);
            var gy = Math.Clamp((y - gy0) / cell, 0, n - 1);
            int c = Math.Min((int)Math.Floor(gx), n - 2), r = Math.Min((int)Math.Floor(gy), n - 2);
            double tx = gx - c, ty = gy - r;
            double z00 = top[r, c], z10 = top[r, c + 1], z11 = top[r + 1, c + 1], z01 = top[r + 1, c];
            return tx >= ty ? z00 + tx * (z10 - z00) + ty * (z11 - z10) : z00 + ty * (z01 - z00) + tx * (z11 - z01);
        }

        // The top surface only (every corner above the plate): bucket its triangles and read the height at a point.
        var tris = mesh.Faces.Where(t => t[0].Z > 1 && t[1].Z > 1 && t[2].Z > 1).ToList();
        const int B = 32;
        double span = spec.Size, ex0 = -span / 2, ey0 = -span / 2;
        var buckets = new List<(float X, float Y, float Z)[]>[B, B];
        for (var i = 0; i < B; i++) for (var j = 0; j < B; j++) buckets[i, j] = new();
        foreach (var t in tris)
        {
            int bx0 = Math.Clamp((int)((t.Min(p => p.X) - ex0) / span * B), 0, B - 1);
            int bx1 = Math.Clamp((int)((t.Max(p => p.X) - ex0) / span * B), 0, B - 1);
            int by0 = Math.Clamp((int)((t.Min(p => p.Y) - ey0) / span * B), 0, B - 1);
            int by1 = Math.Clamp((int)((t.Max(p => p.Y) - ey0) / span * B), 0, B - 1);
            for (var i = bx0; i <= bx1; i++) for (var j = by0; j <= by1; j++) buckets[i, j].Add(t);
        }
        double HeightAt(double x, double y)
        {
            int bx = Math.Clamp((int)((x - ex0) / span * B), 0, B - 1);
            int by = Math.Clamp((int)((y - ey0) / span * B), 0, B - 1);
            foreach (var t in buckets[bx, by])
            {
                double x0 = t[0].X, y0 = t[0].Y, x1 = t[1].X, y1 = t[1].Y, x2 = t[2].X, y2 = t[2].Y;
                double den = (y1 - y2) * (x0 - x2) + (x2 - x1) * (y0 - y2);
                if (Math.Abs(den) < 1e-12) continue;
                double a = ((y1 - y2) * (x - x2) + (x2 - x1) * (y - y2)) / den;
                double b = ((y2 - y0) * (x - x2) + (x0 - x2) * (y - y2)) / den;
                double d = 1 - a - b;
                if (a >= -1e-7 && b >= -1e-7 && d >= -1e-7) return a * t[0].Z + b * t[1].Z + d * t[2].Z;
            }
            throw new Xunit.Sdk.XunitException($"no top face at {x:0.###}, {y:0.###}");
        }

        double worst = 0, wx = 0, wy = 0;
        void Check(double x, double y, double off)
        {
            var d = Math.Abs(HeightAt(x, y) - off);
            if (d > worst) { worst = d; wx = x; wy = y; }
        }
        var random = new Random(11);
        for (var i = 0; i < 4000; i++)
        {
            var x = -span / 2 + random.NextDouble() * span;
            var y = -span / 2 + random.NextDouble() * span;
            Check(x, y, Full(x, y));
        }
        // Grid points and cell centres too.
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                var x = gx0 + c * cell;
                var y = gy0 + r * cell;
                Check(x, y, top[r, c]);
                if (r + 1 < n && c + 1 < n) Check(x + cell / 2, y + cell / 2, (top[r, c] + top[r + 1, c + 1]) / 2);
            }
        Assert.True(worst <= 0.05, $"worst error {worst:0.###} mm at {wx:R}, {wy:R}: mesh {HeightAt(wx, wy):R}, full {Full(wx, wy):R}; {mesh.Triangles} triangles");
    }

    [Fact]
    public void A_terrain_map_needs_a_place_it_has()
    {
        var area = Hills();
        Assert.Throws<InvalidOperationException>(() => Terrain.Make(area, new Terrain.Spec(120, 20, 1, false, "", "Segoe UI")));
        Assert.Throws<InvalidOperationException>(() => Terrain.Make(area, new Terrain.Spec(50, 10, 1, false, "", "Segoe UI")));
        Assert.Throws<InvalidOperationException>(() => Terrain.Make(area, new Terrain.Spec(120, 10, 9, false, "", "Segoe UI")));
        Assert.Throws<InvalidOperationException>(() => Terrain.Make(area, new Terrain.Spec(120, 10, 1, false, "", "Segoe UI", Terrain.SecondColor.Contours, ContourEvery: 0)));
        Assert.Throws<InvalidOperationException>(() => Terrain.Make(area, new Terrain.Spec(120, 10, 1, false, "", "Segoe UI", Terrain.SecondColor.Snow)));
        Assert.Throws<InvalidOperationException>(() => Terrain.Make(area, new Terrain.Spec(120, 10, 1, false, new string('W', 80), "Segoe UI")));
    }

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
}
