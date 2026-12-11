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
        using (var r = new BinaryReader(File.OpenRead(stl)))
        {
            if (r.BaseStream.Length < 84) throw new InvalidOperationException($"{Path.GetFileName(stl)} isn't an STL.");
            r.ReadBytes(80);
            var count = r.ReadUInt32();
            if (84 + 50L * count != r.BaseStream.Length)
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
    /// <paramref name="y"/>), or on the front with <paramref name="y"/> as the words' bottom in Z. Returns one part.
    /// </summary>
    public static List<GeneratedPart> Place(Mesh model, string text, string font, double capMm, bool front, double x, double y, double proud)
    {
        text = text.Trim();
        if (text.Length == 0) throw new InvalidOperationException("Type the words.");
        if (capMm is < 2 or > 60) throw new InvalidOperationException("The words are 2 to 60 mm tall.");
        if (proud is < 0.2 or > 4) throw new InvalidOperationException("The words stand out 0.2 to 4 mm.");
        if (model.Faces.Count == 0) throw new InvalidOperationException("The model has no triangles.");

        // A copy: the words must not build into the model itself, which other words may also use.
        var made = new Mesh();
        foreach (var t in model.Faces) made.Triangle(t[0], t[1], t[2]);

        if (front)
            made.AddTextFront(text, x, y, capMm, font, true, proud);   // from y = -proud to 0.3: 0.3 mm into the front
        else
        {
            var top = Bounds(made).MaxZ;
            made.AddText(text, x, y, top - 0.4, top + proud, capMm, font);   // 0.4 mm into the top, so it's one piece
        }
        return new() { new("model with words", made, 1) };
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
