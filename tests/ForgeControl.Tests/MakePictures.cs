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
                       Func<double, double, double, (double R, double G, double B)?>? Paint = null);

    static readonly (double, double, double) Orange = (0.93, 0.36, 0.13), White = (0.92, 0.92, 0.90), Blue = (0.16, 0.42, 0.78),
        Teal = (0.10, 0.58, 0.55), Pink = (0.90, 0.36, 0.52), Grey = (0.40, 0.43, 0.48), Yellow = (0.96, 0.72, 0.12), Green = (0.30, 0.62, 0.28), Rock = (0.60, 0.50, 0.40);

    /// <summary>The makes of December 28, on their own so they can be drawn again without the rest.</summary>
    [Fact]
    public void Draw_the_newer_pictures()
    {
        var folder = Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_PICTURES");
        if (string.IsNullOrEmpty(folder)) return;
        static Mesh At(Mesh m, double dx, double dy, double dz = 0) => Map(m, (x, y, z) => (x + dx, y + dy, z + dz));
        var ink = (0.12, 0.13, 0.16);

        // Every one with its nut, washer or neighbor: a hex bolt, then a socket head and a thumb screw turned head up.
        var m12 = Mechanical.Size("M12");
        static Mesh Lying(Mesh m, double r, double dx, double dy) => Map(m, (x, y, z) => (z + dx, y + dy, r - x));
        Save(folder, "make-bolts.jpg", Scene([new(At(Mechanical.Bolt(m12, 40, 0.2), 0, 14), Grey), new(At(Mechanical.Bolt(m12, 34, 0.2, "thumb"), 40, 16), Orange),
            new(Lying(Mechanical.Bolt(m12, 40, 0.2, "socket"), Mechanical.HeadOf(m12, "socket").Wide / 2, 0, -22), Teal),
            new(At(Mechanical.Nut(m12, 0.2, "wing"), 84, 4), Teal), new(At(Mechanical.Nut(m12, 0.2, "flange"), 78, -26), Grey)], yaw: -16, pitch: 32));

        Save(folder, "make-bearing.jpg", Scene([new(Bearings.Make(Bearings.Named("6205"), 0.2)[0].Mesh, Orange), new(At(Bearings.Make(Bearings.Named("608 (skateboard)"), 0.2)[0].Mesh, 36, -24), Grey)], yaw: -14, pitch: 42));

        List<Part> Hang(Ornaments.Spec s, (double, double, double) a, (double, double, double) b, double dx, double dy) =>
            Ornaments.Make(s).Parts.Select(p => new Part(At(p.Mesh, dx, dy), p.Filament == 1 ? a : b)).ToList();
        Save(folder, "make-ornament.jpg", Scene([.. Hang(new("tree", "Emma", "2026", "Segoe Script", 96), Green, White, 0, 0),
            .. Hang(new("round", "Noah", "", "Segoe Script", 62), Orange, White, 82, 20), .. Hang(new("snowflake", "Forge", "", "Segoe UI", 66), Blue, White, 74, -52)], yaw: -8, pitch: 58));

        // Put together: the case turned over, and the buttons where they sit on the switches.
        var spec = new Clickers.Spec("FC", 2);
        var clicker = Clickers.Make(spec);
        const double high = Clickers.Plate + Clickers.Under;
        var scene = new List<Part> { new(Map(clicker[0].Mesh, (x, y, z) => (x, -y, high - z)), ink) };
        foreach (var g in clicker.Where(p => p.Group.StartsWith("button")).GroupBy(p => p.Group))
        {
            var v = g.First().Mesh.Faces.SelectMany(t => t).ToList();
            double cx = (v.Min(p => p.X) + v.Max(p => p.X)) / 2, cy = (v.Min(p => p.Y) + v.Max(p => p.Y)) / 2, to = (g.Key.EndsWith('1') ? -0.5 : 0.5) * Clickers.Pitch;
            scene.AddRange(g.Select(p => new Part(Map(p.Mesh, (x, y, z) => (cx - x + to, y - cy, high + 13.5 - z)), p.Filament == 1 ? Orange : White)));
        }
        // Black dots below the buttons are the switches' own boxes, drawn plain.
        foreach (var to in new[] { -0.5, 0.5 }) scene.Add(new(new Mesh().Box(to * Clickers.Pitch - 7, -7, high, to * Clickers.Pitch + 7, 7, high + 6.6), Grey));
        Save(folder, "make-clicker.jpg", Scene(scene, yaw: -24, pitch: 40));

        // Six tiles from the front, one not pushed in yet.
        var wall = new PhotoWall.Spec(60, 3, 2, 3.4, [System.Windows.Media.Color.FromRgb(0xEB, 0xEB, 0xE6), System.Windows.Media.Color.FromRgb(0x1E, 0x22, 0x2A),
            System.Windows.Media.Color.FromRgb(0xED, 0x5C, 0x21), System.Windows.Media.Color.FromRgb(0x29, 0x6B, 0xC7)]);
        var tiles = PhotoWall.Tiles(PhotoWall.Work(MoreMakesTests.Sunset(), wall), wall);
        (double, double, double)[] look = [White, (0.11, 0.13, 0.17), Orange, Blue];
        Save(folder, "make-photowall.jpg", Scene(tiles.Select(p =>
        {
            int row = p.Name[5] - '1', col = p.Name[7] - '1';
            double sx = (2 - col) * 72, sy = (1 - row) * 72, off = row == 1 && col == 2 ? 16 : 0;
            return new Part(Map(p.Mesh, (x, y, z) => (sx - x + col * 60 + off, y - sy - row * 60 - off, 2.4 - z + p.Filament * 0.01)), look[p.Filament - 1]);
        }).ToList(), yaw: -8, pitch: 62));
    }

    [Fact]
    public async Task Draw_the_pictures_from_the_real_models()
    {
        var folder = Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_PICTURES");
        if (string.IsNullOrEmpty(folder)) return;
        const string font = "Segoe UI";

        // The badge drawn in the tests stands in for a logo; each part in the color it was drawn in.
        var badge = PictureShapes.Read(NewToolsTests.Badge(1200), 4, true);
        static List<Part> InColor(Signs.Made made, params (double, double, double)[] colors)
        {
            var used = made.Parts.Select(p => p.Filament).Distinct().Order().ToList();
            return made.Parts.Select(p => new Part(p.Mesh, colors.Length > 0 ? colors[used.IndexOf(p.Filament)]
                : (made.Look[used.IndexOf(p.Filament)].R / 255.0, made.Look[used.IndexOf(p.Filament)].G / 255.0, made.Look[used.IndexOf(p.Filament)].B / 255.0))).ToList();
        }
        var plate = Generators.NamePlate("FORGE", "CONTROL", font, 14, true, true);
        Save(folder, "make-nameplate.jpg", Scene([new(plate[0].Mesh, Blue), new(plate[1].Mesh, White)], yaw: -8, pitch: 56));
        Save(folder, "make-logo.jpg", Scene(InColor(Signs.Make(new(badge, 90, Shape: "follow", Margin: 3, Thick: 4, Raise: 1.2, Colors: 4))), yaw: -12, pitch: 52));
        Save(folder, "make-namesign.jpg", Scene(InColor(Signs.Make(new(null, 0, "Forge", "", "Segoe Script", 40, "follow", 7, Thick: 5, Raise: 6, Middle: true, MiddleHigh: 2.5, Colors: 3)), (0.13, 0.17, 0.25), White, Orange), yaw: -10, pitch: 56));
        {
            var tool = ToolTray.Make(ToolTray.Read(NewToolsTests.ToolPhoto(), "letter", 50), new()).Parts[0].Mesh;
            Save(folder, "make-tool.jpg", Scene([new(tool, Teal)], yaw: -28, pitch: 46));
            var vase = Vases.Make(new("twist", "belly", 90, 150))[0].Mesh;
            var facets = Vases.Make(new("crystal", "tulip", 70, 95))[0].Mesh;
            Save(folder, "make-vase.jpg", Scene([new(vase, Teal, Smooth: true), new(Map(facets, (x, y, z) => (x + 88, y - 22, z)), Orange)], yaw: -14, pitch: 20));
            // As they hang: the print's height is the width along the wall.
            static Mesh Hung(Mesh m, double at) => Map(m, (x, y, z) => (at + z, -x, y));
            Save(folder, "make-hook.jpg", Scene([new(Hung(WallHooks.Make(new("hook", 50, 20))[0].Mesh, 0), Orange), new(Hung(WallHooks.Make(new("coat", 60, 20))[0].Mesh, 48), Teal),
                new(Hung(WallHooks.Make(new("bracket", 110, 25))[0].Mesh, 100), Grey)], yaw: 42, pitch: 18));
        }

        // The lid is made upside down: turned over here, and set down leaning half off the box.
        var box = Generators.Box(60, 40, 30, "FORGE", font, true);
        var lid = Map(box.First(p => p.Group == "lid").Mesh, (x, y, z) => (x, 44 - y, 7.4 - z));
        lid = Map(lid, (x, y, z) => (x + 12, y + 9, z + 36));
        Save(folder, "make-box.jpg", Scene([new(box[0].Mesh, Teal), new(box[1].Mesh, White), new(lid, Teal)], yaw: -30, pitch: 28));

        Save(folder, "make-keyring.jpg", Scene(InColor(Signs.Make(new(badge, 26, "FORGE", "", font, 11, "pill", 5, Loop: true, Thick: 2.4, Colors: 4))), yaw: -20, pitch: 50));

        // The cutter behind, the stamp in front of it.
        var cutter = CookieCutters.Make(PictureShapes.Read(NewToolsTests.Bear(), 4, true), new(80)).Parts;
        Save(folder, "make-cutter.jpg", Scene([new(Map(cutter[0].Mesh, (x, y, z) => (x, y + 34, z)), Pink), new(Map(cutter[1].Mesh, (x, y, z) => (x - 38, y - 44, z)), White)], yaw: -14, pitch: 46));

        var words = TextOnModel.Place(Cup(), "FORGE", font, 11.5, true, -TextMesh.Measure("FORGE", 11.5, font).Width / 2, 42, 1.6, true);
        Save(folder, "make-words.jpg", Scene(words.Select(p => new Part(p.Mesh, p.Filament == 1 ? Grey : Yellow)).ToList(), yaw: -16, pitch: 24));

        // Two bins in a baseplate, one in front of the other.
        static Mesh Moved(Mesh m, double dx, double dy, double dz) => Map(m, (x, y, z) => (x + dx, y + dy, z + dz));
        var bin = Organizers.Bin(new(2, 1, 4, 3, 1, true, true))[0].Mesh;
        Save(folder, "make-gridfinity.jpg", Scene([new(Organizers.Baseplate(3, 2)[0].Mesh, Grey),
            new(Moved(bin, 0.25, 42.25, 0.2), Orange), new(Moved(Organizers.Bin(new(1, 1, 3))[0].Mesh, 0.25, 0.25, 0.2), Teal),
            new(Moved(Organizers.Bin(new(1, 1, 6, Label: true))[0].Mesh, 84.25, 42.25, 0.2), Blue)], yaw: -28, pitch: 38));

        var tray = Organizers.Plan(380, 250);
        var trays = new[] { 0, 1 }.Select(i => new Part(Moved(Organizers.Tray(tray, 45, Organizers.Rows(i == 0 ? "1, 4" : "1x2, 2, 3"), i == 0)[0].Mesh, i * (tray.TrayWide + 0.6), 0, 0), i == 0 ? Teal : Yellow));
        Save(folder, "make-drawer.jpg", Scene(trays.ToList(), yaw: -18, pitch: 48));

        var sign = QrSigns.QrSign("https://github.com/jeffrudd51/ForgeControl", "FORGE CONTROL", font, 90, true);
        Save(folder, "make-qr.jpg", Scene([new(sign[0].Mesh, White), new(sign[1].Mesh, (0.07, 0.08, 0.10))], yaw: -10, pitch: 62));


        var gears = Mechanical.Gears(new(2, 30, 10, 8, "herringbone", 15));
        Save(folder, "make-gear.jpg", Scene([new(gears[0].Mesh, Orange), new(Moved(gears[1].Mesh, -4, 0, 0), Grey)], yaw: -20, pitch: 46));

        // Handles as they sit on a drawer: turned grip side up (they print grip side down).
        // A staple pull is made on its side (Y out from the drawer): stood up as it sits on a drawer.
        var pull = Map(Mechanical.DrawerHandle(new(96, 30, 16, 4, "staple"))[0].Mesh, (x, y, z) => (x, z, y));
        var knob = Moved(Mechanical.DrawerHandle(new(0, 26, 34, 4, "ridged"))[0].Mesh, 30, 34, 0);   // printed post down, as it sits
        Save(folder, "make-handle.jpg", Scene([new(pull, Teal), new(knob, Orange)], yaw: -24, pitch: 34));

        // Every side-printed pull on one sheet, to look at (not used by the app): FORGECONTROL_HANDLE_SHEET names the file.
        if (Environment.GetEnvironmentVariable("FORGECONTROL_HANDLE_SHEET") is { Length: > 0 } sheet)
        {
            // Every style, stood up as it sits on a drawer: the pulls in three columns, the knobs in a row in front.
            // A side-printed pull or the cup has Y out from the drawer; a bar is made grip down; a knob post down.
            var parts = new List<Part>();
            var colours = new[] { Teal, Grey, Blue, Orange, Pink, Yellow, White };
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
                parts.Add(new(Moved(mesh, 20 + k % 6 * 66, -60 - k / 6 * 60, 0), colours[(k + 3) % colours.Length]));
                k++;
            }
            Save(Path.GetDirectoryName(sheet)!, Path.GetFileName(sheet), Scene(parts, yaw: -24, pitch: 46));
        }

        var jar = Mechanical.Jar(new(60, 70));
        Save(folder, "make-jar.jpg", Scene([new(jar[0].Mesh, Blue), new(jar[1].Mesh, Orange)], yaw: -18, pitch: 30));

        var adapter = Mechanical.SpoolAdapter(53, 12, 8, true)[0].Mesh;
        var clip = Mechanical.SpoolClip(2.6)[0].Mesh;
        Save(folder, "make-spool.jpg", Scene([new(adapter, Orange), new(Moved(clip, 42, -4, 0), Teal)], yaw: -22, pitch: 44));

        // FORGECONTROL_MAKE_MAP is a saved answer of the map server, FORGECONTROL_MAKE_AT its middle and its width:
        // "latitude,longitude,metres".
        if (Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_MAP") is { Length: > 0 } map)
        {
            var at = Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_AT")!.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            var area = CityMap.Parse(File.ReadAllText(map), "", at[0], at[1], at[2]);
            var took = System.Diagnostics.Stopwatch.StartNew();
            var city = CityMap.Make(area, new(150, at[2], 1, false, "", font, false, true));
            Console.WriteLine($"{area.Buildings.Count} buildings, {area.Streets.Count} streets, {city.Sum(p => p.Mesh.Triangles)} triangles, {took.ElapsedMilliseconds} ms");
            foreach (var p in city) p.Mesh.WriteStl(Path.Combine(Path.GetDirectoryName(map)!, p.Name + ".stl"));
            Save(folder, "make-city.jpg", Scene(city.Select(p => new Part(p.Mesh, p.Name switch { "map" => White, "streets" => Grey, "water" => Blue, _ => Green })).ToList(), yaw: -32, pitch: 36));
        }

        // Filament painting: the anvil photo (or our own anvil scene when no photo is given) with the layered model.
        var paintPhoto = Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_PHOTO");
        if (string.IsNullOrEmpty(paintPhoto))
        {
            paintPhoto = Path.Combine(folder, "anvil-photo.jpg");
            Save(folder, "anvil-photo.jpg", Scene(Anvil(), -25, 14, zoom: 0.98, plain: true));
        }
        var paint = FilamentPainting.Paint(paintPhoto, new FilamentPainting.Spec(100, 0.6, 0.2, new[]
        {
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(26, 31, 41), 1),
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(237, 92, 33), 1.5),
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(235, 235, 230), 3),
        }));
        var dark = (0.10, 0.12, 0.16);
        Save(folder, "make-painting.jpg", Scene(paint.Parts.Select(p => new Part(p.Mesh,
            p.Filament == 1 ? dark : p.Filament == 2 ? Orange : White)).ToList(), yaw: 0, pitch: 82, zoom: 0.96), paintPhoto);

        // Color photo and color lithophane: the same photo, each panel's face painted with the colors its layers work out
        // to (ColorPhoto.Looks, from the real model's layers).
        foreach (var backlit in new[] { false, true })
        {
            var cmy = new[]
            {
                new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(0, 168, 224), 1.2),
                new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(224, 30, 140), 1.2),
                new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(248, 224, 16), 1.2),
            };
            var whiteFil = new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(245, 245, 240), backlit ? 0.8 : 1);
            var spec = new ColorPhoto.Spec(100, 0, 0.08, backlit ? 0.8 : 0.48, cmy, whiteFil, backlit, backlit ? 0.6 : 0.8, backlit ? 2.4 : 0.8, false);
            var (colorParts, plan) = ColorPhoto.Build(paintPhoto, spec);
            var look = ColorPhoto.Looks(plan, spec);
            var faceTop = colorParts.Where(p => p.Group == "picture").SelectMany(p => p.Mesh.Faces).SelectMany(v => v).Max(v => v.Z);
            (double, double, double)? Face(double x, double y, double z)
            {
                if (z < faceTop - (backlit ? 3 : 0.05) || y < -plan.Height / 2) return null;
                var col = Math.Clamp((int)((x + plan.Width / 2) / plan.Width * look.Width), 0, look.Width - 1);
                var row = Math.Clamp((int)((plan.Height / 2 - y) / plan.Height * look.Height), 0, look.Height - 1);
                var i = (row * look.Width + col) * 4;
                return (look.Rgba[i] / 255.0, look.Rgba[i + 1] / 255.0, look.Rgba[i + 2] / 255.0);
            }
            var scene = colorParts.Where(p => p.Group == "picture").Select(p => new Part(p.Mesh, White, Paint: Face)).ToList();
            Save(folder, backlit ? "make-colorlitho.jpg" : "make-colorphoto.jpg", Scene(scene, yaw: -8, pitch: 62, shift: 0.22, zoom: 0.84, dark: backlit), paintPhoto);
        }

        // Jigsaw puzzle: the same photo in color, cut into pieces, its face painted with the colors its layers work out to.
        {
            var cmy = new[]
            {
                new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(0, 168, 224), 1.2),
                new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(224, 30, 140), 1.2),
                new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(248, 224, 16), 1.2),
            };
            var inks = new ColorPhoto.Spec(100, 0, 0.08, 0.48, cmy, new(System.Windows.Media.Color.FromRgb(245, 245, 240), 1), false, 0.8, 0.8, false);
            var (pieces, cut) = PhotoPuzzle.Build(new(paintPhoto, 0, 100, 12, PhotoPuzzle.Kind.Color, 4, inks, Tray: false));
            var plan = ColorPhoto.Work(paintPhoto, inks with { WhiteMin = 2.56, WhiteMax = 2.56 });
            var look = ColorPhoto.Looks(plan, inks);
            var faceTop = pieces.SelectMany(p => p.Mesh.Faces).SelectMany(v => v).Max(v => v.Z);
            (double, double, double)? Face(double x, double y, double z)
            {
                if (z < faceTop - 0.05) return null;
                var col = Math.Clamp((int)(x / cut.Wide * look.Width), 0, look.Width - 1);
                var row = Math.Clamp((int)((cut.Deep - y) / cut.Deep * look.Height), 0, look.Height - 1);
                var i = (row * look.Width + col) * 4;
                return (look.Rgba[i] / 255.0, look.Rgba[i + 1] / 255.0, look.Rgba[i + 2] / 255.0);
            }
            Save(folder, "make-puzzle.jpg", Scene(pieces.Select(p => new Part(p.Mesh, White, Paint: Face)).ToList(), yaw: -8, pitch: 62, shift: 0.22, zoom: 0.84), paintPhoto);
        }

        // Terrain map: our own hills, or saved tiles when FORGECONTROL_MAKE_TERRAIN and FORGECONTROL_MAKE_AT are given.
        var landArea = SyntheticTerrain();
        if (Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_TERRAIN") is { Length: > 0 } tiles
            && Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_AT") is { Length: > 0 } where)
        {
            var at = where.Split(',').Select(v => double.Parse(v, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
            landArea = Terrain.FromSavedTiles(tiles, at[0], at[1], at[2], "Terrain");
        }
        // FORGECONTROL_MAKE_LAND ("latitude,longitude,km") gets a real place from the map servers, with its colours.
        if (Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_LAND") is { Length: > 0 } place)
        {
            var at = place.Split(',');
            landArea = await Terrain.FetchAsync(at[0] + "," + at[1], double.Parse(at[2], System.Globalization.CultureInfo.InvariantCulture), null, CancellationToken.None);
        }
        var landSpec = new Terrain.Spec(150, landArea.Km, 1.3, false, "", font, Terrain.SecondColor.Land);
        var ground = Terrain.Make(landArea, landSpec)[0].Mesh;
        var landPaint = Terrain.Paint(ground, landArea, landSpec, out var covers);
        Save(folder, "make-terrain.jpg", Scene(Terrain.ByFilament(ground, landPaint).Select(x => new Part(x.Mesh, covers[x.Filament - 1] switch
            { Terrain.Cover.Green => Green, Terrain.Cover.Water => Blue, Terrain.Cover.Snow => White, _ => Rock })).ToList(), yaw: -22, pitch: 38));

        var photo = Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_PHOTO");
        var stl = Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_STL");
        if (string.IsNullOrEmpty(photo) || string.IsNullOrEmpty(stl)) return;

        // Light from behind: what comes through falls off with the thickness, as it does in the print.
        var panel = Lithophane.Make(photo, 120, 0.8, 3, true);
        Save(folder, "make-light.jpg", Scene([new(panel[0].Mesh, White, Glow: t => 1.5 * Math.Exp(-1.35 * (t - 0.8)))], yaw: -14, pitch: 8, dark: true, thick: 3));

        // The picture on the left, the model made from it on the right.
        var model = Scene([new(Mesh.ReadStl(stl), Orange, Smooth: true)], yaw: -14, pitch: 10, shift: 0.22, zoom: 0.92);
        Save(folder, "make-photo.jpg", model, photo);
    }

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

    /// <summary>Some hills and valleys made here, so the terrain card needs no network.</summary>
    static Terrain.Area SyntheticTerrain()
    {
        const int n = 97;
        var e = new double[n, n];
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                double u = c / (double)(n - 1), v = 1 - r / (double)(n - 1);
                var hills = 230 * Math.Exp(-((u - .30) * (u - .30) / 0.025 + (v - .62) * (v - .62) / 0.035))
                          + 180 * Math.Exp(-((u - .68) * (u - .68) / 0.030 + (v - .38) * (v - .38) / 0.045))
                          + 60 * Math.Sin(u * 11) * Math.Cos(v * 8) + 45 * Math.Sin((u + v) * 17);
                e[r, c] = 280 + Math.Max(0, hills);
            }
        var covers = new Terrain.Cover[n, n];
        for (var r = 0; r < n; r++) for (var c = 0; c < n; c++) covers[r, c] = e[r, c] > 460 ? Terrain.Cover.Snow : e[r, c] > 281 ? Terrain.Cover.Green : Terrain.Cover.Water;
        return new Terrain.Area("Forge hills", 45, 0, 12, e) { Covers = covers };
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

    static double[] Scene(List<Part> parts, double yaw, double pitch, bool dark = false, double thick = 0, double shift = 0, double zoom = 1, bool plain = false)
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
        f = Math.Min(w * 0.80 / (sx1 - sx0), h * 0.76 / (sy1 - sy0)) * zoom;
        double ox = w * (0.5 + shift) - (sx0 + sx1) / 2 * f, oy = h * 0.5 + (sy0 + sy1) / 2 * f;

        // The light's own depth picture, for the shadow.
        var light = (right * -0.55 + up * 0.75 + back * 0.65).Unit();
        if (light.Z < 0.5) light = new P3(light.X, light.Y, 0.75).Unit();
        var lx = new P3(0, 0, 1).Cross(light).Unit();
        var ly = light.Cross(lx);
        const int sn = 2048;
        var ls = sn / (radius * 2.2);
        var shadow = new double[sn * sn];
        Array.Fill(shadow, double.MinValue);
        foreach (var t in tris)
        {
            (double, double, double) L(P3 p) { var d = p - mid; return (d.Dot(lx) * ls + sn / 2.0, d.Dot(ly) * ls + sn / 2.0, d.Dot(light)); }
            Fill(L(t.A), L(t.B), L(t.C), sn, sn, (i, wa, wb, wc, z) => { if (z > shadow[i]) shadow[i] = z; });
        }
        double Lit(P3 p, double bias, double spread)
        {
            var d = p - mid;
            double x = d.Dot(lx) * ls + sn / 2.0, y = d.Dot(ly) * ls + sn / 2.0, z = d.Dot(light) + bias;
            double sum = 0;
            for (var k = 0; k < 32; k++)
            {
                double r = Math.Sqrt((k + 0.5) / 32) * spread, a = k * 2.399963;
                int u = (int)(x + r * Math.Cos(a)), v = (int)(y + r * Math.Sin(a));
                if (u < 0 || v < 0 || u >= sn || v >= sn || shadow[v * sn + u] <= z) sum++;
            }
            return sum / 32;
        }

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
                    // The table: one plain tone, darker toward the bottom edge, with the shadow on it.
                    var v = y / (double)h;
                    var tone = dark ? 0.016 + 0.010 * v : 0.16 - 0.05 * v;
                    var s = 1.0;
                    if (ray.Z < -1e-6)
                    {
                        var hit = eye + ray * ((lo.Z - eye.Z) / ray.Z);
                        s = dark ? 1 : 0.35 + 0.65 * Lit(hit, radius * 0.004, sn * 0.011);
                        if (dark)
                        {
                            // The panel's glow on the table in front of it.
                            double dx = Math.Max(0, Math.Max(lo.X - hit.X, hit.X - hi.X)), dy = hit.Y - mid.Y;
                            s += 5.0 * Math.Exp(-(dx * dx + dy * dy) / (radius * radius * 0.5));
                        }
                    }
                    (r, g, b) = dark ? (tone * s * 1.35, tone * s, tone * s * 0.68) : (tone * s * 0.92, tone * s, tone * s * 1.14);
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
                    else
                    {
                        var key = Math.Max(0, n.Dot(light));
                        if (key > 0) key *= Lit(p + n * (radius * 0.004), radius * 0.006, sn * 0.004);
                        var sky = 0.5 + 0.5 * n.Z;
                        var near = Math.Min(1, 0.65 + 0.35 * (p.Z - lo.Z) / (0.12 * radius));   // a little darker by the table
                        var e = (0.20 + 0.24 * sky) * near + 0.80 * key + 0.10 * Math.Max(0, n.Dot(back));
                        var half = (light - ray).Unit();
                        var shine = 0.07 * Math.Pow(Math.Max(0, n.Dot(half)), 40) * (key > 0.02 ? 1 : 0);
                        (r, g, b) = (Lin(c.R) * e + shine, Lin(c.G) * e + shine, Lin(c.B) * e + shine);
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
