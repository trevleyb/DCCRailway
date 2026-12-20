# Web Phase 5B: Routes from the plan (screens) Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Trace a route on a panel (tap where it starts, tap where it ends), mark a set route along its track, show a route's clashes and what setting it would do, and suggest routes from the plan.

**Architecture:** The web reads the topology from its snapshot's config through 5A's shared `TrackTopology` (cached per config). `RouteMarks` works out which legs of which pieces a set route runs over; `PanelTrack` draws them. `PanelView` gains a pick mode (a tap reports the piece) and a traced-path preview. The route page gains "Trace on a panel", "Clashes" and "Setting it would"; a new page `/routes/suggest` lists suggestions to add.

**Tech Stack:** Blazor WASM, Radzen, bUnit, NUnit 4, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md` Phase 5 front end: "trace a route on a panel (tap start, tap end); the route highlighted with the white centre line when set; clashes; rehearse; route buttons on panels; 'suggest routes from the plan'". Builds on 5A (`TrackTopology`, `Trace`, `Suggest`, `RouteClashes`, `RouteRehearsal`).

## Global Constraints

- Every tap target at least 44 px; no sideways scroll at 390 px; words, never colour alone, carry state.
- The route mark is drawn in `display.routeColor` (default white) as a centre line, or a fill when `routeStyle` is `fill`, as 4B does for turnouts.
- The rehearsal on the route page is worked out in the browser from the snapshot (the same `RouteRehearsal` the server answers with), so it is live; the API's `?rehearse=true` stays for other clients.
- Ids are one space across locos, turnouts, lights, sensors, blocks, signals and routes.
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`. Commit trailer `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **A set route on a panel that shows only part of it, or none.** Only the pieces it runs over are marked; a panel without its turnouts marks nothing. Test: `A_route_not_on_this_panel_marks_nothing` (Task 1).
2. **Tracing on a panel whose start or end is tapped twice, or tapped on scenery.** A second tap on the start clears it; scenery is not offered. Test: `Tapping_the_start_again_starts_over` (Task 3).
3. **Using a traced way on a route that already has steps.** The steps are replaced, as one change the person can undo with Cancel; From and To are filled only when blank. Test: `Use_this_way_replaces_the_steps_and_fills_blank_ends` (Task 3).
4. **A suggestion whose made-up id is taken by another kind** (a block "A-to-D"). The id gets a number. Test: `A_suggested_id_never_takes_one_in_use` (Task 5).
5. **The link down while on the suggest page.** "Add" says why it cannot, as every form does. Test: `Adding_needs_the_link` (Task 5).

---

### Task 1: Topology in the web, and the marks of set routes

**Files:**
- Modify: `src/DCCRailway.Api/Service/Topology/TrackTopology.cs` (`Of(IReadOnlyList<PanelConfig> panels)`; `Of(RailwayConfig)` calls it)
- Create: `src/DCCRailway.Web/Panels/Topologies.cs` (`static TrackTopology For(ConfigSnapshot c)`, cached per snapshot config object)
- Create: `src/DCCRailway.Web/Panels/RouteMarks.cs`
- Test: `test/DCCRailway.Web.Test/Panels/RouteMarksTests.cs`

**Interfaces:**
- Produces: `static IReadOnlyDictionary<TrackPlace, IReadOnlySet<int>> RouteMarks.Of(TrackTopology t, IReadOnlyList<RouteConfig> routes, IReadOnlyCollection<string> active)`; `static IReadOnlySet<int> RouteMarks.LegsOf(RailwaySnapshot s, string panel, int piece)` (cached per config and set of active routes).
- Rule: for each active route, each turnout piece naming one of its turnouts is marked on its toe and its set leg (through for normal, diverging for thrown). From each marked leg, walk out along plain track: reaching a turnout piece of the same route, mark the whole walk; reaching anything else (an end, a buffer, another turnout), mark the walk up to the first change of block.

- [ ] **Step 1:** Tests: `A_set_route_marks_its_turnouts_set_legs`, `Track_between_two_turnouts_of_the_route_is_marked`, `Track_beyond_the_route_is_marked_to_the_block_change`, `A_route_not_on_this_panel_marks_nothing`, `An_inactive_route_marks_nothing`. Run: `dotnet test test/DCCRailway.Web.Test --filter RouteMarksTests` — Expected: build fails.
- [ ] **Step 2:** Implement. Expected: pass.
- [ ] **Step 3:** Commit `web: which track a set route runs over`.

### Task 2: The panel draws route marks and offers a pick mode

**Files:**
- Modify: `src/DCCRailway.Web/Components/Panels/PanelView.razor` (`PanelId` passed to track; `OnPiece`, `Traced`), `PanelTrack.razor` (draws `RouteMarks.LegsOf` on every track piece, watches routes; pick mode; traced legs)
- Test: `test/DCCRailway.Web.Test/Panels/PanelRouteMarkTests.cs`

**Interfaces:**
- Produces: `PanelView` parameters `EventCallback<int> OnPiece` (when set, a tap on any track piece reports its index and does nothing else; the piece is a button named "Pick {what it is}") and `IReadOnlyDictionary<int, IReadOnlySet<int>>? Traced` (legs drawn as `line.dcc-panel-trace`).
- The route mark keeps 4B's `line.dcc-panel-route` (centre line) or the fill.

- [ ] **Step 1:** Tests: `A_set_route_is_marked_along_its_plain_track` (demo-like layout, route active, plain pieces between the turnouts carry `line.dcc-panel-route`), `The_mark_goes_when_the_route_is_unset`, `In_pick_mode_a_tap_reports_the_piece_and_throws_nothing`, `Traced_legs_are_drawn`. Expected: fail.
- [ ] **Step 2:** Implement. Expected: pass; the existing panel tests still pass.
- [ ] **Step 3:** Commit `web: a set route marked along its track; a pick mode for the panel`.

### Task 3: Trace on a panel (route page)

**Files:**
- Create: `src/DCCRailway.Web/Editing/RouteTrace.razor`
- Modify: `src/DCCRailway.Web/Pages/RouteItem.razor` (the section, above the steps)
- Test: `test/DCCRailway.Web.Test/RouteTraceTests.cs`

**Interfaces:**
- `RouteTrace` parameters: `RouteConfig Item`, `EventCallback<RouteConfig> ItemChanged`.
- Section "Trace on a panel": "Panel" select (panels in `PanelList.Ordered` order; none → "No panels to trace on"); the panel drawn with `OnPiece`; a status line "Tap where the route starts." → "Starts at {what}. Tap where it ends." → "{n} ways found" / "No way joins these two."; each way a radio "Way {k}: t1 normal, t2 thrown (passes A, B)" with its problems under it; the chosen way previewed with `Traced`; buttons "Use this way" and "Start again".
- "Use this way" sets `Turnouts` to the way's, and `From` / `To` to the first and last blocks when they are blank.

- [ ] **Step 1:** Tests: `Two_taps_find_the_ways`, `Tapping_the_start_again_starts_over`, `No_way_says_so`, `Use_this_way_replaces_the_steps_and_fills_blank_ends`, `A_way_with_a_problem_says_so`. Expected: fail.
- [ ] **Step 2:** Implement. Expected: pass.
- [ ] **Step 3:** Commit `web: trace a route on a panel`.

### Task 4: Clashes and what setting it would do (route page)

**Files:**
- Create: `src/DCCRailway.Web/Editing/RouteRehearse.razor`
- Modify: `src/DCCRailway.Web/Pages/RouteItem.razor`
- Test: `test/DCCRailway.Web.Test/RouteRehearseTests.cs`

**Interfaces:**
- `RouteRehearse` parameter `RouteConfig Item` (the form as typed); it watches turnouts and routes.
- "Setting it would": "move t2 (normal → thrown)", "move t1 (not known → thrown)", "leave t1 as it is (normal)", "unset A-to-B (needs t2 the other way)"; with no turnouts "Add steps to see what setting it would do."
- "Clashes": each other route needing a turnout the other way, as a link to its page, with the turnouts: "A-to-B: t2"; none → "No other route needs these turnouts the other way."

- [ ] **Step 1:** Tests: `It_says_what_would_move_and_stay`, `A_turnout_not_known_would_move`, `It_says_which_set_route_it_would_unset`, `Clashes_list_the_other_routes`, `It_follows_the_typing`, `It_follows_the_turnouts_live`. Expected: fail.
- [ ] **Step 2:** Implement. Expected: pass.
- [ ] **Step 3:** Commit `web: a route's clashes, and what setting it would do`.

### Task 5: Suggest routes from the plan; end to end

**Files:**
- Create: `src/DCCRailway.Web/Pages/RouteSuggest.razor` (`/routes/suggest`), `src/DCCRailway.Web/Panels/RouteIds.cs`
- Modify: `src/DCCRailway.Web/Pages/Routes.razor` (link "Suggest routes from the plan"), README
- Test: `test/DCCRailway.Web.Test/RouteSuggestTests.cs`, `test/DCCRailway.Web.E2E/RoutesFromPlanTests.cs`

**Interfaces:**
- `static string RouteIds.For(ConfigSnapshot c, string? from, string? to)`: `"{from}-to-{to}"` (or `"route"` without both), then `-2`, `-3`… until no loco, turnout, light, sensor, block, signal or route has it.
- The page lists `Topologies.For(c).Suggest(c.Routes)` by panel: "{from} to {to}" (or "From {panel} {col},{row}"), the turnouts, a "Show" button that draws the panel with the way traced, and "Add this route" (one `ConfigEdit.Add` of `RouteConfig(id, turnouts) { From, To, Name = "{from} to {to}" }`), then the suggestion goes (the route now sets the same). "Add all" adds every one in one batch. Reasons as forms give them: "Saving", "Not connected to the server". None → "Nothing to suggest: every way through a turnout already has a route."

- [ ] **Step 1:** Tests: `It_lists_what_the_plan_suggests`, `Adding_one_adds_a_route_and_it_goes`, `Add_all_adds_them_in_one_edit`, `A_suggested_id_never_takes_one_in_use`, `Adding_needs_the_link`. Expected: fail.
- [ ] **Step 2:** Implement. Expected: pass.
- [ ] **Step 3:** E2E `RoutesFromPlanTests`: on the demo, add a route by tracing A to D on Main line and save; set it from the Routes page and see the main line marked on Run trains; the suggest page offers A to D? (no: now taken) and adds A to C's alternative; the route page at phone width. README sections. Run `scripts/test.sh` and the new e2e. Commit `web: suggest routes from the plan; Phase 5B end to end`.
