using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using System.Windows;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>
/// ForgeControl's own tools for the Claude panel: slicing (<see cref="ClaudeSlicer"/>), printing (a Library plate, a
/// sliced file, the queue) and the
/// tweaks Claude makes while you print (Z offset, temperatures, fan, speed, flow, pause/resume). ForgeControl carries
/// each one out with the same checks as its own buttons and within set limits, so they can run without an Allow card;
/// anything outside them (raw G-code, macros, config files) still goes through the card.
/// </summary>
public static class ClaudeTools
{
    static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Limits: Z offset per step and in total (from where it was when Claude first moved it), temperatures, percentages.</summary>
    public const double ZStepMax = 0.1, ZTotalMax = 0.5, NozzleMin = 150, NozzleMax = 300, BedMax = 110;
    public const int SpeedMin = 50, SpeedMax = 200, FlowMin = 80, FlowMax = 120;

    static readonly Dictionary<string, double> ZBase = new(StringComparer.OrdinalIgnoreCase);

    static JsonObject Str(string desc) => new() { ["type"] = "string", ["description"] = desc };
    static JsonObject Num(string desc) => new() { ["type"] = "number", ["description"] = desc };
    static JsonObject Tool(string name, string desc, JsonObject props, params string[] required) => new()
    {
        ["name"] = name,
        ["description"] = desc,
        ["inputSchema"] = new JsonObject
        {
            ["type"] = "object",
            ["properties"] = props,
            ["required"] = new JsonArray(required.Select(r => (JsonNode?)JsonValue.Create(r)).ToArray()),
        },
    };

    const string Ask = " Only when the person asked for it in the chat.";

    /// <summary>Design commands per call.</summary>
    public const int DesignMaxSteps = 10;

    public static JsonArray List() => new()
    {
        Tool("printers", "Every printer: state, current print and progress, each toolhead's loaded filament, plates waiting in its queue, and the real state of its smart plug when one is set (a Shelly plug that follows the chamber light).", new JsonObject()),
        Tool("library", "Find Library projects: number, name, plates (1-based) with their filaments and time. Empty query lists the newest 40.",
            new JsonObject { ["query"] = Str("Words in the name, a collection, or a filament; optional") }),
        Tool("print_plate", "Print a Library project's plate on a printer, the way ForgeControl's Print button does (re-sliced for that printer and your spools when needed, recorded in the Library). The printer must be idle and the filaments loaded must match." + Ask,
            new JsonObject { ["printer"] = Str("Printer name"), ["project"] = Num("Project number (#)"), ["plate"] = Num("Plate number, 1-based (1 for a one-plate project)") },
            "printer", "project", "plate"),
        Tool("print_file", "Print a gcode file sliced for that printer's model in ForgeControl Slicer. The printer must be idle and each toolhead the file uses must hold the right material." + Ask,
            new JsonObject { ["printer"] = Str("Printer name"), ["gcode_path"] = Str("Full path of the .gcode file on this PC") },
            "printer", "gcode_path"),
        Tool("queue_plate", "Put a Library plate at the end of a printer's queue (it starts when the person says the bed is clear)." + Ask,
            new JsonObject { ["printer"] = Str("Printer name"), ["project"] = Num("Project number"), ["plate"] = Num("Plate number, 1-based") },
            "printer", "project", "plate"),
        Tool("start_next", "Start the next plate waiting in a printer's queue: for \"the bed is clear\"." + Ask,
            new JsonObject { ["printer"] = Str("Printer name") }, "printer"),
        Tool("z_offset", $"Nudge the Z offset live (SET_GCODE_OFFSET Z_ADJUST, during a print or before one). Positive raises the nozzle. At most {ZStepMax} mm a step and {ZTotalMax} mm in total from where it was. To keep a new offset for every print, change z_offset in the printer's slicer printer preset instead." + Ask,
            new JsonObject { ["printer"] = Str("Printer name"), ["change_mm"] = Num("Change in mm, e.g. -0.02 to squish more") }, "printer", "change_mm"),
        Tool("set_temperature", $"Set a heater's target: a toolhead (T0–T3) {NozzleMin}–{NozzleMax} °C or 0 for off, or the bed 0–{BedMax} °C." + Ask,
            new JsonObject { ["printer"] = Str("Printer name"), ["heater"] = Str("T0, T1, T2, T3 or bed"), ["celsius"] = Num("Target °C") },
            "printer", "heater", "celsius"),
        Tool("set_fan", "Set the part cooling fan, 0–100 %." + Ask,
            new JsonObject { ["printer"] = Str("Printer name"), ["percent"] = Num("0–100") }, "printer", "percent"),
        Tool("set_speed", $"Set the print speed factor, {SpeedMin}–{SpeedMax} % (100 = as sliced)." + Ask,
            new JsonObject { ["printer"] = Str("Printer name"), ["percent"] = Num($"{SpeedMin}–{SpeedMax}") }, "printer", "percent"),
        Tool("set_flow", $"Set the extrusion (flow) factor, {FlowMin}–{FlowMax} % (100 = as sliced), for the active toolhead." + Ask,
            new JsonObject { ["printer"] = Str("Printer name"), ["percent"] = Num($"{FlowMin}–{FlowMax}") }, "printer", "percent"),
        Tool("pause", "Pause the printer's print." + Ask, new JsonObject { ["printer"] = Str("Printer name") }, "printer"),
        Tool("resume", "Resume the printer's paused print." + Ask, new JsonObject { ["printer"] = Str("Printer name") }, "printer"),
        Tool("skip_part", "Skip one part of a print that is running (or paused) on a printer, so the rest of the plate carries on. The part can't be brought back, and the last part left can't be skipped: cancel the print instead. The printers tool lists each print's parts." + Ask,
            new JsonObject { ["printer"] = Str("Printer name"), ["part"] = Str("Part name or its readable label, from the printers tool") },
            "printer", "part"),
        Tool("slicer_presets", "The slicer's presets: each printer's printer preset and the filament preset matching each loaded spool, then every process and filament preset for the U1.", new JsonObject()),
        Tool("slice_model", "Slice a model or project (.stl, .3mf, .obj, .step) for a printer in the background with ForgeControl Slicer. Uses that printer's printer preset, the process preset given, and a filament preset per filament (by default the preset matching the spool loaded on that toolhead). Nothing is sent to the printer: it returns the gcode path(s) and estimates; print with print_file. Slow for big models (minutes).",
            new JsonObject
            {
                ["printer"] = Str("Printer name"),
                ["model_path"] = Str("Full path of the model or project file on this PC"),
                ["process"] = Str("Process preset name, from slicer_presets"),
                ["filaments"] = Arr("Filament preset names in the model's filament order (filament 1 first); optional, then the loaded spools' presets are used", "string"),
                ["toolheads"] = Arr("Toolhead number (0–3) for each filament, in the same order; optional, default T0, T1…", "number"),
                ["changes"] = new JsonObject { ["type"] = "object", ["description"] = "Process settings to change for this slice only, by the slicer's setting names, e.g. {\"layer_height\": 0.12, \"sparse_infill_density\": \"20%\", \"enable_support\": true}; support_fins (with enable_support off) holds overhangs up with thin break-off fins instead of supports; optional" },
            },
            "printer", "model_path", "process"),
        Tool("open_in_slicer", "Open a model or project (for example slice_model's project) in ForgeControl's Slicer tab, for the person to look at or change. Opening a project there may ask about the one already open." + Ask,
            new JsonObject { ["path"] = Str("Full path of the file on this PC") }, "path"),
        Tool("design_commands", "The Design tab's commands (ForgeControl Slicer's parametric CAD: sketches, extrude, revolve, fillet, chamfer, holes, booleans, patterns, shell…) with their parameters. Read this before the first `design` call.", new JsonObject()),
        Tool("design", $"Model a mechanical part (brackets, boxes, clips, hinges, mounts) in the Slicer tab's Design tab, where the person watches it being built: runs up to {DesignMaxSteps} Design commands, in order, and returns each answer (stops at the first that fails). For figures and other organic shapes use sculpt instead. Starts the slicer if needed. Check your work with describe_scene / measure / mass_properties.",
            new JsonObject
            {
                ["steps"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "Commands to run in order, e.g. [{\"method\":\"sketch_begin\",\"params\":{...}}, …]",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject { ["method"] = Str("Command name, from design_commands"), ["params"] = new JsonObject { ["type"] = "object", ["description"] = "Its parameters" } },
                        ["required"] = new JsonArray("method"),
                    },
                },
            },
            "steps"),
        Tool("sculpt", "Sculpt an organic part (a figure, animal, character, mini, handle, anything rounded and blended) as one smooth printable mesh: soft shapes melted together, or carved out, with optional textures and up to 4 colors. Saves an STL and a preview picture (front, side, top, three-quarter) to read and check, plus close-up pictures where asked. Run it again with changes until the pictures look right, then open_in_slicer the STL (or, with colors, the project it makes). Sizes in mm, Z up, the bed is Z = 0, the figure faces -Y (front) and X = 0 is its middle, left to right. Shapes apply in order; each melts into what came before by its blend.",
            new JsonObject
            {
                ["name"] = Str("File name for the part, e.g. \"raccoon body\""),
                ["shapes"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "Each: {\"type\":\"sphere\",\"center\":[x,y,z],\"radius\":r} | {\"type\":\"ellipsoid\",\"center\":[..],\"radii\":[rx,ry,rz],\"rotate\":[ax,ay,az] degrees, optional} | {\"type\":\"capsule\",\"from\":[..],\"to\":[..],\"radius\":r,\"radius_to\":r2 optional, tapers: limbs, tails, ears} | {\"type\":\"cylinder\",\"from\":[..],\"to\":[..],\"radius\":r, flat ends: pins, holes} | {\"type\":\"box\",\"center\":[..],\"size\":[x,y,z],\"round\":r optional,\"rotate\":[..] optional} | {\"type\":\"torus\",\"center\":[..],\"radius\":ring,\"thickness\":tube radius,\"rotate\":[..] optional} | {\"type\":\"cone\",\"from\":[..],\"to\":[..],\"radius\":r at from,\"radius_to\":r at to (default 0, a point), flat ends, and both stay where asked; a blended cone gets its base rim rounded (no crease ring where it grows out of a body), and a subtracted cone keeps its sharp ends: horns, spikes, hats, noses} | {\"type\":\"wedge\",\"center\":[..],\"size\":[width x, thickness y, height z],\"round\":r optional,\"rotate\":[..] optional, a triangle with its point up (+Z), base width along X, pushed through Y: beaks, ears, cat ears, fins,\"cup\":mm optional (a dish cut into the front (-Y) face: a cupped ear)} | {\"type\":\"tube\",\"points\":[[x,y,z],[..],..] 2 or more,\"radius\":r,\"radius_to\":r at the end optional, a smooth curve through the points: tails, horns, hair locks, arms and legs in a pose, scarves} | {\"type\":\"revolve\",\"center\":[..],\"profile\":[[radius,z],[..],..] 2 or more,\"smooth\":true optional (rounds the profile off),\"rotate\":[..] optional, a profile spun round local Z: nutcracker bodies, hats, bases, vases, goose bodies} | {\"type\":\"extrude\",\"center\":[..],\"outline\":[[x,y],[..],..] 3 or more,\"height\":h,\"bevel\":r optional,\"rotate\":[..] optional, an outline pushed up through Z with bevelled edges: badges, feet, wings, a beak, a base plate} | {\"type\":\"loft\",\"from\":[..],\"to\":[..],\"size_from\":[w,d],\"size_to\":[w,d],\"round\":r optional, one rounded rectangle to another along the line: torsos, boots, a body that narrows} | {\"type\":\"mesh\",\"file\":\"fox_live.stl\",\"at\":[..] optional,\"height\":60 (or \"scale\":factor),\"rotate\":[..] optional, a model from the designs folder or the Library as a shape: the toy finish, colors, pegs, a hollow or carvings on a downloaded or AI model}. " +
                        "Any shape may add: \"subtract\": true (carve it out: eye sockets, mouths, holes); \"blend\": mm (how softly it melts in; 0 = a sharp join; default: smooth); \"mirror\": true (also its mirror image across X = 0: build one eye, ear, arm or leg and get the matching pair); \"color\": 1-4 (the filament slot it prints in, default 1; later shapes paint over earlier ones, so add eyes, buttons and clothes after the body); \"inset\": true (a color insert: the shape becomes its own part in its own color, cut flat across its middle so it prints on that back, and the part it sits in gets a pocket 0.15 mm bigger a side; \"part\" names the part it sits in and \"name\" names the insert, like \"eye\". Put its middle on that part's surface, so half shows: crisp eyes, buttons and badges); \"hollow\": mm (keeps a wall that thick and empties the inside: 2 mm or more for a strong part, 0.8 mm is the least); \"texture\": {\"type\":\"bumps|stone|scales|fur|grooves\",\"depth\":mm (default 0.4),\"size\":mm across a feature (default 1.5),\"direction\":[x,y,z] for fur and grooves (which way they run, default up)}. Any shape may also be warped: \"taper\": f (scales X and Y from 1 at the bottom to f at the top: 0.5 is half as wide at the top); \"twist\": degrees (a turn from the bottom to the top: 90 twists a box a quarter turn); \"bend\": degrees (the whole shape curves toward +X: 60 bends a neck). The warps run along world Z (up), even when the shape has a rotate. \"part\":\"head\" puts a shape in a printed part; shapes with no part are \"main\"; parts print apart and never blend, and one color per part prints best. Each part is laid flat on its best face, with the least overhang past 45°, and the answer gives each part's overhang: aim under 4% and expect a warning above it. Put a seam on a flat, narrow place (a neck, a waist, a wrist, under a hat), with \"axis\" pointing into the part that is added on top. \"mirror\" keeps both copies in the same part; for two separate arms, use two shapes with parts \"arm_l\" and \"arm_r\" and a join for each. A join is its own entry in the same list, not a shape: {\"type\":\"join\",\"a\":\"head\",\"b\":\"body\",\"at\":[x,y,z] on the seam,\"axis\":[0,0,1] from b into a,\"size\":5 peg diameter in mm, 2 to 12}. It cuts a below the seam and b above it, and gives b a peg with a flat side and a a matching hole with 0.15 mm of gap, so the parts plug together and can't turn. Leave about 1.2 mm of solid round the hole. \"join\":\"connector\" in a join entry joins two parts with a loose connector instead: a keyed rounded section (6x10, 8x13 or 12x18 mm, picked by \"size\") that goes into a socket 0.15 mm bigger a side in both parts, at least 10 mm deep; it prints on its end as its own part, and the parts list has one spare of each size, so a snapped connector is reprinted, not the part. A peg is best on a small kit; use a connector on a big one. Put a detail where about half of it stands above the surface it grows from: a shape's center is its middle, so an ear, eye or nose buried in the body shows only a bump. For ears, use \"wedge\" (with \"cup\" for a cupped one) or a pointed \"ellipsoid\"; a cone's base creases where it meets a surface unless it has a blend. A mesh works best when the model is one closed solid, and height sets its size. A figure on a stand, in one shape: {\"type\":\"mesh\",\"file\":\"fox_live.stl\",\"height\":60,\"stand\":{\"shape\":\"oval\",\"margin\":4,\"height\":5,\"words\":\"Fox\"}}. The stand is made for you: an oval, round or rounded plate margin mm beyond the figure's ground shadow (everything low: feet, haunches, a resting tail) and height mm tall (default 5), as its own part called stand, with at most two pegs, the biggest circles that fit inside the feet, each at least 5.8 mm across (a 3 mm peg keeps 1.4 mm of figure round it) and 10 mm from the other; the other feet rest on the plate. A footprint with no such circle prints as one piece: say so in the answer. \"join\":\"one_piece\" asks for one piece. \"words\" cuts a name 0.6 mm into the stand's front edge, and \"color\" 1-4 is the stand's filament slot. Without a stand, by hand: a mesh in part \"fox\" plus a revolve base in part \"base\" and a join. A model made from a picture keeps its picture's colors: the figure is painted from the picture in its designs folder again after the sculpt, so the front picture stays on the front (do not rotate the mesh shape). Check the close-up of the face and of the peg.",
                    ["items"] = new JsonObject { ["type"] = "object" },
                },
                ["smooth"] = Num("Default blend in mm (default 2): bigger melts shapes together more"),
                ["flat_bottom"] = new JsonObject { ["type"] = "boolean", ["description"] = "Cut flat at Z = 0 so it stands on the bed (default true)" },
                ["detail_mm"] = Num("Mesh step in mm (default: from the size and textures, 0.12 mm for a mini, about 0.3 mm for a 75 mm figure); smaller is finer and slower"),
                ["close_ups"] = new JsonObject
                {
                    ["type"] = "array",
                    ["description"] = "Zoomed pictures to check small details (a face, hands, a texture): each {\"center\":[x,y,z],\"size\":mm across,\"label\":\"face\"}. Up to 4.",
                    ["items"] = new JsonObject { ["type"] = "object" },
                },
                ["printer"] = Str("With colors: the printer whose spools the color project uses (default: the first printer with a slicer printer preset)"),
            },
            "name", "shapes"),
        Tool("make_kit", "Make a nutcracker in parts, one color each, that plugs together: a printable kit, not a hand-placed sculpt. It only writes the kit's shapes and joins and then uses the sculpt path: saves the STL, a preview, the parts laid flat, and a project that prints as a kit — parts on several plates by color (one plate per filament slot). Joins are pegs below H = 200 and loose connectors from 200 up. The default kit has 30 parts (21 printed parts and 9 loose connectors of one size; a spare connector prints too). Options (each optional): style: classic (default) or chunky (shorter, wider, bigger head); base: round (default), square or none; buttons: 0 to 6 (default 4); gloves: true (default) or false; epaulettes: true or false (default false); moustache: true (default) or false; beard: short (default), long or none; hair: sides (default) or none; hat: shako (default), crown, bearskin or helmet; holds: none (default), sword, staff or sceptre. colors maps roles to filament slots 1 to 4: jacket (default 1), trousers (2), boots (2), skin (3), hair (4), hat (2), trim (4: belt, hat band, buttons, epaulettes). height is 120 to 400 mm (default 200). It saves <name>-kit.json beside the STL with the generated shapes and joins: change one and send it to the sculpt tool when a kit option can't do what you want. detail is the mesh step in mm (default: from the size; smaller is finer and slower). Read the preview and the parts picture before sending it on.",
            new JsonObject
            {
                ["kit"] = Str("The kit: \"nutcracker\""),
                ["name"] = Str("File name for the kit, e.g. \"nutcracker\""),
                ["height"] = Num("Height in mm, top of the hat to the bottom of the base (120 to 400, default 200)"),
                ["options"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "style: classic (default) or chunky; base: round (default), square or none; buttons: 0-6 (default 4); gloves: true (default) or false; epaulettes: true or false (default false); moustache: true (default) or false; beard: short (default), long or none; hair: sides (default) or none; hat: shako (default), crown, bearskin or helmet; holds: none (default), sword, staff or sceptre. All optional.",
                },
                ["colors"] = new JsonObject
                {
                    ["type"] = "object",
                    ["description"] = "Role to filament slot 1-4: jacket (default 1), trousers (2), boots (2), skin (3), hair (4), hat (2), trim (4). All optional.",
                },
                ["detail"] = Num("Mesh step in mm (default: from the size; smaller is finer and slower)"),
                ["printer"] = Str("The printer whose spools the color plates use (default: the first printer with a slicer printer preset)"),
            },
            "kit", "name"),
        Tool("generate_picture", "Realistic models, step 1: draw a picture of the thing to make with this PC's own image AI (the 3D generator; set up per PC in Settings). One object, whole, plain white background, three-quarter front view: the style is added for you, so describe only the thing (\"a red fox sitting, tail curled round its feet, alert ears\"). Takes about a minute. Read the picture: if it isn't right (wrong pose, cropped, extra objects), change the description or the seed and run again. Then model_from_picture. With view \"back\", \"left\" or \"right\" it draws the same thing seen from that side instead: use those for a colored model's other sides, which then get their own colors.",
            new JsonObject
            {
                ["description"] = Str("What to draw: the subject, pose, clothing, details"),
                ["name"] = Str("File name, e.g. \"red fox\""),
                ["seed"] = Num("A different number gives a different picture of the same description (default 1)"),
                ["view"] = Str("\"front\" (default), \"back\", \"left\" or \"right\": the same thing seen from that side, to shape and paint a model from"),
            },
            "description", "name"),
        Tool("model_from_picture", "Realistic models, step 2: turn a picture (from generate_picture, or one the person gave) into a detailed printable mesh with 3D AI, scaled to the height asked, on a flat base. This PC's graphics card does it, or the server picked in Settings; the answer says which one made it. Takes 1–4 minutes. Colored from the picture by default: its main colors (up to 4) are painted onto the model as filaments, each put in the slot of the loaded spool that looks most like it, and made into a project ready to slice (each face takes the color of the picture that sees it most squarely; give a back_picture, or the left and right pictures, and those sides get their own colors instead of the nearest front one: check the preview). With tries 2 or 3 it makes that many models from different seeds and keeps the one whose front view matches the picture's outline best. Saves the STL, the project and a four-view preview: read it and compare with the picture. Then open_in_slicer the project (or the STL for one color). For a display figure, put it on a stand instead: sculpt with the mesh shape and its \"stand\" key (see sculpt), which keeps its picture's colors and gives it a plate it plugs onto.",
            new JsonObject
            {
                ["picture"] = Str("The picture's path (PNG or JPG). Best: one object, whole, plain background"),
                ["back_picture"] = Str("Optional: the same thing from behind (generate_picture with view \"back\"), so the model's back gets its own colors instead of the nearest front one"),
                ["back"] = Str("Optional: the same thing seen from behind: a picture of its shape for the server's model that takes several views, and its own colors for the back"),
                ["left"] = Str("Optional: the same thing seen from its left (generate_picture with view \"left\"): shapes that side and paints it with its own colors"),
                ["right"] = Str("Optional: the same thing seen from its right (generate_picture with view \"right\"): shapes that side and paints it with its own colors"),
                ["name"] = Str("File name, e.g. \"red fox\""),
                ["height_mm"] = Num("How tall the print is, in mm"),
                ["seed"] = Num("A different number gives a different model from the same picture (default 1)"),
                ["detail"] = Str("\"high\" (default, finer, slower) or \"normal\""),
                ["colors"] = Num("Most filament colors to paint it with, 1 to 4 (default 4; fewer if the picture has fewer). 1 = plain, one color"),
                ["printer"] = Str("The printer whose spools and printer preset the colors are matched to (default: the first with a printer preset)"),
                ["tries"] = Num("Make 1 to 3 models from different seeds and keep the one whose front view matches the picture's outline best (default 1; each try takes 1–3 minutes)"),
            },
            "picture", "name", "height_mm"),
        Tool("split_by_color", "Cut a model painted in several colors into separate parts that each print in one filament, the way the big kits are made: no hand painting. Takes a model made from a picture (its colors come from the picture noted beside it) or a painted 3MF downloaded from MakerWorld or elsewhere (its paint_color / mmu_segmentation, read through the slicer's paint code). A small color (an eye, a nose, a stripe) becomes an insert in a pocket, the inside is divided by the nearest color, a 0.15 mm gap lets the parts fit, and a keyed peg under each shared face holds them together. Every part is laid flat and put on a plate of its own color (one plate, one filament), and a project is made. Takes a minute or two for a model from a picture, up to about fifteen for a big painted download. Answers with the parts, the plates, the joins and the warnings, plus pictures of the assembled model, the parts laid flat and each plate.",
            new JsonObject
            {
                ["model"] = Str("The model's path or file name: a model made from a picture (it must have its picture noted beside it), or a painted 3MF (one object, closed, painted in more than one filament)"),
                ["colors"] = Num("Most filament colors to use, 2 to 6 (default 4)"),
                ["smallest_mm"] = Num("A part thinner than this merges into its neighbour, 2 to 10 mm (default 4)"),
                ["name"] = Str("A file name for the parts, e.g. \"fox parts\" (default: the model's name and \"parts\")"),
                ["printer"] = Str("The printer whose spools the colors are matched to (default: the first with a printer preset)"),
            },
            "model"),
        Tool("resize_model", "Make a model made from a picture bigger or smaller in a moment: it is scaled, not made again, so the shape and the flat base stay. Paints it again from the same picture and the printer's spools, and saves a new STL, preview and color project. Use it when the person asks for another size of the same model; do not make the model again for a size change. Then open_in_slicer the project (or the STL for one color).",
            new JsonObject
            {
                ["model"] = Str("The model's path, or its file name as model_from_picture gave it"),
                ["height_mm"] = Num("The new height, in mm (5 to 300)"),
                ["name"] = Str("File name for the resized model, e.g. \"red fox 80 mm\" (default: its name and the new height)"),
                ["colors"] = Num("Most filament colors to paint it with, 1 to 4 (default 4)"),
                ["printer"] = Str("The printer whose spools the colors are matched to (default: the first with a printer preset)"),
            },
            "model", "height_mm"),
        Tool("design_picture", "See the design open in the Design tab: front, right, top and three-quarter views on a 10 mm grid (each body in its own color), or a close-up with center and size_mm. `design` already returns the whole-part picture after a change; use this for close-ups.",
            new JsonObject
            {
                ["center"] = Arr("Close-up: the point to look at, [x, y, z] in mm", "number"),
                ["size_mm"] = Num("Close-up: how many mm across, 2 to 500"),
            }),
        Tool("photo_zoom", "Look closer at a photo: that part of the original, enlarged, with a labeled grid in the photo's own pixels, so you can read off exact places for measure_photo. Leave x, y and size out for the whole photo with its grid.",
            new JsonObject
            {
                ["photo"] = Str("The photo's path"),
                ["x"] = Num("Middle of the close-up, in the photo's pixels from the left"),
                ["y"] = Num("Middle of the close-up, in the photo's pixels from the top"),
                ["size"] = Num("How many of the photo's pixels across to show, e.g. 200"),
            },
            "photo"),
        Tool("measure_photo", "Real sizes from a photo taken at any angle. Give the four corners of something rectangular on a flat surface and one real length on that same surface; it works out the camera's angle and returns the rectangle's sides and every other distance you ask for on that surface, in mm with a range, and a picture of the lines to check. Places are in the photo's pixels: read them with photo_zoom first, never guess them. It also shows when a measurement someone gave can't be right.",
            new JsonObject
            {
                ["photo"] = Str("The photo's path"),
                ["rectangle"] = new JsonObject { ["type"] = "array", ["description"] = "Four corners [x, y] in order round the rectangle. The bigger it is in the photo, the better", ["items"] = Arr("[x, y]", "number") },
                ["known_from"] = Arr("One end of the known length, [x, y] (may be a corner)", "number"),
                ["known_to"] = Arr("Its other end, [x, y]", "number"),
                ["known_mm"] = Num("The known length in mm (1 inch = 25.4)"),
                ["rectangle_mm"] = Arr("Instead of a known length: both sides of the rectangle in mm, [corner 1 to 2, corner 2 to 3], when both are certain, e.g. a store card 85.6 × 53.98, A4 297 × 210, US Letter 279.4 × 215.9. Best accuracy", "number"),
                ["measure"] = new JsonObject
                {
                    ["type"] = "array", ["description"] = "Distances to work out",
                    ["items"] = new JsonObject
                    {
                        ["type"] = "object",
                        ["properties"] = new JsonObject
                        {
                            ["from"] = Arr("[x, y]", "number"), ["to"] = Arr("[x, y]", "number"), ["label"] = Str("e.g. \"gap between clips\""),
                            ["raised_mm"] = Num("How far these places stand out towards the camera from the rectangle's surface (default 0; negative = sunk in)"),
                        },
                        ["required"] = new JsonArray("from", "to"),
                    },
                },
                ["lens_mm"] = Num("The lens as a 35 mm one, only if you know it (default: what the photo says, else a phone's 26)"),
            },
            "photo", "rectangle"),
        Tool("design_new","Start a new, empty design in the Design tab. It drops the design open there (not what's on the plates in Prepare)." + Ask, new JsonObject()),
        Tool("design_to_prepare", "Send the design to the Prepare tab, like the Design tab's Commit to Plate button: the part is added to the current plate, ready to slice there (or save the project and use slice_model). Nothing is printed.",
            new JsonObject { ["separate"] = new JsonObject { ["type"] = "boolean", ["description"] = "Several bodies: each as its own object (true) or together as one assembly (false, the default)" } }),
    };

    static JsonObject Arr(string desc, string itemType) => new() { ["type"] = "array", ["items"] = new JsonObject { ["type"] = itemType }, ["description"] = desc };

    // ---- checks (pure, so they can be tested) --------------------------------------------------------

    /// <summary>Why a Z step isn't allowed, or null: a step over the limit, or a total that strays too far from the start.</summary>
    public static string? ZProblem(double change, double current, double start)
    {
        if (double.IsNaN(change) || Math.Abs(change) > ZStepMax + 1e-9) return $"Z steps are {ZStepMax} mm at most (asked {change:0.###}).";
        if (Math.Abs(current + change - start) > ZTotalMax + 1e-9)
            return $"That would take the Z offset {current + change - start:+0.###;-0.###} mm from where it was ({start:0.###}); the limit is ±{ZTotalMax} mm. Change z_offset in the slicer printer preset for a bigger change.";
        return null;
    }

    public static string? TemperatureProblem(string heater, double c)
    {
        if (heater.Equals("bed", StringComparison.OrdinalIgnoreCase))
            return c is < 0 or > BedMax ? $"The bed takes 0–{BedMax} °C." : null;
        if (!Regex.IsMatch(heater, @"^T[0-3]$", RegexOptions.IgnoreCase)) return "Heater is T0, T1, T2, T3 or bed.";
        return c == 0 || c is >= NozzleMin and <= NozzleMax ? null : $"A toolhead takes {NozzleMin}–{NozzleMax} °C, or 0 to turn it off.";
    }

    /// <summary>Klipper's name for a heater: T0 → extruder, T2 → extruder2, bed → heater_bed.</summary>
    public static string HeaterName(string heater) =>
        heater.Equals("bed", StringComparison.OrdinalIgnoreCase) ? "heater_bed" : heater[1] == '0' ? "extruder" : "extruder" + heater[1];

    /// <summary>
    /// Why a gcode file can't be sent this way, or null: it must be a .gcode the slicer (or OrcaSlicer) sliced for a U1,
    /// or for the model of <paramref name="kobra"/> when it goes to a Kobra. Returns the materials it needs per toolhead it uses.
    /// </summary>
    public static (string? Problem, Dictionary<int, string> Needs) CheckFile(string path, PrinterViewModel? kobra = null)
    {
        string? model = null;
        var needs = new Dictionary<int, string>();
        if (!path.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase)) return ("Only .gcode files can be printed this way.", needs);
        if (!File.Exists(path)) return ($"There's no file at {path}.", needs);
        bool ours = false, u1 = false;
        var types = new List<string>();
        var tools = new SortedSet<int>();
        foreach (var l in File.ReadLines(path))
        {
            if (l.StartsWith("; generated by ") && (l.Contains("Forca", StringComparison.OrdinalIgnoreCase) || l.Contains("OrcaSlicer"))) ours = true;
            else if (l.StartsWith("; printer_model = ")) (model, u1) = (l[18..].Trim().Trim('"'), l.Contains("U1"));
            else if (l.StartsWith("; filament_type = ")) types = l[18..].Split(';').Select(x => x.Trim().Trim('"')).ToList();
            else if (l.Length >= 2 && l[0] == 'T' && char.IsDigit(l[1]) && int.TryParse(l.AsSpan(1).Trim().ToString().Split(' ', ';')[0], out var t)) tools.Add(t);
        }
        if (!ours) return ("That file wasn't sliced by ForgeControl Slicer.", needs);
        if (kobra != null) { if (KobraCheck.ModelProblem(model, kobra.KobraModel) is { } other) return (other, needs); }
        else if (!u1) return ("That file wasn't sliced for a Snapmaker U1.", needs);
        if (tools.Count == 0) tools.Add(0);
        foreach (var t in tools) needs[t] = t < types.Count ? types[t] : "";
        return (null, needs);
    }

    // ---- running them -------------------------------------------------------------------------------

    static IList<PrinterViewModel> Printers => ((App)Application.Current).Printers;

    static PrinterViewModel FindPrinter(JsonObject a)
    {
        var name = a["printer"]?.ToString() ?? "";
        return Printers.FirstOrDefault(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
               ?? throw new InvalidOperationException($"No printer called \"{name}\". The printers are: {string.Join(", ", Printers.Select(p => p.Name))}.");
    }

    static double N(JsonObject a, string key) =>
        a[key] is JsonValue v && (v.TryGetValue<double>(out var d) || double.TryParse(v.ToString(), NumberStyles.Float, Inv, out d))
            ? d : throw new InvalidOperationException($"\"{key}\" needs a number.");

    static double N(JsonArray a, int i) =>
        a[i] is JsonValue v && (v.TryGetValue<double>(out var d) || double.TryParse(v.ToString(), NumberStyles.Float, Inv, out d))
            ? d : throw new InvalidOperationException("A point needs [x, y, z] in mm.");

    /// <summary>The colour of the spool on toolhead <paramref name="head"/>, for a sculpt's pictures; null when unknown.</summary>
    static (byte, byte, byte)? SpoolTint(PrinterViewModel p, int head)
    {
        if (FilamentCheck.LoadedFor(p, head) is not { Empty: false, Color: System.Windows.Media.SolidColorBrush b }) return null;
        var c = b.Color;
        // Black would vanish against the picture's dark background: a dark grey still reads as black.
        return c.R * 0.3 + c.G * 0.59 + c.B * 0.11 < 55 ? ((byte)Math.Max(c.R, (byte)62), (byte)Math.Max(c.G, (byte)62), (byte)Math.Max(c.B, (byte)68)) : (c.R, c.G, c.B);
    }

    /// <summary>Runs a tool on the UI thread (printers and the queue live there). Returns the text for Claude, and whether it failed.</summary>
    public static async Task<(string Text, bool Error)> CallAsync(string name, JsonObject args)
    {
        try
        {
            if (Application.Current is not { } app) throw new InvalidOperationException("ForgeControl isn't running.");
            var text = await app.Dispatcher.InvokeAsync(() => RunAsync(name, args)).Task.Unwrap();
            return (text, false);
        }
        catch (Exception e)
        {
            Log.Info($"Claude tool {name}: not done: {e.Message}");
            return (e.Message, true);
        }
    }

    /// <summary>
    /// The shared end of sculpt and make_kit: pictures, close-ups, colours, the project and the answer text.
    /// With <paramref name="kitFile"/> (make_kit) the parts go on one plate per colour and the JSON is already saved.
    /// </summary>
    static async Task<string> MakeSculptAsync(JsonObject a, Sculpt.Model model, string partName, string? kitFile)
    {
        var folder = Path.Combine(ClaudeWorkspace.Folder, "designs");
        var closeUps = new List<Sculpt.CloseUp>();
        if (a["close_ups"] is JsonArray cus)
        {
            if (cus.Count > 4) throw new InvalidOperationException("Up to 4 close-ups a sculpt.");
            foreach (var cu in cus.OfType<JsonObject>())
            {
                if (cu["center"] is not JsonArray { Count: 3 } c) throw new InvalidOperationException("A close-up needs \"center\": [x, y, z].");
                var size = N(cu, "size");
                if (size is < 2 or > 500) throw new InvalidOperationException("A close-up's size is 2 to 500 mm across.");
                closeUps.Add(new Sculpt.CloseUp(new Sculpt.V(N(c, 0), N(c, 1), N(c, 2)), size, cu["label"]?.ToString() ?? ""));
            }
        }
        // With colours: the printer whose spools print them (read here, on the UI thread), for the pictures and the project.
        var colors = model.Colors;
        PrinterViewModel? printer = null;
        List<string>? presets = null;
        Func<int, (byte, byte, byte)?>? tints = null;
        string? note = null;
        if (colors.Count > 1 || model.HasParts || model.Picture != null)
        {
            printer = a["printer"] is not null ? FindPrinter(a) : Printers.FirstOrDefault(p => SlicerProfiles.MachineFor(p) != null);
            if (printer == null) note = "no printer has a slicer printer preset";
            else
            {
                var p = printer;
                var spoolTints = Enumerable.Range(1, 4).ToDictionary(slot => slot, slot => SpoolTint(p, slot - 1));
                tints = slot => spoolTints[slot];
                // A picture's own colours may use any of the four slots, so all four get a preset.
                presets = Enumerable.Range(1, model.Picture != null ? 4 : colors.Max()).Select(slot => FilamentPicks.PresetFor(FilamentCheck.LoadedFor(p, slot - 1))
                                                                            ?? ProjectConverter.Filaments().FirstOrDefault(f => f.Contains("PLA", StringComparison.OrdinalIgnoreCase))
                                                                            ?? "").ToList();
                if (presets.Any(f => f.Length == 0)) { note = "no filament preset to use"; presets = null; }
            }
        }
        var made = System.Diagnostics.Stopwatch.StartNew();
        var r = await Task.Run(() => Sculpt.Make(partName, model, folder, default, closeUps, tints));
        made.Stop();
        var pieces = r.AssemblePieces();
        if (r.Painted3mf != null && printer != null && presets != null && r.PaintedColors != null)
        {
            // The figure keeps its picture's colours (S13): one painted project, the stand in its own colour.
            try { r.Project = await ClaudeSlicer.PaintedProjectAsync(printer, partName, r.Painted3mf, presets, r.PaintedColors, folder); }
            catch (Exception e) { r.ProjectNote = e.Message; Log.Warn("Claude sculpt: no painted project", e); }
        }
        else if (pieces.Count > 1)
        {
            if (printer != null && presets != null)
            {
                if (kitFile != null)
                {
                    // A kit prints as a kit: one plate per colour, every part of that colour together.
                    try
                    {
                        var plates = pieces.GroupBy(x => x.Color).OrderBy(g => g.Key)
                            .Select(g => (g.Key, (IReadOnlyList<string>)g.Select(x => x.Stl).ToList())).ToList();
                        var hexes = Enumerable.Range(1, colors.Max()).Select(slot =>
                        {
                            var l = FilamentCheck.LoadedFor(printer, slot - 1);
                            return !l.Empty && l.Color is System.Windows.Media.SolidColorBrush b
                                ? $"#{b.Color.R:X2}{b.Color.G:X2}{b.Color.B:X2}" : "#D9D9D9";
                        }).ToList();
                        r.Project = await ClaudeSlicer.ColourPlatesAsync(printer, partName, plates, presets, hexes, folder);
                    }
                    catch (Exception e) { r.ProjectNote = e.Message; Log.Warn("Claude kit: no plate project", e); }
                }
                else
                    try { r.Project = await ClaudeSlicer.AssembleAsync(printer, partName, pieces, presets, folder); }
                    catch (Exception e) { r.ProjectNote = e.Message; Log.Warn("Claude sculpt: no color project", e); }
            }
            else r.ProjectNote = note;
        }
        Log.Info($"Claude {(kitFile != null ? "made kit" : "sculpted")} {Path.GetFileName(r.Stl)} ({model.Shapes.Count} shapes, {r.Triangles} triangles, {Math.Max(1, r.Parts.Count)} part(s), {pieces.Count} color piece(s)) in {made.Elapsed.TotalSeconds:0.0} s");
        return Sculpt.Describe(r);
    }

    /// <summary>split_by_color for a painted 3MF (not a model made from a picture).</summary>
    static async Task<string> SplitPaintedAsync(string from, string objectId, JsonObject a, string named, string designs)
    {
        var inv = Inv;
        var safe = ProjectStore.SafeName(a["name"]?.ToString() ?? named + " parts") is { Length: > 0 } sn ? sn : named + " parts";
        var smallest = a["smallest_mm"] is null ? 4 : N(a, "smallest_mm");
        if (smallest is < 2 or > 10) throw new InvalidOperationException("smallest_mm is 2 to 10 mm.");
        var painted = await Task.Run(() => PaintedModel.Read(from, objectId));
        var palette = painted.Colours;
        // A painted download keeps more detail: a 0.25 mm grid (grown when needed) and up to 24 parts.
        var settings = new ColourSplit.Settings(palette.Count, smallest, 0.25, ColourSplit.MostPaintedParts, FitSurface: true, Painted: true);
        var made = await Task.Run(() => ColourSplit.Make(safe, painted.Mesh, painted.Slot, palette, settings, designs));
        var lines = new List<string> { ColourSplit.Describe(made, palette) };
        if (painted.Unreadable > 0)
            lines.Add(string.Format(inv, "{0} triangle{1} had an unreadable paint code and printed in the part's own filament.", painted.Unreadable, painted.Unreadable == 1 ? "" : "s"));
        var printer = ModelPrinter(a);
        var loaded = LoadedSpools(printer);
        for (var p = 0; p < palette.Count; p++)
        {
            var spool = loaded.FirstOrDefault(l => l.Color is { } c && PictureColors.Difference(palette[p], c) < 30);
            lines.Add(spool.Color is { } sc
                ? $"Filament {p + 1} ({palette[p].Hex}) matches a loaded spool: {spool.Text}."
                : $"Filament {p + 1} ({palette[p].Hex}) has no loaded spool close to it: load one, or every plate of that color needs it.");
        }
        string? project = null;
        if (printer != null)
        {
            var pla = ProjectConverter.Filaments().FirstOrDefault(f => f.Contains("PLA", StringComparison.OrdinalIgnoreCase));
            var presets = new List<string>();
            var colours = new List<string>();
            for (var p = 0; p < palette.Count; p++)
            {
                var spool = loaded.FirstOrDefault(l => l.Color is { } c && PictureColors.Difference(palette[p], c) < 30);
                presets.Add(spool.Preset ?? pla ?? "");
                colours.Add(palette[p].Hex);
            }
            if (presets.Any(f => f.Length == 0)) lines.Add("No project made: no filament preset to use for a color.");
            else
                try
                {
                    var plates = made.Plates.Select(plate => (plate.Colour, (IReadOnlyList<string>)made.Parts.Where(x => plate.Names.Contains(x.Name)).Select(x => x.Stl).ToList())).ToList();
                    project = await ClaudeSlicer.ColourPlatesAsync(printer, safe, plates, presets, colours, designs);
                }
                catch (Exception e)
                {
                    lines.Add($"No project made ({e.Message}). The parts and their pictures are ready on their own.");
                    Log.Warn("Claude split: no plate project", e);
                }
        }
        if (project != null) lines.Add($"Project with one plate per color (filament n prints from toolhead T(n-1)): {project}. open_in_slicer this, not the STLs.");
        Log.Info($"Claude split {Path.GetFileName(from)} into {made.Parts.Count} color parts from its paint ({made.Seconds:0} s)");
        return string.Join("\n", lines);
    }

    static async Task<string> RunAsync(string name, JsonObject a)
    {
        switch (name)
        {
            case "printers": return PrintersText();
            case "library": return await LibraryText(a["query"]?.ToString() ?? "");
            case "print_plate": return await PrintPlateAsync(FindPrinter(a), (int)N(a, "project"), (int)N(a, "plate"));
            case "print_file": return await PrintFileAsync(FindPrinter(a), a["gcode_path"]?.ToString() ?? "");
            case "queue_plate": return await QueuePlateAsync(FindPrinter(a), (int)N(a, "project"), (int)N(a, "plate"));
            case "start_next": return await StartNextAsync(FindPrinter(a));
            case "z_offset": return await ZOffsetAsync(FindPrinter(a), N(a, "change_mm"));
            case "set_temperature":
            {
                var p = FindPrinter(a);
                var heater = a["heater"]?.ToString()?.Trim() ?? "";
                var c = N(a, "celsius");
                if (TemperatureProblem(heater, c) is { } bad) throw new InvalidOperationException(bad);
                Online(p);
                await p.GcodeAsync($"SET_HEATER_TEMPERATURE HEATER={HeaterName(heater)} TARGET={c.ToString("0", Inv)}");
                return Done(p, $"{(heater.Equals("bed", StringComparison.OrdinalIgnoreCase) ? "Bed" : heater.ToUpperInvariant())} set to {c:0} °C");
            }
            case "set_fan":
            {
                var p = FindPrinter(a);
                var pct = N(a, "percent");
                if (pct is < 0 or > 100) throw new InvalidOperationException("The fan takes 0–100 %.");
                Online(p);
                await p.GcodeAsync($"M106 S{Math.Round(pct * 2.55).ToString(Inv)}");
                return Done(p, $"Part fan set to {pct:0} %");
            }
            case "set_speed":
            {
                var p = FindPrinter(a);
                var pct = N(a, "percent");
                if (pct is < SpeedMin or > SpeedMax) throw new InvalidOperationException($"Speed takes {SpeedMin}–{SpeedMax} %.");
                Online(p);
                await p.GcodeAsync($"M220 S{pct.ToString("0", Inv)}");
                return Done(p, $"Speed set to {pct:0} %");
            }
            case "set_flow":
            {
                var p = FindPrinter(a);
                var pct = N(a, "percent");
                if (pct is < FlowMin or > FlowMax) throw new InvalidOperationException($"Flow takes {FlowMin}–{FlowMax} %.");
                Online(p);
                await p.GcodeAsync($"M221 S{pct.ToString("0", Inv)}");
                return Done(p, $"Flow set to {pct:0} %");
            }
            case "pause":
            {
                var p = FindPrinter(a);
                if (!p.PhoneAction("pause")) throw new InvalidOperationException($"{p.Name} can't pause now ({p.StatusText}).");
                return Done(p, "Paused");
            }
            case "resume":
            {
                var p = FindPrinter(a);
                if (!p.PhoneAction("resume")) throw new InvalidOperationException($"{p.Name} can't resume now ({p.StatusText}).");
                return Done(p, "Resumed");
            }
            case "skip_part":
            {
                var p = FindPrinter(a);
                Online(p);
                var asked = a["part"]?.ToString() ?? "";
                if (asked.Trim().Length == 0) throw new InvalidOperationException("Name the part to skip.");
                var parts = SkipParts.Read(p.Status("exclude_object"));
                var found = SkipParts.Resolve(parts, asked);
                if (found.Count > 1)
                    throw new InvalidOperationException($"{found.Count} parts on {p.Name} are called \"{asked}\": {string.Join(", ", found.Select(x => x.Label))}. Ask which one; nothing was skipped.");
                if (found.Count == 0) throw new InvalidOperationException(parts.Count > 0
                    ? $"No part called \"{asked}\" on {p.Name}. Parts: {SkipParts.ListText(p.Status("exclude_object"))}."
                    : $"No part called \"{asked}\" on {p.Name}. It has no labeled parts.");
                var part = found[0];
                var opened = await SkipParts.IdentityAsync(p);
                var skipped = await p.SkipPartAsync(part.Name, opened);
                if (!skipped.Ok) throw new InvalidOperationException(skipped.Message);
                return Done(p, $"Skipped part {part.Label} ({part.Name})");
            }
            case "slicer_presets": return ClaudeSlicer.PresetsText(Printers);
            case "slice_model":
            {
                var p = FindPrinter(a);
                var model = a["model_path"]?.ToString() ?? "";
                var process = a["process"]?.ToString() ?? "";
                if (process.Trim().Length == 0) throw new InvalidOperationException("Name a process preset (see slicer_presets).");
                var filaments = (a["filaments"] as JsonArray)?.Select(x => x?.ToString() ?? "").ToList();
                var heads = (a["toolheads"] as JsonArray)?.Select(x => x is JsonValue v && v.TryGetValue<double>(out var d) ? (int)d
                    : int.TryParse(x?.ToString().TrimStart('T', 't'), out var t) ? t : throw new InvalidOperationException("Toolheads are numbers 0–3.")).ToList();
                var r = await ClaudeSlicer.SliceAsync(p, model, process.Trim(), filaments, heads, a["changes"] as JsonObject);
                return ClaudeSlicer.Describe(r, p.Name);
            }
            case "open_in_slicer":
            {
                var path = a["path"]?.ToString() ?? "";
                if (!File.Exists(path)) throw new InvalidOperationException($"There's no file at {path}.");
                if (!ForgeControl.MainWindow.TryOpenInSlicer(path)) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't set up on this PC.");
                Log.Info($"Claude opened {path} in the Slicer tab");
                return $"Opened {Path.GetFileName(path)} in the Slicer tab.";
            }
            case "design_picture":
            {
                Sculpt.CloseUp? close = null;
                if (a["center"] is JsonArray { Count: 3 } c)
                {
                    var size = a["size_mm"] is null ? 30 : N(a, "size_mm");
                    if (size is < 2 or > 500) throw new InvalidOperationException("size_mm is 2 to 500.");
                    close = new Sculpt.CloseUp(new Sculpt.V(N(c, 0), N(c, 1), N(c, 2)), size, "");
                }
                if (!ForgeControl.MainWindow.TryShowSlicer()) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't set up on this PC.");
                return await DesignControl.PictureAsync(DesignPictures, close, TimeSpan.FromSeconds(120));
            }
            case "photo_zoom":
            {
                var photo = PhotoPath(a);
                var png = Path.Combine(Photos.Folder, "looks", $"{Path.GetFileNameWithoutExtension(photo)}-{DateTime.Now:HHmmssfff}.png");
                var size = a["size"] is null ? 0 : N(a, "size");
                if (size > 0 && (a["x"] is null || a["y"] is null)) throw new InvalidOperationException("A close-up needs x, y and size.");
                Photos.Zoom(photo, size > 0 ? N(a, "x") : 0, size > 0 ? N(a, "y") : 0, size, png);
                return $"Preview: {png} (the numbers on the grid are the photo's pixels: use them for photo_zoom and measure_photo).";
            }
            case "measure_photo":
            {
                var photo = PhotoPath(a);
                var corners = (a["rectangle"] as JsonArray ?? []).Select(PhotoPoint).ToList();
                (double, double)? card = a["rectangle_mm"] is JsonArray { Count: 2 } r ? (N(r, 0), N(r, 1)) : null;
                if (card is { } cc && (cc.Item1 <= 0 || cc.Item2 <= 0)) throw new InvalidOperationException("rectangle_mm is two lengths in mm.");
                var mm = a["known_mm"] is null ? 0 : N(a, "known_mm");
                var known = mm > 0 && card == null ? new Photos.Span(PhotoPoint(a["known_from"]), PhotoPoint(a["known_to"]), "known") : null;
                var spans = (a["measure"] as JsonArray ?? []).OfType<JsonObject>().Select((s, i) => new Photos.Span(PhotoPoint(s["from"]), PhotoPoint(s["to"]),
                    s["label"]?.ToString() is { Length: > 0 } l ? l : $"line {i + 1}", s["raised_mm"] is null ? 0 : N(s, "raised_mm"))).ToList();
                var png = Path.Combine(Photos.Folder, "looks", $"{Path.GetFileNameWithoutExtension(photo)}-sizes-{DateTime.Now:HHmmssfff}.png");
                return Photos.MeasureText(photo, corners, known, mm, card, spans, a["lens_mm"] is null ? null : N(a, "lens_mm"), png);
            }
            case "design_commands": return await DesignAsync([("describe_tools", null)], show: false);
            case "design":
            {
                var steps = (a["steps"] as JsonArray ?? throw new InvalidOperationException("\"steps\" needs a list of commands."))
                    .Select(s => (s?["method"]?.ToString() is { Length: > 0 } m ? m : throw new InvalidOperationException("Each step needs a \"method\"."),
                                  s?["params"]))
                    .ToList();
                if (steps.Count == 0) throw new InvalidOperationException("No steps given.");
                // A long batch outlasts the wait on Claude's side, which then reports a failure for work that was done.
                if (steps.Count > DesignMaxSteps) throw new InvalidOperationException($"At most {DesignMaxSteps} steps a call ({steps.Count} given): nothing was run. Split them up.");
                return await DesignAsync(steps, show: true);
            }
            case "design_new": return await DesignAsync([("new_design", null)], show: true);
            case "sculpt":
            {
                var shapes = a["shapes"] as JsonArray ?? throw new InvalidOperationException("\"shapes\" needs a list of shapes.");
                var smooth = a["smooth"] is null ? 2 : N(a, "smooth");
                var flat = a["flat_bottom"] is not JsonValue fv || !fv.TryGetValue<bool>(out var fb) || fb;
                var detail = a["detail_mm"] is null ? 0 : N(a, "detail_mm");
                if (detail is < 0 or > 0 and < 0.1) throw new InvalidOperationException("detail_mm is 0.1 mm or more.");
                var model = Sculpt.Parse(shapes, Math.Max(0, smooth), flat, detail);
                return await MakeSculptAsync(a, model, a["name"]?.ToString() ?? "sculpt", null);
            }
            case "make_kit":
            {
                var shapes = Kits.Make(a["kit"]?.ToString() ?? "", a);
                var detail = a["detail"] is null ? 0 : N(a, "detail");
                if (detail is < 0 or > 0 and < 0.1) throw new InvalidOperationException("detail is 0.1 mm or more.");
                var model = Sculpt.Parse(shapes, 0, true, detail);
                var partName = a["name"]?.ToString() ?? "nutcracker";
                var designs = Path.Combine(ClaudeWorkspace.Folder, "designs");
                Directory.CreateDirectory(designs);
                var safe = ProjectStore.SafeName(partName) is { Length: > 0 } sn ? sn : "nutcracker";
                var kitFile = Path.Combine(designs, safe + "-kit.json");
                File.WriteAllText(kitFile, shapes.ToJsonString());
                var text = await MakeSculptAsync(a, model, partName, kitFile);
                return text + $"\nKit JSON: {kitFile} (this kit's shapes and joins: change one and send it to the sculpt tool if a kit option can't do what you want).";
            }
            case "generate_picture":
            {
                var description = a["description"]?.ToString()?.Trim() ?? "";
                if (description.Length == 0) throw new InvalidOperationException("Describe what to draw.");
                var seed = a["seed"] is null ? 1 : (int)N(a, "seed");
                var view = (a["view"]?.ToString() ?? "").Trim().ToLowerInvariant();
                if (view.Length == 0) view = "front";
                if (view is not ("front" or "back" or "left" or "right"))
                    throw new InvalidOperationException("view is \"front\", \"back\", \"left\" or \"right\".");
                var safe = ProjectStore.SafeName(a["name"]?.ToString() ?? "") is { Length: > 0 } sn ? sn : "picture";
                var png = Path.Combine(ClaudeWorkspace.Folder, "designs", $"{safe} picture{(view == "front" ? "" : " " + view)} {seed}.png");
                var (made, seconds) = await Generator3D.PictureAsync(description, png, seed, view: view);
                Log.Info($"Claude drew a {view} picture for a model ({seconds:0} s): {Path.GetFileName(made)}");
                if (view == "front")
                    return $"Picture: {made}\nPreview: {made} (the picture to make the model from). Read it: one whole object on a plain background, the pose and details asked for? " +
                           "If not, change the description or seed and run again; if so, model_from_picture with it. For a colored model, draw its back, left and right too " +
                           "(view \"back\", \"left\", \"right\") and give them as back_picture, left and right.";
                var seen = view switch { "back" => "seen from behind", "left" => "seen from its left", _ => "seen from its right" };
                return $"Picture {seen}: {made}\nPreview: {made}. Read it: the same thing as the front picture, {seen}, on a plain background? " +
                       $"If so, model_from_picture with the front picture as picture and this one as {(view == "back" ? "back_picture" : view)}. If not, change the description or seed and run again.";
            }
            case "model_from_picture":
            {
                var picture = a["picture"]?.ToString()?.Trim().Trim('"') ?? "";
                if (!File.Exists(picture)) throw new InvalidOperationException($"There's no picture at {picture}.");
                var back = a["back_picture"]?.ToString()?.Trim().Trim('"') ?? "";
                if (back.Length > 0 && !File.Exists(back)) throw new InvalidOperationException($"There's no back picture at {back}.");
                // The other views of the shape: the server's model uses them; this PC uses only the front picture.
                var behind = a["back"]?.ToString()?.Trim().Trim('"') ?? "";
                var left = a["left"]?.ToString()?.Trim().Trim('"') ?? "";
                var right = a["right"]?.ToString()?.Trim().Trim('"') ?? "";
                foreach (var (which, path) in new[] { ("back", behind), ("left", left), ("right", right) })
                    if (path.Length > 0 && !File.Exists(path)) throw new InvalidOperationException($"There's no {which} picture at {path}.");
                var height = N(a, "height_mm");
                if (height is < 5 or > 300) throw new InvalidOperationException("height_mm is 5 to 300 mm.");
                var seed = a["seed"] is null ? 1 : (int)N(a, "seed");
                var high = !string.Equals(a["detail"]?.ToString(), "normal", StringComparison.OrdinalIgnoreCase);
                var safe = ProjectStore.SafeName(a["name"]?.ToString() ?? "") is { Length: > 0 } sn ? sn : "model";
                var folder = Path.Combine(ClaudeWorkspace.Folder, "designs");
                var stl = Path.Combine(folder, safe + ".stl");
                var most = a["colors"] is null ? 4 : (int)N(a, "colors");
                if (most is < 1 or > 4) throw new InvalidOperationException("colors is 1 to 4.");
                var tries = a["tries"] is null ? 1 : (int)N(a, "tries");
                if (tries is < 1 or > 3) throw new InvalidOperationException("tries is 1 to 3.");

                // The printer this is for: its bed decides the size and its spools the colours (read here, on the UI thread).
                var printer = ModelPrinter(a);
                if (BedFor(printer) is { } bed && height > bed.H)
                    throw new InvalidOperationException(
                        $"A {height:0.#} mm model is taller than {printer!.Name}'s bed of {bed.H:0} mm. Make it {bed.H:0} mm or less.");
                var loaded = new List<(PictureColors.Rgb? Color, string Text, string? Preset)>();
                if (most > 1)
                {
                    if (printer != null)
                        for (var head = 0; head < 4; head++)
                        {
                            var l = FilamentCheck.LoadedFor(printer, head);
                            PictureColors.Rgb? c = !l.Empty && l.Color is System.Windows.Media.SolidColorBrush brush ? new PictureColors.Rgb(brush.Color.R, brush.Color.G, brush.Color.B) : null;
                            loaded.Add((c, l.Empty ? "nothing" : l.Text, FilamentPicks.PresetFor(l)));
                        }
                }
                var pla = ProjectConverter.Filaments().FirstOrDefault(f => f.Contains("PLA", StringComparison.OrdinalIgnoreCase));

                var png = Path.Combine(folder, safe + "-preview.png");
                Generator3D.Made made;
                double match;
                var tryNote = "";
                if (tries == 1)
                {
                    made = await Generator3D.ModelAsync(picture, stl, height, seed, high, behind, left, right);
                    await FitHeightAsync(stl, safe, height);
                    match = await Task.Run(() =>
                    {
                        var (m, c) = (Sculpt.ReadStl(stl), PictureColors.Load(File.Exists(made.Cutout) ? made.Cutout : picture));
                        return PictureColors.Match(m, c, PictureColors.ViewTurn(m, c));
                    });
                }
                else
                {
                    // A few seeds, and the one whose front view matches the picture's outline best is kept.
                    var attempts = new List<(string Stl, Generator3D.Made Made, double Match)>();
                    string? tryError = null;
                    for (var i = 0; i < tries; i++)
                    {
                        var attempt = Path.Combine(folder, $"{safe} try {i + 1}.stl");
                        try
                        {
                            var one = await Generator3D.ModelAsync(picture, attempt, height, seed + i, high, behind, left, right);
                            await FitHeightAsync(attempt, $"{safe} try {i + 1}", height);
                            var cutOne = await Task.Run(() => PictureColors.Load(File.Exists(one.Cutout) ? one.Cutout : picture));
                            var score = await Task.Run(() => { var m = Sculpt.ReadStl(attempt); return PictureColors.Match(m, cutOne, PictureColors.ViewTurn(m, cutOne)); });
                            attempts.Add((attempt, one, score));
                            Log.Info($"Claude's model try {i + 1} from a picture ({one.Seconds:0} s) matches its outline {score:P0}");
                        }
                        catch (Exception e)
                        {
                            // One seed that fails loses only that try: another may have made a good model.
                            tryError ??= e.Message;
                            try { File.Delete(attempt); } catch { /* nothing to tidy */ }
                            Log.Warn($"Claude's model try {i + 1} from a picture was not made", e);
                        }
                    }
                    if (attempts.Count == 0) throw new InvalidOperationException($"No try made a model: {tryError}");
                    tryNote = string.Format(Inv, " Tries: {0}; kept the best.",
                        string.Join(", ", attempts.Select(a => (a.Match * 100).ToString("0", Inv) + "%")));
                    if (attempts.Count < tries) tryNote += $" {attempts.Count} of {tries} tries made a model; the rest failed (see the log).";
                    var best = 0;
                    for (var i = 1; i < attempts.Count; i++) if (attempts[i].Match > attempts[best].Match) best = i;
                    made = attempts[best].Made;
                    match = attempts[best].Match;
                    if (!string.Equals(attempts[best].Stl, stl, StringComparison.OrdinalIgnoreCase))
                    {
                        File.Move(attempts[best].Stl, stl, true);
                        made = made with { Stl = stl };
                    }
                    foreach (var (otherStl, otherMade, _) in attempts)
                    {
                        try { if (File.Exists(otherStl) && !string.Equals(otherStl, stl, StringComparison.OrdinalIgnoreCase)) File.Delete(otherStl); } catch { }
                        try { if (File.Exists(otherMade.Cutout) && !string.Equals(otherMade.Cutout, made.Cutout, StringComparison.OrdinalIgnoreCase)) File.Delete(otherMade.Cutout); } catch { }
                    }
                }
                var mesh = await Task.Run(() => Sculpt.Picture(stl, png));
                var size = mesh.Max - mesh.Min;
                // The bed decides too: a model wider than it would only fail later, in the slicer.
                var bedNote = "";
                if (BedFor(printer) is { } b)
                {
                    var (fits, largest) = BedFit(b, size.X, size.Y, size.Z);
                    if (!fits)
                        bedNote = $"{printer!.Name}'s bed holds {b.W:0} × {b.D:0} × {b.H:0} mm, and this model is " +
                                  $"{size.X:0} × {size.Y:0} × {size.Z:0} mm. The largest that fits is {largest:0} mm tall: resize_model it to that, or make it again shorter.";
                }
                var pieces = mesh.Pieces();
                Log.Info($"Claude made a model from a picture ({made.Seconds:0} s, {made.Triangles} triangles, outline match {match:P0}): {Path.GetFileName(stl)}");

                // Colours from the picture, as filaments, and a project with them painted on.
                var colourLines = new List<string>();
                string? project = null;
                // Paint from every picture given: back_picture (or the shape's back picture) and the left and right ones.
                var paintBack = back.Length > 0 ? back : behind;
                if (most > 1)
                    (colourLines, project) = await PaintFromPicture(mesh, File.Exists(made.Cutout) ? made.Cutout : picture, folder, safe, most,
                                                                    printer, loaded, pla, png, paintBack, left, right);

                // Noted beside the model, so resize_model can paint it again from the same picture.
                try
                {
                    File.WriteAllText(Path.Combine(folder, safe + ".json"), new JsonObject
                    {
                        ["picture"] = picture,
                        ["cutout"] = made.Cutout,
                        ["back"] = back.Length > 0 ? back : behind,
                        ["left"] = left,
                        ["right"] = right,
                        ["height_mm"] = height,
                        ["seed"] = seed,
                        ["high"] = high,
                    }.ToJsonString());
                }
                catch { /* resize_model then makes it one colour */ }

                return string.Join("\n",
                    $"Saved {stl}",
                    $"Made on {made.By}." + (made.Note.Length > 0 ? " " + made.Note : ""),
                    string.Format(Inv, "Outline match {0:P0}, seen from the picture's own angle (100% = the picture's own outline).", match) + tryNote,
                    match < 0.6 ? "The shape is loose against the picture: read the preview, and try another seed or a clearer picture if it's off." : "",
                    string.Format(Inv, "Size {0:0.0} × {1:0.0} × {2:0.0} mm (X × Y × Z), {3:0.0} cm³ (about {4:0} g solid), {5:N0} triangles, {6}.",
                        size.X, size.Y, size.Z, mesh.Volume / 1000, mesh.Volume / 1000 * 1.25, mesh.Triangles.Count,
                        made.Watertight ? "closed (printable as it is)" : "not fully closed (the slicer usually repairs that)"),
                    pieces.Count > 1 ? $"{pieces.Count} separate pieces: the slicer prints them all, but small ones may be stray bits." : "One piece.",
                    bedNote,
                    $"The cut-out picture it was made from: {made.Cutout}",
                    string.Join("\n", colourLines),
                    project != null ? $"Project with the colors painted on (filament n prints from toolhead T(n-1)): {project}. open_in_slicer this, not the STL." : "",
                    $"Preview: {png} (top row: front, right side; bottom row: top, three-quarter view; grid lines 10 mm apart{(project != null ? "; in the picture's colors" : "")}). Compare it with the picture before sending it on.")
                    .Replace("\n\n", "\n");
            }
            case "split_by_color":
            {
                var asked = a["model"]?.ToString()?.Trim().Trim('"') ?? "";
                if (asked.Length == 0) throw new InvalidOperationException("Say which model to split.");
                var designs = Path.Combine(ClaudeWorkspace.Folder, "designs");
                var plain = Path.GetFileNameWithoutExtension(asked);
                var named = ProjectStore.SafeName(plain) is { Length: > 0 } fixedName ? fixedName : plain;
                var from = File.Exists(asked) ? asked
                    : Path.Combine(designs, named + (asked.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) ? ".3mf" : ".stl"));
                if (!File.Exists(from) && !from.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase))
                {
                    var alt = Path.Combine(designs, named + ".3mf");
                    if (File.Exists(alt)) from = alt;
                }
                if (!File.Exists(from)) throw new InvalidOperationException($"There's no model at {from}.");
                if (from.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase))
                {
                    var look = await Task.Run(() => PaintedModel.Look(from));
                    if (!look.HasPaint) throw new InvalidOperationException(PaintedModel.NotPaintedSentence);
                    if (look.Objects != 1 || look.Reason != null)
                        throw new InvalidOperationException(look.Reason ?? PaintedModel.SeveralPartsSentence);
                    return await SplitPaintedAsync(from, look.ObjectId!, a, named, designs);
                }
                var most = a["colors"] is null ? 4 : (int)N(a, "colors");
                if (most is < 2 or > 6) throw new InvalidOperationException("colors is 2 to 6.");
                var smallest = a["smallest_mm"] is null ? 4 : N(a, "smallest_mm");
                if (smallest is < 2 or > 10) throw new InvalidOperationException("smallest_mm is 2 to 10 mm.");
                JsonObject? notes = null;
                try { notes = JsonNode.Parse(File.ReadAllText(Path.ChangeExtension(from, ".json"))) as JsonObject; }
                catch { /* no notes: no picture to take the colours from */ }
                var cut = notes?["cutout"]?.ToString() ?? "";
                if (cut.Length == 0 || !File.Exists(cut))
                    throw new InvalidOperationException("There's no picture noted beside this model, so it has no colors to split: split a model made by model_from_picture.");
                var printer = ModelPrinter(a);
                var loaded = LoadedSpools(printer);
                var mesh = await Task.Run(() => Sculpt.ReadStl(from));
                var cutout = await Task.Run(() => PictureColors.Load(cut));
                var main = await Task.Run(() => PictureColors.MainColors(cutout, most));
                if (main.Count < 2) throw new InvalidOperationException("The picture has one main color: there is nothing to split into colors.");
                var palette = main.Select(m => m.Color).ToList();
                var slot = await Task.Run(() => PictureColors.Paint(mesh, cutout, palette));
                var safe = ProjectStore.SafeName(a["name"]?.ToString() ?? named + " parts") is { Length: > 0 } sn ? sn : named + " parts";
                var made = await Task.Run(() => ColourSplit.Make(safe, mesh, slot, palette, new ColourSplit.Settings(most, smallest), designs));
                var lines = new List<string> { ColourSplit.Describe(made, palette) };
                for (var p = 0; p < palette.Count; p++)
                {
                    var spool = loaded.FirstOrDefault(l => l.Color is { } c && PictureColors.Difference(palette[p], c) < 30);
                    lines.Add(spool.Color is { } sc
                        ? $"Filament {p + 1} ({palette[p].Hex}) matches a loaded spool: {spool.Text}."
                        : $"Filament {p + 1} ({palette[p].Hex}) has no loaded spool close to it: load one, or every plate of that color needs it.");
                }
                string? project = null;
                if (printer != null)
                {
                    var pla = ProjectConverter.Filaments().FirstOrDefault(f => f.Contains("PLA", StringComparison.OrdinalIgnoreCase));
                    var presets = new List<string>();
                    var colours = new List<string>();
                    for (var p = 0; p < palette.Count; p++)
                    {
                        var spool = loaded.FirstOrDefault(l => l.Color is { } c && PictureColors.Difference(palette[p], c) < 30);
                        presets.Add(spool.Preset ?? pla ?? "");
                        colours.Add(palette[p].Hex);
                    }
                    if (presets.Any(f => f.Length == 0)) lines.Add("No project made: no filament preset to use for a color.");
                    else
                        try
                        {
                            var plates = made.Plates.Select(plate => (plate.Colour, (IReadOnlyList<string>)made.Parts.Where(x => plate.Names.Contains(x.Name)).Select(x => x.Stl).ToList())).ToList();
                            project = await ClaudeSlicer.ColourPlatesAsync(printer, safe, plates, presets, colours, designs);
                        }
                        catch (Exception e)
                        {
                            lines.Add($"No project made ({e.Message}). The parts and their pictures are ready on their own.");
                            Log.Warn("Claude split: no plate project", e);
                        }
                }
                if (project != null) lines.Add($"Project with one plate per color (filament n prints from toolhead T(n-1)): {project}. open_in_slicer this, not the STLs.");
                Log.Info($"Claude split {Path.GetFileName(from)} into {made.Parts.Count} color parts ({made.Seconds:0} s)");
                return string.Join("\n", lines);
            }
            case "resize_model":
            {
                var asked = a["model"]?.ToString()?.Trim().Trim('"') ?? "";
                if (asked.Length == 0) throw new InvalidOperationException("Say which model to resize.");
                var designs = Path.Combine(ClaudeWorkspace.Folder, "designs");
                // The name model_from_picture saved it under (spaces and symbols become underscores).
                var plain = Path.GetFileNameWithoutExtension(asked);
                var named = ProjectStore.SafeName(plain) is { Length: > 0 } fixedName ? fixedName : plain;
                var from = File.Exists(asked) ? asked : Path.Combine(designs, named + ".stl");
                if (!File.Exists(from)) throw new InvalidOperationException($"There's no model at {from}.");
                var height = N(a, "height_mm");
                if (height is < 5 or > 300) throw new InvalidOperationException("height_mm is 5 to 300 mm.");
                var most = a["colors"] is null ? 4 : (int)N(a, "colors");
                if (most is < 1 or > 4) throw new InvalidOperationException("colors is 1 to 4.");

                // The picture it was made from, noted beside the model by model_from_picture (and copied to the resized one).
                JsonObject? notes = null;
                try { notes = JsonNode.Parse(File.ReadAllText(Path.ChangeExtension(from, ".json"))) as JsonObject; }
                catch { /* no notes: one colour */ }
                var cut = notes?["cutout"]?.ToString() ?? "";
                var behind = notes?["back"]?.ToString() ?? "";
                var onLeft = notes?["left"]?.ToString() ?? "";
                var onRight = notes?["right"]?.ToString() ?? "";

                var mesh = await Task.Run(() => Sculpt.ReadStl(from));
                var was = mesh.Max.Z - mesh.Min.Z;
                if (was < 1) throw new InvalidOperationException("That model has no height to scale.");
                var scale = height / was;

                // The bed decides too: a size that doesn't fit would only fail later, in the slicer.
                var printer = ModelPrinter(a);
                if (BedFor(printer) is { } bed)
                {
                    var now = mesh.Max - mesh.Min;
                    var (fits, largest) = BedFit(bed, now.X * scale, now.Y * scale, height);
                    if (!fits)
                        throw new InvalidOperationException(
                            $"{printer!.Name}'s bed holds {bed.W:0} × {bed.D:0} × {bed.H:0} mm, and {height:0} mm tall this model would be " +
                            $"{now.X * scale:0} × {now.Y * scale:0} mm across. The largest that fits is {largest:0} mm tall.");
                }
                var resized = await Task.Run(() => Sculpt.Resize(mesh, height));
                // Made safe like model_from_picture's name, so the file can be found again by the name given.
                var safe = ProjectStore.SafeName(a["name"]?.ToString() ?? $"{Path.GetFileNameWithoutExtension(from)} {height:0} mm") is { Length: > 0 } sn
                    ? sn : "resized";
                var stl = Path.Combine(designs, safe + ".stl");
                if (string.Equals(Path.GetFullPath(stl), Path.GetFullPath(from), StringComparison.OrdinalIgnoreCase))
                {
                    // That name is the model's own: keep the original and put the copy beside it.
                    safe = ProjectStore.SafeName(safe + " 2") is { Length: > 0 } sn2 ? sn2 : safe + " 2";
                    stl = Path.Combine(designs, safe + ".stl");
                }
                await Task.Run(() => Sculpt.WriteStl(resized, stl, safe));
                var png = Path.Combine(designs, safe + "-preview.png");
                await Task.Run(() => Sculpt.Picture(stl, png));
                if (notes != null)
                {
                    // A second resize can paint it again from the same picture.
                    try { notes["height_mm"] = height; File.WriteAllText(Path.Combine(designs, safe + ".json"), notes.ToJsonString()); }
                    catch { /* the next resize is one colour */ }
                }
                Log.Info($"Claude resized {Path.GetFileName(from)} from {was:0.0} to {height:0.0} mm (x{scale:0.00})");

                var colourLines = new List<string>();
                string? project = null;
                if (most > 1 && cut.Length > 0 && File.Exists(cut))
                {
                    var loaded = LoadedSpools(printer);
                    var pla = ProjectConverter.Filaments().FirstOrDefault(f => f.Contains("PLA", StringComparison.OrdinalIgnoreCase));
                    (colourLines, project) = await PaintFromPicture(resized, cut, designs, safe, most, printer, loaded, pla, png, behind, onLeft, onRight);
                }
                else if (most > 1) colourLines.Add("No picture noted with this model, so it is one color.");

                var size = resized.Max - resized.Min;
                return string.Join("\n",
                    $"Saved {stl}",
                    string.Format(Inv, "Scaled from {0:0.0} mm to {1:0.0} mm tall (x{2:0.00}): the same shape, on the same flat base, so it still stands.", was, height, scale),
                    string.Format(Inv, "Size {0:0.0} × {1:0.0} × {2:0.0} mm (X × Y × Z), {3:0.0} cm³ (about {4:0} g solid), {5:N0} triangles.",
                        size.X, size.Y, size.Z, resized.Volume / 1000, resized.Volume / 1000 * 1.25, resized.Triangles.Count),
                    string.Join("\n", colourLines),
                    project != null ? $"Project with the colors painted on (filament n prints from toolhead T(n-1)): {project}. open_in_slicer this, not the STL." : "",
                    $"Preview: {png}")
                    .Replace("\n\n", "\n");
            }
            case "design_to_prepare":
            {
                var separate = a["separate"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
                var text = await DesignAsync([("commit_to_plate", new JsonObject { ["separate"] = separate })], show: false);
                Log.Info("Claude sent its design to Prepare in the Slicer tab");
                return text + "The design is on the current plate in the Prepare tab.";
            }
            default: throw new InvalidOperationException($"There's no ForgeControl tool called {name}.");
        }
    }

    /// <summary>The printer a model is made for: the one asked for, or the first that has a slicer printer preset.</summary>
    static PrinterViewModel? ModelPrinter(JsonObject a) =>
        a["printer"] is not null ? FindPrinter(a) : Printers.FirstOrDefault(p => SlicerProfiles.MachineFor(p) != null);

    /// <summary>The build size of a printer's slicer preset (width, depth, height in mm), or null when it can't be read.</summary>
    static (double W, double D, double H)? BedFor(PrinterViewModel? printer)
    {
        if (printer == null) return null;
        try
        {
            if (SlicerProfiles.MachineFor(printer) is not { } machine) return null;
            var bed = SplitToFit.BedOf(SlicerProfiles.Flatten("machine", machine));
            return (bed[0], bed[1], bed[2]);
        }
        catch (Exception e)
        {
            // No preset to read (or one that can't be read): today's 300 mm limit stands, so nothing is refused wrongly.
            Log.Warn($"Couldn't read {printer.Name}'s build size, so a model's size isn't checked against the bed", e);
            return null;
        }
    }

    /// <summary>
    /// Whether a model this size fits the bed, turned a quarter if that helps, and the largest height it could be
    /// instead. A model bigger than the bed only fails later, in the slicer, so the tools check here first.
    /// </summary>
    public static (bool Fits, double Largest) BedFit((double W, double D, double H) bed, double x, double y, double z)
    {
        var (ax, ay, az) = (Math.Max(x, 1e-6), Math.Max(y, 1e-6), Math.Max(z, 1e-6));
        // A model can be turned a quarter on the bed, so it may use the bed either way round.
        var plan = Math.Max(Math.Min(bed.W / ax, bed.D / ay), Math.Min(bed.W / ay, bed.D / ax));
        var tall = bed.H / az;
        return (plan >= 1 - 1e-9 && tall >= 1 - 1e-9, z * Math.Min(plan, tall));
    }

    /// <summary>
    /// The generator cuts the flat base after it scales the model, so the model comes out a little short (60 mm asked
    /// can be 58.8 mm). Scale it to the height asked, as resize_model does, and keep the base on the bed.
    /// </summary>
    static async Task FitHeightAsync(string stl, string name, double height)
    {
        var mesh = await Task.Run(() => Sculpt.ReadStl(stl));
        if (Math.Abs(mesh.Max.Z - mesh.Min.Z - height) < 0.05) return;
        var fitted = await Task.Run(() => Sculpt.Resize(mesh, height));
        await Task.Run(() => Sculpt.WriteStl(fitted, stl, name));
    }

    /// <summary>
    /// Paints a model from its picture with up to <paramref name="most"/> colours, saves the painted 3MF and the
    /// coloured preview, and makes the project. Shared by model_from_picture and resize_model.
    /// </summary>
    static async Task<(List<string> Lines, string? Project)> PaintFromPicture(
        Sculpt.Mesh mesh, string cutoutFile, string folder, string safe, int most,
        PrinterViewModel? printer, List<(PictureColors.Rgb? Color, string Text, string? Preset)> loaded, string? pla, string png,
        string? backFile = null, string? leftFile = null, string? rightFile = null)
    {
        var colourLines = new List<string>();
        string? project = null;
        try
        {
            var cut = await Task.Run(() => PictureColors.Load(cutoutFile));
            // The other views paint their own side: behind, seen from the model's left, and from its right.
            async Task<PictureColors.Image?> Side(string? file, string name)
            {
                if (file is not { Length: > 0 } f || !File.Exists(f)) return null;
                try { return await Task.Run(() => PictureColors.Load(f)); }
                catch (Exception e)
                {
                    colourLines.Add($"The {name} picture couldn't be read ({e.Message}): the {name} takes the nearest front color.");
                    Log.Warn($"Claude model: no {name} picture", e);
                    return null;
                }
            }
            var behind = await Side(backFile, "back");
            var onLeft = await Side(leftFile, "left");
            var onRight = await Side(rightFile, "right");
            if (behind != null)
            {
                // The back was drawn from a description, so it may not be the same thing: score its outline against the
                // model's back view (mirrored), as the front picture is scored. A poor match puts colours in the wrong
                // place, so the back keeps the nearest front colour instead.
                var backMatch = await Task.Run(() => PictureColors.FrontMatch(mesh, behind, fromBehind: true));
                if (backMatch < 0.6)
                {
                    colourLines.Add(string.Format(Inv, "The back picture doesn't look like the model's back (outline match {0:P0}): the back takes the nearest front color. Draw it again with the same pose, or try another seed.", backMatch));
                    Log.Info($"Claude model: back picture left out, its outline matches the model's back {backMatch:P0}");
                    behind = null;
                }
            }
            var main = await Task.Run(() => PictureColors.MainColors(cut, most));
            // A colour only another picture has gets a filament of its own, so a side isn't painted in the front's colours.
            foreach (var (other, name) in new[] { (behind, "back"), (onLeft, "left"), (onRight, "right") })
            {
                if (other == null) continue;
                try { main = PictureColors.Combine(main, PictureColors.MainColors(other, most), most); }
                catch (Exception e)
                {
                    colourLines.Add($"The {name} picture gave no colors ({e.Message}): the {name} takes the nearest front color.");
                    Log.Warn($"Claude model: no colors in the {name} picture", e);
                    if (name == "back") behind = null;
                    else if (name == "left") onLeft = null;
                    else onRight = null;
                }
            }
            if (main.Count < 2) colourLines.Add("The picture has one main color: left plain.");
            else
            {
                var palette = main.Select(m => m.Color).ToList();
                var to = PictureColors.MatchSlots(palette, loaded.Select(l => l.Color).ToList());
                var turn = await Task.Run(() => PictureColors.ViewTurn(mesh, cut));
                if (turn != 0) Log.Info($"Claude model: its picture was seen from {turn:0}° round it; the colors are put on from there");
                var painted = await Task.Run(() => PictureColors.Paint(mesh, cut, palette, back: behind, left: onLeft, right: onRight, turn: turn));
                var own = new List<string>();
                if (behind != null) own.Add("back");
                if (onLeft != null) own.Add("left");
                if (onRight != null) own.Add("right");
                if (own.Count > 0)
                    colourLines.Add(own.Count == 1
                        ? $"The {own[0]} is painted from the {own[0]} picture's own colors."
                        : $"The {string.Join(", ", own)} are each painted from their own picture's colors.");
                // Split the triangles on a colour border into four, twice, and paint the finer mesh again, so a border
                // follows the picture instead of the old triangles: that is what stops colours looking ragged and speckled.
                var fine = await Task.Run(() => PictureColors.Refine(mesh, painted));
                var slot = await Task.Run(() => PictureColors.Paint(fine, cut, palette, back: behind, left: onLeft, right: onRight, turn: turn).Select(p => to[p - 1]).ToArray());
                var slots = to.Max();
                var colours = new string[slots];
                var presets = new string[slots];
                for (var s = 1; s <= slots; s++)
                {
                    var p = Array.IndexOf(to, s);
                    var spool = s - 1 < loaded.Count ? loaded[s - 1] : default;
                    colours[s - 1] = p >= 0 ? palette[p].Hex : spool.Color?.Hex ?? "#FFFFFF";
                    presets[s - 1] = spool.Preset ?? pla ?? "";
                }
                var tints = Enumerable.Range(1, slots).Select(s => Array.IndexOf(to, s) is var p and >= 0 ? palette[p] : new PictureColors.Rgb(200, 200, 200)).ToList();
                await Task.Run(() => Sculpt.SavePng(Sculpt.Render(PictureColors.Parts(fine, slot, tints), 480), 960, 960, png));
                var paintedFile = Path.Combine(folder, safe + "-painted.3mf");
                await Task.Run(() => PictureColors.Write3mf(fine, slot, paintedFile, safe));
                for (var p = 0; p < palette.Count; p++)
                {
                    var s = to[p];
                    var spool = s - 1 < loaded.Count ? loaded[s - 1] : default;
                    var match = spool.Color is { } sc && PictureColors.Difference(palette[p], sc) < 30;
                    colourLines.Add(string.Format(Inv, "Filament {0} (T{1}): {2} {3:P0} of the picture; {4}", s, s - 1, palette[p].Hex, main[p].Share,
                        printer == null ? "no printer to match spools from"
                        : match ? $"T{s - 1} holds {spool.Text}, a good match"
                        : $"T{s - 1} holds {spool.Text}: load a spool of about this color, or say which color to use instead"));
                }
                if (printer == null) colourLines.Add($"No project made: no printer has a printer preset. The painted model is {paintedFile} (it opens painted in the slicer).");
                else if (presets.Any(f => f.Length == 0)) colourLines.Add($"No project made: no filament preset to use. The painted model is {paintedFile}.");
                else
                    try { project = await ClaudeSlicer.PaintedProjectAsync(printer, safe, paintedFile, presets, colours, folder); }
                    catch (Exception e) { colourLines.Add($"No project made ({e.Message}). The painted model is {paintedFile}."); Log.Warn("Claude model: no color project", e); }
                Log.Info($"Claude colored {safe} from its picture: {string.Join(", ", palette.Select((c, i) => $"{c.Hex}→{to[i]}"))}");
            }
        }
        catch (Exception e) { colourLines.Add($"Couldn't color it ({e.Message}): it's one color."); Log.Warn("Claude model: coloring failed", e); }
        return (colourLines, project);
    }

    /// <summary>The four toolhead spools of a printer, with the filament preset each one would print with.</summary>
    static List<(PictureColors.Rgb? Color, string Text, string? Preset)> LoadedSpools(PrinterViewModel? printer)
    {
        var loaded = new List<(PictureColors.Rgb? Color, string Text, string? Preset)>();
        if (printer == null) return loaded;
        for (var head = 0; head < 4; head++)
        {
            var l = FilamentCheck.LoadedFor(printer, head);
            PictureColors.Rgb? c = !l.Empty && l.Color is System.Windows.Media.SolidColorBrush brush ? new PictureColors.Rgb(brush.Color.R, brush.Color.G, brush.Color.B) : null;
            loaded.Add((c, l.Empty ? "nothing" : l.Text, FilamentPicks.PresetFor(l)));
        }
        return loaded;
    }

    /// <summary>
    /// Runs Design tab commands in the Slicer tab's slicer (started and shown first). <paramref name="show"/>: switch the
    /// slicer to its Design tab first, so the person sees the part being built.
    /// </summary>
    static async Task<string> DesignAsync(List<(string Method, JsonNode? Params)> steps, bool show)
    {
        if (!ForgeControl.MainWindow.TryShowSlicer()) throw new InvalidOperationException($"{SlicerProfiles.SlicerName} isn't set up on this PC.");
        var all = show ? [("show_design", (JsonNode?)null), .. steps] : steps;
        // The slicer may be starting (a minute or so).
        var done = await DesignControl.RunAsync(all, TimeSpan.FromSeconds(120));
        if (show && done.Count > 0 && done[0].Error == null) done.RemoveAt(0);
        var text = DesignControl.Describe(done, steps.Count);
        if (done.Count > 0 && done[^1].Error != null) throw new InvalidOperationException(text);   // marked as failed for Claude
        if (show && steps.Any(s => DesignControl.Changes(s.Method)))
            try { text += await DesignControl.PictureAsync(DesignPictures, null, TimeSpan.FromSeconds(10)); }
            catch (Exception e) { Log.Info("No picture of the design: " + e.Message); }   // an older slicer, or nothing solid yet
        return text;
    }

    static string DesignPictures => Path.Combine(ClaudeWorkspace.Folder, "designs", "design tab");

    /// <summary>The tools whose answer carries its picture along, not just where it is.</summary>
    public static bool ShowsPicture(string tool) => tool is "design" or "design_picture" or "photo_zoom" or "measure_photo";

    static string PhotoPath(JsonObject a) =>
        a["photo"]?.ToString().Trim().Trim('"') is { Length: > 0 } p && File.Exists(p) && Photos.IsPicture(p)
            ? p : throw new InvalidOperationException($"There's no picture at {a["photo"]}.");

    static Point PhotoPoint(JsonNode? n) =>
        n is JsonArray { Count: 2 } p ? new Point(N(p, 0), N(p, 1)) : throw new InvalidOperationException("A place in the photo is [x, y] in its pixels.");

    static void Online(PrinterViewModel p)
    {
        if (!p.IsOnline) throw new InvalidOperationException($"{p.Name} isn't connected.");
    }

    /// <summary>Logged, and noted in that printer's notes.md in Claude's folder, so the change is never a mystery later.</summary>
    static string Done(PrinterViewModel p, string what)
    {
        Log.Info($"Claude on {p.Name}: {what}");
        try
        {
            var dir = Path.Combine(ClaudeWorkspace.Folder, new string(p.Name.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray()));
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "notes.md"), $"- {DateTime.Now:yyyy-MM-dd HH:mm} (ForgeControl tool) {what}\n");
        }
        catch { /* the log has it */ }
        return $"{what} on {p.Name}.";
    }

    static string PrintersText()
    {
        var lines = new List<string>();
        foreach (var p in Printers)
        {
            var heads = Enumerable.Range(0, p.Tools.Count > 0 ? p.Tools.Count : 4).Select(h => $"T{h} {FilamentCheck.LoadedFor(p, h).Text}");
            var queued = App.Settings.IsClient ? "" : $"; {App.Runs.WaitingFor(p.Name)} plate(s) queued";
            var parts = p.HasJob ? SkipParts.ListText(p.Status("exclude_object")) : "";
            var plug = p.HasPlug ? $"; smart plug {(p.PlugOn is true ? "on" : p.PlugOn is false ? "off" : "no answer")} (follows the chamber light)" : "";
            lines.Add($"{p.Name}: {(p.IsOnline ? p.StatusText : "offline")}{(p.CanStartPrint ? " (ready to print)" : "")}{queued}; {string.Join(", ", heads)}"
                      + (parts.Length > 0 ? $"; parts: {parts}" : "") + plug);
        }
        return string.Join("\n", lines);
    }

    sealed record Found(ProjectInfo Project, string? RemoteFolder);

    static async Task<List<Found>> AllProjects()
    {
        if (App.Settings.IsClient)
            return (await HubClient.ProjectsAsync()).Select(h => new Found(h.Project, h.Folder)).ToList();
        var root = App.Settings.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) throw new InvalidOperationException("The Library folder isn't set up on this PC.");
        return (await Task.Run(() => ProjectStore.List(root))).Select(p => new Found(p, null)).ToList();
    }

    static async Task<Found> Project(int number)
    {
        var all = await AllProjects();
        return all.FirstOrDefault(f => f.Project.Number == number) ?? throw new InvalidOperationException($"There's no Library project #{number}.");
    }

    static async Task<string> LibraryText(string query)
    {
        var all = await AllProjects();
        var q = query.Trim();
        var hits = (q.Length == 0 ? all.OrderByDescending(f => f.Project.Number)
                    : all.Where(f => f.Project.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                                     || f.Project.Collections.Any(c => c.Contains(q, StringComparison.OrdinalIgnoreCase))
                                     || f.Project.Plates.Any(pl => pl.Filaments.Any(x => x.Name.Contains(q, StringComparison.OrdinalIgnoreCase)))))
                   .Take(40).ToList();
        if (hits.Count == 0) return "Nothing in the Library matches that.";
        return string.Join("\n", hits.Select(f =>
        {
            var p = f.Project;
            var plates = p.Plates.Select((pl, i) => $"plate {i + 1}: {string.Join(" + ", pl.Filaments.Select(x => $"T{x.Tool} {x.Type}"))}, {pl.EstimatedSeconds / 60:0} min");
            return $"#{p.Number} {p.Name}{(p.Collections.Count > 0 ? $" [{string.Join(", ", p.Collections)}]" : "")}: {string.Join("; ", plates)}";
        }));
    }

    static void FilamentsMatch(PrinterViewModel p, IEnumerable<FilamentInfo> needed)
    {
        var bad = needed.Select(f => FilamentCheck.Compare(p, f)).Where(m => !m.Ok)
                        .Select(m => $"T{m.Needed.Tool} needs {m.Needed.Type}, has {m.Loaded.Text}").ToList();
        if (bad.Count > 0)
            throw new InvalidOperationException($"Not started on {p.Name}: {string.Join("; ", bad)}. Load the right spool, or print it from ForgeControl's Print window to pick other toolheads.");
    }

    static async Task<string> PrintPlateAsync(PrinterViewModel p, int number, int plate)
    {
        var f = await Project(number);
        var i = plate - 1;
        if (i < 0 || i >= f.Project.Plates.Count) throw new InvalidOperationException($"#{number} has {f.Project.Plates.Count} plate(s).");
        if (!p.CanStartPrint) throw new InvalidOperationException($"{p.Name} isn't ready to print ({p.StatusText}).");
        FilamentsMatch(p, f.Project.Plates[i].Filaments);
        string file;
        if (f.RemoteFolder != null) file = (await HubClient.PrintAsync(f.RemoteFolder, i, p.Name)).RemoteFile;
        else file = await App.Runs.PrintOneAsync(f.Project, i, p);
        return Done(p, $"Started #{number} {f.Project.Name}{(f.Project.Plates.Count > 1 ? $" plate {plate}" : "")} ({Path.GetFileName(file)})");
    }

    static async Task<string> PrintFileAsync(PrinterViewModel p, string path)
    {
        var (problem, needs) = CheckFile(path, p.IsKobra ? p : null);
        if (problem != null) throw new InvalidOperationException(problem);
        if (!p.CanStartPrint) throw new InvalidOperationException($"{p.Name} isn't ready to print ({p.StatusText}).");
        FilamentsMatch(p, needs.Select(kv => new FilamentInfo { Tool = kv.Key, Type = kv.Value }).Where(x => x.Type.Length > 0));
        var remote = await PrintService.StartAsync(p, path);
        return Done(p, $"Started {Path.GetFileName(path)} ({remote})");
    }

    static async Task<string> QueuePlateAsync(PrinterViewModel p, int number, int plate)
    {
        var f = await Project(number);
        var i = plate - 1;
        if (i < 0 || i >= f.Project.Plates.Count) throw new InvalidOperationException($"#{number} has {f.Project.Plates.Count} plate(s).");
        if (f.RemoteFolder != null) await HubClient.QueueAsync(f.RemoteFolder, i, p.Name, null);
        else App.Runs.Enqueue(f.Project, i, p.Name, null);
        return Done(p, $"Queued #{number} {f.Project.Name}{(f.Project.Plates.Count > 1 ? $" plate {plate}" : "")}");
    }

    static async Task<string> StartNextAsync(PrinterViewModel p)
    {
        string? file;
        if (App.Settings.IsClient) file = (await HubClient.StartNextAsync(p.Name)).RemoteFile;
        else file = await App.Runs.StartNextOnAsync(p, JobOrigins.Server);
        if (string.IsNullOrEmpty(file)) return $"Nothing is waiting in {p.Name}'s queue.";
        return Done(p, $"Bed clear: started the next plate ({Path.GetFileName(file)})");
    }

    static async Task<string> ZOffsetAsync(PrinterViewModel p, double change)
    {
        Online(p);
        var reply = await p.Moonraker.CallAsync("printer.objects.query", new JsonObject { ["objects"] = new JsonObject { ["gcode_move"] = new JsonArray("homing_origin") } });
        var current = reply?["status"]?["gcode_move"]?["homing_origin"] is JsonArray o && o.Count > 2 && o[2] is JsonValue z ? z.GetValue<double>() : 0;
        if (!ZBase.TryGetValue(p.Name, out var start)) start = ZBase[p.Name] = current;
        if (ZProblem(change, current, start) is { } bad) throw new InvalidOperationException(bad);
        await p.GcodeAsync($"SET_GCODE_OFFSET Z_ADJUST={change.ToString("0.###", Inv)} MOVE=1");
        return Done(p, $"Z offset {change:+0.###;-0.###} mm (now {current + change:0.###})");
    }
}
