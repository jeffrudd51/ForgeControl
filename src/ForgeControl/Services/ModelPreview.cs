using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace ForgeControl.Services;

/// <summary>
/// A picture of a generated model, seen from the front right and above, each part in its filament's color: for the
/// generator window and the printer's screen (the slicer's command line can't redraw its own picture after parts are joined).
/// The same scene, camera and lights also drive the generator window's live view, which turns and zooms with the mouse.
/// </summary>
public static class ModelPreview
{
    /// <summary>The picture's view: from the front right, about 30° above.</summary>
    static readonly Vector3D DefaultLook = Norm(new(-0.55, 0.75, -0.55));
    static readonly double Az0 = Math.Atan2(DefaultLook.Y, DefaultLook.X) * 180 / Math.PI, El0 = Math.Asin(DefaultLook.Z) * 180 / Math.PI;

    /// <summary>The lights in the picture's view, kept as amounts along the camera's look, right and up, so they turn with it.</summary>
    static readonly (Color Color, double Look, double Right, double Up)[] Lamps = LampsFor(DefaultLook);

    static Vector3D Norm(Vector3D v) { v.Normalize(); return v; }

    static (Vector3D Right, Vector3D Up) Frame(Vector3D look)
    {
        var right = Norm(Vector3D.CrossProduct(look, new Vector3D(0, 0, 1)));
        return (right, Vector3D.CrossProduct(right, look));
    }

    static (Color, double, double, double)[] LampsFor(Vector3D look)
    {
        var (right, up) = Frame(look);
        // A key light from above left, a soft fill from the right, and a rim from behind that picks out the edges.
        return new[]
            {
                (Color.FromRgb(190, 190, 190), new Vector3D(-0.6, 0.9, -1)),
                (Color.FromRgb(70, 70, 75), new Vector3D(0.8, -0.3, -0.4)),
                (Color.FromRgb(60, 60, 60), new Vector3D(0.3, -1, 0.2)),
            }
            .Select(l => (l.Item1, Vector3D.DotProduct(l.Item2, look), Vector3D.DotProduct(l.Item2, right), Vector3D.DotProduct(l.Item2, up))).ToArray();
    }

    /// <summary>The way the camera looks, turned <paramref name="yaw"/>° round the upright and tilted <paramref name="pitch"/>° from the picture's view.</summary>
    public static Vector3D Look(double yaw, double pitch)
    {
        double az = (Az0 + yaw) * Math.PI / 180, el = Math.Clamp(El0 + pitch, -88, 88) * Math.PI / 180;
        return new Vector3D(Math.Cos(el) * Math.Cos(az), Math.Cos(el) * Math.Sin(az), Math.Sin(el));
    }

    /// <summary>The parts as one frozen group, with their middle and their largest size.</summary>
    public static Model3DGroup Models(IReadOnlyList<(Mesh Mesh, Color Color, double OffsetX)> parts, out Point3D center, out double extent)
    {
        var group = new Model3DGroup();
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        var shaded = new List<Vector3D>[parts.Count];
        Parallel.For(0, parts.Count, k => shaded[k] = SmoothNormals(parts[k].Mesh));
        for (var k = 0; k < parts.Count; k++)
        {
            var (mesh, color, dx) = parts[k];
            var normals = shaded[k];
            var g = new MeshGeometry3D { Positions = new(normals.Count), Normals = new(normals.Count) };
            var i = 0;
            foreach (var t in mesh.Faces)
                foreach (var v in t)
                {
                    var x = v.X + dx;
                    g.Positions.Add(new Point3D(x, v.Y, v.Z));
                    g.Normals.Add(normals[i++]);
                    (minX, maxX) = (Math.Min(minX, x), Math.Max(maxX, x));
                    (minY, maxY) = (Math.Min(minY, v.Y), Math.Max(maxY, v.Y));
                    (minZ, maxZ) = (Math.Min(minZ, v.Z), Math.Max(maxZ, v.Z));
                }
            var finish = new MaterialGroup();
            finish.Children.Add(new DiffuseMaterial(new SolidColorBrush(color)));
            finish.Children.Add(new SpecularMaterial(new SolidColorBrush(Color.FromArgb(255, 70, 70, 70)), 30));
            group.Children.Add(new GeometryModel3D(g, finish));
        }
        if (minX > maxX) { center = new Point3D(); extent = 0; }
        else
        {
            center = new Point3D((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2);
            extent = Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ));
        }
        group.Freeze();
        return group;
    }

    /// <summary>Folds sharper than this stay sharp in the picture; gentler ones are shaded smooth.</summary>
    const double Crease = 40;

    /// <summary>
    /// A normal for each corner of each triangle (in <see cref="Mesh.Faces"/> order): the area-weighted mean of the
    /// triangles meeting at that point that face within <see cref="Crease"/>° of this one. So a curve made of flat
    /// triangles looks round, and a real edge stays crisp.
    /// </summary>
    public static List<Vector3D> SmoothNormals(Mesh mesh)
    {
        static (long, long, long) Key((double X, double Y, double Z) p) =>
            ((long)Math.Round(p.X * 1000), (long)Math.Round(p.Y * 1000), (long)Math.Round(p.Z * 1000));
        var faces = mesh.Faces;
        // Corners at one place, as a chain: the last one there, and from each the one before.
        var (area, unit) = (new Vector3D[faces.Count], new Vector3D[faces.Count]);
        var (place, before) = (new int[faces.Count * 3], new int[faces.Count * 3]);
        var ids = new Dictionary<(long, long, long), int>(faces.Count);
        var last = new List<int>(faces.Count);
        for (var f = 0; f < faces.Count; f++)
        {
            var (a, b, c) = (faces[f][0], faces[f][1], faces[f][2]);
            var v = area[f] = Vector3D.CrossProduct(new Vector3D(b.X - a.X, b.Y - a.Y, b.Z - a.Z), new Vector3D(c.X - a.X, c.Y - a.Y, c.Z - a.Z));
            unit[f] = v.Length > 1e-12 ? v / v.Length : new Vector3D();
            for (var i = 0; i < 3; i++)
            {
                var corner = f * 3 + i;
                if (ids.TryAdd(Key(faces[f][i]), last.Count)) last.Add(-1);
                var id = ids[Key(faces[f][i])];
                (place[corner], before[corner], last[id]) = (id, last[id], corner);
            }
        }
        var cos = Math.Cos(Crease * Math.PI / 180);
        var all = new Vector3D[faces.Count * 3];
        Parallel.For(0, faces.Count, f =>
        {
            for (var i = 0; i < 3; i++)
            {
                var n = new Vector3D();
                for (var o = last[place[f * 3 + i]]; o >= 0; o = before[o])
                    if (Vector3D.DotProduct(unit[f], unit[o / 3]) >= cos) n += area[o / 3];
                all[f * 3 + i] = n.Length > 1e-12 ? n / n.Length : unit[f];
            }
        });
        var normals = new List<Vector3D>(all);
        return normals;
    }

    /// <summary>The camera for a view; <paramref name="zoom"/> 1 fits the whole model.</summary>
    public static OrthographicCamera Camera(Point3D center, double extent, Vector3D look, double zoom = 1) =>
        new(center - look * extent * 3, look, new Vector3D(0, 0, 1), extent * 1.2 / zoom);

    /// <summary>The lights for a view: the same light on the model whichever way it is turned.</summary>
    public static Model3DGroup Lights(Vector3D look)
    {
        var (right, up) = Frame(look);
        var group = new Model3DGroup();
        group.Children.Add(new AmbientLight(Color.FromRgb(80, 80, 80)));
        foreach (var (color, l, r, u) in Lamps) group.Children.Add(new DirectionalLight(color, look * l + right * r + up * u));
        group.Freeze();
        return group;
    }

    /// <summary>PNG bytes, <paramref name="size"/> pixels square, transparent background.</summary>
    public static byte[] Render(IReadOnlyList<(Mesh Mesh, Color Color, double OffsetX)> parts, int size = 512, double yaw = 0, double pitch = 0) =>
        TextMesh.OnSta(() =>
        {
            var models = Models(parts, out var center, out var extent);
            if (extent <= 0) return Array.Empty<byte>();
            var look = Look(yaw, pitch);
            // A blocky model is wider seen from a corner than its longest side: make room for all of it.
            var (right, up) = Frame(look);
            var reach = parts.SelectMany(p => p.Mesh.Faces.SelectMany(t => t).Select(v => new Point3D(v.X + p.OffsetX, v.Y, v.Z) - center))
                             .Max(d => Math.Max(Math.Abs(Vector3D.DotProduct(d, right)), Math.Abs(Vector3D.DotProduct(d, up))));
            var zoom = Math.Min(1, extent * 1.2 / (reach * 2 * 1.04));
            // Drawn at twice the size and scaled down, so the edges are smooth (an off-screen 3D render has no anti-aliasing).
            var big = size * 2;
            var viewport = new System.Windows.Controls.Viewport3D { Camera = Camera(center, extent, look, zoom), Width = big, Height = big };
            viewport.Children.Add(new ModelVisual3D { Content = Lights(look) });
            viewport.Children.Add(new ModelVisual3D { Content = models });
            viewport.Measure(new Size(big, big));
            viewport.Arrange(new Rect(0, 0, big, big));
            viewport.UpdateLayout();
            var bmp = new RenderTargetBitmap(big, big, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(viewport);
            var small = new TransformedBitmap(bmp, new ScaleTransform(0.5, 0.5));
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(small));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        });
}
