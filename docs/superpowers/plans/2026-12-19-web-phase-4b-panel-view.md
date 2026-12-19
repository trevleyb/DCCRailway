# Web Phase 4B: the panel view — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Run trains shows the layout's panels drawn from config with live state. A tap on a panel throws a turnout, presses a button, sets a route, tags a train or follows a link. Panels have tabs, an all-panels grid, previous and next, swipe and full screen.

**Architecture:**
- The drawing has three layers:
  - pure C# in `src/DCCRailway.Web/Panels`: the geometry of each piece, and the look of each piece from the snapshot;
  - SVG components in `src/DCCRailway.Web/Components/Panels`: one component per live piece, each watching only its own item;
  - `PanelDeck`, which holds the panels on Run trains.
- The turnout "changing" logic moves out of `TurnoutChip` into `TurnoutFlight`, so the chip and the panel share one implementation.
- Nothing new is needed on the server.
- Visible item labels (`display.showLabels` and each item's `showLabel`) are drawn in 4D, with the Settings that control them. In 4B every live piece names its item through its accessible name and title.

**Tech Stack:** .NET 11, Blazor WebAssembly Razor class library, Radzen, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`, especially:
- Phase 4 front end step 1, "View": "`PanelView` draws a panel from config with live state; Run trains with panel tabs, all-panels grid, previous and next, swipe, full screen; tap a turnout; links between panels";
- Constraints, Anti-goals, and Testing ("Panels").

The concept canvas the spec points to is not readable from this account. The look below is argued from the spec's words, the 4A display settings, and DCCPanelController's own piece geometry.

## Global Constraints

- **Anti-goal:** the screen never shows a state the server has not reported. A tapped turnout shows "changing" until its event arrives. Not known is shown as not known, never as the last guess.
- **Anti-goal:** colour is never the only signal of state. Every state also has a word, a letter or a shape: an accessible name, a title, or a drawn mark.
- **Anti-goal:** dashed track means tunnel or hidden track, and nothing else. Nothing else in the panel view is dashed.
- **Anti-goal:** the web app keeps no copy of the layout. Panels are read from `Snapshot.Config.Panels` every render.
- **Constraint:** occupied is a glow behind the track, and a set route is a solid centre line. Both are configurable through `display` (`occupiedStyle` `fill`/`outline`, `routeStyle` `centre-line`/`fill`, `unsetLeg` `dim`/`hide`/`show`, and the colours).
- **Constraint:** thrown turnouts are a blue tint (`--dcc-thrown-border` #1B57A0) and not known is amber (`--dcc-unknown-ink` #8A4B00).
- **Constraint:** touch targets are at least 44 px and text at least 13 px, and the page works at 390 px wide.
- **Constraint:** the web app uses only the public API (`IRailwayControl`).
- **Constraint:** Radzen for standard controls (buttons, tabs, inputs, dialogs, notifications); SVG drawn by our own components.
- **Spec "Decisions Trevor made":** west is on the left, and display settings are per layout.

## Review Focus

1. **An item a piece names that is removed or renamed while the page is open.** The piece shows "not known" or draws plain track, and a tap sends nothing. Nothing throws. Test: `A_piece_whose_turnout_is_removed_shows_not_known_and_sends_nothing` (Task 3).
2. **The link to the server is lost.** Every live piece shows not known, and every tap sends nothing. Test: `With_the_link_lost_every_piece_is_not_known` (Task 2) and `A_tap_while_the_link_is_down_sends_nothing` (Task 3).
3. **A layout with no panels, or an address naming a panel that is not there.** Run trains still shows its throttles, with one plain sentence about panels. `?panel=Gone` shows the first panel. Tests: `No_panels_shows_the_throttles_and_says_how_to_get_panels` and `An_unknown_panel_in_the_address_shows_the_first` (Task 5).
4. **Buttons that set each other in a loop** (A sets B on, B sets A on). One press sends each turnout at most once and ends. Test: `Buttons_that_set_each_other_end_and_send_each_turnout_once` (Task 4).
5. **A phone 390 px wide.** The page does not scroll sideways; a wide panel scrolls inside its own box; every tap target is at least 44 px. Test: the e2e `At_phone_width_the_panel_scrolls_in_its_box_and_targets_are_44px` (Task 5).

---

## Shapes

### Geometry (`Panels/PanelGeometry.cs`)

- A cell is `Cell = 48` user units, so a panel's `viewBox` is `0 0 {cols*48} {rows*48}`. A piece at (col, row) has its top-left at `(col*48, row*48)`.
- The directions are indexed `0=N, 1=NE, 2=E, 3=SE, 4=S, 5=SW, 6=W, 7=NW`, with north up the screen.
- The point of a direction on a 1×1 piece is an edge midpoint for N, E, S and W, and a cell corner for the diagonals.
- The leg patterns at rotation 0 use the same string order as DCCPanelController (`*` none, `S` straight, `T` end, `X` through, `D` diverging):
  - straight `**S***S*`; with `style` `arrow` or `terminator`, it is `**T***S*`;
  - corner `*S****S*`;
  - turnout-left `*DX***S*`;
  - turnout-right `**XD**S*`, but `XD**S***` when `rotation % 90 != 0`. This is DCCPanelController's angled right turnout, kept so imported panels draw as they did.
- Rotation `r` moves the entry at index `i` to `(i + r/45) % 8`, clockwise.
- Each leg is a line from the piece centre to its direction's point. A piece wider or taller than 1 cell (only scenery is) is not track.
- `record Leg(int Direction, LegKind Kind)`, where `enum LegKind { Straight, End, Through, Diverging }`.
- `static IReadOnlyList<Leg> PanelGeometry.Legs(PieceConfig piece)`: empty for a non-track piece.
- `static (double X, double Y) PanelGeometry.Point(PieceConfig piece, int direction)` and `Centre(PieceConfig piece)`, in user units.

### Look (`Panels/PieceLook.cs`)

Each function here is pure and takes the snapshot (`RailwaySnapshot`) and `LinkState`.

- `TrackLook Track(RailwaySnapshot s, LinkState link, PieceConfig piece)`:
  - `string Stroke`: `piece.Color`, else the line's colour from `s.Config.Lines` (by `piece.Line`), else `#17262B`;
  - `double Width`: the line's width, else 4;
  - `bool Dashed`: from `Hidden`;
  - `Occupancy Occupied`: `None` (no block), `Clear`, `Occupied` or `NotKnown`. It is NotKnown when the link is not live, the block is not in the snapshot, or `Occupied` is null;
  - `string? Tag`: the block's train tag.
- `TurnoutLook Turnout(RailwaySnapshot s, LinkState link, PieceConfig piece, bool inFlight)`:
  - `TurnoutShown Shown`: `Closed`, `Thrown`, `NotKnown` or `Changing`;
  - `LegKind? Set`: `Through` when closed, `Diverging` when thrown, null otherwise;
  - `string Words`: "closed", "thrown", "not known" or "changing". It is "not known" when the piece names no turnout or a turnout that is not there.
- `RouteLegs`: when a route that is `Active` contains the turnout, the leg that route sets (normal→Through, thrown→Diverging) carries the route mark.
  - In 4B only turnout pieces carry it. Whole routes along plain track are Phase 5.
- `ButtonShown Button(RailwaySnapshot s, LinkState link, PieceConfig piece)`: `On`, `Off` or `NotKnown`.
  - `On` when the button has at least one turnout action with a `whenOn` and every such turnout is at its `whenOn`.
  - `NotKnown` when any of those turnouts is not known, or the link is not live. Otherwise `Off`.
  - A button with no turnout action that has a `whenOn` is `Off`.
- `string Lit(TurnoutShown shown, string? litWhen)`: the turnout button is lit when its turnout is closed and `litWhen` is `normal` or null, or when it is thrown and `litWhen` is `thrown`.

### Drawing rules (`Components/Panels`)

- **Order.** Pieces are drawn by `layer` (null counts as 0), then in list order.
  - Every piece is first drawn in this order.
  - Then the hit targets are drawn on top: turnout hit circles above everything else.
- **Track.** Each leg is a `<line>` with `stroke-linecap="round"`, `stroke` and `stroke-width` from the look.
  - Hidden track has `stroke-dasharray="6 6"`.
  - A `borderColor` draws an outline line first, 2 units wider, in that colour.
- **Occupied** is drawn behind the legs.
  - `fill`: a line of width `Width+10` in `occupiedColor` with opacity 0.45.
  - `outline`: the same wide line, then a line of width `Width+4` in `--dcc-surface`, then the track.
  - Not known: a line of width `Width+6` in the amber `#8A4B00` with opacity 0.35.
  - Clear: no glow.
- **Turnout legs.** The set leg is drawn in full.
  - The other leg follows `unsetLeg`: `dim` is opacity 0.3, `hide` is not drawn, `show` is drawn in full.
  - When the turnout is not known or changing, both legs are drawn in full.
- **Turnout mark.** A disc of radius 7 at the piece centre:
  - closed: fill `--dcc-surface`, stroke the track colour;
  - thrown: fill `#D6E6FA`, stroke `#1B57A0`;
  - not known: fill `#FFF4D6`, stroke `#8A4B00`;
  - changing: the not-known colours with the class `dcc-panel-changing` (a pulse, which reduced motion turns off).
  - The disc also carries a letter: `C`, `T`, `?` or `…`.
- **Route.** With `centre-line`, the set leg gets a line of width `max(2, Width/3)` in `routeColor` on top. With `fill`, the set leg is drawn in `routeColor`.
- **Track styles:**
  - `arrow` draws an arrowhead at the `End` leg, in `endColor` or the stroke;
  - `terminator` draws a bar across the `End` point;
  - `platform` draws a 6-unit bar along one side of the straight;
  - `bridge` draws two thin lines either side;
  - `tunnel` draws portal ticks at both ends.
  - None of these is dashed.
- **Train tag.** A rounded label (fill `--dcc-ink`, white text 13 px or more) at the centre of the first piece, in list order, that paints that block.
- **Scenery** is drawn as stored:
  - `label` is a circle with text;
  - `text` honours `align` and `bold`; with `wrap`, it breaks on spaces into `<tspan>` lines, taking a character as `0.55 × size` units wide against the piece width;
  - `rectangle` honours `radius`;
  - `circle`;
  - `line` is the diagonal of its box at its rotation.
  - Default fill is none and default ink is `#17262B`. Font size is `max(13, size)`.
- **Signal piece.** A mast glyph: a post and one head disc, with the disc in the amber not-known colours when the aspect is not known, else `--dcc-ink`. Its words are the aspect: "Signal A-end, Clear". There are no aspect colours in 4B.
- **Live pieces** are `<g role="button" tabindex="0">`. Each has an `aria-label` and a `<title>`, and acts on click and on Enter or Space.
  - The labels are: "Turnout t1, closed"; "Turnout button t1, lit" or "…, not lit"; "Button go, on"; "Route A-to-B, set" (the route chip's words: set, setting, not set); "Go to panel Yard"; "Block B, occupied, train 4472".
  - A piece with nothing to do (static scenery, unpainted track) is not a button.
- **Hit targets.** A turnout or turnout-button hit target is a transparent circle of radius 28 units. A painted track piece's target is its cell rectangle.
  - The panel's box has `min-width: calc({cols} * 40px)`, so 28 units is never less than 23 px, a 46 px target.
- **Aria-disabled.** While the link is not live, or the piece's command is in flight, a live piece carries `aria-disabled="true"` and a tap sends nothing.

### Run trains (`Pages/RunTrains.razor`, `Components/Panels/PanelDeck.razor`)

- **Layout.** Run trains is the panels first, then the two throttles and the trains moving.
- **Order.** Panels are ordered by `order` (null last), then by id, ordinal.
- **Tabs.**
  - A tab strip (Radzen-free plain buttons with `aria-pressed`) holds one tab per panel, labelled `name ?? id`, then "All panels".
  - Previous and next buttons ("Previous panel" and "Next panel") wrap around.
- **Address.**
  - The chosen panel is in the address: `/run?panel=<id>`, or `/run?panel=all` for the grid. Going back moves between panels.
  - A missing or unknown id shows the first panel.
- **All panels.** A grid of small, non-interactive drawings, each a button "Open panel <name>". At 390 px it is one column.
- **Full screen.** A button "Full screen" puts the deck over the whole window (`position: fixed; inset: 0`), with the panel scaled to fit (`preserveAspectRatio="xMidYMid meet"`, no min-width).
  - "Leave full screen" and Escape return.
  - In full screen, a horizontal swipe on the panel (at least 60 px, and more than 1.5 times the vertical movement) goes to the next or previous panel.
- **No panels.** The deck shows one sentence: "This layout has no panels yet. Import a DCCPanelController file under Settings, Import a file." The words "Import a file" link to `settings/import`.
- **Train tag.** A tap on a painted track piece opens a small form under the panel:
  - a heading "Block B", the block's state in words, and an input "Train tag" (`maxlength=12`);
  - the buttons "Set tag", "Clear tag" and "Close".
  - It calls `SetBlockTagAsync`. A refusal is a notification with the server's words.

### Demo panels (`samples/layout-demo/panels/`)

- `main-line.json` holds "Main line", order 1, 12 by 5:
  - row 1:
    - block A as straights at cols 0–3, with col 0 styled `arrow` at rotation 180;
    - `t1`, `turnout-right`, at col 4;
    - a straight at col 5;
    - `t2`, `turnout-left`, at col 6;
    - block D as straights at cols 7–10;
  - `t2`'s diverging leg runs to a corner at (7,0), rotation 180, then block B as straights at cols 8–10 of row 0;
  - `t1`'s diverging leg runs to a corner at (5,2), rotation 45, then block C as straights at cols 6–9 of row 2;
  - row 4:
    - turnout buttons for t1 and t2;
    - route buttons for `A-to-B` and `A-to-C`;
    - a signal piece for `A-end`;
    - a link to "Yard";
  - a `text` title "Main line" across row 3.
- `yard.json` holds "Yard", order 2, 8 by 4:
  - block E as hidden track (`"hidden": true`) at row 1, cols 1–5;
  - a `button` named "Yard lead" whose `turnouts` are `[{ "turnout": "t2", "whenOn": "closed", "whenOff": "thrown" }]`;
  - a link back to "Main line".
- Both files must pass `dcc config check samples/layout-demo`.

---

### Task 1: Piece geometry and looks

**Files:**
- Create: `src/DCCRailway.Web/Panels/PanelGeometry.cs`, `src/DCCRailway.Web/Panels/PieceLook.cs`, `src/DCCRailway.Web/Panels/Panels.cs` (`static IReadOnlyList<PanelConfig> Panels.Ordered(RailwaySnapshot s)` and `static PanelConfig? Panels.Find(RailwaySnapshot s, string? id)`, returning the first when the id is null or unknown, and null only when there are none).
- Test: `test/DCCRailway.Web.Test/Panels/PanelGeometryTests.cs`, `test/DCCRailway.Web.Test/Panels/PieceLookTests.cs`.

**Interfaces:**
- Produces everything in "Geometry" and "Look" above, plus `Panels.Ordered` and `Panels.Find`. Tasks 2–5 consume them.

- [ ] **Step 1: Write the failing tests.**
  - `PanelGeometryTests`:
    - `A_straight_runs_west_to_east`: legs (6, Straight), (2, Straight); points (0,24) and (48,24) at col 0, row 0.
    - `Rotation_turns_the_legs_clockwise` (TestCases):
      - straight at 45 gives directions {3, 7};
      - corner at 0 gives {1, 6};
      - corner at 180 gives {5, 2};
      - corner at 45 gives {2, 7}.
    - `A_left_turnout_diverges_to_the_north_east` (6 Straight, 2 Through, 1 Diverging).
    - `A_right_turnout_diverges_to_the_south_east`.
    - `An_angled_right_turnout_uses_its_own_pattern`: at rotation 45 it gives 1 Through, 2 Diverging, 5 Straight.
    - `An_arrow_has_an_end_leg_to_the_east`.
    - `Scenery_has_no_legs`.
    - `The_fixture_turnout_NT112_enters_from_the_east`: turnout-left at rotation 180 gives 2 Straight, 6 Through, 5 Diverging.
  - `PieceLookTests`:
    - `Track_takes_the_piece_colour_then_the_line_then_ink`;
    - `An_occupied_block_is_occupied_and_carries_its_tag`;
    - `An_unknown_block_or_a_dead_link_is_not_known`;
    - `A_closed_turnout_sets_its_through_leg_and_a_thrown_one_its_diverging_leg`;
    - `A_missing_turnout_is_not_known`;
    - `An_active_route_marks_the_leg_it_sets`;
    - `A_button_is_on_when_every_whenOn_turnout_is_there` (also off, and not known);
    - `A_turnout_button_is_lit_by_litWhen`;
    - `Panels_are_ordered_by_order_then_id_and_an_unknown_id_finds_the_first`.
- [ ] **Step 2: Run** `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~Panels"`. Expected: the build fails (the types are missing).
- [ ] **Step 3: Implement** the three files as shaped above.
- [ ] **Step 4: Run** the same filter. Expected: all pass.
- [ ] **Step 5: Commit** with `git commit -m "web: panel geometry and piece looks"`.

### Task 2: `PanelView` draws a panel with live state

**Files:**
- Create:
  - `src/DCCRailway.Web/Components/Panels/PanelView.razor`. Parameters: `PanelConfig Panel`, `bool Interactive = true`, `bool Fit = false`, `EventCallback<string> OnLink`, `EventCallback<string> OnBlock`. It draws the scenery and the static track, and places the live pieces.
  - `PanelTrack.razor`: a track piece; it watches its block, and its turnout when it is a turnout piece.
  - `PanelSignal.razor`: watches its signal.
  - `PanelScenery.razor`.
- Modify:
  - `src/DCCRailway.Web/State/RailwayState.cs`: `BlockTagChanged` wakes `(StateKind.Block, [BlockId])`.
  - `fascia.css`: `.dcc-panel*` styles, the `dcc-panel-changing` pulse, and `prefers-reduced-motion`.
- Test: `test/DCCRailway.Web.Test/Panels/PanelViewTests.cs` (bUnit, by SVG output, on small fixture panels built in the test).

**Interfaces:**
- Consumes Task 1.
- Produces `PanelView`, used by Tasks 3–5. `PanelTrack` gains its tap in Task 3. In this task, turnout pieces draw state only. Turnout buttons, buttons, route buttons and links are drawn by their own components in Tasks 3 and 4; until then `PanelView` skips them.

- [ ] **Step 1: Write the failing tests** (spec "Testing: Panels": a turnout each way, an occupied block, a set route, hidden track):
  - `The_view_box_is_the_grid`: `viewBox="0 0 96 48"` for 2 by 1.
  - `A_closed_turnout_draws_its_through_leg_and_dims_the_other`: opacity 0.3 on the diverging leg; the disc has letter C; the label is "Turnout t1, closed".
  - `A_thrown_turnout_is_tinted_and_draws_its_diverging_leg`.
  - `Unset_leg_hide_and_show_follow_the_display`.
  - `An_occupied_block_glows_behind_its_track`: the glow line comes before the track line, in `#D32F2F`, opacity 0.45.
  - `Outline_occupancy_draws_the_surface_gap`.
  - `An_unknown_block_glows_amber_and_says_not_known`.
  - `A_set_route_draws_a_centre_line_on_the_leg_it_sets`, and `Route_fill_paints_the_leg`.
  - `Hidden_track_is_dashed_and_nothing_else_is`: only the hidden piece has `stroke-dasharray`.
  - `The_train_tag_shows_once_on_the_first_piece_of_its_block`.
  - `Scenery_is_drawn_as_stored`: label, text with align and bold, rectangle radius, circle, line.
  - `A_signal_says_its_aspect`.
  - `With_the_link_lost_every_piece_is_not_known`.
  - `A_tag_event_redraws_only_its_block`: the `BlockTagChanged` wake. Assert the tag appears after `RaiseAsync`.
  - `Pieces_are_drawn_by_layer_then_list_order`.
- [ ] **Step 2: Run** the `PanelViewTests`. Expected: the build fails.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the `PanelViewTests`, then `scripts/test.sh`. Expected: they pass, and the script exits 0.
- [ ] **Step 5: Commit** with `git commit -m "web: PanelView draws a panel from config with live state"`.

### Task 3: Tap a turnout on a panel

**Files:**
- Create: `src/DCCRailway.Web/State/TurnoutFlight.cs`, which is `TurnoutChip`'s command logic moved unchanged:
  - `TurnoutFlight(RailwayState state, RailwaySession session, NotificationService notifications, Action changed)`;
  - `string TurnoutId { get; set; }`, `TimeSpan NoEventTimeout`, `bool InFlight`;
  - `Task TapAsync()`, `void OnTurnout(Wake why)`, `bool HasPendingTimeout`, and `IDisposable`.
- Modify:
  - `TurnoutChip.razor` uses `TurnoutFlight`, with no change of behaviour: every `TurnoutChipTests` test still passes, untouched.
  - `PanelTrack.razor`: a turnout piece is a button whose tap is `TurnoutFlight.TapAsync`.
  - `PanelTurnoutButton.razor` (create): a turnout-button piece. It is a circle of radius 16, filled `--dcc-active-border` when lit and `--dcc-surface` when not, amber when not known. Its tap is the same `TurnoutFlight`.
- Test: `test/DCCRailway.Web.Test/Panels/PanelTurnoutTests.cs`.

**Interfaces:**
- Consumes `PanelView` and the looks.
- Produces `TurnoutFlight`, which Task 4 reuses for buttons' sends.

- [ ] **Step 1: Write the failing tests:**
  - `Tapping_a_closed_turnout_piece_throws_it_and_shows_changing_until_the_event`: `SetTurnoutAsync(t1, Thrown)` is called once; the label reads "changing" until `TurnoutPositionChanged`, then "thrown".
  - `A_second_tap_while_changing_sends_nothing`.
  - `Enter_and_space_tap_too`.
  - `A_turnout_button_throws_its_turnout_and_is_lit_by_litWhen`.
  - `A_tap_while_the_link_is_down_sends_nothing`.
  - `A_piece_whose_turnout_is_removed_shows_not_known_and_sends_nothing`: apply a config event in which the snapshot lacks t1.
  - `A_failed_call_is_a_notification_and_the_piece_returns_to_the_reported_state`.
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement.** Move the logic out of `TurnoutChip`, then build the panel turnout pieces on it.
- [ ] **Step 4: Run** `PanelTurnoutTests` and `TurnoutChipTests`, then `scripts/test.sh`. Expected: they pass, and the script exits 0.
- [ ] **Step 5: Commit** with `git commit -m "web: tap a turnout on a panel; the chip and the panel share TurnoutFlight"`.

### Task 4: Buttons, route buttons, links and train tags on a panel

**Files:**
- Create:
  - `src/DCCRailway.Web/Panels/ButtonPress.cs`:
    - `static IReadOnlyList<(string Turnout, DCCTurnoutState Position)> ButtonPress.Plan(PanelConfig panel, PieceConfig button, bool on)`.
    - It gives the turnouts to set when `button` goes `on` (true) or off.
    - First come the button's own `turnouts` (its `whenOn` or `whenOff`). Then come the buttons it sets, each going to its `whenOn` or `whenOff` value, applied the same way, breadth first.
    - Each button is visited at most once, and each turnout is set at most once, with the first setting winning.
    - Positions are `closed`→Closed and `thrown`→Thrown.
  - `src/DCCRailway.Web/Components/Panels/PanelButton.razor`:
    - it watches the turnouts of its plan;
    - a tap sends the plan for the opposite of its shown state (from not known, `on`), one `SetTurnoutAsync` at a time, and shows "changing" until the calls end;
    - a failure is a notification.
  - `PanelRoute.razor`: watches the route; a tap is `SetRouteAsync`; its words are the route chip's.
  - `PanelLink.razor`: a tap invokes `OnLink(panelId)`.
  - `src/DCCRailway.Web/Components/Panels/BlockTagForm.razor`: Parameters `string BlockId`, `EventCallback OnClose`. Its behaviour is in "Run trains: Train tag" above.
- Modify: `PanelTrack.razor`. A painted, non-turnout track piece is a button "Block B, <state>[, train <tag>]" that invokes `OnBlock(blockId)`.
- Test: `test/DCCRailway.Web.Test/Panels/ButtonPressTests.cs`, `PanelControlsTests.cs`, `BlockTagFormTests.cs`.

**Interfaces:**
- Consumes Tasks 1–3.
- Produces `OnLink` and `OnBlock` raised by `PanelView`, plus `BlockTagForm`, both used by Task 5.

- [ ] **Step 1: Write the failing tests:**
  - `ButtonPressTests`:
    - `A_button_sets_its_turnouts_for_on_and_for_off`: Turnout115 on gives `[(NT115, Thrown)]` and off gives `[(NT115, Closed)]`.
    - `A_value_left_unset_leaves_the_turnout`.
    - `The_turntable_button_switches_the_others_off`: pressing one of 13 buttons, each with its own turnout, sends its own turnout on and the others' `whenOff` turnouts.
    - `Buttons_that_set_each_other_end_and_send_each_turnout_once`.
    - `The_pressed_buttons_own_setting_wins_over_one_it_sets`.
  - `PanelControlsTests`:
    - `A_button_shows_on_off_and_not_known_from_its_turnouts`;
    - `Pressing_an_off_button_sends_its_on_plan_in_order`;
    - `A_route_button_sets_its_route_and_says_set_setting_not_set`;
    - `A_link_raises_OnLink_with_the_panel_id`;
    - `A_painted_track_piece_raises_OnBlock_and_plain_track_is_not_a_button`.
  - `BlockTagFormTests`:
    - `Set_tag_sends_the_text_and_closes`;
    - `Clear_tag_sends_null`;
    - `The_input_takes_at_most_12_characters`;
    - `A_refusal_is_a_notification_and_the_form_stays`.
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** them, then `scripts/test.sh`. Expected: they pass, and the script exits 0.
- [ ] **Step 5: Commit** with `git commit -m "web: panel buttons, route buttons, links and train tags"`.

### Task 5: Run trains with panels; demo panels; end to end

**Files:**
- Create:
  - `src/DCCRailway.Web/Components/Panels/PanelDeck.razor` (tabs, the all-panels grid, previous and next, full screen with swipe and Escape, the tag form, and reading and writing `?panel=`);
  - `samples/layout-demo/panels/main-line.json` and `yard.json` (see "Demo panels");
  - `test/DCCRailway.Web.E2E/PanelTests.cs`.
- Modify:
  - `Pages/RunTrains.razor`: the deck comes first;
  - `fascia.css`;
  - `README.md`: Run trains and the panels, a sentence on the demo's panels, and the train tag form;
  - any Service, Server or Web test that counts the demo layout's files or kinds and changes because the demo gains panels. Find them with `scripts/test.sh`.
- Test: `test/DCCRailway.Web.Test/Panels/PanelDeckTests.cs`, and the e2e.

**Interfaces:**
- Consumes `PanelView`, `OnLink`, `OnBlock`, `BlockTagForm` and `Panels.Ordered`/`Find`.

- [ ] **Step 1: Write the failing tests.**
  - `PanelDeckTests`:
    - `Tabs_follow_order_then_id_and_the_first_is_shown`;
    - `A_tab_writes_the_panel_into_the_address`;
    - `An_unknown_panel_in_the_address_shows_the_first`;
    - `Previous_and_next_wrap`;
    - `All_panels_shows_a_grid_of_small_drawings_that_open_a_panel`;
    - `A_link_on_a_panel_opens_that_panel`;
    - `Full_screen_fits_the_panel_and_escape_leaves`;
    - `A_swipe_in_full_screen_moves_to_the_next_panel` (bUnit touch events);
    - `No_panels_shows_the_throttles_and_says_how_to_get_panels`;
    - `Tapping_painted_track_opens_the_tag_form_for_that_block`.
  - `PanelTests` (e2e, on the demo):
    - `The_demo_panels_draw_and_a_turnout_on_a_panel_throws`: open Run trains; see the tabs "Main line" and "Yard"; tap "Turnout t1, closed"; expect it to become "Turnout t1, thrown".
    - `A_route_button_sets_the_route_and_its_turnouts_follow`: "Route A-to-B" becomes set, and t2 is thrown.
    - `An_occupied_block_and_a_train_tag_show_on_the_panel`: occupy B through `/api/sim/blocks/B`; expect "Block B, occupied"; tag it 4472; expect "Block B, occupied, train 4472".
    - `The_link_and_all_panels_move_between_panels`.
    - `At_phone_width_the_panel_scrolls_in_its_box_and_targets_are_44px`: at 390 px, `document.documentElement.scrollWidth <= 390`, and the bounding box of "Turnout t1, …" is at least 44 px each way.
- [ ] **Step 2: Run** them. Expected: they fail.
- [ ] **Step 3: Implement.**
  - Write the demo panels, and check them with `dotnet run --project src/DCCRailway.Cli -- config check samples/layout-demo`, which must print no errors.
  - Fix any test that counted the demo's files.
- [ ] **Step 4: Run** `scripts/test.sh` and `scripts/test.sh --e2e`. Expected: both exit 0.
- [ ] **Step 5: Commit** with `git commit -m "web: Run trains shows the panels; demo panels; Phase 4B ends"`.
