using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using static ForgeControl.Services.Sculpt;
using Rgb = ForgeControl.Services.PictureColors.Rgb;
using SMesh = ForgeControl.Services.Sculpt.Mesh;

namespace ForgeControl.Services;

/// <summary>
/// Reads a painted 3MF (OrcaSlicer / Bambu Studio / the slicer's own colour painting) as a mesh in mm, in place, with
/// each triangle's filament number and the project's colours. The paint code is a little tree: hex digits read from
/// the last to the first, low 2 bits = how many sides of the triangle are split, high 2 bits = the special side (or
/// state when not split). Splitting a triangle makes midpoints; the neighbours are then halved where a midpoint sits
/// on one of their edges, so the painted triangles meet with no cracks.
/// </summary>
public static class PaintedModel
{
    public const int MaxTriangles = 2_000_000;
    /// <summary>How deep a paint code may split a triangle before it is treated as unreadable.</summary>
    public const int MaxDepth = 24;

    public const string NotPaintedSentence = "The model isn't painted in more than one colour.";
    public const string HolesSentence = "The model has holes; repair it in the slicer first.";
    public const string SeveralPartsSentence = "The object is made of several parts: its colours are already separate parts.";
    public const string TooManySentence = "The painted model has over 2 million triangles after splitting the paint: too many to split here.";

    /// <summary>A painted object read in place: the mesh, one 1-based filament number per triangle (renumbered to the
    /// colours really used), those colours and which original filament each one was.</summary>
    public sealed record Painted(SMesh Mesh, int[] Slot, List<Rgb> Colours, List<int> SourceFilaments, int Unreadable, string ObjectId, string Name);

    /// <summary>What a project looks like before reading it all: how many objects, whether anything is painted, the
    /// colours used, and why it can't be split (null when the button can be offered).</summary>
    public sealed record Summary(int Objects, bool HasPaint, string? ObjectId, string Name, int Colours, string? Reason)
    {
        public bool CanSplit => HasPaint && Reason == null && ObjectId != null && Colours > 1;
    }

    // ---- the paint code ---------------------------------------------------------------------------------------------

    static int Hex(char c) =>
        c is >= '0' and <= '9' ? c - '0'
        : c is >= 'a' and <= 'f' ? c - 'a' + 10
        : c is >= 'A' and <= 'F' ? c - 'A' + 10
        : -1;

    /// <summary>
    /// Splits one triangle by its paint code into the triangles that print in each filament (1-based; state 0 is
    /// <paramref name="ownFilament"/>). An empty code means the triangle is unpainted (the part's own filament).
    /// A broken code returns the whole triangle in the part's own filament and sets <paramref name="unreadable"/>.
    /// </summary>
    public static List<(V A, V B, V C, int Filament)> SplitTriangle(V a, V b, V c, string? code, int ownFilament, out bool unreadable)
    {
        unreadable = false;
        var single = new List<(V, V, V, int)> { (a, b, c, ownFilament) };
        if (string.IsNullOrEmpty(code)) return single;
        var pos = code.Length - 1;
        var bad = false;
        var nodes = 0;
        List<(V, V, V, int)> Node(V pa, V pb, V pc, int depth)
        {
            if (bad) return [];
            if (depth > MaxDepth || pos < 0 || ++nodes > 200_000) { bad = true; return []; }
            var digit = Hex(code[pos--]);
            if (digit < 0) { bad = true; return []; }
            var kind = digit & 3;
            var high = (digit >> 2) & 3;
            if (kind == 0)
            {
                int state;
                if (high < 3) state = high;
                else
                {
                    if (pos < 0) { bad = true; return []; }
                    var next = Hex(code[pos--]);
                    if (next < 0) { bad = true; return []; }
                    if (next == 15)
                    {
                        if (pos < 0) { bad = true; return []; }
                        var more = Hex(code[pos--]);
                        if (more < 0) { bad = true; return []; }
                        state = more + 18;
                    }
                    else state = next + 3;
                }
                return [(pa, pb, pc, state == 0 ? ownFilament : state)];
            }
            // A split: high bits are the special side s (0, 1, 2; 0 for a 3-side split).
            if (kind != 3 && high == 3) { bad = true; return []; }
            var s = kind == 3 ? 0 : high;
            V[] corners = [pa, pb, pc];
            var A = corners[s];
            var B = corners[(s + 1) % 3];
            var C = corners[(s + 2) % 3];
            var midAB = (A + B) * 0.5;
            var midBC = (B + C) * 0.5;
            var midCA = (C + A) * 0.5;
            List<(V A, V B, V C)> kids = kind switch
            {
                1 => [(A, B, midBC), (midBC, C, A)],
                2 => [(A, midAB, midCA), (midAB, B, midCA), (B, C, midCA)],
                _ => [(A, midAB, midCA), (midAB, B, midBC), (midBC, C, midCA), (midAB, midBC, midCA)],
            };
            // The children follow in the stream last one first, each read the same way.
            var lists = new List<(V, V, V, int)>[kids.Count];
            for (var i = kids.Count - 1; i >= 0; i--)
            {
                var k = kids[i];
                lists[i] = Node(k.A, k.B, k.C, depth + 1);
                if (bad) return [];
            }
            var all = new List<(V, V, V, int)>(lists.Sum(l => l.Count));
            foreach (var l in lists) all.AddRange(l);
            return all;
        }
        var result = Node(a, b, c, 0);
        // A code that runs out or has digits left over is unreadable: the whole triangle keeps the part's filament.
        if (bad || pos >= 0)
        {
            unreadable = true;
            return single;
        }
        return result;
    }

    // ---- reading the project ---------------------------------------------------------------------------------------

    static int? ExtruderOf(string block)
    {
        var m = Regex.Match(block, "<metadata key=\"extruder\" value=\"(\\d+)\"");
        return m.Success && int.TryParse(m.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var v) && v > 0 ? v : null;   // 0 means "as the object"
    }

    /// <summary>The filament a triangle with state 0 prints in: the part's extruder, else the object's, else 1.</summary>
    static int OwnFilament(string settings, string objectId)
    {
        var block = SplitToFit.ObjectBlock(settings, objectId) ?? "";
        var partAt = block.IndexOf("<part", StringComparison.Ordinal);
        var head = partAt >= 0 ? block[..partAt] : block;
        var partExtruder = partAt >= 0 ? ExtruderOf(block[partAt..]) : null;
        var objectExtruder = ExtruderOf(head);
        return Math.Max(1, partExtruder ?? objectExtruder ?? 1);
    }

    static int PartsInSettings(string settings, string objectId)
    {
        var block = SplitToFit.ObjectBlock(settings, objectId) ?? "";
        return Regex.Matches(block, "<part\\b").Count;
    }

    static int MeshObjects(SplitToFit.Loader loader, string path, string id, int depth = 0)
    {
        if (depth > 6 || !loader.File(path).Objects.TryGetValue(id, out var o)) return 0;
        var n = o.HasMesh ? 1 : 0;
        foreach (var (cp, cid, _) in o.Comps) n += MeshObjects(loader, cp ?? path, cid, depth + 1);
        return n;
    }

    static bool PaintedObject(SplitToFit.Loader loader, string path, string id, int depth = 0)
    {
        if (depth > 6 || !loader.File(path).Objects.TryGetValue(id, out var o)) return false;
        if (o.Painted) return true;
        foreach (var (cp, cid, _) in o.Comps)
            if (PaintedObject(loader, cp ?? path, cid, depth + 1)) return true;
        return false;
    }

    static string NormHex(string s)
    {
        s = s.Trim();
        if (s.StartsWith('#')) s = s[1..];
        if (s.Length >= 8) s = s[..6];
        if (s.Length != 6) return "#D9D9D9";
        try { _ = Convert.ToInt32(s, 16); return "#" + s.ToUpperInvariant(); }
        catch { return "#D9D9D9"; }
    }

    static List<string> ProjectColours(JsonObject? cfg)
    {
        if (cfg?["filament_colour"] is not JsonArray arr) return [];
        return arr.Select(n => NormHex(n?.ToString() ?? "")).ToList();
    }

    static Rgb FromHex(string hex)
    {
        var v = Convert.ToInt32(hex[1..7], 16);
        return new Rgb((byte)(v >> 16), (byte)(v >> 8), (byte)v);
    }

    /// <summary>
    /// Reads one object of a painted 3MF in place (through its build item, components and transforms), splits its
    /// paint, makes the split triangles meet, checks it is closed, and renumbers the colours really used.
    /// Throws <see cref="InvalidOperationException"/> with a plain sentence for each reason it can't be split.
    /// </summary>
    public static Painted Read(string file, string objectId, int maxTriangles = MaxTriangles, CancellationToken ct = default)
    {
        using var zip = ZipFile.OpenRead(file);
        var settings = ProjectConverter.ReadText(zip, "Metadata/model_settings.config") ?? "";
        var cfg = ProjectConverter.ReadJson(zip, "Metadata/project_settings.config");
        var loader = new SplitToFit.Loader(zip, triangles: true);
        var main = loader.File("/3D/3dmodel.model");
        var item = main.Items.FirstOrDefault(x => x.Id == objectId);
        if (item.Id != objectId || !main.Objects.ContainsKey(objectId))
            throw new InvalidOperationException($"The project has no object {objectId}.");
        var top = main.Objects[objectId];
        if (top.Comps.Count > 1 || MeshObjects(loader, "/3D/3dmodel.model", objectId) > 1 || PartsInSettings(settings, objectId) > 1)
            throw new InvalidOperationException(SeveralPartsSentence);

        var own = OwnFilament(settings, objectId);
        var scale = SplitToFit.UnitScale(main.Unit);
        var raw = new TriMesh();
        var rawSlots = new List<int>();
        var vertices = new Dictionary<(long, long, long), int>();
        var anyPaint = false;
        var unreadable = 0;

        int AddVertex(double[] p)
        {
            var key = Key(p[0], p[1], p[2]);
            if (vertices.TryGetValue(key, out var i)) return i;
            vertices[key] = i = raw.Add(p[0], p[1], p[2]);
            return i;
        }

        void Walk(string path, string id, double[] m, int depth)
        {
            ct.ThrowIfCancellationRequested();
            if (depth > 6 || !loader.File(path).Objects.TryGetValue(id, out var o)) return;
            if (o.HasMesh)
            {
                var flip = SplitToFit.Det(m) < 0;
                for (var t = 0; t < o.T.Count; t++)
                {
                    if ((t & 255) == 0) ct.ThrowIfCancellationRequested();
                    var code = t < o.Paint.Count ? o.Paint[t] : null;
                    if (!string.IsNullOrEmpty(code)) anyPaint = true;
                    var tri = o.T[t];
                    V pa = new(o.V[tri[0]][0], o.V[tri[0]][1], o.V[tri[0]][2]);
                    V pb = new(o.V[tri[1]][0], o.V[tri[1]][1], o.V[tri[1]][2]);
                    V pc = new(o.V[tri[2]][0], o.V[tri[2]][1], o.V[tri[2]][2]);
                    var leaves = SplitTriangle(pa, pb, pc, code, own, out var bad);
                    if (bad) unreadable++;
                    foreach (var (la, lb, lc, filament) in leaves)
                    {
                        if (raw.T.Count >= maxTriangles) throw new InvalidOperationException(TooManySentence);
                        double[] P(V v)
                        {
                            var q = SplitToFit.Apply(m, [v.X, v.Y, v.Z]);
                            return [q[0] * scale, q[1] * scale, q[2] * scale];
                        }
                        var ia = AddVertex(P(la));
                        var ib = AddVertex(P(lb));
                        var ic = AddVertex(P(lc));
                        // A mirrored transform flips the triangle; the split was done in its own order first.
                        raw.T.Add(flip ? [ia, ic, ib] : [ia, ib, ic]);
                        rawSlots.Add(filament);
                    }
                }
            }
            foreach (var (cp, cid, cm) in o.Comps) Walk(cp ?? path, cid, SplitToFit.Then(cm, m), depth + 1);
        }

        Walk("/3D/3dmodel.model", objectId, item.M, 0);
        if (!anyPaint) throw new InvalidOperationException(NotPaintedSentence);

        var welded = MeshSplit.Weld(raw, out var kept);
        var slots = kept.Select(i => rawSlots[i]).ToList();
        if (slots.Distinct().Count() < 2) throw new InvalidOperationException(NotPaintedSentence);

        var (met, dressed) = Conform(welded, slots, maxTriangles, ct);
        if (!MeshSplit.HasNoHoles(met)) throw new InvalidOperationException(HolesSentence);

        var used = dressed.Distinct().OrderBy(x => x).ToList();
        if (used.Count < 2) throw new InvalidOperationException(NotPaintedSentence);
        var renumber = used.Select((orig, i) => (orig, New: i + 1)).ToDictionary(x => x.orig, x => x.New);
        var slot = dressed.Select(s => renumber[s]).ToArray();

        var projectColours = ProjectColours(cfg);
        var colours = new List<Rgb>();
        foreach (var orig in used)
        {
            var hex = orig - 1 >= 0 && orig - 1 < projectColours.Count ? projectColours[orig - 1] : "#D9D9D9";
            colours.Add(FromHex(hex));
        }

        var mesh = new SMesh();
        foreach (var v in met.V) mesh.Vertices.Add(new V(v[0], v[1], v[2]));
        foreach (var t in met.T) mesh.Triangles.Add((t[0], t[1], t[2]));
        var name = SplitToFit.NameOf(settings, objectId);
        if (name.Length == 0 || name == $"Object {objectId}") name = objectId;
        return new Painted(mesh, slot, colours, used, unreadable, objectId, name);
    }

    /// <summary>A point's place on a 0.00001 mm grid. The grid is shifted off the round numbers: a midpoint of two
    /// 5-decimal corners would sit exactly between two places, and the smallest rounding error would lose it.</summary>
    static (long, long, long) Key(double x, double y, double z) =>
        ((long)Math.Round(x * 1e5 + 0.1837), (long)Math.Round(y * 1e5 + 0.1837), (long)Math.Round(z * 1e5 + 0.1837));

    /// <summary>
    /// Halves any triangle that has a midpoint vertex sitting in the middle of one of its edges, until none is left:
    /// both halves keep the triangle's colour. The midpoint is an existing vertex (shared by edge), so no vertex is
    /// added and a closed mesh stays closed with the same volume.
    /// </summary>
    static (TriMesh Mesh, List<int> Slots) Conform(TriMesh mesh, List<int> slots, int max, CancellationToken ct)
    {
        var at = new Dictionary<(long, long, long), int>(mesh.V.Count);
        for (var i = 0; i < mesh.V.Count; i++)
        {
            var v = mesh.V[i];
            at[Key(v[0], v[1], v[2])] = i;
        }
        var tris = new List<(int A, int B, int C, int Slot)>(mesh.T.Count);
        for (var i = 0; i < mesh.T.Count; i++)
        {
            var t = mesh.T[i];
            tris.Add((t[0], t[1], t[2], slots[i]));
        }
        var queue = new Queue<int>();
        for (var i = 0; i < tris.Count; i++) queue.Enqueue(i);
        while (queue.Count > 0)
        {
            ct.ThrowIfCancellationRequested();
            var idx = queue.Dequeue();
            var t = tris[idx];
            int[] corners = [t.A, t.B, t.C];
            var mid = -1;
            var edge = -1;
            for (var k = 0; k < 3 && mid < 0; k++)
            {
                int u = corners[k], v = corners[(k + 1) % 3];
                var pu = mesh.V[u];
                var pv = mesh.V[v];
                if (at.TryGetValue(Key((pu[0] + pv[0]) * 0.5, (pu[1] + pv[1]) * 0.5, (pu[2] + pv[2]) * 0.5), out var m)
                    && m != u && m != v)
                {
                    mid = m;
                    edge = k;
                }
            }
            if (mid < 0) continue;
            int a = corners[edge], b = corners[(edge + 1) % 3], c = corners[(edge + 2) % 3];
            tris[idx] = (a, mid, c, t.Slot);
            tris.Add((mid, b, c, t.Slot));
            if (tris.Count > max) throw new InvalidOperationException(TooManySentence);
            queue.Enqueue(idx);
            queue.Enqueue(tris.Count - 1);
        }
        var output = new TriMesh();
        output.V.AddRange(mesh.V);
        foreach (var t in tris) output.T.Add([t.A, t.B, t.C]);
        return (output, tris.Select(t => t.Slot).ToList());
    }

    /// <summary>
    /// A quick look at a project: how many build items it has, whether any is painted, and for one painted item how
    /// many colours it uses and whether it is made of several parts (a reason sentence when it can't be split).
    /// </summary>
    public static Summary Look(string file)
    {
        using var zip = ZipFile.OpenRead(file);
        var settings = ProjectConverter.ReadText(zip, "Metadata/model_settings.config") ?? "";
        var loader = new SplitToFit.Loader(zip, triangles: true);
        var main = loader.File("/3D/3dmodel.model");
        var objects = main.Items.Count;
        if (objects == 0) return new Summary(0, false, null, "", 0, null);
        var anyPaint = main.Items.Any(it => PaintedObject(loader, "/3D/3dmodel.model", it.Id));
        var name = objects == 1 ? SplitToFit.NameOf(settings, main.Items[0].Id) : $"{objects} objects";
        if (!anyPaint) return new Summary(objects, false, objects == 1 ? main.Items[0].Id : null, name, 0, null);
        if (objects != 1)
            return new Summary(objects, true, null, name, 0, $"The project has {objects} objects: splitting by colour works on one object at a time.");
        var id = main.Items[0].Id;
        var top = main.Objects.GetValueOrDefault(id);
        if (top != null && (top.Comps.Count > 1 || MeshObjects(loader, "/3D/3dmodel.model", id) > 1 || PartsInSettings(settings, id) > 1))
            return new Summary(objects, true, null, name, 0, SeveralPartsSentence);

        var own = OwnFilament(settings, id);
        var used = new HashSet<int>();
        var cached = new Dictionary<string, int[]>();
        void Count(string path, string objId, int depth)
        {
            if (depth > 6 || !loader.File(path).Objects.TryGetValue(objId, out var o)) return;
            if (o.HasMesh)
            {
                for (var t = 0; t < o.T.Count; t++)
                {
                    var code = t < o.Paint.Count ? o.Paint[t] : null;
                    if (string.IsNullOrEmpty(code)) { used.Add(own); continue; }
                    if (!cached.TryGetValue(code, out var fils))
                    {
                        var leaves = SplitTriangle(new V(0, 0, 0), new V(1, 0, 0), new V(0, 1, 0), code, own, out _);
                        fils = leaves.Select(l => l.Filament).Distinct().ToArray();
                        cached[code] = fils;
                    }
                    foreach (var f in fils) used.Add(f);
                }
            }
            foreach (var (cp, cid, _) in o.Comps) Count(cp ?? path, cid, depth + 1);
        }
        Count("/3D/3dmodel.model", id, 0);
        if (used.Count < 2) return new Summary(objects, true, id, name, used.Count, NotPaintedSentence);
        return new Summary(objects, true, id, name, used.Count, null);
    }
}
