# ForgeControl

[![Latest release](https://img.shields.io/github/v/release/jeffrudd51/ForgeControl?include_prereleases&label=release)](https://github.com/jeffrudd51/ForgeControl/releases) [![Windows 11](https://img.shields.io/badge/Windows-11-0078D4)](https://www.microsoft.com/windows/windows-11)

**A native Windows 11 app for Snapmaker U1 printers, their Anycubic ACE 2 Pro units, and Anycubic Kobra printers on Rinkhals (experimental). Different nozzle sizes and High Flow nozzles, even mixed on one printer, work too (still being tested).**

ForgeControl shows every printer live on one screen: the camera, the toolheads, the ACE slots and the spools in them.
It keeps a Library of the prints worth keeping, queues multi-plate projects across printers, measures and saves each
filament's settings, and has integration with your own Claude Code account.

One PC can run it on its own. It can also keep the Library for a few PCs, with the others as clients.

![The printers, with their cameras and toolheads](docs/main-window.png)

## What it does

- **Every printer, live, on one screen.** Camera, job, progress, time left, bed and chamber, all four toolheads and
  each ACE slot, with the spool that feeds it. Pause, resume, cancel and the chamber light are one click away.
- **A Library of your best prints.** Every print worth keeping becomes a numbered project with its picture, its
  gcode and its slicer project, ready to print again on any printer.
- **Multi-plate projects, queued across printers.** Tick several plates, start them, and each free printer takes the
  next. Nothing starts by itself: the card asks you to clear the bed first.
- **Know what is left in every spool.** Each spool keeps its grams, its price and its measured pressure advance, in
  any slot and on any printer. What a print uses is counted as it prints, so a nearly empty spool warns you first.
- **Tune a filament with a guided wizard.** Temperature, flow, pressure advance, retraction, cooling and more, with a
  test print, a picture to read and the value saved straight into the slicer preset.
- **Mix your nozzles.** Give each toolhead its own nozzle: 0.2 for fine detail next to a 0.4, a bigger one, or a High
  Flow one. ForgeControl reads what is fitted and slices and checks for it. The option is there, but it hasn't been
  [fully tested](#other-nozzle-sizes-and-types-not-fully-tested) yet.
- **Print without leaving the app.** ForgeControl Slicer, built on the newest stable OrcaSlicer, runs in the Slicer tab next
  to the printers. A finished plate goes to the Library, to a printer, or to a queue.
- **Ask Claude while you work.** A side panel runs Claude Code on your own account, with your printers and presets at
  hand. It uses the same checks and limits as the buttons, and asks before anything unusual.
- **One PC for the whole room.** A server keeps the Library, history, queues and presets; the other PCs and phones
  connect to it. Live status and cameras come straight from the printers, so they work even with the server off.

Every tab, shown with example printer names:

| | |
|---|---|
| ![The Slicer tab](docs/tab-slicer.png) | ![The Library tab](docs/tab-library.png) |
| ![The Stats tab](docs/tab-stats.png) | ![The Queue tab](docs/tab-queue.png) |
| ![The Spools tab](docs/tab-spools.png) | ![The Tools tab](docs/tab-tools.png) |

---

## Install

**Download:** [github.com/jeffrudd51/ForgeControl/releases/latest](https://github.com/jeffrudd51/ForgeControl/releases/latest)
— the newest release, with `ForgeControl-Setup.exe` among its files.

**Install:** run `ForgeControl-Setup.exe` → **Install**. It installs for the current user without administrator
rights, to `%LOCALAPPDATA%\Programs\ForgeControl\`, with a Start menu entry and an entry in Windows Settings → Apps.
The installer isn't signed, so the first time Windows SmartScreen asks: **More info** → **Run anyway**.

**Uninstall** (Windows Settings → Apps) removes the program, its Start menu entry and start-with-Windows, and the
settings if you tick that. Your slicer presets, spools, filament calibrations and chats stay unless you tick deleting them
too. Library folders are never touched.

The same file renamed to anything without "setup" in its name (for example `ForgeControl.exe`) just runs the app
without installing it.

## Updates

When there's a newer version, an **Update to x.y.z** button appears at the top right. One click downloads it, closes
the app, installs it in place and starts it again. A small window says what is happening; if ForgeControl does not
close by itself, that window tells you to close it or choose Exit in its tray icon. Settings, pairing, the Library
and the spool list stay.

- ForgeControl and ForgeControl Server check the [releases](https://github.com/jeffrudd51/ForgeControl/releases) once
  a day. ⚙ Settings → **Startup & updates** shows the last check and has **Check now**, and can turn the daily check
  off.
- An update is installed only if it is signed with the ForgeControl release key and the download matches it.
- Client PCs take the version their server runs, so update the server first; its clients follow.
- By hand: run a newer `ForgeControl-Setup.exe`. It shows *installed → new version*, closes the running copy and
  updates in place.
- After an update, **What's new** lists the latest releases. ⚙ Settings → **Startup & updates** shows it again.

**Start fresh** (offered by the installer when settings exist) moves `%APPDATA%\ForgeControl` and
`%LOCALAPPDATA%\ForgeControl` aside to `….old-<date>` and runs the setup guide as on a new PC. Nothing is deleted.

## First run

The setup guide asks what this PC is:

| Choice | For | Then asks for |
| --- | --- | --- |
| **ForgeControl** | One PC on its own | Library folder, printers, ForgeControl Slicer, Claude, startup options |
| **ForgeControl Server** | The PC that keeps the Library for several PCs | The same, then opens **Pair Device** |
| **ForgeControl Client** | Any other PC | The server's address and a pairing code (it takes the server's printers), Claude, startup options |

- **Library folder:** any folder; the default is `Documents\ForgeControl\Projects`.
- **Printers:** a name and an address for each (local network address, or a Tailscale one), with **Test**.
- **ForgeControl Slicer:** comes with ForgeControl. Each printer is matched to your printer preset whose print host is its
  address, with that preset's Z offset. A Snapmaker U1 with no preset gets one made for it.
- **Claude** (optional): installs and signs in Claude Code if needed (see [Claude](#claude)).
- **Startup:** start with Windows (on by default for a server, which is also kept awake), close to tray, and optional
  phone-photo folders per printer.

You can change all of it later in ⚙ Settings. *Edit printers…* adds, renames, re-addresses or removes printers while
the app runs.

## The top bar

**Printers · Slicer · Library · Stats · Queue · Spools · Tools**, then Claude, the alerts bell, **?** Help and
⚙ Settings. The **Slicer** tab appears when ForgeControl Slicer is set up on this PC. **Queue** shows how many plates are
waiting. The bell turns red with a count for alerts you haven't looked at.

ForgeControl doesn't pop up notices to explain things; it only asks before something you'd regret (print, cancel,
delete) and says when something fails.

## The Printers tab

- **Live status for every printer:** job, slicer preview, progress, layer, time left and finish time, bed and
  chamber, ACE temperature and humidity, and all four toolheads (temperature, target, active head) with the ACE slot
  that feeds each.
- **Camera video** for each printer: smooth H.264 over WebRTC (up to 30 fps), with the older MJPEG stream showing
  while it connects or if it can't (⚙ Settings → Printers & Library → Cameras turns WebRTC off). A USB camera plugged
  into the printer gets a **Built-in / USB** switch, and **Picture in picture** shows the other camera in a corner: click it
  to swap the two, or drag it to another corner. Each PC and phone remembers its pick, and the built-in camera comes
  back by itself if the USB one is unplugged. Nothing is written over the picture: the buttons are above it. **Pop
  out** puts a camera in its own window (keep on top, F11 full screen); **Full screen** or a double-click fills the
  screen; Esc exits. **Light** turns the chamber light on or off; pressed
  while filament is moving, it says "On after the current unload" and switches when the printer is free.
- **Pause / Resume / Cancel** (Cancel asks first).
- **Screen** next to Details: opens the printer's live touch screen in your browser, ready to use.
- **Running low:** a toolhead tile whose tracked spool is under 100 g or 15% shows its grams in amber.
- **Finished prints:** the card shows **Save to Library** / **Don't save** (see [The Library](#the-library)). If more
  than one print is waiting, the banner says how many, and the next one shows after you answer.
- **Next plate:** after a queued plate the card names the next one and asks **Bed is clear, start next**. Nothing
  starts by itself.
- **Layout:** side by side when wide, stacked when narrow; scrolls instead of cutting anything off. Drag a card's
  right side or its bottom-right corner to make the cards narrower or wider: any number share a row, so three
  printers fit side by side when the cards are narrow enough. The width you pick is kept, and ⚙ Settings → Printers
  & Library → Printer cards has Auto / Small / Medium / Large (Auto is the way back from a drag). Drag a card by its
  camera onto another to change the order (each PC keeps its own order).
- **Dark or light:** ⚙ Settings → Look has Dark, Light and Same as Windows. The phone page and the wall display follow
  the device they are on.
- **Spools you can read at a glance:** each toolhead shows its spool in its own color, with less filament on it as it
  runs down. The one printing glows.
- **Printers without an ACE** work too: the filament each toolhead reports is used and the slot controls are hidden.

### The printer window

**Details** on a printer card opens that printer in its own window. It talks to the printer directly, so it works on
any PC.

- **Files:** every gcode on the printer with its picture, print time, filament, date and size. Search, or show only
  ForgeControl's uploads. **Print** asks you to confirm the bed is clear, sets the toolheads to print as sliced, and
  starts. **Delete** asks first; the file printing now can't be deleted. **Clean up uploads…** removes the copies
  ForgeControl sent (in the printer's `ForgeControl/` folder; the Library keeps the originals and sends them again).
  The printer's free space is shown at the top.
- **History:** every job the printer recorded (newest 200), with totals: prints, hours, % finished and filament. Each
  shows when, how long, how much and how it ended; **Print again** if the file is still there.
- **Temperatures:** bed and each toolhead, now and target. Pick or type a target and **Set**, **Off** per heater, or
  **Cool down** for all. Locked while printing or paused.
- **Console & macros:** the printer's recent console, then live replies. Type G-code or a macro and press Enter
  (↑ ↓ for earlier commands). While printing or paused, and for `RESTART` / `FIRMWARE_RESTART`, it asks before
  sending; `M112` (emergency stop) never waits. Next to it, the printer's macros with their descriptions and a search
  box: click one to run it (it asks first and shows what it does), or the pencil to put it in the console and add
  parameters.
- **MultiACE** and **Firmware Config** (top right): the printer's own MultiACE page and its extended firmware
  settings, in your browser.

### ACE slots, filament and the dryer

- **Click a slot** to set what's in it by hand (material, brand and type from MultiACE's filament database; color
  swatches, recent colors or any color), **Read RFID tag**, **Write to tag** (OpenSpool or Anycubic format, as set in
  MultiACE; not Bambu/Snapmaker tags), **Use tag instead**, and **Load into T#** / **Unload T#** / **Eject spool**.
  Loading and unloading are off while printing (fine while paused) and while MultiACE is already moving filament.
- **This spool is** (in a slot's window): pick the filament preset you slice that spool with, and its brand, material
  and type (and color, if the preset has one) fill in. Then the printer, ForgeControl and its slicer call it the
  same thing, and plates sliced with that preset match it on every printer.
- **Filament left:** a spool with an RFID tag is tracked by the tag chip's ID, in any slot and on any printer. For a
  spool that isn't tracked yet, pick its size and how full it is (Full, ¾, ½, ¼). The printer counts the grams down as
  it prints; the slot and toolhead tiles show what's left, and the Print window warns when a spool may run out. A
  spool without a chip needs a blank NFC tag (NTAG215) first. Fullness buttons on a tracked spool correct its estimate.
- **Dryer:** start or stop drying (temperature and hours; your last run is remembered), and auto-dry with its
  humidity thresholds. **Use this** fills in how to dry what's loaded: with several materials the temperature is the
  coolest of them and the time the longest.
- **Dry a spool on the bed:** a U1's heated bed dries a spool that isn't in an ACE (in the Dryer window, or **Dry a
  spool** on a printer with no ACE). Prints wait while it dries, and the printer turns its bed off by itself if
  ForgeControl or its PC stops.
- **Unload all** and **Eject all** (next to Dryer, not while printing) bring every filament back to the ACE, or also
  wind every spool out of it. The chamber light comes on before loads, unloads and ejects.
- **MultiACE updates:** when a newer MultiACE is out (checked about every 12 hours), the printer card shows
  "MultiACE x available". Click it to install, while the printer is idle.

## Other nozzle sizes and types (not fully tested)

Your printer doesn't have to have four 0.4 mm nozzles. ForgeControl can work with other sizes (0.2, 0.6, 0.8) and with
High Flow nozzles, and each toolhead can have a different one. **It hasn't been tested much on real prints yet**: most
of our printing is done with standard 0.4 mm nozzles. Start with a small print, and please
[tell us how it went](https://github.com/jeffrudd51/ForgeControl/issues).

- **It sees what is fitted.** Each toolhead on the printer card shows its nozzle as the printer reports it: 0.4, 0.8,
  HF for High Flow, HS for hardened steel.
- **It slices for it.** In the Slicer tab, set each toolhead's size and type. Projects that ForgeControl slices for you
  use the nozzles that are really on the printer.
- **It checks before printing.** A plate sliced for another nozzle size, or for High Flow when the toolhead has a
  standard nozzle, isn't sent, and you're told why. A plate for a standard nozzle may run on a High Flow one of the
  same size.
- **Fine detail on a smaller nozzle.** With a 0.2 next to a 0.4, the Print window can give the words or small details to
  the 0.2 and leave the rest to the 0.4. It shows what that costs in time.
- **Not yet:** the calibration tests are made for 0.4 mm nozzles, standard or High Flow. For another size, start from
  the slicer's own presets.

## Anycubic Kobra printers (experimental)

ForgeControl can also show and print to an Anycubic Kobra when the printer runs the
[Rinkhals](https://github.com/rinkhals-community/Rinkhals) custom firmware. **This is new**: in a first test on a
real Kobra S1 (December 2026) prints wouldn't start. That has been fixed since, but not tried again on the printer.

- **Printers:** the models Rinkhals supports: Kobra 2 Pro, Kobra 3, 3 Max, 3 V2, S1 and S1 Max, each on the stock
  Anycubic firmware that Rinkhals lists for it. The Kobra X can't run Rinkhals, so it doesn't work. Installing Rinkhals
  is the owner's choice and at their own risk; an Anycubic firmware update removes it, so turn automatic updates off.
- **Add it:** in ⚙ Settings → Printers & Library → Edit printers… pick **Anycubic Kobra (Rinkhals)** for the printer
  and give its address (`printer.local` or the printer's address); Moonraker port 7125 and web port 80 stay as they
  are. In the Slicer tab, pick the built-in preset for it ("Anycubic Kobra S1 0.4 nozzle") or a copy of yours; with two
  Kobras of one model, give each a copy with its address in, so Print knows which one you mean.
- **What works:** live status (job, progress, temperatures and the nozzle), the camera from Rinkhals' MJPEG stream,
  the ACE slots in units of 4 (ACE 1, ACE 2) with material, color and which tool points at each ("T0 → ACE 1 slot
  1"), the nozzle check (a file sliced for another nozzle is refused before upload), the filament check for the one
  color in the Print window (T0 against the gate its tool points at), and sending a single-color print uploaded to
  Moonraker; pause, resume and cancel use the same Moonraker calls. **Save a printer report** in the printer window
  works too.
- **What doesn't:** the ACE slots are read-only (no load, unload, eject, lock, dryer or slot editing: those say "This
  printer doesn't offer that"). Color changes aren't set up yet, so only single-color prints are sent, and a plate
  sliced for another printer model is refused (a Kobra takes only gcode sliced for its own model; a U1 plate is never
  re-sliced for it). The U1-only features are hidden: the calibration wizard and tests, Z offset, MultiACE updates and
  settings, Firmware Config, the WebRTC and USB camera pick, and Skip a part.

## The Slicer tab

ForgeControl Slicer runs inside the tab, next to your printers, so you can save and print without another window. It is
based on **OrcaSlicer 2.5.4**, the newest stable release of OrcaSlicer when this version was built, with
ForgeControl's own name, colors and U1 presets. It comes with ForgeControl and is already set up for your printers, and
its updates come with ForgeControl's.

- **Ready when you are:** it starts hidden with ForgeControl, and the tab opens on **Prepare**. A bar above the slicer
  says where each file went.
- **Add to Library** makes the plate a Library project. Later saves of it go there too.
- **Support fins** hold an overhang up with thin walls that snap off, instead of normal supports. Often quicker, with less
  filament. The switch is in the slicer under **Support**.
- **Print in the slicer** keeps the plate in your Library, then prints it straight away on the printer picked in the
  slicer. There is nothing to confirm, so clear the bed before you click. If the printer is busy, or a toolhead is empty
  or holds another material, the bar says so and gives you one button: **Add to queue** or **Print anyway**.
- **Bed type:** ForgeControl uses the one selected in the slicer for that printer, and Textured PEI when none is. A
  downloaded project's own bed type is never used.
- **Calibrating:** the wizard opens on the right, beside this tab, and prints a test as soon as its checks pass.

## The Library

Every print worth keeping becomes a numbered project folder (`12-Switch2_Grips`) with everything needed to print it
again:

```
12-Switch2_Grips\
  cover.png       the slicer preview, shown on the card
  project.json    plates, filaments, print history
  gcode\          the sliced file(s), one per plate
  model\          the slicer project (.3mf), so it can be re-sliced for another printer
  plates\         each plate's picture (multi-plate projects)
  notes.md        your notes and the print history
```

### Saving a finished print

- Every print is **staged** when it starts (the gcode, preview and details), including prints started from ForgeControl
  Slicer or the printer's screen.
- When it **finishes**, the printer card shows a banner: **Save to Library** / **Don't save**. Saving makes a new
  project, a **reprint** of an existing one (a history line and your notes, no new folder), or a **new plate** in a
  project.
- **Failed or cancelled** prints leave nothing behind. Unsaved ones are cleared after 7 days.
- **Phone photos** in a printer's photo folder are for troubleshooting. They go to the Recycle Bin after that
  printer's next successful print (a setting).

### Cards

Each card shows the preview, how often it was printed, its filament colors and, for a multi-plate project,
"10 plates · 3 printed". Projects are always in number order. The search box says how many saved prints there are; it
also finds collection names.

**Click a card** and it opens in ForgeControl Slicer, so you can get its settings right. Print it from there. When a Library
print finishes well, its printer's card asks **Keep** or **Don't keep** for the settings it printed with (a failed or
cancelled print never asks). Keep them, and from then on a click on the card (or **Print again**) opens the print window
with those settings, and you pick the printer. Right-click → **Open in ForgeControl Slicer** to change them. If the filaments loaded there don't match, pick which toolhead
to print from. If the project was changed since, **print the changed version** is a link in that window. A project with
several plates has **Print again** on each plate whose settings you kept.

**Collections:** right-click a card → **Collections** to tick the ones it's in, or **New collection…** (a project can
be in several; kept in its `project.json`). The Library shows each collection first, A–Z, as a folder with its
projects' pictures, then the projects that aren't in one. Click a folder to open it; **All projects** goes back.
**Select** (or Ctrl+click) marks several cards, then **Add to collection** / **Take out of collection**.

**Right-click a card:**

- **Open in ForgeControl Slicer:** opens a working copy of the project's newest `.3mf`. While ForgeControl runs, **Save** in
  ForgeControl Slicer puts it back into the project (the previous one goes to `model\backup`, last 5) and **Save As** with a
  new name offers a new Library project. The next time a plate is printed, it's made again from the saved project, so
  what you changed is what prints.
- **Print options…** opens the Print window (or the project's plates), to pick another printer, toolhead or print
  profile.
- **Move to #…** gives a project another number; the ones between shift by one (moving #10 to #12 makes #11 → #10 and
  #12 → #11), folders renamed to match. Not while a project in that range has a queue or a print in progress.
- **Export…** saves the project as one `.forgecontrol` file (a zip: `project.json`, the plates' gcode and pictures,
  the cover and the slicer project from `model\`, not `model\backup` or sliced exports). The print history,
  collections, queue and notes stay behind. A plate's Print window has **Export plate…** for that plate alone (its
  picture becomes the cover). **New project** accepts `.forgecontrol` files and makes each a new numbered project.
- **Rename…**, **Open folder** (not on a client), **Delete…** (to the Recycle Bin on the PC that keeps the Library;
  refused while plates of it are printing or waiting).

### Adding projects

**Library → New project:** pick sliced files (ForgeControl Slicer's *Export plate sliced file* / *Export all sliced file*
`.gcode.3mf`, or `.gcode`). Each plate's picture, name, time, weight and filaments are read from the file. Plates
sliced for another printer model are flagged.

**Projects made for other printers** (a MakerWorld / Bambu Studio download, Printables, OrcaSlicer…): pick the
project's `.3mf` in **New project** (or a project's **Add plates…**) and **Convert for the U1** opens first, with
your own presets:

- **Printer:** your U1 (its Z offset and start G-code). **Print settings:** a U1 process, the one nearest to the
  project's layer height to start with. Speeds, line widths and layer height come from it; the designer's changes
  that suit any printer come along (supports, infill, walls, brim…).
- **A filament per color:** one of yours of the same material and finish (PLA Matte → your PLA Matte), changeable.
- **Convert and slice:** ForgeControl moves the objects from the designer's bed onto the U1's plates (same plate,
  same spot, centred; plates whose parts run into each other are arranged for the U1's bed when they don't slice),
  then ForgeControl Slicer slices every plate with your presets, with each plate's picture put in its file. ForgeControl Slicer
  never sees another printer's settings. Projects already made for a U1 keep theirs. The plate type is the
  designer's when all your chosen filaments have a temperature for it, else your printer's (Textured PEI Plate). The
  usual import window follows: name it, look the plates over, **Create project**. The converted U1 project is kept in
  the project's `model` folder, so **Open in ForgeControl Slicer** works for tweaks.
- **Painted models:** **Split by color** in the Convert window cuts a painted model into parts of one color, each on
  a plate of its own color. Pegs join the parts where there is room, and the rest are glued.
- **Too big, or off the plate:** it doesn't stop the conversion, one at a time or in bulk. The project goes into the
  Library with every plate that slices, and its card says **Fix in the slicer** (hold the mouse on it to see what).
  Click the card when you want to print it, and cut, shrink or move the model there.
- A plate that needs more than 4 colors at once is marked: a U1 can't print it in one go. A plate whose color is
  the project's 5th or later (T4 and up) prints from a free toolhead with the same material, as with any Library
  plate.
- Converted plates label their parts, so a part that fails can be skipped while the rest of the plate prints (see
  **Skip a part…** on the printer card). Plates converted by an older version have no labels.
- Projects saved by other OrcaSlicer-family programs (Snapmaker Orca, Meshory's output, Anycubic Slicer Next…) are
  tidied first, the way opening and saving them in ForgeControl Slicer would.

**Library → Import** takes files or a folder. **Files…** picks one or several, like **New project**. **A folder…** brings in a whole folder and its subfolders. It lists every project it finds (`.3mf`
projects to convert for the U1, and sliced `.gcode.3mf` files, added as they are) with its picture, subfolder,
source printer, plates and colors. Nothing is ticked to start with: tick what you want, or **All new** for
everything not in the Library yet; the search box narrows the list; **Change folder…** lists another folder instead.
Files **already in the Library** are hidden (**Show ones already in the Library** lists them, saying which project,
and they can be ticked to import again): recognised by their contents even when renamed or moved. One printer and
print settings for all (or the nearest to each project's layer height), each color matched to one of your filaments.
**Import** makes one Library project each, one after another; one that fails is marked with why and the rest carry
on.

**New downloads:** a 3MF, STL, STEP or OBJ (or a zip with them in it) that lands in your Downloads folder shows a bar
at the top of the Library: **Add to Library** converts it for the U1 and opens the usual import; **Not this one**
sets it aside. ⚙ Settings → Printers & Library → Library can turn this off. A 3MF project inside a zip is used first
(it keeps the designer's plates and colors); with only STL/STEP/OBJ files, ForgeControl Slicer lays them out on as many U1
plates as needed. Bare models print in one filament with the process you choose.

### Printing from the Library

Click **Print again** (or a card or plate that has printed) for the settings it last printed with, or right-click a
card → **Print options…** for the project as it is now:

1. **Printer:** a busy one can still be picked, for **Add to queue**.
2. **Filament:** per toolhead, what the plate needs against what's loaded. The **material** must match (⚠
   otherwise); the color is up to you. Each row shows what's left on a tracked spool, warns when the plate may not
   fit or the margin is too close to trust, and says what takes over if that spool runs out (another toolhead with
   the same filament and color, a backup ACE slot, or the print pauses). **Print with** lists the other toolheads
   holding the same material: the gcode is renumbered for them (`…_T2toT3.gcode`). When the picked head's spool is a
   **different filament** (material, finish and brand per MultiACE: PLA Silk instead of PLA Basic), the plate is
   first re-sliced with your preset for that spool, written into a copy of the plate's slicer project; the list marks
   such heads "its own settings". If that re-slice fails, nothing is sent. Plates on T4–T6
   (5+ color projects) are put on a free head with the same material automatically.
3. **For this printer** says what will happen:
   - the project's slicer project file was saved **after** the plate was sliced → the Library plate is **made again**
     from it first (new gcode under the same name, the old one in `gcode\previous`), then it goes on as below;
   - sliced with this printer's printer preset → sent as it is;
   - sliced for another printer, with its slicer project saved → **re-sliced by the slicer's command line** in the
     background (a few seconds; the Slicer tab isn't touched);
   - no slicer project → only the **Z offset** is moved to this printer's profile.

   The slicer project must be what was really sliced (same process profile and layer height). **Add ForgeControl Slicer
   project…** adds one by hand and checks it first. **Total for this print** shows the filament's cost from the spools
   it prints from.
4. Tick **The bed is clear** → **Print**: the file is uploaded to the printer's `ForgeControl/` folder, the tool map
   is reset to straight-through, and the print starts. Or **Add to queue** (below).

### Multi-plate projects and the queue

- Click a multi-plate card that has printed (or right-click → **Print options…**) for the project window: every plate with its status (not printed, printed when and where,
  printing, waiting), and what its filament cost (and what that project has cost so far).
- **Tick several plates → Start** to run them across printers: they wait in the project's pool for "any free
  printer", longest first, and each free printer takes the next. **Print with** is chosen per printer here, and only
  applies to the plates that print with those toolheads.
- **Add to queue** in a plate's window puts that plate at the end of one printer's queue with its toolheads; the
  window closes so you can add the next.
- After each plate, the printer card names the next one ("Next: Plate 6 · Nutcracker (3h 33m) · 2 more waiting") and
  asks you to clear the bed: **Bed is clear, start next**. **Nothing starts by itself.** A printer takes its own
  queue first, then the pools it's in.
- A queued plate that fails or is cancelled goes back to the **front** of its queue. A plate printed straight from
  its window (Print) isn't queued if it fails or is cancelled.
- Prints started from the Library are recorded in the project automatically.

### The Queue tab

**Queue** in the top bar (with the number waiting, and **Queue** on a printer card's banner) shows every printer's
queue in the order they'll print, what each printer is doing now, and each project's "any free printer" pool. Per
plate: **▲ ▼** to reorder (a printer's queue can mix projects), **⇄** to give it to another printer or back to the
pool (its toolhead picks are cleared, they were for the old printer's spools), **✕** to take it off, and **Start
now** on a ready printer's next plate (after a bed-clear check). The **clock** starts a plate by itself at a time you pick:
clear the bed first and keep it clear. If anything else prints there before then, the plate stays in the queue. On a client it shows and changes the server's queue. With nothing waiting, the page is clear.

## Stats

**Stats** in the top bar shows print history across every printer, for the last 30 days, 90 days, 12 months or all
time.

![The Stats view](docs/tab-stats.png)

- **Headline numbers:** prints (finished, cancelled, failed), hours printing, filament used (with its cost), and the
  percentage of prints that finished.
- **Hours printing** per week (per month for 12 months and all time), stacked by printer. Hover a column for its
  exact numbers; **Show numbers** lists them as a table.
- **ACE humidity:** each ACE's humidity over the last day, week or month, with the times it was drying shaded.
  ForgeControl notes it every 10 minutes and keeps 60 days.
- **By printer:** prints, hours, filament, cost, % finished, cancelled, failed, the longest print and the last print.
- **Electricity:** fill in your price per kWh to see about what the printing cost, for each printer and, in the
  Journal, for each print. It counts Snapmaker's figure for a U1 while it prints (127 W), without the ACEs' dryers.
- **Most printed Library projects** in the range, with their cost.

The numbers come from each printer's own job history, so they include prints started anywhere (ForgeControl, its
slicer or the printer's screen). For a cancelled print, only the filament actually used is counted. A printer that's
offline is left out and named at the top, and counted in as soon as it's back. Costs come from the spools' prices, or
from the default price per kg on the Spools tab.

### Journal

**Stats → Journal** keeps every print with the camera's picture of it, the filament, and the settings it really printed
with. Give prints a thumb up or down and a note. Pick a filament, and once three of its prints have a thumb up you see
the settings they share, and where the bad ones differed.

**Fix my print**, on any print in the journal, sends Claude a photo of it with those settings and what's calibrated.
Claude says what it sees and suggests one change. Nothing changes until you say yes.

### Printer care

**Stats → Printer care** lists what to clean, grease or check on each printer, with how long it has been. The jobs and
their times come from Snapmaker's and Anycubic's own care guides; the nozzle check every 500 hours is ForgeControl's
suggestion. Press **Done** when you've done one, and use **How often** to change an interval or turn a reminder off.
Jobs that are due are counted beside **Alerts**, with the other warnings (a low spool, an offline printer, an old
backup). ⚙ Settings → Notifications picks which ones you get, or turns them all off.

## Spools

**Spools** in the top bar lists every tracked spool: its color and filament, which printer and slot it's in (green
dot) or **On the shelf**, about how much is left of its size, and its pressure advance once calibrated.

- **Tracking starts in a slot:** click an ACE slot and, under **Filament left**, pick the spool's size and how full
  it is. The spool is remembered by its tag chip's ID, so it stays the same spool in any slot and on any printer.
  Spools without a chip need a blank NFC sticker (NTAG215).
- **Move a spool** to the other printer and it carries its grams and pressure advance with it.
- **Measure PA** (on a spool that's in a printer): the printer measures that spool's pressure advance itself, with its
  own flow calibration on the toolhead it's loaded in (a few minutes, no test print), and stores it on the spool.
  **Measure pressure advance for loaded spools** does every spool in the printers that has none yet, one at a time per
  printer.
- **How full is it?** corrects the estimate (Full, ¾, ½, ¼, nearly empty) or the size it had when new. **Delete**
  takes it off the list and off the printers' spool lists (after asking).
- **Prices:** **Set price** on a spool card (what the spool cost). Spools without one count at the price per kg at the
  top of the tab. A new spool of a filament you've priced before starts with the same price per kg. **Find price**
  searches Amazon for that filament, so you can see today's price and type it in.
- **Filters:** All, In a printer, On the shelf, Running low (under 100 g or 15%).
- **To buy:** the shopping list. It adds up what the queue will use, takes it from what's left on your spools, and says
  what will run short, by brand, material and color.
- A spool that runs out mid-print leaves the list by itself, once its ACE slot is empty too. If the filament broke and
  the slot still holds some, the spool stays.

The list is kept on the server; paired PCs show the same.

## Tools

**Tools** in the top bar is a set of tiles: the tools across the top, and the things you
can make below them. Click one to open it.

- **Calibrate**: the wizard, every filament test in order, for one spool. See
  [Calibrating a filament](#calibrating-a-filament).
- **One calibration test**: pick the printer, the toolhead with the spool, its filament preset and a test. Do the tests in the
  order they're numbered (first layer, temperature, cooling, flow, fine flow, pressure advance, retraction, max flow,
  ironing): each builds on the ones before. Tests already saved into the chosen preset are ticked (the first-layer
  test once per printer), and the next one is picked for you. ForgeControl makes a small test print with that preset;
  nothing prints until you press Print. Each result step says what to look for, then **Enter what you see** saves the
  value into the preset with a note of where it came from (a built-in preset gets a copy of yours instead). **Ask
  Claude** looks at the print through the camera (and your phone photos) and says what to pick.
- **Process settings wizard**: pick a layer height, what matters most (best looking, balanced, fastest), the
  filament, how strong, and supports, ironing and brim. The speeds are worked out from how fast that filament melts, and
  the surface settings for clean walls and seams come with it. It shows what it changes, built on Snapmaker's own U1 preset for that height, and
  saves a named process preset (synced to your other PCs).
- **Filament path calibration**: measures how far each ACE slot feeds to its toolhead and back, so loads and swaps
  stop short or overshoot less. A toolhead with filament in it is unloaded first. Save for this slot, then restart
  Klipper when all are done. Needs the newer MultiACE firmware.
- **Filament swatch**: an 80 × 40 mm card for a spool, with its name and calibrated settings raised on top, the top
  ironed at its own ironing flow, and steps from 0.4 to 2 mm to show how see-through it is.
- **Make something**: a tile for each thing it can make. Each opens its own window with the sizes and a preview.
  - **Logo sign**: a logo, drawing or clip art as clean raised shapes in up to four colors, for a sign, a coaster or a
    fridge magnet. It traces the picture's own edges and picks the spools nearest its colors.
  - **Name sign**: a name in thick letters with colored outlines behind it, for a wall, a door or a desk.
  - **Keyring**: nine shapes with the ring on the left, right or top, words on both sides, and flames, diamond plate,
    honeycomb, stripes, carbon weave or contour lines behind them.
  - **Name plate**: beveled, framed and bolted, with the same finishes. It stands on a desk in its own
    stand, or goes on a door or a wall.
  - **QR code sign**: a framed card with a headline that guests scan to join your Wi-Fi or open a link.
  - **Cookie cutter**: eleven drawn shapes, from a Christmas tree to an old truck and a football, or the outline of any
    drawing, each with a stamp that presses its details into the cookie. Or a plain heart, star or circle.
  - **Words on a model** of your own, from a 3MF, STL or OBJ.
  - **Box with lid**: framed panels in the finish you pick, your label, compartments, and a lid that drops in, slides, or
    swings on a hinge and snaps shut.
  - **Screw-top jar**: a finish all the way round, a label, and a lid that screws on.
  - **Vase or planter**: twelve looks, such as knitted, woven, studded, leaves and flames, none of which needs supports.
  - **Tool holder**: take a photo of a tool on a sheet of paper and get a Gridfinity bin with a pocket in its shape. The
    paper gives the size.
  - **Lithophane**: your photo, landscape or portrait, to hold up to a light. Its holder leans it back a little, with room
    for a tea light behind it. It can also be a curved panel, a lamp shade, a ball, a column or a box with up to four photos (for an LED), or a heart or a circle to hang.
  - **Photo wall**: a photo as dots in one to three colors, on tiles that lock together, as big as you like.
  - **Ornament**: a name cut out of an open frame in ten designs, a family tree with everyone's name on it, ten Christmas scenes in color, and round baubles in four shapes and six patterns, with a name on them.
  - **Clicker**: a pocket case with your letters on its buttons, around real keyboard switches (you buy those).
  - **Roller bearing**: prints in one piece, ready to turn, in the usual sizes or your own.
  - **Color calibration**: print a small card, take a photo of it, and ForgeControl learns how your white, cyan, magenta
    and yellow really look together, so color photos, puzzles and lithophanes come out truer. A USB camera above the plate
    can read the card right where it printed. A second card does the same for mixed colors in the slicer.
  - **Color photo and color lithophane**: full color from white, cyan, magenta and yellow, each with a stand if you want
    one.
  - **Light frame**: for either lithophane, with room for a USB LED board.
  - **Gridfinity**: bins and baseplates on the open Gridfinity grid, with compartments, a label shelf, a curved front and
    magnet holes. They fit other people's Gridfinity prints.
  - **Drawer tray**: type the drawer's size; a big drawer is filled with equal trays, and it says how many to print. Compartments can all
    be one size, or a long slot beside small ones.
  - **Vase or planter**: ribs, facets or waves, or a seamless vase in one thin wall. Planters drain into a tray of their own.
  - **Hook or bracket**: wall hooks, and shelf brackets in wrought iron scrolls or honeycomb, with countersunk screw holes, printed on their side to be strong.
  - **QR code sign**: for your Wi-Fi or a link, in two colors. Try the picture with your phone before you print it.
  - **Jigsaw puzzle**: your photo cut into pieces, in full color or in black and white (a lithophane to hold up to a
    light), landscape or portrait, printed put together with a tray. Or a plain one with words on top.
  - **Gears**: straight, helical or herringbone, with a second gear that meshes.
  - **Screw-top jar**: a round jar with a lid that screws on.
  - **Bolts, nuts and washers**: metric, M3 to M20, with five bolt heads, five kinds of nut, and play so printed parts turn.
  - **Spool helps**: a clip for the filament's end, and an adapter for a spool's hole (rod or 608 bearing).
  - **Drawer handle**: 28 pulls and knobs with rounded edges, for M3 or M4 screws, none needing supports. Pulls are made
    to your drawer's hole spacing: staple, arched, tapered, ribbed, a cup pull, one that holds a label, and more. Most
    print on their side, so they're strong where you pull.
  - **Map**: drag a frame over a live map, or type a place, and print that piece of the world with its hills, buildings (stadiums with their stands, domes too) at
    their real heights, streets, water, woods and snow, each in its own color. Add a trail from a GPX file, a name, a plate
    behind it and magnet holes. Square, rectangle, round, hexagon or octagon. The map comes from OpenStreetMap
    (© OpenStreetMap contributors), with more buildings from Overture Maps; heights from the US Geological Survey in the US
    and Mapterhorn or Mapzen Terrain Tiles elsewhere; what covers the ground from ESA WorldCover. The place you look at is sent to them.
  - **Building bricks**: plain bricks, plates, tiles, slopes and round ones that click onto LEGO bricks. Or bring in a set's
    parts list (Rebrickable's CSV) and print the plain parts in it by color; it says how many have special shapes and don't
    print. Not made or approved by the LEGO Group.
  - **Phone stand**: pick your phone and case, a style (smooth fold, ribbed, honeycomb, gears or The Forge) and how
    far it leans back, with a gap for the cable and room for a pop socket.
  - **Monitor riser**: two legs that any board slides through, in four styles, for boards from the store or your own
    size. Or print the board too, in pieces that lock together, with wood grain on top.
  - **Mouthpieces**: for four saxophones and six kinds of brass, to try shapes and to practice on. Measure your own, print the
    three test pieces, then the mouthpiece in the size that fits.
  - **Filament painting**: a photo printed flat in thin layers of 2 to 4 filaments. Dark parts stay low in the darkest
    filament and light parts rise to the lightest; each filament prints from its own toolhead, so there are no color
    changes. Set each filament's see-through (1 mm for a dark color, 3 mm for white) to preview how the layers blend.
- **Make it** lays out a swatch or a make and slices it with your presets; then Print, or Open in ForgeControl Slicer to change
  anything first. Once Print has sent it, the make windows close and the Printers tab shows it printing.

Under the tiles, **Waiting for your result** lists a test that has printed but has no result yet: **Enter result…** or
**Remove**. A test that printed while ForgeControl was closed shows up here too, and so does one started on another of
your paired PCs. **Calibrate** opens right on it.

## Calibrating a filament

**Tools → Calibrate** opens the wizard in the right pane, beside the
Slicer tab, and takes a spool from new to tuned, step by step: temperature, flow, fine flow, pressure advance,
retraction, ironing, cooling, and (optional) max speed and fit and bridges. Pick the printer and toolhead; the spool's preset is picked for
you. **The printer** instead does the first layer (Z offset) and toolhead alignment, which the U1 runs on its own
screen; the wizard opens that screen and keeps the date for each printer. **Wall speed** (optional) finds the speeds that
leave fine upright lines on your printer's walls: tick the blocks of a small tower that show them, and every print on
that printer skips those speeds, whatever the filament.

The U1's own toolhead alignment needs the plate taken off. To leave it on, choose **Print the test** there instead: a
small print of lines from every toolhead. Pick the number where each toolhead's line runs straight into T0's, and
everything you send to that printer is lined up from then on, whichever PC or phone it comes from. **Remove** puts it
back, and running the printer's own alignment later replaces it by itself.

- Each step goes **Set up › Print › Read › Save**. Temperature, flow and pressure advance are the slicer's own tests,
  set up and sliced in the Slicer tab: check the preview, then click **Use this test and print** in the wizard (or
  Print in the slicer). The others are made in the wizard itself, with **Make and print**.
- When you pick the best block, the wizard shows what the preset holds now and what it becomes, for example
  **Preset now 230 °C → 235 °C (first layer 240 °C → 245 °C)**, and the choice the preset already has is marked
  **now in the preset**. So you see the change before you save it.
- Before printing it checks the printer is free and the right filament is on that toolhead. Clear the bed when the
  step says so, before you click: the print starts by itself as soon as the checks pass, so those buttons are one
  click. If a check fails, it says which one and keeps the **Print** button.
- When the test starts printing, the Printers tab opens so you can watch it, and the wizard stays beside it. It shows
  the progress. When it's done it shows a picture taken just before the bed lowered,
  the guide to reading it, and the choices in the order you see them. **Ask Claude** goes through the part against the
  guide and says which to pick.
- **Fit and bridges** makes parts fit and undersides clean. It prints a small block to measure with calipers and nine
  numbered bridges. Type in five sizes, pick the cleanest bridge and tick the print profiles to correct: ForgeControl
  works out the rest. Once for each kind of plastic is enough. On models with painted colors the slicer can't correct
  hole and outside sizes; the first layer and bridges still are.
- **Mark done** keeps the value the preset has now and counts that test as done, so a setting that is already good
  needs no print. **Skip** leaves the step for later. Cooling is the exception: if the overhang fan is switched off in
  the preset, the note names the nozzle it is off for (Standard or High Flow), because a fan speed that never runs
  does nothing. Print the test or switch the fan on first.
- **Pressure advance, the quick way:** **Measure on the printer** lets MultiACE measure it in the nozzle (a few
  minutes, nothing printed). The value goes on the spool and into the preset. The printed pattern is still the one to
  trust for the sharpest corners.
- Silk and metal-silk filaments are tuned for the brightest, most even shine; matte ones for an even matte face.
- The bar at the top shows how far along it is, and done steps show the value now in the preset. When every step is
  done, a summary shows all the values saved in the preset. **Calibrate another spool** moves on to the next toolhead.
- A preset that isn't calibrated yet is noted in the Print window, with a Calibrate it link. The print still goes
  ahead.

A kept value leaves a note in the preset's `filament_notes`, so a step done on this PC counts on your other PCs too.
The wizard writes the preset safely: the new file goes in whole, and the one before it stays beside it as `.bak`.

## Claude

The **Claude** button opens a side panel (drag to resize). Claude Code runs locally, with your own Claude account, in
`%LOCALAPPDATA%\ForgeControl\claude`, whose `CLAUDE.md` is rewritten at each start with your printers, Library folder,
photo folders and the safety rules (it asks before doing anything to a printer).

- Replies stream in. Each command Claude runs is one line you can expand.
- **Photos**: add them with the camera button, paste them (Ctrl+V) or drop them on the panel. With one real length in the
  picture (or a store card lying flat: they are all the size of a bank card), Claude works out the other sizes of a part, whatever the angle, and checks the
  measurements you give against the photo.
- When Claude designs a part in the Design tab, it gets a picture from four sides after every change, shown in the chat.
- When Claude needs permission, a card shows the exact command: **Allow**, **Always allow** (saves Claude Code's
  suggested rule) or **Deny**. **Stop** interrupts; **New chat** starts fresh; otherwise the conversation continues
  after a restart.
- **Trust** (top of the panel) turns the cards off for 3 hours or until you turn it off. **Raw** G-code always asks,
  unless trust is on.
- No card for ForgeControl's own actions, which run with the same checks and limits as its buttons: print a Library
  plate or a file it sliced, queue a plate, start the next one ("the bed is clear"), nudge the Z offset (0.1 mm a
  step, 0.5 mm in all), set temperatures, the fan, speed and flow, and pause or resume. It also slices models with
  ForgeControl Slicer, reads your presets, and models parts in the Slicer tab's **Design** tab.
- **Make things:** Claude can sculpt an organic part (a figure, an animal, a handle) as one smooth mesh, or, on a PC
  with an NVIDIA graphics card, draw a picture with its own image AI and turn that into a detailed model (a one-time
  15 GB setup in ⚙ Settings → Claude, on that PC only).
- **Setup:** if Claude Code isn't installed, **Install Claude Code** runs Anthropic's official installer in a visible
  window, then **Sign in** opens the browser. The panel shows this until Claude is ready.
- **Settings → Claude:** model and thinking (Opus with Thorough thinking by default), and whether it asks before
  every command.

## Server and clients

| | ForgeControl Server | ForgeControl Client |
| --- | --- | --- |
| Library, history, queues | Keeps them | Shows the server's |
| Spool list, humidity and preset history | Keeps them | Shows the server's |
| Printing from the Library, re-slicing | Does it | Asks the server |
| Saving finished prints | Saves them | Asks the server |
| Live status and cameras | From the printers | From the printers (works with the server off) |
| Slicer presets | Master copy | Kept in step |

**Setting up:** ⚙ Settings → **Server & clients → Set up…**.

1. On the server: **ForgeControl Server**. It listens on this PC's Tailscale address, port 7130. Allow ForgeControl
   through the firewall when Windows asks.
2. On the server: **Pair Device** shows a 6-digit code (5 minutes, one use; 5 wrong tries cancel it).
3. On the client: **ForgeControl Client**, type the server's address (shown in its window) and the code →
   **Connect**. It offers to use the server's printers.

Switching a single PC to **ForgeControl Server** keeps its Library. Paired PCs are listed with *last seen* and
**Remove**. Only a hash of each PC's key is kept, and unpaired devices get nothing but the server's name.

**Who gets the pop-ups:**

- "Finished" pops up only on the PC that sent the print; every PC shows the printer card's banner and can save.
- Prints started in ForgeControl Slicer or on the printer's screen pop up on the PC chosen per printer in the server's
  Server and clients window.
- Failures, pauses and problems pop up everywhere.

**One set of slicer presets:** the server's presets (printer, filament, process) are the master copy, backed up in
`<Library>\Slicer presets\current`, with the last 10 replaced versions of each in `…\history`. Every 30 s a client
brings its ForgeControl Slicer in step and sends its own edits back; the newest edit wins and the other stays in the
history. The first sync merges: presets only on the client are added, and same-named ones that differ keep the
client's as "<name> (from <PC>)". ForgeControl Slicer reads presets only when it starts, so the tray says **restart
ForgeControl Slicer** when they change while it's open.

### The phone page

A phone with Tailscale opens `http://<server's Tailscale address>:7130/phone` (shown in the server's Server and
clients window) and pairs with a code from **Pair Device**, like a PC; it's then in the paired list (**Remove** locks
it out). Its main parts:

- **Printers:** each printer live with its camera (a snapshot every few seconds; tap for live H.264 video over
  WebRTC, set up through the server and then straight from the printer, MJPEG if that can't connect), **Pause** /
  **Resume** / **Cancel** (tap twice), the light, the built-in/USB camera pick and **Bed is clear, start next**.
- **Library:** search or pick a collection, open a project, pick a plate and a printer: the same check as the Print
  window (sent as is / re-sliced / Z moved, each filament against what's loaded, grams left, 5th+ colors on a free
  head), then **The bed is clear** → **Print**, or **Add to queue**.
- **Queue:** the plates waiting and printing.
- **Make something:** everything **Tools → Make something** has on the PC, with the same choices and a picture of it as you
  change it. Take the photo for a tool holder or a photo panel right there, then slice it and save it to the Library.
- **Print journal, To buy, Printer care:** the same lists as on the PC, at the bottom of the Printers tab. **Fix my print**
  takes a photo of a bad print and opens the answer in the Claude tab.

The page holds no data itself; everything it shows needs the phone's key. Add it to the home screen to use it like an
app.

### The wall display

`http://<server's Tailscale address>:7130/wall` is a full-screen page for a spare tablet or TV: every camera live, the
progress and time left, and what's next in the queue. Pair the device once on the phone page, tap **Full screen**, and set
the device to keep its screen on.

### Moving the server to another PC

1. On the new PC: install Tailscale and ForgeControl, and pair it as a **client** of the current server.
2. On the new PC: ⚙ Settings → **Server & clients → Set up…** → **Make this PC the server…**, and pick an empty folder
   for the Library. It copies the Library, Slicer presets and queues over Tailscale with progress; if it's
   interrupted, run it again and it carries on.
3. It then moves the server's settings (printers, paired PCs, pop-up choices, alerts), turns the old server into a
   client, and becomes the server.
4. The other PCs need nothing: for two weeks the old server tells them where it moved and they follow. The old Library
   folder stays where it was, as a backup.

Not moved: the Claude sign-in and the 3D generator's setup (they are per PC). Move the Library at any time with
⚙ Settings → Printers & Library → **Library → Change…** (it copies, checks, then sends the old folder to the Recycle
Bin).

## Notifications and the tray

- **Alerts:** print finished, failed, cancelled elsewhere, paused on its own (runout or jam, not when you pressed
  Pause), printer or ACE problems, printer offline 90 s mid-print and back online, and first layer done (off by
  default). A print that finished while the PC slept is reported when it reconnects.
- **Alert cards** appear bottom-right without stealing focus, with a camera snapshot, the slicer preview and *Watch
  camera* / *Open*. Failures, pauses and problems stay until dismissed. A quiet copy goes to Windows' notification
  center. When Windows says you're busy (presenting, full screen, focus time), Windows' own notification is used
  instead.
- **The bell** at the top right lists the alerts from the last 3 days, newest first, and turns red with a count for
  the ones you haven't looked at. Click an alert to go to its printer; **Clear all** empties the list.
- **⚙ Settings:** turn each alert on or off, snapshots, quiet hours (silent, straight to the notification center), and
  **Send a test notification**.
- **Tray icon:** every printer's status in the tooltip and menu; click to open. Closing the window keeps it running in
  the tray (a setting). Exit from the tray menu. Only one copy runs; starting it again brings the window back.

**First layer check** (⚙ Settings → Notifications, off by default): when a first layer is done, Claude looks at the
camera's pictures, and you get an alert if it plainly sees loose plastic, a lifted corner or a gap. It never stops a
print, and it stays quiet when the camera can't show the layer. It needs Claude Code on the server, and the pictures go to
Claude.

**Phone alerts** (⚙ Settings → Notifications → Phone alerts, off by default): the same alerts, pushed to phones
through the free **ntfy** app. Only the server (or a single PC) sends them, through ntfy.sh unless you enter your own
ntfy server. ForgeControl makes a long random topic; anyone who knows it can read the alerts, so it never goes into
the log or the diagnostics. Failures, pauses, problems and going offline arrive as high priority; during quiet hours
everything is low priority (no sound). Camera snapshots are off by default, since they're uploaded to the ntfy server
(ntfy.sh keeps attachments for a few hours). On a phone, the phone page's Printers tab shows **Get alerts in ntfy**
(Android, a ntfy:// link) or **Copy topic** with two steps (iPhone, which has no such link).

## Files

| Where | What |
| --- | --- |
| `%APPDATA%\ForgeControl\settings.json` | Settings (per PC); `settings.bak.json` is the previous copy |
| `%APPDATA%\ForgeControl\forgecontrol.log` | The log: connections, prints, sync, updates, problems (`forgecontrol.1.log` is the older part) |
| `%APPDATA%\ForgeControl\slicer` | ForgeControl Slicer's settings and your presets (a changed preset is written safely, with the one before it as `.bak`) |
| `%LOCALAPPDATA%\ForgeControl\staging` | Prints waiting for Save to Library |
| `%LOCALAPPDATA%\ForgeControl\reslice` | Re-sliced and Z-shifted copies (two weeks) |
| `%LOCALAPPDATA%\ForgeControl\remap` | Copies with toolheads renumbered (two days) |
| `%LOCALAPPDATA%\ForgeControl\hub` | A client's cache of the server's pictures and slicer working copies |
| `%LOCALAPPDATA%\ForgeControl\claude` | Claude's working folder |
| `%LOCALAPPDATA%\ForgeControl\spools.json` | The spool list (server or single PC) |
| `%LOCALAPPDATA%\ForgeControl\humidity` | Each ACE's humidity, one CSV per printer (60 days) |
| `%LOCALAPPDATA%\ForgeControl\calibration` | Test prints waiting for a result, and their gcode |
| `%LOCALAPPDATA%\ForgeControl\generators` | Models made in Tools, before they are saved |
| `%LOCALAPPDATA%\ForgeControl\alert-log.json` | The alerts the bell lists |
| Your Library folder | The projects, `Slicer presets\` (server), `run.json` per project with a queue |

## Troubleshooting

| Problem | Try |
| --- | --- |
| SmartScreen blocks the installer | **More info** → **Run anyway** (it isn't signed). |
| A client says it can't reach the server | Check Tailscale on both PCs and that the server is running. Allow ForgeControl through the server's firewall. |
| A client gets "not paired" | On the server: **Pair Device**. On the client: **Disconnect**, then connect again with the new code. |
| "No printer preset has … as its print host" | In the Slicer tab, set that printer preset's print host to the printer's address, then **Check again**. |
| ForgeControl Slicer doesn't show synced profiles | Restart ForgeControl Slicer (it reads presets only when it starts). |
| An update looks stuck | It says when ForgeControl did not close. Close its window, or choose Exit in its tray icon. |
| A calibration test made no file | The test needs the printer's printer preset and a 0.4 mm nozzle. The log and the test's folder say why. |
| A preset's fan is off, so Cooling is refused | Switch the overhang fan on in ForgeControl Slicer for that preset (the note names the nozzle), or print the test. |
| Something isn't working | ⚙ Settings → **Diagnostics** says what's down and why. **Copy diagnostics** gives a report to paste into a message (no keys or tokens); **Open log** shows the details. |
| The settings were damaged | ForgeControl uses `settings.bak.json` by itself and keeps the damaged file as `settings.damaged-<time>.json`; the log says so. |

## Build from source

Needs the .NET 10 SDK.

```powershell
cd src\ForgeControl
dotnet build
dotnet publish -c Release -o ..\..\dist        # dist\ForgeControl-Setup.exe (one self-contained file)
```

The tests are in `tests\ForgeControl.Tests`: `dotnet test` there.

## License

ForgeControl is free software under the [GNU Affero General Public License, version 3](LICENSE), with one
[additional permission](LICENSE-EXCEPTION.txt) for the camera library it uses. You may use, share and change it; if you
share a changed version, or let others use one over a network, share its source code too. There is no warranty.

ForgeControl Slicer is a changed version of [OrcaSlicer](https://github.com/OrcaSlicer/OrcaSlicer) 2.5.4, also under the
AGPL, version 3. Its complete source code is `ForgeControl-Slicer-source.zip` on each
[release](https://github.com/jeffrudd51/ForgeControl/releases), from 0.1.0-alpha.80 on.

The other software inside is listed, with its licenses, in [THIRD-PARTY-NOTICES.txt](THIRD-PARTY-NOTICES.txt) and in
⚙ Settings → **Licenses**. ForgeControl is not made or endorsed by Snapmaker, Anycubic or the OrcaSlicer project; their
names belong to their owners.

## Learn more

- [DESIGN.md](DESIGN.md): how ForgeControl is built.
- [CHANGELOG.md](CHANGELOG.md): what changed in each version.
- [Releases](https://github.com/jeffrudd51/ForgeControl/releases): every version, with its notes and setup file.
- **?** in the app's top bar: what everything does, for the version you have.
