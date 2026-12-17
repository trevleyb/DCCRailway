# Web app Phase 1C — Roster, Connections, Settings and Layouts Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Locos, connections and the layout's settings can be defined from the browser. Every event carries what
caused it, and the Connections page shows a live log. The server can keep several layouts and switch between them
from the browser. Phase 1 then ends: the demo layout can be rebuilt in the browser from a folder holding only its
rule book and signal system.

**Architecture:**
- **Back end:**
  - **Roster:** locos gain optional `tags`, `owner`, `era` and `status`. A picture is uploaded with
    `PUT /api/locos/{id}/image`. The server writes the file under the layout folder, then sets the loco's `image`
    through a normal checked edit.
  - **Events:** every event gains an optional `cause` (route, client, startup or hardware). The service stamps it
    when it publishes, from what a command said it expected. `EventSequence` keeps a bounded history, served by
    `GET /api/events/history`.
  - **Connections:** `GET /api/system/ports`, `GET /api/system/plugins` and `POST /api/connections/test`. A test
    opens a connection briefly, beside the running railway, and never one whose port the railway already holds.
  - **Layouts:**
    - `dcc-server --layouts <root>` keeps several layout folders. `ConfigStore.SwitchAsync` loads another folder
      through the same path a restart takes, so every client gets `restarted` and a fresh snapshot.
    - The snapshot carries the layout's folder and name.
    - `GET /api/layouts`, `POST /api/layouts` and `POST /api/layouts/switch`.
- **Front end:**
  - Calls that only the server offers (not the in-process `dcc`) go through a new client interface,
    `IRailwayServer`.
  - New pages: Roster and a loco's page (with picture), Connections (with test, practice layout and live log),
    Settings, and Layouts, reached from the layout's name in the top bar.
  - The forms reuse 1B's `ItemPage`, `ItemForm<T>` and `EditFrame`.

**Tech Stack:** C#/.NET 11 (SDK 11.0.100, `export PATH=$HOME/.dotnet:$PATH`), ASP.NET Core minimal APIs, Blazor
WebAssembly, Radzen.Blazor 13.7.0, NUnit 4.2.2, bUnit 2.15.2, Microsoft.Playwright.NUnit (installed Chrome).

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`. The relevant sections are:
- Phase 1
- "Switching layouts"
- "What the back end must add" (the rows tagged 1)
- Anti-goals, Constraints, Testing
- "Where the concept shows more than this document"

The 1C row of the table in `docs/superpowers/plans/2026-12-15-web-phase-1a-status-board.md` sets the scope.

**Builds on:** Phase 1B, merged to `main` at `e04fbd3`. Start branch `web-phase-1c` from `main`.

## Global Constraints

- **One API:** the web app uses only the public REST API and event stream. It has no private door into
  `RailwayService`.
- **What the screen shows:**
  - It never shows a state the server has not reported.
  - Unknown is shown as unknown. While the link is lost every state is not known.
- **The checker is the single judge of a valid config:**
  - No edit path skips it. A picture upload and a layout switch go through it too.
  - Its message is shown in full on the form that caused it.
- **Edits never move hardware:**
  - Saving a connection, a loco or the settings sends config edits only.
  - A connection test opens and closes a link and sends no command.
- **Switching layout:**
  - It never leaves a train running.
  - It never sends the old layout's commands to the new one.
  - A refused switch changes nothing.
  - Turnouts are not moved by the switch itself. Track power is left as it is.
- **Wire compatibility:**
  - New routes and fields are optional and additive: `cause`, the loco fields, `layout` in the snapshot, and the
    `X-Dcc-Client` header.
  - Existing fields keep their names, types and meaning.
  - `dcc-server <config-folder>` and `dcc` keep working unchanged.
- **The BINDING concurrency rule:**
  - Handlers only enqueue.
  - Nothing calls a connection or awaits under a service or engine lock.
  - Server and WebSocket code take no railway lock.
  - The cause book and the event history each have their own leaf lock and never await under it.
- **An update replaces the whole item.** A form starts from the item as configured and changes only its own fields,
  so every other field (the note, `stopOnDisconnect`, options it does not show) is kept.
- **Colour is never the only signal of state.** Every state also has a word.
- **Look:**
  - Light "panel fascia" look, Barlow and Barlow Semi Condensed.
  - Touch targets at least 44 px; text at least 13 px; sentence case.
  - Nothing makes the page scroll sideways at 390 px wide.
- **Big layouts:** a 2,000-loco roster stays quick: the grid uses Radzen's virtual scrolling, and search, filter and
  sort are a pure helper over the snapshot.
- **Plain words:**
  - Labels say what a thing does: "Stop trains when this connection drops" is not shown (see the rulings), and
    "Look for ports again" is.
  - Addresses, ids and port names are shown, but never as the only name.
- **Free to give away:** no paid component, font or theme.
- **Simulator first:**
  - Everything works against `dcc-server` running `samples/layout-demo`.
  - Tests need no hardware. Serial ports and the connection test use seams.
- **End-to-end runs:** any change to visible text, accessible names, markup or CSS runs `scripts/test.sh --e2e`
  before commit.

## Review Focus

1. **Switching while something is moving on the old layout:**
   - A route part-way through setting, or a loco at speed.
   - Every loco on the old layout is stopped.
   - The old route's remaining turnouts are never sent, to either layout.
   - The new layout's simulator receives nothing from the old one.
   - (Task 4 tests.)
2. **A switch target that fails the checker, or is changed by hand after it was listed:**
   - The switch is refused with the checker's messages in full, and the running layout, its version and its
     flags are untouched.
   - The Layouts page lists such a layout with its first problem and no Switch button. (Task 4 and Task 10 tests.)
3. **Testing a connection whose port the running railway already holds** (the same `/dev/tty…`, any case):
   - The test must not open the port a second time, which would break the live link.
   - It reports the running connection's state instead. (Task 3 test.)
4. **A picture that cannot be kept:**
   - Too big, not an image, a loco removed or renamed during the upload, or a single-file config.
   - The loco is unchanged and no new file is left behind.
   - A picture replaced by a new one is deleted only when no other loco uses it. (Task 1 tests.)
5. **The live log across a lost link, a restart and a switch:**
   - The log catches up by sequence number with no line twice.
   - When the server's history no longer reaches back far enough, it says that events were missed, rather than
     joining the two sides silently. (Task 2 and Task 8 tests.)

## Rulings made while writing this plan

These are decisions the spec leaves open. The executor treats them as the plan's own.

1. **What a layout is:** a sub-folder of the root that does not start with `.` and holds `railway.json`, any list
   file named by `ConfigKinds.FileName`, or a `rules` folder. A folder holding only a rule book and a signal system
   is therefore a layout, which Phase 1's "Ends with" needs. The `logs` folder the server writes is not.
2. **The last-loaded state file** is `<root>/.last-layout`. It holds the folder name, one line, and is written
   atomically (a temporary file, then a move). It is outside every layout.
3. **The starting layout with `--layouts`:**
   - It is the positional argument, now a folder *name* under the root. Failing that, the last-loaded one; failing
     that, the first layout by name.
   - A starting layout that fails the checker stops the server, as today. The message adds
     `start another with: dcc-server --layouts <root> <folder>`.
4. **"Stops every loco"** is `EmergencyStopAllAsync(cutPower: false)` on the old service, before it is stopped. An
   e-stop failure is logged and does not block the switch: the old service is then disposed, which ends every
   send.
5. **Switching to the layout already loaded** is refused: `'<folder>' is already loaded; use restart to load it
   again`.
6. **Throttle sessions** do not exist until Phase 2. The switch has no sessions to end; Phase 2 adds that step to
   `SwitchAsync`.
7. **Causes:**
   - A command records what it expects to change, keyed by kind and id, for `CauseBook.Window` (10 s). Events for
     that target published inside the window carry the cause; a later expectation for the same target replaces
     it.
   - With no expectation, these carry `hardware`: `SensorChanged`, `BlockChanged`, `TurnoutPositionChanged` from
     `Feedback`, and `LocoStateChanged` from `Reported`.
   - Everything else has no cause. An `AsyncLocal` is not used, because connection workers would carry the
     start-up flow into every later event.
8. **The client's name** comes from an optional `X-Dcc-Client` request header: trimmed, at most 40 characters, else
   none. It becomes `cause.id` of a `client` cause. The web app sends `web app` and `dcc` sends `dcc`.
9. **The event history** keeps the last 2,000 events in `EventSequence`, the class that already numbers them. It
   stores the event objects and serialises them on read, so the publish handler only enqueues.
10. **Pictures:**
    - A picture is written to `images/locos/<safe-id>-<first 8 hex of its SHA-256>.<ext>`, so an upload never
      overwrites a file another loco uses. `<safe-id>` is the id with every character outside `A-Z a-z 0-9 - _`
      replaced by `_`.
    - PNG, JPEG, GIF and WebP only, at most 5 MiB.
    - The roster list shows no pictures. A loco's page does. It loads the picture as bytes, with the token, and
      shows it as a `data:` URL, because an `<img>` cannot send the bearer header.
11. **The loco form leaves `image` alone:**
    - It compares and saves a loco with `image` taken from the config at the moment of saving. A picture uploaded
      from any browser is then neither reported as "changed elsewhere" nor overwritten by a save.
    - `ItemForm<T>` gains an optional `compareAs` and `beforeSave` to do this.
12. **Connection test:**
    - The test config is sent without pollers, so a test never starts polling.
    - It is never retried, and one runs at a time; a second gets 503 `a connection test is already running`.
    - It waits at most 5 s.
    - A port held by a running connection is compared ignoring case. It is not opened; the reply reports that
      connection's state.
13. **"Stop trains when this connection drops"** (`stopOnDisconnect`) is not shown on the connection form. The spec
    says it is not built. A form keeps an existing value; a new connection gets `false`.
14. **The practice layout** is a Simulator connection.
    - "Add a practice connection" adds one with id `practice`, or the first free `practice-2`, `practice-3` …
    - Each simulator connection is labelled "Practice (simulator): moves nothing real". It has a
      "Drop the link for practice" button, which is the existing `POST /api/sim/connections/{id}/fault`.
15. **Plugins describe their adapters:** `ConnectionPluginAttribute` gains `string[] Adapters` (the NCE factories
    list `NCEUSBSerial` and `NCESerial`) and `bool Simulator` (true on the Simulator factory). The form then offers
    choices instead of free text.
16. **Server-only calls** go on a new interface, `IRailwayServer`, implemented by `RailwayApiClient` and the web
    tests' `FakeControl`. `IRailwayControl` and the in-process `dcc` are unchanged, because a layout switch or a
    serial-port list means nothing in-process.

## File structure

| File | Responsibility |
|---|---|
| `src/DCCRailway.Api/Service/Config/RailwayConfig.cs` | `Tags`, `Owner`, `Era`, `Status` on `LocoConfig` |
| `src/DCCRailway.Api/Controller/Connections/Events/RailwayEvents.cs` | `EventCause`; `RailwayEvent.Cause` |
| `src/DCCRailway.Api/Service/Api/RailwaySnapshot.cs` | `LayoutSnapshot`; `RailwaySnapshot.Layout` |
| `src/DCCRailway.Api/Service/Api/ServerBodies.cs` (new) | wire records for pictures, history, system, connection test, layouts |
| `src/DCCRailway.Service/Config/ConfigValidator.cs` | loco tag rules |
| `src/DCCRailway.Service/CauseBook.cs` (new) | expectations and stamping of causes |
| `src/DCCRailway.Service/RailwayService.cs` | `cause` on every command; stamping in `Publish`; start-up cause |
| `src/DCCRailway.Service/Config/ConfigStore.cs` | `Folder`; `SwitchAsync`; `CheckFolder` |
| `src/DCCRailway.Service/Config/LayoutFolders.cs` (new) | the layouts root: list, describe, create, copy, last loaded |
| `src/DCCRailway.Service/Api/RailwaySnapshots.cs` | fills `Layout` |
| `src/DCCRailway.Controller/Connections/Plugins/ConnectionPluginAttribute.cs`, `ConnectionPluginRegistry.cs`, NCE and Simulator factories | `Adapters`, `Simulator` |
| `src/DCCRailway.Server/ServerOptions.cs`, `Program.cs`, `ServerHost.cs` | `--layouts`; the starting layout; wiring |
| `src/DCCRailway.Server/Endpoints/EventSequence.cs` | the history ring |
| `src/DCCRailway.Server/Endpoints/CommandEndpoints.cs` | client cause; picture upload and removal |
| `src/DCCRailway.Server/Endpoints/LocoImages.cs` (new) | writing, replacing and removing picture files |
| `src/DCCRailway.Server/Endpoints/SystemEndpoints.cs` (new) | ports, plugins, connection test, event history |
| `src/DCCRailway.Server/Endpoints/LayoutEndpoints.cs` (new) | list, create, switch |
| `src/DCCRailway.Client/IRailwayServer.cs` (new), `RailwayApiClient.cs` | the server-only calls; `ClientName` |
| `src/DCCRailway.Cli/…` (where the remote client is made) | `ClientName = "dcc"` |
| `src/DCCRailway.Web/State/RailwayState.cs` | `WatchEvents`; `Server` |
| `src/DCCRailway.Web/State/Roster.cs`, `LogLines.cs` (new) | pure: roster filter and sort; an event as a log line |
| `src/DCCRailway.Web/State/Edits.cs` | `UsesOf` for connections |
| `src/DCCRailway.Web/Editing/ItemEditor.cs`, `ItemForm.cs` | `compareAs`, `beforeSave` |
| `src/DCCRailway.Web/Editing/LocoFields.razor`, `TagEditor.razor`, `FunctionRows.razor`, `LocoPicture.razor` (new) | the loco form |
| `src/DCCRailway.Web/Editing/ConnectionFields.razor`, `ConnectionTest.razor` (new) | the connection form |
| `src/DCCRailway.Web/Pages/Roster.razor`, `LocoItem.razor` (new) | roster list; a loco's page |
| `src/DCCRailway.Web/Pages/Connections.razor`, `ConnectionItem.razor` (new); `Components/EventLog.razor` (new) | connections, practice, log; a connection's page |
| `src/DCCRailway.Web/Pages/Settings.razor`, `Layouts.razor` (new) | settings; the layout list, new layout, switch |
| `src/DCCRailway.Web/Shell/TopBar.razor` | Roster, Connections, Settings links; the layout name links to `/layouts` |
| `src/DCCRailway.Web.Wasm/Program.cs` | `ClientName = "web app"` |
| `test/DCCRailway.Web.Test/Fakes/FakeControl.cs` | implements `IRailwayServer` |
| `test/DCCRailway.Web.E2E/ServerProcess.cs` | start with `--layouts` |

Addresses:

| Address | Shows |
|---|---|
| `/roster` | the roster. `?q=…&tag=…&status=…&sort=name|road|address|id` |
| `/roster/{id}`, `/add/locos` | a loco's page; add a loco |
| `/connections` | connections, the practice connection, the live log. `?log=<connection id>` narrows the log |
| `/connections/{id}`, `/add/connections` | a connection's page; add a connection |
| `/settings` | the layout's settings |
| `/layouts` | the layouts, a new layout, switching |

As in 1B, every link to a form carries `return=<the list's path and query>`, resolved with `ReturnAddress.Resolve`.

---

### Task 1: Roster back end: loco fields and pictures

**Files:**
- Modify: `RailwayConfig.cs` (`LocoConfig`), `ConfigValidator.cs`, `CommandEndpoints.cs`, `README.md` (locos table,
  API table)
- Create: `src/DCCRailway.Api/Service/Api/ServerBodies.cs`, `src/DCCRailway.Server/Endpoints/LocoImages.cs`
- Test: `test/DCCRailway.Service.Test/LocoRosterFieldTests.cs` (new),
  `test/DCCRailway.Server.Test/LocoImageTests.cs` (new), `OpenApiTests.cs`

**Interfaces:**
- Produces, on `LocoConfig`, init properties, each omitted from the file when null:
  `IReadOnlyList<string>? Tags`, `string? Owner`, `string? Era`, `string? Status`.
- Checker errors (kind `locos`, id the loco's):
  - `loco '<id>': a tag is blank`
  - `loco '<id>': tag '<tag lower case>' listed twice` (compared trimmed, ignoring case)
- In `ServerBodies.cs` (namespace `DCCRailway.Service.Api`): `public sealed record LocoImageReply(string Loco, string? Image);`
- `PUT /api/locos/{id}/image`:
  - The body is the image's bytes; `Content-Type` is `image/png`, `image/jpeg`, `image/gif` or `image/webp`.
  - 200 `LocoImageReply` with the new relative path, written with `/`.
  - 404 for an unknown loco.
  - 413 `a picture must be 5 MB or less`.
  - 415 `a picture must be PNG, JPEG, GIF or WebP`.
  - Refusals from the edit are mapped as the config routes map them (409, 422, 503, and the single-file refusal).
- `DELETE /api/locos/{id}/image`: 200 `LocoImageReply(id, null)`; the same refusals.
- `LocoImages` (internal static, Server): `MaxBytes = 5 * 1024 * 1024`;
  `Task<IResult> PutAsync(ConfigStore store, string id, string contentType, Stream body, CancellationToken ct)`;
  `Task<IResult> RemoveAsync(ConfigStore store, string id, CancellationToken ct)`.

- [ ] **Step 1: Write the failing tests**

```csharp
// LocoRosterFieldTests
[Test] public void Roster_fields_round_trip_through_a_folder_and_are_left_out_when_absent() {
    /* save a loco with Tags ["diesel","CN"], Owner "Trevor", Era "1960s", Status "In service"; reload: equal.
       A loco without them: locos.json text contains none of "tags", "owner", "era", "status". */ }
[Test] public void A_blank_tag_is_refused() =>
    Assert.That(Check(Loco("gp9") with { Tags = ["diesel", " "] }).Errors.Select(e => (e.Text, e.Kind, e.Id)),
        Does.Contain(("loco 'gp9': a tag is blank", "locos", "gp9")));
[Test] public void A_tag_twice_ignoring_case_is_refused() { /* ["Diesel","diesel "] → "loco 'gp9': tag 'diesel' listed twice" */ }

// LocoImageTests (ServerFixture on a copy of samples/layout-demo)
[Test] public async Task A_png_is_written_under_images_locos_and_set_on_the_loco() {
    var reply = await PutImage("gp9", Png1x1, "image/png");
    Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    var image = (await Json<LocoImageReply>(reply)).Image!;
    Assert.That(image, Does.Match(@"^images/locos/gp9-[0-9a-f]{8}\.png$"));
    Assert.That(File.Exists(Path.Combine(fixture.Folder, image)));
    Assert.That(fixture.Store.Config.Locos.Single(l => l.Id == "gp9").Image, Is.EqualTo(image));
    Assert.That(await (await fixture.Http.GetAsync("api/locos/gp9/image")).Content.ReadAsByteArrayAsync(), Is.EqualTo(Png1x1));
}
[Test] public async Task A_new_picture_replaces_the_old_file_unless_another_loco_uses_it() { /* upload A then B to gp9:
   A's file deleted. Then set switcher's image to gp9's file by an edit, upload C to gp9: B's file kept. */ }
[Test] public async Task Too_big_is_413_and_leaves_nothing() { /* MaxBytes + 1 bytes: 413 with the message; images/locos
   holds no new file; the loco's image unchanged */ }
[Test] public async Task Not_an_image_type_is_415() { /* text/plain */ }
[Test] public async Task An_unknown_loco_is_404_and_leaves_nothing() { }
[Test] public async Task A_refused_edit_deletes_the_file_it_wrote() { /* make the folder's locos.json changed by hand
   (write it) so the edit is refused 409: no new file under images/locos */ }
[Test] public async Task Removing_clears_the_image_and_deletes_an_unshared_file() { }
[Test] public async Task A_safe_file_name_is_made_from_an_id_with_slashes_and_spaces() { /* loco "a/b c" → images/locos/a_b_c-…png */ }
```

`OpenApiTests`: both routes are listed, and `LocoImageReply` is in the schemas.

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~LocoRosterFieldTests`
Expected: FAIL (compile error: no `Tags` on `LocoConfig`).

- [ ] **Step 3: Implement**
  - Add the fields and the two checker rules beside the existing function rules.
  - In `LocoImages.PutAsync`, in this order:
    1. Check the content type, then read at most `MaxBytes + 1` bytes.
    2. Find the loco in `store.Config`.
    3. Write the file. If a file of the same name exists it has the same content: keep it, and remember not to
       delete it.
    4. `store.EditAsync([Update(Locos, id, loco with { Image = path })])`.
    5. If refused, delete the file this call created.
    6. If applied, delete the previous image when it is under `images/locos/` and no loco in the new config
       names it.
  - Leave the existing GET as it is.

- [ ] **Step 4: Run the Service and Server suites**

Run: `dotnet test test/DCCRailway.Service.Test && dotnet test test/DCCRailway.Server.Test`
Expected: PASS. Existing counts unchanged, plus the new tests.

- [ ] **Step 5: Commit**: `server: locos carry tags, owner, era and status, and a picture can be uploaded`

---

### Task 2: Every event says what caused it, and the server keeps a history

**Files:**
- Modify: `RailwayEvents.cs`, `RailwayService.cs`, `EventSequence.cs`, `CommandEndpoints.cs`, `ServerHost.cs`,
  `ServerBodies.cs`, `RailwayApiClient.cs`, the CLI's remote-client construction, `README.md` (events and API)
- Create: `src/DCCRailway.Service/CauseBook.cs`, `src/DCCRailway.Server/Endpoints/SystemEndpoints.cs` (history
  only, for now), `src/DCCRailway.Client/IRailwayServer.cs`
- Test: `test/DCCRailway.Service.Test/CauseTests.cs` (new), `test/DCCRailway.Server.Test/EventHistoryTests.cs` (new),
  `test/DCCRailway.Server.Test/RemoteShellTests.cs` (client history), `test/DCCRailway.Api.Test` (cause round trip)

**Interfaces:**
- Produces, in `DCCRailway.Controller.Connections.Events`:
  ```csharp
  public sealed record EventCause(string Kind, string? Id = null) {
      public const string Route = "route", Client = "client", Startup = "startup", Hardware = "hardware";
  }
  // on RailwayEvent:
  public EventCause? Cause { get; init; }
  ```
- Every `RailwayService` command gains a last parameter `EventCause? cause = null`. The commands are:
  `SetTurnoutAsync`, `SetLightAsync`, `SetRouteAsync`, `SetLocoSpeedAsync`, both `SetLocoFunctionAsync`,
  `StopLocoAsync`, `EmergencyStopAllAsync`, `SetPowerAsync`, `SetSignalAsync`, `ReleaseSignalAsync` and
  `ResetTurnoutsAsync`.
- `internal sealed class CauseBook(TimeProvider time)`:
  - `static readonly TimeSpan Window = TimeSpan.FromSeconds(10)`.
  - `void Expect(StateTarget target, EventCause cause)`.
  - `RailwayEvent Stamp(RailwayEvent e, Func<RailwayEvent, IEnumerable<StateTarget>> targetsOf)`.
  - `internal readonly record struct StateTarget(string Kind, string Id)`. Kind is `turnout`, `light`, `loco`,
    `connection`, `signal` or `route`.
- A route sets each of its turnouts with `EventCause(Route, routeId)`, and also expects `route:<id>`.
- The start-up turnout set expects `Startup`.
- `RailwayService.Publish` stamps every event before the hub sees it.
- Server: `EventCause? ClientCause(HttpContext)`, from `X-Dcc-Client` (rule 8), passed to every command route.
- `EventSequence`:
  - `public const int HistoryCapacity = 2000;`
  - `public (long Latest, long Oldest, bool Missed, IReadOnlyList<(long Seq, RailwayEvent Event)> Events) History(long? since, int limit)`.
    `since` null gives the latest `limit`. A number gives the first `limit` after it. `Missed` is true when
    `since < Oldest - 1`. `Oldest` is 0 when the history is empty.
- In `ServerBodies.cs`: `public sealed record EventHistoryReply(long Latest, long Oldest, bool Missed, IReadOnlyList<JsonElement> Events);`
  Each element is the message `ApiJson.Event(e, seq)` makes, the same as the stream's.
- `GET /api/events/history?since=<n>&limit=<m>`:
  - `limit` defaults to 500, at most 2,000.
  - 400 `since must be 0 or more` / `limit must be 1 to 2000`.
  - The events the API does not carry are left out.
- `IRailwayServer` (namespace `DCCRailway.Client`), first member:
  `Task<EventHistory> EventHistoryAsync(long? since, int limit, CancellationToken ct);` with
  `public sealed record EventHistory(long Latest, long Oldest, bool Missed, IReadOnlyList<HistoryEntry> Events);`
  and `public sealed record HistoryEntry(long Seq, RailwayEvent Event);`
- `RailwayApiClient` implements `IRailwayServer`. It also gains `public string? ClientName { get; init; }`, sent as
  `X-Dcc-Client` on every request, and a matching `ConnectAsync` optional parameter `string? clientName = null`.

- [ ] **Step 1: Write the failing tests**

```csharp
// CauseTests (service on the simulator layout)
[Test] public async Task A_turnout_set_by_a_client_carries_its_cause() {
    var events = Record(service);
    await service.SetTurnoutAsync("t1", DCCTurnoutState.Thrown, new EventCause(EventCause.Client, "web app"));
    await WaitFor(events, e => e is TurnoutPositionChanged { TurnoutId: "t1", State: DCCTurnoutState.Thrown });
    Assert.That(events.OfType<TurnoutPositionChanged>().Last().Cause, Is.EqualTo(new EventCause("client", "web app")));
    Assert.That(events.OfType<TurnoutChanged>().Last().Cause, Is.EqualTo(new EventCause("client", "web app")));
}
[Test] public async Task A_route_marks_its_turnouts_and_its_state_with_the_route() { /* SetRouteAsync("A-to-B"):
   each TurnoutPositionChanged and the RouteStateChanged carry ("route","A-to-B") */ }
[Test] public async Task Turnouts_set_at_start_carry_startup() { }
[Test] public async Task A_sensor_change_with_no_command_carries_hardware() { /* SetSimSensorAsync → SensorChanged and
   BlockChanged carry ("hardware", null) */ }
[Test] public async Task An_expectation_ends_after_the_window() { /* FakeTimeProvider: expect, advance 11 s, a feedback
   event for t1 carries hardware, not the client */ }
[Test] public async Task A_later_command_replaces_the_cause() { }

// EventHistoryTests (ServerFixture)
[Test] public async Task History_returns_the_events_after_since_with_their_seq_in_order() { }
[Test] public async Task Without_since_it_returns_the_latest_limit() { }
[Test] public async Task Past_the_capacity_the_oldest_are_dropped_and_missed_is_said() { /* publish HistoryCapacity + 10
   events; since=1: Missed true, Oldest == Latest - HistoryCapacity + 1 */ }
[Test] public async Task A_command_with_the_client_header_carries_it_into_history() { /* X-Dcc-Client: tester → cause
   {"kind":"client","id":"tester"} in the history JSON */ }
[Test] public async Task A_header_longer_than_40_is_ignored() { }
[Test] public async Task History_survives_a_restart_and_keeps_counting() { }
[Test] public async Task Bad_since_or_limit_is_400() { }
// Api.Test
[Test] public void A_cause_round_trips_and_is_left_out_when_null() { }
```

In `RemoteShellTests`: `RailwayApiClient.EventHistoryAsync(null, 10)` returns parsed events with their seq, and a
client made with `clientName: "dcc"` sends the header.

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~CauseTests`
Expected: FAIL (compile error: no `EventCause`).

- [ ] **Step 3: Implement**
  - `CauseBook`:
    - A dictionary under its own `Lock`. `Stamp` returns `e with { Cause = … }` only when `e.Cause` is null.
    - `targetsOf` maps events to targets:
      - `TurnoutChanged` and `LightChanged` by connection and address, through the running config.
      - `TurnoutPositionChanged` by id; `LocoStateChanged` by its loco.
      - `PowerChanged` and `ConnectionStateChanged` by connection; `SignalChanged` by mast; `RouteStateChanged`
        by route.
  - `EventSequence`: a ring of `(seq, event)` filled in `OnEvent` under its own lock.
  - The CLI's remote mode passes `clientName: "dcc"`.

- [ ] **Step 4: Run every unit suite**

Run: `scripts/test.sh`
Expected: PASS. The event stream tests still pass: `cause` is additive.

- [ ] **Step 5: Commit**: `server: every event says what caused it, and GET /api/events/history serves the recent ones`

---

### Task 3: Serial ports, plugins and testing a connection

**Files:**
- Modify: `ConnectionPluginAttribute.cs`, `ConnectionPluginRegistry.cs` (`PluginInfo` gains `Adapters`,
  `Simulator`), `NceFactories.cs`, `SimulatorFactory.cs`, `SystemEndpoints.cs`, `ServerHost.cs` (registers the
  registry), `RequestSeams.cs`, `ServerBodies.cs`, `IRailwayServer.cs`, `RailwayApiClient.cs`, `README.md`
- Test: `test/DCCRailway.Server.Test/SystemEndpointTests.cs` (new), `test/DCCRailway.Controller.Test` (plugin
  metadata)

**Interfaces:**
- In `ServerBodies.cs`:
  ```csharp
  public sealed record SerialPortsReply(IReadOnlyList<string> Ports);
  /// Services: short names, lower case: power, throttle, turnout, light, signal, sensor.
  public sealed record PluginDescription(string Name, IReadOnlyList<string> Aliases, IReadOnlyList<string> Adapters,
      IReadOnlyList<string> Services, bool Simulator);
  public sealed record PluginsReply(IReadOnlyList<PluginDescription> Plugins);
  public sealed record ConnectionTestReply(bool Ok, string Message, int? Ms);
  ```
- `GET /api/system/ports`: the names sorted ordinal; `RequestSeams.PortNames` (`Func<IReadOnlyList<string>>?`)
  replaces `SerialAdapter.PortNames` in tests.
- `GET /api/system/plugins`: sorted by name, ignoring case.
- `POST /api/connections/test` (body: a `ConnectionConfig` as in `connections.json`). The handler:
  - Clears `Pollers` before anything else.
  - Port held: if a running connection's adapter port equals the body's, ignoring case, nothing is opened.
    `Ok` is that connection's state being Connected. The message is
    `In use by connection '<id>', which is connected` or `…, which is <state lower case>: <reason>`. `Ms` is null.
  - It creates the connection with the registry, runs `ConnectAsync` bounded by `TestTimeout = 5 s`, then
    `DisconnectAsync` and dispose, always.
  - Success: `Connected in <n> ms`.
  - A factory `ArgumentException`: `Ok: false`, its message.
  - Connect failure: `Could not connect: <message>`.
  - Timeout: `No answer within 5 s`.
  - Replies 200 in every case above; 400 for a body that is not a connection.
  - One test at a time (a `SemaphoreSlim(1)` in the endpoint, `Wait(0)`). A second gets 503
    `a connection test is already running`.
  - `RequestSeams.ConnectionTest` (`Func<ConnectionConfig, CancellationToken, Task>?`) replaces creating and
    connecting, for tests.
- `IRailwayServer` gains `Task<IReadOnlyList<string>> SerialPortsAsync(CancellationToken ct);`,
  `Task<IReadOnlyList<PluginDescription>> PluginsAsync(CancellationToken ct);` and
  `Task<ConnectionTestReply> TestConnectionAsync(ConnectionConfig connection, CancellationToken ct);`

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public async Task Ports_come_from_the_seam_sorted() { /* seam ["/dev/tty.b","/dev/tty.a"] → ["/dev/tty.a","/dev/tty.b"] */ }
[Test] public async Task Plugins_list_nce_with_its_adapters_and_the_simulator_as_simulator() {
    var plugins = await GetPlugins();
    Assert.That(plugins.Single(p => p.Name == "NCEPowerCab").Adapters, Is.EqualTo(new[] { "NCEUSBSerial", "NCESerial" }));
    Assert.That(plugins.Single(p => p.Name == "Simulator"), Has.Property("Simulator").True.And.Property("Aliases").EqualTo(new[] { "Virtual" }));
}
[Test] public async Task Testing_a_simulator_connects_and_says_how_long() { /* {"id":"t","plugin":"Simulator"} → Ok, "Connected in … ms" */ }
[Test] public async Task A_port_the_railway_holds_is_not_opened_again() { /* layout with a running connection whose
   adapter port is "/dev/tty.X" (a test plugin registered for the fixture); body port "/dev/TTY.x": the seam is never
   called; message "In use by connection 'cab', which is connected" */ }
[Test] public async Task An_unknown_plugin_says_so() { /* Ok false, message starts "Unknown plugin 'Nope'" */ }
[Test] public async Task A_connect_that_never_answers_stops_at_5_s() { /* seam awaits forever; TestTimeout shortened by
   seam to 200 ms; message "No answer within 5 s" names the real constant */ }
[Test] public async Task Pollers_are_never_sent_to_the_test() { /* the seam sees an empty Pollers */ }
[Test] public async Task A_second_test_while_one_runs_is_503() { }
[Test] public async Task A_test_sends_no_command_and_changes_no_config() { /* ConfigStore.Version unchanged; no event */ }
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Server.Test --filter FullyQualifiedName~SystemEndpointTests`
Expected: FAIL (compile error).

- [ ] **Step 3: Implement** as the Interfaces say. The 5 s in the message is the constant's value, so a seam that
  shortens the wait does not change the text.

- [ ] **Step 4: Run the Controller and Server suites**

Run: `dotnet test test/DCCRailway.Controller.Test && dotnet test test/DCCRailway.Server.Test`
Expected: PASS.

- [ ] **Step 5: Commit**: `server: list serial ports and plugins, and test a connection without disturbing the railway`

---

### Task 4: Several layouts, and switching between them

**Files:**
- Create: `src/DCCRailway.Service/Config/LayoutFolders.cs`, `src/DCCRailway.Server/Endpoints/LayoutEndpoints.cs`
- Modify: `ConfigStore.cs`, `RailwaySnapshot.cs`, `RailwaySnapshots.cs`, `ServerOptions.cs`, `Program.cs`,
  `ServerHost.cs`, `ServerBodies.cs`, `IRailwayServer.cs`, `RailwayApiClient.cs`, `README.md` (running the server,
  API)
- Test: `test/DCCRailway.Service.Test/LayoutFoldersTests.cs`, `test/DCCRailway.Service.Test/LayoutSwitchTests.cs`,
  `test/DCCRailway.Server.Test/LayoutEndpointTests.cs`, `ServerOptionsTests.cs` (all new except the last)

**Interfaces:**
- `public sealed record LayoutSnapshot(string Folder, string? Name);` and on `RailwaySnapshot`:
  `public LayoutSnapshot? Layout { get; init; }`. `Folder` is the folder's last path segment; `Name` is
  `railway.json`'s `name`.
- `ConfigStore`:
  - `public string Folder { get; }`: the full path now loaded.
  - `public static IReadOnlyList<ConfigMessage> CheckFolder(string path, ConnectionPluginRegistry plugins)`: the
    errors a load would refuse with.
  - `public Task<EditResult> SwitchAsync(string folder, CancellationToken ct)`. It shares one private
    `ReplaceAsync(string path, bool switching)` with `RestartAsync`. Differences when switching:
    - A target that fails its check is refused, and `DiskDiverged` is *not* set.
    - Every loco is stopped first (ruling 4).
    - `_path`, `_files` and `_pending` take the new folder's only on success.
    - A failure after the old service stopped sets `RestartRequired` as a restart does. The path stays the old
      one, so `restart` brings the old layout back.
  - Refusals: `'<folder>' is already loaded; use restart to load it again` and the store's existing busy and
    single-file refusals.
- `public sealed class LayoutFolders(string root)`:
  - `string Root`.
  - `IReadOnlyList<string> Names()`: ruling 1, sorted ignoring case.
  - `static string? NameProblem(string name)`. The problems are:
    - `Give the layout a folder name`
    - `A folder name cannot contain / or \ or start with a dot`
    - `A folder name is at most 64 characters`
  - `string PathOf(string name)`.
  - `string? LastLoaded()` and `void RememberLoaded(string name)` (ruling 2).
  - `LayoutInfo Describe(string name, ConnectionPluginRegistry plugins, string currentFolder)`.
  - `string Create(string name, string? layoutName, string? copyOf)`:
    - A new layout is `railway.json` = `{ "version": 1, "name": … }`, with `name` left out when null.
    - A copy copies every file and sub-folder without following links.
    - A copy given a `layoutName` sets `name` in its `railway.json`, keeping the file's header
      (`ConfigFolder.Header`).
    - Throws `InvalidOperationException` with `A layout called '<name>' already exists` or
      `There is no layout '<copyOf>'`.
- In `ServerBodies.cs`:
  ```csharp
  public sealed record LayoutInfo(string Folder, string? Name, DateTimeOffset? Saved, bool Passes, string? Problem, bool Current);
  public sealed record LayoutsReply(bool CanSwitch, string Current, IReadOnlyList<LayoutInfo> Layouts);
  public sealed record NewLayoutRequest(string Folder, string? Name = null, string? CopyOf = null);
  public sealed record SwitchLayoutRequest(string Folder);
  ```
  - `Saved` is the newest write time of the layout's `*.json` and `rules/*.rules`, or null with none.
  - `Problem` is the first checker error's text, or null.
- Routes:
  - `GET /api/layouts`. Without a root: `CanSwitch` false and only the current layout.
  - `POST /api/layouts`: 201 `LayoutInfo`. 400 for a name problem, a missing `copyOf`, or no root
    (`the server was started with one layout folder; start it with --layouts <folder> to keep several`). 409 when
    it exists.
  - `POST /api/layouts/switch`: 200 `EditApplied`. 404 `There is no layout '<folder>'`. 400 with no root. Refusals
    are mapped as `/api/config/restart` maps them. On success the server calls `RememberLoaded`.
- `ServerOptions`:
  - `string? LayoutsRoot`, from `--layouts <folder>`.
  - With it, the positional argument is optional and is a folder name. Without it, the positional argument is
    required as today.
  - `Usage` gains the line `       dcc-server --layouts <folder> [<layout>] [options]`.
- `IRailwayServer` gains:
  - `Task<LayoutsReply> LayoutsAsync(CancellationToken ct);`
  - `Task<LayoutInfo> CreateLayoutAsync(NewLayoutRequest request, CancellationToken ct);`, which throws
    `InvalidOperationException` with the server's message.
  - `Task<EditResult> SwitchLayoutAsync(string folder, CancellationToken ct);`

- [ ] **Step 1: Write the failing tests**

```csharp
// LayoutSwitchTests (two folders A and B under a temp root, both simulator layouts; B's turnout t1 at another address)
[Test] public async Task A_switch_loads_the_other_folder_and_replaces_the_service() {
    var replaced = 0; store.ServiceReplaced += (_, _) => replaced++;
    var r = await store.SwitchAsync(PathOf("B"), default);
    Assert.That(r.Applied, Is.True);
    Assert.That((store.Folder, replaced, store.Config.Turnouts.Single().Address), Is.EqualTo((PathOf("B"), 1, 22)));
}
[Test] public async Task A_target_that_fails_its_check_changes_nothing() { /* B's turnouts.json names an unknown
   connection: refused with that checker text; Folder, Version, Service unchanged; DiskDiverged false */ }
[Test] public async Task Every_loco_is_stopped_before_the_switch() { /* gp9 at speed 40 on A: the old simulator saw an
   emergency stop for 3204 before the service was stopped */ }
[Test] public async Task A_route_part_way_through_sends_nothing_more_after_the_switch() { /* A's route with three
   turnouts and RouteStepMs 300; switch after the first; neither A's nor B's simulator records a later turnout
   command for A's addresses */ }
[Test] public async Task Switching_to_the_loaded_folder_is_refused() { }
[Test] public async Task A_failed_start_of_the_new_layout_needs_a_restart_that_brings_the_old_one_back() { /* StartService
   seam throws once: RestartRequired; RestartAsync → Folder is A again */ }
[Test] public async Task Track_power_and_turnouts_are_not_touched_by_the_switch() { /* no PowerChanged off, no turnout
   command between the stop and B's own start-up set */ }
// LayoutFoldersTests
[Test] public void A_folder_with_only_a_rule_book_and_a_signal_system_is_a_layout_and_logs_is_not() { }
[Test] public void Names_are_sorted_ignoring_case_and_skip_dot_folders() { }
[TestCase("", "Give the layout a folder name")] [TestCase("a/b", …)] [TestCase(".hidden", …)] public void Name_problems(string n, string p) { }
[Test] public void A_copy_takes_every_file_and_the_new_name_keeps_the_header() { }
[Test] public void The_last_loaded_is_remembered_and_a_missing_one_is_forgotten() { }
// LayoutEndpointTests
[Test] public async Task The_list_says_which_is_current_and_which_fail_with_their_first_problem() { }
[Test] public async Task A_switch_sends_restarted_then_a_snapshot_with_the_new_layout() { /* WebSocket: restarted, then
   snapshot.layout == {folder:"B", name:"Layout B"} */ }
[Test] public async Task Without_a_root_the_list_has_one_and_create_and_switch_say_why_not() { }
[Test] public async Task A_new_layout_is_created_and_listed() { }
[Test] public async Task The_server_starts_on_the_last_loaded_layout() { /* switch to B, stop, start again with
   --layouts root and no name: snapshot.layout.folder == "B" */ }
// ServerOptionsTests
[Test] public void Layouts_root_makes_the_folder_optional_and_a_name() { }
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~LayoutSwitchTests|FullyQualifiedName~LayoutFoldersTests"`
Expected: FAIL (compile error).

- [ ] **Step 3: Implement**
  - Move the body of `RestartAsync` into `ReplaceAsync`. `RestartAsync` keeps its behaviour and its existing tests.
  - `Program.cs` resolves the starting folder (ruling 3) before `ServerHost.BuildAsync`. The log folder stays the
    parent of the folder loaded.
  - `ServerHost` registers `LayoutFolders?` and the plugin registry as singletons.

- [ ] **Step 4: Run every unit suite**

Run: `scripts/test.sh`
Expected: PASS. Every existing restart test passes unchanged.

- [ ] **Step 5: Commit**: `server: keep several layouts under a root and switch between them, stopping every loco first`

---

### Task 5: The roster list

**Files:**
- Create: `src/DCCRailway.Web/State/Roster.cs`, `src/DCCRailway.Web/Pages/Roster.razor`
- Modify: `TopBar.razor` (links: Status, Routes, Accessories, Roster, Connections, Settings; Connections and
  Settings point at pages that Tasks 7 and 9 add), `RailwayState.cs` (`Server`), `FakeControl.cs` (implements
  `IRailwayServer` with settable replies and recorded calls), `fascia.css`
- Test: `test/DCCRailway.Web.Test/RosterTests.cs` (new), `RosterPageTests.cs` (new), `ShellTests.cs` (the top bar)

**Interfaces:**
- `RailwayState.Server`: `IRailwayServer?` (`Control as IRailwayServer`).
- `public enum RosterSort { Name, Road, Address, Id }`
- `public static class Roster`:
  - `IReadOnlyList<LocoConfig> Query(ConfigSnapshot c, string? search, string? tag, string? status, RosterSort sort)`.
  - Search, after trimming:
    - is case-insensitive, and every word must match one of: id, name, road, number, owner, era, status, a tag,
      a function label, or the address as digits.
  - `tag` matches a tag ignoring case. `status` matches exactly, ignoring case.
  - Sort:
    - `Name`: by name, else id, natural.
    - `Road`: by road, then number, natural.
    - `Address`: numeric.
    - `Id`: natural (`Board.CompareNatural`).
    - Ties fall back to id.
  - `IReadOnlyList<string> Tags(ConfigSnapshot c)` and `IReadOnlyList<string> Statuses(ConfigSnapshot c)`:
    distinct ignoring case, first spelling met, sorted natural.
- `Roster.razor` (`/roster`):
  - Search box, a Tag drop-down ("All tags"), a Status drop-down ("Any status"), a Sort drop-down, and
    "Add a loco" (`/add/locos?return=…`).
  - All of these live in the address.
  - A `RadzenDataGrid` with `AllowVirtualization`. Columns:
    - Loco: the id, with the name below.
    - Road and number.
    - Address: the number, plus `long` when long.
    - Tags, as text chips.
    - Status.
  - A row's id links to `/roster/{escaped id}?return=…`.
  - The page re-reads on a config wake only.
  - With no loco: "No locos yet. Add a loco to start the roster."
  - With nothing matching: "No loco matches."

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Every_word_must_match_some_field() { /* "cn 4204" finds gp9 (road CN, number 4204); "cn switcher" finds none */ }
[Test] public void A_tag_and_a_status_narrow_ignoring_case() { }
[Test] public void Sort_by_road_then_number_naturally() { /* CN 900 before CN 4204 */ }
[Test] public void Sort_by_address_is_numeric() { }
[Test] public void Tags_are_listed_once_with_the_first_spelling() { }
// page
[Test] public void The_roster_lists_the_demo_locos_with_road_and_number() { }
[Test] public void Typing_in_search_puts_q_in_the_address() { }
[Test] public void A_two_thousand_loco_roster_renders_only_what_is_in_view() { /* FakeControl with 2,000 locos: fewer
   than 100 rows in the markup */ }
[Test] public void An_empty_roster_says_how_to_start() { }
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~RosterTests|FullyQualifiedName~RosterPageTests"`
Expected: FAIL.

- [ ] **Step 3: Implement** as the Interfaces say.

- [ ] **Step 4: Run the Web suite and the end-to-end suite**

Run: `dotnet test test/DCCRailway.Web.Test && scripts/test.sh --e2e`
Expected: PASS. The navigation change is covered by the existing end-to-end tests.

- [ ] **Step 5: Commit**: `web: the roster lists locos with search, tag, status and sort`

---

### Task 6: A loco's page, with functions, tags and picture

**Files:**
- Create: `LocoFields.razor`, `TagEditor.razor`, `FunctionRows.razor`, `LocoPicture.razor` (all in `Editing/`),
  `Pages/LocoItem.razor`
- Modify: `ItemEditor.cs`, `ItemForm.cs`, `IRailwayServer.cs`, `RailwayApiClient.cs`, `FakeControl.cs`
- Test: `test/DCCRailway.Web.Test/LocoFormTests.cs` (new), `ItemEditorTests.cs`

**Interfaces:**
- `ItemEditor<T>` and `ItemForm<T>` gain optional constructor parameters:
  - `Func<T, T>? compareAs = null`: applied to both sides wherever the editor compares the item as opened with the
    config, for "changed elsewhere".
  - `Func<ConfigSnapshot, T, T>? beforeSave = null`: applied to the cleaned item just before the edits are built.
  - The defaults change nothing for 1B's forms.
- The loco form passes `compareAs: l => l with { Image = null }` and
  `beforeSave: (now, l) => l with { Image = <the image of the original id in now, else null> }` (ruling 11).
- `IRailwayServer` gains:
  - `Task<byte[]?> LocoImageAsync(string loco, CancellationToken ct)`: null on 404.
  - `Task<LocoImageReply> SetLocoImageAsync(string loco, byte[] bytes, string contentType, CancellationToken ct)`.
  - `Task<LocoImageReply> RemoveLocoImageAsync(string loco, CancellationToken ct)`.
  - Both writes throw `InvalidOperationException` carrying the server's message.
- `LocoItem.razor` is `/roster/{Id}` and `/add/locos`, an `ItemPage` like `AccessoryItem`. Its fields, in order:
  1. Id.
  2. Name.
  3. Road; Number.
  4. Address. "Use a long address" shows only below 128 and is cleared when the address reaches 128.
  5. Connection: a drop-down of the config's connections, with a first choice
     "Default (<defaultThrottleConnection or none>)" that stores null.
  6. Owner; Era.
  7. Status: a text box with suggestions, which are the layout's statuses plus "In service", "In the shop" and
     "Stored".
  8. Tags (`TagEditor`).
  9. Functions (`FunctionRows`).
  10. Note.
- `TagEditor`:
  - Each tag is a chip with a "Remove tag <tag>" button.
  - A text box labelled "Add a tag", with an Add button and Enter. A tag already there, ignoring case, is not
    added again.
- `FunctionRows`:
  - One row per function: Number (0–28), Label, "Hold to use (momentary)".
  - "Remove function <n>" per row, and "Add a function" (the next free number).
  - Rows are kept in number order.
- `LocoPicture`: shown only for a saved loco.
  - It shows the picture, or "No picture".
  - "Choose a picture" is an `InputFile` (accept png, jpeg, gif and webp).
  - A file over 5 MB is refused in the browser with the server's text: `a picture must be 5 MB or less`.
  - Upload happens at once, apart from Save. While it runs the page says "Uploading…".
  - "Remove picture".
  - A failure shows the server's message in full.
  - On a new loco it says "Save the loco first to add a picture."

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public async Task Saving_sends_the_fields_and_keeps_the_note() { /* FakeControl.Config demo; change name and add
   tag "diesel": one Update(locos,"gp9") whose JSON has tags ["diesel"], the note unchanged */ }
[Test] public void A_picture_uploaded_elsewhere_is_not_changed_elsewhere_and_save_keeps_it() { /* open gp9; another
   snapshot sets gp9.image; no "changed elsewhere" notice; Save sends image = the new path */ }
[Test] public void A_name_changed_elsewhere_is_still_reported() { }
[Test] public void The_long_address_box_shows_only_below_128() { }
[Test] public void A_tag_already_there_is_not_added_twice() { }
[Test] public void Functions_stay_in_number_order_and_add_takes_the_next_free_number() { }
[Test] public async Task A_too_big_picture_is_refused_before_upload() { /* no SetLocoImageAsync call */ }
[Test] public async Task A_refused_upload_shows_the_servers_message() { }
[Test] public void A_new_loco_says_to_save_before_adding_a_picture() { }
[Test] public async Task A_checker_refusal_shows_in_full() { /* duplicate function label */ }
```

In `ItemEditorTests`, add:
- `compareAs_hides_a_difference_it_removes`
- `beforeSave_is_applied_to_the_item_sent`

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~LocoFormTests|FullyQualifiedName~ItemEditorTests"`
Expected: FAIL.

- [ ] **Step 3: Implement** as the Interfaces say. The page reuses `EditFrame` and `ItemPage` unchanged.

- [ ] **Step 4: Run the Web suite and the end-to-end suite**

Run: `dotnet test test/DCCRailway.Web.Test && scripts/test.sh --e2e`
Expected: PASS.

- [ ] **Step 5: Commit**: `web: a loco's page edits its roster fields, functions and tags, and takes a picture`

---

### Task 7: Connections: the list, the form, the test and the practice connection

**Files:**
- Create: `Editing/ConnectionFields.razor`, `Editing/ConnectionTest.razor`, `Pages/Connections.razor`,
  `Pages/ConnectionItem.razor`
- Modify: `Edits.cs` (`UsesOf` for connections), `FakeControl.cs`, `fascia.css`
- Test: `test/DCCRailway.Web.Test/ConnectionFormTests.cs`, `ConnectionsPageTests.cs` (new), `EditsTests.cs`

**Interfaces:**
- `Edits.UsesOf(c, ConfigKind.Connections, id)`, in config order:
  - `loco <id>`, `turnout <id>`, `light <id>`, `sensor <id>`, `signal <id> (head <name>)`
  - and `the default throttle connection`.
- `Connections.razor` (`/connections`) has three parts.
- **Connections:** one card per connection.
  - It shows the id, plugin, adapter and port, a `ConnectionChip`, the power, and the reason when not connected.
  - Edit (`/connections/{id}?return=…`) and "Test".
  - A simulator connection also has the "Practice (simulator): moves nothing real" label and the
    "Drop the link for practice" button (ruling 14).
- **"Add a connection"** (`/add/connections`) and **"Add a practice connection"**.
  - "Add a practice connection" sends `Add(Connections, {id, plugin:"Simulator"})`.
  - It disables itself while the add is out.
- **The live log:** from Task 8. This task leaves a placeholder heading "Log".
- `ConnectionItem.razor` (`/connections/{Id}`, `/add/connections`), an `ItemPage`. Its fields:
  1. Id.
  2. Kind of system: a drop-down of `PluginsAsync` names.
  3. Adapter: a drop-down of the plugin's `Adapters`, shown only when it has some.
  4. Port: a drop-down of `SerialPortsAsync` plus "Other…", which shows a text box. Beside it,
     "Look for ports again".
  5. Speed (baud), default 9600, shown with an adapter.
  6. Answer time (ms), default 2000, shown with an adapter.
  7. Pollers: rows of Type (AIU), Cab, Every (ms); "Add a poller", "Remove poller <n>".
  8. Options: rows of Name and Value; "Add an option", "Remove option <name>".
  9. Note.
- `stopOnDisconnect` is kept, not shown (ruling 13).
- `ConnectionTest`:
  - A "Test these settings" button that sends the form's current item, unsaved.
  - While it runs: "Testing…".
  - The reply's message is shown with a word: "Works" or "Does not work". It is never colour alone.
  - A failure of the call itself shows its message.
- A port list that fails to load leaves the text box and says "Ports could not be read: <message>".

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void A_new_connection_offers_the_plugins_and_shows_adapters_only_for_one_that_has_them() { }
[Test] public void Choosing_other_port_shows_a_text_box_and_saves_what_is_typed() { }
[Test] public async Task Test_these_settings_sends_the_unsaved_form_and_shows_the_answer_in_words() {
    fake.TestReply = new ConnectionTestReply(false, "Could not connect: port busy", null);
    /* type a port, click Test these settings: fake.Tested.Single().Adapter!.Port == typed;
       markup contains "Does not work" and "Could not connect: port busy" */ }
[Test] public async Task Saving_keeps_stop_on_disconnect_and_options_it_does_not_show() { }
[Test] public void Removing_a_used_connection_lists_who_uses_it() { /* "sim": loco gp9, turnout t1, …, the default throttle connection */ }
[Test] public async Task Add_a_practice_connection_takes_the_first_free_practice_id() { /* practice exists → practice-2 */ }
[Test] public void A_simulator_card_says_it_moves_nothing_real_and_offers_drop_the_link() { }
[Test] public void The_card_shows_the_state_in_words_and_the_reason() { }
[Test] public void A_port_list_that_fails_leaves_the_text_box_and_says_why() { }
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~Connection"`
Expected: FAIL.

- [ ] **Step 3: Implement** as the Interfaces say.

- [ ] **Step 4: Run the Web suite and the end-to-end suite**

Run: `dotnet test test/DCCRailway.Web.Test && scripts/test.sh --e2e`
Expected: PASS.

- [ ] **Step 5: Commit**: `web: connections can be listed, added, edited, tested and practised on`

---

### Task 8: The live log

**Files:**
- Create: `src/DCCRailway.Web/State/LogLines.cs`, `src/DCCRailway.Web/Components/EventLog.razor`
- Modify: `RailwayState.cs` (`WatchEvents`), `Connections.razor` (the Log section), `FakeControl.cs` (history)
- Test: `test/DCCRailway.Web.Test/LogLinesTests.cs`, `EventLogTests.cs` (new)

**Interfaces:**
- `RailwayState.WatchEvents(Action changed)`: `IDisposable`. It is called once for every event `Deliver` sees, of
  every kind, including `CommandFailed`, restarts and a lost or regained link.
- `public sealed record LogLine(long Seq, DateTimeOffset At, string? Connection, string What, string? Cause);`
- `public static LogLine LogLines.Describe(long seq, RailwayEvent e, ConfigSnapshot c)`:
  - **What**, in plain words, using names where the config has them (`Chips.Label`):
    - `Turnout t1 Main 1 thrown` / `… normal` / `… not known`
    - `Light l1 on`
    - `Sensor <connection>:<number> active` / `… clear`
    - `Block A occupied` / `… clear` / `… not known`
    - `Signal before-A shows Clear` (`held` added when held)
    - `Route A-to-B set` / `… setting` / `… not set`
    - `Loco gp9 speed 40 forward`
    - `Power on` / `Power off` (with the connection)
    - `Connection sim connected` / `… lost: <reason>`
    - `Command failed: <command>: <error>`
    - `The layout's config changed`
    - Any other event: its type name.
  - **Cause:**
    - `by route A-to-B`
    - `by the web app` / `by <id>` / `by a client` (with no id)
    - `at start-up`
    - `from the layout` (hardware)
    - otherwise null.
- `EventLog` (`[Parameter] string? Connection`):
  - On first render it reads `EventHistoryAsync(null, 200)`. On each `WatchEvents` wake it reads
    `EventHistoryAsync(<last seq>, 500)`, with at most one read out at a time and one more queued.
  - It keeps the newest 500 lines, newest first, and never shows a seq twice.
  - `Missed` adds the line "Some events were missed while the log was away".
  - "Pause" stops reading and becomes "Carry on", which reads from the last seq.
  - It filters to `Connection` when given. A "Show" drop-down offers "Everything" and each connection, and sets
    `?log=`.
  - Each line shows its time (`HH:mm:ss`), the connection, what happened and the cause.
  - The list is a `<ol aria-live="off">`, so a screen reader is not flooded.
  - A failed read says "The log could not be read: <message>" and tries again on the next wake.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void A_turnout_set_by_a_route_reads_in_words() =>
    Assert.That(LogLines.Describe(7, new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Command)
        { Cause = new EventCause("route", "A-to-B") }, Demo), Has.Property("What").EqualTo("Turnout t1 thrown")
        .And.Property("Cause").EqualTo("by route A-to-B"));
[Test] public void A_sensor_from_the_layout_says_so() { }
[Test] public void A_client_without_an_id_is_a_client() { }
// EventLog
[Test] public async Task It_starts_with_the_latest_history_and_adds_new_events_without_repeats() { /* history seq 1-3;
   wake twice while the fake answers since=3 with 4,5: lines 5,4,3,2,1 */ }
[Test] public async Task Missed_events_are_said() { }
[Test] public async Task Pause_stops_reading_and_carry_on_catches_up() { }
[Test] public async Task Choosing_a_connection_narrows_the_lines_and_the_address() { }
[Test] public async Task A_failed_read_says_so_and_the_next_wake_tries_again() { }
[Test] public async Task Only_500_lines_are_kept() { }
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~LogLinesTests|FullyQualifiedName~EventLogTests"`
Expected: FAIL.

- [ ] **Step 3: Implement** as the Interfaces say.

- [ ] **Step 4: Run the Web suite and the end-to-end suite**

Run: `dotnet test test/DCCRailway.Web.Test && scripts/test.sh --e2e`
Expected: PASS.

- [ ] **Step 5: Commit**: `web: the Connections page shows a live log of what happened and why`

---

### Task 9: Settings

**Files:**
- Create: `src/DCCRailway.Web/Pages/Settings.razor`
- Test: `test/DCCRailway.Web.Test/SettingsPageTests.cs` (new)

**Interfaces:**
- `/settings` has these fields:
  - "Layout name".
  - "Default connection for locos": a drop-down of connections plus "None".
  - "Pause between turnouts when a route is set (ms)", from 0. The checker judges the upper end.
  - "Server port (used from the next server start)": blank for the default.
- Save sends one `ConfigEdit.SetSettings(item)` through `EditAsync`. The item is built from the current settings,
  with only these four fields changed.
- It follows 1B's rules for a change elsewhere: a notice and "Load the new version". The checker's messages are
  shown in full. Save is disabled while the link is lost, with the reason beside it.
- "Saved." is shown only after the edit is applied.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public async Task Saving_sends_one_set_settings_with_the_four_fields() { }
[Test] public async Task A_refused_save_shows_the_checker_message_in_full() { /* routeStepMs -1 */ }
[Test] public void A_change_elsewhere_is_reported_and_can_be_loaded() { }
[Test] public void Save_is_disabled_while_the_link_is_lost_and_says_why() { }
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~SettingsPageTests`
Expected: FAIL.

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run the Web suite and the end-to-end suite**

Run: `dotnet test test/DCCRailway.Web.Test && scripts/test.sh --e2e`
Expected: PASS.

- [ ] **Step 5: Commit**: `web: the layout's settings can be changed from the browser`

---

### Task 10: Layouts: the list, a new layout, and switching

**Files:**
- Create: `src/DCCRailway.Web/Pages/Layouts.razor`
- Modify: `TopBar.razor` (the layout's name is a link to `/layouts`, showing `Layout.Name ?? Layout.Folder` from
  the snapshot, falling back to `Config.Name`), `FakeControl.cs`, `fascia.css`
- Test: `test/DCCRailway.Web.Test/LayoutsPageTests.cs` (new), `ShellTests.cs` (the top bar)

**Interfaces:**
- `/layouts` lists `LayoutsAsync()`. One row per layout:
  - Its name (or its folder) and the folder.
  - "Last saved <d MMM yyyy HH:mm>", or "Never saved".
  - "Loaded now", or a "Switch to <name>" button.
  - A layout that fails shows "Has a problem: <problem>" and no Switch button.
- Switch:
  - Opens a `ConfirmBar` with:
    `Switching stops every train and loads '<name>'. Track power stays as it is. Turnouts move only as '<name>' sets them at start.`
    and the buttons "Switch" and "Keep this layout".
  - "Switch" calls `SwitchLayoutAsync`. While it runs: "Switching…".
  - A refusal shows every message in full.
  - On success nothing more is done: the `restarted` event brings the new snapshot, and the page re-reads the
    list on that wake.
- "New layout": a folder name, a layout name, and "Start from": "Empty" or "A copy of <each layout>".
  - Create calls `CreateLayoutAsync` and shows the server's message on refusal.
  - The new layout is added to the list; switching to it is a separate step.
- Without a root (`CanSwitch` false):
  - The list shows the one layout and the text "This server keeps one layout. Start it with --layouts <folder> to
    keep several."
  - "New layout" is not shown.
- Every open browser follows a switch: the top bar's name changes when the new snapshot arrives.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void The_list_marks_the_loaded_layout_and_a_failing_one_has_no_switch() { }
[Test] public async Task Switch_asks_first_and_says_trains_stop() { /* the confirm text exactly as above */ }
[Test] public async Task A_refused_switch_shows_every_message() { }
[Test] public async Task A_new_layout_as_a_copy_sends_copy_of() { }
[Test] public async Task A_refused_create_shows_the_servers_message() { }
[Test] public void A_server_with_one_layout_says_how_to_keep_several() { }
[Test] public void The_top_bar_shows_the_layout_name_and_follows_a_new_snapshot() { }
```

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~LayoutsPageTests|FullyQualifiedName~ShellTests"`
Expected: FAIL.

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run the Web suite and the end-to-end suite**

Run: `dotnet test test/DCCRailway.Web.Test && scripts/test.sh --e2e`
Expected: PASS.

- [ ] **Step 5: Commit**: `web: the layouts page makes a new layout and switches to another`

---

### Task 11: End to end, Phase 1's "Ends with", and the README

**Files:**
- Modify: `test/DCCRailway.Web.E2E/ServerProcess.cs` (an option to start with `--layouts <root> [<folder>]`),
  `Forms.cs` (helpers as needed), `README.md`
- Create: `test/DCCRailway.Web.E2E/LayoutTests.cs`, `RosterTests.cs`, `ConnectionsTests.cs`
- Test: those files

**Interfaces:**
- `ServerProcess.StartAsync(…, string? layoutsRoot = null, string? layout = null)`.

- [ ] **Step 1: Write the end-to-end tests**

```csharp
// LayoutTests — Phase 1's "Ends with"
[Test] public async Task The_demo_is_rebuilt_in_the_browser_from_its_rule_book_and_signal_system() {
    /* A root holding "demo" (a copy of samples/layout-demo) and "rebuild", which holds only signal-systems.json and
       rules/demo.rules. Start on "demo". In the browser:
       1. /layouts: switch to "rebuild", confirming. The top bar then shows "rebuild".
       2. /settings: the layout's name as the demo has it (none), route step 400.
       3. /connections: add "sim" and "simB" with the Simulator plugin through the form. Each shows "connected".
       4. /add/locos: gp9 and switcher with every field and function of samples/layout-demo/locos.json.
       5. Accessories and routes as AccessoriesTests does it (reuse its steps through Forms helpers).
       Then each kind's GET /api/<kind> equals the sample's file (sorted keys, ApiJson.Options), and
       railway.json's routeStepMs is 400. */ }
[Test] public async Task A_switch_in_one_browser_is_followed_by_another() { /* two pages; page A switches; page B's
   top bar shows the new name within 5 s with no reload */ }
[Test] public async Task A_layout_that_fails_cannot_be_switched_to_and_says_why() { }
// RosterTests
[Test] public async Task A_picture_uploaded_on_the_loco_page_shows_after_a_reload() { }
[Test] public async Task Search_and_tag_narrow_the_roster() { }
// ConnectionsTests
[Test] public async Task Testing_a_simulator_says_it_works() { }
[Test] public async Task Throwing_a_turnout_shows_in_the_log_with_the_web_app_as_cause() { /* "Turnout t1 thrown" and
   "by the web app" */ }
[Test] public async Task Dropping_a_practice_link_shows_lost_then_connected() { }
[Test] public async Task On_a_phone_every_new_page_fits_and_every_control_is_44_px_tall() { /* 390 px: /roster,
   /roster/gp9, /add/locos, /connections, /connections/sim, /add/connections, /settings, /layouts —
   Forms.AssertFitsAPhoneAsync on each */ }
```

- [ ] **Step 2: Run them**

Run: `scripts/test.sh --e2e`
Expected: the new tests PASS three runs in a row. A failure here is a defect in an earlier task; fix it in the
code, not in the test.

- [ ] **Step 3: README.** Add a "Roster, connections, settings and layouts" subsection under "Web app". Also:
  - Document `--layouts` with an example root layout, the `.last-layout` file, and what a switch does and does
    not do.
  - In the API table, add the new routes and an example reply for `GET /api/layouts` and
    `GET /api/events/history?limit=2`, both taken from a running server.

- [ ] **Step 4: Run every suite**

Run: `scripts/test.sh && scripts/test.sh --e2e`
Expected: PASS.

- [ ] **Step 5: Commit**: `web: end-to-end tests rebuild the demo from its rule book and signal system, and the README`
