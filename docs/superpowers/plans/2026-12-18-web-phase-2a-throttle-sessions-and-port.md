# Web app Phase 2A — Throttle sessions, throttle looks and the throttle port Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The server side of Phase 2. A throttle opens a session, takes locos and sends a heartbeat. When a phone
goes quiet, the server stops every loco that no other live session holds. Two sessions may share a loco, and every
client sees who holds what. Throttle looks live in a new `throttles` kind, and functions gain icons. A second port
serves only what a driver needs, with its own token. The client library speaks all of it, so 2B can build the
throttle page on top.

**Architecture:**
- **Service:**
  - `ThrottleSessions` lives in `DCCRailway.Service/Throttles` and is owned by `ConfigStore`. It survives
    edits and restarts, so a driver keeps their loco through a config change.
  - It has its own leaf lock and a timer on the store's `TimeProvider`. It never awaits under the lock.
  - It publishes `ThrottleSessionChanged` through the running service, so the event gets a sequence number,
    goes into the history and reaches every stream.
  - A switch ends every session. An edit follows renamed locos and releases removed ones.
- **Server:**
  - `ThrottleEndpoints` adds `/api/throttles…`.
  - `ThrottleListener` is a hosted service in the main app. It builds and runs a second, small `WebApplication`
    on the throttle port. That app maps only the driving routes, so anything else is refused by construction.
- **Client:**
  - `IRailwayServer` gains the session calls, implemented by `RailwayApiClient` and `FakeControl`.
  - `StateMirror` applies `ThrottleSessionChanged` to the snapshot's `Throttles`.
  - `RailwayState` wakes `StateKind.Throttle` watchers.
  - The log says what a session did.

**Tech Stack:** C#/.NET 11 (SDK 11.0.100, `export PATH=$HOME/.dotnet:$PATH`), ASP.NET Core minimal APIs, Blazor
WebAssembly, NUnit 4.2.2, bUnit 2.15.2, Microsoft.Extensions.TimeProvider.Testing 11.0.1.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`. The relevant sections are:
- Phase 2
- "The throttle on its own port"
- "Two throttles on one loco"
- "Switching layouts" (sessions end)
- "What the back end must add" (the rows tagged 2)
- "Left to the builder" (heartbeat interval and grace)
- Anti-goals, Constraints, Testing

**Builds on:** Phase 1, merged to `main` at `54a0aed`. Branch `web-phase-2a` from `main`.

## Phase 2 in three plans

| Plan | Back end | Front end | Ends with |
|---|---|---|---|
| **2A (this plan)** | Throttle sessions with heartbeat stop; holders in the snapshot; session loco commands with causes; switch ends sessions; `throttles` kind with the built-in Simple and Diesel cab looks; function `icon`; the throttle port with its restricted API and token | Client library and mirror only; log lines for sessions | Two clients drive one loco through sessions on the throttle port, each sees the other's change, and when both go quiet the loco is stopped within the grace time |
| **2B** | none expected | The throttle page (390 px and up): pick a loco from the roster, Simple and Diesel cab looks, function buttons with icons, "also held by", drag-ignores-incoming; two throttles side by side on Run trains; look and last loco remembered on the device | Drive two locos from two browser windows; close one and its loco stops; one loco in two windows moves together |
| **2C** | `GET /api/server/addresses`; the throttle app served on the throttle port | `DCCRailway.Throttle.Wasm` installable to the home screen; "Connect a phone" with QR codes (`#token=`); connected throttles on Connections with "End"; the throttle-look editor in Settings | Phase 2's "Ends with" |

Plans 2B and 2C are written when the plan before them is done, so they start from the code as it then is.

## Global Constraints

- **One API:** the web app uses only the public REST API and event stream.
- **The throttle anti-goals:**
  - A throttle never leaves a loco running when its phone sleeps, loses Wi-Fi or closes the page. The heartbeat
    lapse stops it.
  - Two throttles on one loco never disagree. The server is the only holder of speed, direction and functions, and
    every change is published to every client, including the sender.
- **Sessionless loco commands stay** (`/api/locos/{id}/speed|function|stop`) for `dcc` and scripts, unchanged. The
  web throttle never uses them.
- **Switching layout** ends every session and never leaves a train running.
- **Edits never move hardware.** Following a rename or releasing a removed loco sends nothing.
- **Wire compatibility:**
  - New routes and fields are optional and additive: `throttles` in the config and snapshot, `icon` on a
    function, `ThrottleSessionChanged`, and the cause kind `session`.
  - `dcc-server <config-folder>` and `dcc` keep working unchanged.
  - Without `--urls`, the throttle port is on by default (main port + 1). Starting with `--urls` and no throttle
    option leaves it off.
- **The BINDING concurrency rule:**
  - Handlers only enqueue.
  - Nothing calls a connection or awaits under a service, engine or session lock.
  - `ThrottleSessions` has one leaf lock. It collects what to stop under the lock, then stops outside it.
- **The checker is the single judge of a valid config.** Every check on `throttles` and `icon` is in
  `ConfigValidator`.
- **Tests need no hardware,** and the heartbeat is tested with a fake clock (`FakeTimeProvider`).
- **The token is a secret.** The throttle token is never logged, never printed by `ServerOptions.ToString`, and
  never accepted on the main port.

## Review Focus

1. **A lapse racing a heartbeat or a command:**
   - A session either lapses, so its next heartbeat gets 404, or it stays open with its locos.
   - It is never closed while still listed as holding a loco.
   - It is never sent a stop after a beat that kept it alive.
   - (Task 2 tests with a fake clock.)
2. **Shared locos:**
   - A loco held by two sessions is not stopped when one lapses, ends or releases it.
   - It is stopped when the last holder goes.
   - Taking a loco a second time, or releasing one not held, changes nothing and is not an error. (Task 2 tests.)
3. **The throttle port's allow-list:**
   - Every route the main app maps and the throttle app does not is refused there with 403. That includes routes
     added after this plan, because the test enumerates the main app's routes.
   - The main port refuses the throttle token. (Task 4 tests.)
4. **A restart or edit while a session holds a running loco:**
   - The session survives and a rename is followed.
   - Heartbeats are answered during the restart, not refused with 503.
   - A lapse during or after it still stops the loco on the running service. (Task 2 and Task 3 tests.)
5. **A switch with open sessions:**
   - Every session ends with reason `switched` before the old layout's e-stop.
   - No session survives into the new layout.
   - A heartbeat for an old session gets 404, so the throttle opens a new one. (Task 2 tests.)

## Rulings made while writing this plan

These are decisions the spec leaves open. The executor treats them as the plan's own.

1. **Heartbeat and grace:**
   - The client beats every 1 s (`ThrottleSessions.Heartbeat`).
   - A session silent for more than 3 s (`ThrottleSessions.Grace`) lapses. The check runs every 0.5 s, so a quiet
     phone's loco stops within 3.5 s.
   - Any session route counts as a beat. "A second or two, not ten" (spec) is the interval; the grace allows two
     lost beats on Wi-Fi.
2. **What a lapse does:**
   - The session ends, with reason `lapsed`.
   - Each loco it held that no other open session holds is emergency-stopped (`IThrottleService.EmergencyStopAsync`,
     at once), because nobody is watching it.
   - An explicit end (`DELETE /api/throttles/{id}`) or a release of the last holder uses an ordinary stop: speed 0,
     keeping direction.
   - The cause is `EventCause.Session` (`"session"`) with the session's name.
3. **A lapsed session is gone.** It does not come back. The throttle's next beat gets 404, and it opens a new
   session and takes its loco again (2B shows why the loco stopped).
4. **Sessions hold configured locos, by id.** Raw addresses are for the sessionless commands. Taking an unknown loco
   is 404.
5. **Names:**
   - A session's name is required: 1 to 40 characters after trimming, the same limit as `X-Dcc-Client`.
   - Names need not be unique.
   - The id is 32 hex characters (`Guid.NewGuid().ToString("N")`).
6. **Session commands:**
   - They carry the cause `Client` with the session's name, so the log says "by Trevor's phone".
   - A command for a loco the session does not hold is 409, and nothing is sent.
7. **Across edits and restarts:**
   - Sessions are kept.
   - After an edit, each held loco id is mapped through the edit's `IdentityMap`: a renamed loco is followed, and a
     removed one is released from every session without being stopped (edits never move hardware).
   - After a restart from disk (no identity map), ids that still exist are kept and others are released.
   - A `ThrottleSessionChanged` is published for each session that changed.
8. **Switch:** before the old layout's existing `EmergencyStopAllAsync`, every session ends with reason `switched`.
   No per-session stop is sent, because the e-stop-all that follows covers every loco.
9. **Holders in the state:**
   - The snapshot lists the open sessions with the locos each holds: `RailwaySnapshot.Throttles`.
   - "Who holds this loco" is derived from that list (`ThrottleHolders.Of`), not stored a second time on
     `LocoSnapshot`.
   - `ThrottleSessionChanged` carries a session's whole state each time, so the mirror replaces it.
10. **The throttle port:**
    - The address is chosen in this order:
      1. `--throttle-urls <urls>`.
      2. `--throttle-port <n>` (0 turns it off).
      3. With `--urls` given: off.
      4. Otherwise `http://0.0.0.0:<main port + 1>`, off if that is above 65535.
    - It is a second `WebApplication` in the same process, sharing the store, event sequence and seams. It maps:
      - `GET /api/auth`, `GET /api/state`, `GET /api/events` (WebSocket) and `GET /api/locos/{id}/image`
      - every `/api/throttles` route
      - `POST /api/power`, `POST /api/estop`, `POST /api/turnouts/{id}/position` and `POST /api/routes/{id}/set`
    - Any other `/api/` or `/openapi/` request is 403 with the message `not available on the throttle port`.
    - Other paths are 404 until 2C serves the throttle app there.
11. **The throttle token:**
    - It comes from `--throttle-token`, else `DCC_THROTTLE_TOKEN`.
    - When set, the throttle port accepts it or the main token. When not set, the throttle port is open, even if
      the main port has a token: that is the "visitor's phone" case.
    - The main port never accepts the throttle token.
12. **Throttle looks:**
    - `throttles.json` holds the looks the user defines: `ThrottleConfig(Id, Name, Cab)`, where `cab` is `simple`
      or `diesel`. The optional fields are `notches`, `brakeRate`, `controls` and `note`.
    - The two built-in looks, `simple` ("Simple") and `diesel` ("Diesel cab"), are fixed in code
      (`ThrottleLooks.BuiltIn`). A configured id equal to a built-in's is refused.
    - The checker's rules:
      - Cab must be known.
      - `notches` (1 to 32) only on a diesel cab.
      - `brakeRate` (speed steps per second at full brake) from 1 to 126.
      - `controls` drawn from `speed`, `direction`, `stop`, `functions`, `brake`, `horn` and `bell`, each listed
        once and always including `stop`. Brake, horn and bell are only on a diesel cab.
    - The defaults:
      - Simple: speed, direction, stop and functions.
      - Diesel: all seven controls, 8 notches, brakeRate 20.
13. **Function icons:**
    - `LocoFunction.Icon` is optional. When set it must be one of `FunctionIcons.Names`: `light`, `horn`, `bell`,
      `sound`, `mute`, `coupler`, `brake`, `smoke`, `fan`, `dim`, `shunt`, `door`, `generic`.
    - Anything else is a checker error that names the loco and the function.
14. **No `sendBeacon` on page close.** A beacon cannot carry the bearer token. A closed page's session lapses
    within the grace time.

## File structure

| File | Responsibility |
|---|---|
| `src/DCCRailway.Api/Service/Config/ThrottleConfig.cs` (new) | `ThrottleConfig`, `ThrottleLooks` (built-ins, cab and control names, defaults), `FunctionIcons` |
| `src/DCCRailway.Api/Service/Config/RailwayConfig.cs` | `Throttles` list; `LocoFunction.Icon` |
| `src/DCCRailway.Api/Service/Config/ConfigKind.cs` | `ConfigKind.Throttles` (appended last), file `throttles.json` |
| `src/DCCRailway.Api/Service/Api/ThrottleBodies.cs` (new) | `ThrottleSessionSnapshot`, `ThrottleSessionChanged`, `OpenThrottleRequest`, `ThrottleSessionReply`, `ThrottlesReply` |
| `src/DCCRailway.Api/Service/Api/RailwaySnapshot.cs` | `ConfigSnapshot.Throttles`, `RailwaySnapshot.Throttles` (init, default empty) |
| `src/DCCRailway.Api/Service/Api/ApiJson.cs` | `ThrottleSessionChanged` in the event types |
| `src/DCCRailway.Api/Controller/Connections/Events/RailwayEvents.cs` | `EventCause.Session` |
| `src/DCCRailway.Service/Config/ConfigEdit.cs`, `ConfigFolder.cs`, `ConfigValidator.cs` | the new kind, wired where `ConfigKind.Routes` is |
| `src/DCCRailway.Service/Throttles/ThrottleSessions.cs` (new) | sessions, heartbeat, lapse, stops, events |
| `src/DCCRailway.Service/Throttles/ThrottleExceptions.cs` (new) | `NoSessionException`, `NotHeldException` |
| `src/DCCRailway.Service/RailwayService.cs` | `EmergencyStopLocoAsync`; internal `Announce` |
| `src/DCCRailway.Service/Config/ConfigStore.cs` | owns `Throttles`; follow on edit/restart; end on switch; dispose |
| `src/DCCRailway.Service/Api/RailwaySnapshots.cs` | `Throttles` in the snapshot and config snapshot |
| `src/DCCRailway.Cli/Shell/ShellCommandParser.cs` | `("throttle", ConfigKind.Throttles)` |
| `src/DCCRailway.Server/Endpoints/ThrottleEndpoints.cs` (new) | `/api/throttles…` |
| `src/DCCRailway.Server/Endpoints/CommandEndpoints.cs` | `MapDriving` split out of `Map`; `Run` and `LocoImage` made internal |
| `src/DCCRailway.Server/ThrottleListener.cs` (new) | the second app on the throttle port |
| `src/DCCRailway.Server/ServerOptions.cs`, `ServerHost.cs`, `TokenAuth.cs`, `Program.cs` | options, wiring, second accepted token, bind failure line |
| `src/DCCRailway.Client/IRailwayServer.cs`, `RailwayApiClient.cs`, `StateMirror.cs`, `ThrottleHolders.cs` (new) | session calls; mirror; holders |
| `src/DCCRailway.Web/State/StateKey.cs`, `RailwayState.cs`, `LogLines.cs` | `StateKind.Throttle`; wake; log lines |
| `test/...` | as each task names |
| `README.md` | sessions, the throttle port, looks and icons |

---

### Task 1: Throttle looks and function icons in the config

**Files:**
- Create: `src/DCCRailway.Api/Service/Config/ThrottleConfig.cs`
- Modify: `RailwayConfig.cs`, `ConfigKind.cs`, `RailwaySnapshot.cs` (Api); `ConfigEdit.cs`, `ConfigFolder.cs`,
  `ConfigValidator.cs`, `RailwaySnapshots.cs` (Service); `ShellCommandParser.cs` (Cli)
- Test: `test/DCCRailway.Service.Test/Config/ThrottleConfigTests.cs` (new), plus one case in the existing CLI kind-name
  test if there is one

**Interfaces:**
- Produces:
  - `public sealed record ThrottleConfig(string Id, string Name, string Cab)` with init members:
    - `int? Notches`
    - `int? BrakeRate`
    - `IReadOnlyList<string>? Controls`
    - `string? Note`
  - `public static class ThrottleLooks` with these members:
    - `const string Simple = "simple", Diesel = "diesel"`
    - `IReadOnlyList<string> Cabs`
    - `IReadOnlyList<string> ControlNames`
    - `IReadOnlyList<ThrottleConfig> BuiltIn`
    - `IReadOnlyList<string> DefaultControls(string cab)`
    - `const int DefaultNotches = 8, DefaultBrakeRate = 20`
  - `public static class FunctionIcons { IReadOnlyList<string> Names }`
  - `RailwayConfig.Throttles`, `LocoFunction.Icon` (init, `string?`)
  - `ConfigKind.Throttles`, `ConfigSnapshot.Throttles` (init, default `[]`)

- [ ] **Step 1: Write the failing tests** in `ThrottleConfigTests`. Use the existing validator and edit test helpers
  (see `ConfigValidatorTests` and `ConfigStoreTests` for the patterns):
  - `A_diesel_look_with_notches_and_a_brake_passes_the_check`:
    `new ThrottleConfig("yard", "Yard switcher", "diesel") { Notches = 8, BrakeRate = 30, Controls = ["speed","direction","stop","brake","horn"] }`
    gives no errors.
  - `Each_bad_look_is_refused_with_its_reason`, `[TestCase]`s:
    - cab `"steam"`: `unknown cab 'steam'; use simple or diesel`
    - id `"simple"`: `'simple' is a built-in look`
    - `Notches = 4` on simple: `notches are only for a diesel cab`
    - `Notches = 0`: `notches must be 1 to 32`
    - `BrakeRate = 0`: `brakeRate must be 1 to 126`
    - `Controls = ["speed"]`: `controls must include stop`
    - `Controls = ["stop","stop"]`: `control 'stop' is listed twice`
    - `Controls = ["stop","whistle"]`: `unknown control 'whistle'`
    - `Controls = ["stop","horn"]` on simple: `control 'horn' is only for a diesel cab`
    - blank name: `a look needs a name`
    - duplicate id: the existing duplicate-id message
    - Each message carries `kind` `throttles` and the look's id.
  - `A_function_icon_must_be_a_known_one`:
    - `LocoFunction(0, "Headlight") { Icon = "light" }` passes.
    - `Icon = "lamp"` fails with `loco 'l1' function 0: unknown icon 'lamp'; use one of light, horn, bell, sound, mute, coupler, brake, smoke, fan, dim, shunt, door, generic`.
  - `A_look_can_be_added_changed_and_removed_live_and_is_saved_to_throttles_json`:
    - Through `ConfigStore.EditAsync` with `ConfigEdit.Add/Update/Remove(ConfigKind.Throttles, …)`.
    - After each edit, read `throttles.json` back and compare to `store.Config.Throttles`.
    - After removing the last look the file is gone, or empty, the same as any other kind.
  - `The_snapshot_carries_the_configured_looks`: `RailwaySnapshots.Of(store).Config.Throttles` equals the config's.
  - `A_folder_without_throttles_json_loads_with_no_looks_and_icons_round_trip`: load `samples/layout-demo` (no
    `throttles.json`), and save a loco whose function has an icon. The file reads back with `"icon": "horn"`.

- [ ] **Step 2: Run them to see them fail to build**

  Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~ThrottleConfigTests`
  Expected: build errors naming `ThrottleConfig`, `ConfigKind.Throttles` and `Icon`.

- [ ] **Step 3: Implement**
  - The records and statics, as in the Interfaces block.
  - `ConfigKind.Throttles` goes last in the enum, with file `throttles.json` and path `throttles`.
  - Wire the new kind into every switch that lists `ConfigKind.Routes`. Find them with
    `grep -rn "ConfigKind.Routes" src`. They are in `ConfigEdit.cs`, `ConfigFolder.cs`, `ConfigValidator.cs`,
    `ShellCommandParser.cs` (`("throttle", ConfigKind.Throttles)`) and any `ChangedKinds` list.
  - Nothing refers to a look, so `ReferenceMap` needs no change. Say so in a comment where kinds are listed.
  - `RailwaySnapshots` sets `Throttles` on the config snapshot.

- [ ] **Step 4: Run the tests and the Service, Api and CLI suites**

  Run: `dotnet test test/DCCRailway.Service.Test && dotnet test test/DCCRailway.Api.Test`, and the CLI tests if
  they are a separate project (they are in `Service.Test` or `Server.Test`; check with `ls test`).
  Expected: all pass.

- [ ] **Step 5: Commit** `config: throttle looks in throttles.json and an icon on each function`

---

### Task 2: Throttle sessions in the service

**Files:**
- Create: `src/DCCRailway.Service/Throttles/ThrottleSessions.cs`,
  `src/DCCRailway.Service/Throttles/ThrottleExceptions.cs`, `src/DCCRailway.Api/Service/Api/ThrottleBodies.cs`
- Modify: `RailwayEvents.cs` (`EventCause.Session`), `ApiJson.cs` (event type), `RailwaySnapshot.cs`
  (`RailwaySnapshot.Throttles`), `RailwayService.cs`, `ConfigStore.cs`, `RailwaySnapshots.cs`
- Test: `test/DCCRailway.Service.Test/Throttles/ThrottleSessionsTests.cs` (new)

**Interfaces:**
- Consumes: Task 1's `ConfigKind.Throttles` (nothing else).
- Produces:
  - In `DCCRailway.Service.Api`:
    - `public sealed record ThrottleSessionSnapshot(string Session, string Name, IReadOnlyList<string> Locos)`
    - `public sealed record ThrottleSessionChanged(string Session, string Name, IReadOnlyList<string> Locos, bool Open) : RailwayEvent("")`,
      with `string? Reason { get; init; }` and `const string Ended = "ended", Lapsed = "lapsed", Switched = "switched"`
    - `public sealed record OpenThrottleRequest(string Name)`
    - `public sealed record ThrottleSessionReply(string Session, string Name, int HeartbeatMs, int GraceMs)`
    - `public sealed record ThrottlesReply(IReadOnlyList<ThrottleSessionSnapshot> Sessions)`
  - `RailwaySnapshot.Throttles` (init, `IReadOnlyList<ThrottleSessionSnapshot>`, default `[]`)
  - `EventCause.Session = "session"`
  - In `DCCRailway.Service.Throttles`:
    - `public sealed class ThrottleSessions : IDisposable` with:
      - `static readonly TimeSpan Heartbeat` (1 s), `Grace` (3 s), `CheckEvery` (0.5 s)
      - `ThrottleSessionSnapshot Open(string name)`: `ArgumentException` for a bad name, message
        `a throttle needs a name of 1 to 40 characters`
      - `bool Beat(string session)`: false when not open
      - `IReadOnlyList<ThrottleSessionSnapshot> All()`
      - `ThrottleSessionSnapshot Take(string session, string loco)`
      - `Task<ThrottleSessionSnapshot> ReleaseAsync(string session, string loco, CancellationToken ct)`
      - `Task EndAsync(string session, CancellationToken ct)`
      - `string Holding(string session, string loco)`: beats, and returns the session's name for the cause;
        `NotHeldException` when the session does not hold the loco
      - `internal void EndAll(string reason)`
      - `internal void Follow(RailwayConfig next, IdentityMap? identity)`
    - `NoSessionException(string session)`, message `no throttle session '<id>'; open a new one`
    - `NotHeldException(string name, string loco)`, message
      `throttle '<name>' does not hold loco '<loco>'; take it first`
    - An unknown loco throws the existing `UnknownEntityException`.
  - `RailwayService`:
    - `public Task EmergencyStopLocoAsync(string locoIdOrAddress, CancellationToken ct = default, EventCause? cause = null)`,
      through `IThrottleService.EmergencyStopAsync`, recording the cause the same way `StopLocoAsync` does
    - `internal void Announce(RailwayEvent e) => Publish(this, e)`
  - `ConfigStore.Throttles` (`ThrottleSessions`)

- [ ] **Step 1: Write the failing tests** in `ThrottleSessionsTests`:
  - Use a `ConfigStore` on a temp copy of `samples/layout-demo` with a `FakeTimeProvider`, as `ConfigStoreTests`
    does. Collect `store.Service.EventRaised` into a list.
  - Read the simulator's loco state with `store.Service.State.Loco(...)`.
  - The tests:
  - `Open_take_and_beat_keep_a_session_and_publish_its_state`:
    - Open "Trevor's phone", take the demo's first loco, advance 2.5 s and beat, then advance 2.5 s more.
    - The session is still in `All()` holding the loco.
    - Two `ThrottleSessionChanged` were published (open, take), both `Open: true`, the second with `Locos = [loco]`.
  - `A_silent_session_lapses_after_the_grace_and_its_running_loco_is_stopped_at_once`:
    - Take the loco and set speed 40 through `store.Service.SetLocoSpeedAsync`.
    - Advance 3.6 s.
    - `ThrottleSessionChanged { Open: false, Reason: "lapsed" }` is published.
    - The loco's state is speed 0, and the `LocoStateChanged` has `Cause.Kind == "session"` and the session's
      name as its id.
    - `Beat` returns false.
  - `A_loco_another_session_holds_is_not_stopped_when_one_lapses`:
    - Sessions A and B take the loco, set speed 40, and only B beats.
    - After 3.6 s, A has lapsed and the loco is still at 40.
    - B then ends with `EndAsync` and the loco is at 0.
  - `Releasing_the_last_holder_stops_the_loco_and_releasing_a_shared_one_does_not` (ordinary stop: direction kept).
  - `Taking_twice_and_releasing_what_is_not_held_change_nothing`: no extra events, no error.
  - `A_beat_that_arrives_just_before_the_check_keeps_the_session`:
    - Advance 2.9 s, beat, then advance 0.2 s.
    - The session is still open, and no stop was sent.
  - `Holding_names_the_session_and_refuses_a_loco_it_does_not_hold`: throws `NotHeldException` with the message
    above.
  - `Unknown_sessions_and_locos_are_refused`: `NoSessionException`, `UnknownEntityException`, and the bad name
    `ArgumentException` for `""`, `"   "` and 41 characters.
  - `An_edit_that_renames_a_held_loco_is_followed_and_one_that_removes_it_releases_it_without_moving_it`:
    - Through `store.EditAsync`.
    - The session's locos change and a `ThrottleSessionChanged` is published.
    - The loco's speed is unchanged.
  - `A_restart_keeps_sessions_and_a_lapse_after_it_stops_the_loco_on_the_new_service`.
  - `A_switch_ends_every_session_before_the_old_layout_is_stopped`:
    - Use `ConfigStore.SwitchAsync` to a second temp copy.
    - The events show `ThrottleSessionChanged { Open: false, Reason: "switched" }` before the old service's e-stop
      `LocoStateChanged`.
    - `All()` is empty afterwards.
  - `The_snapshot_lists_the_open_sessions`: `RailwaySnapshots.Of(store).Throttles`.
  - `Disposing_the_store_stops_the_timer`: advance after dispose; nothing is published and nothing throws.

- [ ] **Step 2: Run them to see them fail to build**

  Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~ThrottleSessionsTests`
  Expected: build errors naming `ThrottleSessions`.

- [ ] **Step 3: Implement**
  - `ThrottleSessions`:
    - It is constructed by `ConfigStore` with `() => Service`, the store's `TimeProvider` (or `System`) and the
      logger.
    - The timer is `time.CreateTimer(_ => Check(), null, CheckEvery, CheckEvery)`.
    - Its state is a `Dictionary<string, Session>`, each session with its name, `HashSet<string>` locos in take
      order, and last beat time, all under one `Lock`.
  - `Check()`:
    1. Under the lock, find each session silent for more than `Grace` and remove it.
    2. Work out which of its locos no remaining session holds.
    3. Outside the lock, announce each closed session, then e-stop each of those locos.
    - Each stop is its own task. A failure is logged as a warning (`could not stop loco {Loco} after throttle
      {Name} lapsed: {Reason}`) and never throws out of the timer.
  - `ReleaseAsync` and `EndAsync` decide under the lock and stop outside it, with `StopLocoAsync`.
  - Announce with `Service.Announce(...)` after the lock is released, in the order the changes were made.
  - `ConfigStore` wiring:
    - It creates `Throttles` in the constructor and disposes it in `DisposeAsync`.
    - After a successful edit it calls `Throttles.Follow(outcome.Next, outcome.Identity)`, and after a successful
      restart `Throttles.Follow(next, null)`.
    - In the switch path, `Throttles.EndAll(ThrottleSessionChanged.Switched)` runs just before
      `old.EmergencyStopAllAsync`.
  - `RailwaySnapshots.Of(ConfigStore)` adds `Throttles = store.Throttles.All()`.
  - Add `ThrottleSessionChanged` to `ApiJson`'s event types.

- [ ] **Step 4: Run the tests, then the Service and Server suites**

  Run: `dotnet test test/DCCRailway.Service.Test && dotnet test test/DCCRailway.Server.Test`
  Expected: all pass. The new event type must not upset the event-stream or history tests. If one lists every
  event type, add this one to it.

- [ ] **Step 5: Commit** `service: throttle sessions with a heartbeat that stops a loco nobody holds`

---

### Task 3: Session routes on the server

**Files:**
- Create: `src/DCCRailway.Server/Endpoints/ThrottleEndpoints.cs`
- Modify: `ServerHost.cs` (map them); `CommandEndpoints.cs` (`Run` internal)
- Test: `test/DCCRailway.Server.Test/ThrottleEndpointTests.cs` (new)

**Interfaces:**
- Consumes: Task 2's `ThrottleSessions`, its exceptions and the bodies.
- Produces: these routes, each with `.Reads<>`, `.Produces<>` and `.ProducesErrors(...)` as the existing routes do,
  so they appear in the OpenAPI document:

  | Route | Body | Reply | Errors |
  |---|---|---|---|
  | `POST /api/throttles` | `OpenThrottleRequest` | 201 `ThrottleSessionReply` | 400 bad name |
  | `GET /api/throttles` | | `ThrottlesReply` | |
  | `POST /api/throttles/{session}/heartbeat` | | 204 | 404 |
  | `DELETE /api/throttles/{session}` | | 204 | 404 |
  | `POST /api/throttles/{session}/locos/{loco}` | | `ThrottleSessionSnapshot` | 404 session or loco |
  | `DELETE /api/throttles/{session}/locos/{loco}` | | `ThrottleSessionSnapshot` | 404 session |
  | `POST /api/throttles/{session}/locos/{loco}/speed` | `LocoSpeedRequest` | `LocoSpeedReply` | 400, 404, 409, 503 |
  | `POST /api/throttles/{session}/locos/{loco}/function` | `LocoFunctionRequest` | `LocoFunctionReply` | 400, 404, 409, 503 |
  | `POST /api/throttles/{session}/locos/{loco}/stop` | | `LocoStopReply` | 404, 409, 503 |

  - Errors use `ApiResults.Problem` with the exceptions' messages.
  - The three loco commands parse and check their bodies exactly as the sessionless routes do: reuse their
    parsing, don't copy it.
  - They run through `CommandEndpoints.Run` (503 while restarting), with the cause `Client` and the session's name.
  - Heartbeat, take, release, end and list never wait for or refuse on a restart.

- [ ] **Step 1: Write the failing tests** in `ThrottleEndpointTests`, against `ServerFixture.StartAsync()`:
  - `A_throttle_opens_takes_a_loco_and_drives_it`:
    - Open, take, then set speed 30 forward.
    - The reply is `LocoSpeedReply`, and the snapshot (`GET /api/state`) shows the speed and `throttles` holding
      the loco.
  - `Every_client_sees_a_session_s_speed_change_including_the_sender`:
    - Two WebSocket clients are open.
    - The session sets speed 20.
    - Both get a `LocoStateChanged` for the loco with speed 20 and `cause: {kind:"client", id:"<name>"}`.
    - This is the spec's "check what exists" row: if it passes at once, keep it as the guard and say so in the
      commit message.
  - `Both_clients_see_sessions_open_take_and_end`: `ThrottleSessionChanged` on both streams.
  - `A_command_for_a_loco_the_session_does_not_hold_is_409_and_sends_nothing`: no `LocoStateChanged` within 500 ms.
  - `An_unknown_session_is_404_with_open_a_new_one`, for heartbeat, take and speed.
  - `A_bad_name_is_400`, and `A_bad_speed_is_400_as_on_the_sessionless_route`.
  - `Heartbeats_are_answered_while_the_layout_restarts`:
    - Hold a restart open with `ConfigStore.RestartSeam` (the seam `ConfigStoreTests` uses).
    - The beat is 204 and the speed command is 503.
  - `The_routes_are_in_the_openapi_document`.

- [ ] **Step 2: Run them to see them fail (404s)**

  Run: `dotnet test test/DCCRailway.Server.Test --filter FullyQualifiedName~ThrottleEndpointTests`
  Expected: failures, because the routes are not mapped.

- [ ] **Step 3: Implement** `ThrottleEndpoints.Map(IEndpointRouteBuilder app)` and call it from `ServerHost`.

- [ ] **Step 4: Run the tests and the Server suite**

  Run: `dotnet test test/DCCRailway.Server.Test`
  Expected: all pass. The test that compares the OpenAPI document with the routes (if any) passes with the new ones.

- [ ] **Step 5: Commit** `server: throttle session routes; a session drives only the locos it holds`

---

### Task 4: The throttle port

**Files:**
- Create: `src/DCCRailway.Server/ThrottleListener.cs`
- Modify: `ServerOptions.cs`, `ServerHost.cs`, `TokenAuth.cs`, `Program.cs`, `CommandEndpoints.cs` (`MapDriving`,
  internal `LocoImage`), `test/DCCRailway.Server.Test/ServerFixture.cs`
- Test: `test/DCCRailway.Server.Test/ThrottlePortTests.cs` (new), `ServerOptionsTests.cs` (existing: new cases)

**Interfaces:**
- Consumes: Task 3's `ThrottleEndpoints.Map`.
- Produces:
  - `ServerOptions`:
    - `init` properties `int? ThrottlePort`, `string? ThrottleUrls`, `string? ThrottleToken`
    - `const string ThrottleTokenVariable = "DCC_THROTTLE_TOKEN"`
    - `string? ThrottleAddressFor(int? configPort)`, following ruling 10
    - `ToString` shows `ThrottleToken = set|none`
    - `Usage` gains `--throttle-port <n>` (0 off), `--throttle-urls <urls>` and `--throttle-token <t>`
  - `TokenAuth(string? token, string? alsoAccepted = null)`. `alsoAccepted` counts only when `token` is set.
  - `public sealed class ThrottleListener : IHostedService`:
    - `IReadOnlyList<string> Urls` (the bound addresses, after start)
    - `CommandEndpoints.MapDriving(IEndpointRouteBuilder)`, which maps power, e-stop, turnout position and route set
  - `ThrottlePortException(string address, Exception inner)`
  - `ServerHost.BindFailure`:
    - For it: `error: cannot listen on the throttle port <n>: <reason>. Choose another with --throttle-port <n>, or 0 to turn it off.`
    - For every other failure, the line is unchanged.
  - `ServerFixture`:
    - `StartAsync(..., bool throttle = false, string? throttleToken = null)` sets `ThrottleUrls = "http://127.0.0.1:0"`
      when asked.
    - `ThrottleAddress` (`Uri?`)
    - `Throttle` (`HttpClient`)

- [ ] **Step 1: Write the failing tests**
  - In `ServerOptionsTests`:
    - `--throttle-port 0` gives no throttle address.
    - `--port 8080` gives `http://0.0.0.0:8081`.
    - No options and config port 5000 give `5001`.
    - `--urls` alone gives none.
    - `--throttle-urls` wins over everything.
    - `--port 65535` gives none.
    - `--throttle-port 70000` is an error: `--throttle-port must be a number from 0 to 65535, got '70000'`.
    - The token comes from the option, else `DCC_THROTTLE_TOKEN`.
    - `ToString` never contains the token.
  - In `ThrottlePortTests`, with `ServerFixture.StartAsync(throttle: true)`:
    - `The_throttle_port_serves_state_events_sessions_and_driving`:
      - `GET /api/state` is 200 and the WebSocket opens.
      - Open, take and speed work.
      - `POST /api/routes/<demo route>/set`, `POST /api/turnouts/<id>/position`, `POST /api/power` and
        `POST /api/estop` work.
    - `Every_other_route_is_refused_on_the_throttle_port`:
      - For every `(method, template)` in `fixture.Routes` that is not in the allowed set (ruling 10), send the
        request to the throttle port.
      - Fill the template's parameters with `x` (`{kind}` with `turnouts`), and use an empty JSON body where the
        method has one.
      - Expect 403 with `not available on the throttle port`.
      - The test lists its allowed set once, as data.
      - It asserts at least 20 routes were refused, so an empty route list cannot pass.
    - `GET /openapi/v1.json` on the throttle port is 403.
    - `With_a_throttle_token_the_throttle_port_needs_it_or_the_main_token_and_the_main_port_refuses_it`:
      - Main token `m` and throttle token `t`.
      - The throttle port: none gives 401, `t` 200, `m` 200, and the WebSocket with `?token=t` opens.
      - The main port with `t` gives 401.
      - `GET /api/auth` on the throttle port says required.
    - `Without_a_throttle_token_the_throttle_port_is_open_even_when_the_main_port_has_one`.
    - `Events_from_either_port_reach_both`:
      - A session on the throttle port sets speed.
      - A WebSocket on the main port gets the `LocoStateChanged` with the same `seq` as the throttle port's stream.
    - `A_throttle_port_in_use_stops_the_server_with_one_line`:
      - Hold a port with a `TcpListener`, then start with `ThrottleUrls` on it.
      - `StartAsync` throws, `BindFailure` gives the throttle line, and the store is disposed (the folder can be
        deleted).
    - `Stopping_the_server_closes_the_throttle_port`: after dispose, a connect to it is refused.

- [ ] **Step 2: Run them to see them fail** (build errors on the new options and fixture members)

- [ ] **Step 3: Implement**
  - `ThrottleListener.StartAsync` builds a `WebApplication` with these parts:
    - The same host logger setup as the main app (factor out a `HostLogger(logger)` helper in `ServerHost`
      rather than copying it).
    - `UseUrls(address)`.
    - Singletons: the main app's `ConfigStore`, `EventSequence`, `EventStream.Seams`, `RequestSeams` and a
      `TokenAuth(throttleToken, mainToken)`.
    - `UseWebSockets`, the token middleware, the `X-Dcc-Seq` middleware and `UseRouting`.
    - These mappings:
      - `GET /api/auth` and `GET /api/state`, factored into `ServerHost` helpers shared by both apps
      - `EventStream.Map`
      - the loco image route
      - `ThrottleEndpoints.Map` and `CommandEndpoints.MapDriving`
    - Then a terminal middleware: 403 problem for `/api/` and `/openapi/`, 404 otherwise.
  - A start failure is wrapped as `ThrottlePortException`.
  - `StopAsync` stops and disposes the second app.
  - Register the listener after `StoreShutdown`. Hosted services stop in reverse order, so the throttle port closes
    before the store stops.
  - `Program` says the throttle address on start, beside the main one. If the main port's start-up line is logged
    in `ServerHost` instead, add it there.

- [ ] **Step 4: Run the Server suite three times in a row** (ports and listeners are where flakiness hides)

  Run: `for i in 1 2 3; do dotnet test test/DCCRailway.Server.Test || break; done`
  Expected: three passes.

- [ ] **Step 5: Commit** `server: a throttle port that serves only what a driver needs, with its own token`

---

### Task 5: The client speaks sessions, and Phase 2A's "Ends with"

**Files:**
- Create: `src/DCCRailway.Client/ThrottleHolders.cs`
- Modify: `IRailwayServer.cs`, `RailwayApiClient.cs`, `StateMirror.cs`; `src/DCCRailway.Web/State/StateKey.cs`,
  `RailwayState.cs`, `LogLines.cs`; `test/DCCRailway.Web.Test/Fakes/FakeControl.cs`; `README.md`
- Test: `test/DCCRailway.Server.Test/ServerClientTests.cs` (new cases); `test/DCCRailway.Web.Test/LogLinesTests.cs`,
  `RailwayStateTests.cs`; `test/DCCRailway.Server.Test/ThrottleEndsWithTests.cs` (new)

**Interfaces:**
- Consumes: Tasks 2 to 4.
- Produces:
  - `IRailwayServer` gains:
    - `Task<ThrottleSessionReply> OpenThrottleAsync(string name, CancellationToken ct)`
    - `Task<bool> ThrottleHeartbeatAsync(string session, CancellationToken ct)`: false on 404
    - `Task EndThrottleAsync(string session, CancellationToken ct)`
    - `Task<ThrottleSessionSnapshot> TakeLocoAsync(string session, string loco, CancellationToken ct)`
    - `Task<ThrottleSessionSnapshot> ReleaseLocoAsync(string session, string loco, CancellationToken ct)`
    - `Task ThrottleSpeedAsync(string session, string loco, int speed, string? direction, CancellationToken ct)`
    - `Task ThrottleFunctionAsync(string session, string loco, int function, bool on, CancellationToken ct)`
    - `Task ThrottleStopAsync(string session, string loco, CancellationToken ct)`
    - `Task<IReadOnlyList<ThrottleSessionSnapshot>> ThrottlesAsync(CancellationToken ct)`
  - Errors map as the other client calls do. A 409 becomes the client's existing refusal exception, carrying the
    server's message.
  - `public static class ThrottleHolders { IReadOnlyList<ThrottleSessionSnapshot> Of(RailwaySnapshot s, string loco) }`
  - `StateMirror` handles `ThrottleSessionChanged`: open replaces or adds the session by id, closed removes it.
    `Throttles` comes from each snapshot.
  - `StateKind.Throttle`. `RailwayState` wakes every `Throttle` watcher, and the `Loco` watchers for the locos in the
    session's list before and after the change.
  - `LogLines` lines:
    - `Throttle Trevor's phone opened`
    - `Throttle Trevor's phone holds 4472, 1501`
    - `Throttle Trevor's phone holds no loco`
    - `Throttle Trevor's phone ended`
    - `Throttle Trevor's phone stopped answering`
    - `Throttle Trevor's phone ended: layout switched`
  - The cause `session` reads `by throttle <name>`. A loco takes its label as in `LogLines.Loco`.
  - `FakeControl`: `Throttles` (list), `OnThrottle` (callback per call, for tests), and session calls that update
    `Throttles` and raise `ThrottleSessionChanged` through the fake's event channel.

- [ ] **Step 1: Write the failing tests**
  - In `ServerClientTests`, against a real server:
    - `The_client_opens_beats_takes_drives_releases_and_ends`.
    - `A_beat_for_an_ended_session_is_false`.
    - `The_mirror_follows_sessions_from_the_stream`: two clients; one opens and takes, and the other's
      `ThrottleHolders.Of(snapshot, loco)` lists it.
  - In `LogLinesTests`, a case per line above.
  - In `RailwayStateTests`: `A_session_change_wakes_throttle_watchers_and_the_loco_watchers_it_concerns`.
  - `ThrottleEndsWithTests.Two_clients_on_the_throttle_port_share_a_loco_and_it_stops_when_both_go_quiet`:
    - One `ServerFixture.StartAsync(throttle: true)`, with two `RailwayApiClient`s on its throttle address.
    - Each opens a session and takes the demo's first loco. Each beats every second from a background loop.
    - A sets speed 40, and B's mirror shows 40 within 2 s.
    - B sets speed 10, and A's mirror shows 10.
    - A's loop stops, and the loco is still at 10 after 4 s, because B holds it.
    - B's loop stops, and within 4 s both mirrors show speed 0 and no session.
    - This uses real time. The grace is 3 s and the check is 0.5 s, so 4 s is the bound. Waits use the existing
      `WaitFor` helpers with a 10 s ceiling.

- [ ] **Step 2: Run them to see them fail to build**

- [ ] **Step 3: Implement**, then update `README.md`:
  - A section "Throttle sessions and the throttle port" with:
    - The routes table.
    - The heartbeat rule: beat every second; after 3 s of silence locos nobody else holds are stopped.
    - The ports and tokens, with `curl` examples: open, take, speed, beat.
  - The `throttles.json` format and `icon` values, beside the other config kinds.
  - Run the examples against a real `dcc-server` on the demo, and paste the real replies.

- [ ] **Step 4: Run every suite**

  Run: `scripts/test.sh` and `scripts/test.sh --e2e` (the log lines and state kinds touch the web app)
  Expected: all pass.

- [ ] **Step 5: Commit** `client: throttle sessions, holders in the mirror and the log; Phase 2A ends`
