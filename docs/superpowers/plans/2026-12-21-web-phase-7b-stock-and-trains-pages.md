# Web Phase 7B: Rolling Stock and Trains in the Browser — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** A Rolling stock tab and a Trains tab beside the roster; stock edited like locos (with a picture); a train built by dragging locos and cars into order (or with buttons); a block tagged with a train by choosing it.

**Architecture:** Pages on their own addresses (`/stock`, `/stock/{Id}`, `/add/stock`, `/trains`, `/trains/{Id}`, `/add/trains`), since a loco may be called "stock". `RosterTabs` links the three lists. `LocoPicture` takes a kind. `TrainDraft` (pure, `Web/State`) holds a train being built and what can be added; `TrainBuilder` draws it with HTML drag and drop plus buttons. `BlockTagForm` gains a train choice; `TrainTag.Of` makes the tag text. `Edits.UsesOf` names the trains that use a loco or car.

**Tech Stack:** .NET 11, Blazor WASM RCL, Radzen, NUnit 4, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md` (Phase 7 front end: "Rolling stock tab; trains built by dragging; a train's name used as the block tag").

## Global Constraints

- Every state has a word, a letter or a shape; colour is never the only signal.
- Touch targets 44 px; text at least 13 px; no sideways scroll at 390 px wide. Dragging is never the only way: every move has a button.
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`, and `< /dev/null` on `dotnet test`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Decided here

- Tabs (`nav.dcc-roster-tabs`, links): **Locos** `/roster`, **Rolling stock** `/stock`, **Trains** `/trains`; the current one has `aria-current="page"`.
- Stock list: a search (id, name, road, number, type, tags) and a **Type** filter, sorted by type then road and number; rows `"{id} {name}"`, `"{road} {number}"`, type, length (`"120 mm"`), tags, and the train it is in. Empty: `"No rolling stock yet. Add a car to start."`; button **Add a car**.
- Stock form: Id, Name, Type (suggestions: the layout's types plus boxcar, hopper, tank car, flat car, gondola, coach, caboose), Road/Number pair, Length (mm, numeric, optional), Tags (TagEditor), Note; the picture beside it (saved cars only).
- Trains list: one row per train `"{id} {name}"`, `"{locos} + {n} cars"` (e.g. `"gp9 + 4 cars"`, `"gp9, sw1 + 0 cars"`), total length when every car and loco… (locos have no length): `"{sum} mm of cars"` when every car has a length. Empty: `"No trains yet. Add a train to build one."`; button **Add a train**.
- Train form: Id, Name, Note, then the builder:
  - **In this train** — `ol.dcc-train-locos` (Locos, lead first) and `ol.dcc-train-cars` (Cars, in order); each item shows id and name and has **Up**, **Down**, **Remove** (aria-labels `"Move {id} up"` etc.).
  - **Add to the train** — a search box and `ul.dcc-train-available` of locos and cars not in another train (and not in this one), each with **Add** (`"Add {id}"`); locos go to the end of Locos, cars to the end of Cars.
  - Dragging: each item is `draggable`; dropping an available item on a list adds it there (a loco only into Locos, a car only into Cars), dropping a train item on another item of its list moves it before that one.
- `TrainDraft`: `From(TrainConfig)`, `ToConfig()`, `Available(ConfigSnapshot, string? search)`, `Add(kind, id)`, `AddBefore(kind, id, beforeId)`, `Move(kind, id, delta)`, `MoveBefore(kind, id, beforeId)`, `Remove(kind, id)`; `kind` is `ConfigKind.Locos` or `ConfigKind.Stock`.
- Block tag: `BlockTagForm` gets **Train** select (`"None"` then each train `"{name or id}"`); choosing one fills the tag text with `TrainTag.Of(train)`: the name if 12 characters or fewer, else the id if 12 or fewer, else the name's first 12. Set tag still sends it.
- `Edits.UsesOf`: a loco → `"train {id}"` for the train listing it; a car the same.

## Review Focus

1. A car or loco already in another train: not offered; the form does not move it out of the other train.
2. Dragging on a touch screen (no HTML drag): every move works with the buttons.
3. A train whose loco or car was removed elsewhere: the builder shows the unknown id as `"{id} (not in the layout)"` and Remove works.
4. Stock and train pages at 390 px wide: no sideways scroll; the builder stacks.
5. The block tag form when the layout has no trains: no Train select, the text field as before.

---

### Task 1: Tabs, the Rolling stock list and a car's page

Files: `Components/RosterTabs.razor`, `Pages/StockList.razor`, `Pages/StockItem.razor`, `Editing/StockFields.razor`, `Editing/LocoPicture.razor` (kind), `Pages/Roster.razor` (tabs), `State/Edits.cs`; CSS. Tests `StockPagesTests.cs`: tabs on all three; list rows and filter; add a car sends the item; the form's fields; the picture upload calls `SetStockImageAsync`; removing a loco shows "train local". Commit `web: the Rolling stock tab and a car's page`.

### Task 2: Trains built by dragging, or with buttons

Files: `State/TrainDraft.cs`, `Pages/Trains.razor`, `Pages/TrainItem.razor`, `Editing/TrainBuilder.razor`; CSS. Tests `TrainDraftTests.cs` (each operation, Available leaves out other trains' and this train's, unknown ids kept), `TrainPagesTests.cs` (list rows, Add/Up/Down/Remove buttons, a drop event adds and reorders, saved item). Commit `web: trains built by dragging, or with buttons`.

### Task 3: A train's name as the block tag

Files: `State/TrainTag.cs`, `Components/Panels/BlockTagForm.razor`. Tests: `TrainTag` rule; the select fills the text; no trains → no select. Commit `web: a block tagged with a train`.

### Task 4: End to end and README

E2E `RollingStockTests.cs`: add a car, build a train by dragging (Playwright `DragToAsync`) and by buttons, save, tag block A with it on Run trains and see the tag; the train page at phone width. README "Rolling stock and trains" in the web section. `scripts/test.sh`, `--e2e`. Commit `web: rolling stock and trains; Phase 7B end to end`.
