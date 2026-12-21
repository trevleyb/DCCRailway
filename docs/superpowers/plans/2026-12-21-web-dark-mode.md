# Dark mode, implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** each style gets a dark mode setting: light, dark, or follow the device. In dark, every page, the track plan, the Radzen controls and the throttle app follow a dark palette worked out from the style. Text stays readable, red still means stop and amber still means occupied.

**Architecture:**
- **One new setting on `StyleConfig`:** `Mode` (`light`, `dark` or `device`). It is checked by the server's config validator and edited on the style page.
- **`StyleTokens` works out a dark set of tokens** from the same accent and background.
  - A `device` style writes both sets, the dark one inside `@media (prefers-color-scheme: dark)`, so the page follows the device with no code running.
- **Everything still drawn with fixed colours moves onto tokens:**
  - the state tints and error red in `:root`;
  - Radzen's grey scale;
  - the few literals left in `fascia.css`;
  - the SVG colours in `Svg.cs`, `PieceLook.cs` and `PanelRoute.razor`.
- **The step 5 look checks gain dark reference images.**

**Tech Stack:** .NET 11, Blazor WASM, Radzen.Blazor 13.7.0 (material-base), plain CSS custom properties, NUnit + bUnit, Playwright e2e (`BrowserNewContextOptions.ColorScheme`, `IPage.EmulateMediaAsync`).

**Spec:** `docs/superpowers/specs/2026-12-21-web-look-design.md`, which says:
> Dark mode comes later, as a setting on each style. Light only for now.

Its Principles still bind: no black, red only for stopping, amber only for occupied, text at least 4.5:1. The mock-up has no dark design, so this plan sets the dark palette below.

## Decisions this plan makes (please check these)

1. **The setting:** `Mode` on each style.
   - `light` is the default when it is left out, so every style saved before this change stays as it is.
   - `dark` is always dark.
   - `device` follows the device's light or dark setting.
   - The style page shows it as **Dark mode: Off / On / Follow the device**.
2. **The four built-in styles become `device`.** Someone whose phone is set to dark gets dark at once. A light device sees no change.
   - The alternative is to leave them `light`, and dark is then reached only by making a copy. That is a one-line change in `Styles.BuiltIn` if you prefer it.
3. **The dark palette.**
   - **Base colours:** the style's background tints a dark slate `Night = #0F1722`, so Heritage stays warm and Transit stays cool. The dark values are worked out from the style's own colours, never typed in per style. The derived tokens are:

     | Token | Dark value |
     |---|---|
     | `--dcc-bg` | `Mix(Night, bg, 0.06)` |
     | `--dcc-panel` | `Mix(#17212E, bg, 0.06)` |
     | `--dcc-panel-2` | `Mix(#1E2A39, bg, 0.06)` |
     | `--dcc-map-bg` | `Mix(#131C27, bg, 0.06)` |
     | `--dcc-line` | `#2E3B4C` |
     | `--dcc-text` | `#E6EBF2` |
     | `--dcc-muted` | `#A3AFBF` |

   - **The accent:**
     - `--dcc-accent` stays the same, and `--dcc-accent-ink` is chosen as it is today.
     - `--dcc-accent-text` is the accent lightened toward white until it reaches 4.6:1 on `--dcc-panel`.
     - `--dcc-soft` is `Mix(accent, panel, 0.78)`: the accent at 22% over the panel.
   - **The track:** lines `#B4BFCD`, soft `#4C5A6B`. Metro colours are unchanged.
   - **State colours:**
     - `--dcc-occupied-tint` `#3B2F12`; the border stays amber `#F2B230`;
     - `--dcc-stop-tint` `#3D1A16`;
     - `--dcc-error` `#FF8A7A`, which is text at 4.5:1 or more on the dark panel;
     - `--dcc-stop` stays `#D42F1E`, with white text.
   - **Shadows:** `0 1px 2px rgba(0, 0, 0, 0.5), 0 8px 24px rgba(0, 0, 0, 0.35)`.
   - **The glow** is unchanged.
4. **`color-scheme`:** each mode sets `color-scheme: light` or `dark` on `:root`. The browser's own controls (scrollbars, native selects, date fields) then match.
5. **Not in this plan:**
   - a device-wide override of the mode, kept apart from the style;
   - dark versions of a layout's own line colours. A line keeps the colour its owner gave it, and the check in Task 5 only reports a line that is too faint on dark.

## Global Constraints

- **No black:** the darkest colour is `#0F1722`-based, and text is never `#000`.
- **Text:** at least 13 px at 4.5:1 or more against the colour it sits on, in both modes. The contrast checks use `StyleColours.Contrast`.
- **Red `#D42F1E`** fills only Stop, Stop all and Emergency stop, in both modes.
- **Amber `#F2B230`** is only for an occupied block, in both modes.
- **Selected** is a soft fill with a 2 px accent border, in both modes.
- **Every colour comes from a token.** The only literals allowed outside `:root` are:
  - `#F2B230` (amber);
  - `#D42F1E` (the stop red, through `--dcc-stop`);
  - `#2BB673` (the power lamp's green);
  - `#FFFFFF` only as text on the stop red;
  - `#FF00FF` (the screenshot mask, test only).
- **Commands:**
  - every dotnet command needs `export PATH=$HOME/.dotnet:$PATH` first and `< /dev/null` after;
  - the unit tests are `./scripts/test.sh`;
  - the browser tests are `./scripts/test.sh --e2e`;
  - the reference images are remade with `./scripts/test.sh --update-screenshots`.
- **Commit trailer:** `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **Contrast in dark for any accent a user can pick,** not only the four built-ins.
   - A very dark accent (`#101820`) must still give `--dcc-accent-text` at 4.5:1 or more on the dark panel.
   - A very light accent (`#F5F0C8`) must still give readable text on the accent.
   - (Task 2, RF1.)
2. **The device switches while the app is open:** the page follows without a reload or a tap. (Task 5, `EmulateMediaAsync`, RF2.)
3. **A style saved before this change** (no `mode` in `styles.json`) loads as light and round-trips without gaining a `mode`. (Task 1, RF3.)
4. **Stop and occupied stay distinct in dark:**
   - the stop buttons still fill with `#D42F1E`;
   - an occupied block's border is still `#F2B230`;
   - neither is used for anything else.

   (Task 5, RF4.)
5. **Radzen's own surfaces follow the mode:**
   - an open dropdown list;
   - a notification;
   - the data grid's rows.

   None of them stays white in dark. (Task 3 and Task 5, RF5.)

---

### Task 1: The Mode setting

**Files:**
- Modify: `src/DCCRailway.Api/Service/Config/StyleConfig.cs`: `Mode`; `Styles.Light`, `Styles.Dark` and `Styles.Device`; the built-ins set `Mode = Device`.
- Modify: `src/DCCRailway.Service/Config/ConfigValidator.cs` (near line 50): reject any other value.
- Modify: `src/DCCRailway.Web/Editing/StyleFields.razor`: three radio buttons, as the Map choice has.
- Modify: `src/DCCRailway.Web/Pages/StyleItem.razor`: the save normalisation leaves out `light`, as it leaves out every default.
- Test: `test/DCCRailway.Service.Test/Config/StylesTests.cs`, the ConfigValidator tests (find them with grep), `test/DCCRailway.Web.Test/StyleItemTests.cs`.

**Interfaces:**
- Produces:
  - `string? StyleConfig.Mode { get; init; }`;
  - `Styles.Light = "light"`, `Styles.Dark = "dark"`, `Styles.Device = "device"`;
  - `static string Styles.ModeOf(StyleConfig s)`, which returns `s.Mode ?? Light`.

- [ ] **Step 1: Write the failing tests.**
  - `StylesTests.The_built_in_styles_follow_the_device`: every `Styles.BuiltIn` has `Mode == "device"`.
  - `StylesTests.A_style_with_no_mode_is_light_and_saves_without_one` (RF3):
    - deserialise `{"id":"club","name":"Club","accent":"#7A3EC8","background":"#EDF1F7"}` with the config's JSON options;
    - `Styles.ModeOf` is `"light"`;
    - serialised again, it contains no `"mode"`.
  - ConfigValidator: `A_style_mode_must_be_light_dark_or_device`:
    - `"dusk"` fails with a message containing `mode must be light, dark or device`;
    - each of the three valid values passes.
  - `StyleItemTests.Dark_mode_is_chosen_with_three_buttons_and_light_is_left_out_on_save`:
    - the radios are labelled `Off`, `On` and `Follow the device`, under the legend `Dark mode`;
    - choosing `Off` saves `Mode == null`, and `On` saves `"dark"`.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~Styles|FullyQualifiedName~mode"` and `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~StyleItemTests"`.
  - Expected: FAIL. `Mode` doesn't exist yet.
- [ ] **Step 3: Implement as the Interfaces say.**
  - Follow `Map`'s pattern in the validator, the fields and the normalisation.
- [ ] **Step 4: Run the full unit suite.**
  - Run: `./scripts/test.sh`.
  - Expected: all PASS. Ledger each older test that pinned the built-ins' exact shape.
- [ ] **Step 5: Commit** with the message `styles: a dark mode setting on each style (light, dark, follow the device)`.

### Task 2: The dark tokens

**Files:**
- Modify: `src/DCCRailway.Api/Service/Config/StyleColours.cs`: `Night`, `NightText`, `NightMuted` and `TextShadeOn`.
- Modify: `src/DCCRailway.Web/State/StyleTokens.cs`: the dark set, `Css` for each mode, and the state tokens in both sets.
- Modify: `src/DCCRailway.Web/wwwroot/css/fascia.css` `:root`: add `color-scheme: light`. The defaults stay Cobalt light.
- Test: `test/DCCRailway.Web.Test/StyleTokensTests.cs` (or the existing tokens fixture: find it with grep), `test/DCCRailway.Service.Test/Config/StyleColoursTests.cs` (likewise).

**Interfaces:**
- Consumes: `Styles.ModeOf` (Task 1).
- Produces:

```csharp
// StyleColours
public const string Night = "#0F1722";
public const string NightText = "#E6EBF2", NightMuted = "#A3AFBF";
/// <summary>The accent as a text colour on a dark background: lightened toward white, 12% at a time, until its contrast is at least 4.6.</summary>
public static string TextShadeOn(string accent, string background);

// StyleTokens
public static IReadOnlyList<KeyValuePair<string, string>> Of(StyleConfig style, bool dark = false);
public static string Css(StyleConfig style);                    // light: ":root{…}"; dark: ":root{…dark…}";
                                                                // device: ":root{…light…}@media (prefers-color-scheme: dark){:root{…dark…}}"
public static string Inline(StyleConfig style, bool dark = false);
```

- Both sets also carry:
  - `color-scheme` (`light` or `dark`);
  - `--dcc-error`, `--dcc-stop-tint`, `--dcc-occupied-tint` and `--dcc-occupied-border`;
  - `--dcc-stop` (`#D42F1E` in both sets).

  Their light values are those in `fascia.css` today. `fascia.css` keeps them in `:root` unchanged, as the values used before this device's style is known, exactly as it keeps Cobalt's other tokens.
- The dark values are in "Decisions" 3.

- [ ] **Step 1: Write the failing tests.**

```csharp
[TestCaseSource(nameof(AllStylesAndAccents))] // the four built-ins, plus #101820 and #F5F0C8 as accents on #EDF1F7 (RF1)
public void Dark_text_reads_on_every_dark_surface(StyleConfig style) {
    var t = StyleTokens.Of(style, dark: true).ToDictionary(kv => kv.Key, kv => kv.Value);
    Assert.Multiple(() => {
        foreach (var surface in new[] { "--dcc-bg", "--dcc-panel", "--dcc-panel-2" }) {
            Assert.That(StyleColours.Contrast(t["--dcc-text"], t[surface]), Is.GreaterThanOrEqualTo(4.5), $"text on {surface}");
            Assert.That(StyleColours.Contrast(t["--dcc-muted"], t[surface]), Is.GreaterThanOrEqualTo(4.5), $"muted on {surface}");
            Assert.That(StyleColours.Contrast(t["--dcc-error"], t[surface]), Is.GreaterThanOrEqualTo(4.5), $"error on {surface}");
        }
        Assert.That(StyleColours.Contrast(t["--dcc-accent-text"], t["--dcc-panel"]), Is.GreaterThanOrEqualTo(4.5));
        Assert.That(t["--dcc-accent-ink"], Is.EqualTo(StyleColours.InkOn(style.Accent)), "ink on the accent is chosen as in light");
        Assert.That(t["--dcc-stop"], Is.EqualTo("#D42F1E"));
        Assert.That(t["--dcc-occupied-border"], Is.EqualTo("#F2B230"));
        Assert.That(t["color-scheme"], Is.EqualTo("dark"));
        Assert.That(StyleColours.Contrast(t["--dcc-bg"], "#000000"), Is.GreaterThan(1.1), "no black");
    });
}
```

  - Ink on the accent is checked as in light: a pale accent whose best ink is under 4.5 is already warned about on the style page.
  - `The_light_tokens_are_unchanged`: `Of(cobalt)`, as a dictionary, equals today's values for every key that existed before this task. Take them from the current `fascia.css` `:root`; this guards the light reference images.
  - `Css_follows_the_mode`:
    - a light style's `Css` has no `@media`;
    - a dark style's `Css` contains `--dcc-bg:` with the dark value and `color-scheme:dark`;
    - a device style's `Css` contains `:root{` with the light bg, then `@media (prefers-color-scheme: dark){:root{` with the dark bg.
  - In StyleColours' tests, `TextShadeOn_lightens_until_it_reads`: `TextShadeOn("#101820", "#17212E")` has contrast ≥ 4.6 on `#17212E`.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~StyleTokens"`.
  - Expected: FAIL.
- [ ] **Step 3: Implement as the Interfaces and Decisions say.**
  - `color-scheme` is a real CSS property, not a custom one. `Css` writes it in the same rule, so `Of` lists it as a pair like the others.
- [ ] **Step 4: Run the Web suite.** Expected: all PASS.
- [ ] **Step 5: Commit** with the message `styles: dark tokens worked out from each style; device styles follow the device`.

### Task 3: Everything drawn follows the tokens

**Files:**
- Modify: `src/DCCRailway.Web/wwwroot/css/fascia.css`:
  - `:root`: map Radzen's grey scale and surfaces to tokens;
  - replace the remaining literals (`#FFFFFF` ×5, `#888`, `#ccc`, `#D5D9D0` and the `var(--dcc-rule, #888)` fallbacks) with tokens.
- Modify: `src/DCCRailway.Web/Panels/Svg.cs`, `src/DCCRailway.Web/Panels/PieceLook.cs`, `src/DCCRailway.Web/Components/Panels/PanelRoute.razor`: colours become CSS variable references.
- Modify: `src/DCCRailway.Throttle.Wasm/wwwroot/index.html`: the `theme-color` meta gets the light background `#EDF1F7`, and a second meta with `media="(prefers-color-scheme: dark)"` gets `#0F1722`.
- Test: `ThemeTests.cs`, the Panels tests that pin the SVG colours.

**Interfaces:**
- Produces:
  - `Svg.Surface = "var(--dcc-panel)"`;
  - `Svg.Ink = "var(--dcc-text)"`;
  - `Svg.Muted = "var(--dcc-muted)"`;
  - `Svg.UnknownInk = "var(--dcc-muted)"`;
  - `Svg.UnknownTint = "var(--dcc-panel-2)"`;
  - `Svg.ActiveBorder = "var(--dcc-accent)"`;
  - `PieceLook.Ink = "var(--dcc-track-west)"`;
  - `PanelRoute`'s set colours are `Svg.Surface` and `Svg.Ink`.

  SVG presentation attributes take `var()` in Chrome, Edge, Firefox and Safari. Task 5 confirms it in Chrome.
- Radzen mapping, in `:root`:

  | Radzen variable | Token |
  |---|---|
  | `--rz-base-background-color`, `--rz-base-50` | `var(--dcc-panel)` |
  | `--rz-base-100` | `var(--dcc-panel-2)` |
  | `--rz-base-200`, `--rz-base-300` | `var(--dcc-line)` |
  | `--rz-base-400` to `--rz-base-600` | `var(--dcc-muted)` |
  | `--rz-base-700` to `--rz-base-900` | `var(--dcc-text)` |
  | `--rz-base-light`, `--rz-base-lighter` | `var(--dcc-panel-2)` |
  | `--rz-base`, `--rz-base-dark`, `--rz-base-darker` | `var(--dcc-muted)` |
  | `--rz-on-base`, `--rz-on-base-lighter` | `var(--dcc-text)` |

  Check each against `material-base.css` with grep. `ThemeTests`' known-variable test rejects a name Radzen doesn't have; drop any it rejects and ledger it.

- [ ] **Step 1: Write the failing tests** in ThemeTests.
  - `Only_the_kept_colours_are_written_as_literals`:
    - strip the `:root` blocks and comments;
    - every `#rgb`, `#rrggbb` and `rgb(…)` left must be one of `#F2B230`, `#2BB673` and `#FFFFFF`;
    - `#FFFFFF` is allowed only in a rule whose selector contains `stop` or `emergency`;
    - `rgba(…)` is allowed only in the `--dcc-shadow` and `--dcc-glow` values, which live in `:root`.
  - `Radzens_greys_follow_the_tokens`: each mapping in the table above is declared as given.
  - In the Panels tests, replace the pinned literals: the lit lamp, the gap stroke `#FFFFFF`, the route's `#15202E` and so on now read `var(--dcc-…)`. `A_route_not_set_has_no_dark_outline` keeps its meaning: an unset route's stroke is not `Svg.Ink`.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~ThemeTests|FullyQualifiedName~Panels"`.
  - Expected: FAIL.
- [ ] **Step 3: Make the changes** the tests name.
- [ ] **Step 4: Run the Web suite**, then `./scripts/test.sh --e2e`.
  - Expected: all PASS. The light look checks may now differ, because Radzen's greys moved from Material's to the tokens.
  - For each failing look check, open its `-diff.png`. It must show only Radzen surfaces (dropdown arrows, grid row lines and the like) shifting by a shade. Remake those images with `--update-screenshots`, view each, and ledger the list.
  - A diff anywhere else is a bug: fix it, don't remake the image.
- [ ] **Step 5: Commit** with the message `styles: every colour drawn follows the tokens (Radzen greys, SVG, the last literals)`.

### Task 4: The style page shows dark too

**Files:**
- Modify: `src/DCCRailway.Web/Components/StylePreview.razor`: `[Parameter] public bool Dark { get; set; }`, passed to `StyleTokens.Inline(Style, Dark)`.
- Modify: `src/DCCRailway.Web/Pages/Appearance.razor` and the style item page:
  - when the style's mode is `dark`, show one preview, in dark;
  - when it is `device`, show two previews side by side, captioned `Light` and `Dark`;
  - when it is `light`, show one preview, in light.
- Modify: wherever the style page lists its contrast checks (grep `InkContrast` and `TextContrast` in `src/DCCRailway.Web`): add a check of `--dcc-accent-text` on the dark panel when the mode isn't `light`, worded `Accent text on dark: {ratio} to 1`.
- Test: `test/DCCRailway.Web.Test/AppearancePageTests.cs` and `StyleItemTests.cs`.

**Interfaces:**
- Consumes: `StyleTokens.Inline(style, dark)` (Task 2) and `Styles.ModeOf` (Task 1).

- [ ] **Step 1: Write the failing tests.**
  - `A_device_style_previews_light_and_dark`: two `.dcc-style-preview` elements. Their `style` attributes contain the light bg and the dark bg, and their captions are `Light` and `Dark`.
  - `A_dark_style_previews_dark_only`: one preview, with the dark bg.
  - `A_dark_style_lists_its_dark_contrast`: the checks include `Accent text on dark`.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~AppearancePageTests|FullyQualifiedName~StyleItemTests"`.
  - Expected: FAIL.
- [ ] **Step 3: Implement.**
- [ ] **Step 4: Run the Web suite.** Expected: all PASS.
- [ ] **Step 5: Commit** with the message `appearance: preview and check a style in dark`.

### Task 5: Dark in a real browser; reference images; docs

**Files:**
- Create: `test/DCCRailway.Web.E2E/DarkModeTests.cs`.
- Modify: `test/DCCRailway.Web.E2E/LookChecks.cs`: the dark checks.
- Create: new baselines in `test/DCCRailway.Web.E2E/baselines/mac/` (`*-dark.png`).
- Modify: `README.md` (the Appearance and testing paragraphs); `docs/superpowers/STATUS.md`; the spec, whose line "Light only for now" becomes "Each style has a dark mode setting: off, on or follow the device".

**Interfaces:**
- Consumes: everything above. `LookChecks.OpenAsync` gets a `ColorScheme? scheme` argument, passed to `NewContextAsync` as `ColorScheme`.

- [ ] **Step 1: Write the browser tests** in `DarkModeTests`, with Cobalt (`device`) unless said otherwise.
  - `A_dark_device_gets_the_dark_palette`:
    - with a `ColorScheme.Dark` context on `/status`, `getComputedStyle(document.body).backgroundColor` is the dark `--dcc-bg` as rgb;
    - `color-scheme` on `documentElement` is `dark`.
  - `The_page_follows_the_device_without_a_reload` (RF2):
    - start in light, then call `page.EmulateMediaAsync(new() { ColorScheme = ColorScheme.Dark })`;
    - the body background becomes dark, and nothing is clicked or reloaded.
  - `A_light_only_style_stays_light_on_a_dark_device`:
    - make a style `Light test` (`mode` left out) through `Forms.PostAsync` to the styles API, as `AppearanceTests` does;
    - pick it, on a dark device;
    - the body background is its light background.
  - `Stop_and_occupied_keep_their_colours_in_dark` (RF4):
    - dark device; on `/throttle`, pick gp9, as `LookChecks` does;
    - `button.dcc-emergency-stop` has background `rgb(212, 47, 30)`;
    - on `/status`, after `Forms.PostAsync(server, "/api/sim/blocks/A", """{"occupied":true}""")`, the occupied chip's `border-top-color` is `rgb(242, 178, 48)`.
  - `Radzen_surfaces_are_dark_too` (RF5), dark device:
    - on `/accessories/turnouts/t1`, open the Connection dropdown: the background of `.rz-dropdown-panel` is not `rgb(255, 255, 255)` and equals the dark `--dcc-panel`;
    - on `/roster`, the first `.rz-data-row`'s background is not white.
  - `The_plan_is_drawn_in_the_dark_palette`, dark device, on `/run`:
    - the signal post line's computed `stroke` (the first `.dcc-panel-piece line`) is the dark `--dcc-text` as rgb;
    - this proves `var()` works in SVG attributes in Chrome.
- [ ] **Step 2: Run them.**
  - Run: `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter "FullyQualifiedName~DarkModeTests"`.
  - Expected: all PASS.
  - If the SVG test fails because `var()` is ignored in attributes: switch the components that use the `Svg` constants to `style="fill:…;stroke:…"`, rerun, and ledger it.
- [ ] **Step 3: Add the dark look checks** to `LookChecks`, all on a `ColorScheme.Dark` context:
  - `Run_trains_in_each_style_dark`, named `run-trains-{style}-dark`;
  - `The_throttle_in_dark`, Cobalt, named `throttle-cobalt-dark`;
  - `Pages_in_cobalt_dark`, with `status-dark`, `turnout-dark`, `settings-dark` (with the Layout name masked) and `panel-editor-dark`.

  That is 8 new images.
- [ ] **Step 4: Make the images and look at every one.**
  - Run: `./scripts/test.sh --update-screenshots`.
  - View each `*-dark.png` against the Global Constraints:
    - no white panel or white popup left;
    - text readable;
    - track lines visible on the map background;
    - the stop red and the amber only where they belong.
  - Also note each layout line colour that is hard to see on dark. Don't change them: list them in STATUS.md as a known limit. Fix and ledger anything else before committing.
- [ ] **Step 5: Run everything twice.**
  - Run: `./scripts/test.sh`, then `./scripts/test.sh --e2e` twice.
  - Expected: all PASS both times.
- [ ] **Step 6: Update the docs.**
  - README, Appearance paragraph, one sentence:
    > Each style has a dark mode setting (off, on, or follow the device); the four built-in styles follow the device.
  - STATUS.md: dark mode is done. Next are the metro-map track on Run trains, then 7C.
  - Update the spec line as given in Files.
- [ ] **Step 7: Commit** with the message `dark mode in a real browser: tests, dark reference images, docs`.
