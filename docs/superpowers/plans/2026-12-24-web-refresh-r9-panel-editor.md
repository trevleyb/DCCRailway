# Web refresh R9: the panel editor Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The panel editor becomes the prototype's §10 and §10b combined:
- a palette on the left, with "Not placed" at the top;
- the plan on a dot grid in the middle, with the plan check under it;
- the picked piece on the right.

It has modes (Select and move, Draw track, Paint blocks, Trace a route, Erase), drag to place and move, turn, flip and resize handles, undo, redo and zoom, and every change saved as it is made.

**Architecture:** `PanelItem.razor` keeps its draft, its `EditHistory` and its `Sketch` operations (all pure). It is re-laid out into three columns, and its pieces move out of the tool bar into a palette component.

Saving as you go:
- `ItemEditor` gains `Continue`, so an applied save carries on with the saved item as the one opened.
- The page saves a moment after each change.
- `EditFrame` gains an auto-save mode: a status line and Done, instead of Save and Cancel.

New pure helpers in `Sketch` (Move, Flip, SizeOf/Resize, Copy) keep the page thin.

**Tech Stack:** Blazor WASM, bUnit (pointer and drag events), Playwright.

**Spec:** docs/superpowers/specs/2026-12-23-web-refresh-design.md, "The panel editor (§10, §10b)". The prototype `docs/superpowers/mockups/2026-12-23-refresh/prototype.html` §10 and §10b is the design authority.

## Global Constraints

- **A panel is a grid** (`PieceConfig`: type, col, row, width, height, rotation in 45° steps, flip).
- **Track and turnouts are always one cell.** Platform, building, water, text and the turntable resize (`PieceTypes.Resizable`).
- **Palette groups, in order:**
  - Track: straight, corner, curve, diagonal, crossing.
  - Tunnels and bridges: tunnel mouth, bridge.
  - Ends and links: end T, end dot, to a panel.
  - Turnouts: right, left, wye, 3-way, slip.
  - Turntable.
  - Controls: route button, switch, button, light.
  - Signals.
  - Scenery: tree, building, platform, water, text.
  - Above them all, **Not placed**.
- **Modes:** Select and move, Draw track, Paint blocks, Trace a route, Erase. Undo, Redo, zoom, Fit. "Every change is saved as you make it."
- **Right panel:**
  - what the piece is tied to;
  - line and block;
  - Angled or Curved for a corner;
  - Hidden;
  - Show its number;
  - Copy;
  - Remove.
- **Plan check** under the drawing, with a fix button for each problem.
- **Controls are 44 px on a phone.** Colours come from `--dcc-*` theme variables only.
- **Words come from the prototype:**
  - Title: "Editing panel · {name}".
  - "Every change is saved as you make it".
  - "Done".
  - "+ Add a panel".
  - Modes: "Select and move", "Draw track", "Paint blocks", "Trace a route", "Erase".
  - Turn buttons: "Turn (R)", "⟲ 45°", "⟳ 45°", "Flip (F)".
  - "Copy", "Remove (Del)".
  - "Show its number".
  - "Hidden (under scenery or in a tunnel)".
  - "Cell {c}, {r} on {panel}".
  - "Things you have set up but not drawn. Drag one onto the track."

## Review Focus

1. **A change made while a save is under way.** It is saved after that save, never lost, and the order is kept.
   - Test: `Saving.A_change_made_while_saving_is_saved_after`.
2. **A refused auto-save (the server's checker says no).** The drawing is kept and the checker's words show. The next change tries again. Done does not leave while unsaved.
   - Test: `Saving.A_refused_save_keeps_the_drawing_and_done_stays`.
3. **The panel changed elsewhere while editing.** Auto-save stops, and the "Load the new version / Keep mine" notice shows. Keep mine saves.
   - Test: `Saving.Changed_elsewhere_stops_saving_until_a_choice`.
4. **A drag dropped outside the grid, or a resized piece pushed past the grid's edge.** The drop is ignored. The size is clamped to the grid.
   - Tests: `Palette.A_drop_off_the_grid_places_nothing`, `Picked.Resizing_stops_at_the_grid_edge`.
5. **Moving a piece onto a cell another track piece holds.** The move is refused (the piece stays) and the hint says why. Scenery may overlap.
   - Test: `Picked.A_track_piece_cannot_be_moved_onto_track`.

---

### Task 1: Saving as you make it

**Files:**
- Modify: `src/DCCRailway.Web/Editing/ItemEditor.cs`: `Continue(string id, T item)`.
- Modify: `src/DCCRailway.Web/Editing/ItemForm.cs`: `ItemForm.Continue()`, which carries on with the cleaned item last sent.
- Modify: `src/DCCRailway.Web/Editing/EditFrame.razor`: parameters `bool AutoSave` and `string? SaveState`.
- Modify: `src/DCCRailway.Web/Pages/PanelItem.razor`
- Test: `test/DCCRailway.Web.Test/Panels/SavingTests.cs`, plus `PanelEditorFixture.SaveAsync`, which waits for the auto-save rather than pressing Save.

**Interfaces:**
- `ItemEditor<T>.Continue(string id, T item)`:
  - `OriginalId = id`, `Original = item`;
  - `Missing`, `ChangedElsewhere` and `RemovedElsewhere` all false;
  - the done flag cleared.
- `ItemForm.Continue()` is abstract on `ItemForm`.
- In `EditFrame`, when `AutoSave` is true:
  - Save and Cancel are replaced by `span.dcc-autosave` showing `SaveState`, or "Every change is saved as you make it" when it is null;
  - then `button.dcc-b.dcc-b--primary` "Done", which calls `OnSave`.
- `PanelItem`:
  - `internal static TimeSpan AutoSaveDelay` (default 700 ms; tests set it to zero).
  - After every `Apply`, Undo or Redo, a save is scheduled. It is skipped while `Reason(form)` is non-null or `ChangedElsewhere` is set.
  - A save that applies calls `form.Continue()`.
  - A change made during a save schedules another save when that save ends.
  - A refusal shows the checker's words (`Recheck`), and `SaveState` becomes "Not saved: see below".
  - Done saves anything pending, then goes back only if nothing is unsaved.
  - Keep mine schedules a save.
  - The address stays the same after a new panel's first save.

- [ ] **Step 1: Write the failing tests** in `SavingTests` (an editor fixture subclass):
  - `A_change_is_saved_without_pressing_save`: draw a straight, and an `EditAsync` follows with an Update for "yard".
  - `Two_changes_save_as_two_updates_of_the_same_panel`: the second save is an Update of "yard" (not an Add), and has both pieces.
  - `A_new_panel_is_added_then_updated`: on /add/panels, type the id "shed" and get an Add; then draw and get an Update of "shed".
  - `A_change_made_while_saving_is_saved_after`: use `Control.EditGate`, or whatever the FakeControl offers for holding a reply. Read `FakeControl` first and add a `TaskCompletionSource` gate if there is none. The last save carries the second change.
  - `A_refused_save_keeps_the_drawing_and_done_stays`: set `EditReply = Refused(...)`. The checker's words show, `.dcc-autosave` says "Not saved: see below", and Done does not navigate.
  - `Changed_elsewhere_stops_saving_until_a_choice`: change the snapshot so "yard" differs, then draw. No `EditAsync` happens. Keep mine is followed by one.
  - `Done_goes_back_to_the_panels_list`: Nav ends at `/settings/panels`.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the web suite.** Existing editor tests that press Save now use the fixture's `SaveAsync`. A test that relies on Cancel undoing edits is rewritten, and the change recorded as a ruling.
- [ ] **Step 5: Commit.** `R9: the panel editor saves as you make each change`

### Task 2: The page's shape, modes, zoom

**Files:**
- Modify: `src/DCCRailway.Web/Pages/PanelItem.razor`
- Modify: `src/DCCRailway.Web/wwwroot/css/dcc.css` (`.dcc-pe*`)
- Modify: `src/DCCRailway.Web/wwwroot/js/panels.js`: `width(el)` for Fit.
- Test: `test/DCCRailway.Web.Test/Panels/PanelShapeTests.cs`, and update `PanelCanvasTests` and `PanelItemTests` tool names.

**Interfaces:**
- **Title:** "Editing panel · {name or id}", or "Add a panel" on /add/panels.
- **Panel tabs:** `nav.dcc-pe-tabs` holds a link per panel (`aria-current="page"` on this one) and `a` "+ Add a panel" pointing at /add/panels.
- **Tool bar** (`[role=toolbar][aria-label=Tools]`):
  - Modes, in order: "Select and move", "Draw track", "Paint blocks", "Trace a route", "Erase", each with `aria-pressed`.
  - Then "Undo", "Redo", `button[aria-label="Zoom out"]` "−", `span.dcc-pe-zoom` "100%", `button[aria-label="Zoom in"]` "+", and "Fit".
- **Zoom steps:** 50, 75, 100, 125, 150, 200 (%). The cell is `Px × zoom`, and the pointer maths divides by the scaled cell.
- **Fit:** the largest step at which `Cols × Px × zoom` is no more than the canvas width (from JS `width`), or 100% when the width cannot be measured.
- **Hint line:** `p.dcc-pe-hint`, one per mode:
  - Draw track: "Draw track: drag along the dots. Track joins itself, and a turnout appears wherever one line leaves another." (prototype). Only state what the code does: if `Sketch.Stroke` makes no turnouts, say "Draw track: drag along the dots; a corner appears where the line turns."
  - Paint blocks: "Paint blocks: drag over track to give it a block." It also offers a line choice: "Paint with" Block or Line.
  - Select and move: "Select and move: pick a piece, drag it to move it."
  - Trace a route: "Trace a route: pick where it starts, then where it ends."
  - Erase: "Erase: drag over pieces to remove them."
- **Columns:** `.dcc-pe` is a grid: `.dcc-pe-palette`, then `.dcc-pe-main` (tool bar, hint, canvas, plan check), then `.dcc-pe-side`.
  - On a phone (≤ 760 px) they stack: main, then side, then palette.
- **The right column with nothing picked:** "Panel" fields: Id, Name, Order, Columns, Rows (moved from the top).
- **The grid** is a dot grid: one `circle.dcc-pe-dot` per crossing, drawn as an SVG pattern (one `<pattern>`, `fill="url(#…)"`).
- **Paint line:** the old Paint line mode folds into Paint blocks ("Paint with: Block / Line" segments).

- [ ] **Step 1: Write the failing tests:**
  - `The_title_and_tabs_name_the_panel`
  - `The_modes_are_the_prototypes`
  - `Zoom_scales_the_cell_and_the_pointer`: at 200%, a press at offset (100, 100) picks cell (1, 1).
  - `Nothing_picked_shows_the_panels_own_fields`
  - `Paint_blocks_can_paint_a_line_instead`
  - `The_grid_is_dots`
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement.** Update the existing tests' tool names: "Select" becomes "Select and move", "Track" becomes "Draw track", "Paint block" becomes "Paint blocks", and "Paint line" becomes Paint blocks plus Line.
- [ ] **Step 4: Run the web suite.** It should pass.
- [ ] **Step 5: Commit.** `R9: the panel editor's shape: tabs, modes, zoom and Fit, three columns`

### Task 3: The palette, Not placed, drag to place

**Files:**
- Create: `src/DCCRailway.Web/Editing/PiecePalette.razor`, which replaces `NotPlacedTray.razor` (delete it).
- Modify: `src/DCCRailway.Web/Pages/PanelItem.razor`
- Test: `test/DCCRailway.Web.Test/Panels/PaletteTests.cs`. Rewrite `NotPlacedTrayTests` into it.

**Interfaces:**
- `PiecePalette` parameters:
  - `IReadOnlyList<(string Kind, string Id, string Label)> NotPlaced`
  - `string? Armed` (a key)
  - `EventCallback<string?> OnArm`
  - `EventCallback<string> OnDragStart`
- A palette key is `piece:{type}` or `{kind}:{id}` (a Not placed item).
- Search: `input[type=search]` "Find a piece". It filters by name, case ignored, and hides empty groups.
- Groups: `section.dcc-pe-group` with an `h3`, holding `button.dcc-pe-item[draggable=true][data-key]` buttons. Each has a small SVG icon of the piece, drawn with PanelView's piece drawing in a 1-cell `PanelConfig`, and its name.
- Not placed comes first. It reads "Not placed, {n}" and is grouped by kind under sub-headings with counts (Turnouts, Blocks, Signals, Routes, Turntables). Its hint is "Things you have set up but not drawn. Drag one onto the track." Turntables not on any panel are added to `PlanCheck.NotPlaced`.
- Click arms; clicking again disarms. Escape disarms.
- Drag:
  - `ondragstart` arms the key;
  - the canvas's `ondragover` (with preventDefault) shows `div.dcc-pe-landing` on the cell under the pointer;
  - `ondrop` places there, as a pressed cell would (`PlaceArmed` for Not placed, `NewPiece` for pieces);
  - `ondragleave` hides the landing cell.
- A drop off the grid places nothing.

- [ ] **Step 1: Write the failing tests:**
  - `Groups_are_in_the_specs_order`
  - `Search_narrows_and_hides_empty_groups`
  - `Not_placed_comes_first_with_counts`
  - `Clicking_a_piece_then_a_cell_places_it`
  - `Dragging_a_piece_shows_the_landing_cell_and_drops_it_there`: DragOver at cell (2, 2) shows `.dcc-pe-landing` at left 80 px, top 80 px; Drop places a wye at (2, 2).
  - `A_drop_off_the_grid_places_nothing`
  - `A_not_placed_turnout_dropped_on_a_turnout_ties_it`: kept from `NotPlacedTrayTests`.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the web suite.** It should pass.
- [ ] **Step 5: Commit.** `R9: the palette: groups, search, Not placed first, drag a piece onto a cell`

### Task 4: The picked piece

**Files:**
- Modify: `src/DCCRailway.Web/Panels/Sketch.cs`: `Move`, `Flip`, `SizeTo`, `Copy`.
- Modify: `src/DCCRailway.Api/Service/Config/PanelConfig.cs`: `PieceConfig.ShowNumber` (bool?; null shows it). The panel drawing hides the turnout number when it is false.
- Modify: `src/DCCRailway.Web/Pages/PanelItem.razor`, `src/DCCRailway.Web/Editing/PieceFields.razor`, `src/DCCRailway.Web/Components/Panels/PanelTrack.razor`
- Test: `test/DCCRailway.Web.Test/Panels/PickedTests.cs`, `SketchTests`

**Interfaces:**
- `Sketch.Move(PanelConfig p, int index, int col, int row) → PanelConfig?`: null when the piece would leave the grid, or when a track piece would land on another track piece.
- `Sketch.Flip(p, index)`: toggles `Flip` (true, or null).
- `Sketch.SizeTo(p, index, int width, int height)`: clamped to 1 and to the grid; only for `Resizable` pieces.
- `Sketch.Copy(p, index) → (PanelConfig, int)`: the copy goes in the first free cell to the right, then below; it returns the new index.
- The side panel for a picked piece (`aside.dcc-pe-side`):
  - `h2`: `PieceFields.Name(type)`, e.g. "Left turnout".
  - `p` "Cell {c}, {r} on {panel name}".
  - `PieceFields`.
  - A turn row: "Turn (R)" label, `button` "⟲ 45°", `button` "⟳ 45°", `button` "Flip (F)", `span` "facing {rotation}°".
  - For a resizable piece, "Size in cells": `button[aria-label="Narrower"]` "−", "{w} wide", `[aria-label="Wider"]` "+", then "Shallower", "{h} high", "Deeper" in the same way.
  - For a turnout piece, a checkbox "Show its number".
  - `button` "Copy" and `button.dcc-b--danger` "Remove (Del)".
- Canvas handles on the picked piece:
  - `button.dcc-pe-turn` (round, top right, `aria-label="Turn 45°"`);
  - for a resizable piece, `div.dcc-pe-resize` (bottom right corner). Dragging it with pointer events sets the size by whole cells.
- Moving: in Select and move, a pointer pressed on the picked piece and lifted on another cell moves it (`Sketch.Move`). A refused move leaves it, and the hint says "Track cannot go on track."
- Keys on the canvas (`tabindex=0`, `@onkeydown`): R turns, Shift+R turns back, F flips, Delete or Backspace removes, Escape unpicks or disarms.

- [ ] **Step 1: Write the failing tests:**
  - `SketchTests`: `Move_refuses_track_on_track_and_off_the_grid`, `Flip_toggles`, `SizeTo_clamps_to_the_grid`, `Copy_goes_beside`.
  - `PickedTests`:
    - `The_side_panel_names_the_piece_and_its_cell`
    - `Turn_buttons_and_R_turn_45`
    - `F_flips`
    - `Delete_removes`
    - `Copy_adds_one_beside`
    - `A_platform_resizes_by_buttons_and_by_its_corner`
    - `Resizing_stops_at_the_grid_edge`
    - `Dragging_the_picked_piece_moves_it`
    - `A_track_piece_cannot_be_moved_onto_track`
    - `Show_its_number_hides_the_turnouts_number`: the drawn marker has no text.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run all suites,** including the Service config tests (`ShowNumber` is a new field and must survive a save).
- [ ] **Step 5: Commit.** `R9: the picked piece: turn, flip, resize, move, copy, show its number`

### Task 5: Trace a route, the plan check's fixes, in the browser

**Files:**
- Modify: `src/DCCRailway.Web/Panels/PlanCheck.cs`: `PlanProblem` gains `Fix` (string?) and `FixKind`.
- Modify: `src/DCCRailway.Web/Editing/PlanCheckList.razor`
- Modify: `src/DCCRailway.Web/Pages/PanelItem.razor`: the Trace a route mode.
- Modify: `src/DCCRailway.Web/Pages/RouteItem.razor` / `RouteTrace`: take a traced path from the address. Read `RouteTrace` first; use its own trace API.
- Create: `test/DCCRailway.Web.E2E/PanelEditorLookTests.cs`
- Modify: `test/DCCRailway.Web.E2E/PanelEditorTests.cs` and `docs/superpowers/STATUS.md`

**Interfaces:**
- New plan problems:
  - Track with no block: "The track at {c},{r} has no block, so it never shows a train." Fix: "Paint a block onto it" (Paint blocks mode, the piece picked).
  - A signal piece tied to no signal: "The signal at {c},{r} is not tied to a signal yet." Fix: "Choose one" (picks it).
  - A turnout piece naming no turnout: the existing problem gains the fix "Choose one".
- Each problem is a row with its words and a `button.dcc-b` fix.
- Trace a route:
  - the first track piece pressed is the start (`.dcc-pe-trace-from`), the second the end;
  - the path from `TrackTopology.Of([draft]).Trace(from, to, 1)` is ringed (`PanelView.Ringed`);
  - a bar under the canvas says what it sets ("t1 thrown, t2 closed") and offers `a.dcc-b--primary` "Make it a route". That links to `/add/routes?panel={id}&from={i}&to={j}`, and RouteItem fills its steps from that trace.
  - With no path: "No way through from there to there."
- Browser tests:
  - `Dragging_a_piece_from_the_palette_places_it` (with Playwright `DragToAsync`);
  - `The_editor_fits_a_phone` (44 px);
  - screenshots `panel-editor-r9.png` and `panel-editor-picked.png`.

- [ ] **Step 1: Write the failing tests:**
  - `PlanCheckTests`: `Track_with_no_block_offers_to_paint_one`, `An_untied_signal_offers_to_choose_one`.
  - `PanelTraceTests`: `Two_presses_trace_and_offer_a_route`, `No_way_through_says_so`.
  - `RouteItem`: `A_trace_from_the_address_fills_the_steps`.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement.** Then the browser tests, remaking the baselines and the full E2E run.
- [ ] **Step 4: Update STATUS and commit.** `R9: trace a route in the editor, the plan check's fixes, in the browser, STATUS`
