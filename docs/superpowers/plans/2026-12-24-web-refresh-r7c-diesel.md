# Web refresh R7c: the diesel cab Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The diesel kind becomes the prototype's §1d cab. It drives through the server's momentum and brake (`ThrottleDriveAsync`), its ⚙ maps each control to a function per loco or for every diesel, and §5b gives it a full-screen cab that also lays out in landscape.

**Architecture:**
- `DieselSetup` is a record plus a `DieselSetups` store. The store resolves the loco's own setup, then the every-diesel setup, then defaults taken from the loco's function labels, and keeps them on the device (`IDeviceStore`), as `ThrottlePrefs` does.
- `DieselCab` is rebuilt as HTML controls drawn as the prototype's dark panel:
  - The notches, the reverser, the brake and the light switches are radio groups.
  - A notch, reverser or brake change sends one drive request (`ThrottleDriver.DriveAsync`). The server eases toward it.
- `DieselSettings` is the kind's `Settings` component under ⚙.

**Tech Stack:** Blazor WASM, bUnit and NUnit, Playwright, and dcc.css with theme variables only.

**Spec:** docs/superpowers/specs/2026-12-23-web-refresh-design.md. The prototype `docs/superpowers/mockups/2026-12-23-refresh/prototype.html` §1d and §5b is the design authority.

## Global Constraints

- **Size:** the card is 290 px wide (100% on a phone), the same as the other kinds.
- **Colours:** dcc.css uses only `--dcc-*` theme variables for colours a style changes. Lamps are fixed (green on, red off, grey unknown).
- **Panel:** the cab panel takes the style's dark colour (`--dcc-topbar`).
- **Phone:** on a phone, every control is at least 44 px. Nothing scrolls sideways at 390 px (`Forms.AssertFitsAPhoneAsync`).
- **Stop all:** it stays reachable in every view (§5b: safety first).
- **The server owns momentum and the brake (R7a).** The browser never times a brake or a notch.
- **Brake words:** `release`, `minimum`, `service`, `full`, `emergency` (CommandEndpoints).
- **Momentum:** 0–10.
- **Licensing:** do not copy a product's look (ProtoThrottle and others). The cab is drawn in the app's own look.

## Review Focus

1. **Moving the reverser while the loco moves.** It stays locked: REV and FWD are disabled while the speed is above 0. N is always allowed, and drives the target to 0 without changing direction.
   - Test: `DieselCabTests.The_reverser_is_locked_while_moving_but_neutral_is_not`.
2. **The link drops while a handle is set.** Every handle is disabled, and nothing is sent. When the link returns, the handles show the server's speed and direction again.
   - Test: `DieselCabTests.With_the_link_down_nothing_is_sent`.
3. **A loco with no horn, bell or light functions.** Those controls show as "not set". They are disabled and say "Set in ⚙". They never send F0 by mistake.
   - Test: `DieselSetupTests.Defaults_come_from_the_labels_and_unset_stays_unset`.
4. **A saved setup names a function the loco no longer has.** That control falls back to "not set"; it never throws.
   - Test: `DieselSetupTests.A_missing_function_is_not_set`.
5. **Emergency on the brake.** It sends `emergency` at once (the server e-stops). The notch handle then shows IDLE.
   - Test: `DieselCabTests.Emergency_stops_and_idles_the_throttle`.

---

### Task 1: The diesel setup and its store

**Files:**
- Create: `src/DCCRailway.Web/State/DieselSetup.cs`
- Modify: `src/DCCRailway.Web.Wasm/Program.cs` (register `DieselSetups` as a singleton)
- Modify: `src/DCCRailway.Web/State/ThrottleDriver.cs` (add `DriveAsync`)
- Test: `test/DCCRailway.Web.Test/Throttle/DieselSetupTests.cs`

**Interfaces:**
- Produces:
  - `sealed record LightSwitch(int? Base, int? Dim, int? Ditch)`.
  - `enum LightPosition { Off, Dim, Bright, Ditch }`.
  - The settings that `LightSwitch.Functions(LightPosition)` sends, as `(int Number, bool On)[]`:

    | Position | Base | Dim | Ditch |
    |---|---|---|---|
    | Off | off | off | off |
    | Dim | on | on | off |
    | Bright | on | off | off |
    | Ditch | on | off | on |

    An unset number is skipped.
  - `sealed record DieselSetup(int? Horn, int? Bell, int? Aux, LightSwitch Front, LightSwitch Rear, IReadOnlyList<int?> Left, IReadOnlyList<int?> Right, int Notches, int TopSpeed, string Momentum)`:
    - `Left` and `Right` have 3 entries each.
    - `Notches` is 1–32, `TopSpeed` 1–126.
    - `Momentum` is a preset id.
  - `static class MomentumPresets`, with `All` = (id, name, value):

    | Id | Name | Value |
    |---|---|---|
    | none | None | 0 |
    | light | Light | 2 |
    | medium | Medium | 4 |
    | freight | Heavy freight | 7 |
    | unit | Unit train | 10 |

    `ValueOf(id)` returns the value, or 0 for an unknown id.
  - `DieselSetup.Defaults(LocoConfig loco, ThrottleConfig look)`:
    - Horn, Bell and Aux are the first function labelled `horn`, `bell`, or `dyn`/`dynamic`. Matching ignores case and looks for the word.
    - `Front = new(Base: F0 if the loco has F0, Dim: a "dim" label, Ditch: a "ditch" label)`.
    - `Rear = new(a "rear" label, null, null)`.
    - Left and Right are the loco's other functions above F2, in number order, that the controls above do not use: the first 3 on the left, the next 3 on the right. A missing one is null.
    - `Notches = look.Notches ?? 8`, `TopSpeed = 126`, `Momentum = "medium"`.
  - `DieselSetup.For(LocoConfig loco)` returns a copy in which any number the loco does not have becomes null.
  - `DieselSetup.TargetSpeed(int notch)` returns `round(TopSpeed × notch / Notches)`, and 0 at IDLE (notch 0).
  - `sealed class DieselSetups(IDeviceStore store)`:
    - `ValueTask<DieselSetup> ForAsync(LocoConfig loco, ThrottleConfig look)`: the loco's own (key `diesel:{loco.Id}`), else the every-diesel one (`diesel:*`), else `Defaults`. It is always passed through `.For(loco)`.
    - `ValueTask SaveAsync(string? locoId, DieselSetup setup)`: null means every diesel.
    - `event Action? Changed`.
    - Stored as JSON (`System.Text.Json`, web defaults). Unreadable JSON counts as none.
  - `ThrottleDriver.DriveAsync(int speed, string? direction, int momentum, string brake)` calls `ThrottleDriveAsync` through `CommandAsync`.

- [ ] **Step 1: Write the failing tests** in `DieselSetupTests`:
  - `Defaults_come_from_the_labels_and_unset_stays_unset`:
    - For a loco with F0 Headlight, F1 Bell, F2 Horn, F3 Compressor, F4 Dynamic brake, F5 Mute, F6 Dim, F7 Ditch, F8 Sander:
      - Horn 2, Bell 1, Aux 4.
      - `Front = (0, 6, 7)`.
      - Rear `(null, null, null)`.
      - Left `[3, 5, 8]`, Right `[null, null, null]`.
    - For a loco with only F0, Horn, Bell and Aux are null.
  - `A_missing_function_is_not_set`: a setup with Horn 9, Left `[12, …]` for a loco without F9 or F12 gives null for both from `For(loco)`.
  - `Light_positions_send_their_functions`: the table above for `(0, 6, 7)`, and with `Dim` null, `Dim` sends only the base on.
  - `Notches_reach_the_top_speed`:
    - With `Notches 8, TopSpeed 110`: `TargetSpeed(8) == 110`, `TargetSpeed(4) == 55`, `TargetSpeed(0) == 0`.
  - `The_loco_beats_every_diesel_beats_the_defaults`: use `FakeDeviceStore`, save `*` with Horn 2, then `l1` with Horn 1. `ForAsync(l1)` gives 1, `ForAsync(l2)` gives 2, and `Changed` fires on each save.
  - `Momentum_presets`: `ValueOf("freight") == 7`, `ValueOf("x") == 0`.
- [ ] **Step 2: Run them.** `dotnet test test/DCCRailway.Web.Test --filter DieselSetupTests` should fail to compile (no DieselSetup).
- [ ] **Step 3: Implement** `DieselSetup.cs`, the registration, and `ThrottleDriver.DriveAsync`.
- [ ] **Step 4: Run them.** All should pass. Then run the whole web suite; it should pass.
- [ ] **Step 5: Commit.** `R7c: the diesel setup, kept per loco or for every diesel; the driver's drive command`

### Task 2: The cab

**Files:**
- Rewrite: `src/DCCRailway.Web/Components/Throttle/DieselCab.razor`
- Create: `src/DCCRailway.Web/Components/Throttle/CabHandle.razor`. This is one handle: a labelled radio group of positions drawn as a rail with stops, keyboard ← →, each stop a 44 px button on a phone.
- Modify: `src/DCCRailway.Web/wwwroot/css/dcc.css` (the `.dcc-dcab` rules)
- Test: `test/DCCRailway.Web.Test/Throttle/DieselCabTests.cs` (new; replaces the diesel tests in ThrottlePanelTests and ThrottleControlsTests that check the old lever and held brake)

**Interfaces:**
- Consumes `DieselSetups`, `DieselSetup`, `LightSwitch` and `ThrottleDriver.DriveAsync` from Task 1.
- Produces:
  - `CabHandle` parameters:
    - `string Label`
    - `IReadOnlyList<(string Value, string Text)> Stops`
    - `string? Value`
    - `bool Enabled`
    - `Func<string, Task> Chosen`
    - `Func<string, bool>? Allowed`
    - `string? Css`
  - `CabHandle` markup: `div.dcc-handle[role=radiogroup][aria-label=Label] > button.dcc-handle-stop[role=radio][aria-checked]`.
  - DieselCab markup, top to bottom, inside `div.dcc-cab.dcc-dcab`:
    - `.dcc-dcab-top`:
      - `button.dcc-dcab-aux`: the aux function. Its label is the function's name in capitals, as a toggle.
      - `span.dcc-dcab-link`: a lamp, `dcc-lamp--on` when Enabled and `--off` when not, with the text LINK.
      - `button.dcc-dcab-horn`: "HORN · pull", momentary. Pointer down sends on; up, leave and cancel send off.
    - `.dcc-dcab-mid`:
      - `.dcc-dcab-side--left` with 3 `button.dcc-dcab-fn`, each "F{n} {LABEL}" and lit when on.
      - `output.dcc-dcab-lcd` with these lines:
        - `{badge text} {loco name}` and `FWD`/`REV`/`N`.
        - The speed step and `STEP`, and `N{notch}` or `IDLE`.
        - `BRAKE {REL|MIN|SVC|FULL|EMERG}`, and `BELL` when the bell is on.
      - `.dcc-dcab-side--right` with 3 more buttons.
    - `CabHandle` "Throttle": stops 8 … 1 and IDLE (values "8" … "0"; the notch count comes from the setup).
    - `.dcc-dcab-row`:
      - `button.dcc-dcab-bell`: "BELL · on" or "BELL · off", a toggle.
      - `CabHandle` "Reverser": REV, N, FWD.
    - `CabHandle` "Brake": REL, MIN, SVC, FULL, EMERG. EMERG has `dcc-handle-stop--danger`.
    - `.dcc-dcab-lights`:
      - `CabHandle` "Rear lights": OFF, DIM, BRT, DITCH.
      - `button.dcc-dcab-fnkey` "FN": shown only when FullScreen.
      - `CabHandle` "Front lights".
    - `button.dcc-dcab-more` "More functions (F0–F{highest}) ›".
  - With More open, the LCD stays at the top, then `button.dcc-dcab-back` "‹ Back to the cab", then `<FunctionPages>` for every key.
  - Each control shows only when `Cab.Shows(Look, …)` allows it: speed → Throttle, direction → Reverser, brake → Brake, horn, bell, functions → the side buttons and More.
- Behaviour (state the cab keeps: `_notch`, `_reverser`, `_brake`, `_lights`):
  - **Drive request.** A notch, reverser or brake change calls `Send(d => d.DriveAsync(setup.TargetSpeed(notch, or 0 in N), direction, MomentumPresets.ValueOf(setup.Momentum), brake))`. Direction is "fwd" or "rev" for FWD or REV, and the loco's current direction in N.
  - **Locks.**
    - REV and FWD are not allowed while `Loco.Speed > 0` and the reverser is in the other position.
    - N is always allowed.
  - **EMERG.** It sends brake `emergency`, then sets `_notch = 0`.
  - **Starting state.** On first render and on a loco change:
    - `_notch = Cab.NotchOf(speed, Notches)`.
    - `_reverser` comes from `Loco.Direction`, or N when the speed is 0 and the direction is unknown.
    - `_brake = release`.
  - **Light switch.** A change sends `LightSwitch.Functions(position)` one by one with `FunctionAsync`. Its starting position is read from the loco's states: base off is OFF; ditch on is DITCH; dim on is DIM; anything else is BRT.
  - **Not set.** A control whose function is not set is disabled, with the title "Set in ⚙".

- [ ] **Step 1: Write the failing tests** in `DieselCabTests`. Render a `ThrottlePanel` holding l1 with look `diesel`, using the `HoldingAsync` pattern from ThrottlePanelTests and l1 given F0 Headlight, F1 Bell, F2 Horn, F3 Comp, F4 Dynamic brake.
  - `The_cab_has_the_prototypes_controls`:
    - The handles, in order, are Throttle, Reverser, Brake, Rear lights, Front lights.
    - The Throttle stops read `8 7 6 5 4 3 2 1 IDLE`.
    - The aux button reads `DYNAMIC BRAKE`.
    - The horn reads "HORN · pull".
    - The LCD's first line starts with the badge text.
  - `A_notch_drives_the_server_to_its_share_of_top_speed`: put the reverser to FWD, then notch 4. The last `ThrottleDriveAsync` call has speed `round(126×4/8) = 63`, direction "fwd", momentum 4 and brake "release".
  - `The_brake_positions_send_their_words`: SVC sends "service" and FULL sends "full", keeping the notch's speed.
  - `Emergency_stops_and_idles_the_throttle`: EMERG sends "emergency", and the Throttle handle's checked stop is IDLE.
  - `The_reverser_is_locked_while_moving_but_neutral_is_not`:
    - When the loco reports speed 30 forward, REV is disabled and N is enabled.
    - Choosing N sends speed 0 with direction "fwd".
  - `The_horn_sounds_while_held`: pointer down sends `F2 on`; pointer up sends `F2 off`.
  - `A_light_switch_sends_its_functions`: Front to DIM, with F6 Dim added to l1, sends `F0 on`, `F6 on` and `F7`. F7 is not set, so it is skipped.
  - `A_control_without_a_function_says_set_in_setup`: Rear lights are disabled, with the title "Set in ⚙".
  - `More_functions_opens_the_pages_and_back_returns`:
    - More shows `.dcc-fpage` and `button.dcc-dcab-back`, and keeps `output.dcc-dcab-lcd`.
    - Back returns to the handles.
  - `With_the_link_down_nothing_is_sent`: raise the faulted connection. Every `button.dcc-handle-stop` is disabled, no drive call follows a click, and the LINK lamp is `dcc-lamp--off`.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement** `CabHandle`, the `DieselCab` rewrite and the CSS.
  - The panel is `background: var(--dcc-topbar)`, radius 18 px, padding 14 px.
  - LCD text and lamps use fixed lamp and LCD colours, as for lamps. The LCD is `#1C2A22` with `#B8F5C8` text: an instrument, the same in every style. It goes in the theme test's fixed-colour allow list, with a comment.
  - Handle rails: a 26 px rail with the stop labels above.
- [ ] **Step 4: Run the tests and the whole web suite.** Old diesel tests that checked the lever and held brake are deleted or updated. Record each as a ruling.
- [ ] **Step 5: Commit.** `R7c: the diesel cab as the prototype's §1d, driving through the server's momentum and brake`

### Task 3: The ⚙ set-up

**Files:**
- Create: `src/DCCRailway.Web/Components/Throttle/Kinds/DieselSettings.razor`
- Modify: `Kinds/ThrottleKinds.cs` (diesel gets `Settings = typeof(DieselSettings)`)
- Modify: `ThrottlePanel.razor`: when the kind has Settings, the ⚙ panel renders it with `Config` and `Look`. The R7b code is already there; check it receives `LocoConfig`.
- Test: `test/DCCRailway.Web.Test/Throttle/DieselSettingsTests.cs`

**Interfaces:**
- Consumes `DieselSetups` from Task 1.
- Produces the `.dcc-dset` form, with these rows. Each row is a labelled `select` of "Not set" plus the loco's functions `F{n} {label}`.
  - Horn handle, Bell button, Aux button.
  - Front lights: three selects, labelled "Front lights", "dim" and "ditch".
  - Rear lights: the same three selects.
  - Left buttons 1–3, Right buttons 1–3.
  - Notches: `input[type=number]` 1–32, and "top speed step" `input[type=number]` 1–126.
  - Momentum: a `select` of `MomentumPresets`.
  - Buttons:
    - `button.dcc-dset-save` "Save" saves for this loco.
    - `button.dcc-dset-cancel` "Cancel" resets the form to the stored setup.
    - `button.dcc-dset-every` "Use for every diesel" saves with locoId null.
- After saving, the cab (Task 2) re-reads its setup through `DieselSetups.Changed`.

- [ ] **Step 1: Write the failing tests** in `DieselSettingsTests`:
  - `The_setup_lists_the_prototypes_rows`: check the labels in order, and that the Momentum options read `None, Light, Medium, Heavy freight, Unit train`.
  - `Save_keeps_it_for_this_loco_and_the_cab_follows`: set Horn to F1 and Save. `DieselSetups.ForAsync(l1).Horn == 1`, and the cab's horn now sends F1.
  - `Use_for_every_diesel_keeps_it_for_all`: set Notches to 5 and press "every". l2 (with no own setup) resolves Notches 5, and the Throttle handle shows 5 … 1, IDLE.
  - `Cancel_puts_the_form_back`.
  - `Numbers_out_of_range_are_not_saved`: Notches 0 or 40 shows "1 to 32" next to the field and leaves Save disabled.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them and the web suite.** All should pass.
- [ ] **Step 5: Commit.** `R7c: the diesel cab's ⚙ set-up, for this loco or every diesel`

### Task 4: The full-screen cab and landscape

**Files:**
- Modify: `ThrottlePanel.razor`: adds class `dcc-throttle--{kind.Cab}` to the section.
- Modify: `DieselCab.razor` (the FN key when FullScreen)
- Modify: `dcc.css`
- Test: `DieselCabTests` and `ThrottlePanelTests`

**Interfaces:**
- `section.dcc-throttle.dcc-throttle--diesel.dcc-throttle--full`:
  - The card head shows only Stop all (top left) and ⤡ (top right), over the panel. The badge, name, Change and ⚙ are hidden.
  - The cab fills the window edge to edge with bigger handles: rail 34 px, stops 52 px.
  - `@media (orientation: landscape)` inside full screen lays the cab in two columns: left the LCD, side buttons and Throttle; right the Reverser, Brake and lights.
- FN, shown only in full screen, opens More functions.

- [ ] **Step 1: Write the failing tests:**
  - `ThrottlePanelTests.The_section_names_its_kind`: the section has `dcc-throttle--diesel`, and `dcc-throttle--simple` for simple.
  - `DieselCabTests.Full_screen_has_the_fn_key_and_it_opens_the_functions`: FN is absent out of full screen. In full screen, clicking FN shows `.dcc-fpage`.
- [ ] **Step 2: Run them.** They should fail.
- [ ] **Step 3: Implement** the class, the FN key and the CSS.
- [ ] **Step 4: Run them and the web suite.** All should pass.
- [ ] **Step 5: Commit.** `R7c: the full-screen diesel cab, edge to edge, sideways too`

### Task 5: In the browser

**Files:**
- Create: `test/DCCRailway.Web.E2E/DieselCabTests.cs`
- Modify: `docs/superpowers/STATUS.md` (R7c done; Next: R8)
- Baselines: `scripts/test.sh --update-screenshots`

- [ ] **Step 1: Write the browser tests** at a 390×844 phone unless stated. Pick gp9, then ⚙ → look "diesel":
  - `A_notch_eases_the_loco_on_the_server`: FWD, then notch 4. The server's gp9 speed (`/api/locos`) rises over several reads and settles at 63 with momentum Medium.
  - `Emergency_stops_at_once`: after a notch, EMERG makes the speed reach 0 within 1 s.
  - `The_setup_is_kept_after_a_reload`: in ⚙, set Notches 5 and Save, then reload. The Throttle handle shows 5 stops plus IDLE.
  - `The_cab_fits_a_phone`: `Forms.AssertFitsAPhoneAsync` and `LayoutRules.CheckAsync`. Save the screenshot `diesel-cab.png`.
  - `Full_screen_fills_the_window_and_turns_sideways`:
    - ⤢ makes the card box equal the viewport, with Stop all and ⤡ visible.
    - At 844×390 the cab still fits with no sideways scroll, and the Brake handle is visible without scrolling.
    - Save the screenshots `diesel-full.png` and `diesel-landscape.png`.
- [ ] **Step 2: Run them.** `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter DieselCabTests` should pass. Fix any CSS they expose.
- [ ] **Step 3: Update STATUS.** Remake the baselines, run the full E2E suite, and commit: `R7c: the diesel cab in the browser, baselines, STATUS`.
