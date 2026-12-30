using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>
/// A card that shows what four filaments really do together: steps of cyan, magenta and yellow, their mixes, and steps of
/// white, on a white plate in a frame of cyan with magenta over it. A photo of it on a table says how each colour looks on white; a photo with
/// light behind it says how it tints and dims light. <see cref="Read"/> finds the frame in the photo, whichever way it lies.
/// <para>Every patch is measured against the plain white right beside it, so the lamp's colour, its brightness and light
/// that falls off to one side cancel out. What is left over is the phone's own tone curve.</para>
/// </summary>
public static class ColorCard
{
    public const double Layer = 0.08;
    const int Under = 8;                                   // layers of white under the colours, above the first layer
    const double Patch = 10, Pitch = 14, Room = 2, Edge = 5;
    const int Cols = 6, Rows = 5;
    const double InW = Cols * Pitch + 2 * Room, InH = Rows * Pitch + 2 * Room;
    public const double Wide = InW + 2 * Edge, High = InH + 2 * Edge;
    // A white window in the frame's top, left of the middle, says which way up the photo is.
    const double WinX = Edge + InW * 0.25, WinW = 12, WinH = 2.4;

    /// <summary>What lies on the plate at one patch: layers of each colour, or mm of extra white.</summary>
    public sealed record Cell(int C, int M, int Y, double White = 0)
    {
        public int Of(int k) => k == 0 ? C : k == 1 ? M : Y;
    }

    /// <summary>The patches, row by row from the top left.</summary>
    public static readonly IReadOnlyList<Cell> Cells =
    [
        new(1, 0, 0), new(2, 0, 0), new(4, 0, 0), new(6, 0, 0), new(10, 0, 0), new(1, 1, 1),
        new(0, 1, 0), new(0, 2, 0), new(0, 4, 0), new(0, 6, 0), new(0, 10, 0), new(2, 2, 2),
        new(0, 0, 1), new(0, 0, 2), new(0, 0, 4), new(0, 0, 6), new(0, 0, 10), new(4, 4, 4),
        new(2, 2, 0), new(4, 4, 0), new(2, 0, 2), new(4, 0, 4), new(0, 2, 2), new(0, 4, 4),
        new(0, 0, 0, 0.4), new(0, 0, 0, 0.8), new(0, 0, 0, 1.2), new(0, 0, 0, 1.8), new(0, 0, 0, 2.4), new(3, 1, 2),
    ];

    /// <summary>A patch's middle, in mm from the card's top left corner, down.</summary>
    static (double X, double Y) At(int i) => (Edge + Room + (i % Cols + 0.5) * Pitch, Edge + Room + (i / Cols + 0.5) * Pitch);

    // ---- the print -------------------------------------------------------------------------------------------------

    /// <summary>The card's parts: white is filament 1, cyan, magenta and yellow 2 to 4.</summary>
    public static List<GeneratedPart> Make()
    {
        var top = Stack.Z(Under + 1, Layer, Stack.FirstLayer);
        var mesh = Enumerable.Range(0, 4).Select(_ => new Mesh()).ToArray();
        // From mm down from the top left to the bed, the card's middle on 0, 0.
        void Box(int f, double x, double y, double w, double h, double z0, double z1) => mesh[f].Box(x - Wide / 2, High / 2 - y - h, z0, x + w - Wide / 2, High / 2 - y, z1);
        Box(0, 0, 0, Wide, High, 0, top);
        for (var i = 0; i < Cells.Count; i++)
        {
            var ((x, y), cell, z) = (At(i), Cells[i], top);
            for (var k = 0; k < 3; k++)
                if (cell.Of(k) is > 0 and var n) { Box(k + 1, x - Patch / 2, y - Patch / 2, Patch, Patch, z, z + n * Layer); z += n * Layer; }
            if (cell.White > 0) Box(0, x - Patch / 2, y - Patch / 2, Patch, Patch, top, top + cell.White);
        }
        double winY = (Edge - WinH) / 2;
        for (var k = 0; k < 2; k++)
        {
            double z0 = top + 4 * k * Layer, z1 = z0 + 4 * Layer;
            Box(k + 1, 0, 0, WinX, Edge, z0, z1);
            Box(k + 1, WinX + WinW, 0, Wide - WinX - WinW, Edge, z0, z1);
            Box(k + 1, WinX, 0, WinW, winY, z0, z1);
            Box(k + 1, WinX, winY + WinH, WinW, winY, z0, z1);
            Box(k + 1, 0, High - Edge, Wide, Edge, z0, z1);
            Box(k + 1, 0, Edge, Edge, InH, z0, z1);
            Box(k + 1, Wide - Edge, Edge, Edge, InH, z0, z1);
        }
        string[] names = ["white", "cyan", "magenta", "yellow"];
        return mesh.Select((m, f) => new GeneratedPart(names[f], m, f + 1, "card")).ToList();
    }

    // ---- the photo -------------------------------------------------------------------------------------------------

    /// <summary>What a photo says. For the colours, per mm and channel: the log of the light left, and (off white) the colour thick plastic ends at.</summary>
    /// <param name="WhiteLit">Lit from behind: the mm of white that take the light down to a third. 0 when it isn't.</param>
    /// <param name="Off">How far the worked-out colours are from the photo's, 0 to 1, on average.</param>
    /// <param name="Seen">Each patch as the photo has it against the white, and as worked out (red, green, blue).</param>
    public sealed record Reading(double[][] Log, double[][] Floor, double WhiteLit, double Off, IReadOnlyList<(double[] Photo, double[] Worked)> Seen);

    const double Gamma = 2.2;
    static readonly double[] Linear = [.. Enumerable.Range(0, 256).Select(v => v / 255.0).Select(v => v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4))];

    /// <summary>The photo, in the usual screen colours: a phone may save it in its own, wider ones.</summary>
    static Lithophane.Picture Load(string photo)
    {
        if (!File.Exists(photo)) throw new InvalidOperationException($"There's no picture at {photo}.");
        try
        {
            return TextMesh.OnSta(() =>
            {
                var frame = BitmapDecoder.Create(new Uri(photo), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                BitmapSource bmp = frame;
                try
                {
                    if (frame.ColorContexts is { Count: > 0 } from) bmp = new ColorConvertedBitmap(frame, from[0], new ColorContext(PixelFormats.Bgra32), PixelFormats.Bgra32);
                }
                catch (Exception) { bmp = frame; }   // a profile Windows can't use: the colours as they are
                var scale = Math.Min(1, 2400.0 / Math.Max(bmp.PixelWidth, bmp.PixelHeight));
                if (scale < 1) bmp = new TransformedBitmap(bmp, new ScaleTransform(scale, scale));
                if (bmp.Format != PixelFormats.Bgra32) bmp = new FormatConvertedBitmap(bmp, PixelFormats.Bgra32, null, 0);
                var px = new byte[bmp.PixelWidth * bmp.PixelHeight * 4];
                bmp.CopyPixels(px, bmp.PixelWidth * 4, 0);
                return new Lithophane.Picture(px, bmp.PixelWidth, bmp.PixelHeight);
            });
        }
        catch (Exception e) { throw new InvalidOperationException($"The picture couldn't be read ({Path.GetFileName(photo)}). A JPEG or PNG works best.", e); }
    }

    /// <summary>There's no card to be seen in the photo.</summary>
    public sealed class UnseenException(string message) : InvalidOperationException(message);

    /// <summary>Reads a photo of the card: on a table, or with a light behind it (<paramref name="lit"/>).</summary>
    public static Reading Read(string photo, bool lit)
    {
        var pic = Load(photo);
        var to = Find(pic, 900) ?? Find(pic, 2400) ?? throw new UnseenException(Dark(pic) ? TooDark(lit) :
            "The card's colored frame wasn't found. Take the photo from straight above with the whole card in it" + (lit ? "." : ", on plain white paper."));
        double[] Mean(double x, double y, double half)
        {
            // The middle of what is there: a speck or a shine in it doesn't count.
            const int n = 9;
            var all = Enumerable.Range(0, 3).Select(_ => new List<double>(n * n)).ToArray();
            for (var i = 0; i < n; i++)
            for (var j = 0; j < n; j++)
            {
                var (px, py) = to(x + half * (2.0 * i / (n - 1) - 1), y + half * (2.0 * j / (n - 1) - 1));
                var at = (Math.Clamp((int)Math.Round(py), 0, pic.Height - 1) * pic.Width + Math.Clamp((int)Math.Round(px), 0, pic.Width - 1)) * 4;
                for (var c = 0; c < 3; c++) all[c].Add(Linear[pic.Pixels[at + 2 - c]]);
            }
            return [.. all.Select(v => { v.Sort(); return v.Skip(v.Count / 4).Take(v.Count / 2).Average(); })];
        }
        var seen = new List<double[]>();
        var whites = new List<double[]>();
        for (var i = 0; i < Cells.Count; i++)
        {
            var (x, y) = At(i);
            var beside = new[] { (-1, -1), (1, -1), (-1, 1), (1, 1) }.Select(d => Mean(x + d.Item1 * Pitch / 2, y + d.Item2 * Pitch / 2, 0.8)).ToList();
            double[] white = [.. Enumerable.Range(0, 3).Select(c => beside.Average(b => b[c]))];
            whites.Add(white);
            var here = Mean(x, y, Patch * 0.28);
            seen.Add([.. Enumerable.Range(0, 3).Select(c => Math.Pow(Math.Clamp(here[c] / Math.Max(white[c], 1e-4), 0, 1.2), 1 / Gamma))]);
        }
        var bright = whites.Select(w => w.Max()).Order().ElementAt(whites.Count / 2);
        if (bright > Linear[252]) throw new InvalidOperationException("The photo is too bright: the white is washed out. Tap the white on the phone's screen, slide the brightness down and take it again.");
        if (bright < Linear[70]) throw new InvalidOperationException(TooDark(lit));

        var log = Enumerable.Range(0, 3).Select(_ => new double[3]).ToArray();
        var floor = Enumerable.Range(0, 3).Select(_ => new double[3]).ToArray();
        var colored = Enumerable.Range(0, Cells.Count).Where(i => Cells[i].White == 0).ToList();
        for (var c = 0; c < 3; c++)
        {
            var best = Solve(p => colored.Sum(i => Math.Pow(Through(Cells[i], k => p[k], k => p[k + 3]) - seen[i][c], 2)), lit);
            for (var k = 0; k < 3; k++) (log[k][c], floor[k][c]) = (best[k], best[k + 3]);
        }
        // Cyan takes the red, magenta the green, yellow the blue: anything else is another order of filaments, or no card.
        for (var k = 0; k < 3; k++)
            if (Enumerable.Range(0, 3).Any(c => c != k && seen[k * Cols + 4][c] < seen[k * Cols + 4][k] - 0.02))
                throw new InvalidOperationException($"The {new[] { "cyan", "magenta", "yellow" }[k]} patches aren't that color. Check that the card was printed with cyan, magenta and yellow in their own toolheads.");
        double whiteLit = 0;
        if (lit)
        {
            double top = 0, under = 0;
            for (var i = 0; i < Cells.Count; i++)
                if (Cells[i].White is > 0 and var mm)
                {
                    var l = 0.2126 * Math.Pow(seen[i][0], Gamma) + 0.7152 * Math.Pow(seen[i][1], Gamma) + 0.0722 * Math.Pow(seen[i][2], Gamma);
                    if (l < 0.01) continue;
                    top += mm * mm; under -= mm * Math.Log(l);
                }
            if (under < top / 6) throw new InvalidOperationException("The thick white patches aren't darker than the thin white, so this isn't lit from behind. Hold the card in front of a white screen or a window.");
            whiteLit = Math.Clamp(top / under, 0.1, 6);
        }
        var pairs = Enumerable.Range(0, Cells.Count).Select(i =>
        {
            var cell = Cells[i];
            double[] worked = [.. Enumerable.Range(0, 3).Select(c => cell.White > 0 ? lit ? Math.Exp(-cell.White / whiteLit / Gamma) : 1 : Through(cell, k => log[k][c], k => floor[k][c]))];
            return (seen[i], worked);
        }).ToList();
        var off = colored.Average(i => Enumerable.Range(0, 3).Average(c => Math.Abs(pairs[i].Item1[c] - pairs[i].worked[c])));
        if (off > 0.09) throw new InvalidOperationException("The patches don't add up, so there may be a shadow or a shine on the card. Take the photo again in soft, even light, without the flash.");
        return new(log, floor, whiteLit, off, pairs);
    }

    static string TooDark(bool lit) => "The photo is too dark to read. Use more light" + (lit ? " behind the card." : ".");

    /// <summary>Even the lightest twentieth of the photo is dark.</summary>
    static bool Dark(Lithophane.Picture pic)
    {
        var some = Enumerable.Range(0, pic.Width * pic.Height / 7).Select(i => pic.Pixels[i * 28 + 1]).Order().ToList();
        return some.Count > 0 && some[some.Count * 19 / 20] < 70;
    }

    /// <summary>Light of one channel after a patch's colours, from the white up: each layer takes it nearer the colour's own.</summary>
    static double Through(Cell cell, Func<int, double> log, Func<int, double> floor)
    {
        var v = 1.0;
        for (var k = 0; k < 3; k++) if (cell.Of(k) > 0) v = floor(k) + (v - floor(k)) * Math.Exp(log(k) * cell.Of(k) * Layer);
        return v;
    }

    /// <summary>The three logs per mm and three end colours that fit best: steps each way in turn, smaller when none helps.</summary>
    static double[] Solve(Func<double[], double> off, bool lit)
    {
        double[]? found = null;
        var least = double.MaxValue;
        foreach (var start in new[] { -0.5, -2.0, -5.0 })
        {
            double[] p = [start, start, start, lit ? 0 : 0.2, lit ? 0 : 0.2, lit ? 0 : 0.2], step = [1, 1, 1, 0.1, 0.1, 0.1];
            var now = off(p);
            for (var round = 0; round < 600 && step.Take(3).Max() > 1e-4; round++)
            for (var i = 0; i < (lit ? 3 : 6); i++)
            {
                var better = false;
                foreach (var way in new[] { 1, -1 })
                {
                    var was = p[i];
                    p[i] = i < 3 ? Math.Clamp(was + way * step[i], -40, 0) : Math.Clamp(was + way * step[i], 0, 1);
                    var then = off(p);
                    if (then < now - 1e-12) { now = then; better = true; break; }
                    p[i] = was;
                }
                step[i] *= better ? 1.3 : 0.6;
                step[i] = Math.Max(step[i], 1e-5);
            }
            if (now < least) (least, found) = (now, p);
        }
        return found!;
    }

    // ---- finding the frame -----------------------------------------------------------------------------------------

    /// <summary>From mm on the card (from its top left, down) to the photo's pixels, or null when there's no card in it. Looked for at up to <paramref name="most"/> pixels: a small card needs more.</summary>
    static Func<double, double, (double X, double Y)>? Find(Lithophane.Picture pic, double most)
    {
        var shrink = Math.Max(1, Math.Max(pic.Width, pic.Height) / most);
        int w = (int)(pic.Width / shrink), h = (int)(pic.Height / shrink);
        // Cyan with magenta over it: blue when the magenta lets the cyan through, purple to magenta when it covers it.
        foreach (var (purple, red, green) in new[]
                 {
                     (false, 0.25, 0.15), (false, 0.35, 0.25), (false, 0.15, 0.08), (false, 0.05, 0.12),
                     (true, 0.5, 0.3), (true, 0.5, 0.2), (true, 0.5, 0.45),
                 })
        {
            var ink = new bool[w * h];
            for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = ((int)((y + 0.5) * shrink) * pic.Width + (int)((x + 0.5) * shrink)) * 4;
                double b = pic.Pixels[i], g = pic.Pixels[i + 1], r = pic.Pixels[i + 2];
                var top = Math.Max(r, b);
                ink[y * w + x] = purple ? top > 24 && (top - g) / top > green && b > top * red : b > 24 && (b - r) / b > red && (b - g) / b > green;
            }
            foreach (var blob in Blobs(ink, w, h).Take(6))
            {
                // Cut off by the photo's edge, its corners aren't there to go by.
                if (blob.Any(p => p.X == 0 || p.Y == 0 || p.X == w - 1 || p.Y == h - 1) || Corners(blob) is not { } q) continue;
                for (var turn = 0; turn < 4; turn++)
                {
                    var map = Square([.. Enumerable.Range(0, 4).Select(i => q[(i + turn) % 4])]);
                    bool Ink(double x, double y)
                    {
                        var (px, py) = map(x, y);
                        int a = (int)Math.Round(px), b = (int)Math.Round(py);
                        return a >= 0 && b >= 0 && a < w && b < h && ink[b * w + a];
                    }
                    int on = 0, all = 0;
                    for (var i = 1; i < 40; i++)
                    {
                        double x = Wide * i / 40, y = High * i / 40;
                        foreach (var (a, b) in new[] { (x, High - Edge / 2), (Edge / 2, y), (Wide - Edge / 2, y), (x, Edge / 2) })
                        {
                            if (b == Edge / 2 && a > WinX - 1.5 && a < WinX + WinW + 1.5) continue;
                            all++;
                            if (Ink(a, b)) on++;
                        }
                    }
                    var white = Enumerable.Range(0, 5).Count(i => !Ink(WinX + WinW * (0.2 + 0.15 * i), Edge / 2));
                    // Just inside the frame it is plain white all round.
                    var inside = Enumerable.Range(1, 19).Count(i => !Ink(Wide * i / 20, Edge + 2.2) || !Ink(Wide * i / 20, High - Edge - 2.2));
                    if (on < all * 0.88 || white < 4 || inside < 17) continue;
                    return (x, y) => { var (px, py) = map(x, y); return ((px + 0.5) * shrink - 0.5, (py + 0.5) * shrink - 0.5); };
                }
            }
        }
        return null;
    }

    /// <summary>The joined-up patches of a mask, the widest-spread first.</summary>
    static IEnumerable<List<(int X, int Y)>> Blobs(bool[] ink, int w, int h)
    {
        var seen = new bool[ink.Length];
        var made = new List<(List<(int X, int Y)> P, int Size)>();
        var todo = new Stack<int>();
        for (var s = 0; s < ink.Length; s++)
        {
            if (!ink[s] || seen[s]) continue;
            var p = new List<(int X, int Y)>();
            seen[s] = true;
            todo.Push(s);
            while (todo.Count > 0)
            {
                var i = todo.Pop();
                int x = i % w, y = i / w;
                p.Add((x, y));
                for (var dy = -1; dy <= 1; dy++)
                for (var dx = -1; dx <= 1; dx++)
                {
                    int a = x + dx, b = y + dy;
                    if (a < 0 || b < 0 || a >= w || b >= h || seen[b * w + a] || !ink[b * w + a]) continue;
                    seen[b * w + a] = true;
                    todo.Push(b * w + a);
                }
            }
            var size = Math.Min(p.Max(q => q.X) - p.Min(q => q.X), p.Max(q => q.Y) - p.Min(q => q.Y));
            if (size > Math.Min(w, h) * 0.12) made.Add((p, size));
        }
        return made.OrderByDescending(m => m.Size).Select(m => m.P);
    }

    /// <summary>The four corners of a patch that is a square seen from any side, clockwise in the photo.</summary>
    static List<(double X, double Y)>? Corners(List<(int X, int Y)> blob)
    {
        // Only the ends of each row can be corners.
        var p = blob.GroupBy(q => q.Y).SelectMany(g => new[] { (X: (double)g.Min(q => q.X), Y: (double)g.Key), (X: (double)g.Max(q => q.X), Y: (double)g.Key) }).Distinct().ToList();
        double Far((double X, double Y) a, (double X, double Y) b) => (a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y);
        var mid = (X: p.Average(q => q.X), Y: p.Average(q => q.Y));
        var a = p.MaxBy(q => Far(q, mid));
        var c = p.MaxBy(q => Far(q, a));
        double Side((double X, double Y) q) => (c.X - a.X) * (q.Y - a.Y) - (c.Y - a.Y) * (q.X - a.X);
        var b = p.MinBy(Side);
        var d = p.MaxBy(Side);
        if (Side(b) >= 0 || Side(d) <= 0) return null;
        // From corner to corner the biggest area wins: each in turn moves to where it adds the most.
        var made = new[] { a, b, c, d };
        for (var round = 0; round < 4; round++)
        for (var i = 0; i < 4; i++)
        {
            var (l, n) = (made[(i + 3) % 4], made[(i + 1) % 4]);
            made[i] = p.MaxBy(q => (n.X - l.X) * (l.Y - q.Y) - (n.Y - l.Y) * (l.X - q.X));
        }
        return [.. made];
    }

    /// <summary>The view of the card whose corners (top left, top right, bottom right, bottom left) are at these pixels.</summary>
    static Func<double, double, (double X, double Y)> Square((double X, double Y)[] q)
    {
        (double X, double Y)[] from = [(0, 0), (Wide, 0), (Wide, High), (0, High)];
        var m = new double[8, 9];
        for (var i = 0; i < 4; i++)
        {
            var ((x, y), (u, v)) = (from[i], q[i]);
            double[] one = [x, y, 1, 0, 0, 0, -u * x, -u * y, u], two = [0, 0, 0, x, y, 1, -v * x, -v * y, v];
            for (var k = 0; k < 9; k++) (m[2 * i, k], m[2 * i + 1, k]) = (one[k], two[k]);
        }
        for (var i = 0; i < 8; i++)
        {
            var best = Enumerable.Range(i, 8 - i).MaxBy(r => Math.Abs(m[r, i]));
            for (var k = 0; k < 9; k++) (m[i, k], m[best, k]) = (m[best, k], m[i, k]);
            if (Math.Abs(m[i, i]) < 1e-12) return (_, _) => (-1, -1);
            for (var r = 0; r < 8; r++)
            {
                if (r == i) continue;
                var f = m[r, i] / m[i, i];
                for (var k = i; k < 9; k++) m[r, k] -= f * m[i, k];
            }
        }
        var s = Enumerable.Range(0, 8).Select(i => m[i, 8] / m[i, i]).ToArray();
        return (x, y) => { var d = s[6] * x + s[7] * y + 1; return ((s[0] * x + s[1] * y + s[2]) / d, (s[3] * x + s[4] * y + s[5]) / d); };
    }

    // ---- what it found ---------------------------------------------------------------------------------------------

    /// <summary>The patches as a picture: each as the photo has it, its right half as the colour tools now work it out.</summary>
    public static byte[] Picture(Reading r)
    {
        const int size = 84, gap = 14;
        int w = Cols * (size + gap) + gap, h = Rows * (size + gap) + gap;
        var px = new byte[w * h * 4];
        Array.Fill(px, (byte)0xF4);
        for (var i = 3; i < px.Length; i += 4) px[i] = 255;
        for (var i = 0; i < r.Seen.Count; i++)
        for (var y = 0; y < size; y++)
        for (var x = 0; x < size; x++)
        {
            var v = x < size / 2 ? r.Seen[i].Photo : r.Seen[i].Worked;
            var at = ((gap + i / Cols * (size + gap) + y) * w + gap + i % Cols * (size + gap) + x) * 4;
            for (var c = 0; c < 3; c++) px[at + 2 - c] = (byte)Math.Clamp(Math.Round(v[c] * 0xF4), 0, 255);
        }
        return Lithophane.Png(new Lithophane.Picture(px, w, h));
    }
}
