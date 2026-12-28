using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// A photo as dots on tiles that lock together on a wall. The tiles print face down: the dots are in the first layers,
/// set into the tile's own color, so the front is flat and the other filaments are only used for those layers. Dovetails
/// on two sides of a tile slide into its neighbors'. Sizes in mm.
/// </summary>
public static class PhotoWall
{
    /// <param name="Tile">A tile's side.</param>
    /// <param name="Dot">From the middle of one dot to the next.</param>
    /// <param name="Colors">The tile's own color, then the dots' colors (1 to 3 of them).</param>
    public sealed record Spec(double Tile, int Across, int Down, double Dot, IReadOnlyList<Color> Colors, double Thick = 2.4, int Turn = 0);

    /// <summary>The dots, row 0 at the top. Ink: which dot color (1 and up), 0 for none. R: the dot's radius.</summary>
    public sealed record Dots(int Cols, int Rows, double Pitch, int[,] Ink, double[,] R);

    /// <summary>How deep the dots go: two layers of 0.2 mm.</summary>
    public const double Deep = 0.4;
    /// <summary>The room round a dovetail, and between two tiles.</summary>
    public const double Play = 0.15;
    const double Reach = 6, Least = 0.35;

    public static void Validate(Spec s)
    {
        if (s.Colors.Count is < 2 or > 4) throw new InvalidOperationException("Pick 2 to 4 colors.");
        if (s.Tile is < 60 or > 240) throw new InvalidOperationException("A tile is 60 to 240 mm.");
        if (s.Across is < 1 or > 8 || s.Down is < 1 or > 8) throw new InvalidOperationException("Up to 8 tiles each way.");
        if (s.Dot is < 2 or > 12) throw new InvalidOperationException("The dots are 2 to 12 mm apart.");
    }

    static double Lin(double v) => Math.Pow(v / 255, 2.2);
    static double[] Lin(Color c) => [Lin(c.R), Lin(c.G), Lin(c.B)];

    /// <summary>
    /// Which dot goes where, and how big. Each spot takes the filament that comes nearest the photo there, as big as it
    /// must be to mix with the tile's color to the right shade; what it misses by goes to the spots after it.
    /// </summary>
    internal static Dots Work(Lithophane.Picture pic, Spec s)
    {
        Validate(s);
        double w = s.Tile * s.Across, h = s.Tile * s.Down;
        int cols = Math.Max(4, (int)Math.Round(w / s.Dot)), rows = Math.Max(4, (int)Math.Round(h / s.Dot));
        var want = Cells(pic, cols, rows, w / h);
        var paper = Lin(s.Colors[0]);
        var inks = s.Colors.Skip(1).Select(Lin).ToArray();
        // The darkest and lightest the filaments can do: the photo's range is fitted between them.
        double L(double[] c) => 0.2126 * c[0] + 0.7152 * c[1] + 0.0722 * c[2];
        double lo = Math.Min(L(paper), inks.Min(L)), hi = Math.Max(L(paper), inks.Max(L));
        var all = want.Cast<double[]>().Select(L).Order().ToList();
        double from = all[(int)(all.Count * 0.01)], to = all[(int)(all.Count * 0.99)];
        if (to - from < 0.02) (from, to) = (0, 1);
        var ink = new int[rows, cols];
        var radius = new double[rows, cols];
        var miss = new double[rows + 1, cols + 2, 3];
        for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
            {
                var at = want[r, c];
                double l = Math.Max(1e-4, L(at)), l2 = lo + (hi - lo) * Math.Clamp((l - from) / (to - from), 0, 1);
                var aim = new double[3];
                // With one dot color there is only light and dark to match.
                for (var k = 0; k < 3; k++) aim[k] = (inks.Length == 1 ? paper[k] + (inks[0][k] - paper[k]) * Share(l2, L(paper), L(inks[0])) : at[k] * l2 / l) + miss[r, c + 1, k];
                double best = double.MaxValue, share = 0;
                var pick = 0;
                for (var i = 0; i < inks.Length; i++)
                {
                    double up = 0, down = 0;
                    for (var k = 0; k < 3; k++) { var d = inks[i][k] - paper[k]; up += (aim[k] - paper[k]) * d; down += d * d; }
                    var f = down < 1e-9 ? 0 : Math.Clamp(up / down, 0, 1);
                    double off = 0;
                    for (var k = 0; k < 3; k++) { var d = paper[k] + (inks[i][k] - paper[k]) * f - aim[k]; off += d * d; }
                    if (off < best - 1e-12) (best, pick, share) = (off, i, f);
                }
                var size = RadiusFor(share, s.Dot);
                if (size < Least) (size, share) = (0, 0);
                (ink[r, c], radius[r, c]) = (size > 0 ? pick + 1 : 0, size);
                if (inks.Length == 1) continue;      // sized dots already have every shade
                for (var k = 0; k < 3; k++)
                {
                    var off = Math.Clamp(aim[k] - (paper[k] + (inks[pick][k] - paper[k]) * share), -0.5, 0.5);
                    miss[r, c + 2, k] += off * 7 / 16;
                    miss[r + 1, c, k] += off * 3 / 16;
                    miss[r + 1, c + 1, k] += off * 5 / 16;
                    if (c + 2 < cols + 2) miss[r + 1, c + 2, k] += off * 1 / 16;
                }
            }
        return new(cols, rows, w / cols, ink, radius);
    }

    static double Share(double l, double paper, double ink) => Math.Abs(ink - paper) < 1e-6 ? 0 : Math.Clamp((l - paper) / (ink - paper), 0, 1);

    /// <summary>The radius of a dot that covers this share of its square. Past 79% the dots run into each other.</summary>
    internal static double RadiusFor(double share, double pitch)
    {
        if (share <= 0) return 0;
        var r = pitch * Math.Sqrt(share / Math.PI);
        if (r <= pitch / 2) return r;
        // The part of the circle outside its square is in the next one: find the radius that really covers the share.
        double lo = pitch / 2, hi = pitch * Math.Sqrt(0.5), half = pitch / 2;
        for (var i = 0; i < 24; i++)
        {
            var m = (lo + hi) / 2;
            var over = m * m * Math.Acos(half / m) - half * Math.Sqrt(m * m - half * half);
            if (Math.PI * m * m - 4 * over < share * pitch * pitch) lo = m; else hi = m;
        }
        return share > 0.995 ? pitch * 0.75 : (lo + hi) / 2;
    }

    /// <summary>The photo's average color (linear) in each dot's square, cut to the wall's shape from its middle.</summary>
    static double[,][] Cells(Lithophane.Picture pic, int cols, int rows, double shape)
    {
        double w = pic.Width, h = pic.Height;
        if (w / h > shape) w = h * shape; else h = w / shape;
        double x0 = (pic.Width - w) / 2, y0 = (pic.Height - h) / 2;
        var to = new double[rows, cols][];
        Parallel.For(0, rows, r =>
        {
            for (var c = 0; c < cols; c++)
            {
                int xa = (int)(x0 + w * c / cols), xb = Math.Max(xa + 1, (int)(x0 + w * (c + 1) / cols));
                int ya = (int)(y0 + h * r / rows), yb = Math.Max(ya + 1, (int)(y0 + h * (r + 1) / rows));
                double[] sum = [0, 0, 0];
                double n = 0;
                for (var y = ya; y < Math.Min(yb, pic.Height); y++)
                    for (var x = xa; x < Math.Min(xb, pic.Width); x++)
                    {
                        var i = (y * pic.Width + x) * 4;
                        var a = pic.Pixels[i + 3] / 255.0;       // see-through shows white
                        for (var k = 0; k < 3; k++) sum[k] += Lin(pic.Pixels[i + 2 - k] * a + 255 * (1 - a));
                        n++;
                    }
                for (var k = 0; k < 3; k++) sum[k] /= Math.Max(1, n);
                to[r, c] = sum;
            }
        });
        return to;
    }

    // ---- the tiles ---------------------------------------------------------------------------------------

    /// <summary>A dovetail's outline sticking out of the edge at (0, 0) towards +X, grown by <paramref name="grow"/>.</summary>
    static double Tail(double x, double y, double grow)
    {
        // A wedge that gets wider away from the edge; it starts a little inside so the two join.
        const double neck = 5, wide = 8;
        var half = neck + (wide - neck) * x / Reach;
        var slope = (wide - neck) / Reach;
        return Math.Min((half - Math.Abs(y)) / Math.Sqrt(1 + slope * slope), Math.Min(Reach - x, x + 2)) + grow;
    }

    /// <summary>Tile (<paramref name="col"/>, <paramref name="row"/>), row 0 at the top, seen from the front, its middle at (0, 0).</summary>
    static Func<double, double, double> Outline(Spec s, int col, int row)
    {
        double half = s.Tile / 2;
        double[] at = s.Tile < 100 ? [0] : [-s.Tile / 4, s.Tile / 4];
        double Edge(bool shared) => half - (shared ? Play / 2 : 0);
        double right = Edge(col < s.Across - 1), left = Edge(col > 0), top = Edge(row > 0), bottom = Edge(row < s.Down - 1);
        return (x, y) =>
        {
            var v = Math.Min(Math.Min(right - x, x + left), Math.Min(top - y, y + bottom));
            foreach (var a in at)
            {
                if (col < s.Across - 1) v = Math.Max(v, Tail(x - half, y - a, 0));
                if (row < s.Down - 1) v = Math.Max(v, Tail(-y - half, x - a, 0));
            }
            foreach (var a in at)
            {
                if (col > 0) v = Math.Min(v, -Tail(x + half, y - a, Play));
                if (row > 0) v = Math.Min(v, -Tail(half - y, x - a, Play));
            }
            return v;
        };
    }

    public static (List<GeneratedPart> Parts, Dots Dots) Make(string photo, Spec s)
    {
        Validate(s);
        var dots = Work(Lithophane.LoadTurned(photo, s.Turn), s);
        return (Tiles(dots, s), dots);
    }

    internal static List<GeneratedPart> Tiles(Dots d, Spec s)
    {
        var made = new List<GeneratedPart>[s.Across * s.Down];
        Parallel.For(0, made.Length, n =>
        {
            int col = n % s.Across, row = n / s.Across;
            var g = Field.Grid.Around(-s.Tile / 2, -s.Tile / 2 - Reach, s.Tile / 2 + Reach, s.Tile / 2, Math.Max(0.12, Field.Grid.CellFor(s.Tile)), 1);
            var front = Outline(s, col, row);
            var tile = Field.Of(g, front);
            double cx = (col + 0.5) * s.Tile, cy = (row + 0.5) * s.Tile;
            var inks = s.Colors.Count - 1;
            var near = new float[inks][];
            for (var k = 0; k < inks; k++) { near[k] = new float[g.Count]; Array.Fill(near[k], -9f); }
            Parallel.For(0, g.H, r =>
            {
                for (var c = 0; c < g.W; c++)
                {
                    double x = g.Px(c) + cx, y = cy - g.Py(r);     // on the wall, from its top left
                    int dc = (int)Math.Floor(x / d.Pitch), dr = (int)Math.Floor(y / d.Pitch);
                    for (var j = dr - 1; j <= dr + 1; j++)
                        for (var i = dc - 1; i <= dc + 1; i++)
                        {
                            // Past the wall's edge the outer dots go on, so a dark edge is a straight one.
                            int jj = Math.Clamp(j, 0, d.Rows - 1), ii = Math.Clamp(i, 0, d.Cols - 1), ink = d.Ink[jj, ii];
                            if (ink == 0) continue;
                            double dx = x - (i + 0.5) * d.Pitch, dy = y - (j + 0.5) * d.Pitch;
                            var v = (float)(d.R[jj, ii] - Math.Sqrt(dx * dx + dy * dy));
                            if (v > near[ink - 1][r * g.W + c]) near[ink - 1][r * g.W + c] = v;
                        }
                }
            });
            var parts = new List<GeneratedPart>();
            var name = $"tile {row + 1}-{col + 1}";
            double sx = (s.Across - 1 - col) * (s.Tile + 12), sy = (s.Down - 1 - row) * (s.Tile + 12);
            Mesh Face(Mesh m) => m.Turned((x, y, z) => (-x, y, z)).Inside().Shifted(sx, sy);
            // The tile is whole, and the dots lie in it: where parts overlap, the slicer gives the place to the later one.
            // Cut out of the tile instead, every dot had a hair's gap round it, and the slicer took minutes over thousands.
            parts.Add(new(name, Face(new Mesh().Raise(tile, 0, s.Thick)), 1, name));
            for (var k = 0; k < inks; k++)
            {
                var kk = k;
                // Where two colors of dots run into each other the line is halfway; the later one draws it, over the earlier.
                var mine = new Field(g, near[k].Select((v, i) =>
                {
                    var other = -9f;
                    for (var o = 0; o < kk; o++) if ( near[o][i] > other) other = near[o][i];
                    return Math.Min(v, (v - other) / 2);
                }).ToArray()).Keep(tile);
                var m = new Mesh().Raise(mine, 0, Deep, 0.1);
                if (m.Triangles > 0) parts.Add(new($"{name} color {k + 2}", Face(m), k + 2, name));
            }
            made[n] = parts;
        });
        return made.SelectMany(p => p).ToList();
    }

    /// <summary>A mesh mirrored left to right has its triangles inside out: turn them back.</summary>
    static Mesh Inside(this Mesh m)
    {
        var r = new Mesh();
        foreach (var t in m.Faces) r.Triangle((t[0].X, t[0].Y, t[0].Z), (t[2].X, t[2].Y, t[2].Z), (t[1].X, t[1].Y, t[1].Z));
        return r;
    }

    /// <summary>The wall as it looks from the front, BGRA, with the lines between the tiles.</summary>
    internal static Lithophane.Picture Picture(Dots d, Spec s, int longest = 1200)
    {
        double w = s.Tile * s.Across, h = s.Tile * s.Down, k = longest / Math.Max(w, h);
        int pw = (int)(w * k), ph = (int)(h * k);
        var tiles = new Func<double, double, double>[s.Across, s.Down];
        for (var i = 0; i < s.Across; i++) for (var j = 0; j < s.Down; j++) tiles[i, j] = Outline(s, i, j);
        var px = new byte[pw * ph * 4];
        const int fine = 2;
        Parallel.For(0, ph, py =>
        {
            for (var x0 = 0; x0 < pw; x0++)
            {
                double r = 0, g = 0, b = 0;
                for (var v = 0; v < fine * fine; v++)
                {
                    double x = (x0 + (v % fine + 0.5) / fine) / k, y = (py + (v / fine + 0.5) / fine) / k;
                    var c = s.Colors[0];
                    int dc = (int)(x / d.Pitch), dr = (int)(y / d.Pitch);
                    var best = 0.0;
                    for (var j = dr - 1; j <= dr + 1; j++)
                        for (var i = dc - 1; i <= dc + 1; i++)
                        {
                            int jj = Math.Clamp(j, 0, d.Rows - 1), ii = Math.Clamp(i, 0, d.Cols - 1);
                            if (d.Ink[jj, ii] == 0) continue;
                            double dx = x - (i + 0.5) * d.Pitch, dy = y - (j + 0.5) * d.Pitch, inside = d.R[jj, ii] - Math.Sqrt(dx * dx + dy * dy);
                            if (inside > best) (best, c) = (inside, s.Colors[d.Ink[jj, ii]]);
                        }
                    // The line between two tiles: whichever tile this is on, near its edge.
                    var on = double.MinValue;
                    int tc = Math.Min(s.Across - 1, (int)(x / s.Tile)), tr = Math.Min(s.Down - 1, (int)(y / s.Tile));
                    for (var j = Math.Max(0, tr - 1); j <= tr; j++)
                        for (var i = Math.Max(0, tc - 1); i <= tc; i++)
                            on = Math.Max(on, tiles[i, j](x - (i + 0.5) * s.Tile, (j + 0.5) * s.Tile - y));
                    var edge = x > 0.6 && y > 0.6 && x < w - 0.6 && y < h - 0.6 && on < 0.12 ? 0.55 : 1;
                    r += c.R * edge; g += c.G * edge; b += c.B * edge;
                }
                var o = (py * pw + x0) * 4;
                (px[o], px[o + 1], px[o + 2], px[o + 3]) = ((byte)(b / 4), (byte)(g / 4), (byte)(r / 4), 255);
            }
        });
        return new(px, pw, ph);
    }

    /// <summary>The dots are two layers of 0.2 mm on the bed, so those two must be just that.</summary>
    public static void Process(System.Text.Json.Nodes.JsonObject p)
    {
        Generators.Set(p, "layer_height", "0.2");
        Generators.Set(p, "initial_layer_print_height", "0.2");
        Generators.Set(p, "enable_support", "0");
        Generators.Set(p, "brim_type", "no_brim");
    }
}
