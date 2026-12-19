# Web Phase 4D: the whole layout, lines, track states and labels — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** One panel can be chosen as the whole-layout drawing, shown first on Status and on Run trains. A "Plan settings" page sets the lines, how track states are shown, and whether numbers show on the plan, and each turnout, block and signal can override that. This ends Phase 4.

**Architecture:**
- **Server.** Two small changes.
  - `display.wholeLayout` names a panel. It is checked (it must name a panel) and renamed with the panel (`ReferenceMap`).
  - The built-in lines are always there. `LineConfig.Effective(own)` returns the built-ins the layout does not override (by id), then the layout's own lines. The snapshot sends the layout's own lines, and every user (server checker, web app) calls `Effective`. This also fixes the 4A deferred minor ("EffectiveLines drops the defaults once a line is added").
- **Web.**
  - `/settings/plan` holds three things:
    - the display form (track states, labels, the whole-layout drawing), saved with `SetDisplay`;
    - the lines list, with a page for each line (`LineItem`), on the `ItemPage` pattern;
    - each built-in line, with "Change", which adds a line of the same id.
  - `PanelLabels` decides which items show their id. `PanelTrack` and `PanelSignal` draw it.
  - Status shows the whole-layout panel first, and the deck puts it first in its tabs.

**Tech Stack:** .NET 11, ASP.NET Core minimal APIs, Blazor WebAssembly Razor class library, Radzen, NUnit, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`, which says:
- Phase 4 front end step 3: "Whole layout: a panel marked as the whole-layout drawing; Settings for lines, track states and what is shown".
- Under "A layout is a set of linked panels": "The whole-layout view is a seventh drawing the user makes … not a zoomed-out mosaic".
- In the config table: "`showLabel` (true, false or unset) on turnouts, blocks and signals: per-item override of 'show numbers on the plan'".

## Global Constraints

- **The web app keeps no copy of the layout.** Everything is saved as config edits. The server's checker has the last word, and its words are shown in full.
- **A change made elsewhere while a form is open is noticed.** The form offers "Load the new version" or "Keep mine", as every form does.
- **Dashed track means hidden or tunnel only.** Labels are at least 16 SVG units, with a halo in the panel's background colour so they read over track.
- **Every field has a label, and every control is at least 44 px.** At 390 px wide, no page scrolls sideways.
- **"Show numbers" shows the item's id, not its name.** The spec's words are "show numbers on the plan", and ids are the short stable keys.

## Review Focus

1. **A layout that overrides a built-in line, then removes its own copy.** The built-in comes back, and pieces naming it still draw and still pass the checker. Test: `Removing_an_override_brings_the_built_in_back` (Task 1).
2. **Renaming or removing the panel that is the whole-layout drawing.** A rename carries `wholeLayout` with it; a removal is refused with the checker's words. Test: `Renaming_the_whole_layout_panel_follows_it` and `Removing_the_whole_layout_panel_is_refused` (Task 1).
3. **The display form saved while someone else changed the display.** The notice shows; "Load the new version" replaces the typing; "Keep mine" saves the typing over theirs. Test: `A_display_change_elsewhere_is_noticed` (Task 3).
4. **An item's `showLabel` against the layout's choice.** An item set to "hide" stays hidden when the layout shows labels, and an item set to "show" shows when the layout hides them. Test: `An_item_overrides_the_layouts_choice` (Task 4).
5. **Status with no whole-layout panel, or with one naming a panel that has just been removed elsewhere.** No drawing, no error. Test: `Status_without_a_whole_layout_shows_no_drawing` (Task 5).

---

### Task 1: Server: built-in lines always there; `display.wholeLayout`

**Files:**
- Modify:
  - `src/DCCRailway.Api/Service/Config/RailwayConfig.cs`: `LineConfig.Effective`; `EffectiveLines` uses it; `DisplayConfig.WholeLayout`.
  - `src/DCCRailway.Service/Api/RailwaySnapshots.cs`: `Lines = config.Lines`.
  - `src/DCCRailway.Service/Config/ConfigValidator.cs`: `wholeLayout` must name a panel.
  - `src/DCCRailway.Service/Config/ReferenceMap.cs`: rename `display.wholeLayout`.
- Test: `test/DCCRailway.Service.Test/Config/LinesAndDisplayTests.cs`.

**Interfaces:**
- Produces:
  - `public static IReadOnlyList<LineConfig> LineConfig.Effective(IReadOnlyList<LineConfig>? own)`;
  - `string? DisplayConfig.WholeLayout`;
  - `ConfigSnapshot.Lines`, which is now the layout's own lines (null when it has none).

- [ ] **Step 1: Write the failing tests.**
  - `Built_in_lines_stay_when_the_layout_adds_its_own`: own `[branch]` gives main-1, main-2, yard, branch.
  - `An_own_line_overrides_a_built_in_of_the_same_id`: own `[yard #000000/2]` gives main-1, main-2, and yard as #000000/2.
  - `Removing_an_override_brings_the_built_in_back`: a panel piece uses `yard`. Add the own yard, then remove it. The checker passes, and the effective yard is the built-in.
  - `Whole_layout_must_name_a_panel`: the message is "display: wholeLayout names no panel 'nope'".
  - `Renaming_the_whole_layout_panel_follows_it`: a batch Rename of panel `main-line` to `main` gives `display.wholeLayout` == `main`.
  - `Removing_the_whole_layout_panel_is_refused`: the reply is refused and carries the wholeLayout message.
  - `Set_display_keeps_the_whole_layout`: `SetDisplay` with `{"wholeLayout":"yard"}` round-trips through save and load.
  - `The_snapshot_sends_the_layouts_own_lines`.
  - Update `LinesAndDisplayTests:67`: `EffectiveLines` now holds the built-ins as well.
- [ ] **Step 2: Run** `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~LinesAndDisplay"`. Expected: build errors, then failures.
- [ ] **Step 3: Implement.** Effective order: the built-ins in their order (each replaced by the own line of the same id), then the own lines that are not built-ins, in file order.
- [ ] **Step 4: Run** `scripts/test.sh`. Expected: exit 0. Fix any test that relied on the old rule, with a ruling.
- [ ] **Step 5: Commit** with `git commit -m "server: built-in lines always there; display.wholeLayout names a panel"`.

### Task 2: Lines in the web app: everything uses `Effective`; Plan settings page lists the lines; a line's page

**Files:**
- Create:
  - `src/DCCRailway.Web/Pages/PlanSettings.razor` (`/settings/plan`): "Lines" for now; Task 3 adds the display form.
  - `src/DCCRailway.Web/Pages/LineItem.razor` (`/settings/lines/{Id}` and `/add/lines`, with `?like={builtInId}`).
  - `src/DCCRailway.Web/Editing/LineFields.razor`.
- Modify:
  - `Panels/PieceLook.cs`, `Editing/PieceFields.razor` and `Pages/PanelItem.razor`: use `LineConfig.Effective(config.Lines)`.
  - `Pages/Settings.razor`: a "The plan" section with a link "Plan settings" (`settings/plan`).
- Test: `test/DCCRailway.Web.Test/LineItemTests.cs` and `PlanSettingsTests.cs`.

**Interfaces:**
- Consumes `LineConfig.Effective`.
- Produces the `PlanSettings` page, which Task 3 extends.

The lines list is one row per effective line: name (or id), a swatch, and the width.
- A built-in that is not overridden reads "Built in", with "Change" (`add/lines?like={id}&return=/settings/plan`).
- An own line has "Edit" (`settings/lines/{id}?return=/settings/plan`); one that overrides a built-in also reads "Changed from built in".
- At the bottom is "Add a line".

The line page:
- Fields: Id, Name, Colour (`#RRGGBB`, typed), Width (1–20), Note.
- `?like=` fills a new line from the built-in, with the same id.
- The remove note says "Pieces on this line go back to the built-in line of the same id, if there is one; otherwise the server refuses while a piece uses it."

- [ ] **Step 1: Write the failing tests.**
  - `PlanSettingsTests`:
    - `Lists_built_in_and_own_lines_with_their_links`;
    - `Settings_links_to_plan_settings`.
  - `LineItemTests`:
    - `Changing_a_built_in_adds_a_line_of_the_same_id`;
    - `Editing_an_own_line_saves_an_update`;
    - `A_refused_save_shows_the_checker`.
  - `PieceLookTests`: `A_piece_on_a_built_in_line_draws_in_its_colour_when_the_layout_has_own_lines`.
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `scripts/test.sh`. Expected: exit 0.
- [ ] **Step 5: Commit** with `git commit -m "web: plan settings list the lines; a line's page; built-in lines can be changed"`.

### Task 3: The display form on Plan settings

**Files:**
- Create: `src/DCCRailway.Web/Editing/DisplayForm.razor`.
- Modify: `Pages/PlanSettings.razor`.
- Test: `test/DCCRailway.Web.Test/DisplayFormTests.cs`.

**Interfaces:**
- Consumes `DisplayConfig` (all fields and `WholeLayout`) and `ConfigEdit.SetDisplay`.

The form is headed "How the plan shows the railway". Its fields:
- "Occupied block colour" (`#RRGGBB`);
- "Occupied block shown as" (fill / outline);
- "Set route colour";
- "Set route shown as" (centre line / fill);
- "A turnout's unset leg" (dimmed / hidden / shown);
- "Show numbers on the plan" (checkbox);
- "Whole-layout drawing" (none, or a panel).

Each select also offers "default (…)", which stores null.

Behaviour:
- Save sends one `SetDisplay`, with only the fields set (null fields left out).
- "Saved." appears once the edit is applied.
- A refusal shows `CheckerMessages`.
- A change elsewhere shows the notice, as Settings does. The form compares the display it opened with the snapshot's display after each config change, unless the change is its own save.

- [ ] **Step 1: Write the failing tests:**
  - `It_opens_with_the_display_as_it_is`;
  - `Saving_sends_one_set_display_with_only_the_fields_set`;
  - `Default_clears_a_field`;
  - `A_refused_save_shows_the_checker`;
  - `A_display_change_elsewhere_is_noticed` (Load the new version, and Keep mine);
  - `Our_own_save_is_not_a_change_elsewhere`.
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `scripts/test.sh`. Expected: exit 0.
- [ ] **Step 5: Commit** with `git commit -m "web: how the plan shows the railway, set in Plan settings"`.

### Task 4: Numbers on the plan: per-item "Show on the plan", and labels drawn

**Files:**
- Create: `src/DCCRailway.Web/Panels/PanelLabels.cs`.
- Modify:
  - `Editing/TurnoutFields.razor`, `Editing/BlockFields.razor` and `Editing/SignalFields.razor`: a "Show on the plan" select (the layout's choice / show / hide).
  - `Components/Panels/PanelTrack.razor` and `Components/Panels/PanelSignal.razor`: draw the label.
  - `Components/Panels/PanelView.razor`: pass which pieces are the first of their block.
  - `wwwroot/css/fascia.css`.
- Test: `test/DCCRailway.Web.Test/Panels/PanelLabelsTests.cs`, plus a rendering test in `PanelViewTests` and field tests in the existing item-page tests.

**Interfaces:**
- Produces `static string? PanelLabels.Turnout(RailwaySnapshot? s, PieceConfig piece)`, `Block(RailwaySnapshot? s, string blockId)` and `Signal(RailwaySnapshot? s, PieceConfig piece)`. Each returns the id to show, or null.

Rules:
- An item shows its label when `item.ShowLabel ?? display.ShowLabels ?? true`.
- A turnout shows its label on each turnout track piece, in the cell's bottom band.
- A block shows its label once, on the first piece of the block in drawing order, in the cell's top band.
- A signal shows its label below its piece.
- A label is drawn as `<g class="dcc-panel-label"><text …>` at 16 units, with a halo stroke in `Svg.Surface`, and is `aria-hidden` (the piece's name already says it).

- [ ] **Step 1: Write the failing tests:**
  - `Labels_follow_the_layouts_choice`;
  - `An_item_overrides_the_layouts_choice`;
  - `A_block_is_labelled_once`;
  - `No_snapshot_no_labels`;
  - `PanelView_draws_turnout_block_and_signal_labels`;
  - `Turnout_page_sets_show_on_the_plan` (and the same for blocks and signals).
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** `scripts/test.sh`. Expected: exit 0.
- [ ] **Step 5: Commit** with `git commit -m "web: numbers on the plan, by layout and by item"`.

### Task 5: The whole layout on Status and first on Run trains; e2e; README

**Files:**
- Modify:
  - `Pages/Status.razor`: a "Whole layout" section above the board when a whole-layout panel exists, drawn with `PanelView` (Fit, live) and a link "Open on Run trains" (`run?panel={id}`).
  - `Panels/PanelList.cs`: `Ordered` puts the whole-layout panel first.
- Create: `test/DCCRailway.Web.E2E/PlanSettingsTests.cs`.
- Modify: `README.md`, with sections "Plan settings" and "The whole layout".
- Test: `StatusPageTests` and `PanelListTests`.

- [ ] **Step 1: Write the failing tests:**
  - `Status_shows_the_whole_layout_first`;
  - `Status_without_a_whole_layout_shows_no_drawing`;
  - `The_whole_layout_panel_is_the_first_tab`;
  - e2e:
    - `A_whole_layout_chosen_in_plan_settings_shows_on_status`;
    - `A_built_in_line_changed_redraws_the_panels`;
    - `Hiding_numbers_removes_the_labels`;
    - `Plan_settings_fits_a_phone`.
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement**, and write the README sections.
- [ ] **Step 4: Run** `scripts/test.sh` and `scripts/test.sh --e2e`. Expected: both exit 0.
- [ ] **Step 5: Commit** with `git commit -m "web: the whole layout on Status and first on Run trains; Phase 4 ends"`.
