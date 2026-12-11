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
public static class Sculpt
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
    }

    /// <summary>A turn given as degrees about X, then Y, then Z; <see cref="ToLocal"/> undoes it.</summary>
    sealed class Turn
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
    }

    // ---- shapes ----------------------------------------------------------------------------------------------------

    /// <summary>One soft shape: its distance field (negative inside), and a sphere it fits in.</summary>
    public abstract class Shape
    {
        public bool Subtract;
        public double Blend;
        /// <summary>The filament slot (1–4) it's printed in; later shapes paint over earlier ones.</summary>
        public int Color = 1;
        public V BoundCenter;
        public double BoundRadius;
        public abstract double Distance(V p);
    }

    /// <summary>A tip or horn: radius ra at a narrowing (or widening) to rb at b, flat ends (rb may be 0, a point).</summary>
    sealed class Cone(V a, V b, double ra, double rb) : Shape
    {
        public override double Distance(V p)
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
    /// Noses, beaks, ears, spikes, the brim of a hood.
    /// </summary>
    sealed class Wedge(V c, V half, double round, Turn? turn) : Shape
    {
        public override double Distance(V p)
        {
            var q = turn?.ToLocal(p - c) ?? p - c;
            // The triangle in X-Z, shrunk by the rounding and then grown back by it.
            double w = Math.Max(half.X - round, 1e-6), h = Math.Max(half.Z - round, 1e-6);
            var d2 = Triangle(q.X, q.Z, -w, -h, w, -h, 0, h);
            var dy = Math.Abs(q.Y) - Math.Max(half.Y - round, 1e-6);
            double ox = Math.Max(d2, 0), oy = Math.Max(dy, 0);
            return Math.Min(Math.Max(d2, dy), 0) + Math.Sqrt(ox * ox + oy * oy) - round;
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

    /// <summary>The shape and its mirror image across X = 0 (the figure's middle, left to right): pairs that match.</summary>
    sealed class Mirrored : Shape
    {
        readonly Shape _s;
        public Mirrored(Shape s)
        {
            _s = s;
            BoundCenter = new V(0, s.BoundCenter.Y, s.BoundCenter.Z);
            BoundRadius = Math.Abs(s.BoundCenter.X) + s.BoundRadius;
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
        public override double Distance(V p)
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

    // ---- the sculpt ------------------------------------------------------------------------------------------------

    public sealed class Model
    {
        public readonly List<Shape> Shapes = [];
        /// <summary>Cut flat at Z = 0, so it stands on the bed.</summary>
        public bool FlatBottom = true;
        /// <summary>The grid step in mm (smaller = finer and slower); 0 = chosen from the size.</summary>
        public double Detail;

        /// <summary>The field: negative inside the part.</summary>
        public double Field(V p)
        {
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

        /// <summary>How fast the field can change, mm per mm (1 for exact distances; textures make it steeper).</summary>
        public double Steepness => 1.5 + (Textures.Count == 0 ? 0 : Textures.Max(t => 3 * t.Depth / t.Size));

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
    }

    public static double SmoothMin(double a, double b, double k)
    {
        if (k <= 0) return Math.Min(a, b);
        var h = Math.Max(k - Math.Abs(a - b), 0) / k;
        return Math.Min(a, b) - h * h * k * 0.25;
    }

    public static double SmoothMax(double a, double b, double k) => -SmoothMin(-a, -b, k);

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

    static double Positive(JsonNode? n, string what)
    {
        var d = Num(n, what);
        return d > 0 ? d : throw new InvalidOperationException($"{what} must be more than 0.");
    }

    /// <summary>Reads Claude's description (see the sculpt tool) into a model.</summary>
    public static Model Parse(JsonArray shapes, double smooth, bool flatBottom, double detail)
    {
        var m = new Model { FlatBottom = flatBottom, Detail = detail };
        var i = 0;
        foreach (var node in shapes)
        {
            i++;
            if (node is not JsonObject o) throw new InvalidOperationException($"Shape {i} isn't an object.");
            var type = o["type"]?.ToString().Trim().ToLowerInvariant() ?? "";
            string W(string key) => $"Shape {i} ({type}) {key}";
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
                    s = new Wedge(c, half, round, turn) { BoundCenter = c, BoundRadius = half.Length };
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
                default:
                    throw new InvalidOperationException($"Shape {i}: unknown type \"{type}\" (sphere, ellipsoid, capsule, cylinder, box, torus, cone, wedge, tube).");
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
            s.Blend = o["blend"] is null ? smooth : Math.Max(0, Num(o["blend"], W("blend")));
            if (o["color"] is not null)
            {
                var c = Num(o["color"], W("color"));
                if (c != Math.Floor(c) || c < 1 || c > 4) throw new InvalidOperationException($"{W("color")} is a filament slot, 1 to 4.");
                s.Color = (int)c;
            }
            m.Shapes.Add(s);
        }
        if (!m.Shapes.Any(s => !s.Subtract)) throw new InvalidOperationException("A sculpt needs at least one shape that adds material.");
        return m;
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

    public static Mesh Build(Model m, CancellationToken ct = default)
    {
        var (lo, hi, h) = Frame(m);
        return Build(m.Field, lo, hi, h, m.Steepness, ct);
    }

    /// <summary>The part in one filament slot (see <see cref="Model.Paint"/>), on the same grid as the whole part.</summary>
    public static Mesh BuildPiece(Model m, int color, CancellationToken ct = default)
    {
        var (lo, hi, h) = Frame(m);
        return Build(p => m.PieceField(p, color), lo, hi, h, m.Steepness, ct);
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
        // A coarse cell the surface can't reach: every corner further from it than the cell is across.
        var reach = steep * Cs * h * Math.Sqrt(3) * 1.25;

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
        var e = h * 0.05;
        Parallel.For(0, verts.Count, new ParallelOptions { CancellationToken = ct }, vi =>
        {
            var p0 = verts[vi];
            var p = p0;
            for (var it = 0; it < 3; it++)
            {
                var fp = f(p);
                var g = new V(f(p + new V(e, 0, 0)) - f(p - new V(e, 0, 0)),
                              f(p + new V(0, e, 0)) - f(p - new V(0, e, 0)),
                              f(p + new V(0, 0, e)) - f(p - new V(0, 0, e))) * (1 / (2 * e));
                var g2 = g.Dot(g);
                if (g2 < 1e-9) break;
                p -= g * (fp / g2);
            }
            var move = p - p0;
            verts[vi] = move.Length > h ? p0 + move.Normal * h : p;
        });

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
        return mesh;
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

            var light = (look * -1 + u * -0.45 + v * 0.65).Normal;
            foreach (var (mesh, col) in parts)
            foreach (var (a, b, c) in mesh.Triangles)
            {
                V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
                var n = (pb - pa).Cross(pc - pa).Normal;
                if (n.Dot(look) >= 0) continue;   // facing away
                var lum = 0.22 + 0.78 * Math.Max(0, n.Dot(light));
                byte R = (byte)(col.R * lum), G = (byte)(col.G * lum), B = (byte)(col.B * lum);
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
                    px[at * 4] = B; px[at * 4 + 1] = G; px[at * 4 + 2] = R;
                }
            }
        }
        // Lines between the panels.
        for (var t = 0; t < width; t++) { Shade(px, width, panel, t, 0x80); Shade(px, width, t, panel, 0x80); }
        return px;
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

    public sealed record Result(string Stl, string Preview, V Size, double Volume, int Triangles, List<double> Pieces)
    {
        /// <summary>One STL per filament slot, when the sculpt has more than one colour.</summary>
        public List<(int Color, string Stl)> ColorStls { get; init; } = [];
        public List<(CloseUp Spec, string Png)> CloseUps { get; init; } = [];
        public double Step { get; init; }
        /// <summary>The project with the colours as one object's parts (made afterwards, by the slicer).</summary>
        public string? Project { get; set; }
        public string? ProjectNote { get; set; }
    }

    /// <summary>The mesh's triangles grouped by the filament slot painted where each one is.</summary>
    static List<(int Color, Mesh Mesh)> Painted(Model m, Mesh mesh, List<int> colors)
    {
        if (colors.Count < 2) return [(colors[0], mesh)];
        var slot = new int[mesh.Triangles.Count];
        Parallel.For(0, mesh.Triangles.Count, t =>
        {
            var (a, b, c) = mesh.Triangles[t];
            V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
            // Just inside the surface, under the middle of the triangle.
            var at = (pa + pb + pc) * (1.0 / 3) - (pb - pa).Cross(pc - pa).Normal * 0.05;
            slot[t] = colors.FirstOrDefault(k => m.Paint(at, k) < 0, colors[0]);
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
        var mesh = Build(m, ct);
        var stl = Path.Combine(folder, safe + ".stl");
        var png = Path.Combine(folder, safe + "-preview.png");
        WriteStl(mesh, stl, safe);

        // Colours: a piece per filament slot to print, and the pictures show the whole surface painted by slot (drawing
        // the pieces themselves would show ragged seams where two of them meet).
        var colors = m.Colors;
        var colorStls = new List<(int, string)>();
        if (colors.Count > 1)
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
        var parts = Painted(m, mesh, colors).Select(p => (p.Mesh, tints?.Invoke(p.Color) ?? SlotColors[p.Color - 1])).ToList();

        const int panel = 480;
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
        return new Result(stl, png, mesh.Max - mesh.Min, mesh.Volume, mesh.Triangles.Count, mesh.Pieces())
        {
            ColorStls = colorStls,
            CloseUps = shots,
            Step = Frame(m).H,
        };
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
        if (r.ColorStls.Count > 1)
        {
            lines.Add("Colours, one STL per filament slot: " + string.Join("; ", r.ColorStls.Select(c => $"slot {c.Color}: {c.Stl}")));
            lines.Add(r.Project != null
                ? $"Project with the colours as parts of one object (filament slot n prints from filament n): {r.Project}. open_in_slicer this, not the STLs."
                : "No project with the colours was made" + (r.ProjectNote != null ? $" ({r.ProjectNote})" : "") + ".");
        }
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
