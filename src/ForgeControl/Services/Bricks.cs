using System.Globalization;
using System.IO;

namespace ForgeControl.Services;

/// <summary>
/// Plain building bricks in the common 8 mm size, so they click onto LEGO bricks and each other: bricks, plates, tiles,
/// slopes and round ones, printed studs up without supports. No names, pictures or figures on them. Sizes in mm.
/// </summary>
public static class Bricks
{
    /// <summary>One stud to the next, a brick's height, and a plate's (three plates are a brick).</summary>
    public const double Pitch = 8, BrickHigh = 9.6, PlateHigh = 3.2, StudR = 2.4, StudHigh = 1.7;

    public static readonly (string Text, string Tag)[] Kinds =
        [("Brick", "brick"), ("Plate (a third as high)", "plate"), ("Tile (flat top)", "tile"), ("Slope", "slope"), ("Round brick", "round"), ("Round plate", "roundplate"), ("Baseplate", "base")];

    /// <param name="Across">Studs along the front.</param>
    /// <param name="Deep">Studs from front to back; a slope is always 2, one of them the slope.</param>
    public sealed record Part(string Kind, int Across, int Deep)
    {
        public string Name => Kind switch
        {
            "round" => $"round brick {Across}x{Across}", "roundplate" => $"round plate {Across}x{Across}", "base" => $"baseplate {Across}x{Deep}",
            "slope" => $"slope {Across}x2", _ => $"{Kind} {Math.Min(Across, Deep)}x{Math.Max(Across, Deep)}",
        };
        public double High => Kind switch { "brick" or "slope" or "round" => BrickHigh, "base" => 1.6, _ => PlateHigh };
    }

    /// <summary>What a kind can be: the most studs each way.</summary>
    public static int Most(string kind) => kind switch { "round" or "roundplate" => 2, "base" => 32, _ => 16 };

    /// <param name="loose">Taken off everything that grips: more is looser, less is tighter.</param>
    public static Mesh Make(Part p, double loose = 0.06)
    {
        if (p.Across < 1 || p.Deep < 1 || p.Across > Most(p.Kind) || p.Deep > Most(p.Kind)) throw new InvalidOperationException($"A {p.Kind} is 1 to {Most(p.Kind)} studs each way.");
        if (loose is < -0.15 or > 0.3) throw new InvalidOperationException("The fit is -0.15 to 0.3 mm.");
        var round = p.Kind is "round" or "roundplate";
        if (round) p = p with { Deep = p.Across };
        if (p.Kind == "slope") p = p with { Deep = 2 };
        double w = p.Across * Pitch - 0.2, d = p.Deep * Pitch - 0.2, high = p.High;
        double Mid(int i, int of) => (i - (of - 1) / 2.0) * Pitch;
        var grid = Field.Grid.Around(-w / 2, -d / 2, w / 2, d / 2, p.Across * p.Deep > 128 ? 0.16 : 0.1, 1);
        var outside = Field.Of(grid, round ? Field.Disc(0, 0, w / 2) : Field.Rect(0, 0, w, d, 0.4));
        var m = new Mesh();
        void Stud(double x, double y) => m.Merge(new Mesh().Radial(40, [high - 0.2, high + StudHigh - 0.3, high + StudHigh], (_, j) => StudR - (j == 2 ? 0.3 : 0)).Shifted(x, y));

        if (p.Kind == "base")
        {
            m.Raise(Field.Of(grid, Field.Rect(0, 0, w, d, 3)), 0, high);
            for (var i = 0; i < p.Across; i++) for (var j = 0; j < p.Deep; j++) Stud(Mid(i, p.Across), Mid(j, p.Deep));
            return m;
        }

        // Underneath: thin walls that the studs below just touch, and tubes (or pins, under a single row) between them.
        double wall = 1.5 - loose, roof = high > 5 ? 1.5 : 1.1;
        var walls = outside.Cut(round ? Field.Of(grid, Field.Disc(0, 0, w / 2 - wall)) : outside.Grow(-wall));
        if (round && p.Across == 1) walls = outside.Cut(Field.Of(grid, Field.Disc(0, 0, StudR + loose)));
        // The corner studs reach into a round one's wall: it has a hollow for each, as high as they are.
        var whole = walls;
        if (round && p.Across == 2) foreach (var x in new[] { -4.0, 4 }) foreach (var y in new[] { -4.0, 4 }) walls = walls.Cut(Field.Of(grid, Field.Disc(x, y, StudR + loose)));
        var grips = new Field(grid, [.. Enumerable.Repeat(-9f, grid.Count)]);
        double tube = Pitch / Math.Sqrt(2) - StudR - loose, pin = Pitch / 2 - StudR - loose;
        if (p.Across > 1 && p.Deep > 1)
        {
            for (var i = 0; i + 1 < p.Across; i++)
                for (var j = 0; j + 1 < p.Deep; j++)
                    grips = grips.Join(Field.Of(grid, Ring((Mid(i, p.Across) + Mid(i + 1, p.Across)) / 2, (Mid(j, p.Deep) + Mid(j + 1, p.Deep)) / 2)));
            Func<double, double, double> Ring(double x, double y) { var (o, n) = (Field.Disc(x, y, tube), Field.Disc(x, y, StudR + loose)); return (a, b) => Math.Min(o(a, b), -n(a, b)); }
        }
        else
            for (var i = 0; i + 1 < Math.Max(p.Across, p.Deep); i++)
            {
                var at = (i + 1 - Math.Max(p.Across, p.Deep) / 2.0) * Pitch;
                grips = grips.Join(Field.Of(grid, p.Across > 1 ? Field.Disc(at, 0, pin) : Field.Disc(0, at, pin)));
            }
        var under = walls.Join(grips);

        if (p.Kind == "slope")
        {
            // Seen from the side: a lip at the front, 45 degrees up to the one row of studs at the back.
            // Thin under the slope, so the front row of studs below has room.
            double lip = 1.6, skin = 0.9, start = -d / 2, bend = start + high - lip;
            double Top(double y) => Math.Min(high, lip + (y - start));
            var side = Field.Grid.Around(-d / 2, 0, d / 2, high, 0.05, 1);
            void Slab(double x0, double x1, Func<double, double, double> f) => m.Merge(new Mesh().Raise(Field.Of(side, f), 0, x1 - x0).Turned((y, z, x) => (x + x0, y, z)));
            double Whole(double y, double z) => Math.Min(Math.Min(d / 2 - Math.Abs(y), z), Math.Min(high - z, (Top(y) == high ? high - z : (lip + y - start - z) * 0.7071)));
            foreach (var x in new[] { -w / 2, w / 2 - wall }) Slab(x, x + wall, Whole);
            Slab(-w / 2, w / 2, (y, z) => Math.Min(Whole(y, z), Math.Max(z - (high - roof), Math.Max(skin - (lip + y - start - z) * 0.7071, Math.Max(y - (d / 2 - wall), wall - (y - start))))));
            // The tubes go up into the slope, each no higher than it is there.
            m.Raise(grips.Keep(outside), 0, Math.Min(high - 0.5, Top(0) - tube - 0.4));
            for (var i = 0; i < p.Across; i++) Stud(Mid(i, p.Across), Pitch / 2);
            return m;
        }

        // The first layer spreads a little: its openings start wider.
        m.Raise(under.Keep(outside).Grow(-0.12), 0, 0.3).Raise(under, 0.3, 2).Raise(whole.Join(grips), 2, high - roof).Raise(outside, high - roof, high);
        if (p.Kind != "tile") for (var i = 0; i < p.Across; i++) for (var j = 0; j < p.Deep; j++) Stud(Mid(i, p.Across), Mid(j, p.Deep));
        return m;
    }

    // ---- a set's parts list ------------------------------------------------------------------------------------

    /// <summary>The common numbers of plain parts, as the parts lists name them.</summary>
    static readonly Dictionary<string, Part> Numbers = Table(
        ("brick", "3005 1x1,3004 1x2,3622 1x3,3010 1x4,3009 1x6,3008 1x8,6111 1x10,6112 1x12,2465 1x16,3003 2x2,3002 2x3,3001 2x4,2456 2x6,44237 2x6,3007 2x8,3006 2x10,2356 4x6"),
        ("plate", "3024 1x1,3023 1x2,3623 1x3,3710 1x4,78329 1x5,3666 1x6,3460 1x8,4477 1x10,60479 1x12,3022 2x2,3021 2x3,3020 2x4,3795 2x6,3034 2x8,3832 2x10,2445 2x12,4282 2x16,11212 3x3,3031 4x4,3032 4x6,3035 4x8,3030 4x10,3029 4x12,3958 6x6,3036 6x8,3033 6x10,3028 6x12,3027 6x16,41539 8x8,91405 16x16"),
        ("tile", "3070 1x1,3069 1x2,63864 1x3,2431 1x4,6636 1x6,4162 1x8,3068 2x2,26603 2x3,87079 2x4,69729 2x6"),
        ("slope", "3040 1x2,3039 2x2,3038 3x2,3037 4x2"),
        ("round", "3062 1x1,3941 2x2"), ("roundplate", "4073 1x1,6141 1x1,4032 2x2"));

    static Dictionary<string, Part> Table(params (string Kind, string List)[] of) => of.SelectMany(k => k.List.Split(',').Select(e =>
    {
        var (number, size) = (e.Split(' ')[0], e.Split(' ')[1].Split('x').Select(int.Parse).ToArray());
        return (number, Part: k.Kind == "slope" ? new Part("slope", size[0], 2) : new Part(k.Kind, size[1], size[0]));
    })).ToDictionary(x => x.number, x => x.Part);

    /// <summary>The part of a number: "3001", "3070b" (a letter is only its version); null when it isn't a plain one.</summary>
    public static Part? OfNumber(string number)
    {
        number = number.Trim().ToLowerInvariant();
        return Numbers.GetValueOrDefault(number) ?? (number.Length > 1 && number[^1] is >= 'a' and <= 'd' ? Numbers.GetValueOrDefault(number[..^1]) : null);
    }

    public sealed record Line(Part Part, string Color, int Count);
    /// <param name="Other">Parts in the list that can't be made here: the shaped, printed and technical ones.</param>
    public sealed record PartsList(List<Line> Lines, int Pieces, int Other)
    {
        public int Can => Lines.Sum(l => l.Count);
    }

    /// <summary>A parts list as a CSV file: a column with part numbers, one with how many, and one with colors if it has it.</summary>
    public static PartsList Read(TextReader text)
    {
        List<string> Cells(string line)
        {
            var (cells, cell, quoted) = (new List<string>(), new System.Text.StringBuilder(), false);
            foreach (var ch in line)
                if (ch == '"') quoted = !quoted;
                else if (!quoted && ch is ',' or ';' or '\t') { cells.Add(cell.ToString().Trim()); cell.Clear(); }
                else cell.Append(ch);
            cells.Add(cell.ToString().Trim());
            return cells;
        }
        var head = Cells((text.ReadLine() ?? "").TrimStart('\uFEFF')).Select(h => h.ToLowerInvariant()).ToList();
        int Column(params string[] names) => names.Select(n => head.IndexOf(n)).FirstOrDefault(i => i >= 0, -1);
        int part = Column("part", "part_num", "part number", "blitemno", "design id", "item no"), count = Column("quantity", "qty", "count"), color = Column("color", "color name", "colour", "color_id", "ldrawcolorid");
        var spare = Column("is spare", "is_spare");
        if (part < 0 || count < 0) throw new InvalidOperationException("That isn't a parts list: it needs a column called Part and one called Quantity. Rebrickable's \"Export parts\" as CSV has both.");
        var lines = new Dictionary<(Part, string), int>();
        int all = 0, other = 0;
        while (text.ReadLine() is { } row)
        {
            var c = Cells(row);
            if (c.Count <= Math.Max(part, count) || !int.TryParse(c[count], NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) || n is < 1 or > 100_000) continue;
            if (spare >= 0 && spare < c.Count && c[spare].StartsWith("t", StringComparison.OrdinalIgnoreCase)) continue;
            all += n;
            if (OfNumber(c[part]) is not { } p) { other += n; continue; }
            var key = (p, color >= 0 && color < c.Count ? c[color] : "");
            lines[key] = lines.GetValueOrDefault(key) + n;
        }
        if (all == 0) throw new InvalidOperationException("The list has no parts in it.");
        return new(lines.Select(l => new Line(l.Key.Item1, l.Key.Item2, l.Value)).OrderBy(l => l.Color).ThenBy(l => l.Part.Kind).ThenBy(l => l.Part.Across * l.Part.Deep).ToList(), all, other);
    }

    /// <summary>
    /// The bricks set out in rows on as many plates as they need, each plate one piece to print. A part of each kind is
    /// worked out once.
    /// </summary>
    public static List<GeneratedPart> SetOut(IEnumerable<(Part Part, int Count)> bricks, double loose, double plate = 230, int most = 12)
    {
        var made = new Dictionary<Part, Mesh>();
        var plates = new List<Mesh> { new() };
        double x = 0, y = 0, row = 0;
        const double apart = 3;
        foreach (var (part, count) in bricks.Where(b => b.Count > 0).OrderByDescending(b => b.Part.Deep).ThenByDescending(b => b.Part.Across))
        {
            if (!made.TryGetValue(part, out var one)) made[part] = one = Make(part, loose);
            double w = part.Across * Pitch, d = part.Deep * Pitch;
            for (var i = 0; i < count; i++)
            {
                if (x > 0 && x + w > plate) (x, y, row) = (0, y + row + apart, 0);
                if (y > 0 && y + d > plate)
                {
                    if (plates.Count == most) return Named(plates);
                    plates.Add(new());
                    (x, y, row) = (0, 0, 0);
                }
                plates[^1].Merge(one.Shifted(x + w / 2, y + d / 2));
                (x, row) = (x + w + apart, Math.Max(row, d));
            }
        }
        return Named(plates);
    }

    static List<GeneratedPart> Named(List<Mesh> plates) =>
        plates.Select((m, i) => new GeneratedPart(plates.Count > 1 ? $"bricks {i + 1}" : "bricks", m, 1, plates.Count > 1 ? $"bricks {i + 1}" : "main")).ToList();
}
