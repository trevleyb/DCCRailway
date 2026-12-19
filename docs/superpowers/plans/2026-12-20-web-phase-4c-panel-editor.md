# Web Phase 4C: the panel editor — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Panels can be made and changed in the browser: select, draw track by dragging, paint blocks and lines, place defined items from a "Not placed" tray, scenery, undo and redo, and a plan check, saved through the config edits every other form uses.

**Architecture:**
- **Pure C# in `src/DCCRailway.Web/Panels`:**
  - `TrackShapes` turns a set of legs into a piece, and back again, using 4B's `PanelGeometry`.
  - `Sketch` applies one editing action to a `PanelConfig` and returns a new `PanelConfig`.
  - `PlanCheck` lists a panel's problems and the layout's items that are not on any panel.
  - `EditHistory` keeps undo and redo.
- **One page, `Pages/PanelItem.razor`:**
  - It follows the `ItemPage`/`ItemForm`/`EditFrame` pattern that the routes, turnouts and looks pages use.
  - Its canvas is 4B's `PanelView`, drawn inert, with a grid behind it and a pointer layer on top.
- **Server:** nothing new. A panel is saved as one `ConfigEdit` batch, and the server's checker has the last word.

**Tech Stack:** .NET 11, Blazor WebAssembly Razor class library, Radzen, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`:
- Phase 4 front end step 2, "Edit": "the plan editor: select, draw track by dragging, paint blocks and lines, place defined items from the "not placed" tray, scenery, undo and redo, plan check";
- Goal 4 ("an editor that is easier than DCCPanelController");
- Constraints and Anti-goals;
- "Left to the builder: How undo and redo are kept in the editor (per session is enough)".

The concept canvas is not readable from this account (4B ledger). The editor's look comes from the spec's words and the existing item pages.

## Global Constraints

- **The web app keeps no copy of the layout.** A panel is opened from `Snapshot.Config.Panels` and saved with `EditAsync`. A change made elsewhere while the page is open shows `EditFrame`'s "changed elsewhere" notice, as every item page does.
- **The checker has the last word.** A refused save shows `CheckerMessages` with the server's words, and the drawing stays as it was. The plan check is advice and never blocks a save.
- **Dashed track means hidden or tunnel only.** The grid and the selection are drawn with solid lines.
- **Touch targets are at least 44 px; text is at least 13 px.** The page does not scroll sideways at 390 px: the canvas scrolls inside its own box.
- **Every tool and action is a real `<button>` with `aria-pressed` or a name**, and every field has a label. Drawing on the canvas needs a pointer. Everything else (the selected piece's fields, rotate, delete, undo, redo, placing from the tray at a typed cell) works from the keyboard.
- **Radzen** is used for inputs, through the existing field components (`TextField`, `RadzenDropDown`, `RadzenNumeric`). Tool buttons are plain `dcc-button`s.
- **Undo and redo are per page visit,** at most 100 steps.

## Review Focus

1. **A stroke that turns more sharply than 45° in one cell, or that crosses track it cannot join.** The stroke stops at the last cell it can draw, and nothing else changes. Test: `A_sharp_turn_ends_the_stroke` and `Crossing_track_it_cannot_join_leaves_it_alone` (Task 1).
2. **Saving a panel the server refuses** (for example, a name already taken by a renamed panel, or an item removed elsewhere). The server's words are shown, and the drawing and the undo history are kept. Test: `A_refused_save_shows_the_checker_and_keeps_the_drawing` (Task 3).
3. **Shrinking the grid below pieces already placed.** The plan check lists each piece outside, and the save is refused by the server with its words. Test: `Pieces_outside_the_grid_are_listed` (Task 2) and `Shrinking_the_grid_lists_the_pieces_left_outside` (Task 3).
4. **Undo after a save, and a change elsewhere.** Undo after a save changes only the draft, never the saved panel, and a change elsewhere shows the notice and leaves the history alone. Test: `Undo_after_saving_changes_only_the_draft` (Task 3).
5. **A phone 390 px wide.** The page does not scroll sideways, the canvas scrolls in its box, and every tool is at least 44 px. Test: the e2e `At_phone_width_the_editor_fits_and_its_tools_are_44px` (Task 6).

---

## Shapes

### `TrackShapes` (`Panels/TrackShapes.cs`)

- `static PieceConfig? PieceFor(IReadOnlySet<int> legs, int col, int row, PieceConfig? keep = null)`. It gives the track piece whose legs (from `PanelGeometry.Legs`) are exactly `legs`, or null when no piece has them:
  - Two opposite legs make a `straight`, at rotation `((a - 2) mod 8 mod 4) * 45`, where `a` is either leg.
  - Two legs three steps apart make a `corner`, at the rotation `r` for which `{1+r, 6+r}` equals the legs.
  - Three legs `{s, s+4, d}`, where `d` is `s+4±1`, make a turnout. Here `s` is the straight leg, `x = s+4` is the through leg and `d` is the diverging leg.
    - When `d = x - 1`, it is a `turnout-left` at rotation `(x - 2) * 45`.
    - When `d = x + 1`, it is a `turnout-right` at rotation `(x - 2) * 45` when `x` is even, else `x * 45`. This matches 4B's angled pattern.
  - All directions are mod 8.
  - `keep` carries over the piece's `line`, `block`, `hidden`, `turnout`, `color` and `layer`.
- `static IReadOnlySet<int> LegsOf(PieceConfig piece)`: the directions of `PanelGeometry.Legs(piece)`.
- The round trip is the test: for every track type at every rotation, `LegsOf(PieceFor(LegsOf(p)))` equals `LegsOf(p)`. Only the four track types are made; styles are kept from `keep`.

### `Sketch` (`Panels/Sketch.cs`)

Every method takes a `PanelConfig` and returns a new `PanelConfig`; nothing is changed in place. "The track at a cell" means the track piece whose `col`/`row` is that cell.

- `Stroke(PanelConfig p, IReadOnlyList<(int Col, int Row)> cells, string? line)` draws track along the cells.
  - Each step must be to one of the 8 neighbours; a step that is not ends the stroke.
  - The leg directions of a cell come from its neighbours in the stroke: the direction to the cell before it and to the cell after it. The first and last cells have one leg.
  - A cell with one leg that holds no track gets a straight in line with that leg, so a drag draws track in every cell it covers.
  - In each cell, the new legs are joined with the legs of the track already there, and `PieceFor` makes the piece.
  - When no piece has the joined legs, the cell is left as it was and the stroke ends there. That covers a turn sharper than 45° and an unjoinable crossing.
  - A new piece takes `line`. A changed piece keeps its own fields (`keep`).
- `Erase(PanelConfig p, IReadOnlyList<(int Col, int Row)> cells)` removes every piece whose box holds one of the cells.
- `PaintBlock(PanelConfig p, cells, string? block)` and `PaintLine(PanelConfig p, cells, string? line)` set that field on every track piece at the cells. A null value clears it.
- `Place(PanelConfig p, PieceConfig piece)` adds a piece. A track piece replaces the track at its cell. Anything else is added on top.
- `Replace(PanelConfig p, int index, PieceConfig piece)`, `Remove(PanelConfig p, int index)`, and `Rotate(PanelConfig p, int index, int by)`. `Rotate` adds `by * 45` mod 360.
- `Assign(PanelConfig p, int index, string kind, string id)` sets a piece's `turnout`, `signal`, `route` or `block` from the tray.
- `Resize(PanelConfig p, int cols, int rows)` changes the size only; no pieces move.

### `PlanCheck` (`Panels/PlanCheck.cs`)

- `record PlanProblem(int? Index, string Text)`: the index of the piece, and the words.
- `static IReadOnlyList<PlanProblem> Check(PanelConfig p)` gives these, in piece order:
  - "piece 3 (straight) at 12,4 is outside the 10 × 6 grid";
  - "a straight at 2,1 ends at nothing to the east": a track leg whose neighbouring cell has no track leg pointing back, unless it is an `End` leg or at the grid's edge;
  - "a turnout at 4,1 names no turnout";
  - "a straight at 2,1 has no line";
  - "two track pieces share 3,2".
- `static IReadOnlyList<(string Kind, string Id, string Label)> NotPlaced(ConfigSnapshot c, PanelConfig draft)` lists the turnouts, signals, routes and blocks of the layout that no panel shows. For the panel being edited, the draft counts in place of its saved version. The list is sorted by kind (turnouts, blocks, signals, routes), then by id, and the label is `Chips.Label(id, name)`.

### `EditHistory` (`Panels/EditHistory.cs`)

- `EditHistory(PanelConfig start)`.
- `PanelConfig Current`.
- `void Do(PanelConfig next)`: does nothing when `next` is the same as `Current` (compared with `Edits.Same`); otherwise it pushes and clears redo.
- `bool CanUndo`, `bool CanRedo`, `void Undo()`, `void Redo()`.
- The history keeps at most 100 steps; the oldest goes first.

### The page (`Pages/PanelItem.razor`, `@page "/panels/{Id}"` and `@page "/add/panels"`)

**The frame:**
- `ItemForm<PanelConfig>` for `ConfigKind.Panels`:
  - it finds the panel with `s.Panels?.FirstOrDefault(p => p.Id == id)`;
  - a blank panel is `new PanelConfig("", 12, 6, [])`;
  - the tidy step trims the id and makes `Name` and `Note` optional.
- Noun "panel"; `ListPath` "/settings".
- The draft is `form.Item`, kept in step with `EditHistory.Current`.

**Above the canvas:**
- The fields Id (`TextField`), Name, Order (`RadzenNumeric`), Columns and Rows (`RadzenNumeric`, 1–200).

**The tool bar:** `<div role="toolbar" aria-label="Tools">`, with these `aria-pressed` buttons:
- Select;
- Track (with a Line drop-down: the layout's lines, or "none");
- Erase;
- Paint block (with a Block drop-down: the layout's blocks, or "none" to clear);
- Paint line (with a Line drop-down);
- Text, Label, Rectangle, Circle, Line (scenery);
- Link (with a Panel drop-down);
- Button, Turnout button.

**The actions:** Undo, Redo, Rotate (for the selection), Delete (for the selection).

**The canvas:** `div.dcc-editor-canvas` (overflow auto). Inside it, `div.dcc-editor-sheet` has `position: relative` and a width of `cols × 40px`. It holds, bottom to top:
- the grid (an SVG of solid 1 px `#D5DBD0` lines at each cell);
- `<div inert><PanelView Panel="draft" Small="true"/></div>`;
- the selection (a 2 px `#1B57A0` rectangle round the selected piece's box);
- `div.dcc-editor-pointer` (absolute, inset 0, `touch-action: none`).

**Pointer:**
- The cell is `(floor(OffsetX / 40), floor(OffsetY / 40))` on `div.dcc-editor-pointer`, clamped to the grid.
- `pointerdown` starts a stroke, `pointermove` adds each new cell (a jump across several cells fills in the cells between on a straight or 45° line), and `pointerup` ends it.
- A stroke ends in one `EditHistory.Do`:
  - Track gives `Stroke`.
  - Erase gives `Erase`.
  - Paint block and Paint line give `PaintBlock` and `PaintLine`.
  - Select picks the topmost piece whose box holds the cell (the last in drawing order), or none.
  - A scenery, link or button tool places its piece at the cell it was pressed on and selects it.

**The selected piece's fields** (`Editing/PieceFields.razor`), shown under the canvas:
- every piece: its type and cell in words, Rotate, Delete, Layer;
- track: Line, Block, Hidden, Style (none or one of `PieceTypes.Styles`);
- turnout: Turnout;
- turnout button: Turnout, Lit when;
- button: Name, and its turnout actions as rows of turnout, when on and when off;
- label and text: Text, Size, Bold, Align, Wrap;
- rectangle and circle: Fill, Border colour, Radius;
- signal: Signal; route: Route; link: Panel;
- colour pieces: Colour.

Each change is one `EditHistory.Do`.

**"Not placed" tray** (`Editing/NotPlacedTray.razor`):
- It lists `PlanCheck.NotPlaced`, grouped under "Turnouts", "Blocks", "Signals" and "Routes".
- Picking an item arms it, and the next press on the canvas places it:
  - a turnout goes on the turnout piece at that cell (`Assign`); on a cell with no turnout piece, it becomes a `turnout-button` there;
  - a block paints the track at that cell (`PaintBlock`);
  - a signal or a route becomes a `signal` or `route` piece there.
- Keyboard alternative: Col and Row fields with "Place here".

**Plan check** (`Editing/PlanCheckList.razor`):
- It is headed "Plan check" and lists the `PlanCheck.Check` texts, or says "Nothing to fix".
- A problem with a piece is a button that selects that piece.

**Where the editor is reached:**
- Settings gets a "Panels" section, like "Throttle looks": each panel's name with "Edit" (`panels/{id}?return=/settings`), and "Add a panel" (`add/panels?return=/settings`).
- The Run trains deck gets an "Edit panel" link (`panels/{id}?return=/run?panel={id}`) beside Full screen, shown when a single panel is shown and the deck is not in full screen.

**Styles:** `.dcc-editor*` in `fascia.css`.

---

### Task 1: Track shapes and sketch actions

**Files:**
- Create: `src/DCCRailway.Web/Panels/TrackShapes.cs` and `src/DCCRailway.Web/Panels/Sketch.cs`.
- Test: `test/DCCRailway.Web.Test/Panels/TrackShapesTests.cs` and `test/DCCRailway.Web.Test/Panels/SketchTests.cs`.

**Interfaces:**
- Produces `TrackShapes` and `Sketch`, as shaped above.
- Consumes 4B's `PanelGeometry.Legs`, `Point` and `Box`.

- [ ] **Step 1: Write the failing tests.**
  - `TrackShapesTests`:
    - `Every_track_piece_at_every_rotation_round_trips`: four types × eight rotations, so `PieceFor(LegsOf(p))` has the same legs as `p`.
    - `Opposite_legs_are_a_straight`: `{2,6}` is a straight at 0, and `{3,7}` is a straight at 45.
    - `Legs_three_apart_are_a_corner`: `{1,6}` is a corner at 0, and `{2,5}` is a corner at 180.
    - `A_straight_with_a_leg_beside_its_far_end_is_a_turnout`: `{6,2,1}` is a left turnout at 0, `{6,2,3}` a right turnout at 0, and `{5,1,2}` a right turnout at 45 (the angled one).
    - `Legs_no_piece_has_are_null`: `{2,4}`, `{2}` and `{0,2,4,6}` give null.
    - `Keep_carries_line_block_turnout_and_hidden`.
  - `SketchTests`:
    - `A_stroke_west_to_east_draws_straights`: cells (0,1)…(3,1) give straights at all four cells, the end cells included.
    - `A_stroke_that_bends_45_draws_a_corner`: (0,1),(1,1),(2,0),(3,0) gives a corner at (1,1) with legs {6,1}, and a corner at (2,0) with legs {5,2}.
    - `A_sharp_turn_ends_the_stroke`: (0,1),(1,1),(1,0) draws (0,1) and leaves (1,1) and (1,0) empty.
    - `A_stroke_that_leaves_a_straight_makes_a_turnout`: a straight run along row 1, then a stroke (2,1),(3,0) makes (2,1) a `turnout-left` that keeps the straight's line and block.
    - `Crossing_track_it_cannot_join_leaves_it_alone`: a vertical stroke across a horizontal straight leaves the straight as it was.
    - `A_stroke_takes_the_line_given`.
    - `Erase_removes_every_piece_whose_box_holds_a_cell`, which includes a two-wide text.
    - `Paint_block_and_line_set_and_clear_track_only`.
    - `Rotate_adds_45_and_wraps`.
    - `Assign_sets_the_turnout_signal_route_or_block`.
    - `Place_puts_track_in_place_of_track_and_scenery_on_top`.
    - `Nothing_is_changed_in_place`: the original panel's pieces are untouched.
- [ ] **Step 2: Run** `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~TrackShapes|FullyQualifiedName~SketchTests"`. Expected: the build fails.
- [ ] **Step 3: Implement** the two files.
- [ ] **Step 4: Run** the same filter. Expected: all pass.
- [ ] **Step 5: Commit** with `git commit -m "web: track shapes and sketch actions for the panel editor"`.

### Task 2: Plan check, the not-placed list and undo history

**Files:**
- Create: `src/DCCRailway.Web/Panels/PlanCheck.cs` and `src/DCCRailway.Web/Panels/EditHistory.cs`.
- Test: `test/DCCRailway.Web.Test/Panels/PlanCheckTests.cs` and `test/DCCRailway.Web.Test/Panels/EditHistoryTests.cs`.

**Interfaces:**
- Produces `PlanCheck.Check`, `PlanCheck.NotPlaced`, `PlanProblem` and `EditHistory`, used by Tasks 3–5.

- [ ] **Step 1: Write the failing tests.**
  - `PlanCheckTests`:
    - `A_joined_line_has_no_problems`;
    - `A_loose_end_is_named_with_its_direction`;
    - `An_arrow_end_and_the_grid_edge_are_not_loose`;
    - `A_turnout_with_no_turnout_is_listed`;
    - `Track_with_no_line_is_listed`;
    - `Two_track_pieces_in_one_cell_are_listed`;
    - `Pieces_outside_the_grid_are_listed`;
    - `Not_placed_lists_items_no_panel_shows_and_counts_the_draft`.
  - `EditHistoryTests`:
    - `Do_then_undo_then_redo`;
    - `A_new_change_clears_redo`;
    - `The_same_panel_again_is_not_a_step`;
    - `At_most_100_steps_are_kept`.
- [ ] **Step 2: Run** them. Expected: the build fails.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** them. Expected: all pass.
- [ ] **Step 5: Commit** with `git commit -m "web: plan check, not-placed list and undo history"`.

### Task 3: The panel page: open, fields, save, undo; reached from Settings and Run trains

**Files:**
- Create: `src/DCCRailway.Web/Pages/PanelItem.razor` (the frame, the fields, the canvas drawing without the pointer, undo and redo).
- Modify:
  - `PanelView.razor`: none needed (`Small` exists).
  - `Pages/Settings.razor`: the "Panels" section.
  - `Components/Panels/PanelDeck.razor`: the "Edit panel" link.
  - `fascia.css`.
- Test: `test/DCCRailway.Web.Test/Panels/PanelItemTests.cs`, and `SettingsPageTests` / `PanelDeckTests` for the links.

**Interfaces:**
- Consumes Tasks 1–2.
- Produces `PanelItem` with the private methods `Apply(PanelConfig next)` (one history step) and `Select(int? index)`. Tasks 4 and 5 add the pointer, the tools, the piece fields and the tray to this page.

- [ ] **Step 1: Write the failing tests.**
  - `PanelItemTests`:
    - `Opening_a_panel_shows_its_fields_and_drawing`;
    - `Adding_a_panel_saves_one_add_edit`;
    - `Renaming_and_resizing_save_one_batch` (rename then update, as `Edits.Save` makes);
    - `A_refused_save_shows_the_checker_and_keeps_the_drawing`;
    - `Shrinking_the_grid_lists_the_pieces_left_outside`;
    - `Undo_and_redo_step_through_field_changes`;
    - `Undo_after_saving_changes_only_the_draft`;
    - `A_change_elsewhere_shows_the_notice`;
    - `A_missing_panel_says_so`.
  - In `SettingsPageTests`: `Settings_lists_panels_with_edit_and_add`.
  - In `PanelDeckTests`: `A_panel_has_an_edit_link_back_to_itself`.
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** them, then `scripts/test.sh`. Expected: they pass, and the script exits 0.
- [ ] **Step 5: Commit** with `git commit -m "web: the panel page: open, fields, save, undo and redo"`.

### Task 4: Drawing on the canvas: tools, strokes, selection and the piece's fields

**Files:**
- Modify: `Pages/PanelItem.razor` (the tool bar, the pointer layer, the selection).
- Create: `src/DCCRailway.Web/Editing/PieceFields.razor`.
- Test: `test/DCCRailway.Web.Test/Panels/PanelCanvasTests.cs`.

**Interfaces:**
- Consumes `Sketch`, `EditHistory`, and the page's `Apply`/`Select`.

- [ ] **Step 1: Write the failing tests** (bUnit `PointerDown`/`PointerMove`/`PointerUp` on `.dcc-editor-pointer` with `OffsetX`/`OffsetY`):
  - `The_track_tool_draws_a_stroke_as_one_undo_step`;
  - `A_fast_move_fills_the_cells_between`;
  - `Erase_and_paint_follow_the_drag`;
  - `Select_picks_the_topmost_piece_and_shows_its_fields`;
  - `Rotate_and_delete_act_on_the_selection_and_undo`;
  - `Editing_a_field_is_one_step` (turnout of a turnout piece, text of a text, a button's turnout row);
  - `A_scenery_tool_places_and_selects_its_piece`;
  - `Tools_are_pressed_buttons_in_a_toolbar`.
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** them, then `scripts/test.sh`. Expected: they pass, and the script exits 0.
- [ ] **Step 5: Commit** with `git commit -m "web: draw, erase, paint and select on the panel canvas"`.

### Task 5: The "Not placed" tray and the plan check on the page

**Files:**
- Create: `src/DCCRailway.Web/Editing/NotPlacedTray.razor` and `src/DCCRailway.Web/Editing/PlanCheckList.razor`.
- Modify: `Pages/PanelItem.razor`.
- Test: `test/DCCRailway.Web.Test/Panels/NotPlacedTrayTests.cs` and `PlanCheckListTests.cs`.

**Interfaces:**
- Consumes `PlanCheck.NotPlaced` and `Check`, and `Sketch.Assign`, `PaintBlock` and `Place`.

- [ ] **Step 1: Write the failing tests:**
  - `The_tray_groups_what_no_panel_shows`;
  - `An_armed_turnout_goes_on_the_turnout_piece_pressed`;
  - `An_armed_turnout_on_a_plain_cell_becomes_a_turnout_button`;
  - `An_armed_block_paints_the_track_pressed`;
  - `An_armed_signal_or_route_becomes_a_piece`;
  - `Place_here_places_at_the_typed_cell`;
  - `A_placed_item_leaves_the_tray`;
  - `The_plan_check_lists_problems_and_a_tap_selects_the_piece`;
  - `Nothing_to_fix_when_clean`.
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** them, then `scripts/test.sh`. Expected: they pass, and the script exits 0.
- [ ] **Step 5: Commit** with `git commit -m "web: the not-placed tray and the plan check in the panel editor"`.

### Task 6: End to end, README

**Files:**
- Create: `test/DCCRailway.Web.E2E/PanelEditorTests.cs`.
- Modify: `README.md`, with a section "Editing a panel" under the web app, and a link from "Panels on Run trains".

- [ ] **Step 1: Write the failing e2e tests:**
  - `A_new_panel_drawn_in_the_browser_runs_on_Run_trains`:
    - in Settings, choose Add a panel; give the id `test-loop` and 8 columns by 4 rows;
    - with the Track tool, drag along row 1 from column 0 to 6, then from (3,1) up to (4,0) and on to (6,0);
    - pick the turnout `t1` in the tray and press (3,1);
    - Save;
    - on Run trains, the tab `test-loop` shows "Turnout t1, closed", and tapping it gives "Turnout t1, thrown".
  - `A_refused_save_shows_the_servers_words`: Add a panel with the id `main-line` (taken), Save, and see the server's message under "Not saved".
  - `Undo_and_redo_in_the_browser`.
  - `At_phone_width_the_editor_fits_and_its_tools_are_44px`.
- [ ] **Step 2: Run** `dotnet test test/DCCRailway.Web.E2E -e DCC_E2E=1 --filter "FullyQualifiedName~PanelEditorTests"`. Expected: they fail.
- [ ] **Step 3: Implement** whatever the e2e tests show missing, and write the README section.
- [ ] **Step 4: Run** `scripts/test.sh` and `scripts/test.sh --e2e`. Expected: both exit 0.
- [ ] **Step 5: Commit** with `git commit -m "web: the panel editor end to end; Phase 4C ends"`.
