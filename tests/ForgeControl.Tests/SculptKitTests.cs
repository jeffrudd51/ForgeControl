using System.Diagnostics;
using System.IO;
using System.Text.Json.Nodes;
using ForgeControl.Services;
using Xunit;
using Xunit.Abstractions;

public class SculptKitTests
{
    readonly ITestOutputHelper _out;
    public SculptKitTests(ITestOutputHelper output) => _out = output;

    static JsonObject Request(JsonObject? options = null, JsonObject? colors = null, double? height = null)
    {
        var r = new JsonObject();
        if (height != null) r["height"] = height;
        if (options != null) r["options"] = options;
        if (colors != null) r["colors"] = colors;
        return r;
    }

    static Sculpt.Model ParseKit(JsonObject request, double detail = 0.6) =>
        Sculpt.Parse(Kits.Make("nutcracker", request), 0, true, detail);

    static (Sculpt.V Min, Sculpt.V Max) BoundsOf(Sculpt.Model m, string part)
    {
        double x0 = 1e9, y0 = 1e9, z0 = 1e9, x1 = -1e9, y1 = -1e9, z1 = -1e9;
        foreach (var s in m.Shapes)
        {
            if (s.Subtract || !string.Equals(s.Part ?? "main", part, StringComparison.OrdinalIgnoreCase)) continue;
            x0 = Math.Min(x0, s.BoundCenter.X - s.BoundRadius); x1 = Math.Max(x1, s.BoundCenter.X + s.BoundRadius);
            y0 = Math.Min(y0, s.BoundCenter.Y - s.BoundRadius); y1 = Math.Max(y1, s.BoundCenter.Y + s.BoundRadius);
            z0 = Math.Min(z0, s.BoundCenter.Z - s.BoundRadius); z1 = Math.Max(z1, s.BoundCenter.Z + s.BoundRadius);
        }
        return (new Sculpt.V(x0, y0, z0), new Sculpt.V(x1, y1, z1));
    }

    [Fact]
    public void Parts_without_a_join_or_an_inset_go_on()
    {
        var cases = new List<(string Name, JsonObject Options)> { ("default", new JsonObject()) };
        foreach (var hat in new[] { "shako", "crown", "bearskin", "helmet" })
            cases.Add(($"hat={hat}", new JsonObject { ["hat"] = hat }));
        foreach (var holds in new[] { "none", "sword", "staff", "sceptre" })
            cases.Add(($"holds={holds}", new JsonObject { ["holds"] = holds }));

        var inv = System.Globalization.CultureInfo.InvariantCulture;
        foreach (var (name, options) in cases)
        {
            const double H = 200;
            var m = ParseKit(Request(options), detail: 0.8);
            var insetParts = new HashSet<string>(m.Shapes.Where(s => s.Inset && s.Part != null).Select(s => s.Part!), StringComparer.OrdinalIgnoreCase);
            var joined = new HashSet<string>(m.Joins.SelectMany(j => new[] { j.A, j.B }), StringComparer.OrdinalIgnoreCase);
            var connectors = new HashSet<string>(m.Connectors.Select(c => c.Part), StringComparer.OrdinalIgnoreCase);
            var free = m.PartNames.Where(p => !insetParts.Contains(p) && !joined.Contains(p) && !connectors.Contains(p)).ToList();
            var want = new List<string> { "belt", "hair", "hat_band" };
            if (options["holds"]?.ToString() is "sword" or "staff" or "sceptre") want.Add(options["holds"]!.ToString());
            Assert.Equal(want.OrderBy(x => x, StringComparer.OrdinalIgnoreCase), free.OrderBy(x => x, StringComparer.OrdinalIgnoreCase));

            // Hair slides down over the head (along -Z) and never hits it.
            {
                var (min, max) = BoundsOf(m, "hair");
                var pts = new List<Sculpt.V>();
                for (var x = min.X; x <= max.X; x += 2)
                for (var y = min.Y; y <= max.Y; y += 2)
                for (var z = min.Z; z <= max.Z; z += 2)
                {
                    var p = new Sculpt.V(x, y, z);
                    if (m.PartField(p, "hair") < -0.15) pts.Add(p);
                }
                Assert.NotEmpty(pts);
                var minClear = double.MaxValue;
                foreach (var p in pts)
                    for (var dz = 0.0; dz <= 0.12 * H; dz += 2)
                        minClear = Math.Min(minClear, m.PartField(p + new Sculpt.V(0, 0, dz), "head"));
                Assert.True(minClear > 0.05, string.Format(inv, "{0}: hair hits the head (clearance {1:0.00} mm)", name, minClear));
                _out.WriteLine(string.Format(inv, "{0}: hair slides down over the head ({1} points, {2:0.00} mm clear)", name, pts.Count, minClear));
            }

            // The belt clips on from behind: open at the back, wrapped round the front, clear of the body.
            {
                var (min, max) = BoundsOf(m, "belt");
                var z = (min.Z + max.Z) / 2;
                double lo = 0, hi = 0.2 * H;
                for (var i = 0; i < 30; i++)
                {
                    var mid = (lo + hi) / 2;
                    if (m.PartField(new Sculpt.V(0, -mid, z), "body") < 0) lo = mid; else hi = mid;
                }
                var rBody = lo;
                Assert.True(m.PartField(new Sculpt.V(0, rBody + 1.0, z), "belt") > 0, $"{name}: the belt has no opening at the back");
                Assert.True(m.PartField(new Sculpt.V(0, -(rBody + 1.0), z), "belt") < 0, $"{name}: the belt has no band at the front");
                var minGap = double.MaxValue;
                var solid = 0;
                for (var x = min.X; x <= max.X; x += 2)
                for (var y = min.Y; y <= max.Y; y += 2)
                for (var zz = min.Z; zz <= max.Z; zz += 2)
                {
                    var p = new Sculpt.V(x, y, zz);
                    if (m.PartField(p, "belt") < -0.15)
                    {
                        solid++;
                        minGap = Math.Min(minGap, m.PartField(p, "body"));
                    }
                    else if (m.PartField(p, "body") < -0.15)
                        minGap = Math.Min(minGap, m.PartField(p, "belt"));
                }
                Assert.True(solid > 50, $"{name}: the belt is missing");
                Assert.True(minGap > 0.05, string.Format(inv, "{0}: belt overlaps the body (gap {1:0.00} mm)", name, minGap));
                _out.WriteLine(string.Format(inv, "{0}: belt clips on from behind (open C-band, {1:0.00} mm clear of the body)", name, minGap));
            }

            // The hat band clips on from behind; its inner opening clears every hat shape (fur included).
            {
                var (min, max) = BoundsOf(m, "hat_band");
                var others = m.PartNames.Where(p => !connectors.Contains(p) && !p.Equals("hat_band", StringComparison.OrdinalIgnoreCase)).ToList();
                double zlo = 1e9, zhi = -1e9, minGap = double.MaxValue;
                var solid = 0;
                for (var x = min.X; x <= max.X; x += 2)
                for (var y = min.Y; y <= max.Y; y += 2)
                for (var z = min.Z; z <= max.Z; z += 2)
                {
                    var p = new Sculpt.V(x, y, z);
                    if (m.PartField(p, "hat_band") >= -0.15) continue;
                    solid++;
                    zlo = Math.Min(zlo, z); zhi = Math.Max(zhi, z);
                    foreach (var other in others) minGap = Math.Min(minGap, m.PartField(p, other));
                }
                Assert.True(solid > 50, $"{name}: the hat band is missing");
                Assert.True(minGap > 0.08, string.Format(inv, "{0}: hat band overlaps another part (gap {1:0.00} mm)", name, minGap));
                var innerGap = double.MaxValue;
                for (var x = min.X; x <= max.X; x += 2)
                for (var y = min.Y; y <= max.Y; y += 2)
                for (var z = zlo; z <= zhi; z += 1)
                {
                    var p = new Sculpt.V(x, y, z);
                    if (m.PartField(p, "hat") < -0.15) innerGap = Math.Min(innerGap, m.PartField(p, "hat_band"));
                }
                Assert.True(innerGap > 0.08, string.Format(inv, "{0}: the hat is in the band's opening (gap {1:0.00} mm)", name, innerGap));
                // Open at the back (x = 0, y > 0) and closed at the front (x = 0, y < 0).
                for (var y = 0.5; y <= max.Y; y += 1)
                for (var z = zlo; z <= zhi; z += 1)
                    Assert.True(m.PartField(new Sculpt.V(0, y, z), "hat_band") > 0, $"{name}: the hat band has no opening at the back");
                var front = false;
                for (var y = max.Y; y >= min.Y && !front; y -= 1)
                for (var z = zlo; z <= zhi && !front; z += 1)
                    if (m.PartField(new Sculpt.V(0, y, z), "hat_band") < -0.15) front = true;
                Assert.True(front, $"{name}: the hat band has no band at the front");
                _out.WriteLine(string.Format(inv, "{0}: hat_band clips on from behind (inner opening clear of the hat by {1:0.00} mm)", name, innerGap));
            }

            // The held item's grip passes through a hole in the fist, 0.15 mm all round.
            if (options["holds"]?.ToString() is "sword" or "staff" or "sceptre")
            {
                var held = options["holds"]!.ToString()!;
                var (min, max) = BoundsOf(m, held);
                var hx = (min.X + max.X) / 2;
                var hy = (min.Y + max.Y) / 2;
                var handPart = m.PartNames.FirstOrDefault(p => p.Equals("hand_r", StringComparison.OrdinalIgnoreCase)) ?? "arm_r";
                double ItemR(double z, double ang)
                {
                    double ux = Math.Cos(ang), uy = Math.Sin(ang), last = -1;
                    for (var r = 0.0; r <= 0.05 * H + 4; r += 0.02)
                    {
                        if (m.PartField(new Sculpt.V(hx + ux * r, hy + uy * r, z), held) < 0) last = r;
                        else if (last >= 0) break;
                    }
                    return last;
                }
                double Hole(double z, double ang, double from)
                {
                    double ux = Math.Cos(ang), uy = Math.Sin(ang);
                    for (var r = from + 0.01; r <= from + 8; r += 0.02)
                        if (m.PartField(new Sculpt.V(hx + ux * r, hy + uy * r, z), handPart) < 0) return r;
                    return double.NaN;
                }
                double z0 = double.NaN, z1 = double.NaN;
                for (var z = min.Z; z <= max.Z; z += 0.25)
                {
                    if (m.PartField(new Sculpt.V(hx, hy, z), held) >= -0.05) continue;
                    if (m.PartField(new Sculpt.V(hx, hy, z), handPart) <= 0.05) continue;
                    var ri = ItemR(z, 0);
                    if (ri < 0 || double.IsNaN(Hole(z, 0, ri))) continue;
                    if (double.IsNaN(z0)) z0 = z;
                    z1 = z;
                }
                Assert.False(double.IsNaN(z0), $"{name}: the {held} does not pass through the hand");
                var zm = (z0 + z1) / 2;
                var gapMin = double.MaxValue;
                var gapMax = double.MinValue;
                for (var k = 0; k < 8; k++)
                {
                    var ang = k * Math.PI / 4;
                    var ri = ItemR(zm, ang);
                    var rh = Hole(zm, ang, ri);
                    Assert.False(double.IsNaN(rh), $"{name}: the hand does not close round the {held} at {(ang * 180 / Math.PI):0} degrees");
                    Assert.True(m.PartField(new Sculpt.V(hx + Math.Cos(ang) * (rh + 0.6), hy + Math.Sin(ang) * (rh + 0.6), zm), handPart) < 0,
                        $"{name}: the hand wall is thin round the {held}");
                    gapMin = Math.Min(gapMin, rh - ri);
                    gapMax = Math.Max(gapMax, rh - ri);
                }
                Assert.InRange(gapMin, 0.10, 0.20);
                Assert.InRange(gapMax, 0.10, 0.20);
                for (var z = z0 - 0.5; z <= z1 + 0.5; z += 0.5)
                    Assert.True(m.PartField(new Sculpt.V(hx, hy, z), held) < 0, $"{name}: the {held}'s grip stops inside the hand");
                // It touches nothing else.
                for (var x = min.X; x <= max.X; x += 2)
                for (var y = min.Y; y <= max.Y; y += 2)
                for (var z = min.Z; z <= max.Z; z += 2)
                {
                    var p = new Sculpt.V(x, y, z);
                    if (m.PartField(p, held) >= -0.2) continue;
                    foreach (var other in m.PartNames)
                    {
                        if (connectors.Contains(other) || insetParts.Contains(other) || other.Equals(held, StringComparison.OrdinalIgnoreCase)) continue;
                        Assert.True(m.PartField(p, other) > 0, $"{name}: the {held} overlaps the {other}");
                    }
                }
                _out.WriteLine(string.Format(inv, "{0}: {1}'s grip goes through the hole in the fist ({2:0.00} to {3:0.00} mm all round, held by {4})",
                    name, held, gapMin, gapMax, handPart));
            }
        }
    }

    [Fact]
    public void Every_option_makes_valid_json()
    {
        var cases = new List<(string Name, JsonObject Options)>();
        void Add(string name, string key, object value) => cases.Add(($"{name} {key}={value}", new JsonObject { [key] = value switch
        {
            bool b => JsonValue.Create(b),
            int i => JsonValue.Create(i),
            _ => JsonValue.Create((string)value),
        } }));
        foreach (var v in new[] { "classic", "chunky" }) Add("style", "style", v);
        foreach (var v in new[] { "round", "square", "none" }) Add("base", "base", v);
        for (var i = 0; i <= 6; i++) Add("buttons", "buttons", i);
        foreach (var v in new[] { true, false }) Add("gloves", "gloves", v);
        foreach (var v in new[] { true, false }) Add("epaulettes", "epaulettes", v);
        foreach (var v in new[] { true, false }) Add("moustache", "moustache", v);
        foreach (var v in new[] { "none", "short", "long" }) Add("beard", "beard", v);
        foreach (var v in new[] { "none", "sides" }) Add("hair", "hair", v);
        foreach (var v in new[] { "shako", "crown", "bearskin", "helmet" }) Add("hat", "hat", v);
        foreach (var v in new[] { "none", "sword", "staff", "sceptre" }) Add("holds", "holds", v);
        cases.Add(("base=none with holds=staff", new JsonObject { ["base"] = "none", ["holds"] = "staff" }));

        foreach (var (name, options) in cases)
        {
            var request = Request(options);
            var m = ParseKit(request);
            Assert.True(m.HasParts, name);
            foreach (var j in m.Joins)
            {
                Assert.Contains(m.PartNames, p => string.Equals(p, j.A, StringComparison.OrdinalIgnoreCase));
                Assert.Contains(m.PartNames, p => string.Equals(p, j.B, StringComparison.OrdinalIgnoreCase));
            }
            foreach (var c in m.Connectors)
            {
                Assert.Contains(m.PartNames, p => string.Equals(p, c.A, StringComparison.OrdinalIgnoreCase));
                Assert.Contains(m.PartNames, p => string.Equals(p, c.B, StringComparison.OrdinalIgnoreCase));
            }
            foreach (var part in m.PartNames)
            {
                if (m.Connectors.Any(c => string.Equals(c.Part, part, StringComparison.OrdinalIgnoreCase))) continue;
                var colors = m.ColorsOfPart(part);
                Assert.True(colors.Count == 1, $"{name}: part \"{part}\" has colours [{string.Join(",", colors)}]");
                Assert.Equal(m.PartColor(part), colors[0]);
                Assert.InRange(m.PartColor(part), 1, 4);
            }
            Assert.Empty(Sculpt.JoinWarnings(m));
        }
    }

    [Fact]
    public void The_default_kit_builds_well()
    {
        const double H = 200;
        var m = ParseKit(Request(), detail: 0.6);
        var dir = Path.Combine(Path.GetTempPath(), "sculpt-nutcracker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var sw = Stopwatch.StartNew();
            var r = Sculpt.Make("nutcracker", m, dir, default, null, null);
            sw.Stop();
            var heads = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "head", "hat", "hat_band" };
            var onePiece = new List<string>();
            foreach (var part in r.Parts)
            {
                if (part.Part.EndsWith(" spare")) continue;
                var limit = heads.Contains(part.Part) ? 8 : 4;
                Assert.True(part.Overhang < limit, $"{part.Part} overhang {part.Overhang:0.0}% is {limit}% or more");
                if (!part.Part.StartsWith("connector ", StringComparison.OrdinalIgnoreCase))
                {
                    var mesh = Sculpt.BuildPart(m, part.Part);
                    var pieces = mesh.Pieces().Count;
                    Assert.True(pieces == 1, $"{part.Part} prints as {pieces} pieces");
                    onePiece.Add(part.Part);
                }
            }
            _out.WriteLine(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                "Nutcracker default: {0} parts ({1} checked for one piece), {2:0.0} s, height {3:0.0} mm",
                r.Parts.Count, onePiece.Count, sw.Elapsed.TotalSeconds, r.Size.Z));
            Assert.InRange(r.Size.Z, H * 0.98, H * 1.02);
            Assert.Empty(r.Warnings);
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }

    [Fact]
    public void Height_150_uses_pegs_and_height_250_uses_connectors()
    {
        var small = ParseKit(Request(height: 150));
        Assert.DoesNotContain(small.Joins, j => j.Connector);
        Assert.Empty(small.Connectors);
        Assert.NotEmpty(small.Joins);

        var big = ParseKit(Request(height: 250));
        Assert.NotEmpty(big.Connectors);
        Assert.All(big.Joins, j => Assert.True(j.Connector));
    }

    [Fact]
    public void Options_change_the_model()
    {
        var shako = ParseKit(Request(new JsonObject { ["hat"] = "shako" }), detail: 0.8);
        var crown = ParseKit(Request(new JsonObject { ["hat"] = "crown" }), detail: 0.8);
        var shakoHat = Sculpt.BuildPart(shako, "hat");
        var crownHat = Sculpt.BuildPart(crown, "hat");
        Assert.True(Math.Abs(shakoHat.Max.Z - shakoHat.Min.Z - (crownHat.Max.Z - crownHat.Min.Z)) > 1 ||
                    Math.Abs(shakoHat.Volume - crownHat.Volume) > 100,
            "crown and shako hats are the same size");

        var noBeard = ParseKit(Request(new JsonObject { ["beard"] = "none" }), detail: 0.8);
        Assert.DoesNotContain(noBeard.PartNames, p => string.Equals(p, "beard", StringComparison.OrdinalIgnoreCase));

        var noButtons = ParseKit(Request(new JsonObject { ["buttons"] = 0 }), detail: 0.8);
        Assert.DoesNotContain(noButtons.PartNames, p => p.StartsWith("button", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(noButtons.Shapes, s => s.Inset && (s.Part ?? "").StartsWith("button", StringComparison.OrdinalIgnoreCase));

        var noBase = ParseKit(Request(new JsonObject { ["base"] = "none" }), detail: 0.8);
        Assert.DoesNotContain(noBase.PartNames, p => string.Equals(p, "base", StringComparison.OrdinalIgnoreCase));
        // The boots stand on Z = 0: solid just above the bed, empty below it.
        Assert.True(noBase.PartField(new Sculpt.V(0.062 * 200, 0, 0.3), "boots_l") < 0, "boots_l does not reach the bed");
        Assert.True(noBase.PartField(new Sculpt.V(0.062 * 200, 0, -0.3), "boots_l") > 0, "boots_l goes below the bed");

        var epaul = ParseKit(Request(new JsonObject { ["epaulettes"] = true }), detail: 0.8);
        var epInset = epaul.Shapes.Where(s => s.Inset && s.Part != null && s.Part.StartsWith("epaulette", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(2, epInset.Count);
        Assert.Contains(epInset, s => s.InsetParent == "arm_l");
        Assert.Contains(epInset, s => s.InsetParent == "arm_r");
        foreach (var s in epInset)
        {
            var at = s.BoundCenter + s.InsetAxis * 0.5;
            Assert.True(epaul.PartField(at, s.InsetParent!) > 0, $"{s.Part} has no pocket in {s.InsetParent}");
            Assert.True(epaul.PartField(at, s.Part!) < 0, $"{s.Part} is missing");
            Assert.True(epaul.PartField(at, "body") > 0, $"{s.Part} is in the body");
            Assert.True(epaul.PartField(s.BoundCenter - s.InsetAxis * 0.2, s.InsetParent!) < 0, $"{s.Part} is not on the surface");
        }
    }

    [Fact]
    public void Mistakes_name_the_allowed_values()
    {
        var hat = Assert.Throws<InvalidOperationException>(() =>
            Kits.Make("nutcracker", Request(new JsonObject { ["hat"] = "top hat" })));
        Assert.Contains("hat is shako, crown, bearskin or helmet", hat.Message);

        var height = Assert.Throws<InvalidOperationException>(() =>
            Kits.Make("nutcracker", Request(height: 50)));
        Assert.Contains("120", height.Message);
        Assert.Contains("400", height.Message);

        var color = Assert.Throws<InvalidOperationException>(() =>
            Kits.Make("nutcracker", Request(colors: new JsonObject { ["jacket"] = 7 })));
        Assert.Contains("jacket", color.Message);
        Assert.Contains("1 to 4", color.Message);

        var kit = Assert.Throws<InvalidOperationException>(() => Kits.Make("dragon", Request()));
        Assert.Contains("nutcracker", kit.Message);
    }

    [Fact]
    public void Colours_go_to_the_right_parts()
    {
        var m = ParseKit(Request(colors: new JsonObject { ["jacket"] = 1, ["trim"] = 4 }), detail: 0.8);
        Assert.Equal(1, m.PartColor("body"));
        Assert.Equal(4, m.PartColor("belt"));
        var buttons = m.PartNames.Where(p => p.StartsWith("button", StringComparison.OrdinalIgnoreCase)).ToList();
        Assert.Equal(4, buttons.Count);
        Assert.All(buttons, p => Assert.Equal(4, m.PartColor(p)));
    }
}
