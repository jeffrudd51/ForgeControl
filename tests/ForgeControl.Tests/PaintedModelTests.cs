using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;
using static ForgeControl.Services.Sculpt;
using SMesh = ForgeControl.Services.Sculpt.Mesh;
using Rgb = ForgeControl.Services.PictureColors.Rgb;

[Collection("settings files")]
public class PaintedModelTests
{
    static readonly Rgb White = new(240, 240, 235), Orange = new(230, 110, 30), Dark = new(30, 30, 30);

    static string TempDir(string tag)
    {
        var d = Path.Combine(Path.GetTempPath(), $"painted-{tag}-{Guid.NewGuid().ToString("N")[..8]}");
        Directory.CreateDirectory(d);
        return d;
    }

    // ---- paint code helpers ---------------------------------------------------------------------------------------

    sealed record PNode(int Kind, int Side, int State, PNode[] Children)
    {
        public static PNode S(int state) => new(0, 0, state, []);
        public static PNode Split(int kind, int side, params PNode[] children) => new(kind, side, 0, children);
    }

    /// <summary>Builds the code string the way the decoder reads it: hex digits read from the last to the first.</summary>
    static string Code(PNode node)
    {
        var read = new List<int>();
        void Emit(PNode n)
        {
            if (n.Kind == 0)
            {
                var s = n.State;
                if (s <= 2) read.Add(s << 2);
                else if (s <= 17) { read.Add(3 << 2); read.Add(s - 3); }
                else { read.Add(3 << 2); read.Add(15); read.Add(s - 18); }
                return;
            }
            read.Add((n.Side << 2) | n.Kind);
            for (var i = n.Children.Length - 1; i >= 0; i--) Emit(n.Children[i]);
        }
        Emit(node);
        read.Reverse();
        return string.Concat(read.Select(d => d.ToString("X")));
    }

    // ---- mesh and 3mf helpers -------------------------------------------------------------------------------------

    static SMesh Cube(double s = 10)
    {
        var m = new SMesh();
        V[] v = [new(0, 0, 0), new(s, 0, 0), new(s, s, 0), new(0, s, 0), new(0, 0, s), new(s, 0, s), new(s, s, s), new(0, s, s)];
        m.Vertices.AddRange(v);
        int[][] tris = [[0, 2, 1], [0, 3, 2], [4, 5, 6], [4, 6, 7], [0, 1, 5], [0, 5, 4], [2, 3, 7], [2, 7, 6], [0, 4, 7], [0, 7, 3], [1, 2, 6], [1, 6, 5]];
        foreach (var t in tris) m.Triangles.Add((t[0], t[1], t[2]));
        return m;
    }

    static SMesh Sphere(double radius, double detail = 0.8) => Sculpt.Build(Sculpt.Parse(
        (JsonArray)JsonNode.Parse($$"""[{"type":"sphere","center":[0,0,{{radius}}],"radius":{{radius}}}]""")!, 0, false, detail));

    static int[] Paint(SMesh mesh, Func<V, int> at)
    {
        var slot = new int[mesh.Triangles.Count];
        for (var t = 0; t < slot.Length; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            slot[t] = at((mesh.Vertices[a] + mesh.Vertices[b] + mesh.Vertices[c]) * (1.0 / 3));
        }
        return slot;
    }

    static TriMesh Tri(SMesh m)
    {
        var t = new TriMesh();
        foreach (var v in m.Vertices) t.V.Add([v.X, v.Y, v.Z]);
        foreach (var (a, b, c) in m.Triangles) t.T.Add([a, b, c]);
        return t;
    }

    static void Write3mf(string path, SMesh mesh, string?[]? codes = null, string? settings = null, string? transform = null,
                         string? projectConfig = null, string? unit = "millimeter", string? itemsXml = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (File.Exists(path)) File.Delete(path);
        using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
        void Text(string entry, string text)
        {
            using var w = new StreamWriter(zip.CreateEntry(entry, CompressionLevel.Fastest).Open(), new UTF8Encoding(false));
            w.Write(text);
        }
        var inv = CultureInfo.InvariantCulture;
        var sb = new StringBuilder();
        sb.Append("<?xml version=\"1.0\" encoding=\"UTF-8\"?><model unit=\"").Append(unit ?? "millimeter")
          .Append("\" xmlns=\"http://schemas.microsoft.com/3dmanufacturing/core/2015/02\"><resources><object id=\"1\" type=\"model\"><mesh><vertices>");
        foreach (var v in mesh.Vertices)
            sb.Append($"<vertex x=\"{v.X.ToString("0.#####", inv)}\" y=\"{v.Y.ToString("0.#####", inv)}\" z=\"{v.Z.ToString("0.#####", inv)}\"/>");
        sb.Append("</vertices><triangles>");
        for (var t = 0; t < mesh.Triangles.Count; t++)
        {
            var (a, b, c) = mesh.Triangles[t];
            var code = codes != null && t < codes.Length ? codes[t] : null;
            sb.Append($"<triangle v1=\"{a}\" v2=\"{b}\" v3=\"{c}\"" + (string.IsNullOrEmpty(code) ? "" : $" paint_color=\"{code}\"") + "/>");
        }
        sb.Append("</triangles></mesh></object></resources><build>");
        sb.Append(itemsXml ?? $"<item objectid=\"1\"{(transform != null ? $" transform=\"{transform}\"" : "")}/>");
        sb.Append("</build></model>");
        Text("3D/3dmodel.model", sb.ToString());
        if (settings != null) Text("Metadata/model_settings.config", settings);
        if (projectConfig != null) Text("Metadata/project_settings.config", projectConfig);
        Text("[Content_Types].xml",
            "<?xml version=\"1.0\" encoding=\"UTF-8\"?><Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\"><Default Extension=\"model\" ContentType=\"application/vnd.ms-package.3dmanufacturing-3dmodel+xml\"/></Types>");
    }

    // ---- the code -------------------------------------------------------------------------------------------------

    [Fact]
    public void Paint_codes_decode_to_filaments_and_split_corners()
    {
        var a = new V(0, 0, 0);
        var b = new V(10, 0, 0);
        var c = new V(0, 10, 0);
        List<(V A, V B, V C, int Filament)> S(string code, int own = 1)
        {
            var r = PaintedModel.SplitTriangle(a, b, c, code, own, out var bad);
            Assert.False(bad, $"code {code} was read as broken");
            return r;
        }
        static void Same(V p, V q) => Assert.True((p - q).Length < 1e-9, $"expected {q}, got {p}");

        Assert.Equal(2, Assert.Single(S("8")).Filament);
        Assert.Equal(3, Assert.Single(S("0C")).Filament);
        Assert.Equal(4, Assert.Single(S("1C")).Filament);
        Assert.Equal(18, Assert.Single(S("0FC")).Filament);
        Assert.Equal(7, Assert.Single(S("0", 7)).Filament);   // state 0 = the part's own filament

        // "480C1C3": a 3-side split (s = 0), four children in filaments 1, 2, 3, 4 in the order the spec gives.
        var four = S("480C1C3");
        Assert.Equal([1, 2, 3, 4], four.Select(x => x.Filament).ToArray());
        var midAB = (a + b) * 0.5;
        var midBC = (b + c) * 0.5;
        var midCA = (c + a) * 0.5;
        Same(a, four[0].A); Same(midAB, four[0].B); Same(midCA, four[0].C);
        Same(midAB, four[1].A); Same(b, four[1].B); Same(midBC, four[1].C);
        Same(midBC, four[2].A); Same(c, four[2].B); Same(midCA, four[2].C);
        Same(midAB, four[3].A); Same(midBC, four[3].B); Same(midCA, four[3].C);

        // A 1-side split with s = 1: A = b, B = c, C = a; the split side is BC (between c and a).
        var one = S(Code(PNode.Split(1, 1, PNode.S(2), PNode.S(3))));
        Assert.Equal([2, 3], one.Select(x => x.Filament).ToArray());
        var oneBC = (c + a) * 0.5;
        Same(b, one[0].A); Same(c, one[0].B); Same(oneBC, one[0].C);
        Same(oneBC, one[1].A); Same(a, one[1].B); Same(b, one[1].C);

        // A 2-side split with s = 1: A = b, B = c, C = a; mid AB is on b-c, mid CA is on a-b.
        var two = S(Code(PNode.Split(2, 1, PNode.S(1), PNode.S(2), PNode.S(3))));
        Assert.Equal([1, 2, 3], two.Select(x => x.Filament).ToArray());
        var twoAB = (b + c) * 0.5;
        var twoCA = (a + b) * 0.5;
        Same(b, two[0].A); Same(twoAB, two[0].B); Same(twoCA, two[0].C);
        Same(twoAB, two[1].A); Same(c, two[1].B); Same(twoCA, two[1].C);
        Same(c, two[2].A); Same(a, two[2].B); Same(twoCA, two[2].C);

        // A nested split: the first child splits again; children follow last one first.
        var nested = S(Code(PNode.Split(1, 1, PNode.Split(1, 0, PNode.S(3), PNode.S(2)), PNode.S(1))));
        Assert.Equal([3, 2, 1], nested.Select(x => x.Filament).ToArray());
    }

    [Fact]
    public void Broken_codes_fall_back_to_the_part_filament_and_are_counted()
    {
        var a = new V(0, 0, 0);
        var b = new V(10, 0, 0);
        var c = new V(0, 10, 0);

        // Runs out (a 1-side split with no children), s = 3 on a 1-side split, and digits left over.
        foreach (var badCode in new[] { "1", "D", "88", "5" })
        {
            var r = PaintedModel.SplitTriangle(a, b, c, badCode, 4, out var unreadable);
            Assert.True(unreadable, $"{badCode} should be unreadable");
            var only = Assert.Single(r);
            Assert.Equal(4, only.Filament);
            Assert.Equal(a, only.A);
            Assert.Equal(b, only.B);
            Assert.Equal(c, only.C);
        }

        var dir = TempDir("broken");
        try
        {
            var cube = Cube();
            var codes = Enumerable.Repeat<string?>("8", cube.Triangles.Count).ToArray();
            codes[0] = "1";
            codes[3] = "D";
            codes[6] = "88";
            var file = Path.Combine(dir, "broken.3mf");
            Write3mf(file, cube, codes);
            var painted = PaintedModel.Read(file, "1");
            Assert.Equal(3, painted.Unreadable);
            Assert.Equal(2, painted.Mesh.Triangles.Count / 6);
            Assert.Equal([1, 2], painted.SourceFilaments);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void State_0_takes_the_part_extruder_from_model_settings()
    {
        var dir = TempDir("own");
        try
        {
            var cube = Cube();
            var codes = Enumerable.Repeat<string?>("8", cube.Triangles.Count).ToArray();
            codes[0] = "0";
            const string settings = "<config><object id=\"1\"><metadata key=\"name\" value=\"cube\"/><part id=\"1\" subtype=\"normal_part\"><metadata key=\"name\" value=\"cube\"/><metadata key=\"extruder\" value=\"3\"/></part></object></config>";
            const string cfg = "{\"filament_colour\":[\"#FF0000\",\"#00FF00\",\"#0000FF\"]}";
            var file = Path.Combine(dir, "own.3mf");
            Write3mf(file, cube, codes, settings: settings, projectConfig: cfg);
            var painted = PaintedModel.Read(file, "1");
            Assert.Equal([2, 3], painted.SourceFilaments);   // filament 1 is not used
            Assert.Equal(2, painted.Slot[0]);                // state 0 → filament 3, renumbered to 2
            Assert.Equal("#0000FF", painted.Colours[1].Hex); // colour of original filament 3
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void A_part_extruder_of_0_means_the_objects_extruder()
    {
        var dir = TempDir("own0");
        try
        {
            var cube = Cube();
            var codes = Enumerable.Repeat<string?>("8", cube.Triangles.Count).ToArray();
            codes[0] = null;
            const string settings = "<config><object id=\"1\"><metadata key=\"name\" value=\"cube\"/><metadata key=\"extruder\" value=\"3\"/><part id=\"1\" subtype=\"normal_part\"><metadata key=\"extruder\" value=\"0\"/></part></object></config>";
            var file = Path.Combine(dir, "own0.3mf");
            Write3mf(file, cube, codes, settings: settings);
            Assert.Equal([2, 3], PaintedModel.Read(file, "1").SourceFilaments);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Two_surfaces_touching_along_an_edge_are_not_a_hole()
    {
        var dir = TempDir("touch");
        try
        {
            // Two cubes that share one upright edge: four triangles on it, and no hole anywhere.
            var both = Cube();
            var second = Cube();
            var at = new int[8];
            for (var i = 0; i < 8; i++)
            {
                var v = second.Vertices[i] + new V(10, 10, 0);
                at[i] = both.Vertices.FindIndex(x => (x - v).Length < 1e-9);
                if (at[i] < 0) { at[i] = both.Vertices.Count; both.Vertices.Add(v); }
            }
            foreach (var (a, b, c) in second.Triangles) both.Triangles.Add((at[a], at[b], at[c]));
            Assert.Equal(14, both.Vertices.Count);
            Assert.False(MeshSplit.IsClosed(Tri(both)));
            Assert.True(MeshSplit.HasNoHoles(Tri(both)));

            var codes = Enumerable.Range(0, 24).Select(t => (string?)(t < 12 ? "4" : "8")).ToArray();
            var file = Path.Combine(dir, "touch.3mf");
            Write3mf(file, both, codes);
            Assert.Equal(2000, PaintedModel.Read(file, "1").Mesh.Volume, 3);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void The_window_says_one_joined_patch_as_well_as_several()
    {
        var one = ColourSplit.JoinedSentence(1, "yellow", "blue");
        var three = ColourSplit.JoinedSentence(3, "orange", "black");
        Assert.Equal([one, three], ColourSplit.JoinedLines(["The eye has no room for a peg at the join with the body: glue those two.", one, three]));
    }

    // ---- meeting triangles, mirror, volume ------------------------------------------------------------------------

    [Fact]
    public void A_cube_with_a_triangle_split_three_levels_deep_is_closed_with_the_same_volume_and_no_midpoint_left_on_an_edge()
    {
        var dir = TempDir("deep");
        try
        {
            var deep = PNode.Split(1, 0,
                PNode.Split(1, 0, PNode.Split(1, 0, PNode.S(2), PNode.S(3)), PNode.S(2)),
                PNode.S(1));
            var codes = Enumerable.Repeat<string?>("8", 12).ToArray();
            codes[0] = Code(deep);
            var file = Path.Combine(dir, "deep.3mf");
            Write3mf(file, Cube(), codes);
            var painted = PaintedModel.Read(file, "1");

            Assert.True(MeshSplit.IsClosed(Tri(painted.Mesh)), "the split cube is not closed");
            Assert.Equal(1000.0, painted.Mesh.Volume, 3);
            AssertMidpointFree(painted.Mesh);
            Assert.True(painted.Mesh.Triangles.Count > 12);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    static void AssertMidpointFree(SMesh mesh)
    {
        var v = mesh.Vertices;
        foreach (var (a, b, c) in mesh.Triangles)
        {
            foreach (var (u, w) in new[] { (a, b), (b, c), (c, a) })
            {
                var p = v[u];
                var q = v[w];
                var d = q - p;
                var len2 = d.Dot(d);
                if (len2 < 1e-18) continue;
                for (var k = 0; k < v.Count; k++)
                {
                    if (k == u || k == w) continue;
                    var rel = v[k] - p;
                    var t = rel.Dot(d) / len2;
                    if (t <= 1e-4 || t >= 1 - 1e-4) continue;
                    var off = (rel - d * t).Length;
                    Assert.True(off > 1e-4, $"vertex {k} sits in the middle of edge {u}-{w} (off {off})");
                }
            }
        }
    }

    [Fact]
    public void The_same_split_through_a_mirrored_transform_is_closed_and_faces_outwards()
    {
        var dir = TempDir("mirror");
        try
        {
            var deep = PNode.Split(1, 0,
                PNode.Split(1, 0, PNode.Split(1, 0, PNode.S(2), PNode.S(3)), PNode.S(2)),
                PNode.S(1));
            var codes = Enumerable.Repeat<string?>("8", 12).ToArray();
            codes[0] = Code(deep);
            var file = Path.Combine(dir, "mirror.3mf");
            Write3mf(file, Cube(), codes, transform: "-1 0 0 0 1 0 0 0 1 0 0 0");
            var painted = PaintedModel.Read(file, "1");

            Assert.True(MeshSplit.IsClosed(Tri(painted.Mesh)), "the mirrored split cube is not closed");
            Assert.Equal(1000.0, painted.Mesh.Volume, 3);   // positive: the faces point outwards
            AssertMidpointFree(painted.Mesh);

            var centre = new V(-5, 5, 5);
            foreach (var (a, b, c) in painted.Mesh.Triangles)
            {
                var (pa, pb, pc) = (painted.Mesh.Vertices[a], painted.Mesh.Vertices[b], painted.Mesh.Vertices[c]);
                var n = (pb - pa).Cross(pc - pa);
                var mid = (pa + pb + pc) * (1.0 / 3);
                Assert.True(n.Dot(mid - centre) > 0, "a mirrored triangle faces inwards");
            }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ---- a ball painted in two halves and a small third colour ------------------------------------------------

    [Fact]
    public void A_ball_painted_in_two_halves_and_a_small_third_colour_reads_back_and_splits_into_closed_parts_with_pegs()
    {
        var dir = TempDir("ball");
        try
        {
            var mesh = Sphere(15, 0.8);
            var dot = new V(0, -15, 15);
            var slot = Paint(mesh, p => (p - dot).Length < 2.5 ? 3 : p.Z > 15 ? 1 : 2);
            var file = Path.Combine(dir, "ball.3mf");
            PictureColors.Write3mf(mesh, slot, file, "ball");
            var painted = PaintedModel.Read(file, "1");

            Assert.Equal(slot, painted.Slot);
            Assert.Equal(mesh.Triangles.Count, painted.Mesh.Triangles.Count);
            Assert.Equal(0, painted.Unreadable);

            var plan = ColourSplit.Create(painted.Mesh, painted.Slot, 3, new ColourSplit.Settings(3, 4, 0.6));
            Assert.True(plan.Parts.Count(p => p.Alive) >= 2);
            var total = 0.0;
            for (var p = 0; p < plan.Parts.Count; p++)
            {
                var (lo, hi) = plan.Bounds(p);
                var pm = MeshField(x => plan.PartField(p, x), lo, hi, plan.Step, 2.2);
                Assert.True(MeshSplit.IsClosed(Tri(pm)), $"part {p} ({plan.Parts[p].Name}) is not closed");
                Assert.Single(pm.Pieces());
                total += pm.Volume;
            }
            // The parts are the model less only the thin gap at the seams (and the small pocket for the insert).
            Assert.InRange(total / painted.Mesh.Volume, 0.93, 1.0);

            Assert.NotEmpty(plan.Joints);
            var j = plan.Joints[0];
            Assert.NotEqual(j.A, j.B);
            Assert.True(plan.PartField(j.A, j.Join.At + j.Join.Axis * 0.5) > 0, "no socket in the smaller part");
            Assert.True(plan.PartField(j.B, j.Join.At - j.Join.Axis * 0.3) < 0, "no peg in the bigger part");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ---- each "no" has its own sentence ---------------------------------------------------------------------------

    [Fact]
    public void Each_way_of_saying_no_has_its_own_sentence()
    {
        var dir = TempDir("no");
        try
        {
            var cube = Cube();
            // Not painted at all.
            var plain = Path.Combine(dir, "plain.3mf");
            Write3mf(plain, cube);
            Assert.Equal(PaintedModel.NotPaintedSentence, Assert.Throws<InvalidOperationException>(() => PaintedModel.Read(plain, "1")).Message);

            // Painted, but only one colour is used.
            var one = Path.Combine(dir, "one.3mf");
            Write3mf(one, cube, Enumerable.Repeat<string?>("8", 12).ToArray());
            Assert.Equal(PaintedModel.NotPaintedSentence, Assert.Throws<InvalidOperationException>(() => PaintedModel.Read(one, "1")).Message);

            // Not closed: a cube without one triangle.
            var open = new SMesh();
            open.Vertices.AddRange(cube.Vertices);
            for (var t = 0; t < cube.Triangles.Count - 1; t++) open.Triangles.Add(cube.Triangles[t]);
            var holes = Path.Combine(dir, "holes.3mf");
            var openCodes = Enumerable.Repeat<string?>("8", open.Triangles.Count).ToArray();
            openCodes[1] = "0C";
            Write3mf(holes, open, openCodes);
            Assert.Equal(PaintedModel.HolesSentence, Assert.Throws<InvalidOperationException>(() => PaintedModel.Read(holes, "1")).Message);

            // Several parts: two <part> entries in model_settings.config.
            const string twoParts = "<config><object id=\"1\"><metadata key=\"name\" value=\"cube\"/><part id=\"1\" subtype=\"normal_part\"><metadata key=\"name\" value=\"cube\"/><metadata key=\"extruder\" value=\"1\"/></part><part id=\"2\" subtype=\"normal_part\"><metadata key=\"name\" value=\"cube\"/><metadata key=\"extruder\" value=\"2\"/></part></object></config>";
            var several = Path.Combine(dir, "several.3mf");
            var two = Enumerable.Repeat<string?>("8", 12).ToArray();
            two[1] = "0C";
            Write3mf(several, cube, two, settings: twoParts);
            Assert.Equal(PaintedModel.SeveralPartsSentence, Assert.Throws<InvalidOperationException>(() => PaintedModel.Read(several, "1")).Message);

            // Over the triangle limit (a small limit here so the test stays quick).
            var limit = Path.Combine(dir, "limit.3mf");
            Write3mf(limit, cube, two);
            Assert.Equal(PaintedModel.TooManySentence, Assert.Throws<InvalidOperationException>(() => PaintedModel.Read(limit, "1", maxTriangles: 5)).Message);

            Assert.Equal(4, new[]
            {
                PaintedModel.NotPaintedSentence, PaintedModel.HolesSentence, PaintedModel.SeveralPartsSentence, PaintedModel.TooManySentence,
            }.Distinct().Count());
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Look_tells_the_window_when_it_can_split_and_when_it_cannot()
    {
        var dir = TempDir("look");
        try
        {
            var cube = Cube();
            var two = Enumerable.Repeat<string?>("8", 12).ToArray();
            two[0] = "0C";
            var ok = Path.Combine(dir, "ok.3mf");
            Write3mf(ok, cube, two);
            var look = PaintedModel.Look(ok);
            Assert.True(look.CanSplit);
            Assert.Equal(1, look.Objects);
            Assert.Equal(2, look.Colours);
            Assert.Equal("1", look.ObjectId);

            var one = Path.Combine(dir, "one.3mf");
            Write3mf(one, cube, Enumerable.Repeat<string?>("8", 12).ToArray());
            var oneLook = PaintedModel.Look(one);
            Assert.False(oneLook.CanSplit);
            Assert.Equal(PaintedModel.NotPaintedSentence, oneLook.Reason);

            var many = Path.Combine(dir, "many.3mf");
            Write3mf(many, cube, two, itemsXml: "<item objectid=\"1\"/><item objectid=\"1\"/>");
            var manyLook = PaintedModel.Look(many);
            Assert.False(manyLook.CanSplit);
            Assert.Equal(2, manyLook.Objects);
            Assert.Contains("2 objects", manyLook.Reason);

            Assert.False(PaintedModel.Look(plainPath(dir, cube)).CanSplit);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }

        static string plainPath(string dir, SMesh cube)
        {
            var p = Path.Combine(dir, "plain.3mf");
            Write3mf(p, cube);
            return p;
        }
    }

    [Fact]
    public void Too_many_colour_patches_says_it_is_too_finely_painted_and_suggests_printing_it_as_it_is()
    {
        var many = new SMesh();
        var slots = new int[601];
        for (var i = 0; i < slots.Length; i++)
        {
            var b = many.Vertices.Count;
            many.Vertices.Add(new V(i * 2, 0, 0));
            many.Vertices.Add(new V(i * 2 + 0.9, 0, 0));
            many.Vertices.Add(new V(i * 2, 0.9, 0));
            many.Triangles.Add((b, b + 1, b + 2));
            slots[i] = i % 2 == 0 ? 1 : 2;
        }
        var ex = Assert.Throws<InvalidOperationException>(() => ColourSplit.Create(many, slots, 2, new ColourSplit.Settings(2, 4, 0.6)));
        Assert.Contains("too finely painted to split", ex.Message);
        Assert.Contains("Print it as it is", ex.Message);
    }

    // ---- joined colours are counted and said ----------------------------------------------------------------------

    [Fact]
    public void Small_colours_joined_into_a_neighbour_are_counted_and_said()
    {
        var mesh = Sphere(25, 0.9);
        var centre = new V(0, 0, 25);
        var dots = new[] { new V(0, -1, 0), new V(0.6, -0.8, 0), new V(-0.6, -0.8, 0) }
            .Select(d => centre + d.Normal * 25).ToList();
        var slot = Paint(mesh, p => dots.Any(d => (p - d).Length < 5.6) ? 2 : 1);
        var plan = ColourSplit.Create(mesh, slot, 2, new ColourSplit.Settings(2, 4, 0.8));

        Assert.True(plan.Joined.TryGetValue((2, 1), out var count), "the three small orange patches were not counted");
        Assert.Equal(3, count);
        Assert.DoesNotContain(plan.Parts, p => p.Alive && p.Colour == 2);
        Assert.Equal("3 small orange patches print in black.", ColourSplit.JoinedSentence(count, ColourSplit.ColourName(Orange), ColourSplit.ColourName(Dark)));
        Assert.Equal("1 small orange patch prints in black.", ColourSplit.JoinedSentence(1, ColourSplit.ColourName(Orange), ColourSplit.ColourName(Dark)));
        Assert.Contains("print in black", ColourSplit.JoinedSentence(count, ColourSplit.ColourName(Orange), ColourSplit.ColourName(Dark)));
    }

    // ---- the finer grid, the outer-skin fit, and 12/24 parts ------------------------------------------------------

    [Fact]
    public void A_painted_ball_splits_on_the_fine_grid_and_fits_its_outer_skin_to_the_original()
    {
        Assert.Equal(12, ColourSplit.MostParts);
        Assert.Equal(24, ColourSplit.MostPaintedParts);
        var dir = TempDir("fit");
        try
        {
            var mesh = Sphere(15, 0.9);
            PictureColors.Write3mf(mesh, Paint(mesh, p => p.Z > 15 ? 1 : 2), Path.Combine(dir, "fit.3mf"), "fit");
            var painted = PaintedModel.Read(Path.Combine(dir, "fit.3mf"), "1");
            var settings = new ColourSplit.Settings(2, 4, 0.25, ColourSplit.MostPaintedParts, FitSurface: true);
            var made = ColourSplit.Make("fit", painted.Mesh, painted.Slot, [White, Orange], settings, dir);
            Assert.True(made.SkinPoints > 0, "no outer-skin vertices were measured");
            Assert.True(made.SkinOverAfter <= made.SkinOverBefore + 1e-9, "the skin fit made the skin worse");
            Assert.All(made.Parts, p => Assert.True(File.Exists(p.Stl)));
            foreach (var p in made.Parts)
                Assert.True(MeshSplit.IsClosed(Tri(Sculpt.ReadStl(p.Stl))), $"part {p.Name} is not closed after the skin fit");

            // A coarse grid on a small ball makes the skin soft: most points are over 0.1 mm off, so the fit moves them onto
            // the original and the parts stay closed.
            var small = Sphere(8, 0.5);
            var smallFile = Path.Combine(dir, "small.3mf");
            PictureColors.Write3mf(small, Paint(small, p => p.Z > 8 ? 1 : 2), smallFile, "small");
            var smallPainted = PaintedModel.Read(smallFile, "1");
            var coarse = ColourSplit.Make("fit-coarse", smallPainted.Mesh, smallPainted.Slot, [White, Orange],
                new ColourSplit.Settings(2, 2, 2.0, ColourSplit.MostPaintedParts, FitSurface: true), dir);
            Assert.True(coarse.SkinOverBefore > 0.5, $"the coarse skin was not soft enough to test the fit ({coarse.SkinOverBefore:P0} over)");
            Assert.True(coarse.SkinMoved > 0, "the coarse skin was not moved onto the original");
            Assert.True(coarse.SkinOverAfter < coarse.SkinOverBefore, "the skin fit did not improve the coarse skin");
            foreach (var p in coarse.Parts)
                Assert.True(MeshSplit.IsClosed(Tri(Sculpt.ReadStl(p.Stl))), $"coarse part {p.Name} is not closed after the skin fit");
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    // ---- one real slice in a throwaway folder --------------------------------------------------------------------

    static async Task<(int Code, string Log)> RunSlicerAsync(string exe, string work, string data, IEnumerable<string> args)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = work,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        psi.ArgumentList.Add("--datadir");
        psi.ArgumentList.Add(data);
        psi.ArgumentList.Add("--allow-newer-file");
        foreach (var a in args) psi.ArgumentList.Add(a);
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("The slicer didn't start.");
        var so = p.StandardOutput.ReadToEndAsync();
        var se = p.StandardError.ReadToEndAsync();
        using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        try { await p.WaitForExitAsync(cts.Token); }
        catch (OperationCanceledException) { try { p.Kill(true); } catch { } throw new TimeoutException("The slicer took over 3 minutes."); }
        return (p.ExitCode, (await so) + "\n" + (await se));
    }

    [Fact]
    public async Task One_real_slice_gives_one_plate_per_colour_with_one_filament_each()
    {
        SlicerProfiles.Reload();
        var exe = SlicerProfiles.Exe;
        if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
        {
            var fallback = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                        "Programs", "ForgeControl", "slicer", "orca-slicer.exe");
            if (!File.Exists(fallback)) return;   // no slicer installed on this machine
            exe = fallback;
        }
        var dir = TempDir("slice");
        var oldExe = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_EXE");
        var oldData = Environment.GetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR");
        try
        {
            var data = Path.Combine(dir, "data");
            var outDir = Path.Combine(dir, "out");
            Directory.CreateDirectory(data);
            Directory.CreateDirectory(outDir);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", exe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", data);
            SlicerProfiles.Reload();

            // A ball painted in two halves, read back as a painted 3MF and split into two colour parts.
            var mesh = Sphere(10, 0.9);
            var painted3mf = Path.Combine(dir, "sliceball.3mf");
            PictureColors.Write3mf(mesh, Paint(mesh, p => p.Z > 10 ? 1 : 2), painted3mf, "sliceball");
            var painted = PaintedModel.Read(painted3mf, "1");
            var made = ColourSplit.Make("sliceball", painted.Mesh, painted.Slot, [White, Orange],
                new ColourSplit.Settings(2, 4, 0.8, ColourSplit.MostPaintedParts, FitSurface: true), dir);
            Assert.Equal(2, made.Plates.Count);

            const string machineName = "Snapmaker U1 (0.4 nozzle)";
            const string processName = "0.20 Standard @Snapmaker U1 (0.4 nozzle)";
            const string filamentName = "Generic PLA @U1 0.4 nozzle";
            var plates = made.Plates.Select(plate => (plate.Colour,
                (IReadOnlyList<string>)made.Parts.Where(x => plate.Names.Contains(x.Name)).Select(x => x.Stl).ToList())).ToList();
            var project = await ClaudeSlicer.ColourPlatesAsync(machineName, "sliceball", plates, [filamentName, filamentName],
                [painted.Colours[0].Hex, painted.Colours[1].Hex], dir);

            // Slice it with a process, keeping every file in the throwaway folder.
            var process = SlicerProfiles.Flatten("process", processName);
            process["compatible_printers"] = new JsonArray(JsonValue.Create(machineName));
            process["compatible_printers_condition"] = "";
            var work = Path.Combine(dir, "sliceball colours");
            var processFile = Path.Combine(work, "process.json");
            File.WriteAllText(processFile, process.ToJsonString());
            var fil1 = Path.Combine(work, "filament_1.json");
            var fil2 = Path.Combine(work, "filament_2.json");
            var slice = await RunSlicerAsync(exe, work, data, new[]
            {
                "--load-settings", $"{Path.Combine(work, "machine.json")};{processFile}",
                "--load-filaments", $"{fil1};{fil2}",
                "--slice", "0",
                "--outputdir", outDir,
                project,
            });
            Assert.True(slice.Code == 0, $"slicing failed (code {slice.Code}): {slice.Log}");
            var gcodes = Directory.GetFiles(outDir, "*.gcode").OrderBy(f => f).ToList();
            Assert.Equal(2, gcodes.Count);
            var tools = new List<string>();
            foreach (var g in gcodes)
            {
                var lines = File.ReadLines(g).ToList();
                var used = lines.Select(l => System.Text.RegularExpressions.Regex.Match(l, @"^(T\d+)\b"))
                                .Where(m => m.Success).Select(m => m.Groups[1].Value).Distinct().ToList();
                Assert.Single(used);
                tools.Add(used[0]);
            }
            Assert.Equal(["T0", "T1"], tools.OrderBy(x => x).ToArray());   // one filament on each plate
        }
        finally
        {
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_EXE", oldExe);
            Environment.SetEnvironmentVariable("FORGECONTROL_SLICER_DATADIR", oldData);
            try { Directory.Delete(dir, true); } catch { }
        }
    }
}
