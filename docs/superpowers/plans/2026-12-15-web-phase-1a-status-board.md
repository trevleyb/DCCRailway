# Web app Phase 1A — Names, areas and the Status board Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every accessory can carry a plain name and an area, the checker's messages say which item they are about,
and the Status page becomes a board of the whole layout grouped by area, with a filter, a search and an "only what
needs attention" view.

**Architecture:**
- **Back end:** optional `name` and `area` on turnouts, lights, sensors, blocks and signals (routes already have
  `name`; they gain `area`, `group`, `from` and `to`). They are plain config fields: they load, save, edit, check and
  travel in the snapshot like every other field. The checker records each error with the kind and id it is about, and
  every reply that carries checker errors carries those details beside the unchanged text.
- **Front end:** small chips per kind (turnout exists; light, route, block, signal, connection and a moving-loco row are
  new), each watching only its own item through `RailwayState.Watch(StateKey)`. A pure `Board` helper groups, sorts,
  searches and picks "needs attention", so the rules are unit-tested without rendering. The Status page puts the
  sections together.

**Tech Stack:** C#/.NET 11 (SDK 11.0.100), Blazor WebAssembly, Radzen.Blazor 13.7.0, NUnit 4.2.2, bUnit 2.15.2,
Microsoft.Playwright.NUnit (installed Chrome).

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md` (Phase 1, the back-end tables, Anti-goals,
Constraints). The look of every screen is in the concept canvas "DCCRailway web app concept"; where this plan
describes a layout, the words here are what binds.

**Builds on:** branch `web-phase-0` (the Phase 0 plan, `docs/superpowers/plans/2026-12-14-web-phase-0-foundations.md`).
Start a new branch `web-phase-1a` from the tip of `web-phase-0`; if Phase 0 has been merged by then, start it from
`main`.

## Phase 1 in three plans

Phase 1 is too big for one plan: it touches six back-end areas and seven screens. It is split so each part ends in
something to run.

| Plan | Back end | Front end | Ends with |
|---|---|---|---|
| **1A (this plan)** | `name`, `area`; route `group`, `from`, `to`; `kind` and `id` on checker errors | Navigation; `AreaFilter`; the Status board with every kind, "only what needs attention", reset all turnouts | The demo layout's board grouped by area, live, on a phone and a desktop |
| **1B** | none expected | Accessories: turnouts, lights, signals, blocks, sensors with area filter, search, add, add a range, edit, rename, remove; the `why` panel. Routes: list, yard-ladder grid, set, steps editor | Every accessory and route of the demo defined from the browser |
| **1C** | loco `tags`, `owner`, `era`, `status`; event history and causes; serial port list and connection test; loco image upload; layouts root and switching; layout folder and name in the snapshot | Roster, Connections (test, live log, practice layout), Settings, the layout switcher | Phase 1's "Ends with": the demo rebuilt from a folder holding only its rule book and signal system |

Plans 1B and 1C are written when 1A is done, so they start from the code as it then is.

## Global Constraints

- **One API:** the web app uses only the public REST API and event stream; it has no private door into `RailwayService`.
- **The screen never shows a state the server has not reported.** A tapped item shows "changing" until its event
  arrives. Unknown is shown as unknown, never as the last guess. While the link is lost every state is not known.
- **The checker is the single judge of a valid config.** No edit path skips it; its message is shown in full.
- **Edits never move hardware.** A new field is config only.
- **Colour is never the only signal of state.** Every state also has a word.
- **The BINDING concurrency rule:** handlers only enqueue; nothing calls a connection or awaits under a service or
  engine lock; server and WebSocket code take no railway lock.
- **Look:** light "panel fascia" look, Barlow and Barlow Semi Condensed; thrown is a blue tint, not known is amber;
  touch targets at least 44 px; text at least 13 px; sentence case; nothing overflows at 390 px wide.
- **Big layouts:** every list is grouped by area, searchable and compact; nothing assumes a dozen items. One item's
  event re-renders that item's chip, not the board.
- **Wire compatibility:** new fields are optional and additive; existing fields keep their names, types and meaning.
  `dcc` and existing configs keep working unchanged.
- **Free to give away:** no paid component, font or theme.
- **Simulator first:** everything works against `dcc-server` running `samples/layout-demo`; tests need no hardware.

## Review Focus

1. **Ids with numbers sort as a person expects:** `t2` before `t10`, `132` before `1001`. (Task 4 test.)
2. **Areas typed slightly differently are one area:** "Chelsea Yard", "chelsea yard" and "Chelsea Yard " group
   together, shown with the first spelling met in config order; an item with no area is in "No area", listed last.
   (Task 4 test.)
3. **The config changes while the board is open** (an item added, renamed, removed, or given an area by another
   browser or `dcc`): the board follows at once with no reload, and a chip for a removed item disappears instead of
   throwing. (Task 6 test.)
4. **A layout of several hundred items on a phone:** no horizontal overflow at 390 px; one turnout event re-renders one
   chip. (Task 6 bUnit render-count test and Task 7 end-to-end width test with a generated 300-turnout layout.)
5. **The link is lost while "only what needs attention" is on:** every item is then not known, so every item shows,
   each saying "not known", and the board does not jump about when the link returns. (Task 6 test.)

## File structure

| File | Responsibility |
|---|---|
| `src/DCCRailway.Api/Service/Config/RailwayConfig.cs` | `Name`, `Area` on the accessory records; `Area`, `Group`, `From`, `To` on `RouteConfig` |
| `src/DCCRailway.Api/Service/Config/ConfigMessage.cs` (new) | `ConfigMessage(string Text, string? Kind, string? Id)` |
| `src/DCCRailway.Api/Service/Config/EditResult.cs`, `ConfigCheck.cs`, `Api/CommandBodies.cs` | `ErrorItems` beside `Errors` |
| `src/DCCRailway.Service/Config/ConfigValidator.cs` | records kind and id with each error; the blank-field rule |
| `src/DCCRailway.Client/RailwayApiClient.cs` | reads `errorItems` into `EditResult` |
| `src/DCCRailway.Web/State/Board.cs` (new) | pure grouping, sorting, search and attention rules |
| `src/DCCRailway.Web/Components/AreaFilter.razor`, `SearchBox.razor`, `ConfirmBar.razor` (new) | shared controls |
| `src/DCCRailway.Web/Components/LightChip.razor`, `RouteChip.razor`, `BlockChip.razor`, `SignalChip.razor`, `ConnectionChip.razor`, `MovingLoco.razor` (new) | one item each, watching only that item |
| `src/DCCRailway.Web/Pages/Status.razor` | the board |
| `src/DCCRailway.Web/Shell/TopBar.razor` | navigation |
| `samples/layout-demo/*.json` | names and areas, so the demo shows grouping |

---

### Task 1: Phase 0 loose ends

The Phase 0 re-review parked four small items. They are server and script fixes, done first so nothing else waits on
them.

**Files:**
- Modify: `src/DCCRailway.Server/WebFiles.cs` (`IsAsset`), `src/DCCRailway.Server/Program.cs` (bind failure),
  `scripts/server.sh` (port read), `README.md` ("Server and API" bullet about `index.html`)
- Test: `test/DCCRailway.Server.Test/StaticFileTests.cs`, `test/DCCRailway.Server.Test/HostTests.cs`

**Interfaces:** none new.

- [ ] **Step 1: Write the failing tests**

```csharp
[TestCase("/turnouts/GP38.323")]   // .323 is in the content-type map
[TestCase("/locos/4472.c")]
[TestCase("/locos/GP38.2")]
public async Task A_page_address_ending_in_an_unusual_extension_gets_the_app(string path) {
    var reply = await _client.GetAsync(path);
    Assert.That(reply.StatusCode, Is.EqualTo(HttpStatusCode.OK));
    Assert.That(reply.Content.Headers.ContentType?.MediaType, Is.EqualTo("text/html"));
}

[TestCase("/missing.js")] [TestCase("/missing.css")] [TestCase("/favicon.ico")] [TestCase("/x/missing.woff2")]
public async Task A_missing_web_asset_is_404(string path) =>
    Assert.That((await _client.GetAsync(path)).StatusCode, Is.EqualTo(HttpStatusCode.NotFound));

[Test]
public void A_port_in_use_is_reported_once() { /* start a second host on a port the test holds; capture stdout and
   stderr together; assert the line naming the port appears exactly once and no stack trace appears */ }
```

- [ ] **Step 2: Run them and see the first and third fail**

Run: `dotnet test test/DCCRailway.Server.Test --filter "FullyQualifiedName~StaticFileTests|FullyQualifiedName~HostTests"`
Expected: FAIL on `GP38.323`, `4472.c` and the once-only line.

- [ ] **Step 3: Fix**
  - `WebFiles.IsAsset`: a 404 only under `/_framework/`, `/_content/`, or for these extensions:
    `.js .mjs .css .wasm .dll .pdb .dat .blat .webcil .json .map .ico .png .jpg .jpeg .gif .svg .webp .woff .woff2 .ttf
    .otf .txt .br .gz .html .webmanifest`. Everything else falls back to the app.
  - `Program.cs`: the bind-failure line goes to the console once (keep it in the log file).
  - `scripts/server.sh`: read `"port"` from `railway.json` with newlines removed first, so a one-line file works
    (`tr -d '\n\r' < file | grep -o '"port"[[:space:]]*:[[:space:]]*[0-9]*' | grep -o '[0-9]*$'`).
  - README: the bullet says page addresses get `index.html`, and missing web assets (the extensions above,
    `/_framework/`, `/_content/`) get 404.

- [ ] **Step 4: Run the server tests and `bash -n scripts/server.sh`**

Expected: PASS, no syntax error.

- [ ] **Step 5: Commit** — `server: page addresses with dots get the app, and a bind failure is said once`

---

### Task 2: `name` and `area` on accessories; `area`, `group`, `from` and `to` on routes

**Files:**
- Modify: `src/DCCRailway.Api/Service/Config/RailwayConfig.cs`, `src/DCCRailway.Service/Config/ConfigValidator.cs`,
  `samples/layout-demo/{turnouts,lights,sensors,blocks,signals,routes}.json`, `README.md` (config reference)
- Test: `test/DCCRailway.Service.Test/NamesAndAreasTests.cs` (new), `test/DCCRailway.Server.Test/OpenApiTests.cs`

**Interfaces:**
- Produces: on `AddressedConfig` (so turnouts and lights), `SensorConfig`, `BlockConfig`, `MastConfig`:
  `public string? Name { get; init; }` and `public string? Area { get; init; }`. On `RouteConfig` (which has `Name`):
  `Area`, `Group`, `From`, `To`, all `string?`. JSON names `name`, `area`, `group`, `from`, `to`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Names_and_areas_round_trip_through_a_folder() {
    // write a folder whose turnouts.json has { "id":"132", ..., "name":"Track 3 West", "area":"Chelsea Yard" },
    // and one item of each other kind with a name and an area; load, save to a new folder, load again
    Assert.That(loaded.Turnouts.Single().Name, Is.EqualTo("Track 3 West"));
    Assert.That(loaded.Turnouts.Single().Area, Is.EqualTo("Chelsea Yard"));
    // same for lights, sensors, blocks, signals; routes also Group "Chelsea Yard ladder", From "Main", To "Track 3"
}
[Test] public void Names_and_areas_round_trip_through_a_single_file_config() { /* as above via the single-file form */ }
[Test] public void An_item_without_them_saves_without_them() { /* saved JSON has no "name"/"area" keys */ }
[TestCase("name")] [TestCase("area")]
public void A_blank_name_or_area_is_refused(string field) {
    // turnout '132' with field = "  "
    Assert.That(result.Errors, Has.Member($"turnout '132': {field} must not be blank; leave it out instead"));
}
[Test] public void An_edit_can_set_and_clear_an_area() { /* Update with area, then Update without: snapshot follows */ }
[Test] public void Setting_an_area_moves_no_hardware() { /* simulator connection records no command for the edit */ }
```

In `OpenApiTests`: the `TurnoutConfig`, `RouteConfig` and `MastConfig` schemas list the new properties.

- [ ] **Step 2: Run and see them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~NamesAndAreasTests`
Expected: FAIL (compile error: no `Area`).

- [ ] **Step 3: Implement.** Add the properties; the blank rule in `ConfigValidator` for each field on each kind
  (`route '…': group must not be blank; leave it out instead`, and so on). The loader's allowed-key lists, if any kind
  has one, gain the new keys. Give the demo's items names and areas: turnouts `t1` "Main crossover" and `t2` "Yard
  entry"; the five blocks and their sensors, the signals, lights and routes split between areas "Main line" and
  "Yard" in the way the demo's comment describes them.

- [ ] **Step 4: Run the Service and Server suites**

Run: `dotnet test test/DCCRailway.Service.Test && dotnet test test/DCCRailway.Server.Test`
Expected: PASS; existing counts unchanged plus the new tests.

- [ ] **Step 5: Commit** — `config: name and area on accessories, and area, group, from and to on routes`

---

### Task 3: Checker errors say which item they are about

**Files:**
- Create: `src/DCCRailway.Api/Service/Config/ConfigMessage.cs`
- Modify: `EditResult.cs`, `ConfigCheck.cs`, `Api/CommandBodies.cs` (`ApiProblem`), `ConfigValidator.cs` and wherever
  else a refusal is built (`ConfigStore`, `ConfigEdit`), `src/DCCRailway.Client/RailwayApiClient.cs`
- Test: `test/DCCRailway.Service.Test/ConfigMessageTests.cs` (new), `test/DCCRailway.Server.Test/EditErrorTests.cs`
  (new), client test beside the existing client tests in `test/DCCRailway.Server.Test/RemoteShellTests.cs`

**Interfaces:**
- Produces: `public sealed record ConfigMessage(string Text, string? Kind, string? Id);` — `Kind` is the kind's name as
  it appears in `/api/{kind}` (`ApiJson.KindPath(kind)`), or `railway` for a message about the settings; `Id` is the
  item's id. Either may be null: a duplicate id names no kind, a settings message names no id, and a message about no
  single item has neither.
- `EditResult` gains `public IReadOnlyList<ConfigMessage> ErrorItems { get; init; } = [];`
- `ConfigCheck` gains `IReadOnlyList<ConfigMessage> ErrorItems` (defaulted, at the end, so existing constructions
  compile).
- `ApiProblem` gains `IReadOnlyList<ConfigMessage>? ErrorItems = null` (JSON `errorItems`).
- `Errors` stays exactly as it is: the same strings in the same order. `ErrorItems[i].Text == Errors[i]` for every i.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Each_error_carries_its_kind_and_id() {
    // a config with: turnout '132' on an unknown connection; route 'r1' naming an unknown turnout; a duplicate id 'x'
    // used by a light and a sensor; routeStepMs -1
    Assert.That(check.ErrorItems.Select(m => m.Text), Is.EqualTo(check.Errors));
    Assert.That(check.ErrorItems, Has.Some.EqualTo(new ConfigMessage("turnout '132': unknown connection 'nope'", "turnouts", "132")));
    Assert.That(check.ErrorItems, Has.Some.Matches<ConfigMessage>(m => m.Kind == "routes" && m.Id == "r1"));
    Assert.That(check.ErrorItems, Has.Some.Matches<ConfigMessage>(m => m.Text.StartsWith("railway:") && m.Kind == "railway" && m.Id is null));
    Assert.That(check.ErrorItems, Has.Some.Matches<ConfigMessage>(m => m.Text == "duplicate id 'x'" && m.Kind is null && m.Id == "x"));
}
[Test] public void A_refused_batch_names_each_row() { /* POST /api/config/edits adding three turnouts, two bad;
   the 422 body's errorItems name the two bad ids; errors unchanged */ }
[Test] public void The_client_hands_back_the_items() { /* RailwayApiClient.EditAsync on the same batch: EditResult.ErrorItems as above */ }
```

- [ ] **Step 2: Run and see them fail** (compile error: no `ConfigMessage`).

- [ ] **Step 3: Implement.** In `ConfigValidator`, replace `errors.Add(text)` with one helper,
  `Fail(string text, string? kind, string? id)`, at every call site, passing the kind and id the message already names.
  Rule-book diagnostics and signal-system messages carry the kind they are about (`signals`, `signalSystems`) and the
  item id when there is one. Messages built outside the validator (malformed edit, not found, disk changed) carry the
  kind and id the edit names. Warnings are not changed in this plan.

- [ ] **Step 4: Run the whole solution's default tests**

Run: `scripts/test.sh`
Expected: PASS; no existing assertion on error text changes.

- [ ] **Step 5: Commit** — `config: each checker error says which item it is about`

---

### Task 4: `Board`, the rules for grouping, sorting, search and attention

**Files:**
- Create: `src/DCCRailway.Web/State/Board.cs`
- Test: `test/DCCRailway.Web.Test/BoardTests.cs`

**Interfaces:**
- Produces:
  - `public sealed record BoardItem(StateKind Kind, string Id, string? Name, string? Area);`
  - `public sealed record AreaGroup(string? Area, string Title, IReadOnlyList<BoardItem> Items);` — `Area` null for
    "No area"; `Title` is the shown spelling.
  - `public static class Board`:
    - `IReadOnlyList<BoardItem> Items(RailwaySnapshot s, StateKind kind)` — one per configured item of that kind, in
      config order, with name and area from the config.
    - `IReadOnlyList<AreaGroup> Group(IEnumerable<BoardItem> items)` — areas trimmed and compared case-insensitively;
      title is the first spelling met; groups sorted by title with natural order; "No area" last; items in each group
      by natural order of id.
    - `IReadOnlyList<string> Areas(RailwaySnapshot s)` — every area across every kind, natural order, one per area.
    - `bool Matches(BoardItem item, string? search)` — empty search matches all; otherwise every whitespace-separated
      word must appear, case-insensitively, in the id, the name or the area.
    - `bool NeedsAttention(RailwaySnapshot s, BoardItem item)` — see Step 3.
    - `int CompareNatural(string a, string b)` — digit runs compared as numbers, the rest ordinal ignore-case.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Ids_sort_naturally() =>
    Assert.That(new[] { "t10", "t2", "T1", "1001", "132" }.Order(Comparer<string>.Create(Board.CompareNatural)),
        Is.EqualTo(new[] { "132", "1001", "T1", "t2", "t10" }));
[Test] public void Areas_typed_differently_are_one_area() {
    var groups = Board.Group([Item("a", "Chelsea Yard"), Item("b", "chelsea yard"), Item("c", "Chelsea Yard "), Item("d", null), Item("e", "Balmain")]);
    Assert.That(groups.Select(g => g.Title), Is.EqualTo(new[] { "Balmain", "Chelsea Yard", "No area" }));
    Assert.That(groups[1].Items.Select(i => i.Id), Is.EqualTo(new[] { "a", "b", "c" }));
}
[TestCase("west", true)] [TestCase("chelsea 132", true)] [TestCase("balmain", false)] [TestCase("", true)]
public void Search_matches_id_name_and_area(string search, bool expected) =>
    Assert.That(Board.Matches(new BoardItem(StateKind.Turnout, "132", "Track 3 West", "Chelsea Yard"), search), Is.EqualTo(expected));
// NeedsAttention: one test per rule in Step 3, each with a snapshot where only that rule holds, and one where none hold.
```

- [ ] **Step 2: Run and see them fail.**

Run: `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~BoardTests`

- [ ] **Step 3: Implement.** `NeedsAttention` is true when:
  - **any kind:** its state is not known (turnout position `Unknown`; light `On` null; block `Occupied` null; signal
    `Aspect` null; sensor `Active` null or `Invalid`; connection not `Connected`);
  - **turnout:** `Commanded` is known and differs from `Position` (it has not got where it was sent);
  - **signal:** `Held`, or not `InStep`;
  - **connection:** power not on;
  - **route:** state `Setting`.
  Occupied blocks, thrown turnouts, set routes and lights that are on are normal running, not attention.

- [ ] **Step 4: Run** — expected PASS.

- [ ] **Step 5: Commit** — `web: the board's rules for areas, order, search and what needs attention`

---

### Task 5: A chip for every kind

**Files:**
- Create: `src/DCCRailway.Web/Components/{LightChip,RouteChip,BlockChip,SignalChip,ConnectionChip,MovingLoco}.razor`
- Modify: `src/DCCRailway.Web/Components/TurnoutChip.razor` (show the name), `src/DCCRailway.Web/wwwroot/css/fascia.css`
- Test: `test/DCCRailway.Web.Test/ChipTests.cs` (new; uses `Fakes/FakeControl.cs`)

**Interfaces:**
- Consumes: `StateChip` (`Modifier`, `Pressed`, `Busy`, `Inert`, `Tooltip`, `AriaLabel`, `OnClick`),
  `RailwayState.Watch(StateKey, Action<Wake>)`, `IRailwayControl.SetLightAsync`, `SetRouteAsync`, `StopLocoAsync`.
- Produces: each chip takes `[Parameter, EditorRequired] string <Kind>Id` and the cascading `RailwayState`.
  `MovingLoco` takes `LocoId` and renders nothing when the loco's speed is null or 0.

What each shows (word first; the colour only repeats it):

| Chip | Text | Words | Tap |
|---|---|---|---|
| Turnout (exists) | id, then name if set | closed, thrown, changing, not known | throw or close (unchanged) |
| Light | id, name | on, off, changing, not known | switch; "changing" exactly as the turnout chip does it: until the light's own event, the call fails, the link is lost, or 12 s |
| Route | id, name | not set, setting, set, not known (link lost) | set the route; busy while the call is out; the words come only from the route's state |
| Block | id, name; the sensors that detect it in `Tooltip` ("Detected by s1, s2") | occupied, clear, not known | none (not a button) |
| Signal | id, name | the aspect name, or not known; plus "held" and "out of step" when they apply | none |
| Connection | id | connected, connecting, disconnected, faulted; plus "power on", "power off", "power not known" | none |
| Moving loco | id, name, speed, "forward"/"reverse" | — | a "Stop" button calling `StopLocoAsync` |

Accessible names follow the turnout chip: `"<Kind> <id> <name>, <words>"`, for example
`"Signal M2 Up home, stop, held"`.

- [ ] **Step 1: Write the failing tests.** For each chip: it shows each state's word from the fake's snapshot; it
  re-renders when its own item's event arrives and not for another item's (`RenderCount`); it shows "not known" while
  the link is lost. Light: "changing" from the tap until its event, and a failed call ends it with Radzen's
  notification as the turnout chip does. Route: tapping calls `SetRouteAsync("r1")` once; a second tap while the call
  is out sends nothing. Moving loco: hidden at speed 0; "Stop" calls `StopLocoAsync`.

- [ ] **Step 2: Run and see them fail.**

Run: `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~ChipTests`

- [ ] **Step 3: Implement.** Share the light chip's "changing" logic with the turnout chip only if it falls out
  naturally; two small copies are acceptable. Long names are cut with an ellipsis and the full text is in `Tooltip`.

- [ ] **Step 4: Run all Web tests** — expected PASS; existing turnout chip tests unchanged apart from the name.

- [ ] **Step 5: Commit** — `web: chips for lights, routes, blocks, signals, connections and moving locos`

---

### Task 6: The Status board

**Files:**
- Create: `src/DCCRailway.Web/Components/AreaFilter.razor`, `SearchBox.razor`, `ConfirmBar.razor`
- Modify: `src/DCCRailway.Web/Pages/Status.razor`, `src/DCCRailway.Web/Shell/TopBar.razor`, `fascia.css`
- Test: `test/DCCRailway.Web.Test/StatusPageTests.cs` (extend), `test/DCCRailway.Web.Test/ControlsTests.cs` (new)

**Interfaces:**
- Consumes: `Board` (Task 4), the chips (Task 5), `IRailwayControl.ResetTurnoutsAsync(null, ct)`.
- Produces:
  - `AreaFilter`: `[Parameter] IReadOnlyList<string> Areas`, `[Parameter] string? Selected` (null is all),
    `[Parameter] EventCallback<string?> SelectedChanged`. A row of chips "All", then each area; on a phone it scrolls
    sideways inside itself, the page does not.
  - `SearchBox`: `[Parameter] string? Value`, `[Parameter] EventCallback<string?> ValueChanged`, label "Search".
  - `ConfirmBar`: `[Parameter] string Question`, `[Parameter] string ConfirmText`, `[Parameter] EventCallback OnConfirm`,
    `[Parameter] EventCallback OnCancel`. An inline bar (not a modal) with the question and two buttons; Escape cancels.

The page, top to bottom:
1. Heading "Layout status".
2. One summary line: `"68 turnouts, 3 thrown, 0 not known · 64 blocks, 5 occupied · 2 connections, all connected"`
   built from the snapshot (only the kinds the layout has).
3. Controls: `AreaFilter`, `SearchBox`, a switch "Only what needs attention", and "Reset all turnouts".
4. Sections in this order, each with a heading and a count, left out when the layout has none of that kind:
   Connections, Trains moving (only locos with speed above 0; the section reads "No trains moving" when empty),
   Turnouts, Routes, Blocks, Signals, Lights. Turnouts, routes, blocks, signals and lights are grouped by area (a small
   heading per area; a group with no items after filtering is left out). Connections and trains are not grouped.
5. With the filter, search or attention switch leaving nothing in a section, the section shows
   "Nothing here matches" rather than disappearing, so the sections do not jump.

"Reset all turnouts" opens the `ConfirmBar`: `"Move all 68 turnouts to their start-up positions?"`, buttons
"Reset turnouts" and "Cancel". Confirm calls `ResetTurnoutsAsync(null, ct)`; a failure shows the server's message in a
Radzen notification. The button is disabled while the link is not live.

The board re-reads `Board.Items` when a `StateKind.Config` wake arrives (an item added, renamed or removed, or its
name or area changed) and, with the attention switch on, re-filters a section when an item of that kind wakes. Chips
watch their own items as before; the page itself does not re-render on an item event unless the attention switch is
on. Two small parts do watch a whole kind, because what they show depends on every item of it: the summary line (its
own component, watching the kinds it counts) and the Trains moving section (watching `StateKind.Loco`, so a loco that
starts or stops appears or goes). Filter, search and switch live in the page's address (`/status?area=Yard&q=west&attention=1`) so a refresh or a
shared link keeps them.

`TopBar`: the navigation keeps "Status" and gains nothing else in this plan (1B and 1C add their pages); the layout's
name is shown as now.

- [ ] **Step 1: Write the failing tests**
  - grouping and order on a fake snapshot with two areas and unassigned items;
  - search and area filter narrow every section, and the address follows;
  - attention switch shows only the items `Board.NeedsAttention` picks; with the link lost every item shows "not known";
    when the link returns the sections keep their order (Review Focus 5);
  - a `ConfigChanged` that adds a turnout, renames one and removes one updates the board without a reload, and no
    exception is thrown for the removed chip (Review Focus 3);
  - with 500 turnouts, one turnout event re-renders one chip and not the page (`RenderCount` on the page and on a
    second chip) (Review Focus 4);
  - reset: the confirm bar's text names the count; confirm calls `ResetTurnoutsAsync(null, …)` once; cancel calls
    nothing;
  - `ControlsTests`: `AreaFilter` marks the selected chip with `aria-pressed`; `ConfirmBar` cancels on Escape.

- [ ] **Step 2: Run and see them fail.**

Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~StatusPageTests|FullyQualifiedName~ControlsTests"`

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run all Web tests** — expected PASS.

- [ ] **Step 5: Commit** — `web: the Status board, by area, with search and only what needs attention`

---

### Task 7: End to end, and the docs

**Files:**
- Modify: `test/DCCRailway.Web.E2E/SmokeTests.cs` (or a new `StatusBoardTests.cs` in the same project), `README.md`
  ("Web app" section), `samples/layout-demo` only if Task 2 left it without areas
- Test: the E2E project

**Interfaces:** consumes `ServerProcess.StartAsync` from Phase 0.

- [ ] **Step 1: Write the end-to-end tests**
  - The demo's board shows the areas "Main line" and "Yard" with their items; typing `t2` in Search leaves only
    turnout `t2`; the address carries `q=t2`; a reload keeps it.
  - Set a route on the board and watch its chip go from "not set" to "set", and the turnouts it moves change in a
    second browser.
  - Through the simulator (`POST /api/sim/blocks/{id}`), occupy a block: its chip says "occupied" within 2 s.
  - "Only what needs attention" on the demo shows the connections only if they need it; after
    `POST /api/sim/connections/{id}/fault` that connection appears with "faulted".
  - A generated layout of 300 turnouts in 10 areas (the test writes the folder): at 390 px wide the document does not
    scroll sideways, and every chip is at least 44 px tall.
  - Reset all turnouts: confirm, and both demo turnouts read "closed".

- [ ] **Step 2: Run** `scripts/test.sh --e2e` three times in a row — expected PASS each time.

- [ ] **Step 3: README.** In "Web app": the Status board (what each section shows, the filter, search, attention
  switch and reset); in the config reference: `name`, `area` and the route fields, with an example; in the API section:
  `errorItems` on a refused edit, with an example body.

- [ ] **Step 4: Run** `scripts/test.sh` — expected PASS.

- [ ] **Step 5: Commit** — `web: end-to-end tests for the Status board, and the README`

---

## Done when

- `dcc-server` on the demo layout: the Status page shows every connection, turnout, route, block, signal and light,
  grouped by area, live; a route set from the board and a block occupied through the simulator show at once in two
  browsers.
- An accessory with a name and an area keeps them through edit, save, restart and `config split`; a blank one is
  refused with a message that names the item.
- A refused batch edit's reply names each bad row by kind and id.
- `scripts/test.sh` passes; `scripts/test.sh --e2e` passes three times in a row.
