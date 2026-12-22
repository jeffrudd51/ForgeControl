using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// A picture frame that lights a lithophane from behind with a flat LED board (the USB "lithophane backlight" boards).
/// Three pieces, printed without supports: the front, a box printed face down with a pocket for the picture; four corner
/// posts that stand on the picture's corners and hold the board off it, so the single LEDs don't show; and a vented back
/// that pushes in behind the board, with a gap for the cable. The picture goes in with its flat side to the light.
/// </summary>
public static class LightFrame
{
    /// <summary>
    /// The picture's size as printed (without a stand's tab) and its thickness; the board's two sides, in either order:
    /// it's turned the way the picture is.
    /// </summary>
    public sealed record Spec(double PictureW, double PictureH, double Thick, double BoardLong = 156, double BoardShort = 120);

    public const string All = "frame", Front = "front", Back = "back";

    const double Face = 2.4, Lip = 2, Play = 0.6, Wall = 2.6, Gap = 16, Board = 1.8, Rim = 8, Plate = 2.4;

    static (double W, double H) BoardOf(Spec s)
    {
        var (l, k) = (Math.Max(s.BoardLong, s.BoardShort), Math.Min(s.BoardLong, s.BoardShort));
        return s.PictureW >= s.PictureH ? (l, k) : (k, l);
    }

    /// <summary>The room inside the walls: the board's, and always a little more than the picture's, for a ledge.</summary>
    static (double W, double H) Inside(Spec s)
    {
        var (w, h) = BoardOf(s);
        return (Math.Max(w + Play, s.PictureW + Play + 2), Math.Max(h + Play, s.PictureH + Play + 2));
    }

    static double Ledge(Spec s) => Face + s.Thick + 0.2 + Gap;

    /// <summary>The finished frame: width, height and depth.</summary>
    public static (double W, double H, double D) Outside(Spec s)
    {
        var (w, h) = Inside(s);
        return (w + 2 * Wall, h + 2 * Wall, Ledge(s) + Board + Rim + Plate);
    }

    public static void Validate(Spec s)
    {
        if (s.PictureW < 20 || s.PictureH < 20) throw new InvalidOperationException("The picture is too small for a light frame.");
        if (s.Thick is < 0.4 or > 12) throw new InvalidOperationException("The picture is 0.4 to 12 mm thick.");
        if (Math.Min(s.BoardLong, s.BoardShort) < 30 || Math.Max(s.BoardLong, s.BoardShort) > 250) throw new InvalidOperationException("The LED board is 30 to 250 mm.");
        var (w, h) = BoardOf(s);
        var fits = Math.Min(w / s.PictureW, h / s.PictureH);
        if (fits < 1 - 1e-6)
            throw new InvalidOperationException($"The picture is bigger than the LED board, so its edges would be dark. " +
                $"Set the longest side to {Math.Floor(Math.Max(s.PictureW, s.PictureH) * fits):0} mm or less for this photo and board.");
    }

    /// <summary>The pieces for the slicer, all in filament 1: everything, or just the front (with the posts) or the back.</summary>
    public static List<GeneratedPart> Make(Spec s, string what = All)
    {
        Validate(s);
        var parts = new List<GeneratedPart>();
        var (front, back) = (FrontPiece(s), BackPiece(s));
        var sizes = new[] { front, back, Posts() }.Select(Lithophane.Size).Select(z => (z.W, z.D, true)).ToList();
        if (what == All && OnePlate.Pack(270, 270, sizes) == null)
            throw new InvalidOperationException("The front and the back don't fit on one plate together. Make them one at a time: pick Light frame, just the front, then just the back.");
        if (what != Back)
        {
            parts.Add(new GeneratedPart("front", front, 1, "front"));
            parts.Add(new GeneratedPart("posts", Posts(), 1, "posts"));
        }
        if (what != Front) parts.Add(new GeneratedPart("back", back, 1, "back"));
        return parts;
    }

    /// <summary>One step of a wall's outline: half its width and height there, its height off the bed, its corner radius.</summary>
    readonly record struct Step(double X, double Y, double Z, double R = 0.2);

    /// <summary>
    /// A closed ring: the outline <paramref name="steps"/> carried round a rounded rectangle. The outline goes up the
    /// outside and down the inside, so the faces look outwards.
    /// </summary>
    static Mesh Ring(IReadOnlyList<Step> steps)
    {
        var loops = steps.Select(p => Mesh.RoundedRect(-p.X, -p.Y, p.X, p.Y, p.R)).ToList();
        var m = new Mesh();
        for (var k = 0; k < steps.Count; k++)
        {
            var next = (k + 1) % steps.Count;
            var (a, b, za, zb) = (loops[k], loops[next], steps[k].Z, steps[next].Z);
            for (var i = 0; i < a.Count; i++)
            {
                var j = (i + 1) % a.Count;
                m.Triangle((a[i].X, a[i].Y, za), (a[j].X, a[j].Y, za), (b[j].X, b[j].Y, zb));
                m.Triangle((a[i].X, a[i].Y, za), (b[j].X, b[j].Y, zb), (b[i].X, b[i].Y, zb));
            }
        }
        return m;
    }

    static Mesh FrontPiece(Spec s)
    {
        var (iw, ih) = Inside(s);
        var (ow, oh, depth) = Outside(s);
        var ledge = Ledge(s);
        double ox = ow / 2, oy = oh / 2, bx = iw / 2, by = ih / 2;                                // outside, and the board's room
        double px = (s.PictureW + Play) / 2, py = (s.PictureH + Play) / 2;                        // the picture's pocket
        double vx = s.PictureW / 2 - Lip, vy = s.PictureH / 2 - Lip;                              // what shows
        const double slant = 1.6;
        var steps = new List<Step>
        {
            new(ox - slant, oy - slant, 0, 3 - slant), new(ox, oy, slant, 3), new(ox, oy, depth, 3),
            new(bx, by, depth), new(bx, by, ledge),
        };
        // A small picture in a big frame: hollow between the picture's pocket and the wall, not a solid block.
        const double shelf = 2, ring = 3;
        if (Math.Min(bx - px, by - py) >= shelf + ring + 4)
            steps.AddRange([new(bx - shelf, by - shelf, ledge), new(bx - shelf, by - shelf, Face), new(px + ring, py + ring, Face), new(px + ring, py + ring, ledge)]);
        steps.AddRange([new(px, py, ledge), new(px, py, Face), new(vx, vy, Face), new(vx, vy, slant), new(vx + slant, vy + slant, 0)]);
        return Ring(steps);
    }

    /// <summary>Four L-shaped posts: one stands in each corner of the pocket, on the picture, and the board rests on them.</summary>
    static Mesh Posts()
    {
        const double leg = 10, thick = 2.4, apart = 18;
        var m = new Mesh();
        for (var i = 0; i < 4; i++)
        {
            double x = i % 2 * apart, y = i / 2 * apart;
            m.Prism([(x, y), (x + leg, y), (x + leg, y + thick), (x + thick, y + thick)], 0, Gap + 0.2);
            m.Prism([(x, y), (x + thick, y + thick), (x + thick, y + leg), (x, y + leg)], 0, Gap + 0.2);
        }
        return m;
    }

    /// <summary>The back, printed outside down: a vented plate with a rim that presses on the board's edge.</summary>
    static Mesh BackPiece(Spec s)
    {
        var (iw, ih) = Inside(s);
        double x = iw / 2 - 0.15, y = ih / 2 - 0.15;
        const double rim = 2.4, half = 7, deep = 9;                     // the cable's gap: 14 mm wide, 9 deep, at the bottom edge
        var m = new Mesh();
        // The plate, round the gap and round the vents.
        double low = -y + deep, vent0 = low + 7, vent1 = y - 14, side = x - 14;
        m.Box(-x, -y, 0, -half, low, Plate);
        m.Box(half, -y, 0, x, low, Plate);
        m.Box(-x, low, 0, x, vent0, Plate);
        m.Box(-x, vent1, 0, x, y, Plate);
        const double slot = 3;
        var slots = Math.Max(1, (int)((2 * side + 6) / 9));
        var bar = (2 * side - slots * slot) / (slots + 1);
        for (var i = 0; i <= slots; i++)
        {
            var x0 = i == 0 ? -x : -side + i * (bar + slot);
            var x1 = i == slots ? x : -side + i * (bar + slot) + bar;
            m.Box(x0, vent0, 0, x1, vent1, Plate);
        }
        // The rim, open at the cable's gap.
        const double top = Plate + Rim;
        m.Box(-x, -y, Plate, -half, -y + rim, top);
        m.Box(half, -y, Plate, x, -y + rim, top);
        m.Box(-x, y - rim, Plate, x, y, top);
        m.Box(-x, -y + rim, Plate, -x + rim, y - rim, top);
        m.Box(x - rim, -y + rim, Plate, x, y - rim, top);
        // Thin ribs that grip the frame's wall.
        const double grip = 0.25;
        foreach (var at in new[] { -0.6, 0.6 })
        {
            m.Box(at * x - 0.5, -y - grip, Plate, at * x + 0.5, -y, top - 1);
            m.Box(at * x - 0.5, y, Plate, at * x + 0.5, y + grip, top - 1);
            m.Box(-x - grip, at * y - 0.5, Plate, -x, at * y + 0.5, top - 1);
            m.Box(x, at * y - 0.5, Plate, x + grip, at * y + 0.5, top - 1);
        }
        return m;
    }

    /// <summary>The pieces to look at: the front turned face up, beside the rest.</summary>
    public static byte[] Preview(IReadOnlyList<GeneratedPart> parts, Color color)
    {
        var list = new List<(Mesh, Color, double)>();
        double x = 0;
        foreach (var p in parts)
        {
            var mesh = p.Name == "front" ? p.Mesh.Rotated180X(p.Mesh.Faces.SelectMany(f => f).Max(v => v.Z)) : p.Mesh;
            var (min, max) = (mesh.Faces.SelectMany(f => f).Min(v => v.X), mesh.Faces.SelectMany(f => f).Max(v => v.X));
            list.Add((mesh, color, x - min));
            x += max - min + 12;
        }
        return Generators.PreviewOf(list);
    }

    /// <summary>The choices for "What to make".</summary>
    public static readonly (string Text, string Tag)[] Choices =
    [
        ("The picture", "picture"), ("A light frame for an LED board", All),
        ("Light frame, just the front", Front), ("Light frame, just the back", Back),
    ];

    /// <summary>What to know before printing it.</summary>
    public static string Note(Spec s)
    {
        var (w, h, d) = Outside(s);
        var (bw, bh) = BoardOf(s);
        return $"{w:0} × {h:0} mm and {d:0} mm deep, for a {s.PictureW:0} × {s.PictureH:0} mm picture and a {bw:0} × {bh:0} mm LED board. " +
               "Dark filament hides the light best. Put together, face down: the picture with its flat side up, a post in each corner, the board with its LEDs down, then the back.";
    }
}
