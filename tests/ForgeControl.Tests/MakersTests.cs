using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The keyring and cookie cutter: sizes, the hole, the rim, and the name tab.</summary>
public class MakersTests
{
    static IEnumerable<(float X, float Y, float Z)> Verts(Mesh m) => m.Faces.SelectMany(t => t);

    static (double Min, double Max) Extent(Mesh m, char axis)
    {
        var v = Verts(m);
        return axis switch
        {
            'x' => (v.Min(p => p.X), v.Max(p => p.X)),
            'y' => (v.Min(p => p.Y), v.Max(p => p.Y)),
            _ => (v.Min(p => p.Z), v.Max(p => p.Z)),
        };
    }

    [Fact]
    public void A_keyring_is_one_piece_with_a_tag_and_a_loop_above_it()
    {
        var parts = Makers.Keyring("Hi", "Segoe UI", 8);
        var part = Assert.Single(parts);
        Assert.Equal("keyring", part.Name);
        Assert.Equal(1, part.Filament);

        var (x0, x1) = Extent(part.Mesh, 'x');
        var (_, y1) = Extent(part.Mesh, 'y');
        var (z0, z1) = Extent(part.Mesh, 'z');
        Assert.True(x1 - x0 >= 40);       // the tag's smallest width
        Assert.True(y1 > 30);             // the loop reaches above the tag
        Assert.Equal(0, z0, 3);           // it lies on the bed
        Assert.Equal(3.6, z1, 3);         // the raised words
        Assert.True(part.Mesh.Triangles > 100);
    }

    [Fact]
    public void A_keyring_needs_words_that_fit()
    {
        Assert.Throws<InvalidOperationException>(() => Makers.Keyring("  ", "Segoe UI", 8));
        Assert.Throws<InvalidOperationException>(() => Makers.Keyring("A", "Segoe UI", 1));
        Assert.Throws<InvalidOperationException>(() => Makers.Keyring(new string('W', 60), "Segoe UI", 10));
    }

    [Theory]
    [InlineData("round")]
    [InlineData("heart")]
    [InlineData("star")]
    public void A_cookie_cutter_is_as_wide_as_asked_and_as_tall_as_asked_and_hollow(string shape)
    {
        var part = Assert.Single(Makers.CookieCutter(shape, 80, 1.2, 20, "", "Segoe UI"));
        Assert.Equal("cookie cutter", part.Name);

        var (x0, x1) = Extent(part.Mesh, 'x');
        var (z0, z1) = Extent(part.Mesh, 'z');
        Assert.Equal(80, x1 - x0, 1);     // across the lip, as asked
        Assert.Equal(0, z0, 3);
        Assert.Equal(20, z1, 3);
        Assert.True(part.Mesh.Triangles > 100);   // a star has few, straight sides

        // The middle is the hole the dough goes in: no wall or rim covers it.
        Assert.DoesNotContain(part.Mesh.Faces, t => Covers(t, 0, 0));
    }

    [Fact]
    public void A_name_sits_on_a_tab_outside_the_cutting_line()
    {
        var plain = Makers.CookieCutter("round", 80, 1.2, 20, "", "Segoe UI").Single().Mesh;
        var named = Makers.CookieCutter("round", 80, 1.2, 20, "Ann", "Segoe UI").Single().Mesh;
        var (_, plainX) = Extent(plain, 'x');
        var (_, namedX) = Extent(named, 'x');
        Assert.True(namedX > plainX + 20);          // the 30 mm tab, less the 1 mm overlap and the wall
        // The tab and its words are at the bed end: nothing out there reaches the cutter's height, and the tab
        // itself starts on the bed, so it prints with nothing under it in the air.
        var tabZ = Verts(named).Where(p => p.X > plainX + 1).Select(p => (double)p.Z).ToList();
        Assert.InRange(tabZ.Max(), 3.4, 4.0);
        Assert.InRange(tabZ.Min(), 0, 0.01);
        Assert.True(named.Triangles > plain.Triangles);
    }

    [Fact]
    public void The_wall_is_as_thick_as_asked_at_a_star_point()
    {
        const double wall = 1.2;
        var m = Makers.CookieCutter("star", 80, wall, 20, "", "Segoe UI").Single().Mesh;

        // The star has a point straight up. At the cutting edge (the top of the walls) that point is two vertices on
        // the middle line: the outside of the wall, and the inside.
        var top = Verts(m).Distinct().Where(p => Math.Abs(p.Z - 20) < 0.01).ToList();
        var line = top.Where(p => Math.Abs(p.X) < 0.01 && p.Y > 0).OrderBy(p => p.Y).ToList();
        Assert.Equal(2, line.Count);
        var inner = line[0];
        var outer = line[^1];

        // The wall beside that point runs along the star's edge, so measure across it from the inside point.
        var next = top.Where(p => Math.Abs(p.X) >= 0.01).OrderBy(p => Sq(p, outer)).First();
        double ux = next.X - outer.X, uy = next.Y - outer.Y;
        var gap = Math.Abs((inner.X - outer.X) * uy - (inner.Y - outer.Y) * ux) / Math.Sqrt(ux * ux + uy * uy);
        Assert.InRange(gap, wall * 0.9, wall * 1.1);
    }

    static double Sq((float X, float Y, float Z) a, (float X, float Y, float Z) b) =>
        (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);

    [Fact]
    public void Bad_cookie_cutter_settings_are_refused()
    {
        Assert.Throws<InvalidOperationException>(() => Makers.CookieCutter("square", 80, 1.2, 20, "", "Segoe UI"));
        Assert.Throws<InvalidOperationException>(() => Makers.CookieCutter("round", 20, 1.2, 20, "", "Segoe UI"));
        Assert.Throws<InvalidOperationException>(() => Makers.CookieCutter("round", 80, 5, 20, "", "Segoe UI"));
        Assert.Throws<InvalidOperationException>(() => Makers.CookieCutter("round", 80, 1.2, 50, "", "Segoe UI"));
    }

    /// <summary>Is the point (x, y) inside this triangle, seen from above? Flat walls are skipped.</summary>
    static bool Covers((float X, float Y, float Z)[] t, double x, double y)
    {
        // A wall seen from above is a line, not a face: it covers nothing.
        var doubled = (t[1].X - t[0].X) * (double)(t[2].Y - t[0].Y) - (t[1].Y - t[0].Y) * (double)(t[2].X - t[0].X);
        if (Math.Abs(doubled) < 1e-6) return false;
        // The point is inside when it is on the same side of all three edges (the winding does not matter).
        double Side((float X, float Y, float Z) p, (float X, float Y, float Z) q) =>
            (q.X - p.X) * (y - p.Y) - (q.Y - p.Y) * (x - p.X);
        var s0 = Side(t[0], t[1]);
        var s1 = Side(t[1], t[2]);
        var s2 = Side(t[2], t[0]);
        var neg = s0 < -1e-9 || s1 < -1e-9 || s2 < -1e-9;
        var pos = s0 > 1e-9 || s1 > 1e-9 || s2 > 1e-9;
        return !(neg && pos);
    }
}
