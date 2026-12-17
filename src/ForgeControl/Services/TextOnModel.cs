using System.IO;

namespace ForgeControl.Services;

/// <summary>
/// Raised words on a model the person brought: an STL is scaled and stood on the bed, then <see cref="TextMesh"/> puts the
/// words on its top or its front. The model is copied, never changed, so the same file can take other words.
/// </summary>
public static class TextOnModel
{
    /// <summary>The STL scaled to <paramref name="heightMm"/>, centred left–right, front at y = 0, standing on the bed.</summary>
    public static Mesh Load(string stl, double heightMm)
    {
        if (heightMm is < 2 or > 300) throw new InvalidOperationException("The model's height is 2 to 300 mm.");
        if (!File.Exists(stl)) throw new InvalidOperationException($"There's no model at {stl}.");

        // Mesh.ReadStl reads binary STL only: say so here, before it reads a text file as numbers.
        // A few exporters pad the end of the file, so a longer file is fine: only a short one is wrong.
        using (var r = new BinaryReader(File.OpenRead(stl)))
        {
            if (r.BaseStream.Length < 84) throw new InvalidOperationException($"{Path.GetFileName(stl)} isn't an STL.");
            r.ReadBytes(80);
            var count = r.ReadUInt32();
            if (r.BaseStream.Length < 84 + 50L * count)
                throw new InvalidOperationException($"{Path.GetFileName(stl)} isn't a binary STL. Save it again as binary STL.");
        }

        var source = Mesh.ReadStl(stl);
        if (source.Faces.Count == 0) throw new InvalidOperationException($"{Path.GetFileName(stl)} has no triangles.");
        var (minX, minY, minZ, maxX, maxY, maxZ) = Bounds(source);
        var tall = maxZ - minZ;
        if (tall < 1e-6) throw new InvalidOperationException($"{Path.GetFileName(stl)} is flat: it has no height to scale.");

        var s = heightMm / tall;
        var made = new Mesh();
        foreach (var t in source.Faces)
        {
            // The same shape, stood on the bed, with its left and right sides level and its front on y = 0.
            (double X, double Y, double Z) At((float X, float Y, float Z) v) =>
                ((v.X - (minX + maxX) / 2) * s, (v.Y - minY) * s, (v.Z - minZ) * s);
            made.Triangle(At(t[0]), At(t[1]), At(t[2]));
        }
        return made;
    }

    /// <summary>
    /// A copy of the model with raised words on it: on top with the words' bottom left at (<paramref name="x"/>,
    /// <paramref name="y"/>), or on the front with <paramref name="y"/> as the words' bottom in Z. Returns one part,
    /// or with <paramref name="separate"/> the model and the words as two parts in the same group (words on filament 2,
    /// starting at the surface, not 0.4 mm inside the model).
    /// </summary>
    public static List<GeneratedPart> Place(Mesh model, string text, string font, double capMm, bool front, double x, double y, double proud,
                                            bool separate = false)
    {
        text = text.Trim();
        if (text.Length == 0) throw new InvalidOperationException("Type the words.");
        if (capMm is < 2 or > 60) throw new InvalidOperationException("The words are 2 to 60 mm tall.");
        if (proud is < 0.2 or > 4) throw new InvalidOperationException("The words stand out 0.2 to 4 mm.");
        if (model.Faces.Count == 0) throw new InvalidOperationException("The model has no triangles.");

        // A copy: the words must not build into the model itself, which other words may also use.
        var made = new Mesh();
        foreach (var t in model.Faces) made.Triangle(t[0], t[1], t[2]);

        // The words must reach the model all along them: on a dome or a slope only the highest point would touch, and
        // the rest of the letters would hang in the air. Measure them, then look at the surface under their box.
        var (width, depth) = TextMesh.Measure(text, capMm, font);
        var words = separate ? new Mesh() : made;
        if (front)
        {
            // Joined: out from the frontmost point under the words, back to the deepest point, 0.4 mm into it.
            // Separate: back to the deepest point and no further, so the letters touch the surface all along (on the front
            // the value is Y: Low is the frontmost point, High the deepest; on a flat front both are 0).
            if (Under(made, front: true, x, y, x + width, y + depth) is { } face)
                words.AddTextFront(text, x, y, capMm, font, true,
                    proud: proud + Math.Max(0, -face.Low), into: separate ? face.High : Math.Max(0.3, face.High + 0.4));
            else
                words.AddTextFront(text, x, y, capMm, font, true, proud, into: separate ? 0 : 0.3);
        }
        else
        {
            var top = Bounds(made).MaxZ;
            // Joined: 0.4 mm into the lowest point under the words, so every letter reaches the model. Separate: the
            // bottom sits at that surface (the top itself when flat), so no thin layers print inside the model.
            // No higher than the highest point under them + proud: on a slope the words stay short, not tall blocks.
            var under = Under(made, front: false, x, y, x + width, y + depth);
            var baseZ = under is { } u ? (separate ? u.Low : u.Low - 0.4) : (separate ? top : top - 0.4);
            words.AddText(text, x, y, baseZ, (under?.High ?? top) + proud, capMm, font);
        }
        return separate
            ? new() { new("model", made, 1), new("words", words, 2) }
            : new() { new("model with words", made, 1) };
    }

    /// <summary>
    /// The model's surface inside a box under the words: the lowest and highest of Z for words on top (their depth is
    /// the box's y), or of Y for words on the front (their height is the box's z). At each sample only the surface you
    /// see counts: the nearest one to the words, so a face under an overhang doesn't set the depth. A 1 mm grid follows
    /// a dome or a slope. Null when no triangle is under the box.
    /// </summary>
    static (double Low, double High)? Under(Mesh m, bool front, double x0, double a0, double x1, double a1)
    {
        // Across and along are x and y for the top, x and z for the front; the value is the third axis.
        var near = new List<(double Ax, double Ay, double Av, double Bx, double By, double Bv, double Cx, double Cy, double Cv)>();
        foreach (var t in m.Faces)
        {
            var (ax, ay, av) = (t[0].X, front ? t[0].Z : t[0].Y, front ? t[0].Y : t[0].Z);
            var (bx, by, bv) = (t[1].X, front ? t[1].Z : t[1].Y, front ? t[1].Y : t[1].Z);
            var (cx, cy, cv) = (t[2].X, front ? t[2].Z : t[2].Y, front ? t[2].Y : t[2].Z);
            // Only a triangle whose own box meets the words' box can be under them.
            if (Math.Max(ax, Math.Max(bx, cx)) < x0 || Math.Min(ax, Math.Min(bx, cx)) > x1) continue;
            if (Math.Max(ay, Math.Max(by, cy)) < a0 || Math.Min(ay, Math.Min(by, cy)) > a1) continue;
            near.Add((ax, ay, av, bx, by, bv, cx, cy, cv));
        }
        if (near.Count == 0) return null;

        double low = double.MaxValue, high = double.MinValue;
        var steps = Math.Max(1, (int)Math.Ceiling(Math.Max(x1 - x0, a1 - a0)));   // about one sample a millimetre
        for (var i = 0; i <= steps; i++)
        for (var j = 0; j <= steps; j++)
        {
            var x = x0 + (x1 - x0) * i / steps;
            var a = a0 + (a1 - a0) * j / steps;
            // The surface you see at this spot: the highest Z on top, the smallest Y on the front.
            var seen = front ? double.MaxValue : double.MinValue;
            foreach (var p in near)
            {
                // Inside the triangle the surface is p0 + u (p1 - p0) + w (p2 - p0): u and w from 0 to 1, u + w at most 1.
                var den = (p.Bx - p.Ax) * (p.Cy - p.Ay) - (p.Cx - p.Ax) * (p.By - p.Ay);
                // Only a face that points out at the words counts: the far side of a box must not set the depth.
                if (den < 1e-9) continue;   // seen edge on, or facing away
                var u = ((x - p.Ax) * (p.Cy - p.Ay) - (p.Cx - p.Ax) * (a - p.Ay)) / den;
                var w = ((p.Bx - p.Ax) * (a - p.Ay) - (x - p.Ax) * (p.By - p.Ay)) / den;
                if (u < -0.01 || w < -0.01 || u + w > 1.01) continue;
                var v = p.Av + u * (p.Bv - p.Av) + w * (p.Cv - p.Av);
                seen = front ? Math.Min(seen, v) : Math.Max(seen, v);
            }
            if (seen == (front ? double.MaxValue : double.MinValue)) continue;   // nothing seen at this spot
            low = Math.Min(low, seen);
            high = Math.Max(high, seen);
        }
        return low == double.MaxValue ? null : (low, high);
    }

    static (double MinX, double MinY, double MinZ, double MaxX, double MaxY, double MaxZ) Bounds(Mesh m)
    {
        double minX = double.MaxValue, minY = double.MaxValue, minZ = double.MaxValue;
        double maxX = double.MinValue, maxY = double.MinValue, maxZ = double.MinValue;
        foreach (var t in m.Faces)
            foreach (var v in t)
            {
                minX = Math.Min(minX, v.X); maxX = Math.Max(maxX, v.X);
                minY = Math.Min(minY, v.Y); maxY = Math.Max(maxY, v.Y);
                minZ = Math.Min(minZ, v.Z); maxZ = Math.Max(maxZ, v.Z);
            }
        return (minX, minY, minZ, maxX, maxY, maxZ);
    }
}
