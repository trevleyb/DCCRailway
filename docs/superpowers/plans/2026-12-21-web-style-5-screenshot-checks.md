# Styling step 5: screenshot checks, implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** catch any unintended change to the look.
- The browser tests compare key pages, in all four built-in styles, against reference images kept in the repository.
- A change nobody meant to make fails a test, with an image showing where.

**Architecture:**
- **One helper does the checking:** `ScreenshotCheck.MatchAsync` in the e2e project.
  - It takes a steady screenshot: animations off, caret hidden, fonts loaded, changing text masked.
  - It compares that screenshot with a reference PNG under `test/DCCRailway.Web.E2E/baselines/<os>/`.
  - The browser decodes both PNGs and compares them on a canvas, so no image library is added.
  - **When they differ,** it writes the new screenshot and a diff image to the git-ignored `screenshots/` folder, and the test fails.
  - **To accept a change,** run with `DCC_UPDATE_SCREENSHOTS=1`, which rewrites the reference images.
- **One new fixture, `LookChecks`, picks the pages and styles.** The existing tests keep writing their screenshots as they do now.
- **Before any reference image is taken,** Task 1 fixes the step 4 review's small issues, so the references don't capture known faults.

**Tech Stack:** .NET 11, Microsoft.Playwright.NUnit 1.66.0 (`PageScreenshotOptions.Mask`, `Animations`, `Caret`), installed Google Chrome, NUnit, bUnit.

**Spec:** `docs/superpowers/specs/2026-12-21-web-look-design.md`, "Building it", item 5:
> Add screenshot checks to the browser tests.

The spec says nothing more, so this plan decides the rest. The decisions are listed below.

## Decisions this plan makes

1. **Reference images are kept per operating system:** `baselines/mac`, `baselines/linux` and `baselines/windows`.
   - Fonts render differently on each, so a Mac image would never match one taken on Linux.
   - **A machine with no folder for its system** skips the checks, saying how to make the images. It doesn't fail.
   - **A folder that exists but lacks one image** fails the test.
   - There is no CI today (`.github/workflows` is absent). Only `mac` is made now.
2. **How close counts as a match:**
   - two pixels match when no channel differs by more than 16 (out of 255);
   - a check passes when at most 0.1% of the pixels differ;
   - **a different size** always fails, and the failure message gives both sizes.
3. **Which pages:**
   - Run trains (1400×900) and the web throttle (390×844), in all four styles: `orange`, `cobalt`, `heritage` and `transit`;
   - Status, desktop and phone;
   - in Cobalt only:
     - Accessories;
     - the turnout `t1`, desktop and phone;
     - the loco `gp9`;
     - Settings;
     - Appearance;
     - the panel editor `main-line`, desktop and phone.

   That is 18 images in all. The style is set by writing `localStorage['dcc.style']` before the page loads.
4. **Full-page screenshots:** a page that grows longer is a change worth seeing.

## Global Constraints

- The spec's Principles are what a reviewer checks the reference images against before they are committed:
  - no black: text `#15202E`;
  - red `#D42F1E` only for Stop, Stop all and Emergency stop;
  - amber `#F2B230` only for an occupied block;
  - touch targets at least 44 px and text at least 13 px with a contrast of at least 4.5:1;
  - a selected item shown with a soft fill and a 2 px accent border, with no underlines and no tabs whose sides curve up.
- No new NuGet packages.
- Commands:
  - every dotnet command needs `export PATH=$HOME/.dotnet:$PATH` first and `< /dev/null` after;
  - the unit tests are `dotnet test test/DCCRailway.Web.Test`;
  - the browser tests are `./scripts/test.sh --e2e`, or `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter ...`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Review Focus

1. **No false failures:** two runs on an unchanged app must match. Watch for:
   - the random layout name;
   - times and "ago" text;
   - the text caret;
   - animations;
   - fonts still loading.

   Task 3 runs the checks twice. (RF1)
2. **A real change is caught:** a one-colour change in a small area fails, and the diff image marks that area. (Task 2, RF2.)
3. **A page that changes size** fails with both sizes in the message, never an exception from the canvas code. (Task 2, RF3.)
4. **A missing reference image fails** and says how to make it; it never passes silently. Rewriting with `DCC_UPDATE_SCREENSHOTS=1` writes the file and passes. (Task 2, RF4.)
5. **The four styles show their differences** in the images: Heritage's capital headings, Transit's metro-map track, and Signal orange's slate text on its buttons. A reviewer checks for these, and Task 3 checks one computed value per style. (RF5.)

---

### Task 1: Fix the step 4 review's small issues

**Files:**
- Modify: `src/DCCRailway.Web/wwwroot/css/fascia.css`:
  - `:root`: `--dcc-rule`, `--rz-text-secondary-color` and `--rz-text-tertiary-color` (lines ~95–115);
  - the field-label variables;
  - the tab hover variable;
  - the editor canvas and grid `#D5DBD0` (~2249, 2253);
  - the file-picker rule (~1822).
- Modify: `src/DCCRailway.Web/Pages/Connections.razor:44`: Edit becomes `dcc-button dcc-button--quiet`.
- Modify: `docs/superpowers/STATUS.md`: remove the five fixed items from "Deferred minors (from the styling step 4 review)". The sixth, test coverage, is answered by Task 3.
- Test: `test/DCCRailway.Web.Test/ThemeTests.cs`; `test/DCCRailway.Web.Test/ConnectionsPageTests.cs`.

**Interfaces:**
- Produces the colours the reference images in Task 3 capture. Nothing later calls into this task.

- [ ] **Step 1: Write the failing tests.**
  - In ThemeTests, extend `No_colour_from_the_old_palette_is_left`:
    - add `"rgba(23, 38, 43"` and `"#D5DBD0"` to `old`;
    - compare with the whitespace removed on both sides, so `rgba(23,38,43` is also caught.
  - New test `Field_labels_and_tab_hovers_use_the_tokens`, checking the declared values:
    - `--rz-input-placeholder-color` is `var(--dcc-muted)`;
    - `--rz-form-field-label-focus-color` is `var(--dcc-accent-text)`;
    - `--rz-tabs-tab-selected-top-border-color` is `var(--dcc-line)`;
    - `--dcc-rule` is `var(--dcc-line)`;
    - `--rz-text-secondary-color` and `--rz-text-tertiary-color` are `var(--dcc-muted)`.
  - The same test checks that the file-picker rule exists: `.dcc-file-choice:has(.dcc-file-input:disabled) .dcc-button` contains `opacity: 0.6`.
  - In `ConnectionsPageTests`, new test `Edit_on_a_connection_is_a_quiet_button`: every `a` with the text "Edit" has the class `dcc-button--quiet`.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `dotnet test test/DCCRailway.Web.Test --filter "FullyQualifiedName~old_palette|FullyQualifiedName~Field_labels_and_tab|FullyQualifiedName~Edit_on_a_connection"`.
  - Expected: three FAIL.
- [ ] **Step 3: Make the changes** the tests name.
  - Remove `--rz-form-field-label-color`: Radzen 13.7.0 never reads it.
  - `.dcc-file-choice` and `.dcc-file-input` are the classes `Import.razor` and `LocoPicture.razor` use; put the new rule beside `.dcc-file-input:disabled` (~1822).
- [ ] **Step 4: Run the Web suite.** Expected: all PASS.
- [ ] **Step 5: Commit** with the message `style: the step 4 review's small fixes (old ink, field labels, tab hover, quiet Edit, disabled file picker)`.

### Task 2: The screenshot check

**Files:**
- Create: `test/DCCRailway.Web.E2E/ScreenshotCheck.cs`.
- Create: `test/DCCRailway.Web.E2E/ScreenshotCheckTests.cs`.
- Modify: `test/DCCRailway.Web.E2E/E2ERun.cs`: add `BaselineFolder`.

**Interfaces:**
- Consumes: `E2ERun.ScreenshotFolder`, `E2ERun.RepositoryRoot`, `E2ERun.Browser`.
- Produces:

```csharp
internal static class ScreenshotCheck {
    /// <summary>"mac", "linux" or "windows".</summary>
    public static string System { get; }
    /// <summary>Takes a steady full-page screenshot of the page and compares it with {baselines}/{name}.png.
    /// Masks .dcc-layout-name and every extra mask. Fails (NUnit Assert) on a difference, writing {name}-actual.png and
    /// {name}-diff.png to E2ERun.ScreenshotFolder; with DCC_UPDATE_SCREENSHOTS=1 it writes the baseline and passes.
    /// Calls Assert.Ignore when the folder for this system does not exist and nothing is being updated.</summary>
    public static Task MatchAsync(IPage page, string name, IEnumerable<ILocator>? mask = null, string? baselines = null);
    /// <summary>The comparison alone, in the browser: the share of pixels that differ by more than the tolerance, or a
    /// size mismatch. Writes a diff PNG (differing pixels red, the rest faded) when diffPath is given.</summary>
    public static Task<Comparison> CompareAsync(byte[] expected, byte[] actual, string? diffPath = null);
}
internal sealed record Comparison(int Width, int Height, int ActualWidth, int ActualHeight, long Differing) {
    public bool SameSize => Width == ActualWidth && Height == ActualHeight;
    public double Share => SameSize ? (double)Differing / ((long)Width * Height) : 1;
}
```

- `E2ERun.BaselineFolder` is `Path.Combine(RepositoryRoot, "test", "DCCRailway.Web.E2E", "baselines", ScreenshotCheck.System)`.
- Constants: `Tolerance = 16` per channel, `MaxShare = 0.001`.

- [ ] **Step 1: Write the failing tests** in `ScreenshotCheckTests`, `[Category("E2E")]`.
  - They use a page with fixed content (`page.SetContentAsync`), no server, and a temporary baselines folder under `Path.GetTempPath()`.
  - `The_same_page_matches_itself`:
    - set the content to `<div style="width:200px;height:100px;background:#2952E3"></div>`;
    - `MatchAsync` with `DCC_UPDATE_SCREENSHOTS=1` writes the reference;
    - without the variable, a second `MatchAsync` passes.
    - Set the variable with `Environment.SetEnvironmentVariable` and clear it in a `finally`.
  - `A_small_colour_change_is_caught` (RF2):
    - compare two screenshots of 400×300 content that differ in one 20×20 square (`#2952E3` against `#F26B1D`);
    - `CompareAsync` gives `Differing` equal to 400 (± 40 for anti-aliasing) and `Share > 0.001`;
    - the diff PNG exists, and its pixel at the square's centre is red `(255, 0, 0)`: draw it on a canvas in a blank page and read the pixel with `getImageData`.
  - `A_different_size_fails_with_both_sizes` (RF3): through `MatchAsync`, the reference is 200×100 and the page 200×150. `Assert.ThrowsAsync<AssertionException>`, and the message contains `200×100` and `200×150`.
  - `A_missing_baseline_fails_and_says_how_to_make_it` (RF4):
    - the folder exists but lacks the file;
    - `MatchAsync` throws `AssertionException` whose message contains `DCC_UPDATE_SCREENSHOTS=1`;
    - `{name}-actual.png` is written.
  - `No_folder_for_this_system_skips`: with a baselines path that doesn't exist, `MatchAsync` throws `IgnoreException`.
- [ ] **Step 2: Run them and see them fail.**
  - Run: `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter "FullyQualifiedName~ScreenshotCheckTests"`.
  - Expected: a build error, because `ScreenshotCheck` doesn't exist yet.
- [ ] **Step 3: Implement `ScreenshotCheck`.**
  - **The steady screenshot:**
    - first `await page.EvaluateAsync("document.fonts.ready")`;
    - then `page.ScreenshotAsync(new() { FullPage = true, Animations = ScreenshotAnimations.Disabled, Caret = ScreenshotCaret.Hide, Mask = [page.Locator(".dcc-layout-name"), ..mask], MaskColor = "#FF00FF" })`.
  - **`CompareAsync`** runs in a fresh page from `E2ERun.Browser`: a new context, `about:blank`. It passes both PNGs as base64 data URLs to one `EvaluateAsync` that:
    1. loads both into `Image`s;
    2. if the sizes differ, returns the sizes;
    3. otherwise draws each on a canvas and counts the pixels where any of R, G or B differs by more than 16;
    4. when asked, builds the diff canvas and returns it as a data URL, which C# writes to `diffPath`.
  - **Failure message:** `"{name}: {Share:P2} of pixels differ (allowed 0.10%); see {actual} and {diff}. If the change is meant, run with DCC_UPDATE_SCREENSHOTS=1 and commit the new baseline."`
- [ ] **Step 4: Run them.**
  - Run: the same command as Step 2.
  - Expected: 5 PASS.
- [ ] **Step 5: Commit** with the message `e2e: the screenshot check (compare with a baseline, diff on failure)`.

### Task 3: The look checks and their reference images

**Files:**
- Create: `test/DCCRailway.Web.E2E/LookChecks.cs`.
- Create: `test/DCCRailway.Web.E2E/baselines/mac/*.png`. These are the 18 images, written by the update run.
- Modify: `scripts/test.sh`: add `--update-screenshots`, which runs the e2e tests with `DCC_E2E=1 DCC_UPDATE_SCREENSHOTS=1`, and add it to the usage line.
- Modify: `README.md`, testing section; `docs/superpowers/STATUS.md`.

**Interfaces:**
- Consumes: `ScreenshotCheck.MatchAsync` (Task 2) and the fixes from Task 1.
- Produces: the baselines folder, and the `--update-screenshots` way to refresh it.

- [ ] **Step 1: Write `LookChecks`**, `[TestFixture, Category("E2E"), NonParallelizable]`. Each check:
  1. starts `ServerProcess`;
  2. opens a context of the given size;
  3. calls `context.AddInitScriptAsync("localStorage.setItem('dcc.style', '<id>')")`;
  4. goes to the page and waits for the locator below;
  5. calls `MatchAsync(page, "<name>")`.

  The checks, with what each waits for:
  - `Run_trains_in_each_style([Values("orange", "cobalt", "heritage", "transit")] string style)`:
    - 1400×900, `/run`, wait for `.dcc-run-plan`, name `run-trains-{style}`;
    - also assert that the computed `--dcc-accent` on `documentElement` is the style's accent (`#F26B1D`, `#2952E3`, `#1E6B4A`, `#0B7480`). This is RF5.
  - `The_throttle_in_each_style(...)`: 390×844, `/throttle`, wait for `button.dcc-pick-loco`, name `throttle-{style}`.
  - `Pages_in_cobalt`, one `TestCase` per page:

    | Name | Size | Path | Wait for |
    |---|---|---|---|
    | `status` | 1400×900 | `/status` | `#dcc-turnouts` |
    | `status-phone` | 390×844 | `/status` | `#dcc-turnouts` |
    | `accessories` | 1400×900 | `/accessories` | `.rz-tabview-selected` |
    | `turnout` | 1400×900 | `/accessories/turnouts/t1` | `.dcc-form` |
    | `turnout-phone` | 390×844 | `/accessories/turnouts/t1` | `.dcc-form` |
    | `loco` | 1400×900 | `/roster/gp9` | `.dcc-form` |
    | `settings` | 1400×900 | `/settings` | `section.dcc-panels-list` |
    | `appearance` | 1400×900 | `/settings/appearance` | `.dcc-style-preview` |
    | `panel-editor` | 1400×900 | `/panels/main-line` | `.dcc-editor-tools` |
    | `panel-editor-phone` | 390×844 | `/panels/main-line` | `.dcc-editor-tools` |
  - `A_moving_loco_stop_is_red_in_each_style(...)` (the step 4 coverage gap):
    - 390×844, `/throttle`;
    - pick `gp9` as `ThrottleTests.ThrottleAsync` does, and set the lever to 20;
    - `button.dcc-throttle-stop` and `button.dcc-emergency-stop` have `background-color` `rgb(212, 47, 30)`.
    - This is an assertion, not a screenshot.
- [ ] **Step 2: Run without reference images and see the checks skip.**
  - Run: `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter "FullyQualifiedName~LookChecks"`.
  - Expected: the `MatchAsync` checks are Skipped, saying `baselines/mac` doesn't exist. The stop and accent assertions PASS.
- [ ] **Step 3: Make the reference images and look at every one.**
  - Run: `./scripts/test.sh --update-screenshots`, which runs all e2e tests; `MatchAsync` writes only the 18 baselines.
  - Read each of the 18 PNGs. Check each against the Global Constraints' Principles and against the RF5 differences between the styles.
  - Fix and ledger anything wrong before committing. A reference image that captures a fault makes the fault permanent.
- [ ] **Step 4: Run twice and see them match** (RF1).
  - Run: `./scripts/test.sh --e2e`, twice.
  - Expected: all PASS both times, with no `*-actual.png` written.
  - If a check differs between runs:
    1. find what changed in its diff image;
    2. mask that element in that check, passing its locator in `mask`;
    3. remake that one image.

    Ledger each mask.
- [ ] **Step 5: See a real change caught** (RF2, end to end).
  - Temporarily change `.dcc-button`'s `border-radius` to `0` in `fascia.css`.
  - Run: `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter "FullyQualifiedName~LookChecks"`.
  - Expected: `turnout`, `settings` and others FAIL, with diff images marking the buttons.
  - Undo the change, rerun, and expect PASS. Ledger the result.
- [ ] **Step 6: Update the docs.**
  - README, testing section, a short paragraph:
    > The browser tests compare key pages, in each built-in style, with reference images in `test/DCCRailway.Web.E2E/baselines/<system>/`. A difference fails the test and writes the new screenshot and a diff image to `test/DCCRailway.Web.E2E/screenshots/`. When a change to the look is meant, run `scripts/test.sh --update-screenshots`, look at the new images, and commit them. A system with no folder of its own skips the comparison.
  - STATUS.md:
    - styling step 5 is done;
    - next is dark mode, as a setting on each style;
    - note that the reference images were made on macOS only.
- [ ] **Step 7: Run everything and commit.**
  - Run: `./scripts/test.sh`, then `./scripts/test.sh --e2e`.
  - Expected: all PASS.
  - Commit the baselines with the code. The message is `e2e: look checks of key pages in each style, with reference images`.
