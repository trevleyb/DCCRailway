# Web app build: where things stand (2026-12-22, evening)

Read this first when picking the work up. The spec is `docs/superpowers/specs/2026-12-14-web-app-design.md`; each
phase's plan is in `docs/superpowers/plans/`.

## State

- `main` has every phase of the spec: Phase 9 is merged and pushed. 9A, the packet analyser as a listen-only connection,
  plus the rebuilt connection page, at `282793f`. 9B, the turntable (`turntables.json`, `POST /api/turntables/{id}/turn`,
  an Accessories › Turntables tab, the wheel on the Status board), merged after this file.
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
5. **Next:** the user's hardware testing and UI feedback (see State).

## Deferred minors (from the 9B review)

- Renaming a turntable forgets where its bridge is (the carry looks up the new id); a reopened connection keeps it.
- A turn whose send fails leaves its 10 s expectation, which can name the asked-for bay for a hand-cab command two bays share.
- Two route bays Active together (one route inside the other) leave the wheel on whichever was published last.
- An event published between an edit's build and its swap lands in the old tracker: one missed bridge move.

## Deferred minors (from the 9A review)

- A heard change within 10 s of a client's command on the same target carries that client's cause in the log (CauseBook.Stamp).
- No test that a roster entry added later shows a heard loco's state.

## Deferred minors (from the command station plugins review)

- Misspelt keys inside `settings` are ignored (`"aius"`: AIUs silently not polled); `JsonUnmappedMemberHandling.Disallow`
  for settings would report them.
- The connection test and the unsaved cab bus scan run a settings connection's AIU polls (`Pollers = []` no longer stops
  them), against "never with pollers".
- Settings that cannot be read are replaced by defaults on the first edit in a plugin's screen; only the banner warns.
- On an edit page, the devices panel follows an unsaved change of id or kind of system (Find devices then answers 404).
- A connection saved under a plugin's alias (`"PowerCab"`) gets no devices panel (its screen is found by alias, its panel
  only by name).

## Deferred minors (from the 8A review)

- A client cancelling mid-session is traced as safe (the main still comes back, the gates release) but has no test.
- The main is refused after every restart until power is turned on in the app: the NCE has no power query, so the state is
  not known. Seed it, or say so on the Decoder screen (8C).
- A stale power state can switch the track on: if the app turned power on and the PowerCab's own handheld then turned it
  off, a session ends by sending `9F`. Needs the hardware check.
- An NCE `'0'` reply ("not supported, or not in programming mode") is shown as "the decoder did not answer: is a loco on the
  programming track?", which misleads on old firmware.
- No test of a read whose value byte is `'!'`, `'0'` or `'3'` (the validator reads them correctly).
- A slow NCE read still faults the connection (one adapter timeout for every command); the main now comes back on reconnect,
  but the rest of that session's CVs fail. A longer timeout for programming commands alone would avoid it.
- A layout switch mid-session: the new connection of the same name is refused "busy" until the old session ends.

## Deferred minors (from the 7C review)

- A file that lists a system name twice, or two Layout Editor drawings with the same name (or names that map to the same
  panel file, or to none), gives two New items with one id, so the whole batch fails the checker; skip the second with a reason.
- A file mixing hardware systems (`NT12` and `LT12`) puts both on the one chosen connection, where they clash on address 12;
  say so when the file has more than one system prefix.
- A one-sensor turnout whose feedback sensor is not imported loses its feedback with no notice (two-sensor ones get one).
- A label's `size` of 0 or less is passed through to the text piece unchecked.
- "N references … dropped" counts every lookup (a crossover with a missing block adds up to 5), not each missing item.
- JMRI's first NCE sensor, `NS0` (AIU 1:1), is skipped as having no address, as the DCCPanelController import also does.

## Deferred minors (from the metro map review)

- In a metro style, Plan settings' line swatches (and "a line gives its colour") don't match Run trains, where the mains
  are the style's colours; say so there when the current style is metro.
- A lines style declares no `--dcc-plan-*` tokens, so a lines preview inside a metro page would inherit them; harmless
  today (StylePreview draws with `--dcc-track-*`), but lines styles could declare them `initial`. The main-1/main-2 values
  repeat the track-west/east expressions in `StyleTokens.Of`.
- Metro's "other" track in dark (`#4C5A6B`, the existing soft track) is about 2.2:1 on the dark map: visible but faint.
- The demo layout has no `main-2` track, so no reference image shows the eastbound colour (unit tests cover it).

## Deferred minors (from the dark mode review)

- The installed throttle app's splash (`Throttle.Wasm/wwwroot/manifest.webmanifest`) still uses the old `#E3E7DF`; use
  `#EDF1F7` (a manifest can't follow dark mode).
- No dark check of a Radzen data grid (Roster, Accessories): the mapping (header and stripes panel, hover panel-2) looks right
  but no test or image covers it; add a dark check of `.rz-data-row` and the grid header on /accessories.
- A very dark accent (e.g. `#101820`) leaves accent fills (primary buttons, the page pill, check boxes, a focused field's
  border) at about 1.3:1 against the dark panel: their words read, their edges vanish. Warn below 3:1, or outline accent
  fills in dark.
- `--rz-on-warning`, `--rz-on-info` and `--rz-on-danger` are fixed white; on dark's light warning/info/danger colours they'd be
  unreadable (1.2–2.7:1). Nothing in the app uses Radzen alerts, tooltips, badges or validators today.
- The Routes page's switch "off" knob (white on `--rz-base-400`) is 2.2:1 in dark: visible but weak.
- `var()` in SVG presentation attributes is checked only in Chrome; believed fine in current Safari, not verified.

## Deferred minors (from the styling step 5 review)

- A corrupt baseline (empty, half-merged, a Git LFS pointer) gives a raw browser decode error, not a message naming the file.
- A size mismatch leaves an older `{name}-diff.png` in the screenshots folder beside the new actual.
- `--update-screenshots` rewrites all 18 baselines even when nothing changed (up to 5 px of noise), so git sees churn;
  write only the ones that would fail.
- `ScreenshotCheckTests` clears `DCC_UPDATE_SCREENSHOTS` on teardown instead of restoring it; a whole e2e run with the
  variable set passes only by test order. (`--update-screenshots` runs only `LookChecks`, so it is safe.)
- `ScreenshotCheckTests` writes `missing-actual.png` and `size-actual.png` into the real (git-ignored) screenshots folder.
- No automated test of `MatchAsync` failing on a same-size difference and writing `-actual`/`-diff` (covered by
  `CompareAsync`'s test and a manual check).
- Baselines follow the installed, auto-updating Chrome: a rendering change fails many checks at once; put the browser's
  version in the failure message.
- Only `.dcc-layout-name` is masked by default; adding Connections (the event log's times) to `LookChecks` needs a mask.
- `Comparison.Share` divides by zero for a 0×0 image (not possible with a real screenshot).

## Deferred minors (from the styling step 4 review)

- (The stop-button and text-on-accent coverage gaps are answered by `LookChecks` in step 5.)

## Deferred minors (from the styling step 3 review)

- The pressed area chip's border uses the accent (about 2.6:1 on Signal orange's soft fill); the check mark carries the state.
- "Works" in the connection test is the style's accent, which on Signal orange reads like a warning: give success its own colour.
- `.dcc-button--plain`'s border is faint (about 1.3:1), as in the mock-up.
- `ThrottleDriverTests.The_notice_clears_on_the_next_command` failed once under a full run and passed alone: flaky.

## Deferred minors (from the styling step 2 review)

- A turnout number's tap circle (r 27) reaches almost to the next row's track; on double track a tap meant for the next track
  throws the turnout. Try r 22, or keep the hit inside the piece's cell.
- A hold key pressed and dragged off leaves its press pending, so the next plain click (a desktop screen reader's) is lost.
- A tag that is not a button still catches taps, so tapping that piece's centre shows no path (`pointer-events: none`).
- Every turnout change redraws the whole deck, even with no path shown.
- Emergency stop with a refused token says nothing (the page goes to sign-in).
- A hold key held from the keyboard does not look pressed; only its word changes.
- Space on an SVG button (track, train tag) also scrolls the page.
- The all-panels grid builds the topology once per panel on each config change.
- A walk that hits the 500-piece cap reads "comes back here".

## Deferred minors (from the 7A and 7B reviews)

- Stock and trains share the global id space: a clash is refused late as "duplicate id 'x'" with no kind, and a train
  cannot take its lead loco's id. Decide whether trains/stock get their own id space.
- Stock and train lists sort ordinally ("10" before "9"); the roster sorts naturally (`Board.CompareNatural`).
- A long unbroken id in a stock or train row can overflow at 390 px.
- No top-bar item is current on `/stock` and `/trains`.
- Block tag form: the Train choice stays chosen after the tag is typed over; it does not refresh if trains change.
- The car form accepts a length of 0 or less (the server refuses it clearly).
- No live announcement after a train item moves.
- `LocoPicture`'s `LocoId` parameter also carries a car id (rename to `ItemId`); `Edits.UsesOf`'s doc comment is out of
  date; picture wording says "loco" where it means "loco or stock" (a comment in `CommandEndpoints.cs`, the README row).
- No OpenAPI test for `/api/stock/{id}/image`; a redundant folder check in `LocoImages.DeleteIfUnused`.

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
