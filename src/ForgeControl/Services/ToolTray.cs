namespace ForgeControl.Services;

/// <summary>
/// A tray with a pocket in the shape of a tool, from a photo of the tool lying on a sheet of paper. The sheet's four
/// corners give the size and straighten the photo; nothing else is measured, so the whole sheet has to be in it.
/// </summary>
public static class ToolTray
{
    /// <summary>The tool's outline in mm, lengthways, and its size.</summary>
    public sealed record Tool(Field Outline, double Long, double Across);

    /// <param name="Room">The gap round the tool.</param>
    /// <param name="Deep">How deep the tool sits.</param>
    /// <param name="Gridfinity">A Gridfinity bin; otherwise a plain block.</param>
    /// <param name="Notches">Round cut-outs beside the tool, to get a finger under it.</param>
    public sealed record Spec(double Room = 0.8, double Deep = 15, bool Gridfinity = true, bool Notches = true);

    public static readonly (string Text, string Tag)[] Papers = [("Letter (8.5 × 11 in)", "letter"), ("A4", "a4"), ("Legal (8.5 × 14 in)", "legal"), ("A3", "a3")];
    static (double W, double H) Size(string paper) => paper switch { "a4" => (210, 297), "legal" => (215.9, 355.6), "a3" => (297, 420), _ => (215.9, 279.4) };

    const double Cell = 0.3;

    // ---- from the photo ------------------------------------------------------------------------------------

    /// <param name="pick">How readily something counts as the tool, 0 to 100: higher takes in paler parts, and shadows.</param>
    public static Tool Read(string file, string paper, double pick)
    {
        if (!System.IO.File.Exists(file)) throw new InvalidOperationException("That photo isn't there any more. Choose it again.");
        var pic = Lithophane.Load(file);
        return Read(new PictureColors.Image(pic.Pixels, pic.Width, pic.Height), paper, pick);
    }

    public static Tool Read(PictureColors.Image photo, string paper, double pick)
    {
        var corners = Sheet(photo);
        var (pw, ph) = Size(paper);
        double Len(int a, int b) => Math.Sqrt(Math.Pow(corners[a].X - corners[b].X, 2) + Math.Pow(corners[a].Y - corners[b].Y, 2));
        // The corners go round from one; the sheet's long side is the longer pair.
        if (Len(0, 1) + Len(2, 3) > Len(1, 2) + Len(3, 0)) (pw, ph) = (ph, pw);
        var map = Straighten([(0, ph), (pw, ph), (pw, 0), (0, 0)], corners);
        var g = new Field.Grid(0, 0, (int)(pw / Cell) + 1, (int)(ph / Cell) + 1, Cell);

        // The sheet seen from straight above: how light each spot is and how colorful.
        var light = new float[g.Count];
        var color = new float[g.Count];
        Parallel.For(0, g.H, r =>
        {
            for (var c = 0; c < g.W; c++)
            {
                var (x, y) = map(g.Px(c), g.Py(r));
                var (red, green, blue) = Sample(photo, x, y);
                var i = r * g.W + c;
                light[i] = (float)(0.299 * red + 0.587 * green + 0.114 * blue);
                double hi = Math.Max(red, Math.Max(green, blue)), lo = Math.Min(red, Math.Min(green, blue));
                color[i] = (float)((hi - lo) / Math.Max(40, hi));
            }
        });
        light = Field.Blur(light, g.W, g.H, 1);
        color = Field.Blur(color, g.W, g.H, 1.5);

        // The room's light falls unevenly on the paper: fit a smooth surface to the paper itself and measure from that.
        const double edge = 5;
        bool Edge(int i) => g.Px(i % g.W) is var x && (x < edge || x > pw - edge) || g.Py(i / g.W) is var y && (y < edge || y > ph - edge);
        var (paperLight, tint) = Paper(light, color, g, Edge);
        double t = Math.Clamp(pick, 0, 100) / 100, below = 0.50 + 0.38 * t, more = 0.36 - 0.24 * t;
        var tool = Field.FromMask(g, i => !Edge(i) && (light[i] < below * paperLight(i) || color[i] - tint > more));
        // Shiny spots and thin gaps closed, stray specks dropped, and the biggest thing kept with anything close to it.
        tool = tool.Grow(1.8).Again().Grow(-1.8).Again();
        tool = Field.FromMask(g, tool.Filled(i => tool.V[i] > 0));
        tool = tool.Grow(-0.6).Again().Grow(0.6).Again();
        var pieces = tool.Pieces(i => tool.V[i] > 0, out var label);
        if (pieces.Count == 0 || pieces.Max() * Cell * Cell < 60)
            throw new InvalidOperationException("No tool was found on the paper. Turn up Pick up, or lay the tool on a clean white sheet.");
        var most = pieces.Max();
        if (most > g.Count * 0.7) throw new InvalidOperationException("Nearly the whole sheet counts as the tool. Turn down Pick up, or take the photo in more even light.");
        tool = Field.FromMask(g, i => label[i] >= 0 && pieces[label[i]] >= most * 0.12);

        // Turned so it lies along X, in the smallest box.
        var points = tool.Loops(5, 0.1).SelectMany(s => s.Outline).ToList();
        double best = double.MaxValue, turn = 0;
        for (var a = 0.0; a < 180; a += 0.5)
        {
            var (x0, x1, y0, y1) = Box(points, a * Math.PI / 180);
            if (x1 - x0 >= y1 - y0 && (x1 - x0) * (y1 - y0) < best) (best, turn) = ((x1 - x0) * (y1 - y0), a * Math.PI / 180);
        }
        var b = Box(points, turn);
        double L = b.X1 - b.X0, A = b.Y1 - b.Y0, cos = Math.Cos(turn), sin = Math.Sin(turn), mx = (b.X0 + b.X1) / 2, my = (b.Y0 + b.Y1) / 2;
        var flat = Field.Grid.Around(-L / 2, -A / 2, L / 2, A / 2, Cell, 30);
        var lying = Field.Of(flat, (x, y) => { double u = x + mx, v = y + my; return Math.Max(-60, tool.At(u * cos - v * sin, u * sin + v * cos)); });
        return new(lying, L, A);
    }

    static (double X0, double X1, double Y0, double Y1) Box(List<(double X, double Y)> p, double turn)
    {
        double c = Math.Cos(turn), s = Math.Sin(turn), x0 = 1e9, x1 = -1e9, y0 = 1e9, y1 = -1e9;
        foreach (var (x, y) in p)
        {
            double u = x * c + y * s, v = y * c - x * s;
            x0 = Math.Min(x0, u); x1 = Math.Max(x1, u); y0 = Math.Min(y0, v); y1 = Math.Max(y1, v);
        }
        return (x0, x1, y0, y1);
    }

    static (double R, double G, double B) Sample(PictureColors.Image p, double x, double y)
    {
        x = Math.Clamp(x, 0, p.Width - 1.001);
        y = Math.Clamp(y, 0, p.Height - 1.001);
        int x0 = (int)x, y0 = (int)y;
        double u = x - x0, v = y - y0;
        double At(int k)
        {
            var i = (y0 * p.Width + x0) * 4 + k;
            int dx = x0 + 1 < p.Width ? 4 : 0, dy = y0 + 1 < p.Height ? p.Width * 4 : 0;
            return (p.Bgra[i] * (1 - u) + p.Bgra[i + dx] * u) * (1 - v) + (p.Bgra[i + dy] * (1 - u) + p.Bgra[i + dx + dy] * u) * v;
        }
        return (At(2), At(1), At(0));
    }

    /// <summary>How light the bare paper is at every spot, and how colorful the light makes it.</summary>
    static (Func<int, double> Light, double Tint) Paper(float[] light, float[] color, Field.Grid g, Func<int, bool> edge)
    {
        // Start from the lighter half, then twice keep only what is close to the surface found.
        var spots = new List<int>();
        for (var r = 4; r < g.H; r += 9) for (var c = 4; c < g.W; c += 9) if (r * g.W + c is var i && !edge(i)) spots.Add(i);
        var sorted = spots.Select(i => light[i]).Order().ToList();
        double high = sorted[(int)(sorted.Count * 0.9)];
        var keep = spots.Where(i => light[i] > high * 0.72).ToList();
        var k = new double[6];
        double[] Terms(int i) { double x = (double)(i % g.W) / g.W - 0.5, y = (double)(i / g.W) / g.H - 0.5; return [1, x, y, x * x, y * y, x * y]; }
        double Surface(int i) { var t = Terms(i); double s = 0; for (var j = 0; j < 6; j++) s += t[j] * k[j]; return s; }
        for (var round = 0; round < 3 && keep.Count > 60; round++)
        {
            var a = new double[6, 7];
            foreach (var i in keep)
            {
                var t = Terms(i);
                for (var p = 0; p < 6; p++) { for (var q = 0; q < 6; q++) a[p, q] += t[p] * t[q]; a[p, 6] += t[p] * light[i]; }
            }
            for (var p = 0; p < 6; p++) a[p, p] += 1e-3;
            k = Solve(a);
            keep = spots.Where(i => Math.Abs(light[i] - Surface(i)) < 0.10 * Surface(i)).ToList();
        }
        var tint = keep.Count > 0 ? keep.Select(i => (double)color[i]).Order().ElementAt(keep.Count / 2) : 0;
        return (i => Math.Clamp(Surface(i), high * 0.5, high * 1.3), tint);
    }

    // ---- the sheet's corners ------------------------------------------------------------------------------

    /// <summary>The sheet's four corners in the photo, going round from the one nearest the photo's top left.</summary>
    internal static (double X, double Y)[] Sheet(PictureColors.Image photo)
    {
        var by = Math.Min(1, 900.0 / Math.Max(photo.Width, photo.Height));
        var img = PictureShapes.Sized(photo, by);
        int w = img.Width, h = img.Height, n = w * h;
        var light = new float[n];
        for (var i = 0; i < n; i++)
        {
            double b = img.Bgra[i * 4], gr = img.Bgra[i * 4 + 1], r = img.Bgra[i * 4 + 2], hi = Math.Max(r, Math.Max(gr, b)), lo = Math.Min(r, Math.Min(gr, b));
            // Paper is light and has no color: a pale wood table is told apart by its color.
            light[i] = (float)(0.299 * r + 0.587 * gr + 0.114 * b - 0.9 * Math.Max(0, hi - lo - 18));
        }
        light = Field.Blur(light, w, h, 1.5);
        // The split between light and dark that parts them best.
        var count = new double[256];
        foreach (var v in light) count[(int)Math.Clamp(v, 0, 255)]++;
        double sum = 0, low = 0, sLow = 0, best = -1;
        for (var v = 0; v < 256; v++) sum += v * count[v];
        var cut = 128;
        for (var v = 0; v < 255; v++)
        {
            low += count[v];
            sLow += v * count[v];
            if (low == 0 || low == n) continue;
            var split = low * (n - low) * Math.Pow(sLow / low - (sum - sLow) / (n - low), 2);
            if (split > best) (best, cut) = (split, v);
        }
        var g = new Field.Grid(0, 0, w, h, 1);
        InvalidOperationException Lost() => new("The paper's four corners can't be made out. Lay the sheet flat on something darker, with all four corners in the photo and the tool well inside it.");
        // The cut can fall between the paper and its own shadow, or between the tool and the table: try a few.
        foreach (var at in new[] { cut, cut + 20, cut - 20, cut + 40, cut - 40 })
        {
            var f = new Field(g, light.Select(v => v - at).ToArray());
            var sizes = f.Pieces(i => f.V[i] > 0, out var label);
            if (sizes.Count == 0) continue;
            var big = sizes.IndexOf(sizes.Max());
            var filled = f.Filled(i => label[i] == big);
            var area = 0;
            var rim = new List<(double X, double Y)>();
            for (var y = 0; y < h; y++)
                for (var x = 0; x < w; x++)
                {
                    if (!filled(y * w + x)) continue;
                    area++;
                    if (x == 0 || y == 0 || x == w - 1 || y == h - 1 || !filled(y * w + x - 1) || !filled(y * w + x + 1) || !filled((y - 1) * w + x) || !filled((y + 1) * w + x)) rim.Add((x, y));
                }
            if (area < n * 0.12) continue;
            var quad = Quad(Hull(rim));
            if (quad == null) continue;
            quad = Sharpen(quad, rim);
            var size = Math.Abs(Solids.Area(quad));
            // A sheet fills its four corners; a sheet that runs out of the photo has its edge on the photo's edge.
            var cutOff = rim.Count(p => p.X < 1 || p.Y < 1 || p.X > w - 2 || p.Y > h - 2);
            if (area < size * 0.96 || area > size * 1.04 || cutOff > rim.Count * 0.06) continue;
            // From the top left corner, clockwise in the photo.
            if (Solids.Area(quad) < 0) quad.Reverse();
            var first = Enumerable.Range(0, 4).MinBy(i => quad[i].X + quad[i].Y);
            return Enumerable.Range(0, 4).Select(i => quad[(first + i) % 4]).Select(p => ((p.X + 0.5) / by - 0.5, (p.Y + 0.5) / by - 0.5)).ToArray();
        }
        throw Lost();
    }

    static List<(double X, double Y)> Hull(List<(double X, double Y)> p)
    {
        var s = p.OrderBy(v => v.X).ThenBy(v => v.Y).ToList();
        List<(double X, double Y)> Half(IEnumerable<(double X, double Y)> pts)
        {
            var r = new List<(double X, double Y)>();
            foreach (var v in pts)
            {
                while (r.Count > 1 && (r[^1].X - r[^2].X) * (v.Y - r[^2].Y) - (r[^1].Y - r[^2].Y) * (v.X - r[^2].X) <= 0) r.RemoveAt(r.Count - 1);
                r.Add(v);
            }
            r.RemoveAt(r.Count - 1);
            return r;
        }
        return [.. Half(s), .. Half(s.AsEnumerable().Reverse())];
    }

    /// <summary>The hull with corners dropped, the one that matters least first, until four are left.</summary>
    static List<(double X, double Y)>? Quad(List<(double X, double Y)> p)
    {
        if (p.Count < 4) return null;
        var q = p.ToList();
        while (q.Count > 4)
        {
            var (at, least) = (0, double.MaxValue);
            for (var i = 0; i < q.Count; i++)
            {
                var a = Math.Abs(Solids.Area([q[(i + q.Count - 1) % q.Count], q[i], q[(i + 1) % q.Count]]));
                if (a < least) (at, least) = (i, a);
            }
            q.RemoveAt(at);
        }
        return q;
    }

    /// <summary>Each side as the line through its own edge points, and the corners where those lines meet.</summary>
    static List<(double X, double Y)> Sharpen(List<(double X, double Y)> q, List<(double X, double Y)> rim)
    {
        for (var round = 0; round < 3; round++)
        {
            var lines = new List<(double A, double B, double C)>();
            for (var i = 0; i < 4; i++)
            {
                var (a, b) = (q[i], q[(i + 1) % 4]);
                double dx = b.X - a.X, dy = b.Y - a.Y, len = Math.Sqrt(dx * dx + dy * dy);
                if (len < 10) return q;
                // Not the ends: a curled corner would bend the line.
                var near = rim.Where(p =>
                {
                    double t = ((p.X - a.X) * dx + (p.Y - a.Y) * dy) / len / len, off = Math.Abs((p.X - a.X) * dy - (p.Y - a.Y) * dx) / len;
                    return t is > 0.08 and < 0.92 && off < (round == 0 ? 8 : 3);
                }).ToList();
                if (near.Count < 10) return q;
                double mx = near.Average(p => p.X), my = near.Average(p => p.Y), xx = 0, xy = 0, yy = 0;
                foreach (var (x, y) in near) { xx += (x - mx) * (x - mx); xy += (x - mx) * (y - my); yy += (y - my) * (y - my); }
                var turn = 0.5 * Math.Atan2(2 * xy, xx - yy);
                double na = -Math.Sin(turn), nb = Math.Cos(turn);
                lines.Add((na, nb, na * mx + nb * my));
            }
            var r = new List<(double X, double Y)>();
            for (var i = 0; i < 4; i++)
            {
                var (l, k) = (lines[(i + 3) % 4], lines[i]);
                var d = l.A * k.B - l.B * k.A;
                if (Math.Abs(d) < 0.2) return q;
                r.Add(((l.C * k.B - l.B * k.C) / d, (l.A * k.C - l.C * k.A) / d));
            }
            q = r;
        }
        return q;
    }

    /// <summary>From a place on the sheet in mm to the pixel in the photo it is seen at.</summary>
    internal static Func<double, double, (double X, double Y)> Straighten((double X, double Y)[] sheet, (double X, double Y)[] photo)
    {
        var a = new double[8, 9];
        for (var i = 0; i < 4; i++)
        {
            var ((x, y), (u, v)) = (sheet[i], photo[i]);
            double[] p = [x, y, 1, 0, 0, 0, -u * x, -u * y, u], q = [0, 0, 0, x, y, 1, -v * x, -v * y, v];
            for (var j = 0; j < 9; j++) (a[2 * i, j], a[2 * i + 1, j]) = (p[j], q[j]);
        }
        var h = Solve(a);
        return (x, y) => { var d = h[6] * x + h[7] * y + 1; return ((h[0] * x + h[1] * y + h[2]) / d, (h[3] * x + h[4] * y + h[5]) / d); };
    }

    static double[] Solve(double[,] a)
    {
        var n = a.GetLength(0);
        for (var c = 0; c < n; c++)
        {
            var p = Enumerable.Range(c, n - c).MaxBy(r => Math.Abs(a[r, c]));
            if (p != c) for (var j = c; j <= n; j++) (a[c, j], a[p, j]) = (a[p, j], a[c, j]);
            for (var r = 0; r < n; r++)
            {
                if (r == c || a[c, c] == 0) continue;
                var f = a[r, c] / a[c, c];
                for (var j = c; j <= n; j++) a[r, j] -= f * a[c, j];
            }
        }
        return Enumerable.Range(0, n).Select(i => a[i, i] == 0 ? 0 : a[i, n] / a[i, i]).ToArray();
    }

    // ---- the tray ---------------------------------------------------------------------------------------------

    public static (List<GeneratedPart> Parts, string Note) Make(Tool tool, Spec s)
    {
        if (s.Deep is < 3 or > 80) throw new InvalidOperationException("The tool sits 3 to 80 mm deep.");
        double finger = Math.Min(11, tool.Long * 0.15), extra = s.Notches ? finger * 0.75 : 0;
        double needX = tool.Long + 2 * s.Room, needY = tool.Across + 2 * (s.Room + extra);
        var size = $"The tool measures {tool.Long:0} × {tool.Across:0} mm: check that with a ruler.";
        const double skin = 1.2;    // the least plastic round the pocket, on top of the bin's own wall
        if (s.Gridfinity)
        {
            // The inside of a bin at its rim is 2.6 mm in from its outside; the pocket stays inside that.
            int nx = (int)Math.Ceiling((needX + 2 * (2.6 + skin) + Organizers.Play) / Organizers.Pitch), ny = (int)Math.Ceiling((needY + 2 * (2.6 + skin) + Organizers.Play) / Organizers.Pitch);
            if (nx > 5 || ny > 5) throw new InvalidOperationException($"{size} That needs a bin of {nx} × {ny} squares, and 5 × 5 is the most that fits the bed.");
            const double bottom = 7;
            var high = Math.Max(2, (int)Math.Ceiling((s.Deep + bottom + 2.8) / Organizers.Step));
            double W = nx * Organizers.Pitch - Organizers.Play, D = ny * Organizers.Pitch - Organizers.Play, top = high * Organizers.Step - 2.6;
            var bin = Organizers.Bin(new(nx, ny, high))[0].Mesh;
            var (block, pocket) = Cut(tool, s, finger, W, D, 1.0, 2.8);
            bin.Raise(block, 6, top - s.Deep, 5).Raise(block.Cut(pocket), top - s.Deep, top, 5);
            return (new() { new("tool bin", bin) }, $"{size} A {nx} × {ny} bin, {high} steps tall.");
        }
        double w = needX + 10, d = needY + 10;
        if (w > 240 || d > 240) throw new InvalidOperationException($"{size} That is too long for the bed (240 mm).");
        var (plain, hole) = Cut(tool, s, finger, w, d, 0, 4);
        return (new() { new("tool tray", new Mesh().Raise(plain, 0, 2.4, 5).Raise(plain.Cut(hole), 2.4, 2.4 + s.Deep, 5)) }, $"{size} The tray is {w:0} × {d:0} mm.");
    }

    /// <summary>The block that fills the tray, and the pocket in it, both from the front left corner.</summary>
    static (Field Block, Field Pocket) Cut(Tool tool, Spec s, double finger, double w, double d, double inset, double round)
    {
        var g = Field.Grid.Around(0, 0, w, d, Math.Max(0.2, Field.Grid.CellFor(Math.Max(w, d))));
        var block = Field.Of(g, Field.Rect(w / 2, d / 2, w - 2 * inset, d - 2 * inset, round));
        var pocket = Field.Of(g, (x, y) => tool.Outline.At(x - w / 2, y - d / 2) + s.Room).Soften(0.8);
        if (s.Notches)
        {
            // Beside the middle of the tool, one on each side, where its edge is there.
            double y0 = 0, y1 = 0;
            for (var y = -tool.Across / 2; y <= tool.Across / 2; y += 0.5) if (tool.Outline.At(0, y) > 0) { y0 = Math.Min(y0, y); y1 = Math.Max(y1, y); }
            pocket = pocket.Join(Field.Of(g, (x, y) => Math.Max(Field.Disc(w / 2, d / 2 + y0, finger)(x, y), Field.Disc(w / 2, d / 2 + y1, finger)(x, y))));
            pocket = pocket.Soften(1.5);
        }
        return (block, pocket.Keep(block.Grow(-1.2)));
    }
}
