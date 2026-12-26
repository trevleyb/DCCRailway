# Add a signal, step by step: implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A six-step "Add a signal" guide around a clickable drawing of the mast (look, wiring, test, where, rules, name), the
same drawing on a signal's own page, and a third head wiring kind, one address per aspect.

**Architecture:** The guide is a Blazor page (`/signals/new`) over a plain C# draft (`SignalDraft`) that builds the same
`MastConfig` as today. It saves through the existing config edits (`IRailwayControl.EditAsync`) at the Test step, and
renames or replaces the signal as later steps change it. The drawing (`SignalMast`) is one SVG component fed by a
`MastLook` built from the signal catalog, which gains each aspect's lamp states. Testing uses the existing hold and
release, plus a new "light one lamp" call. The new `aspect-turnouts` driver sends an accessory command per aspect.

**Tech Stack:** .NET 11, ASP.NET minimal APIs, Blazor WebAssembly, bUnit, NUnit, Playwright (E2E).

**Spec:** `docs/superpowers/specs/2026-12-27-add-a-signal-design.md`

## Global Constraints

- Every `dotnet` command: `export PATH=$HOME/.dotnet:$PATH` first; `dotnet test` with `< /dev/null`.
- The guide writes the same `signals.json` / `signal-systems.json` / panel items as today; no change to how signals run.
- UI rules: same-kind items share one shape; state as lamps (green on, red off, grey unknown); colours as `var(--dcc-…)`
  tokens, never literals (ThemeTests); no text under 13 px; every tap target 44 px on a phone (≤ 699 px).
- Copy in the app's voice: short, plain, no jargon; buttons are verbs ("Next", "Test", "Finish").
- JMRI files are GPL: never copy one into the repo; test XML is written by hand.
- Razor: wrap SVG `<text>` in `<g>` inside `@if` (RZ1023).
- E2E: `DCC_E2E=1`; never rebuild during an E2E run; remake baselines with `DCC_UPDATE_SCREENSHOTS=1`.
- Work in a worktree branch `add-a-signal`; merge `--ff-only`, run `scripts/test.sh` on main, push.

## Review Focus

- A layout with no connections: the Wiring step cannot offer one; it says so and links to Connections, and Next stays off (Task 8).
- Aspect names that differ only in case or spacing between the system and a head (`Medium to Clear` / `medium  to clear`) match, as the service does (Task 7).
- The server refusing the save at the Test step (the checker's words): shown in full, the guide stays on Test with Back to Wiring, nothing half-saved (Task 9).
- Going back from Test to Look and choosing another system after the signal was saved: the heads are rebuilt and the saved signal replaced, not duplicated (Task 9).
- An id already taken at the Name step: Finish refuses with the reason; the signal stays under its working id (Task 11).

---

### Task 1: The catalog carries each aspect's lamps

**Files:**
- Modify: `src/DCCRailway.Api/Service/Rules/SignalCatalog.cs`
- Modify: `src/DCCRailway.Service/Rules/SignalCatalogs.cs`
- Test: `test/DCCRailway.Service.Test/Rules/SignalCatalogsTests.cs` (add to the existing file, or create beside the other rules tests)

**Interfaces:**
- Produces: `SignalSystemInfo(..., string? Error = null, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>>? Appearances = null)`:
  aspect → head → lamp → `"on"`, `"off"` or `"flash"`, every lamp of the head listed (unlisted ones `"off"`). Filled for
  signal systems (from `SignalSystemConfig.Aspects`) and for rule books (from the book's aspects); null for a book with an error.

- [ ] **Step 1: Write the failing tests**
  - `A_signal_systems_appearances_list_every_lamp_of_each_head`: a system with head `main` lamps red/yellow/green and
    aspect `Clear` = main green on → `Appearances["Clear"]["main"]` is `{red: off, yellow: off, green: on}`.
  - `A_rule_books_appearances_come_from_its_aspects`: the demo book (`samples/rules/demo.rules`) →
    `Appearances["Approach"]["top"]["yellow"] == "on"` and `["bottom"]["red"] == "on"`.
  - `A_book_that_did_not_load_has_none`: `Error` set → `Appearances` null.
- [ ] **Step 2: Run** `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~SignalCatalogs" < /dev/null` — FAIL (no `Appearances`).
- [ ] **Step 3: Add the parameter (last, defaulted) and fill it in `SignalCatalogs.Of`.** A rule book's flashing lamp is `"flash"`.
- [ ] **Step 4: Run the same filter** — PASS; then the whole Service and Server suites (the catalog endpoint's JSON gains a field).
- [ ] **Step 5: Commit** "Signal catalog: each aspect's lamps, for drawing a signal".

### Task 2: One address per aspect, `aspect-turnouts`

**Files:**
- Modify: `src/DCCRailway.Api/Service/Config/RailwayConfig.cs` (`HeadConfig`)
- Create: `src/DCCRailway.Service/Signals/AspectTurnoutsDriver.cs`
- Modify: `src/DCCRailway.Service/Signals/SignalDriver.cs` (registry), `src/DCCRailway.Service/Config/ConfigValidator.cs`, `src/DCCRailway.Service/Rules/RuleConfigChecker.cs`
- Test: `test/DCCRailway.Service.Test/Signals/AspectTurnoutsDriverTests.cs`, plus cases in the existing validator and rule checker tests

**Interfaces:**
- Produces: `public sealed record AspectOutput(int Address, string State)` (State `"closed"` or `"thrown"`, any case) in
  `RailwayConfig.cs`; `HeadConfig.Outputs` as an init property `IReadOnlyDictionary<string, AspectOutput>? Outputs { get; init; }`
  (aspect name → output); `ConfigValidator.AspectTurnouts = "aspect-turnouts"`.

- [ ] **Step 1: Write the failing tests**
  - `Each_aspect_sends_its_address_closed_or_thrown`: outputs `{Clear: (12, thrown), Stop: (13, closed)}`, apply `Clear` → the
    connection's `ITurnoutService` got `(12, Thrown)`; apply `stop` → `(13, Closed)` (names match by `AspectNameComparer`).
  - `An_aspect_with_no_output_throws`: apply `Approach` → `InvalidOperationException` naming the head and aspect.
  - Validator: `An_aspect_turnouts_head_needs_an_output_for_every_aspect` ("no mapping for aspect 'Approach'"),
    `An_output_state_is_closed_or_thrown` ("state must be closed or thrown, got 'on'"), and the connection must offer `ITurnoutService`.
  - Rule checker: a rule-book mast with an `aspect-turnouts` head missing a reachable aspect → the same "no mapping" message.
- [ ] **Step 2: Run** `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~AspectTurnouts|FullyQualifiedName~ConfigTests|FullyQualifiedName~RuleConfig" < /dev/null` — FAIL.
- [ ] **Step 3: Implement** the record, the driver (like `AspectDecoderDriver`, using `ITurnoutService.SetTurnoutAsync`;
  the decoder does any flashing), its registration, and the two checks beside the aspect-decoder ones.
- [ ] **Step 4: Run** the filter, then the whole Service suite — PASS.
- [ ] **Step 5: Commit** "Signals: aspect-turnouts, one accessory address per aspect".

### Task 3: JMRI turnout signal masts import as `aspect-turnouts`

**Files:**
- Modify: `src/DCCRailway.Service/Import/JmriPanelSignals.cs`
- Test: `test/DCCRailway.Service.Test/Import/JmriPanelImporterTests.cs` (signal cases)

**Interfaces:**
- Consumes: `AspectOutput`, `ConfigValidator.AspectTurnouts` (Task 2).

Today an `IF$tsm:` mast is skipped (`OtherMastReason`). JMRI writes a turnout signal mast as
`<turnoutsignalmast><systemName>IF$tsm:{system}:{type}({n})</systemName><aspect defines="Clear"><turnout>NT12</turnout><turnoutstate>thrown</turnoutstate></aspect>…</turnoutsignalmast>`
(write the test XML by hand in that shape; check one element against the user's own Chelsea file before relying on more).

- [ ] **Step 1: Write the failing tests**
  - `A_turnout_signal_mast_becomes_one_aspect_turnouts_head`: two aspects on `NT12` thrown and `NT13` closed → a signal
    with one head `main`, driver `aspect-turnouts`, outputs `{Clear: (12, thrown), Stop: (13, closed)}`, system `{system}-{type}`.
  - `A_turnout_that_lights_an_aspect_is_not_also_a_turnout`: `NT12` is not offered as a turnout (as double-turnout heads' lamps are not).
  - `An_aspect_on_a_turnout_with_no_number_is_skipped_with_why`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~JmriPanel"` — FAIL.
- [ ] **Step 3: Implement** in `PlanMasts`/`ProposeMasts`: the system from the mast's aspects (each aspect, head `main`, no lamps)
  unless appearance files give one; the address is the number after the type letter, as elsewhere in the importer.
- [ ] **Step 4: Run** the filter, then the Service suite — PASS.
- [ ] **Step 5: Commit** "Import: JMRI turnout signal masts, as one address per aspect".

### Task 4: Light one lamp, to find a swapped wire

**Files:**
- Modify: `src/DCCRailway.Service/Signals/SignalMastController.cs`, `src/DCCRailway.Service/RailwayService.cs` (pass-through if the controller is not reached directly)
- Modify: `src/DCCRailway.Server/Endpoints/CommandEndpoints.cs`, `src/DCCRailway.Client/IRailwayControl.cs`, `src/DCCRailway.Client/RailwayApiClient.cs`, `src/DCCRailway.Cli/Control/InProcessControl.cs`, `test/DCCRailway.Web.Test/Fakes/FakeControl.cs`
- Test: `test/DCCRailway.Service.Test/Signals/SignalMastControllerTests.cs`, `test/DCCRailway.Server.Test/CommandEndpointTests.cs` (or the signals endpoint tests' file)

**Interfaces:**
- Produces: `SignalMastController.HoldLampAsync(string mastId, string head, string lamp, CancellationToken ct)`; endpoint
  `POST /api/signals/{id}/lamp` with `SignalLampRequest(string Head, string Lamp)`, replying as hold does;
  `IRailwayControl.HoldSignalLampAsync(string mast, string head, string lamp, CancellationToken ct)`. Release is the existing
  `ReleaseSignalAsync`.

- [ ] **Step 1: Write the failing tests**
  - `Holding_a_lamp_lights_only_that_lamp_of_that_head`: a lamp-outputs mast, hold `top`/`yellow` → light 102 on, 101 and 103
    off, the other head unchanged; the mast reads held.
  - `Holding_a_lamp_of_a_head_that_is_not_lamp_outputs_is_refused` ("only a head with one output per lamp can light one lamp").
  - `Release_after_a_lamp_goes_back_to_the_rules`.
  - Server: `POST /api/signals/A-end/lamp` with an unknown head → 400 naming it; unknown signal → 404.
- [ ] **Step 2: Run** the Service and Server filters — FAIL.
- [ ] **Step 3: Implement** through the mast's serialising gate (as `SetAspectAsync` with `held: true`), building a
  `HeadAppearance` with the one lamp `On` and the head's other lamps `Off`.
- [ ] **Step 4: Run** the filters, then both suites — PASS.
- [ ] **Step 5: Commit** "Signals: hold one lamp lit, for testing the wiring".

### Task 5: The drawing, `SignalMast`

**Files:**
- Create: `src/DCCRailway.Web/Components/Signals/MastLook.cs`, `src/DCCRailway.Web/Components/Signals/SignalMast.razor`
- Modify: `src/DCCRailway.Web/wwwroot/css/dcc.css`
- Test: `test/DCCRailway.Web.Test/Signals/SignalMastTests.cs`

**Interfaces:**
- Consumes: `SignalSystemInfo.Appearances` (Task 1).
- Produces:
  - `public sealed record MastHeadLook(string Name, IReadOnlyList<string> Lamps, bool Searchlight)`;
  - `public sealed record MastLook(IReadOnlyList<MastHeadLook> Heads, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Appearances)`
    with `static MastLook From(SignalSystemInfo info, IReadOnlyList<HeadConfig>? heads = null)` (a head with `Style`
    searchlight draws one lens) and `IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>> Lit(string? aspect)` (all off for null);
  - `public sealed record MastPart(string Head, string? Lamp)`;
  - `SignalMast` parameters: `MastLook Look`, `string? Aspect`, `MastPart? Selected`, `EventCallback<MastPart> OnSelect`,
    `IReadOnlySet<string>? NotWired`, `Func<MastPart, string>? Describe` (extra words for the screen reader, e.g. "output 102").

Drawn as in the spec: a post, heads stacked top first on dark backplates, lamps in their colours (unlit dark, lit glowing,
flashing pulsing via a CSS animation that respects `prefers-reduced-motion`), the aspect's name under it; a head not wired
gets a dashed amber outline. Lamp colours by name (`red`, `yellow`, `green`, `lunar`/`white`, `blue`, `purple`), else grey, as tokens.

- [ ] **Step 1: Write the failing tests**
  - `Each_head_and_lamp_is_a_button_that_names_itself`: two heads → buttons `"top head"`, `"top head, lamp red"`… with
    `Describe` appended.
  - `Clicking_a_lamp_selects_it`: `OnSelect` gets `MastPart("top", "yellow")`; `Selected` renders `aria-pressed="true"`.
  - `The_aspect_lights_its_lamps`: `Aspect = "Approach"` → the top yellow lamp has class `is-on`, red `is-off`; a flashing one `is-flash`.
  - `A_searchlight_head_has_one_lens`: one circle for the head, coloured by the lit lamp.
  - `A_head_not_wired_is_marked`: `NotWired = {"bottom"}` → class `is-unwired`.
- [ ] **Step 2: Run** `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~SignalMast" < /dev/null` — FAIL.
- [ ] **Step 3: Implement** `MastLook` and the component; CSS in `dcc.css` near the signal chips.
- [ ] **Step 4: Run** the filter, then the Web suite (ThemeTests check the colours) — PASS.
- [ ] **Step 5: Commit** "Signals: a drawing of the mast, each head and lamp a button".

### Task 6: Starting looks for a layout with none

**Files:**
- Create: `src/DCCRailway.Web/Editing/SignalStarters.cs`
- Test: `test/DCCRailway.Web.Test/Signals/SignalStartersTests.cs`

**Interfaces:**
- Produces: `public sealed record SignalStarter(string Words, SignalSystemConfig System, bool Searchlight)` and
  `SignalStarters.All` in this order:
  - "One head (red, yellow, green)": system `one-head`, head `main`, aspects Stop = red, Approach = yellow, Clear = green;
  - "Two heads (red, yellow, green each)": system `two-heads`, heads `top`, `bottom`; Clear = top green + bottom red,
    Approach = top yellow + bottom red, Medium to Clear = top red + bottom green, Medium to Approach = top red + bottom yellow,
    Stop = both red;
  - "Searchlight (one lens)": system `one-head` again, `Searchlight` true (its head gets `Style = "searchlight"`).
  - `static SignalSystemInfo Info(SignalStarter s)`: the catalog entry for a starter, with appearances, so the drawing and
    draft use one shape.

- [ ] **Step 1: Write the failing tests**
  - `There_are_three_starters_in_order` (their `Words`).
  - `The_two_head_starter_has_five_aspects` with the lamps above.
  - `A_starters_info_lists_its_heads_and_lamps_as_the_catalog_would`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SignalStarters"` — FAIL.
- [ ] **Step 3: Implement.** Lamps listed are those lit (`"on"`), as `signal-systems.json` holds them.
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** "Signals: three starting looks".

### Task 7: The draft, `SignalDraft`

**Files:**
- Create: `src/DCCRailway.Web/Editing/SignalDraft.cs`
- Test: `test/DCCRailway.Web.Test/Signals/SignalDraftTests.cs`

**Interfaces:**
- Consumes: `SignalSystemInfo` (with `Appearances`), `SignalStarter` (Task 6), `AspectOutput` (Task 2).
- Produces (all in `SignalDraft`):
  - `enum Wiring { PerLamp, NumberPerAspect, AddressPerAspect }` mapping to `lamp-outputs`, `aspect-decoder`, `aspect-turnouts`;
  - `SignalSystemInfo? Look`, `SignalStarter? Starter` (set when the look is a starter not yet in the layout);
  - `void ChooseLook(SignalSystemInfo look, SignalStarter? starter, string? connection)`: one head per look head, each
    `PerLamp` on `connection`, numbers blank; keeps a head's wiring when the new look has a head of the same name;
  - `IReadOnlyList<HeadConfig> Heads`; `void SetWiring(string head, Wiring wiring)` (a `NumberPerAspect` head is prefilled 0, 1, 2… in the look's aspect order);
  - `void SetConnection(string head, string connection)`, `void SetAddress(string head, int? address)`,
    `void SetLamp(string head, string lamp, int? address)`, `void SetAspectNumber(string head, string aspect, int? number)`,
    `void SetOutput(string head, string aspect, int? address, string state)`;
  - `void NumberInOrder(string head, int first)` (lamps in the look's order: first, first+1, …);
  - `bool IsWired(string head)`; `IReadOnlySet<string> NotWired`;
  - `string WorkingId` (`signal-1`, `signal-2`… the first not in the config), `string? Id`, `Name`, `Area`, `Note`, `Rules`;
  - `MastConfig ToMast(string id)`; `SignalSystemConfig? SystemToAdd` (the starter's system when the layout lacks it).

- [ ] **Step 1: Write the failing tests**
  - `Choosing_a_look_makes_a_head_per_head_of_it_per_lamp_on_the_first_connection`.
  - `A_number_per_aspect_head_starts_0_1_2_in_the_looks_order`.
  - `Number_in_order_fills_the_lamps_from_the_first`: 101 → red 101, yellow 102, green 103.
  - `A_head_is_wired_when_every_lamp_or_aspect_has_its_number` (each kind).
  - `Aspect_names_match_however_they_are_spaced_or_cased` (Review Focus): a look aspect `Medium to Clear`, an output set for
    `medium  to clear` → `IsWired` true.
  - `Choosing_another_look_keeps_the_wiring_of_heads_it_shares`.
  - `A_searchlight_starter_gives_its_head_the_searchlight_style`.
  - `To_mast_builds_the_signal_as_signals_json_holds_it`: drivers, addresses, `Outputs`, `Rules`, `Name`, `Area`, `Note`.
  - `The_working_id_is_the_first_free_signal_n`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SignalDraft"` — FAIL.
- [ ] **Step 3: Implement** (plain C#, no Blazor; `AspectNameComparer` for aspect keys).
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** "Signals: the guide's draft".

### Task 8: The guide's page, with Look and Wiring

**Files:**
- Create: `src/DCCRailway.Web/Pages/SignalGuide.razor`, `src/DCCRailway.Web/Editing/Guide/GuideLook.razor`, `src/DCCRailway.Web/Editing/Guide/GuideWiring.razor`
- Modify: `src/DCCRailway.Web/Pages/Accessories.razor` (Signals tab: **Add a signal** goes to `/signals/new`; `/add/signals` redirects there), `src/DCCRailway.Web/wwwroot/css/dcc.css`
- Test: `test/DCCRailway.Web.Test/Signals/SignalGuideTests.cs`

**Interfaces:**
- Consumes: `SignalMast`, `MastLook`, `MastPart` (Task 5); `SignalStarters` (Task 6); `SignalDraft` (Task 7); the catalog via `IRailwayControl.SignalCatalogAsync`.
- Produces: the page at `/signals/new`; `enum GuideStep { Look, Wiring, Test, Where, Rules, Name }`; the step bar
  (`nav.dcc-guide-steps`, each step a button with `aria-current="step"` for the current one, later steps disabled until
  reached); **Back**/**Next** (`.dcc-guide-nav`); the drawing on the left (`.dcc-guide-drawing`), the step on the right
  (`.dcc-guide-step`); on a phone the drawing above.

Look: the catalog's systems and rule books as cards (`.dcc-guide-look`, each with a small `SignalMast`, its heads and
lamps, aspect count, "brings rules" for a book); with none, `SignalStarters.All`. An aspect list (`.dcc-guide-aspects`)
lights the drawing. Wiring: the selected head's kind as a `Segments` choice ("One output per lamp", "One address, a number
per aspect", "One address per aspect"), its connection, then per kind the fields of the spec; clicking a lamp on the drawing
focuses its address box; **Number them in order**. Next on Wiring is off until every head is wired.

- [ ] **Step 1: Write the failing tests**
  - `Add_a_signal_on_accessories_opens_the_guide`.
  - `The_guide_starts_on_look_with_the_catalogs_systems` (fake catalog: one system, one book).
  - `With_no_systems_the_starters_are_offered`.
  - `Choosing_a_look_draws_it_and_next_goes_to_wiring`.
  - `Clicking_a_head_selects_it_for_wiring` and `Clicking_a_lamp_focuses_its_address`.
  - `Next_stays_off_until_every_head_is_wired`.
  - `With_no_connections_wiring_says_so_and_links_to_connections` (Review Focus): text "This layout has no connections
    yet", a link to `/connections`, Next disabled.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SignalGuide"` — FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filter, then the Web suite — PASS.
- [ ] **Step 5: Commit** "Add a signal: the guide, its look and its wiring".

### Task 9: Test

**Files:**
- Create: `src/DCCRailway.Web/Editing/Guide/GuideTest.razor`
- Modify: `src/DCCRailway.Web/Pages/SignalGuide.razor`
- Test: `test/DCCRailway.Web.Test/Signals/SignalGuideTestStepTests.cs`

**Interfaces:**
- Consumes: `SignalDraft.ToMast`, `SystemToAdd`, `WorkingId` (Task 7); `IRailwayControl.EditAsync`, `SetSignalAsync`,
  `ReleaseSignalAsync`, `HoldSignalLampAsync` (Task 4).
- Produces: `SignalGuide.SavedId` (the id the signal is saved under, null before Test).

Entering Test saves in one `EditAsync`: `Add` of `SystemToAdd` when there is one, then `Add` of the signal (first time) or
`Replace` (after). The step says "Saved, with no rules yet". Tapping an aspect holds it and shows what the server says the
signal shows (`State.Signals`). **Step through** holds each aspect for 2 s (a `TimeProvider` seam, so tests do not wait).
**Lamp by lamp** (only when a head is per lamp) holds each lamp in turn. Leaving the step (Back, Next, away) releases.
With no connection up: "Nothing to test on: the connection is not connected" and Next still works.

- [ ] **Step 1: Write the failing tests**
  - `Entering_test_saves_the_signal_and_a_starters_system_in_one_edit` (`FakeControl.Sent()` shows one `EditAsync` with two edits).
  - `Tapping_an_aspect_holds_it` / `Leaving_test_lets_it_go`.
  - `Step_through_holds_each_aspect_in_turn` (fake time).
  - `Lamp_by_lamp_holds_each_lamp_of_a_per_lamp_head`.
  - `A_refused_save_shows_the_checkers_words_and_stays` (Review Focus): the fake refuses with "signal 'signal-1' head
    'main': no connection" → shown, still on Test, Back works, `SavedId` null.
  - `Back_to_look_and_another_system_replaces_the_saved_signal` (Review Focus): the second save is a `Replace` of `signal-1`, not an `Add`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SignalGuideTestStep"` — FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filter, then the Web suite — PASS.
- [ ] **Step 5: Commit** "Add a signal: test it on the real signal before its rules".

### Task 10: Where

**Files:**
- Create: `src/DCCRailway.Web/Editing/Guide/GuideWhere.razor`
- Test: `test/DCCRailway.Web.Test/Signals/SignalGuideWhereTests.cs`

**Interfaces:**
- Consumes: `PanelView` with `OnPiece` (pick mode); `TrackLegs.Legs`, `TrackLegs.IsTrack`; `ConfigEdit.Replace` of `ConfigKind.Panels`.
- Produces: `GuideWhere.Placed` — `(string Panel, int Col, int Row, int Rotation)?`.

Panels as tabs (`PanelList.Ordered`). A tap on a track piece puts a `signal` piece (`Signal` = the saved id) in that cell,
`Rotation` = 45 × the direction of the track piece's first leg; **Turn** adds 180 (mod 360). Each change replaces the panel
in one edit. A signal already drawn on a panel (`TrackSignals.Placements` non-empty) opens on that panel with it shown, and a
tap moves it. **Skip** goes on with no placement. A tap on something that is not track does nothing.

- [ ] **Step 1: Write the failing tests**
  - `Tapping_track_places_the_signal_there_facing_along_it` (the Replace edit's panel has the new piece, rotation from the leg).
  - `Turn_flips_it`.
  - `A_signal_already_drawn_opens_on_its_panel_and_a_tap_moves_it` (one signal piece, not two).
  - `Skip_goes_on_without_drawing_it`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SignalGuideWhere"` — FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** — PASS.
- [ ] **Step 5: Commit** "Add a signal: where it stands, on a panel".

### Task 11: Rules, Name and Finish

**Files:**
- Create: `src/DCCRailway.Web/Editing/Guide/GuideRules.razor`, `src/DCCRailway.Web/Editing/Guide/GuideName.razor`
- Modify: `src/DCCRailway.Web/Pages/SignalGuide.razor`
- Test: `test/DCCRailway.Web.Test/Signals/SignalGuideFinishTests.cs`

**Interfaces:**
- Consumes: `Topologies.For(config).Protects(id)`, `SignalBindings.Fit(book, protection, current)`; `ConfigEdit.Replace`
  and `ConfigEdit.Rename` of `ConfigKind.Signals`.

Rules (a rule book only; a signal system skips to Name): the pattern and each slot from `Fit`, each with a lamp (green found,
grey not) and a drop-down of the layout's items of that slot's kind; what could not be worked out listed in words. Name: id
(default: `{Next}-signal` from the protection, else the working id), name, area (the panel's name when placed), note.
**Finish** sends `Replace` (rules, name, area, note) and, when the id changed, `Rename`, in one edit; then opens
`/accessories/signals/{id}`. Leaving before Finish once saved asks: **Keep it** (as saved) or **Remove it**.

- [ ] **Step 1: Write the failing tests**
  - `A_rule_book_signal_gets_its_slots_from_where_it_stands` (bindings shown, "Use" not needed: they are the defaults).
  - `A_signal_system_skips_rules`.
  - `Finish_saves_rules_name_and_renames_in_one_edit_and_opens_the_signal`.
  - `A_taken_id_is_refused_with_why` (Review Focus): id `A-end` exists → "A-end is taken"; Finish disabled; signal still `signal-1`.
  - `Leaving_after_saving_asks_keep_or_remove` (Remove sends a `Remove` of `signal-1` and of any piece placed for it).
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SignalGuideFinish"` — FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the filter, then the Web suite — PASS.
- [ ] **Step 5: Commit** "Add a signal: its rules, its name, Finish".

### Task 12: The drawing on a signal's page

**Files:**
- Create: `src/DCCRailway.Web/Editing/SignalPicture.razor`
- Modify: `src/DCCRailway.Web/Pages/AccessoryItem.razor` (signals), `src/DCCRailway.Web/Editing/SignalFields.razor` (folded under **All fields**)
- Modify: `src/DCCRailway.Web/Editing/SignalSystemFields.razor` (the signal system page: the drawing beside its aspect grid, tapping an aspect row lights it)
- Test: `test/DCCRailway.Web.Test/Signals/SignalPictureTests.cs`

**Interfaces:**
- Consumes: `SignalMast`, `MastLook.From(info, item.Heads)`; `SignalDraft` setters (to edit one head's wiring and write it back as the form's item).

The signal's page shows the drawing beside its aspect list (tap one to see it; **Try it** holds it on the real signal and
**Let go** releases); clicking a head or lamp opens that head's wiring beside the drawing (the same fields as the guide's
Wiring), changing the form's item; the rules card (`SignalPlan`) under it; the existing fields under a closed
`details.dcc-signal-all` "All fields".

- [ ] **Step 1: Write the failing tests**
  - `A_signals_page_draws_it`, `Clicking_a_head_opens_its_wiring_and_a_change_reaches_the_form`,
    `Try_it_holds_the_aspect`, `All_fields_start_folded`, `The_signal_system_page_draws_the_aspect_tapped`.
- [ ] **Step 2: Run** `--filter "FullyQualifiedName~SignalPicture"` — FAIL; fix any existing signal-page tests that relied on the open form (open the fold).
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run** the Web suite — PASS.
- [ ] **Step 5: Commit** "A signal's page: its drawing, click a part to set it up".

### Task 13: Browser tests, screenshots, docs

**Files:**
- Create: `test/DCCRailway.Web.E2E/SignalGuideTests.cs`
- Modify: `test/DCCRailway.Web.E2E/LookChecks.cs` (add the guide's Wiring step and a signal's page), `README.md` (a "### Add a signal" section after "### Signal systems"), `docs/superpowers/STATUS.md`

- [ ] **Step 1: Write the E2E test** `A_signal_added_step_by_step_shows_its_aspects`: on the demo layout, Add a signal → the
  two-head demo system → per lamp, Number in order from 201 for each head → Test (Step through runs) → Where: tap track on
  Main line → Rules filled → Name `guide-test` → Finish → the signal's page shows it, and Status lists it.
- [ ] **Step 2: Run** `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter "FullyQualifiedName~SignalGuide" < /dev/null` (after building) — FAIL, then PASS once fixed.
- [ ] **Step 3: Remake the LookChecks baselines** and look at the new ones.
- [ ] **Step 4: Run** the full functional E2E suite and `scripts/test.sh` — all PASS.
- [ ] **Step 5: README and STATUS; commit** "Add a signal: browser test, screenshots, README and STATUS".
