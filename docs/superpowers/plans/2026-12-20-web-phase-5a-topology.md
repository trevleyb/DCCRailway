# Web Phase 5A: Topology, rehearsal and clashes (back end of "Routes from the plan") Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Work out how the track joins from the panels, trace a path between two track pieces as a route's turnouts, suggest routes from the plan, find routes that clash, and rehearse a route without moving anything.

**Architecture:** Everything that reads only config or a snapshot lives in the shared `DCCRailway.Api` library (framework only, so the browser loads it): the track legs move there from the web, and a new `Topology` (joins, trace, suggest) and `RouteClashes` / `RouteRehearsal` sit beside them. The server adds `POST /api/routes/{id}/set?rehearse=true`, which answers from the live snapshot and moves nothing; the client gains `RehearseRouteAsync`. Phase 5B builds the screens on these.

**Tech Stack:** .NET 11, ASP.NET Core minimal APIs, NUnit 4, the existing `DCCRailway.Api.Test`, `DCCRailway.Server.Test` and `DCCRailway.Web.Test` projects.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`, Phase 5 and the back-end table:
- "Route rehearsal: `POST /api/routes/{id}/set?rehearse=true` returns what would move and what it clashes with"
- "Route clash check in the checker: routes that need the same turnout in different positions | Clash list"
- "Topology from panels: joins between track, turnouts and blocks, worked out from the drawings and the links between panels | Trace a route; propose what a signal protects"

## Global Constraints

- `DCCRailway.Api` references only the framework (`DependencyTests.Api_references_only_the_framework` must keep passing).
- Directions are 0 north, clockwise to 7 north-west; a leg towards `d` in cell (col,row) meets the cell one step that way, whose piece must have a leg towards `(d+4)%8`.
- A turnout's legs: its `Straight` leg is the toe; toe↔`Through` needs the turnout `normal`, toe↔`Diverging` needs it `thrown`; `Through`↔`Diverging` is never a path. An `End` leg (a terminator's buffer) joins nothing.
- Positions are written `normal` / `thrown`, as `RouteTurnout` has them.
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`. Commit trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.
- The words people read are plain: "would move", "would unset", "not known".

## Review Focus

1. **The same turnout drawn on two panels** (the whole-layout drawing and a detail panel). Paths never jump between them except by links, and suggestions found on both are offered once. Test: `Suggestions_found_on_two_panels_are_offered_once` (Task 4).
2. **A path that passes the same turnout twice in different positions** (a reversing loop). It is not offered. Test: `A_path_needing_one_turnout_both_ways_is_not_offered` (Task 3).
3. **A turnout piece that names no turnout.** A path through it is offered with a problem saying so, never silently without the turnout. Test: `A_path_through_an_unnamed_turnout_says_so` (Task 3).
4. **Rehearsing while the link to a turnout is down or its position is not known.** It "would move" (from not known); nothing is sent. Test: `Rehearsal_counts_a_turnout_not_known_as_moving` (Task 5) and `Rehearse_answers_and_sends_nothing` (Task 5).
5. **Links that do not pair** (a link with no link back, or two links back). No join is made and nothing throws. Test: `A_link_with_no_link_back_joins_nothing` (Task 2).

---

### Task 1: Track legs in the shared library

**Files:**
- Create: `src/DCCRailway.Api/Service/Topology/TrackLegs.cs`
- Modify: `src/DCCRailway.Web/Panels/PanelGeometry.cs` (keep `Cell`, `Centre`, `Point`, `Box`; `IsTrack`, `IsTurnout`, `Legs`, `Steps` forward to `TrackLegs`), users of `Leg`/`LegKind` gain `using DCCRailway.Service.Topology;`
- Test: `test/DCCRailway.Api.Test/TrackLegsTests.cs`

**Interfaces:**
- Produces: namespace `DCCRailway.Service.Topology`: `enum LegKind { Straight, End, Through, Diverging }`, `record Leg(int Direction, LegKind Kind)`, `static class TrackLegs { bool IsTrack(PieceConfig); bool IsTurnout(PieceConfig); IReadOnlyList<Leg> Legs(PieceConfig); int Steps(PieceConfig) }` with the patterns now in PanelGeometry, unchanged.

- [ ] **Step 1:** `TrackLegsTests`: the same cases as `PanelGeometryTests`' leg tests (straight, terminator, corner, left, right, angled right) against `TrackLegs.Legs`; plus `TrackLegs` is in the Api assembly. Run: `dotnet test test/DCCRailway.Api.Test --filter TrackLegsTests` — Expected: build fails, no `TrackLegs`.
- [ ] **Step 2:** Move the code; PanelGeometry forwards. Run the Api filter and `dotnet test test/DCCRailway.Web.Test` — Expected: all pass (the web's geometry tests unchanged).
- [ ] **Step 3:** Commit `api: track legs in the shared library`.

### Task 2: Joins

**Files:**
- Create: `src/DCCRailway.Api/Service/Topology/TrackTopology.cs`
- Test: `test/DCCRailway.Api.Test/TopologyTests.cs` (a small builder for panels from pieces)

**Interfaces:**
- Produces:
  - `record TrackPlace(string Panel, int Piece)` — a track piece by panel id and its index in the panel's list.
  - `record TrackEnd(TrackPlace Place, int Direction)`.
  - `sealed class TrackTopology { static TrackTopology Of(RailwayConfig c); TrackEnd? JoinedTo(TrackEnd end); IReadOnlyList<TrackEnd> LooseEnds { get; }; IReadOnlyList<TrackEnd> Buffers { get; }; IReadOnlyList<string> Problems { get; } }`
- Rules:
  - Within a panel: an end joins the end of the track piece in the next cell with the opposite leg. With several such pieces in that cell, the first in list order; a problem names the cell.
  - `End` legs join nothing and are listed in `Buffers`.
  - Across panels: a loose end whose next cell holds a `link` piece to panel B joins a loose end of B whose next cell holds a link back to this panel. The k-th such end of A (by row, then column) pairs with the k-th of B. Unequal counts join none of them and give a problem "panels 'A' and 'B' have 2 and 1 links to each other".
  - `LooseEnds`: legs with no join that are not buffers (including ends at a link with no pair).

- [ ] **Step 1:** Tests: `Two_straights_side_by_side_join`, `A_diagonal_joins_through_the_corner`, `Legs_that_do_not_face_each_other_do_not_join`, `A_terminator_is_a_buffer`, `Linked_panels_join_at_their_links`, `A_link_with_no_link_back_joins_nothing`, `Two_pieces_in_one_cell_join_the_first_and_say_so`. Run: `dotnet test test/DCCRailway.Api.Test --filter TopologyTests` — Expected: build fails.
- [ ] **Step 2:** Implement. Expected: pass.
- [ ] **Step 3:** Commit `api: how the track joins, from the panels`.

### Task 3: Trace

**Files:**
- Modify: `src/DCCRailway.Api/Service/Topology/TrackTopology.cs`
- Test: `test/DCCRailway.Api.Test/TraceTests.cs`

**Interfaces:**
- Produces:
  - `record TraceStep(TrackPlace Place, int? From, int? To)` — the leg entered by and left by (null at the start and the end).
  - `record TracedPath(IReadOnlyList<TraceStep> Steps, IReadOnlyList<RouteTurnout> Turnouts, IReadOnlyList<string> Blocks, IReadOnlyList<string> Problems)` — turnouts in travel order, each once; blocks in travel order, each once.
  - `IReadOnlyList<TracedPath> Trace(TrackPlace from, TrackPlace to, int most = 4)` — the shortest paths first (by pieces passed), at most `most`, each simple (no piece twice).
- Rules: a path leaves the start by any leg and may enter the end by any leg. A turnout entered at its toe leaves by through (normal) or diverging (thrown); entered by either, it leaves by the toe. A path that needs one turnout both ways is dropped. A turnout piece that names no turnout adds the problem "passes a turnout piece with no turnout (panel 'p', piece n)". The start equal to the end gives one path of one step.

- [ ] **Step 1:** Tests: `A_straight_run_needs_no_turnouts`, `Through_a_turnout_from_its_toe_sets_it`, `Into_a_turnout_from_its_diverging_leg_sets_it_thrown`, `Through_to_diverging_is_never_a_path`, `The_shortest_path_comes_first`, `A_path_needing_one_turnout_both_ways_is_not_offered`, `A_path_through_an_unnamed_turnout_says_so`, `Blocks_are_listed_in_travel_order_once`, `No_path_gives_none`, `A_path_crosses_linked_panels`. Run filter — Expected: build fails.
- [ ] **Step 2:** Implement as a breadth-first search over (piece, entered-by leg), keeping each path's turnout positions. Expected: pass.
- [ ] **Step 3:** Commit `api: trace a path between two track pieces`.

### Task 4: Suggest routes from the plan

**Files:**
- Modify: `src/DCCRailway.Api/Service/Topology/TrackTopology.cs`
- Test: `test/DCCRailway.Api.Test/SuggestTests.cs`

**Interfaces:**
- Produces: `record RouteSuggestion(TrackPlace From, TrackPlace To, TracedPath Path, string? FromName, string? ToName)`; `IReadOnlyList<RouteSuggestion> Suggest(IReadOnlyList<RouteConfig> existing)`.
- Rules: the ends are the pieces with a buffer or a loose end, on each panel. For every pair of ends, the shortest traced path that passes at least one turnout and has no problems. A path's key is its set of (turnout, position); one key is offered once (the first panel in id order wins), and a key equal to an existing route's is not offered. The names are the end pieces' block ids, else null. Ordered by panel, then the from end (row, column), then the to end.

- [ ] **Step 1:** Tests: `A_ladder_of_three_suggests_a_route_to_each_siding` (a toe-first ladder feeding three buffers gives three suggestions with the right positions), `A_route_already_defined_is_not_suggested`, `Suggestions_found_on_two_panels_are_offered_once`, `Plain_track_with_no_turnout_suggests_nothing`, `Names_come_from_the_end_blocks`. Run filter — Expected: build fails.
- [ ] **Step 2:** Implement. Expected: pass.
- [ ] **Step 3:** Commit `api: suggest routes from the plan`.

### Task 5: Clashes and rehearsal

**Files:**
- Create: `src/DCCRailway.Api/Service/Routes/RouteClashes.cs`, `src/DCCRailway.Api/Service/Routes/RouteRehearsal.cs`
- Modify: `src/DCCRailway.Server/Endpoints/CommandEndpoints.cs` (`RouteSet` reads `rehearse`), `src/DCCRailway.Client/RailwayApiClient.cs` (`RehearseRouteAsync`), `docs` / README route API text
- Test: `test/DCCRailway.Api.Test/RouteClashTests.cs`, `test/DCCRailway.Server.Test/RouteRehearsalTests.cs`

**Interfaces:**
- Produces:
  - `record RouteClash(string Route, IReadOnlyList<string> Turnouts)` — another route and the turnouts it needs the other way.
  - `static class RouteClashes { IReadOnlyList<RouteClash> With(RouteConfig route, IEnumerable<RouteConfig> others); IReadOnlyDictionary<string, IReadOnlyList<RouteClash>> Of(IReadOnlyList<RouteConfig> routes) }`.
  - `record RehearsedTurnout(string Turnout, DCCTurnoutState? Now, DCCTurnoutState To)` — `Now` null when not known.
  - `record RouteRehearsal(string Route, IReadOnlyList<RehearsedTurnout> Moves, IReadOnlyList<RehearsedTurnout> Stays, IReadOnlyList<RouteClash> Unsets)` — `Unsets`: routes now set or setting that it clashes with.
  - `static RouteRehearsal RouteRehearsal.Of(RailwaySnapshot s, string routeId)` (throws `KeyNotFoundException` for an unknown route).
  - `POST /api/routes/{id}/set?rehearse=true` → 200 `RouteRehearsal`; unknown route 404 as today; sends nothing.
  - `Task<RouteRehearsal> RailwayApiClient.RehearseRouteAsync(string route, CancellationToken ct)`.
- The checker does not warn about clashes: a ladder's routes all clash by design (twelve routes give sixty-six pairs on every edit). The clash list is offered where routes are shown (5B).

- [ ] **Step 1:** Tests: `Routes_needing_a_turnout_both_ways_clash`, `Routes_sharing_a_turnout_the_same_way_do_not_clash`, `Rehearsal_lists_what_would_move_and_what_stays`, `Rehearsal_counts_a_turnout_not_known_as_moving`, `Rehearsal_lists_set_routes_it_would_unset`; server: `Rehearse_answers_and_sends_nothing` (turnout commands and events unchanged), `Rehearse_an_unknown_route_is_404`, `Rehearse_through_the_client`. Run the filters — Expected: build fails.
- [ ] **Step 2:** Implement. Expected: pass; then `scripts/test.sh` exit 0.
- [ ] **Step 3:** README: the route API gains rehearse. Commit `server: rehearse a route without moving anything; route clashes`.
