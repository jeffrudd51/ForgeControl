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
    [InlineData("smooth", false), InlineData("ribbed", false), InlineData("honeycomb", false), InlineData("gears", false), InlineData("easel", false), InlineData("smooth", true), InlineData("ribbed", true), InlineData("honeycomb", true)]
    public void A_stand_fits_its_phone_stands_up_and_prints_without_supports(string style, bool pop)
    {
        foreach (var (phone, thicker, lean, cable, words) in new[] { ("iPhone 17 Pro", 3.0, 20.0, true, "FORGE"), ("iPhone 13 mini", 0.0, 10.0, false, ""), ("Galaxy S24 Ultra", 6.0, 35.0, true, "") })
        {
            var p = Phone(phone);
            var made = PhoneStands.Make(new(p, style, thicker, lean, cable, words, Pop: pop));
            foreach (var part in made.Parts) Closed(part.Mesh);
            Assert.Equal(style == "easel" || words != "" && style != "gears" ? 2 : 1, made.Parts.Count);
            Assert.Equal(0, Box(made.Parts[0].Mesh).Z0, 1);
            var mesh = made.Standing[0].Mesh;
            var box = Box(mesh);
            Assert.Equal(0, box.Z0, 1);

            // The phone goes in: nothing of the stand is where it stands, and the lip is in front of it.
            double a = lean * Math.PI / 180, sin = Math.Sin(a), cos = Math.Cos(a), thick = p.Thick + thicker;
            bool Solid(double x, double outward, double up) => Inside(mesh, x, up * sin - outward * cos, made.Seat + up * cos + outward * sin);
            foreach (var x in new[] { -27.0, 27 })
            {
                foreach (var up in new[] { 0.5, 5, 40 }) foreach (var o in new[] { 0.2, thick / 2, thick + 0.2 }) Assert.False(Solid(x, o, up), $"{style} {phone}: {x} {o} {up}");
                Assert.True(Solid(x, thick / 2, -2), "a seat under it");
                Assert.True(Solid(x, thick + 0.8 + 1.6, 2), "a lip in front of it");
                // It stays below the screen.
                foreach (var o in new[] { 1.0, 3, 5 }) Assert.False(Solid(x, thick + 0.8 + o, 4.6), "the lip covers the screen");
            }
            if (pop)
            {
                // The socket drops into the top edge, out or folded, as the phone slides in; the back lies on the shoulders beside it.
                for (var up = p.High / 2; up < p.High; up += 9)
                    foreach (var (px, pt) in new[] { (0.0, 0.0), (19.9, 0), (-19.9, 0), (0, 19.9), (0, -19.9), (14, -14), (-14, -14) }) foreach (var o in new[] { -0.3, -4, -7.8, -24 })
                        Assert.False(Solid(px, o, up + pt), $"{style} {phone}: pop socket at {px} {o} {up + pt}");
                Assert.True(Solid(0, -1.5, p.High / 2 - 28) || style == "honeycomb");
                foreach (var x in new[] { -36.5, 36.5 }) Assert.True(Solid(x, -2.6, p.High / 2 - 12), "a shoulder beside it");
            }
            // With a cable the seat is open in the middle, with room for the plug below.
            foreach (var down in cable ? new[] { -1.0, -2, -4, -15 } : [-2.0]) Assert.Equal(!cable, Solid(0, thick / 2, down));

            // Upright or on its side, the weight is well inside the foot.
            foreach (var half in new[] { p.High / 2, p.Wide / 2 }) Assert.True(half * sin < box.Y1 - 12 && half * sin > box.Y0);

            // The phone lies against it to its middle and past it, where its weight is.
            if (style == "easel") {
                // A rest up to the phone's middle, and the name above one on its side, in one piece: a tie holds each O and R.
                Assert.True(Solid(42, -1.5, p.High / 2 - 6));
                var name = made.Standing[1].Mesh;
                Assert.True(name.Faces.Min(f => f.Min(v => (v.Z - made.Seat) * cos + v.Y * sin)) > p.Wide);
                var up = new Dictionary<(float, float, float), (float, float, float)>();
                (float, float, float) Root((float, float, float) v) { while (up.TryGetValue(v, out var q) && q != v) v = q; return v; }
                foreach (var f in name.Faces) for (var k = 0; k < 3; k++) { var (r, q) = (Root(f[0]), Root(f[k])); up.TryAdd(r, r); up.TryAdd(q, q); if (r != q) up[q] = r; }
                Assert.Single(name.Faces.Select(f => Root(f[0])).Distinct());
            }
            else if (style is not "gears" && !pop) Assert.True(Solid(35, -1.5, p.High / 2 + 2) || Solid(29, -1.5, p.High / 2 + 2), "a rest behind the phone's middle");
            // On its side it stands on both hooks, its middle between them.
            foreach (var x in new[] { -27.0, 27 }) foreach (var up in new[] { 1.0, p.Wide / 2 }) Assert.False(Solid(x, thick / 2, up));
            Assert.True(box.X1 - box.X0 >= 60);

            // As it prints, nothing hangs but small edges. The tops of the honeycomb's holes lean out 60 degrees, over 7 mm at most.
            // Flat faces at one height count together: where two slabs meet inside the stand, they cancel.
            var hangs = made.Parts[0].Mesh.Faces.Select(t =>
            {
                double ux = t[1].X - t[0].X, uy = t[1].Y - t[0].Y, uz = t[1].Z - t[0].Z, vx = t[2].X - t[0].X, vy = t[2].Y - t[0].Y, vz = t[2].Z - t[0].Z;
                double nx = uy * vz - uz * vy, ny = uz * vx - ux * vz, nz = ux * vy - uy * vx, size = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                var flat = size > 0 && Math.Abs(nz) / size > 0.999;
                return (Z: flat ? Math.Round(t[0].Z, 2) : -1.0, Area: t.Min(v => v.Z) < 1 || size == 0 ? 0 : flat ? -nz / 2 : -nz / size > Math.Sin((style == "honeycomb" ? 64 : pop ? 60 : 52) * Math.PI / 180) ? size / 2 : 0);
            }).GroupBy(f => f.Z).Sum(g => Math.Max(0, g.Sum(f => f.Area)));
            // The Forge's letters and anvil have flat ends up to 16 mm long, held at both ends: bridges.
            Assert.True(hangs < (style == "easel" ? 480 : style == "honeycomb" ? 300 : 170), $"{style} {phone}: {hangs:0} mm2 hangs");

            if (Environment.GetEnvironmentVariable("FORGECONTROL_TOOL_SHOTS") is { Length: > 0 } folder && phone == "iPhone 17 Pro")
            {
                Color[] colors = [Color.FromRgb(0x4A, 0x55, 0x66), Color.FromRgb(0xFF, 0x7A, 0x2B)];
                File.WriteAllBytes(Path.Combine(folder, $"phone-{style}{(pop ? "-pop" : "")}.png"), Generators.Preview(made.Standing.Select(q => q with { Mesh = q.Mesh.Turned((x, y, z) => (x * 0.87 - y * 0.5, x * 0.5 + y * 0.87, z)) }).ToList(), colors));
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
        Assert.Throws<InvalidOperationException>(() => PhoneStands.Make(new(new("x", 20, 75, 8), "smooth")));
}
