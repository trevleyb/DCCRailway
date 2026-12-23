# Web refresh R4b: Routes, Layouts and the remaining list pages — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The rest of R4 from the parts index: Routes in the list-and-details pattern with the yard ladder (§11), Layouts as the prototype's table and the server keeping layout sets without `--layouts` (§4b), and the list pages the prototype does not draw (Trains, Rolling stock, Signal systems and rule books, Lines) in the same pattern.

**Architecture:** Reuse R4a's parts (`ListTabs`, `ListFilter`, `DetailsCard`, `LampWord`, `table.dcc-list` with fixed widths, `.dcc-listpage`). The server's `ServerOptions` makes the given folder's parent the layouts root when `--layouts` is not given; `LayoutInfo` gains a one-line connections summary and `LayoutsReply` the root. The Routes details draw the picked route on its panel with `PanelView.Lit` from `Topology.RouteBand`.

**Tech Stack:** .NET 11, Blazor WASM, bUnit, NUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-23-web-refresh-design.md` (§4b, §11; "The unmocked list pages"); prototype `docs/superpowers/mockups/2026-12-23-refresh/prototype.html` (`#s-4b`, `#s-11`).

## Global Constraints

- The prototype is the design authority: its words, column order and buttons.
- Words for states come from the style (`StateWords`, `Chips.Say`); state as lamps: green on, red off, grey dashed not known; amber only for occupied.
- No inline colour styles. Touch controls 44 px on a phone. Headings never wrap; text cells cut short with a `title`.
- The old single-folder start (`dcc-server <folder>`) still works and still loads that folder.
- Never commit `DCCRailway.sln.DotSettings.user`.

## Review Focus

1. A server started on a folder whose parent holds unrelated folders: only folders that look like a layout (railway.json, a list file or `rules`) are listed, and the parent's other files are never touched except `.last-layout`. Test: `ServerOptionsTests.A_folder_alone_keeps_its_parent_as_the_layouts_root` and `LayoutFoldersTests` (Task 1).
2. A folder name that is not a valid layout name (spaces, a dot first): the server starts on it as before, with switching off. Test: `ServerOptionsTests.A_folder_with_an_unusable_name_keeps_one_layout` (Task 1).
3. A route whose turnouts are on no panel: the details show no drawing and say "Not on a panel", never a blank box. Test: `RoutesPageTests.A_route_on_no_panel_says_so` (Task 3).
4. The picked route removed or filtered out: the first shown row is picked, or none (as R4a). Test: `RoutesPageTests.A_picked_route_that_goes_falls_back_to_the_first_row` (Task 3).
5. A layout with problems: the Check cell is a red lamp with "N problems" and "See problems" opens them in place; Switch is not offered. Test: `LayoutsPageTests.A_layout_with_problems_shows_them_and_cannot_be_switched_to` (Task 2).

---

### Task 1: Layout sets without `--layouts`

**Files:** Modify `src/DCCRailway.Server/ServerOptions.cs`, `src/DCCRailway.Server/ServerHost.cs` (layouts listing), `src/DCCRailway.Api/Service/Api/ServerBodies.cs`, `src/DCCRailway.Service/Config/LayoutFolders.cs` (`Describe`); tests in `test/DCCRailway.Server.Test`.

**Interfaces:** Produces `LayoutInfo.Connections` (string?, init: "2 simulators, NCE PowerCab, 1 AIU"), `LayoutsReply.Root` (string?, init).

- [ ] Tests first: `A_folder_alone_keeps_its_parent_as_the_layouts_root` (Parse(["/x/layouts/demo"]) → ConfigFolder "/x/layouts/demo", LayoutsRoot "/x/layouts", Layout "demo"); `A_folder_with_an_unusable_name_keeps_one_layout` (".hidden" or a name `LayoutFolders.NameProblem` refuses → LayoutsRoot null); `With_layouts_the_old_way_still_works`; `The_layouts_reply_has_the_root_and_each_layouts_connections` (endpoint).
- [ ] Parse: with no `--layouts`, set `LayoutsRoot = Path.GetDirectoryName(full folder)` and `Layout = folder name` when the name passes `NameProblem` and the parent exists; `Resolve` leaves it as is (ConfigFolder already set). Usage text: `--layouts` stays, said as "keeps the layouts in <folder> (default: the folder's parent)".
- [ ] `Describe` fills `Connections`: plugins grouped by display name with counts ("2 simulators"), plus "N AIU(s)" from NCE settings `aiu`; null for none. `LayoutsReply.Root` is the root.
- [ ] Run Server and Service tests; commit "R4b: layout sets without --layouts".

### Task 2: Layouts page and switcher (§4b)

**Files:** Modify `src/DCCRailway.Web/Pages/Layouts.razor`, `src/DCCRailway.Web/Shell/LayoutSwitcher.razor`, `dcc.css`; tests `LayoutsPageTests`, `LayoutSwitcherTests`.

- [ ] Tests: `The_table_reads_like_the_prototype` (headings Name, Folder, Last saved, Connections, Check, ""; Check "Passes the check" with a green lamp; the loaded one says "Loaded"; others "Switch"); `A_layout_with_problems_shows_them_and_cannot_be_switched_to`; `The_foot_says_how_many_and_where`; `Copy_a_layout_and_New_layout_are_in_the_title`; switcher: `Each_layout_has_a_lamp_and_when_it_was_saved`.
- [ ] PageHeader "Layouts" with "Copy a layout" and "+ New layout" (primary) opening the existing forms; `table.dcc-list[data-kind=layouts]`; "See problems" toggles a row under it with the problems; foot "N layouts in <root>." then each layout's problems; the existing ConfirmBar question stays.
- [ ] Switcher: each item a lamp (green passes, red problem) and its saved time; Manage layouts… last.
- [ ] Commit "R4b: Layouts as the prototype's table".

### Task 3: Routes (§11)

**Files:** Modify `src/DCCRailway.Web/Pages/Routes.razor`; create `src/DCCRailway.Web/Pages/RouteRows.cs`, `src/DCCRailway.Web/Components/Lists/RouteDetails.razor`; tests `RoutesPageTests`, `RouteRowsTests`.

**Interfaces:** `RouteRows.Of(snapshot, route) → (Name, Area, Sets)` with Sets "t1 closed, t2 thrown" in the style's words; `RouteRows.Clashes(config, route) → IReadOnlyList<(RouteConfig Other, string Why)>` (routes that set a shared turnout the other way); `RouteRows.SetBy(config, route) → IReadOnlyList<string>` (panels with its button, "The Status board", "Phone throttles, in their route list").

- [ ] Tests: the table (Route, Area, Sets, Now, action), filter "Route or turnout number" plus area tabs, a picked route's details: the plan with `Lit` from `Topology.RouteBand` on the panel holding most of it, the turnouts it moves ringed (class `dcc-ring` on their markers), "What it sets, in order" numbered with the style's words, the step note ("Each turnout is sent N ms after the last (Settings › Layout)."), buttons Set this route / Rehearse / Edit, "What can set it", "Clashes with"; `A_route_on_no_panel_says_so`; `A_picked_route_that_goes_falls_back_to_the_first_row`; groups whose routes all have From and To still draw as the ladder card ("<group> ladder · N routes", the set one lit) above the table.
- [ ] Header: "Suggest routes from the plan" and "+ Add a route" (ruling: Trace a new route is R9's panel editor).
- [ ] Commit "R4b: Routes as a list with details".

### Task 4: The remaining list pages

**Files:** Modify `Pages/Trains.razor`, `Pages/StockList.razor`, `Pages/SignalSystems.razor`, `Pages/PlanSettings.razor` (Lines); tests in their page tests.

- [ ] Each as `ListFilter` (search) plus `table.dcc-list` with its own widths and the details panel: Trains (Name, Locos, Cars, Length); Rolling stock (Name, Kind, Road and number, Length); Signal systems (Name, Aspects, Rule book, Used by) and Rule books (Name, Aspects, Patterns, Used by); Lines (Name, Colour sample as a class swatch, Used by). Add buttons in the title.
- [ ] Commit "R4b: Trains, stock, signal systems and lines as lists".

### Task 5: Browser checks, baselines, STATUS

- [ ] `ListRulesTests` gains /routes, /layouts, /trains, /stock, /signal-systems at 1300 and 390; Routes' details panel 260 px; E2E run, fix old-markup tests; `./scripts/test.sh --update-screenshots`, view changed baselines; STATUS "R4b done", "Next: R5"; `./scripts/test.sh`; commit "R4b: browser checks, baselines and STATUS".
