# Web Phase 6C: Yard Signals, Joining Heads, and Guided Rules — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Finish Phase 6's front end: the import offers to turn the turnouts named Yard Signal into signals; a signal's heads can be joined into another signal; a rule book shows the aspect each case gives, and a guided form writes a common pattern into it.

**Architecture:** All browser-side over what the server already has. `YardSignals.Convert` (pure, `Web/State`) turns the noticed turnout rows of an import proposal into signal rows (one mast per name, one head, a lamp per colour on the turnout's address) and a signal-system row per colour set. A `SignalJoin` section on the signal page sends one edit batch: this mast updated with the other's heads, the other removed. The rule-book page shows `RuleTableAsync` for each pattern, and `RuleTemplates` (pure, `Web/Editing`) writes a block-signal or turnout-signal pattern as rule-book text, appended to the text box for the person to save.

**Tech Stack:** .NET 11, Blazor WASM RCL, NUnit 4, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md` (Phase 6 front end: "a guided editor for the common rules with the rule-book text one click away; join heads into masts; … the yard-signal conversion offered by the import").

## Global Constraints

- Every state has a word, a letter or a shape; colour is never the only signal.
- Touch targets 44 px; text at least 13 px; no sideways scroll at 390 px wide.
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`, and `< /dev/null` on `dotnet test`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Decided here

- **Yard signals.** A noticed turnout's name (as the row has it, e.g. `Track 2 - Exit East - Red`) ends in ` - {colour}` (red, yellow, green, amber, white, blue, lunar; any case). The rest (`Track 2 - Exit East`) names the mast; turnouts with the same rest and area are one mast. The mast: id `yard-{rest as lower-case words joined by -}` (free across every kind, `-2`… when taken, also among rows), name the rest, area the row's area, system `yard-{colours in red, yellow, green, amber, white, blue, lunar order, lower-case, joined by -}`, one head `main` with driver `lamp-outputs`, the turnout's connection, and a lamp per colour on that turnout's address. The system (a new row only when the layout has no system of that id): `Clear` (green on, if green), `Approach` (yellow on, if yellow), `Stop` (red on, if red), each naming every lamp; a set with none of those three has one aspect per colour, `{Colour} on`. A noticed turnout whose name does not end in a colour stays a turnout row. The converted turnout rows leave the list; **Keep them as turnouts** brings them back as they were.
- **Joining.** Only saved signals, and only with no unsaved changes on the page. The other signal's heads are added after this one's; a head whose name is taken becomes `{name}-2`… The batch is `[Update(this), Remove(other)]`; the server refuses it if another signal's rules read the removed one, and the reason shows.
- **Guided rules.** Two templates, matching the demo book: *Block signal* `pattern {name}(next, nextSignal)` with three choices (when the block ahead is occupied; when the next signal shows its stop aspect; otherwise) and *Signal at a turnout* `pattern {name}(next, turnout, diverging, nextSignal, divSignal)` with seven choices (turnout not known; normal and the way ahead occupied; normal and the next signal at stop; normal otherwise; thrown and the diverging way occupied; thrown and its next signal at stop; thrown otherwise). "The next signal shows stop" is written `is {stop}`, where `{stop}` is the stop aspect chosen (default: an aspect named Stop, else the last). Each choice is a select of the book's aspects. The text is shown before it is added; **Add to the text** appends it after a blank line. Nothing is sent until Save.

## Review Focus

1. A yard-signal turnout row the person edited (name or area) before converting: the mast uses the edited name and area.
2. A mast id or system id already taken in the layout, or by another converted row: it gets a number; the system is reused, not added twice.
3. Converting, then keeping them as turnouts, then converting again: no duplicate rows, nothing lost.
4. Joining a signal whose heads share names with this one's, or joining a signal another signal's rules read: names made unique; the refusal shown.
5. A guided pattern whose name is blank, already in the book, or not a single word: Add is refused with the reason.

---

### Task 1: Yard signals as signals

**Files:** Create `src/DCCRailway.Web/State/YardSignals.cs`; Modify `src/DCCRailway.Web/Panels/RouteIds.cs` (add `public static string Free(ConfigSnapshot c, string stem, IReadOnlySet<string>? alsoTaken = null)`, and `For` uses it); Test `test/DCCRailway.Web.Test/YardSignalsTests.cs`.

**Produces:** `public static class YardSignals { public static IReadOnlyList<ImportRow> Convert(IReadOnlyList<ImportRow> rows, IReadOnlyCollection<string> turnoutIds, ConfigSnapshot c); }` — the rows with the named, colour-suffixed turnout rows replaced, in place of the first of each mast, by the mast's row (`ImportChange.New`, `Address` null), and a new system row before the first mast that needs it.

Tests (Chelsea-like rows: NT403 `Track 2 - Exit East - Red` 403, NT404 `… - Green` 404, NT401 `Service Track East - Green` 401, NT402 `Service Track East - Red` 402, all area `Yard Signal`, connection `nce`; plus an ordinary turnout row t1):
- `Pairs_become_one_mast_each_with_a_lamp_per_colour` — masts `yard-track-2-exit-east` (name `Track 2 - Exit East`, area `Yard Signal`, system `yard-red-green`, head `main` lamp-outputs `nce` lamps `{red: 403, green: 404}`) and `yard-service-track-east` (`{red: 402, green: 401}`); t1 stays; no NT40x rows.
- `A_system_row_is_added_once_with_clear_and_stop` — one `SignalSystems` row `yard-red-green`, aspects `Clear {main: {red: off, green: on}}`, `Stop {main: {red: on, green: off}}`.
- `A_system_the_layout_has_is_not_added_again`.
- `Taken_ids_get_a_number` — a block `yard-track-2-exit-east` in the layout → `yard-track-2-exit-east-2`.
- `An_edited_name_and_area_are_used` — the row's name/area, not the item's.
- `A_name_without_a_colour_stays_a_turnout`.

Steps: tests → fail (build) → implement → pass → commit `web: yard-signal turnouts become signals`.

### Task 2: Offered by the import

**Files:** Modify `src/DCCRailway.Web/Pages/Import.razor`; Test `test/DCCRailway.Web.Test/ImportPageTests.cs`.

A turnout notice whose text contains "look like signal lamps" also has **Make them signals** (keeps a copy of the rows before; replaces `_rows` with `YardSignals.Convert(...)`); once converted, the notice shows `"Made {n} signals from {m} turnouts."` and **Keep them as turnouts** (restores the copy). Leave these out / Put them back act only on unconverted rows.

Tests: `Make_them_signals_replaces_the_lamps_with_signal_rows` (rows' kinds and ids; Import count text `Import 3 items` for one mast + one system + t1), `Keep_them_as_turnouts_brings_them_back`, `Importing_sends_the_signals_and_system`. Commit `web: the import offers to make yard-signal turnouts signals`.

### Task 3: Join another signal's heads into this one

**Files:** Create `src/DCCRailway.Web/Editing/SignalJoin.razor`; Modify `AccessoryItem.razor` (after `SignalPlan`, saved masts only); Test `test/DCCRailway.Web.Test/SignalJoinTests.cs`.

Section **"Join heads"**: "Signal to join" select of the other signals (`"{id}, {name}"`; none: `"No other signals."`), text `"Its heads become this signal's, after its own; then {id} is removed."`, button **Join {id} into {this}**. Disabled with `"Save first"` when unsaved, `"Not connected to the server"`, `"Joining"`. Sends `[Update(Signals, this, this with Heads = mine + theirs renamed), Remove(Signals, other)]`; a refusal's messages show in `.dcc-checker`; success notifies `"Signal {other} joined into {this}"`.

Tests: `Joining_sends_one_batch_update_and_remove`, `Taken_head_names_get_a_number`, `A_refusal_says_why`, `Unsaved_changes_stop_join`. Commit `web: join another signal's heads into this one`.

### Task 4: The rule for each case, and guided patterns

**Files:** Create `src/DCCRailway.Web/Editing/RuleTemplates.cs`, `src/DCCRailway.Web/Editing/RuleBookTables.razor`, `src/DCCRailway.Web/Editing/RuleGuide.razor`; Modify `RuleBookPage.razor`; Tests `test/DCCRailway.Web.Test/RuleTemplatesTests.cs`, add to `SignalSystemsPageTests.cs`.

- `RuleTemplates`: `public enum RuleTemplate { Block, Turnout }`; `public static IReadOnlyList<string> Cases(RuleTemplate t)` (the words for each choice, in order, as in Decided here); `public static string Text(RuleTemplate t, string name, string stop, IReadOnlyList<string> aspects)`; `public static string? Problem(string name, IEnumerable<string> patterns)` → `"a pattern needs a name"`, `"the name is one word: letters, digits, - and _"`, `"the book already has a pattern called {name}"`.
- `RuleBookTables` (saved book only): for each pattern of the book (from the catalog), a table (`table.dcc-rule-table`, caption the pattern name) with the columns and one row per case and its aspect; uncovered cases listed as `"No rule covers: …"`; unreachable rules as `"Never reached: line {n}"`; too large: `"Too many cases to list."`.
- `RuleGuide`: **Add a pattern** fieldset: Template (Block signal / Signal at a turnout), Pattern name, "The next signal's stop aspect", one select per case, the text it will add in a `pre.dcc-rule-preview`, **Add to the text** (refused with `Problem`).

Tests: `Block_text_matches_the_demo_books_block_signal` (exact text for name `block-signal`, stop `Stop`, aspects Stop, Approach, Clear), `Turnout_text_has_seven_rules`, `Problem_names_bad_names`; page: `The_book_shows_each_patterns_table`, `Add_to_the_text_appends_the_pattern`, `A_name_already_in_the_book_is_refused`. Commit `web: a rule book's table for each pattern, and guided patterns`.

### Task 5: End to end and README

- E2E `test/DCCRailway.Web.E2E/SignalsFromImportTests.cs`: import ChelseaAndBalmain, **Make them signals**, import; `/api/signals` has 12 `yard-` signals and `/api/signal-systems` (or config) `yard-red-green`. Second test on the demo: on rule book `demo`, add a Block signal pattern `yard-exit` (Stop/Approach/Clear), save, reopen: its table shows. Third: join — copy of the demo with an extra mast `D-exit` (as 6B), on `D-exit`'s page join… no: on the new signal `D-exit` join `E-end`? `E-end` is read by `C-end` (refusal shown). Use two extra masts `X1`, `X2` (copies of D-end, no rules): join `X2` into `X1`; `X1` has four heads.
- README: "Yard signals from the import", "Joining heads", "Guided rules" under Signal systems; the e2e list.
- Run `scripts/test.sh` and `scripts/test.sh --e2e`; commit `web: yard signals, joining heads and guided rules; Phase 6C end to end`.
