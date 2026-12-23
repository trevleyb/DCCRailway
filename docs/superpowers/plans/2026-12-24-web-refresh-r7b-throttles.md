# Web refresh R7b: the web throttles (plug-ins, the 290 px card, pages of 8, full screen, the phone)

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every throttle is a plug-in kind drawn as the prototype's 290 px card (badge, name, Change, ⚙, ⤢), with function keys in pages of 8 and a full-screen view, and the driver page has the new bar.

**Architecture:** A registry of `IThrottleKind` (simple, functions, diesel) in `Components/Throttle/Kinds`; `ThrottlePanel` draws the shared card head and settings and renders the kind's body with `DynamicComponent`. `FunctionPaging` (pure) cuts a loco's keys into pages; `FunctionPages` draws one page at a time over the existing `FunctionButtons` (its press/hold logic stays). Full screen is a fixed overlay plus a small JS module (wake lock, element full screen where the browser has it). All styling in `dcc.css` with theme variables.

**Tech Stack:** .NET 11, Blazor WASM, bUnit, NUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-23-web-refresh-design.md` (§ Throttles); design authority `docs/superpowers/mockups/2026-12-23-refresh/prototype.html` §1c, §1d (head only), §5, §5b.

## Global Constraints

- Prototype is the authority for look; measure in the browser (`getBoundingClientRect`), never by eye.
- All throttles are 290 px wide, each with ⚙ (set up) and ⤢ (full screen); on a phone a throttle fills the width.
- Functions in pages of 8 (2 × 4) with ‹ ›, swipe and dots: Favourites, F0–F7, F8–F15, F16–F23, F24–F28; fewer keys, fewer pages; a station to F68 just has more.
- Each key: number, name (… with the full name on hover), HOLD if it only sounds while pressed, lit when on.
- Full screen hides heading bar, sidebar and tab bar; Stop all stays in the corner; ⤡ leaves; keeps the screen awake.
- Buttons tinted (light inside, darker edge, dark text); Stop all solid red; no fixed light fills in dcc.css (theme test).
- Throttles are plug-ins: each kind one unit (code, settings, views), registered in one place.
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`; `dotnet test … < /dev/null`.

## Review Focus

1. A loco with no named functions (F0–F12 default) or one whose highest key is F5: pages stop there, no empty pages. Test: `FunctionPagingTests.A_loco_with_six_keys_has_one_page` (Task 2).
2. The loco changes while on page 3: the new loco starts on its first page. Test: `FunctionPagesTests.A_new_loco_starts_on_its_first_page` (Task 2).
3. Full screen then the link drops or the loco is released: the overlay stays leaveable and Stop all still works. Test: `ThrottlePanelTests.Full_screen_keeps_stop_all_and_leave_with_the_link_down` (Task 4).
4. Escape in full screen leaves it; leaving the page while full screen releases the wake lock (JS `leave` on dispose). Test: `ThrottlePanelTests.Escape_leaves_full_screen` and `Leaving_the_page_leaves_full_screen` (Task 4).
5. The driver page's bar offers no layout switcher or Find (main-only API there). Test: `ThrottleLayoutTests.The_driver_bar_has_power_and_stop_all_only` (Task 5).

---

### Task 1: Throttle kinds are plug-ins

**Files:**
- Create: `src/DCCRailway.Web/Components/Throttle/Kinds/ThrottleKinds.cs` (`IThrottleKind`, `ThrottleKinds`)
- Create: `src/DCCRailway.Web/Components/Throttle/Kinds/FunctionsCab.razor`
- Modify: `src/DCCRailway.Api/Service/Config/ThrottleConfig.cs` (`Functions = "functions"` cab, built-in look "Functions")
- Modify: `src/DCCRailway.Web/Components/Throttle/ThrottlePanel.razor` (body by `DynamicComponent`)
- Test: `test/DCCRailway.Web.Test/Throttle/ThrottleKindsTests.cs`, `ThrottlePanelTests.cs`, service config validation test for the new cab

**Interfaces:**
- Produces: `public interface IThrottleKind { string Cab { get; } string Name { get; } Type Body { get; } Type? Settings { get; } }`; `public static class ThrottleKinds { IReadOnlyList<IThrottleKind> All; IThrottleKind For(string cab) /* unknown → simple */ }`.
- Every `Body` component takes the same parameters: `Loco` (LocoSnapshot?), `Config` (LocoConfig), `Look` (ThrottleConfig), `Enabled` (bool), `Driver`, `Send`, `Failed`, `FullScreen` (bool).
- `ThrottleLooks.Functions = "functions"`; `Cabs = [simple, diesel, functions]`; `DefaultControls("functions") = ["stop","functions"]`; BuiltIn gains `new("functions","Functions","functions")`.

- [ ] Test `ThrottleKindsTests.Every_cab_has_one_kind`: `ThrottleKinds.All.Select(k => k.Cab)` equals `ThrottleLooks.Cabs` as a set, ids unique; `For("nope").Cab == "simple"`.
- [ ] Test `ThrottlePanelTests.The_functions_look_draws_only_stop_and_the_keys`: look `functions` → `.dcc-functions-cab` with `button.dcc-throttle-stop` and the keys, no `input.dcc-lever`.
- [ ] Test (service config) a `throttles.json` look with `"cab":"functions"` loads without error.
- [ ] Run: RED (types missing). Implement; GREEN. Commit.

### Task 2: Functions in pages of 8

**Files:**
- Create: `src/DCCRailway.Web/Components/Throttle/FunctionPaging.cs`, `FunctionPages.razor`
- Modify: `FunctionButtons.razor` (key markup: `b.dcc-fn-num` "F0", `span.dcc-fn-label` with `title` = "F0 Headlight", `small.dcc-fn-hold` "HOLD" when momentary; `span.dcc-fn-state` stays, visually hidden; lamp and ring dropped — prototype: a key is lit when on), `SimpleCab.razor`, `FunctionsCab.razor` use `FunctionPages`
- Test: `test/DCCRailway.Web.Test/Throttle/FunctionPagingTests.cs`, `FunctionPagesTests.cs`; update `ThrottleControlsTests` for the key markup

**Interfaces:**
- Produces: `public sealed record FunctionPage(string Title, IReadOnlyList<LocoFunction?> Slots)` (always 8 slots; null = past the loco's last key); `public static IReadOnlyList<FunctionPage> FunctionPaging.Pages(LocoConfig loco)`.
- Rules: Favourites page(s) first when any function has `Favourite` (8 a page, in number order; a second is "Favourites 2"); then blocks of 8 numbers from F0 to the highest number in `Cab.Functions(loco)`, titled `F{a}–F{min(a+7,max)}`; a number in range the loco does not name is a key labelled `F{n}` (style `dcc-fn--none`).
- `FunctionPages` parameters: `Config`, `States`, `Enabled`, `Set`. Markup `.dcc-fpage > .dcc-fhead (button[aria-label="Previous functions"] ‹, b.dcc-fpage-title, span.dcc-dots aria-hidden > i(.on), button[aria-label="Next functions"] ›) + .dcc-fgrid2`; ‹ disabled on the first page, › on the last; a horizontal pointer swipe of 40 px or more turns the page; an empty slot is `span.dcc-fn.dcc-fn--empty` (dashed, not a button).

- [ ] Tests `FunctionPagingTests`: `A_loco_to_F28_has_favourites_then_four_pages` (titles Favourites, F0–F7, F8–F15, F16–F23, F24–F28); `No_favourites_starts_at_F0`; `A_loco_with_six_keys_has_one_page` (F0–F5, slots 6–7 null); `A_station_to_F68_has_more_pages` (last F64–F68); `Nine_favourites_make_two_favourite_pages`; `An_unnamed_number_in_range_is_a_key`.
- [ ] Tests `FunctionPagesTests`: shows 8 slots and the first title; › then ‹ turn and the dot moves; ‹ disabled on the first; a swipe left of 60 px turns; `A_new_loco_starts_on_its_first_page`; a momentary key shows HOLD and `title="F2 Horn"`.
- [ ] RED, implement, GREEN, whole web suite green (update older key tests to the new markup). Commit.

### Task 3: The 290 px card and the simple throttle

**Files:**
- Modify: `ThrottlePanel.razor` (head, settings panel), `SimpleCab.razor`, `SpeedDial.razor`, `SpeedLever.razor`, `Direction.razor`
- Create: `src/DCCRailway.Web/State/LocoBadges.cs` (moved from Roster: `Text(LocoConfig)`, `Colour(ConfigSnapshot, LocoConfig)` 0–5); `Roster.razor` uses it
- Modify: `src/DCCRailway.Web/wwwroot/css/dcc.css` (`.dcc-throttle` 290 px card; phone 100 %; gauge, slider, direction pair, Stop this train, keys `.fk` look, `.dcc-fhead`, dots)
- Test: `ThrottlePanelTests`, `CabTests`, `ThrottleControlsTests`

**Interfaces:**
- Head: `span.dcc-badge.dcc-badge--{n}` (road number, else address), `h2.dcc-throttle-loco` + `p.dcc-throttle-sub`, `button.dcc-change-loco` "Change", `button.dcc-throttle-setup` (aria-label "Set up this throttle", aria-expanded), `button.dcc-throttle-full` (aria-label "Full screen").
- ⚙ opens `div.dcc-throttle-settings` (replaces `<details>`): Look (`select.dcc-look`), Name others see (`input.dcc-throttle-name`), the kind's `Settings` component when it has one, `button` "Done".
- Simple cab: `SpeedDial` 78 px arc then `span.dcc-dial-speed` (the step) and `span.dcc-dial-direction` caption "STEP · FORWARD" (REVERSE, STOPPED, NOT KNOWN); `SpeedLever` the slider (`input.dcc-lever`, 10 px track, 22 px knob); `Direction` two buttons "← Reverse" `dcc-dir-rev` and "Forward →" `dcc-dir-fwd`; `button.dcc-throttle-stop` "Stop this train" (danger tint) on its own line; then `FunctionPages`. The − / + buttons go (not in the prototype).

- [ ] Tests: head has badge text "4204" for road number 4204 and the three buttons with their labels; ⚙ toggles the settings and aria-expanded; the look select still switches the cab; the simple cab has no `.dcc-speed-step`, has "Stop this train", and the caption reads "STEP · FORWARD" for a forward loco.
- [ ] RED, implement, GREEN; web suite green. Commit.

### Task 4: Full screen

**Files:**
- Create: `src/DCCRailway.Web/wwwroot/js/throttle.js` (`enter(element)`: wake lock `navigator.wakeLock?.request('screen')`, re-taken on `visibilitychange`, and `element.requestFullscreen?.()` when the page is not already standalone; `leave()`: release, `document.exitFullscreen?.()`)
- Modify: `ThrottlePanel.razor`, `dcc.css` (`.dcc-throttle--full`: fixed, inset 0, z-index above the frame, safe-area padding; head shows `button.dcc-throttle-full` "Leave full screen" ⤡ and `button.dcc-stop-all` "Stop all", solid red, top right; the body larger: dial 120 px, keys 52 px)
- Test: `ThrottlePanelTests`

**Interfaces:**
- `ThrottlePanel` state `_full`; ⤢ enters, ⤡ or Escape leaves; dispose while full calls `leave`. Kind bodies get `FullScreen="true"`. Stop all in full screen is the panel's emergency stop of every train (as `Emergency`).

- [ ] Tests: `Full_screen_marks_the_card_and_shows_stop_all_and_leave`; `Escape_leaves_full_screen`; `Full_screen_keeps_stop_all_and_leave_with_the_link_down`; `Leaving_the_page_leaves_full_screen` (JSInterop records `enter` then `leave`).
- [ ] RED, implement, GREEN. Commit.

### Task 5: The driver bar, the phone, browser checks, STATUS

**Files:**
- Modify: `HeadingBar.razor` (`[Parameter] bool Driver`: no layout switcher, no Find), `Shell/ThrottleLayout.razor` (the new `HeadingBar Driver="true"` in place of `TopBar`), `Pages/Throttle.razor`, `Pages/Drive.razor`, `dcc.css`
- Create: `test/DCCRailway.Web.E2E/ThrottleLookTests.cs`
- Modify: E2E tests that read the old throttle markup (`ThrottleTests`, `ThrottleAppTests`, `RunTrainsTests`), baselines, `docs/superpowers/STATUS.md`

- [ ] bUnit `ThrottleLayoutTests.The_driver_bar_has_power_and_stop_all_only`.
- [ ] E2E `ThrottleLookTests`: the throttle on /throttle and both on /run are 290 px wide; the head's ⚙ and ⤢ are there; › turns the page and the title changes; full screen fills the viewport with Stop all inside its top-right quarter; /throttle and /drive fit a phone (`Forms.AssertFitsAPhoneAsync`) and the card fills the width; `LayoutRules.CheckAsync` on /throttle.
- [ ] Unit suites, then `DCC_E2E=1 scripts/test.sh --update-screenshots`, read the changed shots, then the full `--e2e` run green. STATUS: R7b done, "Next: R7c (the diesel cab §1d)". Commit.
