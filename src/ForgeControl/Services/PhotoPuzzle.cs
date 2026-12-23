using System.IO;
using System.Windows;
using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// A jigsaw puzzle with a photo on it. In color, the top is the color photo's layers (white, cyan, magenta and yellow,
/// <see cref="ColorPhoto"/>) over the pieces. In black and white, each piece is a lithophane: thick where
/// the photo is dark, thin where it is light, so the photo shows when the puzzle is held up to a light. The puzzle takes
/// the photo's shape, landscape or portrait, and works out how many pieces go across and down.
/// </summary>
public static class PhotoPuzzle
{
    public enum Kind { Color, Gray }

    /// <param name="Longest">The puzzle's longest side, mm; the other side follows the photo.</param>
    /// <param name="Pieces">About how many pieces; they come out near square.</param>
    /// <param name="Thick">Color: the puzzle's thickness. Black and white: where the photo is darkest.</param>
    /// <param name="Inks">Color only: the filaments, layer height and depth (its size, turn, white and stand are set here).</param>
    /// <param name="Thin">Black and white only: where the photo is lightest.</param>
    public sealed record Spec(string Photo, int Turn, double Longest, int Pieces, Kind Picture, double Thick,
                              ColorPhoto.Spec? Inks = null, double Thin = 1, bool Round = false, double Gap = 0.4,
                              bool Tray = true, int Seed = 1);

    /// <summary>The picture as bands of filament over a grid of cells covering the puzzle (row 0 at the back, +Y).</summary>
    internal sealed record Top(int Rows, int Cols, double Cell, double Unit, double First, IReadOnlyList<(string Name, int Filament, int[,] Lo, int[,] Hi)> Bands)
    {
        public double Z(int layer) => Stack.Z(layer, Unit, First);
    }

    const double GrayUnit = 0.02, GrayCell = 0.4, MostTriangles = 650_000;

    /// <summary>The puzzle's size for a photo: the longest side as asked, the other one in the photo's shape.</summary>
    public static (double W, double D) SizeOf(string photo, int turn, double longest)
    {
        var (pw, ph) = Lithophane.ShapeOf(photo, turn);
        return pw >= ph ? (longest, longest * ph / pw) : (longest * pw / ph, longest);
    }

    /// <summary>Pieces across and down for about <paramref name="pieces"/> pieces, as near square as they come.</summary>
    public static (int Across, int Back) Grid(double w, double d, int pieces)
    {
        var across = Math.Clamp((int)Math.Round(Math.Sqrt(pieces * w / d)), 2, 12);
        var back = Math.Clamp((int)Math.Round(pieces / (double)across), 2, 12);
        return (across, back);
    }

    public static List<GeneratedPart> Make(Spec s) => Build(s).Parts;

    /// <summary>The parts, and the cut (sizes and pieces) they were made with.</summary>
    public static (List<GeneratedPart> Parts, Puzzle.Spec Cut) Build(Spec s)
    {
        if (!File.Exists(s.Photo)) throw new InvalidOperationException("Choose a photo first.");
        if (s.Longest is < 40 or > 250) throw new InvalidOperationException("The longest side is 40 to 250 mm.");
        if (s.Picture == Kind.Color) return ColorPieces(s);
        int? cols = null;
        while (true)
        {
            var (top, w, d, thick) = GrayTop(s, cols);
            var cut = CutFor(s, w, d, thick);
            var parts = Puzzle.Make(cut, pieces => Cut(pieces, top));
            var tris = parts.Sum(p => p.Mesh.Triangles);
            // A busy photo on a big puzzle makes a file too big to work with: worked again a little coarser.
            if (tris <= MostTriangles || top.Cols <= 60) return (parts, cut);
            cols = Math.Max(60, (int)(top.Cols * Math.Sqrt(MostTriangles * 0.9 / tris)));
        }
    }

    static Puzzle.Spec CutFor(Spec s, double w, double d, double thick)
    {
        var (across, back) = Grid(w, d, s.Pieces);
        return new Puzzle.Spec(w, d, across, back, s.Round, thick, s.Gap, "", "Segoe UI", s.Tray, s.Seed);
    }

    /// <summary>
    /// White pieces the full thickness, and the color photo's colors over the whole puzzle as parts that only color what
    /// is inside them: the pieces' edges stay clean and the gaps open, however fine the photo is.
    /// </summary>
    static (List<GeneratedPart> Parts, Puzzle.Spec Cut) ColorPieces(Spec s)
    {
        var ink = s.Inks ?? throw new InvalidOperationException("Pick the four filaments first.");
        // The white is whole layers too, so white and the most of all three colors fit in the thickness asked.
        var lh = ink.LayerHeight;
        var most = Math.Max(1, (int)Math.Round(ink.Depth / lh));
        var under = 1 + (int)Math.Floor((s.Thick - Stack.FirstLayer) / lh + 1e-6) - 3 * most;
        var white = under * lh;
        if (Stack.Z(under, lh, Stack.FirstLayer) < 0.8 - 1e-6)
            throw new InvalidOperationException($"A puzzle {s.Thick:0.0} mm thick has no room for that much color: make it thicker, or use less of each color.");
        var spec = ink with { Size = s.Longest, Turn = s.Turn, Backlit = false, WhiteMin = white, WhiteMax = white, Stand = false };
        var plan = ColorPhoto.Work(s.Photo, spec);
        var thick = ColorPhoto.Thickness(plan, spec);
        var cut = CutFor(s, plan.Width, plan.Height, thick);
        return (Puzzle.Make(cut, pieces =>
        {
            var white = new Mesh();
            CityMap.Stand(white, pieces, 0, thick);
            return [new("white", white, 1, "puzzle"), .. ColorPhoto.Inks(plan, spec, 0, 0).Select(c => new GeneratedPart(c.Name, c.Mesh, c.Filament, "puzzle") { Paints = true })];
        }), cut);
    }

    /// <summary>One filament, as thick as the photo is dark: a lithophane cut into pieces.</summary>
    static (Top Top, double W, double D, double Thick) GrayTop(Spec s, int? want)
    {
        if (s.Thin < 0.6) throw new InvalidOperationException("The thinnest part is at least 0.6 mm, or the pieces break.");
        if (s.Thick <= s.Thin + 0.4) throw new InvalidOperationException("The thick part must be at least 0.4 mm more than the thin part.");
        var pic = Lithophane.LoadTurned(s.Photo, s.Turn);
        var (w, d) = pic.Width >= pic.Height ? (s.Longest, s.Longest * pic.Height / pic.Width) : (s.Longest * pic.Width / pic.Height, s.Longest);
        var cols = want ?? Math.Clamp((int)Math.Round(w / GrayCell), 16, 500);
        var cell = w / cols;
        var rows = Math.Max(8, (int)Math.Round(d / cell));
        var rgb = ColorPhoto.Average(pic, cols, rows);
        var lo = new int[rows, cols];
        var hi = new int[rows, cols];
        for (var r = 0; r < rows; r++)
        for (var c = 0; c < cols; c++)
        {
            var i = (r * cols + c) * 3;
            var lum = (0.299 * rgb[i] + 0.587 * rgb[i + 1] + 0.114 * rgb[i + 2]) / 255;
            hi[r, c] = (int)Math.Round((s.Thin + (s.Thick - s.Thin) * (1 - lum)) / GrayUnit);
        }
        return (new Top(rows, cols, cell, GrayUnit, GrayUnit, [("puzzle", 1, lo, hi)]), w, rows * cell, s.Thick);
    }

    // ---- cutting the bands into pieces ----------------------------------------------------------------------------

    /// <summary>
    /// Each band, kept only inside the pieces. A cell wholly inside a piece is part of a <see cref="Stack"/> solid; a
    /// cell a piece's edge runs through gets the piece's own outline inside the cell, raised as a prism, so the gaps
    /// between pieces stay open all the way up.
    /// </summary>
    internal static List<GeneratedPart> Cut(Geometry pieces, Top top)
    {
        int rows = top.Rows, cols = top.Cols;
        var cell = top.Cell;
        var outlines = Outlines(pieces);

        // Which cells each outline runs through.
        var touched = new Dictionary<(int R, int C), HashSet<int>>();
        int Col(double x) => Math.Clamp((int)Math.Floor(x / cell), 0, cols - 1);
        int Row(double y) => Math.Clamp(rows - 1 - (int)Math.Floor(y / cell), 0, rows - 1);
        for (var p = 0; p < outlines.Count; p++)
        {
            var o = outlines[p];
            for (var i = 0; i < o.Count; i++)
            {
                var (a, b) = (o[i], o[(i + 1) % o.Count]);
                var n = Math.Max(1, (int)Math.Ceiling((b - a).Length / (cell / 8)));
                for (var k = 0; k <= n; k++)
                {
                    var pt = a + (b - a) * (k / (double)n);
                    var key = (Row(pt.Y), Col(pt.X));
                    if (!touched.TryGetValue(key, out var set)) touched[key] = set = new HashSet<int>();
                    set.Add(p);
                }
            }
        }

        // Which of the other cells are inside a piece: across each row's middle, in and out at every outline crossed.
        var inside = new bool[rows, cols];
        for (var r = 0; r < rows; r++)
        {
            var y = (rows - r - 0.5) * cell;
            var xs = new List<double>();
            foreach (var o in outlines)
                for (var i = 0; i < o.Count; i++)
                {
                    var (a, b) = (o[i], o[(i + 1) % o.Count]);
                    if ((a.Y <= y) != (b.Y <= y)) xs.Add(a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X));
                }
            xs.Sort();
            for (var i = 0; i + 1 < xs.Count; i += 2)
                for (var c = Math.Max(0, (int)Math.Ceiling(xs[i] / cell - 0.5)); c < cols && (c + 0.5) * cell < xs[i + 1]; c++)
                    inside[r, c] = !touched.ContainsKey((r, c));
        }

        var parts = new List<GeneratedPart>();
        foreach (var (name, filament, lo, hi) in top.Bands)
        {
            var (l, h) = (new int[rows, cols], new int[rows, cols]);
            for (var r = 0; r < rows; r++)
            for (var c = 0; c < cols; c++)
                if (inside[r, c]) (l[r, c], h[r, c]) = (lo[r, c], hi[r, c]);
            var m = Stack.Solid(l, h, rows, cols, cell, 0, 0, top.Unit, top.First);
            foreach (var ((r, c), ids) in touched)
            {
                if (hi[r, c] <= lo[r, c]) continue;
                double x0 = c * cell, y0 = (rows - r - 1) * cell;
                foreach (var id in ids)
                    Prism(m, Clip(outlines[id], x0, y0, x0 + cell, y0 + cell), top.Z(lo[r, c]), top.Z(hi[r, c]));
            }
            if (m.Triangles > 0) parts.Add(new GeneratedPart(name, m, filament, "puzzle"));
        }
        return parts;
    }

    /// <summary>Each piece's outline, counter-clockwise from above.</summary>
    internal static List<List<Vector2>> Outlines(Geometry pieces)
    {
        var flat = pieces.GetFlattenedPathGeometry(0.01, ToleranceType.Absolute);
        var list = new List<List<Vector2>>();
        foreach (var f in flat.Figures)
        {
            var pts = new List<Vector2> { new(f.StartPoint.X, f.StartPoint.Y) };
            foreach (var seg in f.Segments)
                if (seg is PolyLineSegment poly) pts.AddRange(poly.Points.Select(p => new Vector2(p.X, p.Y)));
                else if (seg is LineSegment line) pts.Add(new(line.Point.X, line.Point.Y));
            var clean = Tidy(pts);
            if (clean.Count >= 3) list.Add(clean);
        }
        return list;
    }

    internal readonly record struct Vector2(double X, double Y)
    {
        public static Vector2 operator +(Vector2 a, Vector2 b) => new(a.X + b.X, a.Y + b.Y);
        public static Vector2 operator -(Vector2 a, Vector2 b) => new(a.X - b.X, a.Y - b.Y);
        public static Vector2 operator *(Vector2 a, double k) => new(a.X * k, a.Y * k);
        public double Length => Math.Sqrt(X * X + Y * Y);
    }

    static double Cross(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);

    static double Area(List<Vector2> p)
    {
        double s = 0;
        for (var i = 0; i < p.Count; i++) s += p[i].X * p[(i + 1) % p.Count].Y - p[(i + 1) % p.Count].X * p[i].Y;
        return s / 2;
    }

    /// <summary>
    /// The outline without repeated points, points on a straight line, or spikes that go out and back, turned
    /// counter-clockwise. Empty when nothing with an area is left.
    /// </summary>
    static List<Vector2> Tidy(List<Vector2> pts)
    {
        var p = new List<Vector2>(pts);
        var changed = true;
        while (changed && p.Count >= 3)
        {
            changed = false;
            for (var i = 0; i < p.Count && p.Count >= 3; i++)
            {
                var (a, b, c) = (p[(i + p.Count - 1) % p.Count], p[i], p[(i + 1) % p.Count]);
                var ab = (b - a).Length;
                var bc = (c - b).Length;
                if (ab < 1e-6 || Math.Abs(Cross(a, b, c)) < 1e-9 * Math.Max(1e-6, ab + bc))
                {
                    p.RemoveAt(i);
                    changed = true;
                    i--;
                }
            }
        }
        if (p.Count < 3 || Math.Abs(Area(p)) < 1e-6) return [];
        if (Area(p) < 0) p.Reverse();
        return p;
    }

    /// <summary>The part of an outline inside a cell (Sutherland–Hodgman, one side of the cell at a time).</summary>
    static List<Vector2> Clip(List<Vector2> poly, double x0, double y0, double x1, double y1)
    {
        var p = poly;
        p = Side(p, v => v.X - x0, (a, b) => Cut(a, b, a.X - x0, b.X - x0));
        p = Side(p, v => x1 - v.X, (a, b) => Cut(a, b, x1 - a.X, x1 - b.X));
        p = Side(p, v => v.Y - y0, (a, b) => Cut(a, b, a.Y - y0, b.Y - y0));
        p = Side(p, v => y1 - v.Y, (a, b) => Cut(a, b, y1 - a.Y, y1 - b.Y));
        return Tidy(p);

        static Vector2 Cut(Vector2 a, Vector2 b, double da, double db) => a + (b - a) * (da / (da - db));
        static List<Vector2> Side(List<Vector2> pts, Func<Vector2, double> inside, Func<Vector2, Vector2, Vector2> cross)
        {
            var output = new List<Vector2>();
            for (var i = 0; i < pts.Count; i++)
            {
                var (a, b) = (pts[i], pts[(i + 1) % pts.Count]);
                bool ina = inside(a) >= 0, inb = inside(b) >= 0;
                if (ina && inb) output.Add(b);
                else if (ina) output.Add(cross(a, b));
                else if (inb) { output.Add(cross(a, b)); output.Add(b); }
            }
            return output;
        }
    }

    /// <summary>A closed prism on an outline, from z0 to z1: its top and bottom cut into triangles, a wall on each side.</summary>
    static void Prism(Mesh m, List<Vector2> p, double z0, double z1)
    {
        if (p.Count < 3 || z1 <= z0) return;
        foreach (var (a, b, c) in Triangles(p))
        {
            m.Triangle((a.X, a.Y, z1), (b.X, b.Y, z1), (c.X, c.Y, z1));
            m.Triangle((a.X, a.Y, z0), (c.X, c.Y, z0), (b.X, b.Y, z0));
        }
        for (var i = 0; i < p.Count; i++)
        {
            var (a, b) = (p[i], p[(i + 1) % p.Count]);
            m.Triangle((a.X, a.Y, z0), (b.X, b.Y, z0), (b.X, b.Y, z1));
            m.Triangle((a.X, a.Y, z0), (b.X, b.Y, z1), (a.X, a.Y, z1));
        }
    }

    /// <summary>A counter-clockwise outline cut into triangles by clipping ears; a fan from the first point if that fails.</summary>
    static List<(Vector2, Vector2, Vector2)> Triangles(List<Vector2> p)
    {
        var tris = new List<(Vector2, Vector2, Vector2)>();
        var idx = Enumerable.Range(0, p.Count).ToList();
        while (idx.Count > 3)
        {
            var cut = false;
            for (var i = 0; i < idx.Count; i++)
            {
                var (a, b, c) = (p[idx[(i + idx.Count - 1) % idx.Count]], p[idx[i]], p[idx[(i + 1) % idx.Count]]);
                if (Cross(a, b, c) <= 1e-12) continue;
                var clear = true;
                foreach (var j in idx)
                {
                    var q = p[j];
                    if (q == a || q == b || q == c) continue;
                    if (Cross(a, b, q) >= 0 && Cross(b, c, q) >= 0 && Cross(c, a, q) >= 0) { clear = false; break; }
                }
                if (!clear) continue;
                tris.Add((a, b, c));
                idx.RemoveAt(i);
                cut = true;
                break;
            }
            if (!cut)
            {
                for (var i = 1; i + 1 < idx.Count; i++) tris.Add((p[idx[0]], p[idx[i]], p[idx[i + 1]]));
                return tris;
            }
        }
        tris.Add((p[idx[0]], p[idx[1]], p[idx[2]]));
        return tris;
    }
}
