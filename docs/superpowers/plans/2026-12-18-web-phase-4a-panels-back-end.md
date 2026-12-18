# Web Phase 4A: Panels Back End Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The server side of Phase 4: panels (one file each), lines, display settings, `showLabel`, block `length` and train tags in the config and state, and the DCCPanelController importer extended to panels, so `ChelseaAndBalmain.json` brings in its six panels.

**Architecture:** Two new config kinds go through everything an existing kind does: load, the checker, live edits, the all-or-nothing save, renames and the snapshot. They are `Lines`, a list file, and `Panels`, the first kind stored as a folder with one file per item (`panels/<file>.json`). `display` is a new part of `railway.json`, with its own edit. A train tag is runtime block state, like occupancy, set by a new command. The importer turns DCCPanelController entities into pieces that keep their meaning.

**Tech Stack:** .NET 11, System.Text.Json, ASP.NET Core minimal APIs, NUnit 4.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`: Phase 4 ("Back end"), "Config: changes to existing kinds" (`showLabel`, `length`), "Config: new kinds" (`panels/`, `lines`, `display`), "State and events" (train tag) and "Left to the builder" (the JSON shape of panels: "reads sensibly by hand and imports DCCPanelController panels without loss").

**Split of Phase 4:**
- 4A, this plan: the server side.
- 4B: the panel view (`PanelView` and Run trains).
- 4C: the editor.
- 4D: the whole-layout panel and the Settings for lines and display.

## Global Constraints

- Every dotnet command is run after `export PATH=$HOME/.dotnet:$PATH`.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Every new kind goes through `ConfigValidator`, live edits and the all-or-nothing save, the same as the existing kinds (spec).
- Every config field that names another entity is added to `ReferenceMap`. A rename rewrites it, and removing what it names is refused the way existing references are.
- Display settings are per layout (spec, "Decisions Trevor made"): they live in `railway.json`, not on a device.
- Ids are kept exactly as the source file has them: a panel's id is its DCCPanelController `Id` ("Chelsea Yard").
- An optional field is omitted from the file when null, as every existing optional field is.
- Every user-visible text below is exact copy. Tests compare it exactly.

## The shapes

These are exact; tests and later phases rely on them.

**Colours:** `#RRGGBB` or `#RRGGBBAA`, hex, either case.

### `lines.json`

```json
{ "version": 1, "items": [ { "id": "main", "name": "Main line", "color": "#4F8F00", "width": 6 } ] }
```

- `LineConfig(string Id, string Color, int Width)`, with `Name?` and `Note?`. `Width` is 1 to 20.
- When the layout defines no lines, it uses these, and nothing is written to the file:

  | id | name | colour | width |
  |---|---|---|---|
  | `main-1` | Main line 1 | `#2E7D32` | 6 |
  | `main-2` | Main line 2 | `#1565C0` | 6 |
  | `yard` | Yard | `#6D4C41` | 4 |

- These are `LineConfig.Defaults`. `RailwayConfig.EffectiveLines` is `Lines` when it has any, else `LineConfig.Defaults`.

### `display` in `railway.json`

```json
"display": { "occupiedColor": "#D32F2F", "occupiedStyle": "fill", "routeColor": "#FFFFFF", "routeStyle": "centre-line", "unsetLeg": "dim", "showLabels": true }
```

- `DisplayConfig`: every property is nullable. A null means the default, which is the value shown above.
- The allowed values are:
  - `occupiedStyle`: `fill` or `outline`;
  - `routeStyle`: `centre-line` or `fill`;
  - `unsetLeg`: `dim`, `hide` or `show`.
- `DisplayConfig.Defaults` has every property set to its default. `DisplayConfig.Resolved()` returns a copy with each null replaced by its default.
- `RailwayConfig.Display` is `DisplayConfig?`. When it is null, or every property is null, it is left out of the file.

### On existing records

- `bool? ShowLabel` on `TurnoutConfig`, `BlockConfig` and `MastConfig`.
- `double? Length` on `BlockConfig`: track length in millimetres, which must be more than 0.

### A panel, `panels/<file>.json`

```json
{ "version": 1, "id": "Chelsea Yard", "cols": 30, "rows": 19, "order": 2,
  "pieces": [
    { "type": "straight", "col": 1, "row": 5, "rotation": 180, "line": "main", "style": "arrow" },
    { "type": "turnout-left", "col": 22, "row": 5, "rotation": 180, "line": "main", "turnout": "NT112" },
    { "type": "turnout-button", "col": 25, "row": 13, "turnout": "NT110", "litWhen": "normal" },
    { "type": "button", "col": 8, "row": 6, "name": "Turnout115", "turnouts": [ { "turnout": "NT115", "whenOn": "thrown", "whenOff": "closed" } ] },
    { "type": "label", "col": 27, "row": 13, "text": "110", "color": "#FFFFFF", "fill": "#000000", "size": 15 },
    { "type": "text", "col": 5, "row": 18, "width": 19, "text": "Chelsea Yard", "size": 10, "align": "centre" }
  ] }
```

**`PanelConfig(string Id, int Cols, int Rows, IReadOnlyList<PieceConfig> Pieces)`**
- Optional: `Name?`, `Order?` and `Note?`.
- `Cols` and `Rows` are 1 to 200.
- Its file name is `ConfigKinds.PanelFile(id)`: `panels/` + the id lower-cased, with each run of characters other than `a-z0-9` turned into one `-` and leading and trailing `-` trimmed, + `.json`. For example `Chelsea Yard` becomes `panels/chelsea-yard.json`.

**`PieceConfig(string Type, int Col, int Row)`**
- Every property beyond these three is optional and is omitted when null.
- Placement:
  - `Col` is 0 to `Cols-1` and `Row` is 0 to `Rows-1`, counted from 0 at the top left.
  - `Width` and `Height` are 1 or more (null means 1), and the piece must fit in the grid: `Col + Width ≤ Cols` and `Row + Height ≤ Rows`.
  - `Rotation` is 0 to 315 in steps of 45 (null means 0).
  - `Layer` is an int and `Opacity` is 0 to 1.

| `type` | Fields used | Required | Notes |
|---|---|---|---|
| `straight`, `corner` | `line`, `hidden`, `block`, `color`, `borderColor`, `endColor`, `style` (straight only: `arrow`, `terminator`, `platform`, `bridge`, `tunnel`) | — | track |
| `turnout-left`, `turnout-right` | as track, plus `turnout` | — | a drawn turnout may name none |
| `turnout-button` | `turnout`, `litWhen` (`normal` or `thrown`), `singlePress` | `turnout` | |
| `button` | `name`, `turnouts`: list of `{ turnout, whenOn?, whenOff? }`, each `closed` or `thrown`; `buttons`: list of `{ button, whenOn?, whenOff? }`, each `on` or `off`; `singlePress` | `name` | `name` is unique among the panel's buttons, and a `buttons` target is another button on the panel |
| `label` | `text`, `color`, `fill`, `borderColor`, `size` | `text` | |
| `text` | `text`, `color`, `fill`, `size`, `bold`, `align` (`left`, `centre`, `right`), `wrap` | `text` | |
| `rectangle` | `fill`, `borderColor`, `borderWidth`, `radius` | — | |
| `circle` | `fill`, `borderColor`, `borderWidth` | — | |
| `line` | `color`, `borderWidth` (the line's thickness) | — | |
| `signal` | `signal` | `signal` | for later phases |
| `route` | `route` | `route` | for later phases |
| `link` | `panel` | `panel` | links to another panel |

- The value records are `PieceTurnoutAction(string Turnout)` and `PieceButtonAction(string Button)`, each with `WhenOn?` and `WhenOff?`.
- These fields name another entity, and each goes in `ReferenceMap`: `turnout`, `block`, `signal`, `route`, `panel`, `line`, and `turnouts[].turnout`.
- Each named entity must exist. A line is checked against `EffectiveLines`.

**Checker messages** (kind `panels`, id the panel's). Each is exact, with `{n}` the piece's 1-based position in `pieces`:
- `panel '{id}': cols and rows must be 1 to 200`
- `panel '{id}': piece {n} has an unknown type '{type}'`
- `panel '{id}': piece {n} ({type}) is outside the {cols} by {rows} grid`
- `panel '{id}': piece {n} ({type}) rotation must be 0 to 315 in steps of 45, got {r}`
- `panel '{id}': piece {n} ({type}) needs a {field}`
- `panel '{id}': piece {n} ({type}) names unknown {noun} '{x}'`. The noun is turnout, block, signal, route, panel, line or button.
- `panel '{id}': piece {n} ({type}) {field} must be one of {values}, got '{v}'`. `{values}` is the allowed values joined by `, `.
- `panel '{id}': piece {n} ({type}) colour '{c}' is not #RRGGBB or #RRGGBBAA`
- `panel '{id}': two buttons are named '{name}'`
- `panels '{a}' and '{b}' would share the file {file}`
- `panel '{id}': its id gives no file name; use letters or digits`

**Other messages:**
- `line '{id}': width must be 1 to 20, got {w}`
- `line '{id}': colour '{c}' is not #RRGGBB or #RRGGBBAA`
- `display: {field} must be one of {values}, got '{v}'`
- `display: {field} colour '{c}' is not #RRGGBB or #RRGGBBAA`
- `block '{id}': length must be more than 0, got {l}`

### Train tag

- `POST /api/blocks/{id}/tag` takes `{ "tag": "4472" }` and answers `200 { "block": "B1", "tag": "4472" }`.
  - A tag that is blank or null clears the tag.
  - The tag is trimmed, and may be at most 12 characters: a longer one is `400 tag must be at most 12 characters`.
  - An unknown block is `404 no block called 'x'` (from `EntityResolver`).
  - The throttle port refuses the route, like every other route not on its list.
- The event is `BlockTagChanged(string BlockId, string? Tag)`.
- `BlockSnapshot` gains `public string? Tag { get; init; }`, left out when null.
- A tag is held while the service runs. A block that is renamed keeps its tag, a block that is removed loses it, and a restart clears every tag.
- The client gains `IRailwayControl.SetBlockTagAsync(string block, string? tag, CancellationToken ct)`, which returns the tag now held.

## Review Focus

1. **Removing a panel's file on disk.** After a panel is removed or renamed to another file name, the old `panels/*.json` file is gone and only the right files are written. A save-all also removes stray `panels/*.json` files, as it does stray rule books. Tests: `Removing_a_panel_deletes_its_file`, `Renaming_a_panel_moves_its_file` and `Save_all_removes_a_stray_panel_file` (Task 2).
2. **Renaming something a panel shows.** A rename of a turnout, block or line rewrites the panel's pieces. Removing that item is refused, naming the panel. Tests: `A_turnout_rename_rewrites_the_panels_that_show_it` and `Removing_a_block_a_panel_paints_is_refused` (Task 2).
3. **A panel file edited by hand that is broken** (bad JSON, unknown key) stops the load with the file's name, as a broken list file does. Test: `A_broken_panel_file_is_named` (Task 2).
4. **A re-import of the panel file** proposes nothing new, and keeps a line's colour that the user changed. Test: `A_re_import_proposes_no_panels_and_keeps_the_users_line_colours` (Task 4).
5. **Settings saved from the web app keep the display.** `SetSettings` must not clear `display`. Test: `Setting_the_settings_keeps_the_display` (Task 1).

---

### Task 1: Lines, display, `showLabel` and block `length`

**Files:**
- Modify:
  - `src/DCCRailway.Api/Service/Config/RailwayConfig.cs`: add `LineConfig`, `DisplayConfig`, `ShowLabel` and `Length`; add `Lines`, `Display` and `EffectiveLines` to `RailwayConfig`.
  - `ConfigKind.cs`: add `Lines`, with file `lines.json`.
  - `src/DCCRailway.Api/Service/Config/ConfigEdit.cs` and `src/DCCRailway.Api/Service/Api/EditRequest.cs`: add `ConfigEdit.SetDisplay(JsonElement Item)` and the op `setDisplay`.
  - `src/DCCRailway.Service/Config/ConfigFolder.cs`: read and write lines and display.
  - `ConfigEdit.cs`, the Service one: the Lines items, and `SetDisplay`.
  - `ConfigValidator.cs`: the rules above.
  - `ReferenceMap.cs`: none yet; lines are referenced from Task 2.
  - `src/DCCRailway.Service/Api/RailwaySnapshots.cs` and `RailwaySnapshot.cs`: `ConfigSnapshot` gains `Lines`, which is `EffectiveLines` and never null, and `Display`, which is `Display.Resolved()` and never null.
  - The CLI's `ShellCommandParser`: the kind name `line`.
  - Anything else the compiler names when it meets a switch over `ConfigKind` that is no longer exhaustive.
- Tests:
  - `test/DCCRailway.Service.Test/Config/LinesAndDisplayTests.cs`;
  - additions to existing ApiJson and edit tests, as the compiler or a failing test requires.

**Interfaces:**
- Produces: `LineConfig`, `LineConfig.Defaults`, `RailwayConfig.Lines`, `RailwayConfig.EffectiveLines`, `DisplayConfig`, `DisplayConfig.Defaults`, `DisplayConfig.Resolved()`, `RailwayConfig.Display`, `ConfigKind.Lines`, `ConfigEdit.SetDisplay`, and `ConfigSnapshot.Lines` and `ConfigSnapshot.Display`. Task 2 checks a piece's `line` against `EffectiveLines`.

- [ ] **Step 1: Write the failing tests** in `LinesAndDisplayTests`:
  - `A_layout_without_lines_uses_the_three_defaults_and_writes_no_lines_file`;
  - `Lines_round_trip_through_the_folder`;
  - `A_line_width_outside_1_to_20_is_refused` (exact text);
  - `A_line_colour_that_is_not_hex_is_refused`;
  - `Display_round_trips_in_railway_json_and_is_left_out_when_unset`;
  - `Display_resolves_nulls_to_the_defaults`;
  - `A_display_value_outside_its_choices_is_refused`, a TestCase for each of `occupiedStyle`, `routeStyle` and `unsetLeg`, with exact text;
  - `Set_display_is_an_edit_that_writes_railway_json` (through `ConfigStore` on a temp folder, as the existing edit tests do);
  - `Setting_the_settings_keeps_the_display`;
  - `Show_label_and_length_round_trip`;
  - `A_block_length_of_0_is_refused`;
  - `The_snapshot_carries_the_effective_lines_and_the_resolved_display`.
- [ ] **Step 2: Run them to see them fail.** Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~LinesAndDisplayTests"`. Expected: the build fails, because `LineConfig` does not exist.
- [ ] **Step 3: Implement**, as described in the shapes above. `SettingsKeys` gains `display`.
- [ ] **Step 4: Run** `LinesAndDisplayTests`; all pass. Then run `scripts/test.sh`, which must exit 0. Fix any exhaustive switch the compiler names, including in Web and CLI.
- [ ] **Step 5: Commit** with `git commit -m "config: lines, display settings, showLabel and block length"`.

### Task 2: Panels, one file each

**Files:**
- Modify:
  - `RailwayConfig.cs`: add `PanelConfig`, `PieceConfig`, `PieceTurnoutAction`, `PieceButtonAction` and `RailwayConfig.Panels`.
  - `ConfigKind.cs`: add `Panels`.
  - In `ConfigKinds`:
    - `PathName(kind)`: the file name without `.json`, or `panels`;
    - `PanelsFolder = "panels"`;
    - `PanelFile(id)`.
    - `FileName(ConfigKind.Panels)` throws `InvalidOperationException("panels are a folder of files: use PanelFile")`.
  - `ApiJson.KindPath` and the CLI's `EventFormatter` use `PathName`.
  - `ConfigFolder`:
    - Load reads `panels/*.json` in ordinal order. Each file holds one panel, with the top-level keys `version`, `id`, `name`, `cols`, `rows`, `order`, `note` and `pieces`. Each file's text goes into `texts` under its relative path.
    - `Serialise` of `Panels` writes one file per panel.
  - `ConfigStore`:
    - `EditFiles` deletes the old file of a panel that was removed or whose file name changed.
    - `SaveAllAsync` deletes stray `panels/*.json` files.
    - The disk-diverged check (line ~420) lists the panel files.
  - `LayoutFolders` (line ~120): a folder whose only content is `panels/` counts as a config folder.
  - The Service's `ConfigEdit.cs`: Items, typeof, noun `panel`.
  - `IdentityMap` and `ConfigCompare`, if the compiler or a test requires it.
  - `ConfigValidator`: every rule and message in the shapes above.
  - `ReferenceMap`: the piece fields.
  - `RailwaySnapshots`: `ConfigSnapshot.Panels`, null when the layout has none, as `Throttles` is.
  - The CLI's `ShellCommandParser`: the kind name `panel`.
- Tests: `test/DCCRailway.Service.Test/Config/PanelConfigTests.cs` and `PanelCheckTests.cs`.

**Interfaces:**
- Consumes `EffectiveLines`, from Task 1.
- Produces `PanelConfig`, `PieceConfig`, `PieceTurnoutAction`, `PieceButtonAction`, `ConfigKind.Panels`, `ConfigKinds.PanelFile` and `ConfigSnapshot.Panels`, which Task 4 and Phase 4B use.

- [ ] **Step 1: Write the failing tests.**
  - `PanelConfigTests`:
    - `A_panel_is_written_to_its_own_file_and_read_back`, with the example above;
    - `The_file_name_comes_from_the_id` (TestCases: `Chelsea Yard` → `panels/chelsea-yard.json`; `New Richmond Interchange` → `panels/new-richmond-interchange.json`; ` A/B ` → `panels/a-b.json`);
    - `Removing_a_panel_deletes_its_file`;
    - `Renaming_a_panel_moves_its_file`;
    - `Save_all_removes_a_stray_panel_file`;
    - `A_broken_panel_file_is_named` (the message starts `chelsea-yard.json:`, as a list file's does);
    - `A_turnout_rename_rewrites_the_panels_that_show_it`, which covers both the `turnout` field and `turnouts[].turnout`;
    - `Removing_a_block_a_panel_paints_is_refused`;
    - `The_snapshot_carries_the_panels`;
    - `The_kind_path_is_panels`.
  - `PanelCheckTests`: one test per message in the shapes above, each comparing the exact text and the kind and id; also `A_panel_with_every_piece_type_is_accepted`.
- [ ] **Step 2: Run them to see them fail.** Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~Panel"`. Expected: the build fails.
- [ ] **Step 3: Implement.** Check the panels' file names in `ConfigValidator` before anything is written, so two ids that give the same file name are refused and never overwrite each other.
- [ ] **Step 4: Run** the Panel tests; they pass. Then run `scripts/test.sh`, which must exit 0. The `ReferenceMap` fields test must pass, with the new fields listed.
- [ ] **Step 5: Commit** with `git commit -m "config: panels, one file each, checked and renamed like every kind"`.

### Task 3: Train tags

**Files:**
- Modify:
  - `src/DCCRailway.Api/Controller/Connections/Events/RailwayEvents.cs`: add `BlockTagChanged`.
  - `RailwaySnapshot.cs`: `BlockSnapshot.Tag`.
  - `ApiJson`'s event list.
  - `src/DCCRailway.Service/StateStore.cs`: hold the tags, carry them through renames and removals.
  - `RailwayService`: `SetBlockTagAsync(string block, string? tag, ct)`, which raises the event.
  - `src/DCCRailway.Server/Endpoints/CommandEndpoints.cs`: the route, with `BlockTagRequest(string? Tag)` and `BlockTagReply(string Block, string? Tag)` in `src/DCCRailway.Api/Service/Api`.
  - `IRailwayControl`, `RailwayApiClient` and `InProcessControl`.
  - The test fake `FakeControl`, which records the call and raises the event.
  - The CLI `EventFormatter`, for a line such as `block B1 tagged 4472` or `block B1 tag cleared`.
  - `README.md`: the REST row and the event.
- Tests:
  - `test/DCCRailway.Service.Test/BlockTagTests.cs`, against the service;
  - `test/DCCRailway.Server.Test/BlockTagEndpointTests.cs`;
  - additions to `ServerClientTests`;
  - the throttle-port route test, if it lists routes.

- [ ] **Step 1: Write the failing tests.**
  - Service:
    - `A_tag_is_set_trimmed_and_cleared`;
    - `Setting_a_tag_raises_BlockTagChanged`;
    - `A_tag_over_12_characters_is_refused`;
    - `An_unknown_block_is_refused`;
    - `A_renamed_block_keeps_its_tag`;
    - `A_removed_block_loses_its_tag`;
    - `The_snapshot_carries_the_tag`.
  - Endpoint:
    - `Post_sets_the_tag_and_answers_it`;
    - `A_long_tag_is_400`;
    - `An_unknown_block_is_404`;
    - `The_throttle_port_refuses_it`;
    - the openapi document lists the body.
  - Client: `SetBlockTagAsync_sends_and_returns_the_tag`.
- [ ] **Step 2: Run them to see them fail.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the new tests, then `scripts/test.sh`, which must exit 0.
- [ ] **Step 5: Commit** with `git commit -m "state: a train tag on a block, set and cleared by hand"`.

### Task 4: Panels from a DCCPanelController file

**Files:**
- Modify: `src/DCCRailway.Service/Import/DccPanelImporter.cs`; `README.md`, in the import table and the panels section.
- Modify the tests whose counts change: `DccPanelImporterTests`, `ImportEndpointTests`, and `test/DCCRailway.Web.E2E/ImportTests.cs`.
  - The summary becomes `ChelseaAndBalmain.json: 208 to add or change, 0 already the same, 140 cannot be imported.`
  - The import button becomes `Import 184 items`.
  - On re-import: `24 to add or change, 184 already the same`.
- Test: `test/DCCRailway.Service.Test/Import/DccPanelImporterPanelTests.cs`.

**The mapping, entity by entity:**
- Every entity: `Col`, `Row` and `Rotation` as they are. `Width` and `Height` only when not 1. `Layer` as it is. `Opacity` only when not 1. `IsEnabled` and `Scale` are dropped.
- `StraightEntity` becomes `straight`, and `CornerEntity` becomes `corner`:
  - `TrackType` `MainLine` becomes line `main`, and `BranchLine` becomes line `branch`;
  - `TrackAttribute` `Dashed` becomes `hidden: true`;
  - `TrackStyle` other than `Normal` becomes `style`, lower-cased;
  - `OccupancyBlock` becomes `block`;
  - `TrackColor` becomes `color`, `TrackBorderColor` becomes `borderColor`, and `TerminatorColor` becomes `endColor`;
  - `HiddenColor` is dropped.
- `LeftTurnoutEntity` becomes `turnout-left`, and `RightTurnoutEntity` becomes `turnout-right`: as track, plus `TurnoutID` becomes `turnout`. `Id`, `State`, `TurnoutStyle`, `Context` and `TrackNotSelectedColor` are dropped; the empty action lists are dropped too.
- `TurnoutButtonEntity` becomes `turnout-button`:
  - `TurnoutID` becomes `turnout`;
  - `WhenNormal: On` becomes `litWhen: normal`, `WhenThrown: On` becomes `thrown`, and anything else becomes none;
  - `SinglePress: true` becomes `singlePress: true`.
- `ActionButtonEntity` becomes `button`:
  - `Id` becomes `name`;
  - `TurnoutPanelActions` becomes `turnouts`: `{ turnout: ActionID, whenOn: WhenClosed, whenOff: WhenThrown }`. DCCPanelController sets the turnout to `WhenClosed` when the button goes on and to `WhenThrown` when it goes off. Values are lower-cased, and `Unknown` becomes none. Exact duplicates are dropped.
  - `ButtonPanelActions` becomes `buttons`: `{ button: ActionID, whenOn: WhenOn, whenOff: WhenOff }`, with values lower-cased and `Unknown` becoming none.
  - `SinglePress` is kept.
- `CircleLabelEntity` becomes `label`: `Label` becomes `text`, `TextColor` becomes `color`, `BackgroundColor` becomes `fill`, `BorderOuterColor` becomes `borderColor`, and `FontSize` becomes `size`.
- `TextEntity` becomes `text`:
  - `Label` becomes `text`, `TextColor` becomes `color`, and `FontSize` becomes `size`;
  - `BackgroundColor` becomes `fill`, unless it is fully transparent (`#00000000`);
  - a `FontAlias` containing `Bold` becomes `bold: true`;
  - `HorizontalJustification` `Left`, `Center` or `Right` becomes `left`, `centre` or `right`;
  - `WrapText` becomes `wrap`.
- `RectangleEntity` becomes `rectangle`, with `fill`, `borderColor`, `borderWidth` and `radius`.
- `CircleEntity` becomes `circle`.
- `LineEntity` becomes `line`: `LineColor` becomes `color`, and `LineWidth` becomes `borderWidth`.
- Any other entity type is left out, with a notice per type: `{n} {Type} pieces on panel '{id}' left out: this version does not draw them`.
- `Panel`:
  - `Id` becomes `id`, `Cols` and `Rows` are kept, and `SortOrder` becomes `order`.
  - The panel's own colours are dropped, with one notice: `the panels' own colours were not imported: the layout's lines and display settings are used`.
  - The notice's kind is `panels`, and its ids are every panel.
- Lines:
  - When any track uses `main` or `branch` and the layout has no such line, the importer offers it:
    - `main` is "Main line", in the first panel's `MainLineColor`, width 6;
    - `branch` is "Branch line", in its `BranchLineColor`, width 4.
  - On a re-import, the existing line is kept as it is; the merge returns the old line.
- Panels are offered as `ImportItem(Panels, id, Name: null, Area: null, Address: null, …)`. The merge of a changed panel is the proposed panel, keeping the old `Note`.

- [ ] **Step 1: Write the failing tests** in `DccPanelImporterPanelTests`:
  - `The_fixture_gives_six_panels_with_their_pieces`: the ids and piece counts are Shorthills Provincial Park 160, Chelsea Yard 271, Chelsea Junction 203, New Richmond Interchange 261, Beaconsville 217, Chelsea Turntable 118.
  - `A_turnout_entity_becomes_a_turnout_piece`: the `NT112` left turnout at 22,5, rotation 180, line `main`.
  - `An_action_button_keeps_what_it_does`: `Turnout115` → turnouts `[{NT115, thrown, closed}]`, once.
  - `A_turnout_button_is_lit_when_normal`: `NT110` at 25,13.
  - `The_turntable_buttons_switch_each_other_off`.
  - `Dashed_track_is_hidden_and_painted_track_names_its_block`.
  - `Main_and_branch_lines_are_offered_with_the_first_panels_colours`: `#4F8F00`, width 6; `#000000`, width 4.
  - `The_panels_colours_notice_is_given`.
  - `A_re_import_proposes_no_panels_and_keeps_the_users_line_colours`.
  - `The_whole_proposal_passes_the_checker`: apply every item to an empty layout with one simulator connection, and `ConfigValidator` finds no errors.
- [ ] **Step 2: Run them to see them fail.**
- [ ] **Step 3: Implement**, then update the counts named above.
- [ ] **Step 4: Run** `scripts/test.sh`, which must exit 0. Then run `scripts/test.sh --e2e`, which must exit 0, including the import test with its new counts.
- [ ] **Step 5: Commit** with `git commit -m "import: DCCPanelController panels, lines and pieces; Phase 4A ends"`.
