# R4a: lists as tables with a details panel — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Accessories (§2, §2b), Roster (§2c), the Status board (§3) and Connections (§8) rebuilt to the prototype: one
page shape (title with actions, tabs with counts, search and filter on one line, a fixed-width table, the picked row's
details on the right), Status as squares by area, Connections as same-shape cards.

**Architecture:** A small set of list parts in `Components/Lists` (tabs, filter row, details card) and CSS for the page
grid and each table kind's column widths. Each page keeps its logic (address, re-reads on a config wake, chips watching
their own items) and swaps its Radzen grid for a plain `table.dcc-list`. Status keeps its behaviour and is re-laid out;
its chips are drawn as squares by CSS.

**Tech Stack:** .NET 11, Blazor WASM, bUnit, NUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-23-web-refresh-design.md` (rules 1, 4, 5, 8; Screens §2, §2b, §2c, §3, §8).
Prototype: `docs/superpowers/mockups/2026-12-23-refresh/prototype.html`, sections `s-2`, `s-2b`, `s-2c`, `s-3`, `s-8`.

R4 is split in two (ruling): **R4a** (this plan) and **R4b** (Routes and the yard ladder §11, Layouts and the switcher
§4b with the server not needing `--layouts`, the unmocked list pages). §1 Run trains needs nothing here: R2 built the
plan and its header; R7 builds the throttles beside it.

## Global Constraints

- Every dotnet command starts with `export PATH=$HOME/.dotnet:$PATH`; `dotnet test` runs with `< /dev/null`; E2E needs `DCC_E2E=1`.
- Same kind, same shape: every accessory table uses `table-layout: fixed` and the widths 21% / 11% / 24% / 11% / 12% / 11% / 132px; the roster table 20% / 16% / 11% / 17% / 15% / 11% / 76px.
- Rows 42 px; long text ends in "…" with the full text in `title`; a fact that does not apply is "—" (`.is-none`).
- Lamps: green on, red off, grey dashed not known; amber only for occupied. Words for states come from the style (`Chips.Words`).
- The details panel is 260 px wide, 12 px from the table (`grid-template-columns: minmax(0,1fr) 260px; gap: 12px`). Below 700 px it goes under the table.
- Section tiles keep their fixed colours. No inline colour styles.
- Never commit `DCCRailway.sln.DotSettings.user`. Commit trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. A selected item that disappears (deleted on another device, or filtered out by the search): the details panel shows the first shown row, or nothing when no row is shown — never a stale item or a throw. Test: `Accessories: A_picked_item_that_goes_falls_back_to_the_first_row` (Task 2).
2. An empty kind or a search that matches nothing: the table is replaced by the existing words ("No turnouts yet", "Nothing here matches") and no details panel is drawn. Test: `Accessories: An_empty_kind_has_no_details_panel` (Task 2).
3. Long names and wiring (40 characters) do not widen a column or wrap a row: measured by `LayoutRules` at 1300 and 390 (Task 6).
4. The link lost: every Now lamp is grey dashed and says the style's not-known word; the Close / Throw and Off / On segments are disabled. Test: `Accessories: Turnout_actions_are_disabled_while_the_link_is_lost` (Task 2).
5. A connection with no version, no port and no AIUs: its card has the same four rows, each "—", and the same height as its neighbours. Test: `Connections: Every_card_has_the_same_four_facts` (Task 5) and the height check (Task 6).

---

### Task 1: The list parts

**Files:**
- Create: `src/DCCRailway.Web/Components/Lists/ListTabs.razor`, `ListFilter.razor`, `DetailsCard.razor`
- Modify: `src/DCCRailway.Web/wwwroot/css/dcc.css` (append an "R4a lists" block)
- Test: `test/DCCRailway.Web.Test/ListPartsTests.cs`

**Interfaces — Produces:**
- `ListTabs`: `[Parameter] IReadOnlyList<ListTab> Tabs`, `[Parameter] string Label` (aria-label of the nav). `public sealed record ListTab(string Title, int? Count, string Href, bool On)`. Renders `nav.dcc-toolbar.dcc-list-tabs[aria-label]` with one `a.dcc-b.dcc-b--sm` per tab, text `"{Title}, {Count}"` (just `Title` when Count is null), `dcc-b--on` and `aria-current="page"` on the one that is on.
- `ListFilter`: `[Parameter] string? Search`, `EventCallback<string?> SearchChanged`, `string Placeholder`, `IReadOnlyList<ListTab> Filters` (area or kind filters, may be empty), `RenderFragment? End` (right-hand content such as Sort). Renders `div.dcc-toolbar.dcc-list-filter` holding `label.dcc-fsearch` (a search glyph and an `input type=search` with the placeholder, `aria-label` = placeholder), then the filters as `a.dcc-b.dcc-b--sm`, then a flex gap and `End`.
- `DetailsCard`: `[Parameter] string Title`, `IReadOnlyList<(string Label, string? Value)> Facts`, `RenderFragment? Buttons`, `RenderFragment? Top` (a photo). Renders `aside.dcc-card.dcc-details[aria-label="{Title}"]`: `Top`, `div.dcc-card-h > span.dcc-card-h-title[title]`, `dl.dcc-kv` (a null or blank value is `dd.is-none` "—"), `div.dcc-details-buttons` with `Buttons`.
- CSS: `.dcc-listpage` (the grid above), `.dcc-list-foot` (12px muted, `padding: 8px 10px 6px`), `.dcc-fsearch` (search box, 200px, 30px tall), `.dcc-kv` (dt 12px muted 600 above dd 13px, `gap 2px 0`, dd ellipsised), `.dcc-list[data-kind="accessories"]` and `[data-kind="roster"]` widths via `th:nth-child(n)`, `.dcc-badge` (46px wide, 22px tall, white 700 12px on the loco's colour, radius 5px), `.dcc-lampword` (lamp dot then word, inline-flex gap 6px).

- [ ] **Step 1: Failing tests** in `ListPartsTests`:
  - `Tabs_say_title_and_count_and_mark_the_one_on`: tabs (Turnouts, 2, on) (Lights, 0) (Stock, null) → texts `["Turnouts, 2", "Lights, 0", "Stock"]`; only the first has `dcc-b--on` and `aria-current="page"`.
  - `Filter_reports_what_is_typed`: input "t1" → SearchChanged got "t1"; placeholder and aria-label "Name or address".
  - `Details_show_a_dash_for_a_missing_fact`: facts (Moves, "Accessory 1 on sim") (Used by, null) → second `dd` has `is-none` and text "—"; title in `.dcc-card-h-title` and its `title` attribute.
- [ ] **Step 2:** run, expect compile failure / FAIL.
- [ ] **Step 3:** write the three parts and the CSS.
- [ ] **Step 4:** run `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~ListPartsTests`, expect PASS.
- [ ] **Step 5:** commit "R4a: list parts".

### Task 2: Accessories

**Files:**
- Modify: `src/DCCRailway.Web/Pages/Accessories.razor` (Radzen tabs and grid replaced)
- Create: `src/DCCRailway.Web/Pages/AccessoryRows.cs` (each kind's columns and details, pure functions over the snapshot)
- Test: `test/DCCRailway.Web.Test/AccessoriesPageTests.cs` (rewritten where it reads the old grid), `test/DCCRailway.Web.Test/AccessoryRowsTests.cs`

**Interfaces:**
- Consumes: Task 1's parts; `Chips.Words`, `Chips.Say`, `StateWords`, `Lamp`, `Segments`.
- Produces: `internal static class AccessoryRows` with `record Cells(string Name, string? Area, string? Wired, string? A, string? B)`; `static string[] Headings(StateKind kind)`; `static Cells Of(RailwaySnapshot s, BoardItem item)`; `static IReadOnlyList<(string, string?)> Facts(RailwaySnapshot s, BoardItem item, StateWords words)`.

Page shape (prototype `s-2`, `s-2b`):
- `PageHeader(Section.Accessories, "Accessories")` with `a.dcc-b.dcc-b--primary` "+ Add a {noun}" and, for turnouts, lights and sensors, `a.dcc-b` "Add several" (the range page). Signals keeps its "Signal systems" link as a plain `a.dcc-b`.
- `ListTabs` for the six kinds, "Turnouts, 2" … in the order Turnouts, Lights, Sensors, Signals, Blocks, Turntables (the prototype's order; signals before blocks — a change from today).
- `ListFilter` with placeholder "Name or address", filters "All areas" then each area "Main line, 1" (counts of this kind), each a link that sets `?area=`.
- `div.dcc-listpage`: `div.dcc-card.dcc-card--list` with `table.dcc-list[data-kind=accessories]`, then `p.dcc-list-foot` "Showing N of M."; and the `DetailsCard`.
- Rows in the existing order (area groups, "No area" last, natural id order). No group header rows (the prototype has none; the Area column says it).
- Columns (headings exact):
  - Turnouts: Name, Area, Wired to, Feedback, Routes, Now, (action) — Wired "sim, accessory 1"; Feedback the sensor id or "—"; Routes the names of routes that set it, joined ", ", or "—"; action `Segments` Close / Throw (the style's words, `Chips.Say(words.Turnout(...))` capitalised) setting the turnout.
  - Lights: Name, Area, Wired to, Group, Used by, Now, action Off / On — Group "—" (lights have no group yet); Used by the panels that show it, or "—".
  - Sensors: Name, Area, Wired to, Sensor no., Used by, Now, action "Show on plan" — Wired "sim, input 3" or "NCE PowerCab, AIU cab 4, input 8"; Sensor no. the number or "—"; Used by the blocks it detects and turnouts it is feedback for ("Block C, t2 feedback").
  - Signals: Name, Area, Wired to, Mast, Protects, Now, action "Hold at stop" (existing hold call; "Let go" while held) — Wired the first head's "connection, accessory N"; Mast "2 heads, {system}"; Protects "—" (not known yet).
  - Blocks: Name, Area, Detector, Length, Train, Now, action "Show on plan" — Detector the sensor ids; Length "1.2 m" from `BlockConfig.Length` (metres, one decimal) or "—"; Train the loco in it when known, else "—".
  - Turntables: Name, Area, Wired to, Bays, Bridge, Now, action "Turn to ▾" (a select of its bays, the existing turn call) — Bridge "—".
- Name cell: `b` with the name, else the id; `title` the id and name. Now cell: `span.dcc-lampword` with `Lamp` and the word (the chip's word; turnout thrown uses `LampState.On` with the `thrown` modifier from R1: `dcc-lampdot--thrown`).
- Picking: a row click (or Enter on the focused row, `tabindex=0`) picks it: `tr.is-selected`, `aria-selected="true"`, and the address gets `?item={id}` (replace). With no `item`, or one not shown, the first shown row is picked.
- Details (headings exact; values from the snapshot, "—" when not known):
  - Turnout: Moves "Accessory 1 on sim"; Position reported by — the feedback sensor's id, else "Nothing yet. Shown as last commanded."; When the layout starts "Set to closed" / "Set to thrown" / "Left as it is"; Used by "2 routes" / "1 route" / "—". Buttons Show on plan, Edit.
  - Light: Switches "Accessory 20 on sim"; When the layout starts "Off" (or "On" when inverted); Group "—". Buttons Show on plan, Edit.
  - Sensor: Reads "Input 3 on sim" or "Input 8 of the AIU at cab 4 (sensor 55)"; Changed "—"; Used by as the column. Buttons Show on connection, Edit.
  - Signal: Shows the aspect (or not-known word); Rule book the system id; Held by hand "Yes" / "No". Buttons Why this aspect?, Edit.
  - Block: Detected by the sensors; Train as the column; Joins "—". Buttons Show on plan, Edit.
  - Turntable: Bays "13, numbered from the lead"; Turns by "{connection}"; Now the bay it is at. Buttons Show on plan, Edit.
  - Edit goes to the item page (existing address with `return`); Show on plan goes to `run`; Show on connection to `connections/{id}`; Why this aspect? to the item page's `#why`.
- Phone (< 700 px): the Area, the fourth and fifth columns are hidden (`.dcc-col-hide-phone`); the details card follows the table.

- [ ] **Step 1: Failing tests** (`AccessoryRowsTests`): `Turnout_cells_follow_the_prototype` (t1 on sim address 1, feedback C-occ, routes "A to B" and "A to C" → `("t1 Main crossover"…, "Main line", "sim, accessory 1", "C-occ", "A to B, A to C")`); `Sensor_wired_to_names_the_aiu` ("NCE PowerCab, AIU cab 4, input 8"); `Block_length_is_metres_to_one_place` (1.2 → "1.2 m", null → null); `Headings_per_kind` (each list above).
- [ ] **Step 2: Failing tests** (`AccessoriesPageTests`, rewritten): `Tabs_carry_counts_in_the_prototypes_order`; `The_table_has_the_kinds_headings`; `Picking_a_row_shows_its_details_and_puts_it_in_the_address`; `A_picked_item_that_goes_falls_back_to_the_first_row`; `An_empty_kind_has_no_details_panel`; `Turnout_actions_are_disabled_while_the_link_is_lost`; `Close_and_throw_say_the_styles_words` (Heritage → Normal / Reverse); `Showing_n_of_m_follows_the_search`. Keep the existing behaviour tests (address, area, search, re-read on config, no render for an item event), updating only their selectors.
- [ ] **Step 3:** run, expect FAIL.
- [ ] **Step 4:** implement `AccessoryRows` and the page.
- [ ] **Step 5:** run `dotnet test test/DCCRailway.Web.Test`, expect all PASS.
- [ ] **Step 6:** commit "R4a: Accessories as a table with details".

### Task 3: Roster

**Files:**
- Modify: `src/DCCRailway.Api/Service/Config/RailwayConfig.cs` (`LocoConfig.Decoder`), `src/DCCRailway.Web/Pages/Roster.razor`
- Modify: `src/DCCRailway.Web/Editing/LocoFields.razor` (a "Decoder" text field, after Address)
- Test: `test/DCCRailway.Web.Test/RosterPageTests.cs`, `test/DCCRailway.Api.Test/` round-trip of `decoder`

**Interfaces:** `LocoConfig.Decoder` — `string?`, written as `decoder`, omitted when null: "the decoder fitted, e.g. ESU LokSound 5 (optional)".

Page shape (prototype `s-2c`):
- `PageHeader(Section.Roster, "Roster")` with `a.dcc-b` "Import from JMRI" (the import page), `a.dcc-b` "Read a loco on the programming track" (the decoder page with no loco), `a.dcc-b.dcc-b--primary` "+ Add a loco".
- `ListTabs`: "Locos, N" (on), "Rolling stock, N" (`stock`), "Consists, N" (`trains`).
- `ListFilter`: placeholder "Name, number or address"; filters All, On the layout (speed known and not 0), then one per tag in use (today's tag filter, e.g. Steam, Diesel); `End` = the existing sort as `select.dcc-b.dcc-b--sm` "Sort: …".
- `table.dcc-list[data-kind=roster]`: Name (`span.dcc-badge` with the road number or address, coloured by a fixed palette indexed by the loco's position, then `b` name or id), Railway and number ("CN 4204, GP9" from road, number and name; "—"), Address ("4204, long" / "3, short"), Decoder (`Decoder` or "—"), Runs through ("sim, 128 steps"; the connection, or "the first connection"), Now (lamp on "Running" when speed > 0, off "Stopped" when 0, not known), action `a.dcc-b.dcc-b--sm.dcc-b--primary` "Drive" (`throttle?loco=`).
- Details: Top = the photo (`img` when `Image` is set, else `div.dcc-photo-empty` "No photo"), 120px tall; facts Railway and number, Decoder, Functions ("27 named of F0 to F28" from the named functions, "None named"), Last run "—"; buttons Drive (primary), Decoder settings, Edit.
- Picking as Task 2 (`?loco=` is taken by the throttle link, so `?item=`).

- [ ] **Step 1: Failing tests:** `LocoConfig_round_trips_its_decoder` (Api.Test); `Roster_has_the_prototypes_columns`; `A_loco_row_reads_like_the_prototype` (`["4204 GP9", "CN 4204, GP9", "4204, long", "ESU LokSound 5", "sim, 128 steps", "Stopped", "Drive"]`); `Picking_a_loco_shows_its_photo_box_and_facts`; `The_tag_filters_narrow_the_rows`; `On_the_layout_shows_moving_locos`. Existing roster tests have their selectors updated.
- [ ] **Step 2:** run, expect FAIL.
- [ ] **Step 3:** implement.
- [ ] **Step 4:** run all Web and Api tests, expect PASS.
- [ ] **Step 5:** commit "R4a: Roster as a table with details".

### Task 4: Status board

**Files:**
- Modify: `src/DCCRailway.Web/Pages/Status.razor`, `src/DCCRailway.Web/Components/StatusSummary.razor` (title pills), `dcc.css`
- Test: `test/DCCRailway.Web.Test/StatusPageTests.cs`

Layout (prototype `s-3`):
- `PageHeader(Section.Status, "Status")` with pills: `span.dcc-pill.dcc-pill--amber` "1 block occupied" / "N blocks occupied" when any; `span.dcc-pill.dcc-pill--good` "● 1 train running" / "N trains running" when any. The summary line of counts stays under the title (`.dcc-counts`).
- The controls (area, search, only what needs attention, reset turnouts) stay, as one `ListFilter`-styled toolbar under the title (ruling: the prototype does not show them; they are today's features).
- `div.dcc-listpage`: main column `div.dcc-status-main` (grid gap 10px) with cards Turnouts, Blocks, Signals, then Lights and Turntables when the layout has them; side column with cards Routes, Trains moving, Connections.
- A main card: `div.dcc-card-h` "Turnouts, 2, 1 thrown" (kind, total, and for turnouts "N {thrown word}", blocks "N {occupied word}"), with "Tap one to change it." as `dcc-card-h-note` on Turnouts; then per area `div.dcc-grp` "Main line, 1" and `div.dcc-squares` holding the chips.
- Squares: inside `.dcc-squares` a chip is a 2-line box (min-width 64px, 46px tall, radius `var(--dcc-radius)`, id bold 13px over the state 11.5px); `--thrown` soft accent fill with accent edge; `--occupied` amber tint with amber edge (and the block's train in the state line when known — today's chip text); `--unknown` dashed grey edge. Signals show their lamp dot before the aspect.
- Side cards: Routes as `span.dcc-b.dcc-b--sm` chips (the existing RouteChip, on = set); Trains moving (the existing TrainsMoving, each with a red Stop); Connections, one line each: lamp, id, and "· AIU cab N" when it has AIUs.

- [ ] **Step 1: Failing tests:** `The_title_says_how_many_blocks_are_occupied_and_trains_running`; `Turnouts_card_heading_counts_the_thrown_in_the_styles_word`; `Chips_sit_in_squares_grouped_by_area`; `Routes_trains_and_connections_are_down_the_side`. Existing behaviour tests keep their assertions; selectors change.
- [ ] **Step 2:** run, expect FAIL.
- [ ] **Step 3:** implement.
- [ ] **Step 4:** run all Web tests, expect PASS.
- [ ] **Step 5:** commit "R4a: Status board as squares by area".

### Task 5: Connections

**Files:**
- Modify: `src/DCCRailway.Web/Pages/Connections.razor`, `dcc.css`
- Test: `test/DCCRailway.Web.Test/ConnectionsPageTests.cs`

Layout (prototype `s-8`):
- `PageHeader(Section.Connections, "Connections")` with `span.dcc-pill.dcc-pill--good` "● N linked", `span.dcc-pill.dcc-pill--bad` "● N not linked" (only when some are not), `a.dcc-b` "Look for hardware on this computer" (the existing look-for page/action), `a.dcc-b.dcc-b--primary` "+ Add a connection".
- `ListTabs` filters: All, Command stations, Feedback, Listeners — each with its count; a connection's group comes from its plugin's kind (existing plugin description; a plugin that is not a command station or feedback is a listener).
- `div.dcc-grid3` (three equal columns, gap 12px; two below 1100px, one below 700px) of `div.dcc-item.dcc-conn-card`, one per shown connection:
  - `div.dcc-ihead`: the connections tile, `b.dcc-conn-name[title]` (ellipsised), `span.dcc-lamp-text` lamps "Link" and "Power" (green / red / grey dashed).
  - `dl.dcc-facts`: System (the plugin's name), Port (from the connection's settings, else "—"), Version (the command station version, else "—"), AIUs ("Cab 4 · 1 input on", several joined " · ", else "—").
  - buttons on the bottom line: Open (`connections/{id}`), Test (existing test), Disconnect while linked / Connect (good) while not.
- The last card is always `div.dcc-item.dcc-item--add`: tile in the accent, "Add a connection" and "Pick what you are connecting", a two-column grid of `a.dcc-b.dcc-b--sm`, one per plugin (opens the add page for that kind), and "Or look for hardware on this computer to find what is plugged in."
- Below: `div.dcc-listpage` with the log card "What is happening on the rails" (the existing EventLog with its Pause and filter in the card head) and, on the right, "Phones and tablets" (the existing ConnectedThrottles and ConnectPhone).
- Every card the same height: `grid-auto-rows: 1fr`.

- [ ] **Step 1: Failing tests:** `The_title_counts_linked_and_not_linked`; `Filter_tabs_count_each_kind`; `Every_card_has_the_same_four_facts` (a sim with nothing: four `dd.is-none` "—" for Port, Version, AIUs); `The_add_card_is_always_last_with_a_button_per_kind`; `A_card_offers_connect_when_not_linked`.
- [ ] **Step 2:** run, expect FAIL.
- [ ] **Step 3:** implement.
- [ ] **Step 4:** run all Web tests, expect PASS.
- [ ] **Step 5:** commit "R4a: Connections as cards".

### Task 6: Browser checks, baselines, STATUS

**Files:**
- Create: `test/DCCRailway.Web.E2E/ListRulesTests.cs`
- Modify: E2E tests that read the old markup (`AccessoriesTests`, `RosterTests`, `StatusBoardTests`, `StatusGridTests`, `ConnectionsTests`, others the run shows), `docs/superpowers/STATUS.md`, baselines.

- [ ] **Step 1:** `ListRulesTests`: for `/accessories/turnouts`, `/accessories/sensors`, `/roster`, `/status`, `/connections` at 1300×900 and 390×844: `LayoutRules.CheckAsync(page)` passes; every accessory tab's header cells have the same widths (within 1px) on every kind; the roster's headings do not wrap; the details panel is 260px wide at 1300; on Connections every card has the same height and its buttons share a bottom line.
- [ ] **Step 2:** run E2E (`DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E`), fix what fails, update tests that read old markup.
- [ ] **Step 3:** `./scripts/test.sh --update-screenshots`; view the changed baselines against the prototype; fix what differs.
- [ ] **Step 4:** STATUS: an "R4a done" paragraph; "Next: R4b".
- [ ] **Step 5:** `./scripts/test.sh`, expect all PASS; commit "R4a: browser checks, baselines and STATUS".
