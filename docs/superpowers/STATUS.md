# Web app build: where things stand (2026-12-22, late)

Read this first when picking the work up. The spec is `docs/superpowers/specs/2026-12-14-web-app-design.md`; each
phase's plan is in `docs/superpowers/plans/`.

## State

- `main` has every phase of the spec: Phase 9 is merged and pushed. 9A, the packet analyser as a listen-only connection,
  plus the rebuilt connection page, at `282793f`. 9B, the turntable (`turntables.json`, `POST /api/turntables/{id}/turn`,
  an Accessories › Turntables tab, the wheel on the Status board), merged after this file.
- 2026-12-22 late, the finishing pass (branch `web-finish`, merged): a connection's card and page show the command
  station's version once it connects (`ConnectionVersionRead`; no Test needed); the Connections page's lower sections are
  cards; fields are no longer bold; and the deferred minors of every review below are fixed, bar the few left at the end of
  this file with why.
- 2026-12-22 evening: the user is not happy with the UI yet. They say the PowerCab connection "isn't right": it does not
  scan devices, and it does not show the version correctly. They will test everything on their layout next. Start from
  their findings.
- Hardware facts: the PowerCab 1.65's USB interface reports 7.3.4, now named "USB interface 7.3.4: a Power Cab 1.65 or
  later". An AIU answers on cab 6 but reads all 14 inputs on; the poller now warns about that. On a Mac, use the `cu.`
  port, not `tty.`; the page lists cu first and warns on tty.
- **Hardware checks waiting for the user:**
  - the analyser's baud rate and its line format against a real DCC packet analyser;
  - NCE accessory numbering (address 1 = decoder 1, output 1?);
  - a handheld-driven loco shown on the board through the analyser;
  - AIU cab 6: polarity and the all-on warning;
  - "Find devices on the cab bus" on 7.3.4, and the "this computer" mark;
  - the turntable's bay addresses on a real turntable decoder, and whether a repeated same-state accessory command is
    reported (bays at the two ends of the bridge rely on it).
- The only local change is the user's own `DCCRailway.sln.DotSettings.user`. Never commit it.

## Done

Phases 1A to 6C, then:
- **7A** (`f2a081b`): rolling stock (`stock.json`) and trains (`trains.json`) on the server — checks, renames carried
  into trains, removal refused while a train lists it, stock pictures under `images/stock/`.
- **7B** (`098eb73`): web pages — Locos / Rolling stock / Trains tabs (`/roster`, `/stock`, `/trains`), a car's page with
  picture, trains built by dragging (with Add/Up/Down/Remove buttons too), a train chosen as a block's tag on Run trains.

## Next, in order

1. **Styling pass (design agreed 2026-12-21).** The look is set in `docs/superpowers/specs/2026-12-21-web-look-design.md`,
   with the mock-up's source in `docs/superpowers/mockups/2026-12-21-look/`.
   - **Step 1 done:** style tokens and Settings › Appearance (plan `2026-12-21-web-style-1-tokens-and-appearance.md`):
     `styles.json`, four built-in styles (Cobalt the default), each device's pick, the existing palette pointed at the tokens.
   - **Step 2 done:** Run trains and the throttle (plan `2026-12-21-web-style-2-run-trains-and-throttle.md`): the grid page,
     gap-drawn turnouts with circled numbers (hideable), tap a track to see where it leads, amber for occupied, dashed and
     faint hidden track and tunnels, block ticks, tap a train to drive it, the speed dial, Reverse / Stop / Forward, toggle
     and hold keys, Emergency stop on the phone, and the throttle app's style pick.
   - **Step 3 done:** the Status board (plan `2026-12-21-web-style-3-status-board.md`): state colours (amber only for
     occupied, grey and dashed for not known, the style's colour for thrown and on, a dark outline for a set route), the
     controls in the new look, the board as a grid of cards, and the light top bar with the power lamp.
   - **Step 4 done:** the editing pages (plan `2026-12-21-web-style-4-editing-pages.md`): one button system (the main
     action in the style's colour, the rest pale, Remove in red words, never a red fill), fields alike with their labels
     above, links and check boxes in the style, every tab selected the same way, list rows and forms as cards, the panel
     editor in the style, a lit panel button in the style's colour, and no colour left from the old palette.
   - **Step 5 done:** screenshot checks (plan `2026-12-21-web-style-5-screenshot-checks.md`): `LookChecks` compares Run
     trains and the throttle in all four styles, and the Status board and the editing pages, with reference images in
     `test/DCCRailway.Web.E2E/baselines/mac/` (made on macOS only; other systems skip). `scripts/test.sh
     --update-screenshots` remakes them when a look change is meant. The step 4 review's small fixes went in first.
   - **Dark mode done** (plan `2026-12-21-web-dark-mode.md`): each style's `mode` (off, on, follow the device; the built-ins
     follow the device), a dark set of tokens worked out from each style, every colour drawn (Radzen's greys, the plan's SVG)
     on the tokens, the Appearance preview in light and dark, and dark reference images in `LookChecks`. Known limit: a
     layout's own line colours are not changed in dark; the demo's brown yard line (`#6D4C41`) is the faintest on the dark map.
   - **Metro map done** (plan `2026-12-21-web-metro-map.md`): a metro style (Transit, or a layout's own) draws `main-1` in
     its westbound colour, `main-2` in its eastbound colour and every other line soft grey, on Run trains, the panel editor and
     the throttle app; a lines style keeps the layout's own line colours. Not built from the mock-up: thicker metro mains (the
     width is also the glow, gap and trace geometry) and a set route drawn slate with a white core (Run trains doesn't draw a
     set route on the plan yet).
     The panel editor always shows the lines' own colours, so painting one line over another shows.
2. **7C done** (plan `2026-12-22-web-7c-jmri-panel-import.md`): a JMRI panel file (`jmri-panel`) imports turnouts, sensors,
   lights, blocks with their detectors and routes with their turnouts, by system name (the same ids as the DCCPanelController
   import), and each Layout Editor drawing as a panel, proposed as the whole-layout drawing. The drawing's limits: track is
   snapped to 45° (Trevor's file: 29 squares drawn approximately, said in a notice), its 6 curves are drawn straight, and the
   turntable, sensor and signal icons, shapes, slips and double crossovers are left out. Signal masts are not imported.
   **iTrain and Rocrail are not built:** no file in either format was at hand to confirm it can be read.
3. **Phase 8, decoder settings**, in three plans:
   - **8A done** (plan `2026-12-22-web-8a-cv-programming.md`): CV read and write on the programming track and on the main,
     on the NCE connection and the simulator, through `POST /api/programming/read`, `/api/programming/write` and
     `/api/locos/{id}/cvs` and the typed client, with a `CvProgress` event per CV. Refused (409): a programming track in use,
     the programming track while a train on that connection moves, the main with the power off. The NCE CV commands had the
     command byte last and a write expected a two-byte reply; both fixed.
     **Hardware check for Trevor:** with a loco on the PowerCab's programming track, `POST /api/programming/read` with
     `{"cvs":[1,29]}` should answer its address and CV 29. If reads time out, raise the connection's adapter `timeoutMs`
     (the programming track answers slowly). Not known yet: whether the PowerCab over USB takes these commands at all.
     A long read through the web client waits up to 2 minutes (the client's long bound); 8C must keep a request within it.
     The final review's fixes: a power the app does not know counts as on, so a session puts the main back; a session cut
     off by a fault puts the main back when the connection returns; trains can't be started on a connection while its
     programming track is in use.
   - **8B done** (plan `2026-12-22-web-8b-decoder-definitions.md`): the server reads the user's own JMRI decoder folder
     (`--decoders <folder>`, else the usual JMRI install places; includes read from the folder only, never the network):
     whole and part CVs, choices, short and long addresses, split values, kept to the models JMRI keeps them to; the rest
     counted as left out. `DecoderValues` (in the Api project, so the browser has it) turns a setting into CV values and
     back. Decoders are identified by CV 8 and CV 7. Saved copies per loco in `cv-snapshots/`. Endpoints `/api/decoders`,
     `/api/decoders/definition`, `/api/locos/{id}/cv-snapshots` and the typed client. Trevor's Mac's JMRI install reads in
     full: 3749 decoders, 375570 settings, about 18 s. Deferred minors from the 8B review: choices are not filtered by
     include/exclude; splitVal's own min/max/default, the `CV="13,14"` form and offset/factor are not used (the last two left
     out and counted); a choice value wider than its mask is cut off on write; two saves of one loco in the same second can
     give a 500; a decoder file broken between list and read gives a 500, not a 404; the first concurrent lists each build
     the list; include paths are checked as text (a symlink in the folder could point outside it).
   - **Command station plugins done** (plan `2026-12-22-command-station-plugins.md`, done before 8C at Trevor's ask): each
     kind of command station is a plugin with its own settings (`settings` in a connection; old `adapter`, `pollers` and
     options still read), its own connection screen in the web app (`DCCRailway.Controller.*.Web`; a plugin without one gets
     the generic fields) and its own endpoints (`/api/connections/{id}/<route>/…`, `/api/plugins/<route>/…`). First use:
     **Find devices on the cab bus** on an NCE connection's page (cabs and their locos, computer interfaces, AIUs and their
     inputs, from the command station's cab memory, read only); the simulator answers with a pretend cab bus.
     **Hardware check for Trevor:** on the PowerCab (1.65) over USB, a connection's page › Find devices on the cab bus should
     list the PowerCab itself (cab 2 or the cab it answers as), the USB interface at 3 as "this computer", and any AIU; and on
     a PowerPro over USB if one is to hand (version 7.3.6, not confirmed to allow memory reads: it should say so if not).
     Not known yet: whether flags byte 101 reads the same on every firmware.
     Also to check: whether driving a train while a scan runs over USB moves the USB board's memory pointer between a scan's
     `0xB3` and its `0xB5` (the scan would read a wrong cab page; it is read only, so nothing is changed).
   - **The apps on a phone (fixed):** both apps stuck on "Loading…" when opened from another device
     (`http://192.168.x.x:8081/`): a browser leaves `crypto.subtle` out of a plain-http page that isn't on its own machine,
     and the .NET runtime will not start without it. `_content/DCCRailway.Web/js/insecure-page.js` supplies the one thing
     the runtime uses (a SHA-256 digest) on such a page only. Checked in WebKit as an iPhone; `InsecureAddressTests` in the
     browser suite.
   - **8C done** (plan `2026-12-22-web-8c-decoder-screen.md`): a loco's **Decoder settings** page (`/roster/{id}/decoder`):
     the decoder chosen from the user's files or identified from CV 8 and 7; settings in plain words with their CVs; Read all
     (8 CVs a request, so each stays well inside the client's 2-minute bound) with progress and Stop; edits kept as a diff
     and written only where changed, on the programming track (through the loco's own connection) or on the layout; saved
     copies saved from what was read and restored into the changes; a try-it strip on the layout. The power note covers the
     8A minor (power not known after a restart): the page says to turn power on, and the server decides.
     **Hardware check (Trevor):** on the PowerCab's programming track, Identify and Read all a real decoder (with your JMRI
     folder as `--decoders`), change Accel, Write, read again; then on the layout write Accel and feel it with Try it.
4. **Phase 9 done:** 9A, the packet analyser (plan `2026-12-22-web-9a-packet-analyser.md`); 9B, the turntable (plan
   `2026-12-22-web-9b-turntable.md`).
5. **The finishing pass done** (no plan: the deferred minors of every review, see State).
6. **Next:** the user's hardware testing and UI feedback (see State).

## Left deferred (after the finishing pass)

Every review's deferred minors were fixed in the finishing pass except these:

- **8A, needs the hardware:** a stale power state can switch the track on (the app turned power on, the PowerCab's own
  handheld turned it off, a session then ends by sending `9F`).
- **8A, rare:** a layout switch mid-session: the new connection of the same name is refused "busy" until the old session ends.
- **8B** (listed with 8B above): choices not filtered by include/exclude; splitVal's own min/max/default, `CV="13,14"` and
  offset/factor not used; a choice value wider than its mask cut off on write; two saves of one loco in one second can 500;
  a decoder file broken between list and read gives 500; concurrent first lists each build it; include paths checked as text.
- **Kept as they are (rulings):** stock, trains and the rest share one id space (the duplicate-id message now names what
  holds the id); JMRI's `NS0` is skipped as having no address, as the DCCPanelController import does; a lines style
  declares no `--dcc-plan-*` tokens (harmless: previews draw with `--dcc-track-*`); `.dcc-button--plain`'s faint border is
  the mock-up's; the accent-fill warning in dark is below 2:1, not 3:1 (three built-ins are 2.2 to 2.5 and show well).
- **Not checked:** `var()` in SVG presentation attributes in Safari (checked in Chrome and WebKit-as-iPhone only); no
  reference image shows `main-2` (the demo has none; unit tests cover it).
- **From the finishing pass's final review (narrow windows):** a turntable renamed in the same edit as a bridge move made
  between the edit's build and its swap: the tracker catches up, but nothing is published, so the page shows the old bay until
  the next move; a version read that finishes while its connection is being renamed is dropped (no version until it
  reconnects); no test drives `WithAnswerTime`'s serial-port branch (the fake adapter is not a `SerialAdapter`); a Stop all
  during a CV read still waits for the CV being read to answer (up to 10 s): the command station answers it before it acts
  on anything else, so a stop sent sooner (as before, at 2.5 s) only got muddled with that answer. Since then the stop ends
  the session: no further CV is sent, and a power off is no longer undone by the session putting the main back; after a running connection is renamed, programming on the main says its power is not known (the desk looks the
  power up under the old name; this was already so before the pass).
- **Performance, not seen to matter yet:** every turnout change redraws the whole deck; the all-panels grid builds the
  topology once per panel on each config change.

## How the work is run

- Each phase: write a plan in `docs/superpowers/plans/`, commit it, build it in a worktree branch task by task with
  tests written first (watched failing), keep a ledger of decisions, then one final review by a fresh reviewer, one fix
  pass for Critical/Important findings (each with a failing test first), merge `--ff-only` to main, run
  `scripts/test.sh` on main, push, remove the worktree and branch, and report the decisions and deferred minors.
- The user has authorised merging and pushing without asking each time.
- Commits end with a `Co-Authored-By:` trailer naming the model.
- The .NET 11 SDK is at `~/.dotnet`: `export PATH=$HOME/.dotnet:$PATH` before any `dotnet` command; run `dotnet test`
  with `< /dev/null`. Run the worktree's own `./scripts/test.sh`, not main's copy (main's tests main).
- A single browser test: `dotnet test test/DCCRailway.Web.E2E -e DCC_E2E=1 --filter "FullyQualifiedName~Name"`.
