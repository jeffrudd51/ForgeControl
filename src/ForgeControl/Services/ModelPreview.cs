using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;

namespace ForgeControl.Services;

/// <summary>
/// A picture of a generated model, seen from the front right and above, each part in its filament's color: for the
/// generator window and the printer's screen (the slicer's command line can't redraw its own picture after parts are joined).
/// </summary>
public static class ModelPreview
{
    /// <summary>PNG bytes, <paramref name="size"/> pixels square, transparent background.</summary>
    public static byte[] Render(IReadOnlyList<(Mesh Mesh, Color Color, double OffsetX)> parts, int size = 512) =>
        TextMesh.OnSta(() =>
        {
            var group = new Model3DGroup();
            group.Children.Add(new AmbientLight(Color.FromRgb(90, 90, 90)));
            group.Children.Add(new DirectionalLight(Color.FromRgb(200, 200, 200), new Vector3D(-0.6, 0.9, -1)));
            group.Children.Add(new DirectionalLight(Color.FromRgb(70, 70, 70), new Vector3D(0.8, -0.3, -0.4)));
            double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
            foreach (var (mesh, color, dx) in parts)
            {
                var g = new MeshGeometry3D();
                foreach (var t in mesh.Faces)
                    foreach (var v in t)
                    {
                        var x = v.X + dx;
                        g.Positions.Add(new Point3D(x, v.Y, v.Z));
                        (minX, maxX) = (Math.Min(minX, x), Math.Max(maxX, x));
                        (minY, maxY) = (Math.Min(minY, v.Y), Math.Max(maxY, v.Y));
                        (minZ, maxZ) = (Math.Min(minZ, v.Z), Math.Max(maxZ, v.Z));
                    }
                var brush = new SolidColorBrush(color);
                group.Children.Add(new GeometryModel3D(g, new DiffuseMaterial(brush)));
            }
            if (minX > maxX) return Array.Empty<byte>();
            var center = new Point3D((minX + maxX) / 2, (minY + maxY) / 2, (minZ + maxZ) / 2);
            var extent = Math.Max(maxX - minX, Math.Max(maxY - minY, maxZ - minZ));
            var look = new Vector3D(-0.55, 0.75, -0.55);   // from the front right, above
            look.Normalize();
            var camera = new OrthographicCamera(center - look * extent * 3, look, new Vector3D(0, 0, 1), extent * 1.2);
            var viewport = new System.Windows.Controls.Viewport3D {Camera = camera, Width = size, Height = size };
            viewport.Children.Add(new ModelVisual3D { Content = group });
            viewport.Measure(new Size(size, size));
            viewport.Arrange(new Rect(0, 0, size, size));
            viewport.UpdateLayout();
            var bmp = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(viewport);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var ms = new MemoryStream();
            enc.Save(ms);
            return ms.ToArray();
        });
}
