namespace ForgeControl.Services;

/// <summary>
/// Legs that turn a board into a monitor riser or a small shelf: a frame with a slot the board slides through, and an
/// open pattern below it. They print lying on their side. Seen from the end of the board, X across it and Y up.
/// </summary>
public static class ShelfLegs
{
    public static readonly (string Text, string Tag)[] Looks =
        [("Braces", "braces"), ("Crossed", "cross"), ("Honeycomb", "honeycomb"), ("Wrought iron", "scroll")];

    /// <summary>Boards as the store sells them, with the size they really are.</summary>
    public static readonly (string Text, string Tag, double Thick, double Deep)[] Boards =
    [
        ("1 × 8 board (3/4 × 7 1/4 in)", "1x8", 19, 184), ("1 × 6 board (3/4 × 5 1/2 in)", "1x6", 19, 140), ("1 × 10 board (3/4 × 9 1/4 in)", "1x10", 19, 235),
        ("Shelf board, 18 × 200 mm", "200", 18, 200), ("Another size", "", 0, 0),
    ];

    /// <param name="High">From the desk to the top of the board.</param>
    /// <param name="Wide">Along the board: the height it prints at.</param>
    /// <param name="Frame">The frame's thickness.</param>
    /// <param name="Play">Room round the board.</param>
    public sealed record Spec(double Thick = 19, double Deep = 184, double High = 130, string Look = "braces", double Wide = 25, double Frame = 7, double Play = 0.5, int Count = 2);

    /// <param name="Under">What fits under the shelf, in height.</param>
    public sealed record Made(List<GeneratedPart> Parts, double Across, double Tall, double Under, int Count);

    /// <summary>The most two of them may take on the bed, one behind the other.</summary>
    const double Bed = 262;

    public static Made Make(Spec s)
    {
        if (s.Thick is < 3 or > 45) throw new InvalidOperationException("The board is 3 to 45 mm thick.");
        if (s.Deep is < 60 or > 245) throw new InvalidOperationException("The board is 60 to 245 mm deep: the leg goes round it and has to fit the bed.");
        if (s.Frame is < 4 or > 16) throw new InvalidOperationException("The frame is 4 to 16 mm thick.");
        double w = s.Deep + s.Play + 2 * s.Frame, h = s.High + s.Frame;       // a strip of the frame goes over the board
        if (w > 266 || h > 266) throw new InvalidOperationException("That is bigger than the bed. Make the frame thinner or the legs lower.");
        double slot = s.High - s.Thick - s.Play, ceiling = slot - s.Frame, floor = s.Frame, inside = w - 2 * s.Frame, tall = ceiling - floor;
        if (tall < 25) throw new InvalidOperationException($"These are too low for the board: make them at least {Math.Ceiling(s.Thick + s.Play + 2 * s.Frame + 25):0} mm high.");

        var g = Field.Grid.Around(-w / 2, 0, w / 2, h, Field.Grid.CellFor(Math.Max(w, h)), 2);
        var outside = Field.Of(g, Field.Rect(0, h / 2, w, h, Math.Min(12, s.Frame + 3)));
        // The board's slot keeps square corners.
        var board = Field.Of(g, Field.Rect(0, slot + (s.Thick + s.Play) / 2, inside, s.Thick + s.Play, 0.01));
        var open = Field.Of(g, Field.Rect(0, (floor + ceiling) / 2, inside, tall, Math.Min(6, tall / 4)));
        var fill = Fill(s.Look, inside, floor, ceiling, Math.Clamp(s.Frame * 0.75, 3.5, 10));
        // A fillet where the pattern meets the frame: a corner is where it would crack.
        var part = Field.Of(g, (x, y) =>
        {
            double frame = -open.At(x, y), bar = fill(x, y), k = Math.Max(5 - Math.Abs(frame - bar), 0) / 5;
            return Math.Max(frame, bar) + k * k * 1.25;
        }).Keep(outside).Cut(board);

        var count = s.Count > 1 && 2 * h + 6 <= Bed ? 2 : 1;
        var parts = new List<GeneratedPart>();
        const double edge = 0.8;
        for (var i = 0; i < count; i++)
        {
            var up = i * (h + 6);
            var leg = new Mesh().Raise(part.Grow(-edge / 2), 0, edge / 2).Raise(part, edge / 2, s.Wide - edge / 2).Raise(part.Grow(-edge / 2), s.Wide - edge / 2, s.Wide);
            parts.Add(new($"leg {i + 1}", leg.Turned((x, y, z) => (x, y + up, z)), 1, $"leg {i + 1}"));
        }
        return new(parts, w, h, ceiling, count);
    }

    // ---- a board to print, in pieces -------------------------------------------------------------------------------

    /// <summary>The longest a piece is, without its dovetails.</summary>
    const double Piece = 240, Tail = 9;

    /// <summary>How many pieces a board this long takes. A leg goes round every joint and near each end: one more than the pieces.</summary>
    public static int Pieces(double length) => Math.Max(1, (int)Math.Ceiling(length / Piece - 1e-6));

    /// <summary>
    /// One piece of a board that looks like planks: grooves between them and the grain cut into the top. Dovetails hold it to the
    /// next, and the leg's slot goes round the joint. Lies as it prints, X along the board, its top up.
    /// </summary>
    /// <param name="Index">Which piece, from 0 at the left.</param>
    /// <param name="Inlay">The grain filled with filament 2.</param>
    public sealed record Board(double Length, double Deep = 184, double Thick = 19, int Index = 0, bool Inlay = false);

    public static List<GeneratedPart> MakeBoard(Board b)
    {
        if (b.Length is < 100 or > 1500) throw new InvalidOperationException("The board is 100 to 1500 mm long.");
        if (b.Deep is < 60 or > 245) throw new InvalidOperationException("The board is 60 to 245 mm deep: a piece has to fit the bed.");
        if (b.Thick is < 10 or > 45) throw new InvalidOperationException("A printed board is 10 to 45 mm thick: thinner bends.");
        int count = Pieces(b.Length), at = Math.Clamp(b.Index, 0, count - 1);
        double one = b.Length / count, left = at * one, half = b.Deep / 2, deep = 0.6;
        var g = Field.Grid.Around(-1, -half - 1, one + Tail + 1, half + 1, 0.3, 2);
        // Dovetails across the joint, the same on every piece: wider at their ends, so they can't pull apart.
        var tails = Math.Max(2, (int)Math.Round(b.Deep / 60));
        double Dovetail(double x, double y, double play)
        {
            var across = Math.Abs(y - (Math.Clamp(Math.Floor((y + half) / b.Deep * tails), 0, tails - 1) + 0.5) * b.Deep / tails + half);
            return Math.Min((8 + 0.35 * x - across) * 0.94 + play, Math.Min(Tail + play - x, x + 3));
        }
        var body = Field.Of(g, (x, y) =>
        {
            var v = Math.Min(Math.Min(x, one - x), half - Math.Abs(y));
            if (at < count - 1) v = Math.Max(v, Dovetail(x - one, y, 0));
            return at > 0 ? Math.Min(v, -Dovetail(x, y, 0.15)) : v;
        });
        var planks = Math.Max(2, (int)Math.Round(b.Deep / 58));
        double plank = b.Deep / planks;
        // The grain runs on from piece to piece: it is drawn on the whole board.
        double Groove(double x, double y)
        {
            double line = Math.Clamp(Math.Round((y + half) / plank), 1, planks - 1) * plank - half;
            return 0.7 - Math.Abs(y - line);
        }
        double Grain(double x, double y)
        {
            double k = Math.Clamp(Math.Floor((y + half) / plank), 0, planks - 1), v = y + half - (k + 0.5) * plank, u = x + left + k * 371;
            // Lines that wander along the plank, and part round a knot here and there.
            double rings = v + 5 * Math.Sin(u * 0.011 + k * 2) + 2.2 * Math.Sin(u * 0.027 + k * 5 + v * 0.03);
            const double apart = 233;
            double cell = Math.Floor(u / apart), kx = (cell + 0.3 + 0.4 * Math.Abs(Math.Sin(cell * 12.9 + k))) * apart, kv = plank * 0.2 * Math.Sin(cell * 7.7 + k * 3);
            double dx = (u - kx) / 3.2, dv = v - kv, knot = Math.Sqrt(dx * dx + dv * dv);
            rings += 7.5 * Math.Exp(-knot * knot / 60) * Math.Sign(dv) * (1 - Math.Exp(-dv * dv / 6));
            double wave = rings / 5.2, off = Math.Abs(wave - Math.Round(wave)) * 5.2;
            // The lines come and go.
            double thick = 0.42 + 0.3 * Math.Sin(u * 0.019 + Math.Round(wave) * 2.4), eye = 1.6 - knot;
            return Math.Max(Math.Min(thick - off, knot - 4.2), Math.Max(eye, 0.45 - Math.Abs(knot - 3.4)));
        }
        double edge = 0.5;
        var grooves = Field.Of(g, Groove);
        var grain = Field.Of(g, (x, y) => Math.Min(Grain(x, y), Math.Min(-Groove(x, y) - 1, half - 1.5 - Math.Abs(y)))).Keep(body.Grow(-0.8));
        var top = body.Grow(-edge / 2).Cut(grooves).Cut(grain);
        var name = $"board {at + 1}";
        List<GeneratedPart> parts = [new(name, new Mesh().Raise(body.Grow(-edge / 2), 0, edge).Raise(body, edge, b.Thick - deep).Raise(top, b.Thick - deep, b.Thick), 1, name)];
        if (b.Inlay) parts.Add(new("grain", new Mesh().Raise(grain, b.Thick - deep, b.Thick), 2, name));
        return parts;
    }

    static Func<double, double, double> Fill(string look, double wide, double low, double high, double bar)
    {
        double half = wide / 2, tall = high - low, mid = (low + high) / 2, t = bar / 2;
        switch (look)
        {
            case "cross":
                return (x, y) => Math.Max(Field.Bar(x, y, -half, low, half, high, t), Field.Bar(x, y, half, low, -half, high, t));
            case "honeycomb":
            {
                var p = Math.Clamp(tall / 2.1, 18, 44);
                return (x, y) =>
                {
                    double h = p * 0.8660254, best = 99, row = Math.Round((y - mid) / h);
                    for (var r = row - 1; r <= row + 1; r++)
                    {
                        var off = ((int)r & 1) * p / 2;
                        double dx = Math.Abs(x - Math.Round((x - off) / p) * p - off), dy = Math.Abs(y - mid - r * h);
                        best = Math.Min(best, Math.Max(dx, dx * 0.5 + dy * 0.8660254));
                    }
                    return best - p / 2 + 1.5;
                };
            }
            case "scroll":
            {
                // Rings from the foot to the shelf, each with a spiral that winds in, tied to each other and to the frame.
                var n = Math.Max(1, (int)Math.Round(wide / tall));
                double one = wide / n, r = Math.Min(tall, one) / 2 + 0.6, wire = 1.6;
                return (x, y) =>
                {
                    var i = Math.Clamp(Math.Floor((x + half) / one), 0, n - 1);
                    double way = (int)i % 2 == 0 ? 1 : -1, cx = -half + (i + 0.5) * one, dx = (x - cx) * way, dy = y - mid, d = Math.Sqrt(dx * dx + dy * dy);
                    var v = Math.Max(wire - Math.Abs(d - r), Math.Min(wire - Math.Min(Math.Abs(dy), Math.Abs(dx)), d - r));
                    if (d > r) return v;
                    var ang = Math.Atan2(dy, dx);
                    for (var k = 0; k <= 2; k++)
                    {
                        var u = (ang + Math.PI + k * 2 * Math.PI) / (3 * Math.PI);
                        if (u <= 1) v = Math.Max(v, wire * 0.85 - Math.Abs(d - r * (1 - 0.74 * u)));
                    }
                    return Math.Max(v, wire * 1.7 - Math.Sqrt(Math.Pow(dx - r * 0.26, 2) + dy * dy));
                };
            }
            default:
                // Up from the feet to the middle of the shelf, where a monitor stands, and back down.
                return (x, y) => Field.Bar(Math.Abs(x), y, half, low, bar * 0.4, high, t);
        }
    }
}
