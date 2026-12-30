using System.Windows;
using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>
/// Desk stands made to measure for a phone, with no supports: a folded sheet with two hooks (smooth, ribbed or
/// honeycomb) or a big gear on a block, which print on their side; and The Forge, a wide back with an anvil and FC cut through it. Sizes in mm.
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
        [("Smooth fold", "smooth"), ("Ribbed", "ribbed"), ("Honeycomb", "honeycomb"), ("Gears", "gears"), ("The Forge", "easel")];

    /// <summary>What a case adds to the thickness; its width follows.</summary>
    public static readonly (string Text, string Tag)[] Cases = [("No case", "0"), ("Slim case", "3"), ("Tough case", "6")];

    /// <param name="Case">What the case adds to the phone's thickness.</param>
    /// <param name="Lean">How far it leans back, in degrees.</param>
    /// <param name="Words">Raised on the front.</param>
    /// <param name="Pop">A scoop out of a folded stand's top edge for a pop socket.</param>
    public sealed record Spec(Phone Phone, string Style, double Case = 3, double Lean = 20, bool Cable = true, string Words = "", string Font = "Segoe UI", bool Pop = false);

    /// <summary>Whether a style has a top edge a pop socket can drop into.</summary>
    public static bool TakesPop(string style) => style is "smooth" or "ribbed" or "honeycomb";

    /// <param name="Parts">As it prints.</param>
    /// <param name="Standing">As it stands on the desk, the phone's back meeting its seat at y 0, z <paramref name="Seat"/>.</param>
    public sealed record Made(List<GeneratedPart> Parts, List<GeneratedPart> Standing, double Wide, double Deep, double High, double Seat);

    /// <summary>Half the sheet's thickness, where the hooks' round ends start (they reach 4 mm up the front, below the screen), and the gap for a plug.</summary>
    const double Half = 2.6, LipHigh = 1.4, Gap = 17;

    /// <summary>A pop socket is just under 40 mm across: the scoop's radius.</summary>
    const double PopRound = 21;

    public static Made Make(Spec s)
    {
        if (s.Phone.High is < 80 or > 300 || s.Phone.Wide is < 45 or > 220 || s.Phone.Thick is < 4 or > 25)
            throw new InvalidOperationException("A phone is 80 to 300 mm high, 45 to 220 mm wide and 4 to 25 mm thick.");
        if (s.Lean is < 10 or > 35) throw new InvalidOperationException("It leans back 10 to 35 degrees.");
        double wide = s.Phone.Wide + (s.Case > 0 ? s.Case * 0.8 : 0), slot = s.Phone.Thick + s.Case + 0.8;
        var (parts, seat) = s.Style switch { "gears" => Gears(s, wide, slot), "easel" => Easel(s, wide, slot), _ => Fold(s, wide, slot) };
        var made = Laid(parts, seat);
        // On its other side: the inside of the C grows up from the bed.
        return s.Style != "easel" ? made : made with { Parts = made.Parts.Select(p => p with { Mesh = p.Mesh.Turned((x, y, z) => (made.Deep - x, y, made.Wide - z)) }).ToList() };
    }

    /// <summary>What stands on the desk, and the same lying on its side to print: the curves come out smooth, and the layers run along them, where it is strong.</summary>
    static Made Laid(List<GeneratedPart> standing, double seat)
    {
        var all = standing.SelectMany(p => p.Mesh.Faces).SelectMany(t => t).ToList();
        double x0 = all.Min(v => v.X), y0 = all.Min(v => v.Y);
        return new(standing.Select(p => p with { Mesh = OnSide(p.Mesh, x0, y0) }).ToList(), standing, all.Max(v => v.X) - x0, all.Max(v => v.Y) - y0, all.Max(v => v.Z), seat);
    }

    static Mesh OnSide(Mesh m, double x0, double y0) => m.Turned((x, y, z) => (y - y0, z, x - x0));

    /// <summary>A shape seen from the side, as wide as given, its long edges a little broken.</summary>
    static double Wide(double side, double x, double half)
    {
        var end = half - Math.Abs(x);
        return Math.Min(Math.Min(side, end), (side + end - 0.9) * 0.707);
    }

    /// <summary>The gap between the hooks for the plug. It opens toward their tips, so the upper hook grows out of the sheet as it prints.</summary>
    static double Between(Spec s, double x, double o) => s.Cable ? (Math.Abs(x) - Gap / 2 - Math.Max(0, o) * 0.9) * 0.74 : 99;

    // ---- a folded sheet: foot, back leg, rest and two hooks --------------------------------------------------------

    static (List<GeneratedPart>, double Seat) Fold(Spec s, double wide, double slot)
    {
        double lean = s.Lean * Math.PI / 180, sin = Math.Sin(lean), cos = Math.Cos(lean);
        // Under the phone: room for a plug and the bend of its cable.
        double seat = s.Cable ? 32 : 17, half = Math.Clamp(wide - 4, s.Pop ? 78 : 60, s.Pop ? 80 : 74) / 2;
        // Seen from the side, y back and z up. t is up along the phone, o out from its back.
        (double Y, double Z) At(double t, double o) => (t * sin - o * cos, seat + t * cos + o * sin);
        var words = Letters(s, 2 * half - 12, 8);
        // How far from a corner its bend starts.
        double Turn = s.Pop ? 4 : 6;
        double Bend((double Y, double Z) at, (double Y, double Z) a, (double Y, double Z) b)
        {
            double ay = a.Y - at.Y, az = a.Z - at.Z, by = b.Y - at.Y, bz = b.Z - at.Z;
            return Turn / Math.Tan(Math.Acos((ay * by + az * bz) / Math.Sqrt((ay * ay + az * az) * (by * by + bz * bz))) / 2);
        }
        (double Y, double Z) Heel(double high) => (Math.Max(At(high, -Half).Y + 18, s.Phone.High / 2 * sin + 18), Half);
        // The rest is flat to just past the phone's middle, where its weight is; the bend comes after.
        double top = s.Phone.High * 0.62;
        for (var i = 0; i < 8; i++) top = s.Phone.High / 2 + 4 + Bend(At(top, -Half), At(-Half, -Half), Heel(top));
        // With a pop socket the edge is lower, just above the socket's middle, with a scoop it drops into: round below, then spreading
        // to the shoulders, never flatter than prints without supports.
        double pop = s.Phone.High / 2 - 3;
        if (s.Pop) top = pop + 8;
        double Scoop(double x, double t)
        {
            const double steep = 0.7, turn = 0.574, side = 0.819;     // the line leaves the circle at 55 degrees
            double past = t - (pop - PopRound * turn);
            return past < 0 ? PopRound - Math.Sqrt(x * x + (t - pop) * (t - pop)) : (PopRound * side + steep * past + 0.012 * past * past - Math.Abs(x)) * side;
        }
        var (head, inner, outer, tip) = (At(top, -Half), At(-Half, -Half), At(-Half, slot + Half), At(LipHigh, slot + Half + 0.3));
        (double Y, double Z) toe = (outer.Y - (words == null ? 8 : 15), Half), heel = Heel(top);
        var sheet = Round([toe, heel, head, inner], [0, Turn, Turn, 0]);
        var hooks = Round([inner, outer, tip], [0, 4, 0]);
        static double Line(List<(double Y, double Z)> path, double y, double z, double half)
        {
            var v = -99.0;
            for (var i = 1; i < path.Count; i++) v = Math.Max(v, Field.Bar(y, z, path[i - 1].Y, path[i - 1].Z, path[i].Y, path[i].Z, half));
            return v;
        }
        var grid = Field.Grid.Around(toe.Y - 5, -1, heel.Y + 6, head.Z + 6, 0.25, 2);
        var (flat, hook) = (Field.Of(grid, (y, z) => Line(sheet, y, z, Half)), Field.Of(grid, (y, z) => Line(hooks, y, z, Half)));

        double legY = head.Y - heel.Y, legZ = head.Z - heel.Z, leg = Math.Sqrt(legY * legY + legZ * legZ);
        double crest = Bend(head, inner, heel), foot = Bend(heel, toe, head);
        double Hex(double x, double along, double from, double to, double side, Func<double, double> up)
        {
            // Points along x, which is up as it prints: the holes close by themselves. Whole ones only.
            const double p = 13.5, h = p * 0.8660254, open = p / 2 - 1.3;
            double best = -9, column = Math.Round(x / h);
            for (var k = column - 1; k <= column + 1; k++)
            {
                double shift = from + open + 1 + ((int)k & 1) * p / 2, at = Math.Round((along - shift) / p) * p + shift, ax = Math.Abs(x - k * h), ay = Math.Abs(along - at);
                if (at - open < from || at + open > to || Math.Abs(k * h) + open * 1.1547 > side || s.Pop && Scoop(k * h, up(at)) > -open * 1.1547 - 2) continue;
                best = Math.Max(best, open - Math.Max(ay, ay * 0.5 + ax * 0.8660254));
            }
            return best;
        }
        double F(double x, double y, double z)
        {
            double t = y * sin + (z - seat) * cos, o = -y * cos + (z - seat) * sin;
            double side = flat.At(y, z);
            if (s.Style == "ribbed" && (words == null || z > 2 * Half + 2 || y > outer.Y - 1)) side -= 0.55 * (1 - Math.Cos(x * 2 * Math.PI / (2 * half / 13)));
            var v = Wide(side, x, half);
            // Along the back leg from the desk, and through it.
            double up = ((y - heel.Y) * legY + (z - heel.Z) * legZ) / leg, off = ((y - heel.Y) * legZ - (z - heel.Z) * legY) / leg;
            if (s.Style == "honeycomb")
            {
                if (Math.Abs(o + Half) < Half + 1.5) v = Math.Min(v, -Hex(x, t, 4, top - crest, half - 3, a => a));
                if (Math.Abs(off) < Half + 1.5 && o < -2 * Half - 1) v = Math.Min(v, -Hex(x, up, foot, leg - crest, half - 3, a => (heel.Y + legY * a / leg) * sin + (heel.Z + legZ * a / leg - seat) * cos));
            }
            else if (s.Cable && Math.Abs(off) < Half + 1.5)
                // A way out for the cable, pointed where it closes as it prints.
                v = Math.Min(v, -Math.Min(8 - Math.Abs(up - 21), (17 - Math.Abs(x) - Math.Abs(up - 21)) * 0.707));
            if (s.Pop && t > 12) v = Math.Min(v, -Scoop(x, t));
            return Math.Max(v, Math.Min(Wide(hook.At(y, z), x, half), Between(s, x, o)));
        }
        List<GeneratedPart> parts = [new("stand", SolidShape.Make(F, (-half - 1, toe.Y - Half - 1, -0.5), (half + 1, heel.Y + Half + 1, head.Z + Half + 1), 0.6))];
        // On the foot, in front of the phone.
        if (words != null) parts.Add(new("words", words.Turned((x, v, d) => (x, toe.Y + 5 + v, 2 * Half + d))));
        return (parts, seat);
    }

    // ---- a big gear the phone lies in, a small one behind it, on a block -------------------------------------------

    static (List<GeneratedPart>, double Seat) Gears(Spec s, double wide, double slot)
    {
        double lean = s.Lean * Math.PI / 180, sin = Math.Sin(lean), cos = Math.Cos(lean), half = Math.Clamp(wide - 10, 60, 66) / 2;
        const double ToothHigh = 2.1, Behind = 9, Low = 12, Block = 21;
        // The phone's back is a chord of the big gear.
        double span = Math.Min(s.Phone.High * 0.27, 60), pitch = Math.Sqrt(span * span + Behind * Behind) + 7, inside = pitch - 11;
        int teeth = (int)Math.Round(pitch * 2 * Math.PI / 8.4), few = 11;
        double little = pitch * few / teeth, cz = Low + pitch + ToothHigh, seat = cz - span * cos + Behind * sin, cy = span * sin + Behind * cos;
        double way = -27 * Math.PI / 180, sy = cy + (pitch + little) * Math.Cos(way), sz = cz + (pitch + little) * Math.Sin(way);
        static double Teeth(double angle, int count) => ToothHigh * Math.Clamp(1.7 * Math.Cos(angle * count), -1, 1);
        double y0 = Math.Min(cy - 22, 2), y1 = sy + little + 4;
        double Side(double y, double z)
        {
            double t = y * sin + (z - seat) * cos, o = -y * cos + (z - seat) * sin;
            double d = Math.Sqrt((y - cy) * (y - cy) + (z - cz) * (z - cz)), a = Math.Atan2(z - cz, y - cy);
            var ring = Math.Min(pitch + Teeth(a - way, teeth) - d, d - inside);
            // From the front, round below and behind the phone, up to its back.
            // Where it ends against the phone it is rounded off, and its teeth stay clear of the hooks.
            double cut = -o + 1, soft = Math.Max(6 - Math.Abs(ring - cut), 0) / 6;
            ring = Math.Max(Math.Min(ring, cut) - soft * soft * 1.5, Math.Min(ring, Math.Min(-3 - t, slot - 1 - o)));
            var lip = Field.Bar(y, z, -(slot + 4) * cos - 5 * sin, seat - 5 * cos + (slot + 4) * sin, -(slot + 4) * cos + 0.4 * sin, seat + 0.4 * cos + (slot + 4) * sin, 3.6);
            var floor = Field.Bar(y, z, 4 * cos - 5 * sin, seat - 5 * cos - 4 * sin, -(slot + 4) * cos - 5 * sin, seat - 5 * cos + (slot + 4) * sin, 4.4);
            double e = Math.Sqrt((y - sy) * (y - sy) + (z - sz) * (z - sz)), b = Math.Atan2(z - sz, y - sy);
            var small = Math.Min(little + Teeth(b - way - Math.PI, few) * -1 - e, e - 4);
            var block = Field.Rect((y0 + y1) / 2, Block / 2, y1 - y0, Block, 3)(y, z);
            // Room round the small gear, so its teeth show.
            block = Math.Min(block, Math.Max(e - little - ToothHigh - 1, Math.Min(sz - z - little * 0.55, 9)));
            var v = Math.Max(Math.Max(ring, small), Math.Max(block, Math.Max(lip, floor)));
            return o > slot + 9 ? -1 : Math.Min(v, -Math.Min(t, Math.Min(o, slot - o)));
        }
        var grid = Field.Grid.Around(-slot * cos - 16, -1, y1 + 4, cz + pitch + 6, 0.25, 2);
        var side = Field.Of(grid, Side);
        double F(double x, double y, double z)
        {
            double o = -y * cos + (z - seat) * sin;
            var v = Wide(side.At(y, z), x, half);
            return o > 0 ? Math.Min(v, Between(s, x, o)) : v;
        }
        List<GeneratedPart> parts = [new("stand", SolidShape.Make(F, (-half - 1, -slot * cos - 15, -0.5), (half + 1, y1 + 3, cz + pitch + 4), 0.6))];
        return (parts, seat);
    }

    // ---- a tall back on a curved foot, wide enough for a phone on its side ----------------------------------------

    static (List<GeneratedPart>, double Seat) Easel(Spec s, double wide, double slot)
    {
        double lean = s.Lean * Math.PI / 180, sin = Math.Sin(lean), cos = Math.Cos(lean);
        const double Strip = 14, NameHalf = 39.5;
        // The name stands on a strip above a phone on its side.
        double seat = 34, strip = wide + 1.5, top = strip + Strip + 0.5, half = 44;
        (double Y, double Z) At(double t, double o) => (t * sin - o * cos, seat + t * cos + o * sin);
        var (head, down) = (At(top, -Half), At((Half - seat + Half * sin) / cos, -Half));
        var hooks = Round([At(-Half, -Half), At(-Half, slot + Half), At(LipHigh, slot + Half + 0.3)], [0, 4, 0]);
        double front = At(-Half, slot + Half).Y - 10, back = Math.Max(s.Phone.High / 2 * sin + 20, down.Y + 34);
        var grid = Field.Grid.Around(front - 5, -1, back + 5, head.Z + 6, 0.25, 2);
        var side = Field.Of(grid, (y, z) =>
        {
            double a = Field.Bar(y, z, head.Y, head.Z, down.Y, down.Z, Half), b = Field.Bar(y, z, front, Half, back, Half, Half), o = -y * cos + (z - seat) * sin;
            // The back sweeps into the foot: wide in front, where it shows, and behind, where it bends.
            double k = o > -Half ? 26 : 18, h = Math.Max(k - Math.Abs(a - b), 0) / k;
            return Math.Max(a, b) + h * h * k / 4;
        });
        var hook = Field.Of(grid, (y, z) => Math.Max(Field.Bar(y, z, hooks[0].Y, hooks[0].Z, hooks[1].Y, hooks[1].Z, Half), hooks.Zip(hooks.Skip(1)).Max(q => Field.Bar(y, z, q.First.Y, q.First.Z, q.Second.Y, q.Second.Z, Half))));
        static double Initials(double x, double y)
        {
            static double Box(double x, double y, double x0, double y0, double x1, double y1) => Math.Min(Math.Min(x - x0, x1 - x), Math.Min(y - y0, y1 - y));
            const double tall = 8, line = 4.2, wide = 16, gap = 2.6;
            double f = Math.Max(Box(x, y, -gap - wide, -tall, -gap - wide + line, tall), Math.Max(Box(x, y, -gap - wide, tall - line, -gap, tall), Box(x, y, -gap - wide, -1.9, -gap - 4, 1.9)));
            // The C's left corners are cut off.
            double cx = x - gap, outer = Math.Min(Box(cx, y, 0, -tall, wide, tall), (cx + tall - Math.Abs(y) - 4) * 0.707);
            double inner = Math.Min(Box(cx, y, line, -tall + line, wide + 9, tall - line), (cx - line + tall - line - Math.Abs(y) - 1.6) * 0.707);
            return Math.Max(f, Math.Min(outer, -inner));
        }
        // An anvil through the back. Like in a stencil, a tie across the waist holds up what is between its top and its foot as it prints.
        double big = Math.Min(strip / 66, 1.12), middle = strip * 0.5;
        List<(double X, double Y)> anvil = [(-25, 16), (9, 16), (9, 14.5)];
        for (var i = 1; i <= 12; i++) { var q = i / 12.0; anvil.Add((9 + 22 * q, 14.5 - 1.5 * q * q)); }
        for (var i = 1; i <= 12; i++) { var q = i / 12.0; anvil.Add((31 - 21 * q, 13 - 9.5 * Math.Pow(q, 0.8))); }
        anvil.AddRange([(8, -2), (9, -6), (17, -10), (17, -17), (-19, -17), (-19, -10), (-11, -6), (-10, -2), (-13, 5), (-25, 8)]);
        var cut = Field.Of(Field.Grid.Around(-40, -24, 40, 24, 0.25, 2), (x, y) =>
        {
            var far = 99.0;
            var within = false;
            for (int i = 0, j = anvil.Count - 1; i < anvil.Count; j = i++)
            {
                far = Math.Min(far, -Field.Bar(x, y, anvil[j].X, anvil[j].Y, anvil[i].X, anvil[i].Y, 0));
                if (anvil[i].Y > y != anvil[j].Y > y && x < (anvil[j].X - anvil[i].X) * (y - anvil[i].Y) / (anvil[j].Y - anvil[i].Y) + anvil[i].X) within = !within;
            }
            return Math.Min(within ? far : -far, Math.Abs(y + 3) - 1.3);
        });
        double F(double x, double y, double z)
        {
            double t = y * sin + (z - seat) * cos, o = -y * cos + (z - seat) * sin;
            var v = Math.Min(Wide(side.At(y, z), x, half), z);
            if (Math.Abs(x) < 39 && Math.Abs(t - middle) < 23 * big && o > -2 * Half - 3) v = Math.Min(v, -cut.At(x / big, (t - middle) / big) * big);
            // Room for the strip with the name, which is drawn finer than the rest.
            if (o > -2 * Half - 3) v = Math.Min(v, -Math.Min(NameHalf - Math.Abs(x), Math.Min(t - strip, strip + Strip - 3 - t)));
            // Clear of the phone, however low it sits.
            v = Math.Min(v, -Math.Min(t, o));
            // Big round top corners. The curve leaves the side at 45 degrees, eased, so it prints on its side without supports.
            const double Curve = 22, Ease = 5;
            double end = top + Half - t, cx = Math.Abs(x) - (half - Curve * 0.7071), ct = Curve - end;
            if (ct > 0)
            {
                double arc = cx > 0 ? Curve - Math.Sqrt(cx * cx + ct * ct) : end, edge = half - Math.Abs(x), ease = Math.Max(Ease - Math.Abs(arc - edge), 0) / Ease;
                v = Math.Min(v, Math.Min(arc, edge) - ease * ease * Ease / 4);
            }
            // FC, through the front below the phone.
            if (t is > -27 and < -6 && z > 2 * Half + 0.6) v = Math.Min(v, -Initials(x, t + 16.5));
            return Math.Max(v, Math.Min(Wide(hook.At(y, z), x, half), Between(s, x, o)));
        }
        const double tallest = Strip - 3, over = 1;
        var on = Field.Grid.Around(-NameHalf - over, -tallest / 2 - over, NameHalf + over, tallest / 2 + over, 0.12);
        var plate = Field.Of(on, Field.Rect(0, 0, 2 * (NameHalf + over), tallest + 2 * over, 0.5)).Cut(Stencil(on, "FORGECONTROL", 2 * NameHalf - 3, 8));
        var name = new Mesh().Raise(plate, -2 * Half + 0.03, -0.03).Turned((x, u, o) => { var (y, z) = At(strip + tallest / 2 + u, o); return (x, y, z); });
        return ([new("stand", SolidShape.Make(F, (-half - 1, front - Half - 1, -0.5), (half + 1, back + Half + 1, head.Z + Half + 1), 0.6), 1, "stand"), new("name", name, 1, "stand")], seat);
    }

    /// <summary>Words to cut right through a plate: a wall between the letters, and a tie to each side of what an O or an R would drop.</summary>
    static Field Stencil(Field.Grid on, string words, double wide, double high)
    {
        const double Between = 1.1, Tie = 0.55;
        var letters = words.Select(w => TextMesh.Geometry(w.ToString(), high, "Segoe UI Black", true).GetOutlinedPathGeometry()).ToList();
        var k = Math.Min(1 / TextMesh.CellsPerMm, (wide - Between * (words.Length - 1)) / letters.Sum(g => g.Bounds.Width));
        double x = -(letters.Sum(g => g.Bounds.Width) * k + Between * (words.Length - 1)) / 2;
        double low = letters.Min(g => g.Bounds.Top), tall = letters.Max(g => g.Bounds.Bottom) - low;
        var cut = new bool[on.Count];
        foreach (var g in letters)
        {
            double left = x - g.Bounds.Left * k;
            x += g.Bounds.Width * k + Between;
            // The letter's own rings: one inside another is what would fall out.
            var rings = g.Figures.Select(f => new PathGeometry([f]).Bounds).ToList();
            var drops = rings.Where(r => rings.Any(q => q != r && q.Contains(r))).ToList();
            for (var i = 0; i < cut.Length; i++)
            {
                double px = (on.Px(i % on.W) - left) / k, py = (tall / 2) + low - on.Py(i / on.W) / k;
                if (!g.Bounds.Contains(px, py) || !g.FillContains(new System.Windows.Point(px, py))) continue;
                cut[i] = !drops.Any(d => Math.Abs(py - d.Top - d.Height / 2) * k < Tie);
            }
        }
        return Field.FromMask(on, i => cut[i]);
    }

    /// <summary>A line through the points, its corners rounded to the radii.</summary>
    static List<(double Y, double Z)> Round((double Y, double Z)[] at, double[] radius)
    {
        var line = new List<(double, double)>();
        for (var i = 0; i < at.Length; i++)
        {
            if (radius[i] <= 0) { line.Add(at[i]); continue; }
            var (p, a, b) = (at[i], at[i - 1], at[i + 1]);
            double la = Math.Sqrt(Math.Pow(a.Y - p.Y, 2) + Math.Pow(a.Z - p.Z, 2)), lb = Math.Sqrt(Math.Pow(b.Y - p.Y, 2) + Math.Pow(b.Z - p.Z, 2));
            double uy = (a.Y - p.Y) / la, uz = (a.Z - p.Z) / la, vy = (b.Y - p.Y) / lb, vz = (b.Z - p.Z) / lb;
            double half = Math.Acos(Math.Clamp(uy * vy + uz * vz, -1, 1)) / 2, far = Math.Min(radius[i] / Math.Tan(half), Math.Min(la, lb) * 0.48), r = far * Math.Tan(half);
            double my = uy + vy, mz = uz + vz, m = Math.Sqrt(my * my + mz * mz), c = r / Math.Sin(half), cy = p.Y + my / m * c, cz = p.Z + mz / m * c;
            double from = Math.Atan2(p.Z + uz * far - cz, p.Y + uy * far - cy), turn = Math.IEEERemainder(Math.Atan2(p.Z + vz * far - cz, p.Y + vy * far - cy) - from, 2 * Math.PI);
            for (var k = 0; k <= 16; k++) line.Add((cy + r * Math.Cos(from + turn * k / 16), cz + r * Math.Sin(from + turn * k / 16)));
        }
        return line;
    }

    /// <summary>The words, their middle at 0, standing up 1.4 mm from z 0 and set a little into what is behind them.</summary>
    static Mesh? Letters(Spec s, double wide, double high)
    {
        var words = s.Words.Trim();
        if (words.Length == 0) return null;
        var text = TextMesh.Geometry(words, high, s.Font, true);
        var b = text.Bounds;
        var k = Math.Min(1 / TextMesh.CellsPerMm, wide / b.Width);
        text.Transform = new MatrixTransform(k, 0, 0, -k, -(b.Left + b.Width / 2) * k, (b.Top + b.Height / 2) * k);
        var letters = new Mesh();
        CityMap.Stand(letters, text, -0.4, 1.4);
        return letters;
    }
}
