using System.Windows;

namespace ForgeControl.Services;

/// <summary>
/// The buildings on a map that aren't flat on top: stadiums, whose stands step up from the field to a rim, and domes and
/// sloping roofs. <see cref="FindStands"/> tells which buildings are stands; <see cref="Raise"/> makes the solid.
/// </summary>
public static class MapRoofs
{
    public enum Top { Flat, Dome, Slopes, Stands }

    /// <summary>A sports field: its outline, and what is played there.</summary>
    public sealed record Pitch(List<Point> Ring, string Sport)
    {
        public double Area => Math.Abs(CityMap.Signed(Ring));
        public Point Middle => new(CityMap.Bounds([Ring]).X + CityMap.Bounds([Ring]).Width / 2, CityMap.Bounds([Ring]).Y + CityMap.Bounds([Ring]).Height / 2);
    }

    /// <summary>The roof the map names, as far as it shows on a print.</summary>
    public static Top Named(string roof) => roof switch
    {
        "dome" or "onion" => Top.Dome,
        "pyramidal" or "cone" or "hipped" => Top.Slopes,
        _ => Top.Flat,
    };

    // ---- stadiums -----------------------------------------------------------------------------------------

    const double Close = 25, Big = 1500;   // metres from a field to a stand of it; square metres of a field with stands round it

    /// <summary>
    /// Turns the stadium buildings into stands, by the field they go round or stand beside. An outline that covers its field
    /// is opened over it.
    /// </summary>
    /// <param name="which">The numbers of the buildings the map calls a stadium or a grandstand.</param>
    /// <param name="grounds">The outlines of whole stadiums: what stands on one belongs to it.</param>
    /// <param name="parts">Pieces of buildings, changed in place.</param>
    internal static void FindStands(CityMap.Area area, IReadOnlyCollection<int> which, List<List<Point>> grounds, List<CityMap.Building> parts)
    {
        var fields = area.Pitches.Where(p => p.Area > Big).ToList();
        if (fields.Count == 0) return;
        bool Ground(CityMap.Building b) => CityMap.Bounds(b.Rings) is var box && CityMap.Inside(grounds, new(box.X + box.Width / 2, box.Y + box.Height / 2));
        var taken = new HashSet<Pitch>();
        for (var i = 0; i < area.Buildings.Count; i++)
        {
            var b = area.Buildings[i];
            var named = which.Contains(i);
            if (b.Roof != Top.Flat || !named && (b.Rings.Count < 2 || !Ground(b))) continue;
            var outer = Outer(b.Rings);
            var field = fields.Where(p => CityMap.Inside([outer], p.Middle)).MaxBy(p => p.Area);
            if (field == null) continue;
            var rings = b.Rings;
            if (CityMap.Inside(rings, field.Middle))
            {
                var open = new[] { 6.0, 3, 0 }.Select(m => Wider(field, m)).FirstOrDefault(r => r.All(p => CityMap.Inside([outer], p)));
                if (!named || open == null) continue;
                rings = [.. rings, open];
            }
            if (Hole(rings, outer) is not { } hole) continue;
            taken.Add(field);
            // As steep as stands are, where they are least deep.
            area.Buildings[i] = b with { Rings = rings, Roof = Top.Stands, Height = b.Known ? b.Height : Math.Clamp(hole.Min(p => Away([outer], p)) * 0.5, 8, 45) };
        }
        for (var i = 0; i < area.Buildings.Count; i++)
            if (which.Contains(i)) area.Buildings[i] = Beside(area.Buildings[i], 0);
        // A narrow piece is a wall or a box for the press.
        for (var i = 0; i < parts.Count; i++)
            if (Ground(parts[i])) parts[i] = Beside(parts[i], 12);

        CityMap.Building Beside(CityMap.Building b, double least)
        {
            if (b.Roof != Top.Flat) return b;
            var ground = Ground(b);
            // Off its ground, a building against the back of a stadium is an ordinary one.
            var field = fields.Where(p => ground || !taken.Contains(p)).Select(p => (Pitch: p, Far: b.Rings.SelectMany(r => r).Min(q => Away([p.Ring], q)))).OrderBy(p => p.Far).FirstOrDefault();
            var outer = Outer(b.Rings);
            var deep = Math.Abs(CityMap.Signed(outer)) / Math.Max(1, outer.Zip(outer.Skip(1), (p, q) => (p - q).Length).Sum() / 2);
            if (field.Pitch == null || field.Far > Close || deep < least) return b;
            return b with { Roof = Top.Stands, Facing = field.Pitch.Ring, Height = b.Known ? b.Height : Math.Clamp(deep * 0.5, 4, 30) };
        }
    }

    static List<Point> Outer(List<List<Point>> rings) => rings.MaxBy(r => Math.Abs(CityMap.Signed(r)))!;

    /// <summary>The biggest opening in an outline.</summary>
    static List<Point>? Hole(List<List<Point>> rings, List<Point> outer) =>
        rings.Where(r => r != outer && CityMap.Inside([outer], new((r[0].X + r[1].X) / 2, (r[0].Y + r[1].Y) / 2))).MaxBy(r => Math.Abs(CityMap.Signed(r)));

    static List<Point> Wider(Pitch p, double by)
    {
        var m = p.Middle;
        return p.Ring.Select(q => (q - m).Length is > 0 and var far ? m + (q - m) * ((far + by * 1.4) / far) : q).ToList();
    }

    /// <summary>How far a point is from the nearest of these outlines.</summary>
    internal static double Away(List<List<Point>> rings, Point p)
    {
        var least = double.MaxValue;
        foreach (var r in rings)
            for (var i = 0; i < r.Count; i++)
                least = Math.Min(least, -Field.Bar(p.X, p.Y, r[i].X, r[i].Y, r[(i + 1) % r.Count].X, r[(i + 1) % r.Count].Y, 0));
        return least;
    }

    // ---- the solids ---------------------------------------------------------------------------------------

    /// <summary>Stands a building up with its own top. All in mm.</summary>
    /// <param name="edge">Above 0 on the map: the building is cut off there.</param>
    /// <param name="low">Its underside, in the ground.</param>
    /// <param name="foot">The ground its height counts from.</param>
    /// <param name="least">No part of it ends below this.</param>
    /// <param name="mm">Millimetres to a metre, and to a metre of height.</param>
    internal static void Raise(Mesh into, CityMap.Building b, Func<Point, Point> at, Func<double, double, double> edge, double low, double foot, double least,
                               (double Flat, double Up) mm, double cell)
    {
        var rings = b.Rings.Select(r => r.Select(at).ToList()).ToList();
        var box = CityMap.Bounds(rings);
        var g = Field.Grid.Around(box.Left, box.Top, box.Right, box.Bottom, cell, 2 * cell);
        var inside = Field.Of(g, (x, y) => new Point(x, y) is var p && CityMap.Inside(rings, p) ? Away(rings, p) : -Away(rings, p));
        double widest = Math.Max(inside.V.Max(), 1e-3), high = b.Height * mm.Up;
        var outer = Outer(rings);
        var hole = b.Roof == Top.Stands && b.Facing == null ? Hole(rings, outer) : null;
        var facing = b.Facing?.Select(at).ToList();
        var near = facing == null ? 0 : outer.Min(p => Away([facing], p));
        var depth = hole != null ? hole.Min(p => Away([outer], p)) : 2 * widest;
        // Rows a nozzle can still show, and a wall round the back.
        var rows = (int)Math.Clamp(Math.Min(depth / 1.1, high * 0.75 / 0.2), 2, 14);
        var wall = Math.Min(0.9, depth * 0.2);
        var roof = Math.Min(b.RoofHigh > 0 ? b.RoofHigh : Math.Min(widest / mm.Flat, b.Height * 0.5), b.Height) * mm.Up;
        double Stands(Point p, double v)
        {
            double t, back;
            if (hole != null)
            {
                var front = Away([hole], p);
                back = Away([outer], p);
                t = front / Math.Max(front + back, 1e-6);
            }
            else (t, back) = (facing == null ? 1 : (Away([facing], p) - near) / depth, v);
            if (back < wall && t > 0.6) return high;
            return high * (0.15 + 0.75 * Math.Clamp(Math.Floor(t * rows) / (rows - 1), 0, 1));
        }
        var top = Field.Of(g, (x, y) =>
        {
            var v = inside.At(x, y);
            var u = Math.Clamp(v / widest, 0, 1);
            return Math.Max(least, foot + b.Roof switch
            {
                Top.Dome => high - roof + roof * Math.Sqrt(1 - (1 - u) * (1 - u)),
                Top.Slopes => high - roof + roof * u,
                Top.Stands => Stands(new(x, y), v),
                _ => high,
            });
        });
        var under = new float[g.Count];
        Array.Fill(under, (float)low);
        into.Drape(Field.Of(g, (x, y) => Math.Min(inside.At(x, y), edge(x, y))), top.V, under);
    }

    /// <summary>The lines on a field, for the sports whose lines everyone knows; none when they would run into each other.</summary>
    /// <param name="mm">Millimetres to a metre.</param>
    internal static List<(Point A, Point B)> Lines(Pitch pitch, Func<Point, Point> at, double mm)
    {
        var lines = new List<(Point, Point)>();
        var c = pitch.Ring.Select(at).ToList();
        if (c.Count > 1 && (c[0] - c[^1]).Length < 1e-6) c.RemoveAt(c.Count - 1);
        if (c.Count != 4 || !Marked(pitch.Sport)) return lines;
        if ((c[1] - c[0]).Length < (c[2] - c[1]).Length) c = [c[1], c[2], c[3], c[0]];   // 0 to 1 is a long side
        if ((c[2] - c[1]).Length < 6) return lines;
        for (var i = 0; i < 4; i++) lines.Add((c[i], c[(i + 1) % 4]));
        void Across(double t) => lines.Add((c[0] + (c[1] - c[0]) * t, c[3] + (c[2] - c[3]) * t));
        if (pitch.Sport is "soccer")
        {
            Across(0.5);
            var m = c[0] + (c[2] - c[0]) / 2;
            const int n = 24;
            Point On(int k) => m + new Vector(Math.Cos(k * 2 * Math.PI / n), Math.Sin(k * 2 * Math.PI / n)) * 9.15 * mm;
            if (9.15 * mm > 1.2) for (var k = 0; k < n; k++) lines.Add((On(k), On(k + 1)));
        }
        else
        {
            // Every ten yards of a hundred, and the end zones: twelve strips.
            var every = (c[1] - c[0]).Length / 12 >= 1.5 ? 1 : 5;
            for (var k = 1; k <= 11; k += every) Across(k / 12.0);
        }
        return lines;
    }

    /// <summary>What is played on a field, from a list with ; between: the one with lines to draw first.</summary>
    internal static string Played(string sports) => sports.Split(';', StringSplitOptions.TrimEntries) is var all && all.FirstOrDefault(Marked) is { } one ? one : all[0];

    internal static bool Marked(string sport) => sport is "american_football" or "soccer";
}
