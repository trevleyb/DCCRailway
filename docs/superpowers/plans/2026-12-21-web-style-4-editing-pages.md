# Styling step 4: the editing pages, implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** bring the editing pages into the agreed look: Accessories, Routes, Roster (locos, rolling stock, trains), Connections, Settings and its pages, the item forms, and the panel editor.
- They get one button system, fields that look alike, tabs in the selected style, lists and forms as cards, and no colour left from the old palette.

**Architecture:**
- Almost all of this is shared CSS in `src/DCCRailway.Web/wwwroot/css/fascia.css`. The pages already share a handful of classes:
  - `.dcc-button` and its modifiers;
  - `.dcc-form`, `.dcc-field`, `.dcc-input` and `.dcc-select-label`;
  - `.dcc-look-row`;
  - the roster's and Radzen's tabs;
  - the Radzen data grid.
- Restyling those classes, and the Radzen variables behind them, restyles every page at once.
- Markup changes are few:
  - every `RadzenFormField` gets `AllowFloatingLabel="false"`;
  - links that only go to another page become quiet buttons;
  - lit panel buttons take a CSS class.

**Tech Stack:** .NET 11, Blazor WASM, Radzen.Blazor 13.7.0 (`material-base.css`), plain CSS, NUnit + bUnit, Playwright e2e.

**Spec:** `docs/superpowers/specs/2026-12-21-web-look-design.md`.
- The spec has no mock-up of an editing page. This step applies its Principles, using the patterns already built in steps 1–3:
  - the mock-up's card;
  - its secondary button (`.dcc-button--plain`);
  - the selected style of the Run trains panel tabs (`.dcc-panel-tab[aria-pressed="true"]`).

## What the pages look like now

Screenshots taken at 1400 px and 390 px before writing this plan showed these problems:

1. **Buttons:**
   - every `.dcc-button` is a dark slate fill;
   - a link styled as a button is underlined ("Add a turnout", "Appearance");
   - Remove has a red border.
2. **Tabs:** the Accessories tabs (Radzen) and the Roster tabs are underlined.
3. **Fields:**
   - Radzen fields have floating labels, while the plain fields beside them have labels above;
   - on the turnout form, the Feedback label overlaps its "None" (the "none" choice's value is empty, so the label never floats);
   - empty Radzen fields (Owner, Era, Note) show their label inside the box.
4. **Links and checkboxes:**
   - plain links are the browser's default blue (`Back to Settings`, `Back to the list`);
   - checkboxes are the browser's blue.
5. **Settings lists:** in the Settings and Plan settings lists, a row's Edit button stretches across half the row. `.dcc-look-row` is a fixed three-column grid, but its rows have two to four children.
6. **The panel editor:** the pressed tool, the canvas selection, the tray and the Plan check links use the old fixed blues `#1B57A0` and `#D6E6FA`.
7. **SVG colours:** `Svg.cs` still holds old colours. A lit panel button is green `#2E6B2A`, and the surface `#F7F8F4` and ink `#17262B` are from before step 1.
8. **No cards:** nothing sits in a card. The forms and lists float on the page background.

## Global Constraints

- No black: text `#15202E`, muted `#526072`.
- Fonts: Barlow for body text; Barlow Semi Condensed for headings, numbers and labels.
- Red `#D42F1E` only for Stop, Stop all and Emergency stop. Red error text (`--dcc-error`) stays allowed, as it was on step 3's faulted chip.
- Amber `#F2B230` only for an occupied block.
- Touch targets at least 44 px; text at least 13 px with a contrast of at least 4.5:1.
- Selected states: a soft fill with a 2 px accent border. No underlines, and no tabs whose sides curve up.
- Every colour a style changes comes from the style tokens.
  - Text on the accent uses `--dcc-accent-ink`.
  - Accent-coloured text uses `--dcc-accent-text`.
- Commands:
  - every dotnet command needs `export PATH=$HOME/.dotnet:$PATH` first and `< /dev/null` after;
  - the Web tests are `dotnet test test/DCCRailway.Web.Test`;
  - the full run is `./scripts/test.sh`;
  - the browser tests are `./scripts/test.sh --e2e`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **The stop buttons after `.dcc-button` turns accent.**
   - Throttle Stop, a moving loco's Stop and Emergency stop also carry `.dcc-button`. They must stay red, `rgb(212, 47, 30)`, on every style.
   - Nothing else may fill with red. (Task 1, RF1.)
2. **A light accent (Signal orange `#F26B1D`):** a primary button's text uses `--dcc-accent-ink`, which step 1 picks for contrast, never white by default. (Task 1, RF2.)
3. **A disabled button** (Save while saving, Place here with nothing picked) still reads as disabled once the button is accent. (Task 1, RF3.)
4. **Forms on a 390 px phone:** the turnout, the loco and the panel editor have no sideways scroll. The editor's canvas scrolls inside its own box. (Task 5, RF4.)
5. **No colour from the old palette is left**, so a style change reaches everything: `#1B57A0`, `#D6E6FA`, `#17262B`, `#8A4B00`, `#FFF4D6`, `#2E6B2A`, `#DCEFD5`, `#F7F8F4`, `#9E2A5B` and `#F7DCE5` appear nowhere in `fascia.css`, `.razor` or `.cs` under `src/DCCRailway.Web`. (Task 4, RF5.)

---

### Task 1: One button system

**Files:**
- Modify: `fascia.css`: `.dcc-button` (line ~382), `.dcc-button--plain`/`--quiet` (~804), `.dcc-button--danger` (~1052).
- Modify: `src/DCCRailway.Web/Pages/Settings.razor` and `PlanSettings.razor`: the links "Appearance", "Plan settings" and "Import a file" become `dcc-button dcc-button--quiet`.
- Test: `test/DCCRailway.Web.Test/ThemeTests.cs`, `SettingsPageTests` (or whichever fixture renders `/settings`; find it with grep).

**Interfaces:**
- Produces three kinds of button, which later tasks use:
  - `.dcc-button`, the primary: fill `var(--dcc-accent)`, text `var(--dcc-accent-ink)`;
  - `.dcc-button--quiet` and `.dcc-button--plain`, identical: fill `var(--dcc-panel-2)`, `1px solid var(--dcc-line)`, text `var(--dcc-text)`;
  - `.dcc-button--danger`: the quiet look with its text in `var(--dcc-error)`.
- Rule for which one: making or saving something uses the primary ("Save", "Add a turnout"); going to another page, cancelling or a second choice uses quiet.

- [ ] **Step 1: Write the failing tests** in ThemeTests:

```csharp
[Test] // RF2, RF3
public void A_primary_button_is_the_accent_with_its_ink_and_dims_when_disabled() {
    var css = StripComments(File.ReadAllText(Repo.FasciaCss));
    string Rule(string s) => Regex.Match(css, "(?m)^" + Regex.Escape(s) + @"\s*\{([^}]*)\}").Groups[1].Value;
    Assert.Multiple(() => {
        Assert.That(Rule(".dcc-button"), Does.Contain("background-color: var(--dcc-accent)"));
        Assert.That(Rule(".dcc-button"), Does.Contain("color: var(--dcc-accent-ink)"));
        Assert.That(Rule(".dcc-button"), Does.Contain("border-radius: var(--dcc-radius)"));
        Assert.That(Rule("a.dcc-button"), Does.Contain("text-decoration: none"));
        Assert.That(Rule(".dcc-button:disabled"), Does.Contain("opacity: 0.6"));
        Assert.That(Rule(".dcc-button--plain, .dcc-button--quiet"), Does.Contain("background: var(--dcc-panel-2)"));
        Assert.That(Rule(".dcc-button--danger"), Does.Contain("color: var(--dcc-error)"));
        Assert.That(Rule(".dcc-button--danger"), Does.Not.Contain("--dcc-stop"));
    });
}

[Test] // RF1: a red fill means stop
public void Only_stop_buttons_fill_with_red() {
    var css = StripComments(File.ReadAllText(Repo.FasciaCss));
    string[] stops = ["dcc-stop-all", "dcc-throttle-stop", "dcc-loco-stop", "dcc-emergency-stop", "dcc-style-preview-stop"];
    foreach (Match rule in Regex.Matches(css, @"([^{}]+)\{([^{}]*)\}")) {
        var (selector, body) = (rule.Groups[1].Value.Trim(), rule.Groups[2].Value);
        if (selector.StartsWith(":root")) continue;
        if (Regex.IsMatch(body, @"background(-color)?:\s*var\(--dcc-stop\)"))
            Assert.That(stops.Any(selector.Contains), Is.True, $"{selector} fills with red");
    }
}
```

  - These five are today's red fills; the last is the Stop in the Appearance preview.
  - In the Settings fixture, add `Links_to_other_pages_are_quiet_buttons`: on `/settings`, the links with the text "Appearance", "Plan settings" and "Import a file" each have the class `dcc-button--quiet`.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~primary_button|FullyQualifiedName~Only_stop|FullyQualifiedName~quiet_buttons"`.
  - Expected: the primary-button and quiet-link tests FAIL. `Only_stop_buttons_fill_with_red` may already pass: it is a guard; ledger it.
- [ ] **Step 3: Restyle the buttons.**
  - `.dcc-button`: `border: 1px solid var(--dcc-accent); background-color: var(--dcc-accent); color: var(--dcc-accent-ink); border-radius: var(--dcc-radius);`. Keep the 44 px height, the font and the weight.
  - `a.dcc-button`: `display: inline-flex; align-items: center; text-decoration: none;`.
  - Join `.dcc-button--quiet` to `.dcc-button--plain` in one rule, with the selector `.dcc-button--plain, .dcc-button--quiet`, and move the misplaced "Cancel" comment onto it.
  - `.dcc-button--danger`: `color: var(--dcc-error)`, with no border or fill of its own. Every danger button also carries `--quiet` or gets the quiet look from this rule; check with grep and add `dcc-button--quiet` where it lacks it.
  - The stop rules (`.dcc-throttle-stop`, `.dcc-loco-stop`, `.dcc-emergency-stop`) must still come after `.dcc-button` in the file and set `border-color` and `background-color` to `var(--dcc-stop)`. Leave them as they are.
- [ ] **Step 4: Run the Web suite.** Expected: all PASS. Ledger each older test that pinned the dark button.
- [ ] **Step 5: Commit** with the message `editing: one button system (accent primary, quiet, danger as text)`.

### Task 2: Fields, links and checkboxes

**Files:**
- Modify: every `.razor` under `src/DCCRailway.Web` with a `<RadzenFormField`. There are 30 uses in 11 files, among them `Editing/TurnoutFields.razor`, `LocoFields.razor`, `TextField.razor` and `Pages/AddRange.razor`. Each gets `AllowFloatingLabel="false"`.
- Modify: `fascia.css`:
  - the `:root` Radzen input and form-field variables;
  - `.dcc-input` (line ~370) and `.dcc-select-label select` (~1391);
  - a new `a` rule and a checkbox rule.
- Test: `ThemeTests.cs`; new `test/DCCRailway.Web.Test/Editing/FieldLookTests.cs`.

**Interfaces:**
- Consumes: the tokens.
- Produces: one field look, which Task 5's screenshots check:
  - 44 px high, `1px solid var(--dcc-line)`, radius `var(--dcc-radius)`, background `var(--dcc-panel)`, text `var(--dcc-text)`;
  - the focus border `var(--dcc-accent)`;
  - the label above the field.

- [ ] **Step 1: Write the failing tests.**

```csharp
// FieldLookTests
[Test] // labels above, never inside the box: a floating label overlapped Feedback's "None" (its value is empty)
public void Every_form_field_keeps_its_label_above() {
    var root = Path.Combine(Repo.Root, "src", "DCCRailway.Web");
    var fields = Directory.EnumerateFiles(root, "*.razor", SearchOption.AllDirectories)
        .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"<RadzenFormField\b[^>]*>").Select(m => (File: Path.GetFileName(f), Tag: m.Value)))
        .ToList();
    Assert.That(fields, Is.Not.Empty);
    Assert.That(fields.Where(f => !f.Tag.Contains("AllowFloatingLabel=\"false\"")).Select(f => f.File), Is.Empty);
}
```

  - ThemeTests, `Fields_links_and_checkboxes_use_the_tokens`. Check the declared values:
    - `--rz-input-border` is `1px solid var(--dcc-line)`;
    - `--rz-input-border-radius` is `var(--dcc-radius)`;
    - `--rz-input-focus-border` is `1px solid var(--dcc-accent)`;
    - `--rz-checkbox-checked-background-color` is `var(--dcc-accent)`.

    And the rules:
    - `a` contains `color: var(--dcc-accent-text)`;
    - `input[type="checkbox"], input[type="radio"]` contains `accent-color: var(--dcc-accent)`;
    - `.dcc-input` and `.dcc-select-label select` each contain `border: 1px solid var(--dcc-line)` and `border-radius: var(--dcc-radius)`.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~FieldLookTests|FullyQualifiedName~Fields_links"`.
  - Expected: FAIL.
- [ ] **Step 3: Add `AllowFloatingLabel="false"` to every `RadzenFormField`.** Then set the variables and rules:
  - In `:root`: `--rz-input-border`, `--rz-input-border-radius`, `--rz-input-focus-border`, `--rz-input-hover-border: 1px solid var(--dcc-muted)`, `--rz-checkbox-checked-background-color`, `--rz-checkbox-checked-border: 1px solid var(--dcc-accent)` and `--rz-form-field-label-color: var(--dcc-muted)`.
  - `a { color: var(--dcc-accent-text); }`. Put it after `html, body`, so the topbar and chip link rules, which come later, still win.
  - The checkbox rule.
  - Restyle `.dcc-input` and `.dcc-select-label select`.
- [ ] **Step 4: Run the Web suite.** Expected: all PASS.
- [ ] **Step 5: Commit** with the message `editing: fields alike, labels above, links and checkboxes in the style`.

### Task 3: Tabs and lists

**Files:**
- Modify: `fascia.css`:
  - `.rz-tabview-nav` (line ~1377) and the `--rz-tabs-*` variables;
  - `.dcc-roster-tabs` and `.dcc-roster-tab` (~2283);
  - `.dcc-look-row` (~2066);
  - the Radzen grid variables.
- Test: `ThemeTests.cs`; `test/DCCRailway.Web.Test/` Roster tabs tests (`RosterTabs` fixture, found with grep).

**Interfaces:**
- Consumes: the selected style of step 2's `.dcc-panel-tab[aria-pressed="true"]`. Join the new tab selectors onto that rule's selector list; don't copy its values.
- Produces: `.dcc-tab` styling shared by three kinds of tab:
  - the panel tabs;
  - the roster tabs (`.dcc-roster-tab`, current page marked by `aria-current="page"`);
  - Radzen's tabs (`.rz-tabview-nav li`, selected by `.rz-tabview-selected`).

- [ ] **Step 1: Write the failing tests** in ThemeTests:

```csharp
[Test]
public void Every_tab_is_selected_the_same_way_with_no_underline() {
    var css = StripComments(File.ReadAllText(Repo.FasciaCss));
    var selected = Regex.Match(css, @"(?m)^([^{}]*\.dcc-panel-tab\[aria-pressed=""true""\][^{}]*)\{([^}]*)\}");
    Assert.Multiple(() => {
        Assert.That(selected.Groups[1].Value, Does.Contain(".dcc-roster-tab[aria-current=\"page\"]"));
        Assert.That(selected.Groups[1].Value, Does.Contain(".rz-tabview-nav li.rz-tabview-selected"));
        Assert.That(selected.Groups[2].Value, Does.Contain("border: 2px solid var(--dcc-accent)"));
        Assert.That(Regex.Match(css, @"(?m)^\.dcc-roster-tabs\s*\{([^}]*)\}").Groups[1].Value, Does.Not.Contain("border-bottom"));
        Assert.That(Regex.Match(css, @"(?m)^\.dcc-roster-tab\s*\{([^}]*)\}").Groups[1].Value, Does.Not.Contain("border-bottom"));
    });
}

[Test]
public void A_list_row_lays_out_whatever_it_holds_and_never_stretches_its_button() {
    var css = StripComments(File.ReadAllText(Repo.FasciaCss));
    var row = Regex.Match(css, @"(?m)^\.dcc-look-row\s*\{([^}]*)\}").Groups[1].Value;
    Assert.Multiple(() => {
        Assert.That(row, Does.Contain("display: flex"));
        Assert.That(row, Does.Contain("border: 1px solid var(--dcc-line)"));
        Assert.That(css, Does.Contain(".dcc-look-row > .dcc-look-name { flex: 1 1 auto; }"));
        Assert.That(css, Does.Contain(".dcc-look-row > .dcc-button { flex: none; }"));
    });
}
```

- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~Every_tab|FullyQualifiedName~A_list_row"`.
  - Expected: FAIL.
- [ ] **Step 3: Restyle the tabs and lists.**
  - The tab look, shared by `.dcc-panel-tab`, `.dcc-roster-tab` and `.rz-tabview-nav li a`: 44 px, padding `0 0.9rem`, `1px solid var(--dcc-line)`, radius `var(--dcc-radius)`, background `var(--dcc-panel)`, text colour `var(--dcc-text)`, no underline. Use one rule with a selector list.
  - Set `--rz-tabs-tab-selected-top-border-color: transparent` and `--rz-tabs-border: none`.
  - Drop the roster tabs' and Radzen's bottom borders.
  - Give `.rz-tabview-nav` `gap: 0.25rem` and `border: 0`.
  - `.dcc-look-row`: `display: flex; flex-wrap: wrap; align-items: center; gap: 0.5rem 1rem; border: 1px solid var(--dcc-line); border-radius: var(--dcc-radius)`, keeping its padding, height and background.
  - The Radzen grid: `--rz-grid-border: 1px solid var(--dcc-line)`, `--rz-grid-border-radius: var(--dcc-radius-big)`, and `.rz-data-grid { box-shadow: var(--dcc-shadow); }`.
- [ ] **Step 4: Run the Web suite.** Expected: all PASS. If a Roster tabs test pinned the underline, change it to the soft fill; ledger it.
- [ ] **Step 5: Commit** with the message `editing: tabs in the selected style, list rows that fit what they hold`.

### Task 4: Cards, headings and the panel editor; the old palette goes

**Files:**
- Modify: `fascia.css`:
  - `h1`;
  - `.dcc-form` (line ~953);
  - `.dcc-editor-tool`, `.dcc-editor-selection`, `.dcc-tray-item` and `.dcc-plan-check .dcc-link-button` (~2179–2196);
  - `.dcc-list-detail` and any other rule with an old literal.
- Modify: `src/DCCRailway.Web/Panels/Svg.cs`:
  - `Surface` becomes `#FFFFFF`;
  - `Ink` becomes `#15202E`;
  - `ActiveBorder` becomes `#2952E3`, as a fallback only;
  - delete `ThrownTint` and `ThrownBorder` if nothing uses them.
- Modify: `Components/Panels/PanelButton.razor`, `PanelTurnoutButton.razor`: the lit fill gets the class `dcc-panel-lit`.
- Test: `ThemeTests.cs`, `test/DCCRailway.Web.Test/Panels/PanelViewTests.cs` (or the PanelButton tests, found with grep).

**Interfaces:**
- Consumes: `.dcc-card` (step 3); the tab style (Task 3); the buttons (Task 1).
- Produces:
  - `h1` at 30 px, 700, the same as `.dcc-run-title`. Join the selectors; don't copy the values.
  - `.dcc-form` is a card.
  - `.dcc-panel-lit { fill: var(--dcc-accent); }`.

- [ ] **Step 1: Write the failing tests.**

```csharp
[Test] // RF5
public void No_colour_from_the_old_palette_is_left() {
    string[] old = ["#1B57A0", "#D6E6FA", "#17262B", "#8A4B00", "#FFF4D6", "#2E6B2A", "#DCEFD5", "#F7F8F4", "#9E2A5B", "#F7DCE5"];
    var root = Path.Combine(Repo.Root, "src", "DCCRailway.Web");
    var hits = Directory.EnumerateFiles(root, "*.*", SearchOption.AllDirectories)
        .Where(f => f.EndsWith(".css") || f.EndsWith(".razor") || f.EndsWith(".cs"))
        .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}"))
        .SelectMany(f => old.Where(c => File.ReadAllText(f).Contains(c, StringComparison.OrdinalIgnoreCase)).Select(c => $"{Path.GetFileName(f)}: {c}"))
        .ToList();
    Assert.That(hits, Is.Empty);
}

[Test]
public void Forms_are_cards_and_headings_match_run_trains() {
    var css = StripComments(File.ReadAllText(Repo.FasciaCss));
    Assert.Multiple(() => {
        Assert.That(css, Does.Contain(".dcc-run-plan, .dcc-run-moving, .dcc-run-throttle > .dcc-throttle, .dcc-card, .dcc-form {"));
        Assert.That(Regex.IsMatch(css, @"(?m)^h1, \.dcc-run-title \{"), Is.True);
        Assert.That(Regex.Match(css, @"(?m)^\.dcc-editor-tool\[aria-pressed=""true""\][^{]*\{([^}]*)\}").Groups[1].Value,
            Does.Contain("var(--dcc-accent)"));
    });
}
```

  - PanelViewTests, `A_lit_button_takes_the_style_colour`: render a panel button whose state is on. Its shape has the class `dcc-panel-lit`.
  - Use the existing test that renders an on button, under the name it already has. If none renders one, build it from the PanelButton fixture.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~old_palette|FullyQualifiedName~Forms_are_cards|FullyQualifiedName~A_lit_button"`.
  - Expected: FAIL. `No_colour_from_the_old_palette_is_left` lists every file that still holds one.
- [ ] **Step 3: Make the changes.**
  - Add `.dcc-form` to the card selector list. Drop `.dcc-form`'s bottom margin in favour of the card's; keep its grid and `max-width: 48rem`.
  - Make `h1` and `.dcc-run-title` one rule.
  - Panel editor:
    - the pressed tool and the pressed tray item take the selected style; join them to Task 3's selected rule rather than giving them their own colours;
    - `.dcc-editor-tool` takes the tab look;
    - the selection outline is `2px solid var(--dcc-accent)`;
    - the Plan check link is `var(--dcc-accent-text)`.
  - Replace every other literal the test lists with its token:
    - `#17262B` becomes `var(--dcc-text)`;
    - `#4A5459` and `--dcc-quiet-ink` become `var(--dcc-muted)`.
  - Leave colour values in test fixtures alone; the test reads `src` only.
- [ ] **Step 4: Run the Web suite.** Expected: all PASS. Old tests that pinned `Svg` values change to the new ones; ledger each.
- [ ] **Step 5: Commit** with the message `editing: forms as cards, the editor in the style, the old palette gone`.

### Task 5: The editing pages in a browser; docs

**Files:**
- Create: `test/DCCRailway.Web.E2E/EditingLookTests.cs`.
- Modify: `README.md`, a sentence in the Web app section; `docs/superpowers/STATUS.md`.

**Interfaces:**
- Consumes: everything above. Use the panel id `main-line` and the turnout `t1` from the browser-test layout. `PanelEditorTests` uses `/panels/main-line`.
- Produces: screenshots for step 5 (screenshot checks) to build on: `edit-accessories.png`, `edit-turnout.png`, `edit-turnout-phone.png`, `edit-loco.png`, `edit-settings.png`, `edit-panel-editor.png`, `edit-panel-editor-phone.png`.

- [ ] **Step 1: Write the browser tests**, with the existing `ServerProcess` and `SmokeTests.Screenshot` helpers:
  - `The_editing_pages_are_in_the_style` (1400×900):
    - on `/accessories/turnouts/t1`, the Save button's computed `background-color` is `rgb(41, 82, 227)`;
    - Remove's computed `border-top-color` is not `rgb(212, 47, 30)`, and its `color` is `rgb(194, 41, 31)`;
    - on `/accessories`, the selected Radzen tab's `border-top-color` is `rgb(41, 82, 227)`;
    - take a screenshot of each listed page.
  - `The_stop_buttons_stay_red` (RF1, 390×844): on `/throttle`, pick a loco. `button.dcc-throttle-stop` and `button.dcc-emergency-stop` both have `background-color` `rgb(212, 47, 30)`.
  - `Forms_fit_a_phone` (RF4, 390×844):
    - `/accessories/turnouts/t1`, `/roster/gp9` and `/panels/main-line` each have `scrollWidth` ≤ 390;
    - take screenshots of the turnout and the editor.
  - `The_feedback_label_does_not_cover_its_value`: on `/accessories/turnouts/t1`, the bounding box of the Feedback field's label (`.rz-form-field-label`) and the dropdown's shown text (`.rz-dropdown-label`) do not intersect.
- [ ] **Step 2: Run them.**
  - Run: `./scripts/test.sh --e2e`.
  - Expected: all PASS.
  - Look at each new screenshot. Fix anything that reads wrong, and ledger what you changed.
- [ ] **Step 3: Update the docs.**
  - README, Web app section, one sentence after the top bar sentence:
    > The editing pages share the same look: forms and lists in cards, labels above their fields, the main action in the style's colour, and the tab open shown with a soft fill and an outline.
  - STATUS.md:
    - mark step 4 done;
    - make step 5 (screenshot checks) next, noting that `EditingLookTests` and `StatusGridTests` already take the screenshots step 5 can compare against;
    - move the step 3 minors that this step fixes out of the deferred list: the misplaced comment, and the green panel buttons.
- [ ] **Step 4: Run everything and commit.**
  - Run: `./scripts/test.sh`, then `./scripts/test.sh --e2e`.
  - Expected: all PASS.
  - Commit with the message `editing: the pages in a browser; docs`.
