# Styling step 2: Run trains and the throttle — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Run trains and the throttle look and behave as the agreed mock-up: a grid page, track drawn with gaps at turnouts, numbers in circles, tap any track to see where a train would go, tap a train to drive it, and the new throttle (speed dial, Reverse / Stop / Forward, toggle and hold keys).

**Architecture:** A new walk on the shared track topology (`DCCRailway.Api`) follows the turnouts as they lie, both ways from a piece; the web app words it and lights it on the panel. The panel drawing (`Components/Panels`) changes in place: no discs, letters or route marks; gaps, number circles, faint hidden track, detector ticks and train buttons. Run trains becomes a CSS grid; the throttle gets a dial component and restyled controls. All colour comes from step 1's `--dcc-*` tokens.

**Tech Stack:** .NET 11, Blazor WASM RCL, Radzen, plain CSS (`wwwroot/css/fascia.css`), NUnit, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-21-web-look-design.md` (sections Principles, Track plan, Trains on the plan, Throttle). Exact sizes and colours: `docs/superpowers/mockups/2026-12-21-look/Main.dc.html` and `Throttle.dc.html`.

## Global Constraints

- No black: text slate `#15202E` (`--dcc-text`), muted `#526072` (`--dcc-muted`). Colours come from `--dcc-*` tokens, never hard-coded in a page, except the fixed colours below.
- Red `#D42F1E` (`--dcc-stop`) only for Stop, Stop all and Emergency stop fills; red text uses `--dcc-error`.
- Amber `#F2B230` marks an occupied block.
- Every touch target is at least 44 px; text at least 13 px; text contrast at least 4.5:1.
- Selected state: a soft fill (`--dcc-soft`) with a 2 px accent border. No underlines, no tabs with curved sides.
- Below 1100 px the grid is one column. No large side margins on Run trains.
- When the device asks for reduced motion, nothing on the plan or throttle animates.
- Every dotnet command needs `export PATH=$HOME/.dotnet:$PATH`; run `dotnet test` with `< /dev/null`. Unit suites: `./scripts/test.sh`; browser tests: `./scripts/test.sh --e2e`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Not in this step

- **Estimating where a train is between detectors** (spec, Trains on the plan). It needs each loco's real speed in mm/s, which comes with the decoder speed tables in Phase 8; blocks already have a `length`. Here a train is shown in the block its tag is on, as today.
- **mph on the dial.** The mock-up's mph is made up (speed × 1.19). The dial says "of 126" until Phase 8 gives a speed table.
- **Marking a train as one that can't be followed** (spec: "still open").
- The Status board (step 3), the editing pages (step 4), screenshot checks (step 5), dark mode.

## Review Focus

1. **A layout with no detectors and no tags** (most imported layouts): the plan has no amber, no ticks and no train buttons, and tapping track still shows a path and its sentence.
2. **The link down while a path is shown**: every turnout is not known, so the sentence says so ("whose position is not known") and the plan draws both turnout legs short; nothing throws.
3. **A tag that names no loco or train** (tags are free text, up to 12 characters): it is drawn but is not a button, and its label says the train has no loco to drive.
4. **A loop with no turnouts** (an oval): the walk ends with "runs round and comes back here" rather than running forever; a walk is capped at 500 pieces.
5. **The page at 1100 px and at 1099 px**: the throttle's bottom lines up with the plan's bottom at 1100 and wider; at 1099 everything is one column with no sideways scroll.

Each is pinned by a test in its owning task (marked **RF1**–**RF5**).

---

### Task 1: Walking the track both ways

**Files:**
- Create: `src/DCCRailway.Api/Service/Topology/TrackWalk.cs`
- Test: `test/DCCRailway.Api.Test/WalkTests.cs` (helpers `Layout`, `Panel`, `S` from `TopologyTests`, as `TraceTests` uses them)

**Interfaces:**
- Consumes: `TrackTopology.JoinedTo(TrackEnd)`, `PieceAt`, `LegsAt`, `Buffers`; `TraceStep`; `TrackLegs.IsTurnout`.
- Produces:
  - `public enum WalkEnd { Loop, Buffer, LooseEnd, SetAgainst, NotKnown }`
  - `public sealed record WalkedPath(IReadOnlyList<TraceStep> Steps, WalkEnd End, string? Turnout)` — `Turnout` is the turnout the walk stopped at (SetAgainst, NotKnown), else null.
  - On `TrackTopology` (partial): `public WalkedPath Walk(TrackEnd from, Func<string, LegKind?> setLeg, int most = 500)` and `public IReadOnlyList<WalkedPath> BothWays(TrackPlace at, Func<string, LegKind?> setLeg)`.
  - `setLeg(turnoutId)` gives `LegKind.Through` (closed), `LegKind.Diverging` (thrown) or null (not known).

Rules (the walk leaves `from` by its direction, then piece by piece through `JoinedTo`):
- No join: `Buffer` when the end is in `Buffers`, else `LooseEnd`.
- Into a turnout by its toe (`LegKind.Straight`): out by the set leg; set leg null → `NotKnown`.
- Into a turnout by its Through or Diverging leg: on out of the toe when that leg is the set leg; set leg null → `NotKnown`; otherwise `SetAgainst`. A turnout piece with no `Turnout` id is `NotKnown` with `Turnout` null.
- Back at the starting place, or at a (place, direction) already walked, or past `most` steps → `Loop`.
- Steps are `TraceStep(place, from, to)` as `Trace` makes them; the starting piece is not in `Steps`.
- `BothWays` walks out of each leg of the piece at `at`, in leg order: two paths for plain track, one for a piece with one leg. A turnout or non-track piece gives none.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void A_loop_of_plain_track_comes_back() // RF4: an oval of 4 corners and 4 straights, no turnouts
    => Assert.That(TrackTopology.Of(Layout(Oval())).BothWays(At(1), _ => null).Select(p => p.End), Is.EqualTo(new[] { WalkEnd.Loop, WalkEnd.Loop }));

[Test] public void Plain_track_runs_to_a_loose_end_both_ways() {
    var ways = TrackTopology.Of(Layout(Panel("p", S(0, 0), S(1, 0), S(2, 0)))).BothWays(At(1), _ => null);
    Assert.That(ways.Select(w => (w.End, w.Steps.Count)), Is.EqualTo(new[] { (WalkEnd.LooseEnd, 1), (WalkEnd.LooseEnd, 1) }));
}

[Test] public void From_the_toe_it_follows_the_set_leg() { // Junction() as in TraceTests
    var t = TrackTopology.Of(Layout(Junction()));
    Assert.Multiple(() => {
        Assert.That(t.BothWays(At(0), _ => LegKind.Through)[^1].Steps.Select(s => s.Place.Piece), Is.EqualTo(new[] { 1, 2 }));
        Assert.That(t.BothWays(At(0), _ => LegKind.Diverging)[^1].Steps.Select(s => s.Place.Piece), Is.EqualTo(new[] { 1, 3, 4 }));
    });
}

[Test] public void Trailing_into_a_turnout_set_against_stops_there() {
    var way = TrackTopology.Of(Layout(Junction())).BothWays(At(4), _ => LegKind.Through).Single(w => w.Turnout is not null);
    Assert.That((way.End, way.Turnout), Is.EqualTo((WalkEnd.SetAgainst, "t1")));
}

[Test] public void A_turnout_not_known_stops_the_walk() { // RF2
    var way = TrackTopology.Of(Layout(Junction())).BothWays(At(0), _ => null)[^1];
    Assert.That((way.End, way.Turnout), Is.EqualTo((WalkEnd.NotKnown, "t1")));
}

[Test] public void A_buffer_stop_ends_the_walk() // a straight with Style = "terminator" at the end, so its end is a buffer
    => Assert.That(TrackTopology.Of(Layout(Panel("p", S(0, 0), S(1, 0) with { Style = "terminator" }))).BothWays(At(0), _ => null).Select(w => w.End), Does.Contain(WalkEnd.Buffer));

[Test] public void A_turnout_piece_has_no_walk() => Assert.That(TrackTopology.Of(Layout(Junction())).BothWays(At(1), _ => LegKind.Through), Is.Empty);
```

(`Oval()` is a new private helper in the test file: corners at the four corners of a 3×3 box and straights between them. Check `BufferEnds` in `TopologyTests` for the exact piece that makes a buffer, and use it.)

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test test/DCCRailway.Api.Test --filter WalkTests < /dev/null`
Expected: build fails, `WalkEnd` and `BothWays` don't exist.

- [ ] **Step 3: Implement `TrackWalk.cs`** to the rules above.

- [ ] **Step 4: Run them and the Api suite**

Run: `dotnet test test/DCCRailway.Api.Test < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit** `topology: walk the track both ways, following the turnouts as they lie`

---

### Task 2: Turnouts drawn by gaps, numbers in circles

**Files:**
- Modify: `src/DCCRailway.Web/Components/Panels/PanelTrack.razor` (legs, disc, label), `src/DCCRailway.Web/Panels/PanelGeometry.cs`, `src/DCCRailway.Web/Components/Panels/PanelView.razor`, `src/DCCRailway.Web/Components/Panels/PanelDeck.razor`, `wwwroot/css/fascia.css`
- Test: `test/DCCRailway.Web.Test/Panels/PanelTurnoutTests.cs`, `PanelViewTests.cs`, `PanelGeometryTests.cs`, `PanelDeckTests.cs`

**Interfaces:**
- Produces:
  - `PanelGeometry.Gap = 14` (units): how short of the centre an unset leg stops.
  - `PanelGeometry.NumberAt(PieceConfig turnout) -> (double X, double Y)`: the centre moved 20 units along the normal to the through leg, on the side away from the diverging leg.
  - `PanelView`: `[Parameter] public bool Numbers { get; set; } = true;` — false hides turnout numbers.
  - `PanelDeck`: a "Turnout numbers" toggle button, `aria-pressed`, kept on this device under key `dcc.plan.numbers` (`"hidden"` when off; anything else is on).

Drawing rules:
- The toe and the set leg run to the centre, unbroken. The unset leg is drawn from `Gap` units out to its end, and keeps `display.unsetLeg` (dim, hide, show) as today.
- Not known or changing: both the through and diverging legs stop `Gap` short; only the toe reaches the centre.
- No `dcc-panel-disc`, no `dcc-panel-letter`.
- A turnout with a label (`PanelLabels.Turnout`) and `Numbers` on gets `<g class="dcc-turnout-number">` at `NumberAt`: a circle r 13, fill `#FFFFFF`, the label in slate at `Svg.MinFont`; border `#7A8697` 1.5 when closed, `#15202E` 2.5 when thrown, `#7A8697` 1.5 dashed `3 3` when not known; `dcc-panel-changing` on the group while changing. Its own hit circle, r 27, transparent.
- The 28-unit hit circle on the junction stays, so a turnout is always tappable; the number is inside the same `<g role="button">`, so a tap on it throws the turnout through the same `TurnoutFlight`.

- [ ] **Step 1: Write the failing tests**

```csharp
// PanelGeometryTests
[Test] public void A_left_turnouts_number_sits_away_from_its_diverging_leg()
    => Assert.That(PanelGeometry.NumberAt(new PieceConfig("turnout-left", 1, 1)), Is.EqualTo((72.0, 92.0)));
[Test] public void A_right_turnouts_number_sits_away_from_its_diverging_leg()
    => Assert.That(PanelGeometry.NumberAt(new PieceConfig("turnout-right", 1, 1)), Is.EqualTo((72.0, 52.0)));

// PanelTurnoutTests (t1 closed, t2 thrown in PanelFixtures.Railway)
[Test] public void A_closed_turnouts_diverging_leg_stops_short_of_the_junction() {
    // the diverging leg's line starts Gap units from the centre; the through leg's starts at the centre
}
[Test] public void A_turnout_has_no_disc_or_letter()
    => Assert.That(cut.FindAll(".dcc-panel-disc, .dcc-panel-letter"), Is.Empty);
[Test] public void A_thrown_turnouts_number_has_a_dark_border() // stroke #15202E, stroke-width 2.5; closed: #7A8697, 1.5
[Test] public void Tapping_the_number_throws_the_turnout() // click .dcc-turnout-number → SetTurnoutAsync("t1", Thrown)
[Test] public void With_the_link_down_both_legs_stop_short() // RF2: through and diverging both start at Gap

// PanelDeckTests
[Test] public async Task The_numbers_toggle_hides_numbers_and_is_remembered() {
    // press "Turnout numbers": aria-pressed false, no .dcc-turnout-number, FakeDeviceStore["dcc.plan.numbers"] == "hidden";
    // a new deck on the same store starts hidden
}
```

Write the bodies to those comments; the existing `Tapping_a_closed_turnout_piece_throws_it…` test keeps passing unchanged.

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "PanelGeometryTests|PanelTurnoutTests|PanelDeckTests" < /dev/null`
Expected: build fails on `NumberAt`; then the drawing tests fail.

- [ ] **Step 3: Implement** the geometry, the drawing and the toggle. Update tests that asserted the disc or letter (5 places, `grep -rn 'dcc-panel-disc\|dcc-panel-letter' test`) to assert the number circle instead.

- [ ] **Step 4: Run the Web suite**

Run: `dotnet test test/DCCRailway.Web.Test < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit** `panels: turnouts drawn by gaps, numbers in circles`

---

### Task 3: Routes shown by the turnouts, not by colour

**Files:**
- Modify: `src/DCCRailway.Web/Components/Panels/PanelTrack.razor` (route legs), `src/DCCRailway.Web/Components/Panels/PanelRoute.razor`, `src/DCCRailway.Web/Editing/DisplayForm.razor`, `src/DCCRailway.Api/Service/Config/RailwayConfig.cs` (doc comments on `RouteColor`, `RouteStyle`)
- Delete: `src/DCCRailway.Web/Panels/RouteMarks.cs`, `test/DCCRailway.Web.Test/Panels/RouteMarksTests.cs`
- Test: `test/DCCRailway.Web.Test/Panels/PanelRouteMarkTests.cs` (rewrite), the Display form's tests

**Interfaces:**
- Consumes: nothing new.
- Produces: `PanelTrack` loses its `PanelId` parameter's route use (keep the parameter if anything else reads it; else remove it from `PanelView` too).

Rules:
- No `dcc-panel-route` lines and no route fill colour on any leg. The gaps show the path.
- A route button that is set (`RouteState.Active`, which the server gives when all its turnouts lie its way) gets a dark outline: rect stroke `#15202E`, width 3, fill `#FFFFFF`, with the existing ✓. Setting and not set keep their look. Its label is unchanged.
- The Display settings form drops "Route colour" and "Route style". `RouteColor` and `RouteStyle` stay in the config so old files load; their doc comments say "Not drawn since the 2026-12-21 look: the turnouts show a route."

- [ ] **Step 1: Write the failing tests** in `PanelRouteMarkTests.cs` (rename the class `PanelRouteTests`):

```csharp
[Test] public void A_set_route_draws_no_route_line() => Assert.That(cut.FindAll(".dcc-panel-route"), Is.Empty);
[Test] public void A_set_route_colours_no_leg() // no .dcc-panel-leg has stroke == display.RouteColor with RouteStyle "fill"
[Test] public void A_set_routes_button_has_a_dark_outline() // the button's rect: stroke #15202E, stroke-width 3
[Test] public void A_route_not_set_has_no_dark_outline()
```
and in the Display form's tests: `The_form_has_no_route_fields` (no field labelled "Route colour" or "Route style").

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "PanelRouteTests|DisplayForm" < /dev/null`
Expected: the route line and outline tests fail.

- [ ] **Step 3: Implement**, delete `RouteMarks.cs` and its tests.

- [ ] **Step 4: Run the Web and Service suites** (Service checks the config still loads with the fields)

Run: `./scripts/test.sh < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit** `panels: a route shows by its turnouts; set route buttons get a dark outline`

---

### Task 4: Tap any track to see where a train would go

**Files:**
- Create: `src/DCCRailway.Web/Panels/PathWords.cs`
- Modify: `src/DCCRailway.Web/Components/Panels/PanelTrack.razor`, `PanelView.razor`, `PanelDeck.razor`, `wwwroot/css/fascia.css`
- Test: `test/DCCRailway.Web.Test/Panels/PathWordsTests.cs`, `PanelDeckTests.cs`, `PanelViewTests.cs`

**Interfaces:**
- Consumes: Task 1's `TrackTopology.BothWays`, `WalkedPath`, `WalkEnd`.
- Produces:
  - `PathWords.SetLeg(RailwaySnapshot? s, LinkState link) -> Func<string, LegKind?>`: Closed → Through, Thrown → Diverging; anything else, or the link not live, null.
  - `PathWords.Sentence(IReadOnlyList<WalkedPath> ways) -> string`.
  - `PathWords.Traced(IReadOnlyList<WalkedPath> ways, string panel, int piece) -> IReadOnlyDictionary<int, IReadOnlySet<int>>`: the legs walked on this panel, the tapped piece's own legs included — the shape `PanelView.Traced` already takes.
  - `PanelView`: `[Parameter] public EventCallback<int> OnTrack { get; set; }` — any non-turnout track piece was tapped (its index). It replaces `OnBlock`; the deck opens the tag form from the sentence instead.

Copy (exact):
- Loop: `it runs round and comes back here`
- Buffer: `it runs to the buffer stop at the end`
- LooseEnd: `it runs to the end of the drawn track`
- SetAgainst: `it stops at turnout {id}, set against it`
- NotKnown with a turnout: `it reaches turnout {id}, whose position is not known`; with none: `it reaches a turnout with no number`
- Two ways: `One way, {a}. The other way, {b}.` One way: `One way, {a}. The other end is the end of the track.`

Behaviour:
- A tap on plain track shows its path: legs lit with a soft glow under the track (the accent at 35% opacity, width + 8, round caps), and the sentence in `<p class="dcc-path-words" role="status">` under the panel.
- Beside the sentence: "Clear" (hides the path), and, when the piece is in a block, "Tag a train in block {id}" (opens the existing `BlockTagForm`).
- Tapping the same piece again clears it. Changing panel clears it.
- The path is worked out on every render from the live state, so throwing a turnout updates it; the deck watches `StateKind.Turnout`. The topology is cached per `RailwayConfig` reference.
- The route editor's `Traced` preview gets the same glow (one look for a traced path).

- [ ] **Step 1: Write the failing tests**

```csharp
// PathWordsTests
[TestCase(WalkEnd.Loop, null, "it runs round and comes back here")]
[TestCase(WalkEnd.SetAgainst, "t1", "it stops at turnout t1, set against it")]
[TestCase(WalkEnd.NotKnown, "t1", "it reaches turnout t1, whose position is not known")]
[TestCase(WalkEnd.NotKnown, null, "it reaches a turnout with no number")]
public void Each_end_in_words(WalkEnd end, string? turnout, string words)
    => Assert.That(PathWords.Sentence([new([], end, turnout), new([], WalkEnd.Buffer, null)]),
        Is.EqualTo($"One way, {words}. The other way, it runs to the buffer stop at the end."));
[Test] public void One_leg_says_the_other_end_is_the_end_of_the_track()
[Test] public void With_the_link_down_no_turnout_is_known() // RF2: SetLeg(snapshot, LinkState.Lost)("t1") is null

// PanelDeckTests
[Test] public async Task Tapping_track_shows_its_path_and_says_where_it_goes() // RF1: a panel with no blocks or tags
[Test] public async Task Throwing_a_turnout_moves_the_path() // the sentence changes after the turnout event
[Test] public async Task Tapping_the_same_track_again_clears_the_path()
[Test] public async Task Track_in_a_block_offers_to_tag_a_train() // "Tag a train in block A" opens the tag form
```

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "PathWordsTests|PanelDeckTests|PanelViewTests" < /dev/null`
Expected: build fails on `PathWords`; then the deck tests fail.

- [ ] **Step 3: Implement.** Tests that tapped block track to open the tag form now press "Tag a train in block …" after the tap; update them.

- [ ] **Step 4: Run the Web suite**

Run: `dotnet test test/DCCRailway.Web.Test < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit** `panels: tap any track to see where a train would go`

---

### Task 5: Hidden track, tunnels, amber blocks and detector ticks

**Files:**
- Create: `src/DCCRailway.Web/Panels/BlockEdges.cs`
- Modify: `src/DCCRailway.Web/Components/Panels/PanelTrack.razor`, `PanelTrackStyle.razor`, `PanelView.razor`, `src/DCCRailway.Web/Panels/PieceLook.cs`, `src/DCCRailway.Api/Service/Config/RailwayConfig.cs` (`DisplayConfig.Defaults`)
- Test: `test/DCCRailway.Web.Test/Panels/PanelViewTests.cs`, `PieceLookTests.cs`, `BlockEdgesTests.cs`; the Service test that pins display defaults

**Interfaces:**
- Produces:
  - `DisplayConfig.Defaults.OccupiedColor = "#F2B230"`.
  - `TrackLook` gains `bool Faint` — true for hidden track and for a straight with `Style = "tunnel"`; `Dashed` becomes true for both.
  - `BlockEdges.Of(TrackTopology t, RailwayConfig c, string panel) -> IReadOnlyDictionary<int, IReadOnlySet<int>>`: for each piece, the leg directions where it joins a piece in a different block and at least one of the two blocks has a sensor. Each joint is listed once, on the piece with the lower index (or the only one on this panel).

Drawing rules:
- Faint track: legs at opacity 0.55, dashed `7 5`. The tunnel keeps its portals, drawn at full opacity.
- A tick: a line across the leg's end, 14 units long, `--dcc-text` colour, width 2, class `dcc-panel-tick`.
- A train tag on faint track is drawn at opacity 0.5, and the block's label ends `, in a tunnel` (tunnel) or `, on hidden track` (hidden).
- An occupied block with no `occupiedColor` of its own shows amber.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void Hidden_track_is_dashed_and_faint() // legs: stroke-dasharray "7 5", opacity 0.55
[Test] public void A_tunnel_is_dashed_and_faint_with_portals()
[Test] public void A_train_in_a_tunnel_is_faded_and_says_so() // tag group opacity 0.5; aria-label "Block A, occupied, train 4472, in a tunnel"
[Test] public void An_occupied_block_glows_amber_by_default() // glow stroke #F2B230
[Test] public void A_tick_marks_where_two_detected_blocks_meet() // BlockEdgesTests: A and B both with a sensor, joined → one entry
[Test] public void No_tick_between_blocks_without_sensors() // RF1
[Test] public void No_tick_inside_one_block()
```
and update the display-defaults test to `#F2B230`.

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "PanelViewTests|PieceLookTests|BlockEdgesTests" < /dev/null`
Expected: build fails on `BlockEdges`; then the drawing tests fail.

- [ ] **Step 3: Implement.** Update the comment in `PanelTrackStyle.razor` ("dashed track means hidden track only") to say hidden track and tunnels.

- [ ] **Step 4: Run the unit suites**

Run: `./scripts/test.sh < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit** `panels: hidden track and tunnels faint, amber for occupied, detector ticks`

---

### Task 6: Tap a train to drive it

**Files:**
- Create: `src/DCCRailway.Web/Panels/TrainTags.cs`
- Modify: `src/DCCRailway.Web/Components/Panels/PanelTrack.razor`, `PanelView.razor`, `PanelDeck.razor`, `src/DCCRailway.Web/Components/Throttle/ThrottlePanel.razor`, `src/DCCRailway.Web/Pages/RunTrains.razor`
- Test: `test/DCCRailway.Web.Test/Panels/TrainTagsTests.cs`, `PanelViewTests.cs`, `test/DCCRailway.Web.Test/Throttle/RunTrainsPageTests.cs`, `ThrottlePanelTests.cs`

**Interfaces:**
- Produces:
  - `TrainTags.Loco(RailwayConfig c, string tag) -> string?`: a loco whose id is the tag; else the first loco of a train whose id is the tag; else null. Exact, case-sensitive, as ids are.
  - `PanelView` and `PanelDeck`: `[Parameter] public EventCallback<string> OnTrain { get; set; }` — a train tag was tapped: its loco's id.
  - `ThrottlePanel`: `public Task DriveAsync(string loco)` — releases the loco it holds (as "Change loco" does) and takes this one (as picking it does). Does nothing when it already holds it.

Rules:
- A tag that resolves to a loco is a button (`role="button"`, `tabindex="0"`, Enter or Space taps it), with a transparent 44-unit-high hit rect over it; its label is `Drive {loco}`. A tag that doesn't is not a button, and its label says `train {tag}, no loco to drive` (**RF3**).
- On Run trains a tap drives the loco on throttle 1 (`Slot="run-1"`), and the throttle scrolls into view on a narrow screen.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void A_tag_that_is_a_loco_id_drives_that_loco()
[Test] public void A_tag_that_is_a_train_id_drives_its_first_loco()
[Test] public void A_tag_that_names_nothing_drives_nothing() // RF3
[Test] public void A_tag_for_a_loco_is_a_button() // PanelViewTests: role button, aria-label "Drive 4472"
[Test] public void A_tag_for_nothing_is_not_a_button() // RF3: no role button; label contains "no loco to drive"
[Test] public async Task Tapping_a_train_puts_it_on_the_first_throttle() // RunTrainsPageTests: throttle 1's heading shows the loco
[Test] public async Task Drive_releases_the_held_loco_first() // ThrottlePanelTests: calls ReleaseAsync then TakeAsync
```

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "TrainTagsTests|PanelViewTests|RunTrainsPageTests|ThrottlePanelTests" < /dev/null`
Expected: build fails on `TrainTags`.

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run the Web suite**

Run: `dotnet test test/DCCRailway.Web.Test < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit** `run trains: tap a train to drive it`

---

### Task 7: The Run trains grid

**Files:**
- Modify: `src/DCCRailway.Web/Pages/RunTrains.razor`, `src/DCCRailway.Web/Components/Panels/PanelDeck.razor`, `wwwroot/css/fascia.css`
- Test: `test/DCCRailway.Web.Test/Throttle/RunTrainsPageTests.cs`, `test/DCCRailway.Web.E2E/ThrottleTests.cs` (or a new `RunTrainsTests.cs`)

**Interfaces:**
- Consumes: Tasks 2, 4 and 6's deck parameters.
- Produces: CSS classes `dcc-run-grid`, `dcc-run-title`, `dcc-run-plan`, `dcc-run-throttle`, `dcc-run-moving`, `dcc-run-legend`.

Layout (from `Main.dc.html`):
- `.dcc-run-grid`: `display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr) 380px; gap: 18px; align-items: stretch; padding: 18px 20px 24px`. The Run trains page drops `.dcc-page`'s max width.
- Row 1, across all columns: `<h1 class="dcc-run-title">Run trains: {panel name}</h1>` ("Run trains: all panels" for the grid of panels), and the panel tabs.
- Row 2: the plan (`.dcc-run-plan`, a card: `--dcc-panel` fill, 1 px `--dcc-line` border, `--dcc-radius-big`, `--dcc-shadow`) in columns 1–2; throttle 1 (`.dcc-run-throttle`) in column 3, the same card. Both stretch, so their bottoms line up.
- Under the plan, inside its card, `.dcc-run-legend`: "Occupied: a detector sees a train" (an amber bar), "Dashed: hidden track or in a tunnel", the path sentence (Task 4), and the numbers toggle (Task 2).
- Row 3: Trains moving (`.dcc-run-moving`, a card) in columns 1–2; throttle 2 in column 3.
- Panel tabs and the deck's buttons: 44 px tall; pressed is `--dcc-soft` fill and a 2 px `--dcc-accent` border.
- `@media (max-width: 1099px)`: one column, every item `grid-column: auto`.
- Full screen still works as today (the plan card fills the screen).

- [ ] **Step 1: Write the failing tests**

```csharp
// RunTrainsPageTests
[Test] public void The_page_is_a_grid_with_the_plan_beside_the_first_throttle() // .dcc-run-grid > .dcc-run-plan + .dcc-run-throttle; h1 "Run trains: Main"
[Test] public void The_title_names_all_panels_on_the_grid_of_panels()

// E2E, the demo layout, at 1400 × 900
[Test] public async Task The_throttle_lines_up_with_the_plan() // RF5: bounding boxes' bottoms within 1 px
[Test] public async Task Below_1100_px_it_is_one_column() // RF5: at 1099 wide, plan and throttle have the same x; document scrollWidth <= 1099
```

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter RunTrainsPageTests < /dev/null`
Expected: FAIL, no `.dcc-run-grid`.

- [ ] **Step 3: Implement** the markup and CSS.

- [ ] **Step 4: Run the Web suite and the browser tests**

Run: `dotnet test test/DCCRailway.Web.Test < /dev/null && ./scripts/test.sh --e2e < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit** `run trains: the grid page`

---

### Task 8: The throttle: dial, direction and keys

**Files:**
- Create: `src/DCCRailway.Web/Components/Throttle/SpeedDial.razor`
- Modify: `Components/Throttle/SimpleCab.razor`, `Direction.razor`, `FunctionButtons.razor`, `ThrottlePanel.razor` (header), `wwwroot/css/fascia.css`
- Test: `test/DCCRailway.Web.Test/Throttle/ThrottleControlsTests.cs`, `CabTests.cs`

**Interfaces:**
- Produces:
  - `SpeedDial`: `[Parameter] int? Speed`, `[Parameter] int Max = 126`. An SVG 200 × 200: track circle r 80, width 16, `stroke-dasharray="376.99 502.65"`, rotated 135°, in `--dcc-panel-2`; value arc on top in `--dcc-accent` with dash `{376.99 × speed / max:0.##} 502.65`. In the middle the speed (64 px, Barlow Semi Condensed, tabular numbers) and `of 126`. Not known: `–` and `not known`. `aria-hidden="true"`: the slider carries the value for screen readers.
  - `Direction`: `[Parameter] bool ShowStop` (default false). With it, the group is three equal buttons Reverse, Stop, Forward, in that order; Stop is `dcc-throttle-stop` with the `--dcc-stop` fill and white text and sends `StopAsync`.
  - The throttle header: the loco's name (h2) and a chip with the direction in words, `Forward`, `Reverse` or `Stopped` (speed 0), `dcc-direction-chip`, `--dcc-soft` fill, capitals by CSS.

Simple cab, top to bottom: dial, Speed slider (the existing `SpeedLever`, its visible label "Speed"), the Direction group with Stop, the "Functions" heading (13 px, capitals, muted) and the keys in a three-column grid, then the note `A lamp means on or off. A ring means hold: it sounds only while held.` The Diesel cab keeps its notch lever and reverser and gets the same Stop-in-the-group and keys.

Function keys:
- A toggle key shows a lamp (a 10 px dot: accent when on, `--dcc-line` when off) and its state `on`, `off` or `not known`.
- A hold key (momentary) shows a ring icon and `hold`; it reads `sounding` while pressed. Pointer: down sends on, up, leave or cancel sends off (as today). Keyboard: Enter or Space down sends on, up sends off; the click that follows a key press sends nothing.
- State words are shown in capitals by CSS (`text-transform: uppercase`), so the text stays `on`, `hold`.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public void The_dial_draws_the_speed_as_an_arc() // Speed 63 of 126 → value dasharray "188.5 502.65"; text "63", "of 126"
[Test] public void The_dial_says_not_known() // Speed null → "–", "not known"
[Test] public void Stop_sits_between_reverse_and_forward() // button texts in order: Reverse, Stop, Forward
[Test] public void The_header_says_the_direction() // speed 40 forward → "Forward"; speed 0 → "Stopped"
[Test] public void A_toggle_key_has_a_lamp_and_says_on_or_off()
[Test] public void A_hold_key_has_a_ring_and_says_hold()
[Test] public async Task A_hold_key_says_sounding_while_pressed() // pointerdown → "sounding" and Set(n, true); pointerup → "hold" and Set(n, false)
[Test] public async Task A_hold_key_held_from_the_keyboard_sounds_until_released() // keydown " " → on; keyup → off; the click after sends nothing
```

The existing momentary keyboard test (click sends on then off) is replaced by the last one.

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "ThrottleControlsTests|CabTests" < /dev/null`
Expected: build fails on `SpeedDial`.

- [ ] **Step 3: Implement.**

- [ ] **Step 4: Run the Web suite**

Run: `dotnet test test/DCCRailway.Web.Test < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit** `throttle: speed dial, Reverse Stop Forward, toggle and hold keys`

---

### Task 9: The phone throttle, its style picker, reduced motion, docs

**Files:**
- Create: `src/DCCRailway.Web/Components/StylePicker.razor`
- Modify: `src/DCCRailway.Web/Components/Throttle/ThrottlePanel.razor` (Emergency stop), `src/DCCRailway.Throttle.Wasm/Pages/Drive.razor`, `wwwroot/css/fascia.css`, `README.md`, `docs/superpowers/STATUS.md`
- Test: `test/DCCRailway.Web.Test/Throttle/ThrottlePanelTests.cs`, `StylePickerTests.cs`, `ThemeTests.cs`, `test/DCCRailway.Web.E2E/ThrottleAppTests.cs`

**Interfaces:**
- Consumes: step 1's `StyleChoice` (`Id`, `UseAsync`, `Changed`), `Styles.BuiltIn`, `Styles.Find`.
- Produces:
  - `ThrottlePanel`: `[Parameter] public bool Emergency { get; set; }` — shows the Emergency stop button. `Throttle.razor` and `Drive.razor` (the phone slot) set it; Run trains doesn't.
  - `StylePicker`: a `<label>Style <select class="dcc-style-pick">` listing the built-in styles then the layout's own, the current one selected; a change calls `StyleChoice.UseAsync`.

Rules:
- Emergency stop: a full-width button at the bottom of the throttle, 64 px tall, `--dcc-stop` fill, white 19 px bold text `Emergency stop`, under it the muted line `Stops every train.` It calls `EmergencyStopAllAsync(false)` as Stop all does, and is usable while the link is down, as Stop all is.
- The throttle app shows the `StylePicker` under the throttle; the full app keeps Appearance in Settings and has no picker on its throttle page.
- Reduced motion: `@media (prefers-reduced-motion: reduce)` turns off every animation and transition in `fascia.css` (`.dcc-panel-changing`, pulses, the lever) with `animation: none; transition: none`.
- README: the Run trains section says what a tap on track, a turnout number, a train and a route does; the throttle section names the dial, Reverse / Stop / Forward, toggle and hold keys, and the phone's Emergency stop.
- STATUS.md: step 2 done; step 3 (the Status board) next. "Not in this step" items listed as later work.

- [ ] **Step 1: Write the failing tests**

```csharp
[Test] public async Task The_phone_throttle_has_an_emergency_stop() // Emergency=true: button "Emergency stop" → EmergencyStopAllAsync(false)
[Test] public async Task Emergency_stop_works_with_the_link_down()
[Test] public void Run_trains_throttles_have_no_emergency_stop()
[Test] public async Task The_picker_lists_built_in_then_own_styles_and_uses_the_pick() // StylePickerTests: "transit" → StyleChoice.Id == "transit", FakeDeviceStore["dcc.style"]
[Test] public void Reduced_motion_turns_off_animation() // ThemeTests: fascia.css has a prefers-reduced-motion block with animation: none
// E2E ThrottleAppTests
[Test] public async Task The_throttle_app_can_change_its_style() // pick Transit → --dcc-accent is #0B7480 on the page
```

- [ ] **Step 2: Run them and watch them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter "ThrottlePanelTests|StylePickerTests|ThemeTests" < /dev/null`
Expected: build fails on `StylePicker`.

- [ ] **Step 3: Implement**, then the README and STATUS.md.

- [ ] **Step 4: Run everything**

Run: `./scripts/test.sh < /dev/null && ./scripts/test.sh --e2e < /dev/null`
Expected: all pass.

- [ ] **Step 5: Commit** `throttle app: emergency stop and a style picker; reduced motion; README and status`
