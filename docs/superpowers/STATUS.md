# Web app build: where things stand (2026-12-23)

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
- 2026-12-23, the AIU view (spec `specs/2026-12-23-aiu-view-design.md`): each AIU an NCE connection watches shows its 14
  inputs live, with input and sensor numbers, the sensor set up on it, and on (green) / off / not read yet. It shows in each
  AIU's row on the connection's page: the full strip on a wide screen; on a phone 14 small lamps that open it in a popup
  (user, 2026-12-23: not on the Connections cards). Every sensor number the server hears is in the snapshot
  (`Readings`), set up or not. The USB cab scan now finds devices (flags at 70, cabs 2–10). Next: the visual refresh
  (user: "both" look and navigation, sidebar on a computer and tab bar on a phone; cooler than locolink.io, not a copy).
- 2026-12-23: Test on a connection page treats /dev/tty.X and /dev/cu.X as one port, so testing a running connection's port
  under its other name no longer opens it again (it failed as "the port is not there"). A port that cannot be opened is
  logged in one line, without a stack trace. A port change takes effect on Save (close, then open the new one).
- **2026-12-23, the visual refresh (approach C: rebuild to the prototype).** Spec `specs/2026-12-23-web-refresh-design.md`;
  the binding look is `mockups/2026-12-23-refresh/prototype.html`; the parts R1–R10 are in
  `plans/2026-12-23-web-refresh-index.md`, each part's plan written once the one before is merged.
  - **R1 done (the frame and shared parts):** the prototype's style values (`--dcc-on-bg`, `--dcc-topbar`, the lamp colours…,
    built-in backgrounds and radius 8); `css/dcc.css`, the shared parts' stylesheet; parts in `Components/Parts` (Lamp,
    SectionTile, Toggle, Segments, Strip with `js/strip.js`, PageHeader, Logo) and `Shell/Sections.cs`; the logo (the turnout on
    green) as favicon, phone and installed-app icons; the dark heading bar (logo, layout switcher, connection lamps with a count
    past four, clock, power, Stop all); the sidebar, the phone tab bar with More, and the search row (⌘K / Ctrl K; finds
    sections until R6); `LayoutRules.CheckAsync` in the browser tests, which every later part runs on its pages.
  - The old `TopBar` stays only for the driver page's shell (ThrottleLayout). Pages under the frame keep their old look
    until their part rebuilds them.
  - **R2 done (the track plan and the final piece types):** `PieceTypes` is final (25 types: straight, diagonal, corner,
    curve, crossing, bridge, tunnel-mouth, end-t, end-dot, link, the five turnouts (left, right, wye, three-way, slip), route,
    switch, button, light, signal, tree, building, platform, water, text); the old types and look fields are refused on load and
    the importers map to the final ones. Track runs on ways (`TrackLegs.Ways`/`SetWays`, `Away` for a link's far end): topology,
    trace, walk and signals use them, links join panels, end pieces are buffers. `RouteBand` gives the pieces a set route covers.
    `Web/Panels/TrackDrawing.cs` is the plan's geometry (breaks past the points, markers, end bars and dots, link arrows, tunnel
    mouths, bridge parapets, block tags). The plan draws in layers (route bands, glows, track, markers, controls, block tags,
    train tags); the plan card on Run trains has the panel strip, "N occupied", Legend, Full screen, Edit, and the legend line
    with Turnout numbers and Block names (device keys `dcc.plan.numbers`, `dcc.plan.names`, `dcc.plan.legend`). The editor
    makes every new type (R9 rebuilds it). `display.unsetLeg` is no longer drawn; it is kept so old files load.
  - **R3 done (styles, words for states, the set-route look):** `StyleConfig` gains `Shades` (the light set's exact colours: the
    four built-ins carry the prototype's table, so their light tokens are the prototype's exactly; a copy whose accent or
    background changes drops them), `Words` (a choice per kind: turnout, sensor, block, light, power, not known; `WordChoices`;
    Cobalt's are the default, Heritage says Normal / Reverse) and `RouteLook` (band, line or none). A sensor can have its own
    words (`SensorConfig.Words`, on its page). `StateWords` turns a state into the style's word; `Shell/StyleWordsScope`
    cascades it and the device's style round both shells, and every chip, the plan's labels, the train-tag form and the power
    button say them (lower case in chips and labels). The plan draws a set route as the style says (a soft band, a dark line
    in `--dcc-accent-edge` over the track, or nothing) and its legend key follows. Settings has the prototype's seven tabs
    under a Settings title; Appearance is the styles table, "How <style> draws the plan" and a preview with the dark mode;
    Words (/settings/words) sets the words of a style of the layout's own. Browser checks in `StyleRulesTests`.
  - **R4 is split into R4a and R4b.** **R4a done (the four list pages):** shared parts in `Components/Lists` (`ListTabs`,
    `ListFilter`, `DetailsCard`, `LampWord`, `RowActions` as a two-part control, `SignalHold`, `TurntableTurn`); chips draw
    as a lamp and a word (`AsLamp`) in a table's Now column. Accessories is a tab per kind with counts, a name-or-address search
    and area tabs, a fixed-column table (`AccessoryRows`: Name, Area, Wired to, two kind columns, Now, action) and a 260 px
    details panel (`?item=` picks). Roster has Locos / Rolling stock / Consists tabs, a badge-and-name table (virtualised),
    a photo-and-facts panel, and Drive (`throttle?loco=`); a loco has a Decoder field. Status is cards of small squares by
    area, with Routes, Trains moving and Connections down the side and title pills (occupied blocks, trains running).
    Connections is same-height cards (Link and Power lamps; System, Port, Version, AIUs), filter tabs by kind, the add card
    last (a button per plugin: the add page takes `?plugin=`), then the log and phones. Browser checks in `ListRulesTests`.
  - **R4b done:** a server started on one folder keeps its siblings as layout sets (the folder's parent is the root unless
    `--layouts` says otherwise; a folder whose name is no layout name keeps one layout); `/api/layouts` carries each layout's
    plugins, AIU count and every problem, and the root. Layouts is the prototype's table (Name, Folder, Last saved,
    Connections, Check, Switch / Loaded / See problems) with the count and root in its foot; New and Copy open from the title.
    The heading bar's switcher shows a lamp and when each was saved. Routes is a list (Route, Area, Sets, Now, Set) with the
    picked route on the right: its panel with the route lit and its turnouts ringed (`PanelView.Ringed`), what it sets in
    order with the step note, Set this route / Rehearse (in place) / Edit, what can set it, and its clashes; yard ladders are
    cards below. Trains and Rolling stock take the Roster title and tabs as tables; Signal systems and Rule books are two table
    cards; Lines (Settings › Plan) is a table. Browser checks in `ListRulesTests`.
  - **R5 done (the item pages, §2d, §9):** `EditFrame` draws the title as `PageHeader` with the item's section tile (worked out
    from its noun) and an `Actions` slot; sections are cards with one header bar; Save and Cancel bottom left, Remove bottom
    right. The loco page: ← Roster, Drive and Decoder settings in the title; The loco (photo with its fields), How it is
    driven (DCC address, Long / Short, Runs through, Decoder), Function keys (`FunctionKeys`: F0–F28 in two tables, Name on the
    throttle, Behaves as, ★ for Favourites; `LocoFunction.Favourite` is new, omitted when false), Note. Decoder settings: the
    title "Decoder settings · GP9" with ← GP9; where the loco is (segments), the decoder, Identify and Read all across the
    top; the groups down the left (`DecoderGroups`, from each setting's first CV and its words); changed rows tinted with an
    accent bar; the changes, the try-it strip and saved copies on the right. E2E `ItemPageRulesTests`.
  - **R6 done (the quick-actions bar):** `Shell/QuickActions` finds locos, turnouts, routes, lights, blocks, sensors, signals,
    turntables and sections (exact id, then starts with, then id or name contains; at most 8), each with its actions: Open,
    Drive, the turnout's and light's two states in the style's words, Set. A verb first ("throw t1", "reverse t1" when the
    style says Normal / Reverse, "drive gp9") makes that action the one Enter does; with none Enter opens. `SearchRow` lists
    them (Up / Down pick, Escape closes), sends through the session, and says what was sent ("Turnout t1: thrown"), or that
    nothing was while not connected. E2E `QuickActionsTests`.
  - **R7 split (ruling):** R7a momentum and the brake on the server, the driver page, the throttle app removed; R7b the
    web throttles (plug-ins, 290 px, the diesel cab, full screen, the phone view).
  - **R7a done:** `Service/Throttles/LocoMotion` eases each loco on one 100 ms timer (momentum 0–10, 2 s a unit from stop
    to full; brake Minimum 6, Service 15, Full 35 steps a second, Emergency an e-stop); `RailwayService.DriveLocoAsync` and
    `Motion`; any other speed, stop, e-stop or Stop all ends the ease. `POST /api/throttles/{session}/locos/{loco}/drive`
    on both ports; the client's `ThrottleDriveAsync`. The throttle app (`DCCRailway.Throttle.Wasm`, `--throttle-web-root`)
    is gone: the throttle port serves the main web app and sends `/` to `/drive` (`Pages/Drive.razor`, ThrottleLayout).
  - **R7 split again (ruling):** R7b the card, the pages of keys, full screen and the driver bar; R7c the diesel cab §1d
    (⚙ mapping, the cab driving through `ThrottleDriveAsync`, full-screen cab, landscape).
  - **R7b done:** throttle kinds are plug-ins (`Components/Throttle/Kinds/ThrottleKinds`: simple, diesel, functions; the
    card renders `Kind.Body`); every kind is a 290 px card (100% on a phone) with the badge, Change, ⚙ (look and name) and
    ⤢; the simple cab is the prototype's (the step beside its arc, "STEP · FORWARD", the slider, ← Reverse Forward →, Stop
    this train); keys come in pages of 8 (`FunctionPaging`, `FunctionPages`: ‹ title dots ›, swipe); ⤢ fills the window
    with Stop all and ⤡ in the corner, Escape leaves, the screen kept awake (`wwwroot/js/throttle.js`); the card's old
    Emergency stop block is gone (Stop all is in the bar); `/drive` has the heading bar in its driver form (no switcher, no
    Find).
  - **R7c done:** the diesel cab is the prototype's §1d on the style's dark panel (`DieselCab`, `CabHandle`): aux, LINK lamp,
    horn (held), 3 + 3 side buttons round an LCD (name, FWD/REV/N, step, notch, brake, bell), the Throttle notches (top to
    IDLE), bell, Reverser (REV/FWD locked while moving, N always), Brake (REL to EMERG), rear and front light switches (OFF
    DIM BRT DITCH), More functions (the pages of 8, ‹ Back to the cab). A notch, the reverser or the brake sends one
    `ThrottleDriveAsync`: the server eases with the setup's momentum preset and brake position. The ⚙ set-up
    (`DieselSettings`, `State/DieselSetup` + `DieselSetups`, kept on the device per loco or for every diesel; defaults from
    the function names). Full screen is the cab edge to edge with Stop all and ⤡ in its corners and an FN key; sideways it
    lays out in two columns.
  - **R8 done:** a turntable is set up as the prototype's §10c: steps round the circle (2–72, `TurntableSteps`), which have
    a track (typed as ranges or clicked on the preview's circle), both ends or one, and each step with a track named, turned
    by an accessory or a route, joined to a block (`TurntableBay.Join`, a setting, followed on rename) with Turn to it. Each
    bay's own angle is gone (no converter). The page's check lists unjoined steps live. A resizable `turntable` panel piece
    draws the pit, the bridge and a stub at each step with a track (dashed while unjoined); track run into it is joined, not
    loose (`TrackTopology.TurntableEnds`); a traced path stops there. The web says "step" where it said "bay". The demo's
    turntable is the prototype's (18 steps, 1–6, 10–12, 15–18) on the Yard panel, with ten stall blocks.
  - **R9 done:** the panel editor is the prototype's §10 and §10b. Every change is saved as it is made (`ItemEditor.Continue`;
    `EditFrame` AutoSave: the saving line and Done in the title row). The page has the panel tabs with + Add a panel, the modes
    (Select and move, Draw track, Paint blocks with Block or Line, Trace a route, Erase), Grid, Undo, Redo, zoom 50–200% and Fit,
    and a dot grid. Three columns: the palette (`PiecePalette`: Not placed first with counts, then the §10b groups drawn as the plan
    draws them, searchable, click or drag onto a cell, the landing cell green), the plan with the plan check (a fix button per row),
    and the picked piece: its name and cell, Turn (R) ⟲ ⟳ 45°, Flip (F), Size in cells with a corner handle, Show its number,
    Hidden, Copy, Remove (Del). Drag the picked piece to move it (track never onto track). Trace a route shows the way and what it
    sets, and "Make it a route" opens the route page with it traced.
  - **R10 done, the refresh is finished:** one stylesheet. fascia.css's rules still in use (most of it) now open dcc.css, in
    their old order, before the refresh's own; 100 dead rules and the first look's top bar (TopBar) went. `EveryPageTests` measures
    all 49 pages: at 1300 × 900 the layout rules hold with no sideways scroll; on a phone nothing scrolls sideways and every
    control is at least 44 px. The screenshot set of every page, computer and phone side by side, is
    docs/superpowers/screenshots/2026-12-24-refresh/index.html (remade by `DCC_E2E=1 DCC_SCREENSHOT_SET=1` ScreenshotSetTests).
  - **R11 done (2026-12-25), the plan and the type as the concept draws them:** the user judged R10's plan far from the prototype
    and the concept, so the plan is drawn one unit a pixel (full screen and Small still scale), 13 px Barlow Semi Condensed Bold
    (now shipped, not faked), slate track with the line's colour as a thin stripe (a metro style hides it; the editor shows it),
    white turnout rings (none with numbers off), round whole-name route pills, one bridge across its pieces, block tags 22 from
    their own track that never overlap or cross track, the link button past its arrow, a signal's name beside its lamp. The type
    is the concept's scale (body 15, titles 30, card headings 20, buttons 15/600, speed 64), measured by `TypeScaleTests`. Run
    trains is two columns, cards as tall as they hold; the throttle's loco name never cut; no empty key slots on one page.
    `LookCompareTests` (DCC_COMPARE=1, DCC_COMPARE_LAYOUT for a layout folder) pictures the app beside the prototype; the
    comparison is docs/superpowers/screenshots/2026-12-24-r11/index.html. The concept (Main.dc.html) needs a support.js the repo
    does not keep, so it cannot be pictured. No final reviewer ran on R11: the user asked to merge.
  - **R12 done (2026-12-25), the throttles as one list:** the device keeps one list of throttles (`ThrottlePrefs.SlotsAsync`,
    `dcc.throttle.list`; t1, t2…, at most 8; a device from before keeps run-1, run-2 and phone if they remembered anything; a new
    one has one). `ThrottleSet` shows it: stacked on Run trains (a sideways scroll-snap track, so a swipe moves between them,
    dots that follow it via js/stack.js, + Add throttle), all shown on the Throttle page (as many 290 px cards a row as fit, Add
    as a tile). Every throttle keeps its session shown or not; Remove asks first when it drives a loco; the last cannot be
    removed; a train tapped on the plan goes to the throttle shown. Run trains' plan and trains moving share one column, so a
    tall throttle leaves no gap under the plan. The driver page (/drive) keeps its own `phone` slot (R13: the old slots are copied into t slots, never adopted).
  - **R13 done (2026-12-26), the review of R11, R12 and Accessories, fixed:** a fresh Opus reviewer found no criticals and eight
    importants, all fixed with tests, with most minors. Plan: block tags keep off upright track, crossings and every other piece,
    and sit beside upright track; a link's button is always beyond its arrow, the drawing growing to hold it (small drawings keep
    their grid and draw the arrow only); a signal's name off its post; a bridge joins only one along its line; a turnout not known
    keeps a small dashed ring with numbers off; wide letters a whole em; the browser's text size honoured. Throttles: renamed when
    their place changes (no two share a name), inert out of view, the stack as tall as the one shown, the list mended and followed
    across tabs (stack.js `follow`), Drive never doubles or replaces a loco. Accessories: start-up words from
    `TurnoutConfig.StartupState()`, a light's Output (Inverted / As wired) instead of a made-up start, no empty fact lines, one Tab
    stop with arrow keys (js/rows.js), "Waiting for the layout…", no form for an unknown kind. Kept on purpose: the plan's fixed
    1:1 scale (the user's R11 choice), not the plan's 40–60 px range.
  - **JMRI signals and an Import button (2026-12-26):** the JMRI panel import brings its signal masts. A signal-head mast becomes a
    signal with a head per JMRI head: a DCC head an aspect decoder on its address (the head's own number for each colour), a
    double-turnout head lamp outputs on its two turnouts, which are then not turnouts; a virtual mast has no heads. Each mast type of
    the signal system is a signal system (`chelsea-and-balmain-single`, `-double`, `-dwarf`, `-virtual`), its aspects from the
    profile's `resources/signals/{system}/appearance-{type}.xml`, else a basic Stop, Approach and Clear with a notice. The importer
    takes a zip (panel file plus appearance files, or the whole profile folder); the Import page's "Add signal system files" zips the
    chosen panel file with them, since they live in another folder. Formats are grouped by system, `?format=` picks one, and
    Accessories has an Import button (`settings/import?format=jmri-panel`). Not imported: signal mast logic (80 in Trevor's file),
    a mast's disabled aspects, other mast kinds. On Trevor's current files: 93 signals, 4 systems from his appearance files, 69
    turnouts (24 are yard-signal lamps), no mast skipped. Tests use made-up appearance files, not JMRI's.
  - **More command stations (2026-12-26, branch `controllers`):** five new plugins, each the usual three projects
    (`Controller.<kind>`, `.Api`, `.Web`), on a shared base: `LinkSettings` (serial/USB or network, answer time), `ByteLinks`
    (the port or TCP stream) and `StreamConnection<T>` (framer, read loop, request and answer, faults to the reconnect loop).
    The web app's `LinkConnectionScreen`/`LinkFields` give each its fields. **None is tried on hardware yet**: each is tested
    against a scripted station built from the published protocol (DCC-EX's commands, Digitrax's LocoNet PE, Lenz's
    XpressNet 3.6, ESU's ECoS PC interface, Märklin's CS2 CAN protocol 2.0).
    - `DCCEX` (alias `DCC-EX`): USB at 115200 or WiFi/Ethernet on 2560. Power, throttle (F0–F68), turnouts and lights as
      accessories, signal aspects, sensors (`<Q>`), programming on the track and on the main. Waits up to 8 s for an
      Arduino that restarts when the port opens.
    - `DigitraxLocoNet` (`LocoNet`, `Digitrax`): a PR3/PR4/LocoBuffer at 57600 with RTS/CTS, or an LbServer (JMRI) on 1234.
      Locos through slots (asked, null-moved to in use, 128 steps; handed back as common on close); F9–F28 as DCC packets;
      switches on then off; aspects as extended-accessory packets; input reports as sensors; other throttles' switch
      requests are heard as turnout changes.
    - `LenzXpressNet` (`XpressNet`, `Lenz`): LI-USB (57600), LI101F (19200, no FF FE header) or LI-USB-Ethernet on 5550.
      Power and its broadcasts, 128 steps, function groups to F28, accessories 1–1024, feedback modules as sensors (8 per
      module address, from 1). No signal aspects.
    - `EsuECoS` (`ECoS`, `ESU`): network on 15471. Loco objects found or added (DCC128) and taken with force, released on
      close; switches through manager 11; S88 modules (manager 26) read and followed. No signal aspects.
    - `MarklinCS` (`CS2`, `CS3`, `Marklin`): network on 15731, 13-byte CAN frames. DCC locos (speed out of 1000, direction
      only when it changes), accessories DCC or Motorola as set, S88 events as sensors (a Link S88's as device × 1000 +
      contact), power known from the go/stop the station repeats. No signal aspects.
    Tests: `test/DCCRailway.Controller.Plugins.Test` (one fixture per plugin), `PluginScreenTests` in Web.Test, and the
    server's plugin list in `SystemEndpointTests`. First thing to do on real hardware: Test on the connection page, then
    power, one loco, one turnout, one sensor.
  - **Sounds and build warnings (2026-12-26, branch `sounds`):** Settings › Appearance has "Play sounds on this device" (on until
    turned off, kept in local storage as `dcc.sounds`). The shell (`SoundCuesHost`, in both layouts) compares the railway's
    snapshot on each item change (`SoundCues`): a turnout reaching a position it was not at clicks, a light going on or off
    plays a switch, track power changing beeps; an error notification plays the warning sound; turning sounds on plays the
    start-up sound. A layout loading or the link coming back is silent. The same sound within 90 ms plays once. The files
    (`wwwroot/sounds`) are the DCCPanelController iPad app's, the user's own GPL-3.0 project. A browser plays nothing until
    the page has been touched. The warnings `scripts/server.sh` showed (LocoNow, PieceFields, SearchRow, Strip, and
    DecoderLibrary's) are gone.
  - **The user's Chelsea and Balmain layout** is at `~/railways/chelsea-and-balmain`, outside the repo (never commit it): a
    PowerPro on serial with AIUs on cabs 47–49; its port still to be chosen. A PowerCab test layout is the user's to build.
- **2026-12-26, Panels and the launcher (branch `panels-area`, merged):**
  - Panels is its own sidebar section. The editor: press and drag any piece, Shift and box picking with shared fields
    changed together, a colour picker, a hand over pieces, the plan check folded, Grid dots and Full screen.
  - Zoom (Fit, Width, steps) on Run trains and Status, kept per panel on each device; none on a phone.
  - Lights, switches, buttons and routes on a panel show a label: their own, else the name of what they work.
  - Roster: a loco with DCC address 0 imports with a warning and cannot be driven; import notes start folded.
  - **The launcher** (`src/DCCRailway.Launcher`, `dcc-launch`): an Avalonia window and a command line that check the
    install, layout and ports, ask what they need, start and stop the server (`--stop-on-input-close`), open the browser
    and show status and the log; its settings in `launcher.json` (`DCC_LAUNCHER_SETTINGS` overrides). `package.sh` makes
    DCCRailway.app and dcc-launch.exe. The `.sh` run scripts are gone.
  - **Asked next (user, 2026-12-26):** a JMRI parity check, track lengths and train position from speed and sensors;
    accessory programming for the Smail/Switch-It (CV548, 556, 584, 546); and an easier, diagram-led signal setup
    (proposed: a step-by-step "Add a signal" around a clickable mast drawing, with one address per aspect as a third
    head kind). Waiting on the user's pick.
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
   turntable, sensor and signal icons, shapes, slips and double crossovers are left out. Signal masts are not imported (since 2026-12-26 they are: see JMRI signals below).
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
     full: 3749 decoders, 375570 settings, about 18 s. The 8B review's deferred minors were fixed on 2026-12-23: choices follow include/exclude and
     their mask; a split value's own min/max/default, the `CV="13,14"` form (two CVs, low first) and factor/offset (shown =
     stored × factor + offset) are read; two saves at once each keep their copy; a file broken after listing is a 404 naming
     it; the list is built once; an include through a link that leads outside the folder is not read. Its review found a choice
     with no value numbered by its place; JMRI makes it one more than the choice before (QSI CV 25, TCS CV 117 wrote the wrong
     value): fixed, with a split value's default taken from the variable (JMRI reads none from splitVal) and its range kept to
     the factor's steps. Left: an include whose link target differs in case from the folder's is refused on a case-blind disk.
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
- **Kept as they are (rulings):** stock, trains and the rest share one id space (the duplicate-id message now names what
  holds the id); JMRI's `NS0` is skipped as having no address, as the DCCPanelController import does; a lines style
  declares no `--dcc-plan-*` tokens (harmless: previews draw with `--dcc-track-*`); `.dcc-button--plain`'s faint border is
  the mock-up's; the accent-fill warning in dark is below 2:1, not 3:1 (three built-ins are 2.2 to 2.5 and show well).
- **Not checked:** `var()` in SVG presentation attributes in Safari (checked in Chrome and WebKit-as-iPhone only); no
  reference image shows `main-2` (the demo has none; unit tests cover it).
- **From the finishing pass's final review (narrow windows):** a Stop all
  during a CV read still waits for the CV being read to answer (up to 10 s): the command station answers it before it acts
  on anything else, so a stop sent sooner (as before, at 2.5 s) only got muddled with that answer. Since then the stop ends
  the session: no further CV is sent, and a power off is no longer undone by the session putting the main back.
- **Performance, not seen to matter yet:** every turnout change redraws the whole deck; the all-panels grid builds the
  topology once per panel on each config change.

## Backlog (asked for, not yet designed)

- **Test an AIU from its row (Trevor, 2026-12-23):** click one of an AIU's input cells on the connection page to make that
  sensor read on or off as if the wire had changed, and watch the layout react (the block shows occupied, signals and
  anything else that follows the sensor change), then let it go back to what the hardware reports.

- **Layout sets in the heading bar (Trevor, 2026-12-23):** test, demo, main, club and so on. Switching, new and copy
  already work (`/layouts`), but only when the server is started with `--layouts <folder>`. Wanted: a layouts folder by
  default so no flag is needed (the single config folder becomes the first layout in it), and the layout's name in the
  heading bar opening the list to switch from (refused, with its problems shown, for a layout that fails the check).

- **Throttles as plug-ins (Trevor, 2026-12-23):** each throttle type (Simple, Diesel cab, and later ones such as steam)
  is a plug-in, the way connections are: its own code (how its controls turn into speed, direction and function
  keys), its own settings page (what each control sends, notches, momentum; per loco or for every loco of a kind) and its
  own UI for a computer, a phone and full screen. New throttle types and looks can then be added without touching the
  rest of the app. The visual refresh mock-ups show Simple and Diesel cab.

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
