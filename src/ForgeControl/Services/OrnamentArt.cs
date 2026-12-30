using System.Globalization;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>
/// The scenes on the ornaments, drawn as layers of flat shapes: each has a color (1 is the plate's own) and a height.
/// Drawn 100 units tall round (0, 0), with y up.
/// </summary>
public static partial class OrnamentArt
{
    /// <param name="Slot">0: the bare plate. 1 to 4: the color there.</param>
    /// <param name="Plate">Null: the plate follows what is on it.</param>
    /// <param name="Letters">The name's letter height, in units.</param>
    public sealed record Picture(byte[] Slot, byte[] Level, bool[]? Plate, List<PictureColors.Rgb> Look, double Letters, double? RingX, (double X, double Y)? Hole = null);

    static PictureColors.Rgb C(uint v) => new((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    static readonly PictureColors.Rgb Night = C(0x1C2A48), Snow = C(0xF4F4F0), Red = C(0xB3202A), Green = C(0x1F6B3A), Gold = C(0xE8A93A), Ember = C(0xE86A24), Ice = C(0x3B82D0), Coal = C(0x20242C);

    sealed class Sheet
    {
        public readonly List<(int Slot, int Level, Geometry Shape, Geometry? Clip)> Layers = new();
        public Geometry? Plate, Clip;
        public double? RingX;
        public (double X, double Y)? Hole;
        public double Letters;
        public string Font = "Segoe UI";
        public void Put(int slot, int level, params Geometry[] shapes) => Layers.Add((slot, level, All(shapes), Clip));

        /// <summary>Words as big as fit a box, on a curve when bent (its height at x is -x² / bend).</summary>
        public void Write(int slot, int level, string text, double x, double y, double wide, double cap, double bend = 0, bool isName = true, double least = 3.4)
        {
            if (text.Length == 0) return;
            var g = TextMesh.Geometry(text, 10, Font, true);
            var b = g.Bounds;
            if (b.IsEmpty) return;
            double per = TextMesh.Measure(text, 10, Font).Width / b.Width, k = Math.Min(cap / 10, wide / (b.Width * per));
            if (b.Height * per * k > cap * 1.45) k = cap * 1.45 / (b.Height * per);
            if (k * 10 < least) throw new InvalidOperationException("The name is too long for this one. Make it shorter, or pick another ornament.");
            if (isName) Letters = k * 10;
            var flat = PathGeometry.CreateFromGeometry(g).GetFlattenedPathGeometry(0.05, ToleranceType.Absolute);
            Point To(Point p) { double u = (p.X - b.X - b.Width / 2) * per * k, v = -(p.Y - b.Y - b.Height / 2) * per * k; return new(x + u, y + v - (bend != 0 ? u * u / bend : 0)); }
            var made = new PathGeometry { FillRule = flat.FillRule };
            foreach (var f in flat.Figures)
            {
                var points = f.Segments.SelectMany(s => s switch { PolyLineSegment p => p.Points.AsEnumerable(), LineSegment l => [l.Point], _ => [] }).Select(To);
                made.Figures.Add(new PathFigure(To(f.StartPoint), [new PolyLineSegment(points, false)], true));
            }
            Layers.Add((slot, level, made, null));
        }
    }

    public static Picture Draw(string scene, string name, string more, string font, Field.Grid g, double unit) => TextMesh.OnSta(() =>
    {
        var s = new Sheet { Font = string.IsNullOrWhiteSpace(font) ? "Segoe UI" : font };
        var look = scene switch
        {
            "family" => Family(s, name, more), "cabin" => Cabin(s, name, more), "stag" => Stag(s, name, more), "truck" => Truck(s, name, more), "globe" => Globe(s, name, more), "tree" => Tree(s, name, more),
            "wreath" => Wreath(s, name, more), "stocking" => Stocking(s, name, more), "sweater" => Sweater(s, name, more), "star" => Star(s, name, more), _ => Snowflake(s, name, more),
        };
        byte[] slot = new byte[g.Count], level = new byte[g.Count];
        foreach (var l in s.Layers)
        {
            var on = Mask(l.Shape, l.Clip, g, unit);
            for (var i = 0; i < on.Length; i++) if (on[i]) (slot[i], level[i]) = ((byte)l.Slot, (byte)l.Level);
        }
        return new Picture(slot, level, s.Plate != null ? Mask(s.Plate, null, g, unit) : null, look, s.Letters, s.RingX, s.Hole);
    });

    static bool[] Mask(Geometry shape, Geometry? clip, Field.Grid g, double unit)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // Units to dots, row 0 at the bottom; a dot's middle is the grid's point.
            dc.PushTransform(new MatrixTransform(unit / g.Cell, 0, 0, unit / g.Cell, -g.X / g.Cell + 0.5, -g.Y / g.Cell + 0.5));
            if (clip != null) dc.PushClip(clip);
            dc.DrawGeometry(Brushes.Black, null, shape);
        }
        var bmp = new RenderTargetBitmap(g.W, g.H, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(visual);
        var px = new byte[g.Count * 4];
        bmp.CopyPixels(px, g.W * 4, 0);
        var on = new bool[g.Count];
        for (var i = 0; i < on.Length; i++) on[i] = px[i * 4 + 3] >= 128;
        return on;
    }

    // ---- shapes ----------------------------------------------------------------------------------------------------

    static Geometry All(params Geometry[] shapes)
    {
        if (shapes.Length == 1) return shapes[0];
        var all = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (var x in shapes) all.Children.Add(x);
        return all;
    }
    /// <summary>One outline round shapes that lie over each other, whichever way each was drawn.</summary>
    static Geometry Joined(params Geometry[] shapes) => shapes.Aggregate((a, b) => System.Windows.Media.Geometry.Combine(a, b, GeometryCombineMode.Union, null, 0.01, ToleranceType.Absolute));
    static Geometry All(IEnumerable<Geometry> shapes) => All(shapes.ToArray());
    static Geometry Path(string data) => System.Windows.Media.Geometry.Parse("F1 " + data);
    static Geometry Disc(double x, double y, double r) => new EllipseGeometry(new Point(x, y), r, r);
    static Geometry Oval(double x, double y, double rx, double ry) => new EllipseGeometry(new Point(x, y), rx, ry);
    static Geometry Box(double x0, double y0, double x1, double y1, double r = 0) => new RectangleGeometry(new Rect(new Point(x0, y0), new Point(x1, y1)), r, r);
    static Geometry Less(Geometry a, Geometry b) => System.Windows.Media.Geometry.Combine(a, b, GeometryCombineMode.Exclude, null, 0.01, ToleranceType.Absolute);
    static Geometry Ring(double x, double y, double r, double wide) => Less(Disc(x, y, r), Disc(x, y, r - wide));
    static Geometry Placed(Geometry g, double x, double y, double scale = 1, double turn = 0, bool flip = false)
    {
        var m = new Matrix();
        m.Scale(flip ? -scale : scale, scale);
        m.Rotate(turn);
        m.Translate(x, y);
        var all = new GeometryGroup { FillRule = FillRule.Nonzero, Transform = new MatrixTransform(m) };
        all.Children.Add(g);
        return all;
    }
    static Geometry Poly(params (double X, double Y)[] p)
    {
        var f = new PathFigure(new Point(p[0].X, p[0].Y), [new PolyLineSegment(p.Skip(1).Select(q => new Point(q.X, q.Y)), true)], true);
        return new PathGeometry([f], FillRule.Nonzero, null);
    }
    /// <summary>A smooth curve through the points.</summary>
    static List<(double X, double Y)> Curve(bool closed, params (double X, double Y)[] p)
    {
        var made = new List<(double, double)>();
        int n = p.Length;
        for (var i = 0; i < (closed ? n : n - 1); i++)
        {
            (double X, double Y) At(int k) => closed ? p[(k + n) % n] : p[Math.Clamp(k, 0, n - 1)];
            var (a, b, c, d) = (At(i - 1), At(i), At(i + 1), At(i + 2));
            for (var k = 0; k < 8; k++)
            {
                double t = k / 8.0;
                double On(double q, double r, double u, double v) => 0.5 * (2 * r + (u - q) * t + (2 * q - 5 * r + 4 * u - v) * t * t + (3 * r - q - 3 * u + v) * t * t * t);
                made.Add((On(a.X, b.X, c.X, d.X), On(a.Y, b.Y, c.Y, d.Y)));
            }
        }
        if (!closed) made.Add(p[^1]);
        return made;
    }
    static Geometry Line(double wide, params (double X, double Y)[] p)
    {
        var f = new PathFigure(new Point(p[0].X, p[0].Y), [new PolyLineSegment(p.Skip(1).Select(q => new Point(q.X, q.Y)), true)], false);
        return new PathGeometry([f]).GetWidenedPathGeometry(new Pen(Brushes.Black, wide) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, 0.01, ToleranceType.Absolute);
    }
    /// <summary>A horn or branch: a curve that gets thinner.</summary>
    static Geometry Taper(double from, double to, params (double X, double Y)[] p)
    {
        var c = Curve(false, p);
        return All(Enumerable.Range(0, c.Count - 1).Select(i => Line(from + (to - from) * i / (c.Count - 1.0), c[i], c[i + 1])));
    }
    /// <summary>Everything under a line of ground.</summary>
    static Geometry Ground(params (double X, double Y)[] p) => Poly([.. Curve(false, p), (p[^1].X, -80), (p[0].X, -80)]);
    static Geometry Rays(double x, double y, double r, double inner, int n, double turn = 0) =>
        Poly(Enumerable.Range(0, 2 * n).Select(i => (A: Math.PI / 2 + turn + i * Math.PI / n, R: i % 2 == 0 ? r : inner)).Select(q => (x + q.R * Math.Cos(q.A), y + q.R * Math.Sin(q.A))).ToArray());
    static Geometry Twinkle(double x, double y, double r) => Rays(x, y, r, r * 0.34, 4);

    static Geometry Flake(double x, double y, double r, double wide)
    {
        var g = new List<Geometry>();
        for (var i = 0; i < 6; i++)
        {
            double a = Math.PI / 2 + i * Math.PI / 3;
            (double, double) At(double d, double off = 0, double len = 0) => (x + d * Math.Cos(a) + len * Math.Cos(a + off), y + d * Math.Sin(a) + len * Math.Sin(a + off));
            g.Add(Line(wide, (x, y), At(r)));
            foreach (var side in new[] { -1, 1 }) g.Add(Line(wide, At(r * 0.52), At(r * 0.52, side * Math.PI / 3, r * 0.36)));
        }
        return All(g);
    }

    /// <summary>A fir: boughs that droop, wider toward the bottom. Its foot is at (x, y).</summary>
    static Geometry Fir(double x, double y, double high, double wide, int boughs = 5)
    {
        List<(double X, double Y)> right = [(0, high)];
        for (var i = 1; i <= boughs; i++)
        {
            double t = i / (double)boughs, w = wide / 2 * (0.24 + 0.76 * t), h = high * (1 - 0.88 * t);
            right.Add((w * 0.42, h + high * 0.07));
            right.Add((w, h));
            if (i < boughs) right.Add((w * 0.46, h + high * 0.012));
        }
        right.Add((wide * 0.07, high * 0.12));
        right.Add((wide * 0.07, 0));
        return Poly([.. right.Select(p => (x + p.X, y + p.Y)), .. right.AsEnumerable().Reverse().Select(p => (x - p.X, y + p.Y))]);
    }
    /// <summary>Snow lying on the ends of a fir's boughs.</summary>
    static Geometry FirSnow(double x, double y, double high, double wide, int boughs = 5)
    {
        var g = new List<Geometry> { Poly((x, y + high), (x + wide * 0.09, y + high * 0.87), (x + wide * 0.03, y + high * 0.89), (x - wide * 0.02, y + high * 0.86), (x - wide * 0.09, y + high * 0.87)) };
        for (var i = 1; i <= boughs; i++)
        {
            double t = i / (double)boughs, w = wide / 2 * (0.24 + 0.76 * t), h = high * (1 - 0.88 * t);
            foreach (var side in new[] { -1, 1 })
                g.Add(Poly((x + side * w, y + h), (x + side * w * 0.42, y + h + high * 0.07), (x + side * w * 0.36, y + h + high * 0.045), (x + side * w * 0.62, y + h + high * 0.022)));
        }
        return All(g);
    }

    /// <summary>A tree on an arched plaque with a name on every row of boughs, and the year at the top.</summary>
    static List<PictureColors.Rgb> Family(Sheet s, string names, string year)
    {
        var all = names.Split([',', ';', '\n', '\r'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (all.Length > 8) throw new InvalidOperationException("There's room for eight names.");
        static Geometry Arch(double half, double foot, double top, double r) =>
            Joined(Oval(0, top - half, half, half), Box(-half, foot + r, half, top - half), Box(-half, foot, half, foot + 2 * r, r));
        s.Plate = Arch(37, -50, 50, 2.5);
        s.Hole = (0, 42);
        s.Put(1, 3, Less(Arch(36.6, -49.6, 49.6, 2.2), Arch(32.4, -45.4, 45.4, 0.6)));
        // A groove round the frame, and a thin line inside it.
        s.Put(1, 2, Less(Arch(34.9, -47.9, 47.9, 1.4), Arch(34.0, -47.0, 47.0, 1)));
        s.Put(2, 1, Arch(32.4, -45.4, 45.4, 0.6));
        s.Put(1, 2, Less(Arch(31.0, -44.0, 44.0, 0.6), Arch(30.3, -43.3, 43.3, 0.6)));
        s.Put(1, 3, Ring(0, 42, 4.6, 2.2));
        // The sky: the plate's own color in the light panel.
        foreach (var (x, y, r) in new[] { (-21.0, 26.0, 2.7), (22, 20, 2.3), (-25, 4, 2.4), (26, -3, 2.6), (-27.5, -14, 2.1), (14, 34, 1.9), (-13, 35, 1.6), (28, -40, 2.2), (-27, -40, 2.4) }) s.Put(1, 2, Twinkle(x, y, r));
        foreach (var (x, y) in new[] { (-16.0, 15.0), (18, 8), (17, 29), (-28, 14), (28, 10), (-20, -4), (-14, -41.5), (15, -41.5) }) s.Put(1, 2, Disc(x, y, 0.85));
        s.Put(1, 3, Box(-4.4, -43, 4.4, -32));
        // Rows without a name carry baubles.
        string[] on = all.Length switch { 0 => ["", "", ""], 1 => ["", all[0]], 2 => [all[0], all[1], ""], _ => all };
        int rows = on.Length + 1;
        const double tip = 29, foot = -36.5;
        // The year's row is a little lower than the others.
        double each = (tip - foot) / (rows + 0.35);
        double Bottom(int i) => tip - 1.35 * each - (i * each);
        double first = Math.Min(10, each * 1.2);
        double Half(int i) => first + (28 - first) * i / Math.Max(1, rows - 1);
        double Sag(int i) => Half(i) * 0.17;
        for (var i = rows - 1; i >= 0; i--)
        {
            // Boughs that hang in the middle and turn up to a point at the ends, with needles along their edge.
            double y = Bottom(i), b = Half(i), sag = Sag(i), top = i == 0 ? tip : Bottom(i - 1) + 2, t = i == 0 ? 0.6 : Math.Min(b * 0.66, Half(i - 1) * 0.86);
            double Edge(double x) => y + sag * (x / b) * (x / b);
            var needles = Math.Max(4, (int)Math.Round(b / 1.9));
            List<(double X, double Y)> edge = [];
            for (var k = -needles; k <= needles; k++)
            {
                var x = b * k / needles;
                edge.Add((x, Edge(x) + (k == -needles || k == needles ? 0.9 : -0.15)));
                if (k < needles) edge.Add((x + b * 0.5 / needles, Edge(x + b * 0.5 / needles) + 0.75));
            }
            double shoulder = top + (i == 0 ? 0 : sag * 0.4);
            var left = Curve(false, (-t, shoulder), (-(t + b) / 2 + b * 0.05, (shoulder + y + sag) / 2 - each * 0.05), (-b, y + sag + 0.9));
            s.Put(3, 3, Poly([.. left, .. edge, .. left.AsEnumerable().Reverse().Select(p => (-p.X, p.Y))]));
            // A step under each row, as if it lay over the next.
            if (i < rows - 1) s.Put(3, 1, Line(0.9, [.. edge.Select(p => (p.X * 0.97, p.Y - 0.6))]));
            // Needles pressed into the ends of the boughs, clear of the name.
            foreach (var side in new[] { -1, 1 })
                foreach (var part in new[] { 0.90, 0.81 })
                    if (b * (1 - part) > 1.2) s.Put(3, 2, Line(0.55, (side * b * part, Edge(b * part) + 1.3), (side * b * (part - 0.05), Edge(b * part) + 1.3 + each * 0.16)));
        }
        for (var i = 0; i < rows; i++)
        {
            double y = Bottom(i), b = Half(i), sag = Sag(i), high = i == 0 ? each * 0.95 : each;
            if (i == 0) { if (year.Length > 0) s.Write(2, 4, year, 0, y + Math.Min(high * 0.42, b * 0.46), b * 1.4, Math.Min(4.6, high * 0.46), -b * b / sag, false, 2.6); else s.Put(2, 4, Twinkle(0, y + high * 0.48, 2.4)); }
            else if (on[i - 1].Length > 0) s.Write(2, 4, on[i - 1].ToUpperInvariant(), 0, y + high * 0.48, b * (rows < 6 ? 1.42 : 1.50), Math.Min(6, high * 0.52), -b * b / sag);
            else
            {
                var many = Math.Max(1, (int)(b * 0.62 / 5.4));
                for (var k = -many; k <= many; k++) { var x = k * 5.4; s.Put(k % 2 == 0 ? 4 : 2, 4, Disc(x, y + high * 0.42 + sag * (x / b) * (x / b), 1.5)); }
            }
        }
        s.Put(4, 4, Rays(0, tip + 1.5, 7, 3.1, 5));
        return [C(0x5A3A26), C(0xEFE2C6), C(0x35573F), Gold];
    }

    /// <summary>A ribbon with swallow tails, bent like <see cref="Sheet.Write"/>'s words.</summary>
    static (Geometry Front, Geometry Tails) Ribbon(double x, double y, double wide, double high, double bend, double tail = 9)
    {
        double Down(double u) => bend != 0 ? u * u / bend : 0;
        var us = Enumerable.Range(0, 25).Select(i => (i / 12.0 - 1) * wide / 2).ToList();
        var front = Poly([.. us.Select(u => (x + u, y + high / 2 - Down(u))), .. us.AsEnumerable().Reverse().Select(u => (x + u, y - high / 2 - Down(u)))]);
        Geometry Tail(int side)
        {
            double a = wide / 2 - 4, b = wide / 2 + tail, drop = 2.6;
            return Poly((x + side * a, y + high / 2 - Down(a) - drop), (x + side * b, y + high / 2 - Down(b) - drop), (x + side * (b - high * 0.36), y - Down(b) - drop), (x + side * b, y - high / 2 - Down(b) - drop), (x + side * a, y - high / 2 - Down(a) - drop));
        }
        return (front, All(Tail(-1), Tail(1)));
    }

    /// <summary>A round one: a ring round a night sky.</summary>
    static void Round(Sheet s, int ring)
    {
        s.Plate = Disc(0, 0, 50);
        s.RingX = 0;
        s.Clip = Disc(0, 0, 46.6);
        s.Layers.Add((ring, 3, Ring(0, 0, 49.4, 3.2), null));
    }

    // ---- the scenes ------------------------------------------------------------------------------------------------

    static List<PictureColors.Rgb> Cabin(Sheet s, string name, string more)
    {
        Round(s, 3);
        // The moon, stars, and hills a long way off.
        s.Put(2, 1, Less(Disc(-20, 27, 10.5), Disc(-14.8, 30.4, 9.6)));
        s.Put(2, 1, Twinkle(28, 27, 3), Twinkle(-4, 40, 3.2), Twinkle(-1, 27, 2.3), Twinkle(20, 37, 2), Twinkle(37, 14, 2.4), Twinkle(-40, 14, 2), Twinkle(4, 34, 1.8), Twinkle(26, 14, 1.8));
        s.Put(1, 2, Ground((-60, 6), (-44, 12), (-30, 5), (-14, 15), (2, 6), (18, 14), (32, 5), (46, 13), (60, 4)));
        s.Put(2, 2, Poly((-20, 11.4), (-14, 15.4), (-8, 11.6), (-11, 12.6), (-13.6, 10.6), (-16.6, 12.6)), Poly((12, 11.2), (18, 14.6), (24, 10.8), (20.6, 11.8), (18, 10), (15, 12)));
        s.Put(4, 2, Fir(-40, -10, 27, 15), Fir(40, -10, 26, 15), Fir(27, -8, 21, 12, 4));
        s.Put(2, 1, Ground((-60, -6), (-40, -8), (-20, -5), (0, -7), (22, -5), (42, -8), (60, -6)));
        s.Put(4, 3, Fir(-29, -13, 36, 20));
        s.Put(2, 4, FirSnow(-29, -13, 36, 20));
        s.Put(4, 3, Fir(37, -14, 25, 15, 4));
        s.Put(2, 4, FirSnow(37, -14, 25, 15, 4));
        // The cabin: log walls, a roof thick with snow, and the lights on.
        s.Put(1, 3, Box(-14, -12, 20, 5), Poly((-14, 4.8), (3, 19), (20, 4.8)));
        s.Put(1, 2, All(Enumerable.Range(0, 6).Select(i => Box(-14, -9.8 + i * 2.9, 20, -9 + i * 2.9))));
        s.Put(1, 3, Box(10, 10, 15.5, 22));
        s.Put(2, 4, Box(9.2, 20.6, 16.3, 23.2, 1));
        s.Put(2, 4, Path("M -19,2.6 C -20,5 -18,6 -16.5,7.2 L 1,21.6 C 2.4,22.8 3.6,22.8 5,21.6 L 22.5,7.2 C 24,6 26,5 25,2.6 C 23.4,1.2 21.4,2.4 20,3.6 L 3,17 L -14,3.6 C -15.4,2.4 -17.4,1.2 -19,2.6 Z"));
        s.Put(3, 2, Box(-10.6, -6.6, -2.6, 1.6), Box(8.6, -6.6, 16.6, 1.6), Disc(3, 9.6, 2.6));
        s.Put(1, 3, Box(-7.1, -6.6, -6.1, 1.6), Box(-10.6, -3, -2.6, -2), Box(12.1, -6.6, 13.1, 1.6), Box(8.6, -3, 16.6, -2));
        s.Put(3, 3, Box(0, -12, 6, 2.2, 0.4));
        s.Put(1, 4, Box(1, -11, 5, 1.2, 0.3));
        s.Put(3, 4, Disc(4, -5, 0.8));
        s.Put(2, 1, Line(1.8, [.. Curve(false, (12.8, 25), (11, 28.6), (14.6, 32), (12.4, 36))]));
        // The snow in front, with the name in it.
        s.Put(2, 2, Ground((-60, -14), (-36, -13), (-14, -10.6), (6, -12.4), (28, -11.4), (60, -15)));
        s.Write(1, 3, name, 0, more.Length > 0 ? -23 : -26, 72, more.Length > 0 ? 12 : 13);
        s.Write(1, 3, more, 0, -38, 36, 6.4, 0, false);
        return [Night, Snow, Ember, Green];
    }

    static List<PictureColors.Rgb> Stag(Sheet s, string name, string more)
    {
        Round(s, 2);
        s.Put(3, 1, Disc(1, 15.4, 29.6));
        s.Put(2, 1, Twinkle(-34, 22, 2.6), Twinkle(35, 26, 2.8), Twinkle(-28, 35, 2), Twinkle(30, 38, 1.8), Twinkle(-40, 8, 1.8), Twinkle(41, 12, 1.8));
        s.Put(4, 2, Fir(-37, -14, 36, 18), Fir(38, -14, 32, 17), Fir(-25, -13, 22, 13, 4), Fir(27, -13, 19, 12, 4));
        s.Put(2, 3, FirSnow(-37, -14, 36, 18), FirSnow(38, -14, 32, 17));
        // The stag, standing dark against the moon.
        var body = Poly([.. Curve(true, (36.4, 31.6), (35.6, 29.6), (32, 28.8), (30, 26.6), (29.4, 21.5), (29.4, 17), (27.6, 12.6), (27, 8), (27, 4), (27.4, 0), (25.2, 0), (24.9, 4), (24.6, 8), (23.6, 11.4),
            (22.8, 8), (22.4, 4), (22.4, 0), (20.2, 0), (20.4, 4), (20.7, 8), (20, 10.8), (15, 10.6), (10.6, 11.4), (9.8, 8.8), (8.4, 6.6), (8.6, 3), (8.8, 0), (6.6, 0), (6.3, 3.2), (5.9, 6.8), (6.2, 9.2),
            (4.6, 7.8), (2.9, 6), (2.9, 3), (3, 0), (0.8, 0), (0.6, 3.2), (0.5, 7), (1.8, 10.6), (1.3, 14.4), (0.4, 17), (2.2, 19.6), (6, 21), (11, 20.4), (17, 20.6), (21, 22.4), (24, 26.6), (26, 31), (28, 33.6), (31, 34.8), (34, 33.4))]);
        var ears = All(Poly((28.4, 32.6), (23.6, 35.2), (24.4, 32.6), (27.4, 31)), Poly((29.8, 33.6), (27.6, 37.2), (31.4, 35)));
        var horns = All(Taper(1.9, 1.2, (29.8, 34), (25.4, 38), (22.2, 43), (22.4, 49), (26, 53.4)), Taper(1.6, 1.1, (27, 36.4), (30, 39.4), (30.2, 42.6)), Taper(1.6, 1.1, (23.4, 40.6), (18.6, 42), (16, 45.6)), Taper(1.5, 1.1, (22.1, 46), (17.8, 48.6), (16.6, 52)),
            Taper(1.9, 1.2, (31, 34.4), (35.6, 37.6), (39, 42.4), (39.6, 48.4), (36.6, 53.2)), Taper(1.6, 1.1, (33.6, 36.1), (33, 40), (34.6, 43)), Taper(1.6, 1.1, (37.9, 40.4), (42.6, 41.4), (45.4, 44.6)), Taper(1.5, 1.1, (39.6, 45.8), (43.8, 48), (45, 51.4)));
        s.Put(1, 3, Placed(All(body, ears, horns), -22.6, -12, 0.96));
        s.Put(2, 2, Ground((-60, -10), (-34, -12), (-12, -9.6), (10, -11), (34, -10), (60, -13)));
        s.Write(1, 3, name, 0, more.Length > 0 ? -22 : -25.5, 72, more.Length > 0 ? 12 : 13);
        s.Write(1, 3, more, 0, -37.4, 38, 6.4, 0, false);
        return [Night, Snow, Gold, Green];
    }

    static List<PictureColors.Rgb> Truck(Sheet s, string name, string more)
    {
        // The tree, riding in the bed.
        s.Put(4, 2, Placed(Fir(0, 0, 44, 30, 6), 24, 1, 1, -7));
        s.Put(2, 3, Placed(FirSnow(0, 0, 44, 30, 6), 24, 1, 1, -7));
        s.Put(3, 3, Placed(All(Disc(-3, 12, 1.7), Disc(6, 9, 1.7), Disc(2.4, 20, 1.6), Disc(-4.6, 22.6, 1.5), Disc(1, 30, 1.4), Disc(-7.4, 7.6, 1.6)), 24, 1, 1, -7));
        s.Put(2, 4, Rays(29.6, 46, 4.6, 2, 5));
        // Snow under it, with the name.
        s.Put(2, 1, Poly([.. Curve(true, (-48, -17), (-30, -13.6), (0, -14.6), (30, -13.6), (48, -17), (49, -29), (40, -39.6), (0, -42), (-40, -39.6), (-49, -29))]));
        // The truck, nose to the left.
        s.Put(3, 2, Path("M -46,-13 L -46,-4 C -46.5,3 -43,6.4 -36,7 L -19,8.4 C -16,9 -15,11 -13.4,15 C -11,22 -9,25.4 -3,25.4 L 5,25.4 C 9.6,25.4 11,23 11,19 L 11,6 L 46,6 L 46,-13 Z"));
        s.Put(2, 3, Path("M -16,24.4 C -12,29 -8,28.6 -3,28.6 L 6,28.6 C 11,28.6 13.4,27 13.4,24 C 10,23.4 8,25 4,25 L -4,25 C -8,25 -12,22.4 -16,24.4 Z"));
        s.Put(1, 1, Path("M -10.6,10 C -8.6,17.6 -7.4,21 -3,21 L -1.4,21 L -1.4,10 Z"), Path("M 0.8,10 L 0.8,21 L 5,21 C 6.8,21 7.4,20 7.4,18.4 L 7.4,10 Z"));
        s.Put(1, 1, Line(0.9, (-12.4, 8.6), (-12.4, -6)), Line(0.9, (9.4, 8.6), (9.4, -11)), Line(0.9, (-12.4, 8.6), (9.4, 8.6)), Line(0.9, (12.4, 1.8), (45, 1.8)), Line(0.9, (-38, 3), (-24, 4)));
        s.Put(2, 3, Line(1.3, (4, 5.4), (7.4, 5.4)), Box(-49, -12.6, -44, -9.4, 1.2), Box(44, -12.6, 49, -9.4, 1.2));
        s.Put(2, 3, Disc(-43.4, 0.6, 2.9));
        s.Put(3, 3, Poly([.. Curve(false, (-43, -11), (-41, -2), (-32, 3.4), (-22, 0), (-16.4, -8), (-13, -11))]), Poly([.. Curve(false, (12.6, -11), (15.6, -3), (25, 2.4), (34.6, -3), (38, -11))]));
        s.Put(1, 4, Disc(-29.6, -11.6, 9), Disc(25.4, -11.6, 9));
        s.Put(2, 4, Disc(-29.6, -11.6, 5), Disc(25.4, -11.6, 5));
        s.Put(1, 4, Ring(-29.6, -11.6, 3.4, 1), Ring(25.4, -11.6, 3.4, 1));
        // A wreath on the door.
        s.Put(4, 3, Ring(-2, 1, 5, 2.4));
        s.Put(2, 4, Poly((-2, -3.4), (-5, -1.4), (-5, -5.4)), Poly((-2, -3.4), (1, -1.4), (1, -5.4)));
        s.Write(1, 2, name, 0, more.Length > 0 ? -26.6 : -30, 76, more.Length > 0 ? 9 : 12);
        s.Write(1, 2, more, 0, -37, 44, 5, 0, false);
        return [Coal, Snow, Red, Green];
    }

    static List<PictureColors.Rgb> Globe(Sheet s, string name, string more)
    {
        s.Plate = Joined(Disc(0, 14, 36), Path("M -25,-16 L 25,-16 L 31,-24 L 37,-44 C 38,-48 36,-50 33,-50 L -33,-50 C -36,-50 -38,-48 -37,-44 L -31,-24 Z"));
        s.RingX = 0;
        s.Clip = Disc(0, 14, 33);
        s.Put(2, 1, new[] { (-22, 30), (-12, 40), (2, 43), (13, 37), (24, 27), (-27, 17), (27, 14), (-17, 21), (19, 45), (-8, 29), (-24, 40) }.Select((p, i) => i % 3 == 0 ? Flake(p.Item1, p.Item2, 3.4, 0.95) : Disc(p.Item1, p.Item2, i % 3 == 1 ? 1.3 : 0.9)).ToArray());
        s.Put(4, 1, Fir(-27, -8, 20, 12, 4), Fir(28, -8, 18, 11, 4));
        s.Put(2, 1, Ground((-50, -4), (-24, -6), (0, -3), (24, -6), (50, -4)));
        s.Put(4, 2, Fir(8, -9, 42, 27, 6));
        s.Put(2, 3, FirSnow(8, -9, 42, 27, 6));
        s.Put(3, 3, Disc(4, 2, 1.6), Disc(12.6, 0, 1.6), Disc(8.6, 9.6, 1.5), Disc(4.4, 15, 1.4), Disc(11.4, 17, 1.4), Disc(16.4, 5, 1.5), Disc(-0.4, 6.4, 1.4));
        s.Put(3, 4, Rays(8, 34.4, 4.4, 1.9, 5));
        // A snowman, in a scarf and a top hat.
        s.Put(1, 2, Disc(-13, -6, 9.4), Disc(-13, 6.4, 7.1), Disc(-13, 16, 5.5));
        s.Put(2, 3, Disc(-13, -6, 8.6), Disc(-13, 6.4, 6.3), Disc(-13, 16, 4.7));
        s.Put(1, 4, Box(-17.6, 21.6, -8.4, 29, 0.6), Box(-20, 19.8, -6, 22, 0.8), Disc(-14.8, 16.8, 0.75), Disc(-11, 16.8, 0.75), Disc(-13, 7.4, 0.8), Disc(-13, 3.8, 0.8));
        s.Put(3, 4, Box(-17.6, 22, -8.4, 24, 0.3), Poly((-13, 15.8), (-13, 14.2), (-8.2, 14.6)), Line(2.3, (-17.6, 11.4), (-13, 10.4), (-8.4, 11.4)), Line(2.1, (-9.4, 10.8), (-7.8, 5)));
        s.Put(2, 3, Ground((-50, -9), (-24, -10.6), (-6, -8.6), (12, -10.4), (30, -8.6), (50, -10)));
        s.Clip = null;
        s.Put(2, 4, Ring(0, 14, 35.6, 2.6));
        s.Put(1, 1, Path("M -26,35 C -22,41 -17,44 -12,46 L -12.6,44 C -17,42 -21,39 -24.4,34.4 Z"));
        // The stand.
        s.Put(3, 2, Path("M -30,-23 L 30,-23 L 36.2,-44 C 37,-47.6 35.6,-49.4 33,-49.4 L -33,-49.4 C -35.6,-49.4 -37,-47.6 -36.2,-44 Z"));
        s.Put(3, 4, Path("M -24.4,-15.6 L 24.4,-15.6 L 30.4,-24 L -30.4,-24 Z"));
        s.Put(1, 3, Box(-27.4, -21, 27.4, -19.8));
        s.Write(2, 3, name, 0, more.Length > 0 ? -32 : -36.6, 57, more.Length > 0 ? 9 : 12);
        s.Write(2, 3, more, 0, -43.4, 46, 5, 0, false);
        return [Night, Snow, Red, Green];
    }

    static List<PictureColors.Rgb> Tree(Sheet s, string name, string more)
    {
        // Three skirts of boughs, each with a scalloped edge.
        Geometry Skirt(double top, double bottom, double wide)
        {
            var p = new List<(double, double)> { (0, top) };
            p.AddRange(Curve(false, (3, top - 3), (wide * 0.26, (top * 0.55 + bottom * 0.45)), (wide / 2, bottom + 1)));
            const int n = 7;
            for (var i = 0; i < n; i++)
                for (var k = 1; k <= 8; k++) { double t = (i + k / 8.0) / n, x = wide / 2 - wide * t; p.Add((x, bottom + 5 * Math.Pow(2 * t - 1, 2) - 3 * Math.Sin(Math.PI * k / 8) - 2.5)); }
            p.AddRange(Curve(false, (3, top - 3), (wide * 0.26, (top * 0.55 + bottom * 0.45)), (wide / 2, bottom + 1)).AsEnumerable().Reverse().Select(q => (-q.X, q.Y)));
            return Poly([.. p]);
        }
        s.Put(3, 1, Box(-6, -49, 6, -38, 1));
        void Tier(double top, double bottom, double wide, int level)
        {
            s.Put(2, level, Skirt(top, bottom - 1.8, wide + 1.6));
            s.Put(1, level, Skirt(top, bottom, wide));
        }
        Tier(6, -38, 82, 1); Tier(26, -13, 62, 2); Tier(42, 11, 42, 3);
        // Garlands and baubles.
        Geometry Garland(double y, double wide, double sag) => All(Enumerable.Range(0, 17).Select(i => (i / 8.0 - 1)).Select(t => Disc(t * wide / 2, y - sag * (1 - t * t) + t * 2, 1.25)));
        s.Put(3, 4, Garland(22, 21, 4), Garland(-31, 56, 4));
        s.Put(4, 4, Disc(-7, 29, 0.1), Disc(1, 27.4, 2.3), Disc(-9, 13.4, 2.3), Disc(9.6, 14.6, 2.3), Disc(-30, -36, 2.5), Disc(-14, -39, 2.5), Disc(4, -39.4, 2.5), Disc(21, -38, 2.5), Disc(33, -34, 2.3), Disc(-19, -25.6, 2.4), Disc(17, -26, 2.4), Disc(-1, -26.4, 2.4));
        s.Put(2, 4, Flake(-6, 34.4, 0.1, 0.1), Twinkle(-1.4, 12.6, 2.4), Twinkle(-7, -36, 2.4), Twinkle(13, -35, 2.4), Twinkle(-23, -33, 2.2), Twinkle(28, -28, 2.2));
        s.Put(3, 4, Rays(0, 43.4, 7.6, 3.3, 5));
        // The name on a ribbon.
        if (name.Length > 0)
        {
            var (front, tails) = Ribbon(0, -4, 84, more.Length > 0 ? 21 : 17, -340, 8);
            s.Put(4, 1, tails);
            s.Put(1, 1, Ribbon(0, -4, 85.6, more.Length > 0 ? 22.6 : 18.6, -340, 0).Front);
            s.Put(4, 3, front);
            s.Write(2, 4, name, 0, more.Length > 0 ? -0.6 : -4, 76, more.Length > 0 ? 9.4 : 11, -340);
            s.Write(2, 4, more, 0, -11, 40, 4.6, -340, false);
        }
        s.RingX = 0;
        return [Green, Snow, Gold, Red];
    }

    static List<PictureColors.Rgb> Wreath(Sheet s, string name, string more)
    {
        const double r = 36;
        s.Plate = Less(Disc(0, 0, 47), Disc(0, 0, 25));
        s.RingX = 0;
        var pick = new Random(7);
        Geometry Sprig(double a, double at, double lean, double len)
        {
            // A twig with needles, lying the way the wreath goes round.
            double x = at * Math.Cos(a), y = at * Math.Sin(a), way = a + Math.PI / 2 + lean;
            var g = new List<Geometry> { Line(1.1, (x, y), (x + len * Math.Cos(way), y + len * Math.Sin(way))) };
            for (var k = 1; k <= 6; k++)
            {
                double d = len * k / 6.4, px = x + d * Math.Cos(way), py = y + d * Math.Sin(way);
                foreach (var side in new[] { -0.62, 0.62 }) g.Add(Line(0.95, (px, py), (px + 4.8 * Math.Cos(way + side), py + 4.8 * Math.Sin(way + side))));
            }
            return All(g);
        }
        for (var ring = 0; ring < 3; ring++)
            foreach (var second in new[] { false, true })
            {
                var all = new List<Geometry>();
                for (var i = second ? 1 : 0; i < 26; i += 2) { var a = 2 * Math.PI * (i + ring * 0.33) / 26; all.Add(Sprig(a, r + (ring - 1) * 6.4 + pick.NextDouble() - 0.5, (1 - ring) * 0.55, 9.5)); }
                s.Put(1, ring == 1 ? 3 : second ? 2 : 1, [.. all]);
            }
        s.Put(2, 4, [.. Enumerable.Range(0, 18).Select(i => 2 * Math.PI * (i + 0.5) / 18).Where(a => Math.Abs(a - 1.5 * Math.PI) > 0.5).Select((a, i) => (A: a, R: r + (i % 3 - 1) * 5)).Select(q => Twinkle(q.R * Math.Cos(q.A), q.R * Math.Sin(q.A), 2.1))]);
        s.Put(3, 4, [.. Enumerable.Range(0, 9).Select(i => 2 * Math.PI * i / 9 + 0.12).Where(a => Math.Abs(a - 1.5 * Math.PI) > 0.45).SelectMany(a => new[] { (0.0, 0.0), (3.6, 1.0), (1.2, 3.8) }.Select(o => Disc((r - 1) * Math.Cos(a) + o.Item1, (r - 1) * Math.Sin(a) + o.Item2, 1.9)))]);
        // The bow.
        Geometry Loop(int side) => Poly([.. Curve(true, (0, -34), (side * 7, -26), (side * 17, -23.6), (side * 21, -30), (side * 18, -38), (side * 8, -38.6))]);
        Geometry Tail(int side) => Poly((side * 1, -36), (side * 6, -36), (side * 16, -52), (side * 11, -51), (side * 8, -54));
        s.Put(1, 1, Placed(Joined(Loop(-1), Loop(1)), 0, -2, 1.06), Disc(0, -35, 7));
        s.Put(3, 2, Tail(-1), Tail(1));
        s.Put(3, 3, Loop(-1), Loop(1));
        s.Put(1, 3, Line(1, (-4, -33), (-14, -29)), Line(1, (4, -33), (14, -29)), Line(1, (-4, -35), (-13, -35.4)), Line(1, (4, -35), (13, -35.4)));
        s.Put(3, 4, Disc(0, -34, 4.4));
        s.Plate = Joined(s.Plate, Tail(-1), Tail(1), Placed(Joined(Loop(-1), Loop(1)), 0, -2, 1.06));
        if (name.Length > 0)
        {
            var high = more.Length > 0 ? 21 : 16;
            s.Plate = Joined(s.Plate, Box(-42, 2 - high / 2.0, 42, 2 + high / 2.0, 3));
            s.Put(1, 1, Box(-43, 1 - high / 2.0, 43, 3 + high / 2.0, 3.6));
            s.Put(3, 2, Box(-42, 2 - high / 2.0, 42, 2 + high / 2.0, 3));
            s.Put(2, 3, Less(Box(-41, 3 - high / 2.0, 41, 1 + high / 2.0, 2.4), Box(-39.9, 4.1 - high / 2.0, 39.9, -0.1 + high / 2.0, 1.6)));
            s.Write(2, 3, name, 0, more.Length > 0 ? 5.4 : 2, 72, more.Length > 0 ? 8.4 : 10.4);
            s.Write(2, 3, more, 0, -3.6, 44, 4.6, 0, false);
        }
        return [Green, Snow, Red, Gold];
    }

    static List<PictureColors.Rgb> Stocking(Sheet s, string name, string more)
    {
        var sock = Path("M -20,26 L 22,26 L 22,-12 C 22,-18 18,-20 12,-24 L -14,-42 C -24,-49 -36,-50 -42,-42 C -47,-34 -42,-26 -34,-22 L -24,-16 C -20,-13 -20,-10 -20,-6 Z");
        s.Plate = Joined(sock, Box(-29, 22, 31, 46, 4));
        s.RingX = 24;
        s.Clip = Placed(sock, 0, 0, 1);
        s.Put(1, 1, sock);
        // The heel, the toe and the knitting between them.
        s.Put(3, 2, Path("M 30,-2 C 14,-4 8,-12 10,-30 L 30,-30 Z"), Path("M -20,-54 C -24,-44 -28,-36 -24,-26 C -30,-16 -50,-20 -52,-30 L -50,-54 Z"));
        s.Put(2, 2, Line(1.1, [.. Curve(false, (30, -1), (17, -4), (9.6, -12), (9, -30))]), Line(1.1, [.. Curve(false, (-19, -52), (-23.4, -43), (-26, -35), (-22.4, -24))]));
        Geometry Zig(double y, double high) => Line(1.4, [.. Enumerable.Range(0, 13).Select(i => (-23 + i * 4.0, y + (i % 2 == 0 ? 0 : high)))]);
        s.Put(2, 2, Zig(16.4, 4), Zig(-9.4, 4));
        s.Put(3, 2, Box(-24, 12.6, 26, 14.6), Box(-24, -12.6, 26, -10.8));
        s.Put(2, 3, Flake(-9.4, 2.4, 7.4, 1.35), Flake(11.6, 2.4, 7.4, 1.35));
        s.Put(3, 3, Rays(1.1, 7.2, 2.4, 1.2, 4), Rays(1.1, -2.2, 2.4, 1.2, 4));
        s.Put(2, 2, Disc(-8, -19, 1.2), Disc(-2, -24, 1.2), Disc(-14, -24, 1.2), Disc(-8, -29, 1.2), Disc(-15, -34, 1.2), Disc(3, -18, 1.2), Disc(-1.6, -16.6, 0.1));
        s.Clip = null;
        // The cuff: a thick fur edge with the name.
        s.Put(1, 1, Box(-29, 22, 31, 46, 4));
        s.Put(2, 3, Poly([.. Enumerable.Range(0, 160).Select(i => i / 160.0 * 2 * Math.PI).Select(a =>
        {
            // A rounded box whose edge puffs in and out.
            double c = Math.Cos(a), n = Math.Sin(a), k = Math.Pow(Math.Pow(Math.Abs(c), 9) + Math.Pow(Math.Abs(n), 9), -1 / 9.0), puff = 0.55 * Math.Sin(a * 26);
            return (1 + c * k * 28.6 + c * puff, 34 + n * k * 10.9 + n * puff);
        })]));
        s.Write(1, 4, name, 1, more.Length > 0 ? 36.8 : 34, 50, more.Length > 0 ? 9 : 12);
        s.Write(1, 4, more, 1, 28, 34, 4.6, 0, false);
        return [Red, Snow, Green, Gold];
    }

    static List<PictureColors.Rgb> Sweater(Sheet s, string name, string more)
    {
        // A bauble in Christmas sweater knitting: every stitch is a little V.
        s.Plate = Joined(Disc(0, -4, 45), Box(-10, 36, 10, 48, 2));
        s.RingX = 0;
        const double w = 3.0, h = 2.5;
        string[] above = ["#...#...", ".#.#.#.#", "..#...#.", "........", "...#....", ".#.#.#..", "..###...", "###.###.", "..###...", ".#.#.#..", "...#....", "........", "#.#.#.#.", ".#.#.#.#"],
                 under = [".#.#.#.#", "#.#.#.#.", "........", "...#....", "..###...", ".##.##..", "##...##.", ".##.##..", "..###...", "...#....", "........", "..#...#.", ".#.#.#.#", "#...#..."];
        var white = new List<Geometry>();
        var gold = new List<Geometry>();
        Geometry Stitch(double x, double y) => All(Poly((x - w * 0.47, y + h * 0.62), (x - w * 0.12, y + h * 0.44), (x + 0.02, y - h * 0.42), (x - w * 0.06, y - h * 0.5), (x - w * 0.36, y - h * 0.2)),
            Poly((x + w * 0.47, y + h * 0.62), (x + w * 0.12, y + h * 0.44), (x - 0.02, y - h * 0.42), (x + w * 0.06, y - h * 0.5), (x + w * 0.36, y - h * 0.2)));
        void Rows(string[] chart, double top)
        {
            for (var r = 0; r < chart.Length; r++)
                for (var c = -15; c <= 15; c++)
                {
                    double x = c * w, y = top - r * h;
                    if (x * x + (y + 4) * (y + 4) > 42 * 42) continue;
                    if (chart[r][((c + 3) % 8 + 8) % 8] == '#') (r is < 3 or > 10 ? gold : white).Add(Stitch(x, y));
                }
        }
        var half = more.Length > 0 ? 13 : 10.6;
        Rows(above, -4 + half + 2.4 + 13 * h);
        Rows(under, -4 - half - 2.4);
        s.Put(3, 1, [.. gold]);
        s.Put(2, 1, [.. white]);
        s.Clip = Disc(0, -4, 42.8);
        s.Put(2, 2, Box(-60, -4 + half - 1.5, 60, -4 + half), Box(-60, -4 - half, 60, -2.5 - half));
        s.Clip = null;
        s.Put(3, 2, Ring(0, -4, 44.6, 1.7));
        s.Put(3, 3, Box(-9.5, 36.4, 9.5, 47.6, 1.6));
        s.Put(1, 2, [.. Enumerable.Range(0, 5).Select(i => Box(-7.5 + i * 3.4, 38.4, -6.2 + i * 3.4, 45.8))]);
        s.Write(2, 3, name, 0, more.Length > 0 ? -0.4 : -4, 78, more.Length > 0 ? 11 : 13);
        s.Write(2, 3, more, 0, -12.2, 42, 5, 0, false);
        return [Red, Snow, Gold, Green];
    }

    static List<PictureColors.Rgb> Star(Sheet s, string name, string more)
    {
        // A star of folded facets, light on one side of every ridge and dark on the other, with thin rays between its points.
        const double cy = 4;
        (double X, double Y) At(double a, double r) => (r * Math.Cos(a), cy + r * Math.Sin(a));
        var n = 5;
        double R = 47, r = 19;
        s.Put(3, 1, Rays(0, cy, 38, 12, n, Math.PI / n));
        for (var i = 0; i < n; i++)
        {
            double a = Math.PI / 2 + i * 2 * Math.PI / n, d = Math.PI / n;
            for (var side = -1; side <= 1; side += 2)
            {
                var facet = Poly((0, cy), At(a, R), At(a + side * d, r));
                s.Put(side < 0 ? 2 : 1, side < 0 ? 3 : 2, facet);
            }
            s.Put(3, 4, Taper(1.7, 1.0, (0, cy), At(a, R * 0.5), At(a, R - 1)));
        }
        s.Put(3, 4, Rays(0, cy, 8, 3.6, n), Rays(0, cy, 6, 2.6, n, Math.PI / n));
        if (name.Length > 0)
        {
            var high = more.Length > 0 ? 20 : 16;
            var (front, tails) = Ribbon(0, -20, 80, high, 330, 8);
            s.Put(4, 1, tails);
            s.Put(1, 1, Ribbon(0, -20, 82, high + 1.8, 330, 0).Front);
            s.Put(4, 3, front);
            s.Write(2, 4, name, 0, more.Length > 0 ? -16.8 : -20, 72, more.Length > 0 ? 9 : 10.6, 330);
            s.Write(2, 4, more, 0, -26.4, 40, 4.6, 330, false);
        }
        s.RingX = 0;
        return [Night, Snow, Gold, Red];
    }

    static List<PictureColors.Rgb> Snowflake(Sheet s, string name, string more)
    {
        // Ice ferns: each arm has long and short side branches with twigs of their own.
        List<Geometry> Arms(double extra)
        {
            var g = new List<Geometry>();
            for (var i = 0; i < 6; i++)
            {
                double a = Math.PI / 2 + i * Math.PI / 3;
                (double, double) At(double d, double side = 0, double len = 0, double twig = 0, double more2 = 0)
                {
                    double x = d * Math.Cos(a) + len * Math.Cos(a + side), y = d * Math.Sin(a) + len * Math.Sin(a + side);
                    return (x + more2 * Math.Cos(a + twig), y + more2 * Math.Sin(a + twig));
                }
                g.Add(Line(2.2 + extra, At(0), At(47)));
                g.Add(Placed(Rays(0, 0, 3.6 + extra / 2, 2.4 + extra / 2, 6), At(47).Item1 * 0.985, At(47).Item2 * 0.985));
                foreach (var side in new[] { -1, 1 })
                {
                    var t = side * Math.PI / 3;
                    foreach (var (d, len) in new[] { (15.0, 9.0), (23.5, 15.0), (32.5, 10.5), (40.0, 5.0) }) g.Add(Line(1.7 + extra, At(d), At(d, t, len)));
                    g.Add(Line(1.4 + extra, At(23.5, t, 8), At(23.5, t, 8, 0, 6)));
                    g.Add(Line(1.4 + extra, At(23.5, t, 8), At(23.5, t, 8, 2 * t, 6)));
                    g.Add(Disc(At(32.5, t, 10.5).Item1, At(32.5, t, 10.5).Item2, 1.5 + extra / 2));
                }
            }
            for (var i = 0; i < 6; i++) { double a = Math.PI / 2 + i * Math.PI / 3, b = a + Math.PI / 3; g.Add(Line(1.8 + extra, (15 * Math.Cos(a), 15 * Math.Sin(a)), (15 * Math.Cos(b), 15 * Math.Sin(b)))); }
            return g;
        }
        s.RingX = 0;
        var plate = Arms(2.4);
        s.Put(2, 2, [.. Arms(-0.5)]);
        s.Put(2, 3, Rays(0, 0, 11, 6.2, 6));
        if (name.Length > 0)
        {
            var high = more.Length > 0 ? 21 : 16;
            Geometry Tag(double x, double y) => Poly((-x, -y), (x, -y), (x + y * 0.6, 0), (x, y), (-x, y), (-x - y * 0.6, 0));
            plate.Add(Tag(42, high / 2.0 + 0.8));
            s.Put(1, 1, Tag(42, high / 2.0 + 0.8));
            s.Put(2, 2, Less(Tag(41, high / 2.0), Tag(40.3, high / 2.0 - 1.5)));
            s.Write(2, 3, name, 0, more.Length > 0 ? 3.4 : 0, 76, more.Length > 0 ? 8.6 : 10.6);
            s.Write(2, 3, more, 0, -5.6, 44, 4.6, 0, false);
        }
        s.Plate = All(plate);
        return [Ice, Snow, Gold, Red];
    }
}
