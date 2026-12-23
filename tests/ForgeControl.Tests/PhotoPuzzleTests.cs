using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The photo puzzle: the picture cut through with the pieces, so they still come apart, in the photo's shape.</summary>
public class PhotoPuzzleTests
{
    static readonly FilamentPainting.Filament White = new(Color.FromRgb(245, 245, 240), 1);
    static readonly FilamentPainting.Filament[] Cmy =
    {
        new(Color.FromRgb(0, 168, 224), 1.2), new(Color.FromRgb(224, 30, 140), 1.2), new(Color.FromRgb(248, 224, 16), 1.2),
    };
    static readonly ColorPhoto.Spec Inks = new(100, 0, 0.08, 0.48, Cmy, White, false, 0.8, 0.8, false);

    /// <summary>A picture fading from a red left edge to a blue right one, and from pale at the top to black at the bottom.</summary>
    static string Photo(string dir, int w, int h)
    {
        var file = Path.Combine(dir, $"fade{w}x{h}.png");
        TextMesh.OnSta(() =>
        {
            var px = new byte[w * h * 4];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = (y * w + x) * 4;
                double u = x / (w - 1.0), v = 1 - y / (h - 1.0);
                var pale = 150 * v * v * v;
                byte Ch(double c) => (byte)Math.Min(255, c + pale);
                px[i] = Ch(255 * u * v); px[i + 1] = Ch(60 * v); px[i + 2] = Ch(255 * (1 - u) * v); px[i + 3] = 255;
            }
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(w, h, 96, 96, PixelFormats.Bgra32, null, px, w * 4)));
            using var f = File.Create(file);
            enc.Save(f);
            return 0;
        });
        return file;
    }

    /// <summary>How many separate solids the parts make together: pieces never share a point.</summary>
    static int Solids(IEnumerable<Mesh> meshes)
    {
        var id = new Dictionary<(float, float, float), int>();
        var parent = new List<int>();
        int Find(int a) { while (parent[a] != a) a = parent[a] = parent[parent[a]]; return a; }
        int Of((float, float, float) v) { if (!id.TryGetValue(v, out var i)) { id[v] = i = parent.Count; parent.Add(i); } return i; }
        foreach (var m in meshes)
            foreach (var t in m.Faces)
            {
                var (a, b, c) = (Find(Of(t[0])), Find(Of(t[1])), Find(Of(t[2])));
                parent[b] = a;
                parent[Find(c)] = Find(a);
            }
        return Enumerable.Range(0, parent.Count).Select(Find).Distinct().Count();
    }

    /// <summary>Every edge has a partner running the other way: closed, however many touching solids.</summary>
    static void Closed(Mesh m)
    {
        var edges = new Dictionary<((float, float, float), (float, float, float)), int>();
        foreach (var t in m.Faces)
            for (var k = 0; k < 3; k++)
            {
                var e = (t[k], t[(k + 1) % 3]);
                edges[e] = edges.GetValueOrDefault(e) + 1;
            }
        Assert.All(edges, e => Assert.Equal(e.Value, edges.GetValueOrDefault((e.Key.Item2, e.Key.Item1))));
    }

    static (double X0, double Y0, double Z0, double X1, double Y1, double Z1) Box(IEnumerable<Mesh> meshes)
    {
        var v = meshes.SelectMany(m => m.Faces).SelectMany(t => t).ToList();
        return (v.Min(p => p.X), v.Min(p => p.Y), v.Min(p => p.Z), v.Max(p => p.X), v.Max(p => p.Y), v.Max(p => p.Z));
    }

    [Fact]
    public void A_color_photo_puzzle_keeps_its_pieces_apart_through_every_color()
    {
        var dir = Directory.CreateTempSubdirectory("puzzle").FullName;
        try
        {
            var photo = Photo(dir, 160, 100);
            var (parts, cut) = PhotoPuzzle.Build(new(photo, 0, 100, 12, PhotoPuzzle.Kind.Color, 3, Inks, Tray: true));
            Assert.Equal(new[] { "white", "color1", "color2", "color3", "tray" }, parts.Select(p => p.Name));
            Assert.Equal(new[] { 1, 2, 3, 4, 1 }, parts.Select(p => p.Filament));
            foreach (var p in parts) Closed(p.Mesh);
            var puzzle = parts.Where(p => p.Group == "puzzle").Select(p => p.Mesh).ToList();
            // The photo's shape: 100 mm across, 62.5 deep; 12 pieces near square.
            Assert.Equal((4, 3), (cut.Across, cut.Back));
            var b = Box(puzzle);
            Assert.InRange(b.X1 - b.X0, 99, 100.01);
            Assert.InRange(b.Y1 - b.Y0, 61.5, 63.5);
            Assert.InRange(b.Z1, 2.5, 3.001);
            Assert.Equal(0, b.Z0, 3);
            // Every piece is one solid of its own, and the only plastic: the colors only color it, so none can bridge a gap.
            Assert.Equal(Puzzle.Pieces(cut), Solids([parts[0].Mesh]));
            Assert.Equal(new[] { "color1", "color2", "color3" }, parts.Where(p => p.Paints).Select(p => p.Name));
            // They color from the flat face down, never as deep as the plate.
            foreach (var c in parts.Where(p => p.Paints))
            {
                var z = Box([c.Mesh]);
                Assert.Equal(b.Z1, z.Z1, 3);
                Assert.True(z.Z0 > 0.8, $"{c.Name} reaches {z.Z0}");
            }
            // Red on the left takes yellow, blue on the right takes none (black at the bottom takes it all the way across).
            var yellow = parts.Single(p => p.Name == "color3").Mesh.Faces.SelectMany(t => t).Where(v => v.Z < b.Z1 - 0.06 && v.Y > cut.Deep * 0.6).ToList();
            var (left, right) = (yellow.Count(v => v.X < cut.Wide / 3), yellow.Count(v => v.X > cut.Wide * 2 / 3));
            Assert.True(left > 100 && left > 4 * right, $"yellow: {left} on the left, {right} on the right");
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_black_and_white_puzzle_is_a_lithophane_in_pieces_and_portrait_turns_it()
    {
        var dir = Directory.CreateTempSubdirectory("puzzle").FullName;
        try
        {
            var photo = Photo(dir, 160, 100);
            var (parts, cut) = PhotoPuzzle.Build(new(photo, 0, 120, 20, PhotoPuzzle.Kind.Gray, 3.2, Thin: 1, Tray: false));
            var puzzle = Assert.Single(parts);
            Assert.Equal(1, puzzle.Filament);
            Closed(puzzle.Mesh);
            Assert.Equal(Puzzle.Pieces(cut), Solids([puzzle.Mesh]));
            // Dark at the bottom of the photo (front of the bed): thick there, thin at the light top.
            var v = puzzle.Mesh.Faces.SelectMany(t => t).ToList();
            double TopNear(double y) => v.Where(p => Math.Abs(p.Y - y) < 2).Max(p => p.Z);
            Assert.True(TopNear(2) > 2.6);
            Assert.True(TopNear(cut.Deep - 2) < TopNear(2) - 1);
            Assert.Equal(3.2, v.Max(p => p.Z), 1);

            // A quarter turn makes it portrait: the longest side is now the depth.
            var (_, turned) = PhotoPuzzle.Build(new(photo, 1, 120, 20, PhotoPuzzle.Kind.Gray, 3.2, Thin: 1, Tray: false));
            Assert.InRange(turned.Deep, 119, 120.5);
            Assert.InRange(turned.Wide, 74, 76);
            Assert.True(turned.Back > turned.Across);
            Assert.Equal(PhotoPuzzle.Grid(75, 120, 20), (turned.Across, turned.Back));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void The_pieces_come_out_near_square_and_too_little_room_for_color_is_said()
    {
        Assert.Equal((5, 4), PhotoPuzzle.Grid(150, 100, 20));
        Assert.Equal((4, 5), PhotoPuzzle.Grid(100, 150, 20));
        Assert.Equal((12, 12), PhotoPuzzle.Grid(200, 200, 500));
        var dir = Directory.CreateTempSubdirectory("puzzle").FullName;
        try
        {
            var photo = Photo(dir, 80, 80);
            var e = Assert.Throws<InvalidOperationException>(() => PhotoPuzzle.Make(new(photo, 0, 80, 9, PhotoPuzzle.Kind.Color, 2, Inks)));
            Assert.Contains("thicker", e.Message);
        }
        finally { Directory.Delete(dir, true); }
    }
}
