# Web refresh R11: the plan's look and the type, as the concept draws them, Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The track plan and the type look like the concept (#21, `docs/superpowers/mockups/2026-12-21-look/Main.dc.html`), and at least like the prototype (#19, `docs/superpowers/mockups/2026-12-23-refresh/prototype.html`).

The user saw the running app (#20) after R10 and judged it far from both designs. They decided:
- the concept is the target for the plan;
- a layout's line colours are kept only as a thin accent, and the track itself is slate;
- every font and font size is to be checked.

**Architecture:**
1. **The plan draws at a fixed scale.** One drawing unit is one CSS pixel, so a column is 48 px. The plan may grow to 1.25× (60 px a column) and may shrink to fit, down to 40 px a column, below which it scrolls. It never stretches to fill a wide card.
   - This scale is what the drawing's sizes were designed for: a 26-unit turnout marker and 13-unit labels.
   - The card around the plan is as tall as the plan, not a fixed height.
2. **The pieces take the concept's style:**
   - **Track:** slate at the concept's weight.
   - **Turnout markers:** white rings with the number. The ring is dark when thrown and the soft track colour when closed. With numbers off there is no marker.
   - **Route buttons:** white pills with the full name.
   - **Labels:** Barlow Semi Condensed in capitals.
   - **Signals:** small lamp heads.
3. **Type:** the app's type scale is the concept's (table below). Barlow Semi Condensed Bold (700), which the concept uses for every heading, label, ring and pill, is shipped; until now the browser faked it.

**Tech Stack:** Blazor, SVG, CSS, Playwright, bUnit.

**Spec:** docs/superpowers/specs/2026-12-23-web-refresh-design.md. The concept and the prototype above are the design authority; where they differ on the plan, the concept wins.

## Global Constraints

### The concept's values

| Element | Value |
|---|---|
| Body | Barlow 15px |
| Muted text | 13px |
| Page h1 | Barlow Semi Condensed 700, 30px |
| Card h2 | Barlow Semi Condensed 700, 20px |
| Throttle loco name | Barlow Semi Condensed 700, 24px |
| Throttle speed | Barlow Semi Condensed 700, 64px, tabular numbers |
| Small caps heading (e.g. FUNCTIONS) | 13px / 600, letter-spacing 1.2px, uppercase |
| Buttons | 15px / 600 (direction buttons 16px / 700) |
| Function key | 14px / 600; its state 11px / 700, letter-spacing .8px |
| Track | 7 (main) and 6 (yard) units; Cobalt slate #3B4A60, soft #B3BFD0 |
| Track label | Barlow Semi Condensed 700, 13 units, letter-spacing 1, uppercase |
| Area name | Barlow Semi Condensed 600, 15 units, letter-spacing 1.5, muted |
| Turnout ring | 26 × 26, white, 2px border (dark #15202E when thrown, soft track colour when closed), number in Barlow Semi Condensed 700, 13px |
| Route pill | min-height 32, padding 4px 12px, fully round, Barlow Semi Condensed 700, 14px, white, full name |
| Signal head | r 7 lamp; its label Barlow Semi Condensed 700, 13 units |

### Rules

- Colours come from `--dcc-*` tokens. The slate is the style's track token, not the layout line's colour. A line's colour shows only as a thin accent.
- Look checks are measured in a browser. The new screenshots are compared side by side with the concept and the prototype, and the comparison is shown to the user before merging.

## Review Focus

1. **A large panel** (more columns than fit at 40 px): it scrolls in its box and the page does not scroll sideways.
2. **A tiny panel** (4 columns): it is drawn at most 1.25×, centred, never stretched.
3. **The panel editor's own zoom** (50–200%) still sets the scale there; the fixed scale is for the plan on Run trains, the status board and full screen.
4. **Dark mode and the four styles:** slate and rings come from each style's tokens (Heritage's brown-slate, Transit's metro).
5. **Long route names:** two pills side by side do not overlap their neighbour's tap target; if they would, the name is cut with "…" and the full name is in the label.

---

### Task 1: the type

**Files:**
- Create: `src/DCCRailway.Web/wwwroot/fonts/BarlowSemiCondensed-Bold.woff2`, from the Barlow project (jpt/barlow, OFL; the same source as the shipped weights, checked byte for byte).
- Modify: `dcc.css`. Add an @font-face for weight 700, and type-scale tokens: `--dcc-fs-body: 15px`, `--dcc-fs-muted: 13px`, `--dcc-fs-h1: 30px`, `--dcc-fs-h2: 20px`. Apply them where a measured element differs.
- Create: `test/DCCRailway.Web.E2E/TypeScaleTests.cs`. It measures computed font family, weight and size, in the browser, on Run trains, a list, an item page and the throttle, against the table.

- [ ] **Step 1: Write the type test and run it.** Record what differs.
- [ ] **Step 2: Add the font and the tokens, and fix each difference.** The type test should pass, along with the theme unit tests.
- [ ] **Step 3: Commit.** `R11: the type: Barlow Semi Condensed Bold shipped, the concept's type scale`

### Task 2: the plan at a fixed scale, in the concept's style

**Files:**
- Modify:
  - `src/DCCRailway.Web/Components/Panels/PanelView.razor`. `SizeStyle()` becomes: width `Cols × 48` px, max `Cols × 60`, min `Cols × 40`, for every mode but `Small` and the editor. `Fit` no longer stretches the drawing.
  - `PanelTrack.razor`, `PanelSignal.razor`, `PanelRoute.razor`, `PanelLabels`, and the turnout marker code. These get the concept's track weight, ring, pill, labels and signal head.
  - `dcc.css` for the plan card, which fits its content.
- Test:
  - `PanelPiecesTests` / `PanelViewTests` (bUnit): the ring's markup and colours; no marker with numbers off; the pill holds the full name; track uses `var(--dcc-track)`, not the line's colour.
  - `EveryPageTests`: the Run trains plan at 1300 is at most `Cols × 60` px wide.

- [ ] **Step 1: Write the failing tests.**
- [ ] **Step 2: Change the drawing.** The tests should pass.
- [ ] **Step 3: Screenshot the demo and the user's layout (a copy of /tmp/dcc-layout-try)** at 1300 × 900, beside #19 and #21. Adjust until the proportions match.
- [ ] **Step 4: Commit.** `R11: the plan at a fixed scale, drawn as the concept draws it`

### Task 3: the throttle and the Run trains page

**Files:**
- Modify: the throttle panel and the cab components: the name is never cut to "gp…" (it wraps); no empty dashed function slots; the concept's sizes.
- Test: bUnit for no empty slots and the whole name; the type test (Task 1) for sizes.

- [ ] **Step 1: Write the failing tests, fix, and run them.**
- [ ] **Step 2: Remake the baselines, run the full E2E, and make the comparison page.** The comparison is `docs/superpowers/screenshots/2026-12-24-r11/index.html`, showing app | prototype | concept.
- [ ] **Step 3: Commit.** `R11: the throttle as the concept draws it; baselines; the comparison`
