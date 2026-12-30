using System.Windows.Media;

namespace ForgeControl.Services;

/// <summary>Cookies ForgeControl draws itself: an outline to cut, and the lines a stamp presses into it.</summary>
public static partial class OrnamentArt
{
    public static readonly (string Text, string Tag)[] Cookies =
        [("Christmas tree", "tree"), ("Snowman", "snowman"), ("Stocking", "stocking"), ("Snowflake", "snowflake"), ("Old truck with a tree", "truck"), ("Pumpkin", "pumpkin"), ("Ghost", "ghost"),
         ("Easter egg", "egg"), ("Football", "football"), ("Fish", "fish"), ("Hammer", "hammer")];

    /// <summary>The cookie, as a picture with a light shape and dark lines.</summary>
    public static PictureShapes.Areas Cookie(string shape) => TextMesh.OnSta(() =>
    {
        const double w = 1.9;                       // a line, in units: about 1.5 mm on an 80 mm cookie
        var g = Field.Grid.Around(-56, -56, 56, 56, 0.16, 0);
        var (outline, lines) = Drawn(shape, w);
        bool[] on = Mask(outline, null, g, 1), ink = Mask(All(lines), null, g, 1);
        return new PictureShapes.Areas(g.W, g.H, on.Select((v, i) => !v ? -1 : ink[i] ? 1 : 0).ToArray(), [new(0xF0, 0xD8, 0xA8), new(0x20, 0x18, 0x10)], on.Select((v, i) => (byte)(v && ink[i] ? 20 : 230)).ToArray());
    });

    static Geometry Smile(double x, double y, double wide, double deep, double w) => Line(w, [.. Curve(false, (x - wide, y), (x - wide * 0.5, y - deep * 0.8), (x, y - deep), (x + wide * 0.5, y - deep * 0.8), (x + wide, y))]);

    static (Geometry Outline, Geometry[] Lines) Drawn(string shape, double w)
    {
        switch (shape)
        {
            case "tree":
            {
                Geometry Tier(double top, double bottom, double wide) => Poly([.. Curve(false, (0, top), (wide * 0.2, (top + bottom) / 2 + 1), (wide / 2, bottom + 2)), .. Curve(false, (wide / 2, bottom + 2), (wide * 0.3, bottom - 2.4), (0, bottom - 4), (-wide * 0.3, bottom - 2.4), (-wide / 2, bottom + 2)),
                    .. Curve(false, (-wide / 2, bottom + 2), (-wide * 0.2, (top + bottom) / 2 + 1), (0, top))]);
                var outline = Joined(Tier(46, 14, 42), Tier(28, -10, 60), Tier(8, -36, 78), Box(-8, -48, 8, -34, 2), Rays(0, 44, 10, 5.4, 5));
                Geometry Swag(double y, double wide) => Line(w, [.. Curve(false, (-wide, y + 3), (-wide * 0.4, y - 2.6), (wide * 0.3, y - 1.4), (wide, y + 4))]);
                return (outline, [Swag(13, 14), Swag(-9, 21), Swag(-29, 29), Disc(-4, 21, 2.4), Disc(8, 4, 2.4), Disc(-9, 1, 2.4), Disc(-17, -18, 2.4), Disc(1, -20, 2.4), Disc(18, -17, 2.4), Line(w, (-6, -37.6), (6, -37.6)), Rays(0, 44, 5.4, 2.6, 5)]);
            }
            case "snowman":
                return (Joined(Disc(0, -26, 24), Disc(0, 6, 18), Disc(0, 28, 13), Box(-11, 34, 11, 50, 1.5), Box(-17, 33, 17, 39, 2)),
                    [Line(w, (-15, 36.4), (15, 36.4)), Box(-9, 40, 9, 42.4), Disc(-4.6, 30, 1.7), Disc(4.6, 30, 1.7), Poly((-1, 27.6), (-1, 24.6), (9, 25)), Smile(0, 22.4, 6, 2.6, w * 0.8), Line(3.2, [.. Curve(false, (-11, 17.6), (0, 14.4), (11, 17.6))]), Line(3, (7, 16), (10, 4)),
                     Disc(0, 5, 2), Disc(0, -3, 2), Disc(0, -17, 2.1), Disc(0, -26, 2.1)]);
            case "stocking":
            {
                var sock = Path("M -14,20 L 26,20 L 26,-12 C 26,-20 21,-24 14,-28 L -10,-42 C -22,-49 -36,-46 -39,-36 C -41,-27 -36,-22 -28,-19 L -19,-14 C -15,-11 -14,-8 -14,-4 Z");
                return (Joined(sock, Box(-21, 18, 33, 40, 5)), [Line(w, (-19, 20.6), (31, 20.6)), Flake(6, 1, 9, w * 0.9), Line(w, [.. Curve(false, (24, -8), (12, -11), (9, -26))]), Line(w, [.. Curve(false, (-26, -20), (-21, -30), (-20, -44))]),
                    .. Enumerable.Range(0, 5).Select(i => Disc(-13 + i * 9.4, 30, 2.4)), Disc(-6, -24, 1.8), Disc(0, -31, 1.8)]);
            }
            case "snowflake":
            {
                var arms = Enumerable.Range(0, 6).Select(i => i * 60.0);
                var arm = Joined(Line(15, (0, 0), (0, 41)), Line(11, (0, 25), (11, 32)), Line(11, (0, 25), (-11, 32)));
                return (Joined([Disc(0, 0, 24), .. arms.Select(a => Placed(arm, 0, 0, 1, a))]), [Flake(0, 0, 43, w), Rays(0, 0, 9, 5, 6)]);
            }
            case "truck":
            {
                var body = Path("M -46,-24 L -46,-13 C -46,-6 -43,-3 -36,-2.4 L -20,-1 C -17,0 -16,2 -14.4,6 C -12,14 -10,17.4 -3,17.4 L 6,17.4 C 11,17.4 13,15 13,10 L 13,-2 L 46,-2 L 46,-24 Z");
                var tree = Joined(Poly((29, 44), (41, 24), (17, 24)), Poly((29, 36), (44, 11), (14, 11)), Poly((29, 26), (46, -4), (13, -4)));
                return (Joined(body, Disc(-28, -24, 10.6), Disc(27, -24, 10.6), tree, Box(8, -6, 24, 13)), [Ring(-28, -24, 7.4, w), Ring(27, -24, 7.4, w), Disc(-28, -24, 2.2), Disc(27, -24, 2.2), Line(w, (13, -2.4), (45, -2.4)), Line(w, (13, -2.4), (13, 9)),
                    Less(Path("M -11,2 C -9,10 -7,13.4 -3,13.4 L 5,13.4 C 8,13.4 9,12 9,9 L 9,2 Z"), Path("M -8.4,3.8 C -7,9 -5.4,11.6 -2.6,11.6 L 4.6,11.6 C 6.6,11.6 7.2,10.6 7.2,8.6 L 7.2,3.8 Z")), Line(w, (-13, -2), (-13, -19)), Line(w, (11, -4), (11, -19)), Line(w, (3, -4), (8, -4)), Disc(-41, -10, 2.2), Line(w, (-37, -7), (-20, -5.4)),
                    Disc(26, 7, 1.9), Disc(33, 12, 1.9), Disc(28, 21, 1.9)]);
            }
            case "pumpkin":
                return (Joined(Oval(0, -6, 27, 31), Oval(-20, -6, 24, 28), Oval(20, -6, 24, 28), Path("M -6,20 C -5,30 -8,36 -12,40 L -2,44 C 3,38 5,30 6,20 Z")),
                    [Line(w, [.. Curve(false, (-8, 23), (-16, 8), (-16.6, -8), (-10, -34))]), Line(w, [.. Curve(false, (8, 23), (16, 8), (16.6, -8), (10, -34))]), Line(w, [.. Curve(false, (-20, 20), (-32, 6), (-33, -10), (-24, -30))]), Line(w, [.. Curve(false, (20, 20), (32, 6), (33, -10), (24, -30))]), Line(w, [.. Curve(false, (-10, 22), (0, 19.6), (10, 22))]), Line(w, [.. Curve(false, (0, 23), (-1, 31), (-5, 40))])]);
            case "ghost":
                return (Path("M -26,-44 C -30,-20 -28,6 -26,14 C -23,38 -10,46 0,46 C 10,46 23,38 26,14 C 28,6 30,-20 26,-44 C 22,-46 19,-37 15,-37 C 10,-37 9,-45 4,-45 C 0,-45 -2,-37 -6,-37 C -11,-37 -12,-45 -17,-45 C -21,-45 -22,-42 -26,-44 Z"),
                    [Oval(-9, 20, 3.6, 5.6), Oval(9, 20, 3.6, 5.6), Oval(0, 4, 5, 6.4), Disc(-17, 10, 2), Disc(17, 10, 2), Line(w, [.. Curve(false, (-18, -8), (-20, -18), (-18, -30))]), Line(w, [.. Curve(false, (18, -8), (20, -18), (18, -30))])]);
            case "egg":
            {
                var egg = Poly([.. Curve(true, (0, 48), (20, 34), (32, 8), (33, -14), (22, -38), (0, -47), (-22, -38), (-33, -14), (-32, 8), (-20, 34))]);
                Geometry Zig(double y, double wide) => Line(w, [.. Enumerable.Range(0, 9).Select(i => ((i / 4.0 - 1) * wide, y + (i % 2 == 0 ? -3.4 : 3.4)))]);
                return (egg, [Zig(22, 20), Line(w, (-26, 12), (26, 12)), .. new[] { -20, 0, 20 }.Select(x => Rays(x, -1, 6.4, 3, 5)), Line(w, (-29, -13), (29, -13)), Zig(-23, 24), Disc(-12, -35, 2.2), Disc(0, -37, 2.2), Disc(12, -35, 2.2), Disc(-6, 34, 2.2), Disc(6, 34, 2.2)]);
            }
            case "football":
            {
                var ball = Poly([.. Curve(false, (-49, 0), (-36, 17), (-16, 27), (0, 29), (16, 27), (36, 17), (49, 0)), .. Curve(false, (49, 0), (36, -17), (16, -27), (0, -29), (-16, -27), (-36, -17), (-49, 0))]);
                return (ball, [Line(w * 1.1, (-16, 5), (16, 5)), .. Enumerable.Range(0, 5).Select(i => Line(w, (-12 + i * 6, 0), (-12 + i * 6, 10))), Line(w * 1.3, [.. Curve(false, (-31, 19), (-27, 0), (-31, -19))]), Line(w * 1.3, [.. Curve(false, (31, 19), (27, 0), (31, -19))]), Line(w, [.. Curve(false, (-24, -14), (0, -17.6), (24, -14))])]);
            }
            case "fish":
            {
                var fish = Joined(Poly([.. Curve(true, (-47, -2), (-34, 13), (-12, 21), (10, 17), (27, 6), (31, -1), (26, -8), (8, -18), (-14, -20), (-36, -13))]), Path("M 22,3 C 32,10 40,20 49,21 C 44,10 44,-10 49,-23 C 40,-20 32,-12 22,-5 Z"), Path("M -16,18 C -8,30 4,31 14,27 L 10,12 Z"), Path("M -8,-16 C -4,-26 4,-29 11,-28 L 8,-12 Z"));
                Geometry Scale(double x, double y) => Line(w * 0.85, [.. Curve(false, (x + 2, y + 5.4), (x - 3, y + 2.6), (x - 3, y - 2.6), (x + 2, y - 5.4))]);
                return (fish, [Disc(-34, 4, 2.5), Smile(-40, -5, 4, 1, w * 0.8), Line(w, [.. Curve(false, (-24, 14), (-19, 4), (-20, -8), (-26, -14))]), .. new[] { (-8, 8), (-8, -5), (2, 2), (12, 7), (12, -5), (2, -10), (2, 13) }.Select(p => Scale(p.Item1, p.Item2)), Line(w, (32, 5), (43, 13)), Line(w, (33, -1), (43, -1)), Line(w, (32, -7), (43, -15))]);
            }
            default:
            {
                var head = Path("M -30,24 L -30,44 C -30,46 -28,47 -26,47 L -14,47 L -10,44 L 10,44 C 20,46 30,42 38,32 C 30,34 22,32 16,26 L 10,24 L -10,24 L -14,21 L -26,21 C -28,21 -30,22 -30,24 Z");
                return (Joined(head, Path("M -7.5,30 L 7.5,30 L 6.4,0 L 9,-42 C 9,-49 -9,-49 -9,-42 L -6.4,0 Z")), [Line(w, (-13, 24.6), (-13, 43.4)), Line(w, (-9, 21), (9, 21)), Line(w, [.. Curve(false, (14, 40), (22, 40), (28, 37))]), Line(w, (-7.6, -16), (7.6, -20)), Line(w, (-8, -24), (8, -28)), Line(w, (-8.2, -32), (8.2, -36)), Line(w, (0, 14), (0, -6))]);
            }
        }
    }
}
