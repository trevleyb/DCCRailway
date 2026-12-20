# Web Phase 7A: Rolling Stock and Trains on the Server — Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** The server keeps rolling stock and trains as config kinds, checked and edited like every other kind, with pictures for stock; the demo layout has some.

**Architecture:** Two new kinds in `DCCRailway.Api` (`StockConfig`, `TrainConfig`), files `stock.json` and `trains.json`, wired through the same switches as `lines` (ConfigKind, ConfigFolder, ConfigEdit, snapshot, KindPath, the CLI's kind names). `ConfigValidator` checks them; `ReferenceMap` lists a train's locos and stock, so a rename rewrites them and a removal of a used loco is refused. `LocoImages` becomes a picture store for either kind; `/api/stock/{id}/image` mirrors the loco endpoints, with matching client calls. Phase 7B builds the pages.

**Tech Stack:** .NET 11, ASP.NET Core minimal APIs, NUnit 4.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md` (Config: new kinds — `stock`: "Rolling stock: name, type, road, number, length, tags, image"; `trains`: "A loco or consist plus stock, in order"; Commands: "`PUT /api/locos/{id}/image`, and the same for stock"; "Every new kind goes through `ConfigValidator`, live edits and the all-or-nothing save, the same as the existing kinds").

## Global Constraints

- `DCCRailway.Api` references only the framework (DependencyTests).
- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`, and `< /dev/null` on `dotnet test`.
- Commit trailer: `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

## Decided here

- `StockConfig(string Id)` with optional `Name`, `Type` (free text, e.g. "boxcar"), `Road`, `RoadNumber` (written `number`), `Length` (double, millimetres, more than 0, as blocks), `Tags`, `Image`, `Note`.
- `TrainConfig(string Id, IReadOnlyList<string> Locos, IReadOnlyList<string> Stock)` with optional `Name`, `Note`. `Locos` is the lead loco first (a consist when more than one); `Stock` is in order from the locos back.
- Kind order: `Stock` and `Trains` appended to `ConfigKind` after `Panels`; path names `stock` and `trains`; files `stock.json`, `trains.json`; CLI names `stock` and `train`; nouns `stock` and `train`.
- Checks (errors): ids unique with every other id; blank name/type/road/number/area-like fields refused as for locos; `length` more than 0; a tag blank or listed twice; a train's unknown loco or stock (`train 'X': unknown loco 'Y'` / `unknown stock 'Y'`); one listed twice in a train (`train 'X': loco 'Y' listed twice`); one in two trains (`loco 'Y' is in trains 'A' and 'B'`, `stock 'Y' is in trains 'A' and 'B'`). Warnings: a train with no loco (`train 'X' has no loco`); a stock image file not found.
- Pictures: `images/stock/<safe-id>-<8 hex>.<ext>`, same rules as locos (5 MB, PNG/JPEG/GIF/WebP, replaced file deleted when unused). Reply `StockImageReply(string Stock, string? Image)`. Client: `StockImageAsync`, `SetStockImageAsync`, `RemoveStockImageAsync` on `IRailwayServer`.

## Review Focus

1. A loco or stock item renamed while a train lists it: the train follows.
2. Removing a loco or stock item a train lists: refused with the train named.
3. A layout folder with no `stock.json` or `trains.json` (every existing layout): loads, saves without creating empty files it did not have, snapshot lists empty.
4. A stock picture replaced, then removed: the old files go, a file another item names stays.
5. An older client reading a snapshot (the new lists are optional).

---

### Task 1: The two kinds, loaded, saved and edited

**Files:** `src/DCCRailway.Api/Service/Config/RailwayConfig.cs` (records + `Stock`, `Trains` lists), `ConfigKind.cs`, `src/DCCRailway.Service/Config/ConfigFolder.cs`, `ConfigEdit.cs`, `src/DCCRailway.Api/Service/Api/RailwaySnapshot.cs` + `src/DCCRailway.Service/Api/RailwaySnapshots.cs`, `ApiJson` KindPath, `src/DCCRailway.Cli/Shell/ShellCommandParser.cs`; Test `test/DCCRailway.Service.Test/Config/StockAndTrainsTests.cs`.

Tests: `A_folder_with_stock_and_trains_loads_them` (stock.json with a boxcar `bx1` Type `boxcar` number `"40123"` length 120; trains.json `t1` locos `[gp9]` stock `[bx1]`), `Saving_writes_them_back_and_no_empty_files`, `An_add_edit_adds_stock_and_a_train`, `The_snapshot_carries_them`, kind names (`stock`/`trains`). Commit `config: rolling stock and trains`.

### Task 2: Checked, and followed on rename

**Files:** `ConfigValidator.cs`, `ReferenceMap.cs`; Test add to `StockAndTrainsTests.cs`.

Tests: one per check in Decided here (messages exact), `Renaming_a_loco_rewrites_its_train`, `Renaming_stock_rewrites_its_train`, `Removing_a_loco_a_train_uses_is_refused`. Commit `config: stock and trains are checked; trains follow renames`.

### Task 3: Stock pictures

**Files:** `src/DCCRailway.Server/Endpoints/LocoImages.cs` (generalised: kind, folder, find, set), `CommandEndpoints.cs` (GET/PUT/DELETE `/api/stock/{id}/image`), `src/DCCRailway.Api/Service/Api/*` (`StockImageReply`), `src/DCCRailway.Client/IRailwayServer.cs`, `RailwayApiClient.cs`, test fakes; Test `test/DCCRailway.Server.Test/StockImageTests.cs`.

Tests mirror the loco picture tests: put sets `images/stock/…` and the image; put a second deletes the first; delete clears it; an unknown stock is 404; wrong type 415; a file another item names is kept. Client round trip. Commit `server: pictures for rolling stock`.

### Task 4: Demo data and README

`samples/layout-demo/stock.json` (six cars: two boxcars, a hopper, a tank car, a flat car, a caboose) and `trains.json` (`local` = gp9 + four cars + caboose). README "Rolling stock and trains" under the config reference, and the new endpoints. Run `scripts/test.sh`; commit `samples: rolling stock and a train in the demo`.
