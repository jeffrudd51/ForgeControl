using System.IO;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>
/// Lays out and slices the four newer makers with the real slicer: FORGECONTROL_MAKE_SLICE is a folder to work in, with
/// FORGECONTROL_SLICER_EXE / _DATADIR and FORGECONTROL_CONVERT_MACHINE / _PROCESS / _FILAMENT (skipped without them).
/// </summary>
public class NewMakersLiveTests
{
    [Theory]
    [InlineData("bin")]
    [InlineData("blendcard")]
    [InlineData("alignment")]
    [InlineData("baseplate")]
    [InlineData("tray")]
    [InlineData("sign")]
    [InlineData("puzzle")]
    [InlineData("gears")]
    [InlineData("jar")]
    [InlineData("bolts")]
    [InlineData("clip")]
    [InlineData("adapter")]
    [InlineData("painting")]
    [InlineData("colorphoto")]
    [InlineData("colorphoto-213-phone")]
    [InlineData("colorlitho")]
    [InlineData("colorlitho-100")]
    [InlineData("colorlitho-100-tall")]
    [InlineData("colorlitho-150")]
    [InlineData("colorlitho-150-tall")]
    [InlineData("colorlitho-200")]
    [InlineData("colorlitho-200-tall")]
    [InlineData("colorlitho-220")]
    [InlineData("colorlitho-220-tall")]
    [InlineData("colorlitho-100-phone")]   // 56 x 100 mm, a phone's portrait photo
    [InlineData("colorlitho-140-phone")]
    [InlineData("colorlitho-180-phone")]
    [InlineData("colorlitho-213-phone")]   // as big as the plain lithophane that came out well, 120 x 213 mm
    [InlineData("lightframe")]
    [InlineData("lightframe-small")]
    [InlineData("lightframe-full")]
    [InlineData("lightframe-front")]
    [InlineData("lightframe-back")]
    [InlineData("colorlitho-60-phone")]
    [InlineData("colorlitho-240-phone")]   // on its side with a stand there is no room for the tower
    [InlineData("puzzle-color")]
    [InlineData("puzzle-gray")]
    [InlineData("holder")]
    [InlineData("handle-blocks")]
    [InlineData("handle-bolted")]
    [InlineData("handle-slant")]
    [InlineData("handle-wave")]
    [InlineData("handle-bamboo")]
    [InlineData("handle-hexbar")]
    [InlineData("knob-heart")]
    [InlineData("knob-star")]
    [InlineData("knob-ball")]
    [InlineData("handle-cup")]
    [InlineData("handle-label")]
    [InlineData("handle-finger")]
    [InlineData("knob-paw")]
    [InlineData("knob-brick")]
    [InlineData("logo")]
    [InlineData("logo-screws")]
    [InlineData("keyring-heart")]
    [InlineData("namesign")]
    [InlineData("cookie")]
    [InlineData("toolbin")]
    [InlineData("vase")]
    [InlineData("vase-thin")]
    [InlineData("planter")]
    [InlineData("hook")]
    [InlineData("bracket")]
    [InlineData("box-latch")]
    [InlineData("box-slide")]
    [InlineData("tray-rows")]
    [InlineData("photowall")]
    [InlineData("photowall-120")]
    [InlineData("clicker")]
    [InlineData("cutout-ball-flakes")]
    [InlineData("cutout-bow-flakes")]
    [InlineData("cutout-house-woods")]
    [InlineData("cutout-lantern-stars")]
    [InlineData("ornament-cabin")]
    [InlineData("ornament-truck")]
    [InlineData("bauble-ball-snowflakes")]
    [InlineData("bauble-lantern-gem")]
    [InlineData("keyring-motel")]
    [InlineData("keyring-dogtag")]
    [InlineData("dressed-drop")]
    [InlineData("dressed-latch")]
    [InlineData("dressed-slide")]
    [InlineData("jar-dressed")]
    [InlineData("plate-bar")]
    [InlineData("plate-shield")]
    [InlineData("cookie-truck")]
    [InlineData("cookie-snowflake")]
    [InlineData("hook-scroll")]
    [InlineData("hook-web")]
    [InlineData("look-knit")]
    [InlineData("look-leaves")]
    [InlineData("look-basket")]
    [InlineData("look-honeycomb")]
    [InlineData("bearing-608")]
    [InlineData("bearing-turntable")]
    [InlineData("shape-curved")]
    [InlineData("shape-lamp")]
    [InlineData("shape-heart")]
    [InlineData("shape-round")]
    [InlineData("shape-ball")]
    [InlineData("colorcard")]
    [InlineData("riser-board")]
    [InlineData("riser-braces")]
    [InlineData("riser-cross")]
    [InlineData("riser-honeycomb")]
    [InlineData("riser-scroll")]
    [InlineData("phone-smooth-pop")]
    [InlineData("phone-ribbed-pop")]
    [InlineData("phone-honeycomb-pop")]
    [InlineData("phone-smooth")]
    [InlineData("phone-ribbed")]
    [InlineData("phone-honeycomb")]
    [InlineData("phone-gears")]
    [InlineData("phone-easel")]
    [InlineData("bricks")]
    [InlineData("mouth-sax")]
    [InlineData("mouth-trumpet")]
    [InlineData("bolts-socket")]
    [InlineData("bolts-flat")]
    [InlineData("bolts-thumb")]
    [InlineData("cutout-drop-flake")]
    [InlineData("cutout-ball-frost")]
    [InlineData("cutout-ball-holly")]
    [InlineData("cutout-ball-scrolls")]
    [InlineData("cutout-ball-trees")]
    [InlineData("cutout-ball-heart")]
    [InlineData("ornament-family")]
    public async Task It_slices(string what)
    {
        string? Env(string name) => Environment.GetEnvironmentVariable(name) is { Length: > 0 } v ? v : null;
        if (Env("FORGECONTROL_MAKE_SLICE") is not { } work || Env("FORGECONTROL_CONVERT_MACHINE") is not { } machine) return;
        const string font = "Segoe UI";
        var parts = what switch
        {
            "bin" => Organizers.Bin(new(2, 1, 4, 3, 1, true, true, true)),
            "baseplate" => Organizers.Baseplate(3, 2),
            "tray" => Organizers.Tray(Organizers.Plan(400, 300), 45, 2, 2),
            "sign" => QrSigns.Make(new(QrCode.WiFi("Forge", "hot anvil 42"), "Scan for Wi-Fi", "Forge guests", true, font, 90, true)),
            "puzzle" => Puzzle.Make(new(150, 100, 5, 4, Words: "FORGE", Font: font, Tray: true)),
            "riser-board" => ShelfLegs.MakeBoard(new(480, Inlay: true)),
            _ when what.StartsWith("riser-") => ShelfLegs.Make(new(High: 120, Look: what[6..])).Parts,
            _ when what.StartsWith("phone-") => PhoneStands.Make(new(PhoneStands.Phones[0].Phones[1], what[6..].Replace("-pop", ""), Words: "FORGECONTROL", Pop: what.EndsWith("-pop"))).Parts,
            "bricks" => Bricks.SetOut([(new("brick", 4, 2), 4), (new("slope", 2, 2), 2), (new("plate", 1, 2), 4), (new("round", 2, 2), 2)], 0.06),
            "mouth-sax" => [new("mouthpiece", Mouthpieces.Make(Mouthpieces.Saxes[1], "even"))],
            "mouth-trumpet" => [new("mouthpiece", Mouthpieces.Make(Mouthpieces.Horns[0]))],
            "gears" => Mechanical.Gears(new(2, 30, 10, 8, "herringbone", 15)),
            "jar" => Mechanical.Jar(new(70, 80)),
            "bolts" => Mechanical.Fasteners("set", "M10", 30, 0.2),
            "clip" => Mechanical.SpoolClip(2.6),
            "adapter" => Mechanical.SpoolAdapter(53, 12, 8, true),
            "painting" => LivePainting(work),
            "colorphoto" => LiveColor(work, false),
            "colorphoto-213-phone" => LiveColor(work, false, 213, 0, true),
            "colorlitho" => LiveColor(work, true),
            _ when what.StartsWith("colorlitho-") => LiveColor(work, true, int.Parse(what.Split('-')[1]), what.EndsWith("tall") ? 1 : 0, what.EndsWith("phone")),
            "lightframe" => LightFrame.Make(new(144, 108, 3.2)),
            "lightframe-small" => LightFrame.Make(new(56.3, 100, 3)),
            "lightframe-full" => LightFrame.Make(new(156, 120, 4)),
            "lightframe-front" => LightFrame.Make(new(190, 140, 3, 192, 144), LightFrame.Front),
            "lightframe-back" => LightFrame.Make(new(190, 140, 3, 192, 144), LightFrame.Back),
            "puzzle-color" => LivePuzzle(work, true),
            "puzzle-gray" => LivePuzzle(work, false),
            "handle-blocks" => Mechanical.DrawerHandle(new(128, 32, 16, 4, "blocks")),
            "handle-bolted" => Mechanical.DrawerHandle(new(128, 32, 16, 4, "bolted")),
            "handle-slant" => Mechanical.DrawerHandle(new(128, 30, 14, 4, "slant")),
            "handle-wave" => Mechanical.DrawerHandle(new(128, 30, 14, 4, "wave")),
            "handle-bamboo" => Mechanical.DrawerHandle(new(128, 30, 14, 4, "bamboo")),
            "handle-hexbar" => Mechanical.DrawerHandle(new(96, 30, 16, 4, "hexbar")),
            "knob-heart" => Mechanical.DrawerHandle(new(0, 28, 40, 4, "heart")),
            "knob-star" => Mechanical.DrawerHandle(new(0, 28, 40, 4, "star")),
            "knob-ball" => Mechanical.DrawerHandle(new(0, 32, 30, 4, "ball")),
            "handle-cup" => Mechanical.DrawerHandle(new(96, 30, 16, 4, "cup")),
            "handle-label" => Mechanical.DrawerHandle(new(96, 30, 22, 4, "label")),
            "handle-finger" => Mechanical.DrawerHandle(new(128, 30, 16, 4, "finger")),
            "knob-paw" => Mechanical.DrawerHandle(new(0, 28, 40, 4, "paw")),
            "knob-brick" => Mechanical.DrawerHandle(new(0, 26, 36, 4, "brick")),
            "logo" => Signs.Make(new(PictureShapes.Read(NewToolsTests.Badge(), 4, true), 90, Shape: "follow", Margin: 3, Raise: 0.8, Colors: 4)).Parts,
            "logo-screws" => Signs.Make(new(PictureShapes.Read(NewToolsTests.Badge(), 4, true), 120, Shape: "round", Margin: 4, Border: true, Raise: 0.8, Colors: 4, Behind: Signs.Back.Screws)).Parts,
            "keyring-heart" => Signs.Make(new(null, Line1: "Keys", Shape: "heart", Loop: true, Thick: 2.4, Colors: 2)).Parts,
            "namesign" => Signs.Make(new(null, 0, "Forge", "", "Segoe Script", 40, "follow", 7, Thick: 4, Raise: 4, Middle: true, Colors: 3, Foot: true)).Parts,
            "cookie" => CookieCutters.Make(PictureShapes.Read(NewToolsTests.Bear(), 4, true), new(80)).Parts,
            "toolbin" => ToolTray.Make(ToolTray.Read(NewToolsTests.ToolPhoto(), "letter", 50), new()).Parts,
            _ when what.StartsWith("look-") => Vases.Make(new(what[5..])),
            _ when what.StartsWith("dressed-") => Boxes.Box(new(Label: "NOZZLES", LidWords: "0.4 mm", Lid: what[8..], Finish: "flames", Colors: 3)),
            "jar-dressed" => Boxes.Jar(new(Label: "SCREWS", LidWords: "M3", Finish: "honeycomb", Colors: 3)),
            _ when what.StartsWith("plate-") => Keyrings.Make(new("SAMANTHA", "Workshop", Cap: 16, Shape: what[6..], Loop: "none", Background: "diamond", Colors: 3, Thick: 4, Bolts: true, Behind: Signs.Back.Screws, Foot: true)).Parts,
            _ when what.StartsWith("cookie-") => CookieCutters.Make(OrnamentArt.Cookie(what[7..]), new(90)).Parts,
            _ when what.StartsWith("hook-") => WallHooks.Make(new(what[5..], 150, 25)),
            "colorcard" => ColorCard.Make(),
            "blendcard" => BlendCard.Make(),
            "alignment" => ToolheadAlign.Make(3),
            "vase" => Vases.Make(new()),
            "vase-thin" => Vases.Make(new(Thin: true)),
            "planter" => Vases.Make(new("ribs", "flare", 120, 100, Planter: true)),
            "hook" => WallHooks.Make(new()),
            "bracket" => WallHooks.Make(new("bracket", 150, 25)),
            "box-latch" => Generators.Box(60, 40, 30, "Bits", font, false, true, true, 3, 2),
            "box-slide" => Generators.SlidingBox(60, 40, 30, "Bits", font, false, 2, 1),
            "tray-rows" => Organizers.Tray(Organizers.Plan(200, 150), 40, Organizers.Rows("1x2, 4, 2"), false),
            "photowall" => PhotoWall.Tiles(PhotoWall.Work(MoreMakesTests.Sunset(), Wall(80, 3, 2)), Wall(80, 3, 2)),
            "photowall-120" => PhotoWall.Tiles(PhotoWall.Work(MoreMakesTests.Sunset(), Wall(120, 2, 2)), Wall(120, 2, 2)),
            "clicker" => Clickers.Make(new("FC", 2)),
            _ when what.StartsWith("cutout-") => CutOuts.Make(new(what.Split('-')[1], what.Split('-')[2], "Riley", what.Contains("ball") ? "2026" : "", Colors: what.Contains("bow") ? 1 : 3)).Parts,
            "ornament-family" => Ornaments.Make(new("family", "Riley, Brenna, Grace, Samantha", "2026", "Merry Christmas", "Georgia", 120)).Parts,
            _ when what.StartsWith("ornament-") => Ornaments.Make(new(what[9..], "Riley", "2026", "From Dad")).Parts,
            _ when what.StartsWith("bauble-") => Baubles.Make(new(what[7..].Split('-')[0], what[7..].Split('-')[1], "Riley")).Parts,
            _ when what.StartsWith("keyring-") => Keyrings.Make(new("SAMANTHA", "", "If found call", "555-0100", Shape: what[8..], Background: "flames", Colors: 3)).Parts,
            "bearing-608" => Bearings.Make(Bearings.Sizes[0], 0.2),
            "bearing-turntable" => Bearings.Make(Bearings.Sizes[^1], 0.2),
            _ when what.StartsWith("shape-") => LithophaneShapes.Make(MoreMakesTests.Sunset(), new LithophaneShapes.Spec(what[6..], 90, 100, 0.8, 3)),
            "bolts-socket" => Mechanical.Fasteners("set", "M8", 30, 0.2, 2, "socket", "flange"),
            "bolts-flat" => Mechanical.Fasteners("set", "M8", 30, 0.2, 1, "flat", "square"),
            "bolts-thumb" => Mechanical.Fasteners("set", "M8", 30, 0.2, 1, "thumb", "wing"),
            "holder" => Lithophane.Make((LivePainting(work), Path.Combine(work, "painting-photo.png")).Item2, 185, 0.8, 3, true, holder: true),
            _ => throw new InvalidOperationException("No make called " + what),
        };
        var colors = parts.Max(p => p.Filament);
        var print = await Generators.SliceAsync("Live " + what, parts, machine, Env("FORGECONTROL_CONVERT_PROCESS")!,
            Enumerable.Repeat(Env("FORGECONTROL_CONVERT_FILAMENT")!, colors).ToList(), (Env("FORGECONTROL_CONVERT_HEADS")?.Split(',').Select(int.Parse).Take(colors) ?? Enumerable.Range(0, colors)).ToList(), 4,
            // The painting's bands are whole 0.12 mm layers: the window sets the process and the object to that, as here.
            what == "painting" ? p => { p["layer_height"] = "0.12"; p["initial_layer_print_height"] = "0.2"; }
            : what == "blendcard" ? BlendCard.Process
            : what == "alignment" ? ToolheadAlign.Process
            : what is "puzzle-color" or "colorcard" || what.StartsWith("colorphoto") || what.StartsWith("colorlitho") ? p => { p["layer_height"] = "0.08"; p["initial_layer_print_height"] = "0.2"; if (what.StartsWith("colorlitho") || what == "colorcard") ColorPhoto.BacklitProcess(p); else ColorPhoto.FrontlitProcess(p); }
            : what == "puzzle-gray" ? p => { Generators.LithophaneProcess(p); p["brim_type"] = "no_brim"; }
            : what.StartsWith("photowall") ? PhotoWall.Process : what.StartsWith("shape-") ? Generators.LithophaneProcess
            : what == "holder" ? Generators.LithophaneProcess : what == "vase-thin" ? Vases.SpiralProcess : what is "hook" or "bracket" ? WallHooks.StrongProcess : null,
            null, CancellationToken.None, workRoot: work, nozzles: Env("FORGECONTROL_CONVERT_HF") != null ? Enumerable.Repeat<Nozzle?>(new Nozzle(0.4, true), 4).ToList() : null,
            afterJoin: what == "painting" ? f => Slicer3mf.SetObjectLayerHeight(f, 0.12, 0.2)
                : what == "blendcard" ? f => Slicer3mf.SetObjectLayerHeight(f, BlendCard.Layer, 0.2)
                : what is "puzzle-color" or "colorcard" || what.StartsWith("colorphoto") || what.StartsWith("colorlitho") ? f => ColorPhoto.Finish(f, 0.08) : null);
        var gcode = File.ReadAllText(print.Gcode);
        if (what.StartsWith("colorlitho"))
        {
            // In the print, or said to be missing: never dropped without a word.
            Assert.Equal(print.LeftOut.Count == 0, gcode.Contains("printing object stand"));
            File.AppendAllText(Path.Combine(work, "result.txt"), $"{what} left out:{print.LeftOutNote}\n");
            if (int.Parse(what.Split('-').ElementAtOrDefault(1) ?? "90") < 220) Assert.Empty(print.LeftOut);
        }
        if (what.StartsWith("lightframe"))
        {
            Assert.Empty(print.LeftOut);
            Assert.All(parts, p => Assert.Contains("printing object " + p.Name, gcode));
        }
        if (what == "photowall-120") Assert.Single(print.LeftOut);      // four of these and the prime tower are too much for one plate
        else if (NewKinds.Contains(what) || new[] { "cutout-", "ornament-", "bauble-", "keyring-", "dressed-", "jar-", "plate-", "cookie-", "hook-", "look-" }.Any(what.StartsWith)) Assert.Empty(print.LeftOut);
        if (what == "vase-thin") Assert.Contains("; spiral_mode = 1", gcode);
        if (what == "painting")
        {
            Assert.Contains("; layer_height = 0.12", gcode);
            Assert.Contains("; initial_layer_print_height = 0.2", gcode);
        }
        File.AppendAllText(Path.Combine(work, "result.txt"), $"{what}: {print.Minutes} min, {print.Grams} g, {parts.Sum(p => p.Mesh.Triangles)} triangles, " +
            $"{System.Text.RegularExpressions.Regex.Match(gcode, @"generated by .*").Value.Trim()}, {System.Text.RegularExpressions.Regex.Match(gcode, @"; curr_bed_type.*").Value.Trim()}\n");
        Assert.True(print.Minutes > 1 && print.Grams > (what == "clip" ? 0.2 : 1));
        Assert.DoesNotContain("; enable_support = 1", gcode);   // none of them needs supports
    }

    static readonly string[] NewKinds = ["logo", "logo-screws", "keyring-heart", "namesign", "cookie", "toolbin", "vase", "vase-thin", "planter", "hook", "bracket", "box-latch", "box-slide", "tray-rows",
        "photowall", "photowall-120", "clicker", "bearing-608", "bearing-turntable", "shape-curved", "shape-lamp", "shape-heart", "shape-round", "bolts-socket", "bolts-flat", "bolts-thumb"];

    static PhotoWall.Spec Wall(double tile, int across, int down) => new(tile, across, down, 4,
        [System.Windows.Media.Colors.White, System.Windows.Media.Colors.Black, System.Windows.Media.Colors.OrangeRed, System.Windows.Media.Colors.RoyalBlue]);

    /// <summary>The rainbow as a 12-piece jigsaw puzzle with its tray, in color or as a lithophane.</summary>
    static List<GeneratedPart> LivePuzzle(string work, bool color)
    {
        var photo = Path.Combine(work, "color-photo.png");
        LiveColor(work, false);
        var inks = new ColorPhoto.Spec(100, 0, 0.08, 0.48, new[]
        {
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(0, 168, 224), 1.2),
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(224, 30, 140), 1.2),
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(248, 224, 16), 1.2),
        }, new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(245, 245, 240), 1), false, 0.8, 0.8, false);
        return PhotoPuzzle.Make(new(photo, 0, 100, 12, color ? PhotoPuzzle.Kind.Color : PhotoPuzzle.Kind.Gray, color ? 4 : 3.2, inks, 1));
    }

    /// <summary>A rainbow fading to black, in full color from white, cyan, magenta and yellow, with its stand.</summary>
    static List<GeneratedPart> LiveColor(string work, bool backlit, double size = 90, int turn = 0, bool phone = false)
    {
        var photo = Path.Combine(work, "color-photo.png");
        var (w, h) = phone ? (90, 160) : (120, 80);
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                double hue = x * 6.0 / w, f = hue - Math.Floor(hue), v = 1 - y / (double)h;
                (double r, double g, double b) = ((int)hue) switch { 0 => (1.0, f, 0.0), 1 => (1 - f, 1.0, 0.0), 2 => (0.0, 1.0, f), 3 => (0.0, 1 - f, 1.0), 4 => (f, 0.0, 1.0), _ => (1.0, 0.0, 1 - f) };
                var i = (y * w + x) * 4;
                px[i] = (byte)(b * v * 255); px[i + 1] = (byte)(g * v * 255); px[i + 2] = (byte)(r * v * 255); px[i + 3] = 255;
            }
        ForgeControl.Services.TextMesh.OnSta(() =>
        {
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, w * 4);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var f = File.Create(photo);
            enc.Save(f);
            return true;
        });
        // A real photo is far busier than the sweep of colors above.
        if (Environment.GetEnvironmentVariable("FORGECONTROL_MAKE_PHOTO") is { Length: > 0 } real) File.Copy(real, photo, true);
        double See(int i) => backlit ? ColorPhoto.LitSeeThrough[i] : i == 0 ? 1 : 1.2;
        // Sunlu's cyan, magenta and yellow.
        var cmy = new[]
        {
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(0, 163, 224), See(1)),
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(197, 46, 121), See(2)),
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(255, 241, 63), See(3)),
        };
        var white = new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(245, 245, 240), See(0));
        return ColorPhoto.Make(photo, new ColorPhoto.Spec(size, turn, 0.08, backlit ? 0.8 : 0.48, cmy, white, backlit,
            backlit ? 0.6 : 0.8, backlit ? 3 : 0.8, true));
    }

    /// <summary>A small black-to-white picture in the work folder, painted with three filaments.</summary>
    static List<GeneratedPart> LivePainting(string work)
    {
        var photo = Path.Combine(work, "painting-photo.png");
        const int w = 128, h = 64;
        var px = new byte[w * h * 4];
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var v = (byte)(x * 255 / (w - 1));
                var i = (y * w + x) * 4;
                px[i] = px[i + 1] = px[i + 2] = v;
                px[i + 3] = 255;
            }
        ForgeControl.Services.TextMesh.OnSta(() =>
        {
            var bmp = System.Windows.Media.Imaging.BitmapSource.Create(w, h, 96, 96, System.Windows.Media.PixelFormats.Bgra32, null, px, w * 4);
            var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
            enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
            using var f = File.Create(photo);
            enc.Save(f);
            return true;
        });
        return FilamentPainting.Make(photo, new FilamentPainting.Spec(100, 0.6, 0.12, new[]
        {
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(26, 31, 41), 1),
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(237, 92, 33), 1.5),
            new FilamentPainting.Filament(System.Windows.Media.Color.FromRgb(235, 235, 230), 3),
        }));
    }
}
