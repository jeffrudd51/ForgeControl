namespace ForgeControl.Services;

/// <summary>
/// Two small things to print from the Make something tab: a keyring with words on it, and a cookie cutter with a
/// rim (and a name on a tab outside it). Made of boxes and triangles, like the other generators, so no model files
/// ship with the app. Sizes in mm; the bed is X (left → right), Y (front → back), Z up.
/// </summary>
public static class Makers
{
    const double TagThick = 2.4, Raise = 1.2, LoopOuter = 8, LoopHole = 3.2;

    /// <summary>A keyring: a rounded tag with raised words and a loop at the top, one piece.</summary>
    public static List<GeneratedPart> Keyring(string text, string font, double capMm)
    {
        text = (text ?? "").Trim();
        if (text.Length == 0) throw new InvalidOperationException("Type the words for the keyring.");
        if (capMm is < 3 or > 20) throw new InvalidOperationException("Letter height is 3 to 20 mm.");
        font = string.IsNullOrWhiteSpace(font) ? "Segoe UI" : font;

        var (tw, th) = TextMesh.Measure(text, capMm, font);
        if (tw + 10 > 150) throw new InvalidOperationException("The words are too long for a keyring (150 mm at most); use fewer words or smaller letters.");
        if (th + 10 > 150) throw new InvalidOperationException("The words are too tall for a keyring (150 mm at most).");

        double W = Math.Max(40, tw + 10), H = Math.Max(18, th + 10);
        var mesh = new Mesh().Prism(Mesh.RoundedRect(0, 0, W, H, 4), 0, TagThick);
        Ring(mesh, W / 2, H + 6, LoopOuter, LoopHole, 0, TagThick, 24);
        // 0.4 mm into the tag, so the words are one solid piece with it.
        mesh.AddText(text, (W - tw) / 2, (H - th) / 2, TagThick - 0.4, TagThick + Raise, capMm, font);
        return new() { new("keyring", mesh) };
    }

    /// <summary>
    /// A cookie cutter with a rim. Shape: "round", "heart" or "star".
    /// <paramref name="widthMm"/> is the full width across the rim, so the cutter cuts a cookie a little narrower.
    /// </summary>
    public static List<GeneratedPart> CookieCutter(string shape, double widthMm, double wallMm, double heightMm)
    {
        if (widthMm is < 30 or > 200) throw new InvalidOperationException("Width is 30 to 200 mm.");
        if (wallMm is < 0.8 or > 3) throw new InvalidOperationException("Wall is 0.8 to 3 mm.");
        if (heightMm is < 8 or > 40) throw new InvalidOperationException("Height is 8 to 40 mm.");

        // The cutting line is inside the rim by the wall and the 2 mm lip.
        var outline = Outline(shape, widthMm - wallMm - 4);
        var half = wallMm / 2;

        // A 2 mm lip runs round the top, so it is easy to press down. Offset moves each corner properly, so the lip
        // stands the same distance outside the cutting line all the way round, sharp points included. Measure how
        // much wider it makes the shape, and cut the line back by that much: the rim comes out exactly as wide as
        // asked, and the wall keeps the thickness asked for (scaling the three lines instead would thin them).
        var lip = Offset(outline, half + 2);
        var cutWidth = outline.Max(p => p.X) - outline.Min(p => p.X);
        var lipWidth = lip.Max(p => p.X) - lip.Min(p => p.X);
        if (cutWidth > 0 && lipWidth > cutWidth)
            outline = Scale(outline, (widthMm - (lipWidth - cutWidth)) / cutWidth);

        var outer = Offset(outline, half);
        var inner = Offset(outline, -half);
        lip = Offset(outline, half + 2);
        var mesh = new Mesh();
        // The lip is on the bed, so it prints with nothing under it in the air, and the cutting edge is at the top.
        // Turn the cutter over to press it.
        Loop(mesh, outer, inner, 0, heightMm);
        Wall(mesh, lip, 0, 2);
        Annulus(mesh, lip, outer, 0, up: false);
        Annulus(mesh, outer, lip, 2, up: true);

        return new() { new("cookie cutter", mesh) };
    }

    // ---- shapes -----------------------------------------------------------------------------------

    /// <summary>The cutting line for a shape, centred on (0, 0) and <paramref name="width"/> mm across.</summary>
    static List<(double X, double Y)> Outline(string shape, double width)
    {
        var pts = new List<(double X, double Y)>();
        switch ((shape ?? "").Trim().ToLowerInvariant())
        {
            case "round":
                for (var i = 0; i < 96; i++)
                {
                    var a = 2 * Math.PI * i / 96;
                    pts.Add((Math.Cos(a), Math.Sin(a)));
                }
                break;
            case "star":
                // Five points, one up; the inner corners at 0.45 of the radius.
                for (var i = 0; i < 10; i++)
                {
                    var a = Math.PI / 2 + i * Math.PI / 5;
                    var r = i % 2 == 0 ? 1.0 : 0.45;
                    pts.Add((r * Math.Cos(a), r * Math.Sin(a)));
                }
                break;
            case "heart":
                for (var i = 0; i < 128; i++)
                {
                    var t = 2 * Math.PI * i / 128;
                    var st = Math.Sin(t);
                    pts.Add((16 * st * st * st, 13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t)));
                }
                break;
            default:
                throw new InvalidOperationException("Pick a shape: round, heart or star.");
        }

        // Center it, then scale so it is width mm across (the heart is made wider than tall).
        var minX = pts.Min(p => p.X); var maxX = pts.Max(p => p.X);
        var minY = pts.Min(p => p.Y); var maxY = pts.Max(p => p.Y);
        var s = width / Math.Max(maxX - minX, 1e-9);
        var cx = (minX + maxX) / 2; var cy = (minY + maxY) / 2;
        for (var i = 0; i < pts.Count; i++) pts[i] = ((pts[i].X - cx) * s, (pts[i].Y - cy) * s);

        // Clockwise in, counter-clockwise out: the walls are wound from this order.
        double area = 0;
        for (var i = 0; i < pts.Count; i++)
        {
            var a = pts[i]; var b = pts[(i + 1) % pts.Count];
            area += a.X * b.Y - b.X * a.Y;
        }
        if (area < 0) pts.Reverse();
        return pts;
    }

    /// <summary>The same outline, scaled about (0, 0) by <paramref name="s"/>.</summary>
    static List<(double X, double Y)> Scale(IReadOnlyList<(double X, double Y)> p, double s) =>
        p.Select(v => (v.X * s, v.Y * s)).ToList();

    /// <summary>The outline moved <paramref name="d"/> mm out (or in, when negative), keeping the wall thickness.</summary>
    static List<(double X, double Y)> Offset(IReadOnlyList<(double X, double Y)> p, double d)
    {
        var result = new List<(double X, double Y)>(p.Count);
        for (var i = 0; i < p.Count; i++)
        {
            var prev = p[(i - 1 + p.Count) % p.Count];
            var cur = p[i];
            var next = p[(i + 1) % p.Count];
            var n1 = Normal(prev, cur);
            var n2 = Normal(cur, next);
            var nx = n1.X + n2.X;
            var ny = n1.Y + n2.Y;
            var len = Math.Sqrt(nx * nx + ny * ny);
            // Two edges that double back on each other (a point run into itself) have no bisector: use the normal.
            if (len < 1e-9) { result.Add((cur.X + n1.X * d, cur.Y + n1.Y * d)); continue; }
            // The two edges meet at a corner, so the point that is d mm from both lies further out than d: by
            // d / cos(half the angle between them), which is 2/len here. At a star's point that is about 2.6·d;
            // a very sharp corner is cut back to 3·d, or the point would run away from the shape.
            var miter = Math.Min(2 / len, 3);
            result.Add((cur.X + nx / len * d * miter, cur.Y + ny / len * d * miter));
        }
        Uncross(result);
        return result;
    }

    /// <summary>
    /// Moved outward, the two sides of a notch (the top of a heart) run through each other and leave a spur on the far
    /// side. The points of that little loop all go to where the sides meet, so the count stays the same for the walls.
    /// </summary>
    static void Uncross(List<(double X, double Y)> p)
    {
        var n = p.Count;
        for (var i = 0; i < n; i++)
            for (var span = n / 3; span >= 2; span--)
            {
                var j = (i + span) % n;
                var (a, b, c, d) = (p[i], p[(i + 1) % n], p[j], p[(j + 1) % n]);
                double rx = b.X - a.X, ry = b.Y - a.Y, sx = d.X - c.X, sy = d.Y - c.Y, cross = rx * sy - ry * sx;
                if (Math.Abs(cross) < 1e-12) continue;
                double t = ((c.X - a.X) * sy - (c.Y - a.Y) * sx) / cross, u = ((c.X - a.X) * ry - (c.Y - a.Y) * rx) / cross;
                if (t is <= 1e-9 or >= 1 - 1e-9 || u is <= 1e-9 or >= 1 - 1e-9) continue;
                for (var k = 1; k <= span; k++) p[(i + k) % n] = (a.X + rx * t, a.Y + ry * t);
                break;
            }
    }

    /// <summary>An edge's outward normal (the outline is counter-clockwise).</summary>
    static (double X, double Y) Normal((double X, double Y) a, (double X, double Y) b)
    {
        var dx = b.X - a.X;
        var dy = b.Y - a.Y;
        var len = Math.Sqrt(dx * dx + dy * dy);
        return len < 1e-9 ? (0, 0) : (dy / len, -dx / len);
    }

    // ---- meshing ----------------------------------------------------------------------------------

    /// <summary>A flat ring in the XY plane: outer and inner walls, a top and a bottom, hole through Z.</summary>
    static void Ring(Mesh m, double cx, double cy, double rOuter, double rInner, double z0, double z1, int segments)
    {
        (double, double, double) P(double r, double a, double z) => (cx + r * Math.Cos(a), cy + r * Math.Sin(a), z);
        for (var i = 0; i < segments; i++)
        {
            double a0 = 2 * Math.PI * i / segments, a1 = 2 * Math.PI * (i + 1) / segments;
            var o0b = P(rOuter, a0, z0); var o1b = P(rOuter, a1, z0);
            var o0t = P(rOuter, a0, z1); var o1t = P(rOuter, a1, z1);
            var i0b = P(rInner, a0, z0); var i1b = P(rInner, a1, z0);
            var i0t = P(rInner, a0, z1); var i1t = P(rInner, a1, z1);
            // Outside faces out; the hole's wall faces the axis; the rings face up and down.
            m.Triangle(o0b, o1b, o1t); m.Triangle(o0b, o1t, o0t);
            m.Triangle(i0b, i0t, i1t); m.Triangle(i0b, i1t, i1b);
            m.Triangle(o0t, o1t, i1t); m.Triangle(o0t, i1t, i0t);
            m.Triangle(o0b, i1b, o1b); m.Triangle(o0b, i0b, i1b);
        }
    }

    /// <summary>A closed wall between two outlines (both counter-clockwise), from z0 to z1.</summary>
    static void Loop(Mesh m, IReadOnlyList<(double X, double Y)> outer, IReadOnlyList<(double X, double Y)> inner, double z0, double z1)
    {
        for (var i = 0; i < outer.Count; i++)
        {
            var j = (i + 1) % outer.Count;
            var o0b = (outer[i].X, outer[i].Y, z0); var o1b = (outer[j].X, outer[j].Y, z0);
            var o0t = (outer[i].X, outer[i].Y, z1); var o1t = (outer[j].X, outer[j].Y, z1);
            var i0b = (inner[i].X, inner[i].Y, z0); var i1b = (inner[j].X, inner[j].Y, z0);
            var i0t = (inner[i].X, inner[i].Y, z1); var i1t = (inner[j].X, inner[j].Y, z1);
            m.Triangle(o0b, o1b, o1t); m.Triangle(o0b, o1t, o0t);
            m.Triangle(i0b, i0t, i1t); m.Triangle(i0b, i1t, i1b);
            m.Triangle(o0t, o1t, i1t); m.Triangle(o0t, i1t, i0t);
            m.Triangle(o0b, i1b, o1b); m.Triangle(o0b, i0b, i1b);
        }
    }

    /// <summary>One wall around an outline, facing outwards.</summary>
    static void Wall(Mesh m, IReadOnlyList<(double X, double Y)> loop, double z0, double z1)
    {
        for (var i = 0; i < loop.Count; i++)
        {
            var j = (i + 1) % loop.Count;
            var p0b = (loop[i].X, loop[i].Y, z0); var p1b = (loop[j].X, loop[j].Y, z0);
            var p0t = (loop[i].X, loop[i].Y, z1); var p1t = (loop[j].X, loop[j].Y, z1);
            m.Triangle(p0b, p1b, p1t); m.Triangle(p0b, p1t, p0t);
        }
    }

    /// <summary>A flat ring between two outlines at z, facing up or down.</summary>
    static void Annulus(Mesh m, IReadOnlyList<(double X, double Y)> outer, IReadOnlyList<(double X, double Y)> inner, double z, bool up)
    {
        for (var i = 0; i < outer.Count; i++)
        {
            var j = (i + 1) % outer.Count;
            var o0 = (outer[i].X, outer[i].Y, z); var o1 = (outer[j].X, outer[j].Y, z);
            var i0 = (inner[i].X, inner[i].Y, z); var i1 = (inner[j].X, inner[j].Y, z);
            if (up) { m.Triangle(o0, o1, i1); m.Triangle(o0, i1, i0); }
            else { m.Triangle(o0, i1, o1); m.Triangle(o0, i0, i1); }
        }
    }
}
