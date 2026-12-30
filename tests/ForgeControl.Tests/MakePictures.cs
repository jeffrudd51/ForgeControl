using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// Draws the pictures in Tools → Make something from the models the makers really build, so a picture can't show
/// something the app doesn't make. It only runs when asked: set FORGECONTROL_MAKE_PICTURES to the folder to write to
/// (Assets), and FORGECONTROL_MAKE_PHOTO / FORGECONTROL_MAKE_STL to a picture and the model made from it.
/// </summary>
public class MakePictures
{
    const int W = 640, H = 476, Over = 3;

    sealed record Part(Mesh Mesh, (double R, double G, double B) Color, bool Smooth = false, Func<double, double>? Glow = null,
                       Func<double, double, double, (double R, double G, double B)?>? Paint = null, double Shine = 1, bool Emit = false);

    // Ember, and the four dots of ForgeControl's mark.
    static readonly (double, double, double) Orange = (1.00, 0.42, 0.13), Gold = (1.00, 0.72, 0.22), Red = (0.78, 0.13, 0.07), Blue = (0.22, 0.50, 1.00),
        White = (0.96, 0.96, 0.94), Silver = (0.74, 0.77, 0.82), Grey = (0.40, 0.43, 0.48), Ink = (0.07, 0.08, 0.12), Rock = (0.62, 0.48, 0.36);

    static readonly (double, double, double) Navy = (0.09, 0.22, 0.50), Steel = (0.46, 0.51, 0.60), Coal = (0.27, 0.29, 0.34);
    // The slate they all stand on.
    static readonly (double R, double G, double B) Room = (0.24, 0.29, 0.42);

    static Mesh At(Mesh m, double dx, double dy, double dz = 0) => Map(m, (x, y, z) => (x + dx, y + dy, z + dz));
    /// <summary>With its middle at a place on the table.</summary>
    static Mesh Put(Mesh m, double x, double y)
    {
        var v = m.Faces.SelectMany(t => t).ToList();
        return At(m, x - (v.Min(p => p.X) + v.Max(p => p.X)) / 2, y - (v.Min(p => p.Y) + v.Max(p => p.Y)) / 2, -v.Min(p => p.Z));
    }
    /// <summary>Each solid in a mesh on its own: the pieces of a puzzle.</summary>
    static List<Mesh> Solids(Mesh m)
    {
        var root = new Dictionary<(float, float, float), (float, float, float)>();
        (float, float, float) Root((float, float, float) v)
        {
            while (root.TryGetValue(v, out var up) && up != v) v = up;
            return v;
        }
        var faces = m.Faces.ToList();
        foreach (var t in faces)
            for (var k = 0; k < 3; k++)
            {
                var (a, b) = (Root(t[0]), Root(t[k]));
                root.TryAdd(a, a); root.TryAdd(b, b);
                if (a != b) root[b] = a;
            }
        return faces.GroupBy(t => Root(t[0])).Select(g => { var r = new Mesh(); foreach (var t in g) r.Triangle(t[0], t[1], t[2]); return r; }).ToList();
    }
    static Mesh Spun(Mesh m, double degrees)
    {
        double c = Math.Cos(degrees * Math.PI / 180), s = Math.Sin(degrees * Math.PI / 180);
        return Map(m, (x, y, z) => (x * c - y * s, x * s + y * c, z));
    }

    /// <summary>A split ring lying through a keyring's hole, its middle at x.</summary>
    static Mesh SplitRing(double x)
    {
        var m = new Mesh();
        const int n = 72, k = 14;
        (double, double, double) P(int i, int j)
        {
            double a = 2 * Math.PI * (i % n) / n, b = 2 * Math.PI * (j % k) / k, r = 10.5 + 1.0 * Math.Cos(b), z = 1.0 * Math.Sin(b);
            // Tilted, so it goes through the hole and over the tag's end.
            return (x + r * Math.Cos(a), r * Math.Sin(a), z + 3.4 * Math.Cos(a) * (x < 0 ? 1 : -1) * 0.9);
        }
        for (var i = 0; i < n; i++) for (var j = 0; j < k; j++) m.Triangle(P(i, j), P(i + 1, j), P(i + 1, j + 1)).Triangle(P(i, j), P(i + 1, j + 1), P(i, j + 1));
        return m;
    }

    /// <summary>What a filament that changes color does, from the bed up: here red to gold.</summary>
    static Func<double, double, double, (double, double, double)?> Fire(double high) => (_, _, z) =>
    {
        (double R, double G, double B)[] at = [(0.62, 0.04, 0.10), (0.96, 0.18, 0.10), (1.00, 0.44, 0.10), (1.00, 0.76, 0.24)];
        var k = Math.Clamp(z / high, 0, 0.9999) * 3; var i = (int)k; k -= i;
        return (at[i].R + (at[i + 1].R - at[i].R) * k, at[i].G + (at[i + 1].G - at[i].G) * k, at[i].B + (at[i + 1].B - at[i].B) * k);
    };

    /// <summary>Boards with a grain, for things that are screwed to one. Not something the app makes.</summary>
    static (double, double, double)? Wood(double along, double across)
    {
        var line = Math.Sin(across * 1.1 + 2.2 * Math.Sin(along * 0.018) + 0.8 * Math.Sin(along * 0.05 + across * 0.2)) * 0.5 + 0.5;
        var k = 0.80 + 0.20 * line;
        return (0.34 * k, 0.32 * k, 0.33 * k);
    }

    /// <summary>
    /// Draws every picture. FORGECONTROL_MAKE_ONLY names the ones to draw (with commas) while working on them. The
    /// map comes from the map servers: a real place, so it needs the internet.
    /// </summary>
    [Fact]
    public async Task Draw_the_pictures_from_the_real_models()
    {
        const string heavy = "Segoe UI Black";
        var folder = Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_PICTURES");
        if (string.IsNullOrEmpty(folder)) return;
        var only = Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_ONLY")?.Split(',');
        bool Want(string name) => only == null || only.Contains(name);
        void Draw(string name, Func<double[]> scene) { if (Want(name)) Save(folder, $"make-{name}.jpg", scene()); }
        var art = Path.Combine(Path.GetTempPath(), "forgecontrol-make-art");

        // A drawing's parts in the colors it was drawn in, or in the ones given.
        static List<Part> InColor(Signs.Made made, params (double, double, double)[] colors)
        {
            var used = made.Parts.Select(p => p.Filament).Distinct().Order().ToList();
            return made.Parts.Select(p => new Part(p.Mesh, colors.Length > 0 ? colors[used.IndexOf(p.Filament)]
                : (made.Look[used.IndexOf(p.Filament)].R / 255.0, made.Look[used.IndexOf(p.Filament)].G / 255.0, made.Look[used.IndexOf(p.Filament)].B / 255.0))).ToList();
        }

        // ---- signs and gifts ----
        Draw("nameplate", () =>
        {
            var parts = new List<Part>();
            void Plate(Keyrings.Spec s, double dy, params (double, double, double)[] colors) => parts.AddRange(Signs.Standing(Keyrings.Make(s).Parts).Select(p => new Part(At(p.Mesh, 0, dy), p.Name == "foot" ? Ink : colors[p.Filament - 1])));
            Plate(new("FORGECONTROL", "", Font: heavy, Cap: 17, Shape: "bar", Loop: "none", Background: "diamond", Colors: 3, Thick: 5, Bolts: true, Foot: true), 92, Ink, Orange, Coal);
            Plate(new("SAMANTHA", "Workshop", Font: heavy, Cap: 16, Shape: "bar", Loop: "none", Background: "flames", Colors: 3, Thick: 5, Foot: true), -40, Ink, White, Orange);
            return Scene(parts, -14, 36);
        });
        Draw("namesign", () => Scene(InColor(Signs.Make(new(null, 0, "Samantha", "", "Segoe Script", 26, "follow", 5, Thick: 5, Raise: 5, Middle: true, MiddleHigh: 2.5, Colors: 3)), Ink, Silver, Orange), -14, 50));
        Draw("logo", () => Scene(InColor(Signs.Make(new(PictureShapes.Read(MakeArt.Mark(), 4, true), 90, Shape: "follow", Margin: 3, Thick: 4, Raise: 1.6, Colors: 4))), -16, 50));
        Draw("keyring", () =>
        {
            // Three of them, one turned over to show its back. The split rings are steel, not something it makes.
            var parts = new List<Part>();
            void Key(Keyrings.Spec s, bool over, double turn, double dx, double dy, params (double, double, double)[] colors)
            {
                var made = Keyrings.Make(s).Parts;
                var shown = over ? Keyrings.BothSides(made).Skip(made.Count).ToList() : made;
                var v = shown.SelectMany(p => p.Mesh.Faces).SelectMany(f => f).ToList();
                double mx = (v.Min(p => p.X) + v.Max(p => p.X)) / 2, my = (v.Min(p => p.Y) + v.Max(p => p.Y)) / 2, end = over ? v.Max(p => p.X) - mx - 6 : v.Min(p => p.X) - mx + 6;
                parts.AddRange(shown.Select(p => new Part(At(Spun(At(p.Mesh, -mx, -my), turn), dx, dy), colors[p.Filament - 1])));
                parts.Add(new(At(Spun(SplitRing(end + (over ? 9 : -9)), turn), dx, dy, 2), Silver, Smooth: true, Shine: 5));
            }
            Key(new("FORGECONTROL", "", "x", Font: heavy, Cap: 9, Background: "flames", Thick: 4, Colors: 3), false, 0, 0, 20, Ink, Silver, Orange);
            Key(new("KEYS", "", "IF FOUND CALL", "555-0100", heavy, 9, "luggage", Thick: 4, Colors: 3), true, 0, -20, -14, Ink, Orange, Silver);
            Key(new("SHOP", "", "", "", heavy, 9, "dogtag", Background: "diamond", Thick: 4, Colors: 3), false, 0, 12, -47, Orange, Ink, Coal);
            return Scene(parts, -14, 54);
        });
        Draw("ornament", () =>
        {
            var parts = new List<Part>();
            void Flat(Ornaments.Spec s, double turn, double dx, double dy, params (double, double, double)[] colors) =>
                parts.AddRange(Ornaments.Make(s).Parts.Select(p => new Part(At(Spun(p.Mesh, turn), dx, dy), colors[p.Filament - 1])));
            (double, double, double) pine = (0.10, 0.36, 0.24), night = (0.08, 0.15, 0.32);
            (double, double, double) wood = (0.80, 0.62, 0.40);
            Flat(new("family", "Riley, Brenna, Grace, Samantha", "2026", Font: "Georgia", Size: 128), 4, -66, 6, (0.30, 0.18, 0.11), (0.93, 0.88, 0.76), pine, Orange);
            // Cut out of wood, the names in red.
            void Cut(CutOuts.Spec s, double turn, double dx, double dy) =>
                parts.AddRange(CutOuts.Make(s).Parts.Select(p => new Part(At(Spun(p.Mesh, turn), dx, dy), p.Filament switch { 1 => wood, 2 => Red, _ => White })));
            Cut(new("ball", "frost", "Brenna", Font: "Script MT Bold", Size: 88, Colors: 3), -5, 40, 50);
            Cut(new("drop", "scrolls", "Riley", Font: "Script MT Bold", Size: 74, Colors: 3), 6, 22, -58);
            // The bauble lies on its side, its cap to the back.
            const double lean = 1.05;
            var ball = Baubles.Make(new("ball", "snowflakes", "Grace", heavy, 60)).Parts;
            foreach (var p in Baubles.Hanging(ball))
                parts.Add(new(At(Map(p.Mesh, (x, y, z) => (x, y * Math.Cos(lean) + (z - 34) * Math.Sin(lean), -y * Math.Sin(lean) + (z - 34) * Math.Cos(lean))), 92, -46, 32), p.Filament switch { 1 => night, 2 => White, _ => Orange }, Smooth: false, Shine: 3));
            return Scene(parts, -6, 60);
        });
        Draw("qr", () =>
        {
            var sign = QrSigns.Make(new("https://github.com/jeffrudd51/ForgeControl", "SCAN ME", "Get ForgeControl", false, heavy, 90));
            return Scene([new(sign[0].Mesh, White), new(sign[1].Mesh, Ink)], -12, 58);
        });
        Draw("cutter", () =>
        {
            // The cutter, and the cookie it makes: the stamp prints mirrored, so the logo reads right on the cookie.
            var badge = MakeArt.Badge();
            var cutter = CookieCutters.Make(PictureShapes.Read(badge, 4, true), new(110)).Parts;
            const double mm = 108.0 / 700;
            // How far a spot is into the drawing (what isn't paper), or into its dark lines: above 0 is inside.
            double Look(double x, double y, Func<double, double, double, double> what)
            {
                double u = Math.Clamp(x / mm + 380, 0, 758), v = Math.Clamp(380 - y / mm, 0, 758);
                int c = (int)u, r = (int)v;
                double One(int i, int j) { var k = (j * badge.Width + i) * 4; return what(badge.Bgra[k + 2] / 255.0, badge.Bgra[k + 1] / 255.0, badge.Bgra[k] / 255.0); }
                double fx = u - c, fy = v - r;
                return (One(c, r) * (1 - fx) + One(c + 1, r) * fx) * (1 - fy) + (One(c, r + 1) * (1 - fx) + One(c + 1, r + 1) * fx) * fy;
            }
            var grid = Field.Grid.Around(-60, -60, 60, 60, 0.2, 2);
            var dough = Field.Of(grid, (x, y) => Look(x, y, (cr, cg, cb) => 0.92 - Math.Min(cr, Math.Min(cg, cb))));
            // The lines and the letters are pressed in; the rest stands up, golden from the oven.
            var left = dough.Again().Grow(-0.9).Keep(Field.Of(grid, (x, y) => Look(x, y, (cr, cg, cb) => Math.Max(cr, Math.Max(cg, cb)) - 0.3)).Again());
            var (under, over) = (new Mesh().Raise(dough.Again(), 0, 5), new Mesh().Raise(left, 5, 7));
            // The stamp lies on its face, its handle up.
            var shown = CookieCutters.ToShow(cutter);
            var (face, knob) = (shown[^2].Mesh, shown[^1].Mesh);
            var fv = face.Faces.SelectMany(f => f).ToList();
            double mx = (fv.Min(q => q.X) + fv.Max(q => q.X)) / 2, my = (fv.Min(q => q.Y) + fv.Max(q => q.Y)) / 2;
            return Scene([new(Put(cutter[0].Mesh, -56, 34), Orange), new(At(Spun(At(face, -mx, -my), 180), -52, -76), Navy), new(At(Spun(At(knob, -mx, -my), 180), -52, -76), Orange, Smooth: true), new(Put(under, 54, -26), (0.34, 0.17, 0.08), Shine: 0.2), new(At(Put(over, 54, -26), 0, 0, 5), (0.86, 0.58, 0.29), Shine: 0.2)], -8, 50);
        });
        Draw("clicker", () =>
        {
            // Put together: the case turned over, and the buttons where they sit on the switches.
            var spec = new Clickers.Spec("HOT", 3, heavy);
            var clicker = Clickers.Make(spec);
            const double high = Clickers.Plate + Clickers.Under;
            var scene = new List<Part> { new(Map(clicker[0].Mesh, (x, y, z) => (x, -y, high - z)), Ink) };
            foreach (var g in clicker.Where(p => p.Group.StartsWith("button")).GroupBy(p => p.Group))
            {
                var v = g.First().Mesh.Faces.SelectMany(t => t).ToList();
                double cx = (v.Min(p => p.X) + v.Max(p => p.X)) / 2, cy = (v.Min(p => p.Y) + v.Max(p => p.Y)) / 2, to = (g.Key[^1] - '2') * Clickers.Pitch;
                scene.AddRange(g.Select(p => new Part(Map(p.Mesh, (x, y, z) => (cx - x + to, y - cy, high + 13.5 - z)), p.Filament == 1 ? Orange : Ink)));
            }
            // The gray blocks below the buttons are the switches' own boxes, drawn plain.
            foreach (var to in new[] { -1, 0, 1 }) scene.Add(new(new Mesh().Box(to * Clickers.Pitch - 7, -7, high, to * Clickers.Pitch + 7, 7, high + 6.6), Grey));
            return Scene(scene, -24, 40);
        });
        Draw("ex-clicker", () =>
        {
            // Put together: the case turned over, and the buttons where they sit on the switches.
            var spec = new Clickers.Spec("RB", 2, heavy);
            var clicker = Clickers.Make(spec);
            const double high = Clickers.Plate + Clickers.Under;
            var scene = new List<Part> { new(Map(clicker[0].Mesh, (x, y, z) => (x, -y, high - z)), Ink) };
            foreach (var g in clicker.Where(p => p.Group.StartsWith("button")).GroupBy(p => p.Group))
            {
                var v = g.First().Mesh.Faces.SelectMany(t => t).ToList();
                double cx = (v.Min(p => p.X) + v.Max(p => p.X)) / 2, cy = (v.Min(p => p.Y) + v.Max(p => p.Y)) / 2, to = (g.Key[^1] - '1' - 0.5) * Clickers.Pitch;
                scene.AddRange(g.Select(p => new Part(Map(p.Mesh, (x, y, z) => (cx - x + to, y - cy, high + 13.5 - z)), p.Filament == 1 ? Orange : Ink)));
            }
            // The gray blocks below the buttons are the switches' own boxes, drawn plain.
            foreach (var to in new[] { -0.5, 0.5 }) scene.Add(new(new Mesh().Box(to * Clickers.Pitch - 7, -7, high, to * Clickers.Pitch + 7, 7, high + 6.6), Grey));
            return Scene(scene, -24, 40);
        });
        Draw("words", () => Scene(TextOnModel.Place(Cup(), "ForgeControl", heavy, 5.6, true, -TextMesh.Measure("ForgeControl", 5.6, heavy).Width / 2, 36, 2, true)
            .Select(p => new Part(p.Mesh, p.Filament == 1 ? Ink : Orange)).ToList(), -22, 24));

        // ---- organizing ----
        Draw("gridfinity", () =>
        {
            var parts = new List<Part> { new(Organizers.Baseplate(4, 2)[0].Mesh, Ink) };
            void Bin(Organizers.BinSpec s, int x, int y, (double, double, double) color) => parts.Add(new(At(Organizers.Bin(s)[0].Mesh, 0.25 + x * 42, 0.25 + y * 42, 0.2), color));
            Bin(new(2, 1, 6, 3, 1, true, true), 0, 1, Navy); Bin(new(1, 1, 8, Label: true), 2, 1, Orange); Bin(new(1, 1, 5), 3, 1, Gold);
            Bin(new(1, 1, 3), 0, 0, Red); Bin(new(2, 1, 2, 4, 1), 1, 0, Silver);
            return Scene(parts, -28, 36);
        });
        Draw("tool", () =>
        {
            // The wrench it was made from lies in it, drawn as steel.
            var tray = ToolTray.Make(ToolTray.Read(NewToolsTests.ToolPhoto(), "letter", 50), new()).Parts[0].Mesh;
            var v = tray.Faces.SelectMany(t => t).ToList();
            double cx = (v.Min(p => p.X) + v.Max(p => p.X)) / 2, cy = (v.Min(p => p.Y) + v.Max(p => p.Y)) / 2, top = v.Max(p => p.Z);
            var flat = Field.Of(Field.Grid.Around(-98, -20, 100, 20, 0.2, 2), (x, y) => Math.Min(
                Math.Max(Field.Bar(x, y, -80, 0, 80, 0, 7), Math.Max(Field.Disc(-80, 0, 16)(x, y), Field.Disc(80, 0, 18)(x, y))),
                Math.Min(-Math.Min(8 - Math.Abs(y), -x - 82), -Field.Disc(80, 0, 9)(x, y))));
            var wrench = new Mesh().Raise(flat, 0, 5).Raise(flat.Grow(-0.8), 5, 6);
            return Scene([new(tray, Orange), new(At(wrench, cx, cy, top - 5), Silver, Shine: 3)], -26, 48);
        });
        Draw("drawer", () =>
        {
            var tray = Organizers.Plan(380, 250);
            return Scene(new[] { 0, 1 }.Select(i => new Part(At(Organizers.Tray(tray, 45, Organizers.Rows(i == 0 ? "1, 4" : "1x2, 2, 3"), i == 0)[0].Mesh, i * (tray.TrayWide + 0.6), 0), i == 0 ? Orange : Ink)).ToList(), -20, 46);
        });
        Draw("box", () =>
        {
            // The lid prints top down: turned over here, and set down leaning half off the box.
            var box = Boxes.Box(new(66, 44, 34, "NOZZLES", "0.4 mm", heavy, "drop", "flames", Colors: 3));
            (double, double, double)[] colors = [Ink, White, Orange];
            return Scene([.. box.Select(p => new Part(p.Group == "lid" ? Map(p.Mesh, (x, y, z) => (x + 14, 60 - y, 47.0 - z)) : p.Mesh, colors[p.Filament - 1]))], -30, 34);
        });
        Draw("jar", () =>
        {
            var jar = Boxes.Jar(new(60, 78, "SCREWS", "M3", heavy, "honeycomb", Colors: 3));
            (double, double, double)[] colors = [Orange, White, Ink], lid = [Ink, White, Orange];
            // The lid the right way up, leaning on nothing: its top shows.
            return Scene([.. jar.Select(p => new Part(p.Group == "lid" ? Map(p.Mesh, (x, y, z) => (x, -y - 12, 16.1 - z)) : p.Mesh.Turned((x, y, z) => (x * 0.88 - y * 0.47, x * 0.47 + y * 0.88, z)), (p.Group == "lid" ? lid : colors)[p.Filament - 1]))], -14, 34);
        });
        Draw("spool", () => Scene([new(Mechanical.SpoolAdapter(53, 12, 8, true)[0].Mesh, Orange), new(At(Mechanical.SpoolClip(2.6)[0].Mesh, 42, -4), Silver)], -22, 44));

        // ---- games and music ----
        Draw("bricks", () =>
        {
            // FC in bricks, as they'd really be stacked, on a baseplate.
            var parts = new List<Part> { new(At(Bricks.Make(new("base", 14, 6)), 0, 0, 0), Ink) };
            void Lay(string kind, int left, int across, int deep, int row, double front, (double, double, double) color) =>
                parts.Add(new(At(Bricks.Make(new(kind, across, deep)), (left - 7 + across / 2.0) * 8, front, 1.6 + row * 9.6), color));
            (double, double, double)[] fire = [(0.62, 0.05, 0.10), (0.86, 0.13, 0.10), (1.00, 0.32, 0.08), (1.00, 0.53, 0.10), (1.00, 0.76, 0.24)];
            foreach (var (row, across) in new[] { (0, 2), (1, 2), (2, 4), (3, 2), (4, 5) }) Lay("brick", 1, across, 2, row, 8, fire[row]);
            foreach (var (row, across) in new[] { (0, 5), (1, 2), (2, 2), (3, 2), (4, 5) }) Lay("brick", 8, across, 2, row, 8, fire[row]);
            Lay("slope", 1, 2, 2, 0, -16, Silver); Lay("round", 5, 2, 2, 0, -16, Navy); Lay("plate", 9, 4, 2, 0, -16, Silver);
            return Scene(parts, -20, 26);
        });
        Draw("mouthpiece", () => Scene([
            new(Mouthpieces.Make(Mouthpieces.Saxes[2], "even"), Ink, Smooth: false, Shine: 4), new(At(Mouthpieces.Make(Mouthpieces.Horns[0]), 40, -6), Orange, Smooth: true, Shine: 4),
            new(At(Mouthpieces.Make(Mouthpieces.Horns[3]), -46, -2), Silver, Smooth: true, Shine: 4)], 24, 26));

        // ---- around the house ----
        // As they stand on the desk.
        static List<Part> Stand(string style, string words, (double, double, double) color, double turn, double x, double y, (double, double, double)? second = null, bool pop = false) =>
            PhoneStands.Make(new(PhoneStands.Phones[0].Phones[1], style, Words: words, Font: "Segoe UI Black", Pop: pop)).Standing.Select(p => new Part(At(Spun(p.Mesh, turn), x, y), p.Name == "words" ? second ?? color : color)).ToList();
        // A plain phone to stand in one; not something the app makes.
        static List<Part> Phone(string style, double turn, double x, double y, bool side = false)
        {
            var p = PhoneStands.Phones[0].Phones[1];
            double seat = PhoneStands.Make(new(p, style)).Seat;
            if (side) p = p with { Wide = p.High, High = p.Wide };
            double sin = Math.Sin(20 * Math.PI / 180), cos = Math.Cos(20 * Math.PI / 180);
            var flat = Field.Of(Field.Grid.Around(-p.Wide / 2, 0, p.Wide / 2, p.High, 0.2, 2), Field.Rect(0, p.High / 2, p.Wide, p.High, 11));
            Mesh Set(Mesh m) => At(Spun(m.Turned((u, t, o) => (u, t * sin - (o + 1.5) * cos, seat + 0.2 + t * cos + (o + 1.5) * sin)), turn), x, y);
            return [new(Set(new Mesh().Raise(flat, 0, p.Thick)), Coal, Shine: 3), new(Set(new Mesh().Raise(flat.Grow(-2.2), p.Thick, p.Thick + 0.15)), (0.03, 0.05, 0.10), Shine: 5)];
        }
        Draw("phone", () => Scene([.. Stand("honeycomb", "", Orange, -36, -92, 26), .. Stand("smooth", "", Steel, -36, 6, -34), .. Stand("gears", "", Ink, -62, 104, 30), .. Phone("gears", -62, 104, 30)], -8, 20));
        Draw("ex-phone", () => Scene([.. Stand("easel", "", Steel, -30, -58, 0), .. Stand("ribbed", "BRENNA", Orange, -30, 62, 0)], -10, 24));
        // Each on its own: empty, then with a phone in it.
        foreach (var (style, color, turn) in new[] { ("smooth", Steel, -34.0), ("ribbed", Orange, -34), ("honeycomb", Orange, -34), ("gears", Steel, -58), ("easel", Steel, -34) })
            Draw("ex-phone-" + style, () => Scene([.. Stand(style, "", color, turn, style == "easel" ? -96 : -62, 0), .. Stand(style, "", color, turn, style == "easel" ? 84 : 62, 0), .. Phone(style, turn, style == "easel" ? 84 : 62, 0, style == "easel")], -8, 20));
        Draw("ex-phone-pop", () => Scene([.. Stand("smooth", "", Steel, -34, -110, 0, pop: true), .. Stand("ribbed", "", Orange, -34, 0, 0, pop: true), .. Stand("honeycomb", "", Orange, -34, 110, 0, pop: true)], -8, 22));
        // As they stand, with a board through them. The board and the screen are props.
        static double[] Riser(string look, (double, double, double) color, bool screen, double turn, double tilt)
        {
            var legs = ShelfLegs.Make(new(High: 125, Look: look, Count: 1)).Parts[0].Mesh;
            var parts = new List<Part>();
            void Put3(Mesh m, (double, double, double) c, Func<double, double, double, (double, double, double)?>? paint = null, double shine = 1) => parts.Add(new(Spun(m, 0), c, Paint: paint, Shine: shine));
            foreach (var x in new[] { -195.0, 165 }) Put3(legs.Turned((a, b, d) => (d + x, a, b)), color);
            Put3(new Mesh().Box(-235, -92, 106.2, 235, 92, 125), (0.72, 0.52, 0.32), (x, y, z) => { var k = 0.95 + 0.05 * Math.Sin(y * 0.16 + 1.6 * Math.Sin(x * 0.011) + 0.7 * Math.Sin(x * 0.027 + y * 0.05)); return (0.76 * k, 0.55 * k, 0.34 * k); });
            if (screen)
            {
                Put3(new Mesh().Box(-60, -30, 125, 60, 60, 130), Ink); Put3(new Mesh().Box(-16, 12, 130, 16, 22, 200), Ink);
                Put3(new Mesh().Box(-190, 0, 165, 190, 12, 385), Ink, (x, y, z) => y < 0.05 && Math.Abs(x) < 184 && z is > 171 and < 379 ? (0.05 + (z - 165) * 0.0003, 0.09 + (z - 165) * 0.0005, 0.2 + (z - 165) * 0.001) : null, 3);
            }
            return Scene(parts, turn, tilt);
        }
        Draw("colorcard", () =>
        {
            // Each patch in the color its layers work out to, seen on white.
            var card = ColorCardTests.CardFrom(false);
            (double, double, double)? Face(double x, double y, double z)
            {
                if (Math.Abs(x) > ColorCard.Wide / 2 - 0.05 || Math.Abs(z) > ColorCard.High / 2 - 0.05) return null;
                var v = card(x + ColorCard.Wide / 2, ColorCard.High / 2 - z);
                return (v[0] * 0.96, v[1] * 0.96, v[2] * 0.94);
            }
            return Scene(ColorCard.Make().Select(p => new Part(p.Mesh.Turned((x, y, z) => (x, -z, y)), White, Paint: Face)).ToList(), -20, 14);
        });
        Draw("riser", () => Riser("braces", Ink, true, -28, 14));
        Draw("ex-riser-board", () =>
        {
            // Two pieces, coming apart, and the three legs they need.
            var legs = ShelfLegs.Make(new(High: 125, Look: "honeycomb", Count: 1)).Parts[0].Mesh;
            List<Part> parts = [];
            for (var i = 0; i < 2; i++)
                foreach (var p in ShelfLegs.MakeBoard(new(480, Index: i, Inlay: true)))
                    parts.Add(new(p.Mesh.Turned((x, y, z) => (x - 270 + i * 300, y, z + 105.9)), p.Name == "grain" ? (0.36, 0.20, 0.09) : (0.74, 0.50, 0.29), Shine: 0.4));
            foreach (var x in new[] { -255.0, -72, 230 }) parts.Add(new(legs.Turned((a, b, d) => (d + x, a, b)), Ink));
            return Scene(parts, -24, 30);
        });
        Draw("ex-riser", () => Riser("scroll", Orange, false, -46, 16));
        Draw("vase", () => Scene([
            new(Vases.Make(new("knit", "belly", 92, 150))[0].Mesh, Orange, Smooth: true, Paint: Fire(150), Shine: 3),
            new(At(Vases.Make(new("leaves", "tulip", 76, 100))[0].Mesh, 94, -20), Steel, Smooth: true, Shine: 3),
            new(At(Vases.Make(new("studs", "flare", 78, 112))[0].Mesh, -90, -6), Ink, Shine: 4)], -10, 20));
        Draw("hook", () =>
        {
            // As they hang: the print's height is the width along the wall.
            static Mesh Hung(Mesh m, double at) => Map(m, (x, y, z) => (at + z, -x, y));
            var hooks = new List<Part> { new(Hung(WallHooks.Make(new("hook", 50, 20))[0].Mesh, 0), Orange), new(Hung(WallHooks.Make(new("coat", 60, 20))[0].Mesh, 50), Ink), new(Hung(WallHooks.Make(new("scroll", 100, 22))[0].Mesh, 100), Silver) };
            var v = hooks.SelectMany(p => p.Mesh.Faces).SelectMany(t => t).ToList();
            double z0 = v.Min(p => p.Z) - 14, z1 = v.Max(p => p.Z) + 14, back = v.Max(p => p.Y);
            hooks.Add(new(new Mesh().Box(-22, back, z0, 150, back + 10, z1), Rock, Paint: (x, _, z) => Wood(x, z)));
            return Scene(hooks, 32, 16);
        });
        Draw("handle", () =>
        {
            // As they sit on a drawer: grip up, and a staple pull (made on its side) stood up.
            static Mesh Knob(string style) => Mechanical.DrawerHandle(new(0, 30, 30, 4, style))[0].Mesh;
            var parts = new List<Part> { new(Map(Mechanical.DrawerHandle(new(96, 30, 16, 4, "staple"))[0].Mesh, (x, y, z) => (x, z, y)), Ink, Shine: 3), new(Knob("star"), Gold), new(Knob("heart"), Orange), new(Knob("ridged"), Silver) };
            (double X, double Y)[] to = [(75, 72), (22, 22), (75, 22), (128, 22)];
            for (var i = 0; i < parts.Count; i++) parts[i] = parts[i] with { Mesh = Put(parts[i].Mesh, to[i].X, to[i].Y) };
            parts.Add(new(new Mesh().Box(-8, -8, -10, 158, 98, 0), Rock, Paint: (x, y, _) => Wood(x, y)));
            return Scene(parts, -24, 40);
        });
        HandleSheet();

        // ---- parts ----
        Draw("bolts", () =>
        {
            // Every one with its nut, washer or neighbor: a hex bolt, then a socket head and a thumb screw turned head up.
            var m12 = Mechanical.Size("M12");
            static Mesh Lying(Mesh m, double r, double dx, double dy) => Map(m, (x, y, z) => (z + dx, y + dy, r - x));
            return Scene([
                new(At(Mechanical.Bolt(m12, 40, 0.2), 0, 14), Silver), new(At(Mechanical.Bolt(m12, 34, 0.2, "thumb"), 40, 16), Orange),
            new(Lying(Mechanical.Bolt(m12, 40, 0.2, "socket"), Mechanical.HeadOf(m12, "socket").Wide / 2, 0, -22), Navy),
            new(At(Mechanical.Nut(m12, 0.2, "wing"), 84, 4), Gold), new(At(Mechanical.Nut(m12, 0.2, "flange"), 78, -26), Silver)], -16, 32);
        });
        Draw("gear", () =>
        {
            // Three in a train. Each pair is made side by side; here they are slid together, a tooth in every gap.
            var spec = new Mechanical.GearSpec(2, 30, 12, 8, "herringbone", 15);
            var (one, two) = (Mechanical.Gears(spec), Mechanical.Gears(spec with { Mate = 20 }));
            Mesh Meshed(Mesh m, int teeth, double angle) => Spun(At(Spun(Put(m, 0, 0), teeth % 2 == 0 ? 180.0 / teeth : 0), 30 + teeth + 0.1, 0), angle);
            return Scene([new(one[0].Mesh, Orange, Shine: 2), new(Meshed(one[1].Mesh, 15, -48), Gold, Shine: 2), new(Meshed(two[1].Mesh, 20, 24), Silver, Shine: 2)], -16, 46);
        });
        Draw("bearing", () => Scene([new(Bearings.Make(Bearings.Named("6205"), 0.2)[0].Mesh, Orange, Shine: 3), new(At(Bearings.Make(Bearings.Named("608 (skateboard)"), 0.2)[0].Mesh, 38, -24), Silver, Shine: 3)], -14, 42));

        // ---- one more from every tool, to look at (not used by the app): "ex-" and the tile's name ----
        static List<Part> In(IEnumerable<GeneratedPart> made, double turn, double x, double y, params (double, double, double)[] colors)
        {
            var list = made.ToList();
            var v = list.SelectMany(p => p.Mesh.Faces).SelectMany(f => f).ToList();
            double mx = (v.Min(q => q.X) + v.Max(q => q.X)) / 2, my = (v.Min(q => q.Y) + v.Max(q => q.Y)) / 2, low = v.Min(q => q.Z);
            return list.Select(p => new Part(At(Spun(At(p.Mesh, -mx, -my, -low), turn), x, y), colors[Math.Min(p.Filament, colors.Length) - 1])).ToList();
        }
        Draw("ex-nameplate", () => Scene(In(Signs.Standing(Keyrings.Make(new("GRACE", "Front desk", Font: heavy, Cap: 18, Shape: "motel", Loop: "none", Background: "honeycomb", Colors: 3, Thick: 5, Foot: true)).Parts), 0, 0, 0, Navy, White, Orange), -18, 24));
        Draw("ex-namesign", () => Scene(In(Signs.Make(new(null, 0, "Riley", "", "Script MT Bold", 40, "follow", 6, Thick: 5, Raise: 5, Middle: true, MiddleHigh: 2.5, Colors: 3)).Parts, 0, 0, 0, Navy, White, Orange), -14, 50));
        Draw("ex-logo", () => Scene(InColor(Signs.Make(new(PictureShapes.Read(MakeArt.Badge(), 4, true), 90, Shape: "round", Margin: 8, Border: true, Thick: 4, Raise: 1.2, Colors: 3))), -14, 50));
        Draw("ex-keyring", () => Scene([.. In(Keyrings.Make(new("RILEY", "", "If found call", "555-0100", Font: heavy, Shape: "dogtag", Background: "carbon", Colors: 3)).Parts, 0, 0, 24, Ink, White, Orange),
            .. In(Keyrings.Make(new("GRACE", "", Font: heavy, Shape: "hexagon", Background: "flames", Colors: 3)).Parts, 0, 0, -24, Navy, White, Orange)], -12, 52));
        Draw("ex-ornament", () => Scene([.. In(CutOuts.Make(new("ball", "holly", "Riley", "2026", Font: "Script MT Bold", Size: 90, Colors: 3)).Parts, 0, -52, 0, (0.80, 0.62, 0.40), Red, White),
            .. In(CutOuts.Make(new("bell", "scrolls", "Brenna", Font: "Script MT Bold", Size: 90, Colors: 3)).Parts, 0, 52, 0, Navy, White, Gold)], 0, 64));
        Draw("ex-qr", () => Scene(In(Signs.Standing(QrSigns.Make(new("https://github.com/jeffrudd51/ForgeControl", "SCAN ME", "Get ForgeControl", false, heavy, 90, true))), 0, 0, 0, White, Ink), -18, 26));
        Draw("ex-cutter", () =>
        {
            var truck = CookieCutters.ToShow(CookieCutters.Make(OrnamentArt.Cookie("truck"), new(100)).Parts);
            return Scene([.. In(truck.Where(p => p.Group == "cutter"), 0, -62, 40, Orange), .. In(truck.Where(p => p.Group == "stamp"), 0, 62, 40, Navy), .. In(truck.Where(p => p.Group == "back"), 180, 0, -52, Navy)], -10, 50);
        });
        Draw("ex-words", () => Scene(In(TextOnModel.Place(new Mesh().Raise(Field.Of(Field.Grid.Around(-50, 0, 50, 60, 0.2, 2), Field.Rect(0, 30, 96, 56, 10)), 0, 24), "RILEY", heavy, 20, false, -TextMesh.Measure("RILEY", 20, heavy).Width / 2, 20, 2, true), 0, 0, 0, Ink, Orange), -18, 40));
        Draw("ex-bricks", () => Scene([new(Put(Bricks.Make(new("brick", 4, 2)), -30, 16), Red), new(Put(Bricks.Make(new("slope", 2, 2)), 4, 16), Orange), new(Put(Bricks.Make(new("round", 2, 2)), 32, 16), Gold),
            new(Put(Bricks.Make(new("plate", 4, 2)), -30, -14), Navy), new(Put(Bricks.Make(new("brick", 1, 2)), 0, -14), Silver), new(Put(Bricks.Make(new("plate", 2, 2)), 26, -14), Ink)], -18, 34));
        Draw("ex-mouthpiece", () => Scene([new(At(Mouthpieces.Make(Mouthpieces.Saxes[0], "bright"), -58, 0), Orange, Shine: 4), new(At(Mouthpieces.Make(Mouthpieces.Saxes[1], "even"), -22, 0), Ink, Shine: 4),
            new(At(Mouthpieces.Make(Mouthpieces.Horns[2]), 18, 0), Gold, Smooth: true, Shine: 4), new(At(Mouthpieces.Make(Mouthpieces.Horns[5]), 62, 0), Silver, Smooth: true, Shine: 4)], 18, 22));
        Draw("ex-gridfinity", () => Scene([.. In(Organizers.Bin(new(3, 2, 6, 3, 2, true, true)), 0, 0, 0, Orange)], -26, 38));
        Draw("ex-tool", () => Scene(In(ToolTray.Make(ToolTray.Read(NewToolsTests.ToolPhoto(), "letter", 50), new()).Parts, 0, 0, 0, Navy), -26, 44));
        Draw("ex-drawer", () => Scene(In(Organizers.Tray(Organizers.Plan(200, 150), 40, Organizers.Rows("1x2, 4, 2"), false), 0, 0, 0, Orange), -22, 46));
        Draw("ex-box", () =>
        {
            (double, double, double)[] colors = [Navy, White, Orange];
            return Scene([.. Boxes.Box(new(80, 50, 30, "SCREWS", "M3", heavy, "drop", "honeycomb", Colors: 3)).Select(p => new Part(p.Group == "lid" ? Map(p.Mesh, (x, y, z) => (x + 14, 66 - y, 43.0 - z)) : p.Mesh, colors[p.Filament - 1]))], -30, 34);
        });
        Draw("ex-jar", () =>
        {
            var jar = Boxes.ToShow(Boxes.Jar(new(64, 80, "NUTS", "M5", heavy, "flames", Colors: 3)));
            return Scene([.. In(jar.Where(p => p.Group == "jar"), -30, -44, 0, Ink, White, Orange), .. In(jar.Where(p => p.Group == "lid"), 0, 44, -10, Ink, White, Orange)], -10, 32);
        });
        Draw("ex-spool", () => Scene([.. In(Mechanical.SpoolClip(2.6), 0, 0, 0, Orange)], -22, 44));
        Draw("ex-vase", () => Scene([new(At(Vases.Make(new("crystal", "belly", 88, 130))[0].Mesh, -56, 0), Navy, Shine: 3), new(At(Vases.Make(new("flames", "tulip", 92, 140))[0].Mesh, 56, 0), Ink, Smooth: true, Paint: Fire(140), Shine: 3)], -10, 20));
        Draw("ex-hook", () => Scene([.. In(WallHooks.Make(new("web", 130, 24)), 0, 0, 0, Orange)], -20, 48));
        Draw("ex-handle", () => Scene([new(Put(Mechanical.DrawerHandle(new(0, 30, 34, 4, "paw"))[0].Mesh, -52, 0), Orange), new(Put(Mechanical.DrawerHandle(new(0, 32, 32, 4, "ball"))[0].Mesh, 0, 0), Silver, Smooth: true), new(Put(Mechanical.DrawerHandle(new(0, 26, 36, 4, "brick"))[0].Mesh, 52, 0), Red)], -18, 36));
        Draw("ex-bolts", () => Scene(In(Mechanical.Fasteners("set", "M10", 30, 0.2), 0, 0, 0, Orange), -18, 34));
        Draw("ex-gear", () => Scene(In(Mechanical.Gears(new(2.5, 28, 14, 8, "helical")), 0, 0, 0, Silver), -18, 40));
        Draw("ex-bearing", () => Scene(In(Bearings.Make(Bearings.Sizes[^1], 0.2), 0, 0, 0, Navy), -18, 40));

        // ---- maps ----
        // San Francisco's north-east corner, or the place FORGECONTROL_MAKE_MAP names: "latitude,longitude,metres".
        if (Want("map") || Want("ex-map"))
        {
            var name = only?.Contains("ex-map") == true ? "ex-map" : "map";
            var at = (Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_MAP") ?? "37.7995,-122.4070,2600").Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var map = await MapModel.FetchAsync(new("", at[0], at[1], at[2], at[2]), null, CancellationToken.None);
            var made = MapModel.Make(map, new(200, MapModel.Shape.Hexagon, 2, 1.5, Border: 5, Piece: 300));
            Save(folder, $"make-{name}.jpg", Scene(made.Parts.Select(p => new Part(p.Mesh, p.Role switch
                { MapModel.Role.Buildings => Steel, MapModel.Role.Streets => Orange, MapModel.Role.Water => Navy, MapModel.Role.Green or MapModel.Role.Frame => Ink, _ => Coal })).ToList(), -24, 42));
        }

        // ---- photos: each from a picture drawn for it (MakeArt), stood up to look at ----
        static Mesh Stood(Mesh m) => Map(m, (x, y, z) => (x, -z, y));
        static FilamentPainting.Filament Fil(byte r, byte g, byte b, double see) => new(System.Windows.Media.Color.FromRgb(r, g, b), see);
        FilamentPainting.Filament[] cmy = [Fil(0, 168, 224, 1.2), Fil(224, 30, 140, 1.2), Fil(248, 224, 16, 1.2)];

        Draw("painting", () =>
        {
            var (dark, red, ember, gold) = (Fil(20, 25, 38, 1), Fil(176, 34, 44, 1.4), Fil(255, 106, 43, 1.6), Fil(255, 208, 100, 2.4));
            var paint = FilamentPainting.Paint(MakeArt.File(art, "anvil-sun.png", MakeArt.AnvilSun), new FilamentPainting.Spec(100, 0.6, 0.2, [dark, red, ember, gold]));
            (double, double, double)[] look = [(0.08, 0.10, 0.15), (0.69, 0.13, 0.17), Orange, (1.0, 0.82, 0.39)];
            return Scene(paint.Parts.Select(p => new Part(Stood(p.Mesh), look[p.Filament - 1])).ToList(), -16, 14);
        });
        Draw("ex-painting", () =>
        {
            var (dark, red, ember, gold) = (Fil(20, 25, 38, 1), Fil(176, 34, 44, 1.4), Fil(255, 106, 43, 1.6), Fil(255, 208, 100, 2.4));
            var paint = FilamentPainting.Paint(MakeArt.File(art, "moon.png", MakeArt.Moon), new FilamentPainting.Spec(100, 0.6, 0.2, [dark, red, ember, gold]));
            (double, double, double)[] look = [(0.08, 0.10, 0.15), (0.69, 0.13, 0.17), Orange, (1.0, 0.82, 0.39)];
            return Scene(paint.Parts.Select(p => new Part(Stood(p.Mesh), look[p.Filament - 1])).ToList(), -16, 14);
        });
        foreach (var (backlit, ex) in new[] { (false, false), (true, false), (false, true), (true, true) })
            Draw((ex ? "ex-" : "") + (backlit ? "colorlitho" : "colorphoto"), () =>
            {
                // The face is painted with the colors its layers work out to (ColorPhoto.Looks, from the real model's layers).
                var photo = ex ? backlit ? MakeArt.File(art, "balloons.png", MakeArt.Balloons) : MakeArt.File(art, "volcano.png", MakeArt.Volcano) : backlit ? MakeArt.File(art, "smithy.png", MakeArt.Smithy) : MakeArt.File(art, "balloons.png", MakeArt.Balloons);
                var spec = new ColorPhoto.Spec(100, 0, 0.08, backlit ? 0.8 : 0.48, cmy, Fil(245, 245, 240, backlit ? 0.8 : 1), backlit, backlit ? 0.6 : 0.8, backlit ? 2.4 : 0.8, false);
                var (parts, plan) = ColorPhoto.Build(photo, spec);
                var look = ColorPhoto.Looks(plan, spec);
                var top = parts.Where(p => p.Group == "picture").SelectMany(p => p.Mesh.Faces).SelectMany(v => v).Max(v => v.Z);
                (double, double, double)? Face(double x, double y, double z)
                {
                    if (-y < top - (backlit ? 3 : 0.05) || Math.Abs(z) > plan.Height / 2 || Math.Abs(x) > plan.Width / 2) return backlit ? (0.10, 0.09, 0.10) : null;
                    var i = (Math.Clamp((int)((plan.Height / 2 - z) / plan.Height * look.Height), 0, look.Height - 1) * look.Width
                        + Math.Clamp((int)((x + plan.Width / 2) / plan.Width * look.Width), 0, look.Width - 1)) * 4;
                    return (look.Rgba[i] / 255.0, look.Rgba[i + 1] / 255.0, look.Rgba[i + 2] / 255.0);
                }
                return Scene(parts.Where(p => p.Group == "picture").Select(p => new Part(Stood(p.Mesh), White, Paint: Face, Emit: backlit)).ToList(), -16, backlit ? 10 : 14);
            });
        Draw("puzzle", () =>
        {
            var inks = new ColorPhoto.Spec(100, 0, 0.08, 0.48, cmy, Fil(245, 245, 240, 1), false, 0.8, 0.8, false);
            var photo = MakeArt.File(art, "volcano.png", MakeArt.Volcano);
            var (pieces, cut) = PhotoPuzzle.Build(new(photo, 0, 100, 12, PhotoPuzzle.Kind.Color, 4, inks, Tray: false));
            var look = ColorPhoto.Looks(ColorPhoto.Work(photo, inks with { WhiteMin = 2.56, WhiteMax = 2.56 }), inks);
            var top = pieces.SelectMany(p => p.Mesh.Faces).SelectMany(v => v).Max(v => v.Z);
            // The corner piece at the front lies beside the rest, not pushed in yet.
            Func<double, double, double, (double, double, double)?> Face(double dx, double dy) => (x, y, z) =>
            {
                if (z < top - 0.05) return null;
                var i = (Math.Clamp((int)((cut.Deep - y + dy) / cut.Deep * look.Height), 0, look.Height - 1) * look.Width + Math.Clamp((int)((x - dx) / cut.Wide * look.Width), 0, look.Width - 1)) * 4;
                return (look.Rgba[i] / 255.0, look.Rgba[i + 1] / 255.0, look.Rgba[i + 2] / 255.0);
            };
            // The white pieces are all the plastic there is; the inks only color what is inside them.
            var solids = Solids(pieces.First(p => !p.Paints).Mesh);
            var loose = solids.MaxBy(m => { var v = m.Faces.SelectMany(q => q).ToList(); return v.Average(p => p.X) - v.Average(p => p.Y); });
            return Scene(solids.Select(m => m == loose ? new Part(At(m, 13, -9), White, Paint: Face(13, -9)) : new Part(m, White, Paint: Face(0, 0))).ToList(), -10, 56);
        });
        Draw("ex-puzzle", () =>
        {
            var inks = new ColorPhoto.Spec(100, 0, 0.08, 0.48, cmy, Fil(245, 245, 240, 1), false, 0.8, 0.8, false);
            var photo = MakeArt.File(art, "balloons.png", MakeArt.Balloons);
            var (pieces, cut) = PhotoPuzzle.Build(new(photo, 0, 100, 12, PhotoPuzzle.Kind.Color, 4, inks, Tray: false));
            var look = ColorPhoto.Looks(ColorPhoto.Work(photo, inks with { WhiteMin = 2.56, WhiteMax = 2.56 }), inks);
            var top = pieces.SelectMany(p => p.Mesh.Faces).SelectMany(v => v).Max(v => v.Z);
            // The corner piece at the front lies beside the rest, not pushed in yet.
            Func<double, double, double, (double, double, double)?> Face(double dx, double dy) => (x, y, z) =>
            {
                if (z < top - 0.05) return null;
                var i = (Math.Clamp((int)((cut.Deep - y + dy) / cut.Deep * look.Height), 0, look.Height - 1) * look.Width + Math.Clamp((int)((x - dx) / cut.Wide * look.Width), 0, look.Width - 1)) * 4;
                return (look.Rgba[i] / 255.0, look.Rgba[i + 1] / 255.0, look.Rgba[i + 2] / 255.0);
            };
            // The white pieces are all the plastic there is; the inks only color what is inside them.
            var solids = Solids(pieces.First(p => !p.Paints).Mesh);
            var loose = solids.MaxBy(m => { var v = m.Faces.SelectMany(q => q).ToList(); return v.Average(p => p.X) - v.Average(p => p.Y); });
            return Scene(solids.Select(m => m == loose ? new Part(At(m, 13, -9), White, Paint: Face(13, -9)) : new Part(m, White, Paint: Face(0, 0))).ToList(), -10, 56);
        });
        // Light from behind: what comes through falls off with the thickness, as it does in the print.
        Draw("light", () => Scene([new(Lithophane.Make(MakeArt.File(art, "moon.png", MakeArt.Moon), 120, 0.8, 3, true)[0].Mesh, White, Glow: t => 1.5 * Math.Exp(-1.35 * (t - 0.8)))], -16, 8, thick: 3));
        Draw("ex-light", () => Scene([new(Lithophane.Make(MakeArt.File(art, "smithy.png", MakeArt.Smithy), 120, 0.8, 3, true)[0].Mesh, White, Glow: t => 1.5 * Math.Exp(-1.35 * (t - 0.8)))], -16, 8, thick: 3));
        Draw("photowall", () =>
        {
            // Six tiles from the front, one not pushed in yet.
            var img = NewToolsTests.Draw(720, 480, dc => { dc.PushTransform(new ScaleTransform(0.5625, 0.5625)); dc.PushTransform(new TranslateTransform(0, -60)); MakeArt.AnvilSun(dc); });
            (byte R, byte G, byte B)[] inks = [(255, 208, 100), (20, 25, 38), (255, 106, 43), (190, 36, 46)];
            var wall = new PhotoWall.Spec(60, 3, 2, 2.6, inks.Select(c => System.Windows.Media.Color.FromRgb(c.R, c.G, c.B)).ToArray());
            return Scene(PhotoWall.Tiles(PhotoWall.Work(new(img.Bgra, img.Width, img.Height), wall), wall).Select(p =>
            {
                int row = p.Name[5] - '1', col = p.Name[7] - '1';
                double sx = (2 - col) * 72, sy = (1 - row) * 72, off = row == 1 && col == 2 ? 16 : 0;
                var c = inks[p.Filament - 1];
                return new Part(Map(p.Mesh, (x, y, z) => (sx - x + col * 60 + off, y - sy - row * 60 - off, 2.4 - z + p.Filament * 0.01)), (c.R / 255.0, c.G / 255.0, c.B / 255.0));
            }).ToList(), -10, 58);
        });
        Draw("ex-photowall", () =>
        {
            // Six tiles from the front, one not pushed in yet.
            var img = NewToolsTests.Draw(720, 480, dc => { dc.PushTransform(new ScaleTransform(0.5625, 0.5625)); dc.PushTransform(new TranslateTransform(0, -60)); MakeArt.Volcano(dc); });
            (byte R, byte G, byte B)[] inks = [(255, 208, 100), (20, 25, 38), (255, 106, 43), (190, 36, 46)];
            var wall = new PhotoWall.Spec(60, 3, 2, 2.6, inks.Select(c => System.Windows.Media.Color.FromRgb(c.R, c.G, c.B)).ToArray());
            return Scene(PhotoWall.Tiles(PhotoWall.Work(new(img.Bgra, img.Width, img.Height), wall), wall).Select(p =>
            {
                int row = p.Name[5] - '1', col = p.Name[7] - '1';
                double sx = (2 - col) * 72, sy = (1 - row) * 72, off = row == 1 && col == 2 ? 16 : 0;
                var c = inks[p.Filament - 1];
                return new Part(Map(p.Mesh, (x, y, z) => (sx - x + col * 60 + off, y - sy - row * 60 - off, 2.4 - z + p.Filament * 0.01)), (c.R / 255.0, c.G / 255.0, c.B / 255.0));
            }).ToList(), -10, 58);
        });

        // Photo to model (switched off): FORGECONTROL_MAKE_PHOTO is a picture, FORGECONTROL_MAKE_STL the model made from it.
        if (Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_PHOTO") is { Length: > 0 } from && Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_STL") is { Length: > 0 } stl)
            Save(folder, "make-photo.jpg", Scene([new(Mesh.ReadStl(stl), Orange, Smooth: true)], -14, 10, shift: 0.22, zoom: 0.92), from);
    }

    /// <summary>Every handle on one sheet, to look at (not used by the app): FORGECONTROL_HANDLE_SHEET names the file.</summary>
    static void HandleSheet()
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_HANDLE_SHEET") is not { Length: > 0 } sheet) return;
        // Every style, stood up as it sits on a drawer: the pulls in three columns, the knobs in a row in front.
        // A side-printed pull or the cup has Y out from the drawer; a bar is made grip down; a knob post down.
        var parts = new List<Part>();
        var colours = new[] { Silver, Grey, Blue, Orange, Red, Gold, White };
        var i = 0;
        foreach (var (style, _) in Mechanical.HandleStyles.Where(h => !Mechanical.IsKnob(h.Tag)))
        {
            double ox = i % 3 * 140, oy = i / 3 * 56;
            var side = Mechanical.PrintsOnSide(style) || style == "cup";
            var wide = style is "label" ? 22 : style is "cup" ? 14 : side ? 14 : 16;
            var mesh = Mechanical.DrawerHandle(new(96, 30, wide, 4, style))[0].Mesh;
            parts.Add(new(side ? Map(mesh, (x, y, z) => (x + ox, z + oy, y)) : Map(mesh, (x, y, z) => (x + ox, y + oy, 30 - z)), colours[i % colours.Length]));
            i++;
        }
        var k = 0;
        foreach (var (style, _) in Mechanical.HandleStyles.Where(h => Mechanical.IsKnob(h.Tag)))
        {
            var mesh = Mechanical.DrawerHandle(new(0, 26, style == "tknob" ? 50 : 34, 4, style))[0].Mesh;
            parts.Add(new(At(mesh, 20 + k % 6 * 66, -60 - k / 6 * 60), colours[(k + 3) % colours.Length]));
            k++;
        }
        Save(Path.GetDirectoryName(sheet)!, Path.GetFileName(sheet), Scene(parts, yaw: -24, pitch: 46));
    }

    /// <summary>Every group has its pictures on the page. FORGECONTROL_UI_SHOTS also saves the page, dark and light.</summary>
    [Fact]
    public void The_page_shows_a_picture_for_every_make() => PrinterCardUiTests.UiHost.Run(() =>
    {
        foreach (var make in ForgeControl.Views.MakeWindow.Groups.SelectMany(g => g.Makes))
        {
            var picture = new BitmapImage(new Uri($"pack://application:,,,/ForgeControl;component/Assets/{make.Picture}"));
            Assert.Equal((W, H), (picture.PixelWidth, picture.PixelHeight));
        }
        if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var before = ForgeControl.Services.Look.IsDark ? "dark" : "light";
        foreach (var look in new[] { "dark", "light" })
        {
            ForgeControl.Services.Look.Apply(look);
            var host = new System.Windows.Controls.Border { Width = 1340, Padding = new Thickness(24) };
            host.Resources.MergedDictionaries.Add(new ResourceDictionary { Source = new Uri("/ForgeControl;component/Views/Tiles.xaml", UriKind.Relative) });
            host.SetResourceReference(System.Windows.Controls.Border.BackgroundProperty, "ApplicationBackgroundBrush");
            host.SetResourceReference(System.Windows.Documents.TextElement.ForegroundProperty, "TextFillColorPrimaryBrush");
            var page = new System.Windows.Controls.StackPanel();
            host.Child = page;
            ForgeControl.Views.MakeGallery.Fill(page, () => null);
            for (var i = 0; i < 2; i++) { host.Measure(new Size(1340, double.PositiveInfinity)); host.Arrange(new Rect(host.DesiredSize)); host.UpdateLayout(); }
            var bmp = new RenderTargetBitmap(1340, (int)host.ActualHeight, 96, 96, PixelFormats.Pbgra32);
            bmp.Render(host);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var s = File.Create(Path.Combine(dir, $"make-page-{look}.png"));
            enc.Save(s);
        }
        ForgeControl.Services.Look.Apply(before);
    });

    /// <summary>The picture the two photo cards start from: our own anvil on a stump with a hammer on it, in colour on
    /// a plain background. FORGECONTROL_MAKE_ANVIL is the picture to write, FORGECONTROL_MAKE_YAW the angle (several
    /// with commas: then each picture is named after its angle).</summary>
    [Fact]
    public void Draw_the_anvil_photo()
    {
        var photo = Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_ANVIL");
        if (string.IsNullOrEmpty(photo)) return;
        var yaws = (Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_YAW") ?? "-25").Split(',');
        foreach (var yaw in yaws)
            Save(Path.GetDirectoryName(photo)!, yaws.Length == 1 ? Path.GetFileName(photo) : $"y{yaw}.jpg",
                 Scene(Anvil(), double.Parse(yaw, System.Globalization.CultureInfo.InvariantCulture), 14, zoom: 0.98, plain: true));
    }

    static List<Part> Anvil()
    {
        (double, double, double) bark = (0.50, 0.32, 0.19), cut = (0.85, 0.66, 0.42), steel = (0.42, 0.46, 0.53), face = (0.66, 0.70, 0.76), ash = (0.80, 0.56, 0.31);
        // A flat ring at a height: 2 is an ellipse, more is squarer.
        static P3[] Ring(double cx, double hx, double hy, double z, double square) => Around(a =>
            new P3(cx + hx * Pow(Math.Cos(a), 2 / square), hy * Pow(Math.Sin(a), 2 / square), z));
        // A ring standing across X, for the horn.
        static P3[] Hoop(double x, double r, double top) => Around(a => new P3(x, r * Math.Cos(a), top - r + r * Math.Sin(a)));
        static double Pow(double v, double p) => Math.Sign(v) * Math.Pow(Math.Abs(v), p);

        var stump = Loft([Ring(0, 35, 31, 0, 2), Ring(0, 32, 28, 5, 2), Ring(0, 30, 26.5, 26, 2), Ring(0, 29, 25.5, 28, 2)]);
        var top = Loft([Ring(0, 27, 23.5, 27, 2), Ring(0, 27, 23.5, 28.6, 2)]);
        var body = Loft([
            Ring(0, 23, 15, 28, 6), Ring(0, 23, 15, 34, 6), Ring(0, 21, 13.5, 36, 6), Ring(0, 15, 10, 41, 5), Ring(0, 12.5, 8.5, 46, 5),
            Ring(0, 14, 9, 50, 5), Ring(0, 20, 11.5, 55, 6), Ring(0, 22, 12.5, 58, 8), Ring(0, 22, 12.5, 69, 8)]);
        var heel = Loft([Ring(-20, 8, 9, 58, 8), Ring(-23, 13, 11.5, 62, 8), Ring(-23, 13, 11.5, 69, 8)]);
        var plate = Loft([Ring(-7, 29.5, 13, 69, 9), Ring(-7, 29.5, 13, 71.5, 9), Ring(-7, 28.8, 12.3, 72.2, 9)]);
        var horn = Loft(Enumerable.Range(0, 25).Select(i => i / 24.0)
            .Select(t => Hoop(18 + 35 * t, Math.Max(0.8, 11 * Math.Sqrt(1 - t * t * 0.985)), 69 + 1.5 * t * t)).ToList());

        // The hammer stands on its face, the handle up to the left.
        const double tilt = 38 * Math.PI / 180;
        P3 grip = new(-Math.Cos(tilt), 0, Math.Sin(tilt)), down = new(-Math.Sin(tilt), 0, -Math.Cos(tilt)), side = new(0, 1, 0), at = new(7, 0, 87);
        P3[] Bar(P3 along, P3 across, double s, double a1, double a2, double square) => Around(a =>
            at + along * s + across * (a1 * Pow(Math.Cos(a), 2 / square)) + side * (a2 * Pow(Math.Sin(a), 2 / square)));
        var head = Loft([Bar(down, grip, -13, 5, 5, 6), Bar(down, grip, -11.5, 7, 7, 6), Bar(down, grip, -6, 7, 7, 6), Bar(down, grip, -4, 6, 6, 6),
            Bar(down, grip, 4, 6, 6, 6), Bar(down, grip, 6, 7.5, 7.5, 6), Bar(down, grip, 12.5, 7.5, 7.5, 6), Bar(down, grip, 13.5, 6.7, 6.7, 6)]);
        var handle = Loft([Bar(grip, down, -8, 3, 3.4, 2.5), Bar(grip, down, 8, 2.8, 3.2, 2.5), Bar(grip, down, 24, 3, 3.4, 2.5),
            Bar(grip, down, 42, 3.9, 4.2, 2.5), Bar(grip, down, 47, 3.7, 4, 2.5), Bar(grip, down, 48.5, 2.6, 2.8, 2.5)]);
        return [new(stump, bark), new(top, cut), new(body, steel), new(heel, steel), new(horn, steel), new(plate, face), new(head, Orange), new(handle, ash)];
    }

    static P3[] Around(Func<double, P3> f) => Enumerable.Range(0, 96).Select(i => f(i * Math.PI / 48)).ToArray();

    /// <summary>A closed skin through the rings, with flat ends.</summary>
    static Mesh Loft(List<P3[]> rings)
    {
        var m = new Mesh();
        static (double, double, double) T(P3 p) => (p.X, p.Y, p.Z);
        void Cap(P3[] r, bool flip)
        {
            var mid = r.Aggregate((a, b) => a + b) * (1.0 / r.Length);
            for (var i = 0; i < r.Length; i++)
            {
                var (a, b) = (r[i], r[(i + 1) % r.Length]);
                if (flip) (a, b) = (b, a);
                m.Triangle(T(mid), T(a), T(b));
            }
        }
        Cap(rings[0], true);
        Cap(rings[^1], false);
        for (var k = 0; k + 1 < rings.Count; k++)
        for (var i = 0; i < rings[k].Length; i++)
        {
            var j = (i + 1) % rings[k].Length;
            m.Triangle(T(rings[k][i]), T(rings[k][j]), T(rings[k + 1][j])).Triangle(T(rings[k][i]), T(rings[k + 1][j]), T(rings[k + 1][i]));
        }
        return m;
    }

    /// <summary>A pen cup, as someone's own STL: 70 × 70 × 85 mm, centred, with rounded corners.</summary>
    static Mesh Cup()
    {
        var outer = Mesh.RoundedRect(-35, -35, 35, 35, 12);
        var inner = Mesh.RoundedRect(-32, -32, 32, 32, 9);
        var m = new Mesh();
        int n = outer.Count;
        const double h = 85, floor = 3;
        for (var i = 0; i < n; i++)
        {
            var (a, b, c, d) = (outer[i], outer[(i + 1) % n], inner[i], inner[(i + 1) % n]);
            m.Triangle((a.X, a.Y, 0), (b.X, b.Y, 0), (b.X, b.Y, h)).Triangle((a.X, a.Y, 0), (b.X, b.Y, h), (a.X, a.Y, h));
            m.Triangle((c.X, c.Y, floor), (d.X, d.Y, h), (d.X, d.Y, floor)).Triangle((c.X, c.Y, floor), (c.X, c.Y, h), (d.X, d.Y, h));
            m.Triangle((a.X, a.Y, h), (b.X, b.Y, h), (d.X, d.Y, h)).Triangle((a.X, a.Y, h), (d.X, d.Y, h), (c.X, c.Y, h));
            m.Triangle((0, 0, 0), (b.X, b.Y, 0), (a.X, a.Y, 0)).Triangle((0, 0, floor), (c.X, c.Y, floor), (d.X, d.Y, floor));
        }
        return m;
    }

    static Mesh Map(Mesh m, Func<double, double, double, (double, double, double)> f)
    {
        var r = new Mesh();
        foreach (var t in m.Faces) r.Triangle(f(t[0].X, t[0].Y, t[0].Z), f(t[1].X, t[1].Y, t[1].Z), f(t[2].X, t[2].Y, t[2].Z));
        return r;
    }

    // ---- a small renderer: perspective, one soft shadow, darker corners -------------------------------

    readonly record struct P3(double X, double Y, double Z)
    {
        public static P3 operator +(P3 a, P3 b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
        public static P3 operator -(P3 a, P3 b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
        public static P3 operator *(P3 a, double s) => new(a.X * s, a.Y * s, a.Z * s);
        public double Dot(P3 b) => X * b.X + Y * b.Y + Z * b.Z;
        public P3 Cross(P3 b) => new(Y * b.Z - Z * b.Y, Z * b.X - X * b.Z, X * b.Y - Y * b.X);
        public P3 Unit() { var l = Math.Sqrt(Dot(this)); return l < 1e-12 ? new(0, 0, 1) : this * (1 / l); }
    }

    static double[] Scene(List<Part> parts, double yaw, double pitch, double thick = 0, double shift = 0, double zoom = 1, bool plain = false)
    {
        const int w = W * Over, h = H * Over;
        var tris = new List<(P3 A, P3 B, P3 C, P3 Na, P3 Nb, P3 Nc, Part Part)>();
        foreach (var part in parts)
        {
            var soft = new Dictionary<(float, float, float), P3>();
            if (part.Smooth)
                foreach (var t in part.Mesh.Faces)
                {
                    var n = (V(t[1]) - V(t[0])).Cross(V(t[2]) - V(t[0]));
                    foreach (var v in t) soft[v] = soft.TryGetValue(v, out var s) ? s + n : n;
                }
            foreach (var t in part.Mesh.Faces)
            {
                P3 a = V(t[0]), b = V(t[1]), c = V(t[2]);
                var n = (b - a).Cross(c - a).Unit();
                tris.Add(part.Smooth ? (a, b, c, soft[t[0]].Unit(), soft[t[1]].Unit(), soft[t[2]].Unit(), part) : (a, b, c, n, n, n, part));
            }
        }
        var all = tris.SelectMany(t => new[] { t.A, t.B, t.C }).ToList();
        var lo = new P3(all.Min(p => p.X), all.Min(p => p.Y), all.Min(p => p.Z));
        var hi = new P3(all.Max(p => p.X), all.Max(p => p.Y), all.Max(p => p.Z));
        var mid = (lo + hi) * 0.5;
        double ya = yaw * Math.PI / 180, pa = pitch * Math.PI / 180;
        var back = new P3(Math.Sin(ya) * -Math.Cos(pa), -Math.Cos(ya) * Math.Cos(pa), Math.Sin(pa)).Unit();   // from the model to the camera
        var right = new P3(0, 0, 1).Cross(back).Unit();
        var up = back.Cross(right);
        var radius = all.Max(p => Math.Sqrt((p - mid).Dot(p - mid)));
        var eye = mid + back * (radius * 5);
        // Fit what the camera sees, with room round it.
        double f = 1;
        (double X, double Y, double D) Project(P3 p)
        {
            var d = p - eye;
            var depth = -d.Dot(back);
            return (d.Dot(right) / depth * f, d.Dot(up) / depth * f, depth);
        }
        var seen = all.Select(Project).ToList();
        double sx0 = seen.Min(p => p.X), sx1 = seen.Max(p => p.X), sy0 = seen.Min(p => p.Y), sy1 = seen.Max(p => p.Y);
        f = Math.Min(w * 0.86 / (sx1 - sx0), h * 0.80 / (sy1 - sy0)) * zoom;
        double ox = w * (0.5 + shift) - (sx0 + sx1) / 2 * f, oy = h * 0.5 + (sy0 + sy1) / 2 * f;

        // Two lights: one from the upper left that throws the shadow, and the whole ceiling, which leaves corners and
        // the table under a part darker. Each has its own depth picture.
        var light = (right * -0.55 + up * 0.75 + back * 0.65).Unit();
        if (light.Z < 0.5) light = new P3(light.X, light.Y, 0.75).Unit();
        const int sn = 2048;
        Func<P3, double, double, double> Shadow(P3 toward)
        {
            var lx = Math.Abs(toward.Z) > 0.99 ? new P3(1, 0, 0) : new P3(0, 0, 1).Cross(toward).Unit();
            var ly = toward.Cross(lx);
            var ls = sn / (radius * 2.2);
            var map = new double[sn * sn];
            Array.Fill(map, double.MinValue);
            foreach (var t in tris)
            {
                (double, double, double) L(P3 p) { var d = p - mid; return (d.Dot(lx) * ls + sn / 2.0, d.Dot(ly) * ls + sn / 2.0, d.Dot(toward)); }
                Fill(L(t.A), L(t.B), L(t.C), sn, sn, (i, wa, wb, wc, z) => { if (z > map[i]) map[i] = z; });
            }
            return (p, bias, spread) =>
            {
                var d = p - mid;
                double x = d.Dot(lx) * ls + sn / 2.0, y = d.Dot(ly) * ls + sn / 2.0, z = d.Dot(toward) + bias;
                double sum = 0;
                for (var k = 0; k < 32; k++)
                {
                    double r = Math.Sqrt((k + 0.5) / 32) * spread, a = k * 2.399963;
                    int u = (int)(x + r * Math.Cos(a)), v = (int)(y + r * Math.Sin(a));
                    if (u < 0 || v < 0 || u >= sn || v >= sn || map[v * sn + u] <= z) sum++;
                }
                return sum / 32;
            };
        }
        var Lit = Shadow(light);
        var Open = Shadow(new P3(0, 0, 1));
        var glows = parts.Any(p => p.Glow != null || p.Emit);

        var depth = new double[w * h];
        Array.Fill(depth, double.MaxValue);
        var which = new int[w * h];
        var bary = new (float A, float B)[w * h];
        Array.Fill(which, -1);
        for (var ti = 0; ti < tris.Count; ti++)
        {
            var t = tris[ti];
            (double, double, double) S(P3 p) { var q = Project(p); return (q.X + ox, oy - q.Y, 1 / q.D); }
            var id = ti;
            Fill(S(t.A), S(t.B), S(t.C), w, h, (i, wa, wb, wc, inv) =>
            {
                var d = 1 / inv;
                if (d >= depth[i]) return;
                depth[i] = d; which[i] = id; bary[i] = ((float)wa, (float)wb);
            });
        }

        var image = new double[w * h * 3];
        Parallel.For(0, h, y =>
        {
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                var ray = (right * ((x + 0.5 - ox) / f) + up * ((oy - y - 0.5) / f) - back).Unit();
                double r, g, b;
                if (which[i] < 0)
                {
                    if (plain) { (image[i * 3], image[i * 3 + 1], image[i * 3 + 2]) = (0.80, 0.82, 0.85); continue; }
                    // The room: its color, brightest behind the model, with the shadow on the table.
                    double u = x / (double)w - 0.5 - shift, v = y / (double)h - 0.42;
                    var pool = 0.30 + 0.95 * Math.Exp(-(u * u * 1.5 + v * v * 2.2) / 0.16);
                    var s = 1.0;
                    if (ray.Z < -1e-6)
                    {
                        var hit = eye + ray * ((lo.Z - eye.Z) / ray.Z);
                        s = (0.35 + 0.65 * Lit(hit, radius * 0.004, sn * 0.012)) * (0.45 + 0.55 * Open(hit, radius * 0.004, sn * 0.06));
                        if (glows)
                        {
                            // The panel's light on the table in front of it.
                            double dx = Math.Max(0, Math.Max(lo.X - hit.X, hit.X - hi.X)), dy = hit.Y - mid.Y;
                            s = 1 + 3.0 * Math.Exp(-(dx * dx + dy * dy) / (radius * radius * 0.4));
                        }
                    }
                    (r, g, b) = (Lin(Room.R) * pool * s, Lin(Room.G) * pool * s, Lin(Room.B) * pool * s);
                }
                else
                {
                    var t = tris[which[i]];
                    double wa = bary[i].A, wb = bary[i].B, wc = 1 - wa - wb;
                    var p = eye + ray * (depth[i] / -ray.Dot(back));
                    var n = (t.Na * wa + t.Nb * wb + t.Nc * wc).Unit();
                    if (n.Dot(ray) > 0) n = n * -1;
                    var c = t.Part.Paint?.Invoke(p.X, p.Y, p.Z) ?? t.Part.Color;
                    if (t.Part.Glow != null)
                    {
                        var through = n.Y < -0.2 && p.Z > lo.Z + 3 ? t.Part.Glow(thick - Math.Min(thick, Math.Max(0, p.Y))) : 0.02;
                        (r, g, b) = (0.03 + 1.10 * through, 0.026 + 0.80 * through, 0.02 + 0.44 * through);
                    }
                    else if (t.Part.Emit) (r, g, b) = (Lin(c.R) * 1.12, Lin(c.G) * 1.12, Lin(c.B) * 1.12);
                    else
                    {
                        var key = Math.Max(0, n.Dot(light));
                        if (key > 0) key *= Lit(p + n * (radius * 0.004), radius * 0.006, sn * 0.004);
                        var sky = 0.5 + 0.5 * n.Z;
                        var open = 0.40 + 0.60 * Open(p + n * (radius * 0.006), radius * 0.01, sn * 0.035);
                        var e = (0.16 + 0.30 * sky) * open + 0.92 * key + 0.08 * Math.Max(0, n.Dot(back));
                        var face = Math.Max(0, -n.Dot(ray));
                        var half = (light - ray).Unit();
                        var gloss = Math.Max(0, n.Dot(half));
                        var shine = t.Part.Shine * (0.10 * Math.Pow(gloss, 60) + 0.035 * Math.Pow(gloss, 10)) * (key > 0.02 ? 1 : 0.15);
                        // A little of the room's own color along the edges that turn away.
                        var rim = 0.55 * Math.Pow(1 - face, 3) * open;
                        (r, g, b) = (Lin(c.R) * e + shine + rim * (0.04 + Lin(Room.R)), Lin(c.G) * e + shine + rim * (0.04 + Lin(Room.G)), Lin(c.B) * e + shine + rim * (0.04 + Lin(Room.B)));
                    }
                }
                image[i * 3] = r; image[i * 3 + 1] = g; image[i * 3 + 2] = b;
            }
        });
        // Down to size, averaged in light, then to screen values.
        var small = new double[W * H * 3];
        for (var y = 0; y < h; y++)
        for (var x = 0; x < w; x++)
        for (var k = 0; k < 3; k++)
            small[(y / Over * W + x / Over) * 3 + k] += image[(y * w + x) * 3 + k] / (Over * Over);
        for (var i = 0; i < small.Length; i++) small[i] = Math.Pow(Math.Clamp(small[i], 0, 1), 1 / 2.2);
        return small;
    }

    static P3 V((float X, float Y, float Z) v) => new(v.X, v.Y, v.Z);
    static double Lin(double c) => Math.Pow(c, 2.2);

    static void Fill((double X, double Y, double Z) a, (double X, double Y, double Z) b, (double X, double Y, double Z) c, int w, int h,
                     Action<int, double, double, double, double> put)
    {
        var area = (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
        if (Math.Abs(area) < 1e-12) return;
        int x0 = Math.Max(0, (int)Math.Min(a.X, Math.Min(b.X, c.X))), x1 = Math.Min(w - 1, (int)Math.Max(a.X, Math.Max(b.X, c.X)) + 1);
        int y0 = Math.Max(0, (int)Math.Min(a.Y, Math.Min(b.Y, c.Y))), y1 = Math.Min(h - 1, (int)Math.Max(a.Y, Math.Max(b.Y, c.Y)) + 1);
        for (var y = y0; y <= y1; y++)
        for (var x = x0; x <= x1; x++)
        {
            double px = x + 0.5, py = y + 0.5;
            var wa = ((b.X - px) * (c.Y - py) - (b.Y - py) * (c.X - px)) / area;
            var wb = ((c.X - px) * (a.Y - py) - (c.Y - py) * (a.X - px)) / area;
            var wc = 1 - wa - wb;
            if (wa < -1e-9 || wb < -1e-9 || wc < -1e-9) continue;
            put(y * w + x, wa, wb, wc, wa * a.Z + wb * b.Z + wc * c.Z);
        }
    }

    static void Save(string folder, string name, double[] rgb, string? photo = null) => TextMesh.OnSta(() =>
    {
        var bytes = rgb.Select(v => (byte)Math.Round(v * 255)).ToArray();
        BitmapSource picture = BitmapSource.Create(W, H, 96, 96, PixelFormats.Rgb24, null, bytes, W * 3);
        if (photo != null)
        {
            // The photo as a print lying on the left, with an arrow to the model.
            var img = BitmapFrame.Create(new Uri(photo), BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
            var dv = new DrawingVisual();
            using (var dc = dv.RenderOpen())
            {
                dc.DrawImage(picture, new Rect(0, 0, W, H));
                const double ph = 330;
                var card = new Rect(44, (H - ph) / 2, 236, ph);
                dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(70, 0, 0, 0)), null, new Rect(card.X + 5, card.Y + 7, card.Width, card.Height), 6, 6);
                dc.DrawRoundedRectangle(Brushes.White, null, card, 6, 6);
                var inside = new Rect(card.X + 10, card.Y + 10, card.Width - 20, card.Height - 20);
                dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xDD, 0xE2, 0xE8)), null, inside);
                dc.PushClip(new RectangleGeometry(inside));
                var s = inside.Height / img.PixelHeight;
                dc.DrawImage(img, new Rect(inside.X + (inside.Width - img.PixelWidth * s) / 2, inside.Y, img.PixelWidth * s, img.PixelHeight * s));
                dc.Pop();
                var pen = new Pen(Brushes.White, 7) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round };
                dc.DrawLine(pen, new Point(306, H / 2.0), new Point(346, H / 2.0));
                dc.DrawLine(pen, new Point(332, H / 2.0 - 14), new Point(346, H / 2.0));
                dc.DrawLine(pen, new Point(332, H / 2.0 + 14), new Point(346, H / 2.0));
            }
            var rt = new RenderTargetBitmap(W, H, 96, 96, PixelFormats.Pbgra32);
            rt.Render(dv);
            picture = new FormatConvertedBitmap(rt, PixelFormats.Bgr24, null, 0);
        }
        Directory.CreateDirectory(folder);
        var enc = new JpegBitmapEncoder { QualityLevel = 92 };
        enc.Frames.Add(BitmapFrame.Create(picture));
        using var fs = File.Create(Path.Combine(folder, name));
        enc.Save(fs);
        return true;
    });
}
