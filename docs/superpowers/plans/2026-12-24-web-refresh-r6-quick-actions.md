# Web refresh R6: Quick actions (⌘K) — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The search row at the top of every page becomes the quick-actions bar: type a loco, turnout, route, block, light, sensor, signal or section and act right there (Drive, the turnout's two positions in the style's words, Set, On / Off, Open) without leaving the page; a leading verb ("throw t1", "reverse t1" when the style says Normal / Reverse, "drive gp9", "set A-to-D") makes that action the one Enter does.

**Architecture:** A pure finder `Shell/QuickActions.cs` turns the typed words, the layout's config and the style's `StateWords` into at most 8 results, each with its actions. `SearchRow.razor` lists them (arrow keys move, Enter does the first result's default action, each action is a button) and does the action through `RailwaySession.RunAsync` (turnouts, routes, lights) or by navigating (Open, Drive). Sections stay findable as before.

**Tech Stack:** .NET 11, Blazor WASM, bUnit, NUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-23-web-refresh-design.md` (heading bar and search box; §6 words for states: "the quick-actions bar and its search (typing "reverse t1" works when the style says Normal / Reverse)").

## Global Constraints

- The style's words name turnout and light positions everywhere, the bar included.
- Nothing moves on the layout without an action named by the user: with no verb, Enter opens the first result.
- A command that fails says so (a notification), as the chips do.
- Touch controls 44 px on a phone; the results never make the page scroll sideways.

## Review Focus

1. A verb with no item ("throw"): nothing is done; the results list turnouts. Test: `QuickActionsTests.A_verb_alone_lists_what_it_can_act_on` (Task 1).
2. An id that is also a section word ("status" as a block id): both show, the exact id first. Test: `QuickActionsTests.An_exact_id_comes_first` (Task 1).
3. The style's turnout words differ from the verbs ("normal t1" with Normal / Reverse; "closed t1" with Cobalt): both understood. Test: `QuickActionsTests.The_styles_words_are_verbs` (Task 1).
4. Not connected: acting on the layout is refused with a message, Open still works. Test: `SearchRowTests.Acting_while_not_linked_says_so` (Task 2).
5. Escape and clicking away close the list; the typed words clear after an action. Test: `SearchRowTests.An_action_clears_the_row` (Task 2).

---

### Task 1: The finder

**Files:** Create `src/DCCRailway.Web/Shell/QuickActions.cs`; test `test/DCCRailway.Web.Test/QuickActionsTests.cs`.

**Interfaces (produces):**
```csharp
public enum QuickVerb { Open, Drive, Close, Throw, Set, On, Off }
public sealed record QuickAction(QuickVerb Verb, string Text);
public sealed record QuickResult(Section Section, string Kind, string Id, string Text, string Href, IReadOnlyList<QuickAction> Actions) {
    public QuickAction Default => Actions[0];
}
public static class QuickActions {
    public static IReadOnlyList<QuickResult> Find(string typed, RailwayConfig? config, StateWords words, int max = 8);
}
```
- Kinds and actions: loco (Drive, Open: `/roster?item=`, Drive `/throttle?loco=`), turnout (the closed word, the thrown word, Open), route (Set, Open: `/routes?item=`), light (the on word, the off word, Open), block / sensor / signal / turntable (Open: `/accessories/<kind>?item=`), section (Open, its href).
- Verbs: drive, open, set, throw, close, on, off, and the style's turnout and light words (lower case). A leading verb an item supports moves that action first; one it does not support leaves the item's own order.
- Matching on the rest of the words, case ignored: exact id, then id starts with, then id or name contains; sections by their text; config order inside each rank.

### Task 2: The bar

**Files:** Modify `src/DCCRailway.Web/Shell/SearchRow.razor`, `wwwroot/css/dcc.css`; test `test/DCCRailway.Web.Test/SearchRowTests.cs` (new or extend), E2E `test/DCCRailway.Web.E2E/QuickActionsTests.cs`.

- Each result row: the section tile, the item's text (id and name), its kind in muted words, then its actions as small buttons; the first is the default (primary). Up / Down move the highlighted row (`aria-activedescendant`), Enter does its default, Escape closes.
- Doing: Open and Drive navigate; Close / Throw call `SetTurnoutAsync`, Set `SetRouteAsync`, On / Off `SetLightAsync`; then the row clears and a note says what was sent ("Turnout t1: thrown"). Not linked: a notification "Not connected to the railway", nothing sent.
- E2E: on /status type "throw t1", Enter: the turnout reads thrown on its chip; on a phone the results fit.
- STATUS "R6 done", "Next: R7"; baselines if the shell changed.
