using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;

namespace ForgeControl.Tests;

/// <summary>
/// The drawings and "photos" the Make something pictures start from, all drawn here: nobody's photo, logo or character.
/// </summary>
static class MakeArt
{
    static Color C(uint rgb, byte a = 255) => Color.FromArgb(a, (byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    static SolidColorBrush B(uint rgb, byte a = 255) => new(C(rgb, a));
    static Geometry G(string path) => Geometry.Parse(path);
    static Brush Down(params (uint Rgb, double At)[] stops) =>
        new LinearGradientBrush(new GradientStopCollection(stops.Select(s => new GradientStop(C(s.Rgb), s.At))), new Point(0, 0), new Point(0, 1));
    static Brush Glow(uint rgb, byte a) => new RadialGradientBrush(C(rgb, a), C(rgb, 0));

    // The logo's own shapes, as in Assets\Brand.xaml.
    const string FlamePath = "M67,8 C70,30 101,45 101,78 C101,102 84,118 64,118 C44,118 27,102 27,80 C27,63 38,53 44,39 C48,48 52,53 57,54 C53,37 56,20 67,8 Z";
    const string LogoAnvil = "M0,22 C30,13 62,14 96,16 L96,0 L300,0 L300,44 C270,50 244,62 238,84 C234,100 238,112 252,124 C262,132 272,134 280,138 L280,170 L214,170 C204,158 152,158 142,170 L72,170 L72,138 C82,134 96,130 106,122 C118,110 120,98 112,84 C90,66 34,56 0,28 Z";
    const string Letters = "M0,0 H40 V14 H15 V24 H35 V37 H15 V60 H0 Z M61,0 H91 V14 H67 L64,17 V43 L67,46 H91 V60 H61 L49,48 V12 Z";

    static void At(DrawingContext dc, double x, double y, double size, Action draw)
    {
        dc.PushTransform(new TranslateTransform(x, y)); dc.PushTransform(new ScaleTransform(size, size));
        draw();
        dc.Pop(); dc.Pop();
    }

    /// <summary>ForgeControl's logo in dark lines on white paper: a cookie cutter's drawing.</summary>
    internal static PictureColors.Image Badge() => NewToolsTests.Draw(760, 760, dc =>
    {
        Pen Line(double scale) => new(B(0x14181F), 17 / scale) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, 760, 760));
        At(dc, 50, 4, 5.6, () => dc.DrawGeometry(B(0xFF6A2B), Line(5.6), G(FlamePath)));
        At(dc, 135, 118, 4.2, () => dc.DrawGeometry(B(0xFFC04A), Line(4.2), G(FlamePath)));
        At(dc, 45, 330, 2.2, () =>
        {
            dc.DrawGeometry(B(0x7484A6), Line(2.2), G(LogoAnvil));
            At(dc, 119, 22, 1.2, () => dc.DrawGeometry(B(0x14181F), null, G(Letters)));
        });
    });

    /// <summary>ForgeControl's mark in four flat colors: FC glowing in an anvil, in front of the flame.</summary>
    internal static PictureColors.Image Mark(int size = 1280) => NewToolsTests.Draw(size, size, dc =>
    {
        dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, size, size));
        At(dc, 0, 0, size / 128.0, () =>
        {
            dc.DrawRoundedRectangle(B(0x161B27), null, new Rect(2, 2, 124, 124), 30, 30);
            FlatMark(dc);
        });
    });

    static void FlatMark(DrawingContext dc)
    {
        At(dc, 11.48, 2.26, 0.93, () => dc.DrawGeometry(B(0xFF6A2B), null, G(FlamePath)));
        At(dc, 10, 55, 0.35, () =>
        {
            dc.DrawGeometry(B(0x7484A6), null, G(LogoAnvil));
            At(dc, 119, 15, 1.24, () => dc.DrawGeometry(B(0xFFC04A), null, G(Letters)));
        });
    }

    const string AnvilPath = "M 0,17 C 30,9 62,10 104,12 L 104,0 L 300,0 L 300,30 C 268,36 236,46 222,66 C 212,82 214,104 230,118 C 242,127 256,130 266,136 L 266,164 L 206,164 C 196,152 148,152 138,164 L 78,164 L 78,136 C 88,130 104,127 114,118 C 130,104 130,84 118,68 C 92,54 34,46 0,22 Z";

    static void Hammer(DrawingContext dc, double x, double y, double size, double turn, Brush head, Brush handle)
    {
        dc.PushTransform(new TranslateTransform(x, y)); dc.PushTransform(new RotateTransform(turn)); dc.PushTransform(new ScaleTransform(size, size));
        dc.DrawRoundedRectangle(handle, null, new Rect(-9, 0, 18, 190), 7, 7);
        dc.DrawGeometry(head, null, G("M -58,-26 L -50,-30 L -50,-30 L 34,-26 L 66,-10 L 66,2 L 34,16 L -50,22 L -58,18 Z"));
        dc.Pop(); dc.Pop(); dc.Pop();
    }

    static void Sparks(DrawingContext dc, double x, double y, int count, double far, int seed)
    {
        var dice = new Random(seed);
        for (var i = 0; i < count; i++)
        {
            double a = -Math.PI * (0.04 + 0.92 * dice.NextDouble()), d = far * (0.2 + 0.8 * Math.Sqrt(dice.NextDouble())), l = 10 + 26 * dice.NextDouble();
            double px = x + Math.Cos(a) * d, py = y + Math.Sin(a) * d * 0.8;
            dc.DrawLine(new Pen(B(dice.Next(3) == 0 ? 0xFFF6C8u : dice.Next(2) == 0 ? 0xFFC04Au : 0xFF7A2Eu), 3.5 + 4 * dice.NextDouble()) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round },
                new Point(px, py), new Point(px + Math.Cos(a) * l, py + Math.Sin(a) * l * 0.8));
        }
    }

    /// <summary>A smithy: the fire in its brick arch, and a horseshoe glowing on the anvil.</summary>
    internal static void Smithy(DrawingContext dc)
    {
        dc.DrawRectangle(Down((0x1E141E, 0), (0x2E1A1C, 1)), null, All);
        for (var r = 0; r < 16; r++)
            for (var c = -1; c < 14; c++)
                dc.DrawRoundedRectangle(B((r * 7 + c * 5) % 3 == 0 ? 0x4A2C30u : (r * 3 + c) % 2 == 0 ? 0x38242Eu : 0x42282Cu), null, new Rect(c * 100 + r % 2 * 50 + 3, r * 50 + 3, 94, 44), 5, 5);
        dc.DrawEllipse(Glow(0xFF8A2E, 150), null, new Point(640, 430), 660, 520);
        dc.DrawGeometry(B(0x2A1C22), null, G("M 250,720 L 250,380 C 250,40 1030,40 1030,380 L 1030,720 Z"));
        dc.DrawGeometry(Down((0x7A1E12, 0), (0xFF5A1E, 0.55), (0xFFB52E, 1)), null, G("M 296,720 L 296,390 C 296,96 984,96 984,390 L 984,720 Z"));
        foreach (var (x, w, h, rgb) in new[] { (400.0, 150.0, 330.0, 0xFF7A1Eu), (880, 150, 350, 0xFF7A1Eu), (520, 170, 440, 0xFF9A2Eu), (770, 170, 430, 0xFF9A2Eu), (640, 200, 520, 0xFFC04Au), (460, 90, 230, 0xFFD870u), (830, 90, 240, 0xFFD870u), (640, 110, 340, 0xFFF0B0u) })
            dc.DrawGeometry(B(rgb, 235), null, G(FormattableString.Invariant($"M {x - w / 2},720 C {x - w * 0.7},{720 - h * 0.45} {x - w * 0.1},{720 - h * 0.6} {x - w * 0.05},{720 - h} C {x + w * 0.2},{720 - h * 0.72} {x + w * 0.75},{720 - h * 0.4} {x + w / 2},720 Z")));
        dc.DrawRectangle(Down((0x4A3438, 0), (0x2C2028, 1)), null, new Rect(0, 715, 1280, 225));
        dc.DrawEllipse(Glow(0xFFA040, 170), null, new Point(640, 740), 560, 130);
        dc.DrawGeometry(Down((0x8A5230, 0), (0x5A3220, 1)), null, G("M 484,790 L 804,790 L 824,940 L 464,940 Z"));
        dc.PushTransform(new TranslateTransform(385, 560)); dc.PushTransform(new ScaleTransform(1.5, 1.45));
        dc.DrawGeometry(Down((0x9AA6BC, 0), (0x4C566A, 0.35), (0x2E3444, 1)), new Pen(B(0x1C2030), 3), G(AnvilPath));
        dc.DrawRectangle(B(0xFFD9A0), null, new Rect(105, 0, 194, 6));
        dc.Pop(); dc.Pop();
        dc.DrawEllipse(Glow(0xFFE28A, 235), null, new Point(690, 520), 210, 130);
        dc.DrawGeometry(null, new Pen(B(0xFF7A1E), 34) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, G("M 640,540 C 590,430 790,430 740,540"));
        dc.DrawGeometry(null, new Pen(B(0xFFF0B0), 17) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, G("M 640,540 C 590,430 790,430 740,540"));
        Hammer(dc, 905, 330, 1.35, -52, Down((0xC6D0E2, 0), (0x6A768C, 1)), B(0xB9733C));
        Sparks(dc, 690, 505, 90, 560, 4);
    }

    /// <summary>A volcano erupting at dusk over a lake, with an anvil on the shore.</summary>
    internal static void Volcano(DrawingContext dc)
    {
        dc.DrawRectangle(Down((0x0A1230, 0), (0x142A5C, 0.3), (0x7A2A2E, 0.52), (0xFF6A2B, 0.68)), null, All);
        var dice = new Random(5);
        for (var i = 0; i < 60; i++) dc.DrawEllipse(B(0xFFFFFF, (byte)dice.Next(120, 255)), null, new Point(dice.Next(1280), dice.Next(330)), 1.6 + dice.NextDouble() * 2.4, 1.6 + dice.NextDouble() * 2.4);
        // The ash cloud, lit from below.
        foreach (var (x, y, r) in new[] { (640.0, 170.0, 120.0), (520, 120, 105), (770, 110, 120), (420, 70, 90), (890, 60, 105), (640, 50, 140), (310, 30, 80), (1000, 20, 90) })
        {
            dc.DrawEllipse(B(0x20263A), null, new Point(x, y), r, r * 0.72);
            dc.DrawEllipse(Glow(0xFF7A3A, 150), null, new Point(x, y + r * 0.4), r * 0.95, r * 0.6);
        }
        dc.DrawEllipse(Glow(0xFFB03A, 240), null, new Point(640, 300), 420, 330);
        // The fountain, and what it throws.
        foreach (var (w, h, rgb) in new[] { (150.0, 270.0, 0xFF5A1Eu), (100, 230, 0xFF9A2Eu), (54, 185, 0xFFE68Au) })
            dc.DrawGeometry(B(rgb), null, G(FormattableString.Invariant($"M {640 - w * 0.32},385 C {640 - w * 0.4},{385 - h * 0.5} {640 - w * 1.1},{385 - h * 0.7} {640 - w * 0.75},{385 - h * 0.86} C {640 - w * 0.4},{385 - h * 0.9} {640 - w * 0.2},{385 - h * 0.7} 640,{385 - h} C {640 + w * 0.2},{385 - h * 0.7} {640 + w * 0.4},{385 - h * 0.9} {640 + w * 0.75},{385 - h * 0.86} C {640 + w * 1.1},{385 - h * 0.7} {640 + w * 0.4},{385 - h * 0.5} {640 + w * 0.32},385 Z")));
        Sparks(dc, 640, 330, 70, 400, 21);
        dc.DrawGeometry(Down((0x2C3A5E, 0), (0x4A3A4C, 1)), null, G("M 0,610 L 140,500 L 270,590 L 380,540 L 520,660 L 760,660 L 900,530 L 1010,600 L 1140,480 L 1280,590 L 1280,760 L 0,760 Z"));
        dc.DrawGeometry(Down((0x3A3E4C, 0), (0x161A26, 1)), null, G("M 552,378 C 600,396 680,396 728,378 C 770,520 890,650 1060,745 L 220,745 C 390,650 510,520 552,378 Z"));
        dc.DrawGeometry(B(0x565C6E), null, G("M 552,378 C 510,520 390,650 220,745 L 400,745 C 470,640 560,540 590,392 Z"));
        // Lava, with a hot middle.
        foreach (var (rgb, thick) in new[] { (0xFF4A1Eu, 30.0), (0xFF9A2Eu, 17), (0xFFE68Au, 7) })
            foreach (var river in new[] { "M 640,388 C 632,470 690,510 668,580 C 652,640 700,680 716,742", "M 596,388 C 588,450 540,500 536,560 C 530,620 470,660 452,742", "M 690,386 C 712,450 760,500 790,560 C 815,610 850,660 900,700" })
                dc.DrawGeometry(null, new Pen(B(rgb), thick) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, G(river));
        dc.DrawRectangle(Down((0x7A2E2A, 0), (0x1C2C58, 0.4), (0x0C1430, 1)), null, new Rect(0, 738, 1280, 202));
        for (var i = 0; i < 8; i++) dc.DrawRoundedRectangle(B(i % 2 == 0 ? 0xFF9A3Eu : 0xFFD070u, 220), null, new Rect(640 - 150 + i * 9 + i % 3 * 26, 752 + i * 19, 290 - i * 22 - i % 2 * 50, 7), 3, 3);
        for (var i = 0; i < 6; i++) Pine(dc, 24 + i * 58, 880 - i % 2 * 26, 300 - i * 34, B(0x0A1020));
        dc.DrawGeometry(B(0x0A1020), null, G("M 0,860 C 130,830 300,850 420,940 L 0,940 Z M 1280,830 C 1150,800 960,840 830,940 L 1280,940 Z"));
        dc.PushTransform(new TranslateTransform(905, 665)); dc.PushTransform(new ScaleTransform(1.1, 1.15));
        dc.DrawGeometry(Down((0xC2CCE0, 0), (0x66738F, 0.4), (0x343E54, 1)), new Pen(B(0x0E1226), 7) { LineJoin = PenLineJoin.Round }, G(AnvilPath));
        dc.DrawRectangle(B(0xFFB060), null, new Rect(107, 3, 190, 9));
        dc.Pop(); dc.Pop();
    }

    /// <summary>Writes a drawing where a maker can read it as a photo.</summary>
    internal static string File(string folder, string name, Action<DrawingContext> draw, int w = 1280, int h = 940)
    {
        var img = NewToolsTests.Draw(w, h, dc => { dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h))); dc.PushTransform(new ScaleTransform(w / 1280.0, h / 940.0)); draw(dc); dc.Pop(); dc.Pop(); });
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, name);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(BitmapSource.Create(img.Width, img.Height, 96, 96, PixelFormats.Bgra32, null, img.Bgra, img.Width * 4)));
        using var fs = System.IO.File.Create(path);
        enc.Save(fs);
        return path;
    }

    static readonly Rect All = new(0, 0, 1280, 940);

    /// <summary>Hot-air balloons over misty mountains and a lake, at sunrise.</summary>
    internal static void Balloons(DrawingContext dc)
    {
        dc.DrawRectangle(Down((0x0A1638, 0), (0x1C3A78, 0.3), (0xC8502C, 0.56), (0xFF8A3A, 0.68)), null, All);
        dc.DrawEllipse(Glow(0xFFC04A, 230), null, new Point(900, 560), 420, 330);
        dc.DrawEllipse(B(0xFFF6D8), null, new Point(900, 560), 56, 56);
        dc.DrawGeometry(Down((0x44567E, 0), (0x8A5A54, 1)), null, G("M 0,560 L 130,470 L 240,540 L 380,420 L 520,545 L 640,480 L 780,580 L 960,500 L 1100,560 L 1280,470 L 1280,760 L 0,760 Z"));
        dc.DrawGeometry(Down((0x1C2A50, 0), (0x303C5C, 1)), null, G("M 0,640 L 170,560 L 330,650 L 470,590 L 660,680 L 900,640 L 1080,590 L 1280,660 L 1280,780 L 0,780 Z"));
        dc.DrawRectangle(Down((0xE8703A, 0), (0x1E3A70, 0.5), (0x0C1A3C, 1)), null, new Rect(0, 735, 1280, 205));
        for (var i = 0; i < 9; i++) dc.DrawRoundedRectangle(B(0xFFE9B0, 170), null, new Rect(900 - 60 - i * 7 + i % 2 * 24, 752 + i * 19, 120 + i * 14 - i % 3 * 22, 6), 3, 3);
        dc.DrawGeometry(B(0x17324A), null, G("M 0,770 C 120,740 260,770 380,800 C 300,830 160,850 0,850 Z M 1280,800 C 1180,790 1080,820 1010,850 C 1100,880 1200,890 1280,890 Z"));
        for (var i = 0; i < 9; i++) Pine(dc, 14 + i * 38, 800 - 6 * (i % 3), 74 - i * 4 + i % 2 * 16, B(0x122A3E));
        for (var i = 0; i < 6; i++) Pine(dc, 1262 - i * 38, 850 + 4 * (i % 3), 80 - i * 7 + i % 2 * 14, B(0x122A3E));
        Balloon(dc, 430, 280, 200, [0xFF6A2B, 0x1B2233], true);
        Balloon(dc, 850, 215, 118, [0xB9C4D8, 0x3A4256]);
        Balloon(dc, 1110, 380, 82, [0xF03A22, 0x1B2233]);
        Balloon(dc, 140, 500, 54, [0xFFB53A, 0x3A4256]);
    }

    static void Balloon(DrawingContext dc, double x, double y, double r, uint[] colors, bool mark = false)
    {
        dc.PushTransform(new TranslateTransform(x, y));
        dc.PushTransform(new ScaleTransform(r, r));
        var skin = G("M -1,0 A 1,1 0 0 1 1,0 C 1,0.55 0.4,0.95 0.24,1.28 L -0.24,1.28 C -0.4,0.95 -1,0.55 -1,0 Z");
        dc.PushClip(skin);
        double[] wide = [1.02, 0.86, 0.62, 0.33, 0.11];
        for (var i = 0; i < wide.Length; i++)
        {
            var k = wide[i];
            dc.PushTransform(new ScaleTransform(k, 1));
            dc.DrawGeometry(B(colors[i % colors.Length]), null, skin);
            dc.Pop();
        }
        if (mark)
        {
            dc.DrawEllipse(B(0x161B27), new Pen(B(0xFFC04A), 0.05), new Point(0, -0.05), 0.56, 0.56);
            At(dc, -0.5, -0.56, 0.0078, () => FlatMark(dc));
        }
        dc.DrawRectangle(new LinearGradientBrush(C(0xFFFFFF, 60), C(0x101038, 130), new Point(0.85, 0.1), new Point(0.02, 0.8)), null, new Rect(-1.1, -1.1, 2.2, 2.6));
        dc.Pop();
        var rope = new Pen(B(0x3A2A22), 0.022);
        foreach (var s in new[] { -1, 1 }) dc.DrawLine(rope, new Point(s * 0.21, 1.28), new Point(s * 0.13, 1.56));
        dc.DrawEllipse(B(0xFFE28A), null, new Point(0, 1.36), 0.05, 0.09);
        dc.DrawRoundedRectangle(B(0x7A4A28), null, new Rect(-0.16, 1.54, 0.32, 0.22), 0.04, 0.04);
        dc.DrawRectangle(B(0xB97A44), null, new Rect(-0.17, 1.53, 0.34, 0.05));
        dc.Pop();
        dc.Pop();
    }

    static void Pine(DrawingContext dc, double x, double foot, double high, Brush b, Brush? snow = null)
    {
        for (var i = 0; i < 4; i++)
        {
            double top = foot - high + high * 0.2 * i, low = top + high * 0.36, wide = high * (0.13 + 0.07 * i);
            dc.DrawGeometry(b, null, G(FormattableString.Invariant($"M {x},{top} L {x + wide},{low} L {x - wide},{low} Z")));
            if (snow != null) dc.DrawGeometry(snow, null, G(FormattableString.Invariant($"M {x},{top} L {x + wide * 0.5},{top + (low - top) * 0.5} L {x + wide * 0.1},{top + (low - top) * 0.38} L {x - wide * 0.5},{top + (low - top) * 0.5} Z")));
        }
        dc.DrawRectangle(b, null, new Rect(x - high * 0.03, foot - high * 0.06, high * 0.06, high * 0.1));
    }

    /// <summary>A huge full moon over a cabin in the pines, its windows lit: made to glow.</summary>
    internal static void Moon(DrawingContext dc)
    {
        dc.DrawRectangle(Down((0x3A3A3A, 0), (0x707070, 0.8)), null, All);
        dc.DrawEllipse(Glow(0xFFFFFF, 200), null, new Point(660, 410), 620, 560);
        dc.DrawEllipse(B(0xFFFFFF), null, new Point(660, 410), 330, 330);
        dc.PushClip(new EllipseGeometry(new Point(660, 410), 330, 330));
        foreach (var (x, y, a, b) in new[] { (540.0, 300.0, 120.0, 90.0), (690, 240, 90, 64), (600, 440, 90, 70), (800, 330, 64, 80), (740, 500, 110, 60), (470, 420, 46, 60) }) dc.DrawEllipse(Glow(0xB0B0B0, 170), null, new Point(x, y), a * 1.3, b * 1.3);
        var dice = new Random(11);
        for (var i = 0; i < 26; i++)
        {
            double x = 660 + (dice.NextDouble() - 0.5) * 600, y = 410 + (dice.NextDouble() - 0.5) * 600, r = 6 + dice.NextDouble() * 20;
            dc.DrawEllipse(B(0xB4B4B4, 150), new Pen(B(0xFFFFFF, 200), 3), new Point(x, y), r, r * 0.92);
        }
        dc.Pop();
        dc.DrawGeometry(B(0x4C4C4C), null, G("M 0,690 C 200,620 360,700 560,660 C 800,610 1000,690 1280,620 L 1280,940 L 0,940 Z"));
        for (var i = 0; i < 12; i++) if (i is < 4 or > 8) Pine(dc, 30 + i * 112, 740, 220 + i * 53 % 90, B(0x363636));
        dc.DrawGeometry(B(0x101010), null, G("M 0,820 C 240,740 420,790 640,745 C 860,705 1060,800 1280,770 L 1280,940 L 0,940 Z"));
        // The cabin: a curl of smoke across the moon, snow on the roof, light in the windows.
        dc.DrawGeometry(null, new Pen(B(0x707070), 13) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, G("M 735,505 C 700,470 780,440 745,395 C 715,355 790,335 770,290"));
        dc.DrawRectangle(B(0x161616), null, new Rect(712, 535, 46, 130));
        dc.DrawRectangle(B(0xE0E0E0), null, new Rect(704, 524, 62, 16));
        dc.DrawRectangle(B(0x1C1C1C), null, new Rect(470, 690, 350, 160));
        for (var i = 1; i < 6; i++) dc.DrawRectangle(B(0x0A0A0A), null, new Rect(470, 690 + i * 26, 350, 4));
        dc.DrawGeometry(B(0xDADADA), null, G("M 430,705 L 545,590 L 750,590 L 860,705 Z"));
        dc.DrawGeometry(B(0x8E8E8E), null, G("M 430,705 L 860,705 L 860,716 L 430,716 Z"));
        dc.DrawEllipse(Glow(0xFFFFFF, 150), null, new Point(645, 850), 300, 70);
        foreach (var x in new[] { 505.0, 722 })
        {
            dc.DrawRectangle(B(0xFFFFFF), null, new Rect(x, 742, 66, 58));
            dc.DrawRectangle(B(0x181818), null, new Rect(x + 30, 742, 6, 58));
            dc.DrawRectangle(B(0x181818), null, new Rect(x, 768, 66, 6));
        }
        dc.DrawRoundedRectangle(B(0xF0F0F0), null, new Rect(612, 738, 66, 112), 5, 5);
        dc.DrawRectangle(B(0x3A3A3A), null, new Rect(620, 746, 50, 104));
        dc.DrawGeometry(B(0xD0D0D0), null, G("M 600,850 L 690,850 L 780,940 L 520,940 Z"));
        Pine(dc, 130, 900, 420, B(0x0A0A0A)); Pine(dc, 1160, 910, 470, B(0x0A0A0A)); Pine(dc, 270, 900, 260, B(0x141414)); Pine(dc, 1020, 900, 250, B(0x141414));
    }

    /// <summary>An anvil and hammer in front of a striped, red-hot sun, in a few flat colors.</summary>
    internal static void AnvilSun(DrawingContext dc)
    {
        dc.DrawRectangle(Down((0x141926, 0), (0x5A1626, 0.4), (0xD8342E, 0.68), (0xFF6A2B, 0.8)), null, All);
        dc.DrawEllipse(Down((0xFFE08A, 0), (0xFFC04A, 0.45), (0xFF6A2B, 1)), null, new Point(640, 440), 350, 350);
        for (var i = 0; i < 5; i++) dc.DrawRectangle(B(0xC82E30), null, new Rect(250, 560 + i * 40, 780, 7 + i * 4));
        dc.DrawRectangle(B(0x141926), null, new Rect(0, 770, 1280, 170));
        for (var i = 0; i < 4; i++) dc.DrawRoundedRectangle(B(i < 2 ? 0xFFC04Au : 0xFF6A2Bu), null, new Rect(640 - 330 + i * 46, 802 + i * 32, 660 - i * 92, 10), 5, 5);
        dc.PushTransform(new TranslateTransform(318, 470)); dc.PushTransform(new ScaleTransform(1.95, 1.86));
        dc.DrawGeometry(B(0x141926), null, G(AnvilPath));
        dc.Pop(); dc.Pop();
        Hammer(dc, 770, 270, 1.7, 48, B(0x141926), B(0x141926));
    }

}
