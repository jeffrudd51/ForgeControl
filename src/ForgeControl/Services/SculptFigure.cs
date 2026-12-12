using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;

namespace ForgeControl.Services;

/// <summary>
/// S13: a figure for a stand. A mesh shape can ask for a <c>stand</c>: a plate under the figure, in its own part, with
/// a peg in each of the figure's feet (the biggest circle that fits inside the footprint), so the figure plugs onto it.
/// Too small a footprint prints the two as one piece. The same file adds the checks the answer reports for an AI
/// figure (a thin wall, a figure that would tip over) and paints the figure again from its picture.
/// </summary>
public static partial class Sculpt
{
    // ---- the stand ---------------------------------------------------------------------------------------------------

    /// <summary>
    /// A stand under a figure: <paramref name="Shape"/> round, oval or rounded; <paramref name="Margin"/> mm of plate
    /// beyond the footprint all round; <paramref name="Height"/> of the plate; optional <paramref name="Words"/> on its
    /// front edge; <paramref name="OnePiece"/> to print the figure and the stand together on purpose; the filament
    /// slot the stand prints in.
    /// </summary>
    public sealed record StandSpec(string Shape, double Margin, double Height, string? Words, bool OnePiece, int Color)
    {
        /// <summary>The stand from the mesh shape's <c>stand</c> object, with a clear error for anything wrong.</summary>
        public static StandSpec Read(JsonObject o, string where)
        {
            var shape = o["shape"]?.ToString().Trim().ToLowerInvariant() ?? "oval";
            if (shape is not ("round" or "oval" or "rounded"))
                throw new InvalidOperationException($"{where} stand shape is round, oval or rounded.");
            var margin = o["margin"] is null ? 4 : Num(o["margin"], $"{where} stand margin");
            if (margin is < 0 or > 40) throw new InvalidOperationException($"{where} stand margin is 0 to 40 mm.");
            var height = o["height"] is null ? 5 : Num(o["height"], $"{where} stand height");
            if (height is < 2 or > 60) throw new InvalidOperationException($"{where} stand height is 2 to 60 mm.");
            var join = o["join"]?.ToString().Trim().ToLowerInvariant() ?? "";
            if (join is not ("" or "one_piece" or "pegs"))
                throw new InvalidOperationException($"{where} stand join is one_piece (print together) or pegs (the default).");
            var words = o["words"]?.ToString().Trim();
            var color = 1;
            if (o["color"] is not null)
            {
                var c = Num(o["color"], $"{where} stand color");
                if (c != Math.Floor(c) || c < 1 || c > 4) throw new InvalidOperationException($"{where} stand color is a filament slot, 1 to 4.");
                color = (int)c;
            }
            return new StandSpec(shape, margin, height, words is { Length: > 0 } ? words : null, join == "one_piece", color);
        }
    }

    /// <summary>
    /// Adds the stand of a mesh shape: the plate, the pegs (a join each) and the words, and lifts the figure onto it.
    /// Called once the shape's own keys are read, so the figure's part and colour are known.
    /// </summary>
    internal static void AddStand(Model m, MeshShape mesh, StandSpec spec, double smooth,
                                  List<(string A, string B, V At, V Axis, double Size, bool Connector)> joins)
    {
        // The pegs go in the figure's feet: its slice just above its lowest point. The plate is sized from the figure's
        // ground shadow instead, so a tail lying on the ground or a haunch doesn't hang off the edge.
        var feet = Footprint(mesh, mesh.BoxMin.Z + 0.5);
        var shadow = Shadow(mesh);
        var boxMin = shadow.Max.X > shadow.Min.X ? shadow.Min : feet.Min;
        var boxMax = shadow.Max.X > shadow.Min.X ? shadow.Max : feet.Max;
        var pegs = spec.OnePiece ? [] : PickPegs(feet.Pegs);
        var onePiece = pegs.Count == 0;
        var figurePart = mesh.Part ?? "figure";
        var centre = new V((boxMin.X + boxMax.X) / 2, (boxMin.Y + boxMax.Y) / 2, spec.Height / 2);
        var (xs, ys) = Plate(spec.Shape, boxMin, boxMax, spec.Margin);
        var plate = new Extrude(centre, xs, ys, spec.Height, Math.Min(1.2, spec.Height / 4), null)
        {
            BoundCenter = centre,
            BoundRadius = Math.Sqrt(xs.Max(Math.Abs) * xs.Max(Math.Abs) + ys.Max(Math.Abs) * ys.Max(Math.Abs) + spec.Height * spec.Height / 4),
            Color = spec.Color,
            Blend = onePiece ? smooth : 0,
            Part = onePiece ? mesh.Part : "stand",
        };
        m.Stand = spec;
        m.StandOnePiece = onePiece;
        m.StandPart = onePiece ? null : "stand";
        if (!onePiece) mesh.Part = figurePart;
        mesh.Lift(spec.Height);   // the figure stands on the plate, so the two meet at the plate's top
        m.Shapes.Add(plate);

        if (!onePiece)
        {
            foreach (var (at, radius) in pegs)
            {
                // The peg's size comes from its circle, with 1.4 mm of figure left round its socket.
                var size = Math.Clamp(2 * radius - 2.8, 2, 12);
                joins.Add((figurePart, "stand", new V(at.X, at.Y, spec.Height), new V(0, 0, 1), size, false));
            }
        }
        if (spec.Words is { Length: > 0 } words)
            AddStandWords(m, plate, centre, xs, ys, spec, words);
    }

    /// <summary>
    /// The pegs a figure gets: at most two, the biggest circles, each at least 10 mm from the other. A foot needs a
    /// 5.8 mm circle for a 3 mm peg, the smallest peg worth printing, which leaves 1.4 mm of figure round the socket.
    /// The feet without a peg rest on the plate.
    /// </summary>
    static List<(V Centre, double Radius)> PickPegs(IReadOnlyList<(V Centre, double Radius)> feet)
    {
        var pegs = new List<(V Centre, double Radius)>();
        foreach (var foot in feet.Where(f => f.Radius * 2 >= 5.8).OrderByDescending(f => f.Radius))
        {
            if (pegs.Count == 2) break;
            if (pegs.All(p => (p.Centre - foot.Centre).Length >= 10)) pegs.Add(foot);
        }
        return pegs;
    }

    /// <summary>The figure's shadow on the ground: everything within 15% of its height from the bottom.</summary>
    static (V Min, V Max) Shadow(MeshShape shape)
    {
        var low = shape.BoxMin.Z;
        var high = low + 0.15 * Math.Max(shape.BoxMax.Z - low, 1e-6);
        return shape.BoxIn(low + 0.01, high);
    }

    /// <summary>The words cut into the stand's front edge, as boxes in the stand's own part.</summary>
    static void AddStandWords(Model m, Shape plate, V centre, List<double> xs, List<double> ys, StandSpec spec, string words)
    {
        var width = xs.Max() - xs.Min();
        var cap = Math.Clamp(spec.Height * 0.65, 2, 8);
        var (measured, _) = TextMesh.Measure(words, cap);
        var room = Math.Max(4, width * 0.8);
        if (measured > room && measured > 0)
        {
            cap = Math.Max(2, cap * room / measured);
            (measured, _) = TextMesh.Measure(words, cap);
        }
        var x = centre.X + xs.Min() + (width - measured) / 2;
        var z = Math.Max(0.6, spec.Height / 2 - cap / 2);
        var front = centre.Y + ys.Min();
        // Cut 0.6 mm in, rather than raised: an edge cut into a flat face reads cleanly, and nothing stands proud to
        // be knocked off. 0.1 mm outside the face, so the cut always opens it.
        var boxes = TextMesh.FrontBoxes(words, x, z, cap, "Segoe UI", true, 0.1, 0.6, out _, out _);
        double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9;
        foreach (var b in boxes)
        {
            var c = new V((b.X0 + b.X1) / 2, front + (b.Y0 + b.Y1) / 2, (b.Z0 + b.Z1) / 2);
            var half = new V((b.X1 - b.X0) / 2, (b.Y1 - b.Y0) / 2, (b.Z1 - b.Z0) / 2);
            m.Shapes.Add(new Box(c, half, 0, null)
            {
                BoundCenter = c,
                BoundRadius = half.Length,
                Part = plate.Part,
                Color = spec.Color,
                Blend = 0,
                Subtract = true,
            });
            x0 = Math.Min(x0, b.X0); x1 = Math.Max(x1, b.X1);
            y0 = Math.Min(y0, front + b.Y0); y1 = Math.Max(y1, front + b.Y1);
            z0 = Math.Min(z0, b.Z0); z1 = Math.Max(z1, b.Z1);
        }
        if (boxes.Count > 0) m.WordsBox = (new V(x0, y0, z0), new V(x1, y1, z1));
    }

    /// <summary>
    /// The figure's footprint a little above its lowest point: where it touches the plate. Returns the widest circle
    /// that fits in each foot (a foot is a slice at least 3 mm across), and the whole footprint's box.
    /// </summary>
    static (List<(V Centre, double Radius)> Pegs, V Min, V Max) Footprint(MeshShape shape, double z)
    {
        var reach = shape.BoundRadius + 1;
        var c = shape.BoundCenter;
        var step = Math.Max(0.3, 2 * reach / 120);
        var n = (int)Math.Ceiling(2 * reach / step) + 1;
        var x0 = c.X - reach;
        var y0 = c.Y - reach;
        var inside = new bool[n * n];
        for (var j = 0; j < n; j++)
        for (var i = 0; i < n; i++)
            inside[j * n + i] = shape.Distance(new V(x0 + i * step, y0 + j * step, z)) < 0;

        int xa = n, xb = -1, ya = n, yb = -1;
        for (var j = 0; j < n; j++)
        for (var i = 0; i < n; i++)
            if (inside[j * n + i])
            {
                xa = Math.Min(xa, i); xb = Math.Max(xb, i);
                ya = Math.Min(ya, j); yb = Math.Max(yb, j);
            }
        if (xb < xa) return ([], new V(c.X, c.Y, 0), new V(c.X, c.Y, 0));

        // How far each inside cell is from the nearest outside one (chamfer: within a few per cent of the true circle).
        var d = new double[n * n];
        for (var k = 0; k < d.Length; k++) d[k] = inside[k] ? 1e9 : 0;
        const double diag = 1.414213562;
        for (var j = 0; j < n; j++)
        for (var i = 0; i < n; i++)
        {
            var k = j * n + i;
            if (!inside[k]) continue;
            var v = d[k];
            if (i > 0) v = Math.Min(v, d[k - 1] + 1);
            if (j > 0)
            {
                v = Math.Min(v, d[k - n] + 1);
                if (i > 0) v = Math.Min(v, d[k - n - 1] + diag);
                if (i < n - 1) v = Math.Min(v, d[k - n + 1] + diag);
            }
            d[k] = v;
        }
        for (var j = n - 1; j >= 0; j--)
        for (var i = n - 1; i >= 0; i--)
        {
            var k = j * n + i;
            if (!inside[k]) continue;
            var v = d[k];
            if (i < n - 1) v = Math.Min(v, d[k + 1] + 1);
            if (j < n - 1)
            {
                v = Math.Min(v, d[k + n] + 1);
                if (i < n - 1) v = Math.Min(v, d[k + n + 1] + diag);
                if (i > 0) v = Math.Min(v, d[k + n - 1] + diag);
            }
            d[k] = v;
        }

        // Each foot on its own: a foot has to be at least 3 mm across to take a peg at all.
        var seen = new bool[n * n];
        var pegs = new List<(V Centre, double Radius)>();
        var queue = new Queue<int>();
        for (var k = 0; k < n * n; k++)
        {
            if (!inside[k] || seen[k]) continue;
            queue.Clear();
            queue.Enqueue(k);
            seen[k] = true;
            var cells = 0;
            var best = 0.0;
            var bestK = k;
            while (queue.Count > 0)
            {
                var at = queue.Dequeue();
                cells++;
                if (d[at] > best) { best = d[at]; bestK = at; }
                int j = at / n, i = at % n;
                foreach (var (di, dj) in new[] { (1, 0), (-1, 0), (0, 1), (0, -1) })
                {
                    int ni = i + di, nj = j + dj;
                    if (ni < 0 || nj < 0 || ni >= n || nj >= n) continue;
                    var nk = nj * n + ni;
                    if (!inside[nk] || seen[nk]) continue;
                    seen[nk] = true;
                    queue.Enqueue(nk);
                }
            }
            var radius = best * step;
            if (cells >= 8 && radius * 2 >= 3)
                pegs.Add((new V(x0 + (bestK % n) * step, y0 + (bestK / n) * step, 0), radius));
        }
        return (pegs, new V(x0 + xa * step, y0 + ya * step, 0), new V(x0 + xb * step, y0 + yb * step, 0));
    }

    /// <summary>The plate's outline in its own frame: a circle, an ellipse, or a rectangle with rounded corners.</summary>
    static (List<double> Xs, List<double> Ys) Plate(string shape, V min, V max, double margin)
    {
        var hw = (max.X - min.X) / 2 + margin;
        var hd = (max.Y - min.Y) / 2 + margin;
        var xs = new List<double>();
        var ys = new List<double>();
        if (shape == "round")
        {
            var r = Math.Max(hw, hd);
            for (var k = 0; k < 64; k++)
            {
                var a = 2 * Math.PI * k / 64;
                xs.Add(r * Math.Cos(a));
                ys.Add(r * Math.Sin(a));
            }
        }
        else if (shape == "oval")
        {
            for (var k = 0; k < 64; k++)
            {
                var a = 2 * Math.PI * k / 64;
                xs.Add(hw * Math.Cos(a));
                ys.Add(hd * Math.Sin(a));
            }
        }
        else
        {
            var r = Math.Min(Math.Min(hw, hd) * 0.35, 12);
            foreach (var (sx, sy) in new[] { (1.0, 1.0), (-1.0, 1.0), (-1.0, -1.0), (1.0, -1.0) })
            {
                var cx = sx * (hw - r);
                var cy = sy * (hd - r);
                for (var k = 0; k <= 8; k++)
                {
                    var a = Math.PI / 2 * k / 8 + (sx > 0 ? (sy > 0 ? 0 : 3 * Math.PI / 2) : (sy > 0 ? Math.PI / 2 : Math.PI));
                    xs.Add(cx + r * Math.Cos(a));
                    ys.Add(cy + r * Math.Sin(a));
                }
            }
        }
        return (xs, ys);
    }

    /// <summary>
    /// A figure on its own (or on a stand) from a model file, for the Make window's "On a stand". The same code as the
    /// sculpt tool's <c>stand</c> key.
    /// </summary>
    public static Model Figure(string file, double heightMm, StandSpec? stand, double detail = 0)
    {
        var mm = MeshFile.Read(file);
        var m = new Model { FlatBottom = true, Detail = detail };
        var shape = new MeshShape(mm, Path.GetFileName(file), new V(0, 0, 0), heightMm, 0, null);
        m.Shapes.Add(shape);
        m.Sources.Add($"{Path.GetFileName(file)}: {shape.Triangles:N0} triangles");
        if (stand != null) AddStand(m, shape, stand, 2, []);
        PictureOf(m, file, shape.Part ?? "main");
        Finish(m, []);
        return m;
    }

    // ---- the picture's colours, after the sculpt ---------------------------------------------------------------------

    /// <summary>
    /// Notes the picture a model was made from (beside it, as model_from_picture writes it), so the figure can be
    /// painted from it again once it is sculpted.
    /// </summary>
    internal static void PictureOf(Model m, string modelFile, string part)
    {
        if (m.Picture != null) return;
        try
        {
            var note = Path.ChangeExtension(modelFile, ".json");
            if (!File.Exists(note)) return;
            if (JsonNode.Parse(File.ReadAllText(note)) is not JsonObject j) return;
            var picture = j["cutout"]?.ToString();
            if (picture is not { Length: > 0 } || !File.Exists(picture)) picture = j["picture"]?.ToString();
            if (picture is not { Length: > 0 } || !File.Exists(picture)) return;
            m.Picture = picture;
            m.PicturePart = part;
        }
        catch (Exception e) { Log.Warn($"A sculpt couldn't read the note beside {Path.GetFileName(modelFile)}", e); }
    }

    /// <summary>
    /// Paints a built figure from its picture, in the picture's main colours (up to four), as PictureColors does for a
    /// model from a picture: the front picture paints what it saw, and the rest takes the nearest colour.
    /// </summary>
    public static int[] PaintFigure(Model m, Mesh figure, out List<PictureColors.Rgb> palette)
    {
        palette = [];
        if (m.Picture is not { Length: > 0 } file || !File.Exists(file)) return [];
        try
        {
            var image = PictureColors.Load(file);
            var main = PictureColors.MainColors(image, 4);
            palette = main.Select(c => c.Color).ToList();
            if (palette.Count < 2) return [];
            return PictureColors.Paint(figure, image, palette);
        }
        catch (Exception e)
        {
            Log.Warn("A sculpt couldn't paint its figure from the picture", e);
            palette = [];
            return [];
        }
    }

    // ---- the checks the answer reports -------------------------------------------------------------------------------

    /// <summary>
    /// What Claude should know about an AI figure before it goes to the printer: a wall too thin to print, and a figure
    /// whose centre of mass is outside its base (it would tip over without a stand).
    /// </summary>
    public static List<string> FigureWarnings(Model m, Mesh mesh)
    {
        var warnings = new List<string>();
        if (!m.Shapes.Any(s => s is MeshShape)) return warnings;   // a sculpt of shapes is checked by its own picture
        var inv = CultureInfo.InvariantCulture;
        if (Thinnest(m, mesh) is { } thin)
            warnings.Add(string.Format(inv,
                "A wall is only about {0:0.0} mm thick near [{1:0.#}, {2:0.#}, {3:0.#}]. Walls under 0.8 mm can print with gaps: make the figure bigger, or thicken that part.",
                thin.Thickness, thin.At.X, thin.At.Y, thin.At.Z));
        if (m.Stand == null && Tips(m, mesh, out var com))
            warnings.Add(string.Format(inv,
                "The figure would tip over: its centre of mass is at [{0:0.#}, {1:0.#}], outside its base. Use a \"stand\" on the mesh shape, or move the shape over its base.",
                com.X, com.Y));
        return warnings;
    }

    /// <summary>
    /// The thinnest wall of the part, found by walking straight into the surface from a spread of triangles. The way in
    /// is the field's own slope, not the triangle's normal: in a curve where two parts of the surface meet, the normal
    /// leaves the solid at once and would call a sound part thin.
    /// </summary>
    static (double Thickness, V At)? Thinnest(Model m, Mesh mesh)
    {
        var count = mesh.Triangles.Count;
        var stride = Math.Max(1, count / 800);
        var best = double.MaxValue;
        var at = default(V);
        const double step = 0.1;
        const double e = 0.15;
        for (var t = 0; t < count; t += stride)
        {
            var (a, b, c) = mesh.Triangles[t];
            V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
            var p = (pa + pb + pc) * (1.0 / 3);
            // The letters on a stand are raised decoration, not a wall: their thin strokes are meant to be thin.
            if (m.WordsBox is { } words && p.X >= words.Min.X - 0.5 && p.X <= words.Max.X + 0.5
                && p.Y >= words.Min.Y - 0.5 && p.Y <= words.Max.Y + 0.5 && p.Z >= words.Min.Z - 0.5 && p.Z <= words.Max.Z + 0.5)
                continue;
            var f0 = m.Field(p);
            var g = new V(m.Field(p + new V(e, 0, 0)) - f0, m.Field(p + new V(0, e, 0)) - f0, m.Field(p + new V(0, 0, e)) - f0);
            if (g.Length < 1e-6) continue;
            var inward = g.Normal * -1;   // the field grows outward, so the wall is the other way
            var thickness = 0.0;
            for (var k = 1; k <= 20; k++)
            {
                thickness = k * step;
                if (m.Field(p + inward * thickness) > 0) break;   // out the other side
                thickness = 0;
            }
            // One step or less is a sharp edge (a socket's rim, a crease), not a wall.
            if (thickness <= step * 1.5 || thickness >= 2.0) continue;
            if (thickness < best) { best = thickness; at = p; }
        }
        return best < 0.8 ? (best, at) : null;
    }

    /// <summary>Is the centre of mass off the base? The base is what the figure covers just above the bed.</summary>
    static bool Tips(Model m, Mesh mesh, out V centre)
    {
        centre = CentreOfMass(mesh);
        return m.Field(new V(centre.X, centre.Y, mesh.Min.Z + 0.5)) > 0;
    }

    /// <summary>The centre of mass of a closed mesh: its volume counted as the pyramids from the origin.</summary>
    public static V CentreOfMass(Mesh mesh)
    {
        double volume = 0;
        var sum = default(V);
        foreach (var (a, b, c) in mesh.Triangles)
        {
            V pa = mesh.Vertices[a], pb = mesh.Vertices[b], pc = mesh.Vertices[c];
            var v = pa.Dot(pb.Cross(pc)) / 6;
            volume += v;
            sum += (pa + pb + pc) * (v / 4);
        }
        return Math.Abs(volume) < 1e-9 ? default : sum * (1 / volume);
    }

    /// <summary>The parts, the names and the joins of a model built outside <see cref="Parse"/>.</summary>
    static void Finish(Model m, List<(string A, string B, V At, V Axis, double Size, bool Connector)> joins)
    {
        if (!m.Shapes.Any(s => !s.Subtract)) throw new InvalidOperationException("A sculpt needs at least one shape that adds material.");
        foreach (var s in m.Shapes.Where(s => !s.Subtract))
        {
            var name = s.Part ?? "main";
            if (!m.PartNames.Any(n => SameName(n, name))) m.PartNames.Add(name);
            if (s.Part != null) m.HasParts = true;
        }
        if (joins.Count > 0 && !m.HasParts)
            throw new InvalidOperationException("A join needs parts: give the shapes a \"part\" name first, like \"head\" and \"body\".");
        foreach (var (a, b, at, axis, size, connector) in joins)
        {
            if (SameName(a, b)) throw new InvalidOperationException($"A join can't join \"{a}\" to itself.");
            if (!m.PartNames.Any(n => SameName(n, a)))
                throw new InvalidOperationException($"A join names the part \"{a}\", but no shape has that part.");
            if (!m.PartNames.Any(n => SameName(n, b)))
                throw new InvalidOperationException($"A join names the part \"{b}\", but no shape has that part.");
            var ja = m.PartNames.First(n => SameName(n, a));
            var jb = m.PartNames.First(n => SameName(n, b));
            m.Joins.Add(new Join(ja, jb, at, axis, size, connector));
            if (!connector) continue;
            // A loose connector: a standard keyed section, sockets at least 10 mm deep in both parts, and its own part.
            var (w, ht, len) = Connector.Standard(size);
            var name = $"connector {w:0}x{ht:0}";
            for (var k = 2; m.PartNames.Any(n => SameName(n, name)); k++) name = $"connector {w:0}x{ht:0} ({k})";
            m.Connectors.Add(new Connector(name, ja, jb, at, axis, w, ht, len));
            m.PartNames.Add(name);
            m.HasParts = true;
        }
    }
}
