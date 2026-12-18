# Web Phase 3B: Import Wizard and Backup Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The web app's side of Phase 3: an Import page that reads a file, shows what it would add or change, lets the user leave rows out and fix names and areas, and applies everything as one batch; a "Download a backup" button on Settings; the end-to-end test of the phase's "Ends with".

**Architecture:** A pure helper (`ImportRows`, in `DCCRailway.Web/State`) turns the rows the user kept into `ConfigEdit`s and sorts a refusal's messages onto rows. A page `/settings/import` (`Pages/Import.razor`) does the two steps: choose (format, connection, file) and preview (notices, rows, what cannot be imported, Import). Settings gains an "Import and backup" section; the backup is fetched through the client (it needs the token header) and handed to a small JavaScript module that saves it. 3A's server routes and client calls are used as they are.

**Tech Stack:** .NET 11, Blazor WASM (Razor class library `DCCRailway.Web`), Radzen notifications, bUnit, NUnit 4, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md` (Phase 3; "Config edits"). The 3A plan, `docs/superpowers/plans/2026-12-18-web-phase-3a-importers-and-export.md`, defines the server side used here.

## Global Constraints

- Every dotnet command is run after `export PATH=$HOME/.dotnet:$PATH`.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Nothing changes the config until Import is pressed; Import sends every kept row in one `EditAsync` call, so the checker takes all or none (spec: "nothing is applied until the client posts the batch").
- A refusal's messages are shown against their rows by kind and id; the rest above the table under "Other problems in the layout". Every text in full (spec: "Each error gains an optional `kind` and `id`... so a batch edit (add a range, an import) can show each message against the right row").
- The browser takes a file of up to 30 MB (`MaxBytes = 30_000_000`, the server's body limit), not the `InputFile` default of 512 000 bytes.
- Every user-visible text below is exact copy; tests compare it exactly.
- Pages follow the existing ones: the link watch and "Not connected to the server" reason of `AddRange.razor`, its `dcc-range-messages` row style, and `RailwaySession.RunAsync`.

## Review Focus

1. **A refused batch** (a block kept whose sensor was left out): nothing is imported, the block's row shows its message, and the page stays with the user's ticks and typing. Test: `A_refusal_shows_each_message_on_its_row_and_the_rest_above` (Task 1).
2. **A file over 30 MB** is refused in the browser and never sent. Test: `A_file_over_30_MB_is_not_sent` (Task 1).
3. **A second file after a preview** replaces the preview: its rows, ticks, typing and any refusal all start again. Test: `Choosing_another_file_starts_again` (Task 1).
4. **The link drops while previewing:** Import is disabled with "Not connected to the server" and what was typed is kept. Test: `Import_waits_for_the_server` (Task 1).
5. **A re-import's Changed row** is sent as an update of its id, never an add (an add would be refused as a duplicate). Test: `A_changed_row_is_an_update_of_its_id` (Task 1).

---

### Task 1: The Import page

**Files:**
- Create: `src/DCCRailway.Web/State/ImportRows.cs`
- Create: `src/DCCRailway.Web/Pages/Import.razor`
- Modify: `src/DCCRailway.Web/wwwroot/css/fascia.css` (table, notices, skipped list; reuse `dcc-range-*` and `dcc-grid-scroll`)
- Test: `test/DCCRailway.Web.Test/ImportRowsTests.cs`, `test/DCCRailway.Web.Test/ImportPageTests.cs`

**Interfaces:**
- Consumes (3A): `ImportProposal(Format, Items, Unchanged, Skipped, Notices)`, `ImportItem(Kind, Id, Name, Area, Address, Change, Item)`, `ImportSkipped(Kind, Id, Name, Reason)`, `ImportNotice(Text, Kind, Ids)`, `ImportChange.New|Changed`; `IRailwayServer.ProposeImportAsync(format, bytes, connection, ct)`; FakeControl's `Proposal`, `ProposalError`, `LastImport`.
- Produces:
  - `public sealed record ImportRow(ImportItem Item, bool Included, string? Name, string? Area)` with `public static ImportRow Of(ImportItem item)` (included, name and area as proposed).
  - `public static class ImportRows`:
    - `IReadOnlyList<ConfigEdit> Edits(IEnumerable<ImportRow> rows)`: the included rows in order. `New` → `ConfigEdit.Add(kind, item)`, `Changed` → `ConfigEdit.Update(kind, id, item)`. The item is the proposed JSON with `name` and `area` set to the row's (trimmed; blank removes the property). `area` is never added to a loco.
    - `(IReadOnlyDictionary<(ConfigKind Kind, string Id), IReadOnlyList<string>> ByRow, IReadOnlyList<string> Others) Messages(EditResult result, IEnumerable<ImportRow> rows)`: an `ErrorItem` belongs to a row when its id is the row's id and its kind is the row kind's path name or null; the rest are `Others`, in order. A result with no `ErrorItems` puts every error in `Others`.
    - `string Noun(ConfigKind kind)`: "Turnout", "Light", "Sensor", "Block", "Signal", "Route", "Loco"; any other kind its path name.
  - Route `/settings/import`, used by Task 2's link and Task 3's e2e test.

**The page, exact copy:**
- `<PageTitle>Import</PageTitle>`, `<h1>Import a file</h1>`.
- **Choose:** a select labelled "What the file is", options "A DCCPanelController file" (`dcc-panel`, first) and "A JMRI roster (roster.xml)" (`jmri-roster`). A select labelled "Connection for what it adds", options the layout's connection ids; it starts at the layout's default throttle connection when that is one of them, else the first; no connections sends `null`. An `InputFile` labelled "File" (`accept` ".json" or ".xml" by format), disabled with the reason "Not connected to the server" when the link is not live.
- While reading: `Reading the file…` (`role="status"`). Over 30 MB: `That file is over 30 MB, more than the server takes.` A failed proposal: `The file could not be read: {message}`. Both `class="dcc-error" role="alert"`.
- **Preview** (replaces nothing above; choosing another file starts the preview again):
  - Summary: `{file name}: {items} to add or change, {unchanged} already the same, {skipped} cannot be imported.`
  - No items: `Nothing to import: the layout already has everything in this file.` and no table or Import button.
  - Notices: `ul.dcc-import-notices`, each `li` the notice text and, when it has ids, a quiet button "Leave these out" (unticks those rows); when all its rows are already unticked the button reads "Put them back" (ticks them again).
  - Table `table.dcc-import-table` in `div.dcc-grid-scroll`, header `Import | Kind | Id | Name | Area | Address | Change`. Each row: a checkbox (`aria-label="Import {id}"`), `Noun(kind)`, the id, a text input for the name (`aria-label="Name of {id}"`), a text input for the area (`aria-label="Area of {id}"`, with the layout's areas and the proposal's as a datalist; empty cell for a loco), the address, and "New" or "Changed". After a refusal, a row with messages is followed by `tr.dcc-range-messages` (`data-for="{kind path}/{id}"`) listing them.
  - What cannot be imported: `<details class="dcc-import-skipped">`, summary `{n} cannot be imported`, a table `Kind | Id | Name | Why`.
  - Buttons: "Import {n} items" ("Import 1 item"; no rows ticked: "Import", disabled), and quiet "Choose another file", which clears the preview. Beside Import, when it cannot be pressed, the reason: `Nothing is chosen`, `Importing`, or `Not connected to the server`.
  - A refusal: `div.dcc-checker role="alert"` with `<h2>Not imported</h2>`; when any message is on a row, `<p>Nothing was imported. The rows below say why.</p>`; the rest under `<h3>Other problems in the layout</h3>` in `ul.dcc-checker-others`.
  - Applied: a notification, summary `{n} items imported` (`1 item imported`), Success, or Warning with the warnings as its detail as `AddRange` does; then go to `/status`.

- [ ] **Step 1: Write the failing `ImportRowsTests`**

  - `An_included_new_row_is_an_add_with_the_name_and_area_typed`: a turnout `NT1` row with Name "Track 1", Area "Yard" → one `ConfigEdit.Add(Turnouts, …)` whose item has `name` "Track 1", `area` "Yard" and the proposed `address`.
  - `A_changed_row_is_an_update_of_its_id`: Change `Changed` → `ConfigEdit.Update(Turnouts, "NT1", …)`.
  - `A_row_left_out_sends_nothing`: two rows, one not included → one edit.
  - `A_blank_name_or_area_is_left_out_of_the_item`: Name " ", Area "" → the item has neither property.
  - `A_loco_row_never_gains_an_area`: a loco row with Area "Yard" → no `area` property.
  - `Messages_go_to_their_rows_by_kind_and_id`: rows sensor `S1` and turnout `S1`; ErrorItems `("a","sensors","S1")`, `("b",null,"T9")`, `("c","railway",null)` → ByRow[(Sensors,"S1")] == ["a"], no entry for (Turnouts,"S1"), Others == ["b","c"].
  - `A_result_without_items_puts_every_error_above`: `EditResult.Refused(["x"])`, no ErrorItems → Others == ["x"], ByRow empty.

- [ ] **Step 2: Run them to see them fail**

  Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~ImportRowsTests"`
  Expected: build fails, `ImportRows` and `ImportRow` do not exist.

- [ ] **Step 3: Write `ImportRows.cs`.** Edit the JSON with `JsonNode.Parse(item.GetRawText())!.AsObject()` and serialize back with `JsonSerializer.SerializeToElement(node)`; kind path from `ApiJson.KindPath`.

- [ ] **Step 4: Run `ImportRowsTests`**: Expected: 7 passed.

- [ ] **Step 5: Write the failing `ImportPageTests`** (set up as `SettingsPageTests`: `FakeControl` with connections `sim` and `cab`, default `cab`; JS loose; Radzen components; render `Import` with the session's state cascaded). The fake's `Proposal` is a turnout `NT1` (New, "Track 1", "Yard", "1"), a turnout `NT2` (New, "Lamp", "Yard Signal", "2"), a sensor `NS736` (Changed, "Door", null, "47:1"), unchanged 3, one skipped signal `SH1` ("it has no heads"), and a notice `"1 turnouts named Yard Signal look like signal lamps"` with ids `["NT2"]`. Upload with bUnit's `InputFile.UploadFiles(InputFileContent.CreateFromBinary(bytes, "panel.json"))`.

  - `The_connection_starts_at_the_layouts_default`: the connection select's value is "cab".
  - `Choosing_a_file_proposes_it_with_the_format_and_connection_chosen`: choose "jmri-roster" and "sim", upload → `LastImport` is `("jmri-roster", bytes, "sim")`.
  - `The_preview_lists_the_rows_the_notices_and_what_cannot_be_imported`: summary `panel.json: 3 to add or change, 3 already the same, 1 cannot be imported.`; rows' Kind/Id/Change cells `Turnout NT1 New`, `Turnout NT2 New`, `Sensor NS736 Changed`; the notice text; skipped summary `1 cannot be imported` and its row `Signal SH1 it has no heads` (Kind, Id, Why); button "Import 3 items".
  - `A_file_the_server_cannot_read_says_why`: `ProposalError = "not a DCCPanelController file: x"` → `The file could not be read: not a DCCPanelController file: x`; no table.
  - `A_file_over_30_MB_is_not_sent`: upload 30 000 001 bytes → `That file is over 30 MB, more than the server takes.`; `LastImport` is null.
  - `Nothing_to_import_says_so`: a proposal with no items → `Nothing to import: the layout already has everything in this file.`; no Import button.
  - `Leave_these_out_unticks_the_rows_a_notice_names`: click "Leave these out" → NT2 unticked, button "Import 2 items", the notice's button reads "Put them back"; click it → "Import 3 items".
  - `Import_sends_the_rows_ticked_with_the_names_and_areas_typed_as_one_batch`: untick NS736, type "Track One" as NT1's name and "Chelsea" as its area, press Import → one `EditAsync` call whose edits equal `ImportRows.Edits` of those rows (Add NT1 with the typed name and area, Add NT2); notification `2 items imported`; the address is `http://localhost/status`.
  - `A_refusal_shows_each_message_on_its_row_and_the_rest_above`: `EditReply` refused with `("NS736 has no AIU 47", "sensors", "NS736")` and `("the layout is old", null, null)` → `tr.dcc-range-messages[data-for="sensors/NS736"]` holds the first text; "Nothing was imported. The rows below say why."; `ul.dcc-checker-others` holds the second; the address is still `/settings/import`; NT1's name input keeps what was typed.
  - `Choosing_another_file_starts_again`: after a refusal and NT1's name typed, "Choose another file", then upload again → no `dcc-checker`, NT1's name is "Track 1", every row ticked.
  - `Import_waits_for_the_server`: after the preview, the link drops (as `AddRangeTests` drops it) → Import disabled, reason `Not connected to the server`, NT1's typed name kept.

- [ ] **Step 6: Run them to see them fail**

  Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~ImportPageTests"`
  Expected: build fails, no `Import` page.

- [ ] **Step 7: Write `Import.razor`** and its CSS. Read the file with `file.OpenReadStream(MaxBytes)` into a `MemoryStream`, after checking `file.Size > MaxBytes`. The proposal call goes through `Session.RunAsync` with `c is IRailwayServer`, as `LocoPicture` does. Rows are `ImportRow`s keyed by `(Kind, Id)`; edits and messages come from `ImportRows`.

- [ ] **Step 8: Run `ImportPageTests` and `ImportRowsTests`**: Expected: all pass.

- [ ] **Step 9: Run the unit suites**: `scripts/test.sh` → exit 0.

- [ ] **Step 10: Commit**

  ```bash
  git add src/DCCRailway.Web test/DCCRailway.Web.Test
  git commit -m "web: the import page: choose a file, see and fix what it adds, import as one batch"
  ```

### Task 2: Import and backup on Settings

**Files:**
- Create: `src/DCCRailway.Web/wwwroot/js/download.js`
- Modify: `src/DCCRailway.Web/Pages/Settings.razor` (a section after the throttle looks), `fascia.css` if needed
- Modify: `test/DCCRailway.Web.Test/Fakes/FakeControl.cs` (`ExportError`)
- Test: `test/DCCRailway.Web.Test/SettingsPageTests.cs`

**Interfaces:**
- Consumes: `IRailwayServer.ExportConfigAsync(ct)` → `(FileName, Bytes)`; Task 1's `/settings/import`.
- Produces: `download.js` exports `save(fileName, bytes)`: a Blob of type `application/zip`, an object URL, a temporary `<a download>` clicked and removed, the URL revoked after 10 s. The page imports it as `./_content/DCCRailway.Web/js/download.js`.

**Exact copy:** `section.dcc-import` with `<h2 id="dcc-import-heading">Import and backup</h2>`; `<p>Bring in turnouts, lights, sensors and blocks from a DCCPanelController file, or locos from a JMRI roster. You see everything before it is added.</p>`; a link styled as a button, "Import a file", `href="settings/import"`; a button "Download a backup" with beside it `A zip of the layout's config folder.`. While fetching the button is disabled and reads "Preparing the backup…". A failure: `The backup could not be made: {message}` (`dcc-error`, `role="alert"`). Not live: disabled, with the reason `Not connected to the server`.

- [ ] **Step 1: Write the failing tests** in `SettingsPageTests`:
  - `Settings_offers_import_and_a_backup`: the section's heading, paragraph, and the link's text and `href`.
  - `Download_a_backup_saves_the_servers_zip_under_its_name`: `_ctx.JSInterop.SetupModule("./_content/DCCRailway.Web/js/download.js")` with `SetupVoid("save", _ => true)`; click → one `save` invocation with `_control.Export`'s name and bytes.
  - `A_backup_that_fails_says_why`: `ExportError = "the disk is full"` → `The backup could not be made: the disk is full`.

- [ ] **Step 2: Run them to see them fail**: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~SettingsPageTests"`: Expected: the three fail (no section; `ExportError` does not compile until added: add the property first, then watch the tests fail on the page).

- [ ] **Step 3: Add `download.js` and the section.** Get the module once with `IJSRuntime.InvokeAsync<IJSObjectReference>("import", …)` and dispose it with the page (`IAsyncDisposable`).

- [ ] **Step 4: Run `SettingsPageTests`**: all pass. Then `scripts/test.sh` → exit 0.

- [ ] **Step 5: Commit**

  ```bash
  git add src/DCCRailway.Web test/DCCRailway.Web.Test
  git commit -m "web: Settings links to the import page and downloads a backup"
  ```

### Task 3: End to end, and the README

**Files:**
- Create: `test/DCCRailway.Web.E2E/ImportTests.cs`
- Modify: `test/DCCRailway.Web.E2E/DCCRailway.Web.E2E.csproj` (copy the fixtures, as the Service and Server test projects do)
- Modify: `README.md` (the web app's Settings/import, under "### Import and export")

**Interfaces:** Consumes Tasks 1 and 2 by their copy; `ServerProcess.StartAsync()` (demo layout: connections `sim` and `simB`, turnouts `t1`, `t2`); the Status board's area groups as `StatusBoardTests` finds them (copy its `Section`, `AreaGroup` and `Items` helpers, or make them shared).

- [ ] **Step 1: Write the e2e tests.**
  - `Importing_ChelseaAndBalmain_shows_its_turnouts_by_area_on_the_status_board`: open Settings, follow "Import a file", choose connection `sim`, set the file `fixtures/ChelseaAndBalmain.json` → the summary `ChelseaAndBalmain.json: 200 to add or change, 0 already the same, 140 cannot be imported.` and the notice `24 turnouts named Yard Signal look like signal lamps`; press its "Leave these out" → "Import 176 items"; press it → the address ends `/status`; the Turnouts area groups hold `Chelsea Yard` 20, `Chelsea Roundhouse` 14, `Chelsea Junction` 9, `New Richmond` 10, `Beaconsville` 8, `Shorthills` 6 turnouts, and there is no `Yard Signal` group. Then import the same file again → `ChelseaAndBalmain.json: 24 to add or change, 176 already the same, 140 cannot be imported.`
  - `A_backup_downloads_the_layout_as_a_zip`: on Settings, `RunAndWaitForDownloadAsync` around "Download a backup" → the suggested name matches `^layout-\d{8}-\d{4}\.zip$`; saved and opened with `ZipArchive`, its entries include `railway.json` and `turnouts.json`.

- [ ] **Step 2: Run them**: `scripts/test.sh --e2e` (Chrome). Expected: the two new tests pass, with the rest of the e2e suite. They exercise pages already built, so they pass first time; to see each one able to fail, change one expected count, watch it fail, and change it back.

- [ ] **Step 3: README.** Under "### Import and export", a paragraph: the web app's Settings page has "Import a file" (choose what the file is and the connection, see every row, untick rows and fix names and areas, use a notice's "Leave these out", then Import; a refusal shows each message on its row and nothing is added) and "Download a backup" (the config folder as a zip). Files up to 30 MB.

- [ ] **Step 4: Run** `scripts/test.sh` → exit 0.

- [ ] **Step 5: Commit**

  ```bash
  git add test/DCCRailway.Web.E2E README.md
  git commit -m "web: import ChelseaAndBalmain end to end, a backup download, README; Phase 3 ends"
  ```
