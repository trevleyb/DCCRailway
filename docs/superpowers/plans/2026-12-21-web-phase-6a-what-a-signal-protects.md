# Web Phase 6A: What a Signal Protects, from the Plan — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A signal drawn beside the track on a panel gets a proposal, worked out from the plan, of what it protects (the block ahead, the facing turnout and its two blocks, the next signals), shown on the signal's page and filled into its rule-book pattern with one press.

**Architecture:** 5A's `TrackTopology` gains a partial `TrackSignals.cs` that finds where each signal piece stands and which way it faces, and walks the track ahead to a `SignalProtection`. A small `SignalBindings.Fit` in `DCCRailway.Api/Service/Rules` maps a protection onto a rule book's pattern by slot kind and order. The web signal page shows it in a new `Editing/SignalPlan.razor`, compared with what the signal's rules say now. Nothing changes on the server.

**Tech Stack:** .NET 11, DCCRailway.Api (framework only), Blazor WASM RCL, Radzen, NUnit 4, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md` (Phase 6: "Topology proposes what each signal protects")

## Global Constraints

- `DCCRailway.Api` references only the framework (DependencyTests).
- Every state has a word, a letter or a shape; colour is never the only signal.
- Touch targets 44 px; text at least 13 px; no sideways scroll at 390 px wide.
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`, and `< /dev/null` on `dotnet test`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Definitions (decided here)

- **Facing.** A signal piece's direction is `TrackLegs.Steps(piece)` (rotation / 45; 0 = north, clockwise). It governs trains travelling that way: rotation 90 governs eastbound trains. This matches its drawing: the head is at the far end of the post, in the direction of travel.
- **Where it stands.** The track piece in its own cell; else the track piece in the cell to the right of travel (direction `f+2`); else the one to the left (`f+6`). The first of these that has a leg pointing `f` is the signal's piece. A piece is "in a cell" when its `Col`, `Row` equal the cell (as 5A's joins do).
- **What it protects.** The walk starts by leaving the signal's piece through leg `f`; the signal's own piece is the block being left, so put a signal at the end of the block it leaves. Walking forward (5A's `Exits` rules), the first of these decides the kind:
  - a piece with a block: a **block signal**, `Next` = that block;
  - a turnout entered at its toe: a **turnout signal**, `Turnout` = it; `Next` = the first block along its through leg, `Diverging` = the first block along its diverging leg;
  - the track ending (no join, or a buffer): nothing ahead (problem "the track ends before any block").
- **Next signal.** Along each way, after its block is found, the first signal piece that stands on a piece the walk passes and faces the way the walk leaves that piece. The walk stops without one at a turnout entered at its toe ("a turnout before the next signal"), at the track's end, after 1000 pieces, or on reaching a piece twice.
- **Several placements.** A signal drawn on more than one panel uses its first placement in panel-id order (ordinal), then piece order; the problem "drawn on N panels; the first, 'p', is used" is added.

## Review Focus

1. A signal drawn on two panels, or once beside track and once not: the first placement beside track by panel id is used, and the proposal says so.
2. A signal beside a turnout or a corner: it stands there only if that piece has a leg pointing the way it faces; otherwise "the track beside it does not run the way it faces".
3. A loop with no signal facing the walk's way: the walk ends, nothing hangs, and the next signal is "not found".
4. A rule book with no pattern that fits, or a signal system that is not a rule book: the proposal is shown in words and "Use these" is not offered, with the reason.
5. A signal facing the other way on the same track: never taken as the next signal.

---

### Task 1: Where a signal stands and what it protects

**Files:**
- Create: `src/DCCRailway.Api/Service/Topology/TrackSignals.cs` (partial `TrackTopology`)
- Test: `test/DCCRailway.Api.Test/SignalProtectsTests.cs`

**Interfaces:**
- Consumes: `TrackTopology` (`_panels`, `JoinedTo`, `PieceAt`, private `Exits`, `IsBuffer`, `Dx`, `Dy`), `TrackLegs`.
- Produces:
  - `public sealed record SignalPlace(TrackPlace Signal, TrackPlace? Track, int Facing);` — the signal piece, the track piece it stands on (null when none), and its facing.
  - `public sealed record SignalProtection(string SignalId, SignalPlace? Place, string? Next, string? NextSignal, string? Turnout = null, string? Diverging = null, string? DivSignal = null, IReadOnlyList<string>? Problems = null)` with `bool IsTurnout => Turnout is not null`; `Problems` never null when built by `Protects`.
  - `TrackTopology.Placements(string signalId) -> IReadOnlyList<SignalPlace>` (panel-id order, then piece order).
  - `TrackTopology.Protects(string signalId) -> SignalProtection` (`Place` null and problem "not drawn on any panel" when not placed).

- [ ] **Step 1: Write the failing tests** (use `TopologyTests.Panel`, `Layout`, `S` helpers; row 1 is the main line running east)

  - `A_signal_beside_the_track_stands_on_it_and_faces_its_way`: pieces `S(0,1){Block A}`, `S(1,1){Block A}`, `S(2,1){Block B}`, `S(3,1){Block B}`, signal `("signal",1,2){Signal="s1",Rotation=90}` (below the track: right of eastbound travel). `Placements("s1")` is one `SignalPlace(At(4), At(1), 2)`.
  - `A_block_signal_protects_the_next_block_and_finds_the_next_signal`: same, plus `S(4,1){Block C}`, signal `("signal",3,2){Signal="s2",Rotation=90}`, and `("signal",2,0){Signal="w",Rotation=270}` (westbound, above). `Protects("s1")` → `Next == "B"`, `NextSignal == "s2"`, `IsTurnout` false, `Problems` empty. (`w` faces the other way and is not taken.)
  - `A_signal_at_a_facing_turnout_protects_both_ways`: TraceTests' `Junction` shape with blocks: `S(0,1){A}`, left turnout t1 at (1,1), `S(2,1){B}`, corner (2,0) rot 180, `S(3,0){C}`; signal `("signal",0,2){Signal="s1",Rotation=90}`; signals `("signal",2,2){Signal="sb",Rotation=90}`, `("signal",3,1){Signal="sc",Rotation=90}` (left of travel: the cell to its right is empty). → `Turnout "t1"`, `Next "B"`, `Diverging "C"`, `NextSignal "sb"`, `DivSignal "sc"`.
  - `A_signal_in_the_track_cell_stands_there`: signal at (1,1) itself → `Track == At(1)`.
  - `Beside_track_that_runs_the_other_way_it_stands_nowhere`: signal at (1,2) with Rotation 0 (north; the row runs east–west) → `Placements` has `Track == null`; `Protects` problem `"the track beside it does not run the way it faces"`, `Next` null.
  - `Track_that_ends_first_protects_nothing`: `S(0,1){A}`, `S(1,1)` no block, nothing after; signal at (0,2) rot 90 → `Next` null, problem `"the track ends before any block"`.
  - `No_next_signal_on_a_loop_is_not_found`: a 3×3 ring of corners and straights (blocks A on one side, B elsewhere), one signal → `Next "B"`, `NextSignal` null, problem `"no next signal found"`; the test finishes (Timeout 2000 ms).
  - `A_turnout_before_the_next_signal_stops_the_search`: after block B a turnout entered at its toe → `NextSignal` null, problem `"a turnout before the next signal"`.
  - `Drawn_on_two_panels_the_first_by_id_is_used`: panels "b" and "a" each with the signal beside track → `Place.Signal.Panel == "a"`, problem `"drawn on 2 panels; the first, 'a', is used"`.
  - `Not_drawn_is_said`: `Protects("zz")` → `Place` null, problem `"not drawn on any panel"`.

- [ ] **Step 2: Run to watch them fail**

  Run: `dotnet test test/DCCRailway.Api.Test --filter SignalProtectsTests < /dev/null`
  Expected: build error (`Placements`, `Protects`, `SignalProtection` not defined).

- [ ] **Step 3: Implement `TrackSignals.cs`** per the Definitions. The walk for one way is a private `Ahead(TrackPlace from, int exit) -> (string? Block, TrackPlace? BlockAt, int? BlockFrom, string? Problem)` and `NextSignalAfter(TrackPlace at, int? entered) -> (string? Signal, string? Problem)`; signals are looked up by a per-topology dictionary from track place to its signal places, built once on first use. A placement with `Track` null is used only when no placement stands on track.

- [ ] **Step 4: Run the tests**

  Run: `dotnet test test/DCCRailway.Api.Test < /dev/null`
  Expected: all pass, including DependencyTests.

- [ ] **Step 5: Commit** `topology: where a signal stands and what it protects`

### Task 2: Fitting a protection to a rule-book pattern

**Files:**
- Create: `src/DCCRailway.Api/Service/Rules/SignalBindings.cs`
- Test: `test/DCCRailway.Api.Test/SignalBindingsTests.cs`

**Interfaces:**
- Consumes: `SignalProtection` (Task 1); `SignalSystemInfo`, `PatternInfo`, `SlotInfo` (existing).
- Produces: `public static class SignalBindings { public static SignalFit? Fit(SignalSystemInfo book, SignalProtection p); }` and `public sealed record SignalFit(string Pattern, IReadOnlyDictionary<string, string> Rules, string Why)` (`Rules` includes `pattern`; `Why` is empty on success). `Fit` returns null only when `p` has neither `Next` nor `Turnout`.

  A pattern fits when every slot's kind is known and its slots are exactly: for a block signal one `block` and at most one `signal`; for a turnout signal one `turnout`, two `block` and at most two `signal`. The first fitting pattern in book order wins. Slots of a kind fill in order: blocks ← `Next`, `Diverging`; turnout ← `Turnout`; signals ← `NextSignal`, `DivSignal`. A value that is null leaves its slot out. When no pattern fits, the result has an empty `Pattern` and `Rules`, and `Why` = `"no pattern in 'demo' takes a turnout, two blocks and two signals"` (or `"… takes a block and a signal"`); for a book that is not a rule book, `Why` = `"'x' is a signal system, not a rule book"`.

- [ ] **Step 1: Write the failing tests** against a `SignalSystemInfo("demo", true, …, Patterns: [block-signal(next:block, nextSignal:signal), turnout-signal(next:block, turnout:turnout, diverging:block, nextSignal:signal, divSignal:signal)])` (the demo book's slot order):
  - `A_block_signal_fills_block_signal`: `{pattern: block-signal, next: B, nextSignal: s2}`.
  - `A_turnout_signal_fills_turnout_signal_in_slot_order`: `{pattern: turnout-signal, next: B, turnout: t1, diverging: C, nextSignal: sb, divSignal: sc}`.
  - `A_missing_next_signal_leaves_its_slot_out`.
  - `No_fitting_pattern_says_why`: a book with only `block-signal` given a turnout protection → `Pattern == ""`, `Why == "no pattern in 'demo' takes a turnout, two blocks and two signals"`.
  - `A_signal_system_is_not_fitted`: `RuleBook false` → `Why == "'sys' is a signal system, not a rule book"`.
  - `A_slot_of_unknown_kind_never_fits`.

- [ ] **Step 2: Run to watch them fail** — `dotnet test test/DCCRailway.Api.Test --filter SignalBindingsTests < /dev/null`; Expected: build error.
- [ ] **Step 3: Implement `SignalBindings`.**
- [ ] **Step 4: Run** `dotnet test test/DCCRailway.Api.Test < /dev/null`; Expected: all pass.
- [ ] **Step 5: Commit** `rules: fit what a signal protects to a rule-book pattern`

### Task 3: "From the plan" on a signal's page

**Files:**
- Create: `src/DCCRailway.Web/Editing/SignalPlan.razor`
- Modify: `src/DCCRailway.Web/Pages/AccessoryItem.razor` (after `SignalFields`, for `ItemForm<MastConfig>`), `src/DCCRailway.Web/wwwroot/css/fascia.css`
- Test: `test/DCCRailway.Web.Test/SignalPlanTests.cs`

**Interfaces:**
- Consumes: `Topologies.For(ConfigSnapshot)` (5B), `TrackTopology.Protects`, `SignalBindings.Fit`, `SignalCatalog`.
- Produces: `SignalPlan` with `[Parameter] MastConfig Item`, `[Parameter] EventCallback<MastConfig> ItemChanged`, `[Parameter] SignalCatalog? Catalog`, `[Parameter] string? SavedId`.

Content, under the heading **"From the plan"** (`section.dcc-signal-plan`):
- Where: `"Stands on panel {panel name} at {col},{row}, facing {north|north-east|…}."`; not placed: `"Not drawn on any panel. Draw it beside the track to work out what it protects."`
- What (`ul.dcc-signal-protects`): `"Protects block B"`; or `"At turnout t1: normal into block B, thrown into block C"`; then `"Next signal: s2"` / `"Next signal when normal: sb"`, `"…when thrown: sc"`; a missing one reads `"not found"`.
- Problems (`ul.dcc-signal-problems`), each as given.
- Against its rules (`ul.dcc-signal-differs`): for each slot the fit fills whose current value differs, `"{slot}: its rules say {current or "nothing"}; the plan says {value}"`; the same pattern and values give `"Its rules already match the plan."`
- Button **"Use these"**: sets `Item.Rules` to the fit's `Rules` (replacing all), through `ItemChanged`; disabled with the reason shown beside it (`Fit.Why`, or "Its rules already match the plan.") when there is nothing to use. The item uses `SavedId ?? Item.Id` to look the signal up, so an id being typed doesn't lose the proposal.
- Watches `StateKind.Config`; recomputed from `Topologies.For`.

- [ ] **Step 1: Write the failing bUnit tests** (FakeControl railway with a panel like Task 1's turnout test, blocks A, B, C, turnout t1, masts s1, sb, sc on system "demo", catalog as Task 2):
  - `It_says_where_the_signal_stands_and_what_it_protects`: texts `"Stands on panel p at 0,2, facing east."`, `"At turnout t1: normal into block B, thrown into block C"`, `"Next signal when normal: sb"`, `"Next signal when thrown: sc"`.
  - `Use_these_fills_the_rules`: press → `ItemChanged` value's Rules equal Task 2's turnout-signal dictionary.
  - `Rules_that_differ_are_listed`: s1 with `{pattern: turnout-signal, next: A, turnout: t1}` → `"next: its rules say A; the plan says B"` and `"diverging: its rules say nothing; the plan says C"`.
  - `Matching_rules_say_so`: rules already equal → `"Its rules already match the plan."` and the button disabled.
  - `Not_drawn_says_so`.
  - `No_fitting_pattern_disables_use_these_with_why`.
- [ ] **Step 2: Run to watch them fail** — `dotnet test test/DCCRailway.Web.Test --filter SignalPlanTests < /dev/null`; Expected: build error.
- [ ] **Step 3: Implement `SignalPlan.razor`, add it to `AccessoryItem.razor`, CSS for the three lists (44 px button, wrapping text).**
- [ ] **Step 4: Run** `dotnet test test/DCCRailway.Web.Test < /dev/null`; Expected: all pass.
- [ ] **Step 5: Commit** `web: what a signal protects, from the plan, on its page`

### Task 4: End to end and README

**Files:**
- Test: `test/DCCRailway.Web.E2E/SignalPlanTests.cs`
- Modify: `README.md`

- [ ] **Step 1: E2E** on a layout written by the test (copy `samples/layout-demo`, then add to `panels/main-line.json` a signal piece for `A-end` beside block A's last piece facing east, rotation 90, and one for `B-end` beside block B, and clear `A-end`'s `rules`): open `/accessories/signals/A-end`, see the "From the plan" lines, press "Use these", Save, and read `/api/signals` (or the config) to find `A-end`'s rules filled. Then at 390×844 check no sideways scroll and 44 px for "Use these"; take screenshots `signal-plan.png`, `signal-plan-phone.png` and look at them.
- [ ] **Step 2: README** — a "What a signal protects" section under Routes from the plan: facing, where it stands, what is proposed, Use these; add the e2e line.
- [ ] **Step 3: Run** `scripts/test.sh` and `scripts/test.sh --e2e`; Expected: both exit 0.
- [ ] **Step 4: Commit** `web: what a signal protects; Phase 6A end to end`
