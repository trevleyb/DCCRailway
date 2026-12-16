# Web app Phase 1B — Accessories and Routes Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every turnout, light, sensor, block, signal and route can be listed, added, edited, renamed and removed
from the browser, with a `why` panel for signals and a yard-ladder grid for routes. An open tab also notices when
the server has a newer app.

**Architecture:**
- **Back end:** one read-only call, `GET /api/signal-catalog`. It lists each signal system and rule book a mast can
  name, with their aspects, heads, lamps, and each pattern's slots and slot kinds. This lets the signal form offer
  choices instead of free text. Nothing else changes on the server: every edit goes through the existing
  `POST /api/config/edits`.
- **Front end:**
  - A pure `Edits` helper works out, without rendering, which edits a save sends, who uses an item, the rows of a
    range, and which checker messages belong to which row.
  - `ItemEditor<T>` holds one form's life: the item as opened, a change made elsewhere, save and remove.
  - `EditFrame` draws what every form shares.
  - One fields component per kind sits inside the frame.
  - The Accessories and Routes pages list items by area, using the chips from 1A for live state.

**Tech Stack:** C#/.NET 11 (SDK 11.0.100), Blazor WebAssembly, Radzen.Blazor 13.7.0, NUnit 4.2.2, bUnit 2.15.2,
Microsoft.Playwright.NUnit (installed Chrome).

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md` (Phase 1, "How a screen gets its data", Anti-goals,
Constraints, "Agreed later"). The concept canvas "DCCRailway web app concept" shows the look. Where this plan
describes a layout, the plan's words are what binds.

**Builds on:** Phase 1A, merged to `main` at `4c3626a`. Start branch `web-phase-1b` from `main`. The spec's
uncommitted "Agreed later" section is committed with this plan, before Task 1.

## Global Constraints

- **One API:** the web app uses only the public REST API and event stream. It has no private door into
  `RailwayService`.
- **What the screen shows:**
  - It never shows a state the server has not reported. A tapped item shows "changing" until its event arrives.
  - Unknown is shown as unknown. While the link is lost every state is not known.
- **The checker is the single judge of a valid config:**
  - No edit path skips it.
  - Its message is shown in full on the form that caused it. A message about another item is shown too, never
    hidden.
  - The form refuses to send only what cannot be written as an item at all: a blank id.
- **Edits never move hardware.** Saving a form sends config edits only. Setting a route or holding a signal is a
  separate button.
- **Wire compatibility:** `GET /api/signal-catalog` is new and read-only. No existing field, route or reply changes.
  `dcc` keeps working unchanged.
- **The BINDING concurrency rule:**
  - Handlers only enqueue.
  - Nothing calls a connection or awaits under a service or engine lock.
  - Server and WebSocket code take no railway lock. The catalog reads only the config store's config.
- **An update replaces the whole item.** A form starts from the item as configured and changes only its own fields,
  so every other field, the note included, is kept.
- **Colour is never the only signal of state.** Every state also has a word.
- **Look:**
  - Light "panel fascia" look, Barlow and Barlow Semi Condensed.
  - Thrown is a blue tint; not known is amber.
  - Touch targets at least 44 px; text at least 13 px; sentence case.
  - Nothing makes the page scroll sideways at 390 px wide. A wide table or grid scrolls inside its own box.
- **Big layouts:** every list is grouped by area, searchable and compact. One item's event re-renders that item's
  row or chip, not the page.
- **Plain words:** labels say what a thing does. Ids, addresses and output numbers are shown, but never as the only
  name. Driver names appear as "Lamp outputs (one output per lamp)" and "Aspect decoder (a number per aspect)".
- **Free to give away:** no paid component, font or theme.
- **Simulator first:** everything works against `dcc-server` running `samples/layout-demo`. Tests need no hardware.
- **End-to-end runs:** any change to visible text, accessible names, markup or CSS runs `scripts/test.sh --e2e`
  before commit.

## Review Focus

1. **The item is changed or removed elsewhere while its form is open** (another browser, or `dcc`):
   - The form keeps what was typed and says so. It offers to load the new version.
   - Saving over a removed item adds it back rather than failing with "not found". (Task 4 test.)
2. **Renaming an item that others use:**
   - The rename and the field changes go as one batch, so routes, blocks and signals follow the new id.
   - A refusal changes nothing, the old id included. (Task 2 and Task 4 tests.)
3. **The link drops while a form is open, or during a save:**
   - The typing is kept, and Save is disabled with the reason beside it.
   - A save whose call fails shows the failure, never "saved".
   - When the link returns, Save works again. (Task 4 test.)
4. **Add a range clashing with an existing id or address:**
   - Nothing is added.
   - Each clashing row of the preview is marked with its own checker message. A duplicate id names no kind, so it
     is matched by id alone. (Task 5 test.)
5. **A phone, 390 px wide:** every form, the Accessories table and the ladder grid work without the page scrolling
   sideways, and every control is at least 44 px tall. (Task 10 end-to-end test.)

## File structure

| File | Responsibility |
|---|---|
| `src/DCCRailway.Api/Service/Rules/SignalCatalog.cs` (new) | the catalog's wire records |
| `src/DCCRailway.Service/Rules/SignalCatalogs.cs` (new) | builds the catalog from a config |
| `src/DCCRailway.Server/Endpoints/ConfigEndpoints.cs` | `GET /api/signal-catalog` |
| `src/DCCRailway.Client/IRailwayControl.cs`, `RailwayApiClient.cs`; `src/DCCRailway.Cli/Control/InProcessControl.cs` | `SignalCatalogAsync` |
| `src/DCCRailway.Web/State/Edits.cs` (new) | pure rules: the edits a save sends, uses, ranges, messages per row |
| `src/DCCRailway.Web/Editing/ItemEditor.cs` (new) | one form's life: opened item, changed elsewhere, save, remove |
| `src/DCCRailway.Web/Editing/EditFrame.razor`, `CheckerMessages.razor` (new) | what every form shares |
| `src/DCCRailway.Web/Editing/{Turnout,Light,Sensor,Block,Signal,Route}Fields.razor` (new) | the fields of each kind |
| `src/DCCRailway.Web/Editing/SignalWhy.razor`, `RouteSteps.razor` (new) | the `why` panel; the steps list |
| `src/DCCRailway.Web/Pages/Accessories.razor`, `AccessoryItem.razor`, `AddRange.razor` (new) | the list, the item page, add a range |
| `src/DCCRailway.Web/Pages/Routes.razor`, `RouteItem.razor` (new) | routes by area and group with the ladder grid; the route page |
| `src/DCCRailway.Web/Components/RouteChip.razor` | optional `Href` and `Text` |
| `src/DCCRailway.Web/Components/SensorChip.razor` (new) | a sensor's live state |
| `src/DCCRailway.Web/State/Ladder.cs` (new) | pure: a route group as a from-by-to grid |
| `src/DCCRailway.Web/Shell/TopBar.razor`, `MainLayout.razor`, `NewerAppBar.razor` (new) | navigation; the newer-app bar |
| `src/DCCRailway.Web/State/AppVersion.cs` (new) | reads the served app's version |
| `src/DCCRailway.Web.Wasm/DCCRailway.Web.Wasm.csproj`, `Program.cs` | writes `app-version.txt` on publish; wiring |

Addresses:

| Address | Shows |
|---|---|
| `/accessories/{kind}` | the list. `kind` is `turnouts`, `lights`, `sensors`, `blocks` or `signals`; `/accessories` shows turnouts. `?area=…&q=…` |
| `/accessories/{kind}/{id}` | an item's page (the id escaped with `Uri.EscapeDataString`) |
| `/add/{kind}`, `/add/{kind}/range` | add one; add a range (turnouts, lights, sensors) |
| `/routes` | routes. `?area=…&q=…&edit=1` |
| `/routes/{id}`, `/add/routes` | a route's page; add a route |

Every link to a form carries `return=<the list's path and query>`. The form goes there after a save or a cancel,
resolved with the existing `ReturnAddress.Resolve` so it stays local. With no `return`, it goes to the kind's list.

---

### Task 1: The signal catalog

**Files:**
- Create: `src/DCCRailway.Api/Service/Rules/SignalCatalog.cs`, `src/DCCRailway.Service/Rules/SignalCatalogs.cs`
- Modify: `ConfigEndpoints.cs`, `IRailwayControl.cs`, `RailwayApiClient.cs`, `InProcessControl.cs`,
  `test/DCCRailway.Web.Test/Fakes/FakeControl.cs`, `README.md` (API table)
- Test: `test/DCCRailway.Service.Test/SignalCatalogTests.cs` (new), `test/DCCRailway.Server.Test/SignalCatalogEndpointTests.cs`
  (new), `test/DCCRailway.Server.Test/OpenApiTests.cs`

**Interfaces:**
- Produces, in namespace `DCCRailway.Service.Rules`:
  ```csharp
  public sealed record SignalCatalog(IReadOnlyList<SignalSystemInfo> Systems);
  /// RuleBook: true for a rule book, false for a signal system. Error: why a rule book did not load (then the lists are empty).
  public sealed record SignalSystemInfo(string Id, bool RuleBook, IReadOnlyList<string> Aspects,
      IReadOnlyList<HeadInfo> Heads, IReadOnlyList<PatternInfo> Patterns, string? Error = null);
  public sealed record HeadInfo(string Name, IReadOnlyList<string> Lamps);
  public sealed record PatternInfo(string Name, IReadOnlyList<SlotInfo> Slots);
  /// Kind: "block", "turnout" or "signal"; null when the book does not say and it cannot be told.
  public sealed record SlotInfo(string Name, string? Kind);
  ```
- `public static SignalCatalog SignalCatalogs.Of(RailwayConfig config)`.
- `IRailwayControl`: `Task<SignalCatalog> SignalCatalogAsync(CancellationToken ct);`. The doc comment says: needs the
  rule books, so it may go to the railway; call it outside the output lock.
- `FakeControl`: `public SignalCatalog Catalog { get; set; } = new([]);`. `SignalCatalogAsync` records the call and
  returns it.
- `GET /api/signal-catalog` returns 200 with a `SignalCatalog` (JSON camelCase via `ApiJson.Options`). The token
  rules are the same as the other `/api` reads.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void The_demo_book_lists_its_aspects_heads_and_patterns() {
    var catalog = SignalCatalogs.Of(DemoConfig());   // samples/layout-demo loaded as a folder
    var demo = catalog.Systems.Single(s => s.Id == "demo");
    Assert.That(demo.RuleBook, Is.True);
    Assert.That(demo.Aspects, Is.EqualTo(new[] { "Clear", "Approach", "Medium to Clear", "Medium to Approach", "Stop" }));
    Assert.That(demo.Heads.Select(h => (h.Name, string.Join(",", h.Lamps))),
        Is.EqualTo(new[] { ("top", "green,yellow,red"), ("bottom", "red,green,yellow") }));  // first-seen order over the aspects
    Assert.That(demo.Patterns.Single(p => p.Name == "turnout-signal").Slots, Is.EqualTo(new[] {
        new SlotInfo("next", "block"), new SlotInfo("turnout", "turnout"), new SlotInfo("diverging", "block"),
        new SlotInfo("nextSignal", "signal"), new SlotInfo("divSignal", "signal") }));
}
[Test] public void A_signal_system_lists_its_aspects_and_heads_and_no_patterns() { /* a config with one signal system
   "three-lamp": aspects Clear (head1: green on), Stop (head1: red on); RuleBook false; Heads [("head1", ["green","red"])] */ }
[Test] public void Signal_systems_come_first_in_config_order_then_rule_books_by_name() { }
[Test] public void A_book_that_does_not_load_is_listed_with_why() { /* rule book text with a syntax error: Error not null,
   lists empty, the other books still listed */ }
// Server:
[Test] public async Task The_catalog_is_served() { /* GET /api/signal-catalog on the demo: 200, systems[0].id == "demo",
   patterns[*].slots[*].kind as above */ }
[Test] public async Task The_catalog_needs_the_token_when_one_is_set() { /* 401 without it */ }
```

In `OpenApiTests`: the path `/api/signal-catalog` and the `SignalCatalog` schema are listed. In the client tests
(`RemoteShellTests.cs` or beside them): `RailwayApiClient.SignalCatalogAsync` returns the demo's catalog.

- [ ] **Step 2: Run them and see them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~SignalCatalogTests`
Expected: FAIL (compile error: no `SignalCatalog`).

- [ ] **Step 3: Implement**
  - Use `RuleLibrary.Load(config)` as `ConfigValidator` does.
  - For a rule book:
    - Aspects come from `ResolvedBook.Aspects`, as written, in the book's order.
    - Heads and lamps come from `ResolvedBook.ToSignalSystem()`: the union over aspects, in first-seen order.
    - Patterns come from `ResolvedBook.Patterns` in book order. Slots follow `CompiledPattern.HeaderSlots`; the kind
      is from `CompiledPattern.Slots`, lower case, or null when the slot is missing there.
  - A signal system gives its aspect keys, and its heads and lamps in the same way.
  - The endpoint reads `ConfigStore.Config` and nothing else.
  - `InProcessControl` builds the catalog from its running config.

- [ ] **Step 4: Run the Service, Server and Cli suites**

Run: `dotnet test test/DCCRailway.Service.Test && dotnet test test/DCCRailway.Server.Test && dotnet test test/DCCRailway.Cli.Test`
Expected: PASS. The existing counts are unchanged, plus the new tests.

- [ ] **Step 5: Commit**: `api: the signal catalog lists each system's aspects, heads, patterns and slots`

---

### Task 2: `Edits`, the rules a form follows

**Files:**
- Create: `src/DCCRailway.Web/State/Edits.cs`
- Test: `test/DCCRailway.Web.Test/EditsTests.cs`

**Interfaces:**
- Produces `public static class Edits`:
  - `JsonElement Item<T>(T item)`: the item as the API takes it (`JsonSerializer.SerializeToElement(item, ApiJson.Options)`).
  - `bool Same<T>(T? a, T? b)`: equal by their `Item` JSON text. Records holding lists do not compare by content, so
    this is how a form tells whether an item changed.
  - `IReadOnlyList<ConfigEdit> Save<T>(ConfigKind kind, string? originalId, string newId, T item, bool exists)`:
    - Adding (`originalId` null), or the original no longer `exists`, gives `[Add(item)]`.
    - The same id gives `[Update(originalId, item)]`.
    - A new id gives `[Rename(originalId, newId), Update(newId, item)]`.
    - `item` already carries `newId`.
  - `IReadOnlyList<string> UsesOf(ConfigSnapshot c, ConfigKind kind, string id)`: who refers to the item, in config
    order, as text:
    - A turnout: `route A-to-B`, and `signal A-end` for each mast whose rules bind it.
    - A sensor: `block A`, and `turnout t1 (feedback)`.
    - A block or a signal: `signal before-A` for each mast whose rules bind it.
    - Lights and routes have none.
  - `public sealed record RangeRow(string Id, int Address, string? Name);`
  - `public sealed record RangePlan(IReadOnlyList<RangeRow> Rows, string? Problem);`
  - `RangePlan Range(string idPattern, int firstNumber, int firstAddress, int count, string? namePattern)`:
    - Row *i* has number `firstNumber + i` and address `firstAddress + i`.
    - Every `#` in the id and name patterns becomes the number.
    - `Problem` is set, with no rows, when:
      - the id pattern has no `#`: `"Put a # in the id where the number goes"`;
      - `count` is outside 1 to 500: `"Add between 1 and 500 at a time"`;
      - `firstAddress` is below 1: `"Addresses start at 1"`.
  - `(IReadOnlyList<string> Mine, IReadOnlyList<string> Others) MessagesFor(EditResult r, ConfigKind kind, IReadOnlyCollection<string> ids)`:
    - A message is *mine* when its `Id` is in `ids` and its `Kind` is `ApiJson.KindPath(kind)` or null.
    - Everything else is *others*.
    - Order is kept within each list.
    - A result with no `ErrorItems` (an older server) puts every `Errors` text in Others.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Adding_sends_one_add() =>
    Assert.That(Edits.Save(ConfigKind.Turnouts, null, "t3", T("t3"), exists: false), Is.EqualTo(new ConfigEdit[] { /* Add(Turnouts, item) */ }).Using(EditComparer));
[Test] public void A_rename_goes_first_then_the_update_under_the_new_id() { /* originalId "t1", newId "t9": [Rename(t1,t9), Update(t9,…)] */ }
[Test] public void Saving_over_an_item_removed_elsewhere_adds_it() { /* exists:false with originalId "t1": [Add] */ }
[Test] public void An_item_keeps_every_field_it_had() {
    var t = new TurnoutConfig("t1", "sim", 1, "none", "s1", true, 700) { Name = "Main crossover", Area = "Main line", Note = "the junction" };
    var json = Edits.Item(t with { Name = "Main" });
    // every field present with its value; name changed only
}
[Test] public void Uses_of_a_turnout_list_routes_then_signals() { /* demo config: t1 → ["route A-to-B", "route A-to-C", "signal A-end"] */ }
[Test] public void Uses_of_a_sensor_list_blocks_and_turnout_feedback() { }
[TestCase("t#", 1, 10, 3, "t1@10,t2@11,t3@12")]
[TestCase("Yard #", 7, 100, 2, "Yard 7@100,Yard 8@101")]
public void A_range_numbers_ids_and_addresses(string pattern, int first, int address, int count, string expected) { }
[TestCase("t", 1, 1, 3, "Put a # in the id where the number goes")]
[TestCase("t#", 1, 1, 0, "Add between 1 and 500 at a time")]
[TestCase("t#", 1, 1, 501, "Add between 1 and 500 at a time")]
[TestCase("t#", 1, 0, 3, "Addresses start at 1")]
public void A_range_that_cannot_be_made_says_why(string pattern, int first, int address, int count, string problem) { }
[Test] public void Messages_about_the_item_come_apart_from_the_rest() {
    // ErrorItems: ("turnout 't1': …","turnouts","t1"), ("duplicate id 't1'",null,"t1"), ("route 'r1': …","routes","r1"), ("railway: …","railway",null)
    // MessagesFor(r, Turnouts, ["t1"]): Mine = first two, Others = last two, in order
}
```

- [ ] **Step 2: Run and see them fail.**

Run: `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~EditsTests`

- [ ] **Step 3: Implement.** `UsesOf` reads mast bindings from `MastConfig.Rules`, skipping the `pattern` key, and
  matches values exactly (ordinal).

- [ ] **Step 4: Run.** Expected: PASS.

- [ ] **Step 5: Commit**: `web: the rules for what a save sends, who uses an item, ranges and messages per row`

---

### Task 3: The Accessories list

**Files:**
- Create: `src/DCCRailway.Web/Pages/Accessories.razor`
- Modify: `src/DCCRailway.Web/Shell/TopBar.razor`, `fascia.css`
- Test: `test/DCCRailway.Web.Test/AccessoriesPageTests.cs` (new), `ShellTests.cs` (navigation)

**Interfaces:**
- Consumes:
  - `Board.Items`, `Board.Group`, `Board.Matches`.
  - `AreaFilter` and `SearchBox`.
  - The chips: `TurnoutChip`, `LightChip`, `BlockChip`, `SignalChip`.
- Produces:
  - `@page "/accessories"` and `@page "/accessories/{Kind}"`.
  - `SensorChip` (new, in `Components/`). It watches its sensor and shows "active", "inactive", "not known" or
    "address not valid". It is not a button. It follows the pattern of the `BlockChip`.

The page:
1. The heading is "Accessories".
2. Tabs: Turnouts, Lights, Sensors, Blocks, Signals.
   - Each tab label carries its count ("Turnouts 68").
   - Use Radzen's `RadzenTabs`. Changing tab navigates to `/accessories/{kind}` and clears the area and search.
   - An unknown `{Kind}` shows turnouts.
3. Controls:
   - An `AreaFilter` showing the areas of this kind only.
   - A `SearchBox`.
   - "Add a turnout" (the noun follows the tab).
   - "Add a range" for turnouts, lights and sensors only.
   - Area and search live in the address, as on the Status board.
4. A `RadzenDataGrid` of the kind's items:
   - Grouping:
     - Rows are grouped by area through a `GroupDescriptor` on the row's `AreaRank`: the position of its area in
       `Board.Group` order, with "No area" last.
     - The group header shows the area title and its count.
     - Within an area, rows come in natural id order.
     - Virtualization is off, because of the grouping.
   - Columns:

     | Column | Shows | At 390 px |
     |---|---|---|
     | Item | a link to the item's page: the id, then the name on a second line | shown |
     | Where | turnouts and lights: `sim, address 1`; sensors: `sim, number 3` or `sim, AIU 2:5`; blocks: the sensors; signals: the system, and the pattern if any | hidden |
     | Details | turnouts: start-up position and feedback; lights: "inverted" when set; sensors: the kind | hidden |
     | State | the kind's chip (live; turnouts and lights can be tapped as on the Status board) | shown |

   - A column hidden at 390 px carries a CSS class that hides it below 600 px.
   - The grid sits in a box that scrolls sideways itself.
5. A kind with no items shows "No turnouts yet" and the add buttons.
6. Filtering that leaves no rows shows "Nothing here matches".
7. Re-reading:
   - The page re-reads its rows on a `StateKind.Config` wake.
   - The chips watch their own items.
   - The page does not render for an item's event.

`TopBar`: the navigation becomes Status, Routes, Accessories, in that order. Routes links to `/routes`, which
Task 7 builds; until then the router's not-found page shows.

- [ ] **Step 1: Write the failing tests**
  - On a fake snapshot with two areas, each tab shows its count and rows grouped by area, with "No area" last.
  - The search narrows the rows and the address follows; changing tab clears both.
  - Each column's text matches the table above, for one item of each kind.
  - With 300 turnouts, one turnout event re-renders one chip and not the page (`RenderCount`).
  - A `ConfigChanged` that adds and removes an item updates the rows with no exception.
  - Each Item link's `href` is `/accessories/turnouts/t1?return=…`, and the `return` value is the list's own address.
  - The `SensorChip` words, and "not known" while the link is lost.
  - `ShellTests`: the navigation links in order.

- [ ] **Step 2: Run and see them fail.**

Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~AccessoriesPageTests|FullyQualifiedName~ShellTests"`

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run all Web tests, then** `scripts/test.sh --e2e`. Expected: PASS.

- [ ] **Step 5: Commit**: `web: the Accessories list, by kind and area, with live state`

---

### Task 4: The item page: add, edit, rename and remove turnouts, lights, sensors and blocks

**Files:**
- Create:
  - `src/DCCRailway.Web/Editing/ItemEditor.cs`
  - `EditFrame.razor`, `CheckerMessages.razor`
  - `TurnoutFields.razor`, `LightFields.razor`, `SensorFields.razor`, `BlockFields.razor`
  - `src/DCCRailway.Web/Pages/AccessoryItem.razor`
- Test: `test/DCCRailway.Web.Test/ItemEditorTests.cs`, `test/DCCRailway.Web.Test/AccessoryFormTests.cs` (new)

**Interfaces:**
- Consumes: `Edits` (Task 2), `RailwaySession.RunAsync`, `IRailwayControl.EditAsync`, `ConfirmBar`.
- Produces:
  - `public interface IItemEditor`, with:
    - `ConfigKind Kind`
    - `string? OriginalId` (null while adding)
    - `bool Missing` (the id was not found when opened)
    - `bool ChangedElsewhere`
    - `bool RemovedElsewhere`
    - `bool Busy`
    - `EditResult? Result`
    - `IReadOnlyList<string> Uses`
  - `public sealed class ItemEditor<T> : IItemEditor where T : class`:
    - `ItemEditor(ConfigKind kind, string? id, Func<ConfigSnapshot, string, T?> find, ConfigSnapshot opened)`
    - `T? Original`
    - `void Refresh(ConfigSnapshot now)`:
      - Sets `ChangedElsewhere` when the item now is not `Edits.Same` as `Original`.
      - Sets `RemovedElsewhere` when it is gone.
      - Does nothing while `Busy`. Our own save's `ConfigChanged` may arrive before the save returns.
    - `void TakeNewVersion(ConfigSnapshot now)`: re-reads `Original` and clears both flags.
    - `Task<bool> SaveAsync(RailwaySession session, string newId, T item, CancellationToken ct)`:
      - Sends `Edits.Save(…, exists: !RemovedElsewhere)` in one `EditAsync` and keeps the result.
      - Returns true when applied.
      - A thrown call becomes a refused `Result` with the exception's message as its only error. This makes it a
        failure on the form, never "saved".
    - `Task<bool> RemoveAsync(RailwaySession session, CancellationToken ct)` sends
      `[Remove(kind, OriginalId)]`, with the same handling.
  - `EditFrame`, with these parameters:
    - `string Title`
    - `string Noun` ("turnout")
    - `IItemEditor Editor`
    - `bool CanSave`
    - `string? CannotSaveReason`
    - `EventCallback OnSave`
    - `EventCallback OnRemove`
    - `EventCallback OnCancel`
    - `EventCallback OnLoadNewVersion`
    - `RenderFragment ChildContent`
  - `CheckerMessages`, with `EditResult? Result`, `ConfigKind Kind` and `IReadOnlyCollection<string> Ids`.
  - Each `*Fields` component:
    - Takes `[Parameter] T Item` and `[Parameter] EventCallback<T> ItemChanged`, plus the cascading `RailwayState`
      for pickers.
    - Edits the item with `with`.
    - The id is a field like any other.

The frame, top to bottom:
1. The heading: `Turnout t1` when editing, `Add a turnout` when adding.
2. A notice when the item was changed or removed elsewhere:
   - Changed: "This turnout was changed elsewhere after you opened it.", with buttons "Load the new version" and
     "Keep mine".
   - Removed: "This turnout was removed elsewhere. Saving adds it again."
   - A missing id at open: "There is no turnout t9 on this layout.", with a link back. The page then shows no form.
3. The fields.
4. `CheckerMessages` after a refused save:
   - A `role="alert"` box headed "Not saved".
   - The item's own messages, then "Other problems in the layout" with the rest. Every text is shown in full.
   - An applied save with warnings goes on to the list, and the Radzen notification lists the warnings.
5. Buttons: "Save", "Cancel", and, when editing, "Remove turnout".
   - Save is disabled when:
     - the id is blank ("An id is needed");
     - the link is not live ("Not connected to the server");
     - a save is on its way.
   - The reason is shown beside the button, and linked to it by `aria-describedby`.
6. Remove opens a `ConfirmBar` asking "Remove turnout t1?".
   - When `Uses` is not empty, it adds the line "It is used by route A-to-B, signal A-end. The layout check will
     refuse this until those are changed."
   - The confirm button reads "Remove turnout".
   - A refusal shows in `CheckerMessages`.
7. After an applied save or remove:
   - The page goes to the return address.
   - A Radzen notification says `Turnout t1 saved`, `Turnout t3 added` or `Turnout t1 removed`.

The fields of each kind:

| Kind | Fields (label: record field) | New item defaults |
|---|---|---|
| Turnout | Id; Name; Area (text, with the layout's areas suggested through a `datalist`); Connection (a drop-down of the layout's connections); Address; Start-up position (Normal, Thrown, Leave as it is → `normal`, `thrown`, `none`); Feedback (None, a sensor from the layout, or "AIU input" with a `cab:pin` box); Feedback inverted; Settle time (ms); Note | the first connection; `normal`; settle 500 |
| Light | Id; Name; Area; Connection; Address; Inverted; Note | the first connection |
| Sensor | Id; Name; Area; Connection; Input (a choice: "Sensor number" with a number box, or "AIU input" with a `cab:pin` box; the other is cleared); Kind (text, default `occupancy`); Note | the first connection; sensor number |
| Block | Id; Name; Area; Sensors (a list of check boxes of the layout's sensors, with a search box above when there are more than 12); Note | none |

A blank optional text field is saved as absent (null), never as "", because the checker refuses blank names and
areas.

`AccessoryItem` handles `@page "/accessories/{Kind}/{Id}"` and `@page "/add/{Kind}"`:
- It picks the fields component by kind. Signals come in Task 6.
- It watches `StateKind.Config` and calls `Refresh`.

- [ ] **Step 1: Write the failing tests**
  - `ItemEditorTests`:
    - Refresh after another change sets `ChangedElsewhere`; after a removal, `RemovedElsewhere`.
    - While `Busy`, Refresh changes nothing.
    - `TakeNewVersion` clears both.
    - A thrown `EditAsync` gives a refused `Result` and `false` (Review Focus 3).
    - A save after a removal sends one Add (Review Focus 1).
  - `AccessoryFormTests`, for each kind:
    - Open an item, change only the name, save. The one Update's item has every other field unchanged, the note
      included.
    - Change the id and save: one `EditAsync` call with `[Rename, Update]` (Review Focus 2).
    - A refused reply shows the item's message under "Not saved" and another item's under "Other problems in the
      layout", each in full, and the form keeps the typing.
    - Blank id: Save disabled, saying "An id is needed".
    - Link lost: Save disabled, saying "Not connected to the server"; the typing is kept; when the link returns,
      Save is enabled.
    - Remove: the confirm bar names the uses (turnout `t1` on the demo snapshot). Confirm sends one Remove; Cancel
      sends nothing.
    - A `ConfigChanged` that changes the open item shows the notice; "Load the new version" replaces the fields.
    - `/accessories/turnouts/t9` on a layout with no `t9` says so and shows no form.
    - Add: the defaults in the table, and the save sends one Add.

- [ ] **Step 2: Run and see them fail.**

Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~ItemEditorTests|FullyQualifiedName~AccessoryFormTests"`

- [ ] **Step 3: Implement.** Use Radzen inputs (`RadzenTextBox`, `RadzenNumeric`, `RadzenDropDown`, `RadzenCheckBox`,
  `RadzenFormField`). Every input has a visible label.

- [ ] **Step 4: Run all Web tests, then** `scripts/test.sh --e2e`. Expected: PASS.

- [ ] **Step 5: Commit**: `web: add, edit, rename and remove turnouts, lights, sensors and blocks`

---

### Task 5: Add a range

**Files:**
- Create: `src/DCCRailway.Web/Pages/AddRange.razor`
- Test: `test/DCCRailway.Web.Test/AddRangeTests.cs` (new)

**Interfaces:**
- Consumes: `Edits.Range` and `Edits.MessagesFor` (Task 2), `CheckerMessages` (Task 4).
- Produces: `@page "/add/{Kind}/range"` for `turnouts`, `lights` and `sensors`. Any other kind goes to the kind's
  list.

The page:
1. The heading is "Add a range of turnouts".
2. Fields:
   - Id pattern (default `t#`; lights `l#`; sensors `s#`), with the hint "# is replaced by the number".
   - First number (1).
   - How many (8).
   - Connection.
   - First address (1). For sensors the label is "First sensor number", and the address becomes the sensor's
     `number`.
   - Name pattern (optional, `#` replaced too).
   - Area (optional).
   - Turnouts also have Start-up position.
3. A preview table that updates as the fields change: Id, Address (or Sensor number), Name.
   - `RangePlan.Problem` replaces the table with its text, and Add is disabled.
4. "Add 8 turnouts" sends every row as one batch of Adds in one `EditAsync` call.
   - When applied: go to the list, with a notification "8 turnouts added".
   - When refused:
     - Nothing is added.
     - Each preview row whose id has messages (`MessagesFor` with that row's id) shows them under the row.
     - Messages about no row go in `CheckerMessages` above the table.

- [ ] **Step 1: Write the failing tests**
  - The preview for `t#`, 1, 3, 10 shows `t1 10`, `t2 11`, `t3 12`.
  - Each problem text replaces the preview and disables Add.
  - Add sends one `EditAsync` with three Adds, each with the connection, area and start-up chosen.
  - Refused with `("duplicate id 't2'", null, "t2")` and
    `("turnout 't3': connection 'sim' address 12 is already turnout 'x'", "turnouts", "t3")`: those two rows show
    their messages, `t1` shows none, and nothing is reported as added (Review Focus 4).
  - Sensors: the first number goes into `number`.

- [ ] **Step 2: Run and see them fail.** `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~AddRangeTests`

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run all Web tests.** Expected: PASS.

- [ ] **Step 5: Commit**: `web: add a numbered range of turnouts, lights or sensors in one go`

---

### Task 6: Signals: the form and the `why` panel

**Files:**
- Create: `src/DCCRailway.Web/Editing/SignalFields.razor`, `SignalWhy.razor`
- Modify: `src/DCCRailway.Web/Pages/AccessoryItem.razor`
- Test: `test/DCCRailway.Web.Test/SignalFormTests.cs` (new)

**Interfaces:**
- Consumes:
  - `IRailwayControl.SignalCatalogAsync` (Task 1), `ExplainSignalAsync`, `SetSignalAsync`, `ReleaseSignalAsync`.
  - `ItemEditor<MastConfig>` and `EditFrame` (Task 4).
- Produces:
  - `SignalFields`, as the other fields components, plus `[Parameter] SignalCatalog? Catalog`.
  - `SignalWhy`, with `[Parameter, EditorRequired] string SignalId` and `[Parameter] SignalCatalog? Catalog`.

The fields:
1. Id, Name, Area, Note, as for the other kinds.
2. Signal system: a drop-down of the catalog's systems, shown as `demo (rule book)` or `three-lamp (signal system)`.
   - A value the catalog does not have stays selected, shown as `<id> (not found)`.
   - A book with an `Error` shows it under the drop-down.
3. Heads: a list, each head in its own bordered group headed with its name.
   - The fields of a head:
     - Name.
     - Driver: "Lamp outputs (one output per lamp)" → `lamp-outputs`, or "Aspect decoder (a number per aspect)" →
       `aspect-decoder`.
     - Connection.
     - Flash period (ms, default 1000).
     - For lamp outputs: "One lamp at a time (searchlight)" → `style: "searchlight"`, and a row per lamp (lamp
       colour, output number), with "Add a lamp".
     - For an aspect decoder: Address, and a row per aspect of the system (aspect name, number), with "Add an
       aspect".
     - "Remove head".
   - "Add a head" adds one.
   - "Fill heads from the signal system" appears when the system is in the catalog and the signal has no heads. It
     adds one lamp-outputs head per catalog head, named as there, with its lamps listed and their numbers blank,
     on the first connection.
   - A lamp or aspect row with a blank number is left out of the item. The checker then reports the missing
     mapping in full.
4. Rules, only when the system is a rule book:
   - "Pattern": a drop-down of the book's patterns plus "None: the signal is set by hand".
   - With a pattern chosen, there is one row per slot, labelled `next (block)`, with a drop-down of the layout's
     blocks, turnouts or signals by the slot's kind (id and name). A slot of unknown kind gets a text box.
   - The item's `rules` is `pattern` plus each slot that has a value. A slot left blank is left out.
   - Changing the pattern drops the old pattern's slots.
5. The catalog:
   - It is fetched when the page opens, and again on every `StateKind.Config` wake.
   - A failed fetch leaves the drop-downs as plain text boxes and says "Signal systems could not be read: <message>".
     The form still saves.

The `why` panel shows only when editing, beside the fields on a wide screen and below them on a phone. It is
headed "Why it shows this" and contains:
- The aspect, with "held by hand" or "set by its rules", and "not yet sent to the signal" when not `InStep`.
- The rule:
  - `Rule book demo, pattern block-signal, line 12`, or "No rule matched, so it shows the book's stop aspect".
  - Nothing when the signal has no rules.
- Each slot as a line, `next = B occupied`, from `SignalExplanation.Slots`.
- `Error` in full when set.
- "Hold at" (a drop-down of the system's aspects) with "Hold", calling `SetSignalAsync`.
- "Release to its rules" when the signal is held and has rules, calling `ReleaseSignalAsync`.
- Failures show in a Radzen notification.

The panel re-asks `ExplainSignalAsync` when its signal wakes. One request runs at a time; a wake during a request
asks once more after it. While the link is not live, it shows "not known" and asks nothing.

- [ ] **Step 1: Write the failing tests**
  - With the demo catalog, a new signal on `demo` → "Fill heads from the signal system" gives heads `top` (lamps green,
    yellow and red) and `bottom` (red, green and yellow), with blank numbers.
  - Filling in the numbers and saving sends a `MastConfig` whose heads match the demo's `before-A`.
  - Choosing pattern `turnout-signal` shows five slot rows, with the kinds in their labels; the `turnout` row
    offers only turnouts.
  - Switching to `block-signal` drops `turnout`, `diverging` and `divSignal` from the saved rules.
  - Editing `A-end` and changing only its name keeps heads, rules and note exactly.
  - A system id not in the catalog stays selected as "(not found)", and saving keeps it.
  - A catalog fetch that throws leaves text boxes and the message; save still works.
  - `why`:
    - The fake's explanation shows the aspect, rule line and slots.
    - A `SignalStateChanged` for the signal asks again; one for another signal does not.
    - Two wakes during one request cause exactly one more request.
    - "Hold" calls `SetSignalAsync("A-end", "Stop")`; "Release to its rules" calls `ReleaseSignalAsync`.
    - Link lost shows "not known".

- [ ] **Step 2: Run and see them fail.** `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~SignalFormTests`

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run all Web tests, then** `scripts/test.sh --e2e`. Expected: PASS.

- [ ] **Step 5: Commit**: `web: define signals against existing systems and rule books, and see why a signal shows what it shows`

---

### Task 7: The Routes page and the yard-ladder grid

**Files:**
- Create: `src/DCCRailway.Web/Pages/Routes.razor`, `src/DCCRailway.Web/State/Ladder.cs`
- Modify: `src/DCCRailway.Web/Components/RouteChip.razor`, `fascia.css`
- Test: `test/DCCRailway.Web.Test/RoutesPageTests.cs` (new)

**Interfaces:**
- Consumes: `Board`, `AreaFilter`, `SearchBox`, `RouteChip`.
- Produces:
  - `RouteChip` gains:
    - `[Parameter] string? Href`: when set, the chip is a link to it, with the same label and state words, and
      does not set the route.
    - `[Parameter] string? Text`: when set, it replaces the visible label. The accessible name still says
      `Route <id> <name>, <words>`.
  - `public static class Ladder` (in `State/`, pure):
    - `LadderGrid? Of(IReadOnlyList<RouteConfig> group)`
    - `public sealed record LadderGrid(IReadOnlyList<string> Froms, IReadOnlyList<string> Tos, IReadOnlyDictionary<(string From, string To), IReadOnlyList<string>> Cells);`
    - It gives null unless every route of the group has both `From` and `To`.
    - Froms and Tos are trimmed, compared ignoring case, and kept in first-seen config order.
    - A cell lists the route ids in config order.

The page:
1. The heading is "Routes".
2. The controls are `AreaFilter`, `SearchBox`, "Add a route", and a switch "Tap a route to edit it".
   - Area, search and switch live in the address (`?area=&q=&edit=1`).
3. Routes are grouped by area, as on the Status board. Within an area:
   - Each `Group` (trimmed, ignoring case, in first-seen order) gets a sub-heading.
   - Routes with no group come first, with no sub-heading.
4. A group for which `Ladder.Of` gives a grid is drawn as a table:
   - The caption is the group's name.
   - Row headers are the Froms; column headers are the Tos.
   - Each cell holds the route chips for that pair, with `Text` set to the route's name, or else its id. An empty
     cell shows "—".
   - The table scrolls sideways in its own box, with the From column sticky.
5. Any other group, and the routes with no group, are a row of chips.
6. With the switch on, every chip gets `Href="/routes/{id}?return=…"`. With it off, a tap sets the route, as on
   the Status board.
7. Search matches the id, name, area, group, from and to.
8. The page re-reads on a `StateKind.Config` wake. Chips watch their own routes.

- [ ] **Step 1: Write the failing tests**
  - `Ladder.Of`:
    - A group of four routes (Main→Track 1, Main→Track 2, Loop→Track 1, Loop→Track 2) gives Froms
      `[Main, Loop]`, Tos `[Track 1, Track 2]` and four cells.
    - One route without `To` gives null.
    - "main" and "Main " are one From.
    - Two routes for one pair share a cell, in config order.
  - Page:
    - Grouping by area, then group.
    - The ladder table's headers and cells.
    - A tap sets the route (`SetRouteAsync` once).
    - With `edit=1` the chips are links to `/routes/{id}?return=…` and a tap sets nothing.
    - Search for a `To` value keeps only the routes that match.
    - A route event re-renders its chip only.

- [ ] **Step 2: Run and see them fail.** `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~RoutesPageTests`

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run all Web tests, then** `scripts/test.sh --e2e`. Expected: PASS.

- [ ] **Step 5: Commit**: `web: the Routes page, by area and group, with yard ladders as a grid`

---

### Task 8: The route page and its steps

**Files:**
- Create: `src/DCCRailway.Web/Editing/RouteFields.razor`, `RouteSteps.razor`, `src/DCCRailway.Web/Pages/RouteItem.razor`
- Test: `test/DCCRailway.Web.Test/RouteFormTests.cs` (new)

**Interfaces:**
- Consumes: `ItemEditor<RouteConfig>` and `EditFrame` (Task 4), `RouteChip`.
- Produces:
  - `@page "/routes/{Id}"` and `@page "/add/routes"`.
  - `RouteSteps`, with `[Parameter] IReadOnlyList<RouteTurnout> Steps` and
    `[Parameter] EventCallback<IReadOnlyList<RouteTurnout>> StepsChanged`.

The fields:
- Id, Name, Area.
- Group (text, with the layout's groups suggested).
- From, To.
- Step time (ms, blank for the layout's default; the hint says "Blank uses the layout's 250 ms", from
  `ConfigSnapshot.RouteStepMs`).
- Note.

Steps, as an ordered list:
- Each row has:
  - its number;
  - a Turnout drop-down of the layout's turnouts (id and name);
  - a Position choice of Normal or Thrown (`normal`, `thrown`);
  - "Move up", "Move down" and "Remove". Their accessible names are "Move step 2 up", and so on, and the move
    buttons are disabled at the ends.
- "Add a step" appends a row: the first turnout not already in the route, set to Normal.
- A turnout already used in another row is still offered. The checker reports "listed twice".
- The order is the order the server sets them in.

While editing, the page shows the `RouteChip` for the saved route at the top, under "Set this route". It sets the
route as it is saved, not the unsaved form.

- [ ] **Step 1: Write the failing tests**
  - Editing `A-to-B` and changing only its `To` keeps the steps, `stepMs`, group and note exactly.
  - "Move step 2 up" swaps steps 1 and 2 in the saved item; the ends' buttons are disabled.
  - "Remove" drops the row; "Add a step" appends the first unused turnout at Normal.
  - A blank step time saves `stepMs` absent; `0` saves 0.
  - The refused reply `route 'A-to-B': has no turnouts` shows under "Not saved".
  - Add sends one Add; a rename sends `[Rename, Update]`.

- [ ] **Step 2: Run and see them fail.** `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~RouteFormTests`

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run all Web tests.** Expected: PASS.

- [ ] **Step 5: Commit**: `web: edit a route and its steps in order`

---

### Task 9: An open tab notices a newer app

**Files:**
- Create: `src/DCCRailway.Web/State/AppVersion.cs`, `src/DCCRailway.Web/Shell/NewerAppBar.razor`
- Modify:
  - `src/DCCRailway.Web/Shell/MainLayout.razor` (the bar under the link banner)
  - `src/DCCRailway.Web.Wasm/DCCRailway.Web.Wasm.csproj`, `Program.cs`
  - `README.md` (Web app)
- Test: `test/DCCRailway.Web.Test/NewerAppTests.cs` (new), `test/DCCRailway.Server.Test/StaticFileTests.cs`

**Interfaces:**
- Produces:
  - `public interface IAppVersionSource { Task<string?> ReadAsync(CancellationToken ct); }`. It returns the served
    app's version, trimmed, or null when there is none to read.
  - `public sealed class HttpAppVersionSource(HttpClient http) : IAppVersionSource`:
    - `GET app-version.txt`, with `SetBrowserRequestCache(BrowserRequestCache.NoStore)`.
    - A 404, any other failure, or an empty body gives null.
  - `NewerAppBar`:
    - `[Parameter] TimeSpan CheckInterval` (default 10 minutes).
    - It reads its version once when it starts: that is the app this tab is running.
    - When that first read gives null, it never checks again and never shows.
    - Otherwise it reads again each time the link becomes `Live` after not being live (a server restart), and
      every `CheckInterval`.
- The `.csproj` target `WriteAppVersion`, `AfterTargets="Publish"`, writes `$(PublishDir)wwwroot/app-version.txt`
  holding `$([System.Guid]::NewGuid())`. A plain build writes nothing, so a development run never shows the bar.

When the served version differs from the tab's:
- A `role="status"` bar says "A newer version of the app is on the server.", with "Reload" and "Not now".
- "Reload" reloads the page (`NavigateTo(Uri, forceLoad: true)`).
- "Not now" hides it until the served version changes again.

- [ ] **Step 1: Write the failing tests**
  - Same version: no bar.
  - The version changes, then the link goes Lost → Live: the bar shows.
  - "Not now" hides it; the same served version later keeps it hidden; a third version shows it again.
  - A first read of null: no read on Live, no bar.
  - A read that throws later: no bar, and the next check works.
  - "Reload" navigates with `forceLoad`. Use bUnit's `NavigationManager`; the navigation's `forceLoad` flag is
    true.
  - The interval timer is checked with a 50 ms `CheckInterval`.
  - `StaticFileTests`: `app-version.txt` in the web root is served with `Cache-Control: no-cache`; a missing one
    is 404.

- [ ] **Step 2: Run and see them fail.** `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~NewerAppTests`

- [ ] **Step 3: Implement**, and check that `dotnet publish src/DCCRailway.Web.Wasm -c Release -o <scratch dir>`
  leaves `wwwroot/app-version.txt` holding a GUID.

- [ ] **Step 4: Run the Web and Server suites, then** `scripts/test.sh --e2e`. Expected: PASS.

- [ ] **Step 5: Commit**: `web: an open tab offers to reload when the server has a newer app`

---

### Task 10: End to end: the demo's accessories and routes rebuilt from the browser, and the docs

**Files:**
- Create: `test/DCCRailway.Web.E2E/AccessoriesTests.cs`, `test/DCCRailway.Web.E2E/RoutesTests.cs`
- Modify: `README.md` ("Web app" and the API table), `test/DCCRailway.Web.E2E/ServerProcess.cs` (only if it cannot
  already start on a given folder)
- Test: the E2E project

**Interfaces:** consumes `ServerProcess.StartAsync` from Phase 0.

- [ ] **Step 1: Write the end-to-end tests**
  - **The phase's "ends with":**
    - The test writes a folder holding the demo's `railway.json`, `connections.json`, `locos.json`,
      `signal-systems.json` and `rules/demo.rules`, and nothing else.
    - Through the browser only, it adds the demo's turnouts, sensors, blocks, signals and routes. It uses Add a
      range for sensors where the demo's numbering allows, the signal form's "Fill heads from the signal system",
      and the route steps editor.
    - For each kind, `GET /api/{kind}` then equals the demo's file. Compare by deserializing both into the config
      records with `ApiJson.Options`, serializing them again, and comparing the JSON with object keys sorted (lamp
      and aspect maps may come back in another order), item by item in config order.
  - Rename turnout `t1` to `t10` on a copy of the demo: routes `A-to-B` and `A-to-C` and signal `A-end` now name
    `t10` (read back through the API).
  - Remove block `B` on the demo: the refusal shows under "Not saved", naming `signal 'A-end'`, and `B` is still
    there.
  - On the demo, signal `before-A`'s page shows "Why it shows this" with the rule line. After
    `POST /api/sim/blocks/A {occupied:true}`, the aspect becomes Stop within 2 s.
  - The Routes page on a generated layout with a group of 12 routes (3 froms × 4 tos) shows the 3 × 4 grid.
    Tapping a cell's chip sets the route.
  - **Phone:** at 390 px wide, on the Accessories list, the turnout form, the signal form and the Routes page with
    the grid:
    - The document does not scroll sideways.
    - Every button and input is at least 44 px tall (Review Focus 5).

- [ ] **Step 2: Run** `scripts/test.sh --e2e` three times in a row. Expected: PASS each time.

- [ ] **Step 3: README**
  - In "Web app": the Accessories list, item pages, add a range, the signal form and `why` panel, the Routes page
    and ladder grid, the steps editor, and the newer-app bar.
  - In the API table: `GET /api/signal-catalog`, with an example reply.

- [ ] **Step 4: Run** `scripts/test.sh`. Expected: PASS.

- [ ] **Step 5: Commit**: `web: end-to-end tests for defining the layout from the browser, and the README`

---

## Done when

- On `dcc-server` with the demo layout:
  - Every turnout, light, sensor, block, signal and route can be listed by area, searched, added, edited, renamed
    and removed from the browser.
  - A refused edit shows the checker's messages in full on its form.
  - A signal's page says why it shows what it shows, live.
- Starting from a folder holding only the demo's settings, connections, locos, signal system file and rule book, the
  demo's accessories and routes are rebuilt from the browser and match the sample files.
- A tab left open on an older app offers to reload after the server is updated.
- `scripts/test.sh` passes. `scripts/test.sh --e2e` passes three times in a row.
