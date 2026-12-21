# Styling step 3: the Status board, implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** the Status board (`/status`, where the app opens) in the agreed look:
- state colours that follow the spec (amber only for occupied, a soft fill and accent border for selected, red only for stopping);
- the board as a grid of cards;
- the light top bar from the mock-up.

**Architecture:**
- Most of the old palette is already defined once, as tokens in `fascia.css` (`--dcc-thrown-*`, `--dcc-unknown-*`, `--dcc-active-*`, `--dcc-occupied-*`, 39 uses). Repointing those tokens restyles every chip on every page at once, so pages left for step 4 already agree with the board.
- The board's layout is plain CSS grid, following step 2's Run trains grid.
- The top bar keeps its markup and behaviour. It gains a power lamp, and its CSS changes from dark to light.

**Tech Stack:** .NET 11, Blazor WASM (`src/DCCRailway.Web`), plain CSS (`wwwroot/css/fascia.css`), NUnit + bUnit, Playwright e2e.

**Spec:** `docs/superpowers/specs/2026-12-21-web-look-design.md`.
- The spec has no Status mock-up. This step applies its Principles to the board, using the mock-up's header, cards and secondary buttons (`docs/superpowers/mockups/2026-12-21-look/Main.dc.html`, lines 28–48 and 193–215) as the pattern.

## Global Constraints

- No black: text `#15202E`, muted `#526072`.
- Fonts: Barlow for body text; Barlow Semi Condensed for headings, numbers and labels.
- Use the full width, with no large side margins. Use a grid whose edges line up, and make it one column below 1100 px.
- Red `#D42F1E` only for Stop, Stop all and Emergency stop.
- Amber `#F2B230` only for an occupied block.
- Touch targets at least 44 px; text at least 13 px with a contrast of at least 4.5:1.
- Selected states: a soft fill with a 2 px accent border. No underlines, and no tabs whose sides curve up.
- Every colour a style changes comes from the style tokens (`--dcc-accent`, `--dcc-accent-ink`, `--dcc-accent-text`, `--dcc-soft`, `--dcc-panel`, `--dcc-panel-2`, `--dcc-line`, `--dcc-text`, `--dcc-muted`, `--dcc-radius`, `--dcc-radius-big`, `--dcc-shadow`). Text on the accent uses `--dcc-accent-ink`. Accent-coloured text uses `--dcc-accent-text`, never `--dcc-accent`.
- Words carry every state; colour never carries one alone.
- Commands:
  - every dotnet command needs `export PATH=$HOME/.dotnet:$PATH` first and `< /dev/null` after;
  - the Web tests are `dotnet test test/DCCRailway.Web.Test`;
  - the full run is `./scripts/test.sh`;
  - the browser tests are `./scripts/test.sh --e2e`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **The link lost:** every chip says not known and is grey and dashed. The banner is grey. Nothing on the page is amber, because amber means occupied. (Task 1, RF1.)
2. **A style whose accent is light (Signal orange `#F26B1D`):**
   - links, the focus ring, a thrown chip's border and the pressed area chip stay readable, because they use `--dcc-accent-text`;
   - the current page in the top bar is filled with the accent, with `--dcc-accent-ink` text. (Tasks 1 and 4, RF2.)
3. **A layout with no locos** (no Trains moving section): Connections spans the whole row, with no empty half-card beside it. (Task 3, RF3.)
4. **A 300-turnout layout at 1099 px and on a 390 px phone:** the Turnouts card spans the full width, its chips wrap, and nothing scrolls sideways. (Task 3, RF4.)
5. **Keyboard focus on the light top bar:** the old light-on-dark ring would vanish on white. The top bar's focus ring is the page's ring, `--dcc-accent-text`. (Task 4, RF5.)

---

### Task 1: State colours

**Files:**
- Modify: `src/DCCRailway.Web/wwwroot/css/fascia.css`:
  - the `:root` palette, lines ~79–93, and `--rz-link-color`;
  - the `.dcc-chip--unknown`, `.dcc-chip--set`, `.dcc-chip--faulted` and `.dcc-banner` rules, lines ~400–495.
- Modify: `README.md`, the Status board section (line ~1014).
- Test: `test/DCCRailway.Web.Test/ThemeTests.cs`.

**Interfaces:**
- Consumes: the style tokens, and the existing `Resolve(Declarations(), property)` and `StripComments` helpers in ThemeTests.
- Produces: the token values below, which Tasks 2–4 rely on:
  - thrown and active are the style's soft fill and accent text;
  - not known is muted on `--dcc-panel-2`;
  - occupied is amber.

- [ ] **Step 1: Write the failing tests.** In ThemeTests:
  - Change the `Theme_sets_the_palette` cases:
    - `--dcc-thrown-tint` `#E5EAFC`;
    - `--dcc-thrown-border` `#2952E3`;
    - `--dcc-unknown-ink` `#526072`;
    - `--dcc-unknown-tint` `#F6F8FB`.
  - Add cases:
    - `--dcc-active-tint` `#E5EAFC`;
    - `--dcc-active-border` `#2952E3`;
    - `--dcc-occupied-tint` `#FCF0D6`;
    - `--dcc-occupied-border` `#F2B230`.
  - Add these tests:

```csharp
[Test] // RF2: accent-coloured text uses the text shade, which is readable on every style
public void Links_and_thrown_borders_use_the_accent_text_shade() {
    var declared = Declarations();
    Assert.Multiple(() => {
        Assert.That(declared["--rz-link-color"], Is.EqualTo("var(--dcc-accent-text)"));
        Assert.That(declared["--dcc-thrown-border"], Is.EqualTo("var(--dcc-accent-text)"));
    });
}

[Test] // RF1: amber means occupied, so nothing else may use it
public void Amber_is_only_for_occupied() {
    var css = StripComments(File.ReadAllText(Repo.FasciaCss));
    foreach (Match rule in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")) {
        var (selector, body) = (rule.Groups[1].Value.Trim(), rule.Groups[2].Value);
        if (selector.StartsWith(":root")) continue;
        if (body.Contains("--dcc-occupied") || body.Contains("#F2B230", StringComparison.OrdinalIgnoreCase))
            Assert.That(selector, Does.Contain("occupied").Or.Contain("dcc-panel"), $"{selector} uses amber");
    }
}

[Test]
public void A_chip_not_known_is_dashed_and_a_set_route_has_a_dark_outline() {
    var css = StripComments(File.ReadAllText(Repo.FasciaCss));
    string Rule(string s) => Regex.Match(css, Regex.Escape(s) + @"\s*\{([^}]*)\}").Groups[1].Value;
    Assert.Multiple(() => {
        Assert.That(Rule(".dcc-chip--unknown"), Does.Contain("border-style: dashed"));
        Assert.That(Rule(".dcc-chip--set"), Does.Contain("border: 3px solid var(--dcc-text)"));
        Assert.That(Rule(".dcc-chip--faulted"), Does.Not.Contain("--dcc-stop"), "red fills are for stopping");
    });
}
```

- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~ThemeTests"`.
  - Expected: the changed palette cases and the three new tests FAIL.

- [ ] **Step 3: Repoint the tokens and rules in `fascia.css`.**
  - Palette tokens:
    - `--dcc-thrown-tint: var(--dcc-soft)`;
    - `--dcc-thrown-border: var(--dcc-accent-text)`;
    - `--dcc-unknown-ink: var(--dcc-muted)`;
    - `--dcc-unknown-tint: var(--dcc-panel-2)`;
    - `--dcc-active-tint: var(--dcc-soft)`;
    - `--dcc-active-border: var(--dcc-accent-text)`;
    - `--dcc-occupied-tint: #FCF0D6`;
    - `--dcc-occupied-border: #F2B230`;
    - `--rz-link-color: var(--dcc-accent-text)`.
  - Rules:
    - `.dcc-chip--unknown` adds `border-style: dashed`.
    - `.dcc-chip--set` becomes its own rule, split from `--on`: `border: 3px solid var(--dcc-text); background-color: var(--dcc-panel);`. This matches the spec's route with "a dark outline".
    - `.dcc-chip--faulted`: `border-color: var(--dcc-text); background-color: var(--dcc-panel); color: var(--dcc-error)`.
    - `.dcc-banner`'s left bar uses `var(--dcc-muted)`.
  - Rewrite the old comments that say "amber" for not known.
  - Any other rule the new test flags as using amber outside "occupied" must move to the unknown or muted tokens.

- [ ] **Step 4: Run the Web suite.**
  - Run: `dotnet test test/DCCRailway.Web.Test`.
  - Expected: all PASS. Fix any older test that pinned the old colours by changing it to the new values; ledger each one.

- [ ] **Step 5: Update the README.** In the Status board section, add one sentence after "nothing depends on colour alone":
  > Occupied blocks are amber, a state not known is grey with a dashed border, a thrown turnout or a light that is on takes the style's colour, and a set route has a dark outline.

- [ ] **Step 6: Commit** with the message `status: state colours (amber only for occupied, grey for not known)`.

### Task 2: The board's controls

**Files:**
- Modify: `fascia.css`: `.dcc-area-chip[aria-pressed="true"]`, `.dcc-switch-input` (checked), and a new `.dcc-button--plain`.
- Modify: `src/DCCRailway.Web/Pages/Status.razor`: the Reset all turnouts button gets `dcc-button--plain`.
- Modify: `src/DCCRailway.Web/Components/Panels/WholeLayout.razor`: "Open on Run trains" swaps `dcc-button--quiet` for `dcc-button--plain`.
- Test: `test/DCCRailway.Web.Test/StatusPageTests.cs`, `ThemeTests.cs`.

**Interfaces:**
- Produces: `.dcc-button--plain`, the mock-up's secondary button. Task 4 uses it for the top bar's power and sign-out buttons:

```css
.dcc-button--plain { background: var(--dcc-panel-2); border: 1px solid var(--dcc-line); color: var(--dcc-text); border-radius: var(--dcc-radius); }
```

- [ ] **Step 1: Write the failing tests.**
  - StatusPageTests: `Reset_all_turnouts_is_a_plain_button`. Assert that `button.dcc-reset-turnouts` has the class `dcc-button--plain`.
  - ThemeTests: `The_pressed_area_and_the_switch_use_the_accent`. Read the rules:
    - `.dcc-area-chip[aria-pressed="true"]` contains `background-color: var(--dcc-soft)`, `border-color: var(--dcc-accent)` and `color: var(--dcc-text)`;
    - `.dcc-switch-input:checked::before` contains `background-color: var(--dcc-accent)`;
    - `.dcc-button--plain` contains `background: var(--dcc-panel-2)` and `border: 1px solid var(--dcc-line)`.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~Reset_all_turnouts_is_a_plain|FullyQualifiedName~pressed_area"`.
  - Expected: FAIL.
- [ ] **Step 3: Change the CSS and markup.**
  - The pressed area chip keeps its check mark, because the fill is not the only sign.
  - The pressed area chip's border stays 2 px.
  - The search input's border becomes `1px solid var(--dcc-line)`, with radius `var(--dcc-radius)`.
  - The confirm bar's left bar uses `var(--dcc-accent)`.
- [ ] **Step 4: Run the Web suite.** Expected: all PASS.
- [ ] **Step 5: Commit** with the message `status: the controls in the new look`.

### Task 3: The board as a grid of cards

**Files:**
- Modify: `src/DCCRailway.Web/Pages/Status.razor`.
- Modify: `fascia.css`: new `.dcc-status-grid` and `.dcc-card` rules, next to step 2's `.dcc-run-grid`.
- Modify: `README.md`, the Status board section.
- Test: `test/DCCRailway.Web.Test/StatusPageTests.cs`, and new `test/DCCRailway.Web.E2E/StatusGridTests.cs`.

**Interfaces:**
- Consumes: TrainsMoving (`section.dcc-board-section#dcc-trains`), WholeLayout (`section.dcc-whole-layout`), StatusSummary (`p.dcc-counts`).
- Produces:
  - the page markup `div.dcc-status-page > div.dcc-status-grid`. Its children, in reading order:
    1. `div.dcc-status-head`: the h1 and the counts;
    2. `div.dcc-card.dcc-status-controls`: the controls, the live region and the confirm bar;
    3. the WholeLayout section, as a `.dcc-card` (when it renders);
    4. the Connections section, as a `.dcc-card`, with `dcc-status-wide` when there are no locos;
    5. the TrainsMoving card;
    6. a `.dcc-card` for each grouped section.
  - `.dcc-card`: the mock-up's card. Add it to the selector list of step 2's card rule (`.dcc-run-plan, .dcc-run-moving, .dcc-run-throttle > .dcc-throttle`); don't copy the rule.

- [ ] **Step 1: Write the failing tests** in StatusPageTests:

```csharp
[Test]
public async Task The_board_is_a_grid_of_cards() {
    var cut = await RenderBoardAsync();   // the fixture's usual render: connections, locos, turnouts, routes, blocks, signals
    var grid = cut.Find(".dcc-status-page > .dcc-status-grid");
    Assert.Multiple(() => {
        Assert.That(grid.Children[0].ClassList, Does.Contain("dcc-status-head"));
        Assert.That(grid.Children[0].QuerySelector("h1")!.TextContent.Trim(), Is.EqualTo("Layout status"));
        Assert.That(grid.Children[1].ClassList, Does.Contain("dcc-card").And.Contain("dcc-status-controls"));
        Assert.That(cut.FindAll(".dcc-status-grid > .dcc-board-section").All(s => s.ClassList.Contains("dcc-card")), Is.True);
        Assert.That(cut.Find("#dcc-connections").ClassList, Does.Not.Contain("dcc-status-wide"));
    });
}

[Test] // RF3
public async Task With_no_locos_connections_takes_the_whole_row() {
    var cut = await RenderBoardAsync(locos: []);
    Assert.That(cut.Find("#dcc-connections").ClassList, Does.Contain("dcc-status-wide"));
}

[Test] // RF4
public void Only_connections_and_trains_moving_share_a_row_and_one_column_below_1100_px() {
    var css = File.ReadAllText(Repo.FasciaCss);
    Assert.Multiple(() => {
        Assert.That(css, Does.Contain(".dcc-status-grid > #dcc-connections:not(.dcc-status-wide), .dcc-status-grid > #dcc-trains { grid-column: auto; }"));
        Assert.That(Regex.IsMatch(css, @"@media \(max-width: 1099px\) \{[^@]*\.dcc-status-grid \{ grid-template-columns: minmax\(0, 1fr\); \}"), Is.True);
    });
}
```

  - Use the fixture's existing helper for rendering the board under the name it already has. If it has no `locos` argument, add one; ledger it.

- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~StatusPageTests"`.
  - Expected: the 3 new tests FAIL.

- [ ] **Step 3: Build the grid.**
  - CSS:

```css
.dcc-status-grid { display: grid; grid-template-columns: minmax(0, 1fr) minmax(0, 1fr); gap: 18px; align-items: stretch; padding: 2px 4px 8px; }
.dcc-status-grid > * { grid-column: 1 / -1; min-width: 0; }
.dcc-status-grid > #dcc-connections:not(.dcc-status-wide), .dcc-status-grid > #dcc-trains { grid-column: auto; }
.dcc-status-grid .dcc-board-section { margin: 0; }
@media (max-width: 1099px) { .dcc-status-grid { grid-template-columns: minmax(0, 1fr); } .dcc-status-grid > * { grid-column: auto; } }
```

  - Markup: Connections and Trains moving share a row, so their bottoms line up. Every grouped section spans the row, so a 300-turnout section uses the full width.
  - The h1 uses step 2's `.dcc-run-title` size (30 px). Give the head the class `dcc-run-title` or a shared rule; don't copy the values.
  - TrainsMoving is a shared component, so pass the card class from the page: add a `[Parameter] public string? Class` to TrainsMoving, appended to `dcc-board-section`. Run trains passes nothing.
  - Remove `.dcc-page` from the Status page's root, as Run trains did, so the page uses the full width.
- [ ] **Step 4: Run the Web suite.** Expected: all PASS.
- [ ] **Step 5: Write the browser test** `StatusGridTests` with the existing demo server fixture:
  - `Connections_and_trains_moving_line_up` (1400×900): the two cards have the same `top` and the same `bottom`, each within 1 px.
  - `Below_1100_px_it_is_one_column` (1099×900): Connections' `right` is within 30 px of the Turnouts card's `right`, and `document.documentElement.scrollWidth` ≤ 1099 (RF4).
  - `An_occupied_block_is_amber`:
    1. `POST /api/sim/blocks/A {"occupied":true}`, as AccessoriesTests does.
    2. The chip for block A has the class `dcc-chip--occupied` and computed `border-top-color` `rgb(242, 178, 48)`.
    3. Take a screenshot to `status-desktop.png`, through `SmokeTests.Screenshot`.
- [ ] **Step 6: Run the browser tests.**
  - Run: `./scripts/test.sh --e2e`.
  - Expected: all PASS, including the existing Status phone and 300-turnout tests (RF4).
  - Look at `status-desktop.png` and `status-phone.png`.
- [ ] **Step 7: Update the README.** In the Status board section, change the description of the line of counts:
  > The page is a grid of cards: the counts and the controls across the top, Connections beside Trains moving, then a card for each kind across the page; under 1100 px wide the cards stack in one column.
- [ ] **Step 8: Commit** with the message `status: the board as a grid of cards`.

### Task 4: The light top bar

**Files:**
- Modify: `src/DCCRailway.Web/Shell/TopBar.razor`: a brand mark and a power lamp.
- Modify: `fascia.css`: the `.dcc-topbar*`, `.dcc-nav*`, `.dcc-brand*`, `.dcc-layout-name` and `.dcc-topbar :focus-visible` rules (lines ~200–340), and `--rz-header-*`.
- Modify: `README.md` (the top bar sentence, line ~972); `docs/superpowers/STATUS.md`.
- Test: `test/DCCRailway.Web.Test/ShellTests.cs`, `ThemeTests.cs`; `test/DCCRailway.Web.E2E/StatusGridTests.cs`.

**Interfaces:**
- Consumes: `.dcc-button--plain` (Task 2); `TopBar`'s `PowerText` / `_view.Power` (`Power.On`, `Off`, `PartlyOn`, otherwise not known).
- Produces: `private string PowerLamp` in TopBar, which returns `"on"`, `"off"`, `"partly"` or `"unknown"`.

- [ ] **Step 1: Write the failing tests.**
  - ShellTests, `The_power_has_a_lamp_beside_its_words`:
    - `.dcc-topbar .dcc-power-state` contains `span.dcc-power-lamp[aria-hidden=true]`;
    - with the fixture's power on, it has the class `dcc-power-lamp--on`;
    - with the power not known, it has `dcc-power-lamp--unknown`;
    - the words are unchanged ("Power on", "Power not known").
  - ShellTests, `The_brand_has_its_mark`: `.dcc-brand-block svg.dcc-brand-mark[aria-hidden=true]`.
  - ShellTests, `The_current_page_is_marked_for_screen_readers`: on `/status`, the Status nav link has `aria-current="page"`. NavLink sets it; this test pins it now that the underline is gone.
  - ThemeTests, `The_top_bar_is_light_and_the_current_page_is_filled` (RF2, RF5):
    - the `.dcc-topbar {` rule contains `background-color: var(--dcc-panel)` and `border-bottom: 1px solid var(--dcc-line)`;
    - `.dcc-nav-link.active` contains `background-color: var(--dcc-accent)` and `color: var(--dcc-accent-ink)`, with no `text-decoration: underline`;
    - the CSS has no `.dcc-topbar :focus-visible` rule, so the page's ring (`--dcc-thrown-border`, now the accent text) applies.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~ShellTests|FullyQualifiedName~ThemeTests"`.
  - Expected: the 4 new tests FAIL.
- [ ] **Step 3: Change the markup.**
  - The brand mark is the mock-up's 34 px svg:
    - a rect filled with `var(--dcc-accent)`, `rx` equal to the radius;
    - two circles in `var(--dcc-accent-ink)`;
    - set the fills with CSS classes, so the style colours them.
  - The lamp: `<span class="dcc-power-lamp dcc-power-lamp--@PowerLamp" aria-hidden="true"></span>` inside `.dcc-power-state`, before the words.
  - The power and sign-out buttons get `dcc-button--plain` alongside `dcc-topbar-button`.
  - Stop all stays red.
- [ ] **Step 4: Change the CSS.** Follow the mock-up's header:
  - the bar: background `var(--dcc-panel)`, a `1px solid var(--dcc-line)` bottom border, text `var(--dcc-text)`, padding `10px 20px`, gap `10px 18px`;
  - nav links: 44 px high, padding `0 12px`, radius `var(--dcc-radius)`, 15 px, weight 600, no underline;
  - the active link: `background-color: var(--dcc-accent); color: var(--dcc-accent-ink)`;
  - the layout name: 13 px, `var(--dcc-muted)`;
  - the lamp: 12 px round:
    - `--on`: fill `#2BB673` (the mock-up's power-on green);
    - `--partly`: a 2 px `#2BB673` ring;
    - `--off`: fill `var(--dcc-muted)`;
    - `--unknown`: a 2 px dashed `var(--dcc-muted)` ring;
  - `--rz-header-background-color: var(--dcc-panel)`; `--rz-header-color: var(--dcc-text)`;
  - delete the `.dcc-topbar :focus-visible` rule;
  - keep the phone rules (`@media (max-width: 40rem)`) as they are.
- [ ] **Step 5: Run the Web suite.** Expected: all PASS. Old ShellTests that pinned dark-bar classes change to the new ones; ledger each change.
- [ ] **Step 6: Add the browser test** `The_top_bar_is_light` to StatusGridTests:
  - the computed `background-color` of `.dcc-topbar` is `rgb(255, 255, 255)`;
  - the Status link's computed `background-color` is the Cobalt accent `rgb(41, 82, 227)`;
  - with a 390×844 viewport, `scrollWidth` ≤ 390;
  - take a screenshot to `status-phone.png`.
- [ ] **Step 7: Run everything.**
  - Run: `./scripts/test.sh`, then `./scripts/test.sh --e2e`.
  - Expected: all PASS.
  - Look at `status-desktop.png`, `status-phone.png`, `panel-main-line.png` and `throttle-phone.png`, since the top bar is on every page.
- [ ] **Step 8: Update the docs.**
  - README: change the top bar sentence (line ~972) to:
    > in its top bar the layout's name, the pages (the one open filled in the style's colour), the power with a lamp and a button to turn it on or off, and a Stop all
  - STATUS.md:
    - mark step 3 done (state colours, the board as cards, the light top bar);
    - make step 4 (the editing pages) next;
    - list under step 4 that `.dcc-button`'s dark default and `.dcc-button--danger`'s red are still to restyle.
- [ ] **Step 9: Commit** with the message `shell: the light top bar; docs`.
