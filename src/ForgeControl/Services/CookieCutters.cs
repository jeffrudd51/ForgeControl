namespace ForgeControl.Services;

/// <summary>
/// A cookie cutter in the shape of a picture, and a stamp that presses the picture's lines into the cookie. Both print
/// as a mirror shows them, because they are turned over to use.
/// </summary>
public static class CookieCutters
{
    /// <param name="Wide">The cookie's width.</param>
    /// <param name="Soft">Corners and gaps under this are rounded off: dough can't hold them.</param>
    /// <param name="Stamp">"none", "lines" (the picture's dark lines) or "edges" (where its colors meet).</param>
    public sealed record Spec(double Wide = 80, double Wall = 1.2, double High = 20, double Soft = 1.5, string Stamp = "lines");

    const double Lip = 2.5, Play = 0.8;

    public static (List<GeneratedPart> Parts, string Note) Make(PictureShapes.Areas pic, Spec s)
    {
        if (s.Wide is < 30 or > 200) throw new InvalidOperationException("Width is 30 to 200 mm.");
        // The picture's own edges, not the empty paper round it, are as wide as asked.
        int c0 = pic.W, c1 = -1, r0 = pic.H, r1 = -1;
        for (var i = 0; i < pic.Slot.Length; i++)
            if (pic.Slot[i] >= 0) { int c = i % pic.W, r = i / pic.W; c0 = Math.Min(c0, c); c1 = Math.Max(c1, c); r0 = Math.Min(r0, r); r1 = Math.Max(r1, r); }
        double scale = s.Wide / (c1 - c0 + 1), high = (r1 - r0 + 1) * scale;
        if (high > 215) throw new InvalidOperationException($"This picture makes a cutter {high:0} mm long, and 215 mm is the most that fits. Make it narrower.");
        var g = Field.Grid.Around(0, 0, s.Wide, high, Field.Grid.CellFor(Math.Max(s.Wide, high)), 6 + s.Wall + Lip);
        int At(int i)
        {
            // Left and right changed over.
            int c = (int)Math.Floor((s.Wide - g.Px(i % g.W)) / scale) + c0, r = (int)Math.Floor(g.Py(i / g.W) / scale) + r0;
            return c < 0 || r < 0 || c >= pic.W || r >= pic.H ? -1 : r * pic.W + c;
        }
        var raw = Field.FromMask(g, i => At(i) is var p && p >= 0 && pic.Slot[p] >= 0);
        var cookie = raw.BiggestFilled().Soften(s.Soft).BiggestFilled();
        var room = cookie.Deepest().Room;
        if (room < 4) throw new InvalidOperationException("This shape is too thin to cut a cookie. Pick a picture with a wider shape, or make it bigger.");

        // The lip is on the bed; the edge that cuts is on top, and thinner there.
        var cutter = new Mesh().Raise(cookie.Band(-s.Wall - Lip, 0), 0, 2)
            .Raise(cookie.Band(-s.Wall, 0), 1.8, s.High - 3).Raise(cookie.Band(-Math.Max(0.6, s.Wall * 0.6), 0), s.High - 3.2, s.High);
        var parts = new List<GeneratedPart> { new("cookie cutter", cutter, 1, "cutter") };
        var note = $"The cookie is {s.Wide:0} × {high:0} mm. Turn the cutter over to press it.";
        if (s.Stamp == "none") return (parts, note);

        // ---- the stamp: a plate that drops through the cutter, its lines up ----
        var plate = cookie.Grow(-Play);
        var inside = cookie.Grow(-Play - 1.2);
        Field lines;
        if (s.Stamp == "edges")
        {
            // Every cell with another color beside it.
            var slot = new int[g.Count];
            for (var i = 0; i < slot.Length; i++) slot[i] = At(i) is var p && p >= 0 ? pic.Slot[p] : -1;
            lines = Field.FromMask(g, i => slot[i] >= 0 && i % g.W < g.W - 1 && i + g.W < slot.Length
                && (slot[i + 1] >= 0 && slot[i + 1] != slot[i] || slot[i + g.W] >= 0 && slot[i + g.W] != slot[i])).Grow(0.45);
        }
        else
        {
            var dark = Dark(pic);
            var ink = Field.FromMask(g, i => At(i) is var p && p >= 0 && dark[p]);
            // Dough shows a line that is at least about a millimeter wide.
            lines = ink.Grow(0.25);
        }
        lines = lines.Keep(inside);
        if (lines.Loops(1).Count == 0)
            return (parts, note + (s.Stamp == "lines" ? " It has no dark lines inside for a stamp: try Where its colors meet." : " It has one color, so there is nothing to stamp."));
        var holder = room > 8;
        var (dx, dy) = holder ? Middle(cookie, 8) : (0, 0);
        var stamp = new Mesh();
        if (holder) stamp.Raise(plate.Cut(Field.Of(g, (x, y) => Mechanical.Hex(Math.Atan2(y - dy, x - dx) + 2 * Math.PI, 8.3) - Math.Sqrt((x - dx) * (x - dx) + (y - dy) * (y - dy)))), 0, 2.8).Raise(plate, 2.8, 4.4);
        else stamp.Raise(plate, 0, 4.4);
        stamp.Raise(lines, 4.2, 7);
        var apart = s.Wide + 2 * (s.Wall + Lip) + 6;
        parts.Add(new("stamp", stamp.Shifted(apart, 0), 1, "stamp"));
        if (holder)
        {
            // Turned round its own axis: a knob to hold, and a six-sided peg that goes into the stamp's back.
            var z = new[] { 0.0, 1.5, 9, 17, 21, 21, 23.4 };
            var r = new[] { 9.0, 10.5, 10.5, 6, 7, 0, 0 };
            parts.Add(new("stamp handle", new Mesh().Radial(72, z, (a, j) => j < 5 ? r[j] : Mechanical.Hex(a, 7.9)).Shifted(-20, 15), 1, "handle"));
            note += " Press or glue the handle into the back of the stamp.";
        }
        return (parts, note);
    }

    /// <summary>
    /// Where the handle goes, so the stamp presses evenly: the point the stamp would balance on, or, where the shape
    /// leaves no room for the handle there, as near to it as there is.
    /// </summary>
    internal static (double X, double Y) Middle(Field f, double room)
    {
        double sx = 0, sy = 0, n = 0;
        var g = f.On;
        for (var i = 0; i < g.Count; i++) if (f.V[i] > 0) { sx += g.Px(i % g.W); sy += g.Py(i / g.W); n++; }
        if (n == 0) return (0, 0);
        double cx = sx / n, cy = sy / n, near = double.MaxValue;
        if (f.At(cx, cy) >= room) return (cx, cy);
        var best = (cx, cy);
        for (var i = 0; i < g.Count; i++)
        {
            if (f.V[i] < room) continue;
            double x = g.Px(i % g.W), y = g.Py(i / g.W), d = (x - cx) * (x - cx) + (y - cy) * (y - cy);
            if (d < near) (near, best) = (d, (x, y));
        }
        return best;
    }

    /// <summary>For the preview: the cutter, the stamp's face, and the stamp turned over with its handle in the back.</summary>
    public static List<GeneratedPart> ToShow(List<GeneratedPart> parts)
    {
        if (parts.FirstOrDefault(p => p.Group == "stamp") is not { } stamp || parts.FirstOrDefault(p => p.Group == "handle") is not { } handle) return parts;
        double high = stamp.Mesh.Faces.SelectMany(f => f).Max(v => (double)v.Z);
        // Turned over, level with the other two.
        double level = stamp.Mesh.Faces.SelectMany(f => f).Min(v => (double)v.Y) + stamp.Mesh.Faces.SelectMany(f => f).Max(v => (double)v.Y);
        var (sx, sy) = Socket(stamp.Mesh);
        var peg = handle.Mesh.Faces.SelectMany(f => f).ToList();
        double hx = (peg.Min(v => (double)v.X) + peg.Max(v => (double)v.X)) / 2, hy = (peg.Min(v => (double)v.Y) + peg.Max(v => (double)v.Y)) / 2;
        return [.. parts.Where(p => p != handle),
            stamp with { Name = "stamp from the back", Group = "back", Mesh = stamp.Mesh.Turned((x, y, z) => (x, level - y, high - z)) },
            handle with { Group = "back", Mesh = handle.Mesh.Turned((x, y, z) => (x - hx + sx, level - sy - (y - hy), high + Shoulder - z)) }];
    }

    /// <summary>The middle of the six-sided hole in the stamp's back.</summary>
    internal static (double X, double Y) Socket(Mesh stamp)
    {
        double Moment(double z, Func<(float X, float Y, float Z), double> of, out double area)
        {
            double sum = 0, all = 0;
            foreach (var t in stamp.Faces)
            {
                if (t.Any(v => Math.Abs(v.Z - z) > 0.01) || (t[1].X - t[0].X) * (double)(t[2].Y - t[0].Y) - (t[1].Y - t[0].Y) * (double)(t[2].X - t[0].X) >= 0) continue;
                var a = Math.Abs((t[1].X - t[0].X) * (double)(t[2].Y - t[0].Y) - (t[1].Y - t[0].Y) * (double)(t[2].X - t[0].X)) / 2;
                all += a;
                sum += a * (of(t[0]) + of(t[1]) + of(t[2])) / 3;
            }
            area = all;
            return sum;
        }
        // Looking down: the bottom at 0 has the hole in it, the one at 2.8 has not. The difference is the hole.
        double x0 = Moment(0, v => v.X, out var a0), y0 = Moment(0, v => v.Y, out _), x1 = Moment(2.8, v => v.X, out var a1), y1 = Moment(2.8, v => v.Y, out _);
        return a1 - a0 > 1 ? ((x1 - x0) / (a1 - a0), (y1 - y0) / (a1 - a0)) : (x0 / a0, y0 / a0);
    }

    /// <summary>How high the handle is up to where the stamp's back rests on it.</summary>
    const double Shoulder = 21;

    /// <summary>The dark parts of the picture; the light ones when most of it is dark.</summary>
    static bool[] Dark(PictureShapes.Areas pic)
    {
        var on = pic.Slot.Select(k => k >= 0).ToArray();
        // Where the light and the dark pixels part best (Otsu).
        var count = new long[256];
        for (var i = 0; i < on.Length; i++) if (on[i]) count[pic.Light[i]]++;
        double all = count.Sum(), sum = 0, best = -1, wLow = 0, sLow = 0;
        for (var v = 0; v < 256; v++) sum += v * (double)count[v];
        var cut = 100;
        for (var v = 0; v < 255; v++)
        {
            wLow += count[v];
            sLow += v * (double)count[v];
            if (wLow == 0 || wLow == all) continue;
            double a = sLow / wLow, b = (sum - sLow) / (all - wLow), split = wLow * (all - wLow) * (a - b) * (a - b);
            if (split > best && b - a > 40) (best, cut) = (split, v);
        }
        if (best < 0) return new bool[on.Length];
        cut = Math.Min(cut, 120);
        var dark = new bool[on.Length];
        long n = 0;
        for (var i = 0; i < on.Length; i++) if (on[i] && pic.Light[i] <= cut) { dark[i] = true; n++; }
        if (n > all * 0.55) for (var i = 0; i < on.Length; i++) dark[i] = on[i] && !dark[i];
        return dark;
    }
}
