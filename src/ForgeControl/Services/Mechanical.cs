namespace ForgeControl.Services;

/// <summary>
/// Things that turn or screw: metric bolts, nuts and washers, screw-top jars, gears, and two small helps for a spool
/// (a clip that holds the filament's end, and an adapter for the spool's hole). Each is one closed shape, made to
/// print standing as it is, with room left between parts that go together.
/// </summary>
public static partial class Mechanical
{
    // ---- round solids -------------------------------------------------------------------------------

    /// <summary>
    /// A solid round the Z axis, its outside <paramref name="outer"/>(angle, row) at the heights <paramref name="z"/>.
    /// A height given twice makes a flat step. With <paramref name="inner"/> it is hollow from <paramref name="zi"/>[0]
    /// to the top (a cup, or a ring when that is the bottom); the two must end at the same height.
    /// </summary>
    public static Mesh Radial(this Mesh m, int n, double[] z, Func<double, int, double> outer,
                              double[]? zi = null, Func<double, int, double>? inner = null)
    {
        (double, double, double) P(double r, int i, double h) { var a = 2 * Math.PI * i / n; return (r * Math.Cos(a), r * Math.Sin(a), h); }
        var o = new double[z.Length, n];
        for (var j = 0; j < z.Length; j++) for (var i = 0; i < n; i++) o[j, i] = outer(2 * Math.PI * i / n, j);
        for (var j = 0; j + 1 < z.Length; j++)
            for (var i = 0; i < n; i++)
            {
                var k = (i + 1) % n;
                m.Triangle(P(o[j, i], i, z[j]), P(o[j, k], k, z[j]), P(o[j + 1, k], k, z[j + 1]))
                 .Triangle(P(o[j, i], i, z[j]), P(o[j + 1, k], k, z[j + 1]), P(o[j + 1, i], i, z[j + 1]));
            }
        int top = z.Length - 1;
        if (inner == null || zi == null)
        {
            for (var i = 0; i < n; i++)
            {
                var k = (i + 1) % n;
                m.Triangle((0, 0, z[0]), P(o[0, k], k, z[0]), P(o[0, i], i, z[0]));
                m.Triangle((0, 0, z[top]), P(o[top, i], i, z[top]), P(o[top, k], k, z[top]));
            }
            return m;
        }
        if (Math.Abs(zi[^1] - z[top]) > 1e-9) throw new ArgumentException("The inside must end at the top.");
        var c = new double[zi.Length, n];
        for (var j = 0; j < zi.Length; j++) for (var i = 0; i < n; i++) c[j, i] = inner(2 * Math.PI * i / n, j);
        for (var j = 0; j + 1 < zi.Length; j++)
            for (var i = 0; i < n; i++)
            {
                var k = (i + 1) % n;
                m.Triangle(P(c[j, i], i, zi[j]), P(c[j + 1, k], k, zi[j + 1]), P(c[j, k], k, zi[j]))
                 .Triangle(P(c[j, i], i, zi[j]), P(c[j + 1, i], i, zi[j + 1]), P(c[j + 1, k], k, zi[j + 1]));
            }
        int itop = zi.Length - 1;
        var through = Math.Abs(zi[0] - z[0]) < 1e-9;
        for (var i = 0; i < n; i++)
        {
            var k = (i + 1) % n;
            m.Triangle(P(o[top, i], i, z[top]), P(o[top, k], k, z[top]), P(c[itop, k], k, z[top]))
             .Triangle(P(o[top, i], i, z[top]), P(c[itop, k], k, z[top]), P(c[itop, i], i, z[top]));
            if (through)
                m.Triangle(P(o[0, i], i, z[0]), P(c[0, k], k, z[0]), P(o[0, k], k, z[0]))
                 .Triangle(P(o[0, i], i, z[0]), P(c[0, i], i, z[0]), P(c[0, k], k, z[0]));
            else
            {
                m.Triangle((0, 0, z[0]), P(o[0, k], k, z[0]), P(o[0, i], i, z[0]));
                m.Triangle((0, 0, zi[0]), P(c[0, i], i, zi[0]), P(c[0, k], k, zi[0]));
            }
        }
        return m;
    }

    /// <summary>Heights from a to b, about <paramref name="step"/> apart, both ends included.</summary>
    static IEnumerable<double> Span(double a, double b, double step)
    {
        var n = Math.Max(1, (int)Math.Ceiling((b - a) / step - 1e-9));
        for (var i = 0; i <= n; i++) yield return a + (b - a) * i / n;
    }

    /// <summary>
    /// How far a thread's side is down at this angle and height: 0 on the crest, 1 at the root. <paramref name="ramp"/>
    /// is the share of a turn each flank takes; the crest and the root share the rest.
    /// </summary>
    public static double ThreadDepth(double angle, double z, double pitch, double ramp)
    {
        var p = z / pitch - angle / (2 * Math.PI);
        p -= Math.Floor(p);
        var flat = (1 - 2 * ramp) / 2;
        return p < flat / 2 ? 0
             : p < flat / 2 + ramp ? (p - flat / 2) / ramp
             : p < flat * 1.5 + ramp ? 1
             : p < flat * 1.5 + 2 * ramp ? 1 - (p - flat * 1.5 - ramp) / ramp
             : 0;
    }

    /// <summary>A hexagon's radius at this angle, flats <paramref name="across"/> apart, a corner at 30°.</summary>
    public static double Hex(double angle, double across)
    {
        var a = (angle + Math.PI / 6) % (Math.PI / 3) - Math.PI / 6;
        return across / 2 / Math.Cos(a);
    }

    // ---- bolts, nuts and washers --------------------------------------------------------------------

    /// <summary>ISO metric sizes: thread, pitch, nut and head across the flats, nut height, head height, washer.</summary>
    public sealed record Metric(string Name, double D, double Pitch, double Across, double NutHigh, double HeadHigh, double WasherIn, double WasherOut, double WasherThick);

    public static readonly Metric[] Sizes =
    [
        new("M3", 3, 0.5, 5.5, 2.4, 2, 3.2, 7, 0.5),
        new("M4", 4, 0.7, 7, 3.2, 2.8, 4.3, 9, 0.8),
        new("M5", 5, 0.8, 8, 4.7, 3.5, 5.3, 10, 1),
        new("M6", 6, 1, 10, 5.2, 4, 6.4, 12, 1.6),
        new("M8", 8, 1.25, 13, 6.8, 5.3, 8.4, 16, 1.6),
        new("M10", 10, 1.5, 16, 8.4, 6.4, 10.5, 20, 2),
        new("M12", 12, 1.75, 18, 10.8, 7.5, 13, 24, 2.5),
        new("M16", 16, 2, 24, 14.8, 10, 17, 30, 3),
        new("M20", 20, 2.5, 30, 18, 12.5, 21, 37, 3),
    ];

    public static Metric Size(string name) => Sizes.FirstOrDefault(s => s.Name == name) ?? throw new InvalidOperationException($"No size {name}.");

    /// <summary>The ISO thread's depth: 0.54 of the pitch, flanks at 60°.</summary>
    const double IsoDepth = 0.54, IsoRamp = 0.3125;

    static int Around(double r) => Math.Clamp((int)Math.Ceiling(2 * Math.PI * r / 0.5 / 12) * 12, 48, 240);

    /// <summary>A hex bolt, head down. The thread fades out at the tip and next to the head.</summary>
    /// <param name="play">Taken off the thread all round, so it turns in a printed nut or a metal one.</param>
    public static Mesh Bolt(Metric s, double length, double play)
    {
        if (length < s.D || length > 200) throw new InvalidOperationException($"A {s.Name} bolt is {s.D:0} to 200 mm long.");
        double R = s.D / 2 - play, depth = IsoDepth * s.Pitch, k = s.HeadHigh;
        var shaft = Span(k, k + length, s.Pitch / 12).ToArray();
        var z = new[] { 0, k - 0.6 * k / 2, k }.Concat(shaft).ToArray();
        return new Mesh().Radial(Around(s.Across), z, (a, j) =>
        {
            if (j < 3) return Math.Min(Hex(a, s.Across), s.Across * 0.5 / Math.Cos(Math.PI / 6) - (j == 2 ? 0.6 : 0) * k / 2);
            var h = z[j];
            var fade = Math.Clamp(Math.Min(h - k, k + length - h) / s.Pitch, 0, 1);
            return R - depth * (1 - (1 - ThreadDepth(a, h, s.Pitch, IsoRamp)) * fade);
        });
    }

    /// <summary>A hex nut, its corners taken off top and bottom. The thread opens out at both ends to start easily.</summary>
    public static Mesh Nut(Metric s, double play)
    {
        double R = s.D / 2 + play, depth = IsoDepth * s.Pitch, h = s.NutHigh, corner = s.Across * 0.5 / Math.Cos(Math.PI / 6);
        var z = new[] { 0, h * 0.15, h * 0.85, h };
        var zi = Span(0, h, s.Pitch / 12).ToArray();
        return new Mesh().Radial(Around(s.Across), z,
            (a, j) => Math.Min(Hex(a, s.Across), j is 0 or 3 ? s.Across / 2 + (corner - s.Across / 2) * 0.35 : corner),
            zi, (a, j) =>
            {
                var fade = Math.Clamp(Math.Min(zi[j], h - zi[j]) / s.Pitch, 0, 1);
                return R - depth * ThreadDepth(a, zi[j], s.Pitch, IsoRamp) * fade;
            });
    }

    public static Mesh Washer(Metric s) =>
        new Mesh().Radial(Around(s.WasherOut / 2), [0, s.WasherThick], (_, _) => s.WasherOut / 2, [0, s.WasherThick], (_, _) => s.WasherIn / 2);

    /// <summary>A bolt with its nut and washer beside it, or only one of them.</summary>
    public static List<GeneratedPart> Fasteners(string what, string size, double length, double play, int count = 1, string head = "hex", string nut = "hex")
    {
        var s = Size(size);
        var gap = Math.Max(s.Across * 1.4 + 4, Math.Max(what is "bolt" or "set" ? HeadOf(s, head).Wide + 4 : 0,
            what is "nut" or "set" ? nut switch { "thumb" => Math.Max(14, s.D * 2.8) + 4, "wing" => s.Across * 1.1 + s.D * 2.2 + 4, "flange" => s.Across * 1.5 + 4, _ => 0 } : 0));
        var parts = new List<GeneratedPart>();
        for (var i = 0; i < Math.Clamp(count, 1, 12); i++)
        {
            var x = i * (what == "set" ? 3 : 1) * gap;
            if (what is "bolt" or "set") parts.Add(new($"{s.Name} bolt {i + 1}", Moved(Bolt(s, length, play, head), x, 0), 1, $"bolt{i}"));
            if (what is "nut" or "set") parts.Add(new($"{s.Name} nut {i + 1}", Moved(Nut(s, play, nut), x + (what == "set" ? gap : 0), 0), 1, $"nut{i}"));
            if (what is "washer" or "set") parts.Add(new($"{s.Name} washer {i + 1}", Moved(Washer(s), x + (what == "set" ? 2 * gap : 0), 0), 1, $"washer{i}"));
        }
        return parts;
    }

    static Mesh Moved(Mesh m, double dx, double dy)
    {
        var r = new Mesh();
        foreach (var t in m.Faces) r.Triangle((t[0].X + dx, t[0].Y + dy, t[0].Z), (t[1].X + dx, t[1].Y + dy, t[1].Z), (t[2].X + dx, t[2].Y + dy, t[2].Z));
        return r;
    }

    // ---- screw-top jars -----------------------------------------------------------------------------

    public sealed record JarSpec(double Inside, double High, bool Grip = true);

    const double JarWall = 2, JarPlay = 0.4, JarPitch = 3.5, JarDepth = 1.1, JarRamp = 0.35, LidWall = 2.4, LidTop = 2, Neck = 14;

    /// <summary>How wide the jar's mouth is, inside: the neck carries the thread, so it is narrower than the jar.</summary>
    public static double Mouth(double inside) => 2 * (inside / 2 + JarWall - LidWall - JarPlay - JarDepth - 1.2);

    /// <summary>A jar and its screw lid, side by side. The lid prints top down.</summary>
    public static List<GeneratedPart> Jar(JarSpec s)
    {
        if (s.Inside is < 25 or > 150) throw new InvalidOperationException("A jar is 25 to 150 mm across inside.");
        if (s.High < 35 || s.High > 220) throw new InvalidOperationException("A jar is 35 to 220 mm tall.");
        double R = s.Inside / 2 + JarWall, crest = R - LidWall - JarPlay, root = crest - JarDepth, mouth = root - 1.2, inside = s.Inside / 2;
        double neckAt = s.High - Neck, t0 = neckAt + 1, t1 = s.High - 0.5;
        var n = Around(R);
        var neck = Span(neckAt, s.High, JarPitch / 14).ToArray();
        var z = new[] { 0.0, neckAt }.Concat(neck).ToArray();
        var zi = new[] { JarWall, neckAt - (inside - mouth), neckAt, s.High };
        var jar = new Mesh().Radial(n, z, (a, j) =>
        {
            if (j < 2) return R;
            var h = z[j];
            var fade = Math.Clamp(Math.Min(h - t0, t1 - h) / JarPitch, 0, 1);
            return crest - JarDepth * (1 - (1 - ThreadDepth(a, h, JarPitch, JarRamp)) * fade);
        }, zi, (_, j) => j < 2 ? inside : mouth);

        // The lid, top down: its thread is the jar's turned over, so it is read at the jar's height for each of its own.
        var lidHigh = LidTop + Neck - 0.5;
        var lz = new[] { 0.0, lidHigh };
        var lzi = Span(LidTop, lidHigh, JarPitch / 14).ToArray();
        var ridges = (int)Math.Round(2 * Math.PI * R / 4);
        var ln = s.Grip ? Math.Max(n, ridges * 8) : n;
        var lid = new Mesh().Radial(ln, lz, (a, _) => s.Grip ? R - 0.4 + 0.4 * Math.Cos(a * ridges) : R, lzi, (a, j) =>
        {
            // The lid's height j, as a height on the jar, seen from below: angles run the other way.
            var h = s.High - (lzi[j] - LidTop);
            var fade = Math.Clamp(Math.Min(h - t0 + 2, t1 + 2 - h) / JarPitch, 0, 1);
            return crest + JarPlay - JarDepth * ThreadDepth(-a, h, JarPitch, JarRamp) * fade;
        });
        return [new("jar", jar, 1, "jar"), new("lid", Moved(lid, 2 * R + 8, 0), 1, "lid")];
    }

    // ---- gears --------------------------------------------------------------------------------------

    public sealed record GearSpec(double Module, int Teeth, double Thick, double Bore, string Kind = "spur", int Mate = 0, double Helix = 20);

    static double Inv(double a) => Math.Tan(a) - a;

    /// <summary>
    /// A gear's outline, counter-clockwise: involute teeth at a 20° pressure angle, 0.1 mm thinner each side so two
    /// printed gears don't bind.
    /// </summary>
    public static List<(double X, double Y)> GearOutline(double module, int teeth, double backlash = 0.1)
    {
        double r = module * teeth / 2, rb = r * Math.Cos(20 * Math.PI / 180), ra = r + module, rf = r - 1.25 * module;
        double Half(double rho) => Math.PI / (2 * teeth) + Inv(20 * Math.PI / 180) - Inv(Math.Acos(Math.Min(1, rb / Math.Max(rho, rb)))) - backlash / (2 * r);
        // The involute from the base circle (or the root, if that is further out), and a straight side below it.
        var from = Math.Max(rf, rb);
        var flank = Enumerable.Range(0, 9).Select(i => from + (ra - from) * i / 8.0).ToList();
        if (rf < rb) flank.Insert(0, rf);
        var pts = new List<(double X, double Y)>();
        void At(double rho, double a) => pts.Add((rho * Math.Cos(a), rho * Math.Sin(a)));
        for (var k = 0; k < teeth; k++)
        {
            var c = 2 * Math.PI * k / teeth;
            foreach (var rho in flank) At(rho, c - Half(rho));
            At(ra, c);
            foreach (var rho in Enumerable.Reverse(flank)) At(rho, c + Half(rho));
            var next = 2 * Math.PI * (k + 1) / teeth - Half(rf);
            for (var i = 1; i < 4; i++) At(rf, c + Half(rf) + (next - c - Half(rf)) * i / 4);
        }
        return pts;
    }

    /// <summary>
    /// A flat shape stacked into a solid, turned by <paramref name="turn"/>(height) as it rises, with round holes kept
    /// still. Used for helical and herringbone gears; with no turn it is a plain straight solid.
    /// </summary>
    public static Mesh Twisted(this Mesh m, List<(double X, double Y)> outline, List<List<(double X, double Y)>> holes, double[] z, Func<double, double> turn)
    {
        if (Solids.Area(outline) < 0) outline = Enumerable.Reverse(outline).ToList();
        holes = holes.Select(h => Solids.Area(h) < 0 ? Enumerable.Reverse(h).ToList() : h).ToList();
        List<(double X, double Y)> Turned(double h)
        {
            var (c, s) = (Math.Cos(turn(h)), Math.Sin(turn(h)));
            return outline.Select(p => (p.X * c - p.Y * s, p.X * s + p.Y * c)).ToList();
        }
        var rings = z.Select(Turned).ToList();
        foreach (var (a, b, c) in Solids.Triangulate(rings[^1], holes)) m.Triangle((a.X, a.Y, z[^1]), (b.X, b.Y, z[^1]), (c.X, c.Y, z[^1]));
        foreach (var (a, b, c) in Solids.Triangulate(rings[0], holes)) m.Triangle((a.X, a.Y, z[0]), (c.X, c.Y, z[0]), (b.X, b.Y, z[0]));
        for (var j = 0; j + 1 < z.Length; j++)
        {
            Wall(rings[j], rings[j + 1], z[j], z[j + 1], false);
            foreach (var h in holes) Wall(h, h, z[j], z[j + 1], true);
        }
        return m;

        void Wall(List<(double X, double Y)> lo, List<(double X, double Y)> hi, double z0, double z1, bool hole)
        {
            for (var i = 0; i < lo.Count; i++)
            {
                int k = (i + 1) % lo.Count, i0 = hole ? k : i, k0 = hole ? i : k;
                m.Triangle((lo[i0].X, lo[i0].Y, z0), (lo[k0].X, lo[k0].Y, z0), (hi[k0].X, hi[k0].Y, z1))
                 .Triangle((lo[i0].X, lo[i0].Y, z0), (hi[k0].X, hi[k0].Y, z1), (hi[i0].X, hi[i0].Y, z1));
            }
        }
    }

    /// <summary>The gear, and when <see cref="GearSpec.Mate"/> is set a second one that meshes with it, beside it.</summary>
    public static List<GeneratedPart> Gears(GearSpec s)
    {
        if (s.Module is < 0.8 or > 5) throw new InvalidOperationException("The module (tooth size) is 0.8 to 5.");
        if (s.Teeth is < 8 or > 150 || s.Mate is < 0 or > 150 || s.Mate is > 0 and < 8) throw new InvalidOperationException("A gear has 8 to 150 teeth.");
        var parts = new List<GeneratedPart> { new($"gear {s.Teeth}", Gear(s, s.Teeth, 1), 1, "gear") };
        if (s.Mate > 0)
        {
            var apart = s.Module * (s.Teeth + s.Mate) / 2 + 0.1;
            // Side by side on the bed with a gap, not in mesh: they are put together after printing.
            var shift = s.Module * (s.Teeth + s.Mate) / 2 + 2 * s.Module + 6;
            parts.Add(new($"gear {s.Mate}", Moved(Gear(s, s.Mate, -1), Math.Max(apart, shift), 0), 1, "mate"));
        }
        var width = parts.Max(p => p.Mesh.Faces.SelectMany(t => t).Max(v => v.X)) - parts.Min(p => p.Mesh.Faces.SelectMany(t => t).Min(v => v.X));
        if (width > 260) throw new InvalidOperationException("Those gears are wider than the bed; use a smaller module or fewer teeth.");
        return parts;
    }

    static Mesh Gear(GearSpec s, int teeth, int hand)
    {
        var outline = GearOutline(s.Module, teeth);
        var r = s.Module * teeth / 2;
        var root = r - 1.25 * s.Module;
        var bore = Math.Min(s.Bore, root * 2 - 3);
        var holes = bore >= 1 ? new List<List<(double X, double Y)>> { Solids.Circle(0, 0, bore / 2, 48) } : new();
        var tan = Math.Tan(Math.Clamp(s.Helix, 5, 45) * Math.PI / 180);
        Func<double, double> turn = s.Kind switch
        {
            "helical" => h => hand * h * tan / r,
            "herringbone" => h => hand * (s.Thick / 2 - Math.Abs(h - s.Thick / 2)) * tan / r,
            _ => _ => 0,
        };
        var z = s.Kind == "spur" ? new[] { 0, s.Thick } : Span(0, s.Thick, 0.4).ToArray();
        if (s.Kind == "herringbone" && !z.Any(v => Math.Abs(v - s.Thick / 2) < 1e-9)) z = z.Append(s.Thick / 2).OrderBy(v => v).ToArray();
        return new Mesh().Twisted(outline, holes, z, turn);
    }

    // ---- spool helps --------------------------------------------------------------------------------

    /// <summary>
    /// A clip that pushes onto the edge of a spool's side and holds the filament's end in a hole. Prints flat.
    /// </summary>
    /// <param name="rim">How thick the spool's side is, where the clip goes.</param>
    /// <param name="filament">1.75 or 2.85.</param>
    public static List<GeneratedPart> SpoolClip(double rim, double filament = 1.75)
    {
        if (rim is < 1 or > 8) throw new InvalidOperationException("The spool's side is 1 to 8 mm thick.");
        double h = rim / 2, T = h + 1.6, g = Math.Min(0.3, h * 0.25), back = Math.Max(T, filament / 2 + 1.5);
        var outline = new List<(double X, double Y)>
        {
            (13, -T), (13, -h), (11.5, -h + g), (10, -h + g), (9.5, -h), (0, -h),
            (0, h), (9.5, h), (10, h - g), (11.5, h - g), (13, h), (13, T),
        };
        // The back holds the filament's hole, so it is never thinner than the hole needs.
        outline.AddRange(back > T + 1e-6 ? [(0, T), (0, back), (-7, back), (-7, -back), (0, -back), (0, -T)] : [(-7, T), (-7, -T)]);
        var hole = Solids.Circle(-3.5, 0, filament / 2 + 0.25, 24);
        return [new("spool clip", new Mesh().Upright(outline, [hole], 0, 6), 1, "clip")];
    }

    /// <summary>
    /// A ring that fills a spool's hole, with a flange to stop it, and in the middle a seat for a 608 bearing (22 mm,
    /// 7 mm deep, on a lip) or a hole for a rod.
    /// </summary>
    public static List<GeneratedPart> SpoolAdapter(double spoolHole, double depth, double rod, bool bearing)
    {
        if (spoolHole is < 25 or > 110) throw new InvalidOperationException("The spool's hole is 25 to 110 mm across.");
        double outer = spoolHole / 2 - 0.2, flange = outer + 5, high = Math.Clamp(depth, bearing ? 9 : 4, 60);
        double seat = 11.1, lip = 9.5, hole = rod / 2 + 0.4;
        if (bearing ? seat + 1.6 > outer : hole + 1.6 > outer) throw new InvalidOperationException("The middle doesn't fit in that spool's hole.");
        var n = Around(flange);
        var z = new[] { 0, 2.0, 2.0, high };
        double[] zi = bearing ? [0, 7, 7 + (seat - lip), high] : [0, high];
        var m = new Mesh().Radial(n, z, (_, j) => j < 2 ? flange : outer, zi, (_, j) => bearing ? (j < 2 ? seat : lip) : hole);
        return [new("spool adapter", m, 1, "adapter")];
    }
}
