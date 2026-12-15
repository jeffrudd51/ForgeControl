using System.Globalization;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// Kits for Claude: a printable figure in parts from a few options. It only writes the sculpt JSON (the same shape
/// list the sculpt tool takes), so sculpting, pictures and plates use the existing path.
/// </summary>
public static class Kits
{
    // Proportions as fractions of H (the vertical bands are fractions of R = H - base height).
    //                        classic  chunky
    // base height            0.060    0.060
    // base margin            0.050    0.050
    // boot / leg / body / head / hat (of R)
    //                        0.095    0.105
    //                        0.085    0.070
    //                        0.325    0.285
    //                        0.180    0.225
    //                        0.315    0.315
    // boot x, w, d           0.062    0.072   /  0.088  0.108  /  0.075  0.092  /  0.018  0.022
    // leg radius, top x      0.045    0.056   /  0.040  0.050
    // hip radius, height     0.070    0.086   /  0.055  0.060
    // body waist/chest/top   0.080    0.098   /  0.090  0.110  /  0.075  0.092
    // arm radius, hand       0.045    0.055   /  0.065  0.072
    // hand forward           0.025    0.025
    // head radius            0.095    0.115
    // shako radius           0.105    0.125
    // nose, eye, button      0.032    0.038   /  0.014  0.017  /  0.016  0.019
    sealed record Proportions
    {
        public double BaseH { get; init; }
        public double BaseMargin { get; init; }
        public double Boot { get; init; }
        public double Leg { get; init; }
        public double Body { get; init; }
        public double Head { get; init; }
        public double Hat { get; init; }
        public double BootX { get; init; }
        public double BootW { get; init; }
        public double BootD { get; init; }
        public double BootTopW { get; init; }
        public double BootTopD { get; init; }
        public double BootRound { get; init; }
        public double LegR { get; init; }
        public double LegTopX { get; init; }
        public double HipR { get; init; }
        public double HipH { get; init; }
        public double BodyWaistR { get; init; }
        public double BodyChestR { get; init; }
        public double BodyTopR { get; init; }
        public double ArmR { get; init; }
        public double HandR { get; init; }
        public double HandForward { get; init; }
        public double ArmTopDrop { get; init; }
        public double WristLift { get; init; }
        public double ShoulderJoin { get; init; }
        public double HeadR { get; init; }
        public double HatR { get; init; }
        public double NoseR { get; init; }
        public double EyeR { get; init; }
        public double ButtonR { get; init; }
    }

    static readonly Proportions Classic = new()
    {
        BaseH = 0.06, BaseMargin = 0.05,
        Boot = 0.095, Leg = 0.085, Body = 0.325, Head = 0.18, Hat = 0.315,
        BootX = 0.062, BootW = 0.088, BootD = 0.108, BootTopW = 0.075, BootTopD = 0.092, BootRound = 0.018,
        LegR = 0.045, LegTopX = 0.040, HipR = 0.070, HipH = 0.055,
        BodyWaistR = 0.080, BodyChestR = 0.090, BodyTopR = 0.075,
        ArmR = 0.045, HandR = 0.065, HandForward = 0.025, ArmTopDrop = 0.020, WristLift = 0.05, ShoulderJoin = 0.75,
        HeadR = 0.095, HatR = 0.105, NoseR = 0.032, EyeR = 0.014, ButtonR = 0.016,
    };

    static readonly Proportions Chunky = new()
    {
        BaseH = 0.06, BaseMargin = 0.05,
        Boot = 0.105, Leg = 0.070, Body = 0.285, Head = 0.225, Hat = 0.315,
        BootX = 0.072, BootW = 0.108, BootD = 0.128, BootTopW = 0.092, BootTopD = 0.112, BootRound = 0.022,
        LegR = 0.056, LegTopX = 0.050, HipR = 0.086, HipH = 0.060,
        BodyWaistR = 0.098, BodyChestR = 0.110, BodyTopR = 0.092,
        ArmR = 0.055, HandR = 0.072, HandForward = 0.025, ArmTopDrop = 0.020, WristLift = 0.05, ShoulderJoin = 0.75,
        HeadR = 0.115, HatR = 0.125, NoseR = 0.038, EyeR = 0.017, ButtonR = 0.019,
    };

    /// <summary>Body radius against height along the body, as fractions of H against 0 (waist) .. 1 (neck).</summary>
    static (double T, double R)[] BodyShape(Proportions p) =>
    [
        (0.0, p.BodyWaistR),
        (0.15, p.BodyWaistR + 0.4 * (p.BodyChestR - p.BodyWaistR)),
        (0.55, p.BodyChestR),
        (0.78, p.BodyChestR),
        (1.0, p.BodyTopR),
    ];

    /// <summary>Head radius against height along the head, as fractions of H against 0 (neck) .. 1 (hat seam).</summary>
    static (double T, double R)[] HeadShape(Proportions p) =>
    [
        (0.0, 0.94 * p.HeadR),
        (0.25, p.HeadR),
        (0.62, p.HeadR),
        (0.82, 0.90 * p.HeadR),
        (1.0, 0.74 * p.HeadR),
    ];

    static double Lerp((double T, double R)[] shape, double t)
    {
        if (t <= shape[0].T) return shape[0].R;
        for (var i = 1; i < shape.Length; i++)
        {
            if (t > shape[i].T) continue;
            var (t0, r0) = shape[i - 1];
            var (t1, r1) = shape[i];
            return r0 + (r1 - r0) * (t - t0) / (t1 - t0);
        }
        return shape[^1].R;
    }

    static string Words(IReadOnlyList<string> words) =>
        words.Count <= 1 ? string.Join("", words)
        : words.Count == 2 ? $"{words[0]} or {words[1]}"
        : string.Join(", ", words.Take(words.Count - 1)) + " or " + words[^1];

    static double Number(JsonNode? node, string what) =>
        node is JsonValue v && (v.TryGetValue<double>(out var d) || double.TryParse(v.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) && double.IsFinite(d)
            ? d : throw new InvalidOperationException($"{what} needs a number.");

    static string Choice(JsonObject opt, string name, string fallback, params string[] allowed)
    {
        if (opt[name] is not { } node) return fallback;
        var value = node is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim().ToLowerInvariant() : "";
        if (!allowed.Contains(value)) throw new InvalidOperationException($"{name} is {Words(allowed)}.");
        return value;
    }

    static bool Flag(JsonObject opt, string name, bool fallback)
    {
        if (opt[name] is not { } node) return fallback;
        if (node is JsonValue v && v.TryGetValue<bool>(out var b)) return b;
        throw new InvalidOperationException($"{name} is true or false.");
    }

    static int Count(JsonObject opt, string name, int min, int max, int fallback)
    {
        if (opt[name] is not { } node) return fallback;
        var d = Number(node, name);
        if (d != Math.Floor(d) || d < min || d > max) throw new InvalidOperationException($"{name} is {min} to {max}.");
        return (int)d;
    }

    /// <summary>The kit named: only "nutcracker" today.</summary>
    public static JsonArray Make(string kit, JsonObject request)
    {
        var name = (kit ?? "").Trim().ToLowerInvariant();
        if (name != "nutcracker")
            throw new InvalidOperationException($"Unknown kit \"{kit}\". The kit is \"nutcracker\".");
        return Nutcracker(request);
    }

    /// <summary>
    /// The nutcracker kit's sculpt JSON: a figure in parts, one colour each, that plugs together.
    /// <paramref name="request"/> is the tool's argument object: <c>height</c>, <c>options</c> and <c>colors</c>.
    /// </summary>
    public static JsonArray Nutcracker(JsonObject request)
    {
        var height = 200.0;
        if (request["height"] is { } hv)
        {
            height = Number(hv, "height");
            if (height is < 120 or > 400) throw new InvalidOperationException("height is 120 to 400 mm.");
        }
        JsonObject opt;
        if (request["options"] is null) opt = [];
        else if (request["options"] is JsonObject oo) opt = oo;
        else throw new InvalidOperationException("\"options\" needs an object.");
        string[] optionNames = ["style", "base", "buttons", "gloves", "epaulettes", "moustache", "beard", "hair", "hat", "holds"];
        foreach (var kv in opt)
            if (!optionNames.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
                throw new InvalidOperationException($"Unknown nutcracker option \"{kv.Key}\". Options are {Words(optionNames)}.");
        var style = Choice(opt, "style", "classic", "classic", "chunky");
        var baseKind = Choice(opt, "base", "round", "round", "square", "none");
        var hatKind = Choice(opt, "hat", "shako", "shako", "crown", "bearskin", "helmet");
        var holds = Choice(opt, "holds", "none", "none", "sword", "staff", "sceptre");
        var beardKind = Choice(opt, "beard", "short", "short", "long", "none");
        var hairKind = Choice(opt, "hair", "sides", "sides", "none");
        var buttons = Count(opt, "buttons", 0, 6, 4);
        var gloves = Flag(opt, "gloves", true);
        var epaulettes = Flag(opt, "epaulettes", false);
        var moustache = Flag(opt, "moustache", true);

        string[] roles = ["jacket", "trousers", "boots", "skin", "hair", "hat", "trim"];
        var colors = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
        {
            ["jacket"] = 1, ["trousers"] = 2, ["boots"] = 2, ["skin"] = 3, ["hair"] = 4, ["hat"] = 2, ["trim"] = 4,
        };
        if (request["colors"] is JsonObject co)
        {
            foreach (var kv in co)
            {
                if (!roles.Contains(kv.Key, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"Unknown colour role \"{kv.Key}\". Roles are {Words(roles)}.");
                var n = Number(kv.Value, $"colors.{kv.Key}");
                if (n != Math.Floor(n) || n < 1 || n > 4) throw new InvalidOperationException($"colors.{kv.Key} is 1 to 4.");
                colors[kv.Key] = (int)n;
            }
        }
        else if (request["colors"] is not null)
            throw new InvalidOperationException("\"colors\" needs an object of role: slot.");
        int Col(string role) => colors[role];

        // ---- layout: bottom to top (all heights in mm) ----
        var p = style == "chunky" ? Chunky : Classic;
        double H = height;
        var hasBase = baseKind != "none";
        var baseH = hasBase ? p.BaseH * H : 0;
        var R = H - baseH;
        var soleZ = baseH;
        var bootTop = soleZ + p.Boot * R;
        var waistZ = bootTop + p.Leg * R;
        var bodyHmm = p.Body * R;
        var shoulderZ = waistZ + bodyHmm;
        var headHmm = p.Head * R;
        var headTop = shoulderZ + headHmm;
        var hatHmm = p.Hat * R;
        var bodyShape = BodyShape(p);
        var headShape = HeadShape(p);
        double BodyRadiusAtZ(double z) => Lerp(bodyShape, Math.Clamp((z - waistZ) / bodyHmm, 0, 1)) * H;
        double HeadRadiusAtZ(double z) => Lerp(headShape, Math.Clamp((z - shoulderZ) / headHmm, 0, 1)) * H;

        var shapes = new List<JsonObject>();
        var joins = new List<JsonObject>();

        // ---- shape builders ----
        static double Q(double v) => Math.Round(v, 3);
        JsonArray V3(double x, double y, double z) => new(Q(x), Q(y), Q(z));
        JsonArray V2(double x, double y) => new(Q(x), Q(y));
        void Tag(JsonObject o, string part, int color, bool inset = false, string? name = null, bool subtract = false)
        {
            if (part.Length > 0) o["part"] = part;
            if (color > 0) o["color"] = color;
            if (inset) { o["inset"] = true; if (name is { Length: > 0 }) o["name"] = name; }
            if (subtract) o["subtract"] = true;
        }
        JsonObject Sphere(double x, double y, double z, double r, string part, int color, bool inset = false, string? name = null)
        {
            var o = new JsonObject { ["type"] = "sphere", ["center"] = V3(x, y, z), ["radius"] = Q(r) };
            Tag(o, part, color, inset, name);
            return o;
        }
        JsonObject Ellipsoid(double x, double y, double z, double rx, double ry, double rz, string part, int color, bool inset = false, string? name = null)
        {
            var o = new JsonObject { ["type"] = "ellipsoid", ["center"] = V3(x, y, z), ["radii"] = V3(rx, ry, rz) };
            Tag(o, part, color, inset, name);
            return o;
        }
        JsonObject Capsule(double ax, double ay, double az, double bx, double by, double bz, double r, string part, int color)
        {
            var o = new JsonObject { ["type"] = "capsule", ["from"] = V3(ax, ay, az), ["to"] = V3(bx, by, bz), ["radius"] = Q(r) };
            Tag(o, part, color);
            return o;
        }
        JsonObject Cylinder(double ax, double ay, double az, double bx, double by, double bz, double r, string part, int color, bool subtract = false)
        {
            var o = new JsonObject { ["type"] = "cylinder", ["from"] = V3(ax, ay, az), ["to"] = V3(bx, by, bz), ["radius"] = Q(r) };
            Tag(o, part, subtract ? 0 : color, subtract: subtract);
            return o;
        }
        JsonObject Box(double x, double y, double z, double sx, double sy, double sz, double round, string part, int color,
                       bool subtract = false, bool inset = false, string? name = null, double furDepth = 0)
        {
            var o = new JsonObject { ["type"] = "box", ["center"] = V3(x, y, z), ["size"] = V3(sx, sy, sz), ["round"] = Q(round) };
            Tag(o, part, subtract ? 0 : color, inset, name, subtract);
            if (furDepth > 0)
                o["texture"] = new JsonObject { ["type"] = "fur", ["depth"] = Q(furDepth), ["size"] = Q(0.02 * H), ["direction"] = new JsonArray(0, 0, 1) };
            return o;
        }
        JsonObject Cone(double x, double y, double zFrom, double zTo, double r, string part, int color)
        {
            var o = new JsonObject { ["type"] = "cone", ["from"] = V3(x, y, zFrom), ["to"] = V3(x, y, zTo), ["radius"] = Q(r) };
            Tag(o, part, color);
            return o;
        }
        JsonObject Revolve(double zBase, (double R, double Z)[] profile, string part, int color, bool subtract = false)
        {
            var prof = new JsonArray(profile.Select(pt => (JsonNode?)V2(pt.R, pt.Z)).ToArray());
            var o = new JsonObject { ["type"] = "revolve", ["center"] = V3(0, 0, zBase), ["profile"] = prof };
            Tag(o, part, subtract ? 0 : color, subtract: subtract);
            return o;
        }
        JsonObject Loft(double x, double y, double zFrom, double zTo, double w0, double d0, double w1, double d1, double round, string part, int color)
        {
            var o = new JsonObject
            {
                ["type"] = "loft", ["from"] = V3(x, y, zFrom), ["to"] = V3(x, y, zTo),
                ["size_from"] = V2(w0, d0), ["size_to"] = V2(w1, d1), ["round"] = Q(round),
            };
            Tag(o, part, color);
            return o;
        }
        JsonObject Extrude(double zMid, double h, (double X, double Y)[] outline, double bevel, string part, int color)
        {
            var ol = new JsonArray(outline.Select(pt => (JsonNode?)V2(pt.X, pt.Y)).ToArray());
            var o = new JsonObject { ["type"] = "extrude", ["center"] = V3(0, 0, zMid), ["outline"] = ol, ["height"] = Q(h), ["bevel"] = Q(bevel) };
            Tag(o, part, color);
            return o;
        }
        void J(string a, string b, double x, double y, double z, double dx, double dy, double dz, double size)
        {
            var o = new JsonObject
            {
                ["type"] = "join", ["a"] = a, ["b"] = b, ["at"] = V3(x, y, z),
                ["axis"] = V3(dx, dy, dz), ["size"] = size,
            };
            if (H >= 200) o["join"] = "connector";
            joins.Add(o);
        }
        void HatBandRing(double inner, double outer, double z0, double z1)
        {
            shapes.Add(Cylinder(0, 0, z0, 0, 0, z1, outer, "hat_band", Col("trim")));
            shapes.Add(Cylinder(0, 0, z0 - 1, 0, 0, z1 + 1, inner, "hat_band", 0, subtract: true));
            // Open at the back and clipped on, like the belt: the band goes on from behind.
            var openY = inner * 0.8;
            var cutD = outer + 0.03 * H;
            shapes.Add(Box(0, openY + cutD / 2, (z0 + z1) / 2, outer * 3, cutD, (z1 - z0) + 0.02 * H, 0, "hat_band", 0, subtract: true));
        }
        void HatBandBox(double innerW, double innerD, double outerW, double outerD, double z0, double z1)
        {
            var mid = (z0 + z1) / 2;
            shapes.Add(Box(0, 0, mid, outerW, outerD, z1 - z0, 0, "hat_band", Col("trim")));
            shapes.Add(Box(0, 0, mid, innerW, innerD, z1 - z0 + 2, 0, "hat_band", 0, subtract: true));
            // Open at the back, so it goes on from behind.
            var openY = 0.4 * innerD;
            var cutD = outerD / 2 + 0.05 * H;
            shapes.Add(Box(0, openY + cutD / 2, mid, outerW * 2, cutD, (z1 - z0) + 0.02 * H, 0, "hat_band", 0, subtract: true));
        }

        // ---- base (a separate plate the boots stand on) ----
        if (hasBase)
        {
            var stanceHalf = (p.BootX + p.BootW / 2) * H;
            var b = stanceHalf + p.BaseMargin * H;
            var ch = Math.Min(0.01 * H, baseH * 0.25);
            if (baseKind == "round")
                shapes.Add(Revolve(0, [(b - ch, 0), (b, ch), (b, baseH - ch), (b - ch, baseH)], "base", Col("boots")));
            else
                shapes.Add(Extrude(baseH / 2, baseH, [(-b, -b), (b, -b), (b, b), (-b, b)], ch, "base", Col("boots")));
        }

        // ---- boots and legs ----
        shapes.Add(Loft(p.BootX * H, 0, soleZ, bootTop, p.BootW * H, p.BootD * H, p.BootTopW * H, p.BootTopD * H, p.BootRound * H, "boots_l", Col("boots")));
        shapes.Add(Loft(-p.BootX * H, 0, soleZ, bootTop, p.BootW * H, p.BootD * H, p.BootTopW * H, p.BootTopD * H, p.BootRound * H, "boots_r", Col("boots")));
        shapes.Add(Capsule(p.BootX * H, 0, bootTop, p.LegTopX * H, 0, waistZ, p.LegR * H, "legs", Col("trousers")));
        shapes.Add(Capsule(-p.BootX * H, 0, bootTop, -p.LegTopX * H, 0, waistZ, p.LegR * H, "legs", Col("trousers")));
        shapes.Add(Cylinder(0, 0, waistZ - p.HipH * H, 0, 0, waistZ, p.HipR * H, "legs", Col("trousers")));

        // ---- body (the jacket), belt and buttons ----
        shapes.Add(Revolve(waistZ,
            bodyShape.Select(pt => (pt.R * H, pt.T * bodyHmm)).ToArray(), "body", Col("jacket")));

        var beltZ = waistZ + 0.15 * bodyHmm;
        var beltH = 0.03 * H;
        var beltBodyR = Math.Max(BodyRadiusAtZ(beltZ - beltH / 2), BodyRadiusAtZ(beltZ + beltH / 2));
        var beltInner = beltBodyR + 0.15;
        var beltOuter = beltInner + 0.013 * H;
        shapes.Add(Cylinder(0, 0, beltZ - beltH / 2, 0, 0, beltZ + beltH / 2, beltOuter, "belt", Col("trim")));
        shapes.Add(Cylinder(0, 0, beltZ - beltH / 2 - 1, 0, 0, beltZ + beltH / 2 + 1, beltInner, "belt", 0, subtract: true));
        // Open at the back (a C-shaped band), so it clips around the waist instead of sliding over the chest.
        var openY = beltInner * 0.8;
        var cutD = beltOuter + 0.03 * H;
        shapes.Add(Box(0, openY + cutD / 2, beltZ, beltOuter * 3, cutD, beltH + 0.02 * H, 0, "belt", 0, subtract: true));

        for (var k = 0; k < buttons; k++)
        {
            var t = buttons == 1 ? 0.48 : 0.70 - (0.70 - 0.26) * k / (buttons - 1);
            var bz = waistZ + t * bodyHmm;
            shapes.Add(Sphere(0, -BodyRadiusAtZ(bz), bz, p.ButtonR * H, "body", Col("trim"), inset: true, name: $"button {k + 1}"));
        }

        // ---- arms, hands and epaulettes ----
        var armR = p.ArmR * H;
        var plane = p.BodyChestR * H;
        var armX = plane + armR / 2;
        var armTop = shoulderZ - p.ArmTopDrop * H;
        var wristZ = waistZ + p.WristLift * R;
        var handZ = wristZ - 0.015 * H;
        // The hands sit a little forward of the arms, so a held item can pass through the fist in front of the arm.
        var handY = -p.HandForward * H;
        var shoulderJoinZ = waistZ + p.ShoulderJoin * bodyHmm;
        // A bare hand's wrist connector sits a little outboard, clear of the arm's flat shoulder face.
        var wristX = armX + (gloves ? 0 : 0.011 * H);
        shapes.Add(Cylinder(armX, 0, wristZ, armX, 0, armTop, armR, "arm_l", Col("jacket")));
        shapes.Add(Cylinder(-armX, 0, wristZ, -armX, 0, armTop, armR, "arm_r", Col("jacket")));
        if (gloves)
        {
            shapes.Add(Sphere(armX, handY, handZ, p.HandR * H, "arm_l", Col("jacket")));
            shapes.Add(Sphere(-armX, handY, handZ, p.HandR * H, "arm_r", Col("jacket")));
        }
        else
        {
            shapes.Add(Sphere(armX, handY, handZ, p.HandR * H, "hand_l", Col("skin")));
            shapes.Add(Sphere(-armX, handY, handZ, p.HandR * H, "hand_r", Col("skin")));
        }
        if (epaulettes)
        {
            // On top of the arms, as insets in each arm part.
            shapes.Add(Ellipsoid(armX, 0, armTop, 0.028 * H, 0.040 * H, 0.014 * H, "arm_l", Col("trim"), inset: true, name: "epaulette_l"));
            shapes.Add(Ellipsoid(-armX, 0, armTop, 0.028 * H, 0.040 * H, 0.014 * H, "arm_r", Col("trim"), inset: true, name: "epaulette_r"));
        }

        // ---- head, face and hair ----
        shapes.Add(Revolve(shoulderZ, headShape.Select(pt => (pt.R * H, pt.T * headHmm)).ToArray(), "head", Col("skin")));
        var mouthZ = shoulderZ + 0.30 * headHmm;
        shapes.Add(Box(0, -HeadRadiusAtZ(mouthZ) + 0.004 * H, mouthZ, 0.075 * H, 0.018 * H, 0.008 * H, 0.003 * H, "head", 0, subtract: true));
        var noseZ = shoulderZ + 0.55 * headHmm;
        shapes.Add(Sphere(0, -HeadRadiusAtZ(noseZ), noseZ, p.NoseR * H, "head", Col("skin"), inset: true, name: "nose"));
        var eyeZ = shoulderZ + 0.72 * headHmm;
        shapes.Add(Sphere(0.035 * H, -HeadRadiusAtZ(eyeZ), eyeZ, p.EyeR * H, "head", Col("hair"), inset: true, name: "eye_l"));
        shapes.Add(Sphere(-0.035 * H, -HeadRadiusAtZ(eyeZ), eyeZ, p.EyeR * H, "head", Col("hair"), inset: true, name: "eye_r"));
        if (moustache)
        {
            var mz = shoulderZ + 0.42 * headHmm;
            var my = -HeadRadiusAtZ(mz);
            shapes.Add(Ellipsoid(0.026 * H, my, mz, 0.036 * H, 0.016 * H, 0.014 * H, "head", Col("hair"), inset: true, name: "moustache"));
            shapes.Add(Ellipsoid(-0.026 * H, my, mz, 0.036 * H, 0.016 * H, 0.014 * H, "head", Col("hair"), inset: true, name: "moustache"));
        }
        if (beardKind != "none")
        {
            var bz = shoulderZ + 0.16 * headHmm;
            shapes.Add(Ellipsoid(0, -HeadRadiusAtZ(bz), bz, 0.070 * H, 0.022 * H, 0.040 * H, "head", Col("hair"), inset: true, name: "beard"));
            if (beardKind == "long")
            {
                var lz = shoulderZ - 0.04 * H;
                var ly = -(BodyRadiusAtZ(lz) + 0.004 * H);
                shapes.Add(Ellipsoid(0, ly, lz, 0.055 * H, 0.020 * H, 0.080 * H, "head", Col("hair"), inset: true, name: "beard"));
            }
        }
        if (hairKind == "sides")
        {
            var hairTopZ = headTop - 0.01 * H;
            var hairBottomZ = headTop - 0.05 * H;
            // A thin ring round the head, just proud of it: the head's own size, so it shows on both styles.
            var hairOuter = Math.Max(HeadRadiusAtZ(hairBottomZ), HeadRadiusAtZ(hairTopZ)) + 0.010 * H;
            shapes.Add(Cylinder(0, 0, hairBottomZ, 0, 0, hairTopZ, hairOuter, "hair", Col("hair")));
            // Hollow out the ring to follow the head's own profile (it bulges in the middle), 0.15 mm clear all round.
            var t0 = Math.Clamp((hairBottomZ - shoulderZ) / headHmm, 0, 1);
            var t1 = Math.Clamp((hairTopZ - shoulderZ) / headHmm, 0, 1);
            var ts = new SortedSet<double> { t0, t1 };
            foreach (var pt in headShape) if (pt.T > t0 && pt.T < t1) ts.Add(pt.T);
            var hairCut = new List<(double R, double Z)> { (0, 0) };
            foreach (var t in ts) hairCut.Add((Lerp(headShape, t) * H + 0.15, shoulderZ + t * headHmm - hairBottomZ));
            hairCut.Add((0, hairTopZ - hairBottomZ));
            shapes.Add(Revolve(hairBottomZ, hairCut.ToArray(), "hair", 0, subtract: true));
        }

        // ---- hat and its band ----
        var hatBaseZ = headTop;
        var hatR = p.HatR * H;
        var bandH = 0.03 * H;
        switch (hatKind)
        {
            case "shako":
            {
                var lipH = 0.02 * H;
                var shakoTop = H - 0.025 * H;
                shapes.Add(Cylinder(0, 0, hatBaseZ, 0, 0, shakoTop, hatR, "hat", Col("hat")));
                shapes.Add(Cylinder(0, 0, hatBaseZ, 0, 0, hatBaseZ + lipH, hatR + 0.007 * H, "hat", Col("hat")));
                // The peak (visor) at the front, under the band.
                shapes.Add(Box(0, -(hatR + 0.006 * H), hatBaseZ + 0.016 * H, 0.070 * H, 0.032 * H, 0.012 * H, 0.004 * H, "hat", Col("hat")));
                // The plume at the front, up to the top of the figure.
                var plumeR = 0.020 * H;
                var plumeY = -(hatR + 0.008 * H);
                shapes.Add(Capsule(0, plumeY, H - 0.105 * H, 0, plumeY, H - plumeR, plumeR, "hat", Col("hat")));
                // Above the peak and the lip, clipped on from behind: its inner opening clears the hat by 0.15 mm.
                var bandInner = hatR + 0.15;
                var bandZ0 = hatBaseZ + 0.024 * H;
                HatBandRing(bandInner, bandInner + 0.013 * H, bandZ0, bandZ0 + bandH);
                break;
            }
            case "crown":
            {
                var outer = 0.098 * H;
                var inner = 0.070 * H;
                var floorH = 0.055 * H;
                var lipH = 0.015 * H;
                var ringTop = hatBaseZ + 0.115 * H;
                shapes.Add(Cylinder(0, 0, hatBaseZ, 0, 0, ringTop, outer, "hat", Col("hat")));
                shapes.Add(Cylinder(0, 0, hatBaseZ + floorH, 0, 0, ringTop + 1, inner, "hat", 0, subtract: true));
                shapes.Add(Cylinder(0, 0, hatBaseZ, 0, 0, hatBaseZ + lipH, outer + 0.007 * H, "hat", Col("hat")));
                var pointRad = (inner + outer) / 2;
                for (var i = 0; i < 5; i++)
                {
                    var ang = -Math.PI / 2 + 2 * Math.PI * i / 5;
                    shapes.Add(Cone(pointRad * Math.Cos(ang), pointRad * Math.Sin(ang), ringTop - 0.01 * H, H, 0.022 * H, "hat", Col("hat")));
                }
                // Below the points and above the lip, clipped on from behind; clear of the crown by 0.15 mm.
                var bandInner = outer + 0.15;
                var bandZ0 = hatBaseZ + 0.017 * H;
                HatBandRing(bandInner, bandInner + 0.013 * H, bandZ0, bandZ0 + bandH);
                break;
            }
            case "bearskin":
            {
                var blockW = 0.20 * H;
                var blockD = 0.175 * H;
                var lipH = 0.016 * H;
                var furDepth = 0.003 * H;
                shapes.Add(Box(0, 0, hatBaseZ + hatHmm / 2, blockW, blockD, hatHmm, 0.045 * H, "hat", Col("hat"), furDepth: furDepth));
                shapes.Add(Box(0, 0, hatBaseZ + lipH / 2, blockW + 0.012 * H, blockD + 0.012 * H, lipH, 0.006 * H, "hat", Col("hat")));
                // Clear of the fur too, and above the lip: clipped on from behind.
                var bandInnerW = blockW + 2 * (furDepth + 0.15);
                var bandInnerD = blockD + 2 * (furDepth + 0.15);
                var bandZ0 = hatBaseZ + 0.018 * H;
                HatBandBox(bandInnerW, bandInnerD, bandInnerW + 2 * 0.013 * H, bandInnerD + 2 * 0.013 * H, bandZ0, bandZ0 + bandH);
                break;
            }
            case "helmet":
            {
                var lipH = 0.015 * H;
                var domeR = 0.105 * H;
                shapes.Add(Ellipsoid(0, 0, hatBaseZ, domeR, domeR, domeR, "hat", Col("hat")));
                shapes.Add(Cone(0, 0, hatBaseZ + 0.06 * H, H, 0.020 * H, "hat", Col("hat")));
                shapes.Add(Cylinder(0, 0, hatBaseZ, 0, 0, hatBaseZ + lipH, domeR + 0.007 * H, "hat", Col("hat")));
                // The dome narrows upward: clear of its widest point in the band's height.
                var bandZ0 = hatBaseZ + 0.017 * H;
                var domeAtBand = Math.Sqrt(domeR * domeR - (bandZ0 - hatBaseZ) * (bandZ0 - hatBaseZ));
                var bandInner = domeAtBand + 0.15;
                HatBandRing(bandInner, bandInner + 0.013 * H, bandZ0, bandZ0 + bandH);
                break;
            }
        }

        // ---- what the right hand holds (its own part), through a hole in the fist ----
        if (holds != "none")
        {
            var hx = -armX;
            var part = holds;
            var color = Col("trim");
            double gripW = holds == "sword" ? 0.018 * H : holds == "staff" ? 0.024 * H : 0.020 * H;
            double gripRound = holds == "sword" ? 0.004 * H : holds == "staff" ? 0.007 * H : 0.006 * H;
            // The grip's far corner from its axis: it must clear the arm above the hand.
            var rodR = (gripW / 2 - gripRound) * Math.Sqrt(2) + gripRound;
            var hy = -(p.ArmR * H + rodR + 0.002 * H);
            // A hole through the right hand along the grip, 0.15 mm a side.
            var handPart = gloves ? "arm_r" : "hand_r";
            shapes.Add(Box(hx, hy, handZ, gripW + 0.3, gripW + 0.3, 0.16 * H, gripRound + 0.15, handPart, 0, subtract: true));
            if (holds == "sword")
            {
                // Grip through the fist, guard just above it, blade above.
                shapes.Add(Box(hx, hy, handZ - 0.006 * H, 0.018 * H, 0.018 * H, 0.138 * H, 0.004 * H, part, color));
                shapes.Add(Box(hx, hy, handZ + 0.070 * H, 0.070 * H, 0.020 * H, 0.014 * H, 0.004 * H, part, color));
                shapes.Add(Box(hx, hy, handZ + 0.177 * H, 0.036 * H, 0.012 * H, 0.20 * H, 0.004 * H, part, color));
            }
            else if (holds == "staff")
            {
                var bottom = hasBase ? baseH : 0;
                var top = handZ + 0.34 * H;
                shapes.Add(Loft(hx, hy, bottom, top, 0.024 * H, 0.024 * H, 0.024 * H, 0.024 * H, 0.007 * H, part, color));
                shapes.Add(Box(hx, hy, top, 0.036 * H, 0.036 * H, 0.03 * H, 0.008 * H, part, color));
            }
            else
            {
                var bottom = handZ - 0.075 * H;
                var top = handZ + 0.19 * H;
                shapes.Add(Loft(hx, hy, bottom, top, 0.020 * H, 0.020 * H, 0.020 * H, 0.020 * H, 0.006 * H, part, color));
                shapes.Add(Box(hx, hy, handZ + 0.17 * H, 0.064 * H, 0.020 * H, 0.012 * H, 0.005 * H, part, color));
                shapes.Add(Box(hx, hy, handZ + 0.205 * H, 0.036 * H, 0.036 * H, 0.036 * H, 0.012 * H, part, color));
            }
        }

        // ---- joins ----
        if (hasBase)
        {
            J("boots_l", "base", p.BootX * H, 0, soleZ, 0, 0, 1, 5);
            J("boots_r", "base", -p.BootX * H, 0, soleZ, 0, 0, 1, 5);
        }
        J("legs", "boots_l", p.BootX * H, 0, bootTop, 0, 0, 1, 5);
        J("legs", "boots_r", -p.BootX * H, 0, bootTop, 0, 0, 1, 5);
        J("body", "legs", 0, 0, waistZ, 0, 0, 1, 6);
        J("arm_l", "body", plane, 0, shoulderJoinZ, 1, 0, 0, 5);
        J("arm_r", "body", -plane, 0, shoulderJoinZ, -1, 0, 0, 5);
        J("head", "body", 0, 0, shoulderZ, 0, 0, 1, 6);
        J("hat", "head", 0, 0, headTop, 0, 0, 1, 6);
        if (!gloves)
        {
            J("arm_l", "hand_l", wristX, 0, wristZ, 0, 0, 1, 5);
            J("arm_r", "hand_r", -wristX, 0, wristZ, 0, 0, 1, 5);
        }

        var result = new JsonArray();
        foreach (var s in shapes) result.Add(s);
        foreach (var j in joins) result.Add(j);
        return result;
    }
}
