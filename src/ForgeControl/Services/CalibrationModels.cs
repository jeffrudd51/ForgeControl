using System.IO;
using System.Text;

namespace ForgeControl.Services;

/// <summary>
/// The test models the filament calibration prints, made of boxes (so no model files ship with the app). Each is
/// written as a binary STL for the slicer's command line. Sizes in mm; the bed is X (left → right), Y (front → back), Z up.
/// </summary>
public sealed class Mesh
{
    readonly List<(float X, float Y, float Z)[]> _tris = new();

    public int Triangles => _tris.Count;

    /// <summary>The triangles, for drawing a preview.</summary>
    public IReadOnlyList<(float X, float Y, float Z)[]> Faces => _tris;

    /// <summary>Reads back a binary STL written by <see cref="WriteStl"/> (for drawing its picture).</summary>
    public static Mesh ReadStl(string file)
    {
        using var r = new BinaryReader(File.OpenRead(file));
        r.ReadBytes(80);
        var count = r.ReadUInt32();
        var m = new Mesh();
        for (var i = 0; i < count; i++)
        {
            r.ReadBytes(12);   // the normal
            var t = new (float X, float Y, float Z)[3];
            for (var k = 0; k < 3; k++) t[k] = (r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            r.ReadUInt16();
            m._tris.Add(t);
        }
        return m;
    }

    /// <summary>A solid box. Boxes that overlap are joined into one shape by the slicer.</summary>
    public Mesh Box(double x0, double y0, double z0, double x1, double y1, double z1)
    {
        var p = new (float, float, float)[8];
        for (var i = 0; i < 8; i++)
            p[i] = ((float)((i & 1) == 0 ? x0 : x1), (float)((i & 2) == 0 ? y0 : y1), (float)((i & 4) == 0 ? z0 : z1));
        // Two triangles per face, wound counter-clockwise seen from outside.
        int[][] faces =
        {
            new[] { 0, 2, 3, 1 }, new[] { 4, 5, 7, 6 },   // bottom, top
            new[] { 0, 1, 5, 4 }, new[] { 2, 6, 7, 3 },   // front, back
            new[] { 0, 4, 6, 2 }, new[] { 1, 3, 7, 5 },   // left, right
        };
        foreach (var f in faces)
        {
            _tris.Add(new[] { p[f[0]], p[f[1]], p[f[2]] });
            _tris.Add(new[] { p[f[0]], p[f[2]], p[f[3]] });
        }
        return this;
    }

    // Seven-segment digits: which of a b c d e f g each digit lights (a top, b top right, c bottom right, d bottom,
    // e bottom left, f top left, g middle).
    static readonly string[] Segments = { "abcdef", "bc", "abdeg", "abcdg", "bcfg", "acdfg", "acdefg", "abc", "abcdefg", "abcdfg" };

    /// <summary>A raised number, read from the front: digits <paramref name="h"/> tall from (x, y), standing from z0 to z1.</summary>
    public Mesh Number(string text, double x, double y, double z0, double z1, double h = 6, double bar = 1.0)
    {
        var w = h * 0.55;
        foreach (var ch in text)
        {
            if (ch == '-') Box(x, y + h / 2 - bar / 2, z0, x + w, y + h / 2 + bar / 2, z1);
            else if (ch == '.') Box(x, y, z0, x + bar, y + bar, z1);
            else if (char.IsDigit(ch))
                foreach (var s in Segments[ch - '0'])
                {
                    var (sx0, sy0, sx1, sy1) = s switch
                    {
                        'a' => (0.0, h - bar, w, h),
                        'b' => (w - bar, h / 2, w, h),
                        'c' => (w - bar, 0.0, w, h / 2),
                        'd' => (0.0, 0.0, w, bar),
                        'e' => (0.0, 0.0, bar, h / 2),
                        'f' => (0.0, h / 2, bar, h),
                        _ => (0.0, h / 2 - bar / 2, w, h / 2 + bar / 2),
                    };
                    Box(x + sx0, y + sy0, z0, x + sx1, y + sy1, z1);
                }
            x += ch == '.' ? bar * 2 : w + bar * 1.2;
        }
        return this;
    }

    /// <summary>
    /// A raised number on a front face (y = 0, the side facing you), reading left to right with its bottom at
    /// <paramref name="z"/>, standing <paramref name="proud"/> mm out of the face.
    /// </summary>
    public Mesh FrontNumber(string text, double x, double z, double h = 5, double bar = 0.9, double proud = 0.8)
    {
        var w = h * 0.55;
        foreach (var ch in text)
        {
            if (ch == '.') { Box(x, -proud, z, x + bar, 0.3, z + bar); x += bar * 2; continue; }
            if (char.IsDigit(ch))
                foreach (var s in Segments[ch - '0'])
                {
                    var (sx0, sz0, sx1, sz1) = s switch
                    {
                        'a' => (0.0, h - bar, w, h),
                        'b' => (w - bar, h / 2, w, h),
                        'c' => (w - bar, 0.0, w, h / 2),
                        'd' => (0.0, 0.0, w, bar),
                        'e' => (0.0, 0.0, bar, h / 2),
                        'f' => (0.0, h / 2, bar, h),
                        _ => (0.0, h / 2 - bar / 2, w, h / 2 + bar / 2),
                    };
                    Box(x + sx0, -proud, z + sz0, x + sx1, 0.3, z + sz1);   // 0.3 mm into the face, so it's one piece
                }
            x += w + bar * 1.2;
        }
        return this;
    }

    /// <summary>How wide <see cref="Number"/> draws this text.</summary>
    public static double NumberWidth(string text, double h = 6, double bar = 1.0) =>
        text.Sum(ch => ch == '.' ? bar * 2 : h * 0.55 + bar * 1.2) - bar * 1.2;

    /// <summary>Adds another mesh's triangles to this one (one model; overlapping shapes are joined by the slicer).</summary>
    public Mesh Merge(Mesh other)
    {
        _tris.AddRange(other._tris);
        return this;
    }

    public Mesh Triangle((double X, double Y, double Z) a, (double X, double Y, double Z) b, (double X, double Y, double Z) c)
    {
        _tris.Add(new[] { ((float)a.X, (float)a.Y, (float)a.Z), ((float)b.X, (float)b.Y, (float)b.Z), ((float)c.X, (float)c.Y, (float)c.Z) });
        return this;
    }

    /// <summary>A straight-sided solid from a convex outline (counter-clockwise, seen from above), z0 to z1.</summary>
    public Mesh Prism(IReadOnlyList<(double X, double Y)> outline, double z0, double z1)
    {
        var n = outline.Count;
        for (var i = 1; i < n - 1; i++)
        {
            Triangle((outline[0].X, outline[0].Y, z1), (outline[i].X, outline[i].Y, z1), (outline[i + 1].X, outline[i + 1].Y, z1));
            Triangle((outline[0].X, outline[0].Y, z0), (outline[i + 1].X, outline[i + 1].Y, z0), (outline[i].X, outline[i].Y, z0));
        }
        for (var i = 0; i < n; i++)
        {
            var (a, b) = (outline[i], outline[(i + 1) % n]);
            Triangle((a.X, a.Y, z0), (b.X, b.Y, z0), (b.X, b.Y, z1));
            Triangle((a.X, a.Y, z0), (b.X, b.Y, z1), (a.X, a.Y, z1));
        }
        return this;
    }

    /// <summary>
    /// A square block (front-left corner <paramref name="x0"/>, <paramref name="y0"/>; it ends at <paramref name="x1"/> along X
    /// and is as deep as it is wide) with a round hole of <paramref name="r"/> straight down through its middle.
    /// </summary>
    public Mesh SquareWithHole(double x0, double y0, double x1, double r, double z0, double z1, int segments = 96)
    {
        double half = (x1 - x0) / 2, cx = x0 + half, cy = y0 + half;
        // The same angles on the hole and on the square round it, so the two join in strips. Multiples of 45° hit the corners.
        (double X, double Y) In(int i) { var a = 2 * Math.PI * i / segments; return (cx + r * Math.Cos(a), cy + r * Math.Sin(a)); }
        (double X, double Y) Out(int i)
        {
            var a = 2 * Math.PI * i / segments;
            var (c, s) = (Math.Cos(a), Math.Sin(a));
            var k = half / Math.Max(Math.Abs(c), Math.Abs(s));
            return (cx + k * c, cy + k * s);
        }
        for (var i = 0; i < segments; i++)
        {
            var (a, b, c, d) = (In(i), In((i + 1) % segments), Out(i), Out((i + 1) % segments));
            Triangle((a.X, a.Y, z1), (c.X, c.Y, z1), (d.X, d.Y, z1)); Triangle((a.X, a.Y, z1), (d.X, d.Y, z1), (b.X, b.Y, z1));
            Triangle((a.X, a.Y, z0), (d.X, d.Y, z0), (c.X, c.Y, z0)); Triangle((a.X, a.Y, z0), (b.X, b.Y, z0), (d.X, d.Y, z0));
            Triangle((c.X, c.Y, z0), (d.X, d.Y, z0), (d.X, d.Y, z1)); Triangle((c.X, c.Y, z0), (d.X, d.Y, z1), (c.X, c.Y, z1));
            Triangle((a.X, a.Y, z0), (b.X, b.Y, z1), (b.X, b.Y, z0)); Triangle((a.X, a.Y, z0), (a.X, a.Y, z1), (b.X, b.Y, z1));
        }
        return this;
    }

    /// <summary>A rectangle with rounded corners (counter-clockwise), for <see cref="Prism"/>.</summary>
    public static List<(double X, double Y)> RoundedRect(double x0, double y0, double x1, double y1, double r, int perCorner = 8)
    {
        r = Math.Max(0, Math.Min(r, Math.Min(x1 - x0, y1 - y0) / 2));
        var pts = new List<(double, double)>();
        void Corner(double cx, double cy, double from)
        {
            for (var i = 0; i <= perCorner; i++)
            {
                var a = (from + 90.0 * i / perCorner) * Math.PI / 180;
                pts.Add((cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
            }
        }
        if (r <= 0) return new() { (x0, y0), (x1, y0), (x1, y1), (x0, y1) };
        Corner(x1 - r, y0 + r, -90);
        Corner(x1 - r, y1 - r, 0);
        Corner(x0 + r, y1 - r, 90);
        Corner(x0 + r, y0 + r, 180);
        return pts;
    }

    /// <summary>
    /// A tube lying along X from <paramref name="x0"/> to <paramref name="x1"/>, around (<paramref name="yc"/>,
    /// <paramref name="zc"/>): outer radius <paramref name="rOuter"/>, a hole of <paramref name="rInner"/> through it.
    /// </summary>
    public Mesh Tube(double x0, double x1, double yc, double zc, double rOuter, double rInner, int segments = 32)
    {
        (double, double, double) P(double x, double r, int i)
        {
            var a = 2 * Math.PI * i / segments;
            return (x, yc + r * Math.Cos(a), zc + r * Math.Sin(a));
        }
        for (var i = 0; i < segments; i++)
        {
            // Outside, facing out; the hole's wall, facing the axis; the two ends, facing along X.
            Triangle(P(x0, rOuter, i), P(x0, rOuter, i + 1), P(x1, rOuter, i + 1));
            Triangle(P(x0, rOuter, i), P(x1, rOuter, i + 1), P(x1, rOuter, i));
            Triangle(P(x0, rInner, i), P(x1, rInner, i + 1), P(x0, rInner, i + 1));
            Triangle(P(x0, rInner, i), P(x1, rInner, i), P(x1, rInner, i + 1));
            Triangle(P(x1, rOuter, i), P(x1, rOuter, i + 1), P(x1, rInner, i + 1));
            Triangle(P(x1, rOuter, i), P(x1, rInner, i + 1), P(x1, rInner, i));
            Triangle(P(x0, rOuter, i), P(x0, rInner, i + 1), P(x0, rOuter, i + 1));
            Triangle(P(x0, rOuter, i), P(x0, rInner, i), P(x0, rInner, i + 1));
        }
        return this;
    }

    /// <summary>
    /// A wedge sticking out to the left of a wall at x = <paramref name="x"/>: nothing at <paramref name="z0"/>, growing
    /// to <paramref name="reach"/> mm out at <paramref name="z1"/> (an overhang; 45° when reach equals the height).
    /// </summary>
    public Mesh LeftWedge(double x, double y0, double y1, double z0, double z1, double reach)
    {
        var x1 = x + 0.3;   // 0.3 mm into the wall, so it's one piece
        (double, double, double) A(double y) => (x1, y, z0);
        (double, double, double) B(double y) => (x - reach, y, z1);
        (double, double, double) C(double y) => (x1, y, z1);
        // The two triangular ends (front y0, back y1), the sloping underside, the top, and the face inside the wall.
        Triangle(A(y0), C(y0), B(y0));
        Triangle(A(y1), B(y1), C(y1));
        Triangle(A(y0), B(y0), B(y1)); Triangle(A(y0), B(y1), A(y1));
        Triangle(B(y0), C(y0), C(y1)); Triangle(B(y0), C(y1), B(y1));
        Triangle(C(y0), A(y0), A(y1)); Triangle(C(y0), A(y1), C(y1));
        return this;
    }

    /// <summary>A pointed cone standing on (<paramref name="cx"/>, <paramref name="cy"/>) from z0, tip at z1.</summary>
    public Mesh Cone(double cx, double cy, double z0, double z1, double r, int segments = 24)
    {
        for (var i = 0; i < segments; i++)
        {
            double a0 = 2 * Math.PI * i / segments, a1 = 2 * Math.PI * (i + 1) / segments;
            var p0 = (cx + r * Math.Cos(a0), cy + r * Math.Sin(a0), z0);
            var p1 = (cx + r * Math.Cos(a1), cy + r * Math.Sin(a1), z0);
            Triangle(p0, p1, (cx, cy, z1));
            Triangle(p1, p0, (cx, cy, z0));
        }
        return this;
    }

    /// <summary>A copy turned over (180° about the X axis) and lifted so what was at <paramref name="top"/> is at 0.</summary>
    public Mesh Rotated180X(double top)
    {
        var m = new Mesh();
        foreach (var t in _tris)
            m._tris.Add(t.Select(v => (v.X, -v.Y, (float)(top - v.Z))).ToArray());
        return m;
    }

    public void WriteStl(string file)
    {
        using var w = new BinaryWriter(File.Create(file));
        w.Write(new byte[80]);
        w.Write((uint)_tris.Count);
        foreach (var t in _tris)
        {
            var (ax, ay, az) = (t[1].X - t[0].X, t[1].Y - t[0].Y, t[1].Z - t[0].Z);
            var (bx, by, bz) = (t[2].X - t[0].X, t[2].Y - t[0].Y, t[2].Z - t[0].Z);
            var (nx, ny, nz) = (ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx);
            var len = MathF.Sqrt(nx * nx + ny * ny + nz * nz);
            if (len > 0) (nx, ny, nz) = (nx / len, ny / len, nz / len);
            w.Write(nx); w.Write(ny); w.Write(nz);
            foreach (var v in t) { w.Write(v.X); w.Write(v.Y); w.Write(v.Z); }
            w.Write((ushort)0);
        }
    }
}
