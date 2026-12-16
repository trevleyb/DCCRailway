# DCCRailway web app (design)

Follows [the backend roadmap](2026-12-09-backend-roadmap-design.md) and builds on
[the server and API](2026-12-11-server-api-design.md). The look and behaviour of every screen is in the concept
canvas "DCCRailway web app concept" (https://claude.ai/artifact/XEeqCPMA3TC2fRCPz6eLbm). This document says what
gets built, in what order, and what each step needs from the back end.

## Why

The back end can now define and run a layout: connections, turnouts, lights, sensors, blocks, signals with rule
books, routes and a roster, all editable live through one API. The only way to use it is the `dcc` command line.

Trevor wants a web app that runs and controls the whole layout, is far easier to use than JMRI, his own iPad
panel app (DCCPanelController) and iTrain, and can be given away for free. His real layout, Chelsea and Balmain,
is the yardstick: 68 turnouts, 108 signal heads, 64 blocks, 58 sensors, 16 routes and six panels.

## Goals

1. **Run the layout from a browser:** see every turnout, block, signal, light and route, and change them, on a
   desktop, a tablet and a phone.
2. **Define the layout in the browser:** everything the config folder holds can be added, changed and removed
   without touching a JSON file.
3. **Drive trains:** a throttle page that works on a phone, with more than one throttle style.
4. **Draw the layout:** panels that show live state, an editor that is easier than DCCPanelController, and one
   drawing of the whole layout as well as each panel.
5. **Bring a layout in:** import Trevor's DCCPanelController file first, then JMRI rosters, then others.
6. **Program decoders:** read and write CVs in plain language, using decoder definition files the user brings.
7. **Cope with a big layout:** every list is grouped by area, searchable and compact. Nothing assumes a dozen
   items.
8. **Switch between layouts:** the server knows several layout folders and can stop one and load another from
   the browser.
9. **A throttle that stands alone:** its own port, installable on a phone's home screen so it opens full screen
   with no browser bars, with the throttle look chosen on that phone.
10. **Each phase ends in something Trevor can run** against the simulator and then against the NCE hardware.

## Non-goals

- User accounts and permissions. The server's single shared token stays.
- Settings per device or per person. Display settings belong to the layout. The one exception is which
  throttle look a phone uses: the looks are defined in the layout, the choice is kept on the phone.
- Running two layouts at once. One layout is loaded at a time.
- Shipping JMRI's decoder definition files. They are GPL v2; the user points the app at their own copy.
- An iPad app in this project. The front end is structured so one can follow (see Approaches).
- WiThrottle for phone apps (backend roadmap Phase 4), event logic (6), CS-01 and RailCom (7), DCC-EX and MQTT
  (8) and automatic running (10). They keep their own designs.
- Car forwarding, computer-side sound and a scripting language (roadmap Won'ts).

One roadmap Won't is reversed: "a DecoderPro-style decoder library" is now wanted, as bring-your-own definitions.

## Anti-goals (a failure even if it works)

- **The screen shows a state the server has not reported.** A tapped turnout shows "changing" until the event
  arrives. Unknown is shown as unknown, never as the last guess.
- **A throttle leaves a loco running** when its phone sleeps, loses Wi-Fi or closes the page.
- **Two throttles on one loco disagree.** A change made on one shows on the other at once.
- **Switching layout leaves a train running** or sends the old layout's commands to the new one.
- **The web app keeps its own copy of the layout.** The config folder is the only store. Panels, lines and
  display settings live there too.
- **An edit path that skips the config checker,** or a screen that hides a checker error. The checker's message
  is shown in full on the form that caused it.
- **Dashed track used for anything except tunnel or hidden track.**
- **Colour as the only signal of state.** Every state also has a word, a letter or a shape.
- **A screen that needs the manual.** Labels say what a thing does in plain words; CV numbers and addresses are
  shown but never the only name.

## Constraints

- **Stack:** C#/.NET 11. Blazor for the front end. Radzen Blazor components (the free, MIT-licensed set) for
  every standard control: buttons, inputs, tabs, data grids, dialogs, notifications, menus.
- **One API:** the web app uses only the public REST API and event stream. It has no private door into
  `RailwayService`.
- **The existing rulings still bind:** Unknown is the most restrictive; edits never move hardware; the checker is
  the single judge of a valid config; the BINDING concurrency rule.
- **Simulator first:** every screen works against `dcc-server` running `samples/layout-demo`, and tests run with
  no hardware.
- **The visual language is fixed by the concept:**
  - light "panel fascia" look, Barlow and Barlow Semi Condensed;
  - line colour is the user's choice (default red and green mains, dark yard track), width shows main or branch;
  - occupied is a glow behind the track, route set is a solid white centre line, both configurable in Settings;
  - thrown turnouts are a blue tint, not known is amber;
  - touch targets at least 44 px, text at least 13 px.
- **Free to give away:** no paid component library, font or theme.

## Approaches

Three ways to host the Blazor front end were considered.

| | A. WebAssembly, served by `dcc-server` | B. Interactive Server, inside `dcc-server` | C. Auto (server first, then WebAssembly) |
|---|---|---|---|
| Where the UI runs | In the browser | On the server; the browser holds a live circuit | Both |
| Talks to the railway by | The public API and event stream | Direct calls into `RailwayService` | Both paths must exist |
| Phone that sleeps or drops Wi-Fi | Page keeps its state and reconnects the event stream | Circuit is lost; the page must reload | Mixed |
| Load on a Raspberry Pi | Serves static files | A circuit and render state per open tab | Both |
| First load | Slower: a few MB of runtime, cached afterwards | Fast | Fast |
| Later iPad app | The same components run in MAUI Blazor Hybrid | Needs a rewrite to use the API | Possible, with care |
| Honest test of the API | Yes, it is the only way in | No | Partly |

**Picked: A.** This is Claude's call; Trevor asked for Blazor and Radzen and left the hosting model open. The
reasons: it keeps the roadmap goal of one backend API that every client uses; a phone throttle must survive a
sleeping phone; a Pi should not carry render state for every tablet in the room; and the components can be
reused in an iPad app. The cost is a slower first load, which the browser cache removes after the first visit.
B is the fallback if WebAssembly on .NET 11 proves too slow on an old tablet: the components are written against
an interface (`IRailwayClient`), so switching host is a change of wiring, not of screens.

Two smaller choices, also Claude's calls:

- **Panels are drawn as SVG by our own components.** Radzen has no track-plan control. SVG gives crisp lines at
  any zoom, real tap targets and accessible names. Canvas was rejected: it needs hand-built hit testing and has
  no accessibility tree.
- **A layout is a set of linked panels, not one large drawing with frames.** This matches Trevor's existing
  panels. The whole-layout view is a seventh drawing the user makes (or the import proposes), not a zoomed-out
  mosaic.

## Shape of the solution

### Projects

| Project | What it is |
|---|---|
| `src/DCCRailway.Api` | The types that cross the wire: the config records, snapshot, event records, `RouteState`, connection state, edit requests and results, JSON options. No file, serial-port or logging dependencies, so it loads in a browser. `Service` and `Controller` reference it. |
| `src/DCCRailway.Client` | Typed REST client, event-stream client and a live state mirror. Extracted from `DCCRailway.Cli/Control` (`RailwayApiClient`, `StateMirror`) so the CLI and the web app share one. Depends only on `DCCRailway.Api`. |
| `src/DCCRailway.Web` | Razor class library: every page and component. No hosting code. Depends on `DCCRailway.Client` and Radzen. |
| `src/DCCRailway.Web.Wasm` | The WebAssembly host for the full app: `Program.cs`, `index.html`, service wiring. Published into `dcc-server`'s `wwwroot`. |
| `src/DCCRailway.Throttle.Wasm` | A second, small WebAssembly host that contains only the throttle pages from `DCCRailway.Web`. Served on its own port. Carries a web app manifest and the Apple home-screen tags so it installs and opens full screen. |
| `test/DCCRailway.Web.Test` | bUnit component tests and state-mirror tests. |
| `test/DCCRailway.Web.E2E` | A small Playwright suite that drives the real app against `dcc-server` on the simulator. |

`dcc-server` gains static file hosting and a fallback route to `index.html`. The API stays under `/api`.

Extracting `DCCRailway.Api` is the largest part of Phase 0. Today the API types sit in `DCCRailway.Service/Api`
and reach into `Service.Config`, the rule diagnostics and `DCCRailway.Controller`'s event records, and
`RailwaySnapshot.Of` takes the live service. The records move; the code that builds them from the service
stays in `Service`. `RailwayApiClient` loses its Serilog and `Service.Turnouts` dependencies (it logs through
`Microsoft.Extensions.Logging` and gets its own exception types).

### How a screen gets its data

- One `RailwayState` service per browser tab holds the state mirror. It opens the event stream, takes the
  snapshot, applies numbered events and raises change notifications by item.
- Components subscribe to the items they show. A status board with 68 turnouts re-renders one chip when one
  turnout changes, not the board.
- Commands are plain API calls. The component shows "changing" from the moment of the call until the matching
  event arrives or the call fails.
- When the stream drops, everything shows not known, a banner says the link is lost, and the client retries
  every 2 s (the same behaviour as `dcc connect`).
- A config edit goes to `POST /api/config/edits`. A refused edit changes nothing and shows the checker's
  messages on the form. Each error gains an optional `kind` and `id` beside its text, so a batch edit (add a
  range, an import) can show each message against the right row. Field-level errors are not attempted.

### The throttle on its own port

- `dcc-server` listens on a second port (default: the main port plus one; `--throttle-port`, 0 turns it off).
- That port serves the throttle app and only the part of the API a driver needs: read the roster and state, the
  event stream, throttle sessions and loco commands, set a route, throw a turnout, power and emergency stop. It
  refuses every config edit, save, restart, import and layout switch. A visitor's phone can be given this
  address without being able to change the layout.
- It has its own optional token (`--throttle-token` or `DCC_THROTTLE_TOKEN`).
- **Full screen with no browser bars** comes from adding it to the phone's home screen. That works over plain
  HTTP on iOS and Android. Working with no network at all would need HTTPS and is not attempted.
- **Throttle looks:** the looks (Simple, Diesel cab, and any the user defines) are in the layout's `throttles`
  kind. Each phone remembers which look it uses, and which loco it last drove, in its own local storage.
- The same throttle pages also appear inside the full app on the main port.
- **Connect a phone by QR code:** a "Connect a phone" panel in the full app (on Connections) shows a QR code for
  the throttle port, and one for the full app. Scanning it opens the app already signed in.
  - The link carries the token after `#` (`http://<address>:<port>/#token=<token>`). A browser never sends that
    part to the server, so it stays out of the server log. The app stores the token, then removes it from the
    address bar.
  - The address must be one a phone can reach, not `localhost`: the server reports the addresses it listens on
    (`GET /api/server/addresses`, token required), and the panel lets the user pick when there are several.
  - The throttle-port code carries the throttle token, never the main one.
  - The code is the token: the panel says so, and shows the code only while it is open.

### Two throttles on one loco

- The server is the only holder of a loco's speed, direction and functions. Every change, from any client, is
  published as a loco event to every client, including the one that made it.
- A throttle draws what the server last reported. While a finger is on a control, that control follows the
  finger and ignores incoming values; on release it sends the value and goes back to following the server.
- So if throttle A sets speed 40, throttle B's lever moves to 40. If both are being dragged at once, the last
  release wins and both then show it.
- The names of the other sessions holding the loco are shown on each throttle.

### Switching layouts

- The server is started with a layouts root (`--layouts <folder>`), each sub-folder being one layout's config
  folder. Starting it with a single config folder, as now, still works and simply offers no other layouts.
- `GET /api/layouts` lists them (folder, layout name, when last saved, whether it passes the checker).
  `POST /api/layouts` makes a new empty one or a copy of an existing one. `POST /api/layouts/switch` loads
  another.
- A switch: checks the target folder first and refuses, changing nothing, if the checker fails; stops every
  loco; ends every throttle session; disposes the running service; loads the new folder; sends `restarted` and
  a fresh snapshot, which now carries the layout's folder and name. Turnouts are not moved, and the usual
  start-up rules of the new layout then apply. Track power is left as it is.
- The server remembers the last loaded layout in a small state file beside the layouts root, outside any
  layout, so it comes back to it after a reboot.
- In the app, the layout name in the top bar opens the list. Switching asks for confirmation and says that all
  trains will be stopped. Every open browser follows the switch, because every client gets the `restarted`
  event.

### Token

The token is entered once on a sign-in page and kept in the browser's local storage. It is sent as a bearer
header on API calls and as `?token=` on the WebSocket, which the server already accepts. The client must stop
setting an Authorization header on the socket, because browsers cannot. When the server has no token set, the
sign-in page is skipped.

### Radzen and the look

- Radzen's free Material base theme, with its CSS variables overridden to the fascia palette and Barlow.
- A thin set of our own components wraps the recurring patterns so screens stay consistent: `StateChip`
  (turnout, block, signal lamp), `AreaFilter`, `PanelView`, `WhyPanel`, `ConfirmBar`.
- Radzen's `DataGrid` carries the accessories and roster tables with virtual scrolling, so a 2,000-row roster
  stays quick.

### Screens

The eleven screens in the concept, in the order of the top bar: Run trains, Status, Throttle, Track plan,
Routes, Accessories (with Signal systems), Roster (with Decoder settings), Connections, Settings.

## What the back end must add

Each item is tagged with the phase that needs it. "Exists" means the API already does it.

### Config: new fields on existing kinds

| Change | Why | Phase |
|---|---|---|
| `name` (free text) and `area` (free text) on turnouts, lights, sensors, blocks, signals and routes | The concept shows "132 Track 3 West" in "Chelsea Yard"; ids stay as the stable key | 1 |
| `showLabel` (true, false or unset) on turnouts, blocks and signals | Per-item override of "show numbers on the plan" | 4 |
| `group` on routes, and `from`/`to` labels | Yard ladders shown as a grid of track by direction | 1 |
| `tags`, `owner`, `era`, `status` on locos | Roster filtering | 1 |
| Function `latching`/`momentary` exists; add `icon` | Throttle buttons | 2 |
| `length` on blocks (optional) | Stopping distances later; stored now so imports keep it | 4 |

### Config: new kinds

| Kind | Holds | Phase |
|---|---|---|
| `panels/` (one file per panel) | Grid size, pieces (track, turnout, signal, block paint, text, scenery, route button, link to another panel), which line each track belongs to, hidden-track flag | 4 |
| `lines` | Named lines with colour and width (default: two mains and yard) | 4 |
| `display` (in `railway.json` settings) | Occupied style and colour, route-set style and colour, unset-leg style, what is shown on the plan | 4 |
| `throttles` | Throttle styles: which controls, notch count, brake behaviour | 2 |
| `stock` | Rolling stock: name, type, road, number, length, tags, image | 7 |
| `trains` | A loco or consist plus stock, in order | 7 |
| `decoders/` (folder, not checked into the layout) | Path to the user's own decoder definition files | 8 |
| `cv-snapshots/` (one file per loco per save) | Saved copies of a decoder's values | 8 |

Every new kind goes through `ConfigValidator`, live edits and the all-or-nothing save, the same as the
existing kinds.

### State and events

| Change | Why | Phase |
|---|---|---|
| Event history: `GET /api/events/history?since=N` from a bounded in-memory buffer (`/api/events` stays the WebSocket) | The Connections log, and a client that reconnects without a full snapshot | 1 |
| Each event carries its cause where known (route, client, startup, hardware) | "What caused it" in the log | 1 |
| Route state is used as it is: `Inactive`, `Setting`, `Active`, worked out from the turnouts and never remembered | The white centre line and "which routes are set". Two routes whose turnouts both match both show as set, which is true of the track | exists |
| Throttle sessions: a client opens a session with a name, takes one or more locos, and sends a heartbeat. When the heartbeat lapses the server stops every loco that no other live session holds | The throttle anti-goal | 2 |
| Loco state lists the sessions that hold it. Two sessions may share a loco | "In use on Trevor's phone"; handing a train from one operator to another | 2 |
| Loco speed, direction and function changes are published to every client, including the sender | Two throttles on one loco stay in step | 2 (check what exists) |
| The snapshot carries the loaded layout's folder and name | Clients notice a layout switch | 1 |
| The sessionless loco commands stay, for `dcc` and scripts. The web throttle never uses them | Keeps the CLI and its tests unchanged | 2 |
| Train tag on a block: set and cleared by hand, carried in block state | "4472" on the occupied block | 4 |
| Observed commands from a listen-only connection are published as turnout and loco state with cause `hardware` | Packet analyser | 9 |

### Commands and services

| Change | Why | Phase |
|---|---|---|
| Serve the web app's static files | Hosting | 0 |
| Layouts root, `GET /api/layouts`, `POST /api/layouts`, `POST /api/layouts/switch`, last-layout state file | Switching layouts | 1 |
| Second listener for the throttle app with a restricted API and its own token | Standalone throttle | 2 |
| `GET /api/config/export` returns the config folder as a zip | Backup, on the import screen | 3 |
| Request and response schemas in the OpenAPI document | The typed client is checked against it | 0 |
| `GET /api/system/ports` (serial ports on the server machine) and `POST /api/connections/test` | Connection set-up without guessing device names | 1 |
| `PUT /api/locos/{id}/image`, and the same for stock | Roster pictures | 1 |
| Route rehearsal: `POST /api/routes/{id}/set?rehearse=true` returns what would move and what it clashes with | "Rehearse without moving anything" | 5 |
| Route clash check in the checker: routes that need the same turnout in different positions | Clash list | 5 |
| Topology from panels: joins between track, turnouts and blocks, worked out from the drawings and the links between panels | Trace a route; propose what a signal protects | 5 |
| Import: `POST /api/import/{format}` takes a file, returns a proposed batch of edits and a list of things it could not map; nothing is applied until the client posts the batch | Importers | 3, 7 |
| CV read and write on the programming track and on the main, with progress events (roadmap Phase 5) | Decoder settings | 8 |
| Decoder definition reader for JMRI's XML format | Plain-language settings | 8 |
| NCE packet analyser connection plugin (serial, listen-only) | Hear handheld cabs on a PowerCab | 9 |
| Turntable as an accessory kind: bays, each with an address or a route | The turntable panel | 9 |

Already in place and used as-is: config read and edit, check, save, restart; turnout, light, route, loco, power
and e-stop commands; signal hold, release and `why`; rule-book read and write; the simulator hooks; signal
systems with on, off and flash per lamp; `name` on locos and routes.

## Phases

Each phase lists the back-end work first, then the front end. Each ends in something to run.

### Phase 0: Foundations

- **Back end:** static hosting; OpenAPI schemas; `DCCRailway.Api` and `DCCRailway.Client` extracted, with the
  CLI moved onto them and its tests still passing.
- **Front end:** the three web projects; Radzen and the theme; app shell with the top bar, power, stop all,
  sign-in, link-lost banner; `RailwayState`; a bare Status page listing turnouts with working toggles.
- **Ends with:** open a browser on `dcc-server`, sign in, throw a turnout on the simulator, see it change in a
  second browser.

### Phase 1: See and define what the server already runs

- **Back end:** `name`, `area`, route `group`, loco tags; event history and causes; `kind` and `id` on edit
  errors; serial port list and connection test; image upload; the layouts root and layout switching.
- **Front end:**
  - Status board: turnouts by area as chips, blocks by detector, signals, lights, routes, trains moving,
    connections; "only what needs attention"; reset all turnouts.
  - Accessories: turnouts, lights, signals, blocks, sensors with area filter, search, add, add a range, edit,
    rename, remove; the `why` panel for signals.
  - Routes: list, yard-ladder grid, set, steps editor as a list.
  - Roster: locos with filter, sort, function names, picture.
  - Connections: add and edit, test, live log, practice layout (simulator).
  - Settings: layout name, default throttle connection, route step time.
  - Layouts: the switcher in the top bar; new layout, copy a layout, switch.
- **Ends with:** `samples/layout-demo` can be rebuilt using only the browser, starting from a folder that holds
  just its rule book and signal system. Those two get their editor in Phase 6; until then signals and masts are
  defined against rule books and systems that already exist.

### Phase 2: Throttle

- **Back end:** throttle sessions with heartbeat stop; `throttles` kind; function icons; the throttle port with
  its restricted API; loco events to every client.
- **Front end:** the phone throttle page (390 px wide and up); Simple and Diesel cab styles; pick a loco from the
  roster; two throttles side by side on Run trains; a throttle-style editor in Settings; the list of connected
  throttles on Connections, with a button to end one; the standalone throttle app, installable to the home
  screen, with the look chosen on the phone; "Connect a phone" with a QR code (needs the server's addresses
  from the back end).
- **Ends with:** drive two locos from two phones; put one phone to sleep and its loco stops within the heartbeat
  time; open the same loco on two phones, move the lever on one and watch it move on the other; confirm the
  throttle port refuses a config edit.
- **Not in this phase:** a ProtoThrottle-style cab beyond the Diesel style, and support for the physical
  ProtoThrottle. Whether its Wi-Fi receiver speaks WiThrottle is unverified; it belongs with roadmap Phase 4.

### Phase 3: Import the accessories

- **Back end:** the import endpoint; config export; a DCCPanelController importer for turnouts, blocks, sensors,
  signals, lights and routes (panels wait for Phase 4); a JMRI `roster.xml` importer.
- **The format:** DCCPanelController's file is one JSON document with `Turnouts`, `Routes`, `Blocks`, `Sensors`,
  `Signals`, `Lights` and `Panels`. Each panel has `Cols`, `Rows` and `Entities` (straight, corner, left and
  right turnout, labels, buttons, shapes) placed by `Col`, `Row` and `Rotation` in 45-degree steps. The source of
  truth is the app's own code at https://github.com/trevleyb/DCCPanelController.maui (`Models/` and
  `EntityConnections.cs`). Trevor's file is at `/Users/trevor/Downloads/ChelseaAndBalmain.json`; a copy with the
  embedded thumbnail images removed goes in `test/fixtures/` as the importer's test case.
- **Front end:** an import wizard: choose a file, see what will be created, fix what could not be mapped, apply.
  It reports what it noticed, for example "24 turnouts named Yard Signal look like signal lamps".
- **Ends with:** `ChelseaAndBalmain.json` imported; the Status board shows Trevor's 68 turnouts by area.

### Phase 4: Panels

- **Back end:** `panels/`, `lines`, `display`, `showLabel`, block `length`, train tags; the DCCPanelController
  importer extended to panels.
- **Front end, in three steps:**
  1. **View:** `PanelView` draws a panel from config with live state; Run trains with panel tabs, all-panels grid,
     previous and next, swipe, full screen; tap a turnout; links between panels.
  2. **Edit:** the plan editor: select, draw track by dragging, paint blocks and lines, place defined items from
     the "not placed" tray, scenery, undo and redo, plan check.
  3. **Whole layout:** a panel marked as the whole-layout drawing; Settings for lines, track states and what is
     shown.
- **Ends with:** Trevor's six panels imported and running live; one of them redrawn in the editor the way the
  concept shows.

### Phase 5: Routes from the plan

- **Back end:** topology from panels; route rehearsal; clash check.
- **Front end:** trace a route on a panel (tap start, tap end); the route highlighted with the white centre line
  when set; clashes; rehearse; route buttons on panels; "suggest routes from the plan".
- **Ends with:** the twelve Chelsea Yard routes built by tracing, and set from the panel.

### Phase 6: Signal systems and signals on the plan

- **Back end:** nothing new in the model (signal systems and rule books exist). Topology proposes what each
  signal protects.
- **Front end:** the Signal systems editor: aspects in order, each lamp off, on or flashing, the rule for each,
  "try it"; a guided editor for the common rules with the rule-book text one click away; join heads into masts;
  place signals on panels; the yard-signal conversion offered by the import.
- **Ends with:** a three-lamp system with a flashing-yellow aspect defined in the browser and shown on a panel.

### Phase 7: Rolling stock, trains and more importers

- **Back end:** `stock`, `trains`; JMRI panel import; iTrain and Rocrail importers only if a readable file
  format is confirmed (unverified today).
- **Front end:** Rolling stock tab; trains built by dragging; a train's name used as the block tag.

### Phase 8: Decoder settings

- **Back end:** roadmap Phase 5 (CV read and write), the definition reader, snapshots.
- **Front end:** the Decoder screen: plain-language settings with the CV number alongside, pending changes
  written as a diff, saved copies and restore, "try it" strip, programming track or on the layout.
- **Ends with:** read a decoder on the programming track, change its address and momentum, write only what
  changed, restore the saved copy.

### Phase 9: More feedback

- **Back end:** the packet analyser plugin; turntable accessory.
- **Front end:** the analyser on Connections as a listen-only source; the turntable wheel.

### Order and the backend roadmap

Phases 0 to 3 need only small additions to the server and come first. Roadmap Phase 4 (WiThrottle) can run
beside web Phases 1 to 3; they do not touch the same code apart from throttle sessions, which WiThrottle should
reuse. Roadmap Phase 9 (topology) is absorbed into web Phase 5, because the panels answer its open question of
how topology gets written.

### Agreed later, not yet placed in a phase

- **Real symbols and a styling pass.** The Status board as built in Phase 1A is a working test page: every item is a
  word chip. Later, items are drawn as what they are: a signal as a mast with its heads and lit aspect, a turnout
  as a small track diagram showing which way it lies, blocks, lights and connections with their own icons, using
  the same symbols the panels draw in Phase 4 so the board and the panels match. State still also has a word
  (colour or shape is never the only signal), and the 44 px, 13 px and 390 px rules still hold. (Trevor, 2026-12-15.)
- **An open tab notices a newer app.** After the server is updated, a tab left open keeps running the old app
  until it is reloaded. The page should see that the server has a newer app and offer to reload. Candidate for
  Phase 1B. (Found 2026-12-15.)

## Testing

- **Back end:** NUnit, as now. Every new kind gets validator, live-edit and save tests. Throttle heartbeat gets a
  test with a fake clock. Layout switching is tested for: a bad target refused with nothing changed, locos
  stopped, sessions ended, and no command from the old layout reaching the new one. The throttle port is tested
  to refuse every editing route.
- **Two throttles:** a component test drives two throttle components on one fake loco and checks each follows
  the other, and that a control being dragged ignores incoming values until release.
- **Components:** bUnit tests for each of our own components against a fake `IRailwayClient`: a chip shows
  "changing" then the reported state; a refused edit shows the checker message; link lost shows not known.
- **Panels:** `PanelView` is tested by its SVG output for small fixture panels (a turnout each way, an occupied
  block, a set route, hidden track).
- **End to end:** Playwright against `dcc-server` on `samples/layout-demo`: sign in, throw a turnout, set a
  route, drive a loco, make and refuse an edit.
- **By hand:** each phase's "ends with" on the simulator, then on the NCE hardware.

## Where the concept shows more than this document

This document wins. The concept canvas explores some things that are not being built here:

- **Route triggers** ("what can set it") beyond a button on a panel or a screen: these are event logic, roadmap
  Phase 6.
- **The layout clock:** roadmap Phase 4.
- **"When the layout starts"** as a settings section: turnout start-up stays per turnout, on its own form.
- **Choosing per connection whether trains stop when it drops:** not built.
- **The redrawn panels:** they show what the editor should make possible. Nothing redraws a panel automatically.

## Left to the builder

- The exact JSON shape of panels and pieces, provided it reads sensibly by hand and imports DCCPanelController
  panels without loss.
- Radzen component choices per control, and how the theme variables are overridden.
- The size and behaviour of the event history buffer.
- The heartbeat interval and grace time for throttle sessions (a second or two, not ten).
- How undo and redo are kept in the editor (per session is enough).
- Whether E2E tests run in CI or only locally.
- Project and namespace names, if the existing conventions suggest better ones.

## Decisions Trevor made

- **Display settings are per layout,** not per device.
- **A connection that comes back while points are moving carries on as if nothing had happened.** The command
  in flight keeps its normal timeout; nothing is re-sent and nothing is marked not known because of the
  reconnect alone.
- **West is on the left;** red is the westbound main and green the eastbound, as the default line names.
- **Dashed track means tunnel or hidden track,** and nothing else.
- **JMRI decoder definition files are not shipped;** the user brings their own.
