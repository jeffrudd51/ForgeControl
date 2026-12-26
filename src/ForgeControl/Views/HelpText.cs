namespace ForgeControl.Views;

/// <summary>
/// What every part of ForgeControl does, for ⚙ Settings → Help. Explanations live here instead of in pop-ups: the app
/// just does things, and this is where to look up how. "Name: text" items show the name in bold.
/// </summary>
public static class HelpText
{
    public sealed record Section(string Title, string[] Items);

    public static readonly Section[] Sections =
    {
        new("Printers tab", new[]
        {
            "Live status: job, preview, progress, layer, time left and finish time, bed and chamber, the ACE's temperature and humidity, and all four toolheads with the slot feeding each.",
            "Camera: smooth live video at up to 30 frames a second. A simpler, slower picture shows while it connects or if it can't. Hover the picture to see its frame rate and connection.",
            "A USB camera plugged into the printer: a Built-in / USB button appears on the camera (and on the phone page) to switch between them. Each PC and phone remembers its pick, and the printer's own camera comes back by itself if the USB one is unplugged.",
            "⧉: pops the camera into its own window (pin on top, F11 full screen). ⤢ or a double-click goes full screen; Esc exits.",
            "💡: turns the chamber light on or off. It comes on by itself before a filament load or unload. Pressed while one is running, it says \"On after the current unload\" and switches when the printer is free. With a smart plug set (printer window → Smart plug), the plug switches on and off with the chamber light, and hovering over 💡 shows the plug's real state.",
            "Screen (next to Details): opens the printer's touch screen, live, in your browser, where you can use it as if you were standing at the printer.",
            "Pause / Resume / Cancel: Cancel asks first, since a cancelled print can't be resumed.",
            "Skip a part… (beside Pause, while printing or paused): the plate from above and the parts as a list. Pick the failed part and click Skip this part: it is left out and the rest of the plate carries on. A skipped part can't be brought back; the last part left can't be skipped, so cancel the print instead. The button needs a file with object labels (from the slicer with Exclude object on): files without them don't show it. The same map is on the phone page (tap a part, then tap twice to skip).",
            "Cameras pause while the window is minimised and while the Library is open, to save the printers' Wi-Fi.",
            "Rearranging: drag a printer's card (by its camera or any spot that isn't a button) onto another card, and it takes that place. Each PC keeps its own order.",
        }),
        new("Printer window (Details on a card)", new[]
        {
            "Files: every gcode on the printer with picture, time, filament and size. Print (asks that the bed is clear), Delete (asks first), and Clean up uploads… removes the copies ForgeControl sent (the Library keeps the originals).",
            "History: the printer's last 200 jobs with totals, and Print again when the file is still there.",
            "Temperatures: set or turn off each heater, or Cool down. Locked while printing.",
            "Print preferences (U1): the printer's own settings for every print: light off when done, and tangle detection. Without MultiACE also use another spool when one runs out and whether another color is OK. They show the printer's value and change only when you click one. With MultiACE, Quad Replenish and stock replenish (MultiACE tab) handle changing to another spool itself, so those two aren't shown here.",
            "Smart plug: a Shelly smart plug with LED lights that follows the chamber light. Put the plug's IP address here and click Save. The tab shows the plug's real state, read from the plug; Check now asks it again. See the Smart plug section below for the setup steps.",
            "Console & macros: send G-code or run a macro (it asks first while printing, and for restarts). M112 never waits.",
            "MultiACE and Firmware Config (top right): open the printer's own MultiACE page (printers with an ACE) and the extended firmware's settings page in your browser.",
        }),
        new("Smart plug (LED lights that follow the chamber light)", new[]
        {
            "What it does: plug a set of LED lights into a Shelly smart plug, and the lights follow the printer's chamber light exactly: the 💡 button on the card and the phone page, the automatic light before a filament load, unload or eject, and light off when done (the printer's own setting, or MultiACE's). The printer's own chamber light is not changed.",
            "Which plug: a Shelly plug, Gen2 or newer (Shelly Plus Plug, Shelly Plug S Gen3, Shelly Plug M Gen3, Shelly Plug US Gen4 and others). Older Gen1 Shelly plugs use other commands and don't work. The plug must use 2.4 GHz Wi-Fi and be on the same home network as this PC.",
            "Set it up: 1. Plug the LED lights into the Shelly plug. 2. Set the plug up in the Shelly app (or the web page it shows on its own setup Wi-Fi) and join your 2.4 GHz Wi-Fi. The plug needs no Shelly account or internet for ForgeControl to switch it. 3. Give it a fixed IP address in your router, so the address never changes (find it in the Shelly app or your router). 4. In ForgeControl, open the printer (Details on its card) → Smart plug, type the plug's IP address (for example 10.0.0.150) and click Save. The line under it shows the plug's real state, read from the plug. 5. Optional: click Check now to test it.",
            "HTTP and HTTPS: ForgeControl uses plain HTTP on your home network, and uses HTTPS by itself when the plug redirects to it or refuses plain HTTP (the plug's own certificate is accepted, since it is a local device). Put http:// or https:// in front of the address to force one (for example https://10.0.0.150 if you switched on the plug's enhanced security).",
            "Following the light: every few seconds ForgeControl reads the plug's real state. If it differs from the chamber light while the printer is online, ForgeControl switches the plug to match, so switching the plug with the Shelly app or its button is undone. The plug is left alone while the printer is offline, because its light is unknown then.",
            "If the plug doesn't answer: the Smart plug tab shows the reason and the 💡 button still switches the chamber light. Check the address, that the plug is on the same Wi-Fi, and that the plug's own button switches it. If it is on another network or behind a router that blocks local connections, ForgeControl can't reach it.",
            "Remove a plug: Smart plug → Clear. The printer's chamber light works by itself again.",
        }),
        new("Anycubic Kobra printers (experimental)", new[]
        {
            "Supported: Anycubic Kobra printers running the Rinkhals custom firmware (github.com/rinkhals-community/Rinkhals): Kobra 2 Pro, Kobra 3, 3 Max, 3 V2, S1 and S1 Max, each on the stock Anycubic firmware Rinkhals lists for it. The Kobra X can't run Rinkhals, so it doesn't work. Installing Rinkhals is the owner's choice and at their own risk; an Anycubic firmware update removes it, so turn automatic updates off.",
            "Add one: ⚙ Settings → Printers & Library → Edit printers…, pick Anycubic Kobra (Rinkhals), and give the printer's address (printer.local or its address). Moonraker port 7125 and web port 80 stay as they are. In the Slicer tab, pick the built-in preset for it (\"Anycubic Kobra S1 0.4 nozzle\") or a copy of yours, then Print. With two Kobras of one model, give each a copy with its address in, so Print knows which one you mean.",
            "What works: live status (job, progress, temperatures and the nozzle), the camera from Rinkhals' MJPEG stream, the ACE slots in units of 4 (ACE 1, ACE 2) read-only, with material, color and which tool points at each (\"T0 → ACE 1 slot 1\"), the nozzle check, the filament check for the one color in the Print window, sending a single-color print, pause / resume / cancel, and Save a printer report.",
            "What doesn't: MultiACE's slot actions (load, unload, eject, lock, dryer, slot editing), colors (single-color prints only for now), the calibration wizard and tests, Z offset, MultiACE updates and settings, Firmware Config, the WebRTC and USB camera pick, Skip a part, and re-slicing another printer's plate. Those buttons are hidden or say \"This printer doesn't offer that.\"; a plate for another printer model or with more than one color is refused before it is sent.",
        }),
        new("ACE slots and dryer", new[]
        {
            "This spool is (in a slot's window): pick the filament preset you slice that spool with, and its brand, material and type (and color, if the preset has one) fill in. Then Save. That way the printer, ForgeControl and its slicer all call it the same thing, and plates sliced with that preset match it on every printer.",
            "Click a slot: set its material, brand and color by hand, Read RFID tag, Use tag instead, and Load into T# / Unload T# (not while printing).",
            "Every tracked spool is in the Spools tab, with where it is and what's left.",
            "Filament left (newer MultiACE firmware): spools with an RFID tag are tracked by the tag chip's own ID, in any slot, every time they go back in. For a spool that isn't tracked yet, pick the spool size and how full it is (Full, ¾, ½, ¼): ForgeControl remembers the spool by its chip ID and starts tracking. Nothing is written to the tag, so factory tags (Anycubic) work as they are. The printer counts the grams down as it prints; the slot and toolhead tiles show what's left, and the Print window warns when a spool may run out. A spool without a tag isn't tracked: stick a blank NFC tag (NTAG215) on it first. Fullness buttons on a tracked spool correct its estimate.",
            "Write to tag: puts the material, brand and color shown onto the spool's RFID tag, in the format set in MultiACE (OpenSpool unless changed there; the Anycubic format also keeps the type). An OpenSpool tag can't hold the type, so ForgeControl saves it in the slot, and with the spool once you've set Filament left: write the tag once, then pick how full it is. The ACE turns the spool to find the tag, so only while the printer is idle. Bambu and Snapmaker tags can't be written.",
            "Dryer: start or stop drying (your last temperature and hours are remembered), and auto-dry by humidity. It also says how to dry what's loaded in that ACE (Use this fills it in): with several materials, the temperature is the coolest of them, so nothing softens, and the time the longest.",
            "MultiACE updates: when a newer MultiACE is out (checked about every 12 hours), the printer card shows \"MultiACE x available\". Click it while the printer is idle: it fills in the newest firmware image from MultiACE's download page (the same link you would put in the printer's Firmware Config page), and Install has the printer download it, install it and restart by itself. The card says which MultiACE it has once it is back. If the page can't be read, paste the link yourself.",
            "Unload all and Eject all (next to Dryer, not while printing): Unload all brings every toolhead's filament back to the ACE; Eject all (newer MultiACE firmware) also winds every spool out of the ACE so you can take them off. Both start right away and go in the printer's filament queue (a move that hasn't started can be cancelled in a slot's window).",
            "Eject spool (in a slot's window): winds that spool out of its slot; a toolhead it feeds is unloaded first. The chamber light comes on before ejects, loads and unloads.",
            "Wait for an eject to finish: while spools are being ejected, the printer card, the slot's window and the phone page say not to put new ones in yet. The ACE reads a new spool's tag as soon as it goes in, and doing that during an eject can freeze it. If it does freeze, switch the ACE off and on. The note goes away when the eject is done.",
            "Lock against eject (in a slot's window): a locked spool stays in when you eject all, for example a support filament you always keep loaded; its slot shows 🔒. Untick it to eject that spool.",
            "When it's done (in the Print window, for printers with MultiACE): leave the filament in, unload the toolheads, or eject all spools (locked ones stay) when the print finishes. It doesn't run if the print is cancelled, and Add to queue always leaves the spools in for the next plate.",
            "Send to MultiACE (in the Print window, for printers with MultiACE): sends the plate to MultiACE's own preflight instead of printing it. MultiACE's page opens with the file, plans which spool goes on which toolhead (swapping spools when a print has more colors than heads) and you print from there. ForgeControl doesn't record that print in the project.",
            "MultiACE settings (printer window → MultiACE tab): air print detection, Quad Replenish, stock replenish, spaghetti detection, objects on the bed and light off when done, the same switches as MultiACE's own page. The printer keeps them for every print.",
        }),
        new("Saving finished prints", new[]
        {
            "Every print is staged when it starts, including ones started from ForgeControl Slicer or the printer's screen.",
            "When it finishes, the printer card shows Save to Library / Don't save. Save makes a new project, a reprint of an existing one, or a new plate in a project.",
            "Failed or cancelled prints leave nothing behind. Unsaved ones are cleared after 7 days.",
            "On a client PC, finished prints are saved on the server: use Save to Library on the printer card's banner.",
        }),
        new("Library cards", new[]
        {
            "Click a card: it opens in ForgeControl Slicer. When a Library print finishes well, its printer's card asks Keep or Don't keep for the settings it printed with; a failed or cancelled print never asks. Once kept, a click on the card (or Print again) opens its Print window with those settings, where you pick the printer, and right-click → Open in ForgeControl Slicer changes them. A project with several plates has Print again on each plate whose settings were kept. Right-click, Print options… opens that window for the project as it is now.",
            "Print again (on a card or plate that has printed): opens the Print window with the settings it last printed with. Pick the printer, and if the filaments loaded there don't match, pick which toolhead to print from. If you changed the project since, print the changed version is a link there.",
            "Sort (next to the collection picker): By number (1, 2, 3…, the default), Rating: best first, or Rating: lowest first. Unrated cards go last. A project's rating is the stars of its latest rated print, shown as ★ on its card.",
            "Rating a print: prints… (in the project window, or Rate this print… in the Print window) lists the project's finished prints. Give one 1 to 5 stars and a short note; click the stars again or Clear to remove them. It is kept in project.json, so it's in the backup and reaches the other PCs.",
            "Share picture… (right-click a card, or the button in the project and Print windows): one PNG (1080 × 1350) of a print with its picture (the printer's photo of the finished print when it has one, else the model's picture), name, printer, print time, filament used and colors as dots. Untick what to leave out; Copy or Save. Nothing is uploaded, and no PC name, address, cost or file path goes in it.",
            "The search box says how many saved prints there are; search also finds collection names.",
            "Collections (right-click a card): tick the collections it's in, or New collection… to start one (Christmas, Gifts, Sam's Requests…). A project can be in several.",
            "Several at once: Select (or Ctrl+click a card), tick the projects (All shown ticks every one on screen; ticks stay while you open other folders), then Add to collection or Take out of collection. Done ends it.",
            "Collections as folders: the Library shows each collection first, A–Z, as a folder with its projects' pictures, then the projects that aren't in one. Click a folder to open it; All projects goes back. Searching looks through every project, in folders or not.",
            "Open in ForgeControl Slicer (right-click): opens a working copy of the project's slicer project in the Slicer tab. Save (Ctrl+S) there puts it back into the project, and the previous version is kept in its model\\backup folder (last 5). Save As with a new name offers to make it a new Library project. The next time you print a plate, it's made again from what you saved (a few seconds; its filaments, time and weight update too), so your changes (brim, top surface, filaments, anything) are what prints.",
            "Open in ForgeControl Slicer needs a slicer project saved with it: add one with Add ForgeControl Slicer project… in its Print window. Otherwise the Library's status line says so.",
            "Move to #… (right-click): gives the project another number; the ones between shift by one. Not while a project in that range has a queue or a print running.",
            "Rename…, Open folder, Delete… (to the Recycle Bin; asks first).",
            "Export… (right-click a card): saves the project as one .forgecontrol file to share or keep, with its plates, pictures and slicer project. Your print history, collections and notes stay behind. In a plate's Print window, Export plate… saves just that plate.",
            "Importing a shared project: Library → New project, and pick the .forgecontrol file. It becomes a new numbered project, ready to print.",
            "Moving the Library: Settings › Printers & Library › Library › Change…. Choose an empty or new folder and Move my Library here: your projects, the server's copy of the slicer presets and the queue files go with it. On another drive everything is copied and checked first, then the old folder goes to the Recycle Bin. Not while plates are waiting or printing from the queue.",
        }),
        new("Adding projects", new[]
        {
            "New project: pick sliced files (.gcode.3mf or .gcode). Each plate's picture, name, time, weight and filaments are read from the file; plates sliced for another printer are flagged.",
            "Projects for other printers: a MakerWorld, Printables, Bambu Studio or OrcaSlicer .3mf converts for the U1 first, with your own presets: your printer, a U1 process, and one of your filaments per color. Plates laid out for a bigger bed, or with parts running into each other, are arranged for the U1's bed (the way the slicer's Arrange does) when the designer's layout won't slice.",
            "Painted models: Split by color in the Convert window cuts a painted model into parts of one color, each on a plate of its own color, with pegs where there is room and glue for the rest. Look at the pictures, then use the parts or keep it painted. A big model can take up to about 15 minutes.",
            "Too big for the bed: the Convert window names any model bigger than the U1's build area. Convert it as it is, and cut it with ForgeControl Slicer's Cut tool (it can add connectors) or shrink it when you want to print it.",
            "Something to fix: a model that's too big for the bed, or hangs off its plate, doesn't stop a conversion. The project is added, the plates that do slice are ready, and its card says Fix in the slicer (hold the mouse on it to see what). Click the card to open it, put it right and print.",
            "Converting: ForgeControl moves the objects onto the U1's plates, ForgeControl Slicer loads your printer, the presets go in and every plate is sliced. The designer's supports, infill, walls and brim come along; speeds and layer height come from your process.",
            "More than 4 colors: a plate needing more than 4 at once is marked (a U1 can't print it in one go). Colors 5 and up print from a free toolhead with the same material.",
            "Several files at once: picking several in New project, or a mix of projects and sliced files, opens the import list with them ticked.",
            "Find models: opens MakerWorld, Printables, Thangs or Makeronline in your browser. Download as you normally would.",
            "New downloads: a 3MF, STL, STEP or OBJ (or a zip with them in it) that lands in your Downloads folder shows a bar at the top of the Library. Add to Library converts it for the U1 and opens the usual import; Not this one sets it aside. Settings › Printers & Library › Library can turn this off.",
            "Zips: a 3MF project inside is used first (it keeps the designer's plates and colors). With only STL/STEP/OBJ files, ForgeControl Slicer lays them out on as many U1 plates as needed. The page you downloaded it from and the designer's readme and license go into the project's notes. The Library picture is always the sliced plate.",
            "Bare models come with no colors or settings: they print in one filament with the process you choose. Change them later with Open in ForgeControl Slicer.",
            "Import folder…: lists every project in a folder and its subfolders. Tick what you want, or All new. Files already in the Library are hidden (recognized by their contents, even renamed or moved); Show ones already in the Library lists them.",
        }),
        new("Printing from the Library", new[]
        {
            "Printer: a busy one can still be picked, for Add to queue.",
            "Filament: per toolhead, what the plate needs against what's loaded. The material must match; the color is up to you.",
            "Grams left: for tracked spools (Filament left, in the slot window), each row shows what's left, and warns if the plate needs more than that. You can still print.",
            "If it runs out: each row says what takes over if that spool runs out mid-print: another toolhead loaded with the same filament and color (the printer's own auto-replenish), or a backup ACE slot (MultiACE's Quad Replenish: with several ACEs, the same slot on another one). Otherwise the print pauses. When a backup takes over, or a head runs out with none, you get a notification.",
            "Enough filament? Each row warns when the spool's estimate is less than the plate needs, or too close to trust (under 15% to spare, at least 30 g), since estimates can be off. The phone's print check warns the same way. You can still print.",
            "Print with: another toolhead holding the same material. If its spool is the same filament, the gcode is just renumbered for that head. If it's a different filament (PLA Silk instead of PLA Basic), the plate is re-sliced with your preset for that spool, so it prints with that filament's settings; the list marks those heads \"its own settings\". This needs the plate's slicer project.",
            "For this printer: slicer project saved after the plate was sliced → the plate is made again from it first; then sliced with this printer's profile → sent as is; sliced for the other printer with its slicer project → re-sliced in the background; no slicer project → only the Z offset is moved.",
            "Print: tick The bed is clear → Print. It's uploaded to the printer's ForgeControl folder and starts.",
            "Print options (U1, in the Print window): bed levelling, flow calibration and time-lapse, each As the printer is set (the default: nothing is sent), On or Off. The choice is remembered per printer; the same line goes right before every print. Flow calibration adds 4 to 15 minutes; most prints don't need it, because the slices already carry a calibrated pressure advance, and On isn't offered when the gcode has no flow-calibration step. Bed levelling may be forced on in the printer's firmware settings, so Off can do nothing there. Calibration tests always use as the printer is set.",
        }),
        new("Multi-plate projects and the queue", new[]
        {
            "Tick several plates → Start: they wait in the project's pool for any free printer, longest first.",
            "Add to queue (in a plate's window): puts that plate at the end of one printer's queue.",
            "After each plate the printer card names the next one and asks you to clear the bed: Bed is clear, start next. Nothing starts by itself.",
            "A queued plate that fails or is cancelled goes back to the front of its queue.",
            "Queue tab: every printer's queue in order and each project's pool. ▲ ▼ reorder, ⇄ gives a plate to another printer or the pool, ✕ takes it off, Start now on a ready printer's next plate.",
        }),
        new("Spools", new[]
        {
            "Every tracked spool: its color and filament, which printer and slot it's in (green dot) or On the shelf, about how much is left of its size, and its pressure advance once calibrated.",
            "A spool is tracked once it has an RFID tag (a factory one is fine): in a slot's window, under Filament left, pick its size and how full it is. Spools without a chip need a blank NFC sticker (NTAG215) first.",
            "Move a spool to the other printer and it carries its grams and pressure advance with it: ForgeControl gives that printer the spool's count when the tag is read there. (Both printers need the newer MultiACE firmware.)",
            "Measure PA (on a spool that's in a printer): the printer measures the spool's pressure advance itself, with its own flow calibration on the toolhead it's loaded in (a few minutes, no test print), and stores it on the spool; the printer uses it whenever that spool loads, and every print ForgeControl sends uses it on that toolhead (in place of the preset's value the slicer writes). Measure pressure advance for loaded spools does every spool in a printer that has none yet, one at a time per printer. The spool must be loaded into its toolhead, and the printer idle.",
            "How full is it?: correct the estimate (Full, ¾, ½, ¼, nearly empty) or the size it had when new. Delete: takes it off the list and off the printers' spool lists (after asking).",
            "Prices: Set price on a spool card (what the spool cost). Spools without one count at the price per kg at the top of the tab. The Print window shows what each filament costs from the spool it prints from; the Library and Stats show what prints cost. A new spool of a filament you've priced before (same brand, material and type) starts with the same price per kg. Find price on a spool card searches Amazon for that filament (brand, material and type), so you can see today's price and type it in.",
            "A spool that runs out mid-print leaves the list by itself, once its ACE slot is empty too. If the filament broke and the slot still holds some, the spool stays.",
            "Filters: All, In a printer, On the shelf, Running low (under 100 g or 15%). The list is kept on the server; paired PCs show the same.",
            "Running low on a printer card: a toolhead tile whose spool is under 100 g or 15% shows its grams in amber, with \"running low\", so you can order more before it runs out (Find price on its spool card).",
        }),
        new("Stats", new[]
        {
            "Prints, hours, filament and % finished across every printer, for 30 days, 90 days, 12 months or all time.",
            "Hours printing per week or month, by printer (hover a column; Show numbers lists them), per-printer totals, and the most printed Library projects.",
            "ACE humidity: each ACE's humidity over the last day, week or month, with the times it was drying shaded. ForgeControl notes it every 10 minutes (the server keeps 60 days).",
            "It comes from each printer's own history, so prints started anywhere count. An offline printer is left out until it's back.",
        }),
        new("Slicer tab", new[]
        {
            "Bed type: prints use the bed type selected in ForgeControl Slicer for that printer, and Textured PEI when none is. A downloaded project's own bed type is never used. To use another, pick it in the slicer.",
            "Where it is: the Slicer tab appears when ForgeControl Slicer is set up on this PC. The slicer runs inside the tab, next to your printers, so you can save and print without another window.",
            "It starts by itself when ForgeControl starts, hidden. The tab shows it after a few seconds, and the status line counts the seconds. If the slicer closes, open the tab again to start it.",
            "Save: a bar above the slicer says where the file went. Add to Library makes it a Library project with the name you choose, and later saves of it go to the Library too. Without it, the file stays where the slicer saved it.",
            "Print in the slicer keeps the plate in your Library first. Then it prints straight away on the printer picked in the slicer, with nothing to confirm: clear the bed before you click, as the bar above the slicer says. It only stops when it has to, and that bar says why: a busy printer (Add to queue), or a toolhead that's empty or holds another material (Print anyway). If no Library folder is chosen yet, it asks you to choose one first.",
            "Support fins (Support, just under Enable support): thin walls that hold an overhang up and snap off, instead of normal supports. Turn normal supports off to use them. They work best under straight, sloped undersides, such as a bracket printed at an angle. Only parts that need fins get them; look at them in the preview before you print. The setting is saved in your process profile or the project like any other, so it also counts when ForgeControl slices.",
            "Calibration: the calibration wizard opens over this tab. Its temperature, flow and pressure advance tests are set up here, and the wizard prints them on the toolhead you are testing.",
        }),
        new("Calibration wizard (Tools → Filament calibration)", new[]
        {
            "The wizard sits in the right pane, beside the Slicer tab. It takes a spool from new to perfectly tuned, step by step: temperature, flow, fine flow, pressure advance, retraction, ironing, cooling and (optional) max speed. Pick the printer and toolhead; the spool's preset is picked for you. Choose The printer instead for the first layer (Z offset) and toolhead alignment, which the U1 runs on its own screen: the wizard opens that screen and keeps the date you did it.",
            "The bar at the top shows how far along it is. Done steps show the value now in the preset (215 °C, flow 0.98, PA 0.032…); click any step to do it again. Mark done keeps the value the preset has now, so a setting that is already good needs no print; it shows as kept, not tested, and a kept value does not count towards calibrated. Skip leaves it for later. Cooling is kept only when the preset has the overhang fan on, because a fan speed that never runs does nothing; when it is off, the note names the nozzle that is off (Standard or High Flow). The first layer is done once for the printer, in The printer, not once for each spool.",
            "Each step goes Set up › Print › Read › Save. Temperature, flow and pressure advance are the slicer's own tests, set up and sliced in the Slicer tab: check the preview, then click Use this test and print in the wizard (or Print in the slicer). The others are made in the wizard itself, with Make and print.",
            "Before printing it checks the printer is free and the right filament is on that toolhead. Clear the bed when the step says so, before you click: the print starts by itself as soon as the checks pass, with no second click. A check that fails says which, and keeps the Print button.",
            "Pressure advance, the quick way: Measure on the printer lets MultiACE measure it in the nozzle (a few minutes, nothing printed on the bed). The value goes on the spool and into the preset. It needs a spool MultiACE knows (RFID tag). The printed pattern is still the one to trust for the sharpest corners.",
            "The print window notes when a spool's preset isn't calibrated yet, with a Calibrate it link; it prints either way.",
            "While it prints, the wizard shows its progress. When it's done it shows a picture from the camera taken just before the bed lowered, the guide to reading it, and the choices in the order you see them (towers from the top block down).",
            "Ask Claude: Claude looks through the printer's camera (and its USB camera too, when one is plugged in), at the end of the print and now, goes through the part against the guide, and says which to pick and why. No phone photos needed.",
            "Silk and metal-silk filaments are tuned for the brightest, most even shine (a hotter range); matte ones for an even matte face (a cooler one).",
            "When every step is done, a summary shows all the values saved in the preset. Calibrate another spool moves on to the next toolhead.",
        }),
        new("Tools: one calibration test", new[]
        {
            "Do the tests in the order they're numbered (first layer, temperature, cooling, flow, fine flow, pressure advance, retraction, max flow, ironing): each builds on the ones before. Tests already saved into the chosen preset are ticked (the first-layer test once per printer), and the next one is picked for you.",
            "First layer (Z offset): one 150 × 150 mm sheet, a single layer at your current height (about 10 minutes). Look at all of it: if it looks the same everywhere, pick how it looks (lines apart = too high, merged and flat = just right, rough or ridged = too low) and the change goes into your printer preset. If one corner or edge looks different from the rest, that's the bed (or its mesh), not the Z offset. Ask Claude to check: it gets a picture from the printer's camera, your photos (Add a photo…) and the bed mesh the printer measured, and tells you what to pick and why, or what to check on the bed. After saving, print it again to confirm.",
            "Tools → Calibrate a filament…: pick the printer, the toolhead with the spool, its filament preset and a test. ForgeControl makes a small test print with that preset; nothing prints until you press Print.",
            "Flow: nine numbered patches from −8% to +8%; pick the smoothest top. Fine flow: nine more only 0.5% apart around that, to get tops just right. Pressure advance: a thin square tower with heights numbered up the front; pick the number where the corners are sharpest. It's saved in the preset and on the spool in the ACE. Temperature: blocks 5 °C apart, labeled, each with an overhang point on the left, a bridge and a stringing spike; pick the coolest block that passes all four checks. Cooling: the same tower with the part fan stronger each block up; pick the best overhang and bridge whose layers still hold. Max flow: a vase that speeds up, with heights numbered; pick where the wall first goes bad.",
            "Reading a test: each result step lists what to check on every part and which way it's off (too much or too little). Ask Claude works on every test: add a phone photo or two and it goes through the print with you. If the ACE has a pressure advance stored on the spool, the tests print with it, the way your prints will.",
            "Enter what you see (now, or later from Tools → Waiting for your result) and Save to the preset: the value goes into your preset with a note of where it came from, and your other PCs get it. A built-in preset gets a new preset of yours built on it instead.",
            "Retraction: two towers the nozzle jumps between, retraction longer every 4 mm (labeled); pick the shortest with no strings. Ironing: nine numbered patches with ironed tops, 4% to 26% ironing flow; pick the smoothest. Both are saved in the filament's preset.",
            "Pressure advance with newer MultiACE firmware: the value is also stored on the spool in that slot (when it has one), so the printer applies the same value whenever that spool loads, on any head.",
            "PETG, ABS and ASA get three pressure advance towers (so each cools) and a wider range; TPU a slow tower with a much wider range.",
            "The tests need the printer's printer preset (the one that sends to its address) and a 0.4 mm nozzle. A changed preset shows in the Slicer tab once the slicer is restarted.",
        }),
        new("Tools: filament path calibration", new[]
        {
            "Measures each ACE slot's route to its toolhead, with MultiACE's own calibration (newer firmware): pick the printer and slot, Start. A toolhead with filament in it is unloaded first.",
            "1. The slot feeds until the toolhead's sensor sees it. 2. Pull it back until the tip is clear of the toolhead (or just past the hub, if there is one) with the ◀ / ▶ buttons, then Mark here. With no hub, \"find it with the toolhead sensor\" does this step for you. 3. It goes back to the ACE, measuring the way.",
            "Save for this slot writes the three lengths (with MultiACE's margins) for that slot. Next goes on to the next slot. When all are done, Restart Klipper so the printer uses them.",
            "Cancel sends the filament back to the ACE and saves nothing.",
        }),
        new("Tools: process wizard, swatches and generators", new[]
        {
            "Process settings wizard: pick a layer height, what matters most (best looking, balanced, fastest), how strong, and supports, ironing and brim. It shows what it changes, built on Snapmaker's own U1 preset for that height, and saves a named process preset (synced to your other PCs).",
            "Filament swatch: an 80 × 40 mm card for a spool, with its name and calibrated settings raised on top, the top ironed at its own ironing flow, and steps from 0.4 to 2 mm to show how see-through it is.",
            "Make something: under the tool tiles on the Tools tab, a tile with a picture and a line for each one: a name plate (letters, and a border, in a second color from another toolhead if you like), a box with a lid (and a label on its front), a keyring, a cookie cutter, Gridfinity bins, a drawer tray, a QR code sign, a city map, a terrain map, a jigsaw puzzle from your photo, gears, a screw-top jar, bolts and nuts, spool helps, filament painting, words on one of your models, a photo as a panel for the light, a color photo, a color lithophane, or a model made from a photo. Pick one and its own window opens. Sizes are sliders; the picture shows the spools' colors.",
            "Box: the lid drops in, or tick Hinged for a lid on a hinge along the back. Its knuckles print with the box and the lid; push a piece of 1.75 mm filament through them as the pin and trim the ends.",
            "Keyring: raised words on a rounded tag with a loop at the top. Push a split ring through the loop.",
            "Cookie cutter: pick round, heart or star, the width, the wall and the height. It has a wide lip to press; turn it over to cut.",
            "Gridfinity: storage bins on the open Gridfinity grid (42 mm squares). Print a baseplate for the drawer or shelf, then bins that stand in it and stack on each other. Choose the squares, the height in 7 mm steps, compartments, a shelf for a label, a curved front, and holes for 6 × 2 mm magnets.",
            "Drawer tray: measure the inside of the drawer and type it in. A drawer bigger than the bed is filled with several trays of the same size; the line under the picture says how many to print.",
            "Jigsaw puzzle: your photo cut into a jigsaw, printed put together with a small gap so the pieces come off separate, and a tray to keep it in beside it. Pick the picture: a photo in color (white, cyan, magenta and yellow, one in each toolhead, the same layers as the Color photo tile, cut through with the pieces), a photo in black and white (one filament, white is best: each piece is a lithophane, thick where the photo is dark, so the photo shows when you hold the puzzle up to a light), or no photo (2 to 12 pieces each way, with words on top in a second color). A photo puzzle takes the photo's shape, landscape or portrait: set the longest side and about how many pieces, and it works out how many go across and down. Rectangle or round. The preview shows your photo beside the puzzle with its cuts. A color puzzle uses one layer height all the way up, so leave variable layer height off.",
            "Gears: straight, helical or herringbone teeth, with a second gear that meshes. Gears mesh when they have the same tooth size (module); the window says how far apart their centers go.",
            "Screw-top jar: a round jar and its lid, the lid printed top down beside it. The window says how wide the mouth is.",
            "Bolts, nuts and washers: metric, M3 to M20. Play takes a little off the thread so printed parts turn; 0.2 mm suits most printers.",
            "Spool helps: a clip that pushes onto a spool's side and holds the filament's end, or an adapter for the spool's hole, for a rod or a 608 skate bearing.",
            "Drawer handle: 28 styles. Pulls printed on their side, so the layers run along the handle and it's strong where you pull: staple, modern slanted legs, arched, bar on blocks, finger grip, tapered, dotted, wave, ribbed, bamboo, and a label pull with a frame for a card that slides in from the top. A 1930s cup pull, with screws through its plate. Bars printed grip side down: round, square, bow or a hexagon with pointed ends. Knobs printed post down: domed, ridged, T-bar, paw print, brick, hexagon, square, star, flower, heart and teardrop. For a pull, set the spacing between your drawer's hole centers (64, 96 and 128 mm are common). Every edge is rounded and none needs supports; drive M3 or M4 screws through the drawer front into the legs and they cut their own thread. The bolted-through bar on blocks is the other way round: machine screws go in from the front, past the bar to a flat seat in each scooped foot, with a nut inside the drawer.",
            "QR code sign: guests scan it to join your Wi-Fi, or it opens a link or shows a text. It needs two colors: a light plate and a dark code. Scan the picture in the window with your phone to try it first. ForgeControl doesn't keep the password, but anyone who can scan the sign can join the network.",
            "City map: type an address, a town, or a latitude and longitude and click Get the map. It comes from OpenStreetMap (© OpenStreetMap contributors), which the place you type is sent to. Buildings stand at their real heights where the map has them; a second toolhead prints the streets and water. The sea is left bare.",
            "Terrain map: type an address, a town, or a latitude and longitude and click Get the map. The place is sent to OpenStreetMap to find it; the height tiles come from Mapzen Terrain Tiles (USGS, SRTM and others). Pick the area, the size, the height scale and a base; contour lines rise 0.4 mm every so many metres, and contour lines or the ground above a height (snow) can print in a second color from the second toolhead.",
            "Filament painting: pick a photo, the width, base and layer height, and 2 to 4 filaments with a toolhead and preset each. Dark parts stay low and light parts rise, printed flat in thin layers. Each filament prints from its own toolhead, so there are no color changes. See-through is how far light goes through a filament: 1 mm for a dark color, 3 mm for white.",
            "Words on a model: choose a binary STL, its height, the words and where they go (top or front). The words stand out 0.4 to 3 mm. The file on disk does not change: the window makes a copy with the words.",
            "Lithophane: a photo becomes a thin panel, thick where the photo is dark and thin where it is light, with a 4 mm frame and a foot. Print it in one color, then hold it in front of a lamp. Landscape or portrait both work: the size is the longest side, and Turn the photo turns it a quarter or upside down. Tick the holder for a base it slides into, with a shelf behind it for an LED tea light; the panel then prints lying flat beside it, and leans back a little in the holder. The holder is made for the panel's width, and a tall portrait panel gets a deeper slot so it stands firm. A wide panel shares the plate with its holder turned beside it; one too big for that: make the panel, then tick Just the holder for the holder on its own. A taller layer height (0.2 mm) shows the picture well.",
            "Color photo and color lithophane: a photo in full color from four filaments, white, cyan, magenta and yellow, one in each toolhead (the window finds the spools nearest those colors). Thin layers of the three colors stack over white and mix like ink. The color photo is a flat panel to see in ordinary light; the color lithophane glows when a light is behind it, with a white lithophane giving the light and dark. The preview shows your photo beside how the print should look. Each filament has a see-through number: how thick it must be to show its own color fully (about 1.2 mm for most cyan, magenta and yellow PLA). Light, see-through colors work best. Both take landscape or portrait photos and can have a stand made to the panel's size. The whole print uses one layer height after a 0.2 mm first layer that sticks to the plate, and each color is whole layers of it, so leave variable layer height off.",
            "Light frame: a picture frame that lights a lithophane from behind with a flat USB LED board. In Lithophane or Color lithophane, set What to make to A light frame, keep the photo and size the picture was made with, and set the board's two sides (156 × 120 mm is a common size; measure yours). It prints in one filament, dark is best, without supports: a front, four corner posts and a vented back with a gap for the cable. Make the picture without a stand (color) or with Lay flat ticked and no holder (one color). To put it together, lay the front face down: the picture with its flat side up, a post in each corner, the board with its LEDs down, then push in the back. The picture can't be bigger than the board. For a bigger board, print the front and the back one at a time.",
            "Photo to model: one photo of a toy, a broken part or a drawing becomes a model. This uses the 3D generator (Settings → Claude → 3D generator): this PC's graphics card, or a server with a bigger card, which also uses optional back, left and right pictures. It takes one to four minutes. Type a change to make a new version from the last picture, and name the whole thing in the change (\"a fox toy, with bigger ears\"), so it stays the same subject. The earlier versions stay in the Version list.",
            "Make it lays it out and slices it with your presets; then Print, or Open in ForgeControl Slicer to change anything first.",
        }),
        new("Notifications and the tray", new[]
        {
            "Alerts: finished, failed, cancelled elsewhere, paused on its own (runout, jam), printer or ACE problems, offline mid-print, and first layer done (off by default). Choose them in Settings → Notifications.",
            "Alert cards appear bottom-right without stealing focus, with a camera snapshot. They close by themselves: news after 12 seconds, failures and problems after a minute. Hovering over a card keeps it open.",
            "Missed one? The bell at the top right (between Claude and ?) lists the alerts from the last 3 days, newest first. It turns red with a count when alerts came in that you haven't looked at; opening it clears that. Click an alert to go to its printer; Clear all empties the list.",
            "Needs attention: a bar above the tabs lists what is waiting for you, such as an offline printer, a low spool or an old backup. Click an item to go to it, or the X to hide what's there. Anything new still shows, and a hidden item comes back after a week if it's still not put right.",
            "Quiet hours: alerts go silently to Windows' notification center.",
            "Phone alerts: Settings → Notifications → Phone alerts sends the same alerts to your phones through the free ntfy app, even with every window closed. The server (or a single PC) sends them. On a phone, open the phone page and tap Get alerts in ntfy (Android), or Copy topic and add it in ntfy with + (iPhone). Anyone who knows the topic can read the alerts, so keep it to yourself. Camera snapshots are off unless you turn them on, since they're uploaded to the ntfy server.",
            "Tray: every printer's status; closing the window keeps ForgeControl running there (Settings → Startup & updates). Exit from the tray menu.",
        }),
        new("Claude", new[]
        {
            "The Claude button opens a side panel running Claude Code with your own account. It asks before doing anything to a printer.",
            "Photos: the camera button beside the message box adds photos, or paste one with Ctrl+V or drop it on the panel. To make a part that has to fit something, send photos of it with one real measurement; Claude works out the other sizes from the photo and says when a measurement can't be right. Best of all: lay a store or library card (the size of a bank card) flat beside it in the photo.",
            "Designing a part: Claude gets a picture of the design from four sides after each change in the Design tab, so it sees its own mistakes, and you see the pictures in the chat (click one for full size).",
            "Asking first: by default Claude reads printers, files and slicer presets without asking, and shows an Allow card before anything risky: printer commands, deleting files or changing the Library. Settings → Claude can make it ask before every command instead.",
            "Permission cards: Allow, Always allow (that kind of command, such as every Get-Content) or Deny. Raw printer commands always ask. Stop interrupts; New chat starts fresh. The chat stays on screen after an update or restart, and the conversation carries on where it left off.",
            "No card for ForgeControl's own actions: when you ask, Claude can print a Library plate or a file it sliced, queue a plate, start the next one (\"the bed is clear\"), nudge the Z offset (0.1 mm a step, 0.5 mm in all), set temperatures, the fan, speed and flow, and pause or resume. ForgeControl does these itself, with its own checks (printer ready, the right filament loaded), and notes each in the printer's notes. Settings → Claude → ask before everything brings their card back.",
            "Trust (top of the Claude panel): no cards at all, raw G-code included. Click it and pick For 3 hours (ends after 3 hours or on New chat) or Until I turn it off (stays on for new chats and after a restart). Click it again to turn it off.",
            "Model and thinking: pick them in Settings → Claude. Opus with Thorough thinking is the default.",
        }),
        new("Server and clients", new[]
        {
            "One PC (the server) keeps the Library, history and queues; the others (clients) connect to it over Tailscale. Cameras and live status come straight from the printers either way.",
            "Set up: Settings → Server & clients → Set up…. Pair Device on the server shows a 6-digit code to type on the client.",
            "Slicer presets: the server's presets are the master copy. Clients are kept in step every 30 s and their edits sent back; the Slicer tab picks up changed presets by itself.",
            "Make this PC the server…: moves the Library, profiles, queues and settings to this PC; the other PCs follow by themselves.",
        }),
        new("Phone page", new[]
        {
            "On a phone with Tailscale, open the address shown in Settings → Server & clients → Set up… (http://<server>:7130/phone). Add it to the home screen to use it like an app.",
            "Pairing: the first time, it asks for a code: on the server, Pair Device, and type the 6-digit code on the phone. The phone is then listed with the paired PCs (Remove there to lock it out).",
            "Printers tab: status, progress, time left and finish time, temperatures and each toolhead's filament. The camera refreshes every few seconds; tap it for smooth live video straight from the printer, and tap again to stop.",
            "Buttons: Pause, Resume, Cancel (tap twice), the light, and Bed is clear, start next when a plate is waiting.",
            "Library tab: search or pick a collection, open a project, pick a plate and a printer. The check is the PC's Print window's: sent as is or re-sliced, each filament against what's loaded, 5th+ colors moved to a free toolhead. Tick The bed is clear and Print, or Add to queue when the printer is busy. A filament that doesn't match asks for a second tap.",
            "Queue tab: the plates waiting and printing, in order.",
            "Alerts on this phone: when phone alerts are on, the Printers tab shows how to get them in the ntfy app.",
            "The page stops the camera and updates while the phone's screen is off or the page is in the background.",
        }),
        new("Updates", new[]
        {
            "ForgeControl checks for an update once a day. Check now (Settings → Startup & updates) checks straight away; Update restarts it, and prints keep going.",
            "Client PCs follow their server: once the server runs a newer version, a client installs it by itself and restarts, as soon as only its main window is open. A window says so first (with a cheerful line): it updates when the 30-second countdown ends or right away with Update now; Not now skips it, and Update stays offered at the top right.",
            "What's new: after each update, a window lists the 10 latest releases, newest first. The ones you just got are tagged New; scroll down for earlier ones. What's new in Settings → Startup & updates shows it again.",
            "New PCs install from the download link; the installer is the same file as the app.",
        }),
        new("When something's wrong", new[]
        {
            "Diagnostics (Settings): says what's down and why. Copy diagnostics gives a report to paste in a message (no keys or tokens); Open log has the details.",
            "A client can't reach the server: check Tailscale on both PCs and that the server is running.",
            "\"Not paired\": Pair Device on the server, then Disconnect and connect again on the client.",
            "The slicer doesn't show synced presets: restart it (it reads presets only when it starts).",
            "SmartScreen blocks the installer: More info → Run anyway.",
        }),
    };
}
