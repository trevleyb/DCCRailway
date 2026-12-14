# Web app Phase 0 — Foundations Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

## Status (paused 2026-12-14)

**Where it stands.** All ten tasks are built, reviewed and committed on branch `web-phase-0` (head `edbee2d`,
21 commits, nothing pushed or merged). `scripts/test.sh` passes at that commit; the browser tests
(`scripts/test.sh --e2e`) passed 13 of 13 on their last run. The final whole-branch review is done: no critical
problems, verdict "merge with fixes".

**What is left.**
1. Fix the final review's twelve findings (below) in one pass. Work on finding 2 was started and is saved in a
   git stash named "final-fix wave: unfinished item 2"; nothing else is started.
2. One re-review of those fixes.
3. Decide how to finish the branch (merge, pull request or leave).

**Final review findings.** The working copies with the decided fix for each are in the run's workspace,
`.superpowers/sdd/2026-12-14-web-phase-0-foundations/` (`final-findings.md`, `final-fix-report.md`, and the
ledger `progress.md`, which also says how to resume). That folder is not in git, so the list is repeated here.

| # | Finding | Decided fix |
|---|---|---|
| 1 | Important. A server restarted with a token leaves open pages on "Lost the link" for ever | A session with no token also checks while the link is lost, and goes to sign-in on a refusal |
| 2 | Important. The OpenAPI `.Accepts` calls made the API refuse non-JSON content types with 415 | Restore the old tolerance; describe request bodies without routing enforcing them |
| 3 | The app is served uncompressed (about 32 MB against 5 MB) | Serve the precompressed copies; cache fingerprinted files |
| 4 | A missing asset returns the app's page with 200 | 404 for `/_content/` and for known static-file extensions; add a favicon |
| 5 | Mixed power reads as "Power off" | Show "Power partly on" |
| 6 | Work on a link change grows with the square of the layout | Build the all-unknown snapshot once; one wake per chip |
| 7 | A newer `dcc connect` against an older server reconnects every 12 s when idle | Outside a browser, start the silence limit after the first heartbeat |
| 8 | Long turnout ids are cut off with no tooltip | Add `title` |
| 9 | Ignored taps give no sign | `aria-disabled` and a not-allowed cursor while changing or the link is down |
| 10 | No way to sign out | "Sign out" in the top bar when a token is in use |
| 11 | Sign-in page shows the form before it knows a token is needed; a second refusal shows no change | Wait for the session; clear and re-announce the refusal |
| 12 | README project table and licence notices incomplete | Add the two project rows and `THIRD-PARTY-NOTICES.md`, copied into packages |

**Open decisions for the owner.**
- `scripts/server.sh` defaults to port 5000, which AirPlay Receiver holds on a Mac. The review suggests 5080.
- The Phase 0 page is deliberately bare. Styling could be pulled forward ahead of Phase 1.

**Plan errors found while building** (the code is right; these lines of the plan are not): Task 3 sent the token
as `?token=` from every client (now only from a browser); Task 5 required `.Accepts` (finding 2) and asserted an
`EditResult` schema no route returns; Task 6 linked Google Fonts (now self-hosted Barlow); Task 6's reference test
could not fail (now reads the restored dependency closure); Task 9's "any wake ends changing" was wrong (now ends
only when the position is known and different); the Service test baseline is 990, not 988.

---

**Goal:** A Blazor WebAssembly app, served by `dcc-server`, where you sign in, see the layout's turnouts and throw
one, and a second browser shows the change.

**Architecture:**
- **Wire types** move out of `Service`, `Controller` and `Common` into a new `DCCRailway.Api` library with no file,
  serial-port or logging dependencies. Namespaces do not change, so existing `using` lines keep working.
- **The client** (`IRailwayControl`, `RailwayApiClient`, `StateMirror`) moves from the CLI into a new
  `DCCRailway.Client` library that depends only on `DCCRailway.Api`. The CLI and the web app share it.
- **The web app** is a Razor class library (`DCCRailway.Web`) with a thin WebAssembly host (`DCCRailway.Web.Wasm`).
  It reaches the railway only through `IRailwayControl`. `dcc-server` serves its files and the API on one port.

**Tech Stack:** C# / .NET 11 (SDK 11.0.100), Blazor WebAssembly (standalone), Radzen.Blazor (free, MIT),
ASP.NET Core minimal APIs, `Microsoft.Extensions.Logging.Abstractions`, NUnit 4.2.2, bUnit, Playwright for .NET.
For Radzen.Blazor, bUnit and Microsoft.Playwright use the latest stable NuGet version that supports `net11.0`, and
pin it in the csproj.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md` (Phase 0). Its parents are
`docs/superpowers/specs/2026-12-11-server-api-design.md` and `docs/superpowers/specs/2026-12-09-backend-roadmap-design.md`.
The look of every screen is in the concept canvas the spec links to.

**Branch:** do the work on a branch named `web-phase-0`, not on `main`.

## Global Constraints

- **One API:** the web app uses only the public REST API and event stream. `DCCRailway.Web` and
  `DCCRailway.Web.Wasm` must not reference `DCCRailway.Service`, `DCCRailway.Controller` or `DCCRailway.Common`.
- **No state the server has not reported:** a tapped turnout shows "changing" until the event arrives or the call
  fails. When the link is lost, everything shows "not known".
- **Unknown is the most restrictive state**, and is never drawn as the last known value.
- **Colour is never the only signal of state:** every state also has a word.
- **Free to give away:** no paid component library, font or theme. Radzen's free Material base theme only.
- **Look:** ground `#E3E7DF`, surface `#F7F8F4`, ink `#17262B`, thrown turnout tint `#D6E6FA` with border
  `#1B57A0`, not known `#8A4B00` on `#FFF4D6`, stop red `#C2291F`. Fonts Barlow and Barlow Semi Condensed.
  Touch targets at least 44 px. Text at least 13 px.
- **The existing rulings bind:** the BINDING concurrency rule, edits never move hardware, the checker is the single
  judge of a config. Phase 0 changes no service behaviour.
- **Wire format does not change** except where a task says so: camelCase, `ApiJson.Options`, event messages
  `{ "type": "<record name>", "seq": n, ... }`.
- **Every existing test still passes** after every task: Service 988, Server 155, Common 50, Controller 23
  (19 hardware tests skipped). Run `scripts/test.sh`.
- **Commits:** one per task, on `web-phase-0`, message prefix `web:`. End each message with
  `Co-Authored-By: Claude Fable 5.2 <noreply@anthropic.com>`.

## Review Focus

1. **A wrong or changed token.** The server's token is changed, or a stored token is stale: the app returns to the
   sign-in page with "That token was not accepted", not a blank page or an endless spinner. (Task 8)
2. **A link that dies without closing** (Wi-Fi drops, server loses power): within 12 seconds every chip shows
   "not known" and the banner appears. A browser gets no keep-alive failure of its own. (Tasks 3 and 7)
3. **The server restarts while the page is open:** after `restarted` and the new snapshot, no chip still shows
   state from before, and a turnout removed by the new config is gone from the page. (Task 7)
4. **A second tap while a turnout is changing:** it is ignored. Two taps must not send two commands. (Task 9)
5. **A page address typed or refreshed** (`/status`): the app loads. An unknown `/api/...` path still answers 404,
   never `index.html`. (Task 4)
6. **A layout with no turnouts:** the Status page says "No turnouts defined yet", not an empty box. (Task 9)

---

## File structure

| Path | Responsibility |
|---|---|
| `src/DCCRailway.Api/` | Wire types only. No project references. |
| `src/DCCRailway.Client/` | `IRailwayControl`, `RailwayApiClient`, `StateMirror`. References `DCCRailway.Api` only. |
| `src/DCCRailway.Web/` | Razor class library: `State/` (session, token store, `RailwayState`), `Shell/` (layout, top bar, banner, sign-in), `Components/` (`StateChip`), `Pages/` (`Status`), `wwwroot/` (theme CSS, fonts link). |
| `src/DCCRailway.Web.Wasm/` | `Program.cs`, `App.razor`, `wwwroot/index.html`. Wiring only. |
| `test/DCCRailway.Api.Test/` | Dependency guard and JSON round-trip tests. |
| `test/DCCRailway.Web.Test/` | bUnit and `RailwayState` tests against a fake `IRailwayControl`. |
| `test/DCCRailway.Web.E2E/` | Playwright against a real `dcc-server` on the simulator. |

Add every new project to `DCCRailway.sln` (sources under the `Src` solution folder, tests under `Tests`).

---

### Task 1: `DCCRailway.Api`, the wire types on their own

**Files:**
- Create: `src/DCCRailway.Api/DCCRailway.Api.csproj` (`Microsoft.NET.Sdk`, `net11.0`, nullable and implicit usings
  on, no `PackageReference`, no `ProjectReference`)
- Create: `test/DCCRailway.Api.Test/DCCRailway.Api.Test.csproj`, `test/DCCRailway.Api.Test/DependencyTests.cs`,
  `test/DCCRailway.Api.Test/JsonTests.cs`
- Modify: `src/DCCRailway.Common/DCCRailway.Common.csproj` (add a reference to `DCCRailway.Api`; `Controller` and
  `Service` get it through `Common`)
- Move (see the table): files from `Common`, `Controller` and `Service` into `src/DCCRailway.Api/`, in sub-folders
  that mirror where they came from (`Common/Types/`, `Controller/Connections/`, `Service/Config/`, ...)

**What moves.** Keep each type's namespace exactly as it is.

| Type(s) | From |
|---|---|
| Everything in `DCCRailway.Common.Types` (`DCCAddress`, `DCCDirection`, `DCCTurnoutState`, ...) and whatever in `DCCRailway.Common.Helpers` those types call | `src/DCCRailway.Common/Types/`, `Helpers/` |
| `ConnectionState` | `src/DCCRailway.Controller/Connections/ConnectionState.cs` |
| `RailwayEvent` and every record in `RailwayEvents.cs` | `src/DCCRailway.Controller/Connections/Events/RailwayEvents.cs` |
| `ConnectionConfig`, `AdapterConfig`, `PollerConfig` | `src/DCCRailway.Controller/Connections/Config/ConnectionConfig.cs` |
| `RailwayConfig` and every record in `RailwayConfig.cs` | `src/DCCRailway.Service/Config/RailwayConfig.cs` |
| `ConfigKind`, `ConfigKinds` | `src/DCCRailway.Service/Config/ConfigKind.cs` |
| `ConfigChanged`, `RenameRecord` | `Config/ConfigChanged.cs`, `Config/ConfigEdit.cs` |
| `ConfigEdit` (and its nested records), `ConfigEditException`, `EditFailure`, `EditResult` | `Config/ConfigEdit.cs`, `Config/ConfigStore.cs` |
| `RouteState`, `RouteStateChanged` | `src/DCCRailway.Service/Routes/RouteEvents.cs` |
| `SignalStateChanged`, `SignalExplanation` and the types it carries, `RuleTableResult`, `RuleTableRow`, `Diagnostic`, `DiagnosticSeverity`, `SourceSpan` | `src/DCCRailway.Service/Rules/` |
| `UnknownEntityException`, `TurnoutSendTimeoutException` | `Service/EntityResolver.cs`, `Service/Turnouts/` |
| All of `src/DCCRailway.Service/Api/` (`ApiJson`, `EditRequest`, the snapshot records, `RestartRequired`, `ServiceRestarted`) | `src/DCCRailway.Service/Api/` |
| The JSON options now at `ConfigLoader.Options` | becomes `public static JsonSerializerOptions ApiJson.ConfigOptions`; `ConfigLoader.Options` forwards to it |

**Rules for the move:**
- Where a file holds a wire type and service code together, cut the wire type into its own file in `DCCRailway.Api`
  and leave the rest.
- Where a wire type has a member that calls service code (`RailwaySnapshot.Of`, `EditRequest.ToEdit` if it needs
  the checker, `EditResult.Refused`/`Done` used internally), turn that member into a `public static` method or
  extension method that stays in the project it came from, in the same namespace, with the same name, so call sites
  compile unchanged. `RailwaySnapshot.Of(...)` becomes `RailwaySnapshots.Of(...)` in `DCCRailway.Service.Api`; fix
  its callers.
- Members that are `internal` and used across the new assembly boundary: add
  `InternalsVisibleTo` for `DCCRailway.Service`, `DCCRailway.Controller`, `DCCRailway.Common` and the test projects
  rather than making them public.
- Change no behaviour and no JSON.

**Interfaces:**
- Produces: assembly `DCCRailway.Api` containing the types above under their existing namespaces;
  `ApiJson.ConfigOptions`; `RailwaySnapshots.Of(ConfigStore)` and `RailwaySnapshots.Of(RailwayService, long)` in
  `DCCRailway.Service`.

- [ ] **Step 1: Write the failing guard tests**

```csharp
// DependencyTests.cs
[Test]
public void Api_references_only_the_framework() {
    var refs = typeof(DCCRailway.Service.Api.ApiJson).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
    Assert.That(refs, Has.All.Matches<string>(n => n.StartsWith("System", StringComparison.Ordinal) || n == "netstandard" || n == "mscorlib"));
}

[TestCase(typeof(DCCRailway.Service.Config.RailwayConfig))]
[TestCase(typeof(DCCRailway.Service.Config.ConfigEdit))]
[TestCase(typeof(DCCRailway.Service.Config.EditResult))]
[TestCase(typeof(DCCRailway.Controller.Connections.Events.RailwayEvent))]
[TestCase(typeof(DCCRailway.Controller.Connections.ConnectionState))]
[TestCase(typeof(DCCRailway.Common.Types.DCCTurnoutState))]
[TestCase(typeof(DCCRailway.Service.Routes.RouteState))]
[TestCase(typeof(DCCRailway.Service.Rules.SignalExplanation))]
[TestCase(typeof(DCCRailway.Service.Turnouts.TurnoutSendTimeoutException))]
public void Wire_type_lives_in_the_api_assembly(Type type) =>
    Assert.That(type.Assembly.GetName().Name, Is.EqualTo("DCCRailway.Api"));
```

```csharp
// JsonTests.cs: the snapshot survives a round trip with only the Api assembly loaded.
[Test]
public void Snapshot_round_trips() {
    var json = File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "snapshot.json"));
    var snapshot = JsonSerializer.Deserialize<RailwaySnapshot>(json, ApiJson.Options)!;
    Assert.That(snapshot.Turnouts, Is.Not.Empty);
    Assert.That(JsonNode.DeepEquals(JsonNode.Parse(JsonSerializer.Serialize(snapshot, ApiJson.Options)), JsonNode.Parse(json)), Is.True);
}
```

  Make `Fixtures/snapshot.json` by running `dcc-server` on a copy of `samples/layout-demo` and saving
  `GET /api/state`. Do this before moving anything, so the fixture is today's wire format.

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Api.Test`
Expected: does not compile (no `DCCRailway.Api` project yet).

- [ ] **Step 3: Create the project and move the types**, following the table and rules above. Build after each
  row of the table, not at the end.

- [ ] **Step 4: Run every test**

Run: `scripts/test.sh` and `dotnet test test/DCCRailway.Api.Test`
Expected: all pass, same counts as before plus the new tests.

- [ ] **Step 5: Commit** `web: DCCRailway.Api, the wire types in a library of their own`

---

### Task 2: `DCCRailway.Client`, shared by the CLI and the web app

**Files:**
- Create: `src/DCCRailway.Client/DCCRailway.Client.csproj` (references `DCCRailway.Api`; package
  `Microsoft.Extensions.Logging.Abstractions`)
- Move: `src/DCCRailway.Cli/Control/IRailwayControl.cs`, `RailwayApiClient.cs`, `StateMirror.cs` →
  `src/DCCRailway.Client/`. New namespace `DCCRailway.Client`. `InProcessControl.cs` stays in the CLI.
- Modify: `src/DCCRailway.Cli/DCCRailway.Cli.csproj` (reference `DCCRailway.Client`; add
  `Serilog.Extensions.Logging` to match the server's version), every CLI and test file that used
  `DCCRailway.Cli.Control` for the moved types
- Modify: `test/DCCRailway.Api.Test/DependencyTests.cs`

**Interfaces:**
- Consumes: Task 1's assembly.
- Produces:
  - `DCCRailway.Client.IRailwayControl` (unchanged members). The spec calls this `IRailwayClient`; the existing
    name is kept.
  - `RailwayApiClient.ConnectAsync(Uri server, string? token, CancellationToken ct, ILogger? logger = null, HttpMessageHandler? handler = null)`.
    `logger` is `Microsoft.Extensions.Logging.ILogger`, default `NullLogger.Instance`. `handler` lets a browser
    or a test supply the HTTP handler; default is what the client builds today.
  - `RailwayApiClient` no longer uses Serilog: each `Log.X(...)` call becomes the matching `logger.LogX(...)`.
    The CLI passes `new SerilogLoggerFactory(Log.Logger).CreateLogger("RailwayApiClient")`.

- [ ] **Step 1: Write the failing test** (add to `DependencyTests.cs`)

```csharp
[Test]
public void Client_references_only_api_and_the_framework() {
    var refs = typeof(DCCRailway.Client.RailwayApiClient).Assembly.GetReferencedAssemblies().Select(a => a.Name!).ToList();
    Assert.That(refs, Has.All.Matches<string>(n => n == "DCCRailway.Api" || n.StartsWith("System", StringComparison.Ordinal)
        || n.StartsWith("Microsoft.Extensions.Logging", StringComparison.Ordinal) || n == "netstandard"));
}
```

- [ ] **Step 2: Run it.** `dotnet test test/DCCRailway.Api.Test` → does not compile.
- [ ] **Step 3: Create the project, move the three files, swap the logging, fix the usings.**
- [ ] **Step 4: Run every test.** `scripts/test.sh` → all pass. `RemoteShellTests` and `AcceptanceTests` are the
  ones that prove `dcc connect` is unchanged.
- [ ] **Step 5: Commit** `web: DCCRailway.Client, the API client shared by dcc and the web app`

---

### Task 3: A client that runs in a browser, and a link that knows when it is dead

A browser's WebSocket cannot set headers, and `ClientWebSocketOptions.KeepAliveInterval`, `KeepAliveTimeout` and
`CollectHttpResponseDetails` throw there. Today a silent link is caught by keep-alive; a browser needs another way.

**Files:**
- Modify: `src/DCCRailway.Client/RailwayApiClient.cs` (`RunStreamAsync`, around the socket set-up)
- Modify: `src/DCCRailway.Server/Endpoints/EventStream.cs`
- Modify: `src/DCCRailway.Server/ServerHost.cs` (the hand-written OpenAPI description of `/api/events`)
- Test: `test/DCCRailway.Server.Test/EventStreamTests.cs`, `test/DCCRailway.Server.Test/RemoteShellTests.cs`

**Interfaces:**
- Produces:
  - The event stream sends `{"type":"heartbeat"}` (no `seq`) whenever it has sent nothing for
    `EventStream.HeartbeatInterval` (5 seconds). `EventStream.Seams` gains `TimeSpan? HeartbeatInterval` so a test
    can shorten it.
  - `RailwayApiClient.SilenceLimit` = 12 seconds, `internal TimeSpan SilenceWait { get; set; }` for tests. When no
    frame of any kind arrives for that long, the client treats the stream as lost, exactly as it treats a dropped
    socket today (mirror marked stale, reconnect every `RetryInterval`).
  - The client sends the token on the socket as `?token=<url-escaped token>` and sets no header on it.
  - Under `OperatingSystem.IsBrowser()` the client sets none of the three unsupported options.

- [ ] **Step 1: Write the failing tests**

```csharp
// EventStreamTests.cs
[Test]
public async Task An_idle_stream_sends_a_heartbeat() {
    await using var server = await ServerFixture.StartAsync(seams: new EventStream.Seams { HeartbeatInterval = TimeSpan.FromMilliseconds(100) });
    using var socket = await server.OpenEventsAsync();
    await server.ReadFrameAsync(socket);                       // the snapshot
    var frame = await server.ReadFrameAsync(socket, TimeSpan.FromSeconds(2));
    Assert.That(JsonNode.Parse(frame)!["type"]!.GetValue<string>(), Is.EqualTo("heartbeat"));
    Assert.That(JsonNode.Parse(frame)!["seq"], Is.Null);
}

[Test]
public async Task The_socket_accepts_the_token_in_the_query_and_the_client_uses_it() {
    await using var server = await ServerFixture.StartAsync(token: "s3cret");
    await using var client = await RailwayApiClient.ConnectAsync(server.Uri, "s3cret", default);
    Assert.That(client.Available, Is.True);
    Assert.That(server.LastEventsRequest.Headers.Authorization.Count, Is.EqualTo(0));
    Assert.That(server.LastEventsRequest.Query["token"].ToString(), Is.EqualTo("s3cret"));
}
```

```csharp
// RemoteShellTests.cs: use the existing FreezingProxy, which holds a connection open and silent.
[Test]
public async Task A_silent_stream_is_treated_as_lost() {
    await using var server = await ServerFixture.StartAsync();
    await using var proxy = await FreezingProxy.StartAsync(server.Uri);
    await using var client = await RailwayApiClient.ConnectAsync(proxy.Uri, null, default);
    client.SilenceWait = TimeSpan.FromMilliseconds(300);
    proxy.Freeze();
    Assert.That(() => client.Available, Is.False.After(3000, 50));
}
```

  Adapt the fixture helper names to what `ServerFixture` already offers; add `LastEventsRequest` through
  `RequestSeams.BeforeRequest` if nothing records it.

- [ ] **Step 2: Run them.** `dotnet test test/DCCRailway.Server.Test --filter "heartbeat|token_in_the_query|silent_stream"` → 3 fail.
- [ ] **Step 3: Implement.** In the client, restart the silence timer on every received frame, including
  `heartbeat` and filler `seq` frames. `ApiJson.ParseEvent` already returns null for an unknown `type`, so
  `heartbeat` needs no event record.
- [ ] **Step 4: Run every test.** `scripts/test.sh` → all pass.
- [ ] **Step 5: Commit** `web: client works in a browser; a silent event stream is noticed`

---

### Task 4: `dcc-server` serves the web app

**Files:**
- Modify: `src/DCCRailway.Server/ServerOptions.cs`, `ServerHost.cs`, `TokenAuth.cs`
- Test: `test/DCCRailway.Server.Test/ServerOptionsTests.cs`, `HostTests.cs`

**Interfaces:**
- Produces:
  - `ServerOptions(string ConfigFolder, string Urls, string? Token, string? WebRoot)`; option `--web-root <folder>`.
    Default when not given: `Path.Combine(AppContext.BaseDirectory, "wwwroot")`. `Usage` updated. A web root that
    does not exist is not an error: the server runs API-only and logs one line saying so.
  - The token guards only paths that start with `/api/` or `/openapi/`. Everything else is open, because the
    sign-in page must load before there is a token.
  - `GET /api/auth` is open and answers `{"tokenRequired": true|false}`.
  - Any `GET` that matches no file and does not start with `/api/` or `/openapi/` answers `index.html` from the web
    root (status 200, `Cache-Control: no-cache`). An unknown `/api/...` path answers 404 as now.
  - Files under `_framework/` are served with their Blazor content types (`.wasm`, `.dat`, `.blat`, `.br`).

- [ ] **Step 1: Write the failing tests**

```csharp
// HostTests.cs: each starts a server with WebRoot pointing at a temp folder holding index.html ("<html>app</html>") and app.css.
[Test] public async Task Serves_index_at_the_root_without_a_token()        // token set; GET / → 200, body contains "app"
[Test] public async Task Serves_a_static_file_without_a_token()            // GET /app.css → 200
[Test] public async Task A_deep_link_gets_index()                          // GET /status → 200, body contains "app"
[Test] public async Task An_unknown_api_path_is_404_not_index()            // GET /api/nope with the token → 404, body does not contain "app"
[Test] public async Task The_api_still_needs_the_token()                   // GET /api/state without it → 401
[Test] public async Task Auth_says_whether_a_token_is_needed()             // GET /api/auth → {"tokenRequired":true}; with no token set → false
[Test] public async Task Runs_api_only_when_the_web_root_is_missing()      // WebRoot = a path that does not exist; GET / → 404; GET /api/state → 200
```

```csharp
// ServerOptionsTests.cs
[Test] public void Web_root_is_parsed() =>
    Assert.That(ServerOptions.Parse(["cfg", "--web-root", "/srv/web"]).WebRoot, Is.EqualTo("/srv/web"));
[Test] public void Web_root_needs_a_value() =>
    Assert.That(() => ServerOptions.Parse(["cfg", "--web-root"]), Throws.ArgumentException.With.Message.EqualTo("--web-root needs a value"));
```

- [ ] **Step 2: Run them.** `dotnet test test/DCCRailway.Server.Test --filter "FullyQualifiedName~HostTests|FullyQualifiedName~ServerOptionsTests"` → the new ones fail.
- [ ] **Step 3: Implement** with `UseStaticFiles` on a `PhysicalFileProvider` for the web root and
  `MapFallback` restricted to non-API `GET`s. Keep the existing middleware order for `/api`.
- [ ] **Step 4: Run every test.** `scripts/test.sh` → all pass.
- [ ] **Step 5: Commit** `web: dcc-server serves the web app; token guards only the API`

---

### Task 5: Request and response schemas in the OpenAPI document

**Files:**
- Modify: `src/DCCRailway.Server/Endpoints/ConfigEndpoints.cs`, `CommandEndpoints.cs`, `ServerHost.cs`
- Test: `test/DCCRailway.Server.Test/HostTests.cs`

**Interfaces:**
- Produces: every route under `/api` except `/api/events` declares its success response type with
  `.Produces<T>()` (or `.Produces(StatusCodes.Status204NoContent)` when it has no body), its error replies with
  `.ProducesProblem(...)` or the type `ApiResults` actually writes, and its request body with `.Accepts<T>()`.
  Where a handler takes or returns an anonymous object today, give it a named record in
  `DCCRailway.Api` (`DCCRailway.Service.Api` namespace) and use it in the client too, without changing the JSON.

- [ ] **Step 1: Write the failing test**

```csharp
[Test]
public async Task Every_api_route_describes_its_bodies() {
    await using var server = await ServerFixture.StartAsync();
    var doc = JsonNode.Parse(await server.Http.GetStringAsync("/openapi/v1.json"))!;
    var bare = new List<string>();
    foreach (var (path, item) in doc["paths"]!.AsObject()) {
        if (!path.StartsWith("/api/", StringComparison.Ordinal) || path == "/api/events") continue;
        foreach (var (verb, op) in item!.AsObject()) {
            var ok = op!["responses"]!.AsObject().Where(r => r.Key.StartsWith('2')).ToList();
            var described = ok.Count > 0 && ok.All(r => r.Key == "204" || r.Value!["content"] is not null);
            if (!described) bare.Add($"{verb.ToUpperInvariant()} {path}");
        }
    }
    Assert.That(bare, Is.Empty);
    Assert.That(doc["components"]!["schemas"]!["RailwaySnapshot"], Is.Not.Null);
    Assert.That(doc["components"]!["schemas"]!["EditResult"], Is.Not.Null);
}
```

- [ ] **Step 2: Run it.** Expected: fails listing every route.
- [ ] **Step 3: Annotate the routes** until the list is empty.
- [ ] **Step 4: Run every test.** `scripts/test.sh` → all pass (the wire format tests prove no JSON changed).
- [ ] **Step 5: Commit** `web: OpenAPI document carries request and response schemas`

---

### Task 6: The web projects, Radzen and the theme

**Files:**
- Create: `src/DCCRailway.Web/DCCRailway.Web.csproj` (`Microsoft.NET.Sdk.Razor`, references `DCCRailway.Client`,
  package `Radzen.Blazor`), `_Imports.razor`, `wwwroot/css/fascia.css`, `Shell/MainLayout.razor` (an empty shell
  for now), `Pages/Home.razor` (route `/`, heading "DCCRailway")
- Create: `src/DCCRailway.Web.Wasm/DCCRailway.Web.Wasm.csproj` (`Microsoft.NET.Sdk.BlazorWebAssembly`, references
  `DCCRailway.Web`), `Program.cs`, `App.razor`, `wwwroot/index.html`
- Create: `test/DCCRailway.Web.Test/DCCRailway.Web.Test.csproj` (NUnit, bUnit), `ThemeTests.cs`,
  `ReferenceTests.cs`
- Modify: `scripts/server.sh`, `scripts/run-local.sh`, `scripts/package.sh`, `scripts/_common.sh` (publish the
  web app and pass `--web-root`, or copy it to `wwwroot` beside `dcc-server` in a package)

**Interfaces:**
- Produces:
  - `DCCRailway.Web.Shell.MainLayout` (layout component) and the router's app assembly list including
    `typeof(MainLayout).Assembly`.
  - `fascia.css`: Radzen's Material base theme variables overridden to the Global Constraints palette, body font
    Barlow, and these classes for later tasks: `.dcc-chip`, `.dcc-chip--thrown`, `.dcc-chip--unknown`,
    `.dcc-chip--changing`, `.dcc-banner`, `.dcc-topbar`. `index.html` links Radzen's
    `_content/Radzen.Blazor/css/material-base.css`, then `_content/DCCRailway.Web/css/fascia.css`, then the Google
    Fonts link for Barlow (400, 500, 600, 700) and Barlow Semi Condensed (500, 600).
  - `Program.cs` registers `AddRadzenComponents()` and an `HttpClient` whose `BaseAddress` is the page's origin.
  - `scripts/server.sh` runs `dotnet publish src/DCCRailway.Web.Wasm -c Release -o <out>` and starts the server
    with `--web-root <out>/wwwroot`.

- [ ] **Step 1: Write the failing tests**

```csharp
// ReferenceTests.cs: the one-API rule, enforced.
[Test]
public void Web_does_not_reference_the_engine() {
    var refs = typeof(DCCRailway.Web.Shell.MainLayout).Assembly.GetReferencedAssemblies().Select(a => a.Name).ToList();
    Assert.That(refs.Intersect(["DCCRailway.Service", "DCCRailway.Controller", "DCCRailway.Common"]), Is.Empty);
}

// ThemeTests.cs
[Test]
public void Home_renders_inside_the_layout() {
    using var ctx = new Bunit.TestContext();
    ctx.Services.AddRadzenComponents();
    var cut = ctx.RenderComponent<DCCRailway.Web.Pages.Home>();
    Assert.That(cut.Find("h1").TextContent, Is.EqualTo("DCCRailway"));
}

[Test]
public void Theme_sets_the_palette() {
    var css = File.ReadAllText(Path.Combine(TestContext.CurrentContext.TestDirectory, "fascia.css")); // linked into the test project as content
    Assert.That(css, Does.Contain("#E3E7DF").And.Contain("#17262B").And.Contain("Barlow"));
}
```

- [ ] **Step 2: Run them.** `dotnet test test/DCCRailway.Web.Test` → does not compile.
- [ ] **Step 3: Create the projects and the theme.**
- [ ] **Step 4: Check it by hand.** `scripts/server.sh`, open `http://localhost:5000`: the heading "DCCRailway" in
  Barlow on the grey-green ground. Check the browser console shows no failed requests.
- [ ] **Step 5: Run every test.** `scripts/test.sh` and `dotnet test test/DCCRailway.Web.Test` → all pass.
- [ ] **Step 6: Commit** `web: Blazor WebAssembly projects, Radzen and the fascia theme`

---

### Task 7: `RailwayState`, live state with change notices by item

**Files:**
- Create: `src/DCCRailway.Web/State/StateKey.cs`, `LinkState.cs`, `RailwayState.cs`
- Create: `test/DCCRailway.Web.Test/Fakes/FakeControl.cs`
- Test: `test/DCCRailway.Web.Test/RailwayStateTests.cs`

**Interfaces:**
- Consumes: `IRailwayControl` (`Snapshot()`, `ReadEventsAsync`), `RailwayApiClient.ServerConnection`.
- Produces:

```csharp
public enum StateKind { Connection, Loco, Turnout, Light, Sensor, Block, Signal, Route, Config }
public readonly record struct StateKey(StateKind Kind, string Id);
public enum LinkState { Connecting, Live, Lost, RestartRequired }

public sealed class RailwayState : IAsyncDisposable {
    public RailwayState(IRailwayControl control);
    public IRailwayControl Control { get; }
    public LinkState Link { get; }
    public string? LinkReason { get; }                       // the RestartRequired reason, or null
    public RailwaySnapshot Snapshot { get; }                 // control.Snapshot(), never cached across an event
    public void Start();                                     // begins reading events; idempotent
    public IDisposable Watch(StateKey key, Action changed);  // one item
    public IDisposable Watch(StateKind kind, Action changed);// every item of a kind, and the list itself
    public IDisposable WatchLink(Action changed);
}
```

- `FakeControl : IRailwayControl` for tests: a settable `RailwaySnapshot`, `void Raise(RailwayEvent e)` that feeds
  `ReadEventsAsync`, a list `Calls` of `(string Method, object?[] Args)`, and `Func<string, Task>? OnCall` so a test
  can make a command hang or throw.

**Which event wakes which watcher:**

| Event | Wakes |
|---|---|
| `TurnoutPositionChanged`, `TurnoutFeedbackMismatch` | `(Turnout, TurnoutId)` |
| `TurnoutChanged(Connection, Address)` | each turnout in `Snapshot.Config.Turnouts` with that connection and address |
| `LightChanged(Connection, Address)` | each light with that connection and address |
| `SensorChanged` | kind `Sensor` |
| `BlockChanged` | `(Block, BlockId)` |
| `SignalChanged`, `SignalStateChanged` | `(Signal, MastId)` |
| `SignalAspectSent` | kind `Signal` |
| `RouteStateChanged` | `(Route, RouteId)` |
| `LocoStateChanged(Connection, Address)` | each loco with that connection (or the default throttle connection) and address |
| `PowerChanged`, `ConnectionStateChanged` for a layout connection | `(Connection, id)` |
| `ConnectionStateChanged` where `Connection == RailwayApiClient.ServerConnection` | link watchers and every watcher; `Link` becomes `Lost` or `Live` from its state |
| `ConfigChanged`, `ServiceRestarted` | every watcher; `Link` = `Live` |
| `RestartRequired` | every watcher; `Link` = `RestartRequired`, `LinkReason` set |
| `CommandFailed` | nothing |

  Confirm in `RailwayApiClient.RunStreamAsync` that a lost and a regained stream are yielded as
  `ConnectionStateChanged` on `ServerConnection`. If they are not, add that to the client in this task with a test in
  `RemoteShellTests`.

- A watcher callback that throws must not stop the others or the event loop. Callbacks run on the caller's
  synchronisation context (Blazor's), one event at a time.

- [ ] **Step 1: Write the failing tests** (`RailwayStateTests.cs`), each on a `FakeControl` holding two turnouts
  `t1` (connection `sim`, address 1) and `t2`:

```csharp
[Test] public void A_turnout_event_wakes_only_that_turnout()        // Raise TurnoutPositionChanged("t1", ...) → t1 watcher 1 call, t2 watcher 0
[Test] public void A_raw_turnout_event_is_matched_by_address()      // Raise TurnoutChanged("sim", 1, ...) → t1 watcher called
[Test] public void A_kind_watcher_hears_every_item()                // Watch(StateKind.Turnout) hears both
[Test] public void Losing_the_server_wakes_everything_and_sets_lost() // ConnectionStateChanged(ServerConnection, Disconnected, ...) → Link == Lost, both watchers called
[Test] public void A_restart_wakes_everything()                     // ServiceRestarted → both called, Link == Live
[Test] public void Restart_required_carries_its_reason()            // RestartRequired("restart failed: x") → Link == RestartRequired, LinkReason == "restart failed: x"
[Test] public void A_disposed_watch_is_not_called()
[Test] public void A_throwing_watcher_does_not_stop_the_rest()
```

- [ ] **Step 2: Run them.** `dotnet test test/DCCRailway.Web.Test --filter RailwayStateTests` → do not compile.
- [ ] **Step 3: Implement `RailwayState` and `FakeControl`.**
- [ ] **Step 4: Run them.** → 8 pass.
- [ ] **Step 5: Commit** `web: RailwayState, live state with change notices by item`

---

### Task 8: Sign-in, session and the app shell

**Files:**
- Create: `src/DCCRailway.Web/State/ITokenStore.cs`, `BrowserTokenStore.cs` (local storage key `dcc.token`, through
  `IJSRuntime`), `RailwaySession.cs`
- Create: `src/DCCRailway.Web/Shell/SignIn.razor` (route `/sign-in`), `TopBar.razor`, `LinkBanner.razor`
- Modify: `src/DCCRailway.Web/Shell/MainLayout.razor`, `src/DCCRailway.Web.Wasm/Program.cs`
- Test: `test/DCCRailway.Web.Test/SessionTests.cs`, `ShellTests.cs`

**Interfaces:**
- Consumes: `RailwayState` (Task 7), `GET /api/auth` (Task 4), `RailwayApiClient.ConnectAsync` (Task 2).
- Produces:

```csharp
public interface ITokenStore { ValueTask<string?> GetAsync(); ValueTask SetAsync(string? token); }

public enum SessionStatus { Starting, NeedsToken, Ready, ServerUnreachable }

public sealed class RailwaySession : IAsyncDisposable {
    public RailwaySession(Uri server, ITokenStore tokens, Func<Uri, string?, CancellationToken, Task<IRailwayControl>> connect, HttpClient http);
    public SessionStatus Status { get; }
    public string? Message { get; }                 // shown on the sign-in page
    public RailwayState? State { get; }             // non-null exactly when Status == Ready
    public event Action? Changed;
    public Task StartAsync(CancellationToken ct);   // GET api/auth, read the stored token, connect
    public Task SignInAsync(string token, CancellationToken ct);
    public Task SignOutAsync();
}
```

- Behaviour:
  - `tokenRequired` false → connect with no token → `Ready`.
  - Required, none stored → `NeedsToken`, `Message` null.
  - Required, stored or entered token refused (401) → the stored token is cleared, `NeedsToken`,
    `Message` = "That token was not accepted".
  - A 401 on any later call → the same.
  - The server cannot be reached at start → `ServerUnreachable`, `Message` = "Cannot reach the server. Trying
    again." and a retry every 2 seconds.
- `MainLayout`: while `Starting`, the text "Connecting"; `NeedsToken` → navigate to `/sign-in`; `Ready` → `TopBar`,
  `LinkBanner`, then the page, with `RailwayState` supplied as a cascading value.
- `SignIn`: a labelled password field "Access token", a "Sign in" button, the `Message` when there is one.
- `TopBar` (concept: "Top bar (shared)"): the brand "DCCRailway" with the layout name (`Snapshot.Config.Name`, or
  "Unnamed layout") under it; one nav link "Status"; a power button reading "Power on" or "Power off" (on when
  every connection's `Power` is true; "Power not known" if any is null) that calls
  `SetPowerAsync(!on, null, ct)`; a red "Stop all" button that calls `EmergencyStopAllAsync(false, ct)`. Both
  buttons are at least 44 px high.
- `LinkBanner`: nothing when `Link == Live`. `Lost` → "Lost the link to the server. Everything is shown as not
  known. Trying again." `RestartRequired` → "The server needs a restart: " + `LinkReason`. `role="status"`.

- [ ] **Step 1: Write the failing tests**

```csharp
// SessionTests.cs: an in-memory ITokenStore, a stub HttpMessageHandler for api/auth, a connect delegate that returns a FakeControl or throws.
[Test] public async Task No_token_needed_goes_straight_to_ready()
[Test] public async Task Token_needed_and_none_stored_asks_for_one()
[Test] public async Task A_good_token_is_stored_and_reaches_ready()            // after SignInAsync("s3cret"): Status == Ready, store holds "s3cret"
[Test] public async Task A_refused_token_is_cleared_with_a_message()          // connect throws the client's 401 error → NeedsToken, Message == "That token was not accepted", store holds null
[Test] public async Task A_stale_stored_token_falls_back_to_sign_in()
[Test] public async Task An_unreachable_server_says_so_and_retries()          // api/auth throws HttpRequestException twice then succeeds → ends Ready

// ShellTests.cs (bUnit, FakeControl)
[Test] public void Top_bar_shows_the_layout_name()                            // Config.Name = "Chelsea and Balmain"
[Test] public void Power_button_reads_on_and_turns_power_off()                // click → FakeControl.Calls has ("SetPowerAsync", [false, null])
[Test] public void Power_not_known_when_a_connection_has_not_reported()
[Test] public void Stop_all_calls_emergency_stop_without_cutting_power()      // ("EmergencyStopAllAsync", [false])
[Test] public void Banner_is_absent_when_live_and_present_when_lost()         // Raise ConnectionStateChanged(ServerConnection, Disconnected, ...) → text contains "Lost the link"
[Test] public void Banner_shows_the_restart_reason()
```

- [ ] **Step 2: Run them.** → do not compile.
- [ ] **Step 3: Implement.** Find how `RailwayApiClient` reports a 401 today and surface it as a distinct exception
  type in `DCCRailway.Client` (`UnauthorizedException`) if it is not one already; add a test for it beside the
  token tests in `RemoteShellTests`.
- [ ] **Step 4: Run them.** `dotnet test test/DCCRailway.Web.Test` → all pass. `scripts/test.sh` → all pass.
- [ ] **Step 5: Commit** `web: sign-in, session and the app shell`

---

### Task 9: `StateChip` and the Status page with turnouts

**Files:**
- Create: `src/DCCRailway.Web/Components/StateChip.razor`, `src/DCCRailway.Web/Components/TurnoutChip.razor`,
  `src/DCCRailway.Web/Pages/Status.razor` (route `/status`)
- Modify: `src/DCCRailway.Web/Pages/Home.razor` (redirect `/` to `/status`)
- Test: `test/DCCRailway.Web.Test/TurnoutChipTests.cs`, `StatusPageTests.cs`

**Interfaces:**
- Consumes: `RailwayState.Watch`, `IRailwayControl.SetTurnoutAsync(string, DCCTurnoutState, CancellationToken)`,
  `TurnoutSnapshot(Id, Connection, Address, Commanded, Position)`, the `.dcc-chip*` classes (Task 6).
- Produces:
  - `StateChip` parameters: `string Title`, `string StateText`, `string? Modifier` (CSS modifier such as `thrown`),
    `bool Pressed`, `bool Busy`, `string AriaLabel`, `EventCallback OnClick`. Renders one `<button>` with
    `aria-pressed`, `aria-busy`, and both `Title` and `StateText` as visible text.
  - `TurnoutChip` parameter: `string TurnoutId`. It reads its turnout from `RailwayState.Snapshot`, watches
    `(Turnout, TurnoutId)`, and shows:

    | Condition | State text | Modifier |
    |---|---|---|
    | `Link != Live` | not known | `unknown` |
    | a command is in flight | changing | `changing` |
    | `Position == Unknown` | not known | `unknown` |
    | `Position == Thrown` | thrown | `thrown` |
    | `Position == Closed` | closed | none |

    Use the enum member names `DCCTurnoutState` actually has for closed and thrown.
  - A tap sends the opposite of the current position (from not known it sends closed), and sets "in flight". In
    flight ends when an event for this turnout arrives, when the call throws, or 10 seconds after the call
    returns with no event. While in flight, or while the link is not live, taps do nothing.
  - A failed call shows the exception's message through Radzen's `NotificationService` (severity error, summary
    "Turnout " + id).
  - `Status`: heading "Layout status"; a line "N turnouts, M thrown, K not known"; one `TurnoutChip` per turnout in
    config order; when there are none, the text "No turnouts defined yet". It watches kind `Turnout` and `Config`
    so the list and the counts follow edits.

- [ ] **Step 1: Write the failing tests**

```csharp
// TurnoutChipTests.cs (bUnit, FakeControl with t1 closed)
[Test] public void Shows_closed()                                    // text contains "t1" and "closed"; aria-pressed="false"
[Test] public void Shows_thrown_with_the_thrown_modifier()
[Test] public void Shows_not_known_for_unknown_and_never_the_commanded_value()   // Commanded = Thrown, Position = Unknown → "not known"
[Test] public void A_tap_sends_the_opposite_and_shows_changing()     // Calls == [("SetTurnoutAsync", ["t1", Thrown])]; text "changing"; aria-busy="true"
[Test] public void Changing_ends_when_the_event_arrives()            // snapshot → thrown, Raise TurnoutPositionChanged → text "thrown"
[Test] public void A_second_tap_while_changing_sends_nothing()       // Calls.Count stays 1
[Test] public void A_failed_command_goes_back_and_reports_it()       // OnCall throws InvalidOperationException("no answer") → text "closed"; one notification with detail "no answer"
[Test] public void A_lost_link_shows_not_known_and_ignores_taps()

// StatusPageTests.cs
[Test] public void Lists_every_turnout_with_counts()                 // 2 turnouts, 1 thrown → "2 turnouts, 1 thrown, 0 not known"
[Test] public void Says_so_when_there_are_no_turnouts()              // "No turnouts defined yet"
[Test] public void Follows_a_config_change()                         // snapshot gains t3, Raise ConfigChanged → three chips
[Test] public void After_a_restart_a_removed_turnout_is_gone()       // snapshot loses t2, Raise ServiceRestarted → one chip
```

- [ ] **Step 2: Run them.** → do not compile.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them.** `dotnet test test/DCCRailway.Web.Test` → all pass.
- [ ] **Step 5: Commit** `web: Status page with live turnout chips`

---

### Task 10: End to end on the simulator, and the docs

**Files:**
- Create: `test/DCCRailway.Web.E2E/DCCRailway.Web.E2E.csproj` (NUnit, Microsoft.Playwright.NUnit),
  `ServerProcess.cs`, `SmokeTests.cs`
- Modify: `scripts/test.sh` (a `--e2e` flag; E2E does not run by default), `README.md` (a "Web app" section),
  `docs/status-2026-12-13.md` is left alone

**Interfaces:**
- Consumes: everything above.
- Produces: `ServerProcess.StartAsync(string? token)`: copies `samples/layout-demo` to a temp folder, publishes
  `DCCRailway.Web.Wasm` once per test run, starts `dcc-server <copy> --urls http://127.0.0.1:<free port>
  --web-root <publish>/wwwroot [--token <token>]`, waits for `GET /api/auth` to answer, and stops the process on
  dispose.

- [ ] **Step 1: Write the tests**

```csharp
[Test]
public async Task Sign_in_throw_a_turnout_and_see_it_in_a_second_browser() {
    await using var server = await ServerProcess.StartAsync(token: "s3cret");
    var a = await Browser.NewPageAsync();
    await a.GotoAsync(server.Url);
    await a.GetByLabel("Access token").FillAsync("s3cret");
    await a.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
    var chipA = a.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Turnout t1") });
    await Expect(chipA).ToContainTextAsync("closed");

    var b = await (await Browser.NewContextAsync()).NewPageAsync();   // a separate browser profile
    await b.GotoAsync(server.Url + "/status");
    await b.GetByLabel("Access token").FillAsync("s3cret");
    await b.GetByRole(AriaRole.Button, new() { Name = "Sign in" }).ClickAsync();
    var chipB = b.GetByRole(AriaRole.Button, new() { NameRegex = new Regex("^Turnout t1") });

    await chipA.ClickAsync();
    await Expect(chipA).ToContainTextAsync("thrown");
    await Expect(chipB).ToContainTextAsync("thrown");
}

[Test] public async Task A_wrong_token_is_refused_with_a_message()            // "That token was not accepted"
[Test] public async Task Refreshing_a_deep_link_loads_the_app()               // goto /status directly, no token set → heading "Layout status"
[Test] public async Task Stopping_the_server_shows_the_banner_and_not_known() // kill the process → banner within 15 s, chip text "not known"
```

  If `t1`'s start-up state in `samples/layout-demo` is not closed, assert its real state and the opposite.

- [ ] **Step 2: Run them.** `scripts/test.sh --e2e` → all four pass. Fix what they find in the task that owns it.
- [ ] **Step 3: Write the README section:** how to run (`scripts/server.sh`, open the address), the `--web-root`
  option and its default, where the token is entered and kept, and that the web app needs nothing but the API.
- [ ] **Step 4: Run everything once more.** `scripts/test.sh`, `dotnet test test/DCCRailway.Api.Test`,
  `dotnet test test/DCCRailway.Web.Test`, `scripts/test.sh --e2e` → all pass.
- [ ] **Step 5: Commit** `web: end-to-end smoke tests and the README`

---

## Done when

- `scripts/server.sh` on a copy of `samples/layout-demo` serves the app; you sign in, throw a turnout, and a second
  browser shows it change.
- Stopping the server turns every chip to "not known" and shows the banner within 12 seconds; starting it again
  clears both without a page reload.
- `dcc connect` behaves exactly as before.
- Neither web project references `Service`, `Controller` or `Common`.
