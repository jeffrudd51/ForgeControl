namespace ForgeControl.Services;

/// <summary>
/// Drawer handles: pulls (two screws, at the drawer's hole spacing) and knobs (one screw), in many styles, none needing
/// supports. Pulls that print on their side are a rounded cross-section swept along a path (<see cref="Sweep"/>), so the
/// layers run along the handle and it is strong where you pull; their feet hold a round pilot hole from the drawer
/// face. Bars print grip side down (<see cref="Loft"/>: rounded on top, a small chamfer on the bed). Knobs print post
/// down, flaring out at 45° to a domed or flat top. Every closed part is turned the right way out by its volume.
/// </summary>
public static partial class Mechanical
{
    /// <summary>
    /// <paramref name="Spacing"/>: centre to centre of the screw holes (0 for a knob). <paramref name="Out"/>: how far it
    /// stands out from the drawer. <paramref name="Wide"/>: the grip's width (a knob's size across; a cup's height is
    /// twice it). <paramref name="Screw"/>: 3 or 4 (M3 or M4).
    /// </summary>
    public sealed record HandleSpec(double Spacing, double Out, double Wide, int Screw, string Style = "staple");

    /// <summary>The styles as (tag, name): pulls first, then knobs.</summary>
    public static readonly (string Tag, string Name)[] HandleStyles =
    [
        ("staple", "Staple pull (rounded corners)"), ("slant", "Modern (slanted legs)"), ("arch", "Arched pull"),
        ("blocks", "Bar on blocks (curved feet)"), ("bolted", "Bar on blocks, bolted through (nut inside the drawer)"),
        ("finger", "Finger-grip pull"), ("taper", "Tapered pull (thick in the middle)"),
        ("dots", "Dotted pull (raised dots)"), ("label", "Label pull (a slot for a card)"), ("wave", "Wave pull"),
        ("ribbed", "Ribbed pull"), ("bamboo", "Bamboo pull"), ("cup", "Cup pull (1930s hood)"),
        ("bar", "Round bar on posts"), ("square", "Square bar on posts"), ("bow", "Bow (wider in the middle)"),
        ("hexbar", "Hexagon bar (pointed ends)"),
        ("knob", "Domed knob"), ("ridged", "Ridged knob"), ("tknob", "T-bar knob"), ("paw", "Paw-print knob"),
        ("brick", "Brick knob (2×2 studs)"), ("hexknob", "Hexagon knob"), ("squareknob", "Square knob"), ("star", "Star knob"),
        ("flower", "Flower knob"), ("heart", "Heart knob"), ("ball", "Teardrop knob"),
    ];

    static readonly string[] KnobStyles = ["knob", "ridged", "tknob", "paw", "brick", "hexknob", "squareknob", "star", "flower", "heart", "ball"];
    static readonly string[] SideStyles = ["staple", "slant", "arch", "blocks", "bolted", "finger", "taper", "dots", "label", "wave", "ribbed", "bamboo"];

    /// <summary>A knob style: one screw, no spacing.</summary>
    public static bool IsKnob(string style) => KnobStyles.Contains(style);

    /// <summary>A pull printed lying on its side.</summary>
    public static bool PrintsOnSide(string style) => SideStyles.Contains(style);

    /// <summary>A grip-down bar's thickness, and a post's width round its screw.</summary>
    public const double HandleGrip = 7, HandlePost = 12;

    /// <summary>How thick a side-printed pull's legs and grip are.</summary>
    public const double PullThick = 9;

    /// <summary>A side-printed pull stands out at least this far, so its feet have room for a pilot hole.</summary>
    public const double SidePullMinOut = 22;

    /// <summary>The pilot hole a screw cuts its own thread in: 2.6 mm for M3, 3.4 mm for M4.</summary>
    public static double HandleHole(int screw) => screw == 3 ? 2.6 : 3.4;

    /// <summary>A cup pull's screws go through its plate into the drawer: clearance holes.</summary>
    public static double CupHole(int screw) => screw == 3 ? 3.4 : 4.5;

    static double HoleDepth(int screw) => screw == 3 ? 12 : 15;

    const double EdgeRound = 2.5, BedChamfer = 1.0;

    public static List<GeneratedPart> DrawerHandle(HandleSpec s)
    {
        if (s.Screw is not (3 or 4)) throw new InvalidOperationException("The screws are M3 or M4.");
        if (s.Out is < 18 or > 60) throw new InvalidOperationException("A handle stands out 18 to 60 mm.");
        if (!HandleStyles.Any(h => h.Tag == s.Style)) throw new InvalidOperationException($"There's no handle style \"{s.Style}\".");
        var knob = IsKnob(s.Style);
        if (knob != (s.Spacing == 0)) throw new InvalidOperationException(knob ? "A knob has one screw: no spacing." : "A pull needs its holes' spacing.");
        if (!knob && s.Spacing is < 32 or > 256) throw new InvalidOperationException("The holes are 32 to 256 mm apart.");
        if (PrintsOnSide(s.Style) && s.Out < SidePullMinOut)
            throw new InvalidOperationException($"This pull stands out at least {SidePullMinOut:0} mm, so its feet have room for the screws.");
        if (s.Style == "cup" && s.Spacing < 48) throw new InvalidOperationException("A cup pull's holes are at least 48 mm apart.");
        if (s.Style == "bolted" && s.Spacing < 64) throw new InvalidOperationException("A bolted-through pull's holes are at least 64 mm apart.");
        var mesh = knob ? Knob(s) : s.Style == "cup" ? Cup(s) : PrintsOnSide(s.Style) ? SidePull(s) : GripDown(s);
        return [new("handle", OnPlate(mesh), 1, "handle")];
    }

    /// <summary>
    /// The printed handle turned the way it sits on a drawer, for the preview: along the drawer is X, up the drawer
    /// is Z, and it stands out towards −Y from the drawer face at Y 0.
    /// </summary>
    public static Mesh HandleAsFitted(HandleSpec s, Mesh printed)
    {
        Func<double, double, double, (double, double, double)> turn =
            IsKnob(s.Style) ? (x, y, z) => (x, -z, y)             // printed post down: out from the drawer is Z
            : PrintsOnSide(s.Style) || s.Style == "cup" ? (x, y, z) => (x, -y, z)   // on its side: out is Y
            : (x, y, z) => (x, z - s.Out, y);                    // grip down: the grip is at Z 0, the posts' ends at Out
        return Fix(Warp(printed, turn));
    }

    /// <summary>A piece of drawer front behind a fitted handle (<see cref="HandleAsFitted"/>), for the preview.</summary>
    public static Mesh DrawerBoard(Mesh fitted)
    {
        var v = fitted.Faces.SelectMany(t => t).ToList();
        const double m = 14;
        return new Mesh().Box(v.Min(p => p.X) - m, 0, v.Min(p => p.Z) - m, v.Max(p => p.X) + m, 4, v.Max(p => p.Z) + m);
    }

    const double TaperGrow = 0.45, LabelGap = 0.8, LabelEdge = 1.4, LabelHold = 3.0;

    /// <summary>A label pull's card, cut a little small so it slides in: (length, height) in mm.</summary>
    public static (double Long, double High) LabelCard(HandleSpec s)
    {
        var w = Math.Clamp(s.Wide, 20, 30);
        var window = s.Spacing - 2 * (PullThick / 2 + 2) - 2;   // the straight grip, less 1 mm at each end
        return (Math.Floor(window - 2 * LabelEdge - 0.6), Math.Floor(w - LabelEdge - 0.4));
    }

    // ---- pulls printed on their side ------------------------------------------------------------------

    /// <summary>How thick a bolted-through pull's foot is under the screw's head: the screw is this plus the drawer front.</summary>
    public static double BoltSeat(HandleSpec s) => BoltShape(s).Seat;

    /// <summary>
    /// A bolted-through pull's block (side view: Y out, Z up): the screw's height, the top, where the flat top ends,
    /// and the seat, which is where the S curve passes the top of the screw head. So the head sits on a flat landing
    /// cut into the curve, flush at its top.
    /// </summary>
    static (double W, double Top, double Zc, double H, double Yt, double Seat) BoltShape(HandleSpec s)
    {
        double W = Math.Clamp(s.Wide, 10, 30), top = s.Out, Rb = BoltPlate(s.Screw), zc = W + Rb + 2, H = zc + BoltBelowTop(s.Screw), yt = top / 4;
        var y = yt + (top - yt) * Math.Acos(2 * (zc + Rb - W) / (H - W) - 1) / Math.PI;
        return (W, top, zc, H, yt, Math.Max(5, Math.Floor(y)));
    }

    /// <summary>Half the width of a bolted-through pull's pocket for the screw's head: a pan head's radius and some room.</summary>
    static double BoltPlate(int screw) => screw == 3 ? 3.6 : 4.6;

    /// <summary>How far a bolted-through pull's screw is below the top of its blocks.</summary>
    public static double BoltBelowTop(int screw) => BoltPlate(screw) + 3.5;

    /// <summary>
    /// Bar on blocks, bolted through: a machine screw goes in from the front, through the block and the drawer, into a
    /// nut inside. Each block sits against the drawer, taller than the bar, and its top sweeps down in one smooth S curve
    /// to the top of the bar at the front. The screw goes through the block above the bar, its head on a flat
    /// landing cut into the curve (flush at its top, see <see cref="BoltShape"/>), so the block's front stays smooth round it. Printed on its side like the others: X along
    /// the drawer, Y out from it, Z up the drawer face (the bar from 0 to its width).
    /// </summary>
    static Mesh BoltedPull(HandleSpec s)
    {
        double S = s.Spacing, T = PullThick, half = T / 2, Rb = BoltPlate(s.Screw), xo = -Rb - 4, xi = Rb + 4;
        var (W, top, zc, H, yt, ys) = BoltShape(s);
        var h = CupHole(s.Screw) / 2;

        // The bar between the blocks, its ends inside them.
        var bar = new List<(double X, double Y)> { (xi - 1, top - half), (S - xi + 1, top - half) };
        var m = Sweep(bar, [half, half], [half, half], W, out _, out _);

        // The block's side view (Y out, Z up): flat on top from the drawer to yt, then an S curve down to the bar's top
        // at the front, level at both ends.
        double CurveZ(double y) => W + (H - W) * (1 + Math.Cos(Math.PI * (y - yt) / (top - yt))) / 2;
        double CurveY(double z) => yt + (top - yt) * Math.Acos(2 * (z - W) / (H - W) - 1) / Math.PI;
        var curve = Enumerable.Range(0, 41).Select(k => top - (top - yt) * k / 40.0).Select(y => (Y: y, Z: CurveZ(y))).ToList();
        List<(double X, double Y)> Below(double zTo) =>
            [(0, 0), (top - BedChamfer, 0), (top, BedChamfer), .. curve.Where(p => p.Z < zTo - 0.05).Select(p => (p.Y, p.Z)), (CurveY(zTo), zTo), (0, zTo)];
        List<(double X, double Y)> Above(double zFrom) =>
            [(0, zFrom), (CurveY(zFrom), zFrom), .. curve.Where(p => p.Z > zFrom + 0.05).Select(p => (p.Y, p.Z)), (0, H)];
        var whole = Below(H).Take(4).Concat(curve.Skip(1).Select(p => (p.Y, p.Z))).Append((0, H)).ToList();
        // Each piece runs along X; a block's outer ends are rounded 1 mm (within the bed chamfer's 1 mm).
        Mesh Along(List<(double X, double Y)> outline, double x0, double x1, bool round0, bool round1)
        {
            const double r = 1;
            var rows = new List<(double Z, double Inset)>();
            if (round0) for (var k = 0; k <= 6; k++) { var a = Math.PI / 2 * k / 6; rows.Add((x0 + r - r * Math.Cos(a), r - r * Math.Sin(a))); }
            else rows.Add((x0, 0));
            if (round1) for (var k = 6; k >= 0; k--) { var a = Math.PI / 2 * k / 6; rows.Add((x1 - r + r * Math.Cos(a), r - r * Math.Sin(a))); }
            else rows.Add((x1, 0));
            var inside = outline.Aggregate((X: 0.0, Y: 0.0), (t, p) => (t.X + p.X / outline.Count, t.Y + p.Y / outline.Count));
            return Fix(Warp(Loft(outline, rows, inside), (u, v, w) => (w, u, v)));
        }
        var pieces = new List<Mesh>
        {
            Along(whole, xo, -Rb, true, false),
            Along(whole, Rb, xi, false, true),
            Along(Below(zc - Rb), -Rb - 0.3, Rb + 0.3, false, false),
            Along(Above(zc + Rb), -Rb - 0.3, Rb + 0.3, false, false),
        };
        // The landing: the block from the drawer to the seat, the clearance hole right through.
        var cell = new Mesh().Radial(96, [0, ys], (ang, _) => (Rb + 0.3) / Math.Max(Math.Abs(Math.Cos(ang)), Math.Abs(Math.Sin(ang))), [0, ys], (_, _) => h);
        pieces.Add(Fix(Warp(cell, (x, y, z) => (x, z, y + zc))));

        foreach (var flip in new[] { false, true })
        {
            Func<double, double> X = flip ? x => S - x : x => x;
            foreach (var piece in pieces) m.Merge(Fix(Warp(piece, (x, y, z) => (X(x), y, z))));
        }
        return m;
    }

    static Mesh SidePull(HandleSpec s)
    {
        var st = s.Style;
        if (st == "bolted") return BoltedPull(s);
        double S = s.Spacing, T = PullThick, half = T / 2;
        double W = st == "label" ? Math.Clamp(s.Wide, 20, 30) : Math.Clamp(s.Wide, 10, 30);
        // What stands proud of the grip's face: dots, ribs, knuckles, the label's lips, or the taper's thick middle.
        double extra = st is "dots" or "ribbed" or "bamboo" ? 0.9 : st == "label" ? 1.6 : st == "taper" ? half * TaperGrow : 0;
        double top = s.Out - half - extra;                             // the path's height along the grip
        double r = half + 2;                                           // the staple's corner, on the path
        double depth = Math.Min(HoleDepth(s.Screw), top - r - 1), foot = depth + 1;

        // The path: up one leg, along the grip, down the other. g0..g1 is the straight grip, for the patterns.
        var path = new List<(double X, double Y)>();
        double g0 = r, g1 = S - r;
        int iG0 = -1, iG1 = -1;   // the grip's points in the path, for the patterns
        // The wave: the grip dips towards the drawer and back, once every 40 mm or so, level at its ends.
        var waves = Math.Max(1, (int)Math.Round((g1 - g0) / 40));
        var dip = st == "wave" ? Math.Clamp(top - half - foot - 2, 0, 3.5) : 0;
        double Dip(double x) => dip * (0.5 - 0.5 * Math.Cos(2 * Math.PI * waves * (x - g0) / (g1 - g0)));
        void Straight(double from, double to, int steps) { for (var i = 1; i < steps; i++) { var x = from + (to - from) * i / steps; path.Add((x, top - Dip(x))); } }
        if (st == "arch")
        {
            static (double, double) Bez((double X, double Y) p0, (double X, double Y) p1, (double X, double Y) p2, (double X, double Y) p3, double t)
            {
                var u = 1 - t;
                return (u * u * u * p0.X + 3 * u * u * t * p1.X + 3 * u * t * t * p2.X + t * t * t * p3.X,
                        u * u * u * p0.Y + 3 * u * u * t * p1.Y + 3 * u * t * t * p2.Y + t * t * t * p3.Y);
            }
            const int n = 40;
            for (var i = 0; i <= n; i++) path.Add(Bez((0, foot), (0, top), (S * 0.18, top), (S / 2, top), (double)i / n));
            for (var i = n - 1; i >= 0; i--) { var (x, y) = Bez((0, foot), (0, top), (S * 0.18, top), (S / 2, top), (double)i / n); path.Add((S - x, y)); }
            g0 = g1 = -1;
        }
        else if (st == "slant")
        {
            // Legs leaning in to a flat grip, sharp corners; each leg starts straight up, so it sits square on its foot.
            var rise = Math.Min(3, (top - foot) / 3);
            var lean = Math.Min(Math.Min((top - foot) * 0.7, S / 4), (top - foot - rise) * 0.8);
            path.AddRange([(0, foot), (0, foot + rise), (lean, top), (S - lean, top), (S, foot + rise), (S, foot)]);
            g0 = g1 = -1;
        }
        else if (st == "blocks")
        {
            // Sharp corners; a block is added inside each one (below).
            path.Add((0, foot));
            path.Add((0, top));
            Straight(0, S, 64);
            path.Add((S, top));
            path.Add((S, foot));
            g0 = g1 = -1;
        }
        else
        {
            // Up, a rounded corner, along, a rounded corner, down.
            path.Add((0, foot));
            for (var i = 0; i <= 12; i++) { var a = Math.PI - Math.PI / 2 * i / 12; path.Add((r + r * Math.Cos(a), top - r + r * Math.Sin(a))); }
            iG0 = path.Count - 1;
            Straight(g0, g1, Math.Max(80, (int)((g1 - g0) * 1.6)));
            iG1 = path.Count;
            for (var i = 0; i <= 12; i++) { var a = Math.PI / 2 - Math.PI / 2 * i / 12; path.Add((S - r + r * Math.Cos(a), top - r + r * Math.Sin(a))); }
            path.Add((S, foot));
        }

        // How far the band reaches each side of the path, point by point (outer: away from the drawer).
        var along = new double[path.Count];
        for (var i = 1; i < path.Count; i++)
            along[i] = along[i - 1] + Math.Sqrt(Math.Pow(path[i].X - path[i - 1].X, 2) + Math.Pow(path[i].Y - path[i - 1].Y, 2));
        var outer = new double[path.Count];
        var inner = new double[path.Count];
        for (var i = 0; i < path.Count; i++)
        {
            outer[i] = inner[i] = half;
            var onGrip = iG0 >= 0 && i >= iG0 && i <= iG1;
            var t = onGrip ? Math.Clamp((path[i].X - g0) / (g1 - g0), 0, 1) : -1;
            switch (st)
            {
                case "bamboo" when t >= 0:
                    // Knuckles along the grip, about every 26 mm.
                    var joints = Math.Max(2, (int)Math.Round((g1 - g0) / 26));
                    var bump = Enumerable.Range(1, joints - 1).Sum(k => Math.Exp(-Math.Pow((t - (double)k / joints) * (g1 - g0) / 1.3, 2)));
                    outer[i] = inner[i] = half + 0.9 * Math.Min(1, bump);
                    break;
                case "taper" when t >= 0:
                    // Thick in the middle of the grip, back to the legs' thickness at its ends.
                    outer[i] = inner[i] = half * (1 + TaperGrow * Math.Sin(Math.PI * t));
                    break;
                case "finger" when t >= 0:
                    // Four finger hollows under the grip, with ridges between them.
                    inner[i] = half + 3.5 * (0.5 + 0.5 * Math.Cos(2 * Math.PI * 4 * t)) * Math.Pow(Math.Sin(Math.PI * t), 0.5);
                    break;
            }
        }

        var m = Sweep(path, outer, inner, W, out var startPoly, out var endPoly);
        if (st == "blocks")
        {
            // A block inside each corner: from the drawer face up beside the leg (clear of the screw hole), curving into
            // the grip's underside with a round fillet. Rounded on top and chamfered on the bed like the rest.
            double h0 = half - 0.5, bx = half + Math.Min(7, S / 6), under = top - half, fr = Math.Min(10, under / 2);
            var outline = new List<(double X, double Y)> { (h0, 0), (bx, 0), (bx, under - fr) };
            for (var k = 1; k < 12; k++) { var a = Math.PI - Math.PI / 2 * k / 12; outline.Add((bx + fr + fr * Math.Cos(a), under - fr + fr * Math.Sin(a))); }
            outline.AddRange([(bx + fr, under), (bx + fr + 4, under), (bx + fr + 4, under + half), (h0, under + half)]);   // ends inside the bar
            var block = Loft(outline, SideRows(W), (h0 + 2.8, under + 1));   // inside even the rounded top
            m.Merge(block);
            m.Merge(Fix(Warp(block, (x, y, z) => (S - x, y, z))));
        }

        // The feet: the leg's own cross-section, from the drawer face to just into the band, with the pilot hole.
        var hole = HandleHole(s.Screw) / 2;
        foreach (var (cx, poly) in new[] { (path[0].X, startPoly), (path[^1].X, endPoly) })
        {
            var cup = new Mesh().Radial(144, [0, foot + 0.5], (a, _) => PolarRadius(poly, a), [foot + 0.5 - depth, foot + 0.5], (_, _) => hole);
            m.Merge(Fix(Warp(cup, (x, y, z) => (x + cx, foot + 0.5 - z, y + W / 2))));
        }

        var faceY = top + half;   // the grip's face, away from the drawer
        if (st == "dots")
        {
            // Raised dots in a staggered grid on the face of the straight grip.
            var row = 0;
            for (var z = 3.2; z <= W - 3.6; z += 3.9, row++)
                for (var x = g0 + 4 + (row % 2) * 2.25; x <= g1 - 4; x += 4.5)
                {
                    var dot = new Mesh().Radial(24, [0, 0.4, 0.9 + 0.4], (_, j) => j == 2 ? 0.75 : 1.4);
                    m.Merge(Fix(Warp(dot, (dx, dy, dz) => (dx + x, faceY - 0.4 + dz, dy + z))));
                }
        }
        if (st == "ribbed")
        {
            // Round ribs across the grip's face, standing up from the bed side (their ends are flat).
            var n = Math.Max(3, (int)((g1 - g0 - 8) / 5));
            for (var k = 0; k <= n; k++)
            {
                var x = g0 + 4 + (g1 - g0 - 8) * k / n;
                m.Merge(Fix(Moved(new Mesh().Radial(32, [BedChamfer, W - EdgeRound * 0.6], (_, _) => 1.2), x, faceY - 0.3)));
            }
        }
        if (st == "label")
        {
            // A frame on the grip's face for a card (up to 0.6 mm thick): a floor and a lip along the bed side, and a
            // wall and a lip at each end. The card slides in from the open top edge. Every piece grows up from the bed,
            // so nothing overhangs.
            double x0 = g0 + 1, x1 = g1 - 1;
            m.Merge(Fix(new Mesh().Box(x0, faceY - 1.2, 0, x1, faceY + LabelGap, LabelEdge)));
            m.Merge(Fix(new Mesh().Box(x0, faceY + LabelGap, 0, x1, faceY + 1.6, LabelHold)));
            foreach (var (a, b, c, d) in new[] { (x0, x0 + LabelEdge, x0, x0 + LabelHold), (x1 - LabelEdge, x1, x1 - LabelHold, x1) })
            {
                m.Merge(Fix(new Mesh().Box(a, faceY - 1.2, 0, b, faceY + LabelGap, W)));
                m.Merge(Fix(new Mesh().Box(c, faceY + LabelGap, 0, d, faceY + 1.6, W)));
            }
        }
        return m;
    }

    /// <summary>
    /// A rounded cross-section swept along <paramref name="path"/> (X, Y), from Z 0 (the bed) to <paramref name="w"/>:
    /// <paramref name="outer"/> to the left of the path and <paramref name="inner"/> to the right at each point,
    /// mitred at corners, its top edges rounded and its bed edges chamfered. The end sections come back (as X along
    /// the end's normal times the offset, and Z − w/2) for the feet.
    /// </summary>
    static Mesh Sweep(List<(double X, double Y)> path, double[] outer, double[] inner, double w,
                      out List<(double X, double Y)> startPoly, out List<(double X, double Y)> endPoly)
    {
        var n = path.Count;
        (double X, double Y) Normal(int i)   // of the segment from point i to i + 1, to its left
        {
            double tx = path[i + 1].X - path[i].X, ty = path[i + 1].Y - path[i].Y, len = Math.Sqrt(tx * tx + ty * ty);
            return (-ty / len, tx / len);
        }
        List<(double U, double V)> Section(double o, double i)
        {
            var rc = Math.Min(EdgeRound, Math.Min(Math.Min(o, i), w / 4));
            var sec = new List<(double U, double V)> { (-i + BedChamfer, 0), (o - BedChamfer, 0), (o, BedChamfer) };
            for (var k = 0; k <= 6; k++) { var a = Math.PI / 2 * k / 6; sec.Add((o - rc + rc * Math.Cos(a), w - rc + rc * Math.Sin(a))); }
            for (var k = 0; k <= 6; k++) { var a = Math.PI / 2 + Math.PI / 2 * k / 6; sec.Add((-i + rc + rc * Math.Cos(a), w - rc + rc * Math.Sin(a))); }
            sec.Add((-i, BedChamfer));
            return sec;
        }
        var rings = new List<List<(double, double, double)>>();
        startPoly = endPoly = [];
        for (var i = 0; i < n; i++)
        {
            var n1 = Normal(Math.Max(i - 1, 0));
            var n2 = Normal(Math.Min(i, n - 2));
            double mx = n1.X + n2.X, my = n1.Y + n2.Y, ml = Math.Sqrt(mx * mx + my * my);
            mx /= ml; my /= ml;
            var k = 1 / Math.Max(mx * n1.X + my * n1.Y, 0.3);
            var sec = Section(outer[i], inner[i]);
            rings.Add(sec.Select(p => (path[i].X + mx * p.U * k, path[i].Y + my * p.U * k, p.V)).ToList());
            if (i == 0) startPoly = sec.Select(p => (mx * p.U, p.V - w / 2)).ToList();
            if (i == n - 1) endPoly = sec.Select(p => (mx * p.U, p.V - w / 2)).ToList();
        }
        return Tube(rings);
    }

    // ---- bars printed grip side down -----------------------------------------------------------------

    static Mesh GripDown(HandleSpec s)
    {
        double S = s.Spacing, post = HandlePost / 2, top = s.Out, G = HandleGrip;
        var depth = Math.Min(top - G - 1, HoleDepth(s.Screw));
        var hole = HandleHole(s.Screw) / 2;
        var w = Math.Clamp(s.Wide, HandlePost, 30) / 2;
        const int arc = 24;
        var outline = new List<(double X, double Y)>();
        if (s.Style == "square") outline = [(-w, -w), (S + w, -w), (S + w, w), (-w, w)];
        else if (s.Style == "hexbar")
        {
            // A long hexagon: flat along the grip, a point beyond each post.
            var tip = w * 1.6;
            outline = [(-tip, 0), (-tip + w, -w), (S + tip - w, -w), (S + tip, 0), (S + tip - w, w), (-tip + w, w)];
        }
        else
        {
            var bow = s.Style == "bow";
            double Half(double x) => w + (bow ? w * 0.5 * Math.Sin(Math.PI * Math.Clamp(x / S, 0, 1)) : 0);
            for (var i = 0; i <= arc; i++) { var a = -Math.PI / 2 + Math.PI * i / arc; outline.Add((S + w * Math.Cos(a), w * Math.Sin(a))); }
            if (bow) for (var i = 47; i >= 1; i--) { var x = S * i / 48; outline.Add((x, Half(x))); }
            for (var i = 0; i <= arc; i++) { var a = Math.PI / 2 + Math.PI * i / arc; outline.Add((w * Math.Cos(a), w * Math.Sin(a))); }
            if (bow) for (var i = 1; i < 48; i++) { var x = S * i / 48; outline.Add((x, -Half(x))); }
        }
        // The face you touch is on the bed: a small chamfer there, the other edges rounded.
        var m = Loft(outline, SideRows(G));

        Func<double, int, double> postShape = s.Style == "square"
            ? (a, _) => post / Math.Max(Math.Abs(Math.Cos(a)), Math.Abs(Math.Sin(a)))
            : (_, _) => post;
        foreach (var x in new[] { 0.0, S })
            m.Merge(Fix(Moved(new Mesh().Radial(s.Style == "square" ? 96 : Around(post), [G - 1, top], postShape, [top - depth, top], (_, _) => hole), x, 0)));
        return m;
    }

    /// <summary>Heights and insets for a solid h high: a small chamfer on the bed, its top edges rounded.</summary>
    static List<(double Z, double Inset)> SideRows(double h)
    {
        var rows = new List<(double Z, double Inset)> { (0, BedChamfer), (BedChamfer, 0), (h - EdgeRound, 0) };
        for (var k = 1; k <= 6; k++) { var a = Math.PI / 2 * k / 6; rows.Add((h - EdgeRound + EdgeRound * Math.Sin(a), EdgeRound * (1 - Math.Cos(a)))); }
        return rows;
    }

    /// <summary>
    /// An outline stacked at heights, each inset by its amount (mitred), capped top and bottom: convex, or seen whole
    /// from <paramref name="capAt"/>.
    /// </summary>
    static Mesh Loft(List<(double X, double Y)> outline, List<(double Z, double Inset)> rows, (double X, double Y)? capAt = null)
    {
        // Counter-clockwise, so the left of each edge is inside.
        var area = 0.0;
        for (var i = 0; i < outline.Count; i++) { var p = outline[i]; var q = outline[(i + 1) % outline.Count]; area += p.X * q.Y - q.X * p.Y; }
        if (area < 0) outline = Enumerable.Reverse(outline).ToList();
        var n = outline.Count;
        (double X, double Y) In(int i)
        {
            var p = outline[i]; var q = outline[(i + 1) % n];
            double ex = q.X - p.X, ey = q.Y - p.Y, len = Math.Sqrt(ex * ex + ey * ey);
            return (-ey / len, ex / len);
        }
        var dirs = new (double X, double Y, double K)[n];
        for (var i = 0; i < n; i++)
        {
            var a = In((i - 1 + n) % n); var b = In(i);
            double mx = a.X + b.X, my = a.Y + b.Y, ml = Math.Sqrt(mx * mx + my * my);
            dirs[i] = (mx / ml, my / ml, 1 / Math.Max((mx * a.X + my * a.Y) / ml, 0.3));
        }
        var rings = rows.Select(r => outline.Select((p, i) => (p.X + dirs[i].X * r.Inset * dirs[i].K, p.Y + dirs[i].Y * r.Inset * dirs[i].K, r.Z)).ToList()).ToList();
        return Tube(rings, capAt);
    }

    // ---- knobs, printed post down ------------------------------------------------------------------

    static Mesh Knob(HandleSpec s)
    {
        var st = s.Style;
        double p = HandlePost / 2, rim = st == "ball" ? 0.5 : 3;
        double topH = st == "knob" ? 4 : st is "brick" or "hexknob" or "squareknob" ? 0.8 : 1.5;   // a dome, or the top edge's rounding
        double extra = st is "paw" or "brick" ? 1.7 : 0;              // pads or studs on top
        var H = s.Out - extra;

        // The knob's outline seen from above, sized from the width; made smaller until its 45° flare fits.
        var size = st == "tknob" ? Math.Clamp(s.Wide / 2, 12, 40) : st == "brick" ? Math.Clamp(s.Wide / 2 * 0.8, 8, 22) : Math.Clamp(s.Wide / 2, 10, 30);
        Func<double, double> shape;
        double flare, postLen;
        while (true)
        {
            var sz = size;
            if (st == "tknob")
            {
                var poly = Stadium(sz, 7);
                shape = a => PolarRadius(poly, a);
            }
            else if (st == "brick")
            {
                var poly = RoundRect(sz, sz, 2);
                shape = a => PolarRadius(poly, a);
            }
            else if (st == "hexknob")
            {
                var poly = Enumerable.Range(0, 6).Select(k => (sz * Math.Cos(Math.PI / 3 * k + Math.PI / 6), sz * Math.Sin(Math.PI / 3 * k + Math.PI / 6))).ToList();
                shape = a => PolarRadius(poly, a);
            }
            else if (st == "squareknob")
            {
                var poly = RoundRect(sz * 0.85, sz * 0.85, 3);
                shape = a => PolarRadius(poly, a);
            }
            else if (st == "star")
                shape = a => sz * (0.72 + 0.28 * Math.Cos(5 * (a - Math.PI / 2)));   // five round points, one up
            else if (st == "flower")
                shape = a => sz * (0.86 + 0.14 * Math.Cos(6 * a));
            else if (st == "heart")
            {
                var poly = Heart(sz);
                shape = a => PolarRadius(poly, a);
            }
            else if (st == "ball")
            {
                topH = sz * 0.9;   // nearly a ball on top of the 45° cone
                shape = _ => sz;
            }
            else if (st == "ridged")
            {
                var ridges = Math.Max(10, (int)Math.Round(2 * Math.PI * sz / 6));
                shape = a => sz - 0.8 + 0.8 * Math.Cos(a * ridges);
            }
            else shape = _ => sz;
            var f = shape;
            // 15% taller than 45° outwards, because a side that turns (a T-bar's ends) leans out more than its radius does.
            flare = (Enumerable.Range(0, 360).Max(i => f(2 * Math.PI * i / 360)) - p) * 1.15;
            postLen = H - flare - rim - topH;
            if (postLen >= 3 || size <= 8) break;
            size -= 0.5;
        }
        if (postLen < 1) throw new InvalidOperationException("This knob needs to stand out further: make it smaller across, or stand it out more.");

        // The rows, from the bed up: the post, the 45° flare out to the outline, the rim, then the top.
        var rows = new List<(double Z, Func<double, double> R)> { (0, _ => p), (postLen, _ => p) };
        for (var j = 1; j <= 8; j++) { var t = j / 8.0; var f = shape; rows.Add((postLen + flare * t, a => p + (f(a) - p) * t)); }   // straight out
        var zr = postLen + flare + rim;
        rows.Add((zr, shape));
        if (st is "knob" or "ball")
        {
            var frac = st == "ball" ? 0.96 : 0.85;   // how far round the dome goes before its flat top
            var steps = st == "ball" ? 16 : 8;
            for (var j = 1; j <= steps; j++)
            {
                var phi = Math.PI / 2 * frac * j / steps;
                var f = shape;
                rows.Add((zr + topH * Math.Sin(phi) / Math.Sin(Math.PI / 2 * frac), a => f(a) * Math.Cos(phi)));
            }
        }
        else
            for (var j = 1; j <= 4; j++)
            {
                var phi = Math.PI / 2 * j / 4;
                var f = shape;
                rows.Add((zr + topH * Math.Sin(phi), a => f(a) - topH * (1 - Math.Cos(phi))));
            }

        // Built upside down (the hole from the top, as Radial makes it), then turned over: the hole opens at the bed.
        var depth = Math.Min(HoleDepth(s.Screw), postLen + flare - 1);
        var hole = HandleHole(s.Screw) / 2;
        var zs = rows.Select(r => H - r.Z).Reverse().ToArray();
        var rs = rows.Select(r => r.R).Reverse().ToArray();
        var flipped = new Mesh().Radial(st == "ridged" ? 360 : 144, zs, (a, j) => rs[j](a), [H - depth, H], (_, _) => hole);
        var m = Fix(Warp(flipped, (x, y, z) => (x, y, H - z)));

        if (st == "paw")
        {
            // A big pad and four toes, raised on the flat top.
            var R = size;
            m.Merge(Pad(0, -R * 0.2, R * 0.36, R * 0.28, H));
            foreach (var deg in new[] { 35.0, 75, 105, 145 })
            {
                var a = deg * Math.PI / 180;
                m.Merge(Pad(R * 0.52 * Math.Cos(a), R * 0.52 * Math.Sin(a) - R * 0.02, R * 0.14, R * 0.17, H));
            }
        }
        if (st == "brick")
            foreach (var (sx, sy) in new[] { (-1, -1), (1, -1), (1, 1), (-1, 1) })
                m.Merge(Pad(sx * size / 2, sy * size / 2, size * 0.3, size * 0.3, H));
        return m;
    }

    /// <summary>A raised pad (an ellipse rx by ry) on a top at <paramref name="z"/>, 1.7 mm high with a soft edge.</summary>
    static Mesh Pad(double cx, double cy, double rx, double ry, double z)
    {
        double R(double a) => rx * ry / Math.Sqrt(Math.Pow(ry * Math.Cos(a), 2) + Math.Pow(rx * Math.Sin(a), 2));
        var pad = new Mesh().Radial(72, [z - 0.4, z + 1.3, z + 1.7], (a, j) => j == 2 ? R(a) - 0.4 : R(a));
        return Fix(Moved(pad, cx, cy));
    }

    // ---- the cup pull -----------------------------------------------------------------------------

    /// <summary>
    /// A 1930s cup pull: a plate with a hood over a finger hollow, open at the bottom. It prints with that opening on
    /// the bed and the plate standing up. The hood narrows as it rises like a dome, but never steeper than 45°, so it
    /// needs no supports. The screws go through the plate, beside the hood, into the drawer.
    /// </summary>
    static Mesh Cup(HandleSpec s)
    {
        double S = s.Spacing, plate = 4, t = 2.4;
        double a = S / 2 - 7.5, b = s.Out - plate, c = Math.Clamp(s.Wide * 2, 24, 60);
        var hoodTop = HoodOuter(a, b, c, t);
        double hx = S / 2, z1 = Math.Ceiling(hoodTop + 3), zh = z1 / 2, cell = 4.5, x0 = -S / 2 - 9, x1 = S / 2 + 9;
        var holeR = CupHole(s.Screw) / 2;
        var m = new Mesh();
        // The plate in pieces round the two screw cells (y from -plate to 0, the hood in front of it).
        m.Merge(Fix(new Mesh().Box(x0, -plate, 0, -hx - cell, 0, z1)));
        m.Merge(Fix(new Mesh().Box(-hx + cell, -plate, 0, hx - cell, 0, z1)));
        m.Merge(Fix(new Mesh().Box(hx + cell, -plate, 0, x1, 0, z1)));
        foreach (var cx in new[] { -hx, hx })
        {
            m.Merge(Fix(new Mesh().Box(cx - cell, -plate, 0, cx + cell, 0, zh - cell)));
            m.Merge(Fix(new Mesh().Box(cx - cell, -plate, zh + cell, cx + cell, 0, z1)));
            // The cell: a square (a little bigger, into its neighbours) with the round hole through it.
            var ring = new Mesh().Radial(96, [0, plate], (ang, _) => (cell + 0.3) / Math.Max(Math.Abs(Math.Cos(ang)), Math.Abs(Math.Sin(ang))),
                [0, plate], (_, _) => holeR);
            m.Merge(Fix(Warp(ring, (x, y, z) => (x + cx, z - plate, y + zh))));
        }
        m.Merge(Hood(a, b, c, t));
        return m;
    }

    /// <summary>
    /// How far a dome's side reaches at height z: an ellipse (r across, c up) until it gets as steep as 45°, then a
    /// straight 45° line in to 0.
    /// </summary>
    static double Dome(double r, double c, double z)
    {
        var zs = c * c / Math.Sqrt(r * r + c * c);   // where the ellipse's slope is 45°
        return z <= zs ? r * Math.Sqrt(Math.Max(0, 1 - z * z / (c * c))) : Math.Max(0, r * Math.Sqrt(1 - zs * zs / (c * c)) - (z - zs));
    }

    /// <summary>The height where a hood b out from the plate meets it.</summary>
    static double HoodTop(double b, double c)
    {
        var zs = c * c / Math.Sqrt(b * b + c * c);
        return zs + b * Math.Sqrt(1 - zs * zs / (c * c));
    }

    /// <summary>
    /// How high the hood's smooth outside rises: a quarter ellipsoid tall enough to stay at least 0.8 of the wall
    /// outside the inside, which is limited to 45° (see <see cref="Hood"/>).
    /// </summary>
    static double HoodOuter(double a, double b, double c, double t)
    {
        double ci = c - t, top = Math.Max(c, HoodTop(b - t, ci) + t);
        bool Fits(double co)
        {
            for (var z = 0.0; z <= co; z += 0.25)
            {
                var f = Math.Sqrt(Math.Max(0, 1 - z * z / (co * co)));
                if (a * f - Dome(a - t, ci, z) < t * 0.8 && Dome(a - t, ci, z) > 0) return false;
                if (b * f - Dome(b - t, ci, z) < t * 0.8 && Dome(b - t, ci, z) > 0) return false;
            }
            return true;
        }
        while (!Fits(top)) top += 0.5;
        return top;
    }

    /// <summary>
    /// The cup's hood: at each height a half-ellipse shell, open at the bed and joined 1 mm into the plate. The outside
    /// is a smooth quarter ellipsoid (a across, b out from the plate, <see cref="HoodOuter"/> high): its top faces up, so
    /// it can be round. The inside is the roof over your fingers, so it narrows as <see cref="Dome"/> says, never
    /// steeper than 45°, and needs no supports. The wall is t thick at the bed and thicker near the top.
    /// </summary>
    static Mesh Hood(double a, double b, double c, double t)
    {
        const int arc = 48;
        var top = HoodOuter(a, b, c, t);
        var rows = (int)Math.Ceiling(top / 0.5);
        List<(double X, double Y, double Z)> Ring(double z)
        {
            var e = Math.Sqrt(Math.Max(0, 1 - z * z / (top * top)));
            double ao = a * e, bo = b * e, ai = Math.Min(Dome(a - t, c - t, z), Math.Max(0, ao - t * 0.8)), bi = Math.Min(Dome(b - t, c - t, z), Math.Max(0, bo - t * 0.8));
            var r = new List<(double X, double Y, double Z)> { (ao, -1, z) };
            for (var k = 0; k <= arc; k++) { var f = Math.PI * k / arc; r.Add((ao * Math.Cos(f), bo * Math.Sin(f), z)); }
            r.Add((-ao, -1, z));
            r.Add((-ai, -1, z));
            for (var k = arc; k >= 0; k--) { var f = Math.PI * k / arc; r.Add((ai * Math.Cos(f), bi * Math.Sin(f), z)); }
            r.Add((ai, -1, z));
            return r;
        }
        var rings = Enumerable.Range(0, rows + 1).Select(i => Ring(top * i / rows)).ToList();
        var m = new Mesh();
        var n = rings[0].Count;
        void Tri((double X, double Y, double Z) p, (double X, double Y, double Z) q, (double X, double Y, double Z) r)
        {
            if (p != q && q != r && p != r) m.Triangle(p, q, r);
        }
        for (var i = 0; i < rows; i++)
            for (var j = 0; j < n; j++)
            {
                var j1 = (j + 1) % n;
                Tri(rings[i][j], rings[i + 1][j], rings[i + 1][j1]);
                Tri(rings[i][j], rings[i + 1][j1], rings[i][j1]);
            }
        // The ends: the outer arc (points 0 to arc + 2) joined to the inner one, which runs the other way.
        foreach (var (ring, up) in new[] { (rings[0], false), (rings[^1], true) })
        {
            var half = arc + 3;
            for (var j = 0; j + 1 < half; j++)
            {
                var o0 = ring[j]; var o1 = ring[j + 1]; var i0 = ring[n - 1 - j]; var i1 = ring[n - 2 - j];
                if (up) { Tri(o0, i1, o1); Tri(o0, i0, i1); } else { Tri(o0, o1, i1); Tri(o0, i1, i0); }
            }
        }
        return Fix(m);
    }

    // ---- shared pieces ----------------------------------------------------------------------------

    /// <summary>
    /// Rings of points (all the same count, each a closed loop) joined one to the next, the first and last capped:
    /// a closed solid, turned the right way out.
    /// </summary>
    static Mesh Tube(List<List<(double X, double Y, double Z)>> rings, (double X, double Y)? capAt = null)
    {
        var m = new Mesh();
        int n = rings.Count, k = rings[0].Count;
        for (var i = 0; i + 1 < n; i++)
            for (var j = 0; j < k; j++)
            {
                var j1 = (j + 1) % k;
                m.Triangle(rings[i][j], rings[i + 1][j], rings[i + 1][j1]);
                m.Triangle(rings[i][j], rings[i + 1][j1], rings[i][j1]);
            }
        (double, double, double) Centre(List<(double X, double Y, double Z)> r) =>
            capAt is { } c ? (c.X, c.Y, r.Average(p => p.Z)) : (r.Average(p => p.X), r.Average(p => p.Y), r.Average(p => p.Z));
        var c0 = Centre(rings[0]);
        var c1 = Centre(rings[^1]);
        for (var j = 0; j < k; j++)
        {
            var j1 = (j + 1) % k;
            m.Triangle(c0, rings[0][j], rings[0][j1]);
            m.Triangle(c1, rings[^1][j1], rings[^1][j]);
        }
        return Fix(m);
    }

    /// <summary>The same solid, its triangles turned to face outwards (by the sign of its volume).</summary>
    static Mesh Fix(Mesh m)
    {
        var vol = m.Faces.Sum(t => (double)t[0].X * ((double)t[1].Y * t[2].Z - (double)t[1].Z * t[2].Y)
                                 - (double)t[0].Y * ((double)t[1].X * t[2].Z - (double)t[1].Z * t[2].X)
                                 + (double)t[0].Z * ((double)t[1].X * t[2].Y - (double)t[1].Y * t[2].X));
        if (vol >= 0) return m;
        var r = new Mesh();
        foreach (var t in m.Faces) r.Triangle((t[0].X, t[0].Y, t[0].Z), (t[2].X, t[2].Y, t[2].Z), (t[1].X, t[1].Y, t[1].Z));
        return r;
    }

    /// <summary>Every point moved by <paramref name="f"/> (the winding is put right by <see cref="Fix"/>).</summary>
    static Mesh Warp(Mesh m, Func<double, double, double, (double, double, double)> f)
    {
        var r = new Mesh();
        foreach (var t in m.Faces) r.Triangle(f(t[0].X, t[0].Y, t[0].Z), f(t[1].X, t[1].Y, t[1].Z), f(t[2].X, t[2].Y, t[2].Z));
        return r;
    }

    /// <summary>Moved so it sits in the plate's corner: its lowest X and Y at 0 (Z already starts at the bed).</summary>
    static Mesh OnPlate(Mesh m)
    {
        var pts = m.Faces.SelectMany(t => t).ToList();
        return Moved(m, -pts.Min(p => p.X), -pts.Min(p => p.Y));
    }

    /// <summary>How far from the origin a convex outline round it is, in the direction <paramref name="a"/>.</summary>
    static double PolarRadius(IReadOnlyList<(double X, double Y)> poly, double a)
    {
        double dx = Math.Cos(a), dy = Math.Sin(a), best = double.MaxValue;
        for (var i = 0; i < poly.Count; i++)
        {
            var p = poly[i]; var q = poly[(i + 1) % poly.Count];
            double ex = q.X - p.X, ey = q.Y - p.Y, det = -dx * ey + ex * dy;
            if (Math.Abs(det) < 1e-12) continue;
            double t = (-p.X * ey + ex * p.Y) / det, u = (dx * p.Y - dy * p.X) / det;
            if (t > 1e-9 && u >= -1e-9 && u <= 1 + 1e-9) best = Math.Min(best, t);
        }
        return best == double.MaxValue ? 0 : best;
    }

    /// <summary>A heart sz wide each side of the middle, point down, centred on its box (it's whole seen from there).</summary>
    static List<(double X, double Y)> Heart(double sz)
    {
        var pts = Enumerable.Range(0, 96).Select(k =>
        {
            var t = 2 * Math.PI * k / 96;
            return (X: 16 * Math.Pow(Math.Sin(t), 3), Y: 13 * Math.Cos(t) - 5 * Math.Cos(2 * t) - 2 * Math.Cos(3 * t) - Math.Cos(4 * t));
        }).ToList();
        double cy = (pts.Max(q => q.Y) + pts.Min(q => q.Y)) / 2, k = sz / 16;
        return pts.Select(q => (q.X * k, (q.Y - cy) * k)).ToList();
    }

    /// <summary>A rounded rectangle round the origin: half-width hx, half-height hy, corners of radius rc.</summary>
    static List<(double X, double Y)> RoundRect(double hx, double hy, double rc)
    {
        var poly = new List<(double X, double Y)>();
        foreach (var (cx, cy, a0) in new[] { (hx - rc, hy - rc, 0.0), (-hx + rc, hy - rc, 90.0), (-hx + rc, -hy + rc, 180.0), (hx - rc, -hy + rc, 270.0) })
            for (var k = 0; k <= 6; k++) { var a = (a0 + 90.0 * k / 6) * Math.PI / 180; poly.Add((cx + rc * Math.Cos(a), cy + rc * Math.Sin(a))); }
        return poly;
    }

    /// <summary>A stadium round the origin: half-length l (to the ends of its round caps), half-width w.</summary>
    static List<(double X, double Y)> Stadium(double l, double w)
    {
        var poly = new List<(double X, double Y)>();
        for (var k = 0; k <= 16; k++) { var a = -Math.PI / 2 + Math.PI * k / 16; poly.Add((l - w + w * Math.Cos(a), w * Math.Sin(a))); }
        for (var k = 0; k <= 16; k++) { var a = Math.PI / 2 + Math.PI * k / 16; poly.Add((-l + w + w * Math.Cos(a), w * Math.Sin(a))); }
        return poly;
    }
}
