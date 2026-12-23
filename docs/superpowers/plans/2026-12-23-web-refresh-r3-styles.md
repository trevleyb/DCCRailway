# R3: Styles, words for states and the set-route look, implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The built-in styles take the prototype's exact colours; every style sets the words used for states (§6) and how a
set route is drawn (§7); Settings gets the Appearance and Words tabs as the prototype draws them.

**Architecture:** `StyleConfig` gains `Shades` (the light set's exact colours), `Words` (one choice per kind) and `RouteLook`;
the built-ins carry the prototype's values. `StyleTokens` uses the shades when a style has them. A new `StateWords`
(DCCRailway.Web) turns a state into the style's word, and every chip, the panel's labels and the power button ask it. The plan
view draws a set route as the style says. Appearance and a new Words page are rebuilt on the R1 parts.

**Tech Stack:** .NET 11, Blazor WASM, NUnit, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-23-web-refresh-design.md` ("Styles", §6, §7, "Rules for every screen"); the binding
look is `docs/superpowers/mockups/2026-12-23-refresh/prototype.html` §6 and §7, and its `PG` table (lines 333–338).

## Global Constraints

- Every dotnet command starts with `export PATH=$HOME/.dotnet:$PATH`; `dotnet test` runs with `< /dev/null`.
- Cobalt, Signal orange, Heritage, Transit stay, plus dark mode and the layout's own styles. Built-in styles are fixed: copy one to change.
- The existing style settings stay (accent, background, map, radius, glow, shadows, capital headings, mode).
- Lamps: green on, red off, grey dashed not known; amber only for occupied. A sensor that reads Occupied/Free takes the block colours (amber occupied, green free).
- Section tiles never change with the style.
- Look checks are made by measuring in the browser (`LayoutRules.CheckAsync`), never by eye.
- A layout file saved before R3 loads unchanged (every new field optional).

## The values

**Shades (light set), from the prototype's `PG` table** — `topbar`, `accentD` (→ `--dcc-accent-edge`), `soft`, `onbg`,
`onink`, `softedge`, `card`, `track`, `tracksoft`:

| Style | Topbar | Edge | Soft | OnBg | OnInk | SoftEdge | Card | Track | TrackSoft |
|---|---|---|---|---|---|---|---|---|---|
| cobalt | #17202B | #1B3BB0 | #EAF0FF | #DCE6FF | #142C85 | #B7C6F5 | #FFFFFF | #3F4E63 | #A9B4C4 |
| orange | #2A2420 | #B4460A | #FFF0E6 | #FFE1CC | #8A3406 | #F7C29F | #FFFFFF | #4A4440 | #BDB4AD |
| heritage | #16352A | #134A33 | #E7F1EB | #D3E7DB | #0F3D2A | #A8CBB7 | #FFFDF8 | #3B4A3F | #B5B9A8 |
| transit | #0E2A33 | #075159 | #E3F3F4 | #CBE9EB | #06454C | #9FD1D5 | #FFFFFF | #0B7480 | #E39AB4 |

Capital headings letter-spacing: `0.04em` (prototype `hspace`), for every style with capital headings.

**Words (§6).** Choice keys and their words (on, off):

| Kind | Choices (key → words) |
|---|---|
| turnout | `closed-thrown` Closed/Thrown · `normal-reverse` Normal/Reverse · `straight-diverging` Straight/Diverging · `main-turnout` Main/Turnout |
| sensor | `on-off` On/Off · `occupied-free` Occupied/Free · `active-inactive` Active/Inactive · `high-low` High/Low |
| block | `occupied-free` Occupied/Free · `occupied-clear` Occupied/Clear · `busy-empty` Busy/Empty |
| light | `on-off` On/Off · `lit-dark` Lit/Dark |
| power | `on-off` On/Off · `live-dead` Live/Dead |
| notKnown | `not-known` Not known · `unknown` Unknown · `question` ? |

For a turnout the first word is closed, the second thrown; for a sensor, block, light or power the first is on (active,
occupied, lit, live), the second off. Built-in words: turnout `closed-thrown` (Heritage `normal-reverse`), sensor
`occupied-free`, block `occupied-free`, light `on-off`, power `on-off`, not known `not-known` (the prototype's Cobalt table).

**Set-route look (§7):** `band` "Soft band" (R2's band: accent, width W+10, opacity 0.22), `line` "Dark line" (the route's legs
drawn over the track in `var(--dcc-accent-edge)`, the track's width), `none` "Not shown". Every built-in: `band`.

## Review Focus

1. **A layout's own style saved before R3** (no shades, words or route look): it draws exactly as before R3 (derived colours), words fall back to Cobalt's, the route is a soft band. Test: `StyleTokensTests.A_style_with_no_shades_works_its_colours_out_as_before` and `StateWordsTests.A_style_with_no_words_uses_cobalts` (Tasks 2, 3).
2. **A copy whose accent or background is then changed:** the copied shades would no longer suit it, so they are dropped and the colours worked out again. Test: `StyleFieldsTests.Changing_the_accent_drops_the_copied_shades` (Task 1).
3. **A sensor with its own words beside a style that says otherwise:** the sensor's own win; Occupied/Free takes amber/green, anything else green/red. Test: `StateWordsTests.A_sensors_own_words_win` (Task 3).
4. **The device's style removed from the layout while Words is open:** Words shows Cobalt (read-only, built in), never throws. Test: `WordsPageTests.A_style_that_is_gone_shows_cobalts_words` (Task 6).
5. **Dark mode:** the shades are the light set only; a built-in in dark keeps the worked-out dark set. Test: `StyleTokensTests.The_dark_set_ignores_the_shades` (Task 2).

---

### Task 1: The style's shades, words and route look in the config

**Files:**
- Modify: `src/DCCRailway.Api/Service/Config/StyleConfig.cs`, `src/DCCRailway.Api/Service/Config/RailwayConfig.cs` (SensorConfig.Words)
- Modify: `src/DCCRailway.Service/Config/ConfigValidator.cs`
- Modify: `src/DCCRailway.Web/Editing/StyleFields.razor`
- Test: `test/DCCRailway.Api.Test/StyleConfigTests.cs` (new), `test/DCCRailway.Service.Test/Config/` (validator tests beside the style ones), `test/DCCRailway.Web.Test/StyleFieldsTests.cs`

**Interfaces — Produces:**
- `public sealed record StyleShades(string Topbar, string Edge, string Soft, string OnBg, string OnInk, string SoftEdge, string Card, string Track, string TrackSoft);`
- `public sealed record StyleWords { string? Turnout, Sensor, Block, Light, Power, NotKnown }` (init properties; null → Cobalt's).
- `StyleConfig.Shades` (`StyleShades?`), `StyleConfig.Words` (`StyleWords?`), `StyleConfig.RouteLook` (`string?`: band, line, none; null → band).
- `public static class WordChoices` (Api, namespace DCCRailway.Service.Config): `Turnout`, `Sensor`, `Block`, `Light`, `Power`, `NotKnown` — each `IReadOnlyList<(string Key, string On, string Off)>` in the order of the table (NotKnown: `(Key, Word, Word)`); `StyleWords Default` (Cobalt's); `string Pick(string? key, IReadOnlyList<(string Key, string On, string Off)> list)` returning a valid key (the first when null or unknown).
- `Styles.RouteLooks = ["band", "line", "none"]`; `Styles.Band/Line/None` constants.
- `SensorConfig.Words` (`string?`, a sensor choice key; null → the style's).
- Built-ins carry `Shades` from the table, `Words` (Heritage `Turnout = "normal-reverse"`, the others only the defaults written out), `RouteLook = "band"`.

- [ ] **Step 1: Write the failing tests:** `Every_built_in_style_has_the_prototypes_shades` (each of the 4 × 9 values above); `Heritage_says_normal_and_reverse`; `Every_built_in_draws_a_set_route_as_a_soft_band`; validator: `A_style_word_choice_not_in_the_list_is_refused` ("style 'mine': words turnout must be one of closed-thrown, normal-reverse, straight-diverging, main-turnout, got 'x'"), `A_shade_that_is_not_a_colour_is_refused`, `A_route_look_not_in_the_list_is_refused`, `A_sensors_words_must_be_a_sensor_choice`; `StyleFieldsTests.Changing_the_accent_drops_the_copied_shades` (and the background).
- [ ] **Step 2: Run them; expected FAIL (types not defined).**
- [ ] **Step 3: Implement** the records, constants, built-in values and validator checks; in `StyleFields` setting Accent or Background to a different value sets `Shades = null`.
- [ ] **Step 4: Run Api.Test, Service.Test (config), Web.Test StyleFields; expected PASS.**
- [ ] **Step 5: Commit** "R3: style shades, words and route look in the config".

### Task 2: The built-ins look exactly as the prototype

**Files:** Modify `src/DCCRailway.Web/State/StyleTokens.cs`; Test `test/DCCRailway.Web.Test/StyleTokensTests.cs` (or the existing tokens tests).

**Interfaces — Consumes:** `StyleConfig.Shades` (Task 1).

- [ ] **Step 1: Write the failing tests:** `The_built_ins_light_tokens_are_the_prototypes` (for each built-in: `--dcc-topbar`, `--dcc-accent-edge`, `--dcc-soft`, `--dcc-on-bg`, `--dcc-on-ink`, `--dcc-soft-edge`, `--dcc-card`, `--dcc-track`, `--dcc-track-soft` equal the table; for lines maps `--dcc-track-west`/`--dcc-track-east` equal Track; Transit keeps its metro west/east); `Capital_headings_are_spaced_0_04em`; `A_style_with_no_shades_works_its_colours_out_as_before` (a copy of Cobalt with Shades null gives the R1 values: `--dcc-topbar` = Mix(#1C201C, accent, 0.12) etc. — assert the R1 formula's output for 3 tokens); `The_dark_set_ignores_the_shades`.
- [ ] **Step 2: Run; expected FAIL.**
- [ ] **Step 3: Implement:** in the light set, each shade replaces its worked-out token when present (`--dcc-accent-text` stays worked out); heading spacing `0.04em`.
- [ ] **Step 4: Run Web.Test; expected PASS** (update any test that pinned the old 1px spacing or the worked-out built-in values: rule each).
- [ ] **Step 5: Commit** "R3: the built-in styles take the prototype's colours".

### Task 3: StateWords

**Files:** Create `src/DCCRailway.Web/State/StateWords.cs`; Test `test/DCCRailway.Web.Test/StateWordsTests.cs`.

**Interfaces — Produces:**
- `public sealed class StateWords` with `public static StateWords Of(StyleConfig style, IReadOnlyList<SensorConfig>? sensors = null)` and `public static readonly StateWords Default` (Cobalt's).
- `string Turnout(DCCTurnoutState? position)` → closed/thrown word, or NotKnown for null/Unknown.
- `string Sensor(string sensorId, bool? active)`; `LampState SensorLamp(string sensorId, bool? active)` → for `occupied-free` words: Occupied (amber) / On (green) for free; else On / Off; NotKnown for null. (`LampState` is R1's lamp enum; add an `Occupied` member if it has none, drawn amber.)
- `string Block(bool? occupied)`, `string Light(bool? on)`, `string Power(bool? on)`, `string NotKnown`.
- Words are as the table writes them ("Closed", "Not known"); `static string Lower(string word)` gives the form for sentences and labels ("closed", "not known"; "?" stays "?").
- `StyleChoice.Current(ConfigSnapshot?)` → the device's `StyleConfig` (`Styles.Find(c?.Styles, Id)`), so every component finds its words the same way: `StateWords.Of(Choice.Current(c), c?.Sensors)`.

- [ ] **Step 1: Write the failing tests:** one per kind and choice (`Turnout_words_follow_the_choice` with all four, `Not_known_words_follow_the_choice`, …); `A_style_with_no_words_uses_cobalts`; `A_sensors_own_words_win`; `Occupied_free_sensors_take_the_block_colours`; `Lower_keeps_a_question_mark`.
- [ ] **Step 2: Run; expected FAIL.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run; expected PASS.**
- [ ] **Step 5: Commit** "R3: StateWords".

### Task 4: Every chip, the plan's labels and the power button say the style's words

**Files:** Modify `Components/TurnoutChip.razor`, `SensorChip.razor`, `BlockChip.razor`, `LightChip.razor`, `Panels/PanelTrack.razor` (labels), `Panels/PanelLamp.razor`, `Panels/PanelSwitch.razor`, `Panels/PanelButton.razor` (label words for its light/sensor), the heading bar's power button (`Shell/`), `Web/Panels/PanelLabels.cs`; tests beside each.

**Interfaces — Consumes:** `StateWords`, `StyleChoice.Current` (Task 3).

- [ ] **Step 1: Write the failing tests:** `TurnoutChipTests.Heritage_says_normal_and_reverse` (chip state text "normal", aria "Turnout t1, normal"); `SensorChipTests.An_occupancy_sensor_says_occupied_and_free`; `BlockChip…Busy_empty_words`; `LightChip…Lit_dark_words`; `PanelTurnoutTests.A_turnout_piece_says_the_styles_words`; `PanelControlsTests.A_lamp_says_the_styles_words`; power button: `Power_says_live_with_live_dead_words` ("Power live" / "Power dead" / "Power not known").
- [ ] **Step 2: Run; expected FAIL.**
- [ ] **Step 3: Implement:** chips keep their present lower-case look (R4 rebuilds them): text = `StateWords.Lower(word)`; panel aria labels lower case; the power button reads "Power " + lower word.
- [ ] **Step 4: Run Web.Test; expected PASS.** Tests that pinned "active"/"inactive" for sensors now read "occupied"/"free" (Cobalt's sensor words): update them, one ruling.
- [ ] **Step 5: Commit** "R3: chips, the plan and the power button use the style's words".

### Task 5: A set route drawn as the style says

**Files:** Modify `Components/Panels/PanelView.razor`, `PanelDeck.razor` (the legend's Route set key); Test `PanelViewTests`, `PanelDeckTests`.

**Interfaces — Consumes:** `StyleConfig.RouteLook`, `StyleChoice.Current`.

- [ ] **Step 1: Write the failing tests:** `A_set_route_is_a_soft_band_by_default` (R2's band); `A_dark_line_style_draws_the_route_in_the_dark_accent` (`path.dcc-panel-route-line` over the pieces, stroke `var(--dcc-accent-edge)`, width = the track's, no band); `A_not_shown_style_draws_nothing_for_a_route`; `The_legend_key_for_a_route_follows_the_look` (band sample, dark-line sample, and the key absent for none).
- [ ] **Step 2: Run; expected FAIL.**
- [ ] **Step 3: Implement:** `line` draws the same `RouteBand` legs as paths after the pieces' track layer (before markers); `none` draws neither.
- [ ] **Step 4: Run; expected PASS.**
- [ ] **Step 5: Commit** "R3: the set-route look per style".

### Task 6: Settings › Appearance and Words

**Files:** Modify `Components/SettingsTabs.razor`, `Pages/Appearance.razor`, `Components/StylePreview.razor`; Create `Pages/WordsPage.razor` (`/settings/words`); Modify `Pages/AccessoryItem.razor` sensor fields (a "Words" select: "The style's" then each sensor choice); CSS in `wwwroot/css/dcc.css`; Tests `AppearancePageTests`, `WordsPageTests` (new), sensor form tests.

**Interfaces — Consumes:** Tasks 1–5. Saving a style uses the existing styles config edit (as `StyleItem` does).

Layout (prototype §7, Appearance; §6, Words):
- Tabs on one line: Layout, Appearance, Words, Throttles, Plan, Panels, Import and backup (the old "Throttle looks" reads "Throttles"); each page has `PageHeader` with the Settings tile and title "Settings".
- **Appearance:** a grid `minmax(0,1fr) 260px`, gap 12. Left: a card holding `table.dcc-list[data-kind=styles]` with columns Colours (three 18 px swatches: accent, background, track) · Style (bold name) · Kind (grey chip "Built in" / "Yours") · action ("Make a copy" for built in; "Edit" and "Make a copy" for yours) · This device (soft chip "In use on this device", or a "Use on this device" button); under it the note "Each device picks its own style. The four built in are always there; copy one to make your own." Then a card "How <style> draws the plan" with, at its right, "Built-in styles: make a copy to change these" (built in only), and a row "A set route" with three option cards (Soft band, Dark line, Not shown; each a 140×50 sample), the style's look selected; for a style of yours a pick saves it. The line "How the end of a track looks is not set here: the T and the dot are pieces you pick in the panel editor." Right: card "Preview · <style>" (the plan sample with the route look; buttons Selected, Button, Stop; lamps On, Off, Not known with the style's light words; a "Dark mode" select: Light, Dark, Follow the device — saved on a style of yours, disabled on a built in).
- **Words:** a card with a header bar: Settings tile, "Words for states · <style>", and at the right "Put back Cobalt's words" (yours only). A `table.dcc-list[data-kind=words]`: Kind · Words (`Segments` of the kind's choices; disabled for a built in) · Looks like (a lamp and sample words: "t1 Closed  t2 Thrown", "B-occ Occupied  A-occ Free", "Block A Free", "Station lamps On", "Power On", "E-occ Not known", each in the chosen words). Save / Cancel at the bottom left (yours only); a built in shows "Built-in styles are fixed: make a copy to change its words" with a "Make a copy" link.

- [ ] **Step 1: Write the failing tests:** `SettingsTabsTests.The_tabs_are_the_prototypes_seven`; Appearance: `The_styles_table_has_the_prototypes_columns`, `A_built_in_style_cannot_change_its_route_look`, `Picking_a_route_look_saves_your_style`, `The_preview_shows_the_light_words`; Words: `A_built_in_styles_words_cannot_change`, `Saving_words_saves_your_style`, `Put_back_sets_cobalts_words`, `A_style_that_is_gone_shows_cobalts_words`; sensor form: `A_sensor_can_have_its_own_words`.
- [ ] **Step 2: Run; expected FAIL.**
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run Web.Test; expected PASS.**
- [ ] **Step 5: Commit** "R3: Settings › Appearance and Words".

### Task 7: Browser checks, baselines, STATUS

**Files:** Create `test/DCCRailway.Web.E2E/StyleRulesTests.cs`; update E2E tests that use old words or the old Appearance markup; baselines; `docs/superpowers/STATUS.md`.

- [ ] **Step 1:** `StyleRulesTests`: `Appearance_and_Words_pass_the_layout_rules` (1300×900 and 390×844, `LayoutRules.CheckAsync` empty, the tabs on one line); `The_heading_bar_is_the_styles_topbar` (for each built-in picked: computed background of the heading bar equals the table's Topbar); `Heritage_says_normal_on_the_status_page`.
- [ ] **Step 2:** Run the E2E suite (`DCC_E2E=1`, not LookChecks); fix tests tied to old words and markup.
- [ ] **Step 3:** Screenshots of /settings/appearance and /settings/words (wide and phone); compare with prototype §6 and §7; `./scripts/test.sh --update-screenshots`; view every changed baseline.
- [ ] **Step 4:** STATUS: R3 done (shades, words, route look, Appearance and Words); next R4. `./scripts/test.sh`.
- [ ] **Step 5: Commit** "R3: browser checks, baselines and STATUS".
