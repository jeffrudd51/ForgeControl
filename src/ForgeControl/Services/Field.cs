namespace ForgeControl.Services;

/// <summary>
/// A flat shape as distances on a grid: each point holds how far it is from the edge in mm, more than 0 inside. A shape
/// kept this way can be made wider, narrower or softer by any amount, and joined to or cut from another, without its
/// outline ever crossing itself; <see cref="Loops"/> turns it back into clean outlines. Row 0 is the front (y grows
/// with the row).
/// </summary>
public sealed class Field
{
    /// <summary>The grid a make's shapes share, so they can be put together.</summary>
    public sealed record Grid(double X, double Y, int W, int H, double Cell)
    {
        public static Grid Around(double x0, double y0, double x1, double y1, double cell, double pad = 1) =>
            new(x0 - pad, y0 - pad, (int)Math.Ceiling((x1 - x0 + 2 * pad) / cell) + 1, (int)Math.Ceiling((y1 - y0 + 2 * pad) / cell) + 1, cell);

        /// <summary>A cell fine enough for the nozzle, and coarse enough that a big make stays quick.</summary>
        public static double CellFor(double longest) => Math.Clamp(longest / 1000, 0.1, 0.25);

        public int Count => W * H;
        public double Px(int col) => X + col * Cell;
        public double Py(int row) => Y + row * Cell;
    }

    public sealed record Shape(List<(double X, double Y)> Outline, List<List<(double X, double Y)>> Holes)
    {
        public double Area => Solids.Area(Outline) - Holes.Sum(h => Math.Abs(Solids.Area(h)));
    }

    public readonly Grid On;
    public readonly float[] V;

    public Field(Grid on, float[] v) => (On, V) = (on, v);

    // ---- making one -----------------------------------------------------------------------------------

    public static Field Of(Grid on, Func<double, double, double> f)
    {
        var v = new float[on.Count];
        Parallel.For(0, on.H, r => { for (var c = 0; c < on.W; c++) v[r * on.W + c] = (float)f(on.Px(c), on.Py(r)); });
        return new(on, v);
    }

    /// <summary>The exact distances for a filled grid, with the grid's own steps smoothed out.</summary>
    public static Field FromMask(Grid on, Func<int, bool> filled, double smooth = 0.9)
    {
        var inside = new bool[on.Count];
        for (var i = 0; i < inside.Length; i++) inside[i] = filled(i);
        float[] toIn = null!, toOut = null!;
        Parallel.Invoke(() => toIn = Squares(on, i => inside[i]), () => toOut = Squares(on, i => !inside[i]));
        var v = new float[on.Count];
        for (var i = 0; i < v.Length; i++)
            v[i] = (float)((inside[i] ? Math.Sqrt(toOut[i]) - 0.5 : 0.5 - Math.Sqrt(toIn[i])) * on.Cell);
        return new(on, smooth > 0 ? Blur(v, on.W, on.H, smooth) : v);
    }

    /// <summary>A rectangle with round corners, by its middle.</summary>
    public static Func<double, double, double> Rect(double cx, double cy, double w, double h, double r)
    {
        r = Math.Min(r, Math.Min(w, h) / 2);
        return (x, y) =>
        {
            double qx = Math.Abs(x - cx) - w / 2 + r, qy = Math.Abs(y - cy) - h / 2 + r;
            return r - Math.Sqrt(Math.Pow(Math.Max(qx, 0), 2) + Math.Pow(Math.Max(qy, 0), 2)) - Math.Min(Math.Max(qx, qy), 0);
        };
    }

    public static Func<double, double, double> Disc(double cx, double cy, double r) =>
        (x, y) => r - Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));

    /// <summary>A line of the given half width with round ends.</summary>
    public static double Bar(double x, double y, double ax, double ay, double bx, double by, double half)
    {
        double dx = bx - ax, dy = by - ay, len = dx * dx + dy * dy;
        var t = len < 1e-12 ? 0 : Math.Clamp(((x - ax) * dx + (y - ay) * dy) / len, 0, 1);
        return half - Math.Sqrt(Math.Pow(x - ax - t * dx, 2) + Math.Pow(y - ay - t * dy, 2));
    }

    // ---- putting them together ------------------------------------------------------------------------

    public Field With(Func<float, float> f)
    {
        var v = new float[V.Length];
        for (var i = 0; i < v.Length; i++) v[i] = f(V[i]);
        return new(On, v);
    }

    Field Pair(Field o, Func<float, float, float> f)
    {
        if (o.On != On) throw new ArgumentException("The shapes are on different grids.");
        var v = new float[V.Length];
        for (var i = 0; i < v.Length; i++) v[i] = f(V[i], o.V[i]);
        return new(On, v);
    }

    /// <summary>The shape made wider all round (narrower when less than 0).</summary>
    public Field Grow(double mm) => With(v => v + (float)mm);
    public Field Join(Field o) => Pair(o, Math.Max);
    public Field Keep(Field o) => Pair(o, Math.Min);
    public Field Cut(Field o) => Pair(o, (a, b) => Math.Min(a, -b));
    /// <summary>Only what lies between two distances from the edge: a wall or a frame that follows the shape.</summary>
    public Field Band(double from, double to) => With(v => Math.Min(v - (float)from, (float)to - v));

    /// <summary>The distances measured again from where the edge is now (after a join, or a grow that closed a gap).</summary>
    public Field Again() => FromMask(On, i => V[i] > 0, 0.6);

    /// <summary>Corners and gaps under <paramref name="r"/> mm rounded off and closed, inside and out.</summary>
    public Field Soften(double r) => r <= 0 ? this : Grow(r).Again().Grow(-2 * r).Again().Grow(r).Again();

    /// <summary>Only the biggest piece, with everything inside it filled.</summary>
    public Field BiggestFilled()
    {
        var pieces = Pieces(i => V[i] > 0, out var label);
        if (pieces.Count == 0) return this;
        var best = pieces.IndexOf(pieces.Max());
        return FromMask(On, Filled(i => label[i] == best));
    }

    /// <summary>Everything that can't be reached from the grid's edge without crossing the shape.</summary>
    public Func<int, bool> Filled(Func<int, bool> on)
    {
        var outside = new bool[On.Count];
        var todo = new Stack<int>();
        void Try(int i) { if (!outside[i] && !on(i)) { outside[i] = true; todo.Push(i); } }
        for (var c = 0; c < On.W; c++) { Try(c); Try((On.H - 1) * On.W + c); }
        for (var r = 0; r < On.H; r++) { Try(r * On.W); Try(r * On.W + On.W - 1); }
        while (todo.Count > 0)
        {
            var i = todo.Pop();
            int c = i % On.W, r = i / On.W;
            if (c > 0) Try(i - 1);
            if (c < On.W - 1) Try(i + 1);
            if (r > 0) Try(i - On.W);
            if (r < On.H - 1) Try(i + On.W);
        }
        return i => !outside[i];
    }

    /// <summary>The separate pieces' sizes in cells; <paramref name="label"/> says which piece each cell is in, or -1.</summary>
    public List<int> Pieces(Func<int, bool> on, out int[] label)
    {
        var at = new int[On.Count];
        Array.Fill(at, -1);
        var sizes = new List<int>();
        var todo = new Stack<int>();
        for (var s = 0; s < at.Length; s++)
        {
            if (at[s] >= 0 || !on(s)) continue;
            var (id, n) = (sizes.Count, 0);
            at[s] = id;
            todo.Push(s);
            while (todo.Count > 0)
            {
                var i = todo.Pop();
                n++;
                int c = i % On.W, r = i / On.W;
                void Try(int j) { if (at[j] < 0 && on(j)) { at[j] = id; todo.Push(j); } }
                if (c > 0) Try(i - 1);
                if (c < On.W - 1) Try(i + 1);
                if (r > 0) Try(i - On.W);
                if (r < On.H - 1) Try(i + On.W);
            }
            sizes.Add(n);
        }
        label = at;
        return sizes;
    }

    /// <summary>The place furthest from any edge, and how far that is.</summary>
    public (double X, double Y, double Room) Deepest()
    {
        var best = 0;
        for (var i = 1; i < V.Length; i++) if (V[i] > V[best]) best = i;
        return (On.Px(best % On.W), On.Py(best / On.W), V[best]);
    }

    /// <summary>The distance at a point (outside the grid: far outside the shape).</summary>
    public double At(double x, double y)
    {
        double c = (x - On.X) / On.Cell, r = (y - On.Y) / On.Cell;
        if (c < 0 || r < 0 || c >= On.W - 1 || r >= On.H - 1) return -1e6;
        int c0 = (int)c, r0 = (int)r;
        double u = c - c0, v = r - r0;
        var i = r0 * On.W + c0;
        return (V[i] * (1 - u) + V[i + 1] * u) * (1 - v) + (V[i + On.W] * (1 - u) + V[i + On.W + 1] * u) * v;
    }

    /// <summary>What the shape covers, or null when there is nothing.</summary>
    public (double X0, double Y0, double X1, double Y1)? Bounds()
    {
        int c0 = int.MaxValue, c1 = -1, r0 = int.MaxValue, r1 = -1;
        for (var r = 0; r < On.H; r++)
            for (var c = 0; c < On.W; c++)
                if (V[r * On.W + c] > 0) { c0 = Math.Min(c0, c); c1 = Math.Max(c1, c); r0 = Math.Min(r0, r); r1 = Math.Max(r1, r); }
        return c1 < 0 ? null : (On.Px(c0), On.Py(r0), On.Px(c1), On.Py(r1));
    }

    // ---- back to outlines -----------------------------------------------------------------------------

    /// <summary>The outlines, each with its holes; specks under <paramref name="least"/> mm² are left out.</summary>
    public List<Shape> Loops(double least = 0.3, double exact = 0.02)
    {
        int w = On.W, h = On.H;
        // The grid's own edge counts as outside, so every outline closes. A value of 0 would put two corners in one place.
        double Val(int c, int r)
        {
            if (c <= 0 || r <= 0 || c >= w - 1 || r >= h - 1) return -On.Cell;
            double v = V[r * w + c];
            return Math.Abs(v) < 1e-5 ? -1e-5 : v;
        }
        // An edge of the grid is named by its left or lower end: 2i runs right from point i, 2i + 1 runs up.
        var next = new Dictionary<int, int>();
        for (var r = 0; r + 1 < h; r++)
            for (var c = 0; c + 1 < w; c++)
            {
                double a = Val(c, r), b = Val(c + 1, r), d = Val(c + 1, r + 1), e = Val(c, r + 1);
                var code = (a > 0 ? 1 : 0) | (b > 0 ? 2 : 0) | (d > 0 ? 4 : 0) | (e > 0 ? 8 : 0);
                if (code is 0 or 15) continue;
                int i = r * w + c, low = 2 * i, right = 2 * (i + 1) + 1, high = 2 * (i + w), left = 2 * i + 1;
                // The shape is on the left of every step, so outlines run counter-clockwise and holes clockwise.
                switch (code)
                {
                    case 1: next[low] = left; break;
                    case 2: next[right] = low; break;
                    case 3: next[right] = left; break;
                    case 4: next[high] = right; break;
                    case 6: next[high] = low; break;
                    case 7: next[high] = left; break;
                    case 8: next[left] = high; break;
                    case 9: next[low] = high; break;
                    case 11: next[right] = high; break;
                    case 12: next[left] = right; break;
                    case 13: next[low] = right; break;
                    case 14: next[left] = low; break;
                    default:
                        var joined = a + b + d + e > 0;
                        if (code == 5) { if (joined) { next[low] = right; next[high] = left; } else { next[low] = left; next[high] = right; } }
                        else { if (joined) { next[right] = high; next[left] = low; } else { next[right] = low; next[left] = high; } }
                        break;
                }
            }
        (double X, double Y) Point(int edge)
        {
            int i = edge / 2, c = i % w, r = i / w;
            var up = edge % 2 == 1;
            double a = Val(c, r), b = up ? Val(c, r + 1) : Val(c + 1, r);
            var t = Math.Clamp(a / (a - b), 0.02, 0.98);
            return up ? (On.Px(c), On.Py(r) + t * On.Cell) : (On.Px(c) + t * On.Cell, On.Py(r));
        }

        var outer = new List<Shape>();
        var holes = new List<List<(double X, double Y)>>();
        while (next.Count > 0)
        {
            var start = next.Keys.First();
            var loop = new List<(double X, double Y)>();
            var at = start;
            while (next.Remove(at, out var to)) { loop.Add(Point(at)); at = to; }
            loop = Simple(loop, exact);
            if (loop.Count < 3) continue;
            var area = Solids.Area(loop);
            if (Math.Abs(area) < least) continue;
            if (area > 0) outer.Add(new(loop, new())); else { loop.Reverse(); holes.Add(loop); }
        }
        foreach (var hole in holes)
            outer.Where(s => Within(s.Outline, hole[0])).MinBy(s => Solids.Area(s.Outline))?.Holes.Add(hole);
        return outer;
    }

    static bool Within(List<(double X, double Y)> p, (double X, double Y) at)
    {
        var inside = false;
        for (int i = 0, j = p.Count - 1; i < p.Count; j = i++)
            if (p[i].Y > at.Y != p[j].Y > at.Y && at.X < (p[j].X - p[i].X) * (at.Y - p[i].Y) / (p[j].Y - p[i].Y) + p[i].X) inside = !inside;
        return inside;
    }

    /// <summary>The same closed line with fewer points, none further off than <paramref name="tol"/> mm.</summary>
    static List<(double X, double Y)> Simple(List<(double X, double Y)> p, double tol)
    {
        if (p.Count < 8) return p;
        var far = 0;
        for (var i = 1; i < p.Count; i++) if (Gap(p[i], p[0]) > Gap(p[far], p[0])) far = i;
        var keep = new bool[p.Count];
        keep[0] = keep[far] = true;
        var todo = new Stack<(int A, int B)>();
        todo.Push((0, far));
        todo.Push((far, p.Count));
        while (todo.Count > 0)
        {
            var (a, b) = todo.Pop();
            var (pa, pb) = (p[a], p[b % p.Count]);
            double dx = pb.X - pa.X, dy = pb.Y - pa.Y, len = Math.Sqrt(dx * dx + dy * dy), most = tol;
            var at = -1;
            for (var i = a + 1; i < b; i++)
            {
                var off = len < 1e-9 ? Math.Sqrt(Gap(p[i], pa)) : Math.Abs((p[i].X - pa.X) * dy - (p[i].Y - pa.Y) * dx) / len;
                if (off > most) { most = off; at = i; }
            }
            if (at < 0) continue;
            keep[at] = true;
            todo.Push((a, at));
            todo.Push((at, b));
        }
        return p.Where((_, i) => keep[i]).ToList();

        static double Gap((double X, double Y) a, (double X, double Y) b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
    }

    // ---- the arithmetic -------------------------------------------------------------------------------

    /// <summary>For every cell, the square of its distance (in cells) to the nearest cell that is on.</summary>
    internal static float[] Squares(Grid g, Func<int, bool> on)
    {
        const float far = 1e12f;
        var d = new float[g.Count];
        for (var i = 0; i < d.Length; i++) d[i] = on(i) ? 0 : far;
        Parallel.For(0, g.W, c => Line(d, c, g.W, g.H));
        Parallel.For(0, g.H, r => Line(d, r * g.W, 1, g.W));
        return d;
    }

    /// <summary>One row or column: the lowest of the parabolas standing on each cell (Felzenszwalb and Huttenlocher).</summary>
    static void Line(float[] d, int start, int step, int n)
    {
        var f = new double[n];
        for (var i = 0; i < n; i++) f[i] = d[start + i * step];
        var v = new int[n];
        var z = new double[n + 1];
        var k = 0;
        z[0] = double.NegativeInfinity;
        z[1] = double.PositiveInfinity;
        for (var q = 1; q < n; q++)
        {
            double s;
            while (true)
            {
                s = (f[q] + (double)q * q - f[v[k]] - (double)v[k] * v[k]) / (2.0 * (q - v[k]));
                if (s > z[k] || k == 0) break;
                k--;
            }
            if (s <= z[k]) { v[k] = q; z[k + 1] = double.PositiveInfinity; continue; }
            v[++k] = q;
            z[k] = s;
            z[k + 1] = double.PositiveInfinity;
        }
        k = 0;
        for (var q = 0; q < n; q++)
        {
            while (z[k + 1] < q) k++;
            d[start + q * step] = (float)Math.Min(1e12, (double)(q - v[k]) * (q - v[k]) + f[v[k]]);
        }
    }

    internal static float[] Blur(float[] v, int w, int h, double sigma)
    {
        var r = (int)Math.Ceiling(sigma * 2.5);
        var k = Enumerable.Range(-r, 2 * r + 1).Select(i => (float)Math.Exp(-i * i / (2 * sigma * sigma))).ToArray();
        var sum = k.Sum();
        for (var i = 0; i < k.Length; i++) k[i] /= sum;
        var a = new float[v.Length];
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                float s = 0;
                for (var i = -r; i <= r; i++) s += k[i + r] * v[y * w + Math.Clamp(x + i, 0, w - 1)];
                a[y * w + x] = s;
            }
        });
        var b = new float[v.Length];
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                float s = 0;
                for (var i = -r; i <= r; i++) s += k[i + r] * a[Math.Clamp(y + i, 0, h - 1) * w + x];
                b[y * w + x] = s;
            }
        });
        return b;
    }
}

public static class FieldSolids
{
    /// <summary>The shape stood up from z0 to z1.</summary>
    public static Mesh Raise(this Mesh m, Field f, double z0, double z1, double least = 0.3)
    {
        foreach (var s in f.Loops(least)) m.Upright(s.Outline, s.Holes, z0, z1);
        return m;
    }

    /// <summary>The model moved.</summary>
    public static Mesh Shifted(this Mesh m, double dx, double dy, double dz = 0) => m.Turned((x, y, z) => (x + dx, y + dy, z + dz));

    /// <summary>The model with every corner put somewhere else; the map must not mirror it.</summary>
    public static Mesh Turned(this Mesh m, Func<double, double, double, (double, double, double)> f)
    {
        var r = new Mesh();
        foreach (var t in m.Faces) r.Triangle(f(t[0].X, t[0].Y, t[0].Z), f(t[1].X, t[1].Y, t[1].Z), f(t[2].X, t[2].Y, t[2].Z));
        return r;
    }
}
