using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;
using Rgb = ForgeControl.Services.PictureColors.Rgb;
using SMesh = ForgeControl.Services.Sculpt.Mesh;

public class ColourSplitTests
{
    static readonly Rgb White = new(240, 240, 235), Orange = new(230, 110, 30), Dark = new(30, 30, 30);

    static SMesh Capsule(double detail = 0.8, double to = 30, double radius = 10) => Sculpt.Build(Sculpt.Parse(
        (JsonArray)JsonNode.Parse($$"""[{"type":"capsule","from":[0,0,0],"to":[0,0,{{to}}],"radius":{{radius}}}]""")!, 0, false, detail));

    static SMesh Sphere(double radius, double detail = 0.8) => Sculpt.Build(Sculpt.Parse(
        (JsonArray)JsonNode.Parse($$"""[{"type":"sphere","center":[0,0,{{radius}}],"radius":{{radius}}}]""")!, 0, false, detail));

    /// <summary>The colour of each triangle from a test of its middle.</summary>
    static int[] Paint(SMesh mesh, Func<Sculpt.V, int> at)
    {
        var slot = new int[mesh.Triangles.Count];
        for (var t = 0; t < slot.Length; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            slot[t] = at((mesh.Vertices[a] + mesh.Vertices[b] + mesh.Vertices[c]) * (1.0 / 3));
        }
        return slot;
    }

    static SMesh BuildPart(ColourSplit.Plan plan, int part)
    {
        var (lo, hi) = plan.Bounds(part);
        return Sculpt.MeshField(p => plan.PartField(part, p), lo, hi, plan.Step, 2.5);
    }

    [Fact]
    public void The_grid_knows_inside_from_outside_everywhere_and_is_exact_near_the_surface()
    {
        var mesh = Capsule(0.6, 40, 14);
        var plan = ColourSplit.Create(mesh, Paint(mesh, p => p.Z < 20 ? 0 : 1), 2, new ColourSplit.Settings(2));
        for (var k = 0; k < plan.Nz; k++)
        for (var j = 0; j < plan.Ny; j++)
        for (var i = 0; i < plan.Nx; i++)
        {
            var exact = plan.Distance(plan.Lo + new Sculpt.V(i, j, k) * plan.Step);
            var grid = plan.Solid[plan.Index(i, j, k)];
            Assert.Equal(exact < 0, grid < 0);
            Assert.InRange(Math.Abs(grid) - Math.Abs(exact), -1e-4, Math.Abs(exact) < 2 * plan.Step ? 1e-4 : plan.Step);
        }
    }

    [Fact]
    public void Over_the_part_limit_the_small_dots_go_before_a_big_part()
    {
        // A ball with its top in a second colour, and six dots of that colour round its middle.
        var mesh = Sphere(20, 0.7);
        var slot = Paint(mesh, p => p.Z > 30 || Enumerable.Range(0, 6).Any(d =>
            (p - new Sculpt.V(20 * Math.Cos(d * Math.PI / 3), 20 * Math.Sin(d * Math.PI / 3), 20)).Length < 2.5) ? 1 : 0);
        var plan = ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2, 4, 0.6, MaxParts: 3, Painted: true));
        Assert.Equal(3, plan.Parts.Count);
        Assert.Equal(1, plan.Parts[plan.PartAt(new Sculpt.V(0, 0, 38))].Colour);
    }

    [Fact]
    public void A_small_part_stays_when_the_owner_painted_it()
    {
        // The very top of a ball, under 2% of it: a model from a picture gives it up, a painted download keeps it.
        var mesh = Sphere(20, 0.7);
        var slot = Paint(mesh, p => p.Z > 39.4 ? 1 : 0);
        Assert.Single(ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2, 4, 0.6)).Parts);
        Assert.Equal(2, ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2, 4, 0.6, Painted: true)).Parts.Count);
    }

    [Fact]
    public void An_insert_that_takes_in_its_neighbour_becomes_a_whole_part()
    {
        // A dot inside a disc, on top of a ball: over the limit, the dot joins the disc, which was an insert itself.
        var mesh = Sphere(20, 0.5);
        double R(Sculpt.V p) => p.Z < 20 ? 99 : Math.Sqrt(p.X * p.X + p.Y * p.Y);
        var slot = Paint(mesh, p => R(p) < 1.8 ? 2 : R(p) < 3.6 ? 1 : 0);
        var plan = ColourSplit.Create(mesh, slot, 3, new ColourSplit.Settings(3, 4, 0.4, MaxParts: 2, Painted: true));
        Assert.Equal(2, plan.Parts.Count);
        Assert.Contains((2, 1), plan.Joined.Keys);
        for (var p = 0; p < plan.Parts.Count; p++)
        {
            Assert.Equal(plan.Parts[p].Insert, plan.InsertRegion[p] >= 0);
            var made = BuildPart(plan, p);
            Assert.True(made.Volume > plan.Parts[p].Volume * 0.6, $"{plan.Parts[p].Name}: {made.Volume:0} of {plan.Parts[p].Volume:0} mmÂ³");
        }
    }

    [Fact]
    public void A_lopsided_model_keeps_its_far_end_also_when_the_tip_is_joined_into_its_neighbour()
    {
        // A ball with a long arm: the middle of its mass is far from the middle of its box.
        var mesh = Sculpt.Build(Sculpt.Parse((JsonArray)JsonNode.Parse("""
            [{"type":"sphere","center":[0,0,20],"radius":20},{"type":"capsule","from":[0,10,30],"to":[0,60,60],"radius":4}]
            """)!, 0, false, 0.8));
        // The arm's tip has the bottom's colour and is too small for a part of its own, so it joins the arm.
        var slot = Paint(mesh, p => p.Y > 54 || p.Z < 20 ? 0 : 1);
        var plan = ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2));
        Assert.Equal(2, plan.Parts.Count);
        Assert.Equal(1, plan.Joined.Values.Sum());

        var made = Enumerable.Range(0, plan.Parts.Count).Select(p => BuildPart(plan, p)).ToList();
        Assert.InRange(made.Max(m => m.Max.Y), mesh.Max.Y - 0.5, mesh.Max.Y + 0.5);
        Assert.InRange(made.Max(m => m.Max.Z), mesh.Max.Z - 0.5, mesh.Max.Z + 0.5);
        Assert.InRange(made.Min(m => m.Min.Z), mesh.Min.Z - 0.5, mesh.Min.Z + 0.5);
        Assert.InRange(made.Sum(m => m.Volume), mesh.Volume * 0.95, mesh.Volume * 1.01);
    }

    [Fact]
    public void A_capsule_painted_in_two_colours_comes_apart_with_a_peg_and_a_gap()
    {
        var mesh = Capsule();
        var slot = Paint(mesh, p => p.Z > 15 ? 1 : 2);
        var plan = ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2, 4, 0.6));

        Assert.Equal(2, plan.Parts.Count);
        Assert.All(plan.Parts, p => Assert.Single(p.Regions));
        Assert.Equal(2, plan.Parts.Select(p => p.Colour).Distinct().Count());
        Assert.InRange(plan.Joints.Count, 1, 2);   // a second peg when the face is long enough
        var joint = plan.Joints[0];
        Assert.NotEqual(joint.A, joint.B);

        // Each part is one closed piece, and together they are the capsule, less only the thin gap.
        var a = BuildPart(plan, joint.A);
        var b = BuildPart(plan, joint.B);
        Assert.Single(a.Pieces());
        Assert.Single(b.Pieces());
        Assert.InRange((a.Volume + b.Volume) / mesh.Volume, 0.98, 1.0);

        // The peg fills the bigger part there, and the socket is a hole in the smaller.
        var at = joint.Join.At;
        var axis = joint.Join.Axis;
        Assert.True(plan.PartField(joint.B, at + axis * -0.3) < 0, "the peg is not in the part it grows from");
        Assert.True(plan.PartField(joint.A, at + axis * 0.5) > 0, "there is no socket in the other part");

        // The gap: the two faces are 0.3 mm apart, 0.15 a side, away from the peg.
        var seam = new Sculpt.V(10, 0, 15);
        foreach (var angle in new[] { 0, Math.PI / 2, Math.PI, 3 * Math.PI / 2 })
        {
            seam = new Sculpt.V(10 * Math.Cos(angle), 10 * Math.Sin(angle), 15);
            if (plan.Joints.All(j => (j.Join.At - seam).Length > 6)) break;
        }
        var inside = seam * 0.7;
        double Top(double z) => plan.PartField(plan.Parts.FindIndex(p => p.Colour == 1), new Sculpt.V(inside.X, inside.Y, z));
        double Bottom(double z) => plan.PartField(plan.Parts.FindIndex(p => p.Colour == 2), new Sculpt.V(inside.X, inside.Y, z));
        var topFace = Cross(Top, 14, 16);
        var bottomFace = Cross(Bottom, 14, 16);
        Assert.InRange(topFace - bottomFace, 0.18, 0.45);

        // Both lie flat, one on a flat face: each is turned, put on the bed and centred.
        foreach (var part in new[] { joint.A, joint.B })
        {
            var made = BuildPart(plan, part);
            var down = Sculpt.Lie(made, plan.Seams(part)).Down;
            var lay = Sculpt.Place(made, down, Sculpt.MoveFor(made, down));
            Assert.InRange(lay.Min.Z, -0.01, 0.01);
            Assert.True(Sculpt.Contact(lay, new Sculpt.V(0, 0, -1)) > 1, "no flat face on the bed");
        }
    }

    /// <summary>Where a field crosses 0 between two heights (the face between two parts).</summary>
    static double Cross(Func<double, double> f, double lo, double hi)
    {
        var a = f(lo);
        var b = f(hi);
        Assert.True(a * b < 0, "the field doesn't cross 0 here");
        for (var i = 0; i < 40; i++)
        {
            var mid = (lo + hi) / 2;
            var v = f(mid);
            if (v * a > 0) { lo = mid; a = v; } else { hi = mid; }
        }
        return (lo + hi) / 2;
    }

    [Fact]
    public void A_40_mm_figure_gets_the_small_peg()
    {
        var mesh = Capsule(to: 20);   // 40 mm tall with its caps
        var slot = Paint(mesh, p => p.Z > 10 ? 1 : 2);
        var plan = ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2, 4, 0.6));

        Assert.Equal(40, plan.Height, 1);
        Assert.Equal(2, plan.PegSizeMm);
        Assert.NotEmpty(plan.Joints);
        Assert.All(plan.Joints, j => Assert.Equal(2, j.Join.Size));
    }

    [Fact]
    public void A_narrow_tall_figure_names_the_height_where_every_join_gets_a_peg()
    {
        var mesh = Capsule(to: 100, radius: 3);   // 106 mm tall, 6 mm across: too thin for the 3 mm peg
        var slot = Paint(mesh, p => p.Z > 50 ? 1 : 2);
        var plan = ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2, 4, 0.8));

        Assert.Equal(2, plan.Parts.Count);
        Assert.Equal(3, plan.PegSizeMm);
        Assert.All(plan.Parts, p => Assert.NotNull(p.GlueWith));
        Assert.NotNull(plan.PegHeightMm);
        Assert.True(plan.PegHeightMm > plan.Height, "the height that pegs every join must be above this model");

        var need = Math.Ceiling(plan.PegHeightMm!.Value / 5) * 5;
        var made = new ColourSplit.Made("", [], [], plan.Warnings, "", "", [], 1, plan.TotalVolume,
            new Sculpt.V(6, 6, plan.Height), plan.PegSizeMm, need);
        Assert.Contains($"At {need:0} mm tall every join gets a peg", ColourSplit.Describe(made, [White, Orange]));
    }

    [Fact]
    public void A_small_patch_on_the_back_does_not_become_a_part()
    {
        var mesh = Sphere(20);
        var settings = new ColourSplit.Settings(2, 4, 0.7);
        // The same small cap on the back (+Y, away from the picture) and on the front (-Y).
        var back = new Sculpt.V(0, 20, 20);
        var front = new Sculpt.V(0, -20, 20);
        var fromBack = ColourSplit.Create(mesh, Paint(mesh, p => (p - back).Length < 3.2 ? 2 : 1), 2, settings);
        Assert.Single(fromBack.Parts);
        var fromFront = ColourSplit.Create(mesh, Paint(mesh, p => (p - front).Length < 3.2 ? 2 : 1), 2, settings);
        Assert.Equal(2, fromFront.Parts.Count);
    }

    [Fact]
    public void A_small_dark_dot_becomes_an_insert_in_a_pocket()
    {
        var mesh = Sphere(15);
        var dot = new Sculpt.V(0, -15, 15);
        var slot = Paint(mesh, p => (p - dot).Length < 2.5 ? 2 : 1);
        var plan = ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2, 4, 0.6));

        Assert.Equal(2, plan.Parts.Count);
        var insert = Assert.Single(plan.Parts, p => p.Insert);
        var body = plan.Parts.FindIndex(p => !p.Insert);
        Assert.Equal(body, insert.Parent);
        Assert.Equal(2, insert.Colour);

        // Just under the dot: the body has a pocket there, and the insert fills it.
        var under = dot + new Sculpt.V(0, 0.8, 0);
        Assert.True(plan.PartField(body, under) > 0, "the body has no pocket for the insert");
        Assert.True(plan.PartField(plan.Parts.IndexOf(insert), under) < 0, "the insert is not there");
    }

    [Fact]
    public void A_stripe_too_thin_to_print_merges_into_its_neighbour()
    {
        var mesh = Sphere(15);
        var slot = Paint(mesh, p => Math.Abs(p.Z - 15) < 0.4 ? 2 : 1);
        var plan = ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2, 4, 0.6));
        Assert.DoesNotContain(plan.Parts, p => p.Colour == 2);
        Assert.All(plan.Parts, p => Assert.Equal(1, p.Colour));
    }

    [Fact]
    public void Twenty_tiny_colours_merge_down_to_twelve_parts_or_fewer()
    {
        var mesh = Sphere(20);
        var dots = Enumerable.Range(0, 20).Select(i =>
        {
            var a = i * 2.39996;
            var z = -1 + 2.0 * i / 19;
            var r = Math.Sqrt(Math.Max(0, 1 - z * z));
            return new Sculpt.V(20 * r * Math.Cos(a), 20 * r * Math.Sin(a), 20 + 20 * z);
        }).ToList();
        var slot = Paint(mesh, p => dots.Any(d => (d - p).Length < 2.2) ? 2 : 1);
        var plan = ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2, 4, 0.6));
        Assert.InRange(plan.Parts.Count, 1, 12);
        Assert.Contains(plan.Parts, p => !p.Insert);
    }

    [Fact]
    public void Each_plate_holds_one_colour_and_the_pictures_and_stls_are_made()
    {
        var mesh = Sphere(12, 0.9);
        var slot = Paint(mesh, p => p.Z > 18 ? 3 : p.Z > 12 ? 2 : 1);
        var dir = Path.Combine(Path.GetTempPath(), "colour-split-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var made = ColourSplit.Make("bands", mesh, slot, [White, Orange, Dark], new ColourSplit.Settings(3, 4, 0.7), dir);
            Assert.True(made.Parts.Count >= 2);
            Assert.Equal(3, made.Plates.Count);
            foreach (var (colour, names) in made.Plates)
            {
                Assert.NotEmpty(names);
                Assert.All(names, n => Assert.Equal(colour, made.Parts.First(p => p.Name == n).Colour));
            }
            Assert.All(made.Parts, p => Assert.True(File.Exists(p.Stl)));
            Assert.True(File.Exists(made.AssembledPng));
            Assert.True(File.Exists(made.PartsPng));
            Assert.Equal(made.Plates.Count, made.PlatePngs.Count);
            Assert.Contains("0.15 mm gap", ColourSplit.Describe(made, [White, Orange, Dark]));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { /* the test's own folder */ }
        }
    }
}
