# Phase 3 — Server and API Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A headless `DCCRailway.Server` that owns the config folder and exposes the railway over REST and a WebSocket,
with `dcc connect <url>` as a remote client. It first fixes the rename bug, plus the other items carried from Phases 1
and 2.

**Architecture:**
- **Edits:** `ConfigEdits.Apply` gains an identity map (which item each id belongs to), and every state carry uses it
  instead of matching rename text.
- **Server:** a new ASP.NET Core minimal-API project hosts `ConfigStore`. JSON contracts shared by server and client
  live in `DCCRailway.Service/Api`.
- **Shell:** `ShellRunner` talks to a new `IRailwayControl`. That interface has an in-process implementation (today's
  service and store) and an HTTP one (`RailwayApiClient`, which keeps a local mirror fed by the event stream).

**Tech Stack:** C# / .NET 11 (SDK 11.0.100), ASP.NET Core minimal APIs, `System.Net.WebSockets`, NUnit,
`Microsoft.AspNetCore.Mvc.Testing` (`WebApplicationFactory`), Spectre CLI, Serilog 4.4.2.

**Spec:** `docs/superpowers/specs/2026-12-11-server-api-design.md`. Its parent is
`docs/superpowers/specs/2026-12-09-backend-roadmap-design.md`.

## Global Constraints

- **BINDING concurrency rule (Phases 1–2):**
  - Event handlers only enqueue.
  - Nothing calls a connection or awaits under a service or engine lock.
  - Lock order: connection → `_blockGate` → turnout tracker → `_engineGate` → `_routeGate`.
  - The server and WebSocket code take no railway lock.
- **Safety:**
  - Edits never move hardware.
  - Unknown is the most restrictive state.
  - A command must never reach the wrong physical turnout.
  - State follows items, never id text.
- **JSON:**
  - The API uses the config files' own names and shapes (camelCase, `ConfigLoader.Options`).
  - Kinds in paths are file names without `.json`: `connections`, `locos`, `turnouts`, `lights`, `sensors`, `blocks`,
    `signal-systems`, `signals`, `routes`.
  - Event messages are `{ "type": "<C# record name>", ...camelCase fields }`.
- **Status codes:**

  | Code | When | Body |
  |---|---|---|
  | 200, 201 | success; 201 for an add | the item |
  | 400 | malformed or ill-shaped JSON, nested nulls included | |
  | 401 | bad or missing token | |
  | 404 | unknown id, or no simulator for `sim` routes | |
  | 409 | a file changed on disk | the Phase 1 refusal text |
  | 422 | a refused edit | `{ "errors": [...], "warnings": [...] }` with the checker's own strings |
  | 503 | a restart is running or required | `Retry-After: 2` header |
  | 504 | a turnout send timed out | |

- **Token:**
  - From `--token`, else `DCC_TOKEN`, never from the config folder.
  - With a token set, REST needs `Authorization: Bearer <t>`, and the WebSocket needs it or `?token=<t>`.
  - Compared in constant time.
  - With no token set, everything is open.
- **Fixed values:**

  | Value | Setting |
  |---|---|
  | Default URL | `http://0.0.0.0:5000` |
  | WebSocket client queue | 1000 messages; on overflow, close with code 1013 |
  | Bounded wait for a turnout send on stop or edit | 5 s |
  | `dcc connect` retry after losing the server | every 2 s |

- **Output:** `dcc connect` output is identical to `dcc run` output for the same command.
- **Commits:**
  - Commit trailer: `Co-Authored-By: <the model that wrote it> <noreply@anthropic.com>`.
  - Stage files by explicit path.
  - Never commit `.superpowers/` or `logs/`.

## Review Focus

1. **Batch edits that reuse ids while a route is being set** (probes P1–P6 in the spec). Each must send only to the
   right points, or fail with `CommandFailed`.
2. **A restart while a WebSocket client and a `dcc connect` session are attached.** Both must get `restarted`, then a
   fresh snapshot, and keep working.
3. **A slow or stalled WebSocket client.** It must never delay the railway. It is closed with 1013, and on reconnect
   it gets a fresh snapshot.
4. **The server is killed while `dcc connect` is open.** The prompt says `server unavailable` and retries. It must not
   crash or hang a command forever.
5. **Two clients edit at once.** Edits are serialised by `ConfigStore`. Each client's mirror ends equal to the
   server's `GET /api/state`.

---

### Task 1: Identity map from `ConfigEdits.Apply`

**Files:**
- Create: `DCCRailway.Service/Config/IdentityMap.cs`.
- Modify: `DCCRailway.Service/Config/ConfigEdit.cs`.
- Test: `DCCRailway.Service.Test/Config/IdentityMapTests.cs`.

**Interfaces:**
- Produces:
  - `public sealed class IdentityMap`, with:
    - `string? OldId(ConfigKind kind, string newId)`: the id this item had before the batch; null if the batch added
      it.
    - `string? NewId(ConfigKind kind, string oldId)`: the id that item has now; null if the batch removed it.
    - `static IdentityMap Unchanged(RailwayConfig c)`.
  - `EditOutcome.Identity` (`IdentityMap`).
- **Rules:**
  - Replay the batch in order, following items (each item gets a token when first seen), not id text.
  - Remove then add of the same id is two items.
  - An `Update` whose body id differs from its target is refused, with the existing `ConfigEditException` message.
  - Connection ids compare without case, as `ReferenceMap.IdComparer` does.

- [ ] **Step 1: Write the failing tests** at the `ConfigEdits.Apply` level:
  - `Rename_MapsBothWays`;
  - `RemoveThenAddSameId_IsNewItem` (`OldId` is null);
  - `SwapThroughSpare_FollowsItems`;
  - `P1` to `P6` and `M6`, from the spec's table, as pure map assertions. For example, P3: `NewId(turnouts,"t3")` is
    null and `NewId(turnouts,"t1")` is `"t3"`;
  - `Update_BodyIdDiffers_Refused`;
  - `ConnectionIds_CaseInsensitive`.
- [ ] **Step 2:** Run `dotnet test --filter IdentityMapTests`. Expected: FAIL (does not compile).
- [ ] **Step 3:** Implement. Keep `Renames` on `EditOutcome` unchanged for `ConfigChanged`.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(config): identity map from edit batches`.

### Task 2: Every carry follows items

**Files:**
- Modify:
  - `DCCRailway.Service/Config/ConfigStore.cs`: pass `outcome.Identity` to apply;
  - `DCCRailway.Service/RailwayService.cs`: `ApplyConfigAsync`, `Swap`, `RekeyRouteRuns` (delete `SurvivingId`);
  - `DCCRailway.Service/StateStore.cs` (`Rekey`);
  - `DCCRailway.Service/Turnouts/TurnoutTracker.cs`, `DCCRailway.Service/Rules/SignalRuleEngine.cs`,
    `DCCRailway.Service/Signals/SignalMastController.cs`, `DCCRailway.Service/Routes/RouteTracker.cs`: their `Carry`
    and rename handling.
- Test: `DCCRailway.Service.Test/Config/IdentityCarryTests.cs`.

**Interfaces:**
- Consumes: `IdentityMap` (Task 1).
- Produces: `Task ApplyConfigAsync(RailwayConfig next, IReadOnlyList<RenameRecord> renames, IdentityMap identity, CancellationToken ct)`.
  The old overload goes. Restart passes nothing to carry, as today.
- **Rule:** every carry asks `identity.NewId` / `OldId`. `ConfigCompare.NewId` remains only where no batch exists,
  and the implementer lists every caller in the report.

- [ ] **Step 1: Write the failing tests** (service level, simulator, routes being set while the batch lands):
  - `P1` to `P6` from the spec's table. Assert the hardware sends by address, and the `CommandFailed` events.
  - `M6_TurnoutState_FollowsItem`;
  - `M6_MastHeld_FollowsItem`;
  - `M6_RouteState_FollowsItem`.
- [ ] **Step 2:** Run `--filter IdentityCarryTests`. Expected: FAIL. P3, P5, P6 and M6 fail on today's code.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter, then the full suite **three times**. Expected: PASS.
- [ ] **Step 5:** Commit `fix(service): state carries follow items, not id text`.

### Task 3: Carried edit and command fixes

**Files:**
- Modify:
  - `DCCRailway.Service/Config/ConfigEdit.cs`;
  - `DCCRailway.Service/Config/ConfigStore.cs`;
  - `DCCRailway.Service/RailwayService.cs`.
- Test: `DCCRailway.Service.Test/Config/CarriedFixTests.cs`.

- [ ] **Step 1: Write the failing tests:**
  - `NestedNull_InItem_Refused`: `{"id":"b","sensors":[null]}` gives a `ConfigEditException` that names the field.
  - `RefusedEdit_ReturnsWarnings`: `EditResult.Warnings` holds the checker's warnings when an edit is refused.
  - `ResetTurnouts_AfterStop_Refused`: `ResetTurnoutsAsync` after `StopAsync` throws `InvalidOperationException("the
    service is stopped")` and does not hang.
  - `LocoFunction_String_OutOfRange_Throws`: `"29"` gives an `ArgumentOutOfRangeException`.
  - `SetRoute_CancelAfterAllSent_CompletesNormally`.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `fix(service): carried edit and command fixes`.

### Task 4: Bounded waits for turnout sends, and the re-added turnout

**Files:**
- Modify:
  - `DCCRailway.Service/RailwayService.cs`;
  - `DCCRailway.Service/Turnouts/TurnoutTracker.cs`.
- Test: `DCCRailway.Service.Test/Turnouts/BoundedWaitTests.cs`, plus an `NR2` case in
  `DCCRailway.Service.Test/Config/ApplyConfigTests.cs`.

**Interfaces:**
- Produces: `public sealed class TurnoutSendTimeoutException(string turnoutId) : TimeoutException`. Its message is
  `turnout '<id>' did not answer within 5 s`.
- **Rule:**
  - `StopAsync`, and an edit that cancels a route run, wait at most 5 s (on `Time`) for an in-flight turnout send.
  - After that they give up, log a warning, and mark that turnout Unknown through the tracker. The safe direction is
    unknown.
  - A `SetTurnoutAsync` caller whose send exceeds 5 s gets `TurnoutSendTimeoutException`.

- [ ] **Step 1: Write the failing tests** with a fake connection whose send ignores cancellation:
  - `Stop_SendIgnoresCancel_ReturnsWithin5s_TurnoutUnknown`;
  - `Edit_CancelsRouteRun_SendHangs_ReturnsWithin5s`;
  - `SetTurnout_SendHangs_ThrowsTimeout`;
  - `NR2_RemoveCommandByAddressReAdd_Within10s_SettlesAsWithoutEdits`: t1 at rest Closed; remove t1; command `sim:1`
    Closed; re-add t1. Expected: t1 Closed, as in the twin run without edits.
- [ ] **Step 2:** Run the filters. Expected: FAIL.
- [ ] **Step 3:** Implement. The turnout-guard model test (`TurnoutGuardModelTests`) must stay green.
- [ ] **Step 4:** Run the filters, then the full suite **three times**. Expected: PASS.
- [ ] **Step 5:** Commit `fix(service): bounded waits for turnout sends; re-added turnout settles`.

### Task 5: API contracts and the snapshot

**Files:**
- Create:
  - `DCCRailway.Service/Api/ApiJson.cs`;
  - `DCCRailway.Service/Api/RailwaySnapshot.cs`;
  - `DCCRailway.Service/Api/EditRequest.cs`.
- Test: `DCCRailway.Service.Test/Api/ApiJsonTests.cs`.

**Interfaces:**
- Produces:
  - `ApiJson`:
    - `static JsonSerializerOptions Options` (based on `ConfigLoader.Options`);
    - `static string Event(RailwayEvent e)`, which gives `{"type":"<name>",...}`;
    - `static RailwayEvent? ParseEvent(string json)`;
    - `static string KindPath(ConfigKind)` and `static bool TryKind(string path, out ConfigKind kind)`.
  - `public sealed record RailwaySnapshot(...)`. It holds: the config (as the folder JSON per kind, plus settings);
    power per connection; locos; turnout positions; sensor values; block occupancy; signal aspects with held flags;
    route states; connection states; and `long ConfigVersion`.
    - `static RailwaySnapshot Of(ConfigStore store)` builds it.
    - `ConfigVersion` is a counter that `ConfigStore` bumps on every applied edit or restart.
  - `public sealed record EditRequest(string Op, string Kind, string? Id, JsonElement? Item, string? NewId)`, with
    `ConfigEdit ToEdit()`. `Op` is `add`, `update`, `remove` or `rename`.
  - `ConfigStore.Version`, a `long` counter.

- [ ] **Step 1: Write the failing tests:**
  - Each event type round-trips through `Event` / `ParseEvent`.
  - The snapshot of the abcd fixture holds every field the shell's `status`, `blocks`, `sensors`, `signals` and
    `routes` print.
  - `EditRequest` maps each op; an unknown op or kind gives a `FormatException`.
  - `KindPath` covers every `ConfigKind`.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter, then the full suite. Expected: PASS.
- [ ] **Step 5:** Commit `feat(api): contracts and snapshot`.

### Task 6: Server host

**Files:**
- Create:
  - `DCCRailway.Server/DCCRailway.Server.csproj` (Web SDK, net11.0, Serilog 4.4.2, the same sink versions as the CLI);
  - `DCCRailway.Server/Program.cs`;
  - `DCCRailway.Server/TokenAuth.cs`;
  - `DCCRailway.Server/ServerOptions.cs`;
  - `deploy/dcc-server.service`;
  - `deploy/net.dccrailway.server.plist`.
- Modify: `DCCRailway.sln` (add the server and test projects).
- Create test project: `DCCRailway.Server.Test` (NUnit and `Microsoft.AspNetCore.Mvc.Testing`), with
  `HostTests.cs` and a shared `ServerFixture.cs` (a temp copy of `layout-demo`, simulator only).

**Interfaces:**
- Produces:
  - The program `dcc-server <config-folder> [--urls <u>] [--token <t>]`. The assembly is named `dcc-server`.
  - `ConfigStore` is a singleton in DI, opened before the app starts listening and disposed on shutdown (SIGTERM).
  - `GET /api/state` returns the `RailwaySnapshot`.
  - Logs go to the console and to `logs/dcc-server-.log` (rolling daily) beside the folder.
  - `ServerFixture` gives tests an `HttpClient` and a WebSocket client factory, with or without a token.

- [ ] **Step 1: Write the failing tests:**
  - `State_ReturnsSnapshot`;
  - `Token_Missing_401`, `Token_Wrong_401`, `Token_Right_200`;
  - `NoToken_Open`;
  - `Shutdown_DisposesStore`: the folder is unlocked after host stop.
- [ ] **Step 2:** Run `dotnet test DCCRailway.Server.Test`. Expected: FAIL.
- [ ] **Step 3:** Implement. Write the deploy files: systemd `ExecStart=/usr/local/bin/dcc-server /srv/layout`, and
  launchd `ProgramArguments` to match, both restarting on failure.
- [ ] **Step 4:** Run the server tests, then the full solution. Expected: PASS.
- [ ] **Step 5:** Commit `feat(server): host, token, state`.

### Task 7: REST — config

**Files:**
- Create:
  - `DCCRailway.Server/Endpoints/ConfigEndpoints.cs`;
  - `DCCRailway.Server/Endpoints/Results.cs` (mapping `EditResult` and exceptions to status codes).
- Test: `DCCRailway.Server.Test/ConfigEndpointTests.cs`.

**Interfaces:**
- Consumes: `ConfigStore.EditAsync`, `RestartAsync` and `SaveAllAsync`; `ApiJson`; `EditRequest` (Task 5).
- Produces these routes:
  - `/api/{kind}` (GET, POST);
  - `/api/{kind}/{id}` (GET, PUT, DELETE);
  - `/api/{kind}/{id}/rename` (POST `{"id":"new"}`);
  - `/api/config/edits` (POST, a list of `EditRequest`);
  - `/api/config/settings` (GET, PUT);
  - `/api/config/save`, `/api/config/restart` (POST);
  - `/api/config/check` (GET, with warnings and diverged files);
  - `/api/rules/{book}` (GET, PUT, DELETE, `text/plain`);
  - `/api/rules/{book}/{pattern}/table` (GET).

- [ ] **Step 1: Write the failing tests.** One per route, plus one per status code:
  - 400: malformed JSON, and a nested null.
  - 404.
  - 409: a hand-edit, written to the temp folder.
  - 422: an unknown turnout in a route.
  - 503: during a restart. Use a `ConfigStore` test seam that holds the restart open.
  - `Batch_P3_AllOrNothing`: an invalid batch changes nothing.
  - `PutOmittedField_TakesDefault`.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter, then the full solution. Expected: PASS.
- [ ] **Step 5:** Commit `feat(server): config endpoints`.

### Task 8: REST — commands

**Files:**
- Create: `DCCRailway.Server/Endpoints/CommandEndpoints.cs`.
- Test: `DCCRailway.Server.Test/CommandEndpointTests.cs`.

**Interfaces:**
- Produces these routes, each calling the `RailwayService` method `dcc` uses today:
  - `/api/power` and `/api/estop`;
  - `/api/locos/{id}/speed` (`{"speed":0-126,"direction":"fwd|rev"?}`), `/function` (`{"function":"<n|label>","on":true}`)
    and `/stop`;
  - `/api/turnouts/{id}/position` and `/api/turnouts/reset`;
  - `/api/lights/{id}/state`;
  - `/api/routes/{id}/set`;
  - `/api/signals/{id}/hold` (`{"aspect":"…"}`), `/release` and `/why`;
  - `/api/signals/raw/{target}/aspect`;
  - `/api/sim/blocks/{id}`, `/api/sim/sensors/{id}` and `/api/sim/connections/{id}/fault`;
  - `/api/locos/{id}/image`. It serves only a file inside the config folder (a resolved full path under it);
    otherwise 404.
- **Errors:** `UnknownEntityException` gives 404, `ArgumentOutOfRangeException` and `FormatException` give 400, and
  `TurnoutSendTimeoutException` gives 504.

- [ ] **Step 1: Write the failing tests.** Each route checks the simulator's effect or the returned body.
  - `Image_OutsideFolder_404`, using `../secret.png`.
  - `Sim_NoSimulator_404`.
  - The function cases: out of range, and by label.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter, then the full solution. Expected: PASS.
- [ ] **Step 5:** Commit `feat(server): command endpoints`.

### Task 9: WebSocket events

**Files:**
- Create: `DCCRailway.Server/Endpoints/EventStream.cs`.
- Test: `DCCRailway.Server.Test/EventStreamTests.cs`.

**Interfaces:**
- Consumes: `RailwayService.ReadEventsAsync`, `ConfigStore.ServiceReplaced`, `ApiJson.Event`, and
  `RailwaySnapshot.Of`.
- Produces `/api/events`:
  - **On connect:** `{"type":"snapshot","snapshot":{…}}`, then one message per event.
  - **After a restart:** `{"type":"restarted"}`, then a fresh snapshot.
  - **Queue:** each client has a bounded channel of 1000 (`BoundedChannelFullMode.Wait` is not allowed). On overflow,
    the server drops that client with close code 1013.
  - **Railway side:** reading events never awaits a client.
  - **Snapshot and events:** the snapshot is taken after the event subscription starts. Events already reflected in
    the snapshot may repeat; clients treat events as state, so a repeat is harmless.

- [ ] **Step 1: Write the failing tests:**
  - `Connect_GetsSnapshotThenEvents`;
  - `EditThroughRest_ArrivesAsConfigChanged`;
  - `Restart_SendsRestartedThenSnapshot`;
  - `StalledClient_ClosedWith1013_RailwayUnaffected`: a client that never reads, 2000 events, and a turnout command
    that still completes promptly;
  - `TwoClients_BothSeeEvent`;
  - `Token_RequiredOnSocket`.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter **three times**, then the full solution. Expected: PASS.
- [ ] **Step 5:** Commit `feat(server): event stream`.

### Task 10: The `IRailwayControl` seam

**Files:**
- Create:
  - `DCCRailway.Cli/Control/IRailwayControl.cs`;
  - `DCCRailway.Cli/Control/InProcessControl.cs`.
- Modify: `DCCRailway.Cli/Shell/ShellRunner.cs` and `DCCRailway.Cli/Commands/RunCommand.cs`.
- Test: the existing `CliTests` must pass unchanged in what they assert; constructors may change.

**Interfaces:**
- Produces `public interface IRailwayControl : IAsyncDisposable`. It holds exactly what `ShellRunner` uses today:
  - **Reads:** `RailwayConfig Config`, `RailwaySnapshot Snapshot()`, `SignalExplanation ExplainSignal(string)`,
    `IReadOnlyList<SignalExplanation> Signals()`, `RuleTableResult RuleTable(string, string)`,
    `RouteState RouteStateOf(string)`, and `IReadOnlyList<string> ConnectionNames` with `bool HasSimulator`.
  - **Commands:** every `Set*`, `Stop*`, `EmergencyStopAllAsync`, `SetRouteAsync`, the `sim` commands and
    `ResetTurnoutsAsync`.
  - **Edits:** `Task<EditResult> EditAsync(IReadOnlyList<ConfigEdit>, ct)`, `RestartAsync`, `SaveAllAsync`.
  - **Events:** `IAsyncEnumerable<RailwayEvent> ReadEventsAsync(ct)`. It continues across a restart and yields a
    `Restarted` marker event (new record `ServiceRestarted() : RailwayEvent("")` in `DCCRailway.Service/Api`) before
    the new events.
- The shell reads state only through `Snapshot()` and `Config`. It never touches `RailwayService` or `IConnection`.
  `InProcessControl` wraps `ConfigStore`, or a bare `RailwayService` for single-file configs.

- [ ] **Step 1:** Change the `CliTests` helpers to build `ShellRunner` over `InProcessControl`. Run `CliTests`.
  Expected: FAIL (does not compile).
- [ ] **Step 2:** Implement the interface and `InProcessControl`, then refactor `ShellRunner` onto it.
- [ ] **Step 3:** Run `CliTests`, then the full solution. Expected: PASS, with the same assertions as before.
- [ ] **Step 4:** Commit `refactor(cli): the shell talks to IRailwayControl`.

### Task 11: `RailwayApiClient` and `dcc connect`

**Files:**
- Create:
  - `DCCRailway.Cli/Control/RailwayApiClient.cs`;
  - `DCCRailway.Cli/Control/StateMirror.cs`;
  - `DCCRailway.Cli/Commands/ConnectCommand.cs`.
- Modify: `DCCRailway.Cli/CliApp.cs`, and `DCCRailway.Cli/DCCRailway.Cli.csproj`, which does not reference the server.
- Test: `DCCRailway.Server.Test/RemoteShellTests.cs`, which references the CLI.

**Interfaces:**
- Consumes: the REST routes (Tasks 7 and 8), `/api/events` (Task 9), and `IRailwayControl` (Task 10).
- Produces:
  - `RailwayApiClient : IRailwayControl`. `StateMirror` applies the snapshot and then events, and reads come from the
    mirror.
    - **Errors map back:** 422 gives an `EditResult` with its errors and warnings; 409 gives the refusal text; 404
      gives an `UnknownEntityException`; 504 gives a `TurnoutSendTimeoutException`.
    - **Lost server:** the socket is lost or a request fails to connect. The client yields a
      `ConnectionStateChanged("server", Faulted, "server unavailable")` event, retries every 2 s, and on reconnect
      replaces the mirror from a fresh snapshot.
  - `dcc connect <url> [--token <t>] [--script <file>]`, with `DCC_TOKEN` as the fallback.

- [ ] **Step 1: Write the failing tests:**
  - Run the CLI shell command set (the same scripts `CliTests` uses) through `RailwayApiClient` against
    `ServerFixture`. The output must be equal, line for line, to the same script through `InProcessControl` on the
    same folder.
  - `EditByOneClient_ShowsInOther`.
  - `ServerStopped_PromptSaysUnavailable_ThenRecovers`.
  - `Mirror_EqualsServerState_AfterConcurrentEdits`.
- [ ] **Step 2:** Run the filter. Expected: FAIL.
- [ ] **Step 3:** Implement.
- [ ] **Step 4:** Run the filter **three times**, then the full solution. Expected: PASS.
- [ ] **Step 5:** Commit `feat(cli): dcc connect`.

### Task 12: Acceptance, OpenAPI and docs

**Files:**
- Modify:
  - `DCCRailway.Server/Program.cs`: `AddOpenApi`, serving `/openapi/v1.json`;
  - `README.md`: the server, the API, `dcc connect`, the token, deploying;
  - `DCCRailway.Cli/Samples/hardware-check.md`: a row for `dcc connect` to a server on the NCE box.
- Create: `DCCRailway.Server.Test/AcceptanceTests.cs`.

- [ ] **Step 1: Write the acceptance tests:**
  - `Curl_EverythingTheCliDoes`: a table-driven test that checks every `dcc` command has a route that works.
  - `OpenApi_ListsEveryRoute`.
  - `EditThroughApi_ShowsInConnectedDcc`.
- [ ] **Step 2:** Run them. Expected: PASS. A failure is a bug in Tasks 1–11; fix it there.
- [ ] **Step 3:** Write the docs. They describe only behaviour the tests prove.
- [ ] **Step 4:** Run the full solution. Expected: PASS.
- [ ] **Step 5:** Commit `docs: server and API`.

**Try it (Trevor):**
1. `dotnet run --project DCCRailway.Server -- DCCRailway.Cli/Samples/layout-demo`.
2. In another terminal, run `dcc connect http://localhost:5000`. Then `routes` and `route <id> set`.
3. `websocat ws://localhost:5000/api/events` shows the snapshot, then the events.
4. Run `curl -X POST localhost:5000/api/turnouts/t1/position -d '{"position":"thrown"}' -H 'content-type: application/json'`.
   Watch it appear in both.
5. Stop the server. `dcc connect` says `server unavailable`; start the server again and it recovers.
