# Web Phase 9B: The Turntable and Its Wheel — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A turntable is an accessory kind with bays; each bay sends one accessory command (an address, Closed or Thrown) or sets a route. The web shows the turntable as a wheel: tap a bay to turn the bridge to it.

**Architecture:**
- **Config.** A new config kind, `turntables` (`turntables.json`), wired through the same switches as `stock` in 7A. It is checked by `ConfigValidator` and followed on rename by `ReferenceMap`.
- **Turning.** The service turns a turntable by sending the bay's accessory command through the turntable's connection, or by setting its route. A `TurntableTracker` keeps the bridge's position: it moves when that connection's `TurnoutChanged` matches a bay, or when a bay's route becomes set. So a handheld heard by the 9A analyser moves the wheel too. Each move raises `TurntableChanged`.
- **Web.** An Accessories › Turntables tab with an edit page, and the wheel, an SVG component, on the Status board.

**Tech Stack:** .NET 11, ASP.NET Core minimal APIs, Blazor WASM, Radzen 13.7, NUnit 4, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`:
- Commands: "Turntable as an accessory kind: bays, each with an address or a route — The turntable panel".
- Phase 9: "turntable accessory … the turntable wheel".
- "Every new kind goes through `ConfigValidator`, live edits and the all-or-nothing save, the same as the existing kinds".

Trevor's choice, 2026-12-22: an accessory address per bay (Closed or Thrown), or a route instead. The wheel shows the last bay sent; NCE cannot report where the bridge is.

## Global Constraints

- `DCCRailway.Api` references only the framework (DependencyTests).
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`, and `< /dev/null` on `dotnet test`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Never commit `DCCRailway.sln.DotSettings.user`.
- Web: 44 px targets on a phone, 13 px smallest text, works at 390 px; a state always has words, never colour alone. Colours come from the style tokens (`--dcc-*`), so every style and dark mode work.
- Independent of 9A: either can be built first.

## Decided here

- **Records**, in `src/DCCRailway.Api/Service/Config/RailwayConfig.cs`:
  - `TurntableConfig(string Id)`, with `Name?`, `Connection?`, `Area?`, `Note?` and `Bays` (`IReadOnlyList<TurntableBay>`, default empty).
  - `TurntableBay(int Number)`, with `Name?`, `Angle` (int degrees, 0 at the top, clockwise), `Address?` (int), `State` (`DCCTurnoutState`, default `Closed`) and `Route?` (a route id).
- **Kind:**
  - `ConfigKind.Turntables`, appended after `Styles`;
  - file `turntables.json`, path name `turntables`;
  - CLI name `turntable`, noun `turntable`;
  - a layout with no file loads and saves without creating one.
- **Checks.**
  - Errors, exact text:
    - `turntable 'tt': unknown connection 'x'`;
    - `turntable 'tt': connection 'x' cannot set accessories` (no `ITurnoutService`);
    - `turntable 'tt': bay numbers start at 1, got 0`;
    - `turntable 'tt': bay 3 listed twice`;
    - `turntable 'tt': bay 3 angle must be 0 to 359, got 400`;
    - `turntable 'tt': bays 2 and 5 share angle 90`;
    - `turntable 'tt': bay 3 needs an address or a route, not both`;
    - `turntable 'tt': bay 3 address must be 1 to 2044, got 0`;
    - `turntable 'tt': bay 3: unknown route 'r'`.
    - A bay with an address needs the turntable's connection: `turntable 'tt': bay 3 has an address but the turntable has no connection`.
  - Warnings:
    - `turntable 'tt' has no bays`;
    - `turntable 'tt': bay 3 uses turnout 't5''s address 12`;
    - `turntable 'tt': bays 2 and 4 send the same command`.
  - A route renamed: the bays follow. A route removal is refused while a bay uses it: `route 'r' is used by turntable 'tt' bay 3`. Connection renames already follow `Connection` fields; add turntables to that list.
- **State and events:**
  - `TurntableChanged(string TurntableId, int? Bay) : RailwayEvent("")`, raised by the service.
  - `TurntableSnapshot(string Id, int? Bay)`, carried as `RailwaySnapshot.Turntables`, an optional init list (as 7A did).
  - The position is null until the first match after start.
  - A match is `TurnoutChanged` on the turntable's connection whose address and state are a bay's, or a bay's route turning `Active`.
  - The tracker's event carries the matched event's cause.
- **Command:**
  - `POST /api/turntables/{id}/turn`, body `TurnBody(int Bay)`.
  - Replies: 404 for an unknown turntable; 400 `bay 9 is not one of turntable 'tt''s bays`; otherwise as `POST /api/turnouts/{id}` replies (connection not connected, command failed).
  - Client: `Task TurnTurntableAsync(string id, int bay, CancellationToken ct)` on `IRailwayControl`, with the same name on the throttle-free client fakes.
- **The wheel** (`src/DCCRailway.Web/Components/TurntableWheel.razor`). A sketch:

```
            (1)
       (8)   |   (2)            ← each bay a 44 px circled number on the rim, at its angle
          \  |  /                 (the chosen bay in the style's main colour, the rest pale)
   (7) ----[=====]---- (3)      ← the bridge: a bar through the centre, pointing at the bay it is at
          /  |  \                 (one end marked, the end that lines up with the bay)
       (6)   |   (4)
            (5)
     At bay 3 · Roundhouse 3     ← the words, always: "Position not known" before the first turn
```

  - The wheel is an SVG, `viewBox` 0 0 320 320, at most 320 px wide and 100% of a phone's width. The pit is a circle in `--dcc-line`.
  - Bays are `<button>`s placed over the SVG, so they are real buttons for keyboard and screen reader, each with `aria-label="Turn to bay 3, Roundhouse 3"`. The bay the bridge is at has `aria-pressed="true"`.
  - Tapping a bay sends the turn and shows `Turning to bay 3…` until `TurntableChanged` arrives. A refusal shows `Not turned: {reason}` under the wheel.
  - The bays are disabled while the link is lost, with the reason, as the accessory row actions do.
  - `Interactive` false: the edit page's preview draws the wheel but sends nothing.
- **Where it shows:**
  - The Status board: a "Turntables" card per turntable, with the wheel and its name. The card is hidden when the layout has none.
  - The turntable's edit page: the wheel as a live preview of the bays and their angles, in the form's aside.
  - Not on panels in this phase. Drawing turntables on panels and importing JMRI's turntable rays are a later step.
- **Edit page** (`/accessories/turntables/{id}`):
  - Fields: Id, Name, Connection (drop-down of connections that can set accessories), Area, Note.
  - Then a "Bays" section, a table with one row per bay: Number, Name, Angle, and "Sends", either *Accessory* (Address + Closed/Thrown) or *Route* (a route drop-down).
  - Add bay: the next number, at the next free angle by 30°. Remove bay.
  - The list tab shows Name, Bays (count) and At bay.

## Review Focus

1. **Two bays sending the same command**, e.g. a decoder whose bays 1 and 13 are both the same address and state for the two bridge ends. A match moves the wheel to the first of them in bay order, without error; the checker's warning says so.
2. **A turntable whose connection is down.** The wheel says why and nothing is sent. When the connection comes back, the position stays null until the next match.
3. **A bay's route set by another route or by hand turnout by turnout.** The wheel follows when the route turns Active, whatever caused it.
4. **Renaming or removing a turntable** while the Status board is open. The card follows or goes, with no stale wheel.
5. **Angles near 0 and 359** and bays close together: the bay buttons never overlap, because a bay is placed at its angle and pushed outward when within 12° of another.

---

### Task 1: The kind, loaded, saved and edited

**Files:**
- Modify `RailwayConfig.cs`, `ConfigKind.cs`, `src/DCCRailway.Service/Config/ConfigFolder.cs` and `ConfigEdit.cs`.
- Modify `RailwaySnapshot.cs`, and `src/DCCRailway.Service/Api/RailwaySnapshots.cs` (the `Turntables` list).
- Modify the `ApiJson` KindPath and `src/DCCRailway.Cli/Shell/ShellCommandParser.cs`.
- Test: `test/DCCRailway.Service.Test/Config/TurntableConfigTests.cs`.

**Interfaces:**
- Produces: `TurntableConfig`, `TurntableBay`, `ConfigKind.Turntables`, `TurntableSnapshot` and `RailwaySnapshot.Turntables`.

- [ ] **Step 1: Write the failing tests.**
  - `A_folder_with_turntables_loads_them`: `tt` on `nce`, three bays:
    - bay 1, angle 0, address 201, Closed;
    - bay 2, angle 90, address 201, Thrown;
    - bay 3, angle 180, route `to-shed`.
  - `Saving_writes_them_back_and_no_empty_file`.
  - `An_add_edit_adds_a_turntable`.
  - `The_snapshot_lists_them_with_no_position`.
  - `The_kind_names` (`turntables` / `turntable`).
- [ ] **Step 2: Run them to see them fail.** Run `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~TurntableConfig" < /dev/null`. Expected: a compile failure.
- [ ] **Step 3: Implement.** Follow `Stock` through each switch.
- [ ] **Step 4: Run them to see them pass**, then `scripts/test.sh`. Expected: green.
- [ ] **Step 5: Commit** `config: turntables`.

### Task 2: Checked, and followed on rename

**Files:**
- Modify `ConfigValidator.cs` and `ReferenceMap.cs`.
- Test: add to `TurntableConfigTests.cs`.

**Interfaces:**
- Consumes the Task 1 records.

- [ ] **Step 1: Write the failing tests.**
  - One per check in Decided here, with the exact messages.
  - `Renaming_a_route_rewrites_its_bay`.
  - `Removing_a_route_a_bay_uses_is_refused`.
  - `Renaming_the_connection_rewrites_the_turntable`.
- [ ] **Step 2: Run them to see them fail.** Same filter. Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them to see them pass**, then `scripts/test.sh`. Expected: green.
- [ ] **Step 5: Commit** `config: turntables are checked and follow renames`.

### Task 3: Turning, and where the bridge is

**Files:**
- Create `src/DCCRailway.Service/Turntables/TurntableTracker.cs`.
- Modify `RailwayService.cs`: `TurnTurntableAsync`; feed the tracker from `TurnoutChanged` and route state; forget the position on connection loss; the snapshot.
- Modify `RailwayEvents.cs` (`TurntableChanged`).
- Modify `src/DCCRailway.Server/Endpoints/CommandEndpoints.cs` (the endpoint).
- Modify `ServerBodies.cs` (`TurnBody`), `src/DCCRailway.Client/IRailwayControl.cs` and `RailwayApiClient.cs`, and the test fakes.
- Tests: `test/DCCRailway.Service.Test/TurntableTests.cs` and `test/DCCRailway.Server.Test/TurntableEndpointTests.cs`.

**Interfaces:**
- Consumes the Task 1 records.
- Produces:
  - `Task TurnTurntableAsync(string id, int bay, EventCause cause, CancellationToken ct)` on the service, throwing as the turnout command does;
  - `TurntableChanged`;
  - `IRailwayControl.TurnTurntableAsync(string id, int bay, CancellationToken ct)`.

- [ ] **Step 1: Write the failing tests.** Use the simulator connection from the existing service test helpers.

| Test | What it checks |
|---|---|
| `Turning_to_an_address_bay_sends_its_command` | Bay 2 sends accessory 201 Thrown on `nce`; then `TurntableChanged("tt", 2)` with the client's cause; the snapshot says bay 2. |
| `Turning_to_a_route_bay_sets_the_route` | Bay 3 sets `to-shed`. When it turns Active, the position is bay 3. |
| `A_turnout_command_from_elsewhere_moves_it` | A `TurnoutChanged("nce", 201, Closed)` from the connection gives the position bay 1. A heard one (9A) carries cause `hardware`. |
| `The_same_command_twice_names_the_first_bay` | Two bays with the same address and state: the match is the lower bay number. |
| `An_unknown_bay_is_refused` | The error message is as in Decided here; nothing is sent. |
| `A_lost_connection_forgets_the_position` | The connection faults: `TurntableChanged("tt", null)`. |
| `A_bay_route_set_another_way_moves_it` | `to-shed` is set by another route, or by its turnouts one by one; when it turns Active, the position is bay 3, with that cause. |
| Endpoint tests | 200, 404 and 400 replies, and the client round trip. |

- [ ] **Step 2: Run them to see them fail.** Run `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~Turntable" < /dev/null`, and the same in Server.Test. Expected: FAIL.
- [ ] **Step 3: Implement.** The tracker is keyed by `(connection, address, state)` and by route, rebuilt when the layout changes.
- [ ] **Step 4: Run them to see them pass**, then `scripts/test.sh`. Expected: green.
- [ ] **Step 5: Commit** `service: turn a turntable, and know where its bridge is`.

### Task 4: The Turntables tab and edit page

**Files:**
- Modify `src/DCCRailway.Web/Pages/Accessories.razor` (the tab and list columns) and `AccessoryItem.razor` (the turntable form).
- Create `src/DCCRailway.Web/Editing/TurntableFields.razor` and `src/DCCRailway.Web/Editing/BayRows.razor`.
- Modify `src/DCCRailway.Web/State/Edits.cs` and `src/DCCRailway.Web/State/RailwayState.cs` (turntable state from the snapshot and `TurntableChanged`).
- Test: `test/DCCRailway.Web.Test/TurntablePageTests.cs`.

**Interfaces:**
- Consumes `TurntableConfig`, `TurntableSnapshot` and `TurntableChanged`.
- Produces: `RailwayState.Turntable(string id) → int?`, and `StateKind.Turntable` for watchers.

- [ ] **Step 1: Write the failing tests.**

| Test | What it checks |
|---|---|
| `The_tab_lists_turntables` | The columns are Name, Bays, At bay. "At bay" reads `—` while not known. |
| `A_bay_sends_an_accessory_or_a_route` | Switching a row's "Sends" to Route shows the route drop-down and clears the address. |
| `Add_bay_takes_the_next_number_and_a_free_angle` | With bays at 0 and 30, Add gives bay 3 at 60. |
| `Saving_posts_the_turntable` | The edit's JSON equals the expected `TurntableConfig`. |
| `The_checkers_messages_show_on_the_page` | A duplicate angle shows `bays 2 and 5 share angle 90` by the Bays section. |

- [ ] **Step 2: Run them to see them fail.** Run `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~TurntablePage" < /dev/null`. Expected: FAIL.
- [ ] **Step 3: Implement.** Use the look-fix classes: `dcc-form`, `dcc-form-section` and the function-row grid for the bay rows.
- [ ] **Step 4: Run them to see them pass**, then the Web suite. Expected: green.
- [ ] **Step 5: Commit** `web: the Turntables tab and its edit page`.

### Task 5: The wheel, on the Status board and the edit page

**Files:**
- Create `src/DCCRailway.Web/Components/TurntableWheel.razor`.
- Add CSS to `src/DCCRailway.Web/wwwroot/css/fascia.css` (`.dcc-wheel*`).
- Modify `src/DCCRailway.Web/Pages/Status.razor` (the card) and `AccessoryItem.razor` (the preview in the aside).
- Modify `samples/layout-demo/turntables.json` (`tt`, eight bays at 45° steps on the simulator connection, bay 5 to a route `to-shed`) and `README.md`.
- Tests: `test/DCCRailway.Web.Test/TurntableWheelTests.cs`, and E2E `test/DCCRailway.Web.E2E/TurntableTests.cs` with baselines.

**Interfaces:**
- Consumes `RailwayState.Turntable` (Task 4) and `IRailwayControl.TurnTurntableAsync` (Task 3).
- Produces: `<TurntableWheel Turntable="TurntableConfig" Interactive="bool" />`.

- [ ] **Step 1: Write the failing tests.**

| Test | What it checks |
|---|---|
| `Each_bay_is_a_named_button_at_its_angle` | Eight buttons labelled `Turn to bay N, …`. Bay 1's centre is above the wheel's centre, and bay 3's is to its right. |
| `The_words_say_where_it_is` | The text is `Position not known`; after `TurntableChanged("tt", 3)` it is `At bay 3 · Roundhouse 3`, and bay 3 is `aria-pressed`. |
| `Tapping_a_bay_turns_it` | The control is called with `("tt", 4)`; the text reads `Turning to bay 4…` until the change arrives. |
| `A_refusal_says_why` | The text reads `Not turned: …`. |
| `The_link_lost_disables_the_bays_and_says_why` | |
| `Bays_close_together_do_not_overlap` | Bays at 0 and 5 degrees: their button rectangles don't intersect. |
| `A_connection_down_says_why` | `nce` is Faulted: the bays are disabled, with `NCE PowerCab is not connected`. |
| `A_removed_turntable_leaves_the_board` | A config change that removes `tt` takes its card off; one that renames it shows the new name. |
| `The_preview_sends_nothing` | With `Interactive=false`, the buttons are disabled and no call is made. |
| E2E `The_wheel_turns_on_the_status_board` | In the demo, tap bay 4; the text reads `At bay 4`. Baselines `turntable-desktop` and `turntable-phone` at 390 px. Bay buttons ≥ 44 px on the phone. |

- [ ] **Step 2: Run them to see them fail.** Run the bUnit filter `TurntableWheel` and the e2e filter `Turntable`. Expected: FAIL.
- [ ] **Step 3: Implement** to the sketch in Decided here.
- [ ] **Step 4: Run them to see them pass**, then the Web suite and the full e2e with `DCC_UPDATE_SCREENSHOTS=1` for the new baselines only. Look at both baselines before committing.
- [ ] **Step 5: Commit** `web: the turntable wheel`.

## Hardware checks for Trevor (not tests)

- Which address and Closed or Thrown does each bay of your turntable decoder answer to? These are the bays' settings.
- Does the decoder need anything between bays, such as a "go" command? If it does, a bay's route can send it.
