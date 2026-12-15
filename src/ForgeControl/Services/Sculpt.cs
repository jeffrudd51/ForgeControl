using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// Sculpting for Claude: organic parts (figures, animals, handles) that the Design tab's mechanical CAD makes badly.
/// A sculpt is a list of soft shapes (spheres, ellipsoids, tapered limbs, boxes, rings, cylinders), each melted into
/// what came before it (or carved out of it) with a smooth blend. ForgeControl turns that into one smooth, closed mesh
/// (an STL to print) and a preview picture Claude can look at. Sizes are in mm, Z is up and the bed is at Z = 0.
/// </summary>
public static partial class Sculpt
{
    // ---- vectors ---------------------------------------------------------------------------------------------------

    public readonly record struct V(double X, double Y, double Z)
    {
        public static V operator +(V a, V b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static V operator -(V a, V b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static V operator *(V a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        public static V operator /(V a, V b) => new(a.X / b.X, a.Y / b.Y, a.Z / b.Z);
        public double Dot(V b) => X * b.X + Y * b.Y + Z * b.Z;
        public V Cross(V b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public double Length => Math.Sqrt(Dot(this));
        public V Normal => this * (1 / Math.Max(Length, 1e-12));
        public V Abs => new(Math.Abs(X), Math.Abs(Y), Math.Abs(Z));
        public double Max => Math.Max(X, Math.Max(Y, Z));

        // The compiler's record version calls itself, which overflows the stack when a test prints a point.
        public override string ToString() => $"{X:0.###}, {Y:0.###}, {Z:0.###}";
    }

    /// <summary>A turn given as degrees about X, then Y, then Z; <see cref="ToLocal"/> undoes it.</summary>
    internal sealed class Turn
    {
        readonly double[] m;   // rows of R (world = R * local); local = R^T * world
        public Turn(V deg)
        {
            double rx = deg.X * Math.PI / 180, ry = deg.Y * Math.PI / 180, rz = deg.Z * Math.PI / 180;
            double cx = Math.Cos(rx), sx = Math.Sin(rx), cy = Math.Cos(ry), sy = Math.Sin(ry), cz = Math.Cos(rz), sz = Math.Sin(rz);
            // R = Rz * Ry * Rx
            m =
            [
                cz * cy, cz * sy * sx - sz * cx, cz * sy * cx + sz * sx,
                sz * cy, sz * sy * sx + cz * cx, sz * sy * cx - cz * sx,
                -sy, cy * sx, cy * cx,
            ];
        }
        public V ToLocal(V p) => new(m[0] * p.X + m[3] * p.Y + m[6] * p.Z, m[1] * p.X + m[4] * p.Y + m[7] * p.Z, m[2] * p.X + m[5] * p.Y + m[8] * p.Z);
        public V ToWorld(V p) => new(m[0] * p.X + m[1] * p.Y + m[2] * p.Z, m[3] * p.X + m[4] * p.Y + m[5] * p.Z, m[6] * p.X + m[7] * p.Y + m[8] * p.Z);
    }

    // ---- shapes ----------------------------------------------------------------------------------------------------

    /// <summary>One soft shape: its distance field (negative inside), and a sphere it fits in.</summary>
    public abstract class Shape
    {
        public bool Subtract;
        /// <summary>The part it prints as: null means "main" when it adds material, and every part when it subtracts.</summary>
        public string? Part;
        public double Blend;
        /// <summary>The filament slot (1–4) it's printed in; later shapes paint over earlier ones.</summary>
        public int Color = 1;
        public V BoundCenter;
        public double BoundRadius;
        /// <summary>How far the field can change faster than the distance (1 = exact): a warp raises it, so the mesher
        /// never skips a patch and the mesh gets no holes.</summary>
        public double Steep = 1;
        /// <summary>
        /// A colour insert (S14): its own solid is its front half, and the part it sits in gets a pocket 0.15 mm bigger.
        /// </summary>
        public bool Inset;
        /// <summary>The part an inset sits in (its own part is <see cref="Part"/>).</summary>
        public string? InsetParent;
        /// <summary>The way an inset faces, out of its part: its flat back is across this at <see cref="BoundCenter"/>.</summary>
        public V InsetAxis = new(0, 0, 1);
        public abstract double Distance(V p);
    }

    /// <summary>
    /// A tip or horn: radius ra at a narrowing (or widening) to rb at b, flat ends (rb may be 0, a point). Both ends
    /// stay where they are asked for. A cone that blends into a body (a blend above 0) gets its base rim rounded, at
    /// most half its base radius, so it leaves no crease ring where it grows out; a cone that is carved out of
    /// something keeps its sharp ends, so a hole keeps the shape and the size asked for.
    /// </summary>
    sealed class Cone(V a, V b, double ra, double rb) : Shape
    {
        public override double Distance(V p)
        {
            var fillet = Subtract ? 0 : Math.Min(Math.Max(Blend, 0), ra / 2);
            return fillet > 1e-6 ? Rounded(p, fillet) : Flat(p);
        }

        /// <summary>The cone with its base rim rounded by <paramref name="fillet"/>: the flat base and the side melt
        /// into each other there, and the top stays exactly as asked.</summary>
        double Rounded(V p, double fillet)
        {
            var ba = b - a;
            var len = ba.Length;
            var ax = ba * (1 / len);
            var rel = p - a;
            var h = rel.Dot(ax);
            var rho = (rel - ax * h).Length;
            var dr = rb - ra;
            var s = Math.Sqrt(dr * dr + len * len);
            var side = ((rho - ra) * len - h * dr) / s;   // to the cone's side, exact
            // A smooth join of the base plane and the side cuts their sharp edge round; twice the fillet is its size,
            // because a smooth join pulls the surface in by about a quarter of its width.
            return Math.Max(h - len, SmoothMax(side, -h, 2 * fillet));
        }

        /// <summary>The cone as asked: both ends flat, so its base edge is a sharp rim.</summary>
        double Flat(V p)
        {
            var ba = b - a;
            var rba = rb - ra;
            var baba = ba.Dot(ba);
            var pa = p - a;
            var papa = pa.Dot(pa);
            var paba = pa.Dot(ba) / baba;
            var x = Math.Sqrt(Math.Max(0, papa - paba * paba * baba));
            var cax = Math.Max(0, x - (paba < 0.5 ? ra : rb));
            var cay = Math.Abs(paba - 0.5) - 0.5;
            var k = rba * rba + baba;
            var f = Math.Clamp((rba * (x - ra) + paba * baba) / k, 0, 1);
            var cbx = x - ra - f * rba;
            var cby = paba - f;
            var s = cbx < 0 && cay < 0 ? -1 : 1;
            return s * Math.Sqrt(Math.Min(cax * cax + cay * cay * baba, cbx * cbx + cby * cby * baba));
        }
    }

    /// <summary>
    /// A wedge: a triangle (base width along local X at the bottom, its point at the top, local Z) pushed through local Y.
    /// Noses, beaks, ears, spikes, the brim of a hood. <paramref name="cup"/> cuts a dish that deep into the front
    /// (-Y) face: a real, cupped ear.
    /// </summary>
    sealed class Wedge(V c, V half, double round, Turn? turn, double cup = 0) : Shape
    {
        /// <summary>The dish's radius: about the ear's own size, so the dish covers most of its face.</summary>
        readonly double _dish = Math.Max(half.X, half.Z);

        public override double Distance(V p)
        {
            var q = turn?.ToLocal(p - c) ?? p - c;
            // The triangle in X-Z, shrunk by the rounding and then grown back by it.
            double w = Math.Max(half.X - round, 1e-6), h = Math.Max(half.Z - round, 1e-6);
            var d2 = Triangle(q.X, q.Z, -w, -h, w, -h, 0, h);
            var dy = Math.Abs(q.Y) - Math.Max(half.Y - round, 1e-6);
            double ox = Math.Max(d2, 0), oy = Math.Max(dy, 0);
            var d = Math.Min(Math.Max(d2, dy), 0) + Math.Sqrt(ox * ox + oy * oy) - round;
            if (cup <= 0) return d;
            // The dish: a ball sunk into the front face, so its cap is cut out of the plate.
            var ball = new V(q.X, q.Y + half.Y + _dish - cup, q.Z).Length - _dish;
            return SmoothMax(d, -ball, 0.4);
        }

        static double Triangle(double px, double py, double x0, double y0, double x1, double y1, double x2, double y2)
        {
            double e0x = x1 - x0, e0y = y1 - y0, e1x = x2 - x1, e1y = y2 - y1, e2x = x0 - x2, e2y = y0 - y2;
            double v0x = px - x0, v0y = py - y0, v1x = px - x1, v1y = py - y1, v2x = px - x2, v2y = py - y2;
            double t0 = Math.Clamp((v0x * e0x + v0y * e0y) / (e0x * e0x + e0y * e0y), 0, 1);
            double t1 = Math.Clamp((v1x * e1x + v1y * e1y) / (e1x * e1x + e1y * e1y), 0, 1);
            double t2 = Math.Clamp((v2x * e2x + v2y * e2y) / (e2x * e2x + e2y * e2y), 0, 1);
            double q0x = v0x - e0x * t0, q0y = v0y - e0y * t0, q1x = v1x - e1x * t1, q1y = v1y - e1y * t1, q2x = v2x - e2x * t2, q2y = v2y - e2y * t2;
            var s = Math.Sign(e0x * e2y - e0y * e2x);
            var dd = Math.Min(q0x * q0x + q0y * q0y, Math.Min(q1x * q1x + q1y * q1y, q2x * q2x + q2y * q2y));
            var inside = Math.Min(s * (v0x * e0y - v0y * e0x), Math.Min(s * (v1x * e1y - v1y * e1x), s * (v2x * e2y - v2y * e2x)));
            return -Math.Sqrt(dd) * Math.Sign(inside);
        }
    }

    /// <summary>
    /// A tube along a smooth curve through the points (tails, horns, hair locks, arms in a pose), radius going from
    /// ra at the first point to rb at the last.
    /// </summary>
    sealed class Tube : Shape
    {
        readonly List<Capsule> _bits = [];
        readonly List<(V C, double R)> _bounds = [];

        public Tube(IReadOnlyList<V> pts, double ra, double rb)
        {
            // The curve through the points (Catmull-Rom), eight straight bits between each pair.
            var curve = new List<V>();
            for (var i = 0; i < pts.Count - 1; i++)
            {
                V p0 = pts[Math.Max(i - 1, 0)], p1 = pts[i], p2 = pts[i + 1], p3 = pts[Math.Min(i + 2, pts.Count - 1)];
                for (var s = 0; s < 8; s++)
                {
                    var t = s / 8.0;
                    double t2 = t * t, t3 = t2 * t;
                    curve.Add((p1 * 2 + (p2 - p0) * t + (p0 * 2 - p1 * 5 + p2 * 4 - p3) * t2 + (p1 * 3 - p0 - p2 * 3 + p3) * t3) * 0.5);
                }
            }
            curve.Add(pts[^1]);
            var along = new double[curve.Count];
            for (var i = 1; i < curve.Count; i++) along[i] = along[i - 1] + (curve[i] - curve[i - 1]).Length;
            var total = Math.Max(along[^1], 1e-9);
            for (var i = 0; i < curve.Count - 1; i++)
            {
                double r0 = ra + (rb - ra) * along[i] / total, r1 = ra + (rb - ra) * along[i + 1] / total;
                _bits.Add(new Capsule(curve[i], curve[i + 1], r0, r1));
                _bounds.Add(((curve[i] + curve[i + 1]) * 0.5, (curve[i + 1] - curve[i]).Length / 2 + Math.Max(r0, r1)));
            }
            double x0 = curve.Min(v => v.X), y0 = curve.Min(v => v.Y), z0 = curve.Min(v => v.Z);
            double x1 = curve.Max(v => v.X), y1 = curve.Max(v => v.Y), z1 = curve.Max(v => v.Z);
            BoundCenter = new V((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
            BoundRadius = (new V(x1, y1, z1) - BoundCenter).Length + Math.Max(ra, rb);
        }

        public override double Distance(V p)
        {
            var d = 1e9;
            for (var i = 0; i < _bits.Count; i++)
            {
                if ((p - _bounds[i].C).Length - _bounds[i].R > d) continue;
                d = Math.Min(d, _bits[i].Distance(p));
            }
            return d;
        }
    }

    /// <summary>
    /// A profile of [radius, height] points spun round local Z: nutcracker bodies, hats, bases, vases, goose bodies. The
    /// profile is closed along the axis when an end isn't on it, so an open outline still makes a solid.
    /// </summary>
    sealed class Revolve(V c, IReadOnlyList<double> rs, IReadOnlyList<double> zs, Turn? turn) : Shape
    {
        public override double Distance(V p)
        {
            var q = turn?.ToLocal(p - c) ?? p - c;
            return Poly(Math.Sqrt(q.X * q.X + q.Y * q.Y), q.Z, rs, zs);
        }
    }

    /// <summary>An outline in X-Y pushed up through local Z, with a bevel: badges, feet, wings, a beak, a base plate.</summary>
    sealed class Extrude(V c, IReadOnlyList<double> xs, IReadOnlyList<double> ys, double height, double bevel, Turn? turn) : Shape
    {
        public override double Distance(V p)
        {
            var q = turn?.ToLocal(p - c) ?? p - c;
            var w1 = Poly(q.X, q.Y, xs, ys) + bevel;   // the outline, shrunk by the bevel
            var w2 = Math.Abs(q.Z) - height / 2 + bevel;
            var ox = Math.Max(w1, 0);
            var oy = Math.Max(w2, 0);
            return Math.Min(Math.Max(w1, w2), 0) + Math.Sqrt(ox * ox + oy * oy) - bevel;
        }
    }

    /// <summary>
    /// One rounded rectangle to another along a straight axis: torsos, boots, a body that gets narrower at the top. Ends
    /// are flat. Its field isn't exact, so it is scaled down to stay on the safe side: more for a steep side.
    /// </summary>
    sealed class Loft : Shape
    {
        readonly V _a, _dir, _u, _v;
        readonly double _len, _w0, _d0, _w1, _d1, _round, _scale;

        public Loft(V a, V b, double w0, double d0, double w1, double d1, double round)
        {
            _a = a;
            _len = Math.Max((b - a).Length, 1e-9);
            _dir = (b - a).Normal;
            // The width runs across X where it can, so size [w, d] is [along X, along Y] for a part standing up.
            var u = new V(1, 0, 0) - _dir * _dir.X;
            if (u.Length < 0.3) u = new V(0, 1, 0) - _dir * _dir.Y;
            _u = u.Normal;
            _v = _dir.Cross(_u).Normal;
            (_w0, _d0, _w1, _d1, _round) = (w0, d0, w1, d1, round);
            // The side of a narrowing loft leans in by this much per mm of height. A leaning side makes the field
            // change faster than the distance, so the field is scaled down by 1/sqrt(1 + slope²) to keep a margin,
            // and Steep says how much faster it really changes.
            var slope = Math.Max(Math.Abs(w1 - w0), Math.Abs(d1 - d0)) / (2 * _len);
            _scale = Math.Min(0.8, 1 / Math.Sqrt(1 + slope * slope));
            Steep = 1 / _scale;
        }

        public override double Distance(V p)
        {
            var rel = p - _a;
            var along = rel.Dot(_dir);
            var t = Math.Clamp(along / _len, 0, 1);
            var hw = (_w0 + (_w1 - _w0) * t) / 2;
            var hd = (_d0 + (_d1 - _d0) * t) / 2;
            var r = Math.Min(_round, Math.Min(hw, hd));
            var w1 = RoundRect(rel.Dot(_u), rel.Dot(_v), hw, hd, r);
            var w2 = Math.Abs(along - _len / 2) - _len / 2;
            var ox = Math.Max(w1, 0);
            var oy = Math.Max(w2, 0);
            return (Math.Min(Math.Max(w1, w2), 0) + Math.Sqrt(ox * ox + oy * oy)) * _scale;
        }
    }

    /// <summary>
    /// A shape with a taper (narrower or wider at the top), a twist (a turn from the bottom to the top) or a bend (the
    /// whole shape curving toward +X). The point is moved back through the warp before the shape works out its distance,
    /// and the distance is divided by how far the warp stretches the shape, so the mesher never skips a patch.
    /// </summary>
    sealed class Warped : Shape
    {
        readonly Shape _s;
        readonly double _taper, _twist, _bend, _z0, _z1, _cx, _cy;

        public Warped(Shape s, double taper, double twist, double bend)
        {
            _s = s;
            (_taper, _twist, _bend) = (taper, twist, bend);
            _cx = s.BoundCenter.X;
            _cy = s.BoundCenter.Y;
            (_z0, _z1) = Extent(s);
            var span = Math.Max(_z1 - _z0, 1e-9);
            var shear = Math.Abs(twist) * Math.PI / 180 * s.BoundRadius / span;
            var stretch = Math.Max(Math.Max(taper, 1 / taper), Math.Sqrt(1 + shear * shear));
            if (bend != 0)
            {
                // Undoing a bend stretches the inside of the curve, by r / (r - the shape's radius) at most.
                var r = span / (Math.Abs(bend) * Math.PI / 180);
                stretch = Math.Max(stretch, r / Math.Max(r - s.BoundRadius, r * 0.25));
            }
            Stretch = Math.Clamp(stretch, 1, 4);
            BoundCenter = s.BoundCenter;
            BoundRadius = s.BoundRadius * 1.5;
            Steep = s.Steep * Stretch;
        }

        /// <summary>How far the warp stretches the shape (1 or more).</summary>
        public double Stretch { get; }

        public override double Distance(V p)
        {
            double x = p.X, y = p.Y, z = p.Z;
            if (_bend != 0)
            {
                // The bend turns about a centre R to the +X side, so the top leans toward +X.
                var sign = Math.Sign(_bend);
                var r = Math.Max(_z1 - _z0, 1e-6) / (Math.Abs(_bend) * Math.PI / 180);
                var px = _cx + sign * (x - _cx);
                var dx = px - (_cx + r);
                var dz = z - _z0;
                var rho = Math.Sqrt(dx * dx + dz * dz);
                var phi = Math.Atan2(dz, -dx);
                x = _cx + sign * (r - rho);
                z = _z0 + r * phi;
            }
            // How far up the shape this point is, taken after the bend is undone: z is the shape's own height.
            var t = Math.Clamp((z - _z0) / Math.Max(_z1 - _z0, 1e-9), 0, 1);
            if (_twist != 0)
            {
                var a = -_twist * Math.PI / 180 * t;
                var (c, s) = (Math.Cos(a), Math.Sin(a));
                var (nx, ny) = (x - _cx, y - _cy);
                x = _cx + nx * c - ny * s;
                y = _cy + nx * s + ny * c;
            }
            if (_taper != 1)
            {
                var f = 1 + (_taper - 1) * t;
                x = _cx + (x - _cx) / f;
                y = _cy + (y - _cy) / f;
            }
            return _s.Distance(new V(x, y, z)) / Stretch;
        }

        /// <summary>The shape's lowest and highest point, found by looking for surface points near its bound.</summary>
        static (double Lo, double Hi) Extent(Shape s)
        {
            const int n = 16;
            var r = s.BoundRadius;
            var step = 2 * r / n;
            double lo = double.MaxValue, hi = double.MinValue;
            var hit = false;
            for (var k = 0; k < n; k++)
            for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
            {
                var p = new V(s.BoundCenter.X - r + i * step, s.BoundCenter.Y - r + j * step, s.BoundCenter.Z - r + k * step);
                if (Math.Abs(s.Distance(p)) > step) continue;
                hit = true;
                lo = Math.Min(lo, p.Z);
                hi = Math.Max(hi, p.Z);
            }
            if (!hit) return (s.BoundCenter.Z - r, s.BoundCenter.Z + r);
            // Look again, columns of the same grid but slices a quarter of the coarse step, and take the ends from the
            // points that are inside the shape. The coarse pass counts any point near the surface, so its ends can be
            // a whole step too far out; taking the inside points pulls them in again.
            var fine = step / 4;
            return Fine(s, r, n, step, fine, lo - step, hi + step) ?? (lo, hi);
        }

        /// <summary>The lowest and highest height where the shape is solid, found on fine slices (or null if none).</summary>
        static (double Lo, double Hi)? Fine(Shape s, double r, int n, double step, double fine, double from, double to)
        {
            var slices = Math.Max(2, (int)Math.Ceiling((to - from) / fine));
            double lo = double.MaxValue, hi = double.MinValue;
            for (var j = 0; j < n; j++)
            for (var i = 0; i < n; i++)
            {
                var x = s.BoundCenter.X - r + i * step;
                var y = s.BoundCenter.Y - r + j * step;
                var inside = false;
                var low = 0.0;
                for (var k = 0; k <= slices; k++)
                {
                    var z = from + (to - from) * k / slices;
                    if (s.Distance(new V(x, y, z)) > 0) continue;
                    if (!inside) low = z;
                    inside = true;
                    hi = Math.Max(hi, z);
                }
                if (inside) lo = Math.Min(lo, low);
            }
            if (lo > hi) return null;
            return (lo - fine, hi + fine);
        }
    }

    /// <summary>The shape and its mirror image across X = 0 (the figure's middle, left to right): pairs that match.</summary>
    sealed class Mirrored : Shape
    {
        readonly Shape _s;
        public Mirrored(Shape s)
        {
            _s = s;
            BoundCenter = new V(0, s.BoundCenter.Y, s.BoundCenter.Z);
            BoundRadius = Math.Abs(s.BoundCenter.X) + s.BoundRadius;
            Steep = s.Steep;
        }
        public override double Distance(V p) => Math.Min(_s.Distance(p), _s.Distance(new V(-p.X, p.Y, p.Z)));
    }

    /// <summary>A surface texture pressed into a shape: <c>depth</c> mm from the lowest to the highest point, features <c>size</c> mm across.</summary>
    public sealed class Texture(string kind, double depth, double size, V dir)
    {
        public readonly string Kind = kind;
        public readonly double Depth = depth, Size = size;
        readonly V _dir = dir.Normal;

        /// <summary>0 (lowest) to 1 (highest) at p, for a shape centred at c of about radius r.</summary>
        public double Height(V p, V c, double r)
        {
            switch (Kind)
            {
                case "bumps": return Noise(p * (1 / Size));
                case "stone":
                {
                    double sum = 0, amp = 1, norm = 0, f = 1 / Size;
                    for (var o = 0; o < 3; o++, amp *= 0.5, f *= 2.1)
                    {
                        sum += amp * (1 - Math.Abs(Noise(p * f + new V(o * 17.3, o * 5.1, o * 9.7)) * 2 - 1));
                        norm += amp;
                    }
                    return sum / norm;
                }
                case "scales":
                {
                    var f1 = Cells(p * (1 / Size));
                    var t = Math.Clamp(f1 / 0.75, 0, 1);
                    return 1 - t * t;
                }
                case "fur":
                {
                    var (u, w) = Across(_dir);
                    var q = new V(p.Dot(u) / (0.4 * Size), p.Dot(w) / (0.4 * Size), p.Dot(_dir) / (3 * Size));
                    return Noise(q);
                }
                case "grooves":
                {
                    // Lines running along dir, spaced size apart round the shape (a whole number of them, so no seam).
                    var (u, w) = Across(_dir);
                    var rel = p - c;
                    var n = Math.Max(3, Math.Round(2 * Math.PI * r * 0.8 / Size));
                    return 0.5 + 0.5 * Math.Cos(n * Math.Atan2(rel.Dot(w), rel.Dot(u)));
                }
                default: return 0.5;
            }
        }

        static (V U, V W) Across(V d)
        {
            var u = (Math.Abs(d.Z) < 0.9 ? new V(0, 0, 1) : new V(1, 0, 0)).Cross(d).Normal;
            return (u, d.Cross(u).Normal);
        }

        static double Hash(int x, int y, int z)
        {
            unchecked
            {
                var h = (uint)x * 0x8da6b343u ^ (uint)y * 0xd8163841u ^ (uint)z * 0xcb1ab31fu;
                h = (h ^ (h >> 13)) * 0x85ebca6bu;
                h ^= h >> 16;
                return h / 4294967295.0;
            }
        }

        /// <summary>Smooth value noise, 0 to 1, features about 1 apart.</summary>
        static double Noise(V p)
        {
            int ix = (int)Math.Floor(p.X), iy = (int)Math.Floor(p.Y), iz = (int)Math.Floor(p.Z);
            double fx = p.X - ix, fy = p.Y - iy, fz = p.Z - iz;
            static double Fade(double t) => t * t * t * (t * (t * 6 - 15) + 10);
            double ux = Fade(fx), uy = Fade(fy), uz = Fade(fz);
            double L(double a, double b, double t) => a + (b - a) * t;
            return L(L(L(Hash(ix, iy, iz), Hash(ix + 1, iy, iz), ux), L(Hash(ix, iy + 1, iz), Hash(ix + 1, iy + 1, iz), ux), uy),
                     L(L(Hash(ix, iy, iz + 1), Hash(ix + 1, iy, iz + 1), ux), L(Hash(ix, iy + 1, iz + 1), Hash(ix + 1, iy + 1, iz + 1), ux), uy), uz);
        }

        /// <summary>Distance to the nearest of points scattered about 1 apart (round cells: scales).</summary>
        static double Cells(V p)
        {
            int ix = (int)Math.Floor(p.X), iy = (int)Math.Floor(p.Y), iz = (int)Math.Floor(p.Z);
            var best = 9.0;
            for (var dz = -1; dz <= 1; dz++)
            for (var dy = -1; dy <= 1; dy++)
            for (var dx = -1; dx <= 1; dx++)
            {
                int cx = ix + dx, cy = iy + dy, cz = iz + dz;
                var f = new V(cx + Hash(cx, cy, cz), cy + Hash(cz, cx, cy), cz + Hash(cy, cz, cx));
                best = Math.Min(best, (p - f).Length);
            }
            return best;
        }
    }

    /// <summary>A shape with a texture on its surface (only worked out near the surface, where it shows).</summary>
    sealed class Textured : Shape
    {
        readonly Shape _s;
        readonly Texture _t;
        public Textured(Shape s, Texture t)
        {
            _s = s;
            _t = t;
            BoundCenter = s.BoundCenter;
            BoundRadius = s.BoundRadius + t.Depth / 2;
            Steep = s.Steep;
        }
        public override double Distance(V p)
        {
            var d = _s.Distance(p);
            if (Math.Abs(d) > _t.Depth * 1.5 + 0.05) return d;   // the texture moves the surface by depth/2 at most
            return d - _t.Depth * (_t.Height(p, _s.BoundCenter, _s.BoundRadius) - 0.5);
        }
    }

    sealed class Sphere(V c, double r) : Shape
    {
        public override double Distance(V p) => (p - c).Length - r;
    }

    sealed class Ellipsoid(V c, V r, Turn? turn) : Shape
    {
        public override double Distance(V p)
        {
            var q = turn?.ToLocal(p - c) ?? p - c;
            var k0 = (q / r).Length;
            var k1 = (q / new V(r.X * r.X, r.Y * r.Y, r.Z * r.Z)).Length;
            return k1 < 1e-12 ? -Math.Min(r.X, Math.Min(r.Y, r.Z)) : k0 * (k0 - 1) / k1;
        }
    }

    /// <summary>A limb: rounded at both ends, radius ra at a tapering to rb at b.</summary>
    sealed class Capsule(V a, V b, double ra, double rb) : Shape
    {
        public override double Distance(V p) => RoundCone(a, b, ra, rb, p);
    }

    /// <summary>
    /// Distance to a cone with round ends: radius ra at a and rb at b, both ends spherical (a point when the radius is
    /// 0). Shared by the capsule, the tube's bits, and a blended cone.
    /// </summary>
    static double RoundCone(V a, V b, double ra, double rb, V p)
    {
        var ba = b - a;
        var l2 = ba.Dot(ba);
        if (l2 < 1e-12) return (p - a).Length - Math.Max(ra, rb);
        var rr = ra - rb;
        var a2 = l2 - rr * rr;
        var il2 = 1 / l2;
        var pa = p - a;
        var y = pa.Dot(ba);
        var z = y - l2;
        var xv = pa * l2 - ba * y;
        var x2 = xv.Dot(xv);
        var y2 = y * y * l2;
        var z2 = z * z * l2;
        var k = Math.Sign(rr) * rr * rr * x2;
        if (Math.Sign(z) * a2 * z2 > k) return Math.Sqrt(x2 + z2) * il2 - rb;
        if (Math.Sign(y) * a2 * y2 < k) return Math.Sqrt(x2 + y2) * il2 - ra;
        return (Math.Sqrt(x2 * a2 * il2) + y * rr) * il2 - ra;
    }

    /// <summary>A cylinder with flat ends from a to b (pins, holes, axles).</summary>
    sealed class Cylinder(V a, V b, double r) : Shape
    {
        public override double Distance(V p)
        {
            var ba = b - a;
            var pa = p - a;
            var baba = ba.Dot(ba);
            var paba = pa.Dot(ba);
            var x = (pa * baba - ba * paba).Length - r * baba;
            var y = Math.Abs(paba - baba * 0.5) - baba * 0.5;
            var x2 = x * x;
            var y2 = y * y * baba;
            var d = Math.Max(x, y) < 0 ? -Math.Min(x2, y2 * 1) : (x > 0 ? x2 : 0) + (y > 0 ? y2 : 0);
            return Math.Sign(d) * Math.Sqrt(Math.Abs(d)) / baba;
        }
    }

    sealed class Box(V c, V half, double round, Turn? turn) : Shape
    {
        public override double Distance(V p)
        {
            var q = (turn?.ToLocal(p - c) ?? p - c).Abs - half + new V(round, round, round);
            var outside = new V(Math.Max(q.X, 0), Math.Max(q.Y, 0), Math.Max(q.Z, 0)).Length;
            return outside + Math.Min(q.Max, 0) - round;
        }
    }

    /// <summary>A ring around its local Z axis: <c>radius</c> to the middle of the tube, <c>thickness</c> the tube's radius.</summary>
    sealed class Torus(V c, double big, double small, Turn? turn) : Shape
    {
        public override double Distance(V p)
        {
            var q = turn?.ToLocal(p - c) ?? p - c;
            var ring = Math.Sqrt(q.X * q.X + q.Y * q.Y) - big;
            return Math.Sqrt(ring * ring + q.Z * q.Z) - small;
        }
    }

    /// <summary>
    /// Where two parts meet: a point on the seam, the direction from <c>b</c> into <c>a</c>, and the peg's diameter.
    /// The part <c>a</c> gets a socket and the part <c>b</c> a peg, both cut flat on one side so they can't turn.
    /// </summary>
    public sealed class Join(string a, string b, V at, V axis, double size, bool connector = false)
    {
        /// <summary>True: a loose connector part goes into sockets in both parts, instead of a peg grown on one.</summary>
        public bool Connector { get; } = connector;
        /// <summary>The gap all round the peg, so the parts still fit after printing.</summary>
        public const double Gap = 0.15;

        public string A { get; } = a;
        public string B { get; } = b;
        public V At { get; } = at;
        /// <summary>From <c>b</c> into <c>a</c>, a unit vector.</summary>
        public V Axis { get; } = axis.Normal;
        /// <summary>The peg's diameter in mm.</summary>
        public double Size { get; } = size;
        /// <summary>The way the peg's flat faces: any unit vector across the axis, the same for the peg and its socket.</summary>
        public V Flat { get; } = Across(axis.Normal);

        internal static V Across(V axis)
        {
            var other = Math.Abs(axis.X) < 0.9 ? new V(1, 0, 0) : new V(0, 1, 0);
            var c = axis.Cross(other);
            return c.Length < 1e-9 ? axis.Cross(new V(0, 0, 1)).Normal : c.Normal;
        }

        /// <summary>How far along the axis a point is from the seam (positive on the <c>a</c> side).</summary>
        public double H(V p) => (p - At).Dot(Axis);

        /// <summary>The peg: a D-shaped cylinder sunk 0.5 mm into <c>b</c>, reaching <c>size</c> mm into <c>a</c>, with a chamfer at its tip.</summary>
        public double Peg(V p) => D(p, 0, Size / 2, -0.5, Size, 0.4);

        /// <summary>The socket: the same D, 0.15 mm bigger all round, from just below the seam to past the peg's tip.</summary>
        public double Socket(V p) => D(p, Gap, Size / 2 + Gap, -0.1, Size + 0.4, 0);

        double D(V p, double grow, double r, double h0, double h1, double chamfer)
        {
            var h = H(p);
            var rel = p - At;
            var across = rel - Axis * h;
            // The key: the round side is cut flat at 0.6 of the size, so the peg can only go in one way.
            var shrink = chamfer > 0 ? Math.Clamp(h - (h1 - chamfer), 0, chamfer) : 0;
            var radial = Math.Max(across.Length - (r - shrink), across.Dot(Flat) - (Size * 0.3 + grow));
            var along = Math.Max(h0 - h, h - h1);
            var ox = Math.Max(radial, 0);
            var oy = Math.Max(along, 0);
            return Math.Min(Math.Max(radial, along), 0) + Math.Sqrt(ox * ox + oy * oy);
        }
    }

    /// <summary>
    /// A loose connector (S14): a keyed section through both parts, printed on its own end. Both parts get a socket
    /// 0.15 mm bigger a side, at least 10 mm deep, so a snapped connector is reprinted, not the part.
    /// </summary>
    public sealed class Connector(string part, string a, string b, V at, V axis, double width, double height, double length)
    {
        public string Part { get; } = part;
        public string A { get; } = a;
        public string B { get; } = b;
        public V At { get; } = at;
        /// <summary>From <c>b</c> into <c>a</c>, a unit vector.</summary>
        public V Axis { get; } = axis.Normal;
        /// <summary>The section, across the axis: a rounded rectangle <c>width</c> wide and <c>height</c> tall.</summary>
        public double Width { get; } = width;
        public double Height { get; } = height;
        /// <summary>How far it goes into each part: half its length, at least 10 mm.</summary>
        public double Into { get; } = length / 2;
        public double Length => 2 * Into;
        public V Flat { get; } = Join.Across(axis.Normal);
        public V Across => Axis.Cross(Flat);

        /// <summary>The standard sizes: the section with the depth it needs in each part.</summary>
        public static (double Width, double Height, double Length) Standard(double size) =>
            size <= 6 ? (6, 10, 20) : size <= 9 ? (8, 13, 26) : (12, 18, 40);

        /// <summary>How far along the axis a point is from the seam (positive on the <c>a</c> side).</summary>
        public double H(V p) => (p - At).Dot(Axis);

        /// <summary>The connector itself.</summary>
        public double Solid(V p) => Box(p, 0, -Into, Into);

        /// <summary>The socket in one part: the connector's section, 0.15 mm bigger a side, open at the seam.</summary>
        public double Socket(V p, bool sideA) =>
            sideA ? Box(p, Join.Gap, -1, Into + 0.2) : Box(p, Join.Gap, -Into - 0.2, 1);

        /// <summary>The section from <paramref name="from"/> to <paramref name="to"/> along the axis, rounded, grown by <paramref name="grow"/>.</summary>
        double Box(V p, double grow, double from, double to)
        {
            var rel = p - At;
            var h = rel.Dot(Axis);
            var u = rel.Dot(Flat);
            var w = rel.Dot(Across);
            var r = Math.Min(Width, Height) * 0.22;
            var qx = Math.Abs(u) - (Width / 2 + grow - r);
            var qy = Math.Abs(w) - (Height / 2 + grow - r);
            var qz = Math.Abs(h - (from + to) / 2) - Math.Max((to - from) / 2 - r, 0.01);
            var ox = Math.Max(qx, 0);
            var oy = Math.Max(qy, 0);
            var oz = Math.Max(qz, 0);
            return Math.Min(Math.Max(qx, Math.Max(qy, qz)), 0) + Math.Sqrt(ox * ox + oy * oy + oz * oz) - r;
        }
    }

    // ---- the sculpt ------------------------------------------------------------------------------------------------

    public sealed class Model
    {
        public readonly List<Shape> Shapes = [];
        /// <summary>Two parts meet here: a socket in <see cref="Join.A"/>, a peg on <see cref="Join.B"/>.</summary>
        public readonly List<Join> Joins = [];
        /// <summary>The loose connectors (S14): each prints as its own part, and both joined parts get a socket.</summary>
        public readonly List<Connector> Connectors = [];
        /// <summary>How many colour inserts were unnamed, so each unnamed one gets its own part name.</summary>
        public int InsetCount;
        /// <summary>The parts to print, in order of first appearance ("main" for shapes with no part).</summary>
        public readonly List<string> PartNames = [];
        /// <summary>Where model files came from: their names, triangle counts and how long they took to read.</summary>
        public readonly List<string> Sources = [];
        /// <summary>Things about the model files that Claude should know before printing (open edges).</summary>
        public readonly List<string> Warnings = [];
        /// <summary>True when any shape names a part: only then is the model split into parts.</summary>
        public bool HasParts;
        /// <summary>Cut flat at Z = 0, so it stands on the bed.</summary>
        public bool FlatBottom = true;
        /// <summary>The stand a mesh shape asked for (S13), and the part it prints as.</summary>
        public StandSpec? Stand;
        public string? StandPart;
        public bool StandOnePiece;
        /// <summary>The picture the figure was made from: its part is painted from it after the sculpt.</summary>
        public string? Picture;
        public string? PicturePart;
        /// <summary>The box the stand's raised words fill, so their thin strokes aren't reported as a thin wall.</summary>
        public (V Min, V Max)? WordsBox;
        /// <summary>The grid step in mm (smaller = finer and slower); 0 = chosen from the size.</summary>
        public double Detail;

        /// <summary>The field: negative inside the part. With parts, the sharp union of the parts' fields.</summary>
        public double Field(V p)
        {
            if (HasParts)
            {
                var u = 1e9;
                foreach (var part in PartNames) u = Math.Min(u, PartField(p, part));
                return u;
            }
            var d = 1e9;
            foreach (var s in Shapes)
            {
                if (s.Subtract)
                {
                    var c = s.Distance(p);
                    d = SmoothMax(d, -c, s.Blend);
                }
                else
                {
                    // A shape far from here can't change the result: skip working it out.
                    if ((p - s.BoundCenter).Length - s.BoundRadius > d + s.Blend) continue;
                    d = SmoothMin(d, s.Distance(p), s.Blend);
                }
            }
            if (FlatBottom) d = Math.Max(d, -p.Z);
            return d;
        }

        /// <summary>The textures on the shapes.</summary>
        public readonly List<Texture> Textures = [];

        /// <summary>
        /// How fast the field can change, mm per mm (1.5 for exact distances; a warp or a texture makes it steeper). The
        /// mesher uses it to skip work, so a value that is too small makes holes.
        /// </summary>
        public double Steepness
        {
            get
            {
                var steep = 1.0;
                foreach (var s in Shapes) steep = Math.Max(steep, s.Steep);
                return Math.Max(1.5, steep * 1.5) + (Textures.Count == 0 ? 0 : Textures.Max(t => 3 * t.Depth / t.Size));
            }
        }

        /// <summary>The filament slots used, in order.</summary>
        public List<int> Colors => Shapes.Where(s => !s.Subtract).Select(s => s.Color).Distinct().Order().ToList();

        /// <summary>
        /// Negative where the part is in filament slot <paramref name="color"/>: like paint, each shape colours what it
        /// covers over the shapes before it. The first shape's colour fills everything else (the blends between shapes).
        /// The slots' regions never overlap and leave no gaps.
        /// </summary>
        public double Paint(V p, int color)
        {
            var first = Shapes.First(s => !s.Subtract).Color;
            var d = first == color ? -1e9 : 1e9;
            foreach (var s in Shapes)
            {
                if (s.Subtract) continue;
                var e = s.Distance(p);
                d = s.Color == color ? Math.Min(d, e) : Math.Max(d, -e);
            }
            return d;
        }

        /// <summary>The part in filament slot <paramref name="color"/> only.</summary>
        public double PieceField(V p, int color) => Math.Max(Field(p), Paint(p, color));

        /// <summary>
        /// One part's field: its own adding shapes, the subtracts with no part, the seam cut, and the peg or socket of
        /// every join that names it. Parts never blend into each other.
        /// </summary>
        public double PartField(V p, string part)
        {
            // A loose connector is a part of its own, made of nothing but its own shape.
            foreach (var c in Connectors) if (SameName(c.Part, part)) return c.Solid(p);
            var d = 1e9;
            foreach (var s in Shapes)
            {
                if (s.Subtract)
                {
                    // A subtract with no part carves every part; one with a part carves only that part.
                    if (s.Part != null && !SameName(s.Part, part)) continue;
                    d = SmoothMax(d, -s.Distance(p), s.Blend);
                }
                else if (s.Inset)
                {
                    // A colour insert: its own part, and only the half in front of its flat back.
                    if (SameName(s.Part ?? "main", part)) d = Math.Min(d, Insert(s, p));
                }
                else
                {
                    if (!SameName(s.Part ?? "main", part)) continue;
                    if ((p - s.BoundCenter).Length - s.BoundRadius > d + s.Blend) continue;
                    d = SmoothMin(d, s.Distance(p), s.Blend);
                }
            }
            // The part an insert sits in gets a pocket: the insert's front half, 0.15 mm bigger all round.
            foreach (var s in Shapes)
                if (s.Inset && SameName(s.InsetParent ?? "main", part))
                    d = Math.Max(d, -Math.Max(s.Distance(p) - Join.Gap, -(p - s.BoundCenter).Dot(s.InsetAxis)));
            // A connector's socket is cut in both of its parts, and no peg is grown.
            foreach (var c in Connectors)
            {
                if (SameName(c.A, part)) d = Math.Max(d, -c.Socket(p, true));
                if (SameName(c.B, part)) d = Math.Max(d, -c.Socket(p, false));
            }
            foreach (var j in Joins)
            {
                // The seam: a keeps its side of the plane, b keeps the other.
                if (SameName(j.A, part)) d = Math.Max(d, -j.H(p));
                if (SameName(j.B, part)) d = Math.Max(d, j.H(p));
            }
            foreach (var j in Joins)
            {
                if (j.Connector) continue;   // a connector's sockets are above; no peg is grown
                if (SameName(j.B, part)) d = Math.Min(d, j.Peg(p));      // sharp union
                if (SameName(j.A, part)) d = Math.Max(d, -j.Socket(p));   // sharp subtract
            }
            if (FlatBottom) d = Math.Max(d, -p.Z);
            return d;
        }

        /// <summary>
        /// Negative where a part is in filament slot <paramref name="color"/>: like <see cref="Paint"/> but over that
        /// part's shapes only. The peg takes the part's first colour.
        /// </summary>
        public double PartPaint(V p, string part, int color)
        {
            var first = PartColor(part);
            var d = first == color ? -1e9 : 1e9;
            foreach (var s in Shapes)
            {
                if (s.Subtract || !SameName(s.Part ?? "main", part)) continue;
                var e = s.Distance(p);
                d = s.Color == color ? Math.Min(d, e) : Math.Max(d, -e);
            }
            foreach (var j in Joins)
                if (SameName(j.B, part))
                {
                    var peg = j.Peg(p);
                    d = first == color ? Math.Min(d, peg) : Math.Max(d, -peg);
                }
            return d;
        }

        /// <summary>One part in one filament slot only.</summary>
        public double PieceField(V p, string part, int color) => Math.Max(PartField(p, part), PartPaint(p, part, color));

        /// <summary>A colour insert's own solid: the shape in front of its flat back, so it can print on that face.</summary>
        static double Insert(Shape s, V p) => Math.Max(s.Distance(p), -(p - s.BoundCenter).Dot(s.InsetAxis));

        /// <summary>The filament slot of a part's first shape (1 for a loose connector, which has none).</summary>
        public int PartColor(string part) =>
            Shapes.Where(s => !s.Subtract && SameName(s.Part ?? "main", part)).Select(s => s.Color).DefaultIfEmpty(1).First();

        /// <summary>The filament slots used by a part's shapes, in order.</summary>
        public List<int> ColorsOfPart(string part) =>
            Shapes.Where(s => !s.Subtract && SameName(s.Part ?? "main", part)).Select(s => s.Color).Distinct().Order().ToList();
    }

    /// <summary>Part names are compared without regard to case.</summary>
    static bool SameName(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    public static double SmoothMin(double a, double b, double k)
    {
        if (k <= 0) return Math.Min(a, b);
        var h = Math.Max(k - Math.Abs(a - b), 0) / k;
        return Math.Min(a, b) - h * h * k * 0.25;
    }

    public static double SmoothMax(double a, double b, double k) => -SmoothMin(-a, -b, k);

    /// <summary>
    /// Signed distance from (px, py) to a closed 2D outline: negative inside. Exact (edge distances, sign from a
    /// crossing count), so a profile or an outline can be any shape. Given clockwise or anticlockwise, it is the same.
    /// </summary>
    static double Poly(double px, double py, IReadOnlyList<double> xs, IReadOnlyList<double> ys)
    {
        var d = double.MaxValue;
        var inside = false;
        for (var i = 0; i < xs.Count; i++)
        {
            var j = i == 0 ? xs.Count - 1 : i - 1;
            double xi = xs[i], yi = ys[i], xj = xs[j], yj = ys[j];
            var ex = xj - xi;
            var ey = yj - yi;
            var wx = px - xi;
            var wy = py - yi;
            var t = Math.Clamp((wx * ex + wy * ey) / Math.Max(ex * ex + ey * ey, 1e-18), 0, 1);
            var dx = wx - ex * t;
            var dy = wy - ey * t;
            d = Math.Min(d, dx * dx + dy * dy);
            if (yi > py != yj > py && px < (xj - xi) * (py - yi) / (yj - yi) + xi) inside = !inside;
        }
        return (inside ? -1 : 1) * Math.Sqrt(d);
    }

    /// <summary>Signed distance to a rounded rectangle of half sizes (hw, hd) and corner radius r.</summary>
    static double RoundRect(double px, double py, double hw, double hd, double r)
    {
        var qx = Math.Abs(px) - hw + r;
        var qy = Math.Abs(py) - hd + r;
        var ox = Math.Max(qx, 0);
        var oy = Math.Max(qy, 0);
        return Math.Min(Math.Max(qx, qy), 0) + Math.Sqrt(ox * ox + oy * oy) - r;
    }

    /// <summary>A 2D profile run through Catmull-Rom, eight points between each pair, so it comes out round.</summary>
    static List<(double R, double Z)> Smooth2(IReadOnlyList<(double R, double Z)> pts)
    {
        var smooth = new List<(double R, double Z)>();
        for (var i = 0; i < pts.Count - 1; i++)
        {
            var p0 = pts[Math.Max(i - 1, 0)];
            var p1 = pts[i];
            var p2 = pts[i + 1];
            var p3 = pts[Math.Min(i + 2, pts.Count - 1)];
            for (var s = 0; s < 8; s++)
            {
                var t = s / 8.0;
                double t2 = t * t, t3 = t2 * t;
                smooth.Add((Math.Max(0, (p1.R * 2 + (p2.R - p0.R) * t + (p0.R * 2 - p1.R * 5 + p2.R * 4 - p3.R) * t2 + (p1.R * 3 - p0.R - p2.R * 3 + p3.R) * t3) * 0.5),
                            (p1.Z * 2 + (p2.Z - p0.Z) * t + (p0.Z * 2 - p1.Z * 5 + p2.Z * 4 - p3.Z) * t2 + (p1.Z * 3 - p0.Z - p2.Z * 3 + p3.Z) * t3) * 0.5));
            }
        }
        smooth.Add(pts[^1]);
        return smooth;
    }

    static double Num(JsonNode? n, string what)
    {
        if (n is JsonValue v && (v.TryGetValue<double>(out var d) || double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) && double.IsFinite(d))
            return d;
        throw new InvalidOperationException($"{what} needs a number.");
    }

    static V Vec(JsonNode? n, string what)
    {
        if (n is JsonArray { Count: 3 } a) return new V(Num(a[0], what), Num(a[1], what), Num(a[2], what));
        throw new InvalidOperationException($"{what} needs [x, y, z] in mm.");
    }

    static (double A, double B) Pair(JsonNode? n, string what)
    {
        if (n is JsonArray { Count: 2 } a) return (Num(a[0], what), Num(a[1], what));
        throw new InvalidOperationException($"{what} needs [width, depth] in mm.");
    }

    static double Positive(JsonNode? n, string what)
    {
        var d = Num(n, what);
        return d > 0 ? d : throw new InvalidOperationException($"{what} must be more than 0.");
    }

    /// <summary>Reads Claude's description (see the sculpt tool) into a model.</summary>
    public static Model Parse(JsonArray shapes, double smooth, bool flatBottom, double detail)
    {
        var m = new Model { FlatBottom = flatBottom, Detail = detail };
        var joins = new List<(string A, string B, V At, V Axis, double Size, bool Connector)>();
        var i = 0;
        foreach (var node in shapes)
        {
            i++;
            if (node is not JsonObject o) throw new InvalidOperationException($"Shape {i} isn't an object.");
            var type = o["type"]?.ToString().Trim().ToLowerInvariant() ?? "";
            string W(string key) => $"Shape {i} ({type}) {key}";
            // Set for a mesh shape, so its stand and its picture can be found after its own keys are read.
            string? meshPath = null;
            if (type == "join")
            {
                // Where two parts meet. Kept apart from the shapes: a join adds no material of its own.
                string Name(string key)
                {
                    if (o[key] is JsonValue v && v.ToString().Trim() is { Length: > 0 } name) return name;
                    throw new InvalidOperationException($"Join {i} needs a part name in \"{key}\".");
                }
                var axis = o["axis"] is null ? new V(0, 0, 1) : Vec(o["axis"], $"Join {i} axis");
                if (axis.Length < 1e-9) throw new InvalidOperationException($"Join {i} axis can't be [0, 0, 0].");
                var size = o["size"] is null ? 5 : Num(o["size"], $"Join {i} size");
                if (size <= 0) throw new InvalidOperationException($"Join {i} size must be more than 0.");
                // "join": "connector" makes a loose connector part and sockets in both parts; the default grows a peg.
                var kind = (o["join"] ?? o["kind"])?.ToString().Trim().ToLowerInvariant() ?? "peg";
                if (kind is not ("peg" or "connector")) throw new InvalidOperationException($"Join {i}: join is \"peg\" or \"connector\".");
                joins.Add((Name("a"), Name("b"), Vec(o["at"], $"Join {i} at"), axis, Math.Clamp(size, 2, 12), kind == "connector"));
                continue;
            }
            Turn? turn = o["rotate"] is JsonArray ? new Turn(Vec(o["rotate"], W("rotate"))) : null;
            Shape s;
            switch (type)
            {
                case "sphere":
                {
                    var c = Vec(o["center"], W("center"));
                    var r = Positive(o["radius"], W("radius"));
                    s = new Sphere(c, r) { BoundCenter = c, BoundRadius = r };
                    break;
                }
                case "ellipsoid":
                {
                    var c = Vec(o["center"], W("center"));
                    var r = Vec(o["radii"], W("radii"));
                    if (r.X <= 0 || r.Y <= 0 || r.Z <= 0) throw new InvalidOperationException($"{W("radii")} must all be more than 0.");
                    s = new Ellipsoid(c, r, turn) { BoundCenter = c, BoundRadius = r.Max };
                    break;
                }
                case "capsule":
                {
                    var a = Vec(o["from"], W("from"));
                    var b = Vec(o["to"], W("to"));
                    var ra = Positive(o["radius"], W("radius"));
                    var rb = o["radius_to"] is null ? ra : Positive(o["radius_to"], W("radius_to"));
                    s = new Capsule(a, b, ra, rb) { BoundCenter = (a + b) * 0.5, BoundRadius = (b - a).Length / 2 + Math.Max(ra, rb) };
                    break;
                }
                case "cylinder":
                {
                    var a = Vec(o["from"], W("from"));
                    var b = Vec(o["to"], W("to"));
                    if ((b - a).Length < 1e-6) throw new InvalidOperationException($"{W("from/to")} must differ.");
                    var r = Positive(o["radius"], W("radius"));
                    s = new Cylinder(a, b, r) { BoundCenter = (a + b) * 0.5, BoundRadius = Math.Sqrt(Math.Pow((b - a).Length / 2, 2) + r * r) };
                    break;
                }
                case "box":
                {
                    var c = Vec(o["center"], W("center"));
                    var size = Vec(o["size"], W("size"));
                    if (size.X <= 0 || size.Y <= 0 || size.Z <= 0) throw new InvalidOperationException($"{W("size")} must all be more than 0.");
                    var half = size * 0.5;
                    var round = o["round"] is null ? 0 : Math.Clamp(Num(o["round"], W("round")), 0, Math.Min(half.X, Math.Min(half.Y, half.Z)));
                    s = new Box(c, half, round, turn) { BoundCenter = c, BoundRadius = half.Length };
                    break;
                }
                case "torus":
                {
                    var c = Vec(o["center"], W("center"));
                    var big = Positive(o["radius"], W("radius"));
                    var small = Positive(o["thickness"], W("thickness"));
                    s = new Torus(c, big, small, turn) { BoundCenter = c, BoundRadius = big + small };
                    break;
                }
                case "cone":
                {
                    var a = Vec(o["from"], W("from"));
                    var b = Vec(o["to"], W("to"));
                    if ((b - a).Length < 1e-6) throw new InvalidOperationException($"{W("from/to")} must differ.");
                    var ra = Positive(o["radius"], W("radius"));
                    var rb = o["radius_to"] is null ? 0 : Math.Max(0, Num(o["radius_to"], W("radius_to")));
                    s = new Cone(a, b, ra, rb) { BoundCenter = (a + b) * 0.5, BoundRadius = (b - a).Length / 2 + Math.Max(ra, rb) };
                    break;
                }
                case "wedge":
                {
                    var c = Vec(o["center"], W("center"));
                    var size = Vec(o["size"], W("size"));
                    if (size.X <= 0 || size.Y <= 0 || size.Z <= 0) throw new InvalidOperationException($"{W("size")} must all be more than 0.");
                    var half = size * 0.5;
                    var round = o["round"] is null ? 0 : Math.Clamp(Num(o["round"], W("round")), 0, Math.Min(half.X, Math.Min(half.Y, half.Z)) * 0.9);
                    // A cup: how deep a dish is cut into the front face (a cupped ear). It never cuts right through.
                    var cup = o["cup"] is null ? 0 : Math.Clamp(Num(o["cup"], W("cup")), 0, half.Y * 1.2);
                    s = new Wedge(c, half, round, turn, cup) { BoundCenter = c, BoundRadius = half.Length };
                    break;
                }
                case "tube":
                {
                    if (o["points"] is not JsonArray { Count: >= 2 } pa) throw new InvalidOperationException($"{W("points")} needs 2 or more [x, y, z] points.");
                    var pts = pa.Select((n, k) => Vec(n, W($"point {k + 1}"))).ToList();
                    var ra = Positive(o["radius"], W("radius"));
                    var rb = o["radius_to"] is null ? ra : Positive(o["radius_to"], W("radius_to"));
                    s = new Tube(pts, ra, rb);
                    break;
                }
                case "revolve":
                {
                    // A profile of [radius, height] points, spun round local Z.
                    var c = Vec(o["center"], W("center"));
                    if (o["profile"] is not JsonArray { Count: >= 2 } prof)
                        throw new InvalidOperationException($"{W("profile")} needs 2 or more [radius, height] points.");
                    var pts = prof.Select((n, k) =>
                    {
                        if (n is not JsonArray { Count: 2 } a) throw new InvalidOperationException($"{W($"profile point {k + 1}")} needs [radius, height].");
                        var r = Num(a[0], W($"profile point {k + 1} radius"));
                        if (r < 0) throw new InvalidOperationException($"{W($"profile point {k + 1}")}: the radius can't be below 0.");
                        return (R: r, Z: Num(a[1], W($"profile point {k + 1} height")));
                    }).ToList();
                    if (o["smooth"] is JsonValue sv2 && sv2.TryGetValue<bool>(out var smoothProfile) && smoothProfile) pts = Smooth2(pts);
                    var rs = pts.Select(p => p.R).ToList();
                    var zs = pts.Select(p => p.Z).ToList();
                    // Close the profile along the axis when an end isn't on it, so an open outline still makes a solid.
                    if (rs[0] > 0) { rs.Insert(0, 0); zs.Insert(0, zs[0]); }
                    if (rs[^1] > 0) { rs.Add(0); zs.Add(zs[^1]); }
                    var zmid = (zs.Min() + zs.Max()) / 2;
                    var maxR = rs.Max();
                    s = new Revolve(c, rs, zs, turn)
                    {
                        BoundCenter = c + (turn?.ToWorld(new V(0, 0, zmid)) ?? new V(0, 0, zmid)),
                        BoundRadius = Math.Sqrt(maxR * maxR + Math.Pow((zs.Max() - zs.Min()) / 2, 2)),
                    };
                    break;
                }
                case "extrude":
                {
                    // A 2D outline in X-Y, pushed up through local Z, with a bevel on both faces.
                    var c = Vec(o["center"], W("center"));
                    if (o["outline"] is not JsonArray { Count: >= 3 } ol)
                        throw new InvalidOperationException($"{W("outline")} needs 3 or more [x, y] points.");
                    var xs = new List<double>();
                    var ys = new List<double>();
                    var k = 0;
                    foreach (var n in ol)
                    {
                        k++;
                        if (n is not JsonArray { Count: 2 } a) throw new InvalidOperationException($"{W($"outline point {k}")} needs [x, y].");
                        xs.Add(Num(a[0], W($"outline point {k} x")));
                        ys.Add(Num(a[1], W($"outline point {k} y")));
                    }
                    var height = Positive(o["height"], W("height"));
                    var narrow = Math.Min(xs.Max() - xs.Min(), ys.Max() - ys.Min());
                    var bevel = o["bevel"] is null ? 0 : Math.Clamp(Num(o["bevel"], W("bevel")), 0, Math.Min(height / 2, narrow / 2) * 0.99);
                    var rx = Math.Max(Math.Abs(xs.Min()), Math.Abs(xs.Max()));
                    var ry = Math.Max(Math.Abs(ys.Min()), Math.Abs(ys.Max()));
                    s = new Extrude(c, xs, ys, height, bevel, turn)
                    {
                        BoundCenter = c,
                        BoundRadius = Math.Sqrt(rx * rx + ry * ry + height * height / 4),
                    };
                    break;
                }
                case "loft":
                {
                    var a = Vec(o["from"], W("from"));
                    var b = Vec(o["to"], W("to"));
                    if ((b - a).Length < 1e-6) throw new InvalidOperationException($"{W("from/to")} must differ.");
                    var (fw, fd) = Pair(o["size_from"], W("size_from"));
                    var (tw, td) = Pair(o["size_to"], W("size_to"));
                    if (fw <= 0 || fd <= 0 || tw <= 0 || td <= 0)
                        throw new InvalidOperationException($"{W("size_from/size_to")} must all be more than 0.");
                    var round = o["round"] is null ? 0 : Math.Max(0, Num(o["round"], W("round")));
                    s = new Loft(a, b, fw, fd, tw, td, round)
                    {
                        BoundCenter = (a + b) * 0.5,
                        BoundRadius = (b - a).Length / 2 + Math.Max(Math.Max(fw, fd), Math.Max(tw, td)) / 2 + round,
                    };
                    break;
                }
                case "mesh":
                {
                    // A model file's surface as a shape: the toy finish, colours, pegs or a hollow on any model.
                    var file = o["file"]?.ToString() ?? throw new InvalidOperationException($"{W("file")} needs a model file, like \"fox_live.stl\".");
                    var at = o["at"] is null ? new V(0, 0, 0) : Vec(o["at"], W("at"));
                    if (o["height"] is not null && o["scale"] is not null)
                        throw new InvalidOperationException($"{W("height")}: give height or scale, not both.");
                    var height = 0.0;
                    if (o["height"] is not null)
                    {
                        height = Num(o["height"], W("height"));
                        if (height <= 0) throw new InvalidOperationException($"{W("height")} must be more than 0.");
                    }
                    var scale = 0.0;
                    if (o["scale"] is not null)
                    {
                        scale = Num(o["scale"], W("scale"));
                        if (scale <= 0) throw new InvalidOperationException($"{W("scale")} must be more than 0.");
                    }
                    var path = MeshFile.Locate(file);
                    meshPath = path;
                    var watch = System.Diagnostics.Stopwatch.StartNew();
                    var from = MeshFile.Read(path);
                    var ms = new MeshShape(from, Path.GetFileName(path), at, height, scale, turn);
                    watch.Stop();
                    m.Sources.Add($"{Path.GetFileName(path)}: {ms.Triangles:N0} triangles, read in {watch.Elapsed.TotalSeconds:0.00} s");
                    s = ms;
                    break;
                }
                default:
                    throw new InvalidOperationException($"Shape {i}: unknown type \"{type}\" (sphere, ellipsoid, capsule, cylinder, box, torus, cone, wedge, tube, revolve, extrude, loft, mesh).");
            }
            // A taper, twist or bend warps the shape before anything else is done with it.
            if (o["taper"] is not null || o["twist"] is not null || o["bend"] is not null)
                s = new Warped(s,
                    o["taper"] is null ? 1 : Math.Clamp(Num(o["taper"], W("taper")), 0.05, 20),
                    o["twist"] is null ? 0 : Num(o["twist"], W("twist")),
                    o["bend"] is null ? 0 : Num(o["bend"], W("bend")));
            // A wall with an empty inside: after the warps (so the wall follows them) and before the texture.
            if (o["hollow"] is not null)
            {
                var wall = Num(o["hollow"], W("hollow"));
                if (wall > 0) s = new Hollowed(s, Math.Max(0.8, wall));
            }
            if (o["texture"] is JsonObject to)
            {
                var kind = to["type"]?.ToString().Trim().ToLowerInvariant() ?? "";
                if (kind is not ("bumps" or "stone" or "scales" or "fur" or "grooves"))
                    throw new InvalidOperationException($"{W("texture")}: type is bumps, stone, scales, fur or grooves.");
                var depth = to["depth"] is null ? 0.4 : Positive(to["depth"], W("texture depth"));
                var tsize = to["size"] is null ? 1.5 : Positive(to["size"], W("texture size"));
                var dir = to["direction"] is null ? new V(0, 0, 1) : Vec(to["direction"], W("texture direction"));
                if (dir.Length < 1e-9) throw new InvalidOperationException($"{W("texture direction")} can't be [0, 0, 0].");
                var texture = new Texture(kind, depth, tsize, dir);
                m.Textures.Add(texture);
                s = new Textured(s, texture);
            }
            if (o["mirror"] is JsonValue mv && mv.TryGetValue<bool>(out var mirror) && mirror) s = new Mirrored(s);
            s.Subtract = o["subtract"] is JsonValue sv && sv.TryGetValue<bool>(out var sub) && sub;
            if (o["part"] is not null)
            {
                if (o["part"]!.ToString().Trim() is not { Length: > 0 } pn) throw new InvalidOperationException($"{W("part")} needs a name, like \"head\".");
                s.Part = pn;
            }
            if (o["inset"] is JsonValue iv && iv.TryGetValue<bool>(out var inset) && inset)
            {
                // A colour insert: it becomes its own part, and the part it sits in gets a pocket for it.
                if (s.Subtract) throw new InvalidOperationException($"{W("inset")} can't be on a subtract shape.");
                s.Inset = true;
                s.InsetParent = s.Part ?? "main";
                s.Part = o["name"]?.ToString().Trim() is { Length: > 0 } named ? named : $"{s.InsetParent} inset {++m.InsetCount}";
            }
            s.Blend = o["blend"] is null ? smooth : Math.Max(0, Num(o["blend"], W("blend")));
            if (o["color"] is not null)
            {
                var c = Num(o["color"], W("color"));
                if (c != Math.Floor(c) || c < 1 || c > 4) throw new InvalidOperationException($"{W("color")} is a filament slot, 1 to 4.");
                s.Color = (int)c;
            }
            m.Shapes.Add(s);
            // A mesh shape's stand, and the picture it was made from: read after its own keys, so its part is known.
            if (s is MeshShape meshShape && meshPath != null)
            {
                if (o["stand"] is JsonObject stand)
                    AddStand(m, meshShape, StandSpec.Read(stand, W("stand")), Math.Max(0, smooth), joins);
                PictureOf(m, meshPath, meshShape.Part ?? "main");
            }
        }
        foreach (var s in m.Shapes.Where(x => x.Inset)) s.InsetAxis = Facing(m, s);
        // Open model files: a hole wider than about ten build steps is closed with a flat lid, not filled by the
        // winding number, so say so and give its rough width.
        var step = 0.5;
        try { step = Frame(m).H; } catch (InvalidOperationException) { /* reported when the model is built */ }
        foreach (var shape in m.Shapes.OfType<MeshShape>())
        {
            if (shape.OpenEdges == 0) continue;
            if (shape.OpenLoop > 10 * step)
            {
                var across = (shape.OpenLoop / Math.PI).ToString("0.#", CultureInfo.InvariantCulture);
                m.Warnings.Add($"The model {shape.Source} has {shape.OpenEdges:N0} open edges; the biggest hole is about {across} mm across and is closed with a flat lid, so check the preview.");
            }
            else
                m.Warnings.Add($"The model {shape.Source} has {shape.OpenEdges:N0} open edges; the winding number closes small holes, but check the preview.");
        }
        Finish(m, joins);
        return m;
    }

    /// <summary>
    /// The way a colour insert faces out of its part: of the three axes, the one along which the part around it
    /// changes most, on the side where the part's surface is outside. That is the insert's front, and its flat back is
    /// the plane across it through its middle.
    /// </summary>
    static V Facing(Model m, Shape inset)
    {
        double Around(V p)
        {
            var d = 1e9;
            foreach (var s in m.Shapes)
            {
                if (s == inset || s.Subtract) continue;
                if ((p - s.BoundCenter).Length - s.BoundRadius > d) continue;
                d = Math.Min(d, s.Distance(p));
            }
            return d;
        }

        var reach = Math.Max(inset.BoundRadius * 0.8, 0.5);
        var best = new V(0, 0, 1);
        var bestDiff = -1.0;
        foreach (var axis in new[] { new V(1, 0, 0), new V(0, 1, 0), new V(0, 0, 1) })
        {
            var diff = Around(inset.BoundCenter + axis * reach) - Around(inset.BoundCenter - axis * reach);
            if (Math.Abs(diff) <= bestDiff) continue;
            bestDiff = Math.Abs(diff);
            best = diff >= 0 ? axis : axis * -1;
        }
        return best;
    }

    // ---- meshing (surface nets: one vertex per grid cell the surface crosses, pulled onto the surface) -------------

    public sealed class Mesh
    {
        public readonly List<V> Vertices = [];
        public readonly List<(int A, int B, int C)> Triangles = [];

        public V Min => new(Vertices.Min(v => v.X), Vertices.Min(v => v.Y), Vertices.Min(v => v.Z));
        public V Max => new(Vertices.Max(v => v.X), Vertices.Max(v => v.Y), Vertices.Max(v => v.Z));

        /// <summary>Enclosed volume in mm³ (positive when the triangles face outwards).</summary>
        public double Volume => Triangles.Sum(t => Vertices[t.A].Dot(Vertices[t.B].Cross(Vertices[t.C]))) / 6;

        /// <summary>The volume of each separate piece, biggest first (a piece that doesn't touch the rest falls off).</summary>
        public List<double> Pieces()
        {
            var parent = Enumerable.Range(0, Vertices.Count).ToArray();
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            foreach (var (a, b, c) in Triangles) { parent[Find(a)] = Find(b); parent[Find(b)] = Find(c); }
            var vol = new Dictionary<int, double>();
            foreach (var t in Triangles)
            {
                var root = Find(t.A);
                vol[root] = vol.GetValueOrDefault(root) + Vertices[t.A].Dot(Vertices[t.B].Cross(Vertices[t.C])) / 6;
            }
            return vol.Values.OrderByDescending(v => v).ToList();
        }
    }

    /// <summary>The grid step for a model of this size: fine enough to look smooth, at most about 20 million points.</summary>
    public static double StepFor(V size, double asked, double finest = 0)
    {
        var step = asked > 0 ? asked : Math.Clamp(size.Max / 260, 0.12, 1.0);
        if (asked <= 0 && finest > 0) step = Math.Max(0.08, Math.Min(step, finest / 5));   // a texture needs a few steps per bump
        while ((size.X / step + 5) * (size.Y / step + 5) * (size.Z / step + 5) > 30e6) step *= 1.1;
        return step;
    }

    /// <summary>Where the part can be (the adding shapes, grown by their blend) and the grid step.</summary>
    static (V Lo, V Hi, double H) Frame(Model m)
    {
        double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9;
        foreach (var s in m.Shapes.Where(s => !s.Subtract))
        {
            var r = s.BoundRadius + s.Blend;
            x0 = Math.Min(x0, s.BoundCenter.X - r); x1 = Math.Max(x1, s.BoundCenter.X + r);
            y0 = Math.Min(y0, s.BoundCenter.Y - r); y1 = Math.Max(y1, s.BoundCenter.Y + r);
            z0 = Math.Min(z0, s.BoundCenter.Z - r); z1 = Math.Max(z1, s.BoundCenter.Z + r);
        }
        if (m.FlatBottom) z0 = Math.Max(z0, 0);
        if (z1 <= z0) throw new InvalidOperationException("Nothing is above the bed (Z = 0): move the shapes up, or turn flat_bottom off.");
        var finest = m.Textures.Count > 0 ? m.Textures.Min(t => t.Size) : 0;
        return (new V(x0, y0, z0), new V(x1, y1, z1), StepFor(new V(x1 - x0, y1 - y0, z1 - z0), m.Detail, finest));
    }

    /// <summary>
    /// Where one part can be: its own adding shapes, plus the room a peg it carries needs past the seam. The grid step
    /// is the whole model's, so every part has the same detail.
    /// </summary>
    static (V Lo, V Hi, double H) Frame(Model m, string part)
    {
        double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9;
        void Grow(V c, double r)
        {
            x0 = Math.Min(x0, c.X - r); x1 = Math.Max(x1, c.X + r);
            y0 = Math.Min(y0, c.Y - r); y1 = Math.Max(y1, c.Y + r);
            z0 = Math.Min(z0, c.Z - r); z1 = Math.Max(z1, c.Z + r);
        }
        foreach (var s in m.Shapes.Where(s => !s.Subtract && SameName(s.Part ?? "main", part)))
            Grow(s.BoundCenter, s.BoundRadius + s.Blend);
        foreach (var j in m.Joins.Where(j => SameName(j.B, part)))
            Grow(j.At + j.Axis * (j.Size / 2), j.Size);
        foreach (var c in m.Connectors.Where(c => SameName(c.Part, part)))
            Grow(c.At, c.Length);
        if (m.FlatBottom) z0 = Math.Max(z0, 0);
        if (z1 <= z0) throw new InvalidOperationException($"Part \"{part}\" has nothing above the bed (Z = 0).");
        var h = Frame(m).H;
        // The letters cut into a stand's front edge are small: build that part finer, so their edges come out clean.
        if (m.Stand?.Words != null && SameName(part, m.StandPart ?? "main")) h = Math.Min(h, 0.15);
        return (new V(x0, y0, z0), new V(x1, y1, z1), h);
    }

    public static Mesh Build(Model m, CancellationToken ct = default)
    {
        var (lo, hi, h) = Frame(m);
        SetFar(m, h);
        return Build(m.Field, lo, hi, h, m.Steepness, ct);
    }

    /// <summary>
    /// Meshes any distance field (negative inside) on a grid of its own, for shapes made outside a sculpt: a model cut
    /// into colour parts is one field per part.
    /// </summary>
    public static Mesh MeshField(Func<V, double> f, V lo, V hi, double h, double steep = 1.6, CancellationToken ct = default)
        => Build(f, lo, hi, h, steep, ct);

    /// <summary>How far from the surface a coarse cell can be and still hold the surface: a point of the cell is at
    /// most half the cell's diagonal from one of its corners, plus a margin.</summary>
    static double Near(double h, double steep) => steep * 2.6 * h * Math.Sqrt(3);

    /// <summary>Tells each imported model how far the mesher looks, so a point far from its surface is answered without
    /// searching its whole tree.</summary>
    static void SetFar(Model m, double h)
    {
        var far = 2 * Near(h, m.Steepness);
        foreach (var s in m.Shapes) if (s is MeshShape shape) shape.Far = far;
    }

    /// <summary>How long each part of the last build took, for the log.</summary>
    public static string? LastTiming;

    /// <summary>The part in one filament slot (see <see cref="Model.Paint"/>), on the same grid as the whole part.</summary>
    public static Mesh BuildPiece(Model m, int color, CancellationToken ct = default)
    {
        var (lo, hi, h) = Frame(m);
        SetFar(m, h);
        return Build(p => m.PieceField(p, color), lo, hi, h, m.Steepness, ct);
    }

    /// <summary>One part of the sculpt, on the whole model's grid.</summary>
    public static Mesh BuildPart(Model m, string part, CancellationToken ct = default)
    {
        var (lo, hi, h) = Frame(m, part);
        SetFar(m, h);
        return Build(p => m.PartField(p, part), lo, hi, h, m.Steepness, ct);
    }

    /// <summary>One colour of one part, on the same grid as the part.</summary>
    public static Mesh BuildPiece(Model m, string part, int color, CancellationToken ct = default)
    {
        var (lo, hi, h) = Frame(m, part);
        SetFar(m, h);
        return Build(p => m.PieceField(p, part, color), lo, hi, h, m.Steepness, ct);
    }

    /// <summary>
    /// Turns a part so its best flat face lies on the bed, then sits it there with Z starting at 0 and X/Y centred.
    /// <paramref name="seams"/> are the ways out of the part at each of its seams.
    /// </summary>
    public static Mesh LayFlat(Mesh mesh, IReadOnlyList<V>? seams = null) => Lay(mesh, Down(mesh, seams));

    /// <summary>
    /// The way a part should go down: the way with the biggest flat contact (any of the six axes, or a seam's way out).
    /// Two ways within 5% of each other pick the lower part.
    /// </summary>
    public static V Down(Mesh mesh, IReadOnlyList<V>? seams = null)
    {
        var ways = new List<V> { new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1) };
        if (seams != null) ways.AddRange(seams.Where(s => s.Length > 1e-9).Select(s => s.Normal));
        var flat = Math.Cos(10 * Math.PI / 180);
        var best = new V(0, 0, -1);
        double bestArea = -1, bestHeight = 0;
        foreach (var n in ways)
        {
            double top = double.MinValue, bottom = double.MaxValue;
            foreach (var v in mesh.Vertices) { var d = v.Dot(n); top = Math.Max(top, d); bottom = Math.Min(bottom, d); }
            // The contact area: triangles facing this way, all of them at the part's extreme.
            double area = 0;
            foreach (var (a, b, c) in mesh.Triangles)
            {
                V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
                if (Math.Min(pa.Dot(n), Math.Min(pb.Dot(n), pc.Dot(n))) < top - 0.2) continue;
                var cross = (pb - pa).Cross(pc - pa);
                var len = cross.Length;
                if (len < 1e-12 || cross.Dot(n) / len < flat) continue;
                area += len / 2;
            }
            var height = top - bottom;
            if (bestArea < 0 || area > bestArea * 1.05 || (area >= bestArea * 0.95 && height < bestHeight))
            {
                best = n;
                bestArea = Math.Max(area, 0);
                bestHeight = height;
            }
        }
        return best;
    }

    /// <summary>
    /// How a part should lie (S14): of a few dozen ways down, one with a flat face on the bed and the least overhang
    /// past 45 degrees. Returns that way, its overhang in % of the surface, and the flat contact area.
    /// </summary>
    public static (V Down, double Overhang, double Contact) Lie(Mesh mesh, IReadOnlyList<V>? seams = null)
    {
        var ways = new List<V> { new(1, 0, 0), new(-1, 0, 0), new(0, 1, 0), new(0, -1, 0), new(0, 0, 1), new(0, 0, -1) };
        if (seams != null) ways.AddRange(seams.Where(s => s.Length > 1e-9).Select(s => s.Normal));
        ways.AddRange(BigFaces(mesh, 18));
        var flat = Math.Cos(10 * Math.PI / 180);
        var steep = Math.Cos(45 * Math.PI / 180);
        var best = new V(0, 0, -1);
        double bestOver = 0, bestContact = 0, bestTall = 0;
        var found = false;
        var area = new double[mesh.Triangles.Count];
        var normal = new V[mesh.Triangles.Count];
        for (var t = 0; t < mesh.Triangles.Count; t++)
        {
            var (ia, ib, ic) = mesh.Triangles[t];
            V a = mesh.Vertices[ia], b = mesh.Vertices[ib], c = mesh.Vertices[ic];
            var cross = (b - a).Cross(c - a);
            var len = cross.Length;
            area[t] = len / 2;
            normal[t] = len > 1e-12 ? cross * (1 / len) : new V(0, 0, 0);
        }
        var all = area.Sum();
        foreach (var n in ways)
        {
            double top = double.MinValue, bottom = double.MaxValue;
            foreach (var v in mesh.Vertices) { var d = v.Dot(n); top = Math.Max(top, d); bottom = Math.Min(bottom, d); }
            double contact = 0, over = 0;
            for (var t = 0; t < mesh.Triangles.Count; t++)
            {
                var (ia, ib, ic) = mesh.Triangles[t];
                var low = Math.Min(mesh.Vertices[ia].Dot(n), Math.Min(mesh.Vertices[ib].Dot(n), mesh.Vertices[ic].Dot(n)));
                var onBed = low >= top - 0.5;   // within half a grid step of the bed: it can't need a support
                var facing = normal[t].Dot(n);
                if (onBed && facing >= flat) contact += area[t];
                // Past 45 degrees and hanging in the air: it may need a support.
                else if (!onBed && facing > steep) over += area[t];
            }
            var share = all <= 0 ? 0 : 100 * over / all;
            var tall = top - bottom;
            // A flat face on the bed comes first, then the least overhang, then the biggest contact, then the lowest.
            if (contact <= 0.2) continue;
            if (found && !(share < bestOver - 1e-9
                || (Math.Abs(share - bestOver) <= 1e-9 && (contact > bestContact * 1.02 || (contact >= bestContact * 0.98 && tall < bestTall))))) continue;
            best = n;
            bestOver = share;
            bestContact = contact;
            bestTall = tall;
            found = true;
        }
        if (!found)
        {
            // Nothing flat to stand on: the least overhang of any way, so a round part sits as well as it can.
            bestOver = double.MaxValue;
            foreach (var n in ways)
            {
                var share = Overhang(mesh, n);
                if (share >= bestOver) continue;
                best = n;
                bestOver = share;
            }
            bestContact = 0;
        }
        return (best, bestOver, bestContact);
    }

    /// <summary>The flat area (mm²) a mesh would stand on with <paramref name="down"/> on the bed.</summary>
    public static double Contact(Mesh mesh, V down)
    {
        var n = down.Normal;
        var flat = Math.Cos(10 * Math.PI / 180);
        var top = double.MinValue;
        foreach (var v in mesh.Vertices) top = Math.Max(top, v.Dot(n));
        double contact = 0;
        foreach (var (ia, ib, ic) in mesh.Triangles)
        {
            V a = mesh.Vertices[ia], b = mesh.Vertices[ib], c = mesh.Vertices[ic];
            var cross = (b - a).Cross(c - a);
            var len = cross.Length;
            if (len < 1e-12) continue;
            var low = Math.Min(a.Dot(n), Math.Min(b.Dot(n), c.Dot(n)));
            if (low >= top - 0.5 && cross.Dot(n) / len >= flat) contact += len / 2;
        }
        return contact;
    }

    /// <summary>The share (%) of a mesh's surface that hangs over more than 45 degrees with <paramref name="down"/> on the bed.</summary>
    public static double Overhang(Mesh mesh, V down)
    {
        var n = down.Normal;
        var steep = Math.Cos(45 * Math.PI / 180);
        var top = double.MinValue;
        foreach (var v in mesh.Vertices) top = Math.Max(top, v.Dot(n));
        double all = 0, over = 0;
        foreach (var (ia, ib, ic) in mesh.Triangles)
        {
            V a = mesh.Vertices[ia], b = mesh.Vertices[ib], c = mesh.Vertices[ic];
            var cross = (b - a).Cross(c - a);
            var len = cross.Length;
            if (len < 1e-12) continue;
            var piece = len / 2;
            all += piece;
            var low = Math.Min(a.Dot(n), Math.Min(b.Dot(n), c.Dot(n)));
            if (low < top - 0.5 && cross.Dot(n) / len > steep) over += piece;
        }
        return all <= 0 ? 0 : 100 * over / all;
    }

    /// <summary>The ways of the biggest flat faces of a mesh: a part often has a good side that isn't an axis.</summary>
    static List<V> BigFaces(Mesh mesh, int most)
    {
        var faces = new Dictionary<(int, int, int), (V N, double A)>();
        foreach (var (ia, ib, ic) in mesh.Triangles)
        {
            V a = mesh.Vertices[ia], b = mesh.Vertices[ib], c = mesh.Vertices[ic];
            var cross = (b - a).Cross(c - a);
            var len = cross.Length;
            if (len < 1e-9) continue;
            var n = cross * (1 / len);
            var key = ((int)Math.Round(n.X * 20), (int)Math.Round(n.Y * 20), (int)Math.Round(n.Z * 20));
            var old = faces.GetValueOrDefault(key);
            faces[key] = (old.N.Length > 0 ? old.N : n, old.A + len / 2);
        }
        return faces.Values.OrderByDescending(f => f.A).Take(most).Select(f => f.N).ToList();
    }

    /// <summary>The turn that puts <paramref name="down"/> to -Z, worked out for one point.</summary>
    static V TurnV(V v, V down)
    {
        var n = down.Normal;
        var axis = n.Cross(new V(0, 0, -1));
        var sin = axis.Length;
        var cos = n.Dot(new V(0, 0, -1));
        if (sin < 1e-9) return cos > 0 ? v : new V(v.X, -v.Y, -v.Z);   // already down, or straight up: half a turn
        var u = axis * (1 / sin);
        var a = Math.Atan2(sin, cos);
        var (c, s) = (Math.Cos(a), Math.Sin(a));
        return v * c + u.Cross(v) * s + u * (u.Dot(v) * (1 - c));
    }

    /// <summary>
    /// Where a part lands once it is turned: its lowest point to Z = 0 and its middle to X/Y = 0. Worked out from the
    /// whole part, so its colour pieces can take the same turn and move and still fit together.
    /// </summary>
    public static V MoveFor(Mesh mesh, V down)
    {
        double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9;
        foreach (var v in mesh.Vertices)
        {
            var t = TurnV(v, down);
            x0 = Math.Min(x0, t.X); x1 = Math.Max(x1, t.X);
            y0 = Math.Min(y0, t.Y); y1 = Math.Max(y1, t.Y);
            z0 = Math.Min(z0, t.Z);
        }
        return new V(-(x0 + x1) / 2, -(y0 + y1) / 2, -z0);
    }

    /// <summary>The mesh turned and moved by a placement (see <see cref="MoveFor"/>).</summary>
    public static Mesh Place(Mesh mesh, V down, V move)
    {
        var made = new Mesh();
        made.Triangles.AddRange(mesh.Triangles);
        foreach (var v in mesh.Vertices) made.Vertices.Add(TurnV(v, down) + move);
        return made;
    }

    /// <summary>Turns a mesh so <paramref name="down"/> points to -Z, then sits it on the bed and centres X/Y.</summary>
    public static Mesh Lay(Mesh mesh, V down) => Place(mesh, down, MoveFor(mesh, down));

    /// <summary>The same mesh moved by <paramref name="by"/>.</summary>
    public static Mesh Shift(Mesh mesh, V by)
    {
        var made = new Mesh();
        made.Triangles.AddRange(mesh.Triangles);
        foreach (var v in mesh.Vertices) made.Vertices.Add(v + by);
        return made;
    }

    /// <summary>
    /// Meshes the surface where <paramref name="f"/> is 0. The field is only worked out exactly near the surface: a
    /// coarse grid first, then the fine one wherever the surface could be (it can't change faster than
    /// <paramref name="steep"/> mm per mm), which is most of the time saved on a detailed part.
    /// </summary>
    static Mesh Build(Func<V, double> f, V lo, V hi, double h, double steep, CancellationToken ct)
    {
        double x0 = lo.X, y0 = lo.Y, z0 = lo.Z, x1 = hi.X, y1 = hi.Y, z1 = hi.Z;
        // Two empty steps all round, so the surface never touches the edge of the grid (the mesh stays closed).
        x0 -= 2 * h; y0 -= 2 * h; z0 -= 2 * h;
        int nx = (int)Math.Ceiling((x1 - x0) / h) + 3, ny = (int)Math.Ceiling((y1 - y0) / h) + 3, nz = (int)Math.Ceiling((z1 - z0) / h) + 3;
        V At(int i, int j, int k) => new(x0 + i * h, y0 + j * h, z0 + k * h);

        var clock = System.Diagnostics.Stopwatch.StartNew();
        // The coarse grid: a point every Cs fine steps.
        const int Cs = 4;
        int mx = (nx - 1) / Cs + 2, my = (ny - 1) / Cs + 2, mz = (nz - 1) / Cs + 2;
        var coarse = new float[(long)mx * my * mz];
        long CIndex(int i, int j, int k) => ((long)k * my + j) * mx + i;
        Parallel.For(0, mz, new ParallelOptions { CancellationToken = ct }, k =>
        {
            for (var j = 0; j < my; j++)
            for (var i = 0; i < mx; i++)
                coarse[CIndex(i, j, k)] = (float)f(At(i * Cs, j * Cs, k * Cs));
        });

        // A coarse cell the surface can't reach: every corner further from it than a point of the cell can be.
        var reach = Near(h, steep);
        var field = new float[(long)nx * ny * nz];
        long Index(int i, int j, int k) => ((long)k * ny + j) * nx + i;
        Parallel.For(0, nz, new ParallelOptions { CancellationToken = ct }, k =>
        {
            var ck = Math.Min(k / Cs, mz - 2);
            var tz = (k - ck * Cs) / (double)Cs;
            for (var j = 0; j < ny; j++)
            {
                var cj = Math.Min(j / Cs, my - 2);
                var ty = (j - cj * Cs) / (double)Cs;
                for (var i = 0; i < nx; i++)
                {
                    if (i == 0 || j == 0 || k == 0 || i == nx - 1 || j == ny - 1 || k == nz - 1) { field[Index(i, j, k)] = 1f; continue; }
                    var ci = Math.Min(i / Cs, mx - 2);
                    var tx = (i - ci * Cs) / (double)Cs;
                    float c000 = coarse[CIndex(ci, cj, ck)], c100 = coarse[CIndex(ci + 1, cj, ck)], c010 = coarse[CIndex(ci, cj + 1, ck)], c110 = coarse[CIndex(ci + 1, cj + 1, ck)];
                    float c001 = coarse[CIndex(ci, cj, ck + 1)], c101 = coarse[CIndex(ci + 1, cj, ck + 1)], c011 = coarse[CIndex(ci, cj + 1, ck + 1)], c111 = coarse[CIndex(ci + 1, cj + 1, ck + 1)];
                    var near = Math.Min(Math.Min(Math.Min(Math.Abs(c000), Math.Abs(c100)), Math.Min(Math.Abs(c010), Math.Abs(c110))),
                                        Math.Min(Math.Min(Math.Abs(c001), Math.Abs(c101)), Math.Min(Math.Abs(c011), Math.Abs(c111)))) < reach;
                    if (near) { field[Index(i, j, k)] = (float)f(At(i, j, k)); continue; }
                    // Far from the surface: inside or outside is all that matters here.
                    double L(double a, double b, double t) => a + (b - a) * t;
                    field[Index(i, j, k)] = (float)L(L(L(c000, c100, tx), L(c010, c110, tx), ty), L(L(c001, c101, tx), L(c011, c111, tx), ty), tz);
                }
            }
        });

        var fill = clock.Elapsed.TotalSeconds;
        clock.Restart();

        // A vertex in each cell the surface passes through, at the average of where it crosses the cell's edges.
        int cx = nx - 1, cy = ny - 1, cz = nz - 1;
        var cellVertex = new int[(long)cx * cy * cz];
        long Cell(int i, int j, int k) => ((long)k * cy + j) * cx + i;
        var mesh = new Mesh();
        Span<float> corner = stackalloc float[8];
        for (var k = 0; k < cz; k++)
        for (var j = 0; j < cy; j++)
        for (var i = 0; i < cx; i++)
        {
            var mask = 0;
            for (var c = 0; c < 8; c++)
            {
                corner[c] = field[Index(i + (c & 1), j + ((c >> 1) & 1), k + ((c >> 2) & 1))];
                if (corner[c] < 0) mask |= 1 << c;
            }
            if (mask == 0 || mask == 255) { cellVertex[Cell(i, j, k)] = -1; continue; }
            double sx = 0, sy = 0, sz = 0;
            var n = 0;
            for (var c = 0; c < 8; c++)
            for (var b = 0; b < 3; b++)
            {
                if ((c & (1 << b)) != 0) continue;
                var c2 = c | (1 << b);
                if ((corner[c] < 0) == (corner[c2] < 0)) continue;
                var t = corner[c] / (corner[c] - corner[c2]);
                sx += (c & 1) + (b == 0 ? t : 0);
                sy += ((c >> 1) & 1) + (b == 1 ? t : 0);
                sz += ((c >> 2) & 1) + (b == 2 ? t : 0);
                n++;
            }
            cellVertex[Cell(i, j, k)] = mesh.Vertices.Count;
            mesh.Vertices.Add(new V(x0 + (i + sx / n) * h, y0 + (j + sy / n) * h, z0 + (k + sz / n) * h));
        }
        ct.ThrowIfCancellationRequested();

        // Pull each vertex onto the surface itself (sharper detail than the grid), never more than a step.
        var verts = mesh.Vertices;
        var e = h * 0.02;
        Parallel.For(0, verts.Count, new ParallelOptions { CancellationToken = ct }, vi =>
        {
            var p0 = verts[vi];
            var p = p0;
            for (var it = 0; it < 6; it++)
            {
                var fp = f(p);
                if (Math.Abs(fp) < h * 0.01) break;   // already on the surface: most vertices need one check
                // Forward differences: three more field calls, not six. A distance field makes them good enough,
                // and the half step keeps the wobble on a bent surface out.
                var g = new V(f(p + new V(e, 0, 0)) - fp, f(p + new V(0, e, 0)) - fp, f(p + new V(0, 0, e)) - fp) * (1 / e);
                var g2 = g.Dot(g);
                if (g2 < 1e-9) break;
                p -= g * (fp / g2 * 0.6);
            }
            var move = p - p0;
            verts[vi] = move.Length > h ? p0 + move.Normal * h : p;
        });
        LastTiming = $"field {fill:0.00} s, vertices and pull {clock.Elapsed.TotalSeconds:0.00} s";

        // A face for each grid edge the surface crosses: the four cells around it, turned to face outwards.
        void Quad(int a, int b, int c, int d, bool outward)
        {
            if (a < 0 || b < 0 || c < 0 || d < 0) return;
            if (!outward) (b, d) = (d, b);
            // Split along the shorter diagonal.
            if ((verts[a] - verts[c]).Length <= (verts[b] - verts[d]).Length) { mesh.Triangles.Add((a, b, c)); mesh.Triangles.Add((a, c, d)); }
            else { mesh.Triangles.Add((a, b, d)); mesh.Triangles.Add((b, c, d)); }
        }
        int CV(int i, int j, int k) => cellVertex[Cell(i, j, k)];
        for (var k = 1; k < nz - 1; k++)
        for (var j = 1; j < ny - 1; j++)
        for (var i = 1; i < nx - 1; i++)
        {
            var inside = field[Index(i, j, k)] < 0;
            if (inside != field[Index(i + 1, j, k)] < 0)   // edge along X: cells around it in Y and Z
                Quad(CV(i, j - 1, k - 1), CV(i, j, k - 1), CV(i, j, k), CV(i, j - 1, k), inside);
            if (inside != field[Index(i, j + 1, k)] < 0)   // along Y: cells in Z and X
                Quad(CV(i - 1, j, k - 1), CV(i - 1, j, k), CV(i, j, k), CV(i, j, k - 1), inside);
            if (inside != field[Index(i, j, k + 1)] < 0)   // along Z: cells in X and Y
                Quad(CV(i - 1, j - 1, k), CV(i, j - 1, k), CV(i, j, k), CV(i - 1, j, k), inside);
        }
        if (mesh.Triangles.Count == 0) throw new InvalidOperationException("The shapes make nothing (everything was carved away, or it's all below the bed).");
        return WithoutSpecks(mesh);
    }

    /// <summary>
    /// Drops specks: a separate bit of a handful of triangles that no printer could make, such as the sliver a small
    /// hole in an imported model leaves in its plane.
    /// </summary>
    static Mesh WithoutSpecks(Mesh mesh)
    {
        var parent = Enumerable.Range(0, mesh.Vertices.Count).ToArray();
        int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
        foreach (var (a, b, c) in mesh.Triangles) { parent[Find(a)] = Find(b); parent[Find(b)] = Find(c); }
        var volume = new Dictionary<int, double>();
        var count = new Dictionary<int, int>();
        foreach (var t in mesh.Triangles)
        {
            var root = Find(t.A);
            volume[root] = volume.GetValueOrDefault(root) + mesh.Vertices[t.A].Dot(mesh.Vertices[t.B].Cross(mesh.Vertices[t.C])) / 6;
            count[root] = count.GetValueOrDefault(root) + 1;
        }
        if (volume.Count < 2) return mesh;
        // Keep everything but a speck: under 0.5 mm³, or under half a percent of the biggest bit, in a few triangles.
        var big = volume.Values.Max(Math.Abs);
        var keep = volume.Where(v => Math.Abs(v.Value) >= Math.Max(0.5, big * 0.005) && count[v.Key] >= 8)
            .Select(v => v.Key).ToHashSet();
        if (keep.Count == volume.Count || keep.Count == 0) return mesh;
        var made = new Mesh();
        var map = new Dictionary<int, int>();
        int Map(int i)
        {
            if (!map.TryGetValue(i, out var at)) { at = map[i] = made.Vertices.Count; made.Vertices.Add(mesh.Vertices[i]); }
            return at;
        }
        foreach (var (a, b, c) in mesh.Triangles)
            if (keep.Contains(Find(a))) made.Triangles.Add((Map(a), Map(b), Map(c)));
        return made;
    }

    // ---- preview picture ---------------------------------------------------------------------------------------------

    /// <summary>The views in the preview, left to right and top to bottom: where the camera looks along.</summary>
    static readonly (V Look, V Up, bool Grid)[] Views =
    [
        (new V(0, 1, 0), new V(0, 0, 1), true),                 // front (from -Y)
        (new V(-1, 0, 0), new V(0, 0, 1), true),                // right side (from +X)
        (new V(0, 0, -1), new V(0, 1, 0), true),                // top
        (new V(-1, 1.1, -0.75).Normal, new V(0, 0, 1), false),  // three-quarter view from the front right, above
    ];

    /// <summary>
    /// A picture of the part from the front, the right, the top and at three-quarters (2 × 2 panels of
    /// <paramref name="panel"/> pixels, all at the same scale; the flat views have a 10 mm grid). BGRA pixels.
    /// </summary>
    /// <summary>The preview colour of each filament slot (1–4) when the spools' own colours aren't known.</summary>
    public static readonly (byte R, byte G, byte B)[] SlotColors = [(235, 178, 70), (70, 70, 78), (240, 240, 232), (205, 60, 50)];

    public static byte[] Render(Mesh mesh, int panel = 480) => Render([(mesh, SlotColors[0])], panel);

    /// <summary>
    /// The parts (one per filament slot, each in its colour) from the four views. With <paramref name="focus"/>, a
    /// close-up: the views centred on that point, <paramref name="focusSize"/> mm across, with a finer grid.
    /// </summary>
    public static byte[] Render(IReadOnlyList<(Mesh Mesh, (byte R, byte G, byte B) Color)> parts, int panel = 480, V? focus = null, double focusSize = 0)
    {
        int width = panel * 2, height = panel * 2;
        var px = new byte[width * height * 4];
        var depth = new float[width * height];
        Array.Fill(depth, float.MaxValue);
        for (var i = 0; i < px.Length; i += 4) { px[i] = 0x30; px[i + 1] = 0x2C; px[i + 2] = 0x2A; px[i + 3] = 255; }

        V min = parts.Select(p => p.Mesh.Min).Aggregate((a, b) => new V(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Min(a.Z, b.Z)));
        V max = parts.Select(p => p.Mesh.Max).Aggregate((a, b) => new V(Math.Max(a.X, b.X), Math.Max(a.Y, b.Y), Math.Max(a.Z, b.Z)));
        var close = focus.HasValue && focusSize > 0;
        var mid = close ? focus!.Value : (min + max) * 0.5;
        var scale = close ? panel * 0.92 / focusSize : panel * 0.86 / Math.Max((max - min).Length, 1);   // the diagonal fits every view
        var spacing = !close ? 10 : focusSize <= 25 ? 1 : focusSize <= 60 ? 5 : 10;
        for (var view = 0; view < 4; view++)
        {
            var (look, up, grid) = Views[view];
            var u = look.Cross(up).Normal;
            var v = u.Cross(look).Normal;
            int ox = view % 2 * panel, oy = view / 2 * panel;
            double cxp = ox + panel / 2.0, cyp = oy + panel / 2.0;
            (double X, double Y, double D) Project(V p) { var q = p - mid; return (cxp + q.Dot(u) * scale, cyp - q.Dot(v) * scale, q.Dot(look)); }

            if (grid)
            {
                // A line every 10 mm (1 or 5 in a close-up) through the middle, so sizes can be read off.
                var reachMm = (int)(panel / scale) + spacing;
                for (var mm = -reachMm / spacing * spacing; mm <= reachMm; mm += spacing)
                {
                    var gx = (int)Math.Round(cxp + mm * scale);
                    var gy = (int)Math.Round(cyp - mm * scale);
                    for (var t = 0; t < panel; t++)
                    {
                        if (gx > ox && gx < ox + panel) Shade(px, width, gx, oy + t, (byte)(mm == 0 ? 0x58 : 0x40));
                        if (gy > oy && gy < oy + panel) Shade(px, width, ox + t, gy, (byte)(mm == 0 ? 0x58 : 0x40));
                    }
                }
            }

            // A close-up is looked at to check carved detail, so its light comes more from the upper left: a dish or a
            // socket then shows with a dark side and a bright one, instead of as a flat patch lit straight on.
            var light = close ? (look * -0.55 + u * -0.62 + v * 0.56).Normal
                              : (look * -1 + u * -0.45 + v * 0.65).Normal;
            foreach (var (mesh, col) in parts)
            {
                // Each corner's own normal, so a curved surface shades smoothly instead of in rings of flat triangles.
                var corners = CornerNormals(mesh);
                for (var t = 0; t < mesh.Triangles.Count; t++)
            {
                var (a, b, c) = mesh.Triangles[t];
                V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
                var n = (pb - pa).Cross(pc - pa).Normal;
                if (n.Dot(look) >= 0) continue;   // facing away
                V na = corners[t * 3], nb = corners[t * 3 + 1], nc = corners[t * 3 + 2];
                var A = Project(pa); var Bq = Project(pb); var C = Project(pc);
                int xs = Math.Max(ox, (int)Math.Floor(Math.Min(A.X, Math.Min(Bq.X, C.X)))), xe = Math.Min(ox + panel - 1, (int)Math.Ceiling(Math.Max(A.X, Math.Max(Bq.X, C.X))));
                int ys = Math.Max(oy, (int)Math.Floor(Math.Min(A.Y, Math.Min(Bq.Y, C.Y)))), ye = Math.Min(oy + panel - 1, (int)Math.Ceiling(Math.Max(A.Y, Math.Max(Bq.Y, C.Y))));
                var area = (Bq.X - A.X) * (C.Y - A.Y) - (Bq.Y - A.Y) * (C.X - A.X);
                if (Math.Abs(area) < 1e-9) continue;
                for (var y = ys; y <= ye; y++)
                for (var x = xs; x <= xe; x++)
                {
                    double sx = x + 0.5, sy = y + 0.5;
                    var w0 = ((Bq.X - sx) * (C.Y - sy) - (Bq.Y - sy) * (C.X - sx)) / area;
                    var w1 = ((C.X - sx) * (A.Y - sy) - (C.Y - sy) * (A.X - sx)) / area;
                    var w2 = 1 - w0 - w1;
                    if (w0 < 0 || w1 < 0 || w2 < 0) continue;
                    var d = (float)(w0 * A.D + w1 * Bq.D + w2 * C.D);
                    var at = y * width + x;
                    if (d >= depth[at]) continue;
                    depth[at] = d;
                    var nn = na * w0 + nb * w1 + nc * w2;
                    var lum = 0.22 + 0.78 * Math.Max(0, nn.Dot(light) / Math.Max(nn.Length, 1e-12));
                    px[at * 4] = (byte)(col.B * lum); px[at * 4 + 1] = (byte)(col.G * lum); px[at * 4 + 2] = (byte)(col.R * lum);
                }
            }
            }
        }
        // Lines between the panels.
        for (var t = 0; t < width; t++) { Shade(px, width, panel, t, 0x80); Shade(px, width, t, panel, 0x80); }
        return px;
    }

    /// <summary>
    /// The normal at each triangle corner: the faces that meet at that corner and face the same way (within 40°),
    /// averaged. A smooth surface then shades smoothly, with no bands of flat triangles, and a real edge (a box's)
    /// stays sharp.
    /// </summary>
    static V[] CornerNormals(Mesh mesh)
    {
        var count = mesh.Triangles.Count;
        var faces = new V[count];
        for (var t = 0; t < count; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            faces[t] = (mesh.Vertices[b] - mesh.Vertices[a]).Cross(mesh.Vertices[c] - mesh.Vertices[a]).Normal;
        }
        // The faces at each vertex, as one table: where each vertex's list starts, then the faces themselves.
        var start = new int[mesh.Vertices.Count + 1];
        foreach (var (a, b, c) in mesh.Triangles) { start[a + 1]++; start[b + 1]++; start[c + 1]++; }
        for (var i = 1; i < start.Length; i++) start[i] += start[i - 1];
        var fill = start.ToArray();
        var list = new int[start[^1]];
        for (var t = 0; t < count; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            list[fill[a]++] = t; list[fill[b]++] = t; list[fill[c]++] = t;
        }
        var made = new V[count * 3];
        const double same = 0.766;   // cos 40°: a sharper turn is a real edge, not a smooth curve
        for (var t = 0; t < count; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            var f = faces[t];
            V At(int v)
            {
                var sum = default(V);
                for (var i = start[v]; i < start[v + 1]; i++)
                {
                    var g = faces[list[i]];
                    if (g.Dot(f) >= same) sum += g;
                }
                return sum.Length > 1e-12 ? sum.Normal : f;
            }
            made[t * 3] = At(a); made[t * 3 + 1] = At(b); made[t * 3 + 2] = At(c);
        }
        return made;
    }

    static void Shade(byte[] px, int width, int x, int y, byte grey)
    {
        var at = (y * width + x) * 4;
        if (at < 0 || at + 3 >= px.Length) return;
        px[at] = px[at + 1] = px[at + 2] = grey;
    }

    public static void SavePng(byte[] bgra, int width, int height, string path)
    {
        var bmp = System.Windows.Media.Imaging.BitmapSource.Create(width, height, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, bgra, width * 4);
        var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
        enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var f = File.Create(path);
        enc.Save(f);
    }

    // ---- all of it ---------------------------------------------------------------------------------------------------

    /// <summary>A close-up picture to make: the views centred on <c>Center</c>, <c>Size</c> mm across.</summary>
    public sealed record CloseUp(V Center, double Size, string Label);

    /// <summary>One part of a sculpt: its laid-flat STL, the STLs of its colours, and the size it prints at.</summary>
    public sealed record PartResult(string Part, string Stl, List<(int Color, string Stl)> ColorStls, V Size, int Color,
                                    string? PegFor = null, string? SocketFor = null)
    {
        /// <summary>The grid step this part was built at (a stand's letters need a finer one than the figure).</summary>
        public double Step { get; init; }
        /// <summary>The share of its surface past 45 degrees when it lies flat, in % (the aim is under 4).</summary>
        public double Overhang { get; init; }
        /// <summary>How it fits the others, when a peg or socket line above doesn't say it (a loose connector).</summary>
        public string? Fits { get; init; }
    }

    public sealed record Result(string Stl, string Preview, V Size, double Volume, int Triangles, List<double> Pieces)
    {
        /// <summary>One STL per filament slot, when the sculpt has more than one colour and no parts.</summary>
        public List<(int Color, string Stl)> ColorStls { get; init; } = [];
        public List<(CloseUp Spec, string Png)> CloseUps { get; init; } = [];
        /// <summary>One entry per part, when the sculpt uses parts.</summary>
        public List<PartResult> Parts { get; init; } = [];
        /// <summary>A picture of every part laid flat, side by side.</summary>
        public string? PartsPng { get; init; }
        /// <summary>Things to know before printing: a part in pieces, a thin wall round a peg hole, open edges.</summary>
        public List<string> Warnings { get; init; } = [];
        /// <summary>The model files in this sculpt: their names, triangle counts and how long they took to read.</summary>
        public List<string> Sources { get; init; } = [];
        public double Step { get; init; }
        /// <summary>A model painted from the picture (S13), so the figure keeps the colours it had before the sculpt.</summary>
        public string? Painted3mf { get; init; }
        /// <summary>The colour of each filament slot in <see cref="Painted3mf"/>, as hex.</summary>
        public List<string>? PaintedColors { get; init; }
        /// <summary>A picture of the figure in its picture's colours, painted after the sculpt.</summary>
        public string? PaintedPng { get; init; }
        /// <summary>What the stand came out as.</summary>
        public string? Figure { get; init; }
        /// <summary>The project with the colours as one object's parts, or one object per part (made by the slicer).</summary>
        public string? Project { get; set; }
        public string? ProjectNote { get; set; }

        /// <summary>The files for the project as (object, filament slot, STL): one object per part, else one object.</summary>
        public List<(int Object, int Color, string Stl)> AssemblePieces()
        {
            if (Parts.Count > 0)
            {
                var list = new List<(int, int, string)>();
                for (var i = 0; i < Parts.Count; i++)
                {
                    var p = Parts[i];
                    if (p.ColorStls.Count > 0) foreach (var (color, stl) in p.ColorStls) list.Add((i + 1, color, stl));
                    else list.Add((i + 1, p.Color, p.Stl));
                }
                return list;
            }
            return ColorStls.Select(c => (1, c.Color, c.Stl)).ToList();
        }
    }

    /// <summary>The mesh's triangles grouped by the filament slot painted where each one is.</summary>
    static List<(int Color, Mesh Mesh)> Painted(Model m, Mesh mesh, List<int> colors)
    {
        if (colors.Count < 2) return [(colors[0], mesh)];
        var slot = new int[mesh.Triangles.Count];
        var partNames = m.PartNames;
        Parallel.For(0, mesh.Triangles.Count, t =>
        {
            var (a, b, c) = mesh.Triangles[t];
            V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
            // Just inside the surface, under the middle of the triangle.
            var at = (pa + pb + pc) * (1.0 / 3) - (pb - pa).Cross(pc - pa).Normal * 0.05;
            if (!m.HasParts) { slot[t] = colors.FirstOrDefault(k => m.Paint(at, k) < 0, colors[0]); return; }
            // With parts: the part this bit of surface belongs to, painted by that part's own colours.
            var part = partNames[0];
            var best = m.PartField(at, part);
            foreach (var other in partNames.Skip(1))
            {
                var d = m.PartField(at, other);
                if (d < best) { best = d; part = other; }
            }
            slot[t] = colors.FirstOrDefault(k => m.PartPaint(at, part, k) < 0, colors[0]);
        });
        return colors.Select(k =>
        {
            var part = new Mesh();
            part.Vertices.AddRange(mesh.Vertices);
            for (var t = 0; t < slot.Length; t++) if (slot[t] == k) part.Triangles.Add(mesh.Triangles[t]);
            return (k, part);
        }).Where(p => p.part.Triangles.Count > 0).ToList();
    }

    static string Safe(string name)
    {
        var safe = new string(name.Trim().Select(c => char.IsLetterOrDigit(c) || c is '-' or '_' or ' ' ? c : '-').ToArray()).Trim();
        return safe.Length == 0 ? "sculpt" : safe;
    }

    /// <summary>
    /// Meshes the model and saves &lt;name&gt;.stl and &lt;name&gt;-preview.png in <paramref name="folder"/>; with
    /// more than one colour also &lt;name&gt;-color&lt;slot&gt;.stl for each; and a picture per close-up asked for.
    /// <paramref name="tints"/>: the preview colour of each slot (the spools loaded), else <see cref="SlotColors"/>.
    /// </summary>
    public static Result Make(string name, Model m, string folder, CancellationToken ct = default,
                              IReadOnlyList<CloseUp>? closeUps = null, Func<int, (byte R, byte G, byte B)?>? tints = null)
    {
        var safe = Safe(name);
        var whole = Frame(m);
        var mesh = Build(m, ct);
        var stl = Path.Combine(folder, safe + ".stl");
        var png = Path.Combine(folder, safe + "-preview.png");
        WriteStl(mesh, stl, safe);

        // Colours: a piece per filament slot to print, and the pictures show the whole surface painted by slot (drawing
        // the pieces themselves would show ragged seams where two of them meet).
        var colors = m.Colors;
        var colorStls = new List<(int, string)>();
        var partResults = new List<PartResult>();
        var warnings = new List<string>(m.Warnings);
        string? partsPng = null;
        const int panel = 480;
        // The figure painted from its picture, part by part, for the coloured project.
        var painted = new List<PictureColors.PaintedPart>();
        var palette = new List<PictureColors.Rgb>();
        var fromPicture = false;
        string? paintedFile = null;
        string? paintedPng = null;
        List<string>? paintedColors = null;
        // A standing figure is drawn from its own parts, not the one coarse field: the stand's cut letters are built at
        // a finer step, and the picture's colours sit on the figure. Only when each part prints in one colour.
        var standPreview = m.Stand != null && m.PartNames.All(part => m.ColorsOfPart(part).Count <= 1);
        var shownParts = new List<(Mesh Mesh, (byte R, byte G, byte B) Color)>();
        if (m.HasParts)
        {
            // Each part on its own, laid on its flattest side, so it prints in one colour with no supports.
            var laid = new List<(Mesh Mesh, (byte R, byte G, byte B) Color)>();
            var flatForSpare = new List<(string Part, Mesh Flat)>();
            double nextX = 0;
            foreach (var part in m.PartNames)
            {
                ct.ThrowIfCancellationRequested();
                var made = BuildPart(m, part, ct);
                // Painted where it stands, so the front of the picture faces the front of the figure.
                var slots = m.Picture != null && m.PicturePart != null && SameName(part, m.PicturePart)
                    ? PaintFigure(m, made, out palette) : [];
                if (slots.Length > 0)
                {
                    fromPicture = true;
                    // The coloured preview, of the figure where it stands: what the person sees it print as.
                    paintedPng = Path.Combine(folder, safe + "-painted.png");
                    SavePng(Render(PictureColors.Parts(made, slots, palette), panel), panel * 2, panel * 2, paintedPng);
                }
                if (standPreview)
                {
                    if (slots.Length > 0) shownParts.AddRange(PictureColors.Parts(made, slots, palette));
                    else shownParts.Add((made, tints?.Invoke(m.PartColor(part)) ?? SlotColors[m.PartColor(part) - 1]));
                }
                var seams = new List<V>();
                foreach (var j in m.Joins.Where(j => SameName(j.B, part))) seams.Add(j.Axis);
                foreach (var j in m.Joins.Where(j => SameName(j.A, part))) seams.Add(j.Axis * -1);
                // The turn with a flat face on the bed and the least overhang past 45 degrees.
                var connector = m.Connectors.FirstOrDefault(c => SameName(c.Part, part));
                var lie = Lie(made, seams);
                // A loose connector stands on its end, so its keyed section prints as drawn.
                var down = connector != null ? connector.Axis * -1 : lie.Down;
                var overhang = connector != null ? Overhang(made, down) : lie.Overhang;
                // A part with a flat face at its join prints on that face, as long as it costs no more than a couple of
                // percent of overhang: the seam's step then lies on the bed out of sight, and the part prints the way it
                // fits. A part the join only touches (a ball head) has no face there and keeps the best way down.
                if (connector == null && m.Joins.FirstOrDefault(j => SameName(j.A, part) || SameName(j.B, part)) is { } joinFace)
                {
                    var way = SameName(joinFace.A, part) ? joinFace.Axis * -1 : joinFace.Axis;
                    var onJoin = Overhang(made, way);
                    if (Contact(made, way) > 0.5 && onJoin <= overhang + 2)
                    {
                        down = way;
                        overhang = onJoin;
                    }
                }
                if (overhang >= 4)
                    warnings.Add(string.Format(CultureInfo.InvariantCulture,
                        "{0} has {1:0.#}% of its surface past 45° when it lies flat: it may need supports (the aim is under 4%).", part, overhang));
                // One turn and move for the part and for all of its colour pieces, so they still line up.
                var move = MoveFor(made, down);
                var flat = Place(made, down, move);
                if (m.Picture != null)
                    painted.Add(new PictureColors.PaintedPart(flat,
                        slots.Length > 0 ? slots : Enumerable.Repeat(m.PartColor(part), flat.Triangles.Count).ToArray(), part));
                var file = Path.Combine(folder, $"{safe}-{Safe(part)}.stl");
                WriteStl(flat, file, $"{safe} {part}");
                var mine = new List<(int Color, string Stl)>();
                var shown = new List<(int Color, Mesh Mesh)>();
                var partColors = m.ColorsOfPart(part);
                if (partColors.Count > 1)
                    foreach (var c in partColors)
                    {
                        ct.ThrowIfCancellationRequested();
                        Mesh piece;
                        try { piece = BuildPiece(m, part, c, ct); }
                        catch (InvalidOperationException) { continue; }   // painted over everywhere: nothing of it shows
                        var cf = Path.Combine(folder, $"{safe}-{Safe(part)}-color{c}.stl");
                        WriteStl(Place(piece, down, move), cf, $"{safe} {part} colour {c}");
                        mine.Add((c, cf));
                        shown.Add((c, piece));
                    }
                var pieces = made.Pieces();
                // A mirrored colour insert is meant to be two pieces (a pair of eyes); the rest should touch.
                var pair = m.Shapes.Any(s => s.Inset && s is Mirrored && SameName(s.Part ?? "main", part));
                if (pieces.Count > 1 && !pair)
                    warnings.Add($"The {part} prints as {pieces.Count} pieces that don't touch: check that its shapes overlap.");
                var fits = connector != null
                    ? string.Format(CultureInfo.InvariantCulture, "a loose connector for the {0} and the {1}, {2:0} mm long", connector.A, connector.B, connector.Length)
                    : m.Connectors.Any(c => SameName(c.A, part) || SameName(c.B, part)) ? "a socket for a loose connector" : null;
                partResults.Add(new PartResult(part, file, mine, flat.Max - flat.Min, m.PartColor(part),
                    m.Joins.FirstOrDefault(j => !j.Connector && SameName(j.B, part))?.A,
                    m.Joins.FirstOrDefault(j => !j.Connector && SameName(j.A, part))?.B)
                {
                    Step = Frame(m, part).H,
                    Overhang = overhang,
                    Fits = fits,
                });
                flatForSpare.Add((part, flat));
                // The parts picture shows each colour in its own tint, where it sits on the part.
                var offset = new V(nextX - flat.Min.X, 0, 0);
                if (shown.Count == 0)
                    laid.Add((Shift(flat, offset), tints?.Invoke(m.PartColor(part)) ?? SlotColors[m.PartColor(part) - 1]));
                else
                    foreach (var (c, pm) in shown)
                        laid.Add((Shift(Place(pm, down, move), offset), tints?.Invoke(c) ?? SlotColors[c - 1]));
                nextX += flat.Max.X - flat.Min.X + 10;
            }
            // A spare of each connector size: a snapped connector is reprinted, not the part.
            foreach (var size in m.Connectors.Select(c => (c.Width, c.Height)).Distinct())
            {
                var first = m.Connectors.First(c => c.Width == size.Width && c.Height == size.Height);
                var one = partResults.FirstOrDefault(p => string.Equals(p.Part, first.Part, StringComparison.OrdinalIgnoreCase));
                if (one == null) continue;
                var spareStl = Path.Combine(folder, $"{safe}-{Safe(one.Part)} spare.stl");
                File.Copy(one.Stl, spareStl, true);
                partResults.Add(one with { Part = one.Part + " spare", Stl = spareStl, ColorStls = [] });
                var spare = flatForSpare.FirstOrDefault(f => string.Equals(f.Part, first.Part, StringComparison.OrdinalIgnoreCase));
                if (spare.Flat == null) continue;
                var flatOne = spare.Flat;
                var offsetOne = new V(nextX - flatOne.Min.X, 0, 0);
                laid.Add((Shift(flatOne, offsetOne), tints?.Invoke(one.Color) ?? SlotColors[one.Color - 1]));
                nextX += flatOne.Max.X - flatOne.Min.X + 10;
            }
            warnings.AddRange(JoinWarnings(m));
            warnings.AddRange(FigureWarnings(m, mesh));
            if (fromPicture && painted.Count > 0)
            {
                // One 3MF with every part, painted: the figure in its picture's colours, the stand in its own.
                paintedFile = Path.Combine(folder, safe + "-painted.3mf");
                PictureColors.Write3mf(painted, paintedFile, safe);
                paintedColors = Enumerable.Range(0, 4).Select(i => i < palette.Count ? palette[i].Hex : "#D9D9D9").ToList();
            }
            partsPng = Path.Combine(folder, safe + "-parts.png");
            SavePng(Render(laid, panel), panel * 2, panel * 2, partsPng);
        }
        else if (colors.Count > 1)
        {
            foreach (var c in colors)
            {
                ct.ThrowIfCancellationRequested();
                Mesh piece;
                try { piece = BuildPiece(m, c, ct); }
                catch (InvalidOperationException) { continue; }   // painted over everywhere: nothing of it shows
                var file = Path.Combine(folder, $"{safe}-color{c}.stl");
                WriteStl(piece, file, $"{safe} colour {c}");
                colorStls.Add((c, file));
            }
        }
        // The same warning can come from more than one place: the answer lists each once.
        warnings = warnings.Distinct().ToList();
        // What the stand came out as, and why (a footprint too small for a peg prints one piece).
        string? figure = null;
        if (m.Stand != null)
        {
            var pegs = m.Joins.Count(j => SameName(j.B, "stand"));
            figure = m.StandOnePiece
                ? $"On a stand: one piece{(m.Stand.OnePiece ? " (asked for)" : ", because the footprint has no circle 5.8 mm across for a peg")}, so the figure and its stand print together."
                : $"On a stand: the figure plugs onto the stand with {pegs} peg{(pegs == 1 ? " at the biggest circle inside a foot" : "s, each at the biggest circle inside a foot")}; the stand is its own part.";
        }
        var parts = shownParts.Count > 0
            ? shownParts
            : Painted(m, mesh, colors).Select(p => (p.Mesh, tints?.Invoke(p.Color) ?? SlotColors[p.Color - 1])).ToList();

        SavePng(Render(parts, panel), panel * 2, panel * 2, png);
        var shots = new List<(CloseUp, string)>();
        var n = 0;
        foreach (var cu in closeUps ?? [])
        {
            n++;
            var label = Safe(cu.Label.Length > 0 ? cu.Label : $"close-up {n}");
            var file = Path.Combine(folder, $"{safe}-{label}.png");
            SavePng(Render(parts, panel, cu.Center, cu.Size), panel * 2, panel * 2, file);
            shots.Add((cu, file));
        }
        // How hard the field was to read, for the log: a big model's numbers show where the time went.
        foreach (var s in m.Shapes.OfType<MeshShape>())
            Log.Info($"Mesh {s.Source}: {s.Triangles:N0} triangles, {s.Queries:N0} queries, {s.Nodes:N0} distance nodes, " +
                     $"{s.WindingNodes:N0} winding nodes; {LastTiming}");
        return new Result(stl, png, mesh.Max - mesh.Min, mesh.Volume, mesh.Triangles.Count, mesh.Pieces())
        {
            ColorStls = colorStls,
            CloseUps = shots,
            Parts = partResults,
            PartsPng = partsPng,
            Warnings = warnings,
            Sources = m.Sources,
            Step = whole.H,
            Figure = figure,
            Painted3mf = paintedFile,
            PaintedColors = paintedColors,
            PaintedPng = paintedPng,
        };
    }

    /// <summary>Warnings about the joins: a thin wall round a socket, or nothing solid under a peg.</summary>
    public static List<string> JoinWarnings(Model m)
    {
        var warnings = new List<string>();
        void Add(string text) { if (!warnings.Contains(text)) warnings.Add(text); }
        // A connector's socket needs a wall round its whole section, in both parts.
        foreach (var c in m.Connectors)
        {
            // 1.2 mm of wall past the socket all round: find the socket's surface along each way, then look 1.2 mm out.
            bool Thin(string part, double h, bool sideA)
            {
                for (var k = 0; k < 16; k++)
                {
                    var a = k * Math.PI / 8;
                    var dir = c.Flat * Math.Cos(a) + c.Across * Math.Sin(a);
                    double lo = 0, hi = Math.Max(c.Width, c.Height);
                    for (var i = 0; i < 12; i++)
                    {
                        var mid = (lo + hi) / 2;
                        if (c.Socket(c.At + c.Axis * h + dir * mid, sideA) < 0) lo = mid; else hi = mid;
                    }
                    var p = c.At + c.Axis * h + dir * ((lo + hi) / 2 + 1.2);
                    if (m.PartField(p, part) > 0) return true;
                }
                return false;
            }
            var where = c.Into * 0.6;
            if (Thin(c.A, where, true))
                Add($"The {c.A} is thin around its connector socket at the join with the {c.B}: use a smaller connector or move the join.");
            if (Thin(c.B, -where, false))
                Add($"The {c.B} is thin around its connector socket at the join with the {c.A}: use a smaller connector or move the join.");
            if (c.Into < 10) Add($"A connector is only sunk {c.Into:0.#} mm into a part: sockets are at least 10 mm deep.");
        }
        foreach (var j in m.Joins)
        {
            if (j.Connector) continue;
            var r = j.Size / 2;
            var across = j.Axis.Cross(j.Flat);
            bool Ring(string part, double h, double radius)
            {
                for (var k = 0; k < 16; k++)
                {
                    var a = k * Math.PI / 8;
                    var p = j.At + j.Axis * h + j.Flat * (Math.Cos(a) * radius) + across * (Math.Sin(a) * radius);
                    if (m.PartField(p, part) > 0) return true;
                }
                return false;
            }
            if (Ring(j.A, j.Size / 2, r + Join.Gap + 1.2))
                Add($"The {j.A} is thin around its peg hole at the join with the {j.B}: use a smaller size or move the join.");
            if (Ring(j.B, -1, r + 1.2))
                Add($"The {j.B} is thin under the peg at the join with the {j.A}: the peg needs solid there.");
        }
        return warnings;
    }

    /// <summary>What Claude is told about a sculpt it made.</summary>
    public static string Describe(Result r)
    {
        var inv = CultureInfo.InvariantCulture;
        var lines = new List<string>
        {
            $"Saved {r.Stl}",
            string.Format(inv, "Size {0:0.0} × {1:0.0} × {2:0.0} mm (X × Y × Z), {3:0.0} cm³ (about {4:0} g of PLA/PETG solid; less as printed), {5:N0} triangles.",
                r.Size.X, r.Size.Y, r.Size.Z, r.Volume / 1000, r.Volume / 1000 * 1.25, r.Triangles),
        };
        var bits = r.Pieces.Skip(1).Where(v => v > 0).ToList();
        lines.Add(bits.Count == 0
            ? "One piece."
            : string.Format(inv, "{0} separate pieces: the main one and {1} that don't touch it ({2}). Overlap them into the body if they should be attached.",
                bits.Count + 1, bits.Count, string.Join(", ", bits.Select(v => (v / 1000).ToString("0.00", inv) + " cm³"))));
        lines.Add($"Preview: {r.Preview} (top row: front, right side; bottom row: top, three-quarter view; same scale, grid lines 10 mm apart). Read it and check the shape before sending it on.");
        foreach (var (cu, png) in r.CloseUps)
            lines.Add(string.Format(inv, "Close-up \"{0}\": {1} (the same four views, centred on [{2:0.#}, {3:0.#}, {4:0.#}], {5:0.#} mm across, grid lines {6} mm apart).",
                cu.Label, png, cu.Center.X, cu.Center.Y, cu.Center.Z, cu.Size, cu.Size <= 25 ? 1 : cu.Size <= 60 ? 5 : 10));
        lines.Add(string.Format(inv, "Detail: {0:0.00} mm grid.", r.Step));
        foreach (var src in r.Sources) lines.Add("From " + src + ".");
        if (r.Parts.Count > 0)
        {
            lines.Add("Parts, one STL each, each laid flat on its best face to print in one colour with no supports (aim: under 4% of its surface past 45°):");
            foreach (var p in r.Parts)
            {
                var fits = new List<string>();
                if (p.SocketFor != null) fits.Add($"a socket for the {p.SocketFor}");
                if (p.PegFor != null) fits.Add($"a peg into the {p.PegFor}");
                if (p.Fits != null) fits.Add(p.Fits);
                lines.Add(string.Format(inv, "- {0}: {1}, {2:0.0} × {3:0.0} × {4:0.0} mm, {5}{6}, {7:0.#}% overhang",
                    p.Part, p.Stl, p.Size.X, p.Size.Y, p.Size.Z,
                    p.ColorStls.Count > 0 ? "colours " + string.Join(", ", p.ColorStls.Select(c => c.Color)) : $"colour {p.Color}",
                    fits.Count > 0 ? ", " + string.Join(" and ", fits) : "",
                    p.Overhang));
            }
            var worst = r.Parts.Where(p => p.Overhang >= 4).OrderByDescending(p => p.Overhang).ToList();
            if (worst.Count > 0)
                lines.Add("Past the 4% aim: " + string.Join(", ", worst.Select(p => $"{p.Part} {p.Overhang:0.#}%")) +
                          ". Lay it flat by hand in the slicer, or let it print with supports.");
            if (r.PartsPng != null)
                lines.Add($"Parts laid flat, side by side: {r.PartsPng}. Look at it: each part should sit on a flat face, with its peg or hole in place.");
        }
        else if (r.ColorStls.Count > 1)
        {
            lines.Add("Colours, one STL per filament slot: " + string.Join("; ", r.ColorStls.Select(c => $"slot {c.Color}: {c.Stl}")));
        }
        if (r.Parts.Count > 1 || r.ColorStls.Count > 1)
        {
            lines.Add(r.Project != null
                ? (r.Parts.Count > 0
                    ? $"Project with one object per part (filament slot n prints from filament n): {r.Project}. open_in_slicer this, not the STLs."
                    : $"Project with the colours as parts of one object (filament slot n prints from filament n): {r.Project}. open_in_slicer this, not the STLs.")
                : "No project with the colours was made" + (r.ProjectNote != null ? $" ({r.ProjectNote})" : "") + ".");
        }
        if (r.Figure != null) lines.Add(r.Figure);
        if (r.PaintedPng != null) lines.Add($"Coloured preview: {r.PaintedPng} (the figure in its picture's colours, painted again after the sculpt).");
        if (r.Painted3mf != null)
            lines.Add($"Painted again from the picture: {r.Painted3mf} (the figure keeps its picture's colours; filament slot n prints from filament n).");
        foreach (var w in r.Warnings) lines.Add("Warning: " + w);
        return string.Join("\n", lines);
    }

    // ---- STL ---------------------------------------------------------------------------------------------------------

    /// <summary>A binary STL as a mesh, its corners joined where they meet (for pictures and piece counts).</summary>
    public static Mesh ReadStl(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        r.ReadBytes(80);
        var count = r.ReadUInt32();
        // A few exporters pad the end of the file, so a longer file is fine: only a short one is wrong.
        if (r.BaseStream.Length < 84 + 50L * count) throw new InvalidOperationException($"{Path.GetFileName(path)} isn't a binary STL.");
        var mesh = new Mesh();
        var index = new Dictionary<(float, float, float), int>();
        int Vertex()
        {
            var key = (r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            if (!index.TryGetValue(key, out var i))
            {
                i = index[key] = mesh.Vertices.Count;
                mesh.Vertices.Add(new V(key.Item1, key.Item2, key.Item3));
            }
            return i;
        }
        for (var t = 0; t < count; t++)
        {
            r.ReadBytes(12);   // the normal: worked out from the corners
            int a = Vertex(), b = Vertex(), c = Vertex();
            r.ReadUInt16();
            if (a != b && b != c && a != c) mesh.Triangles.Add((a, b, c));
        }
        return mesh;
    }

    /// <summary>Saves the four-view picture of an STL (as <see cref="Make"/> does for a sculpt) and returns the mesh.</summary>
    public static Mesh Picture(string stl, string png, (byte R, byte G, byte B)? tint = null)
    {
        var mesh = ReadStl(stl);
        const int panel = 480;
        SavePng(Render([(mesh, tint ?? SlotColors[0])], panel), panel * 2, panel * 2, png);
        return mesh;
    }

    /// <summary>
    /// The same model at a new height: scaled all over, still on the bed (Z = 0) and centred left–right and
    /// front–back. A flat base stays flat, so a resized model still stands.
    /// </summary>
    public static Mesh Resize(Mesh mesh, double heightMm)
    {
        var min = mesh.Min;
        var max = mesh.Max;
        var s = heightMm / Math.Max(max.Z - min.Z, 1e-9);
        var made = new Mesh();
        foreach (var v in mesh.Vertices)
            made.Vertices.Add(new V((v.X - (min.X + max.X) / 2) * s, (v.Y - (min.Y + max.Y) / 2) * s, (v.Z - min.Z) * s));
        made.Triangles.AddRange(mesh.Triangles);
        return made;
    }

    public static void WriteStl(Mesh mesh, string path, string name)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var w = new BinaryWriter(File.Create(path));
        var header = new byte[80];
        System.Text.Encoding.ASCII.GetBytes(("ForgeControl sculpt " + name).PadRight(80)[..80]).CopyTo(header, 0);
        w.Write(header);
        w.Write((uint)mesh.Triangles.Count);
        foreach (var (a, b, c) in mesh.Triangles)
        {
            V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
            var n = (pb - pa).Cross(pc - pa).Normal;
            foreach (var v in new[] { n, pa, pb, pc }) { w.Write((float)v.X); w.Write((float)v.Y); w.Write((float)v.Z); }
            w.Write((ushort)0);
        }
    }
}
