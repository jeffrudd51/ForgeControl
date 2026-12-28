namespace ForgeControl.Services;

/// <summary>
/// A bearing that prints in one go and turns once it is off the bed: two rings with rollers between them. The rollers are
/// widest in the middle and sit in a groove in each ring, so nothing can fall out, and every side leans less than 45
/// degrees, so nothing needs supports. Sizes in mm.
/// </summary>
public static class Bearings
{
    public sealed record Size(string Name, double Bore, double Outside, double Wide);

    /// <summary>The usual ball bearings' sizes, and two bigger ones to stand things on.</summary>
    public static readonly Size[] Sizes =
    [
        new("608 (skateboard)", 8, 22, 7), new("6000", 10, 26, 8), new("6001", 12, 28, 8), new("6201", 12, 32, 10), new("6202", 15, 35, 11),
        new("6203", 17, 40, 12), new("6204", 20, 47, 14), new("6205", 25, 52, 15), new("Turntable 100 mm", 40, 100, 12), new("Turntable 160 mm", 80, 160, 14),
    ];

    public static Size Named(string name) => Sizes.FirstOrDefault(s => s.Name == name) ?? throw new InvalidOperationException($"No size {name}.");

    /// <summary>What the sizes come to: the rollers' circle, how thick they are at the ends, how much more in the middle, how many.</summary>
    public static (double Ring, double Roller, double Bulge, int Count) Plan(Size s, double gap)
    {
        double ri = s.Bore / 2, ro = s.Outside / 2, wall = Math.Clamp((ro - ri) * 0.17, 1, 6);
        var most = (ro - ri) / 2 - wall - gap;                                  // the roller's radius where it is widest
        most = Math.Min(most, s.Wide * 0.75);
        var bulge = Math.Clamp(s.Wide * 0.12, 0.7, 1.4);
        var ring = (ri + ro) / 2;
        var count = (int)Math.Floor(Math.PI / Math.Asin((most + gap / 2 + 0.05) / ring));
        return (ring, most - bulge, bulge, count);
    }

    public static List<GeneratedPart> Make(Size s, double gap)
    {
        if (gap is < 0.1 or > 0.5) throw new InvalidOperationException("The gap is 0.1 to 0.5 mm.");
        var (ring, roller, bulge, count) = Plan(s, gap);
        double h = s.Wide, mid = h / 2;
        // The first and last bit is drawn in a little: the first layer spreads, and would weld the parts together.
        double[] z = [0, 0.4, 1.0, mid - 0.3, mid + 0.3, h - 1.0, h - 0.4, h];
        double Out(double at) => bulge * Math.Clamp(at < mid ? (at - 1) / (mid - 1.3) : (h - 1 - at) / (mid - 1.3), 0, 1);
        double Ease(double at) => at < 0.2 ? 0.25 : at > h - 0.2 ? 0.2 : 0;
        int Round(double r) => Math.Clamp((int)Math.Ceiling(2 * Math.PI * r / 0.5), 48, 360);
        double ri = s.Bore / 2 + 0.05, ro = s.Outside / 2;

        var m = new Mesh();
        double[] sides = [0, 0.4, h - 0.4, h];
        double Corner(double at) => at < 0.2 || at > h - 0.2 ? 0.4 : 0;
        m.Radial(Round(ro), sides, (_, j) => ro - Corner(sides[j]), z, (_, j) => ring + roller + gap + Out(z[j]) + Ease(z[j]));
        m.Radial(Round(ring), z, (_, j) => ring - roller - gap - Out(z[j]) - Ease(z[j]), sides, (_, j) => ri + Corner(sides[j]));
        for (var i = 0; i < count; i++)
        {
            var a = 2 * Math.PI * i / count;
            m.Merge(new Mesh().Radial(Round(roller + bulge), z, (_, j) => roller + Out(z[j]) - Ease(z[j])).Shifted(ring * Math.Cos(a), ring * Math.Sin(a)));
        }
        return [new("bearing", m)];
    }
}
