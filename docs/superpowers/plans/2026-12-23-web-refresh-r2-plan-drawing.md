# R2: the track plan drawn as agreed, and the final piece types: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every panel is drawn the way the prototype draws the plan, using the final list of piece types. Routes, blocks, signals and links are traced through every track piece.

**Architecture:** The shared library (`DCCRailway.Api`) gets the final `PieceTypes` and a *ways* model. Each track piece lists its ways: pairs of legs, each needing its turnouts set a given way. The topology, tracing, walking, signals, a new route band, the checker, the importers and the samples all run on ways. The browser draws each piece from pure geometry functions (`TrackDrawing`), which are tested without rendering. The plan card (`PanelDeck`) is rebuilt with R1's parts.

**Tech Stack:** .NET 11, Blazor WASM, NUnit + bUnit, Playwright (E2E).

**Spec:** `docs/superpowers/specs/2026-12-23-web-refresh-design.md` ("Drawing the track plan", "The panel editor" piece list, calls 7 and 8). **Prototype:** `docs/superpowers/mockups/2026-12-23-refresh/prototype.html` §1, §1b, "three ways", §10b (the palette's drawings). **Parts index:** `docs/superpowers/plans/2026-12-23-web-refresh-index.md` (R2 row).

## Global Constraints

- Every dotnet command starts with `export PATH=$HOME/.dotnet:$PATH`; `dotnet test` runs with `< /dev/null`.
- Work in `.claude/worktrees/r2-plan-drawing` on branch `r2-plan-drawing`. TDD. Update STATUS, run `./scripts/test.sh`, commit, `git merge --ff-only` on main, test, push. Then remove the worktree and delete the branch.
- Never commit `DCCRailway.sln.DotSettings.user`. Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- Solid lines, square ends (`stroke-linecap="butt"`), straight diagonal legs, `stroke-linejoin="miter"`. **No centre lines** and no rounded track ends.
- Amber (the occupied colour) only for an occupied block. Red only for stop, off and problems. Lamps: green on, red off, grey dashed not known.
- Nothing wraps: the legend and the panel tabs stay on one line (the tabs use R1's `Strip`).
- Long names end in "…" and show the full name in a `<title>` on hover.
- Nothing saved is in use: the old piece types and fields go without a converter (spec call 8). The samples and importers move onto the new types.
- No copying of JMRI files into the repo. Reading `/Applications/JMRI` to learn attribute names is fine.
- Look checks are made by measuring (R1's `LayoutRules`), never by eye. Never rebuild while an E2E run is going; E2E needs `DCC_E2E=1`.

## Review Focus

1. **A link with no partner, or with two partners on the other panel.** Expect a topology problem in words and a loose end, never an exception. Test: `TopologyTests.A_link_with_no_way_back_is_a_loose_end_and_a_problem` (Task 2).
2. **A 3-way with both turnouts thrown.** This is not a real way. Expect no way set: both diverging legs and the straight drawn broken, and a walk into it stops as `SetAgainst`. Tests: `WalkTests.A_three_way_with_both_thrown_is_set_against` (Task 2) and `TrackDrawingTests.A_three_way_with_both_thrown_breaks_every_leg_past_the_toe` (Task 5).
3. **A two-turnout piece naming only one turnout, or none.** Expect it drawn as not known, a trace problem that names the piece, and the checker accepting it (as it accepts a turnout piece with none). Tests: `TraceTests.A_slip_with_one_turnout_named_is_a_problem` (Task 2) and `PanelCheckTests.A_three_way_may_name_its_turnouts_later` (Task 3).
4. **A block tag or a link's button at the panel's right or top edge.** Expect it kept inside the drawing: shifted in, never cut off. Test: `TrackDrawingTests.A_tag_at_the_edge_is_kept_inside_the_panel` (Task 5).
5. **Every type at every rotation, flipped and not.** Expect legs always 0–7, ways that use only the piece's legs, and a flipped left turnout equal to a right one. Test: `TrackLegsTests.Every_type_turned_and_flipped_keeps_ways_on_its_legs` (Task 1).

---

### Task 1: The final piece types and the ways model

**Files:**
- Modify: `src/DCCRailway.Api/Service/Config/PanelConfig.cs` (`PieceConfig` fields, `PieceTypes`)
- Modify: `src/DCCRailway.Api/Service/Topology/TrackLegs.cs`
- Test: `test/DCCRailway.Api.Test/TrackLegsTests.cs` (rewritten), `test/DCCRailway.Service.Test/Config/PanelConfigTests.cs` (old fields removed)

**Interfaces:**
- Produces:
  - **Piece types.** `PieceTypes` constants. Each value is the JSON type string:
    - Track: `Straight="straight"`, `Diagonal="diagonal"`, `Corner="corner"`, `Curve="curve"`, `Crossing="crossing"`, `TunnelMouth="tunnel-mouth"`, `Bridge="bridge"`, `EndT="end-t"`, `EndDot="end-dot"`, `Link="link"`.
    - Turnouts: `TurnoutLeft="turnout-left"`, `TurnoutRight="turnout-right"`, `Wye="wye"`, `ThreeWay="three-way"`, `Slip="slip"`.
    - Controls: `Route="route"`, `Switch="switch"`, `Button="button"`, `Light="light"`.
    - Signals: `Signal="signal"`.
    - Scenery: `Tree="tree"`, `Building="building"`, `Platform="platform"`, `Water="water"`, `Text="text"`.
  - **Groups.** `All` holds every type in that order. `Track` holds every track and turnout type. `Turnouts` holds the five turnout types. `TwoTurnouts` is `[ThreeWay, Slip]`. `Resizable` is `[Platform, Building, Water, Text]` (the turntable joins in R8).
  - **Removed:** `Label`, `Rectangle`, `Circle`, `Line`, `TurnoutButton`, `Styles`, `LitWhen`.
  - **`PieceConfig` gains:**
    - `string? Turnout2`: the second turnout of a 3-way or slip;
    - `bool? Double`: a slip that is double;
    - `bool? Flip`: mirrored across the piece's own west–east axis, applied before rotation;
    - `string? Light`: a switch's or light piece's light;
    - `string? Sensor`: a light piece's sensor.
  - **`PieceConfig` loses:** `Style`, `LitWhen`, `EndColor`, `Fill`, `BorderColor`, `BorderWidth`, `Radius`.
  - In `TrackLegs` (namespace `DCCRailway.Service.Topology`):
    - `public const int Away = 8;`: a link's far end, the end that joins the paired link on the other panel.
    - `public enum TurnoutSlot { First, Second }`: `First` is `Turnout`, `Second` is `Turnout2`.
    - `public sealed record WayNeed(TurnoutSlot Slot, DCCTurnoutState State);`
    - `public sealed record TrackWay(int A, int B, IReadOnlyList<WayNeed> Needs);`. `A` and `B` are directions 0–7, or `Away`.
    - `IReadOnlyList<Leg> Legs(PieceConfig)`: the drawn legs only, never `Away`. `LegKind` stays `Straight, End, Through, Diverging`.
    - `IReadOnlyList<TrackWay> Ways(PieceConfig)`: turned and flipped.
    - `bool IsTrack(PieceConfig)`, `bool IsTurnout(PieceConfig)` (any of the five turnout types), `bool IsBuffer(PieceConfig, int direction)` (the one leg of `end-t` and `end-dot`).
    - `IReadOnlyList<string?> TurnoutIds(PieceConfig)`: `[Turnout]`, or `[Turnout, Turnout2]` for two-turnout types, or `[]`.
    - `IReadOnlyList<TrackWay> SetWays(PieceConfig, Func<string, DCCTurnoutState?> state)`: the ways whose needs are all met. It returns **null** when any turnout the piece needs is unnamed or not known.

The patterns at rotation 0, flip off. Directions: 0 is north, clockwise to 7. Ways are listed as `A–B [needs]`, where F is First, S is Second, C is Closed and T is Thrown. The `AngledRightTurnout` exception for DCCPanelController stays as it is.

| Type | Legs (kind) | Ways |
|---|---|---|
| straight, bridge, tunnel-mouth | 6 S, 2 S | 6–2 |
| diagonal | 5 S, 1 S | 5–1 |
| corner, curve | 6 S, 1 S (today's corner) | 6–1 |
| crossing | 6, 2, 5, 1 (S) | 6–2; 5–1 |
| end-t, end-dot | 6 End | none (6 is a buffer) |
| link | 6 S | 6–Away |
| turnout-left | 6 S, 2 Through, 1 Diverging | 6–2 [F C]; 6–1 [F T] |
| turnout-right | 6 S, 2 Through, 3 Diverging | 6–2 [F C]; 6–3 [F T] |
| wye | 6 S, 1 Through, 3 Diverging | 6–1 [F C]; 6–3 [F T] |
| three-way | 6 S, 2 Through, 1 Diverging, 3 Diverging | 6–2 [F C, S C]; 6–1 [F T, S C]; 6–3 [F C, S T] |
| slip | 6, 2, 5, 1 (S) | 6–2 [F C, S C]; 5–1 [F C, S C]; 6–1 [F T, S T]; with `Double`, also 5–2 [F T, S T] |

**Flip:** a direction d becomes `(4 − d) mod 8`. `Away` is unchanged.

- [ ] **Step 1: Write the failing tests** in `TrackLegsTests` (rewrite the file):
  - `Every_type_has_the_legs_and_ways_in_the_table`: one assertion per table row, at rotation 0.
  - `A_flipped_left_turnout_is_a_right_turnout`: `Ways(left with Flip=true)` equals `Ways(turnout-right)`.
  - `Every_type_turned_and_flipped_keeps_ways_on_its_legs` (Review Focus 5): for every track type, rotation 0–315 and flip on and off, every way's ends are in the piece's leg directions or `Away`, and every direction is 0–7.
  - `A_three_way_with_both_thrown_sets_no_way`: `SetWays` gives an empty list (not null).
  - `A_slip_naming_one_turnout_is_not_known`: `SetWays` gives null.
  - `End_pieces_are_buffers_and_links_are_not`.
  - `PieceConfigTests.An_old_field_is_refused`: JSON with `"style":"arrow"` fails to read (the type disallows unknown members).
- [ ] **Step 2:** Run `dotnet test test/DCCRailway.Api.Test --filter TrackLegsTests < /dev/null`. Expected: FAIL to compile (`Ways`, `Diagonal` and the others are not defined).
- [ ] **Step 3: Implement** the table as patterns plus a ways list per type in `TrackLegs.cs`, and change the fields and types in `PanelConfig.cs`.
  - The solution will not compile while other files still use the removed members. Fix those files only as far as compiling needs, in the same task. Replace the old type names in `switch` arms with the new ones (`PanelTurnoutButton`, `PanelTrackStyle` and the shape arms of `PanelScenery` are simply deleted). Leave behaviour changes to their tasks.
  - In `JmriPanelImporter`, `DccPanelImporter` and `GridTrack`, `Style = "terminator"` becomes type `end-t` now, so they compile. Task 4 finishes them.
- [ ] **Step 4:** Run `dotnet build DCCRailway.sln < /dev/null`, then the Api tests. Expected: the build succeeds and `TrackLegsTests` passes. Other test projects may fail where tests use the old types: list those test files in the ledger. Tasks 2–8 rewrite them.
- [ ] **Step 5: Commit** with the message `R2: the final piece types and the ways model`.

### Task 2: Topology, tracing, walking and signals on ways

**Files:**
- Modify: `src/DCCRailway.Api/Service/Topology/TrackTopology.cs`, `TrackTrace.cs`, `TrackWalk.cs`, `TrackSignals.cs`, `TrackSuggest.cs`
- Modify: `src/DCCRailway.Web/Panels/PathWords.cs`, `BlockEdges.cs`
- Test: `test/DCCRailway.Api.Test/TopologyTests.cs`, `TraceTests.cs`, `WalkTests.cs`, `SignalProtectsTests.cs`, `SuggestTests.cs`, `BigPanelTests.cs` (moved to the new types)

**Interfaces:**
- Consumes: Task 1's `Ways`, `SetWays`, `IsBuffer`, `TurnoutIds`, `Away`.
- Produces:
  - `TrackEnd.Direction` may be `TrackLegs.Away` for a link.
  - `Walk(TrackEnd from, Func<string, DCCTurnoutState?> state, int most = 500)`. The parameter was a leg lookup; it is now the turnout's state. `BothWays(TrackPlace, Func<string, DCCTurnoutState?>)` changes the same way.
  - `PathWords.State(RailwaySnapshot?, LinkState) -> Func<string, DCCTurnoutState?>` replaces `SetLeg`.

Rules:
- Within a panel, legs join as today. `Away` ends never join within a panel.
- Across panels, a panel's `link` pieces with `Panel = B` pair with B's `link` pieces with `Panel = A`. They pair k-th with k-th, ordered by row, then column. Paired links join at their `Away` ends. When the counts differ, it is today's problem sentence and no joins. A link whose `Panel` names no panel is a loose `Away` end, and the checker reports it. `JoinLinks`' old rule of loose ends running into a link's box goes.
- **Trace:** a piece entered at leg `e` can be left by the other end of any way containing `e`. A path collects each way's needs as `RouteTurnout`s, for First then Second, each id once. A path needing one id both ways is not offered, as today. A needed slot with no id adds today's "passes a turnout piece with no turnout" problem.
- **Walk:** at a piece with needs, `SetWays` null means stop `NotKnown`. No set way containing the entered leg means stop `SetAgainst`. Otherwise it leaves by that way's other end. Plain pieces leave by their single way. A buffer stops `Buffer`.
- **Signals:** `AtTurnout` works for `turnout-left`, `turnout-right` and `wye`: through is the F Closed way, diverging is the F Thrown way. A signal reaching a 3-way or slip gives `Problems: ["signals at 3-way turnouts and slips are not worked out yet"]`, with `Next` null.

- [ ] **Step 1: Write the failing tests** (and move every existing test in these files onto the new types: `style:"terminator"` becomes `end-t`, a link box becomes a link piece with its leg on the track end):
  - `TopologyTests.Links_join_their_panels_track_through_their_far_ends`
  - `TopologyTests.A_link_with_no_way_back_is_a_loose_end_and_a_problem` (Review Focus 1: no partner gives a loose `Away` end; two partners against one gives the count problem)
  - `TopologyTests.A_crossing_joins_its_two_lines_and_not_across`
  - `TraceTests.A_trace_through_a_crossing_needs_no_turnout`
  - `TraceTests.A_three_way_route_lists_both_turnouts_in_order`: the right way gives `[(t1, normal), (t2, thrown)]`.
  - `TraceTests.A_slip_route_lists_both_turnouts`
  - `TraceTests.A_slip_with_one_turnout_named_is_a_problem` (Review Focus 3)
  - `TraceTests.A_trace_runs_from_panel_to_panel_through_links`
  - `WalkTests.A_three_way_with_both_thrown_is_set_against` (Review Focus 2)
  - `WalkTests.A_walk_into_an_end_piece_stops_at_the_buffer`
  - `WalkTests.A_wye_set_thrown_leaves_by_its_right_leg`
  - `SignalProtectsTests.A_signal_at_a_wye_protects_both_ways`
  - `SignalProtectsTests.A_signal_at_a_three_way_says_it_is_not_worked_out`
- [ ] **Step 2:** Run `dotnet test test/DCCRailway.Api.Test < /dev/null`. Expected: the new tests FAIL.
- [ ] **Step 3: Implement** the rules in the five topology files. Then make `PathWords` and `BlockEdges` use `State` and `Ways`.
- [ ] **Step 4:** Run `dotnet test test/DCCRailway.Api.Test < /dev/null`. Expected: PASS, all.
- [ ] **Step 5: Commit** with the message `R2: tracing, walking, signals and links through every track piece`.

### Task 3: The route band and the checker

**Files:**
- Create: `src/DCCRailway.Api/Service/Topology/TrackRouteBand.cs` (`partial class TrackTopology`)
- Modify: `src/DCCRailway.Service/Config/PanelChecker.cs`
- Test: `test/DCCRailway.Api.Test/RouteBandTests.cs`, `test/DCCRailway.Service.Test/Config/PanelCheckTests.cs`

**Interfaces:**
- Produces: `IReadOnlyDictionary<TrackPlace, IReadOnlySet<int>> RouteBand(RouteConfig route)`. For each piece the band covers, it gives the legs the band runs over.

**Band rule:**
- Every piece that is a turnout of the route is set to the route's positions. Its set way is in the band.
- From each end of those ways, walk outward:
  - Pieces with no block, and pieces that are route turnouts, are added.
  - At the first piece with a block, keep adding while the block stays the same.
  - Stop at a block change, a buffer, a loose end, or a turnout that is not in the route (that turnout is not added).
- A route whose turnouts are on no panel gives an empty band.

**Checker rules** (in addition to today's):
- An unknown type gets today's message.
- A track type, or any of `signal`, `route`, `switch`, `button`, `light`, with `width`/`height` other than 1 gets "is always one cell". Only `Resizable` types may be bigger.
- `turnout2` and `double` are only for `TwoTurnouts` types; `double` only for `slip`. Otherwise the message is "only a 3-way or slip has a second turnout" or "only a slip can be double".
- `link` needs a panel, as today.
- `switch` needs a light.
- `light` names exactly one of light or sensor: "names a light or a sensor, not both" / "needs a light or a sensor".
- `light` and `sensor` must name ones the layout has: `Names("light", ...)` and `Names("sensor", ...)` against `c.Lights` and `c.Sensors`.
- `text` needs text and a valid align, as today.
- `turnout2` is checked against the turnouts like `turnout`.
- Removed: the `label`, `turnout-button`, `style` and `litWhen` rules.

- [ ] **Step 1: Write the failing tests:**
  - `RouteBandTests.A_route_bands_its_turnouts_and_the_blocks_either_side`: on a panel built in the test with the demo's main-line shape (Task 4's table; the test builds it, since the sample is rewritten later), route A-to-C covers every piece of A, t1's toe and diverging legs, and every piece of C. It covers nothing of D or B.
  - `RouteBandTests.The_band_stops_at_a_turnout_not_in_the_route`
  - `RouteBandTests.A_route_not_drawn_has_no_band`
  - `PanelCheckTests.Track_is_always_one_cell`
  - `PanelCheckTests.A_platform_may_be_five_cells_wide`
  - `PanelCheckTests.Only_three_ways_and_slips_have_a_second_turnout`
  - `PanelCheckTests.A_three_way_may_name_its_turnouts_later` (Review Focus 3)
  - `PanelCheckTests.A_switch_needs_a_light`
  - `PanelCheckTests.A_light_piece_names_a_light_or_a_sensor_not_both`
  - `PanelCheckTests.A_light_piece_naming_an_unknown_sensor_is_refused`
  - Rewrite the old tests that use the removed types.
- [ ] **Step 2:** Run `dotnet test test/DCCRailway.Api.Test --filter RouteBandTests < /dev/null` and `dotnet test test/DCCRailway.Service.Test --filter PanelCheckTests < /dev/null`. Expected: FAIL.
- [ ] **Step 3: Implement** the band and the checker rules.
- [ ] **Step 4:** Run the same commands. Expected: PASS.
- [ ] **Step 5: Commit** with the message `R2: the route band, and the checker for the new pieces`.

### Task 4: Samples and importers on the new types

**Files:**
- Modify: `samples/layout-demo/panels/main-line.json`, `samples/layout-demo/panels/yard.json`, and any other JSON in `samples/` or `test/**/Fixtures` with `"pieces"` (find them with `grep -rl '"pieces"' samples test < /dev/null`).
- Modify: `src/DCCRailway.Service/Import/GridTrack.cs`, `JmriPanelImporter.Drawing.cs`, `DccPanelImporter.Panels.cs`
- Test: `test/DCCRailway.Service.Test/Import/GridTrackTests.cs`, `JmriPanelDrawingTests.cs`, `DccPanelImporterPanelTests.cs`, `test/DCCRailway.Service.Test/ConfigTests.cs` (the demo loads and checks clean)

**Interfaces:**
- Consumes: Tasks 1–3.

**The demo's `main-line`** (12 × 5, with `order` and `name` as today). Columns are listed by row.
- **Row 0:**
  - corner at 7, rotation 180, angled, B;
  - `tunnel-mouth` at 8, B, rotation 0 (the hidden side is east);
  - straight at 9, B, hidden;
  - `tunnel-mouth` at 10, B, rotation 180;
  - `end-t` at 11, rotation 0 (bar at the east end).
- **Row 1:**
  - `end-t` at 0, rotation 180 (buffer at the west), A;
  - straights at 1–3, A;
  - turnout-right t1 at 4;
  - straight at 5;
  - turnout-left t2 at 6;
  - straights at 7–10, D;
  - `end-dot` at 11.
- **Row 2:**
  - `curve` at 5, rotation 45, C (today's corner);
  - `bridge` at 6 and 7, C;
  - straights at 8–9, C;
  - `link` at 10 to `yard`, rotation 0.
- **Signal:** `A-end` at col 3, row 0, rotation 90. It stands above A's last straight, just before t1, facing east.
- **Row 4:** the two route pieces stay where they are. The `turnout-button`s and the "Main line" text go: the panel tab names the panel.
- **Lines:** unchanged.

**`yard`:**
- `link` at col 0, row 1, rotation 180, to `main-line`;
- hidden straights 1–5, E;
- `end-t` at 6, row 1;
- the "Yard lead" button and its text stay where they are; the old link box goes.

**Importers:**
- **GridTrack:**
  - A one-legged square becomes `end-t`, turned so its leg points back along the run.
  - Diagonal legs become `diagonal`.
  - A square with legs 6, 2, 1 and 3 on a turnout becomes `three-way`.
  - `TrackLook` gains `bool Curved`. A corner square claimed by a curved run becomes `curve`.
  - The turnout order is `[turnout-left, turnout-right, wye]`.
- **JMRI:**
  - `WYE_TURNOUT` becomes a `wye`.
  - Segments with `bezier`, `arc` or `circle` mark their run `Curved`; the notice "curves … drawn straight" goes.
  - `layoutSlip` elements: read the attribute names from a Layout Editor file under `/Applications/JMRI` (read only, never copied), with `turnout` and `turnoutB`. They become one `slip` with `Turnout`/`Turnout2`, and `Double = true` when the slip type is `DOUBLE_SLIP`. If no JMRI install is there, leave slips counted in the "left out" notice and ledger a ruling.
- **DCCPanelController:**
  - `straight` with style `terminator` becomes `end-t`; with `arrow` it becomes `end-dot`; `bridge` becomes `bridge`; `tunnel` becomes a hidden straight; `platform` becomes a straight.
  - `CircleLabelEntity` becomes bold `text`.
  - `RectangleEntity` becomes `building`, keeping its size.
  - `CircleEntity` becomes `tree` when 1 × 1, else `water`.
  - `LineEntity` is left out, through the existing "left out" notice.
  - `TurnoutButtonEntity` becomes a `button` named after its turnout id. The id gets " 2", " 3" … when a name is taken. It carries one turnout action: `litWhen` thrown gives whenOn `thrown` and whenOff `closed`; otherwise whenOn `closed` and whenOff `thrown`.
  - The colour fields are no longer read. `PanelColoursNotice` stays.

- [ ] **Step 1: Write the failing tests:**
  - `ConfigTests.The_demo_layout_checks_clean_and_its_panels_join`: no checker messages, no topology problems, and `LooseEnds` empty.
  - `ConfigTests.The_demo_yard_link_carries_C_into_E`: a trace from C's last straight to an E piece exists.
  - `GridTrackTests.A_run_ending_in_a_square_ends_with_an_end_piece`
  - `GridTrackTests.A_curved_run_turns_corners_into_curves`
  - `GridTrackTests.A_diagonal_run_is_laid_with_diagonals`
  - `JmriPanelDrawingTests.A_wye_is_a_wye`
  - `JmriPanelDrawingTests.A_double_slip_is_one_slip_with_two_turnouts` (only if the JMRI attribute names were found; otherwise ruled)
  - `DccPanelImporterPanelTests.A_turnout_button_becomes_a_button_that_sets_its_turnout`
  - `DccPanelImporterPanelTests.Old_shapes_become_scenery`
  - `DccPanelImporterPanelTests.Terminators_and_arrows_become_end_pieces`
- [ ] **Step 2:** Run `dotnet test test/DCCRailway.Service.Test --filter "ConfigTests|GridTrackTests|JmriPanelDrawingTests|DccPanelImporterPanelTests" < /dev/null`. Expected: FAIL.
- [ ] **Step 3: Implement.** Rewrite the samples to the layout above, and change the importers.
- [ ] **Step 4:** Run the same command, then `dotnet test test/DCCRailway.Service.Test < /dev/null`. Expected: PASS.
- [ ] **Step 5: Commit** with the message `R2: the samples and importers drawn with the new pieces`.

### Task 5: The track drawing's geometry

**Files:**
- Create: `src/DCCRailway.Web/Panels/TrackDrawing.cs`
- Modify: `src/DCCRailway.Web/Panels/PanelGeometry.cs` (`Gap` becomes 20; `NumberAt` goes, since markers sit on the points)
- Test: `test/DCCRailway.Web.Test/Panels/TrackDrawingTests.cs`

**Interfaces:**
- Produces (pure, in user units; a cell is 48; numbers rounded to 2 places):
  - `public sealed record TrackStroke(string D, bool Set, bool Inside);`: one SVG path. `Set` is false for an unset way drawn dimmed (slips only). `Inside` marks the inner half of a tunnel mouth, drawn faint and dashed.
  - `public sealed record Marker(double X, double Y, double Width, string Text, TurnoutSlot Slot);`
  - `IReadOnlyList<TrackStroke> Strokes(PieceConfig piece, IReadOnlyList<TrackWay>? set)`. `set` is the piece's `SetWays` result: null means not known, empty means set against.
  - `IReadOnlyList<Marker> Markers(PieceConfig piece, Func<TurnoutSlot, string?> label)`. A marker's width is `max(26, 10 + 9 × text length)`, capped at 44. Text longer than 4 characters is cut to 3 plus "…".
  - `string? Bar(PieceConfig piece)` (end-t), `(double X, double Y, double R)? Dot(PieceConfig piece)` (end-dot), `string? Arrow(PieceConfig piece)` (link: a triangle), `IReadOnlyList<string> Parapets(PieceConfig piece)` (bridge), `string? Mouth(PieceConfig piece)` (tunnel-mouth bracket).
  - `(double X, double Y, double Width) TagBox(double cx, double cy, string text, double panelWidth, double panelHeight)`: a block tag's centre and width, kept inside the panel.
  - `string TagText(string name)`: cut to 13 characters plus "…" beyond 14.

**Geometry.** Local coordinates are inside the cell, 0–48, centre (24, 24). Turn and flip each point as the piece's rotation and flip say.
- **Plain pieces.** A leg runs from its edge point (`PanelGeometry.Point`) to the centre.
  - straight, bridge, crossing, diagonal: one path per way, edge to edge through the centre.
  - corner: `M edge(a) L centre L edge(b)`.
  - curve: `M edge(a) Q centre edge(b)`.
- **Turnout, wye, 3-way.** Each leg is its own path from the centre to its edge. A leg that no set way uses starts `Gap` = 20 from the centre (the break). With `set` null (not known), every leg past the toe starts at 20.
- **Slip.**
  - The two crossing lines are drawn edge to edge.
  - Each curve way runs from the point 16 along its first leg, with the centre as control point, to the point 16 along its second leg.
  - Ways not set are `Set = false`. With `set` null, all ways are `Set = true`.
- **End pieces.**
  - end-t: the track runs from edge(6) to x 32. The bar is `M33 11 V37`.
  - end-dot: the track runs to x 29; the dot sits at (35, 24) with r 8.
- **link:** the track runs from edge(6) to x 24. The arrow is `M24 11 L45 24 L24 37 Z`.
- **tunnel-mouth:** the track runs from edge(6) to x 20, solid. The bracket is `M27 9 H20 V39 H27`. From x 28 to edge(2) the track is `Inside = true`.
- **bridge parapets:** `M1 6 l6 5 H41 l6 -5` and `M1 42 l6 -5 H41 l6 5`.
- **Markers.**
  - One marker at the centre for turnout-left, turnout-right and wye.
  - For three-way and slip, First is at the centre moved 12 toward leg 6, and Second is moved 12 toward leg 2.
  - Height 26, `rx` 13.
- **TagBox.**
  - Width is `12 + 9 × text length`, at most 144.
  - The centre is `(cx, cy − 26)`, moved so the box lies within `[2, panelWidth − 2]` × `[2, panelHeight − 2]`. When the tag would be above the top, it goes to `cy + 26`.

- [ ] **Step 1: Write the failing tests** in `TrackDrawingTests`:
  - `A_closed_turnout_breaks_its_diverging_leg_just_past_the_points`: turnout-right, `set` = F Closed. Its leg-3 path starts at (24 + 20·0.7071, 24 + 20·0.7071) = (38.14, 38.14), and its leg-2 path starts at the centre.
  - `A_thrown_turnout_breaks_its_straight`
  - `A_turnout_not_known_breaks_every_leg_past_the_toe`
  - `A_three_way_with_both_thrown_breaks_every_leg_past_the_toe` (Review Focus 2)
  - `A_slip_dims_its_unset_ways`
  - `A_curve_is_one_quadratic_through_the_centre`: `D` is `"M0 24 Q24 24 48 0"`.
  - `Track_has_square_ends_and_no_centre_line`: no stroke's path contains an arc command, and each type gives exactly the table's number of strokes.
  - `A_tunnel_mouth_draws_its_inside_half_faint`
  - `The_end_pieces_draw_a_bar_and_a_dot`
  - `Two_turnout_pieces_have_two_markers_apart`: the gap between the markers is at least 0.
  - `A_long_turnout_label_is_cut_to_fit_the_marker`
  - `A_tag_at_the_edge_is_kept_inside_the_panel` (Review Focus 4)
  - `A_block_name_longer_than_fourteen_ends_in_an_ellipsis`
  - Each piece at rotation 90 and flipped: a point check.
- [ ] **Step 2:** Run `dotnet test test/DCCRailway.Web.Test --filter TrackDrawingTests < /dev/null`. Expected: FAIL to compile.
- [ ] **Step 3: Implement** `TrackDrawing`.
- [ ] **Step 4:** Run the same command. Expected: PASS.
- [ ] **Step 5: Commit** with the message `R2: the track drawing's geometry`.

### Task 6: Drawing the plan (track, state, tags) and every other piece

**Files:**
- Modify: `src/DCCRailway.Web/Components/Panels/PanelTrack.razor` (rewritten on `TrackDrawing`), `PanelView.razor`, `PanelTrain.razor`, `PanelSignal.razor`, `PanelRoute.razor`, `PanelButton.razor`, `PanelLink.razor`, `PanelScenery.razor`
- Create: `src/DCCRailway.Web/Components/Panels/PanelSwitch.razor`, `PanelLamp.razor` (the light piece)
- Delete: `PanelTrackStyle.razor`, `PanelTurnoutButton.razor`
- Modify: `src/DCCRailway.Web/Panels/PieceLook.cs` (`TrackLook` loses `Border`; `Out` is only hidden; the turnout look uses `SetWays`), `Svg.cs` (`DefaultWidth` 6), `Sketch.cs` (draw order: turnouts of all five types after the rest of their layer)
- Modify: `DisplayConfig` in `src/DCCRailway.Api/Service/Config/RailwayConfig.cs`: remove `UnsetLeg`. Also `ConfigValidator.cs`, `src/DCCRailway.Web/Editing/DisplayForm.razor`, and their tests.
- Test: `test/DCCRailway.Web.Test/Panels/PanelViewTests.cs`, `PanelTurnoutTests.cs`, `PieceLookTests.cs`, `PanelRouteTests.cs`, `PanelLabelsTests.cs`, new `PanelPiecesTests.cs`

**Interfaces:**
- Consumes: Task 5's `TrackDrawing`; Task 3's `RouteBand`; `Topologies` (the existing per-config topology cache) for the band.
- Produces: `PanelView` takes `[Parameter] bool Names = true` (block tags shown), as it takes `Numbers`. `PanelView` draws every type in `PieceTypes.All`.

**Order inside the SVG:**
1. Route bands.
2. Occupied glows.
3. Track.
4. Ends, links, bridges and mouths.
5. Ticks.
6. Turnout markers.
7. Other pieces, by layer.
8. Block tags.
9. Train tags.

**Looks.** Class names stay `dcc-panel-*`.

| Thing | Drawn as |
|---|---|
| Route band | For every route in state `Active`, each band piece's legs, centre to edge: stroke `Svg.Accent`, width `W + 10`, opacity 0.22, `stroke-linejoin="round"`, class `dcc-panel-band`. (The per-style look is R3; this is its default, Soft band.) |
| Occupied glow | Each leg: stroke `Display.OccupiedColor`, width `W + 10`, opacity 0.9, butt ends, class `dcc-panel-glow`. "Not known" keeps today's grey glow at width `W + 6`, opacity 0.35. `OccupiedStyle` "outline" keeps its gap line. |
| Track | Each `TrackStroke`: stroke the track colour, width `W`, `fill="none"`, butt cap, miter join. `Set = false` gives opacity 0.3. `Inside` and hidden pieces give opacity 0.45 and `stroke-dasharray="7 5"`. The legs keep `data-leg` for tests. |
| Turnout marker | A rect (width from `Marker`, height 26, `rx` 13) filled `Svg.Ink` with text in `Svg.Surface`, 16 units, bold, class `dcc-turnout-number`. When not known: fill `Svg.Surface`, stroke `Svg.Quiet` with dasharray `3 3`, text `Svg.Ink`. While changing, today's `dcc-panel-changing` class. The hit circle (r 22) stays on the turnout piece. A two-turnout piece's tap throws First; a tap on Second's marker throws Second. |
| Block tag | Shown when `Names`. One per block per panel, over the middle piece of the block's pieces on that panel (sorted by row, then column; index count / 2). A rect from `TagBox` with height 24, `rx` 2, fill `Svg.Surface`, stroke the track colour at width 1.6. Text from `TagText` in the track colour, 16 units, weight 600, with a `<title>` of the full name. |
| Train tag | On the same middle piece, centred on the track: a rect with `rx` 4, fill `Svg.Ink`, stroke `Display.OccupiedColor` at width 2; text in `Svg.Surface`, bold. Its tap behaviour is today's. |
| Link | The track and arrow in the track colour. Then a button labelled `"<panel name> ›"`. The button's width is `16 + 9 × length`, at most 160, and its height is 26 with `rx` 6. It is placed beyond the arrow's tip. When that would leave the panel, it is centred above the piece instead. Fill `var(--dcc-soft)`, stroke `var(--dcc-accent-edge)` at width 1.5, text `var(--dcc-accent-text)`, bold. The whole piece is the control, as today. |
| End pieces, bridge, mouth | From `TrackDrawing`, in the track colour. Parapets use `Svg.Muted` at width 2.2. |
| Signal | A post at width 2.5 in `Svg.Muted`, and a head with r 9. Head fill by aspect word (case-insensitive): containing "stop" or "danger" gives `#D42F1E`; "approach", "caution" or "restricted" gives `#F5C542`; "clear" or "proceed" gives `#1F9D55`; any other known aspect gives `Svg.Ink`. Not known gives `Svg.Surface` with a `Svg.Quiet` stroke dashed `3 3`. The words in `aria-label` stay. |
| Route button | A rect 40 × 26 with `rx` 6. Set: fill `var(--dcc-soft)`, stroke `var(--dcc-accent-edge)`. Otherwise the button tokens `--dcc-btn` / `--dcc-btn-edge`. The text is the route's name cut to 4 characters plus "…" (title in full). |
| Button | A circle r 12 in `--dcc-btn` with a `--dcc-btn-edge` stroke at 2.5, and an inner dot r 5. The dot is `Svg.Accent` when on, `--dcc-btn-edge` when off, and absent with a dashed edge when not known. |
| Switch | A pill 30 × 16 with `rx` 8 and a knob r 6. On: fill `Svg.Accent`, knob right. Off: fill `Svg.Quiet`, knob left. Not known: fill `Svg.Surface`, stroke `Svg.Quiet` dashed. A tap sets the light the other way through `Session.RunAsync(c => c.SetLightAsync(id, !on, ...))`, as `LightChip` does. It is named "Switch <light>, on/off/not known". |
| Light piece | A lamp circle r 9: green `#1F9D55` on, red `#D42F1E` off, grey dashed when not known (rule 5), with a base line. Not a control. Its words are "Light <id>, on" or "Sensor <id>, on" (or off / not known). |
| Tree, building, platform, water | The palette's drawings scaled to the piece's box. Fixed colours: tree `#3E9B5A`/`#5DB777` with trunk `#6B4F2A`; building `#D5DBE3`/`#B9C2CF` with edge `#8C97A6`; platform `#E3E7EE` with edge `#8C97A6`; water `#CDE7F7` with waves `#5AA9D6`. A platform with text shows it in capitals, 13 units bold, `#5B6778`. |
| Text | Today's text drawing (align, bold, wrap, size). |

- [ ] **Step 1: Write the failing tests** (and rewrite every test in the listed files that asserts the old markup: the white number circle, `PanelTrackStyle`, `turnout-button`, `UnsetLeg`):
  - `PanelViewTests.Track_is_drawn_with_square_ends`: every `.dcc-panel-leg` has `stroke-linecap="butt"`.
  - `PanelViewTests.A_set_route_draws_a_soft_band_under_its_pieces`: A-to-C is active on the demo panel, so `.dcc-panel-band` exists on every A and C piece and on no D piece.
  - `PanelViewTests.An_occupied_block_glows_and_carries_its_train_tag_on_its_middle_piece`
  - `PanelViewTests.Each_block_has_one_square_name_tag_and_Names_off_hides_them`
  - `PanelViewTests.A_long_block_name_ends_in_an_ellipsis_with_the_full_name_on_hover`
  - `PanelViewTests.Hidden_track_is_faint_and_dashed_and_still_glows_when_occupied`
  - `PanelTurnoutTests.The_marker_sits_on_the_points_and_says_the_number`
  - `PanelTurnoutTests.A_turnout_not_known_has_a_dashed_marker`
  - `PanelTurnoutTests.Tapping_a_three_ways_second_marker_throws_its_second_turnout`
  - `PanelPiecesTests.A_link_shows_its_panels_name_as_a_button_and_opens_it`
  - `PanelPiecesTests.A_link_at_the_right_edge_puts_its_button_above`
  - `PanelPiecesTests.A_signal_head_takes_its_aspects_colour`
  - `PanelPiecesTests.A_signal_not_known_is_grey_and_dashed`
  - `PanelPiecesTests.A_switch_turns_its_light_on`: it sends `SetLightAsync("yard-lamp", true)`; check `FakeControl.Calls`.
  - `PanelPiecesTests.A_light_piece_is_green_on_red_off_grey_not_known`
  - `PanelPiecesTests.Scenery_draws_every_type`: tree, building, platform, water and text each render a `.dcc-panel-piece`.
  - `PanelPiecesTests.Every_type_is_drawn`: a panel with one piece of every `PieceTypes.All` type renders one `[data-piece]` per piece.
- [ ] **Step 2:** Run `dotnet test test/DCCRailway.Web.Test --filter "PanelViewTests|PanelTurnoutTests|PanelPiecesTests|PieceLookTests|PanelRouteTests|PanelLabelsTests|DisplayFormTests" < /dev/null`. Expected: FAIL.
- [ ] **Step 3: Implement** the drawing as in the table. Remove `UnsetLeg` everywhere.
- [ ] **Step 4:** Run the same command, then `dotnet test test/DCCRailway.Web.Test < /dev/null` (tests in other files that are still red are Task 7's and 8's). Expected: the named tests pass.
- [ ] **Step 5: Commit** with the message `R2: the plan drawn as agreed`.

### Task 7: The plan card: panel tabs, header, legend

**Files:**
- Modify: `src/DCCRailway.Web/Components/Panels/PanelDeck.razor`, `src/DCCRailway.Web/wwwroot/css/dcc.css` (`.dcc-plan-*` rules)
- Test: `test/DCCRailway.Web.Test/Panels/PanelDeckTests.cs` (rewritten from today's deck tests; find them with `grep -rl "PanelDeck" test/DCCRailway.Web.Test < /dev/null`)

**Interfaces:**
- Consumes: R1's `Strip` (`Items`, `Current`, `AllLabel`, `OnPick`, `Label`), `Toggle`, `dcc-b` button classes, and `dcc-chip`; Task 6's `PanelView.Names`.
- Produces: the device keys `PanelDeck.NumbersKey` (today's), `PanelDeck.NamesKey = "dcc.plan.names"` and `PanelDeck.LegendKey = "dcc.plan.legend"`. The value `"hidden"` means off.

**Layout** (a `.dcc-card` with class `dcc-plan`):
- **Header row** `.dcc-plan-head`, one line:
  - a `Strip` with `Label` "Panels", items = each panel (by order, then id) then "All panels", `AllLabel` "All";
  - a `dcc-chip` (amber kind) "N occupied", only when N ≥ 1, where N is the blocks occupied on the shown panel;
  - Legend (`aria-pressed`);
  - Full screen / Leave full screen;
  - Edit (a link to the panel's editor, as today; hidden in full screen).
  - Today's ‹ › buttons go (the `Strip` scrolls). The full-screen swipe and Escape stay.
- The page title stays `Run trains` in the page's own `PageHeader`. The deck no longer prints an `h1` of the panel; that is R4's page. Until R4, the deck keeps a visually hidden `h1` so the page still has one.
- **The drawing.**
- **Legend row** `.dcc-plan-legend`, `white-space: nowrap`, shown unless the Legend key is hidden. Each key is a 22 × 10 sample drawn as the plan draws it:
  - "Occupied", "Route set", "Not set", "End of track", "Other panel", "Hidden";
  - a flexible gap;
  - `Toggle` "Turnout numbers";
  - `Toggle` "Block names".
- **Path words** (a tap on track): today's words, Tag a train and Clear, in their own row `.dcc-plan-path` under the legend.

- [ ] **Step 1: Write the failing tests:**
  - `PanelDeckTests.The_panel_tabs_are_a_strip_with_all_panels_last`
  - `PanelDeckTests.The_occupied_count_shows_only_when_a_block_is_occupied`
  - `PanelDeckTests.Legend_hides_and_shows_the_legend_and_is_remembered_on_this_device`: `FakeDeviceStore` holds `dcc.plan.legend` = `hidden` after a click, and a new deck starts hidden.
  - `PanelDeckTests.Block_names_switch_hides_the_tags_and_is_remembered`
  - `PanelDeckTests.Turnout_numbers_switch_still_hides_the_markers_text`
  - `PanelDeckTests.The_legend_has_the_six_keys_in_order`
  - Move today's full-screen, swipe, link, tap-track and train-tag tests onto the new markup.
- [ ] **Step 2:** Run `dotnet test test/DCCRailway.Web.Test --filter PanelDeckTests < /dev/null`. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Run the same command. Expected: PASS.
- [ ] **Step 5: Commit** with the message `R2: the plan card, its tabs and legend`.

### Task 8: The editor kept working on the new types

The editor is rebuilt in R9. Here it only has to make and edit the new types.

**Files:**
- Modify: `src/DCCRailway.Web/Pages/PanelItem.razor` (tools and Not placed), `src/DCCRailway.Web/Editing/PieceFields.razor`, `src/DCCRailway.Web/Panels/TrackShapes.cs`, `PlanCheck.cs`
- Test: `test/DCCRailway.Web.Test/Panels/SketchTests.cs`, `TrackShapesTests.cs`, `PanelCanvasTests.cs`, `NotPlacedTrayTests.cs`, `PlanCheckTests.cs`, `PanelEditorFixture.cs`

**Rules:**
- **The `Tool` enum's place tools** become: End (T), End (dot), To a panel, Tunnel mouth, Bridge, Crossing, Wye, 3-way, Slip, Route, Switch, Button, Light, Tree, Building, Platform, Water, Text.
  - A track tool placed on a cell that already has track replaces it, keeping its line and block (as `TrackShapes.PieceFor`'s `keep` does).
  - Platform starts 3 wide; Text, 2 wide.
  - A new Button gets `NewButtonName()`.
  - Removed tools: Label, Rectangle, Circle, Line shape and Turnout button.
- **`TrackShapes.PieceFor`** gives:
  - `diagonal` for two diagonal legs;
  - `wye` for a toe plus the two legs beside its opposite;
  - `three-way` for a toe plus opposite plus both beside;
  - `crossing` for 6, 2, 5 and 1 (any rotation).
- **The Not placed tray** places a turnout as a `turnout-right` piece tied to it (not a turnout button).
- **`PieceFields`:**
  - Curve and Corner get an Angled/Curved `Segments` that swaps the type.
  - `Flip` is a checkbox for turnouts and slips.
  - `Turnout2` appears for 3-way and slip, and `Double` for slip.
  - Switch picks a light. Light picks a light or a sensor.
  - Every new type has a name in `PieceName`: "Straight", "Diagonal", "Corner", "Curve", "Crossing", "Tunnel mouth", "Bridge", "End (T)", "End (dot)", "To a panel", "Left turnout", "Right turnout", "Wye", "3-way turnout", "Slip", "Route", "Switch", "Button", "Light", "Signal", "Tree", "Building", "Platform", "Water", "Text".
- **`PlanCheck`'s loose-end offsets** ignore `Away` ends.

- [ ] **Step 1: Write the failing tests:**
  - `TrackShapesTests.Diagonal_legs_make_a_diagonal`
  - `TrackShapesTests.Crossing_legs_make_a_crossing`
  - `TrackShapesTests.A_toe_and_both_sides_make_a_wye`
  - `TrackShapesTests.A_toe_straight_and_both_sides_make_a_three_way`
  - `PanelCanvasTests.Placing_a_bridge_on_a_straight_keeps_its_block`
  - `PanelCanvasTests.The_old_shape_tools_are_gone`
  - `NotPlacedTrayTests.A_turnout_dragged_on_is_a_turnout_piece`
  - `PieceFieldsTests.A_corner_swaps_to_curved_and_back`
  - `PieceFieldsTests.A_slip_has_a_second_turnout_and_double`
  - `PlanCheckTests.A_link_is_not_a_loose_end`
  - Rewrite the tests that used removed types.
- [ ] **Step 2:** Run `dotnet test test/DCCRailway.Web.Test < /dev/null`. Expected: the new tests FAIL; record any other red ones.
- [ ] **Step 3: Implement.**
- [ ] **Step 4:** Run `dotnet test test/DCCRailway.Web.Test < /dev/null`. Expected: PASS, all.
- [ ] **Step 5: Commit** with the message `R2: the editor makes the new pieces`.

### Task 9: In the browser, the E2E suite and STATUS

**Files:**
- Modify: E2E tests that assert the old plan markup (find them with `grep -rln "dcc-panel\|turnout-number\|dcc-run-legend\|dcc-panel-tab" test/DCCRailway.Web.E2E < /dev/null`).
- Create: `test/DCCRailway.Web.E2E/PlanRulesTests.cs`
- Modify: `docs/superpowers/STATUS.md`

- [ ] **Step 1: Write `PlanRulesTests`.** Run them at 1300 × 900 and 390 × 844 against the demo layout:
  - `The_plan_card_header_and_legend_are_each_one_line`: each child's top is within 2 px of the first child's; R1's `LayoutRules.CheckAsync` passes on `/run`.
  - `Every_track_leg_has_square_ends`: no `.dcc-panel-leg` has a round cap.
  - `The_yard_button_opens_the_yard_panel`
  - `Legend_is_remembered_after_a_reload`
- [ ] **Step 2:** Build and publish once. Then run `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter "FullyQualifiedName!~LookChecks" < /dev/null > <workspace>/e2e.log`. Expected: the new tests pass. Fix the E2E tests that assert the old markup until the run is green.
- [ ] **Step 3: Take screenshots** of `/run` (wide and phone) and the yard panel with R1's `shot.mjs`, and check them against prototype §1 by measuring. Open each image and compare: breaks, markers, tags, link button, bridge, tunnel, ends, legend on one line. Then run `./scripts/test.sh --e2e --update-screenshots` for the LookChecks baselines, and view every image it changed before committing them.
- [ ] **Step 4:** Update STATUS:
  - R2 done, with what it produced (`PieceTypes` final list, ways, `RouteBand`, `TrackDrawing`, the plan card).
  - Next: R3.
  - Then run `./scripts/test.sh < /dev/null`. Expected: every suite passes.
- [ ] **Step 5: Commit** with the message `R2: browser checks, baselines and STATUS`. Then do the final review, ff-merge, test, push and clean up, as R1 did.
