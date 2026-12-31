# Changelog

What changed in each ForgeControl release. The version is shown at the bottom of ⚙ Settings and in the
Server and clients window.

## 0.1.0-alpha.101: Lined Up

### Highlights

- **Line up the toolheads with the plate on.** Print a small test, pick the lines that meet, and everything you send to that
  printer has its colors lined up. In Calibrate, The printer, Toolhead alignment: Print the test.

### Changes and fixes

- **Sharper toolhead check.** The blend card notices smaller shifts between the toolheads, in Make something, Color calibration.
- **No layer height to pick where it does nothing.** Color calibration and the photo wall set their own layers, so they no
  longer ask for a process.
- **Fixed:** The blend card reads right when the photo is taken a little from one side.

## 0.1.0-alpha.100: True Blends

### Highlights

- **Blend card.** Print a small strip, take a photo of each side, and the slicer shows mixed colors the way your own
  filaments print them. It also tells you when the toolheads are out of line. In Make something, Color calibration.
- **Match a Color.** Pick any color and the slicer finds the mix of your filaments that comes closest, using your blend
  card once it's read. In Prepare, beside Add Mixed Filament.

### Changes and fixes

- **Measured once, used everywhere.** Colors read on one PC are shared with your other PCs through the server.
- **Fixed:** The note in the Make something windows no longer covers the picture.
- **Fixed:** Tall prints in thin color layers find room on the plate for their prime tower.

## 0.1.0-alpha.99: Full Spectrum

### Highlights

- **Full spectrum colors that print.** With Mixed color sublayer on, no slice of color gets thinner than the size you
  choose, 0.04 mm to start with. Uneven mixes and gradients keep their color, with fewer filament changes. In the slicer,
  under Quality, Layer height.

### Changes and fixes

- **Fixed:** The Color card is read whichever magenta you print it with, from a photo or with the printer's camera.

## 0.1.0-alpha.98: Load It and Go

### Highlights

- **Your own profiles, always.** When you have your own print profiles, the slicer picks one of them for every printer,
  and no longer falls back to a built-in one.
- **New spools go straight to the slicer.** Load a spool with a tag and the slicer has its filament and color. No Save needed.
- **Turn Alerts off.** Settings, Notifications has a switch that takes Alerts out of the window, and a button that turns
  off all the pop-up cards.

### Changes and fixes

- **Fixed:** Button text in the slicer is easy to read on every button, light or dark.

## 0.1.0-alpha.97: Real Stadiums

### Highlights

- **Stadiums on the Map tool.** Print your team's home with rows of seats rising from the field to the rim. Football and
  soccer fields get their lines.
- **Domes and pitched roofs on maps.** Domes come out round and hipped roofs slope, wherever the map knows the roof's shape.

### Changes and fixes

- **Fixed:** the smallest maps, under about 400 m across, now load everywhere.

## 0.1.0-alpha.96: Color Calibration

### Highlights

- **Color calibration.** Print a small card in white, cyan, magenta and yellow, take a photo of it, and ForgeControl learns
  what your filaments really look like together. Color photos, puzzles and lithophanes then come out truer. It's under
  Photos in Make something.
- **Read the color card on the plate.** Got a USB camera above the plate? Leave the card where it printed and press **Read
  it with the printer's camera**. No photo needed for color photos and puzzles.

## 0.1.0-alpha.95: Gifts, Stands and New Spools

### Highlights

- **New keyrings.** Nine shapes, the ring on the left, right or top, and words on both sides. Put flames, diamond plate,
  honeycomb, stripes, carbon weave or contour lines behind them.
- **Cut-out name ornaments.** A name in script across an open frame, in ten designs such as a big snowflake, holly, firs
  and scrolls. Seven frames, such as a ball with a bow, a teardrop, a bell and a cabin. Looks great in wood filament.
- **Family tree ornament.** Up to eight names on the boughs of one tree, with the year on top. Pick it under Kind on the
  Ornament tile.
- **New ornaments.** Ten Christmas scenes in color, such as a cabin in the snow, a stag, an old truck with a tree and a
  snow globe. And round baubles in four shapes and six patterns. All with a name.
- **Boxes and jars worth showing.** Framed panels in the same finishes on the sides and lid, and your words on the front
  and the lid.
- **Name plates with bolts.** Beveled and framed, in the same finishes, with a stand for a desk or room for magnets or
  screws.

### Changes and fixes

- **QR code sign.** Now a framed card with an icon, a headline, a line below the code and a foot to stand it on a table.
- **Cookie cutters.** Eleven ready-made shapes, each with a stamp for its details: a Christmas tree, a snowman, an old
  truck, a pumpkin, a football, a hammer and more.
- **Phone stands.** All new, each made to fit your phone: a folded sheet (smooth, ribbed or honeycomb), a gear cradle, and
  The Forge, with an anvil cut through its back. Tick Room for a pop socket if your phone has one.
- **Monitor riser.** Legs that any board slides through, for a monitor or a small shelf. Or print the board too: it comes
  in pieces that lock together, with wood grain on top. It's under Around the house.
- **New spool pictures.** Real-looking spools with the filament wound between the flanges, getting thinner as it runs down.
  In the app and on the phone page.
- **Print from the phone.** After slicing on the phone page, press Print to go straight to the printer.
- **Words on a model.** Now takes 3MF and OBJ files as well as STL.
- **Mouthpieces.** Start from a size that suits how you play, such as an open jazz tip, and change what you like.
- **Fixed:** a cookie stamp's handle now sits in the middle, so it presses evenly.
- **Vases and planters.** Six new looks: knitted, woven basket, studded, leaves, flames and honeycomb.
- **Shelf brackets.** Two new ones, wrought iron scrolls and honeycomb.

## 0.1.0-alpha.94: Maps, Bricks and a New Logo

### Highlights

- **A new logo.** An anvil in front of the forge's flame, with FC glowing in the iron. It is on ForgeControl, ForgeControl
  Slicer and the phone page.
- **New Make something pictures.** Every tile in Tools has a new picture in ForgeControl's colors, drawn from the
  models it makes: our logo as a cookie, a volcano puzzle, a working gear train, bricks that spell FC and more.
- **One Map tool, much better.** Drag a frame over a live map to pick your piece of the world, then print its hills,
  buildings, streets, water, woods and snow together, each in its own color. Add a hiking or bike trail from a GPX file,
  a name, a plate behind it and magnets. Square, rectangle, round, hexagon or octagon. It replaces City map and Terrain
  map.
- **Building bricks.** Bricks, plates, tiles, slopes and round ones that click onto LEGO bricks, with a fit you can set.
  Or bring in a set's parts list and print the plain parts in it, color by color.
- **Phone stand.** Pick your phone's make and model, your case and a style: flames, honeycomb, mountains, sunrise, slats
  or a cat that peeks over the top. With a gap for the cable, and words on the foot if you like.
- **Mouthpieces.** For soprano, alto, tenor and baritone sax, trumpet, cornet, French horn, trombone, euphonium and tuba,
  with test pieces to find the size that fits yours.
- **Lithophane balls, columns and boxes.** One photo wrapped round, or up to four, one a side. Under Shape in Lithophane.

## 0.1.0-alpha.93: Steadier Printer Cards

### Changes and fixes

- **Fixed:** the bed and chamber temperatures stay together on a printer's card, with the ACE's readings on the line
  below.

## 0.1.0-alpha.92: A Matching Slicer and Easier Calibration

### Highlights

- **The slicer looks like the rest.** The Slicer tab has ForgeControl's lettering, tabs, buttons and icons, dark and
  light.
- **Pick up where you left off.** Calibrate opens right on the test that waits for its result, even after ForgeControl
  was closed, or when you started it on another of your paired PCs (each PC needs this version).
- **Watch the test print.** When a calibration test starts printing, the Printers tab opens, with the calibration
  panel still beside it.

### Changes and fixes

- **Fixed:** the calibration panel lists the filament in every toolhead as soon as the printer connects, and follows
  along when you change a spool.
- **Fixed:** the calibration panel no longer opens as an empty white area next to the slicer.
- **Fixed:** the next calibration test clears the last one off the slicer's plate by itself. A test plate no longer
  asks to be saved or restored.
- **Tests stay out of the Library.** A finished calibration test no longer asks whether to save it to the Library.
- **Other nozzles.** The README on GitHub now covers using different nozzle sizes and High Flow nozzles, which work but
  aren't fully tested yet.
- **Calibrate.** The Filament calibration button on the Tools tab is now called Calibrate, since it does the filament
  and the printer.

## 0.1.0-alpha.91: Photo Walls, Ornaments and Electricity Costs

### Highlights

- **Photo walls.** Make something turns a photo into dots on tiles that lock together, in up to three colors, as big
  as you like.
- **Ornaments, clickers and bearings.** Seven ornament shapes with a name on them, a pocket clicker with your letters
  on its buttons (it needs keyboard switches), and roller bearings that print in one piece.
- **Lithophanes in new shapes.** Pick a curved panel, a lamp shade, a heart or a circle under Shape in Lithophane.
- **What the electricity costs.** Fill in your price per kWh under By printer in Stats, and see about what each
  printer used, and each print in the Journal.

### Changes and fixes

- **The slicer matches.** The Slicer tab's dark colors are now the same as the rest of ForgeControl.
- **More bolts and nuts.** Socket, flat, button and thumb heads, and flanged, square and hand-turned nuts.
- **Drying that never stops.** Alerts tells you once when an ACE has been drying for a day, and suggests a stop
  point it can reach.
- **Fixed:** the calibration wizard sets its test up in the filament slot of the toolhead you picked, prints it there, and
  leaves the other slots as they are.
- **Fixed:** words in some of the slicer's windows are now easy to read in the dark look.
- **Fixed:** the buttons under Dial it in on the Tools tab light up on all four sides, and stand apart like the tiles
  below them.

## 0.1.0-alpha.90: Tidier Printer Cards

### Changes and fixes

- **One tidy row of buttons.** Light, picture in picture, full screen and pop out are icons at the top of a printer's
  card, and one that is on is filled in. The camera window and the phone page show it the same way.

## 0.1.0-alpha.89: Quieter Cards, a Clearer Queue

### Changes and fixes

- **Quieter idle printers.** "Ready for the next print" on a printer's card is now in smaller letters.
- **Fixed:** in the Queue, a plate with a start time now always shows first for its printer, and other plates can't be
  moved ahead of it.
- **Fixed:** drying a spool on the bed is only ever run by the server, also after a PC changes from server to client.
- **Fixed:** switching Windows' high contrast on or off now recolors every open window.

## 0.1.0-alpha.88: A Look of Its Own

### Highlights

- **A new look, dark or light.** Every screen is redrawn, with colored spools that shrink as the filament runs down and the finish time in big letters. Pick Dark, Light or Same as Windows in Settings → Look. The phone page and wall display match.
- **A clear view of the camera.** Nothing is written over the picture any more. With a USB camera plugged in, Small picture shows the other camera in a corner: click to swap them.
- **See the queue as a timeline.** The Queue tab shows what prints on each printer and when it should be done. Show as a list brings back the list.
- **Start later.** Pick a time and a print starts by itself, so it can run overnight. Use Start later in the print window or the clock in the Queue tab, with the printer's bed clear.
- **Dry a spool on the bed.** A Snapmaker U1's heated bed can dry a spool that isn't in an ACE. Choose Dryer (or Dry a spool, without an ACE) on the printer card, pick the filament, and the temperature and time fill in.

### Changes and fixes

- Warnings are a number beside Alerts now. Choose which ones you get, or none, in Settings → Notifications.
- Import in the Library takes files or a whole folder.
- The Queue tab is clear when nothing is waiting.
- Click a spool on the Spools tab to see and change everything about it in one window.

## 0.1.0-alpha.87: Smoother Walls

### Highlights

- **Wall speed test.** Find the speeds that leave fine lines on your printer's walls. Print a small tower, tick the blocks that show them, and every print on that printer skips those speeds. It's in Tools → Filament calibration → The printer.

### Changes and fixes

- The process wizard keeps outer walls out of the speeds your own printers skip.
- **Fixed:** The slicer no longer speeds a wall up past what the filament can melt.

## 0.1.0-alpha.86: Make Anything From Your Phone

### Highlights

- **Make anything from your phone.** Make something on the phone page now has everything the PC has: boxes, vases, hooks, maps, photo panels, gears and the rest, with the same choices and a picture as you change them.

### Changes and fixes

- The wall display has a way back when you open it from the phone page.
- **Fixed:** The Back button on the phone page is bigger and always takes you back.
- **Fixed:** Picking another toolhead in Filament painting works again.

## 0.1.0-alpha.85: Know Your Prints

### Highlights

- **Print journal.** Stats → Journal keeps every print with its camera picture and the settings it really used. Give your prints a thumb up or down, pick a filament, and it shows what your good ones have in common.
- **Fix my print.** Send a photo of a print that went wrong, from your phone or the journal. Claude looks at it next to that print's settings and calibration, and suggests one change for you to say yes or no to.
- **First layer check.** Claude can look at the camera when a first layer is done and alert you if something looks wrong. It never stops a print. Turn it on in Settings → Notifications.
- **Printer care.** Stats → Printer care says when to clean, grease or check each part, using the printer maker's own schedule and your printing hours.
- **Shopping list.** Spools → To buy works out what the queue will use and which spools won't last.
- **Make things from your phone.** Name signs, keyrings and tool holders, with a picture of the result as you change it. For a tool holder, take the photo right there.
- **Wall display.** Open the phone page's Wall display on a spare tablet or TV to see every camera, the time left and what's next on one screen.
- **City maps in four colors.** Tools → Make something → City map now prints the buildings, streets, water, and grass each in their own color, with little trees. More buildings have their real height, tall ones keep their steps, and the sea is water instead of bare plate.
- **Turn a logo into a sign.** The new Logo sign tool traces a logo or drawing into clean raised shapes in up to four colors, and picks the spools nearest its colors. Make a sign, a coaster or a fridge magnet.
- **Cookie cutters from any drawing.** The cutter takes the drawing's outline, and a matching stamp presses its lines into the cookie.
- **A holder in the shape of your tool.** Take a photo of the tool on a sheet of paper and get a Gridfinity bin with a pocket that fits it.
- **More to make.** Name signs with layered letters, vases and planters, wall hooks and shelf brackets.
- **Terrain maps in four colors.** Ground, grass and trees, water and snow are painted where satellites saw them. Places in the US also get much sharper heights.

### Changes and fixes

- Keyrings and name plates can have a picture on them, come in five shapes, and print in up to four colors.
- Boxes can have compartments, a sliding lid, or a latch that snaps shut.
- Drawer trays can mix sizes, such as one long slot beside four small ones.
- Pick a filament for each map color. A place without water or snow doesn't ask for that filament.
- Photo to model is no longer in Make something. Claude can still make a model from a picture in the Claude panel.

## 0.1.0-alpha.84: Dialed In

### Highlights

- **Better print profiles from the wizard.** Tools → Process settings wizard now works the speeds out from how fast your filament melts. Pick the filament and it stays under its limit, more so on the walls you see.
- **Parts that fit.** The calibration wizard has a new last step, Fit and bridges. Measure a small block with calipers, pick the cleanest of nine bridges, and ForgeControl corrects hole sizes, outside sizes, the first layer and bridges in the print profiles you choose.
- **Cleaner surfaces.** Best looking and Balanced now blend the seams on round shapes, start and stop more gently, slow down for small holes and lay a slower first layer.

### Changes and fixes

- **Fixed:** Best looking at 0.20 mm now prints slow outer walls, like the finer heights.

## 0.1.0-alpha.83: Support Fins

### Highlights

- **Support fins.** ForgeControl Slicer can hold overhangs up with thin walls that snap off, instead of normal supports. They are often quicker and use less filament. Turn on Support fins under Support, with normal supports off, and look at them in the preview. Slicing from your phone has them too. An overhang that is too shallow for a fin gets none, so check the preview.

## 0.1.0-alpha.82: The Right Size

### Changes and fixes

- **Fixed:** the slicer could be drawn far too big or too small after the screen's scale changed, for example on another monitor or in a remote session. It now follows the screen ForgeControl is on.
- **Fixed:** the slicer's top bar, nozzle boxes and nozzle material kept their old size when the scale changed.

## 0.1.0-alpha.81: Closes Cleanly

### Changes and fixes

- **Fixed:** ForgeControl Slicer could crash while it was closing. A timer that checks your presets and spools kept running after its panel was gone.

## 0.1.0-alpha.80: Ready for Everyone

### Highlights

- **Ready to slice from the start.** ForgeControl makes a slicer printer profile for each U1 that has none, and the slicer opens on it. Generic PLA, PETG and TPU are there until you have your own profiles. Your own printer profiles are never changed.
- **Open source.** ForgeControl is now under the GNU AGPL, version 3. ForgeControl Slicer's full source code comes with every release, and Settings has a Licenses button.
- **Every button in reach.** In a narrow window the tabs become icons and the buttons move to their own row, on the main window, the Library, the printer cards and the printer window.

### Changes and fixes

- The "To calibrate" note is gone from the cameras. The wizard is under Tools.
- Uninstalling asks separately about your settings and about what you made (presets, spools, calibrations and chats).
- Cameras stop on tabs that don't show them, and showing their picture takes less of the processor.
- In Make something, Make it lights up only when it can work, and the preview says what is missing.
- Error messages are in plain words.
- You can finish setup without a printer and add one later. Setup never ticks "clean setup" for you, and says so if the slicer couldn't be unpacked.
- **Fixed:** Converted projects and ones sent from a phone could start on 0.08 Extra Fine, the slowest profile. They now start on the one closest to the project's layer height.
- **Fixed:** Numbers with a decimal point were read wrong on PCs set to a language that uses a comma.

## 0.1.0-alpha.79: The Same Speed on Every Toolhead

### Changes and fixes

- **Fixed:** If you changed a speed for one nozzle only in the slicer, prints sliced by ForgeControl could run the other toolheads at the printer's top speed, for example top surfaces at 500 mm/s. They now keep the profile's normal speed.

## 0.1.0-alpha.78: The Right Base Settings

### Changes and fixes

- **Fixed:** Prints sliced by ForgeControl could fill gaps in a filament profile from another maker's base settings, for example a flow of 1.00 instead of 0.98. A profile now builds on its own maker's settings, as it does in the slicer's window.

## 0.1.0-alpha.77: Card Size Stays Put

### Changes and fixes

- **Fixed:** Closing Settings reset the printer cards to their default size if you had dragged them to your own. Settings now shows "Your own size (dragged)" and changes the size only when you pick another.

## 0.1.0-alpha.76: Fewer Freezes

### Highlights

- **A busy slicer no longer freezes ForgeControl.** With the slicer in its tab, ForgeControl's window stopped answering whenever the slicer did. Resizing and switching tabs now carry on without waiting for it.
- **Notes before a print.** ForgeControl tells you when a first layer is very thin for the nozzle, which may not stick, and when a big part is set to print without infill.

### Changes and fixes

- Slicing and 3D generation started by ForgeControl run at a lower priority, so its window and the cameras stay smooth.
- When the window does stop answering for a moment, the log says why.
- **Fixed:** "Couldn't read the tag: no tag read" after a read that worked. MultiACE can report a good read as failed, so ForgeControl now checks whether the tag it read is on the slot.
- **Fixed:** A camera reconnected for no reason after the PC had been busy.

## 0.1.0-alpha.75: Faster Color Pictures

### Highlights

- **Stands no longer print solid.** A color lithophane's stand came out solid in very thin layers, which added about 4 hours to a big one. It now gets ordinary walls and infill.
- **Color photos and color puzzles print much faster.** With a fine profile, a 120 × 213 mm color photo with its stand goes from about 13 hours to about 7½.

### Changes and fixes

- Color photos and color puzzles start and stop faster around their tiny dots and are no longer ironed, whatever your profile says. Ironing dragged each color into the ones beside it.
- Big color photos use slightly bigger dots, up to 0.8 mm. Small ones keep 0.6 mm.

## 0.1.0-alpha.74: Truer Colors in Lithophanes and Photos

### Highlights

- **Color lithophanes no longer come out dark and red.** The tool laid down far too much magenta and yellow. It now uses strengths based on published measurements of a cyan, magenta and yellow set with a light behind it.
- **Smoother skin tones.** Between two layers, a lithophane's color is blended in fine lines instead of changing in patches.
- **Sharper color photos and color puzzles.** Big pictures keep their fine dots. Before, the dots grew with the picture. A big color photo takes longer to print: about 7 hours instead of 5 at 120 × 213 mm.

### Changes and fixes

- Color lithophane: the see-through settings go in finer steps. If you set your own, check them against the new ones.
- Color photos: cyan and magenta dots sit beside each other more often than on top of each other, so there are fewer dark specks.
- Color puzzles: the color is laid over whole white pieces, so it can't fill the gaps between them.
- The printer's screen shows the actual picture for color photos, color lithophanes and color puzzles.
- **Fixed:** Parts joined into one object keep their order and stand on the plate, whichever one the slicer placed first.

## 0.1.0-alpha.73: Better Color Lithophanes, and Photos for Claude

### Highlights

- **Color lithophanes are smooth.** The first ones were built from small squares with speckled color, and the infill showed through when lit. The white is now one smooth surface with the photo's fine detail, like a plain lithophane, over soft-edged colors, and it prints solid.
- **Photos in the Claude panel.** Add up to six with the camera button, by pasting or by dropping them in. With one known length in the picture, Claude can measure other distances on the same flat surface, and says how sure it is.
- **Claude sees what it designs.** After each change it gets a picture of the model from four sides, and it can look closer.

### Changes and fixes

- A single picture sent to a 3D generator server always uses the small model, which kept closer to the picture in side-by-side tests.
- **Fixed:** Colors land in the right place on models made from a picture. They are painted from the angle the picture was taken at.
- **Fixed:** One color in light and shade counts as one filament on those models, and the back takes the color at the nearest edge.
- **Fixed:** Test for a 3D generator server checks the token too, and a missing token is no longer silent.

## 0.1.0-alpha.72: ForgeControl Slicer

### Highlights

- **A new name for the slicer.** Forge Slicer is now ForgeControl Slicer. Your presets, projects and settings stay as they are.
- **Printing to a Kobra S1.** Prints start on Anycubic Kobra printers with Rinkhals, from the slicer, the Library and Claude. This is still experimental: watch the first one.

### Changes and fixes

- Use the built-in Kobra preset or your own copy of it. With two Kobras of one model, put each one's address in its own preset, and Print picks the right one.
- Claude can print a file sliced for your Kobra, and sees it through the printer's own camera.
- A project from a newer slicer opens with one short note.
- **Fixed:** Files start on a Kobra wherever they are on the printer.
- **Fixed:** The Print button works with the built-in Anycubic presets.
- **Fixed:** The phone page shows a Kobra's camera.
- **Fixed:** Changing a printer's type or ports in Settings takes effect right away.

### Clean-up

- Small tweaks and tidying.

## 0.1.0-alpha.71: Picture in the Middle

### Highlights

- **Your picture gets the center spot.** A lithophane or photo made with a stand prints in the middle of the plate, with the stand and purge tower beside it.

### Changes and fixes

- **Fixed:** The picture itself is centered. Very large ones shift over just enough to leave room for the stand and tower.

### Clean-up

- Small tweaks and tidying.

## 0.1.0-alpha.70: Room to Read

### Highlights

- **Settings that fit.** In every Make something window, long options wrap onto a second line, and the settings get wider when you widen the window.
- **Set the split yourself.** Drag the gap between the settings and the picture to give either side more room.

### Changes and fixes

- **Fixed:** All the text beside the check boxes shows, at any window size.

### Clean-up

- Small tweaks and tidying.

## 0.1.0-alpha.69: Front and Center

### Highlights

- **Prints in the middle of the plate.** A lithophane or photo with its stand and purge tower is laid out as one group in the center of the bed.
- **The full size, stand included.** The Color lithophane and Color photo windows say how much taller the picture prints when it has a stand.

### Changes and fixes

- **Fixed:** Pictures made with a stand are centered on the plate.

### Clean-up

- Small tweaks and tidying.

## 0.1.0-alpha.68: Pictures That Stick

### Highlights

- **A first layer that grips the plate.** Color lithophanes, color photos, color photo puzzles and filament paintings now start with a 0.2 mm first layer. The layers above stay as thin as you choose.
- **One white sheet under a color lithophane.** The colors print on top of it, so no small patches of color have to hold on to the plate.

### Changes and fixes

- **Fixed:** Thin-layer pictures stick to the plate better.

### Clean-up

- Small tweaks and tidying.

## 0.1.0-alpha.67: Light Up Your Lithophanes

### Highlights

- **A light frame for lithophanes.** In Lithophane or Color lithophane, set What to make to a light frame: a picture frame made to your photo, with room behind it for a USB LED board. Set your board's size with two sliders.
- **Nozzle type remembered per printer.** The Slicer tab keeps High Flow or Standard for each printer. Set each printer once.

### Changes and fixes

- **Fixed:** Color lithophanes slice reliably with any photo, stand included.
- **Changed:** Big light frames can be made in two prints, the front and then the back.

### Clean-up

- Small tweaks and tidying.

## 0.1.0-alpha.66: Bigger Color Photos

### Highlights

- **Bigger color lithophanes and color photos.** Large panels now share one plate with their stand and the purge tower.
- **Nothing left out unsaid.** If a piece doesn't fit on the plate with the rest, the window names it before you print.

### Changes and fixes

- **Fixed:** Large color lithophanes slice reliably.
- **Fixed:** The stand is part of the print for large panels too.

### Clean-up

- Small tweaks and tidying.

## 0.1.0-alpha.65: Write a Tag Once

### Highlights

- **Write a tag once.** When a tag has no room for the type, such as Plus 2.0, Write to tag saves it in the slot for
  you and says so.
- **Hide Needs attention.** The bar at the top has an X to hide what's there. Anything new still shows.
- **Wait for the eject.** While filament is being ejected, the printer's card, the slot window and the phone page
  remind you not to put new spools in yet.

### Changes and fixes

- Picking PLA+ or PLA+ 2.0 replaces the type that was there.
- Reading a tag with no type keeps the type shown when it's the same filament.
- **Fixed:** Saving a slot after changing its spool leaves the last spool's record as it was.

### Clean-up

- Small tweaks and tidying.

## 0.1.0-alpha.64: PLA+ in the Material List

### Highlights

- **PLA+ and PLA+ 2.0.** Both are now in the Material list when you set what's in a slot, on the PC and on the phone
  page. The printer keeps them as PLA, with Plus or Plus 2.0 as the type.

### Changes and fixes

- **Presets with PLA+ in their name.** Picking one under This spool is now fills in Plus or Plus 2.0 as the type.

### Clean-up

- Small tweaks and tidying.

## 0.1.0-alpha.63: Your Photos in Color

### Highlights

- **Your photo as a jigsaw puzzle.** The Jigsaw puzzle maker now cuts your photo into pieces, in full color or in black
  and white. Hold the black and white one up to a light to see the photo.
- **Color photo.** A photo in full color on a flat panel, from white, cyan, magenta and yellow. Find it in Make
  something → Photos.
- **Color lithophane.** A photo in full color that glows with a light behind it, also in Make something → Photos.
- **Landscape or portrait.** Every photo panel and puzzle takes the photo's shape, you can turn the photo, and the
  stand is made to fit.

### Changes and fixes

- The lithophane's size is now its longest side, and a tall panel gets a deeper slot in its stand.
- The plain jigsaw puzzle with words on top is still there: pick No photo.
- **Fixed:** Make it works reliably in the filament painting window.

### Clean-up

- More tests for photos in color and for puzzle pieces that come apart.

## 0.1.0-alpha.62: Turn Your Model in the Preview

### Highlights

- **Turn the preview with your mouse.** In the Make something windows, drag the model to turn it, scroll to zoom
  and double-click to put it back.
- **Handles shown on a drawer.** The drawer handle maker shows each handle fitted on a drawer front, the way it will
  look, not lying the way it prints.
- **A better bolted bar on blocks.** Each block now curves down to the bar in one smooth sweep, and the screw head sits
  on a flat landing cut into the curve.

### Changes and fixes

- Model previews look smoother and cleaner, with soft shading and crisp edges.
- The cup pull's hood is a smooth round dome.

### Clean-up

- More tests for the fitted preview and the handle shapes.

## 0.1.0-alpha.61: Eleven More Drawer Handles

### Highlights

- **Eleven more drawer handles, 28 in all.** New pulls: wave, ribbed, bamboo and a hexagon bar with pointed ends.
  New knobs: hexagon, square, star, flower, heart and teardrop. Find them in Make something → Organizing → Drawer handle.
- **A bar on blocks that bolts through.** Machine screws go in from the front and nuts hold them inside the drawer.
  Each foot rises above the bar and is scooped down to a flat seat, so a screwdriver reaches the screw. The maker
  tells you how long the screws should be.

### Changes and fixes

- The drawer handle maker's notes say which screws each style needs.

### Clean-up

- More tests, including checks on every new handle's size, screw holes and overhangs.

## 0.1.0-alpha.60: Drawer Handles, and LED Lights on a Smart Plug

### Highlights

- **Drawer handles.** Make something → Organizing has a drawer handle maker with 17 styles: staple, modern slanted
  legs, arched, bar on blocks, finger grip, tapered, dotted, a label pull that holds a card, a 1930s cup pull, round,
  square and bow bars, and domed, ridged, T-bar, paw-print and brick knobs. Set your holes' spacing and M3 or M4
  screws. None needs supports, and most pulls print on their side so they're strong where you pull.
- **LED lights on a smart plug.** Put a Shelly plug's address on a printer's new Smart plug tab, and lights plugged
  into it switch on and off with the printer's chamber light.

### Changes and fixes

- **Fixed:** the slicer could open its first-run setup at every start and close for updates without waiting. Your
  printers' profiles come back by themselves the next time it starts.
- An update now only warns about lost work in the slicer when there really was unsaved work.
- On a laptop, the Smart plug tab shows the server's plug; only the server switches it.

### Clean-up

- More tests, including a check that no handle overhangs too far to print without supports.

## 0.1.0-alpha.59: A Roomier Tools Tab, and a Leaning Lithophane

### Highlights

- **A roomier Tools tab.** The tools stretch across the top, and everything you can make is right below them on the
  same tab, grouped side by side on a wide screen.
- **Bigger lithophanes with a holder.** A wide picture and its holder now share a plate, the holder turned to fit
  beside it. For one too big even then, tick **Just the holder** to make the holder on its own.
- **A lean for the picture.** The holder tilts the picture back a little, so it isn't bolt upright.

### Changes and fixes

- **Fixed:** Open in Forge Slicer and colour parts now close the make windows too.

### Clean-up

- More tests for the Tools layout and the holder.

## 0.1.0-alpha.58: A Holder for Lithophanes, and Tidier Tools

### Highlights

- **A lithophane holder.** Tick the holder in Lithophane for a base the picture slides into, with a shelf behind it for
  an LED tea light.
- **Tools as tiles.** Each tool on the Tools tab is one tile: click anywhere on it to open it.
- **Make something as tiles.** Each thing to make is one tile with its picture: click it to open it.

### Changes and fixes

- Once a make is sent to the printer, its windows close and the Printers tab shows it printing.
- The Tools tab lists only a test that has printed and waits for your result.

### Clean-up

- More tests for the lithophane holder and the Tools layout.

## 0.1.0-alpha.57: Print Options, Ratings and a Picture to Share

### Highlights

- **Print options.** The print window has bed levelling, flow calibration and time-lapse for a U1: as the printer is
  set, on or off, remembered for each printer.
- **The printer's own preferences.** A Print preferences tab in the printer's window: light off when done, tangle
  detection, and using another spool when one runs out.
- **Rate your prints.** Give a finished print 1 to 5 stars and a short note, and sort the Library by rating.
- **A picture to share.** Make one picture of a print with its photo, name, printer, time, filament and colours, then
  copy or save it.
- **Keep or Don't keep on every PC.** Your other PCs now ask too after a good Library print, on the printer's card.

### Clean-up

- More tests for print options, ratings and keeping a print's settings.

## 0.1.0-alpha.56: Keep the Settings That Printed Well

### Highlights

- **Keep or Don't keep.** When a Library print finishes well, its printer's card asks whether to keep the settings it
  printed with. A failed or cancelled print never asks.
- **One click to print it again.** A Library project with kept settings opens the print window with them, where you pick
  the printer. Right-click → Open in Forge Slicer to change them.
- **New projects open in the slicer.** A project without kept settings opens only in Forge Slicer, never the print window.

### Changes and fixes

- More room for the slicer: the bed reminder and the Needs attention line no longer sit above it.
- A project that's printing, or has nothing the slicer can open, says why at the bottom of the Library.

### Clean-up

- More tests for keeping a print's settings.

## 0.1.0-alpha.55: Print Means Print, and Eleven New Things to Make

### Highlights

- **Print means print.** Print in the Slicer tab now just prints on the printer picked in the slicer. It only stops to
  ask when the printer is busy or a toolhead is empty or holds another material.
- **Print again, your way.** A Library project you've printed before opens the print window, where you pick the
  printer. One you haven't printed yet opens in the slicer.
- **Your bed, not the designer's.** Prints use the bed type picked in the slicer for that printer, or Textured PEI.
- **Forge Slicer on OrcaSlicer 2.5.4.** It opens on Prepare, never asks you to download another slicer, and an update
  now waits while it has unsaved work, including changed settings.
- **Skip a part.** Stop printing one object of a running print, from the printer card, the phone, or by asking Claude.
- **Eleven new things to make,** under Tools → Make something, now grouped by kind: Gridfinity bins and baseplates,
  drawer trays, QR code signs, city maps, terrain maps from real heights, filament paintings from a photo, jigsaw
  puzzles, screw-top jars, bolts and nuts, gears, and spool helpers.
- **Anycubic Kobra printers (experimental).** The README and Help now say how to add a Kobra running Rinkhals, and what
  works on it.

### Changes and fixes

- Make something's cards show pictures of the real models.
- Make something and projects converted from the phone now slice for the real nozzle on each toolhead.
- Converting a project never stops for a model that's too big: it's marked on the card, and the other plates are kept.
- Split to fit and the flip print are switched off for now.
- The cookie cutter has no name tab any more.
- **Fixed:** A model made of parts far apart could stop slicing.
- **Fixed:** The heart cookie cutter had a small spur inside it.

### Clean-up

- Tidier code behind Make something, lighter terrain and painting models, and more tests.

## 0.1.0-alpha.54: Split Painted Models by Color

### Highlights

- **Split by colour.** The Convert window can now cut a painted model into parts of one color, each on a plate of its
  own color, so it prints with far less waste. Pegs join the parts where there is room, and the rest are glued.
- **See it before you use it.** Pictures show the model put together and the parts laid flat. Use the parts, or keep the
  model painted. A big model can take up to about 15 minutes.
- **Ask Claude to split one.** Claude can now split a painted 3MF as well as a model made from a picture.

### Changes and fixes

- The split works on one closed, painted model of up to 2 million triangles, and makes up to 24 parts. It tells you when
  small details had to change color.
- **Fixed:** Splitting a model made from a picture keeps the whole model, including shapes that lean to one side.
- **Fixed:** Very small or thin color details no longer stop a split.

### Clean-up

- Faster color splitting, and more tests for it.

## 0.1.0-alpha.53: Kobra Filament Slots and Safer Prints

### Highlights

- **The ACE on a Kobra's card.** An Anycubic Kobra's card now shows the filament in every ACE slot, with its material,
  color and brand, the nozzle it has, and the printer's own message when something is wrong.
- **Checks before a Kobra prints.** ForgeControl checks that the slot a print uses has filament of the right material,
  and refuses a file made for another printer model or another nozzle, or one with more than one color. Color prints
  on a Kobra come later.
- **Slice for a Kobra.** Forge Slicer now includes Anycubic's printer, filament and print profiles. The Kobra S1 has
  one for the 0.4 nozzle.

### Changes and fixes

- A hardened steel nozzle is shown as HS next to its size.
- The printer report now includes the printer's model.

### Clean-up

- Code clean-up and more tests for Kobra printers.

## 0.1.0-alpha.52: Anycubic Kobra Printers, First Steps

### Highlights

- **Anycubic Kobra printers.** In ⚙ Settings → Printers & Library, a printer can now be an Anycubic Kobra running Rinkhals as
  well as a Snapmaker U1 with MultiACE. A Kobra shows on its card with its status, temperatures and camera, and can
  print single-colour plates for now. Colour prints with the ACE come next.
- **Save a printer report.** The printer window can save one text file of what the printer reports, without its
  address, serial numbers or passwords, to help get a new printer working.

### Changes and fixes

- Features a printer doesn't have are hidden on its card and in its windows, instead of failing when used.

### Clean-up

- Code clean-up and more tests for printer types and the printer report.

## 0.1.0-alpha.51: Mixed Nozzles and Flip Prints

### Highlights

- **Each head's nozzle.** The printer card and the slot window show each toolhead's nozzle (0.4, 0.4 HF, 0.8) as the
  printer reports it. A print sliced for a different nozzle on a head it uses is refused with a plain reason, and a
  filament is never moved to a head with a different nozzle.
- **Fine detail on the 0.2.** When a printer has a smaller nozzle on one head, the Print window can send a filament to
  it as the fine detail: the 0.4 prints the model and the 0.2 prints the words or detail, with thin layers only where
  the detail is. The window says what it costs in time.
- **Words in their own colour.** The modeller can make words on a model as a part of their own, on a second filament.
- **Print it, then flip it.** For words on the front of a model, the modeller can print the model upright with two
  small stops, pause, and ask you to lay it on its back between the stops. After you press Resume it prints the words
  on top: one head swap instead of one per layer.

### Changes and fixes

- Re-slicing and calibration tests now use each head's real nozzle size.
- A print sliced for a Standard nozzle may run on a High Flow nozzle of the same size, with a note.

### Clean-up

- Code clean-up and more tests for nozzles, fine detail and flip prints.

## 0.1.0-alpha.50: More from MultiACE and a Nutcracker Kit

### Highlights

- **Send to MultiACE.** The Print window can send a plate to MultiACE's own preflight instead of printing it. MultiACE's
  page opens with the file, works out which spool goes on which toolhead (swapping spools when a print has more colours
  than heads), and you print from there.
- **When it's done.** Pick what happens to the filament when a print finishes: leave it in, unload the toolheads, or
  eject every spool. Locked spools stay put.
- **Lock a spool against eject.** A slot's window has a lock, so a spool you always keep loaded stays in when you eject
  all. Locked slots show a 🔒 on the card.
- **MultiACE settings.** The printer window has a MultiACE tab with its switches: air print detection, Quad Replenish,
  stock replenish, spaghetti detection, objects on the bed and light off when done.
- **A nutcracker kit for Claude.** Ask Claude for a nutcracker and it builds a printable kit in parts, one colour each,
  that plugs together: pick the hat, the beard, what it holds and more.

### Changes and fixes

- **Fixed:** models made from a photo or a mesh now come out at exactly the size asked for.
- Words added to a model now always build as one solid piece.

### Clean-up

- Code clean-up and more tests for MultiACE updates, the after-print step and the kit.

## 0.1.0-alpha.49: MultiACE Updates from Your Phone

### Highlights

- **Update MultiACE from your phone.** Each printer on the phone and iPad page shows when a newer MultiACE is out.
  Tap **Update firmware**, confirm, and the printer installs the newest firmware and restarts by itself, just like the
  button on the PC.

### Changes and fixes

- The printer's card on the phone shows the update while it runs, and which MultiACE it has once it's back.

### Clean-up

- Code clean-up: the PC and the phone share the same install steps.

## 0.1.0-alpha.48: One-Click MultiACE Updates

### Highlights

- **MultiACE updates in one click.** When a newer MultiACE is out, the printer card offers it. Click it, check the
  firmware link it found, and press Install: the printer downloads the newest firmware with MultiACE built in,
  installs it and restarts by itself, just like the printer's own Firmware Config page. No persistent updates needed.

### Changes and fixes

- The card notices a new MultiACE as soon as its firmware is out, and says which version came back after the
  restart.
- When Claude builds from a downloaded model with a big hole in it, it now tells you the hole is closed with a flat
  lid and roughly how wide it is.
- **Fixed:** Claude now only opens models that really live in its designs folder or the Library, shortcuts included.

### Clean-up

- Code clean-up: the old MultiACE install steps are gone.

## 0.1.0-alpha.47: Smoother Updates and Tidier Files

### Highlights

- **Updates don't get stuck on the slicer.** When an update closes ForgeControl, the slicer no longer holds it up
  with its "unsaved changes" question. If it had to be closed, the Slicer tab says so the next time it opens.
- **Models from pictures get their sides right.** Claude can draw a figure from the back, the left and the right, and
  each side of the model is painted from the picture that sees it best.

### Changes and fixes

- **Fixed:** a one-colour model Claude sliced for another toolhead was saved in the Library as printing from the
  first one.
- **Fixed:** the list of used-up spools and the filament prices can no longer be lost if the PC stops suddenly.
- The slicer's own log files are cleared out after a week, so they no longer fill the disk.

### Clean-up

- Code clean-up: the round part's flat join is checked by a test.

## 0.1.0-alpha.46: Slice from Your Phone

### Highlights

- **Slice from the phone and iPad page.** A new **Slice** tab slices on the server. Send a model or project from
  the phone (STL, 3MF, OBJ or STEP), or pick one from the Library.
- **Pick the printer, profile and colours.** Each colour goes to a toolhead, with the loaded filament picked for you.
  Supports, infill, walls and brim can be changed for this slice without touching the profile.
- **Save it to the Library.** See each plate with its time and filament, then save it as a new project or add the
  plates to the project it came from, ready to print.

### Changes and fixes

- **Fixed:** a model sliced by Claude in PETG could fail because it went on the Cool Plate. It now uses a plate the
  filament suits.
- **Fixed:** updating ForgeControl no longer leaves Forge Slicer running in the background, and the slicer closes
  with ForgeControl.

### Clean-up

- Code clean-up: the slicing settings are shared by the phone page and Claude.

## 0.1.0-alpha.45: Claude on Your Phone

### Highlights

- **Claude on the phone and iPad page.** A new **Claude** tab chats with Claude on the server, apart from the PC's
  Claude panel. Ask about your printers, prints and models from anywhere.
- **Send photos.** Tap 📷 to add up to four photos, for example a print that went wrong. They're made smaller on the
  phone first and kept on the server, so Claude can use them too.
- **It asks first.** When Claude wants to do something to a printer, an **Allow** / **Deny** card shows on the page.

### Changes and fixes

- **Stop** interrupts Claude, and **New chat** (tap twice) starts again. The chat is kept when ForgeControl restarts.

### Clean-up

- Code clean-up: the Claude panel and the phone page share their wording.

## 0.1.0-alpha.44: Your Printers on the iPad

### Highlights

- **More on the phone and iPad page.** Pick a print profile when you print from the Library, and manage the queue:
  move a plate up or down, send it to another printer, start it (tap again to say the bed is clear) or remove it.
- **Filament from the phone.** Tap a toolhead on a printer card to set what's in its ACE slot (material, brand, type
  and colour), load it, unload it, or unload every toolhead. Load and unload wait until the print is finished.
- **Save finished prints from the phone.** A finished print shows **Save to Library** (or **Add to its history** for
  a reprint) and **Don't save**, just like the printer card.
- **A wide layout for the iPad.** Printers and finished prints sit two across, the Library shows more pictures per
  row, and the print screen puts the picture beside the printer and profile.

### Changes and fixes

- **Fixed:** the MultiACE update button could turn on persistent updates but not restart the printer. It now restarts
  it through MultiACE, checks that it really did, and tells you to switch it off and on when it can't.
- **The Filament window and the phone page share the same steps** for saving a slot and loading or unloading.

### Clean-up

- Code clean-up: filament slots and the phone page.

## 0.1.0-alpha.43: Pick Your Print Profile

### Highlights

- **Pick a print profile when you print.** The print window has a **Print profile** list: print as sliced, or pick
  another of your profiles (Draft now, 0.20 mm quality later) and the plate is re-sliced with it for that print. The
  Library keeps the plate as it was, and a plate added to the queue keeps the profile you picked.
- **Add to queue from the Slicer tab works on every PC.** On a client, Print in the Slicer tab puts the plate in the
  server's Library and opens the print window there, so Print and Add to queue go to the server's queue.

### Changes and fixes

- **A Close button** at the bottom of the filament card (Esc closes it too).
- **Fixed:** clicking Print in the slicer twice could add the plate to the Library a second time and open the print
  window over the print that had just started.
- **Plates queued on a client before this update** are pointed out when it starts, so you can print them again.

### Clean-up

- Code clean-up: printing and the queue.

## 0.1.0-alpha.42: MultiACE Updates That Stick

### Highlights

- **MultiACE updates now last.** A printer only keeps an update across a restart when it has persistent updates on.
  When they're off, the MultiACE update button on the printer card offers to turn them on and restart the printer
  first; once it's back, click the button again to install.

### Changes and fixes

- **Fixed:** a MultiACE update could install and then disappear at the next restart.
- **The button's tip says** when a printer has persistent updates off, and Help explains it.

### Clean-up

- Code clean-up: MultiACE update checks.

## 0.1.0-alpha.41: Print Means Print

### Highlights

- **Print in the Slicer tab prints straight away.** When the plate is sliced for one of your printers and its loaded
  filaments match, Print sends it to that printer without opening the print window.

### Changes and fixes

- **A bar above the slicer** reminds you to clear the bed first and shows the plate being sent.
- **The print window still opens when it's needed:** a different printer, filaments that don't match, or a plate
  changed since it was sliced. If a direct print fails, the bar offers the print window.

### Clean-up

- Code clean-up: Help for the Slicer tab describes the new Print.

## 0.1.0-alpha.40: Colour Parts, Your Spools

### Highlights

- **Colour parts take the photo's colours.** Each colour in the picture becomes its own part, shown in that colour, like
  a multi-colour project you download. You don't need the right spools loaded to make it.
- **Pick a spool for each colour when you print.** **Choose spools and print…** puts the figure in your Library and opens
  the print window, where you match each colour to a loaded spool. In Forge Slicer you can also put parts on one
  filament and paint them by hand.

### Changes and fixes

- **Fixed:** every colour part printed in the first filament.
- **The preview shows the colour parts** after the model is made, and the printer's screen shows them in their colours.
- **Most colours goes up to 4**, one for each toolhead.

### Clean-up

- Code clean-up: shorter labels in Photo to model.
## 0.1.0-alpha.39: Figures in Colour

### Highlights

- **Print a figure in colour, with no painting.** In Photo to model, tick **Print in colour parts**. The model is split
  into single-colour parts, each printed with its own toolhead, all on one plate.
- **Parts peg together.** Big joins get keyed pegs, so each part only fits one way. Small details like eyes and noses
  print as inserts that press into pockets.

### Changes and fixes

- **Colour parts start at 100 mm tall**, so every join is big enough for a peg. The answer says the height at which
  every join gets one, and which joins need a dab of glue.
- **Small stray colour patches are left out**, so a figure doesn't get tiny parts that are hard to print.

### Clean-up

- Code clean-up: small tidy-ups in the modeller.
## 0.1.0-alpha.38: Figures From the Server

### Highlights

- **Photo to model can run on a server.** In ⚙ Settings → Claude → 3D generator, choose **Server**, give its address
  and token, and press **Test**. A server with a bigger graphics card uses the full model, which makes far more detailed
  figures. If the server can't do it, this PC makes the model and says so.
- **More than one photo.** Photo to model has optional Back, Left and Right pictures. With a server, they all shape the
  model.
- **Supports come off a figure more easily.** They sit a little further from the model, so thin legs and tails don't
  snap when you take them off.
- **Claude can build kits.** Claude's modeller joins big parts with loose connectors (with a spare), sets colored
  pieces like eyes and buttons into pockets, and lays every part down the way it prints best.

### Changes and fixes

- **A figure made from a photo can stand on a base** with its name cut into the front, held by a peg in a foot.
- **Colors from a photo stay where the photo saw them.** The sides and back of a model no longer get stray patches.
- **A part with a flat joining face prints on it**, so the seam is hidden on the plate.

### Clean-up

- Code clean-up: the release script shows git's messages instead of stopping on them.
## 0.1.0-alpha.37: Prints That Stand Up

### Highlights

- **Make something has its own window.** Tools → **Open Make something…** shows each make with a picture and a line
  about it. Pick one and its window opens.
- **A model made from a photo prints with supports.** Parts that hang out in the air get tree supports, and the window
  says whether the model needs them.
- **A lithophane stays standing.** It has a foot on both sides that grows with its height, and a wider brim. A tall
  panel gets a warning, and **Lay flat** prints it lying down so it can't fall over. The "light picture" is now called
  a lithophane.
- **Claude can build a model in parts.** Claude's modeller makes pieces that join with pegs and lie flat to print. It
  can also start from any STL, 3MF or OBJ in your Library: resize it, hollow it, carve it or add to it.

### Changes and fixes

- **Each make starts on a sensible layer height.** A lithophane opens on 0.12 mm and the other makes on 0.20 mm. The
  window then remembers what you picked last time.
- **The Make window shows what your filament still needs.** A line under the filament lists the steps it hasn't been
  calibrated for, with a **Calibrate it** link.
- **Fixed:** makes slice for the build plate your filament is set up for.
- **Claude can paint a model's back.** It draws the model from behind too, so the back gets its own details and colors.
- **Merging a duplicate brings its model files.** The project you keep can still be opened in Forge Slicer and printed
  again.
- **Words on a slope stay neat.** They no longer stand up as tall blocks on the low side.
- **The calibration wizard shows kept values.** A value you kept with Mark done gets a dash instead of a tick, and a
  preset with kept values is "set up", not "calibrated".
- **The camera's gap count covers only the time you watched.**

### Clean-up

- Code clean-up: Claude's modeller is faster on big models, and the model reader caches less memory.

## 0.1.0-alpha.36: Sharper and Smoother

### Highlights

- **No prints are lost when you tidy duplicates.** Each copy in **Duplicates…** now offers **Merge into #N**: its prints
  and plates move into the project you keep, then the copy goes. Every row has **Delete** too, so you can keep the newer
  one.
- **Words reach a curved surface.** Words on a model now follow the surface under them, so they touch a slope or a dome
  all along instead of hanging in the air.
- **A model is checked against your printer.** Photo to model and resize read the printer's bed, and say the largest size
  that fits instead of failing later in the slicer.
- **The camera says how steady it was.** A camera window counts the video gaps since the feed started and shows the
  longest one: "No gaps in 2 h 14 min".
- **Backups tidy themselves.** The 3 newest full backups stay with their change copies, and older ones are removed after
  a good backup, so the folder no longer grows for ever. A backup also waits while a gcode is coming in.

### Changes and fixes

- **The printer card tells kept from tested.** It says "5 of 7 tested, 2 kept", so a filament with nothing printed no
  longer looks fully calibrated.
- **A sharp point keeps its wall.** The cutter's wall is the thickness you ask for all the way round, star points and the
  heart's notch included.
- **The light picture is smoother.** A big photo is averaged to one colour per cell, so noise no longer prints as a grainy
  surface.
- **The bottom of a light picture shows.** Without a frame, the picture starts above the foot instead of behind it.
- **Phone photos come out upright.** The picture is turned the way the phone's note asks, so a portrait is not on its side.
- **A padded STL opens.** A file with a few extra bytes at the end is read as the binary STL it is.
- **No backup nag with backups off.** With the daily backup off and none made, the bar says nothing.

### Clean-up

- Code clean-up: one way to read a picture, one way to move an outline, and a release check that runs before the build.

## 0.1.0-alpha.35: More Things to Make

### Highlights

- **Five new things to make.** Tools → Make something has **Keyring…**, **Cookie cutter…**, **Words on a model…**,
  **Light picture…** and **Photo to model…**. Each opens its own window with a picture of what you will print, and
  **Make it** lays it out and slices it as the other makes do.
- **A keyring or a cookie cutter in a moment.** The keyring is a rounded tag with raised words and a loop at the top.
  The cutter is round, heart or star, with a lip to press and an optional name on a tab outside the cutting line, so
  the dough is not marked.
- **Words on one of your models.** Pick a binary STL, set its height and where the words go (top or front), and type
  the words. They stand out from the model by 0.4 to 3 mm. The file on disk does not change: the window makes a copy.
- **A photo as a panel for the light.** Pick a photo and its width. Dark parts print thick and light parts thin, with
  a 4 mm frame, a foot and a brim, so the panel stands in front of a lamp. Solid, so only the picture shades it.
- **A model made from a photo, with versions.** The local 3D generator turns one photo into a model. Name the whole
  thing with a change ("a fox toy, with bigger ears") and the window makes a new picture from the last one, then a new
  model. The earlier versions stay in the Version list, with their files on disk.
- **The Library backs itself up.** ⚙ Settings → Printers & Library has **Back up by itself**: every day (the default),
  every week, or off. The first one starts within 10 minutes and the next only once a print is not saving. The window
  says when the last backup ran and how it went, and a failure is tried again after an hour.
- **One line for what needs you.** A bar above the tabs says **Needs attention**, with a button for each thing: a printer
  that went offline, a finished print to save, a low spool, a failed or old backup, or a Library disk with little room.
  It is hidden when all is well.

### Changes and fixes

- **A backup folder can hold more than one Library.** A backup made from another Library no longer counts as the last
  one.
- **Stats opens straight away when a printer is slow to answer.** It gives a printer 2 seconds after start instead of
  15, and loads again by itself when the printer comes back.
- **The cutter prints from its lip.** The lip and the name tab are on the bed, so neither prints in the air; turn the
  cutter over to press it.

### Clean-up

- Code clean-up: one backup path is used by the button and the timer, the makes share the name plate's mesh and
  raised-text code, and a failure that used to say nothing (a preset, a cover, a settings file) now writes a log line.

## 0.1.0-alpha.34: The Size You Ask For

### Highlights

- **A model made from a picture is the height you ask for.** Claude scales it to that height after it makes the model,
  so a 60 mm fox stands 60 mm tall on the plate.

### Changes and fixes

- **A resized model gets a safe name.** A source name with a space or other odd character gives a clean file name, and
  the new file gets its own notes with the new height. If the name is the same as the source, the new file gets " 2".
- **The picture's colours keep the model's shape.** Claude fits them to the model's height and centre, so a narrow
  model no longer takes the colours of a wide picture.
- **A try that fails no longer stops the other tries.** Claude tidies the failed try, notes it, and keeps the best
  model that worked.

### Clean-up

- Code clean-up: the live picture test puts the printer profile back as it was and says when it times out.

## 0.1.0-alpha.33: Another Size in a Moment

### Highlights

- **Ask for another size and get it in a moment.** Claude scales a model it already made, so the same shape comes
  back bigger or smaller without running the 3D AI again.
- **A hard subject gets two or three tries.** Claude can make the model from two or three seeds and keeps the one whose
  front view matches the picture's outline best.

### Changes and fixes

- **A resized model stands on the same flat base.** The base grows or shrinks with it, and the colours are painted
  again from the same picture.
- **A model with a space in its name can be resized.**

### Clean-up

- Code clean-up: the picture, paint and project steps sit in one place, shared by both model tools.

## 0.1.0-alpha.32: A Closed Base and Truer Colours

### Highlights

- **A model made from a picture stands on a closed, flat base.** The bottom is cut flat and sealed, so the slicer and
  the printer see one solid model, with no open edge along the bottom.
- **The picture's colours come out as they are.** White fur stays white, shade is not taken for a new colour, and a
  small bright patch keeps a filament of its own instead of being lost in the big colour.
- **The picture prompt reads as plain English.** It asks for one subject, with its own colours and style.

### Changes and fixes

- **A picture model is watertight.** The flat base is cut and sealed in ForgeControl's own code, so it no longer needs
  an extra Python package that the generator's setup does not install.
- **Two shades of one colour print as one filament.** A group that covers little of the picture, or looks like a colour
  already kept, joins that colour; two whites keep the lighter one.

### Clean-up

- Code clean-up: the picture prompt's wording lives in one place, and Python cache files stay out of the repository.

## 0.1.0-alpha.31: One Full Copy, Then the Changes

### Highlights

- **Back up once in full, then only the changes.** The first **Back up now** copies every project. Each later one
  copies only what changed, was added or was deleted since the last copy, so it is quick and takes little room.
  **Full backup** starts a new full copy whenever you want one.
- **Restore from any copy.** Each change copy names the full copy it belongs to and the change before it. **Restore…**
  reads that chain, so you can still restore one plate, some projects, or everything from any copy.

### Changes and fixes

- **A copy made by 0.1.0-alpha.30 has no file list.** The first **Back up now** after this version makes a full copy
  again, so nothing is left out of a restore.

### Clean-up

- Code clean-up: one backup format holds both kinds of copy, and the copy list and its file names follow it.

## 0.1.0-alpha.30: Library Backups and Copies

### Highlights

- **Back up your Library to a folder you pick.** One zip holds every project: its notes, pictures, model files and
  gcode. ⚙ Settings, Printers & Library has the folder, **Back up now**, and the result of the last copy.
- **Restore one plate, some projects, or everything.** **Restore…** lists your backups and shows each one's projects
  and plates. Restored projects get new numbers, so nothing already in your Library is replaced, and the Library is
  copied first, so a restore can be undone.
- **Find copies of a project.** **Duplicates…** lists projects made from the same file and keeps the oldest of each
  group. A copy you don't want goes to the Recycle Bin from there.

### Changes and fixes

- **A second print of the same file from the Slicer tab goes into its Library project.** The tab noted the file in
  memory only, so a print after a restart made a second project. A project now notes its file by its contents, and a
  print looks for it first.
- **A kept step says "kept".** Mark done keeps the value the preset has; the step list now says "kept" instead of a
  tick, so a kept value is not taken for a tested one.

### Clean-up

- Code clean-up: the Slicer tab, the backups and the copy finder use one rule for "the same file", and
  `tools\mask-screenshot.ps1` covers the IP addresses in a picture for the README.

## 0.1.0-alpha.29: Clearer Printer Messages

### Changes and fixes

- **A printer message says what to check.** When a printer does not answer, ForgeControl says to check that it is on
  and on the same network. A printer on your network needs no Tailscale, so that word is gone from the printer
  messages and from the printer setup.

### Clean-up

- Code clean-up: the setup guide, the printer list and Diagnostics say the same thing about a printer's address.

## 0.1.0-alpha.28: Updates From GitHub

### Highlights

- **Updates come from GitHub.** ForgeControl and ForgeControl Server check the ForgeControl releases on GitHub once a
  day and offer the newest version. The download link is there too.
- **The download link is the newest release.** The Install section has it.

### Changes and fixes

- **An update is still checked before it installs.** It must come from the ForgeControl release key and match its
  checksum, or it is not installed.
- **Only a whole release is offered.** One that is missing a file is left out, and the newest version wins, not the
  one posted last.

### Clean-up

- Code clean-up: the update code reads one source, so the handling of a feed that moves and the old address are gone,
  and the README now says what the app does for the people who use it, not how it is released.

## 0.1.0-alpha.27: The Wizard as a Pane, and One-Click Prints

### Highlights

- **The calibration wizard is a pane in the main window.** It sits on the right, with the Slicer tab beside it, and
  the Claude panel takes its place when you ask something. No floating window over the slicer, and no fold-up
  button.
- **A test prints as soon as its checks pass.** **Use this test** and **Make the test** are now **Use this test and
  print** and **Make and print**: one click, and the print starts when the printer, the filament and the file are
  right. A check that fails says which one, and keeps the Print button.
- **See the change before you save it.** Pick a block and the wizard shows what the preset has now and what it will
  become: "Preset now 230 °C → 235 °C (first layer 240 °C → 245 °C)". The choice the preset already holds is marked
  "now in the preset".
- **The temperature tower has six blocks.** 25 °C at 5 °C apart instead of five: with five, the best block is often
  the last one tried, and the test only says "cooler".

### Changes and fixes

- **Clear the bed before you click.** The bed reminder is in the step text, above the button, because the print now
  starts by itself.
- **A card's grip follows the pointer on every card.** Dragging the second or third card in a row no longer moves
  faster than the mouse.
- **A test print is found even when the printer's clock is a little behind.** The history check allows two minutes
  of slack between the printer's clock and the PC's.
- **A narrow wizard pane never clips its buttons.** The footer wraps to a second row when it needs to.
- **An update that stops halfway says so.** A slow update no longer gives up at ten minutes; one that stalls for a
  minute stops with a message, and old setups no longer pile up in the temp folder.

### Clean-up

- Code clean-up: the wizard pane and its layout are simpler, one path closes it, the duplicated checks around the
  automatic print are gone, and the wizard's own wording was brought in line with one-click prints.

## 0.1.0-alpha.26: Cards You Can Size, and a Banner That Goes Away

- **Make the printer cards any width.** Drag a card's right side or its bottom-right corner: every printer card takes
  that width, and as many as fit share a row, so three printers can sit side by side. The camera and the tiles shrink
  with the card. The width is kept when ForgeControl starts again.
- **A saved fine flow counts on your other PCs.** A fine-flow result leaves a note of its own in the preset, so a PC
  with the synced preset does not ask for that step again. Fine flow also no longer shows as done the moment flow is
  saved, and marking it done no longer ticks flow.
- **The Save to Library banner goes away when the print is saved.** Before, a file still open in the print's staged
  copy could stop the copy being deleted, and the card kept asking about a print that was already in the Library. A
  gcode download that ended after the save could also bring the banner back. Both are fixed.

## 0.1.0-alpha.25: Cards You Can Size, and Two More Wizard Steps

- **Make the printer cards any width.** Drag a card's right side or its bottom-right corner: every printer card takes
  that width, and as many as fit share a row, so three printers can sit side by side. The camera and the tiles shrink
  with the card. The width is kept when ForgeControl starts again.
- **Fine flow and ironing in the calibration wizard.** Two new steps, each using the test print that is already in
  Tools: fine flow right after flow (patches 2% apart around the flow you saved), and ironing right after retraction.
  Ironing saves the ironing flow for the filament.
- **Fine flow is a step of its own.** It saves the same setting as flow, but it now has a note of its own in the
  preset, so it no longer shows as done the moment flow is saved (and the other way round).
- **Mark done on ironing says what it means.** When a preset has no ironing flow of its own (the slicer stores
  `nil`), Mark done says there is nothing to keep instead of keeping `nil`.
- **Fixed:** a preset copied from a built-in was not picked by its spool until two minutes later.
- **Fixed:** Mark done could stop with an error when a preset's fan setting had more rows than the preset had nozzle
  names.

## 0.1.0-alpha.24: Mark Done, and Tests That Know Their Print

- **Mark a test done without printing it.** Each step has a Mark done button: it keeps the value the preset has now and counts that test as done, so a setting that is already good needs no extra print. Skip beside it leaves the step for later. Cooling is the one exception: if the overhang fan is switched off for one of the printer's toolheads, a kept fan speed would do nothing there. Mark done then says which toolhead, and asks for the test or for the fan to be switched on. The printer card's calibration line updates at once, not at the next poll.
- **One first layer per printer.** The first layer (Z offset) stays in The printer, once for the printer, so calibrating several spools does not repeat it.
- **Fixed:** a calibration test made a second time is no longer counted as printed because of an older print with the same name. Only a print that started after the test was made counts, so it asks for the result of this print and no other.
- **Fixed:** a test that is still printing now waits until the printer shows it finished, instead of asking for a result while it prints.

## 0.1.0-alpha.23: A Friendlier Update Window

- **A friendlier update window.** While an update installs, the window says the new version is going in "hot from the forge", and that ForgeControl starts again by itself, so you can put the kettle on.
- **A test print waits for its result after a restart.** If ForgeControl closes while a calibration test prints, the test stays on the Tools list. When the printer shows it finished, the test asks for your result instead of printing again.
- **Help for the Slicer tab.** Settings → Help has a new section on the Slicer tab: where it is, Save and Add to Library, and Print.

## 0.1.0-alpha.22: Forge Slicer's Name in Every Dialog

- **Forge Slicer's name in every dialog.** The AMS messages, the first-run wizard, the upload dialogs and the window title now say Forge Slicer, so no dialog reads OrcaSlicer.

## 0.1.0-alpha.21: Forge Slicer's Own Icon and Name

- **Forge Slicer's own icon.** The Slicer tab's windows, its dialogs and the program itself now show ForgeControl's mark instead of OrcaSlicer's.
- **Forge Slicer's name throughout.** Menus, dialog titles and messages say Forge Slicer, so nothing in the tab reads OrcaSlicer.

## 0.1.0-alpha.20: Calibration Prints on the Right Plate

- **Fixed:** calibration test prints now use a build plate that suits the loaded filament, so the test slices on the first try with PETG and other filaments.

## 0.1.0-alpha.19: Calmer Cameras and Steadier Updates

- **Cameras stay sharp all day.** Each camera keeps its best picture past the printer's one-hour limit, so it no longer falls back to the softer stream every hour.
- **Print from the Slicer tab in one step.** The plate still goes into the Library, and the print window opens straight away with a tidied name. Rename the project later in the Library if you want another name.
- **An update tidies up after itself.** Old update files are removed before a new download starts, so they no longer build up on a PC.
- **Updates finish on a slow connection.** The download no longer gives up after a fixed time; it stops only when nothing has arrived for a minute.
- **A progress window while updating.** A small window says what the update is doing, and it says so when ForgeControl needs closing first.

## 0.1.0-alpha.18

- **Cameras stay smooth.** The printer closes each camera session after 60 minutes, which dropped the video to
  the lower-quality stream for 15 seconds every hour. ForgeControl now opens a second session just before that
  and swaps to it, so the picture carries on without a break. If the printer allows only one session, a drop
  reconnects in about a second instead of 15, and the last picture stays on screen until it does.
- **A short pause doesn't lose a camera.** When the PC paused for a moment, the camera fell back to the
  lower-quality stream and took 15 seconds to return. The waiting frames are now dropped and the picture carries
  on from the next keyframe.

## 0.1.0-alpha.17

- **Use this test.** When the calibration wizard sets a test up in the slicer, its own button now hands the sliced
  test over for the checks before printing. Before, that button only switched to the Slicer tab and seemed to do
  nothing, and you had to find Print in the slicer. Print in the slicer still works too.
- **Toolhead alignment is a real step.** In the wizard's printer mode, step 2 opens the printer's own screen, where
  the U1 runs its toolhead calibration. Click It's done afterwards, and the wizard keeps the date for each printer.
- **Pressure advance without a test print.** The wizard's pressure advance step has a new button, Measure on the
  printer. MultiACE measures it in the nozzle in a few minutes, and the value goes on the spool and into the preset.
- **Calibration at a glance.** While something on a printer still needs calibrating, its camera shows a note in the
  bottom left, like "To calibrate: 2 spools (T0, T1) · first layer". Click it to carry on in the wizard. It hides
  while the printer is printing, and goes away once everything is done.
- **Calibration in the print window.** When a spool's preset isn't calibrated yet, the print window says so next to
  that toolhead, with a Calibrate it link. It's only a note: the print still goes ahead.

## 0.1.0-alpha.16

- **A client no longer renames the server's printers.** A PC that had just paired or updated could send its
  own old printer names to the server, overwriting the names set up there. Now the server's names win,
  unless you rename a printer on the client.

## 0.1.0-alpha.15

- **Client PCs now always show the server's printers.** Before, a paired PC copied the printer list only once,
  when it paired. Printers added or removed on the server later never reached it. Now each client checks
  every minute and matches the server: printers, addresses and order. Its own USB-camera and photo-folder
  choices stay. Renaming a printer on a client still renames it everywhere.

## 0.1.0-alpha.14

- **A calibration wizard that does it all.** Tools → **Calibration wizard…** now takes a spool from new to perfectly tuned
  in one panel over the Slicer tab. Each step goes Set up › Print › Read › Save, and every test (temperature, flow,
  pressure advance, retraction, cooling, max speed, and the printer's first layer) runs right in the panel.
  - The step list shows what's done and the value now in the preset; click any step to redo it.
  - Before printing it checks the printer is free and the right filament is loaded, and reminds you to clear the bed.
  - While the test prints it shows the progress, then comes forward when it's done with a picture taken just before
    the bed lowered.
  - Pick the best result with one click, listed the way you see the part (towers from the top block down).
  - When every step is done, a summary shows all the settings saved for that filament.
- **Claude reads your test prints through the cameras.** Ask Claude looks through the printer's camera, and its USB
  camera too when one is plugged in, and says which result to pick. No phone photos needed.
- **Screen button on each printer.** Next to Details: opens the printer's live touch screen in your browser, ready to
  use as if you were standing at the printer.
- **Finished prints, before the bed drops.** The "finished" alert's picture is now taken just before the bed lowers,
  so you see the print instead of an empty view.
- **Fixed:** calibration test prints showed the printer's default picture on its screen instead of the test.
- **Fixed:** the wizard opened over the Tools page instead of the Slicer tab.

## 0.1.0-alpha.13

- **Calibration wizard.** Tools → **Calibration wizard…** (or Calibration in the slicer) opens a small panel over the
  Slicer tab that takes a filament step by step: temperature, flow, pressure advance, retraction, cooling and, if you
  like, max flow. The temperature, flow and pressure advance tests are the slicer's own printed tests, set up and
  sliced for you with the right printer, preset and toolhead. Each step says how to read the print — for silk and
  metal silk (the shiniest block), matte (the smoothest, most even one) or plain filament — then you pick the best
  block and the number is saved to the filament preset. The printer side (Z offset) is there too; toolhead alignment
  comes later. The one-test-at-a-time calibration is still under **One test…**.
- **A preset for every new spool.** When a spool is loaded that none of your filament presets match, a preset is made
  for it by itself — named "Brand Material Features", based on the closest Snapmaker U1 preset — and filled in with
  the maker's suggested nozzle and bed temperatures. It's marked "Not calibrated yet", ready for the wizard.
- **Fixed: a plate moved to another toolhead got the wrong head ready.** Since 0.1.0-alpha.10, the start of such a
  print heated, fed and flow-checked the toolhead it was sliced for instead of the one it was moved to.

## 0.1.0-alpha.12

- **A print preset for every job.** The slicer gains six print presets made for the U1's 0.4 mm nozzle, from fastest
  to finest: **0.28 Draft**, **0.20 Standard**, **0.20 Quality**, **0.16 Quality**, **0.12 Fine** and
  **0.08 Extra Fine**. Each is Snapmaker's preset for that layer height, plus:
  - a gentle first layer that sticks and lies flat, and a small prime tower (each colour has its own nozzle);
  - travel that keeps off the outer walls, so fewer blobs and strings;
  - from Standard up, seams that fade in on curved walls instead of leaving a bump;
  - Quality and finer: slower over curling overhangs, and the top surface ironed smooth;
  - 0.20 Quality: Snapmaker's High Quality speeds at 0.20 mm, so it really is finer than Standard;
  - Fine and Extra Fine: slower, gentler outer walls.

  Your own presets stay as they are. A new one you change keeps your change, and one you delete stays deleted.

## 0.1.0-alpha.11

- **⚙ Settings opens again.** Since 0.1.0-alpha.8, clicking ⚙ showed "Something went wrong" instead of the Settings
  window.

## 0.1.0-alpha.10

- **Prints start sooner.** Before every print, the U1 used to heat, feed and check all four toolheads, even for a
  one-colour print. Now it gets ready only the toolheads the print uses. Your U1 printer presets in the slicer are
  updated by themselves, once; files you sliced before keep the old start.
- **Smoother outer walls.** Resonance avoidance is back on in your U1 printer presets, as Snapmaker has it, so outer
  walls skip the speeds that make the U1 ring. Prints with slow outer walls take a few minutes longer.

## 0.1.0-alpha.9

- **Renaming a printer renames it on every PC.** Printers renamed on a PC connected to the server kept their old names
  on the server, and then printing from the Library on that PC failed. Now a rename on any PC goes to the server and
  from there to every other PC, and the server finds a printer by its old name too until a PC catches up. Your
  earlier renames go to the server the first time this version runs.
- **Nothing is lost when a printer is renamed.** A print it's running, prints waiting to be saved, its queue, the
  spools loaded in it, its humidity readings and who gets its pop-ups all follow it, and the Library's print history
  shows the new name. Before, a renamed printer was treated as a new one, which dropped its connection and could lose
  a print waiting to be saved.

## 0.1.0-alpha.8

- **The Design tab keeps its sidebar.** When Claude opened the Design tab while the slicer was still starting, the
  sidebar could end up squashed out of sight. The tab now waits until the window has its full size, and a sidebar that
  was squashed before gets its width back.
- **Watch Claude sculpt.** Each attempt's picture (front, side, top and a three-quarter view) shows in the Claude
  panel under its step as Claude works, so you see the figure take shape round by round. Click a picture to open it
  full size.
- **Claude sculpts minis in colour.** Sculpting gains cones, wedges and curved tubes (tails, horns, arms in a pose),
  mirroring (eyes, ears and limbs that match), and surface textures (fur, scales, stone, bumps, grooves). Each shape
  can have its own filament, up to four, so eyes, bellies and clothes print in colour without painting. The colours
  arrive in the slicer as one object, a part per filament. Claude checks close-up pictures of faces and hands while it
  works, and the pictures show the colours of the spools loaded on the printer. Minis come out finer, and a detailed
  figure still takes well under a minute.
- **Claude makes realistic models with the new 3D generator.** Ask for "a realistic 60 mm red fox" and Claude draws a
  picture of it, checks it, and turns it into a detailed 3D model sized for printing, on a flat base. Claude can also
  start from a photo or drawing you give it. It runs on your own PC's graphics card (an NVIDIA card with 8 GB or more)
  and never on anyone else's: each PC sets it up for itself in ⚙ Settings → Claude → 3D generator, a one-time download
  of about 15 GB. Models come out in the picture's colours: up to four filaments painted on, each matched to the
  spool loaded that looks most like it, ready to slice (Claude tells you if a spool needs changing). The back and
  other parts the picture can't see take the nearest colour it can, so check the preview.

## 0.1.0-alpha.7

- **Claude sculpts figures.** Ask for an animal, a character or anything rounded and Claude sculpts it as one smooth
  piece: soft shapes melted together, with eyes and details carved in. It looks at a picture of each attempt from
  four sides and fixes what's off before adding it to the plate in the Prepare tab. Mechanical parts (brackets,
  boxes, hinges) still go through the Design tab, which builds them in batches small enough not to time out.
- **Converting works with a printer preset saved on its own.** A project converted for a printer preset that doesn't
  build on a Snapmaker one stopped with "contains the following incorrect keys: extruder_nozzle_stats". The slicer
  now drops that leftover setting, and one broken preset elsewhere in your settings no longer stops a convert.

## 0.1.0-alpha.6

- **The Slicer tab can't go missing after an update.** Putting the new Forge Slicer in place waits for files that
  antivirus is still scanning, and if it still can't, the old slicer stays. If the slicer is missing anyway,
  ForgeControl unpacks it again when it starts.

## 0.1.0-alpha.5

- **Claude designs parts.** Ask in the Claude panel for a part ("a 40 mm cable clip", "a box with a lid") and Claude
  builds it in the Slicer tab's new Design tab while you watch: sketches, extrudes, holes, fillets. It checks the size,
  then sends the part to the Prepare tab, ready to slice. Nothing prints by itself.
- **The temperature check only looks at the colours a file prints.** A project with a spare colour that has no
  temperature for the plate (a PETG slot on a Cool Plate print, say) was refused even though that colour is never
  used. All 392 sliced files in the Library pass.

## 0.1.0-alpha.4

- **Converted files heat the bed.** A filament preset with a bed temperature for later layers but none for the first
  layer (Anycubic PETG and Sunlu PETG had this) made the converted file start on a cold bed. The missing temperature
  now takes the plate's other one, and both presets are fixed.
- **Every sliced file is checked before you get it.** Converting and re-slicing now read the finished file's
  temperatures: a filament with no bed temperature for the plate, or a nozzle under 150 °C, stops it with a message
  naming the filament, instead of a file that would print badly.

## 0.1.0-alpha.3

- **Every PC gets the converting fixes.** Some PCs already had an earlier 0.1.0-alpha.2 with only the Measure PA fix,
  so they never offered the one with the converting fixes. This is the same as the published alpha.2, under a new
  number so every PC updates to it.

## 0.1.0-alpha.2

- **Measure PA works for every tagged spool.** A spool the printer lists only by its product code (such as an
  Anycubic spool whose tag it read on its own) was reported as "not loaded into a toolhead". It's now found by the
  slot that reads its tag, so Measure PA and Delete work for it too.
- **Converting projects with two or more colours works again.** Since the switch to Forge Slicer, converting a
  multi-colour project from another printer stopped with "found slicing or export error for partplate 1".
- **Projects from the newest Bambu Studio convert.** Files saved by Bambu Studio 2.7 were refused as "not
  supported"; they open and slice now.

## 0.1.0-alpha.1: A Fresh Start

- **ForgeControl is an alpha again, starting at 0.1.0.** The slicer is becoming our own, built for the U1, so the
  version numbers start over. Because the numbers went down, PCs on 1.0.41 or older don't offer this update by
  themselves: install it once on each PC with ForgeControl-Setup.exe. After that, updates come on their own again.
- **Our own slicer in the Slicer tab.** The tab now runs our own build of OrcaSlicer's stable release, made for
  ForgeControl, instead of the Forca alpha. It's now the only slicer ForgeControl uses: converting, re-slicing,
  calibrations, the process wizard and preset sharing between your PCs all work with it, and Forca isn't needed any
  more. Your presets from Forca (printers, filaments and processes, the calibrated ones too) are copied in once, the
  first time. It's called Forge Slicer, and it comes with ForgeControl on every PC: nothing else to install.
- **The slicer looks like ForgeControl.** It's light or dark as ForgeControl is (following Windows), with
  ForgeControl's ember colour in place of Orca's teal. Its home page shows just New Project, Open Project and your
  recent files, without the Orca Cloud login, OrcaCloud and Wiki.
- **Only presets we made.** The slicer no longer lists hundreds of other brands' printers, filaments and processes:
  you pick from your own presets only. Snapmaker's U1 presets stay hidden underneath, because yours are built on them.
- **The slicer is Forge Slicer.** Its name, logo and About box are ForgeControl's (with OrcaSlicer's credits kept),
  and it has no Home, Device or Project tabs: ForgeControl's Printers and Library do those jobs. Its panels are
  solid and even now, instead of a patchy, washed-out grey.
- **Filaments follow your spools.** In the Slicer tab, each filament slot takes the preset and colour of the spool
  loaded on that toolhead by itself, and changes when you load another spool or pick another printer. A slot you
  set by hand stays as you set it until then.
- **Calibrations reach the slicer straight away.** A calibration result, a new process preset, or a preset changed
  on another PC shows up in the open slicer within a few seconds: no restart. The slicer's Calibration menu starts
  with ForgeControl's own tests, which save their result into the filament preset.
- **A smaller download.** The slicer leaves out what it doesn't use (other printers' error texts and translations).
- **Updates wait for you.** If ForgeControl is slow to close for an update (say the slicer asks about unsaved work), the update waits for it instead of giving up, and ForgeControl always starts again afterwards.
- **Claude can slice.** Ask it to slice a model for a printer: it uses your presets and the spools loaded, tells you
  the time and filament, and prints only when you ask.
- **A new look to start with.** ForgeControl has a logo: an F being printed, its hot end still glowing, with the U1's
  four toolheads beside it, on the start-up screen, the taskbar, the tray and every window.
- **Opens in about a second.** ForgeControl no longer waits for the slicer before opening: it opens on Printers
  straight away, and the slicer finishes loading in the Slicer tab by itself (about 10 seconds), so it's usually
  ready by the time you open the tab.
- **The Slicer tab sits next to Printers.** If the slicer asks something while starting, the Slicer tab comes up
  with the question.

## 1.0.41: Groundwork

- **Getting ready for a Slicer tab.** The slicer will run inside ForgeControl, next to Printers and Library: Open in
  Forca opens there, Print sends the plate to your Library and the print window (print now or add to the queue), and
  a project you save there can go into the Library with one click. It isn't switched on yet, so nothing changes for
  now.

## 1.0.40: Stay Put

- **Other apps' updates can't close ForgeControl any more.** When ForgeControl is started by another app (the
  Claude app, for one), Windows used to close it whenever that app updated, which looked like the server
  crashing. Now ForgeControl notices and starts itself again on its own, separate from that app, within a few
  seconds.

## 1.0.39: Level Best

- **A first-layer test you can read all over.** The squares are gone: the test is now one 150 × 150 mm sheet, a
  single layer at your current height. You see the whole area at once, so a low corner or a rough front edge shows
  up instead of falling between squares. Pick how the sheet looks, from "lines apart" to "rough and scraping", and
  that sets the Z offset change. If one area looks different from the rest, the guide and Ask Claude point you to
  the bed or its mesh instead. Print it again after saving to confirm.

## 1.0.38: Read the Tower

Test prints that dial each filament in for the best quality it can give, and are easy to read.

- **A fuller temperature tower.** Each block now has a 45° point sticking out to the left, to show how overhangs hold
  up, and a little spike under the bridge to show stringing, as well as the bridge and its temperature.
- **New: cooling test.** The same tower at your saved temperature, with the part fan stronger each block up. Pick the
  block with the best overhang and bridge whose layers still hold, and it sets the fan for overhangs and bridges.
- **New: fine flow.** After the flow test, nine more patches only 0.5% apart around the flow you saved, so top
  surfaces come out just right.
- **No more measuring.** The pressure advance tower and the max flow vase now have their heights numbered up the
  front. Pick the number (or between two) from a list, and it shows the value each one gives.
- **Every test tells you what to look for.** Each result step lists what to check on every part and which way it's
  off (too much or too little), and how to choose.
- **Ask Claude on every test.** Add a phone photo or two and Claude goes through the print with you, part by part.
- **Every print uses each spool's own pressure advance.** When the ACE has a pressure advance stored on a spool (from
  Measure PA or the pressure advance test), each toolhead now prints with its spool's value. Before, the preset's
  value always won. Toolheads whose spool has none keep the preset's. The test prints use it too, and the pressure
  advance test shows what the spool and the preset had before; saving puts the new value in both.

## 1.0.37: Your Order

- **Rearrange your printers.** Drag a printer's card onto another card on the Printers tab and it takes that place;
  the others move along. The order is kept the next time ForgeControl starts.

## 1.0.36: Room to Breathe

- **Models that run into each other are pulled apart.** When two models on a plate overlap or nearly touch, converting
  now lays that plate out afresh instead of failing. Models that only sit snugly in each other's curves are left where the designer put them.
- **Room for a brim.** Plates that are moved or laid out for the U1 keep their models 5 mm in from the edge where
  there's space, so a brim doesn't run off the bed.
- **Fixed:** a tagged spool loaded into the ACE now shows up in the Spools tab even when the printer saved it under the
  product code only.

## 1.0.35: Plates That Fit

- **Plates made for bigger printers keep their layout.** Converting a project made for a bigger bed (a Bambu H2D, for
  example) no longer rearranges every plate. A plate that hangs off the U1's bed slides back on; one spread wider than
  the bed is laid out afresh, and what doesn't fit goes on a new plate at the end. The designer's other plates stay as
  they were.
- **Split to fit, sturdier.** Pieces are cut to leave room round them on the bed, so they always fit once arranged, and
  a model with a few awkward spots in its surface (parts touching along an edge) can still be cut.
- **A progress bar for conversions.** Converting a project now fills a bar as it goes, plate by plate, with the step
  it's on and the time so far, so a long slice clearly hasn't stalled. Converting several at once moves the bar
  within each project too.
- **Fixed:** a conversion could finish with some models missing from the plates. ForgeControl now checks, and stops
  with a message rather than slicing without them.

## 1.0.34: Heads Up

- **Running low on the printer cards.** A toolhead tile whose spool is under 100 g or 15% shows its grams in amber,
  marked "running low", so you can order more before it runs out.
- **Tidier ACE rows.** Each ACE gets its own row on the printer card: its temperature and humidity on the left, its
  Dryer and Eject buttons on the right, and the drying time under its Dryer button. Printers with two ACEs no longer
  squeeze the readings into a narrow column, and an ACE that isn't connected just says so.
- **Projects made for bigger printers.** When a downloaded project's plates don't fit the U1's bed, or its parts run
  into each other, ForgeControl now arranges each plate for the U1 and converts it, instead of failing. It leaves room
  for the prime tower too.
- **Split to fit.** A model too big for the U1 now gets a clear note in the Convert window, with its size and the
  U1's build area. **Split to fit** cuts it into pieces that fit, with pin holes across each cut so the pieces line up,
  and puts the extra pieces and the pins on new plates. It works on single-part, single-colour models in Bambu Studio,
  OrcaSlicer and Forca projects. For anything else, **Open in Forca** takes you to its Cut tool.
- **Settings-only files.** A .3mf that holds only print settings, with no models, now says so instead of failing to
  convert.
- **Fixed:** when Forca couldn't slice or save a plate, ForgeControl could blame the filament or say there was nothing
  on the plate. It now says what went wrong and quotes Forca's own reason, and a model bigger than the bed is named,
  with its size.

## 1.0.33: Power Cut Proof

- **Fixed:** if Windows shut down at the exact moment ForgeControl was saving its settings, it could start up next
  time as if brand new (no printers, the setup guide, no server). It now finds the settings that save left behind and
  carries on as before.

## 1.0.32: Good News

- **Good news, everyone!** A client's update heads-up is now a window, with a different cheerful line each time, a
  30-second countdown, Update now, and Not now to put it off.

## 1.0.31: Still Talking

- **The Claude chat survives updates.** After an update or restart, the Claude panel shows your conversation as you
  left it (Claude already picked it up where you left off; now you can see it too). New chat clears it.

## 1.0.30: Totals

- **Total cost.** Under the filaments, the Print window adds up what the whole print costs, following your Print
  with picks.
- **Prices remembered.** Once you've priced a spool, a new spool of the same brand, material and type starts with
  the same price per kg.
- **Find price.** Each spool has a Find price button: it searches Amazon for that filament, so you can see today's
  price and type it in.
- **Update heads-up.** Before a client PC updates itself to match the server, a card says so; it updates 30 seconds
  later, or right away with Update now.
- **Fixed:** older projects showed $0.00 of filament; their cost now comes from each filament's weight.

## 1.0.29: What It Costs

- **Filament cost.** Give a spool its price on the Spools tab (spools without one use a price per kg you set there).
  The Print window shows what each filament costs from the spool it prints from. Projects show what they've cost so
  far, and Stats shows cost per printer and per project.
- **Enough filament?** The Print window now also warns when a spool is too close to call, not only when it's short,
  since estimates can be off. The phone's print check warns too.

## 1.0.28: Clients Keep Up

- **Automatic client updates.** When the server is updated, its client PCs install the same version by themselves and
  restart. They wait until no print, slot or settings window is open, so nothing you're doing is cut off.
- **Alerts close by themselves.** Failure and problem cards now close after a minute instead of waiting for you;
  other alerts still close after 12 seconds. Hover over a card to keep it open.
- **Alerts list.** The bell at the top right, between Claude and ?, lists recent alerts with their snapshots. It turns
  red with a count when you've missed some; click an alert to go to its printer.

## 1.0.27: A Second Camera

- **USB cameras.** Plug a USB camera into a printer and a Built-in / USB button appears on its camera, in the pop-out
  and on the phone page. Switch to whichever view you want; if the USB camera is unplugged, the printer's own comes back.

## 1.0.26: A Tidier Library

- **Tidier Library bar.** Projects are always in number order, so the sort menu is gone. The search box shows how
  many saved prints you have, and a search or collection shows how many match.

## 1.0.25: Used-Up Spools Leave the List

- **Fixed:** a tracked spool that runs out mid-print now drops off the Spools tab. When a toolhead runs out and the ACE
  slot feeding it is empty too, the spool is marked used up and its printer entry goes to 0 g. It doesn't come back
  from the printer's leftover entry. If the filament broke or tangled and the slot still has filament, the spool stays.

## 1.0.24: Spools Say What They Are

- **This spool is.** In a slot's window, pick the Forca filament preset you slice the spool with: its brand, material,
  type and colour fill in, so the printer calls it what Forca does and plates made with that preset match it.
- **Fixed:** for a tracked spool, the toolhead tiles and the filament check now go by the spool's own details (brand,
  type and colour as set for it) before its tag, which often can't say the type ("High Speed", "Aurora").

## 1.0.23: Dry Smarter

- **ACE humidity in Stats.** Each ACE's humidity over the last day, week or month, with the times it was drying shaded.
- **Dry what's loaded.** The Dryer window says how to dry the filaments in that ACE, and fills it in for you. With
  mixed materials it picks a temperature none of them soften at.
- **MultiACE updates.** When a newer MultiACE is out, the printer card says so; click it to install it while the
  printer is idle.

## 1.0.22: Anycubic Spools Named

- **Fixed:** spools with Anycubic's own tags showed no brand. They now show Anycubic, and the brand also counts when
  picking the Forca preset for that spool. Grams left have their own line on the toolhead tiles.

## 1.0.21: Tidier Printer Cards

- **Tidier printer cards.** The readings (bed, chamber, ACE, humidity, drying) sit on the left, with Dryer, Unload all
  and Eject all together on the right. Filament names show in full (over two lines when needed). An idle printer's
  card no longer leaves a gap under the camera.

## 1.0.20: Pressure Advance in One Click

- **Measure PA.** In the Spools tab, the printer measures a spool's pressure advance itself, on the toolhead it's loaded
  in, with no test print, and keeps it with the spool. One button measures every loaded spool that hasn't been yet.
- **Know what happens if a spool runs out.** The Print window says, per filament, which toolhead or slot takes over if
  that spool runs out mid-print, or that the print would pause.
- **Runout notifications.** You're told when a backup takes over mid-print, and when a head runs out with nothing to
  take over.

## 1.0.19: First Layer Test

- **First layer (Z offset) test.** Now test 1 in Tools → Filament calibration: squares in each corner and five across
  the middle at slightly different heights. Pick the best and its Z offset goes into your Forca printer profile. If a
  corner looks different, it tells you that's the bed, not the Z offset.
- **Ask Claude to check.** For the first-layer test, Claude looks at a picture from the printer's camera, your own
  photos and the bed mesh the printer measured, and tells you which square is best, or what to check on the bed.

- **Questions and messages in ForgeControl's own look.** Confirmations and error messages now match the app, with a
  clear heading and the main button highlighted, instead of the plain Windows box.
- **Unload all and Eject all start right away.** No more "are you sure": they go into the filament queue, where a
  move that hasn't started yet can still be cancelled.

## 1.0.18: Delete Spools

- **Delete a spool** from the Spools tab: it comes off the list and off the printers' spool lists, after asking.

## 1.0.17: Spool Fix

- **Fixed:** moving a tracked spool to another slot could fill the printer's spool list with copies of it. A spool
  moved between slots is now recognised as the same spool.

## 1.0.16: Track Factory-Tagged Spools

- **Spools are tracked by their tag's chip ID.** Nothing is written to the tag any more, so spools with factory tags
  (Anycubic) can be tracked as they are.
- **Fixed:** reading or writing a tag could report "the ACE gave no answer" while the ACE was still searching for the
  tag. It now waits for the answer, and says plainly when a factory tag is locked against writing.

## 1.0.15: Dismiss Failed Moves

- **Fixed:** a load, unload or eject that failed stayed in the slot window's list for good. Each now has Dismiss, and
  it clears by itself once the same move works.

## 1.0.14: Eject Spools

- **Eject a spool.** A slot's window has Eject spool: it winds the filament out of the slot so you can take the
  spool off (newer MultiACE firmware).
- **Unload all and Eject all on the printer card.** Next to Dryer: bring every toolhead's filament back to the ACE,
  or wind every spool out of it. Both ask first.
- **Fixed:** a spool with no tag (and nothing set by hand) showed as an empty slot. It now shows as "Unknown filament",
  can be loaded and calibrated, and the slot window lets you set what it is.

## 1.0.13: Trust Your Way

- **Trust, for 3 hours or until you turn it off.** Click Trust in the Claude panel and pick how long. "Until I turn
  it off" stays on for new chats and after ForgeControl restarts.

## 1.0.12: Spools

- **Spools tab.** Every tracked spool in one place: which printer and slot it's in or on the shelf, about how much is
  left, and its pressure advance. Filter by in a printer, on the shelf or running low, correct an estimate, or mark a
  spool used up.
- **Filament path calibration.** In Tools: the printer measures how far each ACE slot feeds to its toolhead and back,
  slot by slot, and saves the lengths. Without a hub, the toolhead sensor finds the pull-back point for you.
- **Spools travel between printers.** Move a tracked spool to another printer and it keeps its count and pressure
  advance there.
- **Grams left on each spool.** With newer MultiACE firmware, pick a spool's size and how full it is in the slot
  window: ForgeControl writes it its own tag and tracks it from then on, in any slot. The slot and toolhead tiles show
  what's left as it prints. No scale needed.
- **Will it finish?** The Print window shows each spool's grams left and warns when a plate needs more than that.
- **Pressure advance follows the spool.** A pressure advance calibration result is also stored on the spool, so the
  printer uses the same value whenever that spool loads.
- **Light on for filament moves.** The chamber light comes on before a load or unload. Pressed during one, the light
  button says when it will switch instead of seeming to do nothing.

## 1.0.11: Fewer Allow Cards

- **New:** Claude has ForgeControl's own printer actions, which run **without an Allow card**: print a Library plate or
  a file it sliced in Forca, add a plate to the queue, start the next one when you say the bed is clear, nudge the Z
  offset, set temperatures, the fan, speed and flow, and pause or resume. ForgeControl carries each out itself, with
  the same checks as its own buttons (printer ready, the right filament loaded) and within limits (Z offset 0.1 mm a
  step, 0.5 mm in all), and notes it in that printer's notes. Raw G-code, config files and deleting still ask.
- **New:** **Trust** at the top of the Claude panel: no cards at all for this conversation, until you turn it off,
  start a new chat, or 3 hours pass.

## 1.0.10: Many at Once

- **New:** put several Library projects in a collection at once. Click **Select** (or Ctrl+click a card), tick the
  projects (All shown ticks every one on screen), then **Add to collection** or **Take out of collection**.
- **Better:** the calibration tests are numbered in the order that gives the best results (temperature, flow,
  pressure advance, retraction, max flow, ironing), each building on the ones before. Tests already saved into the
  chosen preset are ticked, and the next one to do is picked for you.

## 1.0.9: A Box with a Hinge

- **New:** the box generator can make a **hinged lid**. Knuckles along the back print with the box and with the lid;
  push a piece of 1.75 mm filament through them as the pin.
- **Better:** sizes in Make something are **sliders** instead of typed numbers.
- **Removed:** the vase generator.

## 1.0.8: The Right Settings for Every Spool

- **New:** a **Tools** tab, starting with **filament calibration**. Pick a printer, the toolhead with your spool and
  its Forca preset, and print a small test: flow (nine numbered patches), pressure advance (a thin tower), temperature
  (labelled blocks 5 °C apart) or max flow (a vase that speeds up). Say which part came out best, and the measured value
  goes into that filament's preset, with a note of where it came from. Your other PCs get it too. Nothing prints until
  you press Print, and you can enter the result later from Tools → Test prints. **Retraction** (two towers, stringing
  between them, labelled steps) and **ironing** (nine patches of ironing flow) tests too, saved in the filament's own
  preset. PETG, ABS and ASA get three pressure advance towers so each cools, and TPU a slow one with a wider range.
- **New:** a **process settings wizard** in Tools. Pick a layer height, what matters most, how strong, and supports,
  ironing and brim, and get a named Forca process preset like "0.12 HQ U1", built on Snapmaker's own preset for that
  height.
- **New:** **filament swatches**: a labelled card for a spool with its name and calibrated settings on top, ironed at
  its own ironing flow, with thickness steps to show how see-through it is.
- **New:** **Make something** in Tools: a **name plate** (letters in a second color from another toolhead if you
  like), a **vase** (swell, ripples, twist, in vase mode) and a **box with a lid** (with an optional label). Each shows
  a picture in your spools' colors, then prints, or opens in Forca to change anything first.
- **Fixed:** a filament preset Forca had saved with an empty color list made background slicing with it fail.
- **Better:** when you ask Claude for a new filament preset, it now follows the same steps every time: your spool's
  label for temperatures, Forca's closest built-in U1 preset underneath, no guessed flow or pressure advance (those come
  from calibration), and a note in the preset saying where each value came from.
- **Fixed:** printing from the toolhead a plate was sliced for now checks the spool loaded there too. If it's a
  different filament (Silk where the plate was sliced for plain PLA), the plate is re-sliced with your Forca preset for
  that spool, just as when you pick another toolhead with Print with.
- **Better:** a filament can now be more than one thing. "HS PETG Metallic" is high speed *and* metal, and an Aurora
  PLA is glitter *and* silk. Presets are matched on all of these, so converting a project and printing from a spool
  both find your closest preset, with your own brand's preset first when the spool's features fit it.
- **Better:** "Metallic", "Silky", "Glitter", "Aurora", "Satin" and "Luminous" are understood in filament and preset
  names.

## 1.0.7: Cleaner Printer Cards

- **Fixed:** on some PCs, printer cards could leave old text behind after something on them moved, such as a dryer
  status appearing or a temperature changing. Cards now always redraw cleanly.

## 1.0.6: From Download to Print

- **Downloads go straight to your Library.** Download a model from any site and a bar at the top of the Library
  offers to add it. One click converts it for the U1 and slices it, ready to print.
- **Zips and bare models welcome.** Zips are opened for you, and plain STL, STEP or OBJ files are laid out on U1
  plates automatically. The designer's readme, license and the page you got it from are kept in the project's notes.
- **Find models.** A new Library button opens MakerWorld, Printables, Thangs or Makeronline in your browser.
- **Collections become folders.** Your collections now lead the Library as folders, A–Z, followed by everything
  not in one. Click a folder to open it.

## 1.0.5: A Smarter, Less Interrupting Claude

- **Fewer approvals.** Claude now looks things up, reads your printers and checks Forca on its own, and asks
  only before risky actions such as printer commands, deleting files or saving a project. Prefer the old way?
  Choose "Before every command" in Settings → Claude.
- **Pick Claude's model and thinking.** Settings → Claude lets you choose the model and how thoroughly it
  thinks. Opus with thorough thinking is the new default.
- **Fuller answers.** Claude explains properly instead of keeping every reply short.
- **Fixed:** Always allow now covers that kind of command, so you aren't asked about each one again.

## 1.0.4: Print With Any Spool's Own Settings

- **Your filament's settings, whichever spool you pick.** Choose a toolhead in Print with that holds a different
  filament than the plate was sliced for, such as PLA Silk instead of PLA Basic, and ForgeControl re-slices the plate
  with your Forca preset for that spool. The Print with list marks those toolheads "its own settings".
- **Library plates stay current.** After you change a project in Forca, each plate is updated from your saved
  project the next time you open it to print, including its filaments, print time and weight.

## 1.0.3: Smoother Queues After Edits

- **Fixed:** a queued plate could refuse to start after its project was edited in Forca. It now prints on the
  toolheads the saved project uses, after checking each one has the right material loaded.

## 1.0.2: Edit in Forca, Print the Latest

- **Your latest edits always print.** Change a Library project with Open in Forca and save it, and every plate you
  print from then on is re-sliced from the saved project, on any printer. The Print window tells you when it's using
  your newer version.

## 1.0.1: Smoother Display

- **Fixed:** on some PCs, parts of the Printers tab could keep showing outdated information after a print started or
  finished. The window now redraws itself fully whenever a printer's status changes.

## 1.0.0: Welcome to ForgeControl 1.0

ForgeControl 1.0 is here: one app to watch, run and organize your Snapmaker U1 printers.

- **Every printer at a glance.** Live status, smooth camera video, temperatures and all four toolheads with the
  ACE slot feeding each, side by side on the Printers tab.
- **A Library of your best prints.** Save any finished print with a click and print it again on any printer.
  ForgeControl checks your loaded filaments first and adjusts the plate for the printer you pick.
- **Projects from anywhere.** Bring in projects from MakerWorld, Printables or other slicers, and ForgeControl
  converts them for the U1 using your own Forca presets.
- **Multi-plate projects and the queue.** Send a stack of plates across your printers and start each next plate with
  one tap once the bed is clear.
- **Smart filament handling.** Set, read and write spool tags, load and unload toolheads, and dry filament right from
  the ACE slots.
- **Your printers on your phone.** Watch, pause and print from the Library on your phone, anywhere you have Tailscale.
- **Stats and alerts.** See your print hours and filament use over time, and get an alert with a camera snapshot
  when a print finishes or needs you.
- **Share your projects.** Right-click a Library project and choose Export… to save it as a single file, or use
  Export plate… in a plate's Print window for just that plate. Import it on any ForgeControl with New project, ready to
  print.
- **Printer pages one click away.** The printer window (Details on a printer card) now has MultiACE and Firmware
  Config buttons that open those pages for that printer in your browser.
- **Alerts on your phone.** Get a push notification on your phone when a print finishes, fails or needs you, even
  with every window closed. Turn it on in ⚙ Settings › Notifications › Phone alerts, then tap Get alerts on the phone
  page. It uses the free ntfy app.
- **Help built in.** Press ? in the top bar for a searchable guide to everything ForgeControl does.
- **Dependable re-slicing.** When a plate prints on a different printer than it was sliced for, ForgeControl always
  re-slices it from the project's own Forca file, and Open in Forca opens that same file.
- **Fits any screen.** ForgeControl opens maximized the first time and remembers how you left it, and the window never
  opens larger than your screen.
- **A proper home-screen icon.** Add the phone page to an iPhone or iPad home screen and it shows the ForgeControl icon.

## 0.9.53: Catch Up on Recent Updates

- **Your last 10 updates in one place.** What's new now shows the ten most recent releases, newest first. The updates
  you just installed are tagged New, so you can see at a glance what arrived today and scroll down for what came
  before.

## 0.9.52: Move Your Library Anywhere

- **Move your Library in one step.** Outgrowing your drive or reorganizing? Go to ⚙ Settings › Printers & Library,
  choose Change… and pick a new folder. Every project comes with it, and moves to another drive are fully checked
  before anything is cleaned up, so nothing gets left behind.

## 0.9.51: Release Notes Worth Reading

- **A fresh look for What's new.** Every update now comes with clear, friendly notes that tell you what's new, how it
  helps you and exactly where to find it.

## 0.9.50: Setup Refinements

- **A sharper welcome screen.** The installer now gives a clearer picture of what ForgeControl can do for your
  projects before you even start.

## 0.9.49: A Polished New Setup

- **A beautiful first impression.** Installing ForgeControl now opens with a clean welcome page that introduces the
  app and its highlights.
- **Up and running faster.** Choosing how this PC is used, picking a Library location and adding your printers is now
  simpler and easier to follow.
- **One consistent design.** Updating, reinstalling and removing ForgeControl all share the same modern look.

## 0.9.48: Print From Your Phone

- **Start prints from anywhere.** Browse your Library on your phone, choose a project, plate and printer, then print
  right away or add it to the queue. ForgeControl checks your loaded filaments first, just like it does on your PC.
- **Smooth live cameras on your phone.** Tap any camera for fluid, full-frame-rate video that uses far less data.
- **See what's new after every update.** This window now appears after each update. Open it again any time from
  ⚙ Settings › Startup & updates.
- **Pair Device.** One button now pairs both PCs and phones.

## 0.9.47: Your Printers in Your Pocket

- **ForgeControl on your phone.** Keep an eye on every printer from your phone: live status, temperatures, cameras and
  the queue, with pause, resume, cancel and chamber light controls at your fingertips. Pair your phone with Pair
  Device, then add the page to your home screen to open it just like an app.
- **Library collections.** Group projects into collections such as Christmas or Gifts. Right-click a project and
  choose Collections, then switch between collections next to the sort order.

## 0.9.46: Smart Spool Tags

- **Write to tag.** Save a spool's material, brand and colour straight onto its RFID tag from an ACE slot's window.
  The printer recognizes the spool automatically the next time it's loaded. Works with OpenSpool and Anycubic tags.

## 0.9.45: More Reliable Conversions

- **Multi-colour projects convert first time.** If the purge tower overlaps a model, ForgeControl now moves it to a
  clear spot on the plate for you automatically.

## 0.9.44: Better Conversions, Everywhere

- **Conversions that just work.** Projects that use certain filament combinations now convert successfully every
  time, with a build plate that suits all of your filaments.
- **Your settings, preserved.** Projects already made for the U1 keep their original print settings when converted.
- **Fixed:** plate pictures now always appear on client PCs.

## 0.9.43: Built-in Help

- **Help.** A new Help page, opened with the ? button in the top bar, explains every part of ForgeControl and
  includes a search box.
- **Fewer interruptions.** Pop-ups that only displayed information are gone. ForgeControl still asks before anything
  you might regret, such as cancelling a print or deleting a project.
- **Client PCs.** Folder buttons that can't work on a client, where the Library lives on the server, are now hidden.
- **Import folder.** Choose a different folder without closing the import window, using Change folder.

## 0.9.42: More Reliable Project Conversion

- **Fixed:** converting projects made for other printers, such as the Anycubic Kobra S1 and some Bambu Lab models,
  could fail. ForgeControl now prepares these projects for the U1 itself before they're sliced.
- **Multi-colour projects.** Colour settings are now set up correctly for the number of colours in each project.

## 0.9.41

- **Move to #…** on a Library card's menu: the project takes that number and the ones between shift by one (moving
  #10 Christmas Grinch to #12 makes Gnome 3 and 4 #10 and #11), folders renamed to match. Works from clients too.
  Refused while a project in that range has a queue or a print in progress, or a file in one is open.
- Names from imported files keep their brackets and sizes: "VaultTecCoaster (AMS)" (was "VaultTecCoaster (AMS"),
  "7 mm Spacing Tool" (was "Spacing Tool"); a download's copy number goes ("spiral fidget cone (1)" → "spiral
  fidget cone"). Projects already imported keep their names; rename them from the card.

## 0.9.40: import a folder

- **Library → Import folder…**: pick a folder and everything in it and its subfolders is listed: projects made for
  other printers (converted for the U1) and sliced files (added as they are), with picture, subfolder, source
  printer, plates and colours. Tick what you want (or **All new**), search to narrow it down, **Import**.
- **Files already in the Library are skipped**: hidden from the list unless you ask to see them, with which project
  they're in. They're recognised by their contents (renamed or moved copies too): every import now records the file
  it came from. Projects imported earlier are matched by file name or project name.
- Tested on a 397-file folder: the 5 already in the Library were recognised (including a copy in another folder),
  and a file just imported is recognised on the next scan.

## 0.9.39: the Library, and bulk converting

- **The Gallery is called the Library now** (top bar, windows, buttons, messages). Nothing moves on disk: the folder
  and its projects stay where they are.
- **Convert many projects at once:** pick several in **New project** and they're listed together: one printer and
  print settings for all, filaments matched per colour, editable names. **Convert all** makes a Library project for
  each in turn; one that fails is marked with why and the others carry on.
- **Fixed: plates lost from projects made in Snapmaker Orca** (and other OrcaSlicer-family programs, which Meshory's
  output can be). Forca's command line only keeps the plates of files from Bambu Studio or OrcaSlicer, so it packed
  everything else onto as few plates as fit: "Baubles all" came out as 2 plates instead of 10, and others stopped
  with "nothing on that plate to print". The converter now tidies such files first, as opening and saving them in
  Forca does: all 10 Baubles plates come through. It also gives objects that share a mesh a copy each, and puts
  objects back on their own plate when a file has them in another plate's spot.

## 0.9.38

- **Converting says what's wrong.** When an object in the project hangs off its plate (so no slicer can slice it),
  the converter now names the plate and object: "On plate 2, "hair" sticks out past the edge of the plate… move it
  onto the plate in Forca and convert again" instead of "code -52: a filament doesn't fit". A Forca crash says which
  step it was in.
- Projects already made for a U1 by other converters (Meshory) are rebuilt properly: some keep a single entry in
  lists that need one per colour, per nozzle type or per toolhead; the converter now writes them in full, the way a
  U1 project made in Forca has them.

## 0.9.37

- Fixed: after **Create project** the import window stayed open on "Saving…" (and couldn't be closed) although the
  project was saved. It closes now, and the new project's Print window opens as intended.

## 0.9.36: convert projects for the U1

- **Projects made for other printers go straight into the Gallery.** Pick a MakerWorld / Bambu Studio (or Printables,
  OrcaSlicer…) `.3mf` in **New project** or **Add plates…**, and **Convert for the U1** opens: choose Home U1 or Work
  U1, the print settings, and a filament for each colour (one of yours of the same material and finish is picked).
  **Convert and slice** moves the objects onto the U1's 270 mm plates, puts your presets on the project, slices every
  plate with Forca and hands them to the usual import window. The converted project is kept for **Open in Forca**.
- Tested on a Bambu P2S download with 11 plates (30 s) and the 14-plate, 92-part, 10-colour Nutcracker (13 min).
- Plates that need more than 4 colours at once are marked when importing.

## 0.9.35: steadier cameras away from home

- **Lost video packets are really resent now.** ForgeControl asked the printer to resend lost packets (NACK) in a
  form the printer ignored, so every lost packet froze the picture until the next keyframe (2–4 s). The requests now
  go the same encrypted way as the rest of the stream, like a browser's.
- **It waits as long as the connection needs** for a missing packet (measured as it goes) instead of a fixed 250 ms.
- **Frames play at an even pace:** a small buffer that adjusts itself (about 30 ms on a good connection, more on a
  jittery one) turns "stall, then burst" into smooth video. Tested with packets delayed up to 250 ms at random: a
  steady 28–30 fps.
- **Hover the LIVE badge** for how the stream is doing: buffer, packets late or lost and how many came back, skips to a
  keyframe. Every 10 minutes the log notes any trouble, so ⚙ Settings → Diagnostics → **Copy diagnostics** shows it.

## 0.9.34

- **Updates are checked once a day** instead of every 6 hours, and restarting doesn't check again: the time of the
  last check is kept. **Check now** in ⚙ Settings → Startup & updates still checks at once. An update found before a
  restart is still offered after it. (A check that fails is tried again an hour later.)
- **A download link that never changes:** ForgeControl-Setup.exe is always the newest
  setup, for giving ForgeControl to someone new.

## 0.9.33

- **Fixed: blocks and smears in the camera video.** Over Wi-Fi some video packets arrive out of order (about 1 in
  130 on Home U1), and the frame assembler used until now treated each one as a broken frame, so the picture smeared
  until the next keyframe. ForgeControl now puts packets back in order itself, asks the printer to resend any that
  are really lost (as browsers do), and only ever decodes whole frames. If a packet never comes, the picture holds
  still for a moment until the next keyframe instead of breaking up. Tested on both printers while printing: every
  frame whole, no decode errors.

## 0.9.32: the Queue

- **Queue** in the top bar (next to Stats), with the number of plates waiting. It shows each printer's queue in order,
  what it's printing now, and each project's "any free printer" pool. **▲ ▼** reorders, **⇄** gives a plate to another
  printer (or back to the pool), **✕** takes it off, and **Start now** starts a ready printer's next plate after a
  bed-clear check. Works on clients through the server.
- Printer cards name the next plate ("Next: Plate 6 · Nutcracker (3h 33m) · 2 more waiting") instead of "2 plates
  waiting", and **Stop here** is now **Queue** (it could leave plates queued for that printer stranded).
- Queues have one order across projects: a printer takes its own queue first, in the order shown, then the pools it's
  in. Queues from earlier versions keep their order (plates for a printer as added, pools longest first).
- **Print with** chosen in a project window applies only to plates that print with those toolheads. It used to be
  applied to every later plate the printer took, including ones it wasn't chosen for.
- A plate printed straight from its window (Print) no longer joins the queue when it fails or is cancelled. A queued
  plate that fails or is cancelled goes back to the front of its queue (it used to go to the back).

## 0.9.31

- **Fixed: Print with did nothing on some plates** (Nutcracker plates 6 and 7). In a project with more filaments than
  heads, Forca can print its 5th filament on T0; the plate was recorded as "T4", so picking another head renumbered a
  T4 the gcode doesn't have and it printed on T0 as sliced. Plates now take their toolheads from the gcode itself, and
  the Gallery's existing plates are checked once and corrected (the log lists what changed).
- If Print with is ever asked to move a toolhead the gcode doesn't print with, it now says so and sends nothing,
  instead of printing as sliced.

## 0.9.30: smooth cameras

- **Cameras use the printers' H.264 stream over WebRTC:** up to 30 frames a second instead of about 5, at full
  1080p, using a fraction of the data. Measured on Home U1 over Tailscale: 28–30 fps at about 2 Mbit/s (MJPEG: 4–5 fps
  at the same data rate); Work U1 over the internet: about 10 fps (MJPEG took 8 s for its first frame).
- The MJPEG picture shows straight away while WebRTC connects (5–8 s), then WebRTC takes over and the MJPEG
  connection closes. If WebRTC drops, MJPEG comes back on its own and WebRTC is retried in the background.
- Cards get 960×540 pictures and a pop-out the full 1920×1080, which keeps the work down (about 6% CPU for both
  printers on the server PC).
- ⚙ Settings → Printers & Gallery → **Cameras** turns WebRTC off if ever needed.
- The icon refresh after an update no longer logs warnings about Windows' own taskbar pins (File Explorer, Control
  Panel); they were never changed, only reported.

## 0.9.29

- After an install or update, the taskbar pin and Start menu entry show the current icon straight away (Windows
  otherwise keeps showing the old one from its icon cache until you sign out).
- The log says why ForgeControl exited: the window was closed, Exit from the tray, the installer closed it for an
  update or uninstall, or Windows signed out or shut down.

## 0.9.28: a new icon

- **A new app icon:** an enclosed printer with four toolhead colors along the top, printing a green part. Drawn for
  every size Windows uses (16–256 px); `tools\make-icon.ps1` regenerates it.
- **⚙ Settings looks like the main window:** each section sits on the same raised cards as the printer cards, and the
  page list has the same soft highlight (with an accent bar) as Printers / Gallery / Stats.
- **Update right from Settings:** once **Check now** (or the 6-hourly check, or the server on a client) finds a newer
  version, **Update to x.y.z** appears next to it on the Startup & updates page; progress and any problem show there.

## 0.9.27: loose ends

- **No more "Take over here"** (from when two laptops shared the Gallery). Only the PC that keeps the Gallery runs
  queues, so a queue recorded by another PC (a project folder copied in) is taken over by itself when the project
  is opened, and the log says so.
- Error messages say what failed in their title and show a warning icon; an unexpected error points to the log.
- Every button has a name for screen readers (camera window, printer card, printer window, file lists), and Gallery
  cards are read by their project's name.

## 0.9.26: layout and looks

- **⚙ Settings has pages** (Notifications, Printers & Gallery, Server & clients, Claude, Startup & updates,
  Diagnostics) instead of one long scroll, and reopens on the page you used last.
- **Every window fits on its screen.** A window that would be taller than the screen (the Print window with several
  filaments) is kept above the taskbar; the Print window's Close / Add to queue / Print stay at the bottom while the
  rest scrolls, and any other window that's too tall gets a scroll bar.
- **Disabled buttons look disabled**, icon included (Cool down while printing, Print before the bed-clear tick).
- An idle printer says **Ready** (blue) with "Ready for the next print"; the card's "Last: …" line says how the last
  print ended. Before, the pill said Finished while the card said Ready.
- A picture placeholder instead of an empty grey box when a file has no preview.
- Stats has the same toolbar layout as the Gallery; the slot window's colors sit in two even rows.

## 0.9.25: cleaner names

- Print names show what's printing, not ForgeControl's file names: "Not So XL Male Nutcracker 2026 · Plate 10" instead
  of "…plate 10 for Home U1 T1toT2" on printer cards, alerts and the printer window. The file list says
  "for Home U1 · T1→T2" on its second line.
- Windows are titled with the project's name ("Not So XL Male Nutcracker 2026"), not its folder name.
- Plates without a name of their own show "Plate 1" once, not "Plate 1  Plate 1" (also in notes.md and the queue).
- Filament names leave out Forca's "(Claude 2026-11-03)" tags everywhere.
- History recorded under a printer's earlier name ("U1 Home") shows its current name ("Home U1").
- Window titles all read "Printer · What" ("Home U1 · Camera"), and Settings is called Settings.

## 0.9.24: reliability

- **A log:** `%APPDATA%\ForgeControl\forgecontrol.log` (2 MB, then `forgecontrol.1.log`). Startup, printers connecting
  and dropping, server and client links, PCs refused by the server, pairing, prints started or failing, re-slice
  fallbacks, profile sync, updates and crashes. Problems that used to be ignored silently are written here, once per
  outage, never every retry. Keys and tokens are never written. (Crashes used to go to `error.log`.)
- **Settings can't be lost to a crash any more:** settings are saved whole and swapped in, with the previous copy kept
  as `settings.bak.json`. A damaged `settings.json` is kept aside and the backup is used, instead of starting over
  with the setup guide. Queues (`run.json`) are saved the same safe way.
- **⚙ Settings → Diagnostics:** each printer's link (and why it's down), the server or client link and paired PCs,
  Forca profile sync, updates, and problems since start. **Copy diagnostics** puts a report on the clipboard (versions,
  status, latest log lines; no keys or tokens); **Open log** opens the log.
- The log warns when two Forca printer profiles send to the same printer.

## 0.9.23: print stats

- **Stats** in the top bar (next to Printers and Gallery): print history across every printer for the last 30 days,
  90 days, 12 months or all time.
  - Headline numbers: prints (finished / cancelled / failed), hours printing, filament used, % finished.
  - Hours printing per week (per month for longer ranges), stacked by printer, with the exact numbers on hover and
    **Show numbers** for a table.
  - A table per printer: prints, hours, filament, finished %, cancelled, failed, longest print, last print.
  - The most printed Gallery projects.
- It comes from each printer's own history, so it counts prints started anywhere (ForgeControl, Forca, the printer's
  screen). Filament for a cancelled print counts only what was used.

## 0.9.22: console and macros

- The printer window has a **Console & macros** tab:
  - **Console:** the printer's recent console (Moonraker's backlog), then live replies. Type G-code or a macro and press
    Enter; ↑ ↓ bring back earlier commands. While printing or paused, and for restarts, it asks before sending; an
    emergency stop (M112) never waits.
  - **Macros:** the printer's macros with their descriptions, searchable. Click to run (it asks first, showing what the
    macro does); the pencil puts it in the console to add parameters. Hidden macros (starting with `_`) aren't shown.

## 0.9.21: the printer window

- **Details** on each printer card opens that printer's own window:
  - **Files:** everything on the printer with its picture, print time, filament, date and size; search, show only
    ForgeControl's uploads, **Print** (after a bed-clear check), **Delete**, the printer's free space, and **Clean up
    uploads…** to remove the copies ForgeControl sent (the Gallery keeps the originals).
  - **History:** every job the printer recorded, with totals (prints, hours, % finished, filament) and **Print again**.
  - **Temperatures:** bed and each toolhead, now and target, with quick values, **Set**, **Off** and **Cool down**.
    Locked while printing.
- Fixed the job picture on printer cards, alert cards and Save to Gallery for prints in the printer's ForgeControl
  folder (the U1 gives picture paths from the top of its storage, not the file's folder).

## 0.9.20

- **The printer's screen shows the print's picture, not the rabbit**, for prints sent from the Gallery or a queue.
  Files sliced with Forca's built-in Snapmaker profiles lack the `; generated by OrcaSlicer 2.5.0 on Forca` line that
  lets the printer recognise them; ForgeControl now adds it to the printer's copy while uploading (the Gallery's file
  isn't changed). A file already on the printer without it is replaced the next time it's sent.

## 0.9.19

- The main window opens where you left it: same size and position, and maximized if it was. If that spot is no longer
  on any screen (a monitor was unplugged), it opens centred as before.
- Coming back from the tray or from minimized keeps it maximized.

## 0.9.18

- The version is in the title bar ("ForgeControl Server 0.9.18") and the tray icon's tooltip.
- Fixed garbled dots ("Â·") in the alert pop-up's header line.

## 0.9.17: a public update feed

- The update feed has its own web address, so ForgeControl updates anywhere, not just on the
  tailnet. It's served by its own read-only app on the NAS through a Cloudflare tunnel and holds nothing but the
  signed releases.
- Copies on 0.9.16 switch to it by themselves: the signed `latest.json` names the new address (`moveTo`).

## 0.9.16: updates from the NAS

- **ForgeControl and ForgeControl Server update themselves from the update feed** on the NAS: they check every 6
  hours (and 30 s after start), and **Update to x.y.z** appears at the top right when there's a newer version. An
  update is installed only if its `latest.json` is signed with the release key and the download matches the SHA-256
  in it. Clients still update from their server.
- ⚙ Settings → **Updates**: when it last checked, **Check now**, and the 6-hourly check on/off.
- `publish-release.ps1` builds, signs and posts a release to the feed.
- The Gallery sorts by project number (1, 2, 3…) by default. A sort you pick is remembered.

## 0.9.15

Cleanup release: no new features.

- Removed the leftover code from the dropped "print with other filaments" feature: re-slicing with other filament
  profiles, saved filament versions, and the Print window's filament-profile endpoint. Versions saved in old
  `project.json` files are kept untouched.
- Forca's command line no longer leaves `00000.log` files in whatever folder ForgeControl was started from.
- The app says "PC" everywhere (not "laptop"), and the Server and clients window no longer describes features as
  "coming in the next update".
- Publishing writes `dist\ForgeControl-Setup.exe` directly.
- README rewritten as a user guide, DESIGN.md brought up to date, and this changelog added.

## 0.9.14: move the server

- **Make this PC the server…** (Server and clients, on a client): copies the whole Gallery, Forca profiles master and
  queues over Tailscale with progress, and resumes if interrupted. It then moves the server's settings (printers,
  paired PCs, pop-up PCs, alerts), turns the old server into a client and takes over.
- For two weeks the old server answers clients with "moved to …" and they switch by themselves.

## 0.9.13

- Fixed the title of the alert pop-up.

## 0.9.12: add to queue

- **Add to queue** in a plate's window: pick the printer and toolheads, queue the plate, and the window closes so you
  can add the next one. Plates wait for that printer in the order added; nothing starts until **Bed is clear,
  start next**.

## 0.9.11: print with

- **Print with**: each filament row lists the toolheads that hold the same material. The gcode is renumbered
  (`…_T2toT3.gcode`), not re-sliced. In the project window it's chosen per printer and saved with the queue.
- 5+ color projects: tools T4–T6 (which a 4-head U1 doesn't have) are put on a free head with the same material.
- The Print button closes the plate and project windows and shows the printer. The useless **Change…** button is gone.

## 0.9.10

- Pick a different slot for a filament, as long as the material matches.

## 0.9.9

- Fixed a missing `cover.png` when a project's first plate came from a finished print.

## 0.9.4 – 0.9.8

- **Delete…** on a Gallery card (to the Recycle Bin on the PC that keeps the Gallery).
- **Open in Forca** on a Gallery card, with saves going back into the project and **Save As** offering a new project
  (0.9.6).
- **Updates through the server** (0.9.7): a client offers **Update to x.y.z** when its server is newer and installs it
  quietly.

## 0.9.2 – 0.9.3: back to "projects are made in Forca"

- Removed swapping filament types, moving parts to other toolheads, Claude changing projects, print from what's
  loaded, and remembered filament versions (built in 0.8.0–0.9.1). They caused more problems than they solved.
  ForgeControl now prints as sliced, re-slices only for the other printer's profile and Z offset, and checks the
  material in each slot (color is free).

## 0.7.0: one set of Forca profiles

- The server's Forca presets are the master copy, backed up in the Gallery with the last 10 versions of each.
  Clients keep their own Forca in step every 30 s and send their edits back.

## 0.6.0: standalone setup

- A clean first run for a new user: just this PC, no Nextcloud, NAS or Tailscale. Printers without an ACE work.

## 0.5.0: plate runs through the server

- Multi-plate runs, rename and new projects from a client; the next-plate banner on every PC; a per-printer choice
  of PC for pop-ups of prints started outside the app.

## 0.4.0: printing through the server

- Clients print single plates through the server (re-slicing there), save finished prints on the server, and see
  the "finished, not saved yet" banner. The "finished" pop-up shows only on the PC that sent the print.

## 0.3.0: server and clients

- ForgeControl, ForgeControl Server and ForgeControl Client; pairing with a 6-digit code; a client browses the
  server's Gallery. The installer, the setup guide, and the version in the window.

## Before 0.3.0

Built in order: live printers and cameras, notifications and the tray, ACE controls (load/unload, RFID,
filament info, dryer), saving prints to the Gallery, Print again with re-slicing for the other printer,
multi-plate projects and the queue, the Claude panel, and the chamber light.
