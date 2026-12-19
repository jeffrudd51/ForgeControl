Anycubic Kobra S1 - info for the S1 support work (collected 2026-12-18)

Model: Kobra S1 Combo
ACE units: 2 (Moonraker's mmu object reports 8 gates; gate 0 is empty, the other 7 are loaded)
Anycubic firmware: V2.7.2.7_1.4.3_1.4.3
Rinkhals: installed. Klipper runs rinkhals_gklib.cfg, and Moonraker has Rinkhals' kobra and mmu_ace
  components. Version: 20261101_01 (read from the Rinkhals screen on the printer)

Web UI: http://PRINTER opens Mainsail. Fluidd is on port 4408 and Mainsail on 4409.
  Port 8080 is MJPG-streamer.
Camera: yes. http://PRINTER/webcam/?action=stream gives an MJPEG stream
  (multipart/x-mixed-replace), and ?action=snapshot gives a 1280x720 JPEG.

Files 1-5 are the five Moonraker pages, saved as returned. Removed: the webcam uid.
There were no addresses, serial numbers or tokens in them.

State when collected: print_stats.state = "error", message "nozzle diameter mismatch".
The last job was sliced for "Anycubic Kobra S1 0.2 Nozzle", but the printer reports a
0.4 mm hardened-steel nozzle. Nothing was printing. No commands were sent to the printer.
