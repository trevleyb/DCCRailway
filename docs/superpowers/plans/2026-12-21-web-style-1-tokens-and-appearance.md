# Web Styling Step 1: Style Tokens and Settings › Appearance — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Styles are a layout config kind with four built in. Each device picks one on a new Settings › Appearance page, and the page's colours, corners and shadows come from it. The user can make, edit and remove their own styles.

**Architecture:**
- A new kind, `StyleConfig` in `styles.json`, wired through the same switches as `trains` and checked by `ConfigValidator`.
- The colour maths (`StyleColours`: parse, mix, contrast, ink, text shade) lives in `DCCRailway.Api`, so the checker and the web app share it.
- In the web app:
  - `StyleTokens` turns a style into CSS custom properties;
  - `StyleChoice` keeps this device's pick in local storage;
  - `StyleSheet` writes the tokens into a `<style>` element in both shells;
  - `fascia.css` points its existing palette at the tokens.

  Pages are restyled in later steps. This step only makes the tokens real and choosable.

**Tech Stack:** .NET 11, Blazor WASM RCL, Radzen, NUnit 4, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-21-web-look-design.md`. Its "Styles, chosen and edited by the user" and "Principles" sections are the ones this step builds. The mock-up source is in `docs/superpowers/mockups/2026-12-21-look/`: see `Studio.dc.html` for the Appearance screen and `styleFrom` in `Main.dc.html`.

## Global Constraints

- `DCCRailway.Api` references only the framework (DependencyTests).
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`, and `< /dev/null` on `dotnet test`. Run the worktree's own `./scripts/test.sh`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`. Never commit `DCCRailway.sln.DotSettings.user`.
- Touch targets are at least 44 px and text at least 13 px. Text contrast is at least 4.5:1. Labels are in sentence case. Colour is never the only sign of a state.
- No black: text is `#15202E`, muted text `#526072`. Red `#D42F1E` is only for Stop, Stop all and Emergency stop.
- Fonts: Barlow for body text, Barlow Semi Condensed for headings and numbers. Both are already served from `wwwroot/fonts`.

## Decided here

**The record, in `src/DCCRailway.Api/Service/Config/StyleConfig.cs`:**

```csharp
public sealed record StyleConfig(string Id, string Name, string Accent, string Background) {
    public string? Map { get; init; }            // "lines" (default) or "metro"
    public string? TrackWest { get; init; }      // metro only; default #C2255C
    public string? TrackEast { get; init; }      // metro only; default the accent
    public int? Radius { get; init; }            // 0 to 20; default 12
    public bool? Glow { get; init; }             // default true
    public bool? Shadows { get; init; }          // default true
    public bool? CapitalHeadings { get; init; }  // default false
    public string? Note { get; init; }
}
```

- Colours are `#RRGGBB`, stored in upper case.

**`Styles` (same file):**
- Constants: `Lines = "lines"`, `Metro = "metro"`, `DefaultId = "cobalt"`, `DefaultRadius = 12`, `MaxRadius = 20`.
- `BuiltIn`, in this order:
  - `orange` "Signal orange": `#F26B1D` on `#ECEFF3`.
  - `cobalt` "Cobalt": `#2952E3` on `#EDF1F7`.
  - `heritage` "Heritage": `#1E6B4A` on `#F2EFE7`, Radius 10, CapitalHeadings true.
  - `transit` "Transit": `#0B7480` on `#F4F5F7`, Map metro, TrackWest `#C2255C`, TrackEast `#0B7480`, Radius 6, Glow false, Shadows false.
- `Find(IReadOnlyList<StyleConfig>? own, string? id) -> StyleConfig` returns the built-in or own style with that id. If there's no such style, it returns `cobalt`.

**The default style is Cobalt.** The user was unsure about orange because LocoLink uses it, and the mock-up's Appearance screen opens on Cobalt.

**The new kind:**
- Appended after `Trains`: `ConfigKind.Styles`, file `styles.json`, path name `styles`, CLI name `style`, noun `style`.
- The snapshot gets `ConfigSnapshot.Styles` (`IReadOnlyList<StyleConfig>?`, null when the layout has none).

**`StyleColours`, in `src/DCCRailway.Api/Service/Config/StyleColours.cs`:**
- `Slate = "#15202E"`.
- `bool IsHex(string?)`: exactly `#` plus 6 hex digits.
- `(int R, int G, int B) Rgb(string hex)`.
- `string Mix(string a, string b, double t)`: each channel is `a + (b − a)·t`, rounded with `MidpointRounding.AwayFromZero`, upper-case hex.
- `double Contrast(string a, string b)`: WCAG 2 relative luminance, with the 0.03928 threshold.
- `string InkOn(string accent)`: `#FFFFFF` when its contrast with the accent is at least that of `Slate`, otherwise `Slate`.
- `double InkContrast(string accent)`: the contrast of `InkOn(accent)` with the accent.
- `string TextShade(string accent)`: start at the accent; while its contrast with `#FFFFFF` is under 4.6, set it to `Mix(it, Slate, 0.12)`. This is the mock-up's `styleFrom`, except that it darkens toward slate, not black.
- `string Ratio(double c)`: rounds down to one decimal, `"0.0"` invariant. So 4.161 becomes `"4.1"`, and a value just under 4.5 never shows as 4.5.

**Tokens (`StyleTokens.Of(StyleConfig) -> IReadOnlyList<KeyValuePair<string,string>>`, in this order):**

| Token | Value |
|---|---|
| `--dcc-accent` | the accent |
| `--dcc-accent-ink` | `InkOn` |
| `--dcc-accent-text` | `TextShade` |
| `--dcc-soft` | `Mix(accent, #FFFFFF, 0.88)` |
| `--dcc-bg` | the background |
| `--dcc-map-bg` | `Mix(bg, #FFFFFF, 0.75)` |
| `--dcc-panel` | `#FFFFFF` |
| `--dcc-panel-2` | `Mix(bg, #FFFFFF, 0.5)` |
| `--dcc-line` | `Mix(bg, Slate, 0.12)` |
| `--dcc-text` | `#15202E` |
| `--dcc-muted` | `#526072` |
| `--dcc-track-west` | metro: `TrackWest ?? #C2255C`; lines: `#3F4E63` |
| `--dcc-track-east` | metro: `TrackEast ?? accent`; lines: `#3F4E63` |
| `--dcc-track-soft` | `#A9B4C4` |
| `--dcc-radius` | `{r}px` |
| `--dcc-radius-big` | `{r+4}px` |
| `--dcc-shadow` | `0 1px 2px rgba(21, 32, 46, 0.06), 0 8px 24px rgba(21, 32, 46, 0.06)`, or `none` |
| `--dcc-glow` | `drop-shadow(0 0 7px rgba(R, G, B, 0.45))` from the accent's channels, or `none` |
| `--dcc-heading-case` | `uppercase` or `none` |
| `--dcc-heading-spacing` | `1px` or `normal` |

**Values the tests pin** (worked out with the algorithm above):

| Style | Ink | Text shade | Soft | Line | Contrast |
|---|---|---|---|---|---|
| Cobalt | `#FFFFFF` | `#2952E3` | `#E5EAFC` | `#D3D8DF` | 6.1 |
| Orange | `#15202E` | `#AB5323` | `#FDEDE4` | — | 5.3 |
| Heritage | — | `#1E6B4A` | — | — | — |

- Cobalt's map background is `#FBFCFD` and its second panel is `#F6F8FB`.
- An accent of `#808080` has contrast 4.1 with slate ink.

**This device's pick:**
- Kept in local storage under `dcc.style` by `StyleChoice` (`src/DCCRailway.Web/State/StyleChoice.cs`).
- Each browser keeps its own, so the throttle app (on its own port) shows Cobalt until step 2 gives it a picker.
- A pick that names a removed style falls back to Cobalt and isn't erased: if a style with that id is added again, the device uses it again.

**Checks.** Errors use the look checks' shape (`style '{id}': …`):
- `duplicate style 'x'`
- `'cobalt' is a built-in style`
- `a style needs a name`
- `accent must be a colour like #2952E3, got 'blue'`, and the same for `background`, `trackWest` and `trackEast`
- `unknown map 'grid'; use lines or metro`
- `trackWest and trackEast are only for a metro map`
- `radius must be 0 to 20, got 30`

One warning: `style 'x': text on the accent is hard to read (4.1 to 1; 4.5 is needed)`, given when `InkContrast < 4.5`.

**Appearance page (`/settings/appearance`):**
- Settings gets a section "Appearance" with the text "How the app looks on this device: pick a style, or make your own." and a link "Appearance".
- The page shows one row per style, built in first:
  - three swatches (accent, background, west track), each with a visible text name for screen readers via `aria-label`;
  - the name;
  - "Built in", or an "Edit" link to `/settings/styles/{id}`;
  - a "Make a copy" link to `/add/styles?from={id}`;
  - a button "Use on this device". It has `aria-pressed`, and reads "In use on this device" when it's the current pick.
- Under the list: "Add a style", which goes to `/add/styles` (copies Cobalt), and a preview of the current pick.

**Style page (`/settings/styles/{Id}` and `/add/styles?from=`):**
- An `EditFrame` like `LookItem`, with "Remove style" and the note "Devices using this style go back to Cobalt."
- Fields:
  - Name and Note (`TextField`);
  - Accent and Background: `<input type="color">` with a label, plus the hex shown beside it;
  - Track plan: radio buttons "Lines" or "Metro map". With Metro map, two more colour inputs appear: "Westbound line" and "Eastbound line";
  - Corners: a range from 0 to 20 showing its value in px;
  - checkboxes for "Glow", "Shadows" and "Capital headings".
- A copy (`/add/styles?from=x`) opens with every field from `x`, the name "{x's name} copy" and a blank id. With no `from`, or an unknown one, it copies Cobalt.
- An "Undo my edits" button sets the form back to `Editor.Original`. On an add page it goes back to the copied style.
- The aside holds the live preview and the contrast line.
- The mock-up's "Save as a new style" is the "Make a copy" link. It copies the saved style and opens it as a new one.

**`Clean(StyleConfig)` saves only what differs from the defaults:**
- trim the id, name and note; drop a blank note;
- upper-case the hex colours;
- drop TrackWest and TrackEast on lines;
- store Radius 12 as null, Glow and Shadows true as null, and CapitalHeadings false as null.

**Contrast line (`StyleContrast`):**
- "Text on the accent: 6.1 to 1, easy to read." when at least 4.5.
- Otherwise: "Text on the accent: 4.1 to 1, hard to read. Try a darker or lighter accent." This goes in a `role="status"` paragraph.

**Preview (`StylePreview`):**
- A `div` whose inline style sets every token. It holds a mini top bar (logo square and a "Run trains" pill in the accent), a primary button, a selected chip, a Stop button, and a short track sample as SVG.
- In the track sample, the turnout's unset leg stops 18 units short of the junction. A metro style draws it in the west and east track colours.
- All of it is `aria-hidden="true"` except a visually hidden caption, "Preview of {name}". Nothing inside it can be tabbed to.

**What `fascia.css` changes:**
- `:root` gets the Cobalt tokens as defaults, so a page shows correctly before the style sheet renders.
- These existing variables point at the tokens:
  - `--dcc-ground: var(--dcc-bg)`
  - `--dcc-surface: var(--dcc-panel)`
  - `--dcc-ink: var(--dcc-text)`
  - `--dcc-stop: #D42F1E`
  - `--rz-primary: var(--dcc-accent)`
  - `--rz-on-primary: var(--dcc-accent-ink)`
  - `--rz-border-radius: var(--dcc-radius)`
- Headings `h1` and `h2` use `text-transform: var(--dcc-heading-case); letter-spacing: var(--dcc-heading-spacing)`.
- The state colours (thrown, unknown, active, occupied) are left alone: the Status board restyle (step 3) changes them, along with the amber for occupied.

## Review Focus

1. **A device whose pick names a style that was removed or renamed elsewhere:** the page shows Cobalt, the Appearance page marks Cobalt as in use, and nothing throws. Test: `StyleChoice_falls_back_to_cobalt_for_an_unknown_id` (Task 3), and `A_removed_style_shows_cobalt_in_use` (Task 4).
2. **Colour inputs:** they give lower-case hex (`#2952e3`) and the stored value is upper case; a hand-edited `styles.json` with `"accent": "blue"` is refused with the message, not crashed on. Tests: `Clean_upper_cases_colours` (Task 5) and the check for `'blue'` (Task 2).
3. **A layout with no `styles.json`** (every existing layout) loads, saves without creating the file, and lists only the built-in styles. Test: `Saving_a_layout_without_styles_writes_no_styles_file` (Task 1).
4. **An accent between the two inks** (`#808080`) is saved with a warning, not refused, and the page says it is hard to read. Tests: `A_hard_to_read_accent_is_a_warning` (Task 2) and `Contrast_line_warns_for_a_mid_grey_accent` (Task 5).
5. **Picking a style while a page is open** changes the page at once, with no reload, in both shells, and the choice survives a reload. Tests: `Using_a_style_changes_the_sheet_at_once` (Task 3) and the e2e test (Task 6).

---

### Task 1: The style kind, loaded, saved and edited

**Files:**
- Create `src/DCCRailway.Api/Service/Config/StyleConfig.cs` (with `Styles`).
- Modify `RailwayConfig.cs` (`Styles` list), `ConfigKind.cs` (enum, path name, file name), `src/DCCRailway.Service/Config/ConfigFolder.cs` (load, save), `ConfigEdit.cs` (the five switches), `RailwaySnapshot.cs` (`ConfigSnapshot.Styles`), `src/DCCRailway.Service/Api/RailwaySnapshots.cs`, and `src/DCCRailway.Cli/Shell/ShellCommandParser.cs` (`("style", ConfigKind.Styles)`).
- Test: `test/DCCRailway.Service.Test/Config/StylesTests.cs`.

**Interfaces:** produces `StyleConfig`, `Styles.BuiltIn`, `Styles.Find`, `Styles.DefaultId`, `ConfigKind.Styles`, and `ConfigSnapshot.Styles`.

- [ ] **Step 1: Write the failing tests** in `StylesTests.cs`:
  - `A_folder_with_styles_loads_them`: `styles.json` holds `mine`, "Mine", `#7A3EC8` on `#F4F1FA`, Map metro, Radius 4. The loaded config has one style with those values.
  - `Saving_writes_them_back`
  - `Saving_a_layout_without_styles_writes_no_styles_file`
  - `An_add_edit_adds_a_style`
  - `The_snapshot_carries_them`: null when there are none.
  - `Styles_kind_names`: path `styles`, file `styles.json`.
  - `Find_returns_built_in_own_or_cobalt`: `Find(null, "heritage").Name == "Heritage"`, `Find([mine], "mine") == mine`, `Find([mine], "gone").Id == "cobalt"`, `Find(null, null).Id == "cobalt"`.
  - `Built_in_styles_are_the_four`: ids `orange, cobalt, heritage, transit` in that order.
- [ ] **Step 2: Run them and see them fail.** Run `dotnet test test/DCCRailway.Service.Test --filter StylesTests < /dev/null`. Expected: build errors (`StyleConfig` not defined).
- [ ] **Step 3: Implement** the record, `Styles` and the wiring. Follow `TrainConfig` at every switch: `grep -rn 'ConfigKind.Trains\|TrainConfig x' src` lists them all.
- [ ] **Step 4: Run them and see them pass.** Run the same command, then `dotnet test test/DCCRailway.Api.Test < /dev/null`. Expected: all pass.
- [ ] **Step 5: Commit** `config: styles, four built in and the layout's own`.

### Task 2: Colours and checks

**Files:**
- Create `src/DCCRailway.Api/Service/Config/StyleColours.cs`.
- Modify `src/DCCRailway.Service/Config/ConfigValidator.cs`: add `CheckStyles`, called beside `CheckLooks`, with its warning added to `warnings`.
- Tests: `test/DCCRailway.Api.Test/StyleColoursTests.cs`, and add to `StylesTests.cs`.

**Interfaces:**
- Consumes `StyleConfig` and `Styles` (Task 1).
- Produces `StyleColours.Slate`, `IsHex`, `Rgb`, `Mix`, `Contrast`, `InkOn`, `InkContrast`, `TextShade` and `Ratio`, as in Decided here.

- [ ] **Step 1: Write the failing tests.**
  - `StyleColoursTests`:
    - `Contrast_of_white_on_slate` is over 16 and under 17.
    - `InkOn` gives `#FFFFFF` for `#2952E3` and `#15202E` for `#F26B1D`.
    - `TextShade` gives `#2952E3` for `#2952E3` and `#AB5323` for `#F26B1D`.
    - `Mix("#2952E3", "#FFFFFF", 0.88) == "#E5EAFC"`.
    - `Ratio(4.161) == "4.1"`, `Ratio(4.499) == "4.4"`, and `Ratio(InkContrast("#2952E3")) == "6.1"`.
    - `IsHex`: true for `#2952e3`; false for `blue`, `#2952E` and null.
  - `StylesTests`: one test per error in Decided here, each asserting the exact message.
  - `A_hard_to_read_accent_is_a_warning`: `#808080` gives no errors and the warning `style 'mine': text on the accent is hard to read (4.1 to 1; 4.5 is needed)`.
  - `Built_in_styles_pass_the_checks`: a config whose own styles are copies of the four built-ins with new ids has no errors and no warnings.
- [ ] **Step 2: Run them and see them fail.** Run `dotnet test test/DCCRailway.Api.Test --filter StyleColoursTests < /dev/null` and the `StylesTests` filter. Expected: build errors, then failing checks.
- [ ] **Step 3: Implement** `StyleColours` and `CheckStyles`.
- [ ] **Step 4: Run them and see them pass.** Expected: all pass.
- [ ] **Step 5: Commit** `config: style colours, and styles are checked`.

### Task 3: Tokens, this device's pick, and the style sheet in both shells

**Files:**
- Create `src/DCCRailway.Web/State/StyleTokens.cs`, `src/DCCRailway.Web/State/StyleChoice.cs` and `src/DCCRailway.Web/Shell/StyleSheet.razor`.
- Modify `Shell/MainLayout.razor` and `Shell/ThrottleLayout.razor`: `<StyleSheet State="@Ready"/>` first, outside the `Ready` check.
- Modify `src/DCCRailway.Web.Wasm/Program.cs` and `src/DCCRailway.Throttle.Wasm/Program.cs`: `AddSingleton<StyleChoice>()`.
- Modify `wwwroot/css/fascia.css` as described in Decided here.
- Register `StyleChoice` over a `FakeDeviceStore` in the bUnit setups that render a shell: `ShellTests`, `ThemeTests`, `Throttle/ThrottleLayoutTests`.
- Tests: `test/DCCRailway.Web.Test/StyleTokensTests.cs` and `StyleSheetTests.cs`, and update `ThemeTests.cs`.

**Interfaces:**
- Consumes `Styles.Find` (Task 1) and `StyleColours` (Task 2).
- Produces:
  - `StyleTokens.Of(StyleConfig) -> IReadOnlyList<KeyValuePair<string,string>>`
  - `StyleTokens.Css(StyleConfig) -> string`: `:root{--dcc-accent:#2952E3;…}`, declarations in table order.
  - `StyleTokens.Inline(StyleConfig) -> string`: the same declarations with no selector, for a `style` attribute.
  - `StyleChoice(IDeviceStore)`, with `const string Key = "dcc.style"`, `string? Id`, `Task LoadAsync()` (reads it once), `Task UseAsync(string id)` (keeps it and raises `Changed`), and `event Action? Changed`.
  - `StyleSheet`, with `[Parameter] RailwayState? State`. It renders `<style id="dcc-style">` holding `Css(Styles.Find(own styles, choice.Id))`, and re-renders on `Changed` and on config changes (`State.Watch(StateKind.Config, …)`).

- [ ] **Step 1: Write the failing tests.**
  - `StyleTokensTests`:
    - `Cobalt_tokens`: accent `#2952E3`, accent-ink `#FFFFFF`, accent-text `#2952E3`, soft `#E5EAFC`, map-bg `#FBFCFD`, panel-2 `#F6F8FB`, line `#D3D8DF`, radius `12px`, radius-big `16px`, glow `drop-shadow(0 0 7px rgba(41, 82, 227, 0.45))`, heading-case `none`.
    - `Orange_ink_is_slate`
    - `Transit_is_flat_and_metro`: shadow `none`, glow `none`, track-west `#C2255C`, track-east `#0B7480`, radius `6px`.
    - `Lines_tracks_are_slate_grey`: Cobalt's track-west and track-east are both `#3F4E63`.
    - `Heritage_has_capital_headings`: `uppercase`, `1px`.
    - `Css_lists_every_token_once`: 20 declarations.
  - `StyleSheetTests`:
    - `No_pick_shows_cobalt`
    - `A_stored_pick_is_used`: the store holds `heritage`, so the sheet contains `--dcc-accent:#1E6B4A`.
    - `StyleChoice_falls_back_to_cobalt_for_an_unknown_id`: the store holds `gone`, so the sheet shows Cobalt and the store still holds `gone`.
    - `Using_a_style_changes_the_sheet_at_once`
    - `An_own_style_edited_elsewhere_restyles_at_once`: the device uses `mine`; a config change to `mine`'s accent re-renders the sheet with the new accent.
    - `The_throttle_shell_has_the_sheet_too`
  - `ThemeTests`: the palette cases become `--dcc-bg #EDF1F7`, `--dcc-panel #FFFFFF`, `--dcc-text #15202E`, `--dcc-stop #D42F1E`, `--dcc-accent #2952E3`, and `--rz-primary` resolving to `#2952E3`. Keep the thrown, unknown and active cases as they are.
- [ ] **Step 2: Run them and see them fail.** Run `dotnet test test/DCCRailway.Web.Test --filter "StyleTokensTests|StyleSheetTests|ThemeTests" < /dev/null`. Expected: build errors, then the changed theme cases fail.
- [ ] **Step 3: Implement** them. `Resolve` in ThemeTests follows `var(...)` chains, so the palette must resolve through the tokens.
- [ ] **Step 4: Run them and see them pass,** then run all of `DCCRailway.Web.Test`. Expected: all pass. A shell test failing on a missing `StyleChoice` means its setup was missed.
- [ ] **Step 5: Commit** `web: style tokens, chosen on each device`.

### Task 4: The Appearance page

**Files:**
- Create `src/DCCRailway.Web/Pages/Appearance.razor` (`@page "/settings/appearance"`), `src/DCCRailway.Web/Components/StylePreview.razor` and `Components/StyleContrast.razor`.
- Modify `Pages/Settings.razor`: add the Appearance section above "Throttle looks".
- Add CSS to `fascia.css`: `.dcc-style-row`, `.dcc-swatch` (24 px squares with a 1 px `--dcc-line` border), `.dcc-style-preview`. Everything uses the tokens.
- Test: `test/DCCRailway.Web.Test/AppearancePageTests.cs`.

**Interfaces:**
- Consumes `StyleChoice`, `StyleTokens.Inline` and `Styles`.
- Produces:
  - `StylePreview`, with `[Parameter] StyleConfig Style`.
  - `StyleContrast`, with `[Parameter] StyleConfig Style`. It renders the line from Decided here.

- [ ] **Step 1: Write the failing tests:**
  - `Lists_the_four_built_in_then_the_layouts_own`: names in order, with `mine` last showing "Edit" and the others "Built in".
  - `Cobalt_is_in_use_when_nothing_is_picked`: its button reads "In use on this device" with `aria-pressed="true"`.
  - `Use_on_this_device_keeps_the_pick`: pressing Heritage's button stores `heritage` and the button reads "In use on this device".
  - `A_removed_style_shows_cobalt_in_use`
  - `Make_a_copy_links_to_add_from`: the href is `add/styles?from=transit`.
  - `Preview_carries_the_tokens_and_hides_from_readers`: the preview root's style contains `--dcc-accent:#2952E3`; its contents have `aria-hidden="true"`; the caption reads "Preview of Cobalt"; there are no buttons or links inside.
  - `Settings_links_to_appearance`
- [ ] **Step 2: Run them and see them fail.** Run `dotnet test test/DCCRailway.Web.Test --filter AppearancePageTests < /dev/null`. Expected: build errors.
- [ ] **Step 3: Implement** them.
- [ ] **Step 4: Run them and see them pass.** Expected: all pass.
- [ ] **Step 5: Commit** `web: Settings › Appearance, pick a style for this device`.

### Task 5: Making and editing a style

**Files:**
- Create `src/DCCRailway.Web/Pages/StyleItem.razor` (`@page "/settings/styles/{Id}"` and `@page "/add/styles"`, with `[SupplyParameterFromQuery(Name = "from")] string? From`) and `src/DCCRailway.Web/Editing/StyleFields.razor`.
- Test: `test/DCCRailway.Web.Test/StyleItemTests.cs`.

**Interfaces:**
- Consumes `ItemPage`, `ItemForm<T>`, `EditFrame` (as `LookItem` uses them), `StylePreview`, `StyleContrast` and `StyleColours`.
- Produces `StyleItem.Clean(StyleConfig) -> StyleConfig`, which is `internal static` so the tests can call it.

- [ ] **Step 1: Write the failing tests:**
  - `Add_from_copies_the_style`: `/add/styles?from=heritage` opens with accent `#1E6B4A`, Capital headings checked and Name "Heritage copy". The id field is blank.
  - `Add_with_no_from_copies_cobalt`
  - `Saving_sends_one_add_edit`: one edit, kind `styles`, carrying the cleaned item.
  - `Clean_upper_cases_colours`: `#7a3ec8` becomes `#7A3EC8`.
  - `Clean_drops_defaults`: Radius 12, Glow true, Shadows true and CapitalHeadings false all become null, and a blank note is dropped.
  - `Clean_drops_metro_colours_on_lines`
  - `Metro_map_shows_the_two_line_colours`: the inputs labelled "Westbound line" and "Eastbound line" appear only when Metro map is checked.
  - `Corners_shows_its_value`: setting the range to 4 shows "4 px".
  - `Undo_my_edits_puts_back_the_opened_style`: change the accent, then press "Undo my edits", and the accent is the original again.
  - `Contrast_line_warns_for_a_mid_grey_accent`: accent `#808080` shows "Text on the accent: 4.1 to 1, hard to read. Try a darker or lighter accent."
  - `Contrast_line_for_cobalt_is_easy_to_read`: "Text on the accent: 6.1 to 1, easy to read."
  - `Preview_follows_the_fields`: after changing the accent, the preview's style carries the new accent.
  - `Built_in_ids_cannot_be_edited`: `/settings/styles/cobalt` shows "There is no style cobalt on this layout." (the frame's usual missing-item notice).
- [ ] **Step 2: Run them and see them fail.** Run `dotnet test test/DCCRailway.Web.Test --filter StyleItemTests < /dev/null`. Expected: build errors.
- [ ] **Step 3: Implement** them. Each colour input has a `<label for>`, and the hex shown beside it is plain text, not a second input.
- [ ] **Step 4: Run them and see them pass,** then run all of `DCCRailway.Web.Test`. Expected: all pass.
- [ ] **Step 5: Commit** `web: make and edit your own style`.

### Task 6: In a real browser, the demo and the docs

**Files:**
- Create `test/DCCRailway.Web.E2E/AppearanceTests.cs`.
- Modify `README.md`: add a `styles.json` entry under the config reference, with the fields and defaults from Decided here.
- Modify `docs/superpowers/STATUS.md`: mark step 1 done and name step 2 as next.

- [ ] **Step 1: Write the e2e tests:**
  - `Picking_a_style_restyles_the_app_and_is_remembered`:
    - Go to `/settings/appearance` and press Heritage's "Use on this device".
    - `getComputedStyle(document.documentElement).getPropertyValue('--dcc-accent').trim()` is `#1E6B4A`.
    - Reload: it's still `#1E6B4A`.
    - Go to `/status`: it's still `#1E6B4A`.
  - `A_style_made_here_is_saved_on_the_layout`:
    - Make a copy of Cobalt named "Club", accent `#7A3EC8`, and save.
    - The Appearance list shows "Club" with "Edit".
    - Remove it from its page; the list no longer shows it.
- [ ] **Step 2: Run them.** Run `./scripts/test.sh --e2e`. Expected: the two new tests pass and the whole browser suite is green.
- [ ] **Step 3: Run the unit suites.** Run `./scripts/test.sh`. Expected: all unit suites pass.
- [ ] **Step 4: Commit** `web: styles in a real browser; README and status`.
