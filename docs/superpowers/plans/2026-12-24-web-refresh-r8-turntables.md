# Web refresh R8: turntable stopping positions Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A turntable is set up as the prototype's §10c:
- a number of steps round the circle;
- which steps have a track, typed as ranges or clicked on the circle;
- a bridge whose two ends both line up, or only one end;
- each step with a track named, with its command, the block it joins (a setting), and a Turn to it button.

The panel gains a resizable turntable piece that draws a stub at each step with a track.

**Architecture:**
- The bay's own angle is replaced by its step: `TurntableBay.Number` is now the step (1…Steps).
- `TurntableConfig` gains `Steps` and `BothEnds`, and each bay gains `Join` (a block id).
- A pure helper, `TurntableSteps`, gives the angle, the far end, and range parsing and formatting.
- The editor, the wheel and the item page move onto steps.
- A new piece type, `turntable`, draws from the turntable's config.
- The topology counts track that ends against a turntable piece as joined, not loose.

**Tech Stack:** C# records, System.Text.Json config, Blazor and bUnit, Playwright.

**Spec:** docs/superpowers/specs/2026-12-23-web-refresh-design.md, the "Turntables (§10c)" section. The prototype `docs/superpowers/mockups/2026-12-23-refresh/prototype.html` §10c is the design authority.

## Global Constraints

- **Angles:** 0 is the top, going clockwise. Step 1 is at 0°, and step k is at (k−1) × 360 / Steps.
- **Far end:** with `BothEnds`, the far end of step k is ((k − 1 + Steps/2) mod Steps) + 1. Steps must then be even.
- **Joins are a setting, not drawn geometry.** The piece draws its stubs at the steps' true angles.
- **No converter.** The samples are rewritten, and an old file with `angle` is refused as an unknown field. Config records refuse unknown keys where they already do; `TurntableBay` keeps its current handling.
- **Theme:** dcc.css uses only `--dcc-*` theme variables.
- **Phone:** controls are at least 44 px.

## Review Focus

1. **Ranges typed badly.** Input such as "1-6,,10–12", "6-1", "0", "19" with 18 steps, or "a". A reasonable person expects:
   - the good parts kept;
   - en dash, hyphen and spaces all accepted;
   - a reversed range taken as written backwards (6-1 means 1–6);
   - anything out of range named in an error, and nothing saved until it is fixed.
   - Test: `TurntableStepsTests.Ranges_parse_forgivingly_and_name_what_is_wrong`.
2. **Steps lowered below a bay's number** (18 → 8 with a bay at step 15). The validator refuses it, and names the bay. The editor's step field warns before saving.
   - Test: `TurntableConfigTests.A_bay_beyond_the_steps_is_refused`.
3. **Both ends with an odd step count.** It is refused ("both ends need an even number of steps").
   - Test: `TurntableConfigTests.Both_ends_need_an_even_number_of_steps`.
4. **A join names a block that does not exist.** It is refused. A step with a track and no join is a warning (the check).
   - Test: `TurntableConfigTests.Joins_must_be_blocks_and_unjoined_steps_are_warned`.
5. **The turntable piece names a turntable that does not exist, or none.** The validator refuses it, as for other pieces. The piece draws a plain pit.
   - Test: `PanelConfigTests.A_turntable_piece_names_a_turntable` (or the existing panel validator test file).

---

### Task 1: The model, the checks, the samples

**Files:**
- Modify: `src/DCCRailway.Api/Service/Config/RailwayConfig.cs` (TurntableConfig, TurntableBay)
- Create: `src/DCCRailway.Api/Service/Config/TurntableSteps.cs`
- Modify: `src/DCCRailway.Service/Config/ConfigValidator.cs` (CheckTurntables)
- Modify: `samples/layout-demo/turntables.json`, `samples/rules-demo.json`
- Test: `test/DCCRailway.Service.Test/Config/TurntableConfigTests.cs`, `test/DCCRailway.Service.Test/TurntableTests.cs`, a new `test/DCCRailway.Service.Test/Config/TurntableStepsTests.cs`, and every test that builds a bay with `Angle`

**Interfaces:**
- `TurntableConfig`:
  - `int Steps` (default 24; 2 to 72).
  - `bool BothEnds` (default true).
  - `Bays` as before.
- `TurntableBay(int Number)`:
  - `Number` is now the step.
  - `Angle` is removed.
  - It gains `string? Join` (a block id).
- `static class TurntableSteps`:
  - `double Angle(int step, int steps)`.
  - `int? FarEnd(int step, int steps, bool bothEnds)`: null when not both ends.
  - `IReadOnlyList<int> Parse(string text, int steps, out IReadOnlyList<string> problems)`:
    - Parts are split on commas.
    - A part is `n` or `a–b`, with `-` or `–` and any spaces.
    - A reversed range is swapped.
    - The result is sorted and distinct.
    - Each problem names the part: "'19' is beyond 18 steps", "'a' is not a step or a range".
  - `string Format(IEnumerable<int> steps)`: runs of 3 or more as `a–b`, pairs and singles as numbers, joined by ", ". For example, `1–6, 10–12, 15–18`.
  - `const int MaxSteps = 72`, `DefaultSteps = 24`.
- Validator messages, prefixed `turntable '{id}':`:
  - "steps must be 2 to 72, got {n}"
  - "both ends need an even number of steps, got {n}"
  - "bay {k} is beyond its {n} steps"
  - "bay {k} joins unknown block '{b}'"
  - Warning: "step {k} ({name}) has a track but joins nothing on the plan"
  - The old angle checks go.
- Samples:
  - The demo `tt` gets `steps: 8`, `bothEnds: true`, and the eight bays as steps 1–8 with names as now.
  - Joins: step 1 Lead joins `E`, step 5 "To the main" joins `C`. The rest have no join, so they are warnings, which shows the check.
  - Check first that the demo's validation tests do not require zero warnings. If they do, join the stalls to the yard blocks there are, and record a ruling.
  - `rules-demo.json` is rewritten the same way.

- [ ] **Step 1: Write the failing tests.**
  - `TurntableStepsTests`:
    - `Angle_follows_the_step`: Angle(1, 18) = 0, Angle(3, 18) = 40, Angle(18, 18) = 340.
    - `Far_end_is_half_way_round`: FarEnd(3, 18, true) = 12, FarEnd(12, 18, true) = 3, FarEnd(3, 18, false) = null.
    - `Ranges_parse_forgivingly_and_name_what_is_wrong`:
      - "1–6, 10-12,15 – 18" with 18 steps gives 1..6, 10..12, 15..18 and no problems.
      - "6-1" gives 1..6.
      - "0, 19, a" gives an empty list, with three problems naming '0', '19' and 'a'.
    - `Format_writes_runs`: [1,2,3,4,5,6,10,11,12,15,16,17,18] → "1–6, 10–12, 15–18"; [1,2,5] → "1, 2, 5"; [] → "".
  - `TurntableConfigTests`:
    - `A_bay_beyond_the_steps_is_refused`.
    - `Both_ends_need_an_even_number_of_steps`.
    - `Steps_must_be_2_to_72`.
    - `Joins_must_be_blocks_and_unjoined_steps_are_warned`.
    - Update the angle tests (shared angle, angle range): delete them, and record a ruling.
  - The demo layout still loads and validates (existing sample tests).
- [ ] **Step 2: Run them.** `dotnet test test/DCCRailway.Service.Test` should fail.
- [ ] **Step 3: Implement** the model, the helper, the validator and the samples, then fix every compile break in the tests (`Angle =` goes).
- [ ] **Step 4: Run the tests.** Service, Api, Server and Web should all pass, apart from Web tests that Task 2 owns. Run the whole web suite, and fix compile breaks with the smallest change, marking them for Task 2.
- [ ] **Step 5: Commit.** `R8: turntable steps, both ends and joins replace each bay's angle`

### Task 2: The wheel, the editor and the page

**Files:**
- Modify: `src/DCCRailway.Web/Components/TurntableWheel.razor`. Ticks go at every step (grey with no track, accent with a track). The bridge is drawn with both ends when `BothEnds`. Bay buttons sit at their step's true angle; the existing spreading for buttons that are too close stays. A new parameter `Func<int, Task>? StepClicked` makes every step clickable when it is given (the editor).
- Rewrite: `src/DCCRailway.Web/Editing/BayRows.razor`, which becomes the steps table.
- Modify: `src/DCCRailway.Web/Editing/TurntableFields.razor`
- Modify: `src/DCCRailway.Web/Pages/AccessoryItem.razor` (the turntable's check box under the wheel)
- Test: `test/DCCRailway.Web.Test/TurntableWheelTests.cs`, `TurntablePageTests.cs`, and the editor tests (`AccessoryFormTests` turntable parts)

**Interfaces:**
- Consumes `TurntableSteps` from Task 1.
- `TurntableFields` adds the following fields after Area:
  - "Steps around the circle": `input[type=number].dcc-tt-steps`, 2–72, followed by the words "one step every {360/steps}°" (`.dcc-tt-every`).
  - "Steps with a track": `input.dcc-tt-ranges`.
    - Its value is `TurntableSteps.Format(bay numbers)`.
    - On change it parses. Problems show in `.dcc-tt-problems`, and the bays are left unchanged.
    - Otherwise, steps added get a new bay (`Address` = the last bay's address + 1 or 1, `State` closed). Steps removed drop their bay.
    - The help line reads "Type them, or click a step on the circle to add or remove its track."
  - "When the bridge is at a step": two segment buttons, `button.dcc-tt-both` "Both ends line up" and `button.dcc-tt-one` "One end only", each with `aria-pressed`.
- `BayRows` is a table, `table.dcc-tt-steps-table`, with the columns Step, Angle, Name, Command, Joins on the plan, Far end, and a last cell.
  - **Command** keeps today's address/state or route fields.
  - **Joins** is a `select` of "Not joined" plus the blocks.
  - **Far end** shows the far step, and adds "(no track)" when that step has no bay. It shows "—" when one end only.
  - **Last cell:** `button.dcc-tt-turn` "Turn to it". This uses the existing turn path that `TurntableTurn` / the wheel use, and is disabled while editing an unsaved item.
- On the item page, the wheel is drawn with `StepClicked` while editing.
  - Under the wheel, the words read "The bridge is at step {k}, so its far end is at {f}." (or "Where the bridge is, is not known."), then "Grey steps have no track."
  - `.dcc-tt-check` lists the validator's warnings for this turntable, as "Check · {n} thing(s) to fix" with each warning's text, or is absent when there are none.

- [ ] **Step 1: Write the failing tests:**
  - `TurntableWheelTests`:
    - `Every_step_has_a_tick_and_steps_without_track_are_grey`: 18 steps and bays 1–6 give 18 ticks, 12 of them `dcc-wheel-tick--none`.
    - `Both_ends_draw_a_far_end`: `.dcc-wheel-bridge-end` count is 2 with BothEnds and 1 without.
    - `A_bay_sits_at_its_steps_angle`: step 4 of 18 is at 60°. Read the button's left and top percentages against the existing Point maths.
    - `Clicking_a_step_in_the_editor_toggles_its_track`: with `StepClicked`, clicking step 8's tick button calls back with 8.
  - `TurntablePageTests` (editing the demo `tt`):
    - `The_steps_and_ranges_fields_follow_the_bays`: steps field 8, ranges "1–8", "one step every 45°".
    - `Typing_ranges_adds_and_removes_bays`: "1–4, 6" leaves bays 1, 2, 3, 4, 6.
    - `Bad_ranges_say_what_is_wrong_and_change_nothing`: "1-4, 12" with 8 steps shows "'12' is beyond 8 steps" and keeps the bays.
    - `The_table_shows_each_steps_angle_far_end_and_join`: the row for step 2 shows 45°, far end 6, and the join select.
    - `One_end_only_hides_the_far_end`.
    - `The_check_lists_unjoined_steps`.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement.** Add CSS in dcc.css for `.dcc-tt-*`: a table in the refresh's list style, segment buttons as `.dcc-b` with `aria-pressed`, and `.dcc-wheel-tick--none` using `var(--dcc-line)`.
- [ ] **Step 4: Run the web suite.** It should pass.
- [ ] **Step 5: Commit.** `R8: the turntable page: steps, ranges, both ends, the steps table and the check`

### Task 3: The turntable piece

**Files:**
- Modify: `src/DCCRailway.Api/Service/Config/PanelConfig.cs`:
  - `PieceTypes.Turntable = "turntable"`, added to `All` and `Resizable`.
  - `PieceConfig.Turntable` (string?).
- Modify: the panel validator, wherever other piece references are checked (find the check of `Turnout`/`Signal` ids on pieces).
- Modify: `src/DCCRailway.Api/Service/Topology/TrackTopology.cs`. A track leg that would join a cell covered by a turntable piece counts as joined to the turntable: neither loose nor a buffer. `TurntableEnds` lists them.
- Modify: the panel drawing (`src/DCCRailway.Web/Panels/TrackDrawing.cs` / the piece renderer that draws platforms and buildings). The turntable piece draws:
  - the pit as a circle filling the piece;
  - the bridge at the current bay's angle, with both ends when BothEnds;
  - a radial stub from the rim to the piece's edge at each bay's angle.
- Modify: the piece fields editor (`PieceFields`) with a turntable select for the piece.
- Test: `test/DCCRailway.Api.Test` (topology) or the existing topology tests; `test/DCCRailway.Web.Test/Panels/PanelPiecesTests.cs`; panel validator tests.

**Interfaces:**
- Consumes `TurntableSteps.Angle` from Task 1.
- The piece's SVG is `g.dcc-piece-turntable`, containing `circle.dcc-tt-pit`, `line.dcc-tt-stub` (one per bay, `data-step`), and `g.dcc-tt-bridge`.

- [ ] **Step 1: Write the failing tests:**
  - `PieceTypes_include_a_resizable_turntable`.
  - The validator: `A_turntable_piece_names_a_turntable`. An unknown id fails with "piece {i} ({type}) names unknown turntable 'x'", matching the existing wording style for turnouts. A missing id fails too.
  - Topology: `Track_against_a_turntable_is_not_loose`. A straight piece east of a 3×3 turntable piece, facing it, is in `TurntableEnds` and not in `LooseEnds`.
  - `PanelPiecesTests.The_turntable_piece_draws_a_stub_per_bay_at_its_angle`. With the demo `tt` (8 steps, 8 bays) on a 3×3 piece:
    - 8 `line.dcc-tt-stub` elements.
    - The stub for step 3 (90°) is horizontal, pointing east: y1 = y2, and x2 > x1.
    - With both ends, there are 2 bridge ends.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement.** Also put a 3×3 turntable piece for `tt` on the demo's yard panel. Widen the panel if it is needed, and record the change as a ruling.
- [ ] **Step 4: Run all suites.** They should pass.
- [ ] **Step 5: Commit.** `R8: the turntable piece: a stub at each step with a track, track against it is joined`

### Task 4: In the browser

**Files:**
- Create: `test/DCCRailway.Web.E2E/TurntableStepsTests.cs`
- Modify: `test/DCCRailway.Web.E2E/TurntableTests.cs` where it reads angles
- Modify: `docs/superpowers/STATUS.md` (R8 done; Next: R9)

- [ ] **Step 1: Write the browser tests:**
  - `Ranges_typed_on_the_page_are_saved`: edit `tt`, type "1–4, 6" and Save. `/api/turntables` shows bays 1, 2, 3, 4, 6, with steps 8.
  - `Clicking_a_step_on_the_circle_adds_its_track`.
  - `The_turntable_page_fits_a_phone`: use `Forms.AssertFitsAPhoneAsync`. The steps table may scroll inside its own box; the page itself must not.
  - `The_yard_panel_draws_the_turntable_with_its_stubs`: Run trains, then Yard, has `g.dcc-piece-turntable` with 8 stubs. Save the screenshot `turntable-panel.png`.
- [ ] **Step 2: Run them, then remake the baselines and run the full E2E suite.**
- [ ] **Step 3: Update STATUS and commit.** `R8: turntables in the browser, baselines, STATUS`
