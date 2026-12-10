# Phase 2 — Roster and Routes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A loco roster with names and function labels, and named routes that set their turnouts with one command and
report whether they are set, all live-editable and driven from `dcc`.

**Architecture:** `LocoConfig` gains optional roster fields. Routes are a new config kind (`routes.json`) that goes
through the Phase 1 machinery: `ConfigEdits`, `ReferenceMap`, `ConfigValidator`, `ConfigFolder` and live apply. A pure
`RouteTracker` works out each route's state from turnout positions. The service publishes `RouteStateChanged` beside
`TurnoutPositionChanged`. `SetRouteAsync` commands the turnouts through the ordinary `SetTurnoutAsync` path, with a gap
between commands.

**Tech Stack:** C# / .NET 11, NUnit, Spectre CLI (`dcc`), Serilog.

**Spec:** `docs/superpowers/specs/2026-12-11-roster-routes-design.md`. Its parent is
`docs/superpowers/specs/2026-12-09-backend-roadmap-design.md`.

## Global Constraints

- All new loco fields are optional. Every existing `locos.json`, and the single-file config, loads unchanged, and a
  null field is omitted when written (`WhenWritingNull`, as for `note`).
- Function numbers are 0–28.
- Route positions are `normal` or `thrown`. Route state is `active`, `setting` or `inactive`, and an unknown turnout
  position counts as not matching.
- `routeStepMs` in `railway.json` defaults to 250. A route's own `stepMs` overrides it. Both must be 0 or more.
- There is no occupancy lock: a route or turnout command is never refused because of a block.
- Routes set turnouts only. Signals follow through the rule books, unchanged.
- An edit never moves hardware. A route that is being set when an edit lands finishes with the turnouts it started with.
- **BINDING concurrency rule (Phase 1):**
  - Event handlers only enqueue.
  - Nothing calls a connection or awaits while holding a service or engine lock.
  - The lock order is connection → `_blockGate` → tracker → `_engineGate`. Any new lock comes last and is a leaf.
- Every item, the route included, keeps the optional `note`.
- Commit trailer: `Co-Authored-By: <the model that wrote it> <noreply@anthropic.com>`.

## Review Focus

1. **A turnout renamed or removed while a route uses it.** Renaming rewrites the route. Removing it is refused, with
   `route '<id>': unknown turnout '<t>'`.
2. **Route set twice quickly, or set while an edit removes it.** The second set restarts the sequence. A removed
   route's sequence stops sending, and no `RouteStateChanged` is published for an id that no longer exists.
3. **A turnout with feedback that never confirms.** The route stays `inactive` after setting, never `active` on the
   command alone. This follows `StateStore.TurnoutPosition`.
4. **A function label that matches a number** (for example `"label": "2"`). A number always means the number, so a
   label must not be all digits.
5. **A loco id that is also a route id.** Route ids share the entity id namespace (`EntityKinds`), so a duplicate is
   refused, as for any other entity.

---

### Task 1: Roster fields on locos

**Files:**
- Modify:
  - `DCCRailway.Service/Config/RailwayConfig.cs`: `LocoConfig`, plus a new `LocoFunction` record;
  - `DCCRailway.Service/Config/ConfigValidator.cs`: the loco loop.
- Test: `DCCRailway.Service.Test/Config/RosterTests.cs`.

**Interfaces:**
- Produces:
  - `public sealed record LocoFunction(int Number, string Label, bool Momentary = false)`.
  - On `LocoConfig`, these init properties, keeping the positional constructor so the 25 existing initialisers
    compile:
    - `string? Name`, `string? Road`, `string? RoadNumber` (JSON `number`);
    - `IReadOnlyList<LocoFunction>? Functions`;
    - `string? Image`.
  - `LocoConfig.FunctionNumber(string numberOrLabel) → int?`: the number if it is all digits, otherwise the number of
    the function whose label matches (ignoring case). Null if neither.

- [ ] **Step 1: Write the failing tests**
  - `Roster_OldLocoFile_LoadsUnchanged`: a `locos.json` with only id/address/connection round-trips byte for byte.
  - `Roster_FullLoco_RoundTrips`: a loco with every field round-trips through `ConfigFolder` save and load.
  - `Roster_Checks` (TestCase). Expected errors:
    - function 29: `loco 'x': function number must be 0-28, got 29`;
    - duplicate number 2: `loco 'x': function 2 listed twice`;
    - duplicate label "Bell"/"bell": `loco 'x': function label 'bell' used twice`;
    - empty label: `loco 'x': function 3 has no label`;
    - all-digit label "2": `loco 'x': function label '2' must not be a number`.
  - `Roster_MissingImage_IsWarning`: `image: "img/none.png"` with no file gives the warning
    `loco 'x': image 'img/none.png' not found`, and no error. The path is taken from `BaseDirectory`.
  - `FunctionNumber_ByNumberOrLabel`: `"2"` → 2; `"bell"` → the Bell function's number; `"nope"` → null.
- [ ] **Step 2:** Run `dotnet test --filter RosterTests`. Expected: FAIL (does not compile).
- [ ] **Step 3:** Add the record, the properties, the checks and `FunctionNumber`.
- [ ] **Step 4:** Run `--filter RosterTests`, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(config): roster fields on locos`.

### Task 2: Roster commands and functions by label

**Files:**
- Modify:
  - `DCCRailway.Service/RailwayService.cs`: `SetLocoFunctionAsync` overload;
  - `DCCRailway.Cli/Shell/ShellCommand.cs`, `ShellCommandParser.cs`, `ShellRunner.cs`.
- Test: `DCCRailway.Service.Test/CliTests.cs`, `DCCRailway.Service.Test/RailwayServiceTests.cs`.

**Interfaces:**
- Consumes: `LocoConfig.FunctionNumber` (Task 1).
- Produces:
  - `Task SetLocoFunctionAsync(string locoIdOrAddress, string functionNumberOrLabel, bool on, CancellationToken ct = default)`.
    It throws `UnknownEntityException("loco '<id>' has no function '<label>'")` when the label is unknown, or when
    given a label for a raw address.
  - `LocoFunctionCommand(string Loco, string Function, bool On)` replaces the int form.
  - `RosterCommand(string? Loco)`.

- [ ] **Step 1: Write the failing tests**
  - Parser:
    - `loco x fn bell on` → `LocoFunctionCommand("x","bell",true)`;
    - `loco x fn 30 on` still fails with `LocoFunctionUsage` (a number over 28 is out of range, not a label);
    - `roster` → `RosterCommand(null)`;
    - `roster x` → `RosterCommand("x")`.
  - Service: `LocoFunction_ByLabel_SendsNumber` (the simulator sees function 1 for "Bell" = 1);
    `LocoFunction_UnknownLabel_Throws`.
  - CLI output:
    - `roster` prints one line per loco: `id  address  name  road number  connection`, with empty columns blank.
    - `roster x` prints the loco, then one line per function: `F<n>  <label>` plus ` (momentary)` when it is one.
- [ ] **Step 2:** Run the filters. Expected: FAIL.
- [ ] **Step 3:** Implement. Update the usage strings to `fn <0-28|label>` and add `roster [id]` to help.
- [ ] **Step 4:** Run the filters, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(cli): roster command and functions by label`.

### Task 3: Routes as a config kind

**Files:**
- Modify:
  - in `DCCRailway.Service/Config/`: `RailwayConfig.cs`, `ConfigKind.cs`, `ConfigEdit.cs` (every kind switch and
    `EntityKinds`), `ConfigFolder.cs`, `ReferenceMap.cs`, `ConfigValidator.cs`, `ConfigChanged.cs` (doc list);
  - `DCCRailway.Service/StateStore.cs` (the rename and remove switches);
  - `DCCRailway.Service/RailwayService.cs` (`ForgetRemoved` and `ChangedKinds` list routes);
  - `DCCRailway.Cli/Shell/ShellCommandParser.cs` (the `("route", ConfigKind.Routes)` kind word for
    add/update/remove/rename).
- Test: `DCCRailway.Service.Test/Config/RouteConfigTests.cs`, and the existing `ConfigEditTests` reference-map test.

**Interfaces:**
- Produces:
  - `public sealed record RouteTurnout(string Turnout, string Position)`.
  - `public sealed record RouteConfig(string Id, IReadOnlyList<RouteTurnout> Turnouts)`, with init properties
    `string? Name`, `int? StepMs` and `string? Note`.
  - `ConfigKind.Routes`, in the file `routes.json`, with the edit word `route`.
  - `RailwayConfig.Routes` (default `[]`) and `RailwayConfig.RouteStepMs` (default 250, kept in `railway.json`).
  - `RouteTurnout.State() → DCCTurnoutState?`: `normal` → Closed, `thrown` → Thrown, any case, trimmed; otherwise null.
  - A `ReferenceMap` entry (`RouteConfig`, `Turnouts`) that lists and rewrites turnout ids.

- [ ] **Step 1: Write the failing tests**
  - `Routes_FolderRoundTrip`, and `Routes_MissingFile_IsEmptyList` (the Phase 1 rule for a missing kind file).
  - `Routes_Checks` (TestCase). Expected errors:
    - an unknown turnout: `route 'r': unknown turnout 't9'`;
    - a repeated turnout: `route 'r': turnout 't1' listed twice`;
    - a bad position: `route 'r': position must be normal or thrown, got 'left'`;
    - an empty route: `route 'r': has no turnouts`;
    - a negative step: `route 'r': stepMs must be 0 or more, got -1`;
    - a negative layout step: `railway: routeStepMs must be 0 or more, got -1`;
    - an id clash: a route id equal to a turnout id gives `duplicate id`.
  - `Routes_RenameTurnout_RewritesRoute` (through `ConfigEdits.Apply`).
  - `Routes_RemoveUsedTurnout_IsRefused`: `ConfigStore` refuses the edit with the unknown-turnout error, and the
    files are unchanged.
  - `Routes_LiveAddRenameRemove`: through `ConfigStore` on a running service. `ConfigChanged.Kinds` contains `routes`,
    and nothing is sent to hardware.
  - The `ReferenceMap.Fields` coverage test passes with the new field.
- [ ] **Step 2:** Run the filters. Expected: FAIL.
- [ ] **Step 3:** Implement. Every `ConfigKind` switch gets a `Routes` arm; the compiler finds any that are missed.
- [ ] **Step 4:** Run the filters, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(config): routes kind`.

### Task 4: Route state and `RouteStateChanged`

**Files:**
- Create:
  - `DCCRailway.Service/Routes/RouteTracker.cs`;
  - `DCCRailway.Service/Routes/RouteEvents.cs`.
- Modify:
  - `DCCRailway.Service/RailwayService.cs`: hold the tracker in `Layout`; feed it from `Publish`; rebuild it on apply;
  - `DCCRailway.Service/StateStore.cs`: store route states.
- Test: `DCCRailway.Service.Test/Routes/RouteTrackerTests.cs`.

**Interfaces:**
- Consumes: `RouteConfig`, `RouteTurnout.State()` (Task 3); `StateStore.TurnoutPosition` and `TurnoutPositionChanged`
  (existing).
- Produces:
  - `public enum RouteState { Inactive, Setting, Active }`.
  - `public sealed record RouteStateChanged(string RouteId, RouteState State) : RailwayEvent("")`, with `EntityId` set
    as for `TurnoutPositionChanged`.
  - `internal sealed class RouteTracker`. It is pure, does no I/O and holds no locks of its own; the service
    serialises calls under a new leaf lock `_routeGate`. Its members:
    - `RouteTracker(IReadOnlyList<RouteConfig> routes, Func<string, DCCTurnoutState> position)`;
    - `IReadOnlyList<RouteStateChanged> Prime()`: every route's starting state;
    - `IReadOnlyList<RouteStateChanged> TurnoutMoved(string turnoutId)`: the routes using it whose state changed;
    - `IReadOnlyList<RouteStateChanged> SetSetting(string routeId, bool setting)`;
    - `RouteState State(string routeId)`;
    - `static RouteTracker Carry(RouteTracker old, IReadOnlyList<RouteConfig> next, IReadOnlyList<RenameRecord> renames, Func<string, DCCTurnoutState> position, out IReadOnlyList<RouteStateChanged> changed)`.
      `Setting` carries over to the renamed id. A removed route is dropped with no event. `changed` lists only the
      routes whose state differs from the state before the edit, renamed routes included.
  - `StateStore.RouteState(string routeId) → RouteState` (Inactive when unknown). It is updated by
    `State.Apply(RouteStateChanged)`, and moved and removed on rename and remove like the other kinds.
- **State rule:**
  - `Setting` while the service is sending the route's commands.
  - Otherwise `Active` when every listed turnout's `TurnoutPosition` equals its wanted state.
  - Otherwise `Inactive`. Unknown never matches.
- **Wiring:**
  - In `Publish`, after `_hub.Publish(e)`: when `e` is `TurnoutPositionChanged`, take `_routeGate`, call
    `TurnoutMoved`, release it, then `Publish` each result.
  - In `ApplyConfigAsync`, take `_routeGate` where the turnout tracker is carried, call `Carry`, and publish
    `changed` after the new layout is live.
  - At start, publish `Prime()` after the layout is built.

- [ ] **Step 1: Write the failing tests** (pure tracker, with a dictionary for positions):
  - `Active_WhenAllMatch`.
  - `Inactive_WhenOneUnknown`.
  - `TurnoutMoved_OnlyAffectedRoutes`: two routes sharing t1; moving t2 changes only the route that has t2.
  - `Setting_OverridesActive_ThenRecomputes`.
  - `Carry_Rename_KeepsSetting_NoEventWhenSame`.
  - `Carry_Removed_NoEvent`.
  - `Carry_TurnoutListChanged_RecomputesAndReports`.
- Service-level, on the simulator:
  - `Service_RouteBecomesActive_WhenTurnoutsReport`, for a route of two turnouts without feedback, commanded by
    `SetTurnoutAsync`.
  - `Service_FeedbackNeverConfirms_StaysInactive`.
- [ ] **Step 2:** Run the filters. Expected: FAIL.
- [ ] **Step 3:** Implement per the interfaces and the wiring above.
- [ ] **Step 4:** Run the filters, then the full suite **three times**. Expected: PASS each time.
- [ ] **Step 5:** Commit `feat(service): route state and RouteStateChanged`.

### Task 5: Setting a route, and the route commands

**Files:**
- Modify:
  - `DCCRailway.Service/RailwayService.cs`;
  - `DCCRailway.Cli/Shell/ShellCommand.cs`, `ShellCommandParser.cs`, `ShellRunner.cs`, `EventFormatter.cs`.
- Test:
  - `DCCRailway.Service.Test/Routes/SetRouteTests.cs`;
  - `DCCRailway.Service.Test/CliTests.cs`.

**Interfaces:**
- Consumes: `RouteTracker.SetSetting` (Task 4).
- Produces:
  - `Task SetRouteAsync(string routeId, CancellationToken ct = default)`:
    - It throws `UnknownEntityException("unknown route '<id>'")` for an unknown route.
    - It captures the route's `RouteConfig` and step (`StepMs ?? RouteStepMs`) at the start.
    - It marks the route Setting, then calls `SetTurnoutAsync` for each turnout in list order. It waits the step on
      `Time` between commands, but not after the last.
    - Then it clears Setting.
    - A failed command is published as `CommandFailed(connection, "route <id> turnout <t>", error)`, and the rest carry
      on.
    - Each route has one running sequence, held in a `CancellationTokenSource` per route id. A new call for the same id
      cancels the old sequence, waits for it to stop, then starts. Setting is cleared only by the sequence that set it.
    - `StopAsync` cancels every sequence.
    - When an edit removes the route, its sequence is cancelled. When an edit renames it, the sequence's state moves to
      the new id through `Carry`.
  - `RouteState RouteStateOf(string routeId)` and `IReadOnlyList<RouteConfig> Routes()`.
  - Shell commands:
    - `RoutesCommand`; `routes` prints `id  name  state`;
    - `RouteShowCommand(string Route)`; `route <id>` prints one line per turnout: `<turnout>  wants <normal|thrown>  is <normal|thrown|unknown>`;
    - `RouteSetCommand(string Route)`; `route <id> set` returns once the commands are sent.
  - `EventFormatter`: `RouteStateChanged` → `route <id> <active|setting|inactive>`. `ShellRunner.IsFeedEvent` includes it.

- [ ] **Step 1: Write the failing tests** (`CountingTimeProvider` / fake time, simulator connection):
  - `SetRoute_CommandsInOrder_WithStepGap`: with a 250 ms step, the second command waits until time advances 250 ms.
  - `SetRoute_PerRouteStep_Overrides`.
  - `SetRoute_StepZero_NoWait`.
  - `SetRoute_StatesGoSettingThenActive`: the events, in order, are `setting` then `active`.
  - `SetRoute_Twice_RestartsAndClearsOnce`.
  - `SetRoute_FailedTurnout_PublishesCommandFailed_AndContinues`.
  - `SetRoute_EditRemovesRoute_StopsSending_NoEventForGoneId`.
  - `SetRoute_EditChangesRoute_FinishesWithCapturedTurnouts`.
  - `SetRoute_Unknown_Throws`.
  - Parser and CLI tests for `routes`, `route r`, `route r set`, and the usage error `usage: route <id> [set]`.
- [ ] **Step 2:** Run the filters. Expected: FAIL.
- [ ] **Step 3:** Implement. The sequence runs outside every lock; it takes `_routeGate` only around `SetSetting`, and
  publishes after releasing it.
- [ ] **Step 4:** Run the filters, then the full suite **three times**. Expected: PASS each time.
- [ ] **Step 5:** Commit `feat(service): set routes; route commands`.

### Task 6: Phase 2 acceptance, sample and docs

**Files:**
- Modify:
  - `DCCRailway.Cli/Samples/layout-demo/locos.json`: two locos with names, road numbers and function labels;
  - `DCCRailway.Cli/Samples/layout-demo/railway.json`: `routeStepMs`;
  - `DCCRailway.Cli/Samples/layout-demo/turnouts.json`: add a second turnout `t2` (the demo has only `t1`), so the
    two routes differ;
  - `README.md`: the roster, routes, the commands, and the `routes.json` format;
  - `DCCRailway.Cli/Samples/hardware-check.md`: a row for setting a route on NCE.
- Create:
  - `DCCRailway.Cli/Samples/layout-demo/routes.json`: two routes over `t1` and `t2` (for example t1 thrown + t2 normal, and t1 normal + t2 thrown);
  - `DCCRailway.Service.Test/Config/RosterRoutesAcceptanceTests.cs`.

- [ ] **Step 1: Write the acceptance tests**, on a copy of `layout-demo` through `ConfigStore`:
  - `Live_BuildRosterAndTwoRoutes_SetRoute_SignalsFollow`: a turnout-signal mast changes aspect after
    `route <id> set`.
  - `Live_RenameTurnout_RouteStillSets`.
- [ ] **Step 2:** Run the filter. Expected: PASS if Tasks 1–5 are right. A failure is a bug in those tasks; fix it there.
- [ ] **Step 3:** Write the docs. They describe only behaviour the tests prove.
- [ ] **Step 4:** Run the full suite, then
  `dotnet run --project DCCRailway.Cli -- config check DCCRailway.Cli/Samples/layout-demo`. Expected: PASS, and no
  errors.
- [ ] **Step 5:** Commit `docs: roster and routes`.

**Try it (Trevor):**
1. `dcc run DCCRailway.Cli/Samples/layout-demo`, then `roster` and `roster <id>`.
2. `loco <id> fn bell on`.
3. Run `routes`, then `route <id> set`. Watch it go `setting` → `active`, and watch the signals follow.
4. Throw one of its turnouts by hand. The route goes `inactive`.
5. Add a third route live, then rename one of its turnouts. `route <id>` shows the new name.
