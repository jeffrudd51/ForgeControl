using System.IO;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;
using static ForgeControl.Tests.NewMakersTests;

namespace ForgeControl.Tests;

public class KeyringTests
{
    static void Shot(string name, Signs.Made made)
    {
        if (Environment.GetEnvironmentVariable("FORGECONTROL_TOOL_SHOTS") is not { Length: > 0 } folder) return;
        File.WriteAllBytes(Path.Combine(folder, name + ".png"), Generators.Preview(Keyrings.BothSides(made.Parts), [Color.FromRgb(0x24, 0x28, 0x30), Color.FromRgb(0xE8, 0xE8, 0xE4), Color.FromRgb(0xF0, 0x6A, 0x20), Color.FromRgb(0x2F, 0x6F, 0xC0)]));
    }

    static double Area(Mesh m, double z) => m.Faces.Where(t => t.All(v => Math.Abs(v.Z - z) < 1e-4))
        .Sum(t => Math.Abs((t[1].X - t[0].X) * (t[2].Y - t[0].Y) - (t[1].Y - t[0].Y) * (t[2].X - t[0].X)) / 2.0);

    [Theory]
    [InlineData("motel", "left", "flames"), InlineData("luggage", "left", "diamond"), InlineData("dogtag", "right", "honeycomb"), InlineData("bar", "left", "stripes"), InlineData("bar", "top", "carbon")]
    [InlineData("shield", "top", "diamond"), InlineData("hexagon", "left", "honeycomb"), InlineData("round", "left", "carbon"), InlineData("heart", "top", "flames"), InlineData("follow", "left", "plain")]
    [InlineData("motel", "top", "stripes"), InlineData("heart", "left", "plain"), InlineData("follow", "top", "flames"), InlineData("luggage", "right", "flames")]
    public void It_has_words_on_both_sides_and_the_hole_where_it_was_asked_for(string shape, string loop, string ground)
    {
        var made = Keyrings.Make(new("SAMANTHA", "", "If found call", "555-0100", Shape: shape, Loop: loop, Background: ground, Colors: 3));
        Shot($"key-{shape}-{loop}", made);
        foreach (var p in made.Parts) Closed(p.Mesh);
        var (tag, words) = (made.Parts[0].Mesh, made.Parts[1].Mesh);
        var t = Box(tag);
        Assert.Equal(0, t.Z0, 3);
        // The words are on the bed and on the top; nothing is wider than the tag.
        Assert.True(Area(words, 0) > 20 && Area(words, 4.4) > 40, $"back {Area(words, 0):0}, front {Area(words, 4.4):0} mm2");
        foreach (var p in made.Parts.Skip(1)) { var b = Box(p.Mesh); Assert.True(b.X0 >= t.X0 && b.X1 <= t.X1 && b.Y0 >= t.Y0 && b.Y1 <= t.Y1); }

        // The hole goes through the middle layers: 5 mm across, near the side asked for, with a wall round it.
        var hole = Hole(tag);
        Assert.Equal(5, hole.Wide, 0.15);
        var edge = loop switch { "left" => hole.X - t.X0, "right" => t.X1 - hole.X, _ => t.Y1 - hole.Y };
        if (shape != "heart" || loop != "top") Assert.InRange(edge, 5, 9);   // that one sits in the dip
        foreach (var p in made.Parts) Assert.DoesNotContain(p.Mesh.Faces.SelectMany(f => f), v => Math.Sqrt((v.X - hole.X) * (v.X - hole.X) + (v.Y - hole.Y) * (v.Y - hole.Y)) < 2.35);
    }

    /// <summary>The loop of upright faces in the tag's middle that isn't its outline: the smallest one.</summary>
    static (double X, double Y, double Wide) Hole(Mesh tag)
    {
        var next = new Dictionary<(float, float), (float, float)>();
        foreach (var f in tag.Faces)
        {
            var low = f.Where(v => Math.Abs(v.Z - 0.6f) < 1e-4).ToList();
            if (low.Count == 2 && f.Any(v => Math.Abs(v.Z - 2.8f) < 1e-4)) next[(low[0].X, low[0].Y)] = (low[1].X, low[1].Y);
        }
        var best = (X: 0.0, Y: 0.0, Wide: 999.0);
        while (next.Count > 0)
        {
            var ring = new List<(float X, float Y)>();
            var at = next.Keys.First();
            while (next.Remove(at, out var to)) { ring.Add(at); at = to; }
            var wide = ring.Max(p => p.X) - ring.Min(p => p.X);
            if (ring.Count > 8 && wide < best.Wide) best = ((ring.Max(p => p.X) + ring.Min(p => p.X)) / 2, (ring.Max(p => p.Y) + ring.Min(p => p.Y)) / 2, wide);
        }
        return best;
    }

    [Fact]
    public void The_backs_words_read_right_when_it_is_turned_over()
    {
        // An L: on the front its foot goes right; on the bed, seen from above, it goes left.
        var made = Keyrings.Make(new("L", "", "L", Shape: "bar", Frame: false, Background: "plain", Cap: 14));
        var v = made.Parts[1].Mesh.Faces.SelectMany(f => f).ToList();
        double Foot(float z) { var at = v.Where(p => Math.Abs(p.Z - z) < 1e-4 && Math.Abs(p.X) < 7 && p.X > -20).ToList(); var low = at.Min(p => p.Y); var high = at.Max(p => p.Y);
            return at.Where(p => p.Y < low + 0.5).Average(p => p.X) - at.Where(p => p.Y > high - 0.5).Average(p => p.X); }
        Assert.True(Foot(0) < -1, $"back {Foot(0):0.0}");
        Assert.True(Foot(4.4f) > 1, $"front {Foot(4.4f):0.0}");
    }

    [Theory]
    [InlineData(1, true), InlineData(2, true), InlineData(3, true), InlineData(1, false), InlineData(2, false), InlineData(3, false)]
    public void It_prints_in_one_to_three_colors_raised_or_level(int colors, bool raised)
    {
        var made = Keyrings.Make(new("Forge", "Shop", "Hands off", Background: "flames", Raised: raised, Colors: colors));
        Shot($"look-{colors}-{(raised ? "raised" : "level")}", made);
        foreach (var p in made.Parts) Closed(p.Mesh);
        Assert.Equal(colors, made.Parts.Select(p => p.Filament).Distinct().Count());
        Assert.Equal(raised ? 4.4 : 3.4, made.Parts.Max(p => Box(p.Mesh).Z1), 2);
    }

    [Fact]
    public void Words_that_are_missing_or_too_long_say_so()
    {
        Assert.Contains("front", Assert.Throws<InvalidOperationException>(() => Keyrings.Make(new(" "))).Message);
        Assert.Contains("fewer words", Assert.Throws<InvalidOperationException>(() => Keyrings.Make(new("This is far too long for one keyring", Cap: 16))).Message);
    }
}
