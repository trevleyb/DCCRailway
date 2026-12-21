# The metro map on Run trains, implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** a style whose map is `metro` (Transit, or a layout's own) draws the track plan as a metro map:
- the first main in the style's westbound colour;
- the second main in its eastbound colour;
- every other line in the soft track grey.

The plan is the same everywhere it appears: Run trains, the panel editor, and the throttle app's plan.

**Architecture:** pure CSS, like dark mode.
- **The plan:** `PieceLook.Track` gives a track on a layout line the stroke `var(--dcc-plan-<slot>, <the line's colour>)`. The slot is `main-1`, `main-2` or `other`.
- **The tokens:** only a metro style declares `--dcc-plan-main-1`, `--dcc-plan-main-2` and `--dcc-plan-other` (in `StyleTokens.Of`, light and dark).
- **The result:** a lines style falls back to the layout's own line colours, as today. The map follows a change of style or of light and dark with no code running.

**Tech Stack:** .NET 11, Blazor WASM, CSS custom properties in SVG presentation attributes (proved in Chrome by the dark mode tests), NUnit + bUnit, Playwright e2e.

**Spec:** `docs/superpowers/specs/2026-12-21-web-look-design.md`. It names Transit as "the track plan drawn as a metro map: westbound `#C2255C`, eastbound `#0B7480`", and lists "track plan as lines or a metro map" as a style choice. The mock-up (`docs/superpowers/mockups/2026-12-21-look/Main.dc.html`, the `metro` branch) is the detail:
- the westbound main in `trackW` and the eastbound main in `trackE`;
- other track in `trackSoft`;
- the mains thicker;
- a set route as slate with a white core.

## Decisions this plan makes

1. **Which tracks are which:** the built-in line `main-1` is westbound, `main-2` is eastbound, and every other line (`yard`, and a layout's own lines) is "other". A layout that redefines `main-1` keeps its id, so it is still westbound.
2. **A piece's own colour (`color` on the piece) still wins,** in every style. The person set it on purpose. A piece on no line keeps the ink.
3. **Not in this plan:**
   - **Thicker mains.** The width is also the geometry of the glow, gap and trace drawn around a track, so scaling it per style is a larger change.
   - **A set route as slate with a white core.** It needs the route-on-the-plan drawing, which Run trains doesn't have yet.

   Both are listed in STATUS.md.

## Global Constraints

- Red `#D42F1E` only for stopping; amber `#F2B230` only for occupied. The metro colours never replace either: an occupied block keeps its amber glow over the metro colour.
- A lines style (Orange, Cobalt, Heritage, and any layout style without `map: metro`) draws exactly as before. Its light and dark reference images must not change.
- Every dotnet command needs `export PATH=$HOME/.dotnet:$PATH` first and `< /dev/null` after. The unit tests are `./scripts/test.sh`, the browser tests `./scripts/test.sh --e2e`, and the reference images are remade with `./scripts/test.sh --update-screenshots`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **A layout whose own lines replace `main-1` and `main-2`** (same ids, other colours): in a lines style they show the layout's colours; in metro they show the style's. (Task 1, `PieceLookTests`, RF1.)
2. **Switching style between Cobalt and Transit while Run trains is open:** the plan changes colour at once, without a reload. (Task 2, RF2.)
3. **Transit in dark:** the "other" track uses the dark soft grey, which is visible on the dark map, not the light grey. (Task 1, `StyleTokensTests`, RF3.)
4. **A metro style made on the layout** (`map: metro` with its own `trackWest`/`trackEast`, or with none given) uses its own colours or the defaults (`#C2255C`, and the accent). (Task 1, RF4.)
5. **The panel editor in Transit:** "Paint line" still makes the three lines tell apart (west, east, soft). (Task 2's look check, `panel-editor` in Cobalt is unchanged; RF5 is noted in STATUS rather than tested.)

---

### Task 1: The metro tokens and the plan's line colours

**Files:**
- Modify: `src/DCCRailway.Web/State/StyleTokens.cs`: a metro style adds three tokens to both sets.
- Modify: `src/DCCRailway.Web/Panels/PieceLook.cs`: `Track`'s stroke for a line.
- Test: `test/DCCRailway.Web.Test/StyleTokensTests.cs`, `test/DCCRailway.Web.Test/Panels/PieceLookTests.cs`, the other Panels tests that pin a line's stroke (find them with grep for `#2E7D32`, `#1565C0` and `#6D4C41`).

**Interfaces:**
- Produces:
  - **The tokens,** only when `style.Map == Styles.Metro`, placed after `--dcc-track-soft`:
    - `--dcc-plan-main-1` = the `--dcc-track-west` value;
    - `--dcc-plan-main-2` = the `--dcc-track-east` value;
    - `--dcc-plan-other` = the `--dcc-track-soft` value, which differs between light and dark.
  - **`PieceLook.PlanSlot(string lineId) → string`:**
    - `"main-1"` for `main-1`;
    - `"main-2"` for `main-2`;
    - `"other"` otherwise.
  - **A track on a line the layout has** (and with no `piece.Color`) gets the stroke `$"var(--dcc-plan-{slot}, {line.Color})"`.

- [ ] **Step 1: Write the failing tests.**
  - `StyleTokensTests.Transit_draws_its_mains_in_its_metro_colours` (RF3, RF4):
    - Transit, light: `--dcc-plan-main-1` is `#C2255C`, `--dcc-plan-main-2` is `#0B7480`, `--dcc-plan-other` is `#A9B4C4`;
    - Transit, dark: the mains are the same, and `--dcc-plan-other` is `#4C5A6B`;
    - a metro style with no `trackWest`/`trackEast` and accent `#7A3EC8` gives `#C2255C` and `#7A3EC8`;
    - Cobalt has none of the three keys, light or dark.
  - `PieceLookTests.Track_takes_the_piece_colour_then_the_line_then_ink`, now:
    - the `yard` stroke is `"var(--dcc-plan-other, #6D4C41)"`;
    - `Color = "#941100"` still gives `"#941100"`;
    - `gone` still gives `"var(--dcc-text)"`.
  - `PieceLookTests.A_piece_on_a_built_in_line_draws_in_its_colour_when_the_layout_has_own_lines`, now `"var(--dcc-plan-main-2, #1565C0)"` (RF1).
  - **New `PieceLookTests.A_layouts_own_main_1_keeps_its_slot`** (RF1): with own lines `[new LineConfig("main-1", "#123456", 6)]`, a piece on `main-1` draws `"var(--dcc-plan-main-1, #123456)"`, and one on `club` (own) draws `"var(--dcc-plan-other, <its colour>)"`.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~StyleTokens|FullyQualifiedName~PieceLook"`.
  - Expected: FAIL.
- [ ] **Step 3: Implement as the Interfaces say.**
- [ ] **Step 4: Run the Web suite.** Expected: all PASS. Update each other Panels test that pinned a line's bare colour to the `var(...)` form, and ledger each one.
- [ ] **Step 5: Commit** with the message `plan: a metro style draws the mains in its own colours (tokens with the line's colour as fallback)`.

### Task 2: In a real browser; reference images; docs

**Files:**
- Modify: `test/DCCRailway.Web.E2E/DarkModeTests.cs`. Or better, add `test/DCCRailway.Web.E2E/MetroMapTests.cs`, with the same `OpenAsync` shape.
- Modify: baselines `run-trains-transit.png` and `run-trains-transit-dark.png` only.
- Modify: `README.md` (Styles: what `map: metro` draws), `docs/superpowers/STATUS.md`.

- [ ] **Step 1: Write the browser tests** in `MetroMapTests`, all on `/run`, waiting for `.dcc-run-plan`.
  - `Transit_draws_the_first_main_westbound`: the computed `stroke` of the first `.dcc-panel-leg` on a `main-1` piece is `rgb(194, 37, 92)`. Find the piece from the demo layout's panel `main-line` through `data-piece`, by checking `railway.json` in the e2e layout for a `main-1` piece.
  - `Cobalt_keeps_the_layouts_line_colours`: the same leg is `rgb(46, 125, 50)`, which is `#2E7D32`.
  - `The_plan_follows_a_change_of_style` (RF2):
    - open in Cobalt, then `localStorage.setItem('dcc.style','transit')` won't re-render, so pick Transit through the UI instead: go to `/settings/appearance`, press Transit's "Use on this device", then go back to `/run` with in-app navigation (`page.GoBackAsync()`);
    - the leg is `rgb(194, 37, 92)`.
- [ ] **Step 2: Run them.**
  - Run: `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter "FullyQualifiedName~MetroMapTests"`.
  - Expected: PASS.
- [ ] **Step 3: Remake the reference images and look at them.**
  - Run: `./scripts/test.sh --update-screenshots`.
  - Restore every image except `run-trains-transit.png` and `run-trains-transit-dark.png`; a lines style must not change.
  - View both. The westbound main should be magenta, the eastbound teal (if the demo has `main-2` track) and the yard grey. The occupied amber and the turnout circles are unchanged.
- [ ] **Step 4: Run everything.**
  - Run: `./scripts/test.sh` and `./scripts/test.sh --e2e`.
  - Expected: all PASS.
- [ ] **Step 5: Update the docs.**
  - **README,** Styles, after the `map` field, one sentence:
    > A metro map draws the layout's `main-1` line in `trackWest`, `main-2` in `trackEast`, and every other line in a soft grey; a piece's own `color` still wins.
  - **STATUS.md:** the metro map is done. Still to do: the thicker metro mains, and a set route as slate with a white core. Next is 7C.
- [ ] **Step 6: Commit** with the message `metro map: browser tests, Transit's reference images, docs`.
