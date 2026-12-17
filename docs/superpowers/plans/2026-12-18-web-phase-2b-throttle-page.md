# Web Phase 2B: the throttle page Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A throttle page that drives a loco from a phone through a throttle session, in a Simple or Diesel cab look. Run
trains puts two such throttles side by side.

**Architecture:**
- A `ThrottleDriver` per throttle owns one server session. It beats every second, takes the loco, and sends every
  command through the session. When the server says the session is gone, it opens a new one, takes the loco back, and
  says why the loco stopped.
- The cab components draw only what the server reported. The speed lever follows a finger while it is down and ignores
  incoming values until release.
- Each browser keeps the throttle's name, and each throttle's look and last loco, in local storage.
- 2B adds no server code. 2A's client calls are all it needs.

**Tech Stack:** C#/.NET 11, Blazor WebAssembly with Radzen 13.7 (its Material icon font for function icons), bUnit
2.15.2, NUnit 4.2.2, Microsoft.Extensions.TimeProvider.Testing (`FakeTimeProvider`), Playwright for the e2e tests.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`. Sections: "Two throttles on one loco", "The throttle on
its own port" (looks and device memory), Phase 2, Testing. The 2B row of
`docs/superpowers/plans/2026-12-18-web-phase-2a-throttle-sessions-and-port.md` sets the scope.

## Global Constraints

- "A throttle draws what the server last reported. While a finger is on a control, that control follows the finger and
  ignores incoming values; on release it sends the value and goes back to following the server."
- "The names of the other sessions holding the loco are shown on each throttle."
- "The sessionless loco commands stay, for `dcc` and scripts. The web throttle never uses them."
- "Each phone remembers which look it uses, and which loco it last drove, in its own local storage."
- "The phone throttle page (390 px wide and up)". Touch targets are at least 44 px and text at least 13 px.
- Anti-goals:
  - "The screen shows a state the server has not reported."
  - "A throttle leaves a loco running when its phone sleeps, loses Wi-Fi or closes the page."
  - "Colour as the only signal of state."
  - "A screen that needs the manual."
- The web app uses only the public API (`IRailwayControl` / `IRailwayServer` through `RailwaySession.RunAsync`).
- Radzen free components and the fascia look (`fascia.css`, Barlow). No paid icons or fonts.
- Commands show "changing" from the call until it completes. The client's command returns once its event has arrived.

## Review Focus

1. **A phone that slept.**
   - Its timers stopped, the session lapsed, and the server stopped the loco.
   - On waking, the first beat or command finds no session. The throttle opens a new session, takes the loco back and
     shows why it stopped.
   - It never sets the loco moving on its own: only a command the user makes after waking is sent. (Task 1 test.)
2. **A remembered loco or look that is gone.** A loco removed from the layout, or a look removed from
   `throttles.json`. The throttle shows the loco picker, or falls back to Simple, with no error. (Task 3 test.)
3. **The link lost mid-drag.**
   - The lever is disabled and shows "not known".
   - A release while the link is down sends nothing.
   - The lever follows the server again when the link is back. (Task 2 test.)
4. **A command that races a lapse.** A speed sent just after the session lapsed gets "no throttle session". The
   driver reopens, retakes, and sends that command once. It never loops. (Task 1 test.)
5. **Both Run trains throttles on one loco.**
   - Two sessions, each showing the other as "Also driven by".
   - Moving one moves the other.
   - Releasing one does not stop the loco. (Task 4 test.)

---

## Rulings made while writing this plan

1. **One session per throttle.**
   - Each throttle panel opens its own session and holds one loco at a time. Run trains therefore opens two.
   - The session's name is the device's throttle name, default `Web throttle`. On Run trains it gets ` 1` or ` 2`
     after it: `Web throttle 1`.
   - Changing the name opens a new session, takes the loco there, and only then ends the old one. The loco is never
     left without a holder, so it does not stop.
2. **Leaving the page ends the session** (`DisposeAsync`). That stops the loco unless another session holds it.
   Closing the tab or the browser leaves the session to lapse within 3 s (2A ruling 14: no `sendBeacon`).
3. **A lapsed session:**
   - The driver's beat returns false, or a command throws `UnknownEntityException` whose message starts
     `no throttle session`.
   - The driver opens a new session and takes the loco again.
   - It sets `Notice` to: `The server stopped <label>: this throttle did not answer for 3 seconds. It has the loco
     again; set a speed to drive on.`
   - A command that met the lapse is sent once more after the retake. A beat that met it sends nothing more.
   - `Notice` clears on the next command the user sends.
4. **After release the lever shows the sent value marked changing until the call completes.** The client's command
   completes once the mirror has the event, so the lever then follows the server. A failed call is reported (a Radzen
   notification with the server's message) and the lever follows the server at once.
5. **Looks:**
   - The look is picked from `ThrottleLooks.BuiltIn` followed by `ConfigSnapshot.Throttles`.
   - A remembered id that is not there gives Simple.
   - The look's `Controls` decide which parts show. `stop` always shows.
6. **Simple cab:**
   - A speed lever, 0 to 126.
   - Forward and Reverse buttons, each `aria-pressed` from the reported direction. A tap sends the reported speed with
     that direction.
   - A Stop button: `ThrottleStopAsync`, an ordinary stop.
   - Function buttons.
7. **Diesel cab:**
   - A notch lever, 0 to `Notches`. Notch n sends speed `round(126 × n / Notches)`. The lever shows the notch nearest
     the reported speed, and the words give the speed itself.
   - A reverser (Forward or Reverse), disabled while the reported speed is above 0, with the text `Stop to change
     direction`.
   - A Brake button. While it is held, the speed drops by `BrakeRate` steps per second, sent every 250 ms, to 0.
   - Horn and Bell buttons. Each is the loco function whose `icon` is `horn` (or `bell`). Failing that, the function
     whose label is "Horn" (or "Bell"), ignoring case. With neither, the button is left out. Horn works only while held.
     Bell toggles.
   - Stop, and the function buttons, minus any function Horn or Bell already uses.
8. **Function buttons:**
   - The loco's `functions` in number order. A loco with none gets F0 to F12, labelled `F0` to `F12`.
   - Each button shows its label in words, with its icon (if any) as a Radzen Material icon.
   - It shows its state in words and `aria-pressed`: on, off, or not known.
   - A momentary button sends on while pressed and off on release. A latching one sends the opposite of the reported
     state (on when not known).
   - Icon to Material name: light `lightbulb`, horn `campaign`, bell `notifications`, sound `volume_up`, mute
     `volume_off`, coupler `link`, brake `do_not_disturb_on`, smoke `cloud`, fan `mode_fan`, dim `brightness_low`,
     shunt `swap_horiz`, door `door_front`, generic `radio_button_checked`.
9. **"Also driven by"** lists the names of the other sessions holding the loco (`ThrottleHolders.Of`, minus this
   throttle's own session), in the order the snapshot gives them. When there are none, nothing is shown.
10. **Device memory** is in local storage under these keys:
    - `dcc.throttle.name`
    - `dcc.throttle.<slot>.look`
    - `dcc.throttle.<slot>.loco`

    The slots are `phone` for `/throttle`, and `run-1` and `run-2` for Run trains. A browser that refuses local storage
    keeps nothing and logs a warning, as `BrowserTokenStore` does.
11. **Pages and navigation:**
    - `/throttle` is the phone page: one throttle, the full width.
    - `/run` is Run trains: two throttles side by side at 780 px and up, stacked below that, with the moving-trains
      list under them.
    - The top bar gains `Run trains` first and `Throttle` after `Status`, in the spec's order. `/` still opens Status.
12. **While the link is not live**, every control is disabled and the throttle shows `not known`. Beats keep being
    tried, because they are HTTP and not the stream.

## File structure

| File | Responsibility |
|---|---|
| `src/DCCRailway.Web/State/ThrottleDriver.cs` (new) | one session: open, beat, take, release, commands, reopen on lapse, end |
| `src/DCCRailway.Web/State/DeviceStore.cs` (new) | `IDeviceStore`, `BrowserDeviceStore` (local storage) |
| `src/DCCRailway.Web/State/ThrottlePrefs.cs` (new) | name, look and loco per slot, over `IDeviceStore` |
| `src/DCCRailway.Web/State/Cab.cs` (new) | look resolution, notch and speed maths, horn and bell lookup, the function list, icon names |
| `src/DCCRailway.Web/Components/Throttle/SpeedLever.razor` (new) | a lever that follows the finger, then the server |
| `src/DCCRailway.Web/Components/Throttle/FunctionButtons.razor` (new) | momentary and latching buttons with icons |
| `src/DCCRailway.Web/Components/Throttle/SimpleCab.razor`, `DieselCab.razor` (new) | the two cabs |
| `src/DCCRailway.Web/Components/Throttle/LocoPicker.razor` (new) | search the roster and pick a loco |
| `src/DCCRailway.Web/Components/Throttle/ThrottlePanel.razor` (new) | one throttle: driver, prefs, picker or cab, held-by, notice, look and name |
| `src/DCCRailway.Web/Pages/Throttle.razor`, `RunTrains.razor` (new) | `/throttle`, `/run` |
| `src/DCCRailway.Web/Shell/TopBar.razor` | the two new links |
| `src/DCCRailway.Web/wwwroot/css/fascia.css` | throttle styles |
| `src/DCCRailway.Web.Wasm/Program.cs` | register `IDeviceStore`, `ThrottlePrefs`, `TimeProvider.System` |
| `test/DCCRailway.Web.Test/Fakes/FakeControl.cs` | `EchoThrottleCommands`: session commands change `State` and raise the loco event |
| `test/DCCRailway.Web.Test/Fakes/FakeDeviceStore.cs` (new) | a dictionary store |
| `test/DCCRailway.Web.Test/ThrottleDriverTests.cs`, `CabTests.cs`, `ThrottlePrefsTests.cs`, `ThrottleControlsTests.cs`, `ThrottlePanelTests.cs`, `RunTrainsPageTests.cs` (new) | as each task names |
| `test/DCCRailway.Web.E2E/ThrottleTests.cs` (new) | the 2B ends-with |
| `README.md` | the throttle page and Run trains |

---

### Task 1: The driver, the device's memory, and the cab maths

**Files:**
- Create: `ThrottleDriver.cs`, `DeviceStore.cs`, `ThrottlePrefs.cs`, `Cab.cs`, `Fakes/FakeDeviceStore.cs`
- Modify: `Fakes/FakeControl.cs`, `src/DCCRailway.Web.Wasm/Program.cs`
- Test: `ThrottleDriverTests.cs`, `ThrottlePrefsTests.cs`, `CabTests.cs`

**Interfaces:**
- Consumes: `IRailwayServer` session calls from 2A; `RailwaySession.RunAsync`; `ThrottleSessionReply.HeartbeatMs`.
- Produces:
  - `public sealed class ThrottleDriver(RailwaySession session, TimeProvider time, ILogger<ThrottleDriver> logger) :
    IAsyncDisposable`, with:
    - `string Name { get; }`
    - `string? SessionId { get; }`
    - `string? Loco { get; }`
    - `string? Notice { get; }`
    - `event Action? Changed`
    - `Task StartAsync(string name)`: opens the session and starts the beat timer at `HeartbeatMs`.
    - `Task RenameAsync(string name)`
    - `Task TakeAsync(string loco)`: lets go of any loco held, then takes this one.
    - `Task ReleaseAsync()`
    - `Task SpeedAsync(int speed, string? direction)`
    - `Task FunctionAsync(int number, bool on)`
    - `Task StopAsync()`
    - `ValueTask DisposeAsync()`: stops the timer and ends the session, logging any failure.
    - `public const string NoticeFormat` = `"The server stopped {0}: this throttle did not answer for 3 seconds. It has the loco again; set a speed to drive on."`
  - `public interface IDeviceStore { ValueTask<string?> GetAsync(string key); ValueTask SetAsync(string key, string? value); }`,
    and `BrowserDeviceStore(IJSRuntime, ILogger<BrowserDeviceStore>?)`.
  - `public sealed class ThrottlePrefs(IDeviceStore store)`, with:
    - `ValueTask<string> NameAsync()`, default `"Web throttle"`, and `SetNameAsync(string)`
    - `LookAsync(string slot)` and `SetLookAsync(string slot, string?)`
    - `LocoAsync(string slot)` and `SetLocoAsync(string slot, string?)`
    - `public const string DefaultName = "Web throttle"`
  - `public static class Cab`, with:
    - `ThrottleConfig Look(ConfigSnapshot c, string? id)`
    - `IReadOnlyList<ThrottleConfig> Looks(ConfigSnapshot c)`
    - `int SpeedOf(int notch, int notches)`
    - `int NotchOf(int speed, int notches)`
    - `LocoFunction? Horn(LocoConfig loco)` and `LocoFunction? Bell(LocoConfig loco)`
    - `IReadOnlyList<LocoFunction> Functions(LocoConfig loco)`: the defaults when there are none.
    - `string? IconName(string? icon)`: the Material name.
    - `bool Shows(ThrottleConfig look, string control)`
  - `FakeControl.EchoThrottleCommands` (bool): when true, the session speed, function and stop calls update `State`'s
    loco and `RaiseAsync` a `LocoStateChanged` for it (connection and address from its config).

- [ ] **Step 1: Write the failing tests**
  - `ThrottleDriverTests`. It uses a `FakeControl` with the demo-like locos `l1` and `l2`, a ready session
    (`Sessions.ReadyAsync`), and a `FakeTimeProvider`. Tests:
    - `Start_opens_a_session_with_the_name_and_beats_every_second`:
      - After `StartAsync("Web throttle")`, `Calls` has `OpenThrottleAsync("Web throttle")`.
      - Advancing 3.0 s gives exactly 3 `ThrottleHeartbeatAsync` calls for that session.
    - `Take_takes_through_the_session_and_a_second_take_lets_go_of_the_first`: the calls are `TakeLocoAsync(l1)`, then
      `ReleaseLocoAsync(l1)`, then `TakeLocoAsync(l2)`, and `Loco == "l2"`.
    - `Commands_go_through_the_session_never_the_sessionless_calls`: speed, function and stop are made. `Calls`
      contains `ThrottleSpeedAsync`, `ThrottleFunctionAsync` and `ThrottleStopAsync`, and none of
      `SetLocoSpeedAsync`, `SetLocoFunctionAsync` or `StopLocoAsync`.
    - `A_beat_that_finds_no_session_reopens_retakes_and_says_why_the_loco_stopped`:
      - The fake's `Throttles` is cleared to act as the lapse, so the next beat is false.
      - After advancing 1 s, there is a second `OpenThrottleAsync`, and `TakeLocoAsync(new session, l1)`.
      - `Notice` equals `string.Format(NoticeFormat, "l1")`.
      - No speed call was sent.
    - `A_command_that_meets_a_lapse_is_sent_once_after_the_retake`:
      - Setup as above, but with no beat. `SpeedAsync(30, null)` throws once from `OnThrottle` with
        `UnknownEntityException("no throttle session 'x'; open a new one")`.
      - Expect exactly one reopen and one retake, then one `ThrottleSpeedAsync(new, l1, 30, null)`.
    - `A_command_that_meets_a_lapse_twice_fails_rather_than_loops`: the error comes on every call. `SpeedAsync`
      throws, and there are exactly 2 opens.
    - `The_notice_clears_on_the_next_command`.
    - `Rename_opens_the_new_session_takes_the_loco_then_ends_the_old_one`: the order of the calls is checked.
    - `Dispose_ends_the_session_and_stops_beating`: one `EndThrottleAsync`, and no beat after advancing 5 s.
    - `A_failed_beat_is_logged_and_the_next_one_still_runs`: `OnThrottle` throws `InvalidOperationException` on one
      beat. The next tick beats again, and the logger has one warning.
    - `Beats_do_not_pile_up_while_one_is_out`: a beat hangs (its `TaskCompletionSource` is not set) while 3 s pass.
      There is 1 beat call.
  - `ThrottlePrefsTests` (over `FakeDeviceStore`):
    - The name defaults to `Web throttle`.
    - Look and loco are kept per slot under the keys in ruling 10.
    - Setting null removes the key.
  - `CabTests`:
    - `Look` falls back to Simple for null or unknown ids, and finds a configured look.
    - `Looks` lists the built-ins first.
    - `SpeedOf(4, 8) == 63`, `SpeedOf(8, 8) == 126`, `NotchOf(40, 8) == 3`, `NotchOf(0, 8) == 0`.
    - `Horn` is found by icon before label, then by label ignoring case, else null. `Bell` the same.
    - `Functions` gives F0 to F12 for a loco with none (13 items, labels `F0` to `F12`, latching), and is sorted by
      number otherwise.
    - `IconName("horn") == "campaign"`, and null for null.
    - `Shows` is always true for `stop`.

- [ ] **Step 2: Run them to see them fail to build**

  Run: `export PATH=$HOME/.dotnet:$PATH; dotnet build test/DCCRailway.Web.Test`
  Expected: errors naming `ThrottleDriver`, `ThrottlePrefs` and `Cab`.

- [ ] **Step 3: Implement** the Interfaces above, and register in `Program.cs`:
  `AddSingleton<IDeviceStore, BrowserDeviceStore>()`, `AddSingleton<ThrottlePrefs>()`,
  `AddSingleton(TimeProvider.System)`.
  - The timer is `time.CreateTimer` at `HeartbeatMs`. A beat already out skips the tick.
  - The server calls go through `session.RunAsync(c => ((IRailwayServer)c)…)`. When the control is not an
    `IRailwayServer`, throw `InvalidOperationException("a throttle needs the server")`.

- [ ] **Step 4: Run the tests**

  Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~ThrottleDriverTests|FullyQualifiedName~ThrottlePrefsTests|FullyQualifiedName~CabTests"`
  Expected: all pass.

- [ ] **Step 5: Commit** `web: a throttle driver that keeps its session alive, and the device's throttle memory`

### Task 2: The speed lever and the function buttons

**Files:**
- Create: `Components/Throttle/SpeedLever.razor`, `Components/Throttle/FunctionButtons.razor`
- Modify: `fascia.css`
- Test: `ThrottleControlsTests.cs`

**Interfaces:**
- Consumes: `Cab.Functions` and `Cab.IconName` (Task 1).
- Produces:
  - `SpeedLever` has these parameters:
    - `int? Value`: the reported speed or notch; null is not known.
    - `int Max`
    - `bool Enabled`
    - `string Label` (`Speed` or `Notch`)
    - `Func<int, string> Words`: text such as `speed 40 of 126` or `notch 3 of 8`.
    - `Func<int, Task> Released`
    - `EventCallback<Exception> Failed`: a release whose call failed. The panel reports it.
  - It renders `<input type=range class="dcc-lever">` with `aria-valuetext` from `Words`, plus a `.dcc-lever-words`
    line. The input is disabled and the words read `not known` when `Value` is null or `Enabled` is false. The words get
    `, changing` while a release is out.
  - `FunctionButtons` has these parameters:
    - `IReadOnlyList<LocoFunction> Functions`
    - `IReadOnlyDictionary<int, bool>? States` (null is not known)
    - `bool Enabled`
    - `Func<int, bool, Task> Set`
  - Each button is `button.dcc-fn` with its label, the icon (`RadzenIcon`) when there is one, and the state word (`on`,
    `off` or `not known`). `aria-pressed` is `true` or `false` when known and absent when not.

- [ ] **Step 1: Write the failing tests** (bUnit):
  - `The_lever_shows_the_reported_value_in_words`: Value 40 gives words `speed 40 of 126`, the input value is 40, and
    `aria-valuetext` is `speed 40 of 126`.
  - `While_the_finger_is_down_the_lever_ignores_incoming_values`:
    - Raise `input` with 30, then re-render with Value 55. The input and the words stay at 30.
  - `On_release_it_sends_the_value_shows_changing_then_follows_the_server`:
    - Raise `change` with 30. `Released` gets 30 and returns an unset task. The words read `speed 30 of 126, changing`.
    - Complete the task, re-render with Value 30. The words read `speed 30 of 126` and the input follows the next Value
      given.
  - `A_failed_release_follows_the_server_at_once`: the task faults. The lever shows Value, and the exception reaches
    `Failed`.
  - `Not_known_or_disabled_disables_the_lever_and_a_change_sends_nothing`.
  - `Function_buttons_show_label_icon_and_state_in_words`. A function with icon `horn` renders the Material name
    `campaign`. States `{0:true}` give `on` and `aria-pressed=true` for F0, and `off` for F1. Null States give
    `not known` and no `aria-pressed`.
  - `A_latching_button_sends_the_opposite_of_the_reported_state_and_on_when_not_known`.
  - `A_momentary_button_sends_on_while_pressed_and_off_on_release`: `pointerdown`, then `pointerup`, gives
    `[(2,true),(2,false)]`.
  - `Touch_targets_are_at_least_44_px`: `ThemeTests`-style. `fascia.css` gives `.dcc-fn` and `.dcc-lever` a
    `min-height` of 44px or more.

- [ ] **Step 2: Run to fail** (`dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~ThrottleControlsTests`).
  Expected: a build failure naming `SpeedLever`.

- [ ] **Step 3: Implement**:
  - Finger value: set on `@oninput`, cleared after the `Released` call completes or fails.
  - The `change` event is the release. `pointerdown` and `pointerup` drive the momentary buttons.
  - Styles go in `fascia.css` under `/* throttle */`. The lever is vertical at 390 px.

- [ ] **Step 4: Run to pass.**

- [ ] **Step 5: Commit** `web: a speed lever that follows the finger then the server, and function buttons`

### Task 3: The throttle panel, the two cabs, and the phone page

**Files:**
- Create: `LocoPicker.razor`, `SimpleCab.razor`, `DieselCab.razor`, `ThrottlePanel.razor`, `Pages/Throttle.razor`
- Modify: `fascia.css`, `TopBar.razor` (`Throttle` after `Status`)
- Test: `ThrottlePanelTests.cs`

**Interfaces:**
- Consumes: Tasks 1 and 2; `ThrottleHolders.Of`; `Roster.Query`; `StateKind.Throttle` and `StateKind.Loco` watches;
  `NotificationService`.
- Produces:
  - `ThrottlePanel` has the parameters `string Slot` and `string? NameSuffix` (` 1` or ` 2` on Run trains). It:
    - creates a `ThrottleDriver` and starts it with prefs name + suffix;
    - restores the look and loco from `ThrottlePrefs` for `Slot`;
    - shows a `LocoPicker` when no loco, and otherwise the cab for the look;
    - has a header with the loco's label, `Change loco`, the look selector (`select.dcc-look`), and the name field
      (`input.dcc-throttle-name`, applied on change);
    - shows `Also driven by <names>` (`.dcc-held-by`) and the driver's `Notice` (`.dcc-throttle-notice`, `role=status`).
  - `Pages/Throttle.razor`: `@page "/throttle"`, which is `<ThrottlePanel Slot="phone" />`.
  - `LocoPicker` takes `EventCallback<string> Picked`. It has a `SearchBox` and one button per roster loco
    (`button.dcc-pick-loco`, its label, then road and number).

- [ ] **Step 1: Write the failing tests**. Each uses a ready session on a `FakeControl` with
  `EchoThrottleCommands = true`, a `FakeDeviceStore`, a `FakeTimeProvider`, and the Radzen services:
  - `With_no_loco_remembered_it_shows_the_picker_and_picking_takes_the_loco_and_remembers_it`:
    `TakeLocoAsync(_, "l1")`, and the store's `dcc.throttle.phone.loco` is `l1`.
  - `A_remembered_loco_and_look_are_restored` (`l2`, `diesel`): `.dcc-diesel-cab` shows and the loco is taken.
  - `A_remembered_loco_or_look_that_is_gone_falls_back_to_the_picker_and_simple` (Review Focus 2).
  - `Two_throttles_on_one_loco_follow_each_other_and_a_dragged_lever_ignores_the_other_until_release` (the spec's
    Testing line):
    - Render two panels (slots `run-1` and `run-2`) on `l1`.
    - Release 40 on A. B's lever shows 40.
    - Start a drag of 10 on B and release 70 on A. B still shows 10 and A shows 70.
    - Release B at 10. Both show 10.
  - `Each_throttle_names_the_others_holding_its_loco`. Two panels on `l1` named `Web throttle 1` and `Web throttle 2`.
    Each shows `Also driven by` with the other's name only.
  - `The_simple_cab_sends_direction_stop_and_functions_through_the_session`. Forward, Reverse and Stop give
    `ThrottleSpeedAsync(.., speed, "rev")` and `ThrottleStopAsync`.
  - `The_diesel_cab_maps_notches_and_locks_the_reverser_while_moving`:
    - Notch 4 of 8 gives speed 63.
    - At speed 63 the reverser buttons are disabled and `Stop to change direction` shows.
  - `Holding_the_brake_slows_by_the_brake_rate`. With BrakeRate 20, at speed 63, holding Brake for 1 s (fake clock)
    gives speeds 58, 53, 48, 43. On release it stops sending.
  - `Horn_sounds_while_held_and_bell_toggles`. On a loco whose F2 has icon `horn` and F1 label `bell`: horn gives
    `[(2,true),(2,false)]` and bell `(1,true)`. Neither appears again in the function buttons.
  - `A_lapse_shows_why_the_loco_stopped`: the fake's sessions are cleared and 1 s passes. The notice text shows.
  - `While_the_link_is_lost_every_control_is_disabled_and_speed_is_not_known` (Review Focus 3).
  - `Leaving_the_page_ends_the_session`: dispose the context's component, and one `EndThrottleAsync`.
  - `Changing_the_name_keeps_the_loco_held`: the order is open new, take, then end old.
  - `The_top_bar_links_to_the_throttle_after_status` (in `ShellTests`).

- [ ] **Step 2: Run to fail.** Expected: a build failure naming `ThrottlePanel`.

- [ ] **Step 3: Implement**:
  - The panel watches `StateKey(Loco, loco)` and `StateKind.Throttle`, and re-renders through `InvokeAsync`.
  - It reads the loco from `Chips.Snapshot(State)`. Every command error becomes a Radzen notification with the server's
    message, as `MovingLoco` does.
  - Cabs are given the loco snapshot, the look, `Enabled` (link live) and the driver.

- [ ] **Step 4: Run to pass.**

- [ ] **Step 5: Commit** `web: the throttle page, with Simple and Diesel cabs, held-by and why a loco stopped`

### Task 4: Run trains

**Files:**
- Create: `Pages/RunTrains.razor`
- Modify: `TopBar.razor` (`Run trains` first), `fascia.css`
- Test: `RunTrainsPageTests.cs`, `ShellTests.cs`

**Interfaces:**
- Consumes: `ThrottlePanel` (Task 3), `TrainsMoving`.
- Produces: `@page "/run"`. Two `ThrottlePanel`s (`run-1` with suffix ` 1`, `run-2` with suffix ` 2`) in
  `.dcc-run-throttles` (a two-column grid at 780 px and up, otherwise one column), then `<TrainsMoving />`.

- [ ] **Step 1: Write the failing tests**:
  - `Run_trains_shows_two_throttles_with_their_own_sessions`: two opens, `Web throttle 1` and `Web throttle 2`.
  - `Two_locos_are_driven_independently`: `l1` at 20 on one and `l2` at 50 on the other, and each lever shows its own.
  - `Both_throttles_on_one_loco_hold_it_twice_and_releasing_one_leaves_it_moving` (Review Focus 5):
    - `Change loco` on panel 1 calls `ReleaseLocoAsync`.
    - The fake (with echo) does not stop a loco still in another fake session.
    - Panel 2's lever still shows the speed.
    - (`FakeControl` echo: `ReleaseLocoAsync` stops the loco only when no other session lists it, as the server does.)
  - `The_top_bar_starts_with_run_trains`: the nav texts are `Run trains`, `Status`, `Throttle`, `Routes`, and so on.
  - `fascia.css` has the 780 px breakpoint for `.dcc-run-throttles`.

- [ ] **Step 2: Run to fail.** **Step 3: Implement.** **Step 4: Run to pass.**

- [ ] **Step 5: Commit** `web: Run trains, two throttles side by side`

### Task 5: End to end, the README, and 2B's "Ends with"

**Files:**
- Create: `test/DCCRailway.Web.E2E/ThrottleTests.cs`
- Modify: `README.md` (in the Web app section: "Throttle and Run trains")

**Interfaces:** Consumes everything above. Produces nothing new.

- [ ] **Step 1: Write the e2e tests.** They run against `ServerProcess` on the demo, one browser context per "window",
  at a 390 × 844 viewport for `/throttle`:
  - `Two_windows_drive_two_locos`:
    - Window A takes `gp9` and B takes `switcher`.
    - A's lever goes to 40 (fill the range, then dispatch `change`) and B's to 20.
    - `GET /api/state` shows gp9 at 40 and switcher at 20.
  - `One_loco_in_two_windows_moves_together`:
    - Both windows take `gp9`, and each shows `Also driven by Web throttle`.
    - A to 60 makes B's words read `speed 60 of 126`.
  - `Closing_a_window_stops_its_loco`:
    - A takes `gp9` at 30. Close A's page without leaving the app.
    - Within 6 s, `GET /api/state` shows gp9 at 0 and `GET /api/throttles` is empty.
  - `The_throttle_remembers_its_loco_and_look_after_a_reload`: Diesel and `gp9`, then reload, and both are restored.

- [ ] **Step 2: Run them** (`scripts/test.sh --e2e`) and fix what fails.

- [ ] **Step 3: README.** Describe:
  - the throttle page, the looks, and what each cab shows;
  - the lever rule (follows the finger, then the server);
  - "Also driven by";
  - what happens when a phone sleeps or a window closes;
  - the device memory;
  - Run trains.

- [ ] **Step 4: Run every suite.** `scripts/test.sh` and `scripts/test.sh --e2e` both pass.

- [ ] **Step 5: Commit** `web: end-to-end throttles, README; Phase 2B ends`
