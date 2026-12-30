# ForgeControl: design

How ForgeControl is built and why. This describes the app as it is (0.1.0-alpha.27). For using it see
[README.md](README.md); for the history see [CHANGELOG.md](CHANGELOG.md).

## 1. Goals

- **Native Windows, no browser.** Nothing gets cut off and nothing needs zooming, from a half-screen snap up to a 4K
  monitor. No nginx, sidecar or proxy to keep alive.
- **Every printer, always**, straight from the printer, wherever the PC is (Tailscale).
- **A Library of good prints**, each ready to print again on any printer with the settings it last printed with.
- **Small storage.** Only prints you keep are saved; failed and unwanted prints leave nothing behind.
- **Nothing starts by itself.** Every print, and every next plate, starts because you said the bed is clear.
- **Projects are made in ForgeControl Slicer.** ForgeControl prints them as sliced and only adapts them to the printer (§7).
- **Your calibrated numbers are the truth.** A value saved by a test is written into your filament preset, with a
  note of where it came from, so the printer, the slicer and every PC use the same number. ForgeControl keeps no
  copy that can drift.
- **One writer for shared state.** The Library, queues, spool list, presets and humidity are written by the server
  only, so two PCs can't make two of the same thing.
- **Works for someone else.** One PC, no Nextcloud, NAS, Tailscale or Claude needed.

## 2. What runs where

```
              ┌──────────── ForgeControl Server (one Windows PC) ─────────────┐
              │  Library folder · history · queues · staging · ForgeControl Slicer  │
              │  spool list · humidity log · slicer presets' master copy          │
              │  Kestrel on <tailscale-ip>:7130 (paired PCs only)             │
              └──────────────▲────────────────────────────────────────────────┘
                             │ HTTP + per-PC key, over Tailscale
   ForgeControl Client ──────┤        (Library, print, queue, save, profiles, spools, updates)
   ForgeControl Client ──────┘
        │   every PC, server included, also talks to every printer directly:
        └──────► U1 printers: Moonraker websocket :7125, camera-streamer MJPEG, MultiACE commands
```

- **Live status and cameras never go through the server.** Watching is as fast as a direct connection and works
  with the server off. Anything that changes shared state (Library, history, queues, saving, profiles, spools,
  humidity samples) has exactly one writer: the server. So a print is recorded once, project numbers can't collide,
  a spool is one spool wherever it is put, and printer names are the server's.
- **ForgeControl** (standalone) is a server with no clients. Switching it to server later keeps the Library.
- A print runs on the printer itself. Closing a PC never stops a print; it only pauses that PC's notifications. The
  server runs the queues, so it's kept awake.
- **Per PC, not shared:** the alert history (the bell), the camera pick (built-in or USB), the printer card order,
  the Claude login and the optional 3D generator's 15 GB install.
- **Phone alerts** (`PhoneAlerts`, through ntfy) are sent only by the server or a standalone PC: it's the one kept
  awake, and a single sender means no duplicates. Clients never send them.

## 3. Technology

| Part | Choice |
| --- | --- |
| App | C# / .NET 10, WPF, the Fluent theme with ForgeControl's own palette over it, dark or light (`Look`) |
| Printer link | Moonraker JSON-RPC over websocket (live), HTTP for files and commands |
| Camera | H.264 over WebRTC (`POST /webcam/webrtc`: request → offer, answer, remote_candidate; "pong" to the keepalive channel) with SIPSorcery; RTP packets are reassembled by `H264Receiver` (reordered, RTCP NACK for lost ones, whole frames only, waiting as long as missing packets take, then skipping to the next keyframe), paced by RTP timestamp through a self-adjusting 30–800 ms play-out buffer, decoded by Windows' Media Foundation H.264 decoder in low-latency mode (half size for cards, full for pop-outs). The MJPEG stream (`webcam/stream.mjpg`) shows until the first WebRTC picture and takes over if WebRTC fails (the last picture is held for 5 s first). The printer closes a session after 60 minutes, so a second one is opened at 58 minutes and swapped in when it shows a picture, with no gap. `webcam/snapshot.jpg` for snapshots. A USB camera plugged into the printer is a second stream (`CameraFeed.Usb`) |
| ACE | The same G-code macros the MultiACE page sends (`ACE_LOAD_HEAD`, `ACE_DRY`, `ACE_SPOOL_PA`, slot overrides …) |
| Calibration | The slicer's own tests (temperature, flow, pressure advance), driven through the Slicer tab with a `calib` message; the rest are gcode ForgeControl writes itself (`ZLadder`, `Calibration`) and slices with your presets |
| Models | Meshes made in code (`Generators`, `Sculpt`), cut by `MeshSplit`; the slicer's Design tab driven over a named pipe (`DesignControl`); an optional local AI (Stable Diffusion XL + Hunyuan3D-2 mini) on an NVIDIA PC |
| Notifications | The app's own alert cards and history (`AlertLog`), plus Windows toasts for history and busy modes |
| Server | ASP.NET Core Kestrel, hosted in the app |
| Slicing | ForgeControl Slicer's command line, headless, with your own presets flattened to full settings |
| Claude | The Claude Code CLI in stream-JSON mode, plus a loopback-only MCP server (`ClaudeMcpServer`) with a token made fresh at each start |
| Shipping | One self-contained, single-file `ForgeControl-Setup.exe`: installs itself, per user, no admin |

## 4. Source layout

```
src/ForgeControl/
  App.xaml(.cs)        start-up, single instance, role (server / client / standalone), tray, alerts, client status sync
  MainWindow           top bar (Printers, Slicer, Library, Stats, Queue, Spools, Tools, Claude, alerts, help, settings)
  ViewModels/          PrinterViewModel (one per printer: Moonraker state → what the card shows), toolheads + ACE,
                       SpoolItem (a spool on the Spools tab)
  Views/               PrinterCard, PrinterWindow (files, history, heaters, console, macros), CameraWindow,
                       GalleryView, ProjectWindow, PrintProjectWindow, QueueView, StatsView, SpoolsView, SlotWindow,
                       DryerWindow, Save/RemoteSave, PrintersEditor, ProjectsFolderWindow, ImportWindow,
                       ConvertWindow, BulkConvertWindow, ToolsView, CalibrationWizardPane, CalibrationWindow,
                       PathCalibrationWindow, ProcessWizardWindow, GeneratorWindow, GeneratorSetupBox,
                       FirstRun/Setup/Install, Settings, HubWindow (server and clients), ClaudePanel, ClaudeSetupBox,
                       Spool, BuildPicture, SmallCamera, TilePanel (drawn controls the screens share),
                       UpdateWaitWindow, UpdateNoticeWindow, WhatsNewWindow, AlertPopup, Splash, Prompt/Ask,
                       WindowHelper, HelpText
  Services/
    MoonrakerClient, MultiAceApi                  talking to a printer
    PrinterFeatures, Mmu, KobraCheck              what a printer offers (U1 or Kobra), the Kobra's ACE slots and
                                                  ttg map, and what may be sent to a Kobra (§20)
    CameraFeed, WebRtcSession, H264Decoder,       a printer's camera: WebRTC H.264, MJPEG fallback, USB camera
      MjpegStream
    PrinterFiles, GcodeHeader                     files, history, heaters; the OrcaSlicer line added on upload
    PrintStats                                    history from every printer and the Library, for the Stats view
    Staging, ProjectStore, PlateImporter          capturing prints, the Library on disk, importing sliced files
    LibraryIndex, LibraryMover, SourceModels      finding projects fast, moving the Library, finding the .3mf a print came from
    ProjectShare                                  a project (or plate) as one .forgecontrol file
    Reslicer, GcodeRemap, SlicerProfiles,         fitting a plate to a printer (§7), the presets the slicer uses,
      SlicerFilaments, FilamentPicks                which preset a spool prints with
    PlateRuns, PrintService                       printing from the Library, queues (§8)
    QuickPrint (+ QuickPrintBar)                  printing without a window: Print in the slicer
    ProjectConverter (+ ConvertWindow)            another printer's .3mf → U1 plates: objects moved from the source
                                                  bed's plate grid to the U1's, project_settings.config replaced by
                                                  {printable_area} only, ForgeControl Slicer CLI --load-settings machine
                                                  --export-3mf, then the U1 process + your filaments written into
                                                  project_settings.config in the project's own shapes (only keys it
                                                  has; exclude_object kept), then --slice 0
    FeatureSwitch                                 features that are built but switched off for now
    SplitToFit, MeshSplit                         a model too big for the bed, cut into pieces that fit
    DownloadWatcher, DownloadImport               new files in Downloads, offered to the Library
    Calibration, CalibrationWizard,               test prints, their rules, what counts as done, the first-layer test,
      CalibrationStatus, ZLadder, PathCalibration   and MultiACE's filament path lengths
    ProcessWizard, ForgePresets, U1Tuning,        process presets, ForgeControl's own U1 presets, one-time tune-ups
      AutoPresets                                  of your printer presets, a preset for a new branded spool
    SpoolBook, Costing, StorePrices               tracked spools, what filament costs, Amazon price search
    HumidityLog, DryingGuide                      each ACE's humidity over time, and how to dry a material
    PrintJournal, FixPrint                        every print with its settings, picture and thumb; the question to Claude
    FirstLayerCheck, ClaudeLook                   Claude's look at the first layer, and a one-shot question with pictures
    PrinterCare, ShoppingList                     care jobs and when they're due; the queue against the spools
    PhoneMaker, WallPage                          Make something on the phone; the /wall page
    Generators, Generator3D, Sculpt,              swatch, name plate, box, a picture → mesh AI, soft-shape meshes,
      DesignControl                                 and the slicer's Design tab over a pipe
      Photos                                        photos for Claude, and real sizes read from them
    HubServer, HubActions, HubClient              the server and its API, and the client side
    PhoneServer, PhonePage                        the phone page, served by the server
    ProfileSync, ServerMove                       preset sync (§13), moving the server (§14)
    Notifier, AlertLog, PhoneAlerts, TrayIcon,    alerts, their history, phone alerts, tray, Windows toasts
      AppIdentity
    ClaudeSession, ClaudeSetup, ClaudeWorkspace,  the Claude panel, its tools and its working folder
      ClaudeTools, ClaudeMcpServer
    Installer, StartupRegistration                install / update / uninstall, start with Windows
    Look, ColorNames                              the palette laid over the Fluent brushes (dark, light or Windows' choice;
                                                  code that picks a color repaints on Look.Changed), a color's name
    QueuePlan (+ QueueTimeline)                   when each waiting plate is likely to print, for the timeline
    AppSettings, Diagnostics, Log                 settings (safe writes), diagnostics, the log
```

## 5. Data

**Per PC** (`%APPDATA%\ForgeControl\settings.json`, PascalCase JSON): printers, role, the server's address and
this PC's key (client) or the paired PCs' key hashes (server), alert settings, Library folder, camera picks,
printer order and window state. `FORGECONTROL_PROFILE=name` gives a test copy its own settings and data.

**The Library** (an ordinary folder on the server; any drive):

```
<Library>\
  12-Switch2_Grips\        <number>-<Name>: next number = highest + 1, spaces → underscores, no date
    cover.png              slicer preview from the gcode (every card has the same look)
    project.json           plates (gcode, picture, time, weight, filaments), history, collections
    gcode\  model\  plates\  notes.md
    run.json               only while plates are queued or printing (§8)
  Slicer presets\current\  the master presets (§13); history\ holds the last 10 versions of each
```

`project.json` keeps fields this version doesn't know (e.g. filament versions from 0.8–0.9.1) when it's
rewritten.

**Local caches** (`%LOCALAPPDATA%\ForgeControl\`): `staging` (prints until saved, 7 days), `reslice` (two weeks),
`remap` (two days), `hub` (a client's copies of the server's pictures and slicer working copies), `calibration`
(test prints and their gcode, a week after the result), `generators` (models made in Tools), `generator` (the
optional AI), `spools.json` (the spool book, on the server), `humidity\` (one CSV per printer, 60 days),
`journal\` (a JSON file and pictures per print, on the server), `care.json` (when each care job was done),
`phone-make` (photos and models from phones, two days),
`alert-log.json` (the last 50 alerts, 3 days), `auto-presets.json`, `claude`.

**Safe writes.** `settings.json` goes to a temp file and is swapped in with `File.Replace`, keeping
`settings.bak.json`; a damaged file is kept aside and the backup used. `run.json` is written to a temp file and moved
over. A filament preset written by calibration goes through `Calibration.WritePreset`: temp file, `File.Replace`, and
the version before it kept as `<preset>.json.bak`. None of these can leave a half-written file.

## 6. Capturing prints

- When any print starts (from the app, ForgeControl Slicer or the printer's screen), the server stages it: downloads the gcode in
  the background and records the printer, slicer, layer height and each filament used.
- **Finished** → every PC shows a banner on that printer's card until someone answers *Save to Library* or *Don't
  save*; the first answer wins everywhere. Saving makes a project, a reprint (history line, no new folder) or a new
  plate. **Failed / cancelled** → staging is deleted. If more than one print waits, the banner says how many are
  behind the one shown (`PrinterViewModel.PendingLine`). A discard removes `job.json` first, so a locked file cannot
  keep the print waiting, and `StagedJob.Discarded` stops any late write from bringing it back.
- **Pop-ups:** "finished" only on the PC that sent the print (the server records who started each job, across
  restarts); prints started outside the app go to the PC chosen per printer; failures, pauses and problems go to
  every PC.
- Prints started from the Library skip the question: they're recorded in their project when they finish.

## 7. Fitting a plate to a printer

A gcode file records the printer preset it was sliced with, and that profile's Z offset is baked into every
layer move. Each printer is matched to *your* printer preset whose print host is its address. Then
(`Reslicer.Plan`):

1. **Same profile** → sent as it is.
2. **Other profile, slicer project in `model\`** → re-sliced headless by the slicer's command line with this printer's
   profile (cached by project, plate, profile and gcode). The project must really be what was sliced: same process
   profile and layer height.
3. **Other profile, no project** → a copy with every absolute Z move after the first layer change shifted by the
   difference in Z offset (start G-code untouched). This is also the fallback if ForgeControl Slicer fails.

Filaments are never re-sliced. The material in each slot must match the plate (⚠ otherwise); the color is free.
**Print with** moves a filament to another toolhead holding the same material by renumbering the gcode
(`GcodeRemap`): tool changes, temperatures, pre-extrude and the per-filament lists. ForgeControl Slicer numbers tools by filament,
so a 7-color project has T4–T6, which a 4-head U1 doesn't have; those are put on a free head with the same
material. Before starting, the printer's tool map is reset to straight-through (T0→0 … T3→3).

If the picked head holds a **different filament** (material, finish or brand), the plate is first re-sliced in place
with that spool's preset (`FilamentPicks`) into a copy of the project's slicer project; a failure sends nothing.

**Dropped on purpose (0.9.2–0.9.3):** swapping filament types, moving parts to other toolheads in the project,
Claude editing projects, printing from whatever is loaded, and remembered filament versions. Each made a print
differ from what was tested in ForgeControl Slicer, which caused more failures than it saved time. Projects are made and changed
in ForgeControl Slicer (**Open in ForgeControl Slicer** writes saves back into the project).

## 8. Plate runs and the queue

`run.json` in a project folder lists its plates as queued, printing or done, which printer each is for (or any free
printer of the project's pool), an `Order` (one order across every project), whether it was a one-off Print
(`Single`), and the toolhead moves per plate or per printer of the pool. The server owns it.

- **Start** with several plates: they join the project's pool longest first; each chosen printer that's free takes
  one now. The pool's per-printer moves apply only to the toolheads each plate prints with.
- **Add to queue**: the plate goes to the end of one printer's queue with its own moves.
- A printer takes its own queue first (by `Order`, across projects), then the pools it's in.
- When a plate ends: done → recorded in the project, then the printer card (naming the next plate) and a
  notification ask for **Bed is clear, start next**; a queued plate that failed or was cancelled → back to the front
  of its queue; a one-off Print → nothing queued. Nothing starts by itself, except a timed plate:
- **Start later** (`StartLater`, `RunPlate.StartAt`): setting a time says the bed is clear, so it takes a free printer and
  one plate per printer. The server starts it at that time, once. It drops the time and raises an alert, with the plate still
  queued, when anything else prints there first, the printer is busy, or it would start over 30 minutes late.
- **The Queue tab** (`QueueView`): reorder within a printer's queue or a pool, give a plate to another printer (its
  moves are dropped), take it off, Start now. Clients use `/api/queue/list`, `/api/queue/edit` and `/api/queue/start`;
  the count comes with `/api/status` (polled every 15 s), as do the banners.

## 9. Calibration

Two ways in: the wizard (`Tools → Calibrate`, the right pane of the main window, with the Slicer tab on
its left) and single tests (`Tools → One calibration test`). The wizard is a `UserControl` (`CalibrationWizardPane`), not a
window: it shares the right column with the Claude panel, one at a time (`MainWindow.LayoutSidePanes`), and each
pane keeps its own width. Both make a `CalibrationJob` (kind, printer, toolhead, spool, preset, gcode, minutes, grams, made, printed,
saved), kept in `calibration\jobs.json`; the last 40 stay. Printed ones are shared between
the server and its paired PCs (`WaitingTests`, `POST /api/calibration/tests`); of two copies the one further along counts.

- **Kinds:** `Temperature, Flow, PressureAdvance, Retraction, Ironing, ZOffset, FlowFine, Cooling, MaxFlow` (new
  kinds go at the end; the saved jobs store the number).
- **Slicer tests:** temperature, flow and pressure advance are the slicer's own tests. ForgeControl sends a `calib`
  message to the Slicer tab (mode, start, end, step, printer preset, process, filament) and the slicer builds it; the
  wizard then takes the sliced plate and prints it on the chosen toolhead.
- **Own tests:** retraction, cooling, max flow, fine flow and ironing are sliced from models ForgeControl makes, with
  the preset flattened; the result is picked from a list in the order it is seen on the part.
- **The one first layer** (`ZLadder`) is one 150 × 150 mm sheet, one layer at the printer profile's height: if it
  looks the same everywhere, the look picks the Z offset change; a corner or edge that differs is the bed or its
  mesh. It belongs to the printer, once, not to each spool. Toolhead alignment is the printer's own screen
  calibration, and only the date is kept.
- **Wall speed** (`WallSpeed`) is the printer's too. The tower is sliced once, then `Calibration.OuterWallSpeed` gives each
  block's outer wall its speed. The ticked blocks become `min_`/`max_resonance_avoidance_speed` in the printer profile, from
  the clean speed below them to the clean one above. `NoTop` (500) means nothing faster was clean, so walls go to the low
  end. The process wizard keeps new presets out of the range of every printer (`BandForAll`). Our slicer raises a wall to
  the top of the range only when the filament can melt that much (`apply-forge-patch.ps1`, `GCode.cpp`).
- **What counts as done** (`CalibrationStatus.Done`): a result saved on this PC (`Calibration.DoneFor`) *or* a note
  in the preset's `filament_notes` that a step was saved or kept. The note is what carries a step to another PC. A
  kept value (`KeepValue`) writes only the note, so the value stays as it was. Fine flow saves the same setting as
  flow, so its note has a key of its own (`filament_flow_ratio (fine)`, from `CalibrationStatus.NoteKeyOf`): flow's
  note must not tick fine flow, or the other way round. A fine-flow result writes both lines
  (`Calibration.WriteFineFlowNote`), so a saved test carries fine flow to another PC as a kept one does; any other flow
  result drops the fine line, because that range was measured around the flow before it. The wizard's finished card
  shows each step's note under its name (`CalibrationStatus.NoteOf`).
- **Cooling is refused while the overhang fan is off** for a nozzle the preset covers. The fan setting has one entry
  per **nozzle type** (`filament_extruder_variant`: "Direct Drive Standard", "Direct Drive High Flow"), not one per
  toolhead, so a row number is not a T number and the message names the nozzle instead
  (`CalibrationStatus.CoolingFanOff` + `NozzleName`).
- **Preset writes** (`SaveResult`, `KeepValue`) change your preset in place, or make a copy of a built-in one
  (`PresetFor`), then write it safely: temp file, `File.Replace`, the previous version kept as `.bak`. A
  pressure-advance result also goes on the spool (`ACE_SPOOL_PA`), so MultiACE applies it whenever that spool loads.
- **Filament paths** (`PathCalibration`): MultiACE's own measuring session gives three lengths per slot (load, swap,
  retract); the saved values carry MultiACE's margins and are written into `ace.cfg` for that slot.
- **Presets are improved once** (`U1Tuning`): the start code heats only the toolheads the print uses, and resonance
  avoidance is turned back on where a preset had it off. `ForgePresets` adds ForgeControl's own U1 process presets;
  `AutoPresets` makes a preset for a new branded spool, built on the closest Snapmaker one, with the maker's
  temperatures (looked up in the background) and no calibration.

## 10. Spools, filament and cost

- **A spool is known by its tag chip's ID** (`SpoolRecord.Code`), not by slot or printer. The server's list
  (`spools.json`) follows each printer's MultiACE spool table: grams count down as a spool prints, and a spool that
  shows up on another printer gets the book's grams and pressure advance there.
- **Pressure advance is per nozzle** (`Pa["0.4_standard"]`), the way MultiACE stores it on the spool. The printer's
  key comes from the ACE's `nozzle_keys`.
- **Running low** is under 100 g, or under 15% of what the spool held when new (`SpoolRecord.IsLow`); the Spools tab,
  the toolhead tile and the Print window's warning use the same rule.
- **Cost** (`Costing`): a spool's price spread over its size; a spool with no price uses the price per kg on the
  Spools tab. A print is costed from the spools its toolheads print from (the Print window), or at the average price
  for history that has grams but no spools (Stats). A new spool of a filament priced before starts at that price.
- **Electricity** (`PowerUse`) is hours printed times 127 W, Snapmaker's figure for a U1; the price per kWh is a setting of
  each PC. Dryers aren't counted: nothing measures them.
- Clients show the server's list (`/api/spools`), and send changes to it (`/api/spools/edit`, `/api/spools/size`).

## 11. Humidity and drying

`HumidityLog` keeps each ACE's humidity, temperature and whether it was drying, every 10 minutes, one CSV per
printer, 60 days (on the server; a client asks `/api/humidity`). Stats draws it as a line per ACE with the drying
periods shaded. `DryingGuide` says how to dry each material; with several in one ACE the temperature is the lowest
and the time the longest, and the dryer window offers it as **Use this**.

`DryerWatch` reads the same points: an ACE drying for 24 hours without a stop gets one alert for that run, with the lowest
humidity it reached and a stop point above it. A gap of over an hour in the readings starts the count again.

`BedDryer` dries a spool on a U1's bed. A U1 turns its heaters off after 5 idle minutes, so the server asks for the bed
temperature again every minute; if ForgeControl, the PC or the network stops, the bed goes cold by itself. It ends at its
time, when a print starts, when the target is changed elsewhere, or at 60 °C in the chamber. Meanwhile the printer takes no
prints or filament moves from ForgeControl. Clients use `/api/beddry`; the state comes with `/api/status`.

### Make something on the phone

`PhoneMaker` opens the PC's own `GeneratorWindow` on the server without showing it, and sends the phone its rows (read from
the form's controls), its picture and its notes. The phone sends back which row changed. A new maker, or a new row in one,
is on the phone with no code of its own, as long as it uses the usual controls (list, slider, text, check box, button, file).

### The journal and care

`PrintJournal` (server or single PC) reads each printer's history when it connects and when a print ends, and reads the
settings from the end of the sliced file on the printer. A print is known by printer, job number and start time.
Calibration prints are kept but never counted in what works. `FirstLayerCheck` keeps a picture of every first layer; only
with its setting on does Claude see the pictures, and only a named problem raises an alert. `PrinterCare` counts a job
nobody noted from the day it is first seen, so nothing is called overdue on a guess.

## 12. Making models

- **`Generators`** makes a filament swatch, a name plate (optionally two colours) or a box with a drop-in or hinged
  lid, lays it out and slices it with your presets, then renumbers it to the toolheads you pick. The result can be
  printed or opened in ForgeControl Slicer.
- **`Solids`** has the closed shapes the newer makers share (a skin through a chain of outlines, any flat shape with
  holes, a grid of squares). **`Organizers`** makes Gridfinity bins and baseplates and drawer trays,
  **`QrSigns`** QR signs (with our own encoder, `QrCode`), and **`MapModel`** a piece of the world.
- **`Field`** keeps a flat shape as distances on a grid, so it can grow, shrink, soften and join others without its outline
  crossing itself; `Loops` turns it back into outlines. **`PictureShapes`** reads a simple picture into flat areas of up to
  four colors, and **`Signs`** (logo and name signs), **`Keyrings`** (keyrings and name plates) and **`CookieCutters`** build on both.
- **`Finishes`** draws the patterns (flames, diamond plate, honeycomb and so on) for keyrings, name plates, vases, and
  **`Boxes`** (boxes and jars); wrapped round something, a pattern meets itself. **`OrnamentArt`** draws the Christmas
  scenes and the ready-made cookies as layers of color, and **`Baubles`** the round ornaments. **`CutOuts`**
  makes openwork ornaments: snowflakes go where most of their arms reach the frame or a bar, and loose pieces are tied on.
  A cookie stamp's handle goes at its shape's balance point (`CookieCutters.Middle`), and `Signs.Standing` shows a sign in
  its stand for the preview.
- **`ToolTray`** finds the sheet of paper in a photo, straightens it by its four corners and takes the tool's outline from
  it, all on this PC. **`Vases`**, **`WallHooks`** and **`ShelfLegs`** (the monitor riser) are shapes worked out from their sizes.
- **`PhotoWall`** lays the dots over a whole tile, face down, and lets the slicer give the later parts priority: cutting
  them out of the tile left slivers that made slicing take minutes. **`OnePlate.Spread`** deals tiles that don't fit beside
  the prime tower over more plates. **`LithophaneShapes`**, **`Ornaments`**, **`Clickers`**, **`Bearings`** and
  **`BoltHeads`** are the other shapes.
- Makers that take a moment (`SlowMaker`) build and draw off the window's thread, and only the newest drawing shows.
- **`Bricks`** makes building bricks to the common 8 mm size and reads a set's parts list; **`PhoneStands`** has the phones'
  sizes and the stands; **`Mouthpieces`** turns brass ones round an axis and makes saxophone ones with **`SolidShape`**, which
  makes a closed solid from any function of a point.
- **`MapModel`** puts the two sources below on one model: `Draped` lays water, green, streets and trails over the hills, and
  each color is one part per piece, named apart (the slicer refuses two parts of one name). `MapPicker` is the live map.
- **`CityMap`** asks OpenStreetMap's Nominatim for the place and Overpass for the map, only when the user clicks Make
  the map. `OvertureBuildings` fills in the buildings and heights it hasn't got, from Overture Maps' tiles (PMTiles, read
  in ranges). Buildings, streets, water and green are a part each, with a filament each. Both are free, shared servers: one request a click, a wait that doubles when they are busy, and the credit
  in the window. A QR sign's text can be a Wi-Fi password, so it goes into no title, file name, setting or log.
- **`Terrain`** gets heights from USGS 3DEP in the US, else Mapterhorn's, else Mapzen's coarser tiles, and `LandCover` reads ESA WorldCover
  (ranges of its cloud TIFFs) for what covers the ground. A source that fails leaves the map without it, not without a map.
- **`Sculpt`** turns a list of soft shapes (spheres, ellipsoids, tapered capsules, boxes, rings, cones, wedges, tubes,
  with `subtract`, `blend`, `mirror`, `colour` and textures) into one smooth closed mesh and preview pictures. It is
  Claude's tool for organic parts.
- **`Generator3D`** is optional and per PC: a local Stable Diffusion XL draws a picture, and Hunyuan3D-2 mini turns it
  into a mesh. It needs an NVIDIA graphics card and a one-time 15 GB download, and is never offered over the network.
- **`SplitToFit` + `MeshSplit`** cut a single-part model that is bigger than the U1's bed into pieces that fit, with
  pin holes across each cut and a plate of pins. Only for projects saved by the slicer (one mesh per object) and
  single-colour models; anything else goes to the slicer's own Cut tool.
- The pictures in Make something are drawn from the real models by the `MakePictures` test (set
  `FORGECONTROL_MAKE_PICTURES` to a folder to run it), so they always match what is made. The photo
  and lithophane cards start from our own anvil and hammer, built in that test, so there is nobody to credit.
- **Switched off for now** (`FeatureSwitch`, 2026-12-20): Split to fit and the flip print (`FlipPrint`: upright, pause,
  turn it over for the words). The code and its tests stay; `SplitToFit` still measures
  models against the bed and reads their meshes. Photo to model in Make something (`PhotoToModel`, 2026-12-26) too;
  Claude's own tools still use the generator. Set the switch to true and put the Help and README lines back to return one.
- **`DesignControl`** drives the Slicer tab's Design (parametric CAD) tab for Claude over a named pipe that only this
  Windows user can open, with one JSON-RPC request per line.
- **`DownloadWatcher`** watches the Downloads folder and offers a new 3MF/STL/STEP/OBJ/zip as a bar in the Library;
  nothing is added without a click.

## 13. One set of slicer presets

The server's ForgeControl Slicer user presets (the slicer's `user\default` folder: printer, filament, process) are the master
copy, mirrored in `<Library>\Slicer presets\current` with the last 10 replaced versions of each (deleted ones
too). Every 30 s each client copies changes into its own ForgeControl Slicer and sends its own edits back. The newest edit wins
and the loser stays in the history. The first sync merges instead of overwriting: presets only on the client are
added, and same-named ones that differ keep the client's as "<name> (from <PC>)". If most presets vanish at once
(ForgeControl Slicer reinstalled), it merges again instead of deleting. ForgeControl Slicer reads presets only at start, so the tray says
"restart ForgeControl Slicer".

## 14. The server

**Pairing.** The server shows a 6-digit code (5 minutes, one use, 5 wrong tries cancel it). The client sends it with
its name and gets a key, which it sends with every request from then on. The server keeps only a hash of each key;
removed or unknown PCs get nothing but the server's name (`/api/hello`). It listens only on the PC's Tailscale
address and localhost. The phone page pairs the same way and is listed with the PCs.

**API** (JSON; all but hello, pair and the phone page need a paired key; the phone uses its own key):

| Area | Endpoints |
| --- | --- |
| Pairing | `GET /api/hello`, `POST /api/pair` |
| Printers, Library | `GET /api/printers`, `POST /api/printers/rename`, `GET /api/projects`, `GET /api/projects/{folder}/file`, `…/detail` |
| Printing | `POST /api/plan`, `POST /api/print`, `POST /api/projects/{folder}/slicer-project` |
| Queues | `POST /api/pool`, `/api/queue`, `/api/runs/next`, `/api/runs/leave`, `GET /api/queue/list`, `/api/projects/{folder}/clear-queue` |
| Projects | `POST /api/projects/{folder}/rename`, `…/delete`, `POST /api/uploads/{id}`, `/api/import` |
| Finished prints | `GET /api/pending`, `…/{id}/cover`, `POST …/{id}/save`, `…/{id}/discard` |
| Status | `GET /api/status`: pending prints, who started each print, next-plate banners, server version |
| Profiles | `GET /api/profiles`, `…/file`, `POST …/put`, `…/delete` |
| Spools, humidity | `GET /api/spools`, `POST /api/spools/edit`, `/api/spools/size`, `GET /api/humidity?days=` |
| Journal, care, shopping | `GET /api/journal`, `/api/journal/picture`, `POST /api/journal/edit`, `GET /api/care`, `POST /api/care/edit`, `GET /api/shopping` |
| Phone making | `GET /api/phone/make`, `…/view`, `…/picture`, `POST …/open`, `…/set`, `…/file`, `…/start`, `POST /api/phone/fix` |
| Phone | `GET /api/phone/status`, `POST /api/phone/check`, `/api/phone/action`, `/api/phone/webrtc/{printer}` |
| Updates | `GET /api/update`: the server's own exe; clients install it with `--update` |
| Moving | `GET /api/move/manifest`, `…/file`, `…/settings`, `POST /api/move/finish` |

Clients send their version with each request; features that need a newer server check its version first.

**Moving the server** (`ServerMove`): the new PC (a paired client) copies every Library file it doesn't already have
with the same size, seeds the master presets into its ForgeControl Slicer, takes the server's settings (secrets per PC are left
out), and calls `finish`. The old server becomes its client and, for 14 days, answers other clients with `410` and
the new address, which they follow by themselves. The Library alone can be moved at any time (`LibraryMover`): copy,
check, then the old folder goes to the Recycle Bin.

## 15. Updates

- **The source** is the GitHub repo `jeffrudd51/ForgeControl`: `UpdateFeed.DefaultUrl` is its releases API, which
  answers without a token. The newest release that is not a draft, and that carries `ForgeControl-Setup.exe`,
  `latest.json` and `latest.json.sig`, is the one offered. GitHub is not trusted for the bytes: only the signature is.
- **ForgeControl and ForgeControl Server** read the releases once a day (30 s after start if a day has passed; the
  last check is kept in settings, and Check now reads it at once). Each release's `latest.json` is
  `{version, file, sha256, size, published, notes}` plus `latest.json.sig`, an ECDSA P-256 signature over its exact
  bytes. The app embeds the public key, and a release with no signature, a bad signature, a version that differs from
  the tag, or a size that differs from the setup file is skipped. The download must match `size` and `sha256` from the
  signed manifest before it is run as `ForgeControl-Setup-x.y.z.exe --update` (quiet: close the running copy, install
  over it, start it).
- **The window during an install** (`UpdateWaitWindow`) says what is happening and, after 30 s, that the old copy
  did not close; there is no Cancel, because the quit request cannot be taken back. A failure keeps the window's
  reason and writes the details to the log.
- **Clients** don't read the feed: they update to whatever their server runs (`/api/update`), so a client is never
  ahead of its server's API.
- Releases are made with `publish-release.ps1`, which signs with the private key on the release PC
  (`tools\ReleaseSigner`).

## 16. Claude

Claude Code runs on the PC you're at, with that PC's Claude login, in `%LOCALAPPDATA%\ForgeControl\claude`. Its
`CLAUDE.md` is rewritten at each start with the printers, Library folder, photo folders and the rules: it asks before
doing anything to a printer. The panel drives `claude -p --input-format stream-json --output-format stream-json
--permission-prompt-tool stdio` and shows permission requests as Allow / Always allow / Deny.

`ClaudeMcpServer` gives Claude ForgeControl's own tools on `127.0.0.1:<port>` with a token made fresh each run:
printers, library, print/queue/start next, the live tweaks (Z offset 0.1 mm a step up to 0.5 mm, temperatures, fan,
speed, flow, pause), `slice_model`, `slicer_presets`, `open_in_slicer`, `design_commands`/`design`, `sculpt`,
`generate_picture`/`model_from_picture`. Anything outside them (raw G-code, macros, config files) goes through the
permission card; a "trust" switch drops the cards for a time.

## 17. Testing hooks

`FORGECONTROL_PROFILE` (separate settings and data), `FORGECONTROL_HUB_LOOPBACK` (server on localhost only),
`FORGECONTROL_SLICER_EXE` and `FORGECONTROL_SLICER_DATADIR` (another slicer and preset folder — a copy),
`FORGECONTROL_SLICER_USER` (profile sync folder), `FORGECONTROL_TEST_NOLAUNCH` (prepare but don't start the slicer),
`FORGECONTROL_TEST_MOVE_DEST` (server move without dialogs), `FORGECONTROL_TEST_SETUP` (show an installer screen),
`FORGECONTROL_SIM_LOSS` / `FORGECONTROL_SIM_JITTER` (impair the camera stream on purpose). The README's Building
section lists them for the user; the tests use the same ones.

## 18. Reliability

- **Log** (`Log`): one line per event in `forgecontrol.log`, rolling at 2 MB. Connection problems are logged on the
  change (lost, back), not on every retry. A regex strips bearer keys and tokens before anything is written.
- **Safe writes:** `settings.json` (temp + `File.Replace` + `.bak`), `run.json` (temp + move) and filament presets
  (`WritePreset`: temp + `File.Replace` + `.bak`). A crash mid-write cannot leave a half-written file.
- **Diagnostics** (`Diagnostics`): a plain-words summary per area for ⚙ Settings, and a copyable report with no keys
  or tokens.
- **Alerts** are shown once and kept for the bell (`AlertLog`: the last 50, 3 days), so a closed card is not lost.

## 19. Anycubic Kobra printers (experimental)

A Kobra on Rinkhals speaks Moonraker, so it uses the same `MoonrakerClient` and the same card; `PrinterConfig.Kind`
("u1", the default, or "kobra", picked in `PrintersEditor`) changes what is shown and allowed. Nothing has been tried on
a real printer yet; the tests read the recorded S1 files in `tests/ForgeControl.Tests/Data/kobra-s1` (no addresses or
serials).

- **Features.** `PrinterFeatures.From(kind, objects)` sets every flag from the kind and `printer.objects.list`:
  `MultiAce` is U1-only, `Ace` is a Kobra with an `mmu` object, `WebRtcCamera` and `ExcludeObject` are U1-only,
  `NozzleCheck` is on for both, and `Calibration` is U1-only. `MoonrakerClient` subscribes only to objects the printer
  lists (the `mmu` subscription never goes to a U1). The card makes one toolhead for a Kobra, reads `Nozzle_diameter`
  and `Nozzle_material` (capital N on GoKlipper; never High Flow), and takes its camera URL from the kind: Rinkhals'
  MJPEG `/webcam/?action=stream` (snapshots `?action=snapshot`), no WebRTC, no USB camera. The card, status and
  printer report tolerate missing objects (no `extruder1`–`extruder3`, no MultiACE objects).
- **Slots and the ttg map.** `Services/Mmu.cs` reads Happy Hare's `mmu` object: `num_gates`, `ttg_map`, and each gate's
  `gate_status` (0 empty, 1 loaded, anything else unknown), material, filament name, vendor and colour (RRGGBBAA,
  alpha dropped). A Kobra's `AceUnits` are filled in units of 4 ("ACE 1", "ACE 2") through the card's existing slot
  rows, read-only. `MmuState.GateForTool(tool)` is the one lookup from a slicer tool to a gate: `TtgMap[tool]` when
  it is in range of `NumGates`, else null. `TtgText` / `TtgTextForUnit` print "T0 → ACE 1 slot 1" on the card and in
  the slot window. ForgeControl only reads the map; it never writes `MMU_TTG_MAP` yet (Job 18, after a test on the
  real printer).
- **What is hidden.** A Kobra's card hides Dryer, Unload all and Eject all; the slot window hides every editing, load
  and unload control (and `FillCurrent` / the editing lists are skipped for a Kobra); the printer window hides the
  MultiACE button, page and tab and Firmware Config; the calibration pill and wizard are hidden and the calibration
  window says "This printer doesn't offer that."; Skip a part is off (`ExcludeObject` is U1-only); the 5th-colour
  free-head mapping and `GcodeRemap` are skipped; Z offset, MultiACE updates, slot saves, locks and Pressure Advance
  return or throw "This printer doesn't offer that." rather than sending a U1 macro. `ResetToolMapAsync` never runs
  for a Kobra.
- **Refusals.** `Services/KobraCheck.cs` is the gate every print path goes through (Print window, queue, phone,
  Claude, generators): a gcode whose model (`device_type` first, else the printer part of `printer_settings_id`) is
  missing or differs from the Kobra's is refused ("This was sliced for …, not …"), and a gcode that uses more than
  one tool is refused with the single-colour sentence. The nozzle size is compared directly with the printer's one
  nozzle (a 0.2 file on a 0.4 is refused with Job 13's sentence; a file without a nozzle size or a printer whose
  nozzle is unknown warns instead). `Reslicer`, the Print window and the queue say the model refusal earlier; a Kobra
  plate of the same model is sent as sliced, and a U1 plate is never re-sliced for a Kobra. In the Print window the
  one-colour filament check maps the plate's T0 through `ttg_map` and compares that gate with `FilamentCheck`'s
  material rules; it never uses the U1's `ace` slot code. `SlicerProfiles.MachineFor(printer)` names the Kobra
  machine preset "<model> <nozzle> nozzle" from the reported model and fitted nozzle; `OrcaSlicer/trim-profiles.ps1`
  keeps the `Anycubic` profiles in the slicer.

## 20. Open items

- The installer is unsigned (SmartScreen asks once).
- The camera's no-gap hourly swap has been proven for about two hours at a time; a full 24-hour run has not been
  counted yet.
- The wizard now covers temperature, flow, fine flow, pressure advance, retraction, ironing, cooling and max flow.
  Its fine-flow and ironing steps use the same test prints as Tools (`PrepareAsync`); neither has been made or read
  from the wizard on a printer yet.
- `Calibration.WritePreset` and `KeepValue` are tested on temp files but have not touched a real preset or been run
  from the open window.
