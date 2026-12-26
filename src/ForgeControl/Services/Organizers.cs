namespace ForgeControl.Services;

/// <summary>
/// Things that keep things: bins and baseplates on the open Gridfinity grid (42 mm squares, 7 mm steps in height), and
/// trays cut to the size of a drawer. Each is one closed shape, with the dividers and ledges standing in it.
/// </summary>
public static class Organizers
{
    /// <summary>Gridfinity's own sizes: the square, a bin's play in it, a height step, and a foot's height.</summary>
    public const double Pitch = 42, Play = 0.5, Step = 7, Foot = 4.75;
    const double Corner = 3.75, WallThick = 1.2, Floor = 6.2;

    /// <summary>A Gridfinity bin.</summary>
    /// <param name="High">Height in 7 mm steps, without the rim that another bin stands in (4.4 mm more).</param>
    public sealed record BinSpec(int Wide, int Deep, int High, int Across = 1, int Back = 1, bool Label = false, bool Scoop = false, bool Magnets = false);

    public static List<GeneratedPart> Bin(BinSpec s)
    {
        if (s.Wide is < 1 or > 6 || s.Deep is < 1 or > 6) throw new InvalidOperationException("A bin is 1 to 6 squares each way.");
        if (s.High is < 2 or > 20) throw new InvalidOperationException("A bin is 2 to 20 steps tall.");
        double W = s.Wide * Pitch - Play, D = s.Deep * Pitch - Play, top = s.High * Step;
        var m = new Mesh();

        // The feet: each fills one square of a baseplate, with the slopes that centre it.
        var foot = Pitch - Play;
        for (var i = 0; i < s.Wide; i++)
            for (var j = 0; j < s.Deep; j++)
            {
                double x = i * Pitch, y = j * Pitch;
                (IReadOnlyList<(double X, double Y)>, double) F(double inset, double z) => (Inset(x, y, x + foot, y + foot, inset), z);
                // 6 × 2 mm magnets, pressed in from below, where the baseplates that take them have theirs.
                var holes = s.Magnets
                    ? new[] { -13, 13 }.SelectMany(a => new[] { -13, 13 }.Select(b => Solids.Circle(x + foot / 2 + a, y + foot / 2 + b, 3.1, 32))).ToList()
                    : null;
                m.Skin(new[] { F(2.95, 0), F(2.15, 0.8), F(2.15, 2.6), F(0, Foot), F(0, Foot + 0.4) }, holes, 2.2);
            }

        // The bin: up the outside, over the rim the next bin stands in, and down the inside to the floor.
        (IReadOnlyList<(double X, double Y)>, double) R(double inset, double z) => (Inset(0, 0, W, D, inset), z);
        m.Skin(new[]
        {
            R(0, Foot), R(0, top + 4.15), R(0.25, top + 4.15), R(1.9, top + 2.5), R(1.9, top + 0.7), R(2.6, top),
            R(2.6, top - 0.4), R(WallThick, top - 1.8), R(WallThick, Floor),
        });

        Dividers(m, WallThick, W - WallThick, WallThick, D - WallThick, s.Across, s.Back, Floor, top - 0.2);
        double inside = top - Floor, rows = (D - 2 * WallThick - (s.Back - 1) * WallThick) / s.Back;
        for (var j = 0; j < s.Back; j++)
        {
            double front = WallThick + j * (rows + WallThick), back = front + rows;
            if (s.Label)
            {
                // A shelf for a label along the back of each row, with a 45° slope under it, so it prints without supports.
                var deep = Math.Min(12, Math.Min(inside - 3, rows * 0.45));
                if (deep >= 5)
                    m.AlongX(WallThick - 0.2, W - WallThick + 0.2, (back + 0.2, top - 0.2), (back - deep, top - 0.2), (back - deep, top - 1.2), (back + 0.2, top - 1.4 - deep));
            }
            if (s.Scoop)
            {
                // A curve along the front of each row, so small parts slide up it to a finger.
                var r = Math.Min(14, Math.Min(inside - 3, rows * 0.5));
                var curve = new List<(double, double)> { (front - 0.2, Floor - 0.2), (front + r, Floor - 0.2) };
                for (var k = 0; k <= 12; k++)
                {
                    var a = Math.PI / 2 * k / 12;
                    curve.Add((front + r - r * Math.Sin(a), Floor + r - r * Math.Cos(a)));
                }
                curve.Add((front - 0.2, Floor + r));
                m.AlongX(WallThick - 0.2, W - WallThick + 0.2, curve.ToArray());
            }
        }
        return new() { new("bin", m) };
    }

    /// <summary>The plate the bins stand in: open underneath, so it is quick to print.</summary>
    public static List<GeneratedPart> Baseplate(int wide, int deep)
    {
        if (wide is < 1 or > 6 || deep is < 1 or > 6) throw new InvalidOperationException("A baseplate is 1 to 6 squares each way.");
        var m = new Mesh();
        for (var i = 0; i < wide; i++)
            for (var j = 0; j < deep; j++)
            {
                double x = i * Pitch, y = j * Pitch;
                // Squares side by side share a hair, so they print as one; only the plate's own corners are round.
                const double hair = 0.005;
                var outer = Rect(x - (i > 0 ? hair : 0), y - (j > 0 ? hair : 0), x + Pitch + (i < wide - 1 ? hair : 0), y + Pitch + (j < deep - 1 ? hair : 0),
                    i == wide - 1 && j == 0 ? 4 : 0.01, i == wide - 1 && j == deep - 1 ? 4 : 0.01, i == 0 && j == deep - 1 ? 4 : 0.01, i == 0 && j == 0 ? 4 : 0.01);
                (IReadOnlyList<(double X, double Y)>, double) O(double inset, double z) => (Mesh.RoundedRect(x + inset, y + inset, x + Pitch - inset, y + Pitch - inset, 4 - inset), z);
                m.Frame(new[] { (outer, 0.0), (outer, 4.4), O(0.25, 4.4), O(2.15, 2.5), O(2.15, 0.7), O(2.85, 0) });
            }
        return new() { new("baseplate", m) };
    }

    /// <summary>How a drawer is filled: this many equal trays, each this size.</summary>
    public sealed record DrawerPlan(int Across, int Back, double TrayWide, double TrayDeep)
    {
        public int Count => Across * Back;
        public string Text => Count == 1
            ? $"One tray, {TrayWide:0.#} × {TrayDeep:0.#} mm, fills the drawer."
            : $"The drawer takes {Count} of these ({Across} across, {Back} deep), each {TrayWide:0.#} × {TrayDeep:0.#} mm: print it {Count} times.";
    }

    /// <summary>The fewest equal trays that fit a bed of <paramref name="most"/> mm, with a little play so they lift out.</summary>
    public static DrawerPlan Plan(double wide, double deep, double most = 240)
    {
        if (wide < 40 || deep < 40) throw new InvalidOperationException("A drawer is at least 40 mm each way.");
        int a = (int)Math.Ceiling((wide - 1) / most), b = (int)Math.Ceiling((deep - 1) / most);
        return new(a, b, (wide - 1) / a - (a > 1 ? 0.3 : 0), (deep - 1) / b - (b > 1 ? 0.3 : 0));
    }

    /// <summary>One tray of the plan, with its compartments.</summary>
    public static List<GeneratedPart> Tray(DrawerPlan plan, double high, int across, int back)
    {
        if (high is < 10 or > 200) throw new InvalidOperationException("A tray is 10 to 200 mm tall.");
        double W = plan.TrayWide, D = plan.TrayDeep;
        if ((W - WallThick) / across < 10 || (D - WallThick) / back < 10)
            throw new InvalidOperationException("Those compartments are under 10 mm wide; use fewer.");
        const double floor = 1.2;
        (IReadOnlyList<(double X, double Y)>, double) R(double inset, double z) => (Inset(0, 0, W, D, inset), z);
        var m = new Mesh().Skin(new[] { R(0.6, 0), R(0, 0.6), R(0, high), R(WallThick, high), R(WallThick, floor) });
        Dividers(m, WallThick, W - WallThick, WallThick, D - WallThick, across, back, floor, high);
        return new() { new("tray", m) };
    }

    /// <summary>A row of a tray: how many compartments are in it, and its share of the tray's depth.</summary>
    public sealed record TrayRow(int Count, double Share = 1);

    /// <summary>
    /// Reads "1, 4, 2" as rows with that many compartments, front to back. "1x2" makes a row twice as deep as the others.
    /// </summary>
    public static List<TrayRow> Rows(string text)
    {
        var rows = new List<TrayRow>();
        foreach (var part in (text ?? "").Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries))
        {
            var bits = part.ToLowerInvariant().Replace('×', 'x').Split('x');
            var share = 1.0;
            if (bits.Length > 2 || !int.TryParse(bits[0], out var n) || n is < 1 or > 12
                || bits.Length == 2 && (!double.TryParse(bits[1], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out share) || share is < 0.2 or > 10))
                throw new InvalidOperationException($"\"{part}\" isn't a row. Type how many compartments each row has, like 1, 4 for one long slot and four small ones.");
            rows.Add(new(n, share));
        }
        if (rows.Count is 0 or > 12) throw new InvalidOperationException("Type how many compartments each row has, like 1, 4 for one long slot and four small ones.");
        return rows;
    }

    /// <summary>
    /// A tray whose rows are divided differently. With <paramref name="sideways"/> the rows stand side by side, from the
    /// left, and each is divided front to back.
    /// </summary>
    public static List<GeneratedPart> Tray(DrawerPlan plan, double high, IReadOnlyList<TrayRow> rows, bool sideways)
    {
        var tray = Tray(plan, high, 1, 1)[0].Mesh;
        const double floor = 1.2;
        double W = plan.TrayWide, D = plan.TrayDeep, along = (sideways ? D : W) - 2 * WallThick, over = (sideways ? W : D) - 2 * WallThick;
        double room = over - (rows.Count - 1) * WallThick, shares = rows.Sum(r => r.Share), at = WallThick;
        void Wall(double a0, double a1, double o0, double o1)
        {
            if (sideways) tray.Box(o0, a0, floor - 0.2, o1, a1, high); else tray.Box(a0, o0, floor - 0.2, a1, o1, high);
        }
        for (var i = 0; i < rows.Count; i++)
        {
            double size = room * rows[i].Share / shares, one = (along - (rows[i].Count - 1) * WallThick) / rows[i].Count;
            if (size < 10 || one < 10) throw new InvalidOperationException("Those compartments are under 10 mm wide; use fewer.");
            for (var k = 1; k < rows[i].Count; k++) { var x = WallThick + k * one + (k - 1) * WallThick; Wall(x, x + WallThick, at - 0.2, at + size + 0.2); }
            at += size;
            if (i + 1 < rows.Count) { Wall(WallThick - 0.2, WallThick + along + 0.2, at, at + WallThick); at += WallThick; }
        }
        return new() { new("tray", tray) };
    }

    static void Dividers(Mesh m, double x0, double x1, double y0, double y1, int across, int back, double z0, double z1)
    {
        // Into the walls and the floor a little, so it is all one piece.
        double cx = (x1 - x0 - (across - 1) * WallThick) / across, cy = (y1 - y0 - (back - 1) * WallThick) / back;
        for (var i = 1; i < across; i++) m.Box(x0 + i * cx + (i - 1) * WallThick, y0 - 0.2, z0 - 0.2, x0 + i * (cx + WallThick), y1 + 0.2, z1);
        for (var j = 1; j < back; j++) m.Box(x0 - 0.2, y0 + j * cy + (j - 1) * WallThick, z0 - 0.2, x1 + 0.2, y0 + j * (cy + WallThick), z1);
    }

    static List<(double X, double Y)> Inset(double x0, double y0, double x1, double y1, double by) =>
        Mesh.RoundedRect(x0 + by, y0 + by, x1 - by, y1 - by, Math.Max(0.3, Corner - by));

    /// <summary>A rectangle with a radius of its own at each corner (front right, back right, back left, front left).</summary>
    static List<(double X, double Y)> Rect(double x0, double y0, double x1, double y1, double fr, double br, double bl, double fl)
    {
        var pts = new List<(double, double)>();
        void At(double cx, double cy, double r, double from)
        {
            for (var i = 0; i <= 8; i++)
            {
                var a = (from + 90.0 * i / 8) * Math.PI / 180;
                pts.Add((cx + r * Math.Cos(a), cy + r * Math.Sin(a)));
            }
        }
        At(x1 - fr, y0 + fr, fr, -90);
        At(x1 - br, y1 - br, br, 0);
        At(x0 + bl, y1 - bl, bl, 90);
        At(x0 + fl, y0 + fl, fl, 180);
        return pts;
    }
}
