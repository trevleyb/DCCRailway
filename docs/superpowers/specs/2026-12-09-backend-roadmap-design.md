# DCCRailway — backend roadmap design

Date: 2026-12-09 · Status: draft for approval

## Why

DCCRailway is Trevor's own railway control service. JMRI is too complex for day-to-day use, so the bar is
"simpler than JMRI". The feature comparison
([DCCRailway — feature matrix and roadmap](https://claude.ai/artifact/K5RRttVbY9AmxgbhoofG71)) set every backend
Must, Should and Could. This design puts them in order.

The backend comes first. A web front end is a later project that rebuilds the UI from scratch. The backend must
therefore expose everything a UI needs, including editing the layout while it runs.

Trevor's hardware today:
- NCE PowerCab (USB v7) and NCE PowerPro (serial).
- AIU01 inputs with BD20 detectors.
- Light-It decoders.
- Tortoise machines on NCE accessory decoders.

He plans to add a TCS CS-01 (LCC/OpenLCB) command station for RailCom.

**What this document is.** It is the roadmap for the whole backend:
- the live-config model and file layout, decided in full here;
- the ten phases, with their order and dependencies.

Phase 1 is planned in buildable detail straight from this document. Phases 2–10 each get a short design and plan of
their own when they start.

## Goals

1. **The layout is edited live.**
   - Any edit through the API (add a turnout, rename a block, change a rule book) takes effect without restarting.
   - The edit is saved to disk at once.
   - A restart command reloads everything from disk.
2. **The config is a folder with one JSON file per kind**, every file the same shape.
3. **Every Must, Should and Could backend feature from the matrix** is delivered in phases. Each phase ends in
   something Trevor can run and try against the simulator, and against NCE where it applies.
4. **One backend API**, REST plus a live event stream, that a future web front end and other tools use.
5. **Phones work as throttles** through a rebuilt WiThrottle server (Engine Driver, WiThrottle).

## Non-goals

- The web front end itself. The old `DCCRailway` Blazor/MudBlazor project is already removed (kept in git at
  tag `archive/old-web-project`) and replaced later.
- The matrix's Won'ts:
  - car forwarding;
  - a DecoderPro-style decoder library;
  - computer-side sound;
  - a general scripting language;
  - dozens of command-station families.
- Several processes sharing the config files. Exactly one process reads and writes them.
- User accounts and permissions on the API. It runs on Trevor's own network. A shared-token option is the
  builder's call.

## Anti-goals (a failure even if it works)

- **An edit leaves the running layout in a state `config check` would refuse.** A half-applied change is a bug.
- **A signal shows a less restrictive aspect because of an edit, a reload or a lost connection.** Unknown stays
  the most restrictive.
- **An edit is lost or a file is corrupted** by a crash or power cut mid-save.
- **Becoming JMRI:** features nobody on this layout uses, or a config only the program can understand.
- **Breaking the BINDING concurrency rule:**
  - Connection events are raised under ConnectionBase's internal lock.
  - Handlers only enqueue and never block.
  - Nothing calls into a connection under the engine lock.

## Constraints

- **Stack:**
  - C#/.NET 11, NUnit, Serilog.
  - Spectre.Console CLI (`dcc`).
  - ASP.NET Core for the server host.
- **Simulator:** every new service works on the simulator, and tests run with no hardware.
- **The config checker** (`RuleConfigChecker` + `ConfigValidator`) stays the single judge of a valid config. Every
  edit, load and reload goes through it.
- **The existing rulings** (signal rule engine spec and plan ledger) still bind. In particular:
  - Unknown is the most restrictive.
  - Out-of-step signals read as stop.
  - The service refuses every checker error.

## Approaches considered for live editing

| Approach | How | Trade-off |
| --- | --- | --- |
| **1. Checked snapshot + reconcile (chosen)** | An edit builds a new whole-config snapshot from the current one. `config check` runs on it, and failure refuses the edit. A reconciler diffs old vs new and applies only the differences to the running service. Changed files are then saved. | One check guards every edit, and edits that cross kinds (renaming a block that rules bind to) stay consistent. Costs a reconcile step per kind of object. |
| 2. Live managers edit in place | Each kind has a manager that edits and saves its own file. | Simple for one-off edits, but cross-kind edits need the managers to agree, and the safety checks would be repeated per manager. |
| 3. Change journal | Edits appended to a log; files are projections. | History and undo, but far more than a single-process server needs; git on the config folder gives history. |

Trevor chose live updates with persistent storage. Approach 1 is the agreed design.

## Design decisions

### Config folder

```
<layout>/
  railway.json        global settings: name, defaultThrottleConnection, server options, file version
  connections.json    command stations and adapters
  locos.json          the roster
  turnouts.json
  lights.json
  sensors.json
  blocks.json
  signal-systems.json signal systems (aspect maps for masts without a rule book)
  signals.json        signal masts
  routes.json
  logic.json          event-logic bindings (phase 6)
  rules/*.rules       rule books (existing text format)
```

- **File shape:** each kind's file is `{ "version": 1, "items": [ { "id": "...", ... } ] }`.
  - The items are the existing config records.
  - The `id` is unique within the kind.
  - Connections use `id` too. `name` is still read as an alias.
  - `railway.json` is the one exception: a settings object, not a list.
- **Rule books:** every `rules/*.rules` file is loaded. No list of books is kept.
- **Optional files:** a missing kind's file means an empty list.
- **Legacy configs:**
  - Today's single-file configs and the legacy `*.Settings.json` still load.
  - `dcc config split <file> <folder>` writes them out as a folder.
  - The service only ever saves the folder form. Started from a single file, it runs normally but refuses edits,
    and the refusal says to run `dcc config split`.
- **Saving.** One edit can change several files (renaming a block touches `blocks.json` and `signals.json`). The
  save is all or nothing across files:
  1. Write every changed file to a temp file in the folder and flush it.
  2. Write a commit manifest (`.commit`) listing the renames, and flush it.
  3. Rename each temp file over its target.
  4. Delete the manifest.

  Recovery on load:
  - A leftover manifest means a crash during step 3. Its renames are finished before loading.
  - Temp files with no manifest are deleted.

  Notes and header comments survive a save:
  - Every item of every kind can have an optional `note`: text for people, loaded and saved with the item and left out
    of the file when absent. A note never affects the railway: changing only a note reopens no connection, gives no
    mast a new driver, sends nothing and changes no turnout's known state.
  - A settings or list file's header is everything before its opening `{`: blank lines and `//` or `/* */` comments.
    It is kept exactly as read, from the same read as the content, and written back every time that file is written.
    A file that began with a UTF-8 byte order mark keeps it. The JSON after the header is the server's (UTF-8, LF).
    A header never causes a write. A file with no header, or one the server creates, gets none.
  - `update` replaces the whole item: an update without a `note` removes it.
  - Comments anywhere else in a file are lost when it is saved. A single file's header goes to `railway.json` on split.

  An edit does not overwrite a file changed by hand:
  - The store remembers each file's content as last loaded or saved. Content is compared, not timestamps.
  - Before an edit is applied, each file it would write or delete is compared with the disk. If one was changed,
    created or deleted by hand, the edit is refused and nothing changes. Other files are not compared.
  - There are two ways out: `restart` loads the files, or `config save` overwrites them with the running config.
  - Two exceptions remain:
    - A hand edit made while an edit is being applied is overwritten by that edit's save.
    - After a save interrupted past its commit point, a hand edit to one of its files is replaced when the save is
      finished. A warning is logged when that happens, if the same process finishes the save (not when a later
      start finishes it on load).
- **Rule books are edited as text:** the API takes and returns a book's text. The parser and checker judge it like
  any other edit.

### Live editing: the config store

- `ConfigStore` owns the current snapshot (`RailwayConfig`, immutable as today) and the folder.
- **Edit operations:** `Add`, `Update`, `Remove`, and `Rename` (which also rewrites every reference) per kind, and
  `SetRuleBook`. Each operation:
  1. builds the new snapshot;
  2. runs the checker (errors → refused with the diagnostics, nothing changes);
  3. hands old + new to the reconciler;
  4. saves the changed files;
  5. publishes a `ConfigChanged` event.
- **One edit at a time:** edits are serialised through one queue.
- **Batch edits:** a batch applies several operations as one checked snapshot, all or nothing. A UI save of a
  dialog, or a rename with its references, is one batch.
- **Order on disk vs in memory:** memory is changed first, then saved.
  - If the save fails, the in-memory change is rolled back by reconciling back to the old snapshot.
  - The edit then reports the I/O error.
- **Restart** clears memory and reloads from disk:
  - Every connection closes. Each connection's existing `stopOnDisconnect` setting decides whether its trains are
    stopped.
  - Holds are dropped.
  - Turnouts get their start-up set.

  If the files on disk fail the check, the restart is refused with the diagnostics and the running config stays.
  Edits are then refused too, until the disk is fixed and a restart succeeds, or until `config save` writes the
  running config back over it.

### The reconciler

Each kind gets a reconcile step that applies added, changed and removed entries to the running service.

| Kind | Step |
| --- | --- |
| Connection | Added: open. Removed: close. Changed: close and reopen. `stopOnDisconnect` applies to the close, and its entities go unknown meanwhile. |
| Turnout | Added: starts unknown. Changed address or connection: becomes unknown. Removed: forget it. Its start-up state is used only at start and restart. |
| Sensor, block | State recomputes; a new block starts unknown. |
| Signal mast and rule book | The rule engine rebuilds its graph and re-evaluates the affected masts in one pass. A held mast stays held if it still exists. |
| Loco | Roster entries change live; a loco under throttle control keeps running. |

**Reset to default.** A `reset turnouts` command (CLI and API) sets every turnout to its start-up state, the same
start-up set that start and restart run. It can be scoped to one connection. This is the deliberate way to bring the
layout to a known state.

**Renames: one reference map, state carried across.** Ids stay readable names, so the files stay easy to edit by
hand. Opaque internal keys would make a rename trivial but every file harder to read.

A rename is still not a broadcast to every service:
- **One reference map** lists every field that names another object. Examples: a block's sensors, a mast's rule
  bindings and heads' connections, a route's turnouts, a logic rule's triggers and actions.
  - `Rename` uses the map to rewrite every reference in the new snapshot.
  - The checker uses the same map to refuse dangling references.
  - A new kind or field is added to the map once, and rename and checking both cover it.
- **The reconciler is told old id → new id.** It moves the running state under the new key: the state-store entry,
  a turnout's position, a mast's hold and last sent aspect. Nothing is re-sent and no hardware moves.
- **The rule engine rebuilds its graph from the new snapshot** like any other edit. The renamed object is not
  "changed", so its signals re-evaluate to the same aspect and nothing is sent.

**Edits never move hardware.** Adding, renaming or re-addressing a turnout doesn't throw it. It stays unknown until
someone commands it or its feedback reports. A rename keeps the entity's state, because `Rename` is one operation,
not a remove and an add.

**Signals during an edit.** The engine rebuilds and re-evaluates every affected mast in one pass:
- A mast is affected if a block, turnout or signal it binds to changed, its book or pattern changed, or one of its
  heads' connections changed.
- New and re-addressed inputs read as unknown. That makes the mast restrictive until they are known.
- A mast's aspect is sent only if the evaluated aspect actually changes, as today.
- A held mast stays held at its aspect: a hold is a manual override. Signals that read it still see stop until the
  held aspect is in step.

### Server host

- A new ASP.NET Core project, `DCCRailway.Server`, hosts:
  - the `RailwayService`;
  - the `ConfigStore`;
  - the REST API and a WebSocket event stream;
  - the WiThrottle server.
- It runs headless as a service on the Linux or macOS box beside the layout.
- `dcc` stays: `dcc run` works in-process as today. A later `dcc` can talk to the server over the API; that is the
  builder's call.
- **REST:**
  - Resources per kind: `GET/POST/PUT/DELETE /api/turnouts/{id}`, and the same for the others.
  - Commands: `POST /api/turnouts/{id}/throw`, loco speed, power, e-stop, signal hold and release.
  - `GET /api/signals/{id}/why`.
  - `GET /api/rules/{book}/{pattern}/table`.
- **Events:** one WebSocket at `/api/events` streams every `RailwayEvent` and `ConfigChanged` as JSON, with a
  snapshot on connect.
- **Errors:** checker diagnostics come back as a 400 or 422 with the same `<file>:<line>:<col>: error: …` text.

### WiThrottle

- The WiThrottle server is rebuilt on `RailwayService`, following the
  [JMRI protocol](https://jmri.org/help/en/package/jmri/jmrit/withrottle/Protocol.shtml).
- The old `DCCRailway.WiThrottle` code is removed. It is reference only, in git at tag `archive/old-web-project`.
  Reuse any part that is sound.
- **Minimum set:**
  - version and server info, roster, multi-throttle (acquire, steal, release, speed, direction, functions);
  - power, turnouts, routes, heartbeat with e-stop on timeout.
  - Then consists and the fast clock.
- **Discovery:** advertised by mDNS `_withrottle._tcp`, with a fixed port for manual entry.

### Phases

Each phase gets its own design and plan when it starts, and ends with a whole-phase review and Trevor trying it.

| # | Phase | Delivers | Depends on | Try it |
| --- | --- | --- | --- | --- |
| 1 | Live config | Config folder + legacy split; `ConfigStore` with checked, reconciled, atomically saved edits; restart; `dcc` edit commands (`add turnout …`, `remove …`, `edit rules …`) to exercise it | — | Add and remove a turnout and a signal while the simulator runs; kill the process mid-save; restart |
| 2 | Roster and routes | `locos.json` roster (address, name, function labels, image path); routes (named turnout sets, set with one command, active-route state from turnout positions); `dcc` commands | 1 | Build a roster, set a route, watch signals follow |
| 3 | Server and API | `DCCRailway.Server` host; REST for every kind and command; WebSocket events; config editing over the API | 1, 2 | Drive everything with `curl` and a WebSocket client |
| 4 | Phones | Rebuilt WiThrottle server; consists (NCE advanced consists + simulator); fast clock (NCE clock + simulator) | 2, 3 | Run trains from Engine Driver and WiThrottle on the simulator and NCE |
| 5 | Programming | CV read/write on the programming track and on the main (NCE + simulator); JMRI roster import | 2, 3 | Read and write a decoder's CVs; import a JMRI roster |
| 6 | Event logic | "When X, do Y" bindings in the rule-book language (sensor, block, turnout, signal, clock, route triggers → turnout, light, route, signal hold, loco function actions); checker + `why`-style explanation | 1, 4 (clock) | A sensor sets a route; a block lights a fascia LED |
| 7 | CS-01 and RailCom | TCS CS-01 plugin over LCC/OpenLCB; RailCom train ID reported per block | 3 | Run the CS-01 beside NCE; see which loco is in which block |
| 8 | DCC-EX and MQTT | DCC-EX plugin (text protocol over serial/TCP); MQTT bridge publishing events and accepting commands | 3 | Drive a DCC-EX station; see events in an MQTT client |
| 9 | Topology and speed | Layout topology model (which block and turnout joins which); speed profiles per loco (measured over a known block length) | 1, 2 | Model the A/B/C/D sample; calibrate a loco on the simulator |
| 10 | Automatic running | Trains run block to block on reserved paths with signals obeyed; schedules and timetables on the fast clock | 4, 6, 9 | Two trains run a timetable on the simulator without collision |

**Order rationale:**
- Phase 1 is the foundation every edit stands on.
- Phases 2–3 give a UI everything it needs.
- Phase 4 puts phones to work before any web page exists.
- Phase 7 can move earlier when the CS-01 is on the bench.
- Phases 9–10 are the largest and come last.

## Left to the builder

- **Hosting:**
  - The exact REST route shapes and JSON naming. Be consistent and resource-oriented.
  - A shared-token option on the API.
  - Whether `dcc` gains a remote mode in phase 3.
  - mDNS library choice.
- **Config:**
  - How `dcc config split` names files.
  - Whether a reconcile step for connections waits for Connected before returning.
- **Each phase's own design** settles its details. This document fixes only the order, the dependencies, the
  live-config model and the file layout.
