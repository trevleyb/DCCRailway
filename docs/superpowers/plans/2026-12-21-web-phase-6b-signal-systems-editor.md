# Web Phase 6B: The Signal Systems Editor — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Define a signal system in the browser (its heads and lamps, its aspects in order, each lamp off, on or flashing), see each aspect drawn, try an aspect on a real signal, and open a rule book's text one click away; ending with a three-lamp system with a flashing-yellow aspect shown on a panel.

**Architecture:** The server already stores signal systems (`ConfigKind.SignalSystems`, `SignalSystemConfig`: aspect → head → lamp → `on`/`off`/`flash`, checked by ConfigValidator) and rule books (`ConfigEdit.SetRuleBook`, `GET /api/rules/{book}`). This phase is the browser: a grid model `SystemGrid` that turns the nested dictionaries into heads, lamps and ordered aspect rows and back; a `SignalSystemItem` page built on `ItemPage`/`ItemForm` like `RouteItem`; a list page `/signal-systems` that also lists rule books; a rule-book text page. The one client addition is reading a rule book's text.

**Tech Stack:** .NET 11, Blazor WASM RCL, Radzen, NUnit 4, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md` (Phase 6 front end: "the Signal systems editor: aspects in order, each lamp off, on or flashing, the rule for each, 'try it'; … the rule-book text one click away"; "Ends with: a three-lamp system with a flashing-yellow aspect defined in the browser and shown on a panel").

## Global Constraints

- Every state has a word, a letter or a shape; colour is never the only signal.
- Touch targets 44 px; text at least 13 px; no sideways scroll at 390 px wide.
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`, and `< /dev/null` on `dotnet test`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Decided here

- **Scope.** The guided editor for the common rules, joining heads into masts and the import's yard-signal conversion are Phase 6C. "The rule for each" aspect lives in rule books; here a rule book's text is shown and edited as text, one click from the list.
- **Lamps written.** A saved system names every lamp of every head in every aspect, `off` included, so a head or lamp that is off everywhere survives a reload. Lamp states are written `on`, `off`, `flash`; shown as "on", "off", "flashing".
- **Order.** Aspects keep the order of the rows; heads and lamps the order they were added (from a saved system: first seen over the aspects).
- **Try it** holds a chosen signal that uses this system at the chosen aspect (`HoldSignalAsync`) and **Let it go** releases it (`ReleaseSignalAsync`). It tries the system as saved, so it is offered only when the form has no unsaved changes.

## Review Focus

1. A saved system whose aspects name different heads or lamps (one aspect lists a lamp another omits): the grid shows the union, the missing ones as off, and saving writes them all.
2. Renaming a head or a lamp, or removing one, with aspects already set: every aspect follows.
3. Two aspects, heads or lamps with the same name, or a blank one: Save is refused with the reason in words.
4. Try it on a signal whose hold is refused (link down, or the server says no): the reason shows; nothing claims it worked.
5. A rule book whose text fails to parse on save: the checker's messages show, the text typed stays.

---

### Task 1: The grid model

**Files:** Create `src/DCCRailway.Web/Editing/SystemGrid.cs`; Test `test/DCCRailway.Web.Test/SystemGridTests.cs`.

**Produces:**
```csharp
public sealed class SystemGrid {
    public sealed class Head { public string Name; public List<string> Lamps; }
    public sealed class Aspect { public string Name; public Dictionary<(string Head, string Lamp), string> States; } // "on" | "off" | "flash"
    public string Id; public string? Note;
    public List<Head> Heads; public List<Aspect> Aspects;
    public static SystemGrid From(SignalSystemConfig c);
    public SignalSystemConfig ToConfig();
    public string State(Aspect a, string head, string lamp);        // "off" when not set
    public void RenameHead(Head h, string name); public void RenameLamp(Head h, int lamp, string name);
    public void RemoveHead(Head h); public void RemoveLamp(Head h, int lamp);
    public string? Problem();   // first of: blank or repeated aspect, head, or lamp-in-a-head name; null when fine
}
```
Tests (names and the values they assert):
- `From_takes_heads_and_lamps_in_first_seen_order_and_the_union` — aspects `Clear {main: green on}`, `Stop {main: red on, yellow off}` → head `main` lamps `green, red, yellow`; `State(Clear, main, red) == "off"`.
- `ToConfig_writes_every_lamp_of_every_aspect_in_row_order` — round trip: `Clear.main == {green: on, red: off, yellow: off}`; `Aspects.Keys` in row order.
- `Renaming_a_lamp_carries_its_states` / `Renaming_a_head_carries_its_states`.
- `Removing_a_lamp_or_head_drops_its_states`.
- `Problem_names_blank_and_repeated_names` — `"an aspect has no name"`, `"two aspects are called Stop"`, `"two heads are called main"`, `"head main has two lamps called red"`, `"a head has no name"`, `"head main has a lamp with no colour"`, `"the signal system has no id"`.

Steps: write tests → run (`dotnet test test/DCCRailway.Web.Test --filter SystemGridTests`; Expected: build error) → implement → run (pass) → commit `web: a signal system as a grid of heads, lamps and aspects`.

### Task 2: The signal system page

**Files:** Create `src/DCCRailway.Web/Pages/SignalSystemItem.razor` (`/signal-systems/{Id}`, `/add/signal-systems`), `src/DCCRailway.Web/Editing/SignalSystemFields.razor`, `src/DCCRailway.Web/Components/AspectLamps.razor`; Modify `fascia.css`; Test `test/DCCRailway.Web.Test/SignalSystemPageTests.cs`.

**Consumes:** `SystemGrid` (Task 1); `ItemPage`, `ItemForm<SignalSystemConfig>(ConfigKind.SignalSystems, …)`, `EditFrame`.

The fields keep a `SystemGrid` and send `ToConfig()` as the item on every change; `Reason` adds `SystemGrid.Problem()`.
- **Id**, **Note** text fields.
- **Heads** fieldset: per head, "Head name", its lamps each a "Lamp colour" text box with **Remove** (`aria-label "Remove lamp {colour}"`), **Add a lamp**, **Remove head**; **Add a head** (a new head is `head{n}` with lamps `red`, `yellow`, `green` when it is the first head, else no lamps).
- **Aspects** list (`ol.dcc-aspects`), one `li.dcc-aspect` per aspect in order: "Aspect name"; per head and lamp a select labelled `"{head} {lamp}"` with options `off`, `on`, `flashing`; **Up**, **Down**, **Remove** (Up disabled first, Down disabled last); then `AspectLamps` drawing it. **Add an aspect** appends `"Aspect {n}"`, all off.
- `AspectLamps` (`Parameters: SystemGrid Grid, SystemGrid.Aspect Aspect`): an SVG per head, one circle per lamp in order, a lit lamp filled with its colour when the colour is red, yellow, green, white, blue, lunar or amber (else ink), an unlit one outlined; a flashing lamp has a dashed ring and the letter `F`; `role="img"` with `aria-label` `"{head}: green on, red off, yellow flashing"`; under it the words, e.g. `"main: yellow flashing"` listing lit lamps only, or `"main: all off"`.

Tests:
- `A_saved_system_opens_as_its_grid` — the demo-like system loads: aspect names in order, select `"main yellow"` of the second aspect shows `flashing`.
- `Choosing_flashing_and_saving_sends_flash` — sent `SignalSystemConfig.Aspects["Approach"]["main"]["yellow"] == "flash"`.
- `Up_and_down_reorder_the_aspects_and_save_in_that_order`.
- `A_repeated_aspect_name_stops_save_with_why` — Save disabled, reason `"two aspects are called Stop"`.
- `The_drawing_says_each_aspect_in_words` — `"main: yellow flashing"`, aria-label `"main: red off, yellow flashing, green off"`.
- `Adding_a_system_starts_with_one_head_of_three_lamps`.

Steps as Task 1; commit `web: the signal system page: heads, lamps and aspects in order`.

### Task 3: Try it

**Files:** Create `src/DCCRailway.Web/Editing/SignalSystemTry.razor`; Modify `SignalSystemItem.razor`; Test `test/DCCRailway.Web.Test/SignalSystemTryTests.cs`.

Under the aspects, section **"Try it"** (`section.dcc-system-try`), only for a saved system: "Signal" select of the signals whose `System` is this id (none: `"No signal uses this signal system yet."`), "Aspect" select of its aspects as saved, **Try it** and **Let it go**. Try it calls `HoldSignalAsync(signal, aspect)`; the status line (`.dcc-try-status`, `role="status"`) then shows the signal's live aspect from the snapshot, `"{signal} shows {aspect}"`. A failure shows its message; nothing else changes. While the form has unsaved changes both buttons are disabled with `"Save first: it tries the system as saved."`; with the link down, `"Not connected to the server"`.

Tests: `Try_it_holds_the_signal_at_the_aspect`, `Let_it_go_releases_it`, `Unsaved_changes_stop_try_it_with_why`, `A_refused_hold_says_why`, `No_signal_uses_it_says_so`. Commit `web: try a signal system's aspect on a real signal`.

### Task 4: The list, and rule books one click away

**Files:** Create `src/DCCRailway.Web/Pages/SignalSystems.razor` (`/signal-systems`), `src/DCCRailway.Web/Pages/RuleBookPage.razor` (`/rule-books/{Name}`); Modify `IRailwayControl` + `RailwayApiClient` (`Task<string?> RuleBookTextAsync(string book, CancellationToken ct)`, null on 404), `FakeControl`, `Accessories.razor` (a link "Signal systems" on the Signals tab), `SignalFields.razor` (a link "Signal systems" beside the system choice); Tests `test/DCCRailway.Web.Test/SignalSystemsPageTests.cs`, `RuleBookPageTests.cs`, Client test for `RuleBookTextAsync`.

- The list: **Signal systems** (each a link to its page, with `"{n} aspects, used by {m} signals"`), **Add a signal system**; **Rule books** (from the catalog's rule books; each a link to `/rule-books/{name}` with `"{n} aspects, {p} patterns"`, or its load error).
- The rule-book page: heading `"Rule book {name}"`, a monospace `textarea` labelled "Rule book text" with the text, **Save** (one `ConfigEdit.SetRuleBook(name, text)`; refusals through `CheckerMessages`), **Cancel** back to the list. Unchanged text: Save disabled with `"Nothing changed"`.

Tests: `It_lists_systems_and_rule_books_with_counts`, `A_rule_book_opens_with_its_text`, `Saving_a_rule_book_sends_its_text`, `A_refused_rule_book_keeps_the_text_and_says_why`, `Accessories_signals_links_to_signal_systems`, and in the client tests `RuleBookText_reads_the_text_and_null_for_none`. Commit `web: the signal systems list, and rule books as text`.

### Task 5: End to end and README

- E2E `test/DCCRailway.Web.E2E/SignalSystemsTests.cs` on a copy of the demo with a `D-end` signal piece on the main line: add signal system `three-lamp` with head `top` lamps `red`, `yellow`, `green` and aspects `Clear` (green on), `Approach` (yellow on), `Advance approach` (yellow flashing), `Stop` (red on); save; change signal `D-end` to `three-lamp`, save; on the system page Try it `D-end` at `Advance approach`; on Run trains the panel's signal is named `"Signal D-end, Advance approach"`. A second test: the system page at 390 × 844 fits (`AssertFitsAPhoneAsync`); screenshots `signal-system.png`, `signal-system-phone.png`, looked at.
- README: a "Signal systems" section; the e2e list.
- Run `scripts/test.sh` and `scripts/test.sh --e2e`; commit `web: the signal systems editor; Phase 6B end to end`.
