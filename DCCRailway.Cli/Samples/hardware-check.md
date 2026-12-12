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
| 17 | On the box with the NCE, split the config (`dcc config split DCCRailway.Cli/Samples/nce.json <folder>`) and start `dcc-server <folder>`; from another machine run `dcc connect http://<box>:5000 --token <t>`, then `status`, `power on`, `turnout tortoise-1 thrown` | Same output as step 1 and 3 at the prompt; the Tortoise moves; unplug the network cable: the prompt says `server unavailable`, plug it back and it recovers by itself within a few seconds | `dcc connect` against a real server and NCE, and recovery after a lost link | |

## Signal rules and turnout position

These steps check the rule engine against real hardware: a Tortoise with AIU feedback, and a Light-It driven by rules.
They are manual checks; nothing here is automated.

Set up first:

1. Wire the Tortoise's spare contacts to a free input on the PowerPro AIU (the input should be on when the Tortoise is
   thrown).
2. Make `DCCRailway.Cli/Samples/rules/hw-test.rules`:

   ```
   # One Light-It head, driven by the hardware-check block and Tortoise.
   book "hw-test"
   stop "Stop"

   aspects
     Clear    = main green
     Approach = main yellow
     Stop     = main red

   pattern test-signal(next, turnout)
     when turnout is unknown -> Stop
     when next is occupied   -> Stop
     when turnout is thrown  -> Approach
     otherwise               -> Clear
   ```

3. In `nce.json`:
   - add `"ruleBooks": [ "rules/hw-test.rules" ],` at the top level;
   - give the Tortoise a startup position and its feedback input (FILL IN the AIU cab:pin from step 1):
     `{ "id": "tortoise-1", "connection": "pro", "address": 12, "startup": "normal", "feedback": "5:2" }`;
   - put the Light-It on the book and bind it: change its `"system": "test"` to `"system": "hw-test"` and add
     `"rules": { "pattern": "test-signal", "next": "test-block", "turnout": "tortoise-1" }`. Its `aspects` numbers
     (row 5 of the table above) stay as they are.
4. `config check` should print `config OK` with no warnings. If the input reads backwards in step 18, add
   `"feedbackInvert": true` to the Tortoise.

| # | Type | Expect | What it proves | OK? |
|---|---|---|---|---|
| 17 | Quit `dcc`. Throw the Tortoise with a handheld, then start `dcc` again (block empty) | Shortly after `pro` connects the Tortoise moves back to normal. The Light-It shows red (`light-it → Stop`) until the contacts confirm, then green (`light-it → Clear`). `status` shows `tortoise-1` normal | Turnout `startup` set, and signals waiting for feedback | |
| 18 | `turnout tortoise-1 thrown`, then `turnout tortoise-1 normal` | Each time: the Light-It goes red at once and stays red while the Tortoise moves (a few seconds), then shows yellow (thrown) or green (normal) when the contacts confirm. `signals` then shows `light-it` on rules and in step | Feedback is the truth, not the command | |
| 19 | Type `watch`, throw the Tortoise with a handheld or fascia button, press Enter | `turnout tortoise-1 position unknown (feedback)`, then about half a second later (the turnout's `feedbackSettleMs`) `turnout tortoise-1 position thrown (feedback)`. The Light-It goes red for that moment (`light-it → Stop …`), then yellow (`light-it → Approach …`), without any command from `dcc`. Put it back to normal the same way | Throws the service didn't send are seen through feedback | |
| 20 | Unplug the Tortoise's feedback wire, type `turnout tortoise-1 thrown`, then `watch` at once | After about 10 s: `turnout tortoise-1 feedback mismatch: …`. The Light-It stays red. Press Enter, plug the wire back in, `turnout tortoise-1 normal` | The mismatch warning; the turnout stays unknown | |
| 21 | Put a loco on the `test-block` track, then lift it off | Light-It goes red, then back to green (or yellow if thrown). `why light-it` names the rule line and what `next` and `turnout` read | A rule-driven signal on the Light-It | |
| 22 | `signal light-it Approach`, put a loco on the block, lift it off, then `signal light-it release` | The Light-It stays yellow while held, whatever the block does; `signals` shows it `held`. On release it goes straight back to what the rules say | Holds and release | |
| 23 | Unplug the PowerPro's USB adapter, wait for Faulted, plug it back in | On reconnect the Light-It is sent its aspect again without any command (watch the `→` line) | Signals are resent after a connection recovers | |

## Live edit and turnout reset

These need a folder config (`dotnet run --project DCCRailway.Cli -- config split DCCRailway.Cli/Samples/nce.json <folder>`,
then `run <folder>`) with the Tortoise and Light-It from the section above, and the loco off the track.

| # | Type | Expect | What it proves | OK? |
|---|---|---|---|---|
| 24 | `add turnout {"id":"tortoise-2","connection":"pro","address":13,"startup":"thrown"}`, then `add signal <json of a second mast on a free Light-It address>` | Both print `ok`, with `config changed: turnouts` and `config changed: signals`. The new mast lights: it is sent its aspect. Nothing else changes: no Tortoise moves, the first Light-It stays as it was, and `status` shows `?` for `tortoise-2` | An edit while running sends NCE only the new mast's aspect | |
| 25 | `turnout tortoise-1 thrown`, then `reset turnouts pro` | `turnout tortoise-1 normal` and `turnout tortoise-2 thrown` print, then `ok`. Both Tortoises move to their `startup` position and `status` shows them known | `reset turnouts` sets every start-up position on NCE | |
| 26 | `add route {"id":"both","turnouts":[{"turnout":"tortoise-1","position":"thrown"},{"turnout":"tortoise-2","position":"normal"}]}`, then `route both set` | `route both setting` prints. The two Tortoises move one after the other, with a gap of `routeStepMs` (250 ms) between the commands that you can hear or see. Then `route both active` prints (once each Tortoise's feedback confirms, if it has feedback), and `route both` shows both turnouts at the position wanted. Throw one by hand and the route goes `inactive` | Setting a route on NCE: two accessory commands in order, with the gap | |

## If something fails

- Wrong AIU cab numbers: the USB v7 only answers some cab numbers. Change `aiuAllowedCabs` and the poller `cab` in
  nce.json.
- No reply / timeouts: check port, baud (PowerPro default 9600) and the interface's own settings; the log has the detail.
- Copy the relevant part of the log into the conversation and we'll fix it from there.
