namespace ForgeControl.Services;

/// <summary>
/// Hooks and shelf brackets that screw to a wall. They print lying on their side, so the layers run along the arm: the
/// load pulls along the plastic lines, not between them. Drawn from the side, X out from the wall and Y up it.
/// </summary>
public static class WallHooks
{
    public static readonly (string Text, string Tag)[] Kinds =
        [("Hook", "hook"), ("Coat hook, two arms", "coat"), ("Wide cradle (hose, cable)", "cradle"), ("Shelf bracket", "bracket"), ("Shelf bracket, wrought iron", "scroll"), ("Shelf bracket, honeycomb", "web")];

    /// <param name="Reach">How far it stands out from the wall.</param>
    /// <param name="Wide">Along the wall: the height it prints at.</param>
    /// <param name="Screw">The screw's thread, in mm.</param>
    public sealed record Spec(string Kind = "hook", double Reach = 45, double Wide = 20, double Screw = 4);

    const double Plate = 6;
    static bool IsBracket(string kind) => kind is "bracket" or "scroll" or "web";

    public static List<GeneratedPart> Make(Spec s)
    {
        if (s.Reach is < 20 or > 220) throw new InvalidOperationException("It stands out 20 to 220 mm.");
        if (IsBracket(s.Kind) && s.Reach < 80) throw new InvalidOperationException("A shelf bracket stands out at least 80 mm.");
        if (s.Wide is < 12 or > 60) throw new InvalidOperationException("Width is 12 to 60 mm.");
        double head = s.Screw * 2 + 0.6, hole = s.Screw + 0.5, block = head + 6, R = s.Reach;
        if (s.Wide < head + 3) throw new InvalidOperationException($"A {s.Screw:0.#} mm screw's head needs a hook at least {head + 3:0} mm wide.");
        var arm = Math.Clamp(R * 0.14, 6, 14) / 2;     // half the arm's thickness
        var m = new Mesh();

        // The plate: solid stretches, with a block for each screw between them. The arm grows out of a solid stretch.
        double tall;
        Func<double, double, double> shape;
        var screws = new List<double>();
        var under = new List<double>();                 // a bracket's screws up into the shelf, by X
        switch (s.Kind)
        {
            case "coat":
            {
                var low = R * 0.55;
                tall = low * 0.6 + 2 * block + 30 + arm * 2;
                double y1 = block + 4, y2 = tall - block - 6;
                shape = (x, y) => Soft(Curl(x, y, y1 + arm + low * 0.35, low, low * 0.36, arm), Soft(
                    Field.Bar(x, y, 2, y2 - 6, R * 0.6, y2 + 2, arm), Field.Bar(x, y, R * 0.6, y2 + 2, R - arm * 1.25, y2 + 14, arm * 1.25), 6), 1);
                screws.Add(block / 2);
                screws.Add(tall - block / 2);
                break;
            }
            case "cradle":
            {
                // A wide round saddle with a lip at its end.
                tall = Math.Max(70, R * 0.75);
                double cx = R * 0.52, r = (R - cx - 4 - arm) / Math.Cos(0.9), cy = tall * 0.5 - r * 0.62;
                shape = (x, y) =>
                {
                    double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy)), a = Math.Atan2(y - cy, x - cx);
                    // The saddle bends up over the hose's weight: a hump from the wall to the lip.
                    var hump = a is > 0.9 and < 2.3 ? arm - Math.Abs(d - r) : -1e3;
                    double ex = cx + r * Math.Cos(0.9), ey = cy + r * Math.Sin(0.9), wx = cx + r * Math.Cos(2.3), wy = cy + r * Math.Sin(2.3);
                    var ends = Math.Max(Field.Bar(x, y, ex, ey, ex + 4, ey + 16, arm), Field.Bar(x, y, wx, wy, 0, wy - 2, arm));
                    return Soft(Math.Max(hump, ends), Field.Bar(x, y, 0, wy - Math.Min(22, R * 0.4), ex * 0.55, cy + r - 2, arm * 0.8), 5);
                };
                screws.Add(block / 2);
                screws.Add(tall - block / 2);
                break;
            }
            case "bracket":
            {
                // An L with a curved brace; the shelf lies on top of the long arm.
                tall = Math.Max(2 * block + 30, R * 0.72);
                double top = tall - Plate / 2, t = Math.Clamp(R * 0.05, 4, 8);
                shape = (x, y) => Soft(Field.Bar(x, y, 0, top, R - Plate / 2, top, Plate / 2), Brace(x, y, R * 0.72, top, tall * 0.74, t / 2 + 1), 5);
                screws.Add(block / 2 + 1);
                screws.Add(tall - Plate - 6 - block / 2);
                // Past the brace, or the screwdriver couldn't reach it from below.
                under.Add(R - block / 2 - 4);
                break;
            }
            case "scroll" or "web":
            {
                // A straight brace, and between it and the corner scrolls, or a web of honeycomb.
                tall = Math.Max(2 * block + 40, R * 0.80);
                double top = tall - Plate / 2, t = Math.Clamp(R * 0.05, 4, 8), a = R * 0.80, b = tall * 0.80, c = Math.Sqrt(a * a + b * b);
                double Into(double x, double y) => (a * b - x * b - (top - y) * a) / c;       // from the brace toward the corner
                var brace = (double x, double y) => Field.Bar(x, y, a, top, 0, top - b, t / 2 + 0.6);
                Func<double, double, double> fill;
                if (s.Kind == "web")
                {
                    var p = Math.Clamp(R * 0.11, 10, 18);
                    fill = (x, y) =>
                    {
                        double h = p * Math.Sqrt(3) / 2, best = 99, row = Math.Round(y / h);
                        for (var r = row - 1; r <= row + 1; r++)
                        {
                            var off = ((int)r & 1) * p / 2;
                            double dx = Math.Abs(x - Math.Round((x - off) / p) * p - off), dy = Math.Abs(y - r * h);
                            best = Math.Min(best, Math.Max(dx, dx * 0.5 + dy * 0.866));
                        }
                        return Math.Min(Math.Min(best - p / 2 + 1.1, Into(x, y)), top - y);
                    };
                }
                else
                {
                    // Circles that touch both sides, each with a spiral that winds in from it.
                    double r1 = (a + b - c) / 2 - 0.4, wire = Math.Clamp(R * 0.028, 2.2, 4);
                    var rings = new List<(double X, double Y, double R, double Way)> { (r1, top - r1, r1, 1) };
                    void Next(double vx, double vy, double way)
                    {
                        // The next one toward a corner of the triangle: smaller by the corner's angle.
                        double dx = r1 - vx, dy = top - r1 - vy, d = Math.Sqrt(dx * dx + dy * dy), sin = r1 / d, r2 = r1 * (1 - sin) / (1 + sin);
                        rings.Add((vx + dx * r2 / r1, vy + dy * r2 / r1, r2, way));
                    }
                    Next(a, top, -1);
                    Next(0, top - b, -1);
                    fill = (x, y) => rings.Max(q =>
                    {
                        double d = Math.Sqrt((x - q.X) * (x - q.X) + (y - q.Y) * (y - q.Y)), v = wire / 2 + 0.3 - Math.Abs(d - q.R);
                        if (q.R < 9 || d > q.R) return v;
                        // One and a half turns in, to a round end.
                        var ang = Math.Atan2(y - q.Y, x - q.X) * q.Way;
                        for (var k = 0; k <= 2; k++)
                        {
                            var u = (ang + Math.PI + k * 2 * Math.PI) / (3 * Math.PI);
                            if (u <= 1) v = Math.Max(v, wire / 2 - Math.Abs(d - q.R * (1 - 0.74 * u)));
                        }
                        double end = q.R * 0.26, ea = 0 * q.Way;
                        return Math.Max(v, wire * 0.95 - Math.Sqrt(Math.Pow(x - q.X - end * Math.Cos(ea), 2) + Math.Pow(y - q.Y - end * Math.Sin(ea), 2)));
                    });
                }
                shape = (x, y) => Soft(Field.Bar(x, y, 0, top, R - Plate / 2, top, Plate / 2), Math.Max(brace(x, y), fill(x, y)), 3);
                screws.Add(block / 2 + 1);
                screws.Add(tall - Plate - 6 - block / 2);
                under.Add(R - block / 2 - 4);
                break;
            }
            default:
            {
                tall = Math.Max(R * 0.5, 20) + 2 * block + arm * 2;
                var y0 = tall / 2 - 2;
                shape = (x, y) => Curl(x, y, y0, R, R * 0.36, arm);
                screws.Add(block / 2);
                screws.Add(tall - block / 2);
                break;
            }
        }

        var g = Field.Grid.Around(0, -4, R + 8, tall + 30, Field.Grid.CellFor(Math.Max(R, tall)), 3);
        var gaps = screws.Select(y => (From: y - block / 2, To: y + block / 2)).ToList();
        var plate = Field.Of(g, Field.Rect(Plate / 2, tall / 2, Plate, tall, 2.5));
        var all = Field.Of(g, (x, y) => x < 0 ? x : shape(x, y));
        // A fillet where the arm meets the plate: the corner is where a hook breaks.
        all = new Field(g, all.V.Zip(plate.V, (a, b) => (float)Soft(a, b, 7)).ToArray());
        all = all.Keep(Field.Of(g, (x, _) => x + 0.0));
        // Open the places the screw blocks go: only through the plate, and in front of it so a screwdriver gets in.
        var free = Field.Of(g, (x, y) => gaps.Max(p => Math.Min(y - p.From, p.To - y)));
        var part = all.Cut(free.Keep(Field.Of(g, (x, _) => Plate + 0.01 - x)));
        var shelf = Field.Of(g, (x, y) => y > tall - Plate - 0.01 ? under.Count == 0 ? -1e3 : under.Max(u => block / 2 - Math.Abs(x - u)) : -1e3);
        if (under.Count > 0) part = part.Cut(shelf);
        // Nothing of the arm stands in the way of a screw or its driver.
        m.Raise(part, 0, s.Wide, 2);
        const double hair = 0.02;
        foreach (var (a, b) in gaps) m.Merge(Block(b - a + 2 * hair, s.Wide, Plate, hole / 2, head / 2).Turned((u, v, w) => (w, u + a - hair, v)));
        // Under a shelf the screw goes up into the wood: its head is below.
        foreach (var u0 in under) m.Merge(Block(block + 2 * hair, s.Wide, Plate, hole / 2, head / 2).Turned((u, v, w) => (block / 2 + hair + u0 - u, tall - w, v)));
        return new() { new(IsBracket(s.Kind) ? "bracket" : "hook", m) };
    }

    /// <summary>
    /// A block with a screw hole through its middle, from z 0 (the wall's side) to <paramref name="t"/>, and a cone for the
    /// screw's head on the far side.
    /// </summary>
    static Mesh Block(double w, double h, double t, double hole, double head)
    {
        const int n = 48;
        var m = new Mesh();
        List<(double X, double Y)> square = [(0, 0), (w, 0), (w, h), (0, h)];
        List<(double X, double Y)> At(double r) => Solids.Circle(w / 2, h / 2, r, n);
        var (small, big) = (At(hole), At(head));
        foreach (var (a, b, c) in Solids.Triangulate(square, [small])) m.Triangle((a.X, a.Y, 0), (c.X, c.Y, 0), (b.X, b.Y, 0));
        foreach (var (a, b, c) in Solids.Triangulate(square, [big])) m.Triangle((a.X, a.Y, t), (b.X, b.Y, t), (c.X, c.Y, t));
        for (var i = 0; i < 4; i++)
        {
            var (a, b) = (square[i], square[(i + 1) % 4]);
            m.Triangle((a.X, a.Y, 0), (b.X, b.Y, 0), (b.X, b.Y, t)).Triangle((a.X, a.Y, 0), (b.X, b.Y, t), (a.X, a.Y, t));
        }
        // Up the hole, then out along the cone; the hole's wall faces its middle.
        var cone = Math.Max(1.2, t - (head - hole));
        var rings = new[] { (small, 0.0), (small, cone), (big, t) };
        for (var k = 0; k + 1 < rings.Length; k++)
            for (var i = 0; i < n; i++)
            {
                var j = (i + 1) % n;
                var ((p, z0), (q, z1)) = (rings[k], rings[k + 1]);
                m.Triangle((p[i].X, p[i].Y, z0), (q[j].X, q[j].Y, z1), (p[j].X, p[j].Y, z0)).Triangle((p[i].X, p[i].Y, z0), (q[i].X, q[i].Y, z1), (q[j].X, q[j].Y, z1));
            }
        return m;
    }

    /// <summary>A J: out from the wall at height <paramref name="y0"/>, round, and up at the end.</summary>
    static double Curl(double x, double y, double y0, double reach, double r, double half)
    {
        double cx = reach - half - r, cy = y0 + r - half;
        // Below its middle the hook is a half circle; the arm runs to it from the wall, the tip goes up.
        double d = Math.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
        var ring = y <= cy && x >= cx ? half - Math.Abs(d - r) : -1e3;
        var tip = Field.Bar(x, y, cx + r, cy, cx + r + half * 0.3, cy + r * 0.55, half);
        var bar = Field.Bar(x, y, 0, cy - r + half * 0.6, cx, cy - r, half);
        var brace = Field.Bar(x, y, 0, cy - r - reach * 0.28, cx * 0.75, cy - r, half * 0.8);
        return Soft(Math.Max(Math.Max(ring, tip), bar), brace, 4);
    }

    /// <summary>The brace, from under the arm down to the wall, bowed a little toward the corner.</summary>
    static double Brace(double x, double y, double across, double top, double down, double half)
    {
        const int n = 16;
        var best = double.NegativeInfinity;
        (double X, double Y) P(int i)
        {
            var t = (double)i / n;
            var bow = 0.10 * Math.Sin(Math.PI * t);
            return (across * (1 - t - bow), top - down * (t - bow));
        }
        for (var i = 0; i < n; i++)
        {
            var (a, b) = (P(i), P(i + 1));
            best = Math.Max(best, Field.Bar(x, y, a.X, a.Y, b.X, b.Y, half));
        }
        return best;
    }

    /// <summary>Two shapes joined with a fillet of about <paramref name="r"/> mm in the corner between them.</summary>
    static double Soft(double a, double b, double r)
    {
        if (r <= 0) return Math.Max(a, b);
        var h = Math.Max(r - Math.Abs(a - b), 0) / r;
        return Math.Max(a, b) + h * h * r / 4;
    }

    /// <summary>More walls and infill than usual: it carries a load.</summary>
    public static void StrongProcess(System.Text.Json.Nodes.JsonObject p)
    {
        Generators.Set(p, "wall_loops", "5");
        Generators.Set(p, "sparse_infill_density", "35%");
        Generators.Set(p, "enable_support", "0");
    }
}
