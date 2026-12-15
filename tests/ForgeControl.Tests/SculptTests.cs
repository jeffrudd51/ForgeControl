using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;
using Xunit.Abstractions;

public class SculptTests
{
    static Sculpt.Model Model(string shapes, bool flat = false, double smooth = 0, double detail = 0.5) =>
        Sculpt.Parse((JsonArray)JsonNode.Parse(shapes)!, smooth, flat, detail);

    [Fact]
    public void A_sphere_comes_out_round_closed_and_facing_out()
    {
        var mesh = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,20],"radius":10}]"""));
        var want = 4.0 / 3 * Math.PI * 1000;
        Assert.InRange(mesh.Volume, want * 0.98, want * 1.02);   // positive: the triangles face outwards
        Assert.InRange((mesh.Max - mesh.Min).X, 19.6, 20.4);
        Assert.Single(mesh.Pieces());
        // Closed: every edge is shared by exactly two triangles, in opposite directions.
        var edges = new Dictionary<(int, int), int>();
        foreach (var (a, b, c) in mesh.Triangles)
            foreach (var e in new[] { (a, b), (b, c), (c, a) })
                edges[e] = edges.GetValueOrDefault(e) + 1;
        Assert.All(edges, e => { Assert.Equal(1, e.Value); Assert.True(edges.ContainsKey((e.Key.Item2, e.Key.Item1))); });
    }

    [Fact]
    public void A_flat_bottom_cuts_at_the_bed()
    {
        var mesh = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,5],"radius":10}]""", flat: true));
        Assert.InRange(mesh.Min.Z, -0.01, 0.05);
        Assert.InRange(mesh.Max.Z, 14.6, 15.4);
    }

    [Fact]
    public void Shapes_apart_are_separate_pieces_and_a_blend_joins_them()
    {
        const string two = """[{"type":"sphere","center":[0,0,20],"radius":5},{"type":"sphere","center":[11,0,20],"radius":5}]""";
        Assert.Equal(2, Sculpt.Build(Model(two)).Pieces().Count);
        Assert.Single(Sculpt.Build(Model(two, smooth: 4)).Pieces());
    }

    [Fact]
    public void Subtracting_carves_and_every_shape_type_builds()
    {
        var hole = Sculpt.Build(Model("""
            [{"type":"box","center":[0,0,10],"size":[20,20,20],"round":2},
             {"type":"cylinder","from":[0,0,-1],"to":[0,0,21],"radius":4,"subtract":true}]
            """));
        var solid = 8000 - 8 * 4 * (4 - Math.PI) - Math.PI * 16 * 20;   // the box (round edges cost a little more) less the hole
        Assert.InRange(hole.Volume, solid * 0.95, solid * 1.03);

        var all = Sculpt.Build(Model("""
            [{"type":"ellipsoid","center":[0,0,20],"radii":[12,8,15],"rotate":[0,20,0]},
             {"type":"capsule","from":[10,0,20],"to":[25,0,30],"radius":4,"radius_to":2},
             {"type":"torus","center":[0,0,40],"radius":6,"thickness":2,"rotate":[90,0,0]}]
            """, smooth: 3));
        Assert.Single(all.Pieces());
        Assert.True(all.Volume > 0);
    }

    [Fact]
    public void Cones_wedges_and_tubes_have_the_right_size()
    {
        var cone = Sculpt.Build(Model("""[{"type":"cone","from":[0,0,5],"to":[0,0,25],"radius":10}]"""));
        Assert.InRange(cone.Volume, Math.PI * 100 * 20 / 3 * 0.97, Math.PI * 100 * 20 / 3 * 1.03);
        Assert.InRange(cone.Max.Z, 24.5, 25.3);

        var wedge = Sculpt.Build(Model("""[{"type":"wedge","center":[0,0,20],"size":[20,10,30]}]"""));
        Assert.InRange(wedge.Volume, 3000 * 0.96, 3000 * 1.04);
        Assert.InRange((wedge.Max - wedge.Min).X, 19.5, 20.5);

        var tube = Sculpt.Build(Model("""[{"type":"tube","points":[[0,0,10],[20,0,10]],"radius":3}]"""));
        var want = Math.PI * 9 * 20 + 4.0 / 3 * Math.PI * 27;
        Assert.InRange(tube.Volume, want * 0.97, want * 1.03);
        // A bent one passes through its middle point and stays one piece.
        var bent = Sculpt.Build(Model("""[{"type":"tube","points":[[0,0,10],[10,0,25],[20,0,10]],"radius":2,"radius_to":1}]"""));
        Assert.Single(bent.Pieces());
        Assert.InRange(bent.Max.Z, 26, 28);
    }

    [Fact]
    public void A_tapering_tube_gets_thinner_smoothly()
    {
        var m = Model("""[{"type":"tube","points":[[0,0,10],[0,0,50]],"radius":4.5,"radius_to":1.4}]""", detail: 0.3);
        // The surface's radius at each height, found by walking in from outside: it must follow the straight line the
        // radius asks for, with no step where one bit of the curve meets the next.
        double last = 0;
        for (var z = 12.0; z <= 48.0; z += 0.25)
        {
            double lo = 0, hi = 6;   // inside at 0, outside at 6
            for (var k = 0; k < 40; k++)
            {
                var mid = (lo + hi) / 2;
                if (m.Field(new Sculpt.V(mid, 0, z)) < 0) lo = mid; else hi = mid;
            }
            var want = 4.5 - 3.1 * (z - 10) / 40;
            Assert.InRange(lo, want - 0.06, want + 0.06);
            if (z > 12) Assert.InRange(Math.Abs(lo - last), 0, 0.06);
            last = lo;
        }
    }

    [Fact]
    public void A_blended_cone_grows_out_of_the_body_with_no_crease()
    {
        // The cone's base is wider than the sphere where it meets it, so a flat base shows a sharp rim ring (the blend
        // is small, as it is for a detail).
        var mesh = Sculpt.Build(Model("""
            [{"type":"sphere","center":[0,0,14],"radius":10},
             {"type":"cone","from":[0,0,21],"to":[0,0,37],"radius":8,"blend":0.8}]
            """, smooth: 0.8, detail: 0.3));
        Assert.Single(mesh.Pieces());
        // How sharply the surface turns at the join: the angle between the two triangles that share an edge. A flat
        // base folds about 100° at its rim; a round one turns a few degrees at a time.
        var faces = mesh.Triangles.Select(t => (mesh.Vertices[t.B] - mesh.Vertices[t.A]).Cross(mesh.Vertices[t.C] - mesh.Vertices[t.A]).Normal).ToList();
        var first = new Dictionary<(int, int), int>();
        var worst = 0.0;
        for (var t = 0; t < mesh.Triangles.Count; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            foreach (var (i, j) in new[] { (a, b), (b, c), (c, a) })
            {
                var key = i < j ? (i, j) : (j, i);
                if (!first.TryGetValue(key, out var other)) { first[key] = t; continue; }
                var mid = (mesh.Vertices[i] + mesh.Vertices[j]) * 0.5;
                var across = Math.Sqrt(mid.X * mid.X + mid.Y * mid.Y);
                if (mid.Z < 18 || mid.Z > 25 || across < 6) continue;
                var dot = Math.Clamp(faces[other].Dot(faces[t]), -1, 1);
                worst = Math.Max(worst, Math.Acos(dot) * 180 / Math.PI);
            }
        }
        // 5° or so with round ends; about 74° with the flat base this test was written for.
        Assert.InRange(worst, 0, 45);
    }

    [Fact]
    public void A_blended_cone_keeps_its_base_where_it_is_asked()
    {
        // A hat crown on a brim: the cone's base must not swell below `from` (a round base would reach 10 mm below it).
        var m = Model("""
            [{"type":"cylinder","from":[0,0,10],"to":[0,0,14],"radius":4},
             {"type":"cone","from":[0,0,14],"to":[0,0,30],"radius":10,"blend":2}]
            """, smooth: 2, detail: 0.4);
        var mesh = Sculpt.Build(m);
        Assert.InRange(mesh.Min.Z, 9.9, 10.05);   // the brim holds it up
        // Below the cone's base, only the brim and the blend are there: a ball under the base reached 10 mm out and
        // 10 mm down at z = 13.
        var wide = mesh.Vertices.Where(v => v.Z < 13.9).Max(v => Math.Sqrt(v.X * v.X + v.Y * v.Y));
        Assert.InRange(wide, 3.5, 6.5);
        Assert.True(m.Field(new Sculpt.V(8, 0, 13)) > 0);
    }

    [Fact]
    public void A_subtracted_cone_keeps_its_flat_bottom()
    {
        // A funnel or countersink carved out of a block: the hole's bottom is the cone's flat base, so it stays flat.
        var m = Model("""
            [{"type":"box","center":[0,0,15],"size":[30,30,30]},
             {"type":"cone","from":[0,0,20],"to":[0,0,32],"radius":5,"subtract":true}]
            """, smooth: 2, detail: 0.4);
        Assert.True(m.Field(new Sculpt.V(0, 0, 18)) < 0);   // 2 mm below the hole's base: solid
        Assert.True(m.Field(new Sculpt.V(0, 0, 21)) > 0);   // 1 mm above it: carved out
        Assert.Single(Sculpt.Build(m).Pieces());
    }

    [Fact]
    public void A_cupped_wedge_ear_has_a_dish_in_its_front_face()
    {
        var m = Model("""[{"type":"wedge","center":[0,0,20],"size":[10,3,14],"cup":1.2}]""", detail: 0.25);
        var cupped = Sculpt.Build(m);
        var flat = Sculpt.Build(Model("""[{"type":"wedge","center":[0,0,20],"size":[10,3,14]}]""", detail: 0.25));
        Assert.Single(cupped.Pieces());
        // The front face's middle is now 1.2 mm back, so that point is outside and the dish's floor is on the surface.
        Assert.True(m.Field(new Sculpt.V(0, -1.5, 20)) > 0);
        Assert.InRange(m.Field(new Sculpt.V(0, -0.3, 20)), -0.2, 0.2);
        // The back face and the ear's outline are as they were.
        Assert.InRange(m.Field(new Sculpt.V(0, 1.5, 20)), -0.05, 0.05);
        Assert.InRange((cupped.Max - cupped.Min).X, 9.5, 10.5);
        // It loses the dish's volume, not the whole ear.
        Assert.InRange(flat.Volume - cupped.Volume, 5, 40);
    }

    [Fact]
    public void A_revolve_of_a_rectangle_is_a_cylinder()
    {
        var cylinder = Sculpt.Build(Model("""[{"type":"revolve","center":[0,0,0],"profile":[[0,0],[10,0],[10,20],[0,20]]}]"""));
        var want = Math.PI * 100 * 20;
        Assert.InRange(cylinder.Volume, want * 0.98, want * 1.02);
        Assert.InRange(cylinder.Max.Z, 19.5, 20.5);
        Assert.Single(cylinder.Pieces());
        // The same profile the other way round makes the same solid.
        var back = Sculpt.Build(Model("""[{"type":"revolve","center":[0,0,0],"profile":[[0,20],[10,20],[10,0],[0,0]]}]"""));
        Assert.InRange(back.Volume, want * 0.98, want * 1.02);
        // An open profile (only the wall) is closed along the axis, so it is a solid too.
        var open = Sculpt.Build(Model("""[{"type":"revolve","center":[0,0,0],"profile":[[10,0],[10,20]]}]"""));
        Assert.InRange(open.Volume, want * 0.97, want * 1.03);
        // A smooth profile keeps its size.
        var rounded = Sculpt.Build(Model("""[{"type":"revolve","center":[0,0,0],"profile":[[0,0],[6,2],[9,10],[4,18],[0,20]],"smooth":true}]"""));
        Assert.True(rounded.Volume > 0);
        Assert.Single(rounded.Pieces());
    }

    [Fact]
    public void An_extrude_has_the_size_and_bevel_asked()
    {
        var plate = Sculpt.Build(Model("""[{"type":"extrude","center":[0,0,2.5],"outline":[[-10,-5],[10,-5],[10,5],[-10,5]],"height":5,"bevel":1}]"""));
        var size = plate.Max - plate.Min;
        Assert.InRange(size.X, 19.0, 21.0);
        Assert.InRange(size.Y, 9.0, 11.0);
        Assert.InRange(size.Z, 4.0, 6.0);
        Assert.Single(plate.Pieces());
        // Clockwise and anticlockwise outlines make the same solid.
        var reversed = Sculpt.Build(Model("""[{"type":"extrude","center":[0,0,2.5],"outline":[[-10,-5],[-10,5],[10,5],[10,-5]],"height":5,"bevel":1}]"""));
        Assert.InRange(reversed.Volume, plate.Volume * 0.97, plate.Volume * 1.03);
    }

    [Fact]
    public void A_loft_goes_from_one_size_to_the_other()
    {
        var body = Sculpt.Build(Model("""[{"type":"loft","from":[0,0,0],"to":[0,0,20],"size_from":[20,14],"size_to":[8,6],"round":2}]"""));
        var size = body.Max - body.Min;
        Assert.InRange(size.X, 19.0, 22.0);
        Assert.InRange(size.Z, 19.5, 21.0);
        Assert.Single(body.Pieces());
        // The top is narrower than the bottom: the widest point is low down.
        var wide = body.Vertices.Where(v => Math.Abs(v.X) > 8).Select(v => v.Z).DefaultIfEmpty(99).Min();
        Assert.InRange(wide, -0.5, 5);   // 20 mm wide at the bottom, 8 mm at the top
        Assert.True(body.Volume > 0);
    }

    [Fact]
    public void A_taper_twist_or_bend_keeps_the_part_one_closed_piece()
    {
        static void Closed(Sculpt.Mesh m)
        {
            var edges = new HashSet<(int, int)>();
            foreach (var (a, b, c) in m.Triangles) { edges.Add((a, b)); edges.Add((b, c)); edges.Add((c, a)); }
            Assert.All(edges, e => Assert.Contains((e.Item2, e.Item1), edges));
        }
        var twisted = Sculpt.Build(Model("""[{"type":"box","center":[0,0,10],"size":[20,20,20],"round":2,"twist":90}]"""));
        Closed(twisted);
        Assert.Single(twisted.Pieces());
        var bent = Sculpt.Build(Model("""[{"type":"capsule","from":[0,0,0],"to":[0,0,40],"radius":6,"bend":60}]"""));
        Closed(bent);
        Assert.Single(bent.Pieces());
        // The bend curves toward +X.
        Assert.True(bent.Vertices.Max(v => v.X) > 12, "the bend didn't lean toward +X");
    }

    [Fact]
    public void A_taper_makes_the_top_narrower()
    {
        var cone = Sculpt.Build(Model("""[{"type":"cylinder","from":[0,0,0],"to":[0,0,20],"radius":10,"taper":0.5}]"""));
        var bottom = cone.Vertices.Where(v => v.Z < 2).Max(v => Math.Abs(v.X));
        var top = cone.Vertices.Where(v => v.Z > 18).Max(v => Math.Abs(v.X));
        Assert.InRange(bottom, 8.5, 10.5);
        Assert.InRange(top / bottom, 0.4, 0.65);
    }

    [Fact]
    public void A_taper_starts_at_the_really_lowest_point()
    {
        // The extent is found by sampling. If it is too low, the taper starts below the shape and the bottom is
        // already narrower than it should be.
        var plain = Sculpt.Build(Model("""[{"type":"cylinder","from":[0,0,0],"to":[0,0,40],"radius":6}]""", detail: 0.4));
        var tapered = Sculpt.Build(Model("""[{"type":"cylinder","from":[0,0,0],"to":[0,0,40],"radius":6,"taper":0.5}]""", detail: 0.4));
        static double Width(Sculpt.Mesh m, double from, double to) =>
            m.Vertices.Where(v => v.Z >= from && v.Z <= to).Max(v => Math.Sqrt(v.X * v.X + v.Y * v.Y)) * 2;
        // The bottom is still full width, and the top is half as wide.
        Assert.InRange(Width(tapered, 0, 1.5) / Width(plain, 0, 1.5), 0.98, 1.02);
        Assert.InRange(Width(tapered, 38.5, 40) / Width(plain, 38.5, 40), 0.45, 0.55);
    }

    [Fact]
    public void A_bent_and_tapered_part_keeps_its_volume()
    {
        // A bend only curves the shape, so it must not change the volume. The taper follows the shape's own height,
        // not the height after the bend.
        const string straight = """[{"type":"cylinder","from":[0,0,0],"to":[0,0,20],"radius":10,"taper":0.5}]""";
        const string bent = """[{"type":"cylinder","from":[0,0,0],"to":[0,0,20],"radius":10,"taper":0.5,"bend":45}]""";
        var plain = Sculpt.Build(Model(straight, detail: 0.4));
        var curved = Sculpt.Build(Model(bent, detail: 0.4));
        Assert.InRange(curved.Volume, plain.Volume * 0.95, plain.Volume * 1.05);
        Assert.Single(curved.Pieces());
    }

    [Fact]
    public void A_steep_loft_does_not_lose_volume_at_a_finer_step()
    {
        const string steep = """[{"type":"loft","from":[0,0,0],"to":[0,0,10],"size_from":[40,40],"size_to":[4,4]}]""";
        var coarse = Sculpt.Build(Model(steep, detail: 0.6));
        var fine = Sculpt.Build(Model(steep, detail: 0.3));
        Assert.InRange(coarse.Volume, fine.Volume * 0.97, fine.Volume * 1.03);
        Assert.Single(fine.Pieces());
    }

    [Fact]
    public void A_twisted_part_does_not_lose_volume_at_a_finer_step()
    {
        const string twisted = """[{"type":"box","center":[0,0,10],"size":[18,18,20],"round":2,"twist":120}]""";
        var coarse = Sculpt.Build(Model(twisted, detail: 0.6));
        var fine = Sculpt.Build(Model(twisted, detail: 0.3));
        Assert.InRange(coarse.Volume, fine.Volume * 0.97, fine.Volume * 1.03);
        Assert.Single(fine.Pieces());
    }

    [Fact]
    public void The_new_shapes_explain_their_mistakes()
    {
        Assert.Contains("2 or more", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"revolve","center":[0,0,0],"profile":[[10,0]]}]""")).Message);
        Assert.Contains("below 0", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"revolve","center":[0,0,0],"profile":[[-2,0],[5,10]]}]""")).Message);
        Assert.Contains("3 or more", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"extrude","center":[0,0,0],"outline":[[0,0],[1,1]],"height":2}]""")).Message);
        Assert.Contains("height", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"extrude","center":[0,0,0],"outline":[[0,0],[5,0],[5,5]],"height":0}]""")).Message);
        Assert.Contains("more than 0", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"loft","from":[0,0,0],"to":[0,0,10],"size_from":[5,0],"size_to":[2,2]}]""")).Message);
        Assert.Contains("revolve, extrude, loft", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"blob"}]""")).Message);
    }

    // ---- S10 step 2: parts with pegs ---------------------------------------------------------------------------

    /// <summary>A body under a round head, joined at z = 33 with a 5 mm peg. Both reach past the seam.</summary>
    const string HeadAndBody = """
        [{"type":"cylinder","from":[0,0,0],"to":[0,0,34],"radius":10,"part":"body"},
         {"type":"sphere","center":[0,0,38],"radius":10,"part":"head"},
         {"type":"join","a":"head","b":"body","at":[0,0,33],"axis":[0,0,1],"size":5}]
        """;

    [Fact]
    public void A_sculpt_with_no_parts_is_unchanged()
    {
        var m = Model("""[{"type":"sphere","center":[0,0,20],"radius":10},{"type":"sphere","center":[0,-9,22],"radius":3,"color":2}]""", detail: 0.8);
        Assert.False(m.HasParts);
        Assert.Equal(["main"], m.PartNames);
        Assert.Empty(m.Joins);
        var mesh = Sculpt.Build(m);
        Assert.InRange(mesh.Volume, 4.0 / 3 * Math.PI * 1000 * 0.96, 4.0 / 3 * Math.PI * 1000 * 1.15);
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-parts-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = Sculpt.Make("Plain", m, dir);
            Assert.Empty(r.Parts);
            Assert.Null(r.PartsPng);
            Assert.True(File.Exists(r.Stl));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void The_parts_are_cut_apart_at_the_seam()
    {
        var m = Model(HeadAndBody, detail: 1.0);
        Assert.Equal(["body", "head"], m.PartNames);
        Assert.Single(m.Joins);
        // No point is inside both parts.
        for (var x = -12.0; x <= 12; x += 1)
        for (var y = -12.0; y <= 12; y += 1)
        for (var z = 29.0; z <= 37; z += 1)
        {
            var p = new Sculpt.V(x, y, z);
            Assert.False(m.PartField(p, "head") < 0 && m.PartField(p, "body") < 0, $"both parts at {x}, {y}, {z}");
        }
        // The head starts at the seam.
        Assert.InRange(Sculpt.BuildPart(m, "head").Min.Z, 32.0, 34.0);
    }

    [Fact]
    public void The_peg_has_a_gap_all_round_and_a_flat_side()
    {
        var m = Model(HeadAndBody, detail: 1.0);
        var j = m.Joins[0];
        var r = j.Size / 2;
        Sculpt.V At(double radius) => j.At + j.Axis * (j.Size / 2) - j.Flat * radius;
        // The gap: between the peg and the wall of the hole, neither part is solid.
        Assert.True(m.PartField(At(r + Sculpt.Join.Gap / 2), "head") > 0);
        Assert.True(m.PartField(At(r + Sculpt.Join.Gap / 2), "body") > 0);
        // Inside the peg is body, and the head's hole is empty there.
        Assert.True(m.PartField(At(r - 0.1), "body") < 0);
        Assert.True(m.PartField(At(r - 0.1), "head") > 0);
        // The key: cut flat across the peg, so it can't turn.
        Assert.True(j.Peg(j.At + j.Axis * (j.Size / 2) + j.Flat * (r * 0.6 - 0.05)) < 0);
        Assert.True(j.Peg(j.At + j.Axis * (j.Size / 2) + j.Flat * (r * 0.6 + 0.05)) > 0);
        Assert.True(j.Peg(j.At + j.Axis * (j.Size / 2) - j.Flat * (r - 0.05)) < 0);
        Assert.True(j.Peg(j.At + j.Axis * (j.Size / 2) - j.Flat * (r + 0.05)) > 0);
    }

    [Fact]
    public void A_part_lies_flat_on_its_seam_face()
    {
        var m = Model(HeadAndBody, detail: 0.8);
        var head = Sculpt.BuildPart(m, "head");
        var flat = Sculpt.LayFlat(head, [m.Joins[0].Axis * -1]);   // the way out of the head, as Make passes it
        Assert.InRange(flat.Min.Z, -0.01, 0.01);
        // The seam face is flat on the bed: most of it touches.
        static double FaceDown(Sculpt.Mesh mesh)
        {
            var low = mesh.Min.Z;
            return mesh.Triangles.Sum(t =>
            {
                Sculpt.V a = mesh.Vertices[t.A], b = mesh.Vertices[t.B], c = mesh.Vertices[t.C];
                var n = (b - a).Cross(c - a);
                var bottom = Math.Min(a.Z, Math.Min(b.Z, c.Z));
                return n.Length > 1e-12 && n.Dot(new Sculpt.V(0, 0, -1)) / n.Length > Math.Cos(10 * Math.PI / 180) && bottom < low + 0.2
                    ? n.Length / 2 : 0;
            });
        }
        var seam = FaceDown(head);
        Assert.True(seam > 20, $"the seam face is only {seam:0.0} mm²");
        Assert.InRange(FaceDown(flat) / seam, 0.9, 1.1);
    }

    [Fact]
    public void A_parts_colour_pieces_move_with_it()
    {
        var m = Model("""
            [{"type":"cylinder","from":[0,0,0],"to":[0,0,24],"radius":8,"part":"body"},
             {"type":"sphere","center":[0,0,28],"radius":10,"part":"head","color":3},
             {"type":"sphere","center":[4,-8.2,29],"radius":2,"part":"head","color":2},
             {"type":"join","a":"head","b":"body","at":[0,0,20],"axis":[0,0,1],"size":5}]
            """, detail: 0.8);
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-parts-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = Sculpt.Make("Eyed", m, dir);
            var head = Assert.Single(r.Parts, p => p.Part == "head");
            Assert.Equal(2, head.ColorStls.Count);
            var whole = Sculpt.ReadStl(head.Stl);
            var eye = Sculpt.ReadStl(head.ColorStls.First(c => c.Color == 2).Stl);
            var middle = (eye.Min + eye.Max) * 0.5;
            // The eye stays in the face: to one side and to the front, not in the middle of the bed.
            Assert.InRange(middle.X, 2.0, 6.0);
            Assert.InRange(middle.Y, -10.0, -6.0);
            // And it lies inside the head's own box.
            Assert.InRange(eye.Min.X, whole.Min.X - 0.3, whole.Max.X);
            Assert.InRange(eye.Max.X, whole.Min.X, whole.Max.X + 0.3);
            Assert.InRange(eye.Min.Y, whole.Min.Y - 0.3, whole.Max.Y);
            Assert.InRange(eye.Min.Z, whole.Min.Z - 0.3, whole.Max.Z + 0.3);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Each_part_is_one_closed_piece()
    {
        var m = Model(HeadAndBody, detail: 1.0);
        Assert.Single(Sculpt.BuildPart(m, "head").Pieces());
        Assert.Single(Sculpt.BuildPart(m, "body").Pieces());   // with its peg
    }

    [Fact]
    public void The_project_gives_each_part_its_own_object()
    {
        List<(int Object, int Color, string Stl)> pieces = [(1, 1, "head-main.stl"), (1, 2, "head-eye.stl"), (2, 1, "body.stl")];
        var list = ClaudeSlicer.AssembleList(pieces);
        Assert.Equal(3, list.Count);
        Assert.Equal([1, 1, 2], list.Select(o => o!["assemble_index"]![0]!.GetValue<int>()));
        Assert.Equal([1, 2, 1], list.Select(o => o!["filaments"]![0]!.GetValue<int>()));
    }

    [Fact]
    public void Bad_joins_explain_themselves()
    {
        Assert.Contains("no shape has that part", Assert.Throws<InvalidOperationException>(() => Model("""
            [{"type":"sphere","center":[0,0,20],"radius":5,"part":"head"},
             {"type":"join","a":"head","b":"leg","at":[0,0,0]}]
            """)).Message);
        Assert.Contains("itself", Assert.Throws<InvalidOperationException>(() => Model("""
            [{"type":"sphere","center":[0,0,20],"radius":5,"part":"head"},
             {"type":"join","a":"head","b":"HEAD","at":[0,0,0]}]
            """)).Message);
        Assert.Contains("needs parts", Assert.Throws<InvalidOperationException>(() => Model("""
            [{"type":"sphere","center":[0,0,20],"radius":5},
             {"type":"join","a":"head","b":"body","at":[0,0,0]}]
            """)).Message);
        Assert.Contains("size", Assert.Throws<InvalidOperationException>(() => Model("""
            [{"type":"sphere","center":[0,0,20],"radius":5,"part":"head"},
             {"type":"sphere","center":[0,0,5],"radius":5,"part":"body"},
             {"type":"join","a":"head","b":"body","at":[0,0,12],"size":0}]
            """)).Message);
    }

    [Fact]
    public void A_thin_wall_round_a_peg_hole_is_a_warning()
    {
        static Sculpt.Model Neck(double headRadius) => Model($$"""
            [{"type":"cylinder","from":[0,0,0],"to":[0,0,30],"radius":15,"part":"body"},
             {"type":"cylinder","from":[0,0,30],"to":[0,0,34],"radius":{{headRadius}},"part":"head"},
             {"type":"join","a":"head","b":"body","at":[0,0,30],"axis":[0,0,1],"size":5}]
            """);
        Assert.Contains(Sculpt.JoinWarnings(Neck(2)), w => w.Contains("thin around"));
        Assert.Empty(Sculpt.JoinWarnings(Neck(10)));
    }

    [Fact]
    public void Mirror_makes_the_matching_pair()
    {
        var m = Sculpt.Build(Model("""[{"type":"sphere","center":[10,0,10],"radius":4,"mirror":true}]"""));
        Assert.Equal(2, m.Pieces().Count);
        Assert.InRange(m.Min.X, -14.3, -13.7);
        Assert.InRange(m.Max.X, 13.7, 14.3);
    }

    [Fact]
    public void A_texture_roughens_the_surface_but_keeps_the_size()
    {
        var smooth = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,20],"radius":10}]""", detail: 0.2));
        foreach (var kind in new[] { "bumps", "stone", "scales", "fur", "grooves" })
        {
            var rough = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,20],"radius":10,"texture":{"type":"KIND","depth":1,"size":2}}]""".Replace("KIND", kind), detail: 0.2));
            Assert.InRange(rough.Volume, smooth.Volume * 0.85, smooth.Volume * 1.15);
            // The surface really moves: some of it is well off the plain sphere.
            var off = rough.Vertices.Max(v => Math.Abs((v - new Sculpt.V(0, 0, 20)).Length - 10));
            Assert.True(off > 0.3, $"{kind}: off by {off:0.00} mm at most");
            Assert.Single(rough.Pieces());
        }
    }

    [Fact]
    public void Colours_split_the_part_without_gaps_or_overlaps()
    {
        // A body, a white eye on its front, a dark pupil on the eye: later shapes paint over earlier ones.
        var m = Model("""
            [{"type":"sphere","center":[0,0,20],"radius":10},
             {"type":"sphere","center":[0,-9,22],"radius":3,"color":3},
             {"type":"sphere","center":[0,-11.5,22],"radius":1.2,"color":2}]
            """, smooth: 1, detail: 0.15);
        Assert.Equal([1, 2, 3], m.Colors);
        var whole = Sculpt.Build(m);
        var pieces = m.Colors.ToDictionary(c => c, c => Sculpt.BuildPiece(m, c));
        Assert.InRange(pieces.Values.Sum(p => p.Volume), whole.Volume * 0.98, whole.Volume * 1.02);
        // The pupil is all there (it paints over the eye), and the eye has the pupil taken out of it.
        Assert.InRange(pieces[2].Volume, 4.0 / 3 * Math.PI * 1.728 * 0.9, 4.0 / 3 * Math.PI * 1.728 * 1.1);
        Assert.True(pieces[3].Volume < 4.0 / 3 * Math.PI * 27);
        Assert.True(pieces[1].Volume < whole.Volume - pieces[3].Volume * 0.9);
    }

    [Fact]
    public void Colours_and_close_ups_are_saved()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var m = Model("""[{"type":"sphere","center":[0,0,10],"radius":10},{"type":"sphere","center":[0,-9,12],"radius":3,"color":2,"mirror":false}]""", flat: true);
            var r = Sculpt.Make("Duo", m, dir, default, [new Sculpt.CloseUp(new Sculpt.V(0, -9, 12), 10, "eye")]);
            Assert.Equal([1, 2], r.ColorStls.Select(c => c.Color));
            Assert.All(r.ColorStls, c => Assert.True(new FileInfo(c.Stl).Length > 1000));
            var (spec, png) = Assert.Single(r.CloseUps);
            Assert.EndsWith("Duo-eye.png", png);
            Assert.True(new FileInfo(png).Length > 1000);
            var text = Sculpt.Describe(r);
            Assert.Contains("Close-up \"eye\"", text);
            Assert.Contains("slot 2:", text);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void Mistakes_are_explained()
    {
        Assert.Contains("unknown type", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"blob"}]""")).Message);
        Assert.Contains("radius", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"sphere","center":[0,0,0],"radius":-1}]""")).Message);
        Assert.Contains("adds material", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"sphere","center":[0,0,0],"radius":1,"subtract":true}]""")).Message);
        Assert.Contains("above the bed", Assert.Throws<InvalidOperationException>(() => Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,-20],"radius":5}]""", flat: true))).Message);
        Assert.Contains("1 to 4", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"sphere","center":[0,0,0],"radius":1,"color":5}]""")).Message);
        Assert.Contains("bumps, stone", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"sphere","center":[0,0,0],"radius":1,"texture":{"type":"plaid"}}]""")).Message);
        Assert.Contains("2 or more", Assert.Throws<InvalidOperationException>(() => Model("""[{"type":"tube","points":[[0,0,0]],"radius":1}]""")).Message);
    }

    // ---- S10 step 3: any model as a shape ---------------------------------------------------------------------

    /// <summary>A temp folder Claude may read models from, removed afterwards.</summary>
    sealed class Models : IDisposable
    {
        public string Dir { get; } = Path.Combine(Path.GetTempPath(), "sculpt-mesh-" + Guid.NewGuid().ToString("N"));
        public Models()
        {
            Directory.CreateDirectory(Dir);
            Sculpt.MeshFile.Allowed.Add(Dir);
        }
        public string File(string name) => Path.Combine(Dir, name);
        public void Dispose()
        {
            Sculpt.MeshFile.Allowed.Remove(Dir);
            try { Directory.Delete(Dir, true); } catch { }
        }
    }

    readonly ITestOutputHelper _out;
    public SculptTests(ITestOutputHelper output) => _out = output;

    /// <summary>A cube 10 mm on every side, its corners shared by the triangles.</summary>
    static Sculpt.Mesh Cube()
    {
        var mesh = new Sculpt.Mesh();
        foreach (var (x, y, z) in new[] { (0.0, 0.0, 0.0), (10.0, 0.0, 0.0), (10.0, 10.0, 0.0), (0.0, 10.0, 0.0),
                                         (0.0, 0.0, 10.0), (10.0, 0.0, 10.0), (10.0, 10.0, 10.0), (0.0, 10.0, 10.0) })
            mesh.Vertices.Add(new Sculpt.V(x, y, z));
        int[] quads = [0, 3, 2, 1, 4, 5, 6, 7, 0, 1, 5, 4, 1, 2, 6, 5, 2, 3, 7, 6, 3, 0, 4, 7];
        for (var q = 0; q < 6; q++)
        {
            int a = quads[q * 4], b = quads[q * 4 + 1], c = quads[q * 4 + 2], d = quads[q * 4 + 3];
            mesh.Triangles.Add((a, b, c));
            mesh.Triangles.Add((a, c, d));
        }
        return mesh;
    }

    static string Inv(double d) => d.ToString("0.######", CultureInfo.InvariantCulture);

    static void WriteAsciiStl(string path, Sculpt.Mesh mesh)
    {
        var text = new StringBuilder("solid cube\n");
        foreach (var (a, b, c) in mesh.Triangles)
        {
            text.Append("facet normal 0 0 0\n outer loop\n");
            foreach (var i in new[] { a, b, c })
                text.Append($"  vertex {Inv(mesh.Vertices[i].X)} {Inv(mesh.Vertices[i].Y)} {Inv(mesh.Vertices[i].Z)}\n");
            text.Append(" endloop\nendfacet\n");
        }
        text.Append("endsolid cube\n");
        File.WriteAllText(path, text.ToString());
    }

    static void Write3mf(string path, Sculpt.Mesh mesh, string? transform = null, string unit = "millimeter")
    {
        var text = new StringBuilder($"<?xml version=\"1.0\" encoding=\"UTF-8\"?><model unit=\"{unit}\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\"><resources><object id=\"1\" type=\"model\"><mesh><vertices>");
        foreach (var v in mesh.Vertices) text.Append($"<vertex x=\"{Inv(v.X)}\" y=\"{Inv(v.Y)}\" z=\"{Inv(v.Z)}\"/>");
        text.Append("</vertices><triangles>");
        foreach (var t in mesh.Triangles) text.Append($"<triangle v1=\"{t.A}\" v2=\"{t.B}\" v3=\"{t.C}\"/>");
        text.Append("</triangles></mesh></object></resources><build><item objectid=\"1\"" + (transform != null ? $" transform=\"{transform}\"" : "") + "/></build></model>");
        using var zip = System.IO.Compression.ZipFile.Open(path, System.IO.Compression.ZipArchiveMode.Create);
        using var w = new StreamWriter(zip.CreateEntry("3D/3dmodel.model").Open());
        w.Write(text.ToString());
    }

    static void WriteObj(string path, Sculpt.Mesh mesh)
    {
        var text = new StringBuilder("# cube\n");
        foreach (var v in mesh.Vertices) text.Append($"v {Inv(v.X)} {Inv(v.Y)} {Inv(v.Z)}\n");
        foreach (var (a, b, c) in mesh.Triangles) text.Append($"f {a + 1}/{a + 1}/{a + 1} {b + 1}/{b + 1}/{b + 1} {c + 1}/{c + 1}/{c + 1}\n");
        File.WriteAllText(path, text.ToString());
    }

    static Sculpt.Model MeshModel(string file, string extra = "", double detail = 0.8, bool flat = false) =>
        Model($$"""[{"type":"mesh","file":"{{file.Replace("\\", "/")}}"{{extra}}}]""", detail: detail, flat: flat);

    [Fact]
    public void A_saved_sculpt_reads_back_as_a_mesh_shape()
    {
        using var models = new Models();
        var sphere = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.4));
        var stl = models.File("sphere.stl");
        Sculpt.WriteStl(sphere, stl, "sphere");
        // The model's own frame is its bottom centre, so at [0,0,10] its middle is at z = 20.
        var m = MeshModel(stl, ",\"at\":[0,0,10]", detail: 0.8);
        var mesh = Sculpt.Build(m);
        var want = 4.0 / 3 * Math.PI * 1000;
        Assert.InRange(mesh.Volume, want * 0.98, want * 1.02);
        Assert.All(mesh.Vertices, v => Assert.InRange((v - new Sculpt.V(0, 0, 20)).Length, 9.85, 10.15));
        Assert.Single(mesh.Pieces());
    }

    [Fact]
    public void A_mesh_shape_knows_its_inside_and_its_distance()
    {
        using var models = new Models();
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.4)), models.File("sphere.stl"), "sphere");
        var m = MeshModel(models.File("sphere.stl"), ",\"at\":[0,0,10]");
        var shape = Assert.Single(m.Shapes);
        Assert.True(shape.Distance(new Sculpt.V(0, 0, 20)) < 0, "the centre is outside");
        Assert.InRange(shape.Distance(new Sculpt.V(0, 0, 31)), 0.9, 1.1);
        Assert.InRange(shape.Distance(new Sculpt.V(0, 0, 29)), -1.1, -0.9);
    }

    [Fact]
    public void A_model_with_holes_still_has_an_inside()
    {
        using var models = new Models();
        var stl = models.File("sphere.stl");
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.4)), stl, "sphere");
        // Throw away every 100th triangle, spread over the sphere.
        var bytes = File.ReadAllBytes(stl);
        var count = (int)BitConverter.ToUInt32(bytes, 80);
        using var holes = new MemoryStream();
        holes.Write(bytes, 0, 80);
        using (var bw = new BinaryWriter(holes, Encoding.UTF8, leaveOpen: true))
        {
            bw.Write((uint)(count - (count + 99) / 100));
            for (var t = 0; t < count; t++) if (t % 100 != 0) bw.Write(bytes, 84 + t * 50, 50);
        }
        var holey = models.File("holes.stl");
        File.WriteAllBytes(holey, holes.ToArray());
        var m = MeshModel(holey, ",\"at\":[0,0,10]", detail: 1.0);
        Assert.True(m.Shapes[0].Distance(new Sculpt.V(0, 0, 20)) < 0, "the centre is outside");
        Assert.Single(Sculpt.Build(m).Pieces());
        var warning = string.Join("\n", m.Warnings);
        Assert.Contains("small holes", warning);
        Assert.DoesNotContain("flat lid", warning);
    }

    [Fact]
    public void A_wide_hole_is_closed_with_a_flat_lid()
    {
        using var models = new Models();
        var stl = models.File("sphere.stl");
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.4)), stl, "sphere");
        // Cut the top cap off at z = 6: one ring of open edges about 16 mm across.
        var mesh = Sculpt.MeshFile.Read(stl);
        var cut = new Sculpt.Mesh();
        var map = new Dictionary<int, int>();
        int Map(int i)
        {
            if (!map.TryGetValue(i, out var j))
            {
                j = map[i] = cut.Vertices.Count;
                cut.Vertices.Add(mesh.Vertices[i]);
            }
            return j;
        }
        foreach (var (a, b, c) in mesh.Triangles)
        {
            if (Math.Max(mesh.Vertices[a].Z, Math.Max(mesh.Vertices[b].Z, mesh.Vertices[c].Z)) > 6) continue;
            cut.Triangles.Add((Map(a), Map(b), Map(c)));
        }
        var cap = models.File("cut.stl");
        Sculpt.WriteStl(cut, cap, "cut");
        var m = MeshModel(cap, ",\"at\":[0,0,10]", detail: 1.0);
        var warning = string.Join("\n", m.Warnings);
        Assert.Contains("flat lid", warning);
        Assert.Contains("mm across", warning);
        Assert.DoesNotContain("winding number closes small holes", warning);
    }

    [Fact]
    public void A_link_in_an_allowed_folder_cannot_point_out_of_it()
    {
        using var models = new Models();
        var outside = Path.Combine(Path.GetTempPath(), "sculpt-outside-" + Guid.NewGuid().ToString("N"));
        var link = models.File("shortcut");
        try
        {
            Directory.CreateDirectory(outside);
            Sculpt.WriteStl(Cube(), Path.Combine(outside, "cube.stl"), "cube");
            using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe",
                $"/c mklink /J \"{link}\" \"{outside}\"")
                { CreateNoWindow = true, UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true })!)
            {
                p.WaitForExit();
            }
            Assert.True(Directory.Exists(link), "the junction was not made");
            Assert.Contains("designs folder or the Library", Assert.Throws<InvalidOperationException>(() =>
                MeshModel(Path.Combine(link, "cube.stl"))).Message);
        }
        finally
        {
            try { Directory.Delete(link); } catch { }
            try { Directory.Delete(outside, true); } catch { }
        }
    }

    [Fact]
    public void A_mesh_shape_is_sized_and_placed()
    {
        using var models = new Models();
        var box = Sculpt.Build(Model("""[{"type":"box","center":[0,0,20],"size":[10,20,40]}]""", detail: 1.0));
        Sculpt.WriteStl(box, models.File("box.stl"), "box");
        var placed = Sculpt.Build(MeshModel(models.File("box.stl"), ",\"at\":[5,0,10],\"height\":30", detail: 1.0));
        Assert.InRange(placed.Max.Z - placed.Min.Z, 29.0, 31.0);
        Assert.InRange(placed.Min.Z, 9.5, 10.5);
        Assert.InRange((placed.Min.X + placed.Max.X) / 2, 4.5, 5.5);
        // A quarter turn about X swaps the depth and the height.
        var turned = Sculpt.Build(MeshModel(models.File("box.stl"), ",\"height\":30,\"rotate\":[90,0,0]", detail: 1.0));
        Assert.InRange((turned.Max - turned.Min).Y, 29.0, 31.0);
        Assert.InRange((turned.Max - turned.Min).Z, 14.0, 16.0);
    }

    [Fact]
    public void A_mesh_shape_blends_with_a_sculpted_shape()
    {
        using var models = new Models();
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.4)), models.File("sphere.stl"), "sphere");
        var m = Model($$"""
            [{"type":"mesh","file":"{{models.File("sphere.stl").Replace("\\", "/")}}","at":[0,0,20]},
             {"type":"cylinder","from":[0,0,0],"to":[0,0,25],"radius":6}]
            """, smooth: 3, detail: 0.8);
        var mesh = Sculpt.Build(m);
        Assert.Single(mesh.Pieces());
        Assert.True(mesh.Volume > 4.0 / 3 * Math.PI * 1000);
        Assert.True(mesh.Volume > Math.PI * 36 * 25);
    }

    [Fact]
    public void A_mesh_shape_can_carve_a_box()
    {
        using var models = new Models();
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.4)), models.File("sphere.stl"), "sphere");
        var m = Model($$"""
            [{"type":"box","center":[0,0,20],"size":[40,40,40]},
             {"type":"mesh","file":"{{models.File("sphere.stl").Replace("\\", "/")}}","at":[0,0,10],"subtract":true}]
            """, detail: 0.8);
        var hole = Sculpt.Build(m);
        var box = 40 * 40 * 40.0;
        var ball = 4.0 / 3 * Math.PI * 1000;
        Assert.InRange(hole.Volume, (box - ball) * 0.97, (box - ball) * 1.03);
    }

    [Fact]
    public void Binary_ascii_3mf_and_obj_models_read_the_same()
    {
        using var models = new Models();
        var cube = Cube();
        Sculpt.WriteStl(cube, models.File("cube.stl"), "cube");
        WriteAsciiStl(models.File("cube-ascii.stl"), cube);
        Write3mf(models.File("cube.3mf"), cube);
        WriteObj(models.File("cube.obj"), cube);
        foreach (var name in new[] { "cube.stl", "cube-ascii.stl", "cube.3mf", "cube.obj" })
        {
            var mesh = Sculpt.MeshFile.Read(models.File(name));
            Assert.Equal(12, mesh.Triangles.Count);
            Assert.InRange((mesh.Max - mesh.Min).X, 9.9, 10.1);
            Assert.InRange((mesh.Max - mesh.Min).Z, 9.9, 10.1);
            Assert.InRange(mesh.Volume, 995, 1005);
        }
        // A build transform moves the object 10 mm along X.
        Write3mf(models.File("moved.3mf"), cube, "1 0 0 0 1 0 0 0 1 10 0 0");
        var moved = Sculpt.MeshFile.Read(models.File("moved.3mf"));
        Assert.InRange(moved.Min.X, 9.9, 10.1);
        Assert.InRange(moved.Max.X, 19.9, 20.1);
    }

    [Fact]
    public void Bad_mesh_shapes_explain_themselves()
    {
        using var models = new Models();
        Assert.Contains("no model file", Assert.Throws<InvalidOperationException>(() => MeshModel(models.File("missing.stl"))).Message);
        Assert.Contains("designs folder or the Library", Assert.Throws<InvalidOperationException>(() =>
            MeshModel(Path.Combine(Path.GetTempPath(), "somewhere-else", "x.stl"))).Message);
        var wrong = models.File("notes.txt");
        File.WriteAllText(wrong, "not a model");
        Assert.Contains("isn't a model", Assert.Throws<InvalidOperationException>(() => MeshModel(wrong)).Message);
        Sculpt.WriteStl(Cube(), models.File("cube.stl"), "cube");
        Assert.Contains("more than 0", Assert.Throws<InvalidOperationException>(() => MeshModel(models.File("cube.stl"), ",\"height\":0")).Message);
        Assert.Contains("not both", Assert.Throws<InvalidOperationException>(() => MeshModel(models.File("cube.stl"), ",\"height\":10,\"scale\":2")).Message);
    }

    [Fact]
    public void Hollow_keeps_a_wall_all_round()
    {
        var hollow = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,10],"radius":10,"hollow":2}]""", detail: 0.4));
        var want = 4.0 / 3 * Math.PI * (1000 - 512);
        Assert.InRange(hollow.Volume, want * 0.97, want * 1.03);
        // The same on a mesh shape.
        using var models = new Models();
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.4)), models.File("sphere.stl"), "sphere");
        var mesh = Sculpt.Build(MeshModel(models.File("sphere.stl"), ",\"at\":[0,0,10],\"hollow\":2", detail: 0.4));
        // On a 0.4 mm grid a 2 mm wall loses a little; the wall is still there all round.
        Assert.InRange(mesh.Volume, want * 0.88, want * 1.08);
    }

    [Fact]
    public void A_mesh_shape_can_be_a_part_with_a_peg()
    {
        using var models = new Models();
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.5)), models.File("ball.stl"), "ball");
        var m = Model($$"""
            [{"type":"mesh","file":"{{models.File("ball.stl").Replace("\\", "/")}}","height":24,"part":"fox","color":2},
             {"type":"cylinder","from":[0,0,0],"to":[0,0,8],"radius":14,"part":"base"},
             {"type":"join","a":"fox","b":"base","at":[0,0,6],"axis":[0,0,1],"size":6}]
            """, detail: 0.8);
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-parts-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = Sculpt.Make("Stand", m, dir);
            Assert.Equal(2, r.Parts.Count);
            Assert.All(r.Parts, p => Assert.True(File.Exists(p.Stl)));
            Assert.Single(Sculpt.ReadStl(r.Parts[0].Stl).Pieces());
            Assert.Single(Sculpt.ReadStl(r.Parts[1].Stl).Pieces());
            Assert.Contains("ball.stl", string.Join("\n", r.Sources));
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_big_model_builds()
    {
        using var models = new Models();
        // A finely divided sphere: about 200,000 triangles.
        const int n = 320;
        var mesh = new Sculpt.Mesh();
        for (var i = 0; i <= n; i++)
        for (var j = 0; j <= n; j++)
        {
            var phi = Math.PI * i / n;
            var theta = 2 * Math.PI * j / n;
            mesh.Vertices.Add(new Sculpt.V(10 * Math.Sin(phi) * Math.Cos(theta), 10 * Math.Sin(phi) * Math.Sin(theta), 10 * Math.Cos(phi)));
        }
        int At(int i, int j) => i * (n + 1) + j;
        for (var i = 0; i < n; i++)
        for (var j = 0; j < n; j++)
        {
            mesh.Triangles.Add((At(i, j), At(i + 1, j), At(i + 1, j + 1)));
            mesh.Triangles.Add((At(i, j), At(i + 1, j + 1), At(i, j + 1)));
        }
        var stl = models.File("big.stl");
        Sculpt.WriteStl(mesh, stl, "big");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var built = Sculpt.Build(MeshModel(stl, ",\"at\":[0,0,10]", detail: 1.0));
        watch.Stop();
        _out.WriteLine($"{mesh.Triangles.Count} triangles built in {watch.Elapsed.TotalSeconds:0.0} s, {built.Triangles.Count} triangles out");
        Assert.True(built.Volume > 0);
        Assert.Single(built.Pieces());
    }

    [Fact]
    public void A_shrunk_mesh_shape_gives_a_true_distance()
    {
        using var models = new Models();
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.4)), models.File("sphere.stl"), "sphere");
        // A 20 mm model at scale 0.3 stands 6 mm tall, so its middle is at z = 3 and its surface at radius 3.
        var shape = Assert.Single(MeshModel(models.File("sphere.stl"), ",\"scale\":0.3").Shapes);
        Assert.InRange(shape.Distance(new Sculpt.V(0, 0, 7)), 0.9, 1.1);
        Assert.InRange(shape.Distance(new Sculpt.V(0, 0, 5)), -1.1, -0.9);
    }

    [Fact]
    public void A_shrunk_mesh_shape_hollows_in_mm()
    {
        using var models = new Models();
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.4)), models.File("sphere.stl"), "sphere");
        // Radius 3 with a 2 mm wall: a sphere of radius 1 is left inside.
        var mesh = Sculpt.Build(MeshModel(models.File("sphere.stl"), ",\"scale\":0.3,\"hollow\":2", detail: 0.2));
        var want = 4.0 / 3 * Math.PI * (27 - 1);
        Assert.InRange(mesh.Volume, want * 0.95, want * 1.05);
    }

    [Fact]
    public void A_big_mesh_at_a_small_height_is_one_piece()
    {
        using var models = new Models();
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":50}]""", detail: 1.0)), models.File("big.stl"), "big");
        var mesh = Sculpt.Build(MeshModel(models.File("big.stl"), ",\"height\":30", detail: 1.0));
        Assert.Single(mesh.Pieces());
        var want = 4.0 / 3 * Math.PI * 15 * 15 * 15;
        Assert.InRange(mesh.Volume, want * 0.95, want * 1.05);
    }

    [Fact]
    public void An_inch_3mf_is_read_in_mm()
    {
        using var models = new Models();
        Write3mf(models.File("inch.3mf"), Cube(), unit: "inch");
        var mesh = Sculpt.MeshFile.Read(models.File("inch.3mf"));
        Assert.InRange((mesh.Max - mesh.Min).X, 253.9, 254.1);
    }

    [Fact]
    public void Only_a_few_models_are_kept_in_memory()
    {
        using var models = new Models();
        for (var i = 0; i < 4; i++) Sculpt.WriteStl(Cube(), models.File($"cube{i}.stl"), "cube");
        for (var i = 0; i < 4; i++) Sculpt.MeshFile.Read(models.File($"cube{i}.stl"));
        // Each held model is tens of MB, and the app runs for days: the cache keeps three and no more.
        Assert.InRange(Sculpt.MeshFile.CachedFiles, 1, 3);
    }

    /// <summary>The speed target from the spec: 500k triangles, 100 mm tall, default detail, under 60 s. Kept out
    /// of the normal suite (it loads every core for a while): set FORGECONTROL_SPEED=1 and run it on its own.</summary>
    [Trait("Speed", "Long")]
    [Fact]
    public void A_very_big_model_builds_under_a_minute()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_SPEED") is not { Length: > 0 }) return;
        using var models = new Models();
        const int n = 500;
        var mesh = new Sculpt.Mesh();
        for (var i = 0; i <= n; i++)
        for (var j = 0; j <= n; j++)
        {
            var phi = Math.PI * i / n;
            var theta = 2 * Math.PI * j / n;
            mesh.Vertices.Add(new Sculpt.V(Math.Sin(phi) * Math.Cos(theta), Math.Sin(phi) * Math.Sin(theta), Math.Cos(phi)));
        }
        int At(int i, int j) => i * (n + 1) + j;
        for (var i = 0; i < n; i++)
        for (var j = 0; j < n; j++)
        {
            mesh.Triangles.Add((At(i, j), At(i + 1, j), At(i + 1, j + 1)));
            mesh.Triangles.Add((At(i, j), At(i + 1, j + 1), At(i, j + 1)));
        }
        var stl = models.File("huge.stl");
        Sculpt.WriteStl(mesh, stl, "huge");
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var built = Sculpt.Build(MeshModel(stl, ",\"height\":100", detail: 0.4));
        watch.Stop();
        _out.WriteLine($"{mesh.Triangles.Count:N0} triangles built in {watch.Elapsed.TotalSeconds:0.0} s, {built.Triangles.Count:N0} triangles out; {Sculpt.LastTiming}");
        Assert.True(watch.Elapsed.TotalSeconds < 60, $"The 500k model took {watch.Elapsed.TotalSeconds:0} s (target 60 s).");
    }

    /// <summary>Sculpts FORGECONTROL_SCULPT_JSON into FORGECONTROL_SCULPT_OUT (skipped without them): for looking at.</summary>
    [Fact]
    public void A_sculpt_from_a_file()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_SCULPT_JSON") is not { Length: > 0 } json ||
            Environment.GetEnvironmentVariable("FORGECONTROL_SCULPT_OUT") is not { Length: > 0 } dir) return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        // The shapes, or {"shapes": [...], "smooth": 2, "close_ups": [{"center": [x,y,z], "size": mm, "label": ".."}]}.
        var root = JsonNode.Parse(File.ReadAllText(json))!;
        var shapes = root as JsonArray ?? (JsonArray)root["shapes"]!;
        var smooth = root is JsonObject o && o["smooth"] is { } s ? s.GetValue<double>() : 2;
        var closeUps = ((root as JsonObject)?["close_ups"] as JsonArray ?? []).OfType<JsonObject>().Select(c =>
        {
            var p = c["center"]!.AsArray();
            return new Sculpt.CloseUp(new Sculpt.V(p[0]!.GetValue<double>(), p[1]!.GetValue<double>(), p[2]!.GetValue<double>()),
                                      c["size"]!.GetValue<double>(), c["label"]?.ToString() ?? "");
        }).ToList();
        var r = Sculpt.Make(Path.GetFileNameWithoutExtension(json), Sculpt.Parse(shapes, smooth, true, 0), dir, default, closeUps);
        File.WriteAllText(Path.Combine(dir, "result.txt"), Sculpt.Describe(r) + $"\n{watch.Elapsed.TotalSeconds:0.0} s");
    }

    /// <summary>
    /// FORGECONTROL_SCULPT_MACHINE (and FORGECONTROL_SCULPT_FILAMENT): a two-colour sculpt made into a project by the
    /// slicer: one object, a part per colour, each with its own filament. Skipped without them.
    /// </summary>
    [Fact]
    public async Task Colours_become_one_object_with_a_part_per_filament()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_SCULPT_MACHINE") is not { Length: > 0 } machine) return;
        var filament = Environment.GetEnvironmentVariable("FORGECONTROL_SCULPT_FILAMENT") is { Length: > 0 } f ? f : "Generic PLA @U1 0.4 nozzle";
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var m = Model("""[{"type":"sphere","center":[0,0,10],"radius":10},{"type":"sphere","center":[0,-9,12],"radius":3,"color":2}]""", flat: true);
            var r = Sculpt.Make("Duo", m, dir);
            var project = await ClaudeSlicer.AssembleAsync(machine, "Duo", r.ColorStls, [filament, filament], dir);
            using var zip = System.IO.Compression.ZipFile.OpenRead(project);
            using var settings = new StreamReader(zip.GetEntry("Metadata/model_settings.config")!.Open());
            var xml = System.Xml.Linq.XDocument.Parse(settings.ReadToEnd());
            var obj = Assert.Single(xml.Root!.Elements("object"));
            var parts = obj.Elements("part").ToList();
            Assert.Equal(2, parts.Count);
            var extruders = parts.Select(p => p.Elements("metadata").First(e => (string?)e.Attribute("key") == "extruder").Attribute("value")!.Value).ToList();
            Assert.Equal(["1", "2"], extruders);
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void It_saves_an_stl_and_a_preview()
    {
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = Sculpt.Make("Test: blob", Model("""[{"type":"sphere","center":[0,0,10],"radius":10}]""", flat: true), dir);
            Assert.EndsWith("Test- blob.stl", r.Stl);
            var stl = File.ReadAllBytes(r.Stl);
            Assert.Equal(84 + 50 * r.Triangles, stl.Length);
            Assert.Equal((uint)r.Triangles, BitConverter.ToUInt32(stl, 80));
            Assert.True(new FileInfo(r.Preview).Length > 1000);
            Assert.Contains("One piece", Sculpt.Describe(r));
            // The Claude panel finds the picture in what the tool says, to show it under the step.
            Assert.Equal(r.Preview, ForgeControl.Views.ClaudePanel.PreviewIn(Sculpt.Describe(r)));
            Assert.Null(ForgeControl.Views.ClaudePanel.PreviewIn("Made it. No picture."));
        }
        finally { if (Directory.Exists(dir)) Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_model_bigger_than_the_bed_is_told_the_largest_size_that_fits()
    {
        // The check the model tools use before and after making a model (ClaudeTools.BedFit), without a printer preset.
        var bed = (W: 270.0, D: 270.0, H: 270.0);
        Assert.True(ClaudeTools.BedFit(bed, 100, 100, 200).Fits);
        Assert.True(ClaudeTools.BedFit(bed, 270, 270, 270).Fits);
        Assert.False(ClaudeTools.BedFit(bed, 300, 100, 200).Fits);          // too wide
        Assert.InRange(ClaudeTools.BedFit(bed, 300, 100, 200).Largest, 179, 181);   // 200 mm × 270/300
        Assert.False(ClaudeTools.BedFit(bed, 100, 100, 300).Fits);          // too tall
        Assert.Equal(270, ClaudeTools.BedFit(bed, 100, 100, 300).Largest, 3);
        // Turned a quarter, a model may use the bed the other way round.
        Assert.True(ClaudeTools.BedFit((W: 270, D: 300, H: 270), 300, 250, 100).Fits);
    }

    // ---- S13: better AI figures: a stand, the picture's colours, and the checks ------------------------------------

    /// <summary>A model file of two upright feet (cylinders) side by side, written where a mesh shape can read it.</summary>
    static string Feet(Models models, string name, double radius, double apart, double tall)
    {
        var shape = Model($$"""
            [{"type":"cylinder","from":[{{Inv(-apart)}},0,0],"to":[{{Inv(-apart)}},0,{{Inv(tall)}}],"radius":{{Inv(radius)}}},
             {"type":"cylinder","from":[{{Inv(apart)}},0,0],"to":[{{Inv(apart)}},0,{{Inv(tall)}}],"radius":{{Inv(radius)}}}]
            """, detail: 0.4);
        var stl = models.File(name);
        Sculpt.WriteStl(Sculpt.Build(shape), stl, name);
        return stl.Replace("\\", "/");
    }

    [Fact]
    public void A_figure_on_two_feet_gets_a_peg_in_each_foot()
    {
        using var models = new Models();
        var file = Feet(models, "feet.stl", radius: 6, apart: 12, tall: 20);
        // Twice the height: the feet become 24 mm apart with a radius of 12.
        var m = Model("[{\"type\":\"mesh\",\"file\":\"" + file + "\",\"height\":40,\"stand\":{\"shape\":\"oval\",\"margin\":4}}]", detail: 1.0);
        Assert.Equal(2, m.Joins.Count);
        Assert.Contains(m.PartNames, p => string.Equals(p, "stand", StringComparison.OrdinalIgnoreCase));
        foreach (var j in m.Joins)
        {
            Assert.InRange(j.At.Z, 4.9, 5.1);                                  // on top of the 5 mm plate
            var foot = j.At.X < 0 ? -24.0 : 24.0;
            Assert.InRange(Math.Abs(j.At.X - foot), 0, 3);                      // inside its own foot
            Assert.InRange(j.Size, 3, 12);                                      // at least 3 mm, so 1.4 mm of wall is left
        }
        Assert.NotEqual(m.Joins[0].At.X, m.Joins[1].At.X);
    }

    [Fact]
    public void Four_feet_get_at_most_two_pegs()
    {
        using var models = new Models();
        var four = Model("""
            [{"type":"cylinder","from":[-12,-8,0],"to":[-12,-8,20],"radius":6},
             {"type":"cylinder","from":[12,-8,0],"to":[12,-8,20],"radius":6},
             {"type":"cylinder","from":[-12,8,0],"to":[-12,8,20],"radius":6},
             {"type":"cylinder","from":[12,8,0],"to":[12,8,20],"radius":6}]
            """, detail: 0.5);
        Sculpt.WriteStl(Sculpt.Build(four), models.File("four.stl"), "four");
        var m = Model("[{\"type\":\"mesh\",\"file\":\"" + models.File("four.stl").Replace("\\", "/") + "\",\"height\":40,\"stand\":{\"shape\":\"oval\",\"margin\":5}}]", detail: 1.0);
        // Twice the size: the feet are 24 mm apart across and 16 front to back.
        Assert.Equal(2, m.Joins.Count);
        Assert.True((m.Joins[0].At - m.Joins[1].At).Length >= 10, "the pegs are far enough apart to line up");
    }

    [Fact]
    public void A_foot_too_small_for_a_3_mm_peg_gets_none()
    {
        using var models = new Models();
        // 1.4 mm at half size is 2.8 mm radius, 5.6 mm across when the height doubles: under the 5.8 mm a 3 mm peg needs.
        var file = Feet(models, "slim.stl", radius: 1.4, apart: 0, tall: 20);
        var m = Model("[{\"type\":\"mesh\",\"file\":\"" + file + "\",\"height\":40,\"stand\":{\"shape\":\"round\",\"margin\":3}}]", detail: 1.0);
        Assert.Empty(m.Joins);
        Assert.True(m.StandOnePiece);
    }

    [Fact]
    public void The_stand_is_sized_from_the_figures_ground_shadow()
    {
        using var models = new Models();
        // One foot, and a tail lying along the ground to the right: the plate must reach past the tail.
        var figure = Model("""
            [{"type":"cylinder","from":[0,0,0],"to":[0,0,20],"radius":5},
             {"type":"capsule","from":[0,0,3],"to":[20,0,3],"radius":2}]
            """, detail: 0.4);
        Sculpt.WriteStl(Sculpt.Build(figure), models.File("tail.stl"), "tail");
        var m = Model("[{\"type\":\"mesh\",\"file\":\"" + models.File("tail.stl").Replace("\\", "/") + "\",\"height\":20,\"stand\":{\"shape\":\"oval\",\"margin\":3}}]", detail: 1.0);
        var stand = Sculpt.BuildPart(m, "stand");
        Assert.InRange(stand.Max.X, 22, 27);   // the tail ends at 22, and the plate has 3 mm of margin
        Assert.True(stand.Min.X <= -5, "the foot side is covered too");
    }

    [Fact]
    public void The_stand_letters_are_cut_in_on_a_fine_grid()
    {
        using var models = new Models();
        var file = Feet(models, "letters.stl", radius: 10, apart: 0, tall: 20);
        Sculpt.Model With(bool words) => Model(
            "[{\"type\":\"mesh\",\"file\":\"" + file + "\",\"height\":20,\"stand\":{\"shape\":\"oval\",\"margin\":6" +
            (words ? ",\"words\":\"Fox\"" : "") + "}}]", detail: 0.8);
        var plain = Sculpt.BuildPart(With(false), "stand");
        var m = With(true);
        var worded = Sculpt.BuildPart(m, "stand");
        var front = plain.Min.Y;
        var box = m.WordsBox!.Value;
        // Cut in: the letters' own surface is behind the front face, and nothing stands proud of it.
        var cut = worded.Vertices.Count(v => v.Y > front + 0.1 && v.Y <= box.Max.Y + 0.1
                                             && v.X > box.Min.X && v.X < box.Max.X && v.Z > box.Min.Z && v.Z < box.Max.Z);
        Assert.True(cut > 0, "nothing is cut into the front face");
        Assert.DoesNotContain(worded.Vertices, v => v.Y < front - 0.3);

        // The letters are small, so the stand is built at a finer step than the whole model.
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-words-" + Guid.NewGuid().ToString("N"));
        try
        {
            var made = Sculpt.Make("Worded", m, dir);
            var stand = made.Parts.Single(p => string.Equals(p.Part, "stand", StringComparison.OrdinalIgnoreCase));
            Assert.InRange(stand.Step, 0.1, 0.16);
            Assert.True(made.Step > stand.Step, $"the whole model is at {made.Step:0.00} mm");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Two_joins_of_the_same_kind_warn_once()
    {
        // Two pegs at one narrow neck: the same warning would come twice, and the answer lists it once.
        var m = Model("""
            [{"type":"cylinder","from":[0,0,0],"to":[0,0,30],"radius":15,"part":"body"},
             {"type":"cylinder","from":[0,0,30],"to":[0,0,34],"radius":2,"part":"head"},
             {"type":"join","a":"head","b":"body","at":[0,0,30],"axis":[0,0,1],"size":5},
             {"type":"join","a":"head","b":"body","at":[0,0,30],"axis":[0,0,1],"size":5}]
            """);
        Assert.Single(Sculpt.JoinWarnings(m));
    }

    [Fact]
    public void A_footprint_too_small_for_a_peg_prints_as_one_piece()
    {
        using var models = new Models();
        var file = Feet(models, "post.stl", radius: 0.5, apart: 0, tall: 20);
        var m = Model("[{\"type\":\"mesh\",\"file\":\"" + file + "\",\"height\":40,\"stand\":{\"shape\":\"round\",\"margin\":3}}]", detail: 1.0);
        Assert.Empty(m.Joins);
        Assert.True(m.StandOnePiece);
        Assert.False(m.HasParts);
        Assert.Single(Sculpt.Build(m).Pieces());

        // The same figure with one_piece asked for: also one piece, and it says so.
        var asked = Model("[{\"type\":\"mesh\",\"file\":\"" + file + "\",\"height\":40,\"stand\":{\"shape\":\"round\",\"join\":\"one_piece\"}}]", detail: 1.0);
        Assert.Empty(asked.Joins);
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-stand-" + Guid.NewGuid().ToString("N"));
        try
        {
            var text = Sculpt.Describe(Sculpt.Make("Stand", asked, dir));
            Assert.Contains("one piece", text);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void The_stand_is_the_margin_wider_than_the_footprint()
    {
        using var models = new Models();
        var file = Feet(models, "round.stl", radius: 10, apart: 0, tall: 20);
        var m = Model("[{\"type\":\"mesh\",\"file\":\"" + file + "\",\"height\":20,\"stand\":{\"shape\":\"round\",\"margin\":6,\"height\":5}}]", detail: 1.0);
        var stand = Sculpt.BuildPart(m, "stand");
        Assert.InRange(stand.Max.X - stand.Min.X, 2 * 16 - 2, 2 * 16 + 2);   // a 10 mm foot, 6 mm of margin
        // The figure stands on the plate, not in it.
        var figure = Sculpt.BuildPart(m, m.PartNames.First(p => string.Equals(p, "figure", StringComparison.OrdinalIgnoreCase)));
        Assert.InRange(figure.Min.Z, 4.5, 5.5);
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-stand-" + Guid.NewGuid().ToString("N"));
        try { Assert.Contains("stand", Sculpt.Describe(Sculpt.Make("Fox", m, dir)), StringComparison.OrdinalIgnoreCase); }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_sculpted_figure_keeps_its_pictures_colours()
    {
        using var models = new Models();
        Sculpt.WriteStl(Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,0],"radius":10}]""", detail: 0.4)), models.File("ball.stl"), "ball");
        var picture = models.File("paint.bmp");
        TwoColourBmp(picture);
        // The note model_from_picture writes beside a model: the cut-out picture it was made from.
        File.WriteAllText(models.File("ball.json"), new JsonObject { ["cutout"] = picture }.ToJsonString());

        var m = Model("[{\"type\":\"mesh\",\"file\":\"" + models.File("ball.stl").Replace("\\", "/") + "\",\"height\":20,\"stand\":{\"shape\":\"round\",\"margin\":5}}]", detail: 1.0);
        Assert.EndsWith("paint.bmp", m.Picture);
        var figure = Sculpt.BuildPart(m, m.PicturePart!);
        var slots = Sculpt.PaintFigure(m, figure, out var palette);
        Assert.Equal(2, palette.Count);
        // The front of the ball, left and right of the middle: the picture's own two colours, one each side.
        var left = 0;
        var right = 0;
        for (var t = 0; t < figure.Triangles.Count; t++)
        {
            var tri = figure.Triangles[t];
            var c = (figure.Vertices[tri.A] + figure.Vertices[tri.B] + figure.Vertices[tri.C]) * (1.0 / 3);
            if (c.Y > -6) continue;
            if (c.X < -4) left = slots[t];
            else if (c.X > 4) right = slots[t];
        }
        Assert.NotEqual(0, left);
        Assert.NotEqual(0, right);
        Assert.NotEqual(left, right);

        // The painted project keeps the figure in those colours and the stand in one.
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-picture-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = Sculpt.Make("Painted fox", m, dir);
            Assert.NotNull(r.Painted3mf);
            Assert.Equal(4, r.PaintedColors!.Count);
            Assert.Equal(2, r.Parts.Count);
            Assert.Contains("Painted again", Sculpt.Describe(r));
            using var zip = System.IO.Compression.ZipFile.OpenRead(r.Painted3mf!);
            using var reader = new StreamReader(zip.GetEntry("3D/3dmodel.model")!.Open());
            var xml = reader.ReadToEnd();
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(xml, "<object id=").Count);
            // Filament 1 needs no paint code in the slicer's 3MF, so one colour is painted and the other is plain.
            var painted = System.Text.RegularExpressions.Regex.Matches(xml, "paint_color=\"[0-9A-F]+\"").Count;
            var plain = System.Text.RegularExpressions.Regex.Matches(xml, "<triangle v1").Count - painted;
            Assert.True(painted > 0 && plain > 0, $"the figure is painted in more than one colour ({painted} painted, {plain} plain)");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_leaning_figure_is_reported_as_tipping_over()
    {
        using var models = new Models();
        var lean = Sculpt.Build(Model("""[{"type":"cone","from":[0,0,0],"to":[30,0,40],"radius":6}]""", detail: 0.5));
        Sculpt.WriteStl(lean, models.File("lean.stl"), "lean");
        var m = Model("[{\"type\":\"mesh\",\"file\":\"" + models.File("lean.stl").Replace("\\", "/") + "\",\"height\":40}]", detail: 1.0);
        Assert.Contains(Sculpt.FigureWarnings(m, Sculpt.Build(m)), w => w.Contains("tip"));
    }

    [Fact]
    public void A_thin_fin_is_reported_as_thin()
    {
        using var models = new Models();
        var fin = Sculpt.Build(Model("""[{"type":"box","center":[0,0,20],"size":[20,0.6,40]}]""", detail: 0.2));
        Sculpt.WriteStl(fin, models.File("fin.stl"), "fin");
        var m = Model("[{\"type\":\"mesh\",\"file\":\"" + models.File("fin.stl").Replace("\\", "/") + "\",\"height\":40}]", detail: 0.2);
        var text = string.Join("\n", Sculpt.FigureWarnings(m, Sculpt.Build(m)));
        Assert.Contains("0.6 mm", text);
        Assert.Contains("0.8 mm", text);
    }

    /// <summary>A picture split down the middle: red on the left, blue on the right (a 24-bit BMP).</summary>
    static void TwoColourBmp(string path, int size = 100)
    {
        var line = size * 3 + (4 - size * 3 % 4) % 4;
        var bytes = new byte[54 + line * size];
        bytes[0] = (byte)'B';
        bytes[1] = (byte)'M';
        BitConverter.GetBytes(bytes.Length).CopyTo(bytes, 2);
        BitConverter.GetBytes(54).CopyTo(bytes, 10);
        BitConverter.GetBytes(40).CopyTo(bytes, 14);
        BitConverter.GetBytes(size).CopyTo(bytes, 18);
        BitConverter.GetBytes(size).CopyTo(bytes, 22);
        BitConverter.GetBytes((short)1).CopyTo(bytes, 26);
        BitConverter.GetBytes((short)24).CopyTo(bytes, 28);
        BitConverter.GetBytes(line * size).CopyTo(bytes, 34);
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var at = 54 + y * line + x * 3;
            var red = x < size / 2;
            bytes[at] = red ? (byte)0 : (byte)255;        // blue
            bytes[at + 1] = 0;                            // green
            bytes[at + 2] = red ? (byte)255 : (byte)0;    // red
        }
        File.WriteAllBytes(path, bytes);
    }

    // ---- S14: loose connectors, colour inserts, and laying a part flat ----------------------------------------------

    const string Kit = """
        [{"type":"cylinder","from":[0,0,0],"to":[0,0,20],"radius":12,"part":"body"},
         {"type":"sphere","center":[0,0,26],"radius":10,"part":"head"},
         {"type":"join","a":"head","b":"body","at":[0,0,20],"axis":[0,0,1],"size":8,"join":"connector"}]
        """;

    [Fact]
    public void A_connector_join_makes_a_loose_part_and_sockets_in_both_parts()
    {
        var m = Model(Kit);
        var c = Assert.Single(m.Connectors);
        Assert.Equal(8, c.Width, 0);
        Assert.InRange(c.Height, 10, 18);
        Assert.InRange(c.Into, 10, 20);                                  // sockets at least 10 mm deep
        Assert.DoesNotContain(m.Joins, j => !j.Connector);               // no peg grown on a part
        Assert.Contains(m.PartNames, p => p == c.Part);                  // the connector is a part of its own
        // 0.15 mm a side: just inside the section is empty, 0.2 mm further out is solid, in both parts.
        var body = c.At + c.Axis * -5;
        var head = c.At + c.Axis * 5;
        Assert.True(m.PartField(body + c.Flat * (c.Width / 2 + 0.05), "body") > 0, "the body has no socket");
        Assert.True(m.PartField(head + c.Flat * (c.Width / 2 + 0.05), "head") > 0, "the head has no socket");
        Assert.True(m.PartField(body + c.Flat * (c.Width / 2 + 0.35), "body") < 0, "the body's socket is too big");
        Assert.True(m.PartField(head + c.Flat * (c.Width / 2 + 0.35), "head") < 0, "the head's socket is too big");
        // The loose connector fills the socket, 0.15 mm smaller all round.
        Assert.True(m.PartField(body, c.Part) < 0, "the connector is missing");
        Assert.True(m.PartField(body + c.Flat * (c.Width / 2 + 0.2), c.Part) > 0, "the connector is too big");
    }

    [Fact]
    public void A_kit_lists_a_spare_connector_standing_on_its_end()
    {
        var m = Model(Kit);
        var c = Assert.Single(m.Connectors);
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-kit-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = Sculpt.Make("Kit", m, dir);
            var parts = r.Parts.Select(p => p.Part).ToList();
            Assert.Equal(["body", "head", c.Part, c.Part + " spare"], parts);
            Assert.All(r.Parts, p => Assert.True(File.Exists(p.Stl), $"{p.Part} has no STL"));
            var connector = r.Parts.First(p => p.Part == c.Part);
            // Standing on its end: the length is the height, the keyed section is the footprint.
            Assert.InRange(connector.Size.Z, c.Length - 1, c.Length + 1);
            Assert.InRange(Math.Max(connector.Size.X, connector.Size.Y), c.Height - 1, c.Height + 1);
            Assert.Contains(r.Parts, p => p.Fits == "a socket for a loose connector");
            var text = Sculpt.Describe(r);
            Assert.Contains("a loose connector for the head and the body", text);
            Assert.Contains(" spare", text);
            Assert.Contains("% overhang", text);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void The_kits_ball_head_lies_on_its_join_face()
    {
        // The sphere is cut at the seam (z = 20) where it takes the connector, so it prints on that flat face.
        var m = Model(Kit);
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-kit-head-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = Sculpt.Make("Kit", m, dir);
            var head = r.Parts.Single(p => p.Part == "head");
            Assert.InRange(head.Size.Z, 15, 17);   // 26 + 10 − 20 = 16 mm tall: it stands on its join face
            // 5.5% is the ball's own lower band beside the bed (2.9 mm tall): a sphere cut below its middle cannot do
            // better than that, and the band is short enough to print without support.
            Assert.InRange(head.Overhang, 0, 6);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void An_inset_becomes_its_own_part_with_a_flat_back_and_a_pocket()
    {
        // A box's front face is at y = -10; the eye's middle sits on it, so half the eye shows.
        var m = Model("""
            [{"type":"box","center":[0,0,10],"size":[20,20,20],"part":"body"},
             {"type":"sphere","center":[0,-10,14],"radius":3,"color":2,"inset":true,"name":"eye","part":"body"}]
            """, flat: true);
        Assert.Contains(m.PartNames, p => p == "eye");
        var eye = m.Shapes.Single(s => s.Inset);
        Assert.Equal("body", eye.InsetParent);
        Assert.True(eye.InsetAxis.Y < -0.9, $"the eye faces {eye.InsetAxis.X}, {eye.InsetAxis.Y}, {eye.InsetAxis.Z}");
        // Its own part is the half in front of its middle: flat back at y = -10, so it prints on that face.
        Assert.True(m.PartField(new Sculpt.V(0, -11, 14), "eye") < 0);
        Assert.True(m.PartField(new Sculpt.V(0, -9.5, 14), "eye") > 0, "the eye keeps its back half");
        // The body gets a pocket 0.15 mm bigger a side, and stays solid behind it.
        Assert.True(m.PartField(new Sculpt.V(0, -12, 14), "body") > 0, "the body has no pocket");
        Assert.True(m.PartField(new Sculpt.V(0, -9.5, 14), "body") < 0, "the pocket goes too deep");
        Assert.Equal(2, m.PartColor("eye"));
    }

    [Fact]
    public void A_head_prints_on_its_flat_join_face()
    {
        // A ball head that the seam cuts through: its bottom is flat, so that is where it prints.
        var m = Model("""
            [{"type":"cylinder","from":[0,0,0],"to":[0,0,30],"radius":18,"part":"body"},
             {"type":"sphere","center":[0,0,40],"radius":25,"part":"head"},
             {"type":"join","a":"head","b":"body","at":[0,0,30],"axis":[0,0,1],"size":8,"join":"connector"}]
            """, detail: 1.0);
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-head-" + Guid.NewGuid().ToString("N"));
        try
        {
            var r = Sculpt.Make("Head", m, dir);
            var head = r.Parts.Single(p => p.Part == "head");
            Assert.InRange(head.Overhang, 0, 5);
            Assert.InRange(head.Size.Z, 34, 36);   // standing on its join face: 40 + 25 - 30 = 35 mm tall
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_part_lays_flat_with_the_least_overhang()
    {
        var cube = Cube();
        var lie = Sculpt.Lie(cube);
        Assert.True(lie.Contact > 90, $"the cube lies on {lie.Contact:0} mm²");
        Assert.InRange(lie.Overhang, 0, 0.01);

        var ball = Sculpt.Build(Model("""[{"type":"sphere","center":[0,0,10],"radius":10}]"""));
        // A round part has no face to lie on, so it sits on a facet and the rest hangs over.
        Assert.InRange(Sculpt.Overhang(ball, new Sculpt.V(0, 0, -1)), 10, 20);
        var laid = Sculpt.Lie(ball);
        Assert.True(Sculpt.Overhang(ball, laid.Down) <= Sculpt.Overhang(ball, new Sculpt.V(0, 0, -1)) + 0.5,
            "it found no better way down than the sphere's own");
    }
}
