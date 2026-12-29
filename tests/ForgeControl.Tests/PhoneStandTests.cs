using System.IO;
using System.Windows.Media;
using ForgeControl.Services;
using Xunit;
using static ForgeControl.Tests.NewMakersTests;

namespace ForgeControl.Tests;

public class PhoneStandTests
{
    static PhoneStands.Phone Phone(string name) => PhoneStands.Phones.SelectMany(p => p.Phones).Single(p => p.Name == name);

    [Fact]
    public void Every_phone_is_listed_once_and_has_a_phones_size()
    {
        var all = PhoneStands.Phones.SelectMany(p => p.Phones).ToList();
        Assert.True(all.Count > 80);
        Assert.Equal(all.Count, all.Select(p => p.Name).Distinct().Count());
        Assert.All(all, p => Assert.True(p.High is > 110 and < 170 && p.Wide is > 60 and < 85 && p.Thick is > 5 and < 13, p.Name));
    }

    [Theory]
    [InlineData("flames"), InlineData("honeycomb"), InlineData("mountains"), InlineData("sunrise"), InlineData("slats"), InlineData("cat"), InlineData("plain")]
    public void A_stand_fits_its_phone_stands_up_and_prints_without_supports(string style)
    {
        foreach (var (phone, thicker, lean, cable, words) in new[] { ("iPhone 17 Pro", 3.0, 20.0, true, "FORGE"), ("iPhone 13 mini", 0.0, 10.0, false, ""), ("Galaxy S24 Ultra", 6.0, 35.0, true, "") })
        {
            var p = Phone(phone);
            var made = PhoneStands.Make(new(p, style, thicker, lean, cable, words == "" ? "" : "FORGE"));
            foreach (var part in made.Parts) Closed(part.Mesh);
            Assert.Equal(words == "" ? 1 : 2, made.Parts.Count);
            var mesh = made.Parts[0].Mesh;
            var box = Box(mesh);
            Assert.Equal(0, box.Z0, 3);

            // The phone goes in: nothing of the stand is where it stands, and the lip is in front of it.
            double a = lean * Math.PI / 180, sin = Math.Sin(a), cos = Math.Cos(a), seat = 4 + (cable ? 26 : 5), thick = p.Thick + thicker;
            bool Solid(double x, double outward, double up) => Inside(mesh, x, up * sin - outward * cos, seat + up * cos + outward * sin);
            foreach (var x in new[] { -20.0, 20 })
            {
                foreach (var up in new[] { 0.5, 5, 40 }) foreach (var o in new[] { 0.2, thick / 2, thick + 0.2 }) Assert.False(Solid(x, o, up), $"{style} {phone}: {x} {o} {up}");
                Assert.True(Solid(x, thick / 2, -2), "a seat under it");
                Assert.True(Solid(x, thick + 0.8 + 1.6, 5), "a lip in front of it");
            }
            // With a cable the seat is open in the middle, right through to the back.
            Assert.Equal(!cable, Solid(0, thick / 2, -2));
            Assert.Equal(!cable, Solid(0, -2, -6));

            // Upright or on its side, the weight is well inside the foot.
            foreach (var half in new[] { p.High / 2, p.Wide / 2 }) Assert.True(half * sin < box.Y1 - 12 && half * sin > box.Y0);

            // Nothing faces down more than a nozzle can lean out, small tips and the tops of the honeycomb's small holes aside. An engraved line is 1 mm deep, and a slanted ray ends in a few mm to bridge.
            var down = mesh.Faces.Sum(t =>
            {
                double ux = t[1].X - t[0].X, uy = t[1].Y - t[0].Y, uz = t[1].Z - t[0].Z, vx = t[2].X - t[0].X, vy = t[2].Y - t[0].Y, vz = t[2].Z - t[0].Z;
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, size = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                return size > 0 && -nz / size > Math.Sin((style == "honeycomb" ? 64 : 52) * Math.PI / 180) && t.Min(v => v.Z) > 4.1 ? size / 2 : 0;
            });
            Assert.True(down < (style is "flames" or "mountains" or "cat" or "sunrise" ? 200 : 60), $"{style} {phone}: {down:0} mm2 hangs");

            if (Environment.GetEnvironmentVariable("FORGECONTROL_TOOL_SHOTS") is { Length: > 0 } folder && phone == "iPhone 17 Pro")
            {
                Color[] colors = [Color.FromRgb(0x4A, 0x55, 0x66), Color.FromRgb(0xFF, 0x7A, 0x2B)];
                File.WriteAllBytes(Path.Combine(folder, $"phone-{style}.png"), Generators.Preview(made.Parts.Select(q => q with { Mesh = q.Mesh.Turned((x, y, z) => (x * 0.87 - y * 0.5, x * 0.5 + y * 0.87, z)) }).ToList(), colors));
                File.WriteAllBytes(Path.Combine(folder, $"phoneback-{style}.png"), Generators.Preview(made.Parts.Select(q => q with { Mesh = q.Mesh.Turned((x, y, z) => (-x, -y, z)) }).ToList(), colors));
            }
        }
    }

    /// <summary>Up from the point: how many skins, by the way they face.</summary>
    static bool Inside(Mesh m, double x, double y, double z)
    {
        (x, y) = (x + 0.0137, y + 0.0071);
        var turns = 0;
        foreach (var t in m.Faces)
        {
            double S(int a, int b) => (t[b].X - t[a].X) * (y - t[a].Y) - (t[b].Y - t[a].Y) * (x - t[a].X);
            double p = S(0, 1), q = S(1, 2), r = S(2, 0), all = p + q + r;
            if (!(p > 0 && q > 0 && r > 0) && !(p < 0 && q < 0 && r < 0)) continue;
            if ((q * t[0].Z + r * t[1].Z + p * t[2].Z) / all > z) turns += all > 0 ? 1 : -1;
        }
        return turns > 0;
    }

    [Fact]
    public void A_size_that_is_no_phone_is_refused() =>
        Assert.Throws<InvalidOperationException>(() => PhoneStands.Make(new(new("x", 20, 75, 8), "plain")));
}
