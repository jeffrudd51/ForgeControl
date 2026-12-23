using System.Windows;
using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// A jigsaw puzzle printed already put together: the pieces stand a small gap apart, so they come off the bed
/// separate. Words across the top go in a second color, and a tray to keep it in prints beside it.
/// </summary>
public static class Puzzle
{
    /// <param name="Gap">Between two pieces, mm. 0.35 to 0.6: less and the pieces print stuck together.</param>
    public sealed record Spec(double Wide, double Deep, int Across, int Back, bool Round = false, double Thick = 4,
                              double Gap = 0.4, string Words = "", string Font = "Segoe UI", bool Tray = false, int Seed = 1);

    const double TrayFloor = 1.2, TrayWall = 2, TrayPlay = 0.5, WordsHigh = 0.6;

    /// <summary>How many pieces it is.</summary>
    public static int Pieces(Spec s)
    {
        var (share, joins) = Squares(s);
        var group = new Dictionary<(int, int), (int, int)>();
        (int, int) Root((int, int) c) { while (group.TryGetValue(c, out var p) && p != c) c = p; return c; }
        foreach (var (from, to) in joins) group[Root(from)] = Root(to);
        var count = 0;
        for (var i = 0; i < s.Across; i++)
            for (var j = 0; j < s.Back; j++)
                if (share[i, j] > 0 && Root((i, j)) == (i, j)) count++;
        return count;
    }

    /// <summary>
    /// How much of each square is inside the outline, and the squares too small to be a piece of their own (on the
    /// edge of a round puzzle) with the next square they join, the one most inside.
    /// </summary>
    static (double[,] Share, Dictionary<(int, int), (int, int)> Joins) Squares(Spec s)
    {
        double cw = s.Wide / s.Across, cd = s.Deep / s.Back;
        var share = new double[s.Across, s.Back];
        for (var i = 0; i < s.Across; i++)
            for (var j = 0; j < s.Back; j++)
            {
                if (!s.Round) { share[i, j] = 1; continue; }
                var hits = 0;
                for (var u = 0; u < 16; u++)
                    for (var v = 0; v < 16; v++)
                        if (InOval(s, (i + (u + 0.5) / 16) * cw, (j + (v + 0.5) / 16) * cd, 0)) hits++;
                share[i, j] = hits / 256.0;
            }
        var joins = new Dictionary<(int, int), (int, int)>();
        for (var i = 0; i < s.Across; i++)
            for (var j = 0; j < s.Back; j++)
                if (share[i, j] is > 0 and < 0.4)
                    joins[(i, j)] = new[] { (i - 1, j), (i + 1, j), (i, j - 1), (i, j + 1) }
                        .Where(n => n.Item1 >= 0 && n.Item1 < s.Across && n.Item2 >= 0 && n.Item2 < s.Back)
                        .OrderByDescending(n => share[n.Item1, n.Item2]).First();
        return (share, joins);
    }

    /// <summary>Is the point inside the round puzzle's outline, at least <paramref name="margin"/> in from it?</summary>
    static bool InOval(Spec s, double x, double y, double margin)
    {
        double a = s.Wide / 2 - margin, b = s.Deep / 2 - margin;
        if (a <= 0 || b <= 0) return false;
        var (dx, dy) = ((x - s.Wide / 2) / a, (y - s.Deep / 2) / b);
        return dx * dx + dy * dy <= 1;
    }

    public static List<GeneratedPart> Make(Spec s) => Make(s, null);

    /// <summary>The puzzle; <paramref name="photo"/> makes the pieces' parts from their outlines instead (<see cref="PhotoPuzzle"/>).</summary>
    internal static List<GeneratedPart> Make(Spec s, Func<Geometry, List<GeneratedPart>>? photo)
    {
        if (s.Across is < 2 or > 12 || s.Back is < 2 or > 12) throw new InvalidOperationException("A puzzle is 2 to 12 pieces each way.");
        if (s.Wide is < 40 or > 250 || s.Deep is < 40 or > 250) throw new InvalidOperationException("A puzzle is 40 to 250 mm each way.");
        if (Math.Min(s.Wide / s.Across, s.Deep / s.Back) < 12) throw new InvalidOperationException("Those pieces would be under 12 mm; use fewer, or a bigger puzzle.");
        if (s.Gap is < 0.2 or > 1) throw new InvalidOperationException("The gap is 0.2 to 1 mm.");
        var beside = s.Wide * 2 + 2 * (TrayWall + TrayPlay) + 10 <= 260;
        if (s.Tray && !beside && s.Deep * 2 + 2 * (TrayWall + TrayPlay) + 10 > 260)
            throw new InvalidOperationException("The puzzle and its tray don't fit on the bed together; make it smaller, or print without the tray.");
        return TextMesh.OnSta(() =>
        {
            var board = Board(s, 0, 0, 0);
            var pieces = CityMap.Mix(board, Cuts(s), GeometryCombineMode.Exclude);
            var parts = new List<GeneratedPart>();
            if (photo != null) parts.AddRange(photo(pieces));
            else
            {
                var m = new Mesh();
                CityMap.Stand(m, pieces, 0, s.Thick);
                parts.Add(new("puzzle", m, 1, "puzzle"));
            }
            if (photo == null && s.Words.Trim().Length > 0)
            {
                var words = Words(s);
                var on = CityMap.Mix(words, pieces, GeometryCombineMode.Intersect);
                var w = new Mesh();
                CityMap.Stand(w, on, s.Thick, s.Thick + WordsHigh);
                if (w.Triangles > 0) parts.Add(new("words", w, 2, "puzzle"));
            }
            if (s.Tray)
            {
                var (x, y) = beside ? (s.Wide + 10 + TrayWall + TrayPlay, 0.0) : (0.0, s.Deep + 10 + TrayWall + TrayPlay);
                var outer = Board(s, x, y, TrayWall + TrayPlay);
                var ring = CityMap.Mix(outer, Board(s, x, y, TrayPlay), GeometryCombineMode.Exclude);
                var t = new Mesh();
                CityMap.Stand(t, outer, 0, TrayFloor);
                CityMap.Stand(t, ring, TrayFloor, TrayFloor + s.Thick * 0.75);
                parts.Add(new("tray", t, 1, "tray"));
            }
            return parts;
        });
    }

    /// <summary>The puzzle's outline, moved by x and y and grown by <paramref name="grow"/> all round.</summary>
    static Geometry Board(Spec s, double x, double y, double grow) => s.Round
        ? new EllipseGeometry(new Point(x + s.Wide / 2, y + s.Deep / 2), s.Wide / 2 + grow, s.Deep / 2 + grow)
        : new RectangleGeometry(new Rect(x - grow, y - grow, s.Wide + 2 * grow, s.Deep + 2 * grow), 1.5 + grow, 1.5 + grow);

    /// <summary>The puzzle's outline and the lines between its pieces, for the preview.</summary>
    internal static (Geometry Board, Geometry Cuts) Outline(Spec s) => TextMesh.OnSta(() =>
    {
        var (board, cuts) = (Board(s, 0, 0, 0), Cuts(s));
        board.Freeze();
        cuts.Freeze();
        return (board, cuts);
    });

    /// <summary>Every line between two pieces, as thick as the gap, with a knob on each that points one way or the other.</summary>
    static Geometry Cuts(Spec s)
    {
        var random = new Random(s.Seed);
        double cw = s.Wide / s.Across, cd = s.Deep / s.Back, size = Math.Min(cw, cd);
        var lines = new GeometryGroup { FillRule = FillRule.Nonzero };
        var pen = new Pen(Brushes.Black, s.Gap) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Flat, EndLineCap = PenLineCap.Flat };
        var (share, joins) = Squares(s);
        void Edge(Point a, Point b, (int, int) one, (int, int) other)
        {
            var side = random.Next(2) == 0 ? 1 : -1;
            // No line where a small square joins its neighbour, or where the line is all outside.
            if (joins.GetValueOrDefault(one, (-1, -1)) == other || joins.GetValueOrDefault(other, (-1, -1)) == one) return;
            if (share[one.Item1, one.Item2] == 0 || share[other.Item1, other.Item2] == 0) return;
            List<Point> pts;
            if (!s.Round) pts = Knob(a, b, size, side);
            else
            {
                // A knob whose head would be cut by the edge would leave a crumb: it goes the other way, or none.
                bool Fits(int sd) => Knob(a, b, size, sd).Skip(2).SkipLast(2).All(p => InOval(s, p.X, p.Y, s.Gap + 0.5));
                pts = Fits(side) ? Knob(a, b, size, side) : Fits(-side) ? Knob(a, b, size, -side) : [a, b];
            }
            var g = new StreamGeometry();
            using (var c = g.Open())
            {
                c.BeginFigure(pts[0], false, false);
                c.PolyLineTo(pts.Skip(1).ToList(), true, true);
            }
            lines.Children.Add(g.GetWidenedPathGeometry(pen, CityMapTolerance, ToleranceType.Absolute));
        }
        // Lines run a little past the edge, so a piece at the edge is cut off clean.
        for (var i = 1; i < s.Across; i++)
            for (var j = 0; j < s.Back; j++)
                Edge(new Point(i * cw, j * cd - (j == 0 ? 1 : 0)), new Point(i * cw, (j + 1) * cd + (j == s.Back - 1 ? 1 : 0)), (i - 1, j), (i, j));
        for (var j = 1; j < s.Back; j++)
            for (var i = 0; i < s.Across; i++)
                Edge(new Point(i * cw - (i == 0 ? 1 : 0), j * cd), new Point((i + 1) * cw + (i == s.Across - 1 ? 1 : 0), j * cd), (i, j - 1), (i, j));
        return lines;
    }

    const double CityMapTolerance = 0.01;

    /// <summary>
    /// One side between two pieces: straight, with a round knob on a neck in the middle that locks the two together.
    /// </summary>
    internal static List<Point> Knob(Point a, Point b, double size, int side)
    {
        var (dx, dy) = (b.X - a.X, b.Y - a.Y);
        var length = Math.Sqrt(dx * dx + dy * dy);
        var (ux, uy) = (dx / length, dy / length);
        var (nx, ny) = (-uy * side, ux * side);
        double mid = length / 2, neck = 0.08 * size, head = 0.12 * size, up = 0.17 * size;
        var join = up - Math.Sqrt(head * head - neck * neck);
        var local = new List<(double U, double V)> { (0, 0), (mid - neck, 0), (mid - neck, join) };
        // From the lower left of the head, over the top, to its lower right: the long way round.
        double from = Math.Atan2(join - up, -neck);
        var sweep = 2 * Math.PI - (Math.Atan2(join - up, neck) - from + 2 * Math.PI) % (2 * Math.PI);
        for (var i = 1; i < 24; i++)
        {
            var t = from - sweep * i / 24;
            local.Add((mid + head * Math.Cos(t), up + head * Math.Sin(t)));
        }
        local.AddRange([(mid + neck, join), (mid + neck, 0), (length, 0)]);
        return local.Select(p => new Point(a.X + ux * p.U + nx * p.V, a.Y + uy * p.U + ny * p.V)).ToList();
    }

    /// <summary>The words, as big as fits across the middle, reading right from above.</summary>
    static Geometry Words(Spec s)
    {
        var cap = Math.Min(s.Deep * 0.22, 30);
        Geometry g;
        while (true)
        {
            g = TextMesh.Geometry(s.Words.Trim(), cap, s.Font, true);
            if (g.Bounds.Width / TextMesh.CellsPerMm <= s.Wide * 0.8 || cap < 4) break;
            cap *= 0.9;
        }
        var b = g.Bounds;
        var k = 1 / TextMesh.CellsPerMm;
        // Text runs down the screen; the bed runs up, so it is turned over and set in the middle.
        var place = new TransformGroup();
        place.Children.Add(new TranslateTransform(-(b.Left + b.Width / 2), -(b.Top + b.Height / 2)));
        place.Children.Add(new ScaleTransform(k, -k));
        place.Children.Add(new TranslateTransform(s.Wide / 2, s.Deep / 2));
        var copy = g.Clone();
        copy.Transform = place;
        return copy;
    }
}
