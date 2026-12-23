using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// Claude's work folder on this PC (%LOCALAPPDATA%\ForgeControl\claude): a CLAUDE.md written fresh at
/// every start from the current printers and folders, notes per printer, and the MCP config for ForgeControl's own tools.
/// </summary>
public static class ClaudeWorkspace
{
    public static string Folder => Path.Combine(AppSettings.LocalFolder, "claude");

    static string Safe(string s) => new(s.Select(c => char.IsLetterOrDigit(c) ? char.ToLowerInvariant(c) : '-').ToArray());

    /// <summary>Folders Claude may read and write besides its own: the Gallery and the photo folders.</summary>
    public static IEnumerable<string> ExtraDirs(AppSettings s)
    {
        if (!string.IsNullOrEmpty(s.ProjectsFolder)) yield return s.ProjectsFolder;
        foreach (var p in s.Printers.Where(p => !string.IsNullOrEmpty(p.PhotoFolder))) yield return p.PhotoFolder!;
    }

    /// <summary>Writes CLAUDE.md and the MCP config; returns the MCP config path (or null when there's no server to list).</summary>
    public static string? Prepare(AppSettings s)
    {
        Directory.CreateDirectory(Folder);
        foreach (var p in s.Printers) Directory.CreateDirectory(Path.Combine(Folder, Safe(p.Name)));
        File.WriteAllText(Path.Combine(Folder, "CLAUDE.md"), Instructions(s), new UTF8Encoding(false));

        var mcp = Path.Combine(Folder, "mcp.json");
        var servers = new JsonObject();
        // ForgeControl's own printer actions (printing, queue, Z offset…), served by this app on this PC.
        if (ClaudeMcpServer.EnsureStarted() is { } url)
            servers["forgecontrol"] = new JsonObject
            {
                ["type"] = "http",
                ["url"] = url,
                ["headers"] = new JsonObject { ["Authorization"] = $"Bearer {ClaudeMcpServer.Token}" },
            };
        if (servers.Count == 0)
        {
            if (File.Exists(mcp)) File.Delete(mcp);
            return null;
        }
        var cfg = new JsonObject { ["mcpServers"] = servers };
        File.WriteAllText(mcp, cfg.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        return mcp;
    }

    /// <summary>Short extra system prompt; the details are in CLAUDE.md.</summary>
    public static string SystemPrompt =>
        "You are running inside ForgeControl, a Windows app for the person's 3D printers. They see the printers' cameras " +
        "and status next to this chat. Read CLAUDE.md in the working folder first: it lists the printers, the Library " +
        "folder and the safety rules. Look into things properly and answer fully, as in any Claude Code session. The chat " +
        "shows plain text in a side panel, so prefer short paragraphs and simple lists over wide tables.";

    /// <summary>
    /// Settings file passed with --settings: actions that always ask first, whatever the permission mode. In auto mode
    /// Claude Code approves what looks safe on its own, and it can't tell that a POST to a printer's address runs G-code,
    /// so anything that acts on a printer, deletes files or changes the Library is listed here.
    /// </summary>
    public static string WritePermissions(AppSettings s, bool trusted = false, string file = "permissions.json")
    {
        var allow = new JsonArray();
        // ForgeControl's own tools do their checks and keep to their limits themselves: no card (unless asked to ask for everything).
        if (!s.ClaudeAskAll) allow.Add("mcp__forgecontrol");
        if (trusted)
        {
            // Trust for this session: nothing asks (the person turned it on, it ends with the session or after a few hours).
            var all = new JsonObject { ["permissions"] = new JsonObject { ["allow"] = new JsonArray("mcp__forgecontrol") } };
            Directory.CreateDirectory(Folder);
            var tf = Path.Combine(Folder, file);
            File.WriteAllText(tf, all.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
            return tf;
        }
        var ask = new JsonArray();
        string[] shellPatterns =
        {
            "*gcode/script*", "*/printer/print/*", "*/printer/emergency_stop*", "*/printer/restart*",
            "*/printer/firmware_restart*", "*/machine/*", "*/server/files/upload*",
            "*-Method Post*", "*-Method POST*", "*-Method post*", "*-Method Put*", "*-Method PUT*",
            "*-Method Delete*", "*-Method DELETE*", "*-Method Patch*", "*-Method PATCH*",
            "*-X POST*", "*-X PUT*", "*-X DELETE*", "*-XPOST*", "*--data*", "* -d *",
            "*Remove-Item*", "rm *", "del *", "*Move-Item*", "*Stop-Process*", "*Restart-Computer*", "*Stop-Computer*",
        };
        foreach (var tool in new[] { "PowerShell", "Bash" })
            foreach (var pattern in shellPatterns) ask.Add($"{tool}({pattern})");
        // The Library: projects are made and changed in the slicer and ForgeControl, never by Claude directly.
        if (!s.IsClient && !string.IsNullOrEmpty(s.ProjectsFolder))
        {
            var p = Path.GetFullPath(s.ProjectsFolder).TrimEnd('\\').Replace('\\', '/');
            ask.Add($"Edit(//{p}/**)");
            if (p.Length > 2 && p[1] == ':') ask.Add($"Edit(//{char.ToLowerInvariant(p[0])}{p[2..]}/**)");
        }
        var cfg = new JsonObject { ["permissions"] = new JsonObject { ["allow"] = allow, ["ask"] = ask } };
        Directory.CreateDirectory(Folder);
        var path = Path.Combine(Folder, file);
        File.WriteAllText(path, cfg.ToJsonString(new System.Text.Json.JsonSerializerOptions { WriteIndented = true }), new UTF8Encoding(false));
        return path;
    }

    internal static string Instructions(AppSettings s)
    {
        var sb = new StringBuilder();
        sb.AppendLine($"""
            # ForgeControl printer workspace

            You're running on the PC **{Environment.MachineName}**, inside ForgeControl (a Windows app). The person
            sees every printer's camera, status, toolheads and ACE slots next to this chat, so they can watch what
            you do. This folder is yours for notes, G-code and config backups: one sub-folder per printer.

            ## Printers

            Snapmaker U1s (4-toolhead toolchangers, Klipper + Moonraker), reachable from this PC (Tailscale or local
            network). A printer may have an ACE 2 Pro run by MultiACE (PAXX12 extended firmware): check for the `ace`
            object first. Without it, filament is loaded by hand and the printer's own record per head is in
            `print_task_config` (filament_type, filament_color_rgba, filament_vendor); the ACE commands below don't apply.

            | Name | Address | Moonraker | Camera snapshot | Notes folder |
            | --- | --- | --- | --- | --- |
            """);
        foreach (var p in s.Printers)
            sb.AppendLine($"| {p.Name} | {p.Host} | http://{p.Host}:{p.MoonrakerPort} | {CameraFeed.SnapshotUrl(p.Host, p.WebPort, p.Kind)} | `{Safe(p.Name)}\\` |");
        if (s.Printers.Count == 0) sb.AppendLine("| (none set up yet: ForgeControl ⚙ Settings → Printers) | | | | |");
        if (s.Printers.Where(p => PrinterKind.IsKobra(p.Kind)).Select(p => p.Name).ToList() is { Count: > 0 } kobras)
            sb.AppendLine($"""

                **Not a U1:** {string.Join(", ", kobras)} {(kobras.Count == 1 ? "is an Anycubic Kobra" : "are Anycubic Kobras")} with the Rinkhals firmware: one toolhead,
                Anycubic's own Klipper (GoKlipper) behind Moonraker, and its ACE slots in the `mmu` object. The U1's macros and
                MultiACE commands don't exist there. It can't start a gcode file that's in a folder ("Unable to open file"):
                files go straight into gcodes. Print with `print_plate` or `print_file` like on the others (one colour).
                """);

        sb.AppendLine($"""

            Keep a short running log of what you change on a printer in its folder's `notes.md`.
            To see what a printer looks like right now, download its camera snapshot and Read the image.

            ## Gallery (saved prints)

            Projects folder: `{(s.IsClient ? "on the ForgeControl server, not this PC" : s.ProjectsFolder ?? "(not chosen yet)")}`
            Each saved print is a numbered folder (`3-Switch2_Grips`) with `project.json` (name, plates with their gcode
            path, picture, filaments per toolhead, estimated time, and the print history), `gcode\`, `plates\` (plate
            pictures), `cover.png`, optional `model\` (the source .3mf) and `notes.md`. A `run.json` means plates are
            queued or printing. Read these freely. To print a Gallery project, the person normally uses ForgeControl
            (Gallery → the project → Print); suggest that. Don't edit project.json or run.json yourself.
            """);

        var photos = s.Printers.Where(p => !string.IsNullOrEmpty(p.PhotoFolder)).ToList();
        if (photos.Count > 0)
        {
            sb.AppendLine("\n## Print photos\n");
            sb.AppendLine("Photos the person takes of problem prints, from their phone (synced folders):\n");
            foreach (var p in photos) sb.AppendLine($"- {p.Name}: `{p.PhotoFolder}` (newest first: `Get-ChildItem '{p.PhotoFolder}' | Sort LastWriteTime -Desc`)");
            sb.AppendLine("""

                View a photo by reading the file. When asked to judge a print, say what you see, connect it to likely
                settings causes, and write what you saw and changed in that printer's notes.md: ForgeControl empties the
                photo folder after the printer's next successful print.
                """);
        }

        sb.AppendLine("""

            ## ForgeControl Slicer

            ForgeControl's own slicer (an OrcaSlicer build, in its Slicer tab) is the slicer here.
            Slice with ForgeControl's tools (below): `slicer_presets` shows each printer's printer preset, the
            preset matching each loaded spool, and the process and filament presets there are; `slice_model` slices a
            model or project in the background and returns the gcode path and estimates; `print_file` prints it.
            To slice: pick the printer, check its loaded spools match what the person wants (`printers`), pick a
            process preset close to what's asked (layer height, strength, speed), and put anything more specific in
            `changes` (only for this slice; mention them). Say the time and grams, and print only when asked.
            `open_in_slicer` shows a file in the Slicer tab when the person wants to look or change things by hand.
            The slicer's presets are files you can read and write (below).

            ### Making a part: sculpt or the Design tab

            Pick the tool by the kind of thing asked for:
            - **Realistic figures** (realistic, lifelike, detailed, "like a real fox", a statue, a bust, a mini with a
              real face) → the 3D generator: `generate_picture`, read the picture and redo it until it's right, then
              `model_from_picture` at the height asked, read its preview, then `open_in_slicer` the project it made. It
              colours the model from the picture (up to 4 filaments, matched to the loaded spools): tell the person
              which colours go on which toolhead and any spool to change; `colors: 1` for a plain one-colour print.
              For a coloured model, draw the back too (`generate_picture` with `view: "back"`, the same description) and
              give it as `back_picture`: without it the back takes the nearest front colour, so details and colours
              there are lost. It
              runs only on this PC with its own graphics card and needs setting up once per PC (⚙ Settings → Claude →
              3D generator); if it isn't set up, say so and offer to sculpt instead. A picture the person gives can go
              straight to `model_from_picture`. For a hard shape, `tries: 2` or `3` makes that many models from
              different seeds and keeps the one that matches the picture's outline best (each try takes 1–3 minutes).
              Another size of the same model is `resize_model`, never a second `model_from_picture`: it scales in a
              moment and keeps the shape and the flat base. To print it in colour, plate by plate with no hand painting,
              use `split_by_color`: it cuts the picture's colours into parts that peg together, lays each flat and puts
              each colour on its own plate.
            - **Stylised or cute figures, toys, multi-colour minis, anything rounded and organic** → `sculpt`. Never the
              Design tab: its revolves and extrudes make stacked, ridged blobs, not a creature.
            - **Mechanical parts** (brackets, boxes, lids, clips, mounts, hinges, anything with exact flat faces and
              holes) → the Design tab (`design_commands`, `design`, `design_to_prepare`).

            **A part that has to fit something real** (a cover, a clip, a replacement, a mount), with photos:
            1. Look at every photo first (`photo_zoom` for close-ups) and work out what each surface and edge is before
               any number. Say back what you think the part is.
            2. Ask for one real measurement, the longest straight one that's easy to get, if none was given. Best of all is
               a store or library card (85.6 × 53.98 mm, like a bank card; never ask for a photo of a bank card itself) or a
               sheet of paper, lying flat on the surface in the photo.
            3. `measure_photo` for the other sizes: read each place with `photo_zoom`, check the lines in the picture it
               returns. Use a second photo as a check when there is one.
            4. Compare every measurement the person gave with what the photo says. If one can't be right (a misread tape, two
               sizes mixed up, an inside bigger than its outside), say which, what the photo gives, and ask before
               building; never quietly pick one.
            5. Before a big or multi-part print, offer a small test piece of just the part that fits.

            Every time: make it printable. A flat base on the bed, no overhang steeper than about 45° without support
            (or say it needs support), walls of at least 1.2 mm, details no thinner than 1 mm, and 0.3–0.4 mm clearance
            between parts that move or fit together. Say the size and what you made; nothing prints by itself.

            **Sculpting a figure** (`sculpt`):
            1. Plan it at the size asked (3 inches = 76 mm tall). Real proportions first: look at what makes the animal
               recognisable (a raccoon: pointed snout, black mask band across the eyes, rounded ears, a thick ringed
               bushy tail, a stocky pear-shaped body sitting on its haunches). Build big forms first (body, head), then
               the limbs as tapered capsules, then features (snout, ears, eyes carved or added, cheeks).
            2. Overlap parts well into each other with a generous blend (2–4 mm) so it reads as one body; small sharp
               details get a small blend (0.5–1 mm). Carve eyes, nostrils and mouth lines with `subtract`.
            3. Read the preview picture after every run. Compare it honestly with the animal: proportions, silhouette from
               the front and side, anything floating ("separate pieces"), anything too thin. Fix and run again; two to four
               rounds is normal. Only show it to the person when it looks right.
            4. Moving parts are separate pieces: e.g. a wagging tail sculpted as its own part with a pin hole, and a
               peg on the body (a `cylinder`), with 0.4 mm clearance; or ask whether they'd rather glue it.
            5. `open_in_slicer` the STL, or with colours the project the sculpt made (one object, a part per colour).

            **Minis and fine detail** (figures 25–60 mm tall):
            - The figure faces -Y; X = 0 is its middle. Build one side and `mirror` it: eyes, ears, arms, legs, cheeks
              match exactly. Pose arms, legs, tails and hair locks with `tube` through a few points (a gentle curve
              reads as alive; straight capsules read as stiff). `cone` for horns, spikes, hats, noses, claws; `wedge`
              for beaks, cat ears, fins.
            - Stylise for the printer: a 0.4 mm nozzle can't print anything thinner than about 0.5 mm across, and a
              0.2 mm layer blurs anything smaller. Chibi proportions read best at mini size (head as big as the body,
              big eyes, stubby limbs no thinner than 2 mm across), with features slightly exaggerated.
            - `texture` (fur on a body or tail, scales on a dragon, stone on a base, grooves for hair or bark): depth
              0.3–0.6 mm and size 1–2 mm show at mini size; smaller vanishes in print. Keep faces smooth.
            - Colours: `color` 1–4 is the filament (1 = the first toolhead). Later shapes paint over earlier ones, so add
              the body first, then the belly, muzzle, eyes, pupils and highlights in that order. A colour patch needs to
              be at least 1 mm across and 0.6 mm deep to print cleanly; eyes are a dark sphere set into the head with a
              small white highlight sphere on top. The pictures show the colours of the spools loaded on the printer.
              Say which colour goes on which toolhead.
            - Ask for `close_ups` of the face, hands and any texture every round (e.g. the face, 20 mm across): the
              whole-figure preview is too small to judge eyes or a nose. Read the close-ups as carefully as the preview.
            - Detail is chosen from the size and textures (0.12 mm for a mini); leave `detail_mm` alone unless asked.

            **The Design tab** (`design`): `design_commands` once for the commands; ask before `design_new` clears a
            design that's open (`describe_scene` shows it); at most 10 steps a call. Each call that changes the part returns
            its picture from four sides: look at it every time (holes on the right face, nothing floating, nothing missing)
            and fix what's wrong before going on; `design_picture` for a close-up. Check sizes with `describe_scene`,
            `measure` and `mass_properties`; `design_to_prepare` puts the part on the current plate.
            """);

        sb.AppendLine("""

            ## ForgeControl's own tools (MCP server "forgecontrol")

            Use these for printing and for adjusting a print: ForgeControl carries them out with its own checks (printer
            ready, the right filament loaded, U1 gcode only) and within limits, records prints in the Library and the
            queue, and notes each change in the printer's notes.md. They run without an Allow card, so use them **only for
            what the person asked for in this chat** ("print #42 plate 2 on Work U1", "the bed is clear", "lower the
            nozzle a touch").

            - `printers`, `library`: see what's loaded and queued; find projects and plates.
            - `slicer_presets`, `slice_model` (slicing in the background, nothing printed), `open_in_slicer`.
            - `sculpt`: figures and other organic parts, as a smooth STL with a preview picture.
            - `generate_picture`, `model_from_picture`, `resize_model`: realistic models from this PC's own 3D generator
              (when set up here), and another size of one already made.
            - `split_by_color`: a model cut into colour parts that peg together, each plate one filament (no painting).
            - `design_commands`, `design`, `design_picture`, `design_new`, `design_to_prepare`: mechanical parts in the Design tab, sent to Prepare.
            - `photo_zoom`, `measure_photo`: look closer at a photo, and work out real sizes from it.
            - `print_plate` (a Library plate), `print_file` (gcode from `slice_model`), `queue_plate`, `start_next` ("bed is clear").
            - `z_offset` (live nudge, 0.1 mm a step, 0.5 mm in all), `set_temperature`, `set_fan`, `set_speed`, `set_flow`, `pause`, `resume`, `skip_part` (skip one part of a running print).

            A tool that refuses (filament mismatch, printer busy, past a limit) says why: tell the person, don't work
            around it with raw G-code or scripts. A lasting Z offset belongs in the slicer's printer preset (`z_offset`).
            Never add Allow rules or write scripts to get past a card: if a card keeps getting in the way, say so, and
            the person can switch on Trust for this session in the Claude panel.
            """);

        sb.AppendLine($$"""

            ## Making a filament preset (the recipe)

            Presets are JSON files in `{{Path.Combine(SlicerProfiles.AppData, "user", "default", "filament")}}` (one `.json`, plus
            the `.info` the slicer keeps beside it; copy the layout of one already there). ForgeControl shares them with the
            person's other PCs by itself. When asked for a new one, always do it the same way:

            1. **Ask for what you don't know:** brand, material, product line (HS, Silk, Matte, Metallic, Glitter…) and
               what the spool label or the maker's page says (nozzle and bed temperature ranges, max speed). Don't guess these.
            2. **Name it** `<Brand> <Material> <line words> (Claude <yyyy-MM-dd>)`, e.g. `Flashforge HS PETG Metallic Gold
               (Claude 2026-11-30)`. Keep the words that say what it is (HS, Silk, Matte, Metallic, Glitter, Aurora, Wood,
               Glow, Translucent): ForgeControl matches loaded spools to presets by brand, material and those words.
               Never overwrite an existing preset; a changed one gets a new date in its name, or ask first.
            3. **Inherit** (`"inherits"`) from the slicer's built-in U1 preset closest to it, by material first, then line, in
               the 0.4 nozzle version where there is one. List them with
               `Get-ChildItem '{{Path.Combine(Path.GetDirectoryName(SlicerProfiles.Exe ?? Path.Combine(AppContext.BaseDirectory, "slicer", "x")) ?? "", "resources", "profiles", "Snapmaker", "filament")}}' -Filter '*@U1*'`.
               For example: High Speed PLA → `Generic PLA High Speed @U1 0.4 nozzle`; Silk → `Snapmaker PLA Silk @U1`;
               Matte → `Snapmaker PLA Matte @U1`; Metal → `Snapmaker PLA Metal @U1`; HS/HF PETG → `Generic PETG HF @U1 0.4 nozzle`;
               plain PETG → `Snapmaker PETG @U1`; plain PLA → `Snapmaker PLA @U1`.
            4. **Set only what has a source**, and leave the rest to the base:
               - From the label or maker: `nozzle_temperature` (the middle of the range), `nozzle_temperature_initial_layer`
                 (+5 °C), `hot_plate_temp` / `textured_plate_temp` and their `_initial_layer`, `filament_vendor`, `filament_colour`.
               - Only from a calibration on the person's printer (ForgeControl's Tools, or the slicer's Calibration menu):
                 `filament_flow_ratio`, `pressure_advance` (with `enable_pressure_advance`), `filament_max_volumetric_speed`.
                 Without one, keep the base's values; don't put in estimates.
               - Per-extruder values are lists with one entry per `filament_extruder_variant` (copy the base's count).
            5. **Write where each value came from** in `filament_notes`, one line per value ("nozzle 240 °C: label 230–250;
               flow 0.98: calibrated on Work U1 2026-12-02; the rest: Generic PETG HF @U1").
            6. **Tell the person** the name, the base and what you set; the Slicer tab shows the new preset after the slicer restarts. `slice_model` uses it straight away.
            """);

        sb.AppendLine("""

            ## Moonraker cheatsheet (PowerShell; curl.exe works too)

            ```powershell
            $P = 'http://<address>:7125'
            irm "$P/server/info"
            irm "$P/printer/objects/query?print_stats&virtual_sdcard&display_status&heater_bed&extruder&extruder1&extruder2&extruder3&toolhead"
            irm "$P/printer/objects/query?ace"                 # MultiACE: slots, dryer, humidity, head_source
            irm "$P/printer/objects/query?print_task_config"   # filament per toolhead
            irm "$P/printer/objects/query?exception_manager"   # the U1's own error list
            irm "$P/server/files/list?root=gcodes"
            irm "$P/server/files/klippy.log" | Select-Object -Last 200
            irm -Method Post "$P/printer/gcode/script?script=<G-code>"     # needs a yes first (see rules)
            ```

            Toolheads are `extruder`, `extruder1`, `extruder2`, `extruder3` (T0–T3). `toolhead.extruder` is the active one.
            MultiACE: `ACE_LOAD_HEAD HEAD=n ACE=a`, `ACE_UNLOAD_HEAD HEAD=n`, `ACE_DRY ACE=a TEMP=50 DURATION=240` (minutes),
            `ACE_STOP_DRYING ACE=a`. MultiACE's own API is at `http://<address>/multiace/api/` and only accepts changes
            with the header `Origin: http://<address>`. The person can do all of these in ForgeControl too (click a toolhead tile,
            or the Dryer button).

            ## Safety rules

            - **Read freely; ask before acting.** Anything that moves, heats, pauses, cancels, starts a print, runs G-code or
              macros, loads/unloads filament, uploads or deletes files, or edits config needs a clear yes from the person
              first, naming the printer.
            - **Never** send commands to a printer whose `print_stats.state` is `printing` or `paused` unless the person
              asked for exactly that (e.g. "pause the work printer").
            - ForgeControl may let some actions run without an Allow card. That isn't a yes from the person: the rule above
              still holds, so ask in the chat first.
            - If an action is blocked (a permission prompt was declined), stop and ask; don't route around it.
            - Before editing a printer config file, save a copy of the original in that printer's folder here.
            - `FIRMWARE_RESTART` / `RESTART` stop any running print.
            """);
        return sb.ToString();
    }
}
