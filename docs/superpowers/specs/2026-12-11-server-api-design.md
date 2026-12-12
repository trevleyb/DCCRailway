# Phase 3 — Server and API (design)

Part of [the backend roadmap](2026-12-09-backend-roadmap-design.md), Phase 3. Builds on Phase 1 (live config) and
Phase 2 (roster and routes).

## Why

The layout should run headless on the computer beside it, and everything else should drive it over the network:
`dcc` from a laptop now, a web front end and phone throttles later. Phase 3 makes the railway service a server with
one API (REST plus a live event stream), and turns `dcc` into a client of it.

## Goals

- `DCCRailway.Server` runs the railway service and owns the config folder, headless, started with the computer.
- Everything `dcc` can do today can be done over the API: every config edit, every command, every read.
- `dcc connect <url>` gives today's prompt and commands against a running server. An edit made by one client shows up
  in every other connected client.
- The Phase 1 and 2 items carried into Phase 3 are fixed, the rename bug first.

## Non-goals

- The web front end, and the WiThrottle server (Phase 4).
- User accounts and permissions (roadmap non-goal).
- Several programs sharing one config folder: the server is the one owner while it runs.

## Anti-goals

- An API batch edit moves the wrong points, or leaves the layout in a state `config check` would refuse.
- A client sees a different layout than the server is running: after any refused or failed edit, the server's state
  and what it reports must agree.
- `dcc connect` behaves differently from `dcc run` for the same command (other than where the server is).

## Decided with Trevor

- **`dcc` becomes a remote client** (`dcc connect <url>`). `dcc run` stays for local work on its own folder.
- The rest of this section was proposed and accepted as a whole:
  - ASP.NET Core minimal APIs, and a plain WebSocket for events (not SignalR).
  - The API's JSON names and shapes are the config files' own: a `turnouts.json` item is a valid request body.
  - Refused edits return 422 with the checker's `<file>:<line>:<col>: error: …` text.
  - `POST /api/config/edits` applies a batch of edits all-or-nothing.
  - No login by default. An optional shared token comes from `DCC_TOKEN` or `--token`, never from the config folder.
  - `dcc-server <config-folder> [--urls …]`, with sample systemd and launchd files.

## Approaches considered

- **`dcc` as a remote client (chosen).** The server is the only owner of the folder, and remote `dcc` exercises the
  whole API, so it doubles as the API's acceptance test. It costs a client layer in `dcc`.
- **`dcc run` hosts the API.** Fewer pieces, but the layout lives only as long as a terminal; that works against
  headless running.
- **Server only, `curl` for everything.** Smallest, but it loses the prompt Trevor uses every day.

## Design

### First: renames by item identity

`ConfigEdits.Apply` reports, besides the rename records, an identity map: for each item in the result, the id it had
before the batch, or none if the batch added it. It is built by replaying the batch in order and following items, not
id text. Every carry uses it:
- route runs (`RekeyRouteRuns`);
- turnouts (`TurnoutTracker.Carry`);
- masts (`SignalRuleEngine.Carry`, `SignalMastController`);
- route states (`RouteTracker.Carry`);
- `StateStore` rekeying.

**Rules:**
- An id removed in the batch and reused by another item is a different item: its state is dropped, never carried.
- Remove-then-add of the same id is two items.
- `Update` keeps the id; it is refused if the body's id differs.
- `ConfigChanged.Renames` stays as it is, for event consumers. The identity map is internal.

**Tests.** These cases come from the Phase 2 final review, and each becomes a test. The routes are set while the edit
lands. `T` is thrown, `N` normal, and addresses match turnout numbers.

| Case | Setup and batch | Expected |
|---|---|---|
| P1 | r = [t1 T, t2 N, t3 T]; update r→(t1,t3), remove t2, rename t3→t2 | sends 1=T, 3=T; `route r turnout t2` fails |
| P2 | route A = (t1,t2) being set; remove A, rename B→A | A's run stops; only 1=T sent |
| P3 | as P1's r; update r→(t1,t2), remove t3, rename t1→t3, t2→t1, t3→t2 | old t3's command fails; t1, t2 reach their own points |
| P4 | as P1's r; update r, remove t3, swap t1/t2 through a fresh `tmp` | 1=T, 2=N; `route r turnout t3` fails |
| P5 | as P1's r; swap t1/t2 via `tmp`, update r→(t2,t3), remove t1 (old t2's points), rename t3→t1 | old t2's command fails; address 3 never gets old t2's N |
| P6 | A = (t1,t2) being set, B = (t3), C = (t2); remove A, rename B→A, C→B, A→C | A's run stops; t2 is not sent |
| M6 | turnout and mast state through the same batches | state follows items, never id text |

### The other carried items

- **Phase 1:**
  - nested nulls in edit items are refused with a clear error;
  - `reset turnouts` after `StopAsync` is refused, not left hanging;
  - warnings from a refused edit are returned with the refusal;
  - a turnout removed, commanded by address, and re-added within 10 s settles as it would without the edits.
- **Phase 2:**
  - the API range-checks function numbers;
  - loco images are served only from inside the config folder;
  - stop and edits wait at most 5 s for a turnout send. After that they give up and log it, the caller gets an error,
  and the turnout is reported as unknown;
  - a cancel after every route command was sent completes normally.
- **Still Trevor's decision, not in this phase:** a reconnect while points are moving.

### Server (`DCCRailway.Server`)

- A new ASP.NET Core project. It opens the folder with `ConfigStore.OpenAsync`, starts the service, and stops it
  cleanly on SIGTERM.
- Serilog logs go to the console and to a rolling file in `logs/` beside the folder.
- Command line: `dcc-server <config-folder> [--urls http://0.0.0.0:5000] [--token <t>]`. `DCC_TOKEN` is used when
  `--token` is not given.
- **Token:** when one is set, every request needs `Authorization: Bearer <t>`, or `?token=<t>` on the WebSocket.
  Without it the answer is 401. With no token set, everything is open.
- **Samples:** `deploy/dcc-server.service` (systemd) and `deploy/net.dccrailway.server.plist` (launchd).

### REST

Resource-oriented. Ids are names, as in the config. JSON uses the config files' names. Paths:

| Path | Verbs | Meaning |
|---|---|---|
| `/api/{kind}` | GET, POST | list; add one item (body = the item) |
| `/api/{kind}/{id}` | GET, PUT, DELETE | one item; replace it (id must match); remove it |
| `/api/{kind}/{id}/rename` | POST `{"id": "new"}` | rename and rewrite references |
| `/api/config/edits` | POST | a batch: `[{"op":"add","kind":"turnouts","item":{…}}, {"op":"rename",…}, …]`, all or nothing |
| `/api/config/settings` | GET, PUT | `railway.json` |
| `/api/config/save`, `/api/config/restart` | POST | as the CLI's `config save` and `restart` |
| `/api/config/check` | GET | the checker's errors and warnings for the running config |
| `/api/rules/{book}` | GET, PUT, DELETE | a rule book's text (`text/plain`) |
| `/api/rules/{book}/{pattern}/table` | GET | the rule table |
| `/api/power` | POST `{"on":true,"connection":"…"?}` | power |
| `/api/estop` | POST `{"cutPower":false}` | emergency stop |
| `/api/locos/{id}/speed`, `/function`, `/stop` | POST | loco commands; `/function` takes a number or label |
| `/api/turnouts/{id}/position` | POST `{"position":"thrown"}` | turnout; a raw `conn:addr` id works as in the CLI |
| `/api/lights/{id}/state` | POST `{"on":true}` | light |
| `/api/routes/{id}/set` | POST | set a route; returns when the commands are sent |
| `/api/signals/{id}/hold`, `/release` | POST | hold a signal at an aspect (the CLI's `signal <mast> <aspect>`); release it |
| `/api/signals/raw/{conn:addr}/aspect` | POST `{"aspect": n}` | the CLI's raw aspect command |
| `/api/signals/{id}/why` | GET | the explanation `why` prints |
| `/api/turnouts/reset` | POST `{"connection":"…"?}` | reset turnouts |
| `/api/state` | GET | the snapshot (as sent first on the WebSocket) |
| `/api/sim/blocks/{id}`, `/api/sim/sensors/{id}`, `/api/sim/connections/{id}/fault` | POST | the CLI's `sim block`, `sim sensor` and `sim fault`; 404 when there is no simulator connection |
| `/api/locos/{id}/image` | GET | the loco's image file |

The table is meant to be complete: every `dcc` command has a route. A command missing from it is a gap in this
design, not a choice. Kinds in paths are the config file names without `.json`: `connections`, `locos`, `turnouts`, `lights`, `sensors`,
`blocks`, `signal-systems`, `signals` and `routes`.

**Bodies:** a PUT replaces the whole item, and an omitted field takes its default, exactly as if the file were edited
by hand. Edits are serialised by `ConfigStore` as today. The last write wins: there are no ETags. This is one person's
layout.

**Status codes:**
- 200, or 201 for an add, with the item;
- 400 for JSON that doesn't parse or doesn't fit the item's shape, nested nulls included;
- 404 for an unknown id;
- 409 when a file changed on disk (the Phase 1 hand-edit check), with its text;
- 409 when a file changed on disk (the Phase 1 hand-edit check). The body carries the same text the CLI prints:
  `restart` to load it, or `config save` to overwrite it.
- 422 for a refused edit, with `{ "errors": [...], "warnings": [...] }`. The messages are the checker's own strings:
  `turnout 't1': ...` for items, and `<file>:<line>:<col>: error: ...` only for rule-book text.
- 503, with `Retry-After`, while a restart is running or required.
- 504 when a turnout send times out after 5 s. The turnout is then reported as unknown.

**Config check:** `GET /api/config/check` checks the running config in memory and returns its warnings. It also lists
any file that changed on disk since it was loaded.

### Events

`/api/events` is a WebSocket.
- **On connect:** a `snapshot` message carries the whole state: power, locos, turnout positions, block occupancy,
  signal aspects, route states, connection states and the config version.
- **Then:** one message per `RailwayEvent` and `ConfigChanged`: `{ "type": "TurnoutPositionChanged", ...fields }`.
- **Slow clients:** each client has a bounded queue (1000 messages). If it overflows, the server closes that client with
  code 1013; the client reconnects and gets a fresh snapshot. A slow client never slows the railway.

### Remote `dcc`

- **The seam:** `ShellRunner` today talks to `RailwayService` and `ConfigStore` directly. A new interface,
  `IRailwayControl`, covers exactly what the shell uses: commands, reads, edits, events and the config.
  - It has two implementations:
    - in-process, wrapping today's service and store;
    - HTTP (`RailwayApiClient`), using REST for commands and edits. It keeps a local mirror of state and config, built
      from the snapshot and kept current by events, so reads are local and output matches `dcc run`.
  - A restart is handled the same way for both: the in-process side re-subscribes (today's `ServiceReplaced`), and the
    HTTP side takes the fresh snapshot.
  - The same shell tests run against both.
- **`dcc connect <url> [--token <t>]`** opens the prompt against a server. Output is identical to `dcc run`'s.
- **When the server goes away**, the prompt says `server unavailable` and retries every 2 s. It does not quit.
- **`dcc config check <folder>`** stays local; it only reads files.

### Testing

- API tests use `WebApplicationFactory` against the simulator.
- Each REST route has a test. Each shell command runs through both control implementations.
- An end-to-end test: two WebSocket clients, an edit through one shows in the other and in a `dcc connect` session.
- The rename-identity tests run at the `ConfigEdits` level and at the service level (probes P1–P6, M6).
- Docs are written last and describe only behaviour the tests prove.

## Left to the builder

Internal names, project layout (a new `DCCRailway.Server` web project beside `DCCRailway.Cli`; align Serilog
versions), constant-time token comparison, the exact event field names (but consistent with the C# record names, camelCase), the
OpenAPI generator, and how the HTTP client maps errors back to the shell's messages.

## Done when

- Everything the CLI does can be done with `curl` and a WebSocket client.
- `dcc connect` drives a running server.
- An edit made through the API shows up in a connected `dcc` at once.
- The rename probes pass.
