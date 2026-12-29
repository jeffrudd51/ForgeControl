using System.Windows;
using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// Desk stands made to measure for a phone. They print standing up, in one piece with no supports: a foot, a seat with a
/// lip and a gap for the charging cable, and a back that leans, in a few styles. Sizes in mm.
/// </summary>
public static class PhoneStands
{
    public sealed record Phone(string Name, double High, double Wide, double Thick);

    /// <summary>The phones by maker, newest first, without a case. A folding phone is folded shut, unless it says so.</summary>
    public static readonly (string Maker, Phone[] Phones)[] Phones =
    [
        ("Apple", [
            new("iPhone 18 Pro Max", 163.4, 78, 8.8), new("iPhone 18 Pro", 150, 71.9, 8.8), new("iPhone Duo", 117.8, 84.1, 11.3),
            new("iPhone 17 Pro Max", 163.4, 78, 8.8), new("iPhone 17 Pro", 150, 71.9, 8.8), new("iPhone 17", 149.6, 71.5, 8), new("iPhone Air", 156.2, 74.7, 5.6),
            new("iPhone 16 Pro Max", 163, 77.6, 8.3), new("iPhone 16 Pro", 149.6, 71.5, 8.3), new("iPhone 16 Plus", 160.9, 77.8, 7.8), new("iPhone 16", 147.6, 71.6, 7.8), new("iPhone 16e", 146.7, 71.5, 7.8),
            new("iPhone 15 Pro Max", 159.9, 76.7, 8.3), new("iPhone 15 Pro", 146.6, 70.6, 8.3), new("iPhone 15 Plus", 160.9, 77.8, 7.8), new("iPhone 15", 147.6, 71.6, 7.8),
            new("iPhone 14 Pro Max", 160.7, 77.6, 7.9), new("iPhone 14 Pro", 147.5, 71.5, 7.9), new("iPhone 14 Plus", 160.8, 78.1, 7.8), new("iPhone 14", 146.7, 71.5, 7.8),
            new("iPhone 13 Pro Max", 160.8, 78.1, 7.7), new("iPhone 13 Pro", 146.7, 71.5, 7.7), new("iPhone 13", 146.7, 71.5, 7.7), new("iPhone 13 mini", 131.5, 64.2, 7.7),
            new("iPhone 12 Pro Max", 160.8, 78.1, 7.4), new("iPhone 12 Pro", 146.7, 71.5, 7.4), new("iPhone 12", 146.7, 71.5, 7.4), new("iPhone 12 mini", 131.5, 64.2, 7.4),
            new("iPhone 11 Pro Max", 158, 77.8, 8.1), new("iPhone 11 Pro", 144, 71.4, 8.1), new("iPhone 11", 150.9, 75.7, 8.3),
            new("iPhone SE (2020 and 2022)", 138.4, 67.3, 7.3),
        ]),
        ("Samsung", [
            new("Galaxy S26 Ultra", 163.6, 78.1, 7.9), new("Galaxy S26+", 158.4, 75.8, 7.3), new("Galaxy S26", 149.6, 71.7, 7.2),
            new("Galaxy S25 Ultra", 162.8, 77.6, 8.2), new("Galaxy S25 Edge", 158.2, 75.6, 5.8), new("Galaxy S25+", 158.4, 75.8, 7.3), new("Galaxy S25", 146.9, 70.5, 7.2), new("Galaxy S25 FE", 161.3, 76.6, 7.4),
            new("Galaxy S24 Ultra", 162.3, 79, 8.6), new("Galaxy S24+", 158.5, 75.9, 7.7), new("Galaxy S24", 147, 70.6, 7.6), new("Galaxy S24 FE", 162, 77.3, 8),
            new("Galaxy S23 Ultra", 163.4, 78.1, 8.9), new("Galaxy S23+", 157.8, 76.2, 7.6), new("Galaxy S23", 146.3, 70.9, 7.6), new("Galaxy S23 FE", 158, 76.5, 8.2),
            new("Galaxy S22 Ultra", 163.3, 77.9, 8.9), new("Galaxy S22+", 157.4, 75.8, 7.6), new("Galaxy S22", 146, 70.6, 7.6),
            new("Galaxy S21 Ultra", 165.1, 75.6, 8.9), new("Galaxy S21+", 161.5, 75.6, 7.8), new("Galaxy S21", 151.7, 71.2, 7.9),
            new("Galaxy Z Fold7", 158.4, 72.8, 8.9), new("Galaxy Z Fold6", 153.5, 68.1, 12.1), new("Galaxy Z Flip7 (open)", 166.7, 75.2, 6.5), new("Galaxy Z Flip6 (open)", 165.1, 71.9, 6.9),
            new("Galaxy A56", 162.2, 77.5, 7.4), new("Galaxy A55", 161.1, 77.4, 8.2), new("Galaxy A54", 158.2, 76.7, 8.2), new("Galaxy A36", 162.9, 78.2, 7.4), new("Galaxy A35", 161.7, 78, 8.2),
            new("Galaxy A26", 164, 77.5, 7.7), new("Galaxy A25", 161, 76.5, 8.3), new("Galaxy A16", 164.4, 77.9, 7.9), new("Galaxy A15", 160.1, 76.8, 8.4),
        ]),
        ("Google", [
            new("Pixel 11 Pro XL", 162.7, 76.5, 8.5), new("Pixel 11 Pro", 152.7, 71.9, 8.4),
            new("Pixel 10 Pro XL", 162.8, 76.6, 8.5), new("Pixel 10 Pro", 152.8, 72, 8.5), new("Pixel 10", 152.8, 72, 8.6),
            new("Pixel 9 Pro XL", 162.8, 76.6, 8.5), new("Pixel 9 Pro", 152.8, 72, 8.5), new("Pixel 9", 152.8, 72, 8.5), new("Pixel 9a", 154.7, 73.3, 8.9),
            new("Pixel 8 Pro", 162.6, 76.5, 8.8), new("Pixel 8", 150.5, 70.8, 8.9), new("Pixel 8a", 152.1, 72.7, 8.9),
            new("Pixel 7 Pro", 162.9, 76.6, 8.9), new("Pixel 7", 155.6, 73.2, 8.7), new("Pixel 7a", 152, 72.9, 9),
            new("Pixel 6 Pro", 163.9, 75.9, 8.9), new("Pixel 6", 158.6, 74.8, 8.9), new("Pixel 6a", 152.2, 71.8, 8.9),
        ]),
        ("OnePlus", [new("OnePlus 15", 161.4, 76.7, 8.2), new("OnePlus 13", 162.9, 76.5, 8.9), new("OnePlus 13R", 161.7, 75.8, 8), new("OnePlus 12", 164.3, 75.8, 9.2)]),
        ("Motorola", [new("Moto G Power (2025)", 166.6, 77.1, 8.7), new("Moto G (2025)", 167.2, 76.4, 8.2)]),
        ("Nothing", [new("Phone (3)", 160.6, 75.6, 9), new("Phone (3a)", 163.5, 77.5, 8.4)]),
    ];

    public static readonly (string Text, string Tag)[] Styles =
        [("Flames", "flames"), ("Honeycomb", "honeycomb"), ("Mountains", "mountains"), ("Sunrise", "sunrise"), ("Slats", "slats"), ("Cat", "cat"), ("Plain", "plain")];

    /// <summary>What a case adds to the thickness; its width follows.</summary>
    public static readonly (string Text, string Tag)[] Cases = [("No case", "0"), ("Slim case", "3"), ("Tough case", "6")];

    /// <param name="Case">What the case adds to the phone's thickness.</param>
    /// <param name="Lean">How far it leans back, in degrees.</param>
    /// <param name="Words">On the foot in front of the phone, in the second color.</param>
    public sealed record Spec(Phone Phone, string Style, double Case = 3, double Lean = 20, bool Cable = true, string Words = "", string Font = "Segoe UI");

    public sealed record Made(List<GeneratedPart> Parts, double Wide, double Deep, double High);

    const double Foot = 4, Back = 4.5, Lip = 3.2, LipHigh = 9, Gap = 17;

    public static Made Make(Spec s)
    {
        if (s.Phone.High is < 80 or > 300 || s.Phone.Wide is < 45 or > 220 || s.Phone.Thick is < 4 or > 25)
            throw new InvalidOperationException("A phone is 80 to 300 mm high, 45 to 220 mm wide and 4 to 25 mm thick.");
        if (s.Lean is < 10 or > 35) throw new InvalidOperationException("It leans back 10 to 35 degrees.");
        double lean = s.Lean * Math.PI / 180, sin = Math.Sin(lean), cos = Math.Cos(lean);
        double wide = s.Phone.Wide + (s.Case > 0 ? s.Case * 0.8 : 0), slot = s.Phone.Thick + s.Case + 0.8;
        // Under the phone: room for a plug and the bend of its cable.
        double seat = Foot + (s.Cable ? 26 : 5);
        // Shapes that show round the phone are bigger than it; the others stop behind it.
        var shows = s.Style is "flames" or "mountains" or "cat" or "sunrise";
        double w = shows ? wide + 26 : Math.Min(wide - 6, 74), top = s.Style == "sunrise" ? s.Phone.High * 0.8 : shows ? s.Phone.High : s.Phone.High * 0.64;
        double body = Math.Max(Math.Min(wide - 4, 80), Gap + 30);

        // Seen from the side, y back and z up: the phone's back meets its seat at (0, seat), and the seat rises to the front.
        (double Y, double Z) At(double t, double out_) => (t * sin - out_ * cos, seat + t * cos + out_ * sin);

        // ---- the back, drawn flat and then leaned ----
        var low = -(seat - 1.2 - Back * sin) / cos;   // it ends inside the foot
        var grid = Field.Grid.Around(-w / 2 - 2, low, w / 2 + 2, top * 1.3 + 6, 0.2, 2);
        var (back, lines) = Style(s.Style, grid, w, top, low, body);
        // What is wider than the seat grows out from it, so none of it starts in the air.
        back = back.Keep(Field.Of(grid, (x, t) => (body / 2 + Math.Max(0, t + 10) - Math.Abs(x)) * 0.7));
        if (s.Cable)
            // Through the back for the cable, with a pointed top that needs nothing under it.
            back = back.Cut(Field.Of(grid, (x, t) => Math.Min(Gap / 2 - Math.Abs(x), 6 - t - Math.Abs(x) * 1.1)));
        back = back.Keep(Field.Of(grid, (_, t) => t - low));
        // Its lines are cut a little way into the front.
        double cut = lines == null ? 0 : 1;
        var mesh = new Mesh();
        void Lean(Field f, double from, double to) => mesh.Merge(new Mesh().Raise(f, from, to).Turned((x, t, d) => { var (y, z) = At(t, d); return (x, y, z); }));
        Lean(back, -Back, -cut);
        if (lines != null) Lean(back.Cut(lines), -cut - 0.01, 0);

        // ---- the seat and its lip, solid down to the foot ----
        var side = Field.Grid.Around(-slot - 30, 0, 40, seat + 40, 0.15, 2);
        var profile = Field.Of(side, (y, z) =>
        {
            // Along the seat to the front, and up from it along the phone.
            double from = -y * cos + (z - seat) * sin, up = y * sin + (z - seat) * cos;
            var under = Math.Min(Math.Min(-up, from + Back - 0.5), slot + Lip - from);
            var lip = Math.Min(Math.Min(from - slot, slot + Lip - from), Math.Min(LipHigh - up, up + 6));
            // Its front goes straight down from the lip.
            var front = z < seat + (slot + Lip) * sin ? y + (slot + Lip) * cos : 9;
            return Math.Min(Math.Min(Math.Max(under, lip), front), z - 1.2);
        });
        profile = profile.Soften(0.8);
        void Block(double x0, double x1) => mesh.Merge(new Mesh().Raise(profile, 0, x1 - x0).Turned((y, z, x) => (x + x0, y, z)));
        if (s.Cable) { Block(-body / 2, -Gap / 2); Block(Gap / 2, body / 2); }
        else Block(-body / 2, body / 2);

        // ---- a rib behind each side, and the foot under all of it ----
        double reach = Math.Max(s.Phone.High * 0.5 * sin + 24, 46), ribTop = Math.Min(top * 0.6, shows ? 95 : 80);
        var behind = Field.Grid.Around(-4, 0, reach + 4, seat + top, 0.2, 2);
        var (ry, rz) = At(ribTop, -Back);
        var rib = Field.Of(behind, (y, z) =>
        {
            // Below a line from the foot's end up to the back, and behind the back's front face.
            double dy = ry - (reach - 5), dz = rz - Foot, line = ((y - (reach - 5)) * dz - (z - Foot) * dy) / Math.Sqrt(dy * dy + dz * dz);
            return Math.Min(Math.Min(-line, z - 1.2), y * cos - (z - seat) * sin - Back + 1.5);
        }).Soften(1.5);
        var ribs = Math.Max(Gap / 2 + 2, Math.Min(body, w) / 2 - 12);
        foreach (var x in new[] { -ribs - 2, ribs - 2 }) mesh.Merge(new Mesh().Raise(rib, 0, 4).Turned((y, z, d) => (d + x, y, z)));

        var words = s.Words.Trim();
        double front0 = -(slot + Lip) * cos, apron = words.Length > 0 ? 15 : 6, y0 = front0 - apron, y1 = reach;
        double foot = Math.Max(body + 6, Math.Min(w, 90));
        var flat = Field.Of(Field.Grid.Around(-foot / 2, y0, foot / 2, y1, 0.2, 2), Field.Rect(0, (y0 + y1) / 2, foot, y1 - y0, 8));
        mesh.Raise(flat.Grow(-0.5), 0, 0.5).Raise(flat, 0.5, Foot - 0.5).Raise(flat.Grow(-0.5), Foot - 0.5, Foot);
        List<GeneratedPart> parts = [new("stand", mesh)];

        if (words.Length > 0)
        {
            var text = TextMesh.Geometry(words, 7, s.Font, true);
            var b = text.Bounds;
            var k = Math.Min(1 / TextMesh.CellsPerMm, (foot - 12) / b.Width);
            text.Transform = new MatrixTransform(k, 0, 0, -k, -(b.Left + b.Width / 2) * k, y0 + 7.5 + (b.Top + b.Height / 2) * k);
            var letters = new Mesh();
            CityMap.Stand(letters, text, Foot - 0.2, Foot + 0.8);
            parts.Add(new("words", letters, 2));
        }
        var all = mesh.Faces.SelectMany(t => t).ToList();
        return new(parts, all.Max(v => v.X) - all.Min(v => v.X), all.Max(v => v.Y) - all.Min(v => v.Y), all.Max(v => v.Z));
    }

    // ---- the backs: across from the middle, up from the phone's bottom edge ------------------------------------

    static (Field Back, Field? Lines) Style(string style, Field.Grid g, double w, double top, double low, double body)
    {
        // Every back has the same strong lower part, as wide as the seat.
        var root = Field.Of(g, Field.Rect(0, (low + 16) / 2 - 10, body, 16 - low + 20, 6));
        double Column(double x, double t, double y0, double y1, double wide, double r) => Field.Rect(0, (y0 + y1) / 2, wide, y1 - y0, r)(x, t);
        switch (style)
        {
            case "flames":
            {
                // Tongues that narrow and sway: (across, half as wide, high, sway), in shares of the width and the height.
                (double X, double Half, double High, double Sway)[] tongues =
                    [(0.02, 0.2, 1.24, 0.09), (-0.2, 0.17, 1.12, -0.09), (0.24, 0.16, 1.03, 0.1), (-0.37, 0.12, 0.82, -0.06), (0.4, 0.1, 0.72, 0.05)];
                Field Fire(double size, double line) => Field.Of(g, (x, t) =>
                {
                    var v = -9.0;
                    foreach (var f in tongues)
                    {
                        double high = top * f.High * size, u = Math.Clamp(t / high, 0, 1);
                        // Full low down, then in to a point, with the tip curling over.
                        double half = f.Half * w * line * (u < 0.35 ? 1 + 0.25 * Math.Sin(Math.PI * u / 0.7) : 1.25 * Math.Pow((1 - u) / 0.65, 1.25));
                        double mid = f.X * w * (0.92 + 0.12 * u) + f.Sway * w * Math.Sin(u * 6.4) * u;
                        v = Math.Max(v, Math.Min(half - Math.Abs(x - mid), Math.Min(high - t, t + 4)));
                    }
                    return v;
                }).Again();
                var fire = Fire(1, 1).Join(root).Soften(0.8);
                var inner = Fire(0.86, 0.62);
                return (fire, inner.Band(0, 1.8).Join(Fire(0.62, 0.3).Band(0, 1.5)).Keep(fire.Grow(-2)));
            }
            case "mountains":
            {
                (double X, double High)[] peaks = [(-0.5, 0.72), (-0.34, 0.98), (-0.2, 0.84), (0.03, 1.24), (0.2, 0.96), (0.33, 1.08), (0.5, 0.7)];
                double Ridge(double x)
                {
                    var u = x / w;
                    for (var i = 1; i < peaks.Length; i++)
                        if (u <= peaks[i].X) { var (a, b) = (peaks[i - 1], peaks[i]); return top * (a.High + (b.High - a.High) * Math.Clamp((u - a.X) / (b.X - a.X), 0, 1)); }
                    return top * 0.5;
                }
                var range = Field.Of(g, (x, t) => Math.Min(Math.Min((Ridge(x) - t) * 0.5, w / 2 - Math.Abs(x)), t + 4)).Again().Join(root).Soften(0.6);
                // The snow on each peak ends in a zigzag, and a lower range stands in front.
                double Zig(double x, double one) => Math.Abs(Math.IEEERemainder(x, one)) * 2 / one;
                var lines = Field.Of(g, (x, t) =>
                {
                    double snow = top * 0.93 + 9 * Zig(x + 3, 13) - 4 * Zig(x, 31), near = top * (0.56 + 0.2 * (1 - Zig(x - w * 0.12, w * 0.55)) + 0.05 * Zig(x, 17)), front = top * (0.3 + 0.17 * (1 - Zig(x + w * 0.2, w * 0.7)));
                    return Math.Max(0.55 - Math.Abs(t - snow) * 0.45, Math.Max(0.6 - Math.Abs(t - near) * 0.6, 0.6 - Math.Abs(t - front) * 0.7));
                });
                return (range, lines.Again().Grow(0.7).Keep(range.Grow(-1.5)));
            }
            case "cat":
            {
                // It looks over the phone: its eyes are just above the phone's top, under two ears.
                double r = w / 2, brow = top + 24;
                var shape = Field.Of(g, (x, t) =>
                {
                    double a = Math.Abs(x), head = Field.Rect(0, (brow - 60) / 2, w, brow + 60, 20)(x, t);
                    // An ear: wide at the head and pointed over its outer side.
                    double ear = Math.Min(Math.Min((r - 3 - a) + (brow + 4 - t) * 0.16, (a - r * 0.28) * 0.82 - (t - brow) * 0.72), t - brow + 20);
                    return Math.Max(head, ear);
                }).Again().Join(root).Soften(1.5);
                double Drop(double x, double t, double cx, double cy, double size) =>
                    t < cy + size * 0.707 ? size - Math.Sqrt((x - cx) * (x - cx) + (t - cy) * (t - cy)) : (cy + size * 1.414 - t - Math.Abs(x - cx)) * 0.707;
                var eyes = Field.Of(g, (x, t) => Math.Max(Drop(x, t, -r * 0.42, top + 9, 5.5), Drop(x, t, r * 0.42, top + 9, 5.5)));
                var ears = Field.Of(g, (x, t) => shape.At(x, t) - 6).Keep(Field.Of(g, (x, t) => t - brow - 1));
                // A nose and whiskers, for when the phone is out.
                var face = Field.Of(g, (x, t) =>
                {
                    double a = Math.Abs(x), v = Drop(x, -t, 0, -(top - 12), 4);
                    foreach (var (y0, y1) in new[] { (-14.0, -9.0), (-19, -19), (-24, -29) }) v = Math.Max(v, Field.Bar(a, t, r * 0.42, top + y0, r * 0.84, top + y1, 1.2));
                    return Math.Max(v, 1.2 - Math.Abs(Math.Sqrt((a - 6) * (a - 6) + (t - top + 19) * (t - top + 19)) - 6) - (t > top - 19 ? 9 : 0));
                });
                return (shape.Cut(eyes), ears.Join(face));
            }
            case "sunrise":
            {
                // Rays from the seat's middle inside an arch.
                double r = Math.Min(w / 2, top * 0.6), mid = top - r + 6;
                var arch = Field.Of(g, (x, t) => t > mid ? r - Math.Sqrt(x * x + (t - mid) * (t - mid)) : Math.Min(r - Math.Abs(x), t + 6));
                var rays = Field.Of(g, (x, t) =>
                {
                    double a = Math.Atan2(t - 8, x), d = Math.Sqrt(x * x + (t - 8) * (t - 8)), one = Math.PI / 11;
                    if (t < 8 || Math.Abs(x) > (t - 8) * 0.8) return -9;
                    // Each ends in a point, which closes by itself.
                    var off = Math.Abs(Math.IEEERemainder(a - Math.PI / 2, one)) * d;
                    return Math.Min(Math.Min(one * 0.29 * d - off, d - 26), (arch.At(x, t) - 6 - off) * 0.7);
                });
                return (arch.Cut(rays).Join(root).Soften(0.6), null);
            }
            case "honeycomb":
            {
                var plate = Field.Of(g, (x, t) => Column(x, t, -6, top, w, 12));
                // Points up: the top of each hole closes by itself.
                double size = 7.2, dx = (size * 2 + 3) * 0.866, dy = dx * 0.866;
                var holes = Field.Of(g, (x, t) =>
                {
                    int row = (int)Math.Round((t - 24) / dy);
                    var best = -9.0;
                    for (var r = row - 1; r <= row + 1; r++)
                    {
                        double shift = (r & 1) * dx / 2, cx = Math.Round((x - shift) / dx) * dx + shift, cy = 24 + r * dy;
                        double ax = Math.Abs(x - cx), ay = Math.Abs(t - cy);
                        if (r < 0 || cy + size > top - 5 || Math.Abs(cx) + size > w / 2 - 3) continue;
                        best = Math.Max(best, size * 0.866 - Math.Max(ax, ax * 0.5 + ay * 0.866));
                    }
                    return best;
                });
                return (plate.Cut(holes).Join(root), null);
            }
            case "slats":
            {
                var plate = Field.Of(g, (x, t) => Column(x, t, -6, top, w, 12));
                const double one = 10.5;
                var gaps = Field.Of(g, (x, t) =>
                {
                    double off = Math.Abs(Math.IEEERemainder(x, one)), at = x - Math.IEEERemainder(x, one);
                    if (Math.Abs(at) + 3 > w / 2 - 4) return -9;
                    // Slanted tops that step down to the sides.
                    return Math.Min(Math.Min(2.7 - off, t - 20), (top - 9 - Math.Abs(at) * 0.55 - t - off * 1.1) * 0.67);
                });
                return (plate.Cut(gaps).Join(root), null);
            }
            default:
            {
                var plate = Field.Of(g, (x, t) => Column(x, t, -6, top, w, 14));
                // A drop-shaped window: round below, pointed on top.
                double r = w * 0.27, mid = top * 0.5;
                var window = Field.Of(g, (x, t) => t < mid + r * 0.707 ? r - Math.Sqrt(x * x + (t - mid) * (t - mid)) : (mid + r * 1.414 - t - Math.Abs(x)) * 0.707);
                return (plate.Cut(window).Join(root), null);
            }
        }
    }
}
