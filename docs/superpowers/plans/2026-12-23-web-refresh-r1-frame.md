# R1: the frame and the shared parts — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every page of the full app sits in the prototype's frame (heading bar, sidebar or phone tab bar, search row,
page title) and the shared parts later parts build pages from exist, styled exactly as the prototype.

**Architecture:** A new stylesheet `src/DCCRailway.Web/wwwroot/css/dcc.css`, loaded after `fascia.css`, holds the
prototype's parts as classes prefixed `dcc-`; `fascia.css` stays until R10 so unreached pages keep working. New style
values come from `StyleTokens` (derived from each style's accent and background, as today). The heading bar replaces
`TopBar` in `MainLayout`; the throttle app's `ThrottleLayout` keeps the old `TopBar` until R7 removes that app.

**Tech Stack:** .NET 11, Blazor WebAssembly, Radzen (kept for notifications and dialogs only), NUnit + bUnit, Playwright
(E2E).

**Spec:** `docs/superpowers/specs/2026-12-23-web-refresh-design.md`; index `2026-12-23-web-refresh-index.md`.

## Global Constraints

- The prototype (`docs/superpowers/mockups/2026-12-23-refresh/prototype.html`) is the reference for look; its CSS
  values are the values (copy them from its `<style>`, rules under `.pg`).
- Section tile colours are fixed: run `#2F6BFF`, status `#0EA5E9`, throttle `#7C4DFF`, routes `#0E9F8E`,
  accessories `#4F46E5`, roster `#C03FD0`, connections `#1F9D55`, layouts and settings `#64748B`.
- Lamps: on `#1F9D55`, off `#D42F1E`, not known a 2 px dashed `#A3ADBB` ring. Amber `#F2B230` (tint `#FDF3DC`) only for
  occupied.
- Logo: the turnout (square ends, angled leg, dark round marker with a white ring) white on a tile graded `#1BB673` to
  `#0B7A8A`, corner radius 27 of 120. Fixed colours.
- No row of tabs, buttons or chips wraps.
- Touch targets stay at least 44 px on a phone (the 2026-12-21 rule); text at least 12 px.
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`; `dotnet test … < /dev/null`.

## Review Focus

1. A layout name or a connection name far longer than the space: it ends in "…" with the full name on hover, and the bar
   never grows a second line.
2. No connections at all, and more than four: the bar shows nothing, or the count, never an overflowing row.
3. A phone narrower than 360 px: the tab bar's five tabs and the bar's Power, Find, Stop all still fit.
4. Stop all while the link is down: still pressable and says if it failed (today's behaviour must survive the rewrite).
5. Dark mode on each built-in style: every new value has a dark counterpart that keeps text at 4.5:1.

---

### Task 1: The new style values

**Files:**
- Modify: `src/DCCRailway.Web/State/StyleTokens.cs`, `src/DCCRailway.Api/Service/Config/StyleConfig.cs` (built-in
  backgrounds and radius)
- Test: `test/DCCRailway.Web.Test/StyleTokensTests.cs`

**Interfaces:**
- Produces CSS variables, light and dark: `--dcc-accent-edge` (the prototype's `accentD`), `--dcc-on-bg` (`onbg`),
  `--dcc-on-ink` (`onink`), `--dcc-soft-edge` (`softedge`), `--dcc-topbar` (`topbar`), `--dcc-track` (`track`),
  `--dcc-track-soft` (`tracksoft`), `--dcc-card` (`card`), and fixed `--dcc-lamp-on`, `--dcc-lamp-off`,
  `--dcc-lamp-unknown`, `--dcc-amber`, `--dcc-amber-tint`.

- [ ] **Step 1: Write the failing tests**

```csharp
// The prototype's hand-picked values (prototype.html, const PG), per built-in style.
[TestCase("cobalt",   "--dcc-accent-edge", "#1B3BB0")] [TestCase("cobalt",   "--dcc-on-bg", "#DCE6FF")]
[TestCase("cobalt",   "--dcc-on-ink", "#142C85")]      [TestCase("cobalt",   "--dcc-soft-edge", "#B7C6F5")]
[TestCase("cobalt",   "--dcc-topbar", "#17202B")]      [TestCase("cobalt",   "--dcc-track", "#3F4E63")]
[TestCase("orange",   "--dcc-accent-edge", "#B4460A")] [TestCase("orange",   "--dcc-topbar", "#2A2420")]
[TestCase("heritage", "--dcc-accent-edge", "#134A33")] [TestCase("heritage", "--dcc-topbar", "#16352A")]
[TestCase("transit",  "--dcc-accent-edge", "#075159")] [TestCase("transit",  "--dcc-track", "#0B7480")]
public void Built_in_styles_come_close_to_the_prototype(string id, string token, string expected) =>
    Assert.That(ChannelDistance(Token(Styles.Find(null, id), token), expected), Is.LessThanOrEqualTo(14));

[Test] public void Lamps_and_amber_are_fixed_whatever_the_style() { /* every built-in: --dcc-lamp-on #1F9D55,
   --dcc-lamp-off #D42F1E, --dcc-lamp-unknown #A3ADBB, --dcc-amber #F2B230, --dcc-amber-tint #FDF3DC */ }

[Test] public void Text_on_the_new_fills_stays_readable_light_and_dark() { /* each built-in, light and dark:
   Contrast(--dcc-on-ink, --dcc-on-bg) >= 4.5 and Contrast(--dcc-accent-edge, --dcc-soft) >= 4.5 */ }

[TestCase("cobalt", "#F2F4F8")] [TestCase("orange", "#F5F3F1")] [TestCase("heritage", "#F4EFE4")] [TestCase("transit", "#F1F5F6")]
public void Built_in_backgrounds_are_the_prototypes(string id, string bg) =>
    Assert.That(Styles.Find(null, id).Background, Is.EqualTo(bg));
```

`ChannelDistance` is the largest of the three channel differences; `Token` reads one value from `StyleTokens.Of`.

- [ ] **Step 2: Run them to see them fail**

Run: `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~StyleTokensTests < /dev/null`
Expected: FAIL (tokens missing; backgrounds differ).

- [ ] **Step 3: Implement**

Add the tokens to `StyleTokens.Of` derived with `StyleColours.Mix` from accent, background and slate (tune the mix
amounts until the tests pass; Transit's track is its accent, as its metro map already is). Built-in backgrounds become
the four values above; built-in radius becomes 8 (Transit stays 6) so buttons draw at radius − 1 and cards at radius,
as the prototype's 7 and 8.

- [ ] **Step 4: Run the tests**

Run: same as Step 2. Expected: PASS, and `StyleSheetTests`, `ThemeTests` still PASS.

- [ ] **Step 5: Commit** — `git commit -m "R1: the prototype's style values"`

### Task 2: The shared parts' stylesheet

**Files:**
- Create: `src/DCCRailway.Web/wwwroot/css/dcc.css`
- Modify: `src/DCCRailway.Web.Wasm/wwwroot/index.html` (link it after `fascia.css`),
  `src/DCCRailway.Throttle.Wasm/wwwroot/index.html` (same)
- Test: `test/DCCRailway.Web.Test/ThemeTests.cs`

**Interfaces:**
- Produces these classes, each the prototype rule of the same idea with `var(--dcc-…)` for colours:
  `dcc-b` (+ `--primary`, `--good`, `--stop`, `--danger`, `--on`, `--sm`), `dcc-tile` (+ `--sm`, `--lg`, and
  `--run`, `--status`, `--throttle`, `--routes`, `--accessories`, `--roster`, `--connections`, `--settings`),
  `dcc-lampdot` (+ `--on`, `--off`, `--unknown`), `dcc-lamp` (pill), `dcc-chip` (+ `--good`, `--amber`, `--soft`,
  `--grey`), `dcc-list` (table: fixed layout, rows 42 px, ellipsis, `tr.is-selected`, `td.is-none`),
  `dcc-card`, `dcc-item` (+ `--add`), `dcc-facts`, `dcc-field`, `dcc-input`, `dcc-seg`, `dcc-switch`, `dcc-strip`
  (+ `--fits`), `dcc-group`, `dcc-ptitle`.

- [ ] **Step 1: Write the failing test** — `Every_shell_links_dcc_css_after_fascia_css`: both `index.html` files
  contain `_content/DCCRailway.Web/css/dcc.css`, and after the `fascia.css` link.
- [ ] **Step 2: Run it** — `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~ThemeTests < /dev/null`;
  Expected: FAIL.
- [ ] **Step 3: Write `dcc.css`** from the prototype's rules (the later of two rules for the same selector wins; e.g.
  `.b` is 32 px high with radius 7, `.b.sm` 28 px with radius 6, `table.list td` 42 px high). Section colours and lamp
  colours as in Global Constraints. Below 700 px wide every `dcc-b` is at least 44 px high.
- [ ] **Step 4: Run it** — Expected: PASS.
- [ ] **Step 5: Commit** — `git commit -m "R1: the shared parts' stylesheet"`

### Task 3: Small shared components

**Files:**
- Create in `src/DCCRailway.Web/Components/Parts/`: `Lamp.razor`, `SectionTile.razor`, `Toggle.razor`,
  `Segments.razor`, `Strip.razor`, `PageHeader.razor`, `Logo.razor`
- Create: `src/DCCRailway.Web/Shell/Sections.cs`
- Test: `test/DCCRailway.Web.Test/PartsTests.cs`, `test/DCCRailway.Web.Test/SectionsTests.cs` (move the cases of
  `TopBarSectionTests` here)

**Interfaces:**
- `enum LampState { On, Off, Unknown }`; `<Lamp State="LampState" Text="string?" Pill="bool"/>` renders
  `span.dcc-lampdot.dcc-lampdot--on|off|unknown` (or the pill) with the text after it; the state is also given in words
  to screen readers.
- `enum Section { Run, Status, Throttle, Routes, Accessories, Roster, Connections, Layouts, Settings }`;
  `static class Sections { IReadOnlyList<(Section Section, string Href, string Text)> All; Section? Of(string
  relativePath); }`. Same mapping as today's `TopBar.SectionOf` except `layouts` is its own section.
- `<SectionTile Section="Section" Size="sm|md|lg"/>`: the coloured tile with that section's icon.
- `<Toggle Value="bool" ValueChanged Label="string"/>`: the `dcc-switch` look, a real checkbox underneath.
- `<Segments TValue Options="IReadOnlyList<(TValue Value, string Text)>" Value ValueChanged/>`: radio buttons in the
  `dcc-seg` look.
- `<Strip Items="IReadOnlyList<(string Key, string Text)>" Current="string" CurrentChanged AllLabel="string?"/>`:
  one line, never wraps; when the items do not fit it fades the right edge, shows ‹ › (each moves by one item) and,
  when `AllLabel` is given, an "All N ▾" menu listing every item. Measures itself through a small JS module
  `wwwroot/js/strip.js` (`fits(element) => bool`, `scrollBy(element, items)`).
- `<PageHeader Section="Section" Title="string"> actions </PageHeader>`: tile, `h1`, then the actions on the right.
- `<Logo Size="int"/>`: the logo SVG at that size.

- [ ] **Step 1: Write the failing tests**

```csharp
[TestCase(LampState.On, "dcc-lampdot--on")] [TestCase(LampState.Off, "dcc-lampdot--off")] [TestCase(LampState.Unknown, "dcc-lampdot--unknown")]
public void A_lamp_shows_its_state(LampState s, string cls)  // class present; text "Link" follows; sr text "on"/"off"/"not known"
[Test] public void Segments_pick_one_and_report_it()           // clicking "Dark line" raises ValueChanged with its value
[Test] public void A_toggle_is_a_checkbox_with_its_label()     // input[type=checkbox] labelled "Turnout numbers"
[Test] public void A_strip_that_fits_has_no_arrows_or_menu()   // JS fits => true: no ‹ ›, no "All 2 ▾", class dcc-strip--fits
[Test] public void A_strip_that_overflows_offers_arrows_and_all() // fits => false: ‹ and › present; "All 9 ▾" opens a menu of 9; picking one raises CurrentChanged
[Test] public void A_page_header_shows_tile_title_and_actions()
[Test] public void The_logo_is_the_turnout_on_green()           // svg with the gradient stops #1BB673 and #0B7A8A and a circle with fill #121A26
// SectionsTests: today's TopBarSectionTests cases, with "layouts" => Layouts; All lists the nine in the sidebar's order
```

- [ ] **Step 2: Run them** — `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~PartsTests|FullyQualifiedName~SectionsTests" < /dev/null`; Expected: FAIL.
- [ ] **Step 3: Implement** the components and `Sections`; `TopBar.SectionOf` calls `Sections.Of` until R7 removes it.
- [ ] **Step 4: Run them** — Expected: PASS.
- [ ] **Step 5: Commit** — `git commit -m "R1: lamps, tiles, toggles, segments, strip, page header, logo"`

### Task 4: The logo as the app's icons

**Files:**
- Modify: `src/DCCRailway.Web.Wasm/wwwroot/favicon.svg`; create `icon-192.png`, `icon-512.png`,
  `apple-touch-icon.png` there (rendered from the SVG once with headless Chrome; commit the PNGs), and
  `manifest.webmanifest` if it has none; link the touch icon and manifest in `index.html`
- Test: `test/DCCRailway.Web.Test/ThemeTests.cs`

- [ ] **Step 1: Failing test** — `The_app_icon_is_the_logo`: `favicon.svg` contains `#1BB673` and `#0B7A8A`; the
  manifest lists the 192 and 512 icons and they exist; `index.html` links `apple-touch-icon.png`.
- [ ] **Step 2: Run it** — Expected: FAIL.
- [ ] **Step 3: Make the files.**
- [ ] **Step 4: Run it** — Expected: PASS.
- [ ] **Step 5: Commit** — `git commit -m "R1: the logo as the app icon"`

### Task 5: The heading bar

**Files:**
- Create: `src/DCCRailway.Web/Shell/HeadingBar.razor`, `src/DCCRailway.Web/Shell/LayoutSwitcher.razor`
- Modify: `src/DCCRailway.Web/Shell/MainLayout.razor` (HeadingBar in place of TopBar)
- Test: `test/DCCRailway.Web.Test/HeadingBarTests.cs` (move the top-bar power and Stop all tests from `ShellTests`)

**Interfaces:**
- Consumes `Logo`, `Lamp`, `Sections`.
- `HeadingBar` shows, left to right: `Logo` (26) and "DCCRailway"; `LayoutSwitcher`; a gap; the connection lamps; the
  clock; the power button; Stop all; Sign out when a token is used. 46 px high, `--dcc-topbar` behind.
- Connection lamps: up to four, each `Lamp` + name (green linked, red not, grey not known). More than four: one count
  `● n linked` plus `● n not` when any are not, as a link to `connections`.
- Clock: `HH:mm` from the injected `TimeProvider`, local time, updated each minute.
- Power: one button showing the state: "Power on" (`dcc-b--good`), "Power off" (`dcc-b--danger`), "Power partly on",
  "Power not known" (plain); its accessible name adds what a tap does ("Power on — tap to turn off"). Usable when it is
  today. Stop all: `dcc-b--stop`, always usable when there is a railway; failures shown as today.
- `LayoutSwitcher`: "<layout name> ▾" opening a menu of the server's layout sets (`IRailwayServer.LayoutsAsync`),
  the current one ticked; picking one switches (`SwitchLayoutAsync`) as the Layouts page does; last item "Manage
  layouts…" goes to `layouts`. With no sets (the server started without them) the menu holds the current name and
  "Manage layouts…".
- Below 700 px: the bar shows the logo, Power (icon only, named), Find (opens the quick-actions bar), Stop all.

- [ ] **Step 1: Failing tests**

```csharp
[Test] public void The_bar_shows_logo_name_switcher_clock_power_and_stop_all()
[Test] public void Up_to_four_connections_each_get_a_lamp()                 // 3 connections => 3 lamps with names
[Test] public void More_than_four_connections_become_a_count_linking_to_connections() // 6 (5 live, 1 down) => "5 linked", "1 not", href "connections"
[Test] public void The_clock_shows_hours_and_minutes()                     // FakeTimeProvider 10:42 => "10:42"; +1 min => "10:43"
[TestCase(Power.On, "Power on", "dcc-b--good")] [TestCase(Power.Off, "Power off", "dcc-b--danger")]
public void The_power_button_shows_the_state(Power p, string text, string cls)
[Test] public void Stop_all_works_with_the_link_down_and_says_if_it_failed()  // moved from ShellTests
[Test] public void The_switcher_lists_layout_sets_and_switches()            // fake server with "Test", "Demo"; pick "Test" => SwitchLayoutAsync("…/test")
[Test] public void The_switcher_without_sets_offers_manage_layouts()
[Test] public void A_long_layout_name_is_cut_with_its_full_name_on_hover()   // title attribute holds the full name; class makes it ellipsis
```

- [ ] **Step 2: Run them** — `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~HeadingBarTests < /dev/null`; Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them, and `ShellTests`** — Expected: PASS.
- [ ] **Step 5: Commit** — `git commit -m "R1: the heading bar and the layout switcher"`

### Task 6: The sidebar, the phone tab bar, the search row

**Files:**
- Create: `src/DCCRailway.Web/Shell/Sidebar.razor`, `src/DCCRailway.Web/Shell/TabBar.razor`,
  `src/DCCRailway.Web/Shell/SearchRow.razor`
- Modify: `src/DCCRailway.Web/Shell/MainLayout.razor`
- Test: `test/DCCRailway.Web.Test/FrameTests.cs`

**Interfaces:**
- Consumes `Sections`, `SectionTile`.
- `MainLayout` body: heading bar on top; under it the sidebar (184 px, padding 14 8 10) and the main column (padding
  14 16, rows 10 px apart). The main column starts with `SearchRow`, then the page.
- `Sidebar`: Run trains, Status, Throttle, Routes, Accessories, Roster; the group label "Set up"; Connections,
  Layouts, Settings. Rows 36 px, each a link with its tile; the current section `aria-current="page"` and the
  `is-current` look (soft fill, soft edge, bold).
- `TabBar` (below 700 px, in place of the sidebar, fixed to the bottom): Run, Throttle, Status, Routes, More; More
  opens a sheet with the rest of the sections.
- `SearchRow`: a 36 px search box, full width of the main column, placeholder "Find or do anything: a loco, turnout,
  route, setting…", a ⌘K hint (Ctrl K off a Mac); ⌘K or Ctrl K focuses it. What it finds and does is R6; until then
  it lists sections whose names match and opens the one picked.

- [ ] **Step 1: Failing tests**

```csharp
[Test] public void The_sidebar_lists_the_sections_in_order_with_set_up_last()
[TestCase("roster/gp9", "Roster")] [TestCase("layouts", "Layouts")] [TestCase("accessories/turnouts/t1", "Accessories")]
public void The_current_section_is_marked(string path, string text)
[Test] public void The_tab_bar_has_run_throttle_status_routes_and_more()   // More lists Accessories, Roster, Connections, Layouts, Settings
[Test] public void Ctrl_k_focuses_the_search_box()
[Test] public void The_search_box_finds_sections_until_quick_actions_arrive()  // type "rost" => "Roster"; pick => navigates to roster
```

- [ ] **Step 2: Run them** — `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~FrameTests < /dev/null`; Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run them** — Expected: PASS.
- [ ] **Step 5: Commit** — `git commit -m "R1: sidebar, tab bar and search row"`

### Task 7: The measuring check

**Files:**
- Create: `test/DCCRailway.Web.E2E/LayoutRules.cs` (the reusable check), `test/DCCRailway.Web.E2E/FrameRulesTests.cs`

**Interfaces:**
- `static class LayoutRules` with `Task<IReadOnlyList<string>> CheckAsync(IPage page)` returning broken rules as
  sentences (empty when all hold). Rules: (1) the search box's left edge equals the left edge of the first box below it
  (±1 px); (2) the sidebar's first item's top equals the search box's top (±1 px); (3) no `.dcc-strip`, `.dcc-ptitle`,
  table header or button row is taller than one line (height ≤ its line box + 2 px) or wider than its parent;
  (4) no element inside `.dcc-page` sticks out past its card or the main column's right edge; (5) cells in tables with
  the same `data-kind` have the same column widths on the page.
- Later parts call `LayoutRules.CheckAsync` for each page they build.

- [ ] **Step 1: Failing test** — `FrameRulesTests.Every_section_page_keeps_the_rules`: for each of the nine section
  pages at 1300 × 900, `CheckAsync` returns nothing; at 390 × 844 the tab bar is visible, the sidebar is not, and no
  horizontal scroll exists.
- [ ] **Step 2: Run it** — `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter FullyQualifiedName~FrameRulesTests < /dev/null`;
  Expected: FAIL until Tasks 5 and 6 are in (then PASS); if it fails after them, fix the frame, not the rule.
- [ ] **Step 3: Implement `LayoutRules`** with `page.EvaluateAsync` and `getBoundingClientRect`.
- [ ] **Step 4: Run it** — Expected: PASS.
- [ ] **Step 5: Commit** — `git commit -m "R1: the measuring check"`

### Task 8: Finish

- [ ] Update `docs/superpowers/STATUS.md`: R1 done, what it produced, next R2.
- [ ] Run `./scripts/test.sh` (expected: all pass) and `./scripts/test.sh --e2e` (expected: all pass except
  `LookChecks` screenshots, which are remade with `--update-screenshots` after looking at them).
- [ ] Commit, fast-forward main, test, push; remove the worktree and delete the branch.
