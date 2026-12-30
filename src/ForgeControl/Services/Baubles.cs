namespace ForgeControl.Services;

/// <summary>
/// Round, hollow baubles with raised patterns and a name round the middle. They print standing on their cap: from there
/// the shoulders lean out no faster than prints without supports, and the hollow closes the same way. A bar across the
/// hole in the cap holds the ribbon. Sizes in mm.
/// </summary>
public static class Baubles
{
    public static readonly (string Text, string Tag)[] Shapes = [("Ball", "ball"), ("Teardrop", "drop"), ("Onion with a point", "onion"), ("Lantern", "lantern")];
    public static readonly (string Text, string Tag)[] Patterns =
        [("Snowflakes", "snowflakes"), ("Christmas sweater", "sweater"), ("Swirl", "swirl"), ("Quilted", "quilted"), ("Stars", "stars"), ("Cut like a gem", "gem")];

    public sealed record Spec(string Shape = "ball", string Pattern = "snowflakes", string Name = "", string Font = "Segoe UI", double Wide = 70, int Colors = 3);

    const double Lean = 1.15, Wall = 1.6, Raise = 0.8, CapHigh = 7, Hole = 4.6;

    /// <summary>The width at t (0 the bottom as it hangs, 1 at the cap), and how tall it is for its width.</summary>
    static (double High, Func<double, double> At) Outline(string shape) => shape switch
    {
        "drop" => (1.42, t => t < 0.62 ? Math.Pow(Math.Sin(Math.PI / 2 * t / 0.62), 1.25) : Math.Cos(Math.PI / 2 * (t - 0.62) / 0.40)),
        "onion" => (1.36, t => t < 0.30 ? 0.05 + 0.33 * Math.Pow(t / 0.30, 2.2) : Math.Sqrt(Math.Max(0, 1 - Math.Pow((t - 0.64) / 0.368, 2)))),
        "lantern" => (1.25, t => t < 0.2 ? 0.12 + 0.80 * Math.Sin(Math.PI / 2 * t / 0.2) : t < 0.74 ? 0.92 + 0.08 * Math.Sin(Math.PI * (t - 0.2) / 0.54) : 0.92 - 0.9 * (t - 0.74) / 0.26),
        _ => (1.0, t => Math.Sqrt(Math.Max(0, 1 - (2 * t - 1) * (2 * t - 1)))),
    };

    public static Signs.Made Make(Spec s)
    {
        if (s.Wide is < 45 or > 120) throw new InvalidOperationException("A bauble is 45 to 120 mm wide.");
        var name = (s.Name ?? "").Trim();
        double half = s.Wide / 2, neck = Math.Max(7.4, half * 0.24);
        var (tall, at) = Outline(s.Shape);
        double high = s.Wide * tall;

        // ---- the outline, as it hangs: z 0 is the bottom, the cap on top ----
        const double dz = 0.4;
        var rows = (int)Math.Ceiling(high / dz);
        var r = Enumerable.Range(0, rows + 1).Select(j => Math.Max(j == 0 ? 0.6 : 1.2, half * at(j / (double)rows))).ToList();
        // The shoulders: from the cap down, never out faster than it prints.
        var edge = neck;
        var top = rows;
        for (; top > 0 && r[top] < neck; top--) { }
        r = r.Take(top + 1).ToList();
        for (var j = top; j >= 0; j--) { r[j] = Math.Min(r[j], edge); edge = r[j] + dz * (s.Pattern == "gem" ? 0.9 : Lean); }
        double body = top * dz, capTop = body + CapHigh;
        for (var k = 1; k * dz <= CapHigh + 1e-6 + dz; k++) r.Add(neck - 1.3);
        var z = Enumerable.Range(0, r.Count).Select(j => Math.Min(j * dz, capTop)).ToArray();
        double R(double h) { var u = Math.Clamp(h / dz, 0, top); var j = Math.Min((int)u, top - 1); return r[j] + (r[j + 1] - r[j]) * (u - j); }
        var widest = Enumerable.Range(0, top).MaxBy(j => r[j]);
        var belly = s.Shape == "lantern" ? body * 0.47 : widest * dz;
        if (s.Shape == "ball") belly = Math.Min(belly, body * 0.52);

        // ---- the name's size and band ----
        double round = 2 * Math.PI * R(belly), cap = 0, bandHalf = 0, wordW = 0;
        var times = 0;
        if (name.Length > 0)
        {
            var (w, h) = TextMesh.Measure(name, 10, s.Font);
            cap = Math.Min(s.Wide * 0.19, 10 * round * 0.62 / w);
            if (h * cap / 10 > s.Wide * 0.27) cap = 10 * s.Wide * 0.27 / h;
            if (cap < 4) throw new InvalidOperationException("The name is too long for this bauble. Make it bigger, or the name shorter.");
            (wordW, bandHalf) = (w * cap / 10, h * cap / 20 + 2.4);
            times = Math.Max(1, (int)Math.Floor(round / (wordW + cap * 1.9)));
        }

        // ---- the body ----
        const int n = 360;
        double Gem(double a, double h)
        {
            if (s.Pattern != "gem") return 0;
            // Flat triangles between rings of corners, every other ring turned half a corner.
            const int sides = 14;
            double step = s.Wide * 0.15, from = bandHalf, d = (Math.Abs(h - belly) - from) / step;
            if (d < 0) return 0;
            var side = Math.Sign(h - belly);
            int ring = (int)d;
            double up = d - ring, u = a / (2 * Math.PI / sides) + (ring & 1) * 0.5;
            (double X, double Y) Corner(double at, int k) { var q = Math.Clamp(belly + side * (from + k * step), 0, body); var b = (at - (ring & 1) * 0.5) * 2 * Math.PI / sides; return (R(q) * Math.Cos(b), R(q) * Math.Sin(b)); }
            // The triangle the spot is in: two corners on one ring, one on the other.
            double f = u - Math.Floor(u), n0 = Math.Floor(u);
            ((double X, double Y) P, double W)[] t;
            if (f >= up * 0.5 && f <= 1 - up * 0.5) t = [(Corner(n0, ring), 1 - up - (f - up * 0.5)), (Corner(n0 + 1, ring), f - up * 0.5), (Corner(n0 + 0.5, ring + 1), up)];
            else
            {
                var m = f < 0.5 ? n0 : n0 + 1;
                var w = u - (m - 0.5) - (1 - up) * 0.5;
                t = [(Corner(m, ring), 1 - up), (Corner(m - 0.5, ring + 1), up - w), (Corner(m + 0.5, ring + 1), w)];
            }
            double x = t.Sum(q => q.P.X * q.W), y = t.Sum(q => q.P.Y * q.W);
            var deep = 1 - Math.Sqrt(x * x + y * y) / Math.Max(1, R(h));
            var clear = bandHalf > 0 ? Math.Clamp((Math.Abs(h - belly) - bandHalf - 0.8) / 1.5, 0, 1) : 1;
            return Math.Clamp(deep, -0.02, 0.16) * clear * Math.Clamp((body - h) / 3, 0, 1);
        }
        double Outer(double a, int j) => j > top ? r[j] : r[j] * (1 - Gem(a, z[j]));
        // The hollow: a wall in from the outline, closing toward the bottom no faster than it prints.
        var inner = new double[r.Count];
        var floor = 0;
        for (var j = r.Count - 1; j >= 0; j--)
        {
            double slope = j > 0 && j < top ? (r[j + 1] - r[j - 1]) / (2 * dz) : 0, wall = Wall * Math.Min(2.4, Math.Sqrt(1 + slope * slope)) + (s.Pattern == "gem" && j <= top ? r[j] * 0.07 : 0);
            inner[j] = j >= top - 2 ? Hole : Math.Max(0, r[j] - wall);
        }
        // From the top row of the print (the bottom as it hangs) back: it may only be as wide as the row above it allows.
        inner[0] = 0;
        for (var j = 1; j < top - 2; j++) inner[j] = Math.Min(inner[j], inner[j - 1] + dz * 1.0);
        while (floor + 1 < r.Count && inner[floor + 1] < 0.8) floor++;
        var zi = z.Skip(floor + 1).ToArray();
        var parts = new List<GeneratedPart>();
        var ball = new Mesh().Radial(n, z, Outer, zi, (_, k) => inner[floor + 1 + k]);
        ball.Box(-Hole - 0.6, -1.3, capTop - 2.4, Hole + 0.6, 1.3, capTop);
        parts.Add(new("bauble", ball, 1));

        // ---- the pattern and the name: drawn flat, wrapped round ----
        var full = 2 * Math.PI * half;
        var cell = Math.Max(0.16, full / 1700);
        var across = (int)Math.Round(full / cell);
        var g = new Field.Grid(-full / 2, 0, across + 1, (int)(body / cell), full / across);
        var words = new bool[g.Count];
        for (var t = 0; t < times; t++)
        {
            var (on, w, h) = TextMesh.Mask(name, cap, s.Font, g.Cell);
            // The grid is as wide as the widest place; at the name it may be a little less.
            var middle = full * ((t + 0.5) / times - 0.5) + (times % 2 == 0 ? full / times / 2 : 0);
            int r0 = (int)Math.Round((belly - g.Y) / g.Cell - h / 2.0);
            var k = R(belly) / half;
            int wide = (int)(w / k);
            for (var y = 0; y < h; y++)
                for (var x = 0; x < wide; x++)
                {
                    var c = (int)Math.Round((middle - g.X) / g.Cell - wide / 2.0) + x;
                    if (y + r0 < 0 || y + r0 >= g.H || !on[y * w + Math.Min(w - 1, (int)(x * k))]) continue;
                    words[(y + r0) * g.W + ((c % (g.W - 1)) + g.W - 1) % (g.W - 1)] = true;
                }
        }
        var art = Field.FromMask(g, i => words[i], 0.6);
        art = art.Join(Pattern(s, g, half, body, belly, bandHalf, R, times, wordW));
        // Nothing on the last bit under the cap or right at the point, where it would be too fine.
        art = art.Keep(Field.Of(g, (_, y) => Math.Min(body - 1.5 - y, Math.Min(y - 1, (R(y) - Math.Min(9, half * 0.3)) * 1.0))));
        float[] outside = new float[g.Count], inside = new float[g.Count];
        for (var row = 0; row < g.H; row++)
            for (var c = 0; c < g.W; c++)
            {
                double h = g.Py(row), a = g.Px(c) / half;
                var here = R(h) * (1 - Gem(a - Math.PI / 2, h));
                // Its lower side as it prints leans out instead of jumping out.
                var up = Math.Clamp(art.V[row * g.W + c] * 1.6 + 0.25, 0.25, 1) * Raise;
                (outside[row * g.W + c], inside[row * g.W + c]) = ((float)(here + up), (float)(here - 0.7));
            }
        var wrap = new Mesh().Drape(art, outside, inside, 0.02).Turned((x, y, d) => (d * Math.Sin(x / half), -d * Math.Cos(x / half), y));
        if (wrap.Triangles > 0) parts.Add(new("pattern", Outward(wrap), s.Colors >= 2 ? 2 : 1));

        // ---- the cap ----
        var ribs = (int)(neck * 2.6);
        var capZ = new[] { body - 0.4, body + 1.2, body + 1.2, capTop - 0.6, capTop };
        parts.Add(new("cap", new Mesh().Radial(288, capZ, (a, j) => j switch { 0 or 1 => neck + 0.9, 4 => neck - 0.3, _ => neck + 0.32 * Math.Cos(a * ribs) }, capZ, (_, _) => neck - 1.7), s.Colors >= 3 ? 3 : 1));

        // As it prints: standing on its cap.
        parts = parts.Select(p => p with { Mesh = Flip(p.Mesh, capTop) }).ToList();
        if (s.Colors <= 1) parts = [new("bauble", parts.Skip(1).Aggregate(parts[0].Mesh, (m, p) => m.Merge(p.Mesh)), 1)];
        var full2 = 2 * parts.SelectMany(p => p.Mesh.Faces).SelectMany(f => f).Max(v => (double)v.X);
        return new(parts, [new(0xB3, 0x20, 0x2A), new(0xF4, 0xF4, 0xF0), new(0xE8, 0xA9, 0x3A)], full2, capTop, "Prints standing on its cap. Tie the ribbon round the bar inside it.");
    }

    /// <summary>Upside down, and turned, not mirrored: from how it prints to how it hangs, and back.</summary>
    public static Mesh Flip(Mesh m, double high) => m.Turned((x, y, z) => (x, -y, high - z));
    public static List<GeneratedPart> Hanging(List<GeneratedPart> parts)
    {
        var high = parts.SelectMany(p => p.Mesh.Faces).SelectMany(f => f).Max(v => (double)v.Z);
        return parts.Select(p => p with { Mesh = Flip(p.Mesh, high) }).ToList();
    }

    /// <summary>With its skin facing out, whichever way the wrapping turned it.</summary>
    static Mesh Outward(Mesh m)
    {
        double volume = 0;
        foreach (var t in m.Faces)
            volume += t[0].X * (double)(t[1].Y * t[2].Z - t[1].Z * t[2].Y) - t[0].Y * (double)(t[1].X * t[2].Z - t[1].Z * t[2].X) + t[0].Z * (double)(t[1].X * t[2].Y - t[1].Y * t[2].X);
        if (volume >= 0) return m;
        var made = new Mesh();
        foreach (var t in m.Faces) made.Triangle((t[0].X, t[0].Y, t[0].Z), (t[2].X, t[2].Y, t[2].Z), (t[1].X, t[1].Y, t[1].Z));
        return made;
    }

    static Field Pattern(Spec s, Field.Grid g, double half, double body, double belly, double band, Func<double, double> R, int times, double wordW)
    {
        double full = 2 * Math.PI * half, size = s.Wide / 70;
        static double Mod(double a, double n) => a - n * Math.Floor(a / n);
        double Clear(double y) => band > 0 ? Math.Abs(y - belly) - band : 99;
        var v = new float[g.Count];
        Array.Fill(v, -9f);
        void Fill(Func<double, double, double> f) => Parallel.For(0, g.H, r => { for (var c = 0; c < g.W; c++) { var i = r * g.W + c; v[i] = Math.Max(v[i], (float)f(g.Px(c), g.Py(r))); } });
        double Slope(double y) { var d = R(Math.Min(body, y + 1)) - R(Math.Max(0, y - 1)); return Math.Sqrt(1 + d * d / 4); }
        // Things set in rows round it, each drawn as wide as it is tall where it sits.
        void Set(double y0, double room, double gap, bool shift, Func<double, double, int, double> thing)
        {
            double k = R(y0) / half, around = full * k, lean = Slope(y0);
            var count = (int)Math.Floor(around / (2 * room + gap));
            if (count < 3 || y0 - room / lean < 1 || y0 + room / lean > body - 1 || R(y0) < 12) return;
            Fill((x, y) =>
            {
                if (Math.Abs(y - y0) * lean > room + 0.5) return -9;
                double at = Mod(x / full + 0.5, 1) * count + (shift ? 0.5 : 0);
                return thing((at - Math.Floor(at) - 0.5) * around / count, (y - y0) * lean, (int)Math.Floor(at));
            });
        }
        double Flake(double x, double y, double r, double wide)
        {
            double d = Math.Sqrt(x * x + y * y);
            if (d > r + 1) return -1;
            var a = Math.Atan2(x, y);
            a -= Math.Round(a / (Math.PI / 3)) * (Math.PI / 3);
            double u = d * Math.Cos(a), w = Math.Abs(d * Math.Sin(a));
            return Math.Max(Field.Bar(u, w, 0, 0, r - wide, 0, wide), Math.Max(Field.Bar(u, w, r * 0.48, 0, r * 0.7, r * 0.34, wide * 0.92), r > 6 ? Field.Bar(u, w, r * 0.74, 0, r * 0.86, r * 0.19, wide * 0.85) : -1));
        }
        double StarAt(double x, double y, double r, int points, double deep)
        {
            double d = Math.Sqrt(x * x + y * y), a = Math.Abs(Mod(Math.Atan2(x, y) + Math.PI / points, 2 * Math.PI / points) - Math.PI / points);
            // The straight line from a point to the notch beside it.
            double px = d * Math.Cos(a), py = d * Math.Sin(a), nx = r * deep * Math.Cos(Math.PI / points), ny = r * deep * Math.Sin(Math.PI / points), l = Math.Sqrt((nx - r) * (nx - r) + ny * ny);
            return -((px - r) * ny + py * (r - nx)) / l;
        }

        if (band > 0)
        {
            Fill((_, y) => 0.8 - Math.Abs(Math.Abs(y - belly) - band));
            // Between one name and the next.
            double k = R(belly) / half;
            for (var t = 0; t < times; t++)
            {
                var x0 = full * (t / (double)times - 0.5) + (times % 2 == 0 ? full / times / 2 : 0);
                double rr = Math.Min(band - 2.2, (full * k / times - wordW) / 2 - 1.5);
                if (rr > 2) Fill((x, y) => { var dx = (Mod(x - x0 + full / 2, full) - full / 2) * k; return Math.Abs(dx) < rr + 1 && Math.Abs(y - belly) < rr + 1 ? s.Pattern is "stars" or "swirl" ? StarAt(dx, y - belly, rr, 5, 0.45) : Flake(dx, y - belly, rr, 0.6 * size) : -9; });
            }
        }
        // Rows above and below the band, evenly, for what comes in rows.
        IEnumerable<(double Y, double Room, int N)> Rows(double room, double gap)
        {
            foreach (var side in new[] { -1, 1 })
            {
                var d = band > 0 ? band + 0.8 + gap : 0;
                for (var i = 0; i < 12; i++)
                {
                    var k = Slope(Math.Clamp(belly + side * (d + room * 0.8), 0, body));
                    yield return (belly + side * (d + room / k), room, i);
                    d += (2 * room + gap) / k;
                }
            }
        }
        switch (s.Pattern)
        {
            case "snowflakes":
                foreach (var (y, room, i) in Rows(6.4 * size, 0.6 * size)) Set(y, room, 2.6 * size, (i & 1) == 1, (dx, dy, k) => (k & 1) == 0 ? Flake(dx, dy, room, 0.62 * size) : Math.Max(Flake(dx, dy, room * 0.62, 0.55 * size), 0));
                break;
            case "stars":
                foreach (var (y, room, i) in Rows(5 * size, 0.4 * size)) Set(y, room, 3 * size, (i & 1) == 1, (dx, dy, k) => (k & 1) == 0 ? StarAt(dx, dy, room, 5, 0.45) : 1.3 * size - Math.Sqrt(dx * dx + dy * dy));
                break;
            case "sweater":
            {
                // Bands of knitting that repeat round it, so they meet.
                var n = (int)Math.Round(full / (9.5 * size));
                double[] room = [3.0 * size, 1.1 * size, 4.2 * size, 1.1 * size, 3.0 * size, 1.1 * size, 4.2 * size, 1.1 * size];
                foreach (var side in new[] { -1, 1 })
                {
                    var y0 = band > 0 ? band + 2.2 * size : -room[0];
                    for (var i = 0; i < 14; i++)
                    {
                        double h = room[i % room.Length], mid = belly + side * (y0 + h);
                        y0 += 2 * h + 1.5 * size;
                        var kind = i % 4;
                        if (mid - h < 1 || mid + h > body - 1) continue;
                        var k = R(mid) / half;
                        Fill((x, y) =>
                        {
                            if (Math.Abs(y - mid) > h) return -9;
                            double u = Mod(x / full + 0.5, 1) * n, f = u - Math.Floor(u) - 0.5, w = full * k / n, dx = f * w, dy = y - mid;
                            return kind switch
                            {
                                0 => (0.95 * size - Math.Abs(dy - (Math.Abs(f) * 4 - 1) * (h - 1.2 * size))) * 0.7,
                                2 => Math.Max(Math.Min(h - Math.Abs(dy) - Math.Abs(dx) * 2 * h / w * 1.12, Math.Abs(dy) + Math.Abs(dx) * 2 * h / w * 1.12 - h * 0.62) * 0.7, (h * 0.30 - Math.Abs(dy) - Math.Abs(dx)) * 0.7),
                                _ => Math.Min(h * 0.8 - Math.Abs(dy), 0.9 * size - Math.Abs(Mod(dx + w / 2, w / 2) - w / 4)),
                            };
                        });
                    }
                }
                break;
            }
            case "swirl":
            {
                const int n = 10;
                Fill((x, y) =>
                {
                    double u = Mod(x / full * n + (y - belly) / s.Wide * 3.0, 1) - 0.5;
                    return Math.Min((0.25 - Math.Abs(u)) * full * R(y) / half / n * 0.8, Clear(y) - 1.8);
                });
                break;
            }
            case "quilted":
            {
                const int n = 14;
                Fill((x, y) =>
                {
                    double u = x / full * n, w = (y - belly) / s.Wide * 5.2, step = full * R(y) / half / n * 0.72;
                    double a = Math.Abs(Mod(u + w + 0.5, 1) - 0.5), b = Math.Abs(Mod(u - w + 0.5, 1) - 0.5), to = Math.Sqrt(a * a + b * b);
                    return Math.Min(Math.Max(0.6 * size - Math.Min(a, b) * step, step > 3 ? 1.35 * size - to * step : -1), Clear(y) - 0.2);
                });
                break;
            }
        }
        return new Field(g, v);
    }
}
