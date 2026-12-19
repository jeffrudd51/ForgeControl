using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Xml.Linq;

namespace ForgeControl.Services;

/// <summary>
/// S10 step 3: any model file as a shape. A model's surface becomes a distance field, so it can be blended, carved,
/// painted, warped, hollowed and cut into parts like any other shape. The distance comes from a bounding-box tree; the
/// inside comes from the winding number, which still gets a model with small holes right.
/// </summary>
public static partial class Sculpt
{
    // ---- a model file as a shape ------------------------------------------------------------------------------------

    /// <summary>
    /// A model file's surface as a shape. It is placed by its own frame (the bottom centre of its box is the origin):
    /// scaled to <c>height</c> (or by <c>scale</c>), turned by <c>rotate</c>, then moved so that origin goes to <c>at</c>.
    /// </summary>
    public sealed class MeshShape : Shape
    {
        readonly V[] _a, _b, _c;
        /// <summary>The triangles in the tree's order: a node's triangles are <c>_order[Start .. Start + Count]</c>.</summary>
        readonly int[] _order;
        readonly Node _root;
        /// <summary>The mesh's corners of each triangle, and the angle-weighted normal at each corner (closed models only).</summary>
        readonly int[]? _ca, _cb, _cc;
        readonly V[]? _vn;

        /// <summary>Nothing nearer than this is looked for, in world mm. The mesher sets it before it samples the field,
        /// so a point far from the surface is answered without searching the whole tree.</summary>
        public double Far = double.PositiveInfinity;

        /// <summary>For the log: how many distance queries ran, and how many tree nodes they visited.</summary>
        public long Queries, Nodes, WindingNodes;
        readonly V _origin;
        readonly double _scale;
        readonly Turn? _turn;
        V _at;

        /// <summary>The box the model fills, after scaling and turning: its lowest point is where a stand goes.</summary>
        public V BoxMin { get; private set; }
        public V BoxMax { get; private set; }

        /// <summary>The file's name, for the log and the description.</summary>
        public string Source { get; }
        public int Triangles { get; }
        /// <summary>Edges used by one triangle only: a sign that the model isn't closed.</summary>
        public int OpenEdges { get; }
        /// <summary>The longest loop of open edges, in world mm: the edge round the biggest hole.</summary>
        public double OpenLoop { get; }

        // Only Parse makes one, because the turn is the sculpt's own type.
        internal MeshShape(Mesh mesh, string source, V at, double height, double scale, Turn? turn)
        {
            if (mesh.Triangles.Count == 0) throw new InvalidOperationException($"The model {source} has no triangles.");
            if (mesh.Triangles.Count > 2_000_000)
                throw new InvalidOperationException($"The model {source} has {mesh.Triangles.Count:N0} triangles; simplify the model first (about 2 million at most).");
            Source = source;
            Triangles = mesh.Triangles.Count;
            var ta = new V[Triangles];
            var tb = new V[Triangles];
            var tc = new V[Triangles];
            for (var i = 0; i < Triangles; i++)
            {
                var t = mesh.Triangles[i];
                ta[i] = mesh.Vertices[t.A];
                tb[i] = mesh.Vertices[t.B];
                tc[i] = mesh.Vertices[t.C];
            }
            (_a, _b, _c) = (ta, tb, tc);
            (_root, _order) = Tree.Build(ta, tb, tc);
            var open = Tree.Open(mesh);
            OpenEdges = open.Edges;
            if (OpenEdges == 0 && Shells(mesh) == 1)
            {
                // A closed model of one shell needs no winding number: the nearest face's way out says inside from
                // outside. The pseudo-normal blends the angles each face covers at the closest point's corners
                // (Bærentzen and Aanæs). A model with several shells (words added to a model) can overlap, so it uses
                // the winding number: the nearest shell alone doesn't know when another shell covers the point.
                _ca = new int[Triangles]; _cb = new int[Triangles]; _cc = new int[Triangles];
                var sum = new V[mesh.Vertices.Count];
                for (var i = 0; i < Triangles; i++)
                {
                    var t = mesh.Triangles[i];
                    _ca[i] = t.A; _cb[i] = t.B; _cc[i] = t.C;
                    var cross = (tb[i] - ta[i]).Cross(tc[i] - ta[i]);
                    if (cross.Length < 1e-12) continue;   // a flat triangle has no way out
                    var face = cross.Normal;
                    sum[t.A] += face * Angle(ta[i], tb[i], tc[i]);
                    sum[t.B] += face * Angle(tb[i], tc[i], ta[i]);
                    sum[t.C] += face * Angle(tc[i], ta[i], tb[i]);
                }
                _vn = sum;
            }

            // The model's own frame: the bottom centre of its box is the origin.
            var min = mesh.Min;
            var max = mesh.Max;
            _origin = new V((min.X + max.X) / 2, (min.Y + max.Y) / 2, min.Z);
            var tall = Math.Max(max.Z - min.Z, 1e-9);
            if (scale > 0) _scale = scale;
            else if (height > 0)
            {
                if (max.Z - min.Z < 1e-6) throw new InvalidOperationException($"The model {source} is flat, so height can't set its size.");
                _scale = height / tall;
            }
            else _scale = 1;
            OpenLoop = open.Loop * _scale;
            _turn = turn;
            _at = at;

            // The bound, from the box's eight corners after the scale and the turn.
            double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9;
            for (var i = 0; i < 8; i++)
            {
                var corner = new V(i % 2 == 0 ? min.X : max.X, (i / 2) % 2 == 0 ? min.Y : max.Y, i / 4 == 0 ? min.Z : max.Z);
                var world = ToWorld(corner);
                x0 = Math.Min(x0, world.X); x1 = Math.Max(x1, world.X);
                y0 = Math.Min(y0, world.Y); y1 = Math.Max(y1, world.Y);
                z0 = Math.Min(z0, world.Z); z1 = Math.Max(z1, world.Z);
            }
            BoxMin = new V(x0, y0, z0);
            BoxMax = new V(x1, y1, z1);
            BoundCenter = new V((x0 + x1) / 2, (y0 + y1) / 2, (z0 + z1) / 2);
            BoundRadius = (new V(x1, y1, z1) - BoundCenter).Length;
            Steep = 1;
        }

        /// <summary>The number of separate closed shells (each joins its triangles through shared corners).</summary>
        static int Shells(Mesh mesh)
        {
            var parent = Enumerable.Range(0, mesh.Vertices.Count).ToArray();
            int Find(int x) { while (parent[x] != x) x = parent[x] = parent[parent[x]]; return x; }
            foreach (var (a, b, c) in mesh.Triangles) { parent[Find(a)] = Find(b); parent[Find(b)] = Find(c); }
            return mesh.Triangles.Select(t => Find(t.A)).Distinct().Count();
        }

        /// <summary>
        /// The box of the part of the model between two heights, as it would look from above: the figure's own ground
        /// shadow, which a stand is sized from (the feet, the haunches, a tail lying on the ground).
        /// </summary>
        internal (V Min, V Max) BoxIn(double z0, double z1)
        {
            double x0 = 1e9, y0 = 1e9, x1 = -1e9, y1 = -1e9;
            for (var i = 0; i < Triangles; i++)
            {
                V pa = _a[i], pb = _b[i], pc = _c[i];
                if (Math.Max(pa.Z, Math.Max(pb.Z, pc.Z)) < z0 || Math.Min(pa.Z, Math.Min(pb.Z, pc.Z)) > z1) continue;
                foreach (var v in new[] { pa, pb, pc })
                {
                    x0 = Math.Min(x0, v.X); x1 = Math.Max(x1, v.X);
                    y0 = Math.Min(y0, v.Y); y1 = Math.Max(y1, v.Y);
                }
            }
            return x1 < x0 ? (new V(0, 0, 0), new V(0, 0, 0)) : (new V(x0, y0, 0), new V(x1, y1, 0));
        }

        /// <summary>Moves the model up, for a stand under it.</summary>
        internal void Lift(double dz)
        {
            _at = _at + new V(0, 0, dz);
            BoxMin = BoxMin + new V(0, 0, dz);
            BoxMax = BoxMax + new V(0, 0, dz);
            BoundCenter = BoundCenter + new V(0, 0, dz);
        }

        /// <summary>A point of the model's own frame in world space.</summary>
        V ToWorld(V local) => _at + (_turn?.ToWorld((local - _origin) * _scale) ?? (local - _origin) * _scale);

        public override double Distance(V p) => Signed(p, out _);

        /// <summary>
        /// The same distance, and the nearest triangle's index in the mesh it was made from, so a model cut into
        /// colour parts can ask which colour is nearest to a point.
        /// </summary>
        public double Signed(V p, out int triangle)
        {
            // Back into the model's own frame, then out again: the scale makes the distance world mm.
            var q = _origin + (_turn?.ToLocal(p - _at) ?? p - _at) * (1 / _scale);
            var cap = Far / _scale;
            var d2 = Closest(q, cap, out var tri, out var bu, out var bv, out var bw);
            triangle = tri;
            // Further than Far: only the sign matters out there, and the winding number's far field is cheap.
            if (d2 >= cap * cap)
                return (Math.Abs(Winding(q)) > 0.5 ? -1 : 1) * Far;
            var d = Math.Sqrt(d2);
            // A closed model: inside is behind the nearest face. An open one: more than half a turn round the point.
            var inside = _vn != null
                ? (q - (_a[tri] * bu + _b[tri] * bv + _c[tri] * bw)).Dot(Normal(tri, bu, bv, bw)) < 0
                : Math.Abs(Winding(q)) > 0.5;
            return (inside ? -d : d) * _scale;
        }

        /// <summary>How far a point is from one triangle of the mesh this was made from, in world mm (never negative).</summary>
        internal double To(V p, int triangle)
        {
            var q = _origin + (_turn?.ToLocal(p - _at) ?? p - _at) * (1 / _scale);
            return Math.Sqrt(PointTriangle(q, _a[triangle], _b[triangle], _c[triangle], out _, out _, out _)) * _scale;
        }

        /// <summary>The nearest point on the model's outer surface to <paramref name="p"/>, in world mm, and its distance.</summary>
        public V Nearest(V p, out double distance)
        {
            var q = _origin + (_turn?.ToLocal(p - _at) ?? p - _at) * (1 / _scale);
            var d2 = Closest(q, double.PositiveInfinity, out var tri, out var bu, out var bv, out var bw);
            if (tri < 0) { distance = double.PositiveInfinity; return p; }
            var local = _a[tri] * bu + _b[tri] * bv + _c[tri] * bw;
            distance = Math.Sqrt(d2) * _scale;
            return ToWorld(local);
        }

        /// <summary>The angle at <paramref name="at"/> in the triangle.</summary>
        static double Angle(V at, V b, V c) => Math.Acos(Math.Clamp((b - at).Normal.Dot((c - at).Normal), -1, 1));

        /// <summary>The way out at the closest point on triangle <paramref name="t"/>, from its corners' angle-weighted normals.</summary>
        V Normal(int t, double u, double v, double w)
        {
            var n = _vn![_ca![t]] * u + _vn[_cb![t]] * v + _vn[_cc![t]] * w;
            var len = n.Length;
            if (len > 1e-9) return n * (1 / len);
            return (_b[t] - _a[t]).Cross(_c[t] - _a[t]).Normal;
        }

        // ---- the tree ----

        sealed class Node
        {
            public V Min, Max, Centre;
            public double Radius;
            public int Start, Count;
            public Node? Left, Right;
            /// <summary>The sum of the triangles' area-weighted normals, and their area-weighted centre.</summary>
            public V AreaNormal, AreaCentre;
        }

        static class Tree
        {
            public static (Node Root, int[] Order) Build(V[] a, V[] b, V[] c)
            {
                var centres = new V[a.Length];
                var index = new int[a.Length];
                for (var i = 0; i < a.Length; i++)
                {
                    index[i] = i;
                    centres[i] = (a[i] + b[i] + c[i]) * (1.0 / 3);
                }
                return (Make(a, b, c, centres, index, 0, index.Length), index);
            }

            static Node Make(V[] a, V[] b, V[] c, V[] centres, int[] index, int start, int count)
            {
                var min = new V(1e9, 1e9, 1e9);
                var max = new V(-1e9, -1e9, -1e9);
                for (var i = start; i < start + count; i++)
                {
                    var t = index[i];
                    foreach (var v in new[] { a[t], b[t], c[t] })
                    {
                        min = new V(Math.Min(min.X, v.X), Math.Min(min.Y, v.Y), Math.Min(min.Z, v.Z));
                        max = new V(Math.Max(max.X, v.X), Math.Max(max.Y, v.Y), Math.Max(max.Z, v.Z));
                    }
                }
                var node = new Node
                {
                    Min = min, Max = max, Centre = (min + max) * 0.5, Radius = Math.Max((max - min).Length / 2, 1e-9),
                    Start = start, Count = count,
                };
                // The dipole, worked out once: this node then counts as one far-away point in the winding number.
                var normal = default(V);
                var around = default(V);
                double area = 0;
                for (var i = start; i < start + count; i++)
                {
                    var t = index[i];
                    var n = (b[t] - a[t]).Cross(c[t] - a[t]) * 0.5;
                    var ar = n.Length;
                    normal += n;
                    around += centres[t] * ar;
                    area += ar;
                }
                node.AreaNormal = normal;
                node.AreaCentre = area > 1e-12 ? around * (1 / area) : node.Centre;
                if (count <= 8) return node;

                // Split the longest way at the median of the triangles' centres.
                var along = Math.Abs(max.X - min.X) >= Math.Abs(max.Y - min.Y) && Math.Abs(max.X - min.X) >= Math.Abs(max.Z - min.Z) ? 0
                          : Math.Abs(max.Y - min.Y) >= Math.Abs(max.Z - min.Z) ? 1 : 2;
                Array.Sort(index, start, count, Comparer<int>.Create((i, j) => along switch
                {
                    0 => centres[i].X.CompareTo(centres[j].X),
                    1 => centres[i].Y.CompareTo(centres[j].Y),
                    _ => centres[i].Z.CompareTo(centres[j].Z),
                }));
                var half = count / 2;
                node.Left = Make(a, b, c, centres, index, start, half);
                node.Right = Make(a, b, c, centres, index, start + half, count - half);
                return node;
            }

            /// <summary>Edges that only one triangle uses (the model isn't closed), and the length of the longest
            /// loop they make in model units: the edge round the biggest hole.</summary>
            public static (int Edges, double Loop) Open(Mesh mesh)
            {
                var edges = new Dictionary<(int, int), int>();
                foreach (var (a, b, c) in mesh.Triangles)
                    foreach (var e in new[] { (a, b), (b, c), (c, a) })
                    {
                        var key = e.Item1 < e.Item2 ? e : (e.Item2, e.Item1);
                        edges[key] = edges.GetValueOrDefault(key) + 1;
                    }
                var open = edges.Where(e => e.Value == 1).Select(e => e.Key).ToList();
                if (open.Count == 0) return (0, 0);
                // Open edges that share corners make one loop: the edge round a hole. The longest is the biggest hole.
                var parent = new Dictionary<int, int>();
                int Find(int x)
                {
                    while (parent[x] != x) x = parent[x] = parent[parent[x]];
                    return x;
                }
                foreach (var (a, b) in open)
                {
                    if (!parent.ContainsKey(a)) parent[a] = a;
                    if (!parent.ContainsKey(b)) parent[b] = b;
                    parent[Find(b)] = Find(a);
                }
                var length = new Dictionary<int, double>();
                foreach (var (a, b) in open)
                {
                    var r = Find(a);
                    length[r] = length.GetValueOrDefault(r) + (mesh.Vertices[a] - mesh.Vertices[b]).Length;
                }
                return (open.Count, length.Values.Max());
            }
        }

        /// <summary>The nearest triangle's squared distance (never more than <paramref name="cap"/> squared), and the
        /// closest point on it as barycentric weights.</summary>
        double Closest(V q, double cap, out int tri, out double bu, out double bv, out double bw)
        {
            var best = cap * cap;
            tri = -1; bu = bv = bw = 0;
            long nodes = 0;
            Closest(_root, q, ref best, ref tri, ref bu, ref bv, ref bw, ref nodes);
            Queries++;
            Interlocked.Add(ref Nodes, nodes);
            return best;
        }

        void Closest(Node n, V q, ref double best, ref int tri, ref double bu, ref double bv, ref double bw, ref long nodes)
        {
            nodes++;
            if (Box2(q, n) >= best) return;
            if (n.Left == null)
            {
                for (var k = n.Start; k < n.Start + n.Count; k++)
                {
                    var i = _order[k];
                    var d2 = PointTriangle(q, _a[i], _b[i], _c[i], out var u, out var v, out var w);
                    if (d2 < best) { best = d2; tri = i; bu = u; bv = v; bw = w; }
                }
                return;
            }
            var left = Box2(q, n.Left);
            var right = Box2(q, n.Right!);
            if (left <= right) { Closest(n.Left, q, ref best, ref tri, ref bu, ref bv, ref bw, ref nodes); Closest(n.Right!, q, ref best, ref tri, ref bu, ref bv, ref bw, ref nodes); }
            else { Closest(n.Right!, q, ref best, ref tri, ref bu, ref bv, ref bw, ref nodes); Closest(n.Left, q, ref best, ref tri, ref bu, ref bv, ref bw, ref nodes); }
        }

        static double Box2(V q, Node n)
        {
            var dx = Math.Max(Math.Max(n.Min.X - q.X, 0), q.X - n.Max.X);
            var dy = Math.Max(Math.Max(n.Min.Y - q.Y, 0), q.Y - n.Max.Y);
            var dz = Math.Max(Math.Max(n.Min.Z - q.Z, 0), q.Z - n.Max.Z);
            return dx * dx + dy * dy + dz * dz;
        }

        /// <summary>Ericson's closest point on a triangle: the squared distance, and the point as barycentric weights.</summary>
        static double PointTriangle(V p, V a, V b, V c, out double u, out double v, out double w)
        {
            var ab = b - a;
            var ac = c - a;
            var ap = p - a;
            var d1 = ab.Dot(ap);
            var d2 = ac.Dot(ap);
            if (d1 <= 0 && d2 <= 0) { (u, v, w) = (1, 0, 0); return ap.Dot(ap); }
            var bp = p - b;
            var d3 = ab.Dot(bp);
            var d4 = ac.Dot(bp);
            if (d3 >= 0 && d4 <= d3) { (u, v, w) = (0, 1, 0); return bp.Dot(bp); }
            var vc = d1 * d4 - d3 * d2;
            if (vc <= 0 && d1 >= 0 && d3 <= 0)
            {
                var t = d1 / (d1 - d3);
                (u, v, w) = (1 - t, t, 0);
                var d = ap - ab * t;
                return d.Dot(d);
            }
            var cp = p - c;
            var d5 = ab.Dot(cp);
            var d6 = ac.Dot(cp);
            if (d6 >= 0 && d5 <= d6) { (u, v, w) = (0, 0, 1); return cp.Dot(cp); }
            var vb = d5 * d2 - d1 * d6;
            if (vb <= 0 && d2 >= 0 && d6 <= 0)
            {
                var t = d2 / (d2 - d6);
                (u, v, w) = (1 - t, 0, t);
                var d = ap - ac * t;
                return d.Dot(d);
            }
            var va = d3 * d6 - d5 * d4;
            if (va <= 0 && d4 - d3 >= 0 && d5 - d6 >= 0)
            {
                var t = (d4 - d3) / (d4 - d3 + (d5 - d6));
                (u, v, w) = (0, 1 - t, t);
                var d = bp - (c - b) * t;
                return d.Dot(d);
            }
            var denom = 1 / (va + vb + vc);
            var vv = vb * denom;
            var ww = vc * denom;
            (u, v, w) = (1 - vv - ww, vv, ww);
            var q = ap - ab * vv - ac * ww;
            return q.Dot(q);
        }

        /// <summary>The winding number at q: more than 0.5 means inside. 1 is one turn round q.</summary>
        double Winding(V q)
        {
            var sum = 0.0;
            long nodes = 0;
            Winding(_root, q, ref sum, ref nodes);
            Interlocked.Add(ref WindingNodes, nodes);
            return sum / (4 * Math.PI);
        }

        void Winding(Node n, V q, ref double sum, ref long nodes)
        {
            nodes++;
            var r = n.AreaCentre - q;
            var dist = r.Length;
            // Far away: the whole node counts as one dipole (Barill et al. 2018, the fast winding number).
            if (dist > 2 * n.Radius)
            {
                sum += n.AreaNormal.Dot(r) / Math.Max(dist * dist * dist, 1e-12);
                return;
            }
            if (n.Left == null)
            {
                for (var k = n.Start; k < n.Start + n.Count; k++)
                {
                    var i = _order[k];
                    sum += SolidAngle(_a[i] - q, _b[i] - q, _c[i] - q);
                }
                return;
            }
            Winding(n.Left, q, ref sum, ref nodes);
            Winding(n.Right!, q, ref sum, ref nodes);
        }

        /// <summary>The solid angle a triangle covers, seen from the origin (Van Oosterom and Strackee).</summary>
        static double SolidAngle(V a, V b, V c)
        {
            var la = a.Length;
            var lb = b.Length;
            var lc = c.Length;
            var num = a.Dot(b.Cross(c));
            var den = la * lb * lc + a.Dot(b) * lc + b.Dot(c) * la + c.Dot(a) * lb;
            // Positive for a triangle whose way round points away from the origin, which is the dipole term's sign: seen
            // from inside an outward-facing model, every triangle adds up to one turn.
            return 2 * Math.Atan2(num, den);
        }
    }

    /// <summary>A shape with a wall of <c>wall</c> mm and nothing inside it.</summary>
    sealed class Hollowed : Shape
    {
        readonly Shape _s;
        readonly double _wall;

        public Hollowed(Shape s, double wall)
        {
            (_s, _wall) = (s, wall);
            BoundCenter = s.BoundCenter;
            BoundRadius = s.BoundRadius;
            Steep = s.Steep;
        }

        public override double Distance(V p)
        {
            var d = _s.Distance(p);
            return Math.Max(d, -(d + _wall));
        }
    }

    // ---- reading model files ----------------------------------------------------------------------------------------

    /// <summary>Reads model files: STL (binary and ASCII), 3MF and OBJ. Keeps what it read, so one file is read once.</summary>
    public static class MeshFile
    {
        /// <summary>Extra folders Claude may read models from. Tests point this at a temp folder.</summary>
        public static readonly List<string> Allowed = [];

        /// <summary>At most this many models are held: each is tens of MB, and the app runs for days.</summary>
        const int Keep = 3;
        static readonly Dictionary<(string Path, long Written, long Size), (Mesh Mesh, long Used)> Cache = [];
        static readonly object Gate = new();
        static long _clock;

        /// <summary>How many model files are in memory (at most three).</summary>
        public static int CachedFiles { get { lock (Gate) return Cache.Count; } }

        /// <summary>The full path of a model Claude named, or a clear error if it isn't in a folder Claude may use.</summary>
        public static string Locate(string file)
        {
            if (string.IsNullOrWhiteSpace(file)) throw new InvalidOperationException("\"file\" needs a model file name, like \"fox.stl\".");
            var roots = new List<string> { ClaudeWorkspace.Folder, Path.Combine(ClaudeWorkspace.Folder, "designs") };
            try { if (AppSettings.Load().ProjectsFolder is { Length: > 0 } library) roots.Add(library); }
            catch (Exception) { /* no settings yet: Claude's own folder is enough */ }
            roots.AddRange(Allowed);
            var name = file.Trim().Trim('"');
            string path;
            if (Path.IsPathRooted(name)) path = name;
            else
            {
                // A bare name is looked for in Claude's designs folder first, then in its folder.
                path = roots.Select(r => Path.Combine(r, name)).FirstOrDefault(File.Exists) ?? Path.Combine(ClaudeWorkspace.Folder, "designs", name);
            }
            path = Path.GetFullPath(path);
            var real = RealPath(path);
            if (real == null || !roots.Any(r => RealPath(r) is { } resolved && Inside(resolved, real)))
                throw new InvalidOperationException("Claude can use models in its designs folder or the Library.");
            if (!File.Exists(real)) throw new InvalidOperationException($"There's no model file at {path}.");
            return real;
        }

        /// <summary>
        /// The path with the file and every folder in it followed through links (a junction or symbolic link) to its
        /// real place; null when a link can't be resolved. A shortcut inside an allowed folder can't point out of it.
        /// </summary>
        static string? RealPath(string path)
        {
            var full = Path.GetFullPath(path);
            for (var pass = 0; pass < 16; pass++)
            {
                var root = Path.GetPathRoot(full) ?? "";
                var parts = full[root.Length..].Split([Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar], StringSplitOptions.RemoveEmptyEntries);
                var at = root;
                var moved = false;
                for (var i = 0; i < parts.Length; i++)
                {
                    at = Path.Combine(at, parts[i]);
                    try
                    {
                        FileSystemInfo info = Directory.Exists(at) ? new DirectoryInfo(at) : new FileInfo(at);
                        if (!info.Exists) continue;
                        var target = info.ResolveLinkTarget(true);
                        if (target == null) continue;
                        var next = Path.IsPathRooted(target.FullName)
                            ? Path.GetFullPath(target.FullName)
                            : Path.GetFullPath(Path.Combine(Path.GetDirectoryName(at) ?? "", target.FullName));
                        if (string.Equals(next.TrimEnd(Path.DirectorySeparatorChar), at.TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)) continue;
                        var rest = i + 1 < parts.Length ? Path.Combine(parts[(i + 1)..]) : "";
                        full = Path.GetFullPath(Path.Combine(next, rest));
                        moved = true;
                        break;
                    }
                    catch (Exception) { return null; }
                }
                if (!moved) return full;
            }
            return null;
        }

        static bool Inside(string root, string path)
        {
            try
            {
                var r = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
                return path.StartsWith(r, StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception) { return false; }
        }

        /// <summary>The mesh in a model file (STL binary or ASCII, 3MF or OBJ), its corners joined.</summary>
        public static Mesh Read(string path)
        {
            var info = new FileInfo(path);
            if (!info.Exists) throw new InvalidOperationException($"There's no model file at {path}.");
            var key = (info.FullName.ToLowerInvariant(), info.LastWriteTimeUtc.Ticks, info.Length);
            lock (Gate)
            {
                if (Cache.TryGetValue(key, out var hit))
                {
                    Cache[key] = (hit.Mesh, ++_clock);
                    return hit.Mesh;
                }
            }
            var mesh = ReadNow(info);
            if (mesh.Triangles.Count == 0) throw new InvalidOperationException($"The model {info.Name} has no triangles.");
            if (mesh.Triangles.Count > 2_000_000)
                throw new InvalidOperationException($"The model {info.Name} has {mesh.Triangles.Count:N0} triangles; simplify the model first (about 2 million at most).");
            lock (Gate)
            {
                Cache[key] = (mesh, ++_clock);
                // Keep the last three, so a model used twice (or mirrored) is read once, but nothing else stays.
                while (Cache.Count > Keep) Cache.Remove(Cache.MinBy(e => e.Value.Used).Key);
            }
            return mesh;
        }

        static Mesh ReadNow(FileInfo info) => info.Extension.ToLowerInvariant() switch
        {
            ".stl" => ReadStlFile(info.FullName),
            ".3mf" => Read3mf(info.FullName),
            ".obj" => ReadObj(info.FullName),
            _ => throw new InvalidOperationException($"{info.Name} isn't a model ForgeControl can read: use an STL, 3MF or OBJ file."),
        };

        static Mesh ReadStlFile(string path)
        {
            // Binary files can start with "solid" too, so the size decides: 84 + 50 × the triangle count.
            var length = new FileInfo(path).Length;
            var binary = false;
            if (length >= 84)
                using (var r = new BinaryReader(File.OpenRead(path)))
                {
                    r.ReadBytes(80);
                    var count = r.ReadUInt32();
                    // The size must match the count (some exporters pad a little). A tiny ASCII file can read as a
                    // small count at byte 80, so "at least" is not enough: it would be taken for binary.
                    var expected = 84 + 50L * count;
                    binary = length >= expected && length <= expected + 512;
                }
            if (!binary)
            {
                var text = File.ReadAllText(path);
                if (!text.TrimStart().StartsWith("solid", StringComparison.OrdinalIgnoreCase) || !text.Contains("vertex", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"{Path.GetFileName(path)} isn't an STL file.");
                return ReadAsciiStl(text);
            }
            return ReadStl(path);
        }

        static Mesh ReadAsciiStl(string text)
        {
            var mesh = new Mesh();
            var index = new Dictionary<(double, double, double), int>();
            var corners = new List<int>(3);
            foreach (var line in text.Split('\n'))
            {
                var parts = line.Trim().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length != 4 || !parts[0].Equals("vertex", StringComparison.OrdinalIgnoreCase)) continue;
                var v = new V(Num(parts[1]), Num(parts[2]), Num(parts[3]));
                var key = (Math.Round(v.X, 6), Math.Round(v.Y, 6), Math.Round(v.Z, 6));
                if (!index.TryGetValue(key, out var i))
                {
                    i = index[key] = mesh.Vertices.Count;
                    mesh.Vertices.Add(v);
                }
                corners.Add(i);
                if (corners.Count == 3)
                {
                    if (corners[0] != corners[1] && corners[1] != corners[2] && corners[0] != corners[2])
                        mesh.Triangles.Add((corners[0], corners[1], corners[2]));
                    corners.Clear();
                }
            }
            return mesh;
        }

        static double Num(string s) =>
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d
            : throw new InvalidOperationException($"\"{s}\" isn't a number in the model file.");

        // ---- 3MF ----

        /// <summary>The model's 3MF: every object, with the build's and the components' transforms applied.</summary>
        static Mesh Read3mf(string path)
        {
            using var zip = ZipFile.OpenRead(path);
            var docs = new Dictionary<string, XDocument>(StringComparer.OrdinalIgnoreCase);
            var mesh = new Mesh();
            var index = new Dictionary<(double, double, double), int>();
            // 3MF counts in the root model's unit; everything is joined in mm.
            var unit = 1.0;

            string EntryName(string part)
            {
                var name = part.TrimStart('/');
                var entry = zip.Entries.FirstOrDefault(e => string.Equals(e.FullName.Replace('\\', '/'), name, StringComparison.OrdinalIgnoreCase));
                return entry?.FullName ?? throw new InvalidOperationException($"{Path.GetFileName(path)} points to {name}, which isn't in it.");
            }

            XDocument Model(string part)
            {
                var name = EntryName(part);
                if (!docs.TryGetValue(name, out var doc))
                {
                    using var s = zip.GetEntry(name)!.Open();
                    doc = XDocument.Load(s);
                    docs[name] = doc;
                }
                return doc;
            }

            static XElement? Child(XElement e, string name) => e.Elements().FirstOrDefault(c => c.Name.LocalName == name);

            void Add(string part, string id, double[] m, int depth)
            {
                if (depth > 32) throw new InvalidOperationException($"{Path.GetFileName(path)}: the objects point to each other too deeply.");
                var doc = Model(part);
                var obj = doc.Descendants().FirstOrDefault(e => e.Name.LocalName == "object" && (string?)e.Attribute("id") == id)
                    ?? throw new InvalidOperationException($"{Path.GetFileName(path)}: object {id} is missing.");
                if (Child(obj, "mesh") is { } meshEl)
                {
                    var points = new List<V>();
                    if (Child(meshEl, "vertices") is { } vs)
                        foreach (var v in vs.Elements().Where(e => e.Name.LocalName == "vertex"))
                            points.Add(new V(Num((string?)v.Attribute("x") ?? "0"), Num((string?)v.Attribute("y") ?? "0"), Num((string?)v.Attribute("z") ?? "0")));
                    int Point(int i)
                    {
                        var p = Apply(m, points[i]) * unit;
                        var key = (Math.Round(p.X, 6), Math.Round(p.Y, 6), Math.Round(p.Z, 6));
                        if (!index.TryGetValue(key, out var at))
                        {
                            at = index[key] = mesh.Vertices.Count;
                            mesh.Vertices.Add(p);
                        }
                        return at;
                    }
                    if (Child(meshEl, "triangles") is { } ts)
                        foreach (var t in ts.Elements().Where(e => e.Name.LocalName == "triangle"))
                        {
                            int a = Point(int.Parse((string?)t.Attribute("v1") ?? "0", CultureInfo.InvariantCulture));
                            int b = Point(int.Parse((string?)t.Attribute("v2") ?? "0", CultureInfo.InvariantCulture));
                            int c = Point(int.Parse((string?)t.Attribute("v3") ?? "0", CultureInfo.InvariantCulture));
                            if (a != b && b != c && a != c) mesh.Triangles.Add((a, b, c));
                        }
                }
                if (Child(obj, "components") is { } comps)
                    foreach (var comp in comps.Elements().Where(e => e.Name.LocalName == "component"))
                    {
                        var cid = (string?)comp.Attribute("objectid") ?? throw new InvalidOperationException($"{Path.GetFileName(path)}: a component has no objectid.");
                        var t = (string?)comp.Attribute("transform");
                        var cm = t == null ? Identity : Transform(t, Path.GetFileName(path));
                        var cpath = comp.Attributes().FirstOrDefault(a => a.Name.LocalName == "path")?.Value;
                        Add(cpath ?? part, cid, Multiply(cm, m), depth + 1);
                    }
            }

            var root = Model("3D/3dmodel.model");
            unit = Unit(root.Root?.Attribute("unit")?.Value);
            var build = root.Descendants().FirstOrDefault(e => e.Name.LocalName == "build")
                ?? throw new InvalidOperationException($"{Path.GetFileName(path)} has no build items, so there's nothing to print.");
            foreach (var item in build.Elements().Where(e => e.Name.LocalName == "item"))
            {
                var id = (string?)item.Attribute("objectid") ?? throw new InvalidOperationException($"{Path.GetFileName(path)}: a build item has no objectid.");
                var t = (string?)item.Attribute("transform");
                Add("3D/3dmodel.model", id, t == null ? Identity : Transform(t, Path.GetFileName(path)), 0);
            }
            return mesh;
        }

        /// <summary>Millimetres in one of the unit a 3MF model may name.</summary>
        static double Unit(string? unit) => unit?.Trim().ToLowerInvariant() switch
        {
            "micron" => 0.001,
            "centimeter" => 10,
            "inch" => 25.4,
            "foot" => 304.8,
            "meter" => 1000,
            _ => 1,   // millimetre, or nothing said
        };

        static readonly double[] Identity = [1, 0, 0, 0, 1, 0, 0, 0, 1, 0, 0, 0];

        /// <summary>A 3MF transform (12 numbers, row by row) as a matrix: a row-vector point times this.</summary>
        static double[] Transform(string text, string file)
        {
            var parts = text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 12) throw new InvalidOperationException($"{file}: a transform needs 12 numbers.");
            return parts.Select(Num).ToArray();
        }

        static V Apply(double[] m, V p) => new(
            p.X * m[0] + p.Y * m[3] + p.Z * m[6] + m[9],
            p.X * m[1] + p.Y * m[4] + p.Z * m[7] + m[10],
            p.X * m[2] + p.Y * m[5] + p.Z * m[8] + m[11]);

        /// <summary>First a, then b.</summary>
        static double[] Multiply(double[] a, double[] b)
        {
            var r = new double[12];
            for (var row = 0; row < 4; row++)
            for (var col = 0; col < 3; col++)
            {
                double sum = 0;
                for (var k = 0; k < 3; k++) sum += a[row * 3 + k] * b[k * 3 + col];
                if (row == 3) sum += b[9 + col];
                r[row * 3 + col] = sum;
            }
            return r;
        }

        // ---- OBJ ----

        static Mesh ReadObj(string path)
        {
            var mesh = new Mesh();
            var points = new List<V>();
            var index = new Dictionary<(double, double, double), int>();
            foreach (var raw in File.ReadLines(path))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#') continue;
                var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                if (parts[0] == "v" && parts.Length >= 4) { points.Add(new V(Num(parts[1]), Num(parts[2]), Num(parts[3]))); continue; }
                if (parts[0] != "f" || parts.Length < 4) continue;
                var corners = new List<int>();
                for (var i = 1; i < parts.Length; i++)
                {
                    var first = parts[i].Split('/')[0];
                    var at = int.Parse(first, CultureInfo.InvariantCulture);
                    corners.Add(at < 0 ? points.Count + at : at - 1);
                }
                // A polygon: a fan of triangles from its first corner.
                for (var i = 1; i + 1 < corners.Count; i++)
                {
                    var tri = new[] { corners[0], corners[i], corners[i + 1] };
                    if (tri.Any(c => c < 0 || c >= points.Count)) throw new InvalidOperationException($"{Path.GetFileName(path)} uses a corner that isn't there.");
                    var ids = tri.Select(c =>
                    {
                        var p = points[c];
                        var key = (Math.Round(p.X, 6), Math.Round(p.Y, 6), Math.Round(p.Z, 6));
                        if (!index.TryGetValue(key, out var id2))
                        {
                            id2 = index[key] = mesh.Vertices.Count;
                            mesh.Vertices.Add(p);
                        }
                        return id2;
                    }).ToArray();
                    if (ids[0] != ids[1] && ids[1] != ids[2] && ids[0] != ids[2]) mesh.Triangles.Add((ids[0], ids[1], ids[2]));
                }
            }
            return mesh;
        }
    }
}
