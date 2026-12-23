# Web refresh R5: Details (the item-page pattern) — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Every item page in the prototype's item-page pattern (§2d): a page title with its tile and buttons, sections as cards with one header bar each, Save and Cancel at the bottom left and Remove at the bottom right; the loco page as §2d (photo with the loco's fields, How it is driven, function keys in two side-by-side tables with a ★ for Favourites); Decoder settings as §9 (where the loco is and the decoder across the top, groups on the left, the settings, changed rows with an accent bar, the changes and saved copies on the right).

**Architecture:** `EditFrame` (every item page uses it) draws `PageHeader` with an `Actions` slot and the page's `Section`, and the button row in the new look; `section.dcc-form-section` becomes a card whose `h2` (or `legend`) is the header bar, by CSS, so all eleven item pages change at once. A new `FormBar` part draws a bar with a note and buttons where a section needs them. The loco page re-groups `LocoFields`; `FunctionRows` becomes `FunctionKeys` (two tables F0–F14 and F15–F28). `LocoFunction` gains `Favourite`. Decoder settings get groups worked out from their CVs (`DecoderGroups`).

**Tech Stack:** .NET 11, Blazor WASM, bUnit, NUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-23-web-refresh-design.md`; prototype `docs/superpowers/mockups/2026-12-23-refresh/prototype.html` (`#s-2d`, `#s-9`, `#s-4`, `#s-7`).

## Global Constraints

- The prototype is the design authority: its words, order and buttons.
- Amber only means occupied: a changed decoder row is tinted with the accent and an accent bar.
- Touch controls 44 px on a phone; headings never wrap; no page scrolls sideways at 390 px.
- Existing behaviour (save, cancel, remove with its question, changed elsewhere, checker messages) stays.
- Never commit `DCCRailway.sln.DotSettings.user`.

## Review Focus

1. An item page for a missing item (a stale link): still says there is none and links back, with the new title. Test: `EditFrameTests.A_missing_item_says_so_under_the_title` (Task 1).
2. A loco with functions above F28 or two rows of one number (old files): every row still shows and saves; the two tables split at F14. Test: `FunctionKeysTests.Rows_past_28_go_in_the_second_table` (Task 2).
3. A decoder with no setting in a known group: one group "All settings", no empty groups listed. Test: `DecoderGroupsTests.Settings_with_no_known_cv_are_other` (Task 3).
4. A group picked, then a search that matches settings in other groups: the search looks in every group. Test: `DecoderPageTests.Find_looks_in_every_group` (Task 3).
5. Phone width: the function tables stack, the decoder columns stack. Test: `ItemPageRulesTests` at 390 (Task 4).

---

### Task 1: The item-page frame

**Files:** Modify `src/DCCRailway.Web/Editing/EditFrame.razor`, every page that uses it (pass `Section`), `src/DCCRailway.Web/wwwroot/css/dcc.css`; create `src/DCCRailway.Web/Components/Parts/FormBar.razor`; tests `EditFrameTests` (new) and the item-page tests that read the old buttons.

**Interfaces:** `EditFrame.Section` (Section, default Settings), `EditFrame.Actions` (RenderFragment?); `FormBar(Title, Section?, Note?, ChildContent=buttons)`.

- [ ] Tests: the title is `.dcc-ptitle h1` with the tile; `Actions` render in the title; Save is `dcc-b dcc-b--primary`, Cancel `dcc-b`, Remove `dcc-b dcc-b--danger` last after a spacer; a missing item still says so.
- [ ] CSS: `.dcc-form-section` a card (white, 1px line, 8px radius, 12px 14px padding, 12px apart); its `h2`/`legend` a bar (17 px condensed, line under, 8 px below); the form a grid of 4 columns of fields ≥ 1100 px, 2 below, 1 on a phone; section `--wide` spans all.
- [ ] Commit "R5: the item-page frame".

### Task 2: The loco page (§2d)

**Files:** Modify `Pages/LocoItem.razor`, `Editing/LocoFields.razor`; replace `Editing/FunctionRows.razor` with `Editing/FunctionKeys.razor`; `LocoFunction.Favourite` in `src/DCCRailway.Api/Service/Config/RailwayConfig.cs`; tests `LocoFormTests`, `FunctionKeysTests`.

- [ ] Title buttons: "← Roster", "Drive" (primary, `throttle?loco=<id>`), "Decoder settings" (saved locos only).
- [ ] Sections "The loco" (photo on the left; Name, Railway, Number, Id; Owner, Era, Status, Tags), "How it is driven" (DCC address, Address kind as Long / Short segments (short only below 128), Runs through, Decoder; bar button "Decoder settings"), "Function keys" (note "These names show on every throttle, phones included. ★ puts a key in Favourites."), "Note".
- [ ] `FunctionKeys`: F0–F28 always listed in two tables (F0–F14, F15–F28) of Key, Name on the throttle, Behaves as (On and off / While held), Fav. (★ toggle, `aria-pressed`); a key with no name and not favourite is not saved; keys above 28 from old files are kept, listed after F28 in the second table.
- [ ] Commit "R5: the loco page as the prototype".

### Task 3: Decoder settings (§9)

**Files:** Modify `Pages/DecoderPage.razor`, `Decoders/DecoderSettings.razor`; create `src/DCCRailway.Web/Decoders/DecoderGroups.cs`; tests `DecoderGroupsTests`, `DecoderPageTests`.

**Interfaces:** `DecoderGroups.Of(IReadOnlyList<DecoderSetting>) → IReadOnlyList<(string Name, IReadOnlyList<DecoderSetting> Settings)>`, in the order Address, Speed and motor, Momentum, Functions, Sound, Configuration, Identity, Other; empty groups left out.

- [ ] Groups by first CV: Address 1, 17, 18, 19; Speed and motor 2, 5, 6, 9, 10, 25, 65–95, 47–48; Momentum 3, 4, 23, 24; Functions 33–46; Configuration 29; Identity 7, 8, 105, 106; Sound when the label says sound or volume; else Other.
- [ ] Page: title with tile and "← The loco"; a strip across the top: Programming track / On the layout as segments, the decoder choice, Identify, Read all; three columns: groups (a button each with its count, All settings first), the settings (a search looks in every group), the right column (changes waiting to be written, Drive, saved copies); a changed row gets `dcc-decoder-changed` with an accent bar and tint.
- [ ] Commit "R5: decoder settings as the prototype".

### Task 4: Connection and Settings pages, browser checks, STATUS

- [ ] Check the connection page (§4) and the Settings tabs (§7) take the frame and section cards; AIU cells stay on the Cab line when wide.
- [ ] `ItemPageRulesTests`: /roster/gp9, /roster/gp9/decoder, /connections/sim, /accessories/turnouts/t1, /settings at 1300 and 390 keep `LayoutRules` and do not scroll sideways.
- [ ] Fix E2E selectors broken by the frame; `./scripts/test.sh --update-screenshots`, view changed baselines; STATUS "R5 done", "Next: R6"; `./scripts/test.sh`; commit "R5: browser checks, baselines and STATUS".
