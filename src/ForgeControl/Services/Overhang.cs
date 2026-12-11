using System;

namespace ForgeControl.Services;

/// <summary>
/// What a model needs under it: the part of its surface that faces down steeply enough to print in the air.
/// </summary>
public static class Overhang
{
    /// <summary>
    /// The part of a model's surface (0 to 1) that faces down more than 45° off the bed, and is higher than 0.5 mm: the
    /// faces that need supports. A face on the bed holds the model up, so it doesn't count.
    /// </summary>
    public static double DownFacing(Mesh mesh)
    {
        double down = 0, all = 0;
        const double flat = -0.70710678118654752;   // cos 45°
        foreach (var t in mesh.Faces)
        {
            double ax = t[1].X - t[0].X, ay = t[1].Y - t[0].Y, az = t[1].Z - t[0].Z;
            double bx = t[2].X - t[0].X, by = t[2].Y - t[0].Y, bz = t[2].Z - t[0].Z;
            double cx = ay * bz - az * by, cy = az * bx - ax * bz, cz = ax * by - ay * bx;
            var len = Math.Sqrt(cx * cx + cy * cy + cz * cz);
            if (len < 1e-12) continue;
            var area = len / 2;
            all += area;
            if (cz / len >= flat) continue;   // not facing down steeply
            if (Math.Min(t[0].Z, Math.Min(t[1].Z, t[2].Z)) <= 0.5) continue;   // it sits on the bed
            down += area;
        }
        return all > 0 ? down / all : 0;
    }

    /// <summary>1 % or more of the surface faces down steeply: the model needs tree supports.</summary>
    public static bool NeedsSupports(Mesh mesh) => DownFacing(mesh) >= 0.01;

    /// <summary>The line the Make window shows for a model.</summary>
    public static string Line(Mesh mesh) => NeedsSupports(mesh)
        ? "With tree supports (the model has overhangs)."
        : "No supports needed.";
}
