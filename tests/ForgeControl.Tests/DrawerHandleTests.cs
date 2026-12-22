using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// The drawer handle: legs at the asked spacing, pilot holes the screw can bite into, it stands on the bed, and, for
/// every style, nothing overhangs more than 45° (so the "no supports" promise holds).
/// </summary>
public class DrawerHandleTests
{
    static List<(float X, float Y, float Z)> Verts(Mesh m) => m.Faces.SelectMany(t => t).ToList();

    static double Volume(Mesh m) => m.Faces.Sum(t =>
        ((double)t[0].X * (t[1].Y * t[2].Z - t[1].Z * t[2].Y) - t[0].Y * (t[1].X * t[2].Z - t[1].Z * t[2].X) + t[0].Z * (t[1].X * t[2].Y - t[1].Y * t[2].X)) / 6);

    static Mesh Make(string style, double spacing = 96, double out_ = 30, double wide = 16, int screw = 4) =>
        Assert.Single(Mechanical.DrawerHandle(new(spacing, out_, wide, screw, style))).Mesh;

    [Fact]
    public void A_bar_pull_has_its_posts_at_the_holes_spacing_with_pilot_holes()
    {
        var v = Verts(Make("bar"));
        Assert.Equal(0, v.Min(p => p.Z), 3);                    // grip down on the bed
        Assert.Equal(30, v.Max(p => p.Z), 3);                   // stands out 30 mm
        Assert.Equal(0, v.Min(p => p.X), 2);
        Assert.Equal(0, v.Min(p => p.Y), 2);
        Assert.InRange(v.Max(p => p.X), 96 + 16 - 0.05, 96 + 16 + 0.05);   // round ends over the posts
        Assert.InRange(v.Max(p => p.Y), 15.95, 16.05);

        // The pilot holes: rings of radius 1.7 (M4) round each post's centre at x = 8 and x = 104, from 15 mm deep to the top.
        foreach (var cx in new[] { 8.0, 104.0 })
        {
            var ring = v.Where(p => Math.Abs(Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Y - 8) * (p.Y - 8)) - 1.7) < 0.01).ToList();
            Assert.NotEmpty(ring);
            Assert.InRange(ring.Min(p => p.Z), 14.99, 15.01);
            Assert.InRange(ring.Max(p => p.Z), 29.99, 30.01);
        }
        Assert.Equal(2.6, Mechanical.HandleHole(3));
    }

    [Fact]
    public void A_knob_prints_post_down_with_its_hole_from_the_bed()
    {
        var knob = Verts(Make("knob", 0, 26, 32, 3));
        Assert.InRange(knob.Max(p => p.X), 31.95, 32.05);       // 32 across
        Assert.Equal(26, knob.Max(p => p.Z), 3);
        // The M3 pilot hole round the centre (16, 16) opens at the bed and goes 12 mm up the post.
        var hole = knob.Where(p => Math.Abs(Math.Sqrt((p.X - 16) * (p.X - 16) + (p.Y - 16) * (p.Y - 16)) - 1.3) < 0.01).ToList();
        Assert.InRange(hole.Min(p => p.Z), -0.01, 0.01);
        Assert.InRange(hole.Max(p => p.Z), 11.99, 12.01);
        // The post on the bed is 12 across: nothing at the bed reaches past it.
        Assert.True(knob.Where(p => p.Z < 0.01).All(p => Math.Sqrt((p.X - 16) * (p.X - 16) + (p.Y - 16) * (p.Y - 16)) < 6.01));

        // A short bar: 18 out leaves 11 mm of post above the 7 mm grip, so the hole is 10 deep and its floor stays above the grip.
        var low = Verts(Make("bar", 64, 18, 14, 3));
        var floor = low.Where(p => Math.Abs(Math.Sqrt((p.X - 7) * (p.X - 7) + (p.Y - 7) * (p.Y - 7)) - 1.3) < 0.01).ToList();
        Assert.InRange(floor.Min(p => p.Z), 7.99, 8.01);
        Assert.Throws<InvalidOperationException>(() => Make("bar", 20));
        Assert.Throws<InvalidOperationException>(() => Make("bar", screw: 5));
        Assert.Throws<InvalidOperationException>(() => Make("knob"));                 // a knob has no spacing
        Assert.Throws<InvalidOperationException>(() => Make("bar", 0));
        Assert.Throws<InvalidOperationException>(() => Make("staple", out_: 20));     // too short for its feet
        Assert.Throws<InvalidOperationException>(() => Make("cup", 40));
        Assert.Throws<InvalidOperationException>(() => Make("bolted", 48));
        Assert.Throws<InvalidOperationException>(() => Make("nope"));
    }

    [Fact]
    public void Every_style_stands_on_the_bed_the_right_size_with_its_screw_holes()
    {
        foreach (var (tag, _) in Mechanical.HandleStyles)
        {
            var knob = Mechanical.IsKnob(tag);
            var mesh = Make(tag, knob ? 0 : 96, 30, knob ? 34 : 16);
            var v = Verts(mesh);
            Assert.True(Math.Abs(v.Min(p => p.Z)) < 1e-3, tag);
            Assert.True(Math.Abs(v.Min(p => p.X)) < 1e-3 && Math.Abs(v.Min(p => p.Y)) < 1e-3, tag);   // in the plate's corner
            Assert.True(Volume(mesh) > 0, tag);                                                       // turned the right way out
            if (tag == "bolted")
            {
                // Blocks rising above the bar, 8.6 mm past the screws (M4); a clearance hole right through each seat.
                Assert.True(Math.Abs(v.Max(p => p.Y) - 30) < 0.05, tag);
                Assert.True(v.Max(p => p.Z) > 16 + 10, $"{tag} {v.Max(p => p.Z)}");
                Assert.True(Math.Abs(v.Max(p => p.X) - (96 + 17.2)) < 0.05, $"{tag} {v.Max(p => p.X)}");
                var zc = v.Max(p => p.Z) - Mechanical.BoltBelowTop(4);
                foreach (var cx in new[] { 8.6, 104.6 })
                {
                    var ring = v.Where(p => Math.Abs(Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Z - zc) * (p.Z - zc)) - 2.25) < 0.01).ToList();
                    Assert.True(ring.Count > 0, tag);
                    Assert.True(Math.Abs(ring.Min(p => p.Y)) < 1e-3 && Math.Abs(ring.Max(p => p.Y) - Mechanical.BoltSeat(new(96, 30, 16, 4, "bolted"))) < 1e-3, tag);
                    // Nothing in front of the seat within 4.5 mm of the screw: the head and a screwdriver go straight in.
                    Assert.True(v.Where(p => Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Z - zc) * (p.Z - zc)) < 4.5).All(p => p.Y < Mechanical.BoltSeat(new(96, 30, 16, 4, "bolted")) + 1e-3), tag);
                }
            }
            else if (Mechanical.PrintsOnSide(tag))
            {
                // On its side: out from the drawer is Y (0 at the drawer face), the grip's width is the height.
                var w = tag == "label" ? 20 : 16;
                Assert.True(Math.Abs(v.Max(p => p.Y) - 30) < 0.05, $"{tag} {v.Max(p => p.Y)}");
                Assert.True(Math.Abs(v.Max(p => p.Z) - w) < 1e-3, tag);
                Assert.True(Math.Abs(v.Max(p => p.X) - (96 + Mechanical.PullThick)) < 0.05, $"{tag} {v.Max(p => p.X)}");
                // The pilot hole: a ring of radius 1.7 round each leg's centre, from the drawer face 15 mm in.
                foreach (var cx in new[] { Mechanical.PullThick / 2, 96 + Mechanical.PullThick / 2 })
                {
                    var ring = v.Where(p => Math.Abs(Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Z - w / 2.0) * (p.Z - w / 2.0)) - 1.7) < 0.01).ToList();
                    Assert.True(ring.Count > 0, tag);
                    Assert.True(Math.Abs(ring.Min(p => p.Y)) < 1e-3 && Math.Abs(ring.Max(p => p.Y) - 15) < 1e-3, tag);
                }
            }
            else if (tag == "cup")
            {
                // The plate stands up at the drawer face (Y 0 to 4), the hood out to 30; two clearance holes through the plate.
                Assert.True(Math.Abs(v.Max(p => p.Y) - 30) < 0.05, tag);
                double mid = v.Max(p => p.X) / 2, zh = v.Max(p => p.Z) / 2;
                foreach (var cx in new[] { mid - 48, mid + 48 })
                {
                    var ring = v.Where(p => Math.Abs(Math.Sqrt((p.X - cx) * (p.X - cx) + (p.Z - zh) * (p.Z - zh)) - 2.25) < 0.01).ToList();
                    Assert.True(ring.Count > 0, tag);
                    Assert.True(Math.Abs(ring.Min(p => p.Y)) < 1e-3 && Math.Abs(ring.Max(p => p.Y) - 4) < 1e-3, tag);
                }
            }
            else Assert.True(Math.Abs(v.Max(p => p.Z) - 30) < 1e-3, tag);
        }
        // The bow is half as wide again in the middle; the square bar is a plain rectangle; the T-knob is as long as asked.
        var bow = Verts(Make("bow"));
        Assert.InRange(bow.Max(p => p.Y) - bow.Min(p => p.Y), 23.9, 24.1);
        Assert.InRange(Verts(Make("square")).Max(p => p.X), 111.95, 112.05);
        Assert.InRange(Verts(Make("tknob", 0, 30, 40)).Max(p => p.X), 39.95, 40.05);
        // The taper is thicker in the middle than at its legs; the finger grip has hollows under it.
        var taper = Verts(Make("taper"));
        Assert.True(taper.Where(p => Math.Abs(p.X - 52.5) < 3).Min(p => p.Y) < 30 - Mechanical.PullThick - 3);
        var finger = Verts(Make("finger"));
        Assert.True(finger.Where(p => p.X > 20 && p.X < 85).Min(p => p.Y) < 30 - Mechanical.PullThick - 2);
        // The label's card fits its frame.
        var (l, h) = Mechanical.LabelCard(new(96, 30, 20, 4, "label"));
        Assert.Equal((77.0, 18.0), (l, h));
    }

    /// <summary>
    /// The "no supports" check: a face that points down more than 45° must be on the bed, inside the solid (where two
    /// pieces overlap), or the roof of a screw hole (a small bridge any printer makes).
    /// </summary>
    [Fact]
    public void No_style_overhangs_more_than_45_degrees()
    {
        var bad = new List<string>();
        foreach (var (tag, _) in Mechanical.HandleStyles)
        {
            var knob = Mechanical.IsKnob(tag);
            var mesh = Make(tag, knob ? 0 : 96, 30, knob ? 34 : tag == "label" ? 22 : 16);
            var v = Verts(mesh);
            double maxX = v.Max(p => p.X), maxY = v.Max(p => p.Y), maxZ = v.Max(p => p.Z);
            // A knob's post and hole are round and stand on the bed: their middle is the hole's axis.
            var bed = v.Where(p => p.Z < 0.01).ToList();
            double midX = bed.Average(p => p.X), midY = bed.Average(p => p.Y);
            var tris = mesh.Faces.Select(t => t.Select(p => (X: (double)p.X, Y: (double)p.Y, Z: (double)p.Z)).ToArray()).ToList();
            var area = 0.0;
            var where = new List<string>();
            foreach (var t in tris)
            {
                var (a, b, c) = (t[0], t[1], t[2]);
                double ux = b.X - a.X, uy = b.Y - a.Y, uz = b.Z - a.Z, vx = c.X - a.X, vy = c.Y - a.Y, vz = c.Z - a.Z;
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, len = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (len < 1e-9 || nz / len > -0.75) continue;                    // not facing down steeper than ~45°
                if (t.All(p => p.Z < 1.01)) continue;                            // on the bed or its 1 mm chamfer
                if (t.All(p => NearHole(tag, p, maxX, maxZ, midX, midY))) continue;    // a screw hole's roof
                if (tag == "dots" && t.All(p => p.Y > maxY - 1)) continue;       // the dots' undersides: 0.9 mm bumps
                double cx = (a.X + b.X + c.X) / 3 + nx / len * 0.02, cy = (a.Y + b.Y + c.Y) / 3 + ny / len * 0.02, cz = (a.Z + b.Z + c.Z) / 3 + nz / len * 0.02;
                if (Winding(tris, cx, cy, cz) > 0.5) continue;                   // inside another piece
                area += len / 2;
                where.Add($"({cx:0.0},{cy:0.0},{cz:0.0} n={nx / len:0.00},{ny / len:0.00},{nz / len:0.00})");
            }
            if (area > 1) bad.Add($"{tag}: {area:0.0} mm² overhangs, e.g. at {string.Join(" ", where.Take(6))}");
        }
        Assert.True(bad.Count == 0, string.Join("; ", bad));
    }

    /// <summary>
    /// The preview shows each handle as it sits on a drawer: its back on the drawer face (Y 0), standing out towards
    /// −Y as far as asked, and the board behind it.
    /// </summary>
    [Fact]
    public void The_preview_shows_every_style_fitted_on_a_drawer()
    {
        foreach (var (tag, _) in Mechanical.HandleStyles)
        {
            var knob = Mechanical.IsKnob(tag);
            Mechanical.HandleSpec s = new(knob ? 0 : 96, 30, knob ? 34 : tag == "label" ? 22 : 16, 4, tag);
            var fitted = Mechanical.HandleAsFitted(s, Make(tag, s.Spacing, s.Out, s.Wide));
            var v = Verts(fitted);
            Assert.True(Math.Abs(v.Max(p => p.Y)) < 0.05, $"{tag}: back at {v.Max(p => p.Y)}");
            Assert.True(Math.Abs(v.Min(p => p.Y) + 30) < 0.05, $"{tag}: front at {v.Min(p => p.Y)}");
            Assert.True(Volume(fitted) > 0, tag);
            var board = Verts(Mechanical.DrawerBoard(fitted));
            Assert.Equal(0, board.Min(p => p.Y), 3);
            Assert.True(board.Min(p => p.X) < v.Min(p => p.X) && board.Max(p => p.Z) > v.Max(p => p.Z), tag);
        }
        // The camera turns: no turn is the picture's own view (from the front right, above); 180° looks from the back.
        var look = ModelPreview.Look(0, 0);
        Assert.True(look.X < 0 && look.Y > 0 && look.Z < 0);
        var back = ModelPreview.Look(180, 0);
        Assert.Equal(-look.X, back.X, 6);
        Assert.Equal(-look.Y, back.Y, 6);
        Assert.True(ModelPreview.Look(0, 200).Z < 1);                       // never straight over the top
    }

    static bool NearHole(string tag, (double X, double Y, double Z) p, double maxX, double maxZ, double midX, double midY)
    {
        if (Mechanical.IsKnob(tag)) return Math.Sqrt(Math.Pow(p.X - midX, 2) + Math.Pow(p.Y - midY, 2)) < 2.0;
        if (tag == "bolted")
            // the hole, and the roof of the head's pocket: a short bridge across it
            return new[] { 8.6, maxX - 8.6 }.Any(cx => Math.Sqrt(Math.Pow(p.X - cx, 2) + Math.Pow(p.Z - (maxZ - Mechanical.BoltBelowTop(4)), 2)) < 2.3
                || Math.Abs(p.X - cx) < 5 && Math.Abs(p.Z - (maxZ - 3.5)) < 0.05);
        if (Mechanical.PrintsOnSide(tag))
            return new[] { Mechanical.PullThick / 2, 96 + Mechanical.PullThick / 2 }.Any(cx => Math.Sqrt(Math.Pow(p.X - cx, 2) + Math.Pow(p.Z - maxZ / 2, 2)) < 1.75);
        if (tag == "cup")
            return new[] { maxX / 2 - 48, maxX / 2 + 48 }.Any(cx => Math.Sqrt(Math.Pow(p.X - cx, 2) + Math.Pow(p.Z - maxZ / 2, 2)) < 2.3);
        return false;
    }

    /// <summary>How many closed pieces wrap round a point (the sum of the triangles' solid angles over 4π).</summary>
    static double Winding(List<(double X, double Y, double Z)[]> tris, double x, double y, double z)
    {
        var sum = 0.0;
        foreach (var t in tris)
        {
            double ax = t[0].X - x, ay = t[0].Y - y, az = t[0].Z - z, bx = t[1].X - x, by = t[1].Y - y, bz = t[1].Z - z, cx = t[2].X - x, cy = t[2].Y - y, cz = t[2].Z - z;
            double la = Math.Sqrt(ax * ax + ay * ay + az * az), lb = Math.Sqrt(bx * bx + by * by + bz * bz), lc = Math.Sqrt(cx * cx + cy * cy + cz * cz);
            var det = ax * (by * cz - bz * cy) - ay * (bx * cz - bz * cx) + az * (bx * cy - by * cx);
            var den = la * lb * lc + (ax * bx + ay * by + az * bz) * lc + (bx * cx + by * cy + bz * cz) * la + (cx * ax + cy * ay + cz * az) * lb;
            sum += 2 * Math.Atan2(det, den);
        }
        return sum / (4 * Math.PI);
    }
}
