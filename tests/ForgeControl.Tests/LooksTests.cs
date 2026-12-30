using System.IO;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;
using static ForgeControl.Tests.NewMakersTests;

namespace ForgeControl.Tests;

/// <summary>The finishes, and the boxes, jars, plates, QR cards and cookies that wear them.</summary>
public class LooksTests
{
    static readonly Color Dark = Color.FromRgb(0x24, 0x28, 0x30), Light = Color.FromRgb(0xE8, 0xE8, 0xE4), Orange = Color.FromRgb(0xF0, 0x6A, 0x20);

    static void Shot(string name, List<GeneratedPart> parts, params Color[] colors)
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_TOOL_SHOTS") is not { Length: > 0 } folder) return;
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), Generators.Preview(parts, colors.Length > 0 ? colors : [Dark, Light, Orange, Orange]));
    }

    [Theory]
    [InlineData("diamond"), InlineData("honeycomb"), InlineData("stripes"), InlineData("carbon"), InlineData("contour"), InlineData("flames")]
    public void A_finish_wrapped_round_something_meets_itself(string kind)
    {
        const double round = 233;
        var g = new Field.Grid(-20, 0, 1400, 200, 0.2);
        var f = Finishes.On(g, kind, (0, 0, round, 40), 0, 1, round);
        var most = 0.0;
        for (var y = 2.0; y < 38; y += 0.7) for (var x = 0.0; x < 6; x += 0.4) most = Math.Max(most, Math.Abs(f.At(x, y) - f.At(x + round, y)));
        Assert.True(most < 0.25, $"{kind}: {most:0.00} mm apart where it meets");
        // And there is some of it, but not everywhere.
        Assert.InRange(f.V.Count(v => v > 0) / (double)f.V.Length, 0.15, 0.85);
    }

    [Theory]
    [InlineData("drop", "flames", 3), InlineData("drop", "contour", 1), InlineData("hinge", "honeycomb", 2), InlineData("hinge", "diamond", 1), InlineData("latch", "diamond", 3), InlineData("slide", "carbon", 2), InlineData("slide", "stripes", 1), InlineData("drop", "plain", 2)]
    public void A_box_has_its_finish_and_its_words_and_its_inside_stays_free(string lid, string finish, int colors)
    {
        var parts = Boxes.Box(new(Label: "NOZZLES", LidWords: "0.4 mm", Lid: lid, Finish: finish, Across: 2, Colors: colors));
        Shot($"box-{lid}-{finish}-{colors}", Boxes.ToShow(parts));
        foreach (var p in parts) Closed(p.Mesh);
        Assert.Equal(["box", "lid"], parts.Select(p => p.Group).Distinct().Order());
        Assert.Equal(finish == "plain" ? 2 : colors, parts.Select(p => p.Filament).Distinct().Count());
        // Everything on the sides is on the outside, and nothing goes under the bed.
        double wall = lid == "slide" ? 3.4 : 2;
        Assert.DoesNotContain(parts.Where(p => p.Group == "box" && p.Name != "box").SelectMany(p => p.Mesh.Faces).SelectMany(f => f), v => v.X > wall && v.X < wall + 60 && v.Y > wall && v.Y < wall + 40);
        Assert.Equal(0, parts.Min(p => Box(p.Mesh).Z0), 3);
        if (lid != "slide" && colors > 1) Assert.Contains(parts.Where(p => p.Group == "lid" && p.Filament == 2), p => Math.Abs(Box(p.Mesh).Z0) < 1e-6);
    }

    [Fact]
    public void The_drop_in_lids_lip_fits_inside_the_walls()
    {
        var parts = Boxes.Box(new(Finish: "plain", Colors: 1));
        var lip = parts.Single(p => p.Group == "lid").Mesh.Faces.SelectMany(f => f).Where(v => v.Z > 4).ToList();
        Assert.InRange(lip.Max(v => v.X) - lip.Min(v => v.X), 58.8, 59.6);
        Assert.InRange(lip.Max(v => v.Y) - lip.Min(v => v.Y), 38.8, 39.6);
        Assert.Equal(64, Box(parts[0].Mesh).X1 - Box(parts[0].Mesh).X0, 1);
    }

    [Theory]
    [InlineData("flames", 3), InlineData("honeycomb", 2), InlineData("contour", 2), InlineData("diamond", 1), InlineData("plain", 2)]
    public void A_jar_wears_its_finish_all_the_way_round(string finish, int colors)
    {
        var parts = Boxes.Jar(new(Label: "SCREWS", LidWords: "M3", Finish: finish, Colors: colors));
        Shot($"jar-{finish}-{colors}", Boxes.ToShow(parts));
        foreach (var p in parts) Closed(p.Mesh);
        Assert.Equal(["jar", "lid"], parts.Select(p => p.Group).Distinct().Order());
        if (colors == 1) { Assert.All(parts, p => Assert.Equal(1, p.Filament)); Assert.Equal(37.6 * 2, Box(parts[0].Mesh).X1 - Box(parts[0].Mesh).X0, 0.3); return; }
        // On the outside only, and the lid still has room to turn.
        var art = parts.Where(p => p.Group == "jar" && p.Name != "jar").SelectMany(p => p.Mesh.Faces).SelectMany(f => f).ToList();
        Assert.All(art, v => { Assert.InRange(Math.Sqrt(v.X * v.X + v.Y * v.Y), 36.5, 37.7); Assert.InRange(v.Z, 3, 64); });
        Assert.True(art.Max(v => v.Y) > 36 && art.Min(v => v.Y) < -36);
    }

    [Theory]
    [InlineData("bar", "diamond", 3, true, Signs.Back.Screws), InlineData("bar", "flames", 2, true, Signs.Back.Plain), InlineData("motel", "carbon", 3, false, Signs.Back.BigMagnets), InlineData("dogtag", "contour", 3, false, Signs.Back.Plain), InlineData("shield", "honeycomb", 3, false, Signs.Back.SmallMagnets), InlineData("bar", "stripes", 1, true, Signs.Back.Screws)]
    public void A_name_plate_is_solid_with_bolts_and_a_back(string shape, string ground, int colors, bool foot, Signs.Back back)
    {
        var made = Keyrings.Make(new("SAMANTHA", "Workshop", Cap: 16, Shape: shape, Loop: "none", Background: ground, Colors: colors, Thick: 4, Bolts: true, Behind: back, Foot: foot));
        Shot($"plate-{shape}-{ground}-{colors}", made.Parts);
        foreach (var p in made.Parts) Closed(p.Mesh);
        Assert.Equal(foot, made.Parts.Any(p => p.Group == "foot"));
        if (foot) StandsInItsFoot(made.Parts, $"plate-{shape}-{ground}-{colors}");
        Assert.Equal(back != Signs.Back.Plain, made.Note.Length > 0);
        Assert.InRange(made.Wide, 90, 240);
    }

    /// <summary>In the preview it sits on the floor of the slot, clear of the stand on both sides, facing the front.</summary>
    static void StandsInItsFoot(List<GeneratedPart> parts, string name)
    {
        var shown = Signs.Standing(parts);
        Shot(name + "-standing", shown);
        List<(float X, float Y, float Z)> Of(bool foot) => shown.Where(p => p.Name == "foot" == foot).SelectMany(p => p.Mesh.Faces).SelectMany(f => f).ToList();
        var (sign, stand) = (Of(false), Of(true));
        Assert.InRange(sign.Min(v => v.Z), 2.4, 3.6);
        Assert.Equal(0, stand.Min(v => v.Z), 2);
        // Its middle is well inside the stand, so it doesn't tip over backward.
        Assert.InRange((sign.Min(v => v.Y) + sign.Max(v => v.Y)) / 2, stand.Min(v => v.Y) + 8, stand.Max(v => v.Y) - 8);
        foreach (var p in shown) Closed(p.Mesh);
        // The slot is a little wider than the plate, measured square to its lean.
        double thick = parts.Where(p => p.Group != "foot").SelectMany(p => p.Mesh.Faces).SelectMany(f => f).Max(v => (double)v.Z);
        double lip = stand.Where(v => Math.Abs(v.Z - 7.5) < 0.01).Max(v => (double)v.Y), rest = stand.Where(v => Math.Abs(v.Z - 17) < 0.01).Min(v => (double)v.Y);
        var across = (rest - lip - (17 - 7.5) * Math.Tan(14 * Math.PI / 180)) * Math.Cos(14 * Math.PI / 180);
        Assert.InRange(across, 4.3, thick + 0.5);
    }

    [Fact]
    public void A_qr_card_carries_its_code_square_for_square()
    {
        const string link = "https://example.com";
        var card = new QrSigns.Card(link, "Scan me", "Table 4", false, "Segoe UI", 90, true);
        var parts = QrSigns.Make(card);
        Shot("qr-link", parts, Light, Dark);
        Shot("qr-wifi", QrSigns.Make(new(QrCode.WiFi("Forge", "hot anvil 42"), "Scan for Wi-Fi", "Forge guest network", true, "Segoe UI", 90)), Light, Dark);
        foreach (var p in parts) Closed(p.Mesh);
        Assert.Equal(Box(parts[0].Mesh).Z1, Box(parts[1].Mesh).Z0, 3);
        Assert.Equal(90, Box(parts[0].Mesh).X1 - Box(parts[0].Mesh).X0, 1);

        // From above, in black on white: every square is what the code says, and a scanner's white border goes round it.
        var png = new System.Windows.Media.Imaging.PngBitmapDecoder(new MemoryStream(QrSigns.CardPicture(card, Colors.White, Colors.Black)), 0, System.Windows.Media.Imaging.BitmapCacheOption.OnLoad).Frames[0];
        var px = new byte[png.PixelWidth * png.PixelHeight * 4];
        new System.Windows.Media.Imaging.FormatConvertedBitmap(png, PixelFormats.Bgra32, null, 0).CopyPixels(px, png.PixelWidth * 4, 0);
        var code = QrCode.Make(link);
        int n = code.GetLength(0);
        double dot = png.PixelWidth / 90.0, side = 90 - 2 * 90 * 0.065, cell = side / (n + 8), left = 90 * 0.065, top = 90 * 0.02 + 90 * 0.185;
        for (var r = -3; r < n + 3; r++)
            for (var c = -3; c < n + 3; c++)
            {
                int x = (int)((left + (c + 4.5) * cell) * dot), y = (int)((top + (r + 4.5) * cell) * dot);
                Assert.Equal(r >= 0 && c >= 0 && r < n && c < n && code[r, c], px[(y * png.PixelWidth + x) * 4] < 128);
            }
        Assert.Contains("too small", Assert.Throws<InvalidOperationException>(() => QrSigns.Make(card with { Holds = new string('x', 400), Wide = 50 })).Message);
    }

    public static TheoryData<string> Cookies() => new(OrnamentArt.Cookies.Select(c => c.Tag));

    [Theory, MemberData(nameof(Cookies))]
    public void Every_cookie_has_a_cutter_a_stamp_and_a_handle(string shape)
    {
        var (parts, note) = CookieCutters.Make(OrnamentArt.Cookie(shape), new(90, Soft: 1));
        Shot("cookie-" + shape, parts, Orange);
        Assert.Equal(["cookie cutter", "stamp", "stamp handle"], parts.Select(p => p.Name));
        foreach (var p in parts) Closed(p.Mesh);
        Assert.Contains("90", note);

        // The handle goes in the middle of the stamp's back, and the preview shows it there.
        double sx = 0, sy = 0, all = 0;
        foreach (var t in parts[1].Mesh.Faces.Where(t => t.All(v => Math.Abs(v.Z - 2.8) < 0.01)))
        {
            var a = -((t[1].X - t[0].X) * (double)(t[2].Y - t[0].Y) - (t[1].Y - t[0].Y) * (double)(t[2].X - t[0].X)) / 2;
            if (a <= 0) continue;
            (sx, sy, all) = (sx + a * (t[0].X + t[1].X + t[2].X) / 3, sy + a * (t[0].Y + t[1].Y + t[2].Y) / 3, all + a);
        }
        var (x, y) = CookieCutters.Socket(parts[1].Mesh);
        Assert.True(Math.Sqrt(Math.Pow(x - sx / all, 2) + Math.Pow(y - sy / all, 2)) < 6, $"{shape}: the handle is {x - sx / all:0.0}, {y - sy / all:0.0} mm off the middle");
        var shown = CookieCutters.ToShow(parts);
        Shot("cookie-" + shape + "-shown", shown, Orange);
        var (back, knob) = (Box(shown[^2].Mesh), Box(shown[^1].Mesh));
        Assert.Equal((x, Box(parts[1].Mesh).Y0 + Box(parts[1].Mesh).Y1 - y), ((knob.X0 + knob.X1) / 2, (knob.Y0 + knob.Y1) / 2), (a, b) => Math.Abs(a.Item1 - b.Item1) < 0.1 && Math.Abs(a.Item2 - b.Item2) < 0.1);
        Assert.InRange(knob.Z0, back.Z1 - 2.8, back.Z1);   // the peg is in the socket, not through its floor
    }

    [Fact]
    public void A_handle_goes_on_the_balance_point_and_not_on_the_widest_spot()
    {
        // A long bar with a big disc at one end; and a ring open on one side, whose middle is in the gap.
        var g = Field.Grid.Around(-60, -40, 60, 40, 0.25);
        var bar = Field.Of(g, (x, y) => Math.Max(Field.Rect(0, 0, 110, 22, 3)(x, y), Field.Disc(-38, 0, 18)(x, y)));
        var (bx, by) = CookieCutters.Middle(bar, 8);
        Assert.InRange(bx, -12, -3);
        Assert.Equal(0, by, 0.2);
        var open = Field.Of(g, (x, y) => Math.Min(Field.Disc(0, 0, 36)(x, y), Math.Max(-Field.Disc(0, 0, 14)(x, y), -100))).Cut(Field.Of(g, Field.Rect(30, 0, 60, 20, 1)));
        var (ox, oy) = CookieCutters.Middle(open, 8);
        Assert.True(open.At(ox, oy) >= 7.9);
        Assert.True(ox < 0 && Math.Sqrt(ox * ox + oy * oy) < 24);
    }
}
