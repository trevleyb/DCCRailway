# Hardware check

A step-by-step check of the service on the real NCE PowerCab (USB v7) and PowerPro (serial-USB). Each step says what
to type at the `dcc>` prompt and what you should see. Tick it off, and note anything odd: the log file has the detail of every command and fault.

## Before you start

1. Find the ports: `ls /dev/tty.usb*` (plug the interfaces in one at a time to tell them apart).
2. Edit `DCCRailway.Cli/Samples/nce.json` and fill in every `FILL IN` value: ports, AIU cab numbers, a loco, a Tortoise,
   a light, two BD20 inputs and a Light-It address. If only one system is connected, delete the other connection and
   anything pointing at it.
3. Check the file: `dotnet run --project DCCRailway.Cli -- config check DCCRailway.Cli/Samples/nce.json`
   It should print `config OK`. Fix anything it reports.
4. Start: `dotnet run --project DCCRailway.Cli -- run DCCRailway.Cli/Samples/nce.json`
   Note the `log:` path it prints. Keep that file open in another window if you can.

Optional quick pass first: run with `--script DCCRailway.Cli/Samples/hardware-check.txt`. It sends one of each command
and exits; if it reports `line N: …`, start there.

## Steps

| # | Type | Expect | What it proves | OK? |
|---|---|---|---|---|
| 1 | `status` | Both connections `Connected`, no reason column text | Ports open, adapter settings right | |
| 2 | `power off` then `power on` | Track power goes off and back on (loco lights, booster LED) | Power opcodes 0x8B / 0x89 (from JMRI, never tried) | |
| 3 | `turnout tortoise-1 thrown`, then `turnout tortoise-1 normal` | Tortoise moves to the diverging route, then back | Accessory fix: thrown now sends 0x04. If it moves the wrong way, your wiring compensated for the old bug | |
| 4 | `light test-light on`, then `off` | Light follows. If backwards, add `"invert": true` to it in nce.json | Light polarity | |
| 5 | `signal pro:301 aspect 0`, `1`, `2`, … | Note which number shows red, yellow, green, flashing | Light-It aspect numbers: put them in nce.json under `aspects` | |
| 6 | `signal light-it Stop`, `Approach`, `Clear` | Light-It shows the matching lamp | Named aspects through the signal system | |
| 7 | `loco test-loco speed 20 fwd`, `speed 20 rev`, `speed 40` (no direction), `stop` | Loco moves forward, reverses, speeds up still in reverse, stops | Throttle, and that no direction keeps the current one | |
| 8 | `loco test-loco fn 0 on`, `fn 0 off` | Headlight on/off | Functions | |
| 9 | Put a loco on the BD20 track for `bd20-1`, then lift it off | Live line: `test-block` occupied, then clear. `sensors` shows `bd20-1` on, then off | AIU polling, active-low decoding, blocks across two systems | |
| 10 | With nothing on the track, type `sensors` | Every configured sensor shows clear (not `?`) | First AIU read reports every input | |
| 11 | `watch`, move a loco onto/off a BD20, press Enter | Every event scrolls past | Event stream | |
| 12 | Run the loco slowly, type `estop` | Loco stops at once | E-stop jumps the queue | |
| 13 | Run the loco, type `estop --power` | Loco stops and track power goes off. `power on` afterwards | E-stop with power cut | |
| 14 | Run the loco on the PowerCab system, unplug its USB cable | Live line: `cab` Faulted with a reason. Commands to `cab` fail at once with a clear error; `pro` keeps working | Fault isolation | |
| 15 | Plug the USB back in, wait a few seconds | `cab` back to Connected by itself (retries at 1, 2, 5, 10, 30 s) | Reconnect | |
| 16 | Run a loco, press Ctrl+C | `stopping…`, loco stops (stopOnDisconnect), the program exits | Clean shutdown | |

## If something fails

- Wrong AIU cab numbers: the USB v7 only answers some cab numbers. Change `aiuAllowedCabs` and the poller `cab` in
  nce.json.
- No reply / timeouts: check port, baud (PowerPro default 9600) and the interface's own settings; the log has the detail.
- Copy the relevant part of the log into the conversation and we'll fix it from there.
