using ForgeControl.Services;
using Xunit;
using static ForgeControl.Tests.NewMakersTests;

namespace ForgeControl.Tests;

/// <summary>Bolts that turn in their nuts, lids that screw on, gears with the right teeth, puzzles in separate pieces.</summary>
public class MechanicalTests
{
    static double Angle(float x, float y) => Math.Atan2(y, x) is var a && a < 0 ? a + 2 * Math.PI : a;
    static double Radius(float x, float y) => Math.Sqrt(x * (double)x + y * (double)y);

    /// <summary>How many separate solids: triangles that share a corner belong together.</summary>
    static int Shells(Mesh m)
    {
        var parent = new Dictionary<(float, float, float), (float, float, float)>();
        (float, float, float) Find((float, float, float) v)
        {
            while (parent.TryGetValue(v, out var p) && p != v) v = parent[v] = parent.TryGetValue(p, out var pp) ? pp : p;
            return v;
        }
        foreach (var t in m.Faces)
        {
            foreach (var v in t) parent.TryAdd(v, v);
            var root = Find(t[0]);
            foreach (var v in t.Skip(1)) parent[Find(v)] = root;
        }
        return parent.Keys.Select(Find).Distinct().Count();
    }

    [Theory]
    [InlineData("M3")]
    [InlineData("M8")]
    [InlineData("M20")]
    public void Bolts_nuts_and_washers_are_closed_and_the_size_they_say(string size)
    {
        var s = Mechanical.Size(size);
        var bolt = Mechanical.Bolt(s, 30, 0.2);
        Closed(bolt);
        var b = Box(bolt);
        Assert.Equal(30 + s.HeadHigh, b.Z1 - b.Z0, 3);
        // The head is the size across its flats; the thread stays inside the size less the play.
        var head = bolt.Faces.SelectMany(t => t).Where(v => v.Z < s.HeadHigh * 0.3).Max(v => Math.Abs(v.X));
        Assert.InRange(head, s.Across / 2 - 0.01, s.Across / 2 + 0.01);
        var thread = bolt.Faces.SelectMany(t => t).Where(v => v.Z > s.HeadHigh + 0.01).Max(v => Radius(v.X, v.Y));
        Assert.InRange(thread, s.D / 2 - 0.2 - 0.01, s.D / 2 - 0.2 + 0.001);

        var nut = Mechanical.Nut(s, 0.2);
        Closed(nut);
        Assert.Equal(s.NutHigh, Box(nut).Z1, 3);
        var washer = Mechanical.Washer(s);
        Closed(washer);
        Assert.Equal(s.WasherOut, Box(washer).X1 - Box(washer).X0, 2);
    }

    [Fact]
    public void A_bolts_thread_sits_inside_its_nuts_with_the_play_on_each_side()
    {
        var s = Mechanical.Size("M10");
        const double play = 0.2;
        double depth = 0.54 * s.Pitch;
        // The middle of the nut, where its thread is full: each point is where the bolt's thread is, plus twice the play.
        var nut = Mechanical.Nut(s, play).Faces.SelectMany(t => t).Where(v => Radius(v.X, v.Y) < s.D / 2 + 1 && v.Z > s.Pitch * 1.1 && v.Z < s.NutHigh - s.Pitch * 1.1).Distinct().ToList();
        Assert.NotEmpty(nut);
        foreach (var v in nut)
        {
            var bolt = s.D / 2 - play - depth * Mechanical.ThreadDepth(Angle(v.X, v.Y), v.Z, s.Pitch, 0.3125);
            Assert.InRange(Radius(v.X, v.Y) - bolt, 2 * play - 0.01, 2 * play + 0.01);
        }
        // And the bolt's mesh is that same thread.
        var shaft = Mechanical.Bolt(s, 30, play).Faces.SelectMany(t => t).Where(v => v.Z > s.HeadHigh + s.Pitch * 1.1 && v.Z < s.HeadHigh + 30 - s.Pitch * 1.1).Distinct().ToList();
        foreach (var v in shaft)
            Assert.Equal(s.D / 2 - play - depth * Mechanical.ThreadDepth(Angle(v.X, v.Y), v.Z, s.Pitch, 0.3125), Radius(v.X, v.Y), 2);
    }

    [Fact]
    public void A_set_is_a_bolt_a_nut_and_a_washer_each_on_its_own()
    {
        var parts = Mechanical.Fasteners("set", "M6", 25, 0.2, 2);
        Assert.Equal(6, parts.Count);
        Assert.Equal(6, parts.Select(p => p.Group).Distinct().Count());
        Assert.Throws<InvalidOperationException>(() => Mechanical.Fasteners("bolt", "M6", 3, 0.2));
    }

    [Fact]
    public void A_jars_lid_screws_on_without_touching_the_thread()
    {
        const double inside = 70, high = 80, R = inside / 2 + 2, crest = R - 2.4 - 0.4;
        var parts = Mechanical.Jar(new(inside, high));
        Assert.Equal(new[] { "jar", "lid" }, parts.Select(p => p.Name));
        foreach (var p in parts) Closed(p.Mesh);
        Assert.Equal(high, Box(parts[0].Mesh).Z1, 3);
        Assert.InRange(Mechanical.Mouth(inside), 60, 66);

        // The lid turned over and put on the jar: every point of its thread is at least the play outside the jar's.
        var lid = parts[1].Mesh;
        var shift = (Box(lid).X0 + Box(lid).X1) / 2;
        var checkedPoints = 0;
        foreach (var v in lid.Faces.SelectMany(t => t).Distinct())
        {
            double x = v.X - shift, y = -v.Y, h = high + 2 - v.Z, r = Math.Sqrt(x * x + y * y);
            if (r > R - 2.2 || v.Z < 2.01 || h < high - 14 + 1 || h > high - 0.5) continue;
            var fade = Math.Clamp(Math.Min(h - (high - 13), high - 0.5 - h) / 3.5, 0, 1);
            var jar = crest - 1.1 * (1 - (1 - Mechanical.ThreadDepth(Math.Atan2(y, x), h, 3.5, 0.35)) * fade);
            Assert.True(r >= jar + 0.3, $"lid at {r:0.000} meets the jar's thread at {jar:0.000} (height {h:0.00})");
            checkedPoints++;
        }
        Assert.True(checkedPoints > 1000);
    }

    [Theory]
    [InlineData(8)]
    [InlineData(20)]
    [InlineData(60)]
    public void A_gears_outline_has_its_teeth_at_the_right_sizes(int teeth)
    {
        const double module = 2;
        var outline = Mechanical.GearOutline(module, teeth);
        Assert.True(Solids.Area(outline) > 0);
        var radii = outline.Select(p => Math.Sqrt(p.X * p.X + p.Y * p.Y)).ToList();
        Assert.Equal(module * (teeth + 2) / 2, radii.Max(), 6);
        Assert.Equal(module * (teeth - 2.5) / 2, radii.Min(), 6);
        Assert.Equal(teeth, radii.Count(r => Math.Abs(r - radii.Max()) < 1e-6) / 3);
        // No side crosses another.
        for (var i = 0; i < outline.Count; i++)
            for (var j = i + 2; j < outline.Count; j++)
            {
                if (i == 0 && j == outline.Count - 1) continue;
                Assert.False(Cross(outline[i], outline[(i + 1) % outline.Count], outline[j], outline[(j + 1) % outline.Count]), $"sides {i} and {j} cross");
            }
    }

    static bool Cross((double X, double Y) a, (double X, double Y) b, (double X, double Y) c, (double X, double Y) d)
    {
        static double S((double X, double Y) p, (double X, double Y) q, (double X, double Y) r) => (q.X - p.X) * (r.Y - p.Y) - (q.Y - p.Y) * (r.X - p.X);
        return S(a, b, c) * S(a, b, d) < -1e-12 && S(c, d, a) * S(c, d, b) < -1e-12;
    }

    [Theory]
    [InlineData("spur")]
    [InlineData("helical")]
    [InlineData("herringbone")]
    public void Gears_are_closed_and_the_second_one_turns_the_other_way(string kind)
    {
        var parts = Mechanical.Gears(new(1.5, 24, 10, 5, kind, 12));
        Assert.Equal(2, parts.Count);
        foreach (var p in parts) Closed(p.Mesh);
        Assert.Equal(10, Box(parts[0].Mesh).Z1, 3);
        if (kind == "spur") return;
        // A tooth's tip turns as it rises: the two gears turn opposite ways, so their teeth lean the same way in mesh.
        double Turn(Mesh m)
        {
            var box = Box(m);
            var cx = (box.X0 + box.X1) / 2;
            var tips = m.Faces.SelectMany(t => t).Where(v => Radius(v.X - (float)cx, v.Y) > box.X1 - cx - 0.01).ToList();
            var low = tips.Where(v => v.Z < 0.01).Select(v => Math.Atan2(v.Y, v.X - cx)).OrderBy(a => Math.Abs(a)).First();
            var hi = tips.Where(v => Math.Abs(v.Z - 0.4) < 0.01).Select(v => Math.Atan2(v.Y, v.X - cx)).OrderBy(a => Math.Abs(a - low)).First();
            return hi - low;
        }
        Assert.True(Math.Sign(Turn(parts[0].Mesh)) == -Math.Sign(Turn(parts[1].Mesh)));
    }

    [Fact]
    public void A_puzzle_comes_off_the_bed_as_its_pieces()
    {
        var parts = Puzzle.Make(new(150, 100, 5, 4, Words: "FORGE", Tray: true));
        Assert.Equal(new[] { "puzzle", "words", "tray" }, parts.Select(p => p.Name));
        Assert.Equal(20, Shells(parts[0].Mesh));
        Closed(parts[0].Mesh);
        Closed(parts[1].Mesh);
        Assert.Equal(2, parts[1].Filament);
        var b = Box(parts[0].Mesh);
        Assert.InRange(b.X1 - b.X0, 149, 150.01);
        Assert.InRange(b.Y1 - b.Y0, 99, 100.01);
        Assert.Equal(4, b.Z1, 3);
        // The tray is behind it (two side by side would be too wide), and the puzzle fits in it with room.
        var t = Box(parts[2].Mesh);
        Assert.True(t.Y0 > b.Y1);
        Assert.InRange(t.X1 - t.X0, 150 + 5, 150 + 5.1);

        // A round one: the squares at the edge too small to hold are part of the next piece, never a crumb.
        foreach (var (n, seed) in new[] { (4, 1), (5, 2), (7, 3), (9, 4) })
        {
            var spec = new Puzzle.Spec(150, 150, n, n, Round: true, Seed: seed);
            var round = Puzzle.Make(spec);
            Assert.Single(round);
            Closed(round[0].Mesh);
            Assert.Equal(Puzzle.Pieces(spec), Shells(round[0].Mesh));
            Assert.InRange(Puzzle.Pieces(spec), n * n * 0.6, n * n);
        }
        Assert.Throws<InvalidOperationException>(() => Puzzle.Make(new(60, 60, 12, 12)));
    }

    [Fact]
    public void The_spool_clip_grips_the_side_and_the_adapter_fits_the_hole()
    {
        var clip = Mechanical.SpoolClip(3)[0].Mesh;
        Closed(clip);
        // Between the arms, the gap is the side's thickness, less the grip near the tips.
        var arms = clip.Faces.SelectMany(t => t).Where(v => v.X > -0.01 && v.X < 9.51).Select(v => Math.Abs(v.Y)).ToList();
        Assert.Equal(1.5, arms.Min(), 3);

        var adapter = Mechanical.SpoolAdapter(53, 12, 8, true)[0].Mesh;
        Closed(adapter);
        var top = adapter.Faces.SelectMany(t => t).Where(v => v.Z > 11.99).Select(v => Radius(v.X, v.Y)).ToList();
        Assert.Equal(53 / 2.0 - 0.2, top.Max(), 3);
        Assert.Equal(9.5, top.Min(), 3);
        var rod = Mechanical.SpoolAdapter(53, 12, 8, false)[0].Mesh;
        Closed(rod);
        Assert.Equal(4.4, rod.Faces.SelectMany(t => t).Min(v => Radius(v.X, v.Y)), 3);
        Assert.Throws<InvalidOperationException>(() => Mechanical.SpoolAdapter(25, 12, 8, true));
    }
}
