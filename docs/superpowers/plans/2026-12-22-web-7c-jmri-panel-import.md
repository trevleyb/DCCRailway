# 7C: JMRI panel import Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Import a JMRI panel file (`panel.xml`): its turnouts, sensors, lights, blocks with their detectors and routes with
their turnouts. Also import each Layout Editor drawing as a panel of our 45° grid pieces, proposed as the whole-layout drawing.

**Architecture:**
- A third `IImporter`, `JmriPanelImporter` (format `jmri-panel`), reads the XML with DTDs ignored, as the roster importer does.
- It uses the same ids, merges and notices as `DccPanelImporter`. Trevor's DCCPanelController file was made from this JMRI
  file and uses the same system names, so importing both gives one set of items, not two.
- The drawing goes through a pure grid layer, `GridTrack`:
  - JMRI track runs between points snapped to squares;
  - each square collects the directions its track leaves by;
  - the piece for a square is the one whose `TrackLegs.Legs` give exactly those directions, or the closest one, which is counted.
- The web wizard gains the format. Nothing else on the web side changes.

**Tech Stack:** .NET 11, System.Xml.Linq, NUnit, bUnit, Playwright.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`:
- Phase 7: "JMRI panel import; iTrain and Rocrail importers only if a readable file format is confirmed".
- Shape of the solution: "The whole-layout view is a seventh drawing the user makes (or the import proposes)".
- Import endpoint row: "nothing is applied until the client posts the batch".

## Global Constraints

- Every dotnet command: `export PATH=$HOME/.dotnet:$PATH`; run tests with `< /dev/null`.
- An importer never changes the config; it returns an `ImportProposal` (`ImportPlanner.Build`).
- Reading the file:
  - XML is read with `DtdProcessing.Ignore` and `XmlResolver = null`;
  - an unreadable file, or a root that is not `<layout-config>`, throws `ImportFormatException` starting
    `"not a JMRI panel file"`.
- Ids are JMRI system names, e.g. `NT110`, `NS736`, `IBB01`, `IO:AUTO:0001`.
- What is internal to JMRI:
  - a turnout, sensor or light whose system name starts with `I` is skipped with `DccPanelImporter.InternalReason`;
  - blocks and routes are kept even though their names start with `I`.
- Names: `NameParts.Split(userName, address)` gives the area and the name.
- One item references another through `ResolveName(text)`. It tries the system name first, then the user name, which is
  trimmed and compared exactly. A user name that maps to more than one id resolves to nothing.
- Panel pieces must pass `ConfigValidator`: 1 to `PanelConfig.MaxSize` (200) squares each way, rotation in 45° steps.
- iTrain and Rocrail are not built: no file in either format is at hand to confirm it can be read (ruling, recorded in STATUS).
- The fixture is a copy of Trevor's file at `test/fixtures/jmri-panel.xml`, from
  `/Users/trevor/Library/CloudStorage/Dropbox/Chelsea_and_Balmain.jmri/panel.xml`. It uses JMRI 5.11 and holds:

  | Section | Count |
  |---|---|
  | NCE turnouts | 93 |
  | NCE sensors | 42 |
  | internal sensors | 16 |
  | lights | 1 |
  | blocks | 64 distinct (each listed twice) |
  | layout blocks | 56 |
  | routes | 16 |
  | signal masts | 76 `signalmast` and 17 `virtualsignalmast` |
  | Layout Editor drawings | 1, `Chelsea and Balmain Railroad` |

## Review Focus

- **A file with tables but no `<LayoutEditor>`:** the accessories are proposed, with no panel and no error. Test: Task 3,
  `A_file_without_a_drawing_proposes_no_panel`.
- **A re-import after the DCCPanelController file was applied:** no turnout, sensor or block comes back as New. The user's
  edits survive, as with `DccPanelImporter`. Test: Task 1, `After_the_DCCPanelController_import_nothing_is_new_twice`.
- **A non-NCE system** (`LT12`, `LS7`): a turnout gets address 12; a sensor gets number 7 and no AIU. Test: Task 1,
  `Another_systems_names_give_plain_addresses`.
- **A drawing larger than 200 squares at JMRI's grid:** the square size grows until the panel fits. Test: Task 3,
  `A_large_drawing_uses_bigger_squares_to_fit`.
- **A route naming a turnout the import doesn't bring:**
  - that turnout is dropped with a notice and the route stays;
  - a route left with no turnouts is skipped.

  Test: Task 1, `A_route_keeps_only_turnouts_it_can_name`.

---

### Task 1: JMRI panel importer: accessories, blocks and routes

**Files:**
- Create: `src/DCCRailway.Service/Import/JmriPanelImporter.cs`
- Create: `src/DCCRailway.Service/Import/ImportMerge.cs`
- Modify:
  - `src/DCCRailway.Service/Import/DccPanelImporter.cs` (use `ImportMerge` and `ImportMerge.LampsNotice`);
  - `src/DCCRailway.Service/Import/ImportPlanner.cs` (`Existing` and `IdOf` gain `ConfigKind.Routes` / `RouteConfig`);
  - `src/DCCRailway.Service/Import/Importers.cs` (`JmriPanel = "jmri-panel"`, added to `All` last).
- Create: `test/fixtures/jmri-panel.xml` (a copy of Trevor's file, as above)
- Test:
  - `test/DCCRailway.Service.Test/Import/JmriPanelImporterTests.cs`;
  - `test/DCCRailway.Server.Test/ImportEndpointTests.cs`.

**Interfaces:**
- Produces:
  - `JmriPanelImporter : IImporter`, `Format => Importers.JmriPanel`. Declare it `public sealed partial class` so Task 3 can
    add a part.
  - `internal string? ResolveName(...)` inside the importer, plus two sets the importer holds: `TurnoutIds` and `BlockIds`
    (ids in the layout or this batch), used by Task 3.
  - `public const string Prefix = "not a JMRI panel file"`.
- `ImportMerge` (static, in `DCCRailway.Service.Import`) holds the existing lambdas from `DccPanelImporter`:
  - `Sensor(old, p)`, `Turnout(old, p)`, `Light(old, p)`, `Block(old, p)`;
  - `Route(old, p)`, new: `old with { Turnouts = p.Turnouts, Name = p.Name, Area = p.Area }`;
  - `ImportNotice LampsNotice(IReadOnlyList<string> ids)`, the existing "N turnouts named Yard Signal look like signal
    lamps" notice, so the wizard's "Make them signals" works on this format too;
  - `bool IsYardSignal(string? name)`.

**Mapping** (the fixture's values are in brackets):

| JMRI | Becomes |
|---|---|
| `turnouts/turnout` with system name matching `^[A-HJ-Z][A-Z0-9]*?T(\d+)$` | `TurnoutConfig(id, conn, n, Startup: "none")`. A `feedback="ONESENSOR"` turnout's `sensor1` gives `Feedback` = the resolved sensor id. `TWOSENSOR` and `inverted="true"` each get one notice with their ids ("N turnouts use two feedback sensors in JMRI: set their feedback on Accessories" / "N turnouts are inverted in JMRI: check which way they throw"). |
| `sensors/sensor`, `…S(\d+)$` | an NCE `NS` sensor is AIU `n/16+1 : n%16+1` with no number (NS736 → `47:1`); any other gives `Number = n`, no AIU |
| `lights/light`, `…L(\d+)$` | `LightConfig(id, conn, n)` |
| `blocks/block` (merged by system name: name from either listing, `occupancysensor` from the one that has it) | `BlockConfig(id, [sensor])` when `ResolveName(occupancysensor)` is a sensor id of the layout or batch, else `[]`, with the existing "N blocks lost their detector" notice |
| `routes/route` | `RouteConfig(systemName, turnouts)`. Each `routeOutputTurnout`: `ResolveName(systemName attr)`, state `CLOSED` → `normal`, `THROWN` → `thrown`. Anything else, or a turnout not resolved, is dropped and counted in one notice. A route left with none is skipped: "none of its turnouts could be imported". Routes with `routeOutputSensor` or `routeSensor` get one notice: "N routes also set or are set by sensors in JMRI: that part was not imported". |
| `signalmasts/signalmast` and `virtualsignalmast` | skipped as `ConfigKind.Signals`, id = system name, name = user name, reason `"signal masts are not imported: add them on Accessories, under Signals"` |
| a system name with no number, or a hardware item with number < 1 | skipped, reason `"it has no DCC address"` |

The connection is resolved with `ImportConnection.Resolve(config, connection)`, lazily, as in `DccPanelImporter`.

- [ ] **Step 1: Copy the fixture and write the failing tests**

```bash
cp "/Users/trevor/Library/CloudStorage/Dropbox/Chelsea_and_Balmain.jmri/panel.xml" test/fixtures/jmri-panel.xml
```

In `JmriPanelImporterTests`:
- Copy `JmriRosterImporterTests`' set-up: `Demo()`, `Propose(...)`, `Item<T>`, `OpenDemoAsync`, `ApplyAsync`.
- Use the demo connection `sim`.

The tests:
- `The_fixture_proposes_its_accessories_blocks_and_routes`:
  - counts of New items: Turnouts 93, Sensors 42, Lights 1, Blocks 64, Routes 16;
  - Skipped: 16 Sensors with `InternalReason`, and 93 Signals.
- `An_nce_sensor_becomes_its_aiu_pin`: `NS736` gives `Aiu == "47:1"`, `Number == null`, `Name == "47:1-Helix to Staging East"`.
- `A_turnout_takes_its_area_and_name`: `NT110` gives `Address 110`, `Area "Shorthills"`, `Name "Horseshoe Canyon Crossover"`,
  `Startup "none"`.
- `A_block_keeps_its_detector_by_name`: `IBB01` gives `Sensors == ["NS736"]`.
- `A_route_names_its_turnouts_by_system_name`: route `IO:AUTO:0001` has `Name "R2"` and turnouts
  `[NT110 thrown, NT111 thrown, NT112 thrown]`. Look `NT111` and `NT112` up by user name in the fixture, and assert the
  system names they resolve to.
- `Routes_that_use_sensors_say_so`: one notice starting `"{n} routes also set or are set by sensors"`, where `n` is the
  number of the fixture's routes with a `routeOutputSensor` or `routeSensor`, counted in the test from the XML.
- `Yard_signal_turnouts_get_the_lamps_notice`: the notice text is `"24 turnouts named Yard Signal look like signal lamps"`.
- `Every_proposed_item_applied_to_the_demo_layout_passes_the_checker`: apply every item; `Applied` is true.
- `After_the_DCCPanelController_import_nothing_is_new_twice`:
  - apply the `dcc-panel` proposal of `ChelseaAndBalmain.json`, then propose this file;
  - no item of kind Turnouts, Sensors, Lights or Blocks has `Change == New`.
- `Another_systems_names_give_plain_addresses`:
  - an inline file `<layout-config><turnouts><turnout><systemName>LT12</systemName></turnout></turnouts><sensors><sensor><systemName>LS7</systemName></sensor></sensors></layout-config>`;
  - gives Address 12, and Number 7 with Aiu null.
- `A_route_keeps_only_turnouts_it_can_name`: an inline file with two routes.
  - Route A has `NT1` (declared) and `Nowhere` (not declared): it is proposed with `[NT1]`, plus a notice.
  - Route B has only `Nowhere`: it is skipped with `"none of its turnouts could be imported"`.
- `Anything_else_is_not_a_jmri_panel_file` (`[TestCase("")]`, `[TestCase("<roster-config/>")]`, `[TestCase("{}")]`): throws
  `ImportFormatException` starting `"not a JMRI panel file"`.

In `ImportEndpointTests`:
- add `[TestCase("jmri-panel", "jmri-roster.xml", "not a JMRI panel file")]` to `The_wrong_file_is_400_naming_the_format`;
- add `A_jmri_panel_answers_its_proposal`: format `jmri-panel` and more than 200 items.

- [ ] **Step 2: Run the tests and watch them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~JmriPanelImporterTests < /dev/null`
Expected: build FAIL, `JmriPanelImporter` not defined.

- [ ] **Step 3: Add `ImportMerge`, move `DccPanelImporter` onto it, add Routes to `ImportPlanner`, and write `JmriPanelImporter.Propose`**

- Order of work: sensors, then blocks (they need the sensor ids), then turnouts, lights, routes (they need the turnout
  ids), then masts.
- `ResolveName` indexes every `systemName` and `userName` of the file's turnouts, sensors, lights and blocks, by kind.
- `TurnoutIds` and `BlockIds` start from `config` and gain each proposed id, as in `DccPanelImporter`.

- [ ] **Step 4: Run the tests and watch them pass**

Run:
- `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~Import" < /dev/null`
- `dotnet test test/DCCRailway.Server.Test --filter FullyQualifiedName~ImportEndpointTests < /dev/null`

Expected: all pass, including the existing DccPanelImporter tests, unchanged.

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Service/Import test/fixtures/jmri-panel.xml test/DCCRailway.Service.Test/Import/JmriPanelImporterTests.cs test/DCCRailway.Server.Test/ImportEndpointTests.cs
git commit -m "import: a JMRI panel file's turnouts, sensors, lights, blocks and routes"
```

### Task 2: GridTrack: track runs on squares become pieces

**Files:**
- Create: `src/DCCRailway.Service/Import/GridTrack.cs`
- Test: `test/DCCRailway.Service.Test/Import/GridTrackTests.cs`

**Interfaces:**
- Consumes: `TrackLegs.Legs(PieceConfig)` and `Leg.Direction` (0 is north, then clockwise to 7, north-west).
- Produces:

```csharp
public readonly record struct Square(int Col, int Row);
public sealed record TrackLook(string? Line, string? Block, bool Hidden);
public sealed class GridTrack {
    public void Run(Square from, Square to, TrackLook look);   // lays track; a zero-length run does nothing
    public void Turnout(Square at, string? turnout);           // this square is a turnout, whatever id (null: none set)
    public void End(Square at);                                // a buffer stop
    public GridResult Pieces();
}
public sealed record GridResult(IReadOnlyList<PieceConfig> Pieces, int Approximate);
public static int Direction(int dCol, int dRow);  // on GridTrack: (0,-1) → 0, (1,-1) → 1, (1,0) → 2 … (-1,-1) → 7
```

**Rules:**
- **Laying a run:** step diagonally while both the column and row differences are non-zero, then straight. Each step adds,
  to the square it leaves, a leg towards the next square, and to the next square a leg back. So a turnout's diverging leg
  always leaves its square at 45°.
- **Which look a square keeps:** the first run that touches it.
- **Choosing a piece for a square's set of legs:**
  - one leg `d` with no turnout: a `straight` with `Style = "terminator"`, turned so its `End` leg points at `(d + 4) % 8`;
  - otherwise the candidates are `straight` and `corner` at each rotation 0 to 315, and also `turnout-left` and
    `turnout-right` if the square is a turnout;
  - the first candidate (in that order, rotation ascending) whose leg directions equal the set exactly is the piece;
  - with no exact match, take the candidate with the most shared directions, then the fewest extra directions, then the
    order above, and count one `Approximate`.
- **What a piece carries:** the square's look as `Line`, `Block` and `Hidden` (true, else null); `Turnout` for a turnout
  square; `Rotation` null for 0.
- **Order:** pieces are sorted by row, then column.

- [ ] **Step 1: Write the failing tests** (each builds a `GridTrack`, calls `Pieces()` and asserts on it)
- `A_level_run_is_straights`: Run (0,0)→(3,0) gives 4 pieces. Squares 1 and 2 are `straight` at rotation null; squares 0 and 3
  are terminator straights. `Approximate` is 0.
- `A_45_degree_run_is_turned_straights`: Run (0,0)→(2,2). Middle square (1,1) is `straight` with `TrackLegs.Legs` directions
  `{3, 7}`.
- `A_bend_of_45_degrees_is_a_corner`: Run (0,0)→(2,0), then (2,0)→(3,1). Square (2,0) is a `corner` whose leg directions are
  `{6, 3}`.
- `A_turnout_square_with_toe_through_and_diverging_legs_is_a_turnout_piece`:
  - `Turnout((2,1), "NT1")`; Run (0,1)→(2,1), (2,1)→(4,1), (2,1)→(4,0);
  - square (2,1) is `turnout-left` or `turnout-right`, with `Turnout "NT1"`, and its legs exactly `{6, 2, 1}`;
  - mirror it with (2,1)→(4,2) and assert legs `{6, 2, 3}`.
- `A_square_turn_is_drawn_approximately_and_counted`: Run (0,0)→(1,0), then (1,0)→(1,1). `Approximate` is 1 and every piece
  passes `PieceTypes.All.Contains(type)`.
- `A_buffer_stop_ends_with_a_terminator`: Run (0,0)→(2,0) with `End((2,0))`. Square (2,0) is a straight with
  `Style "terminator"` whose `End` leg is direction 2.
- `The_first_run_through_a_square_keeps_its_look`: two runs crossing at (1,1) with blocks `A` then `B`. Square (1,1) has
  `Block "A"`, and `Approximate` is 1 (four legs).

- [ ] **Step 2: Run and watch them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~GridTrackTests < /dev/null`
Expected: build FAIL, `GridTrack` not defined.

- [ ] **Step 3: Implement `GridTrack`** as above. Use `TrackLegs.Legs` as the only source of which piece has which legs.

- [ ] **Step 4: Run and watch them pass**

Same command. Expected: 7 passed.

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Service/Import/GridTrack.cs test/DCCRailway.Service.Test/Import/GridTrackTests.cs
git commit -m "import: lay track runs on squares and choose each square's piece from its legs"
```

### Task 3: The Layout Editor drawing becomes a panel

**Files:**
- Create: `src/DCCRailway.Service/Import/JmriPanelImporter.Drawing.cs`
- Create: `src/DCCRailway.Service/Import/ImportLines.cs`
- Modify: `src/DCCRailway.Service/Import/DccPanelImporter.Panels.cs` (offer lines through `ImportLines.Offer`)
- Modify: `src/DCCRailway.Service/Import/JmriPanelImporter.cs` (call `ProposeDrawings` last)
- Test: `test/DCCRailway.Service.Test/Import/JmriPanelDrawingTests.cs`

**Interfaces:**
- Consumes:
  - `GridTrack`, `Square`, `TrackLook` and `GridResult` (Task 2);
  - `ResolveName`, `TurnoutIds` and `BlockIds` (Task 1).
- Produces:
  - `ImportLines.Offer(ImportPlanner planner, string line)`. It takes the `DccPanelImporter` code for `main` (Main line,
    `#2E7D32`, width 6) and `branch` (Branch line, `#000000`, width 4), and keeps a line the layout already has as it is.
  - `public const string WholeLayoutNotice = "is the whole layout: choose it as the whole-layout drawing in Plan settings"`.

**Mapping, for each `<LayoutEditor>`** (panel id = its `name` attribute, trimmed; skipped if blank):

- **Square size:** `cell = gridSize × k`, where `gridSize` is the drawing's own attribute (default 10) and `k` is the
  smallest whole number ≥ 1 that keeps cols and rows within 200.
  - A point is at square `(round(x / cell), round(y / cell))`.
  - `cols = max col + 2` and `rows = max row + 2`, over every point and label.
- **Points:** each `positionablepoint` is at its `x`, `y`. An `END_BUMPER` is `End` at its square.
- **Turnouts:** each `layoutturnout` has points A to D at `xa,ya` … `xd,yd` and a centre `xcen,ycen`. Its turnout is
  `ResolveName(turnoutname)` when that id is in `TurnoutIds`, else none (counted as dropped).
  - **`LH_TURNOUT`, `RH_TURNOUT`, `WYE_TURNOUT`:** `Turnout(centre)`, then runs centre→A, centre→B and centre→C, with
    `blockname`'s look.
  - **`RH_XOVER`, `LH_XOVER`:**
    - runs A→B and D→C (with `blockname` and `blockcname` looks);
    - a diagonal run from the midpoint of A and B to the midpoint of D and C;
    - both midpoints get `Turnout(…)` with the same id.
  - **Other types** (`DOUBLE_XOVER`, slips, level crossings): left out, counted in one notice by type.
- **Track segments:** each `tracksegment` is a run between its two ends:
  - `POS_POINT` is the point;
  - `TURNOUT_A`…`TURNOUT_D` is that turnout point, or for a crossover's B or C the far end of its straight run;
  - `TURNTABLE_RAY_n` is `centre + radius × (sin θ, −cos θ)`, with θ the ray's `angle` in degrees, 0 north, clockwise;
  - anything else is left out and counted.

  Its look:
  - `Line = "main"` when `mainline="yes"`, else null;
  - `Block` = `ResolveName(blockname)` when in `BlockIds`, else null and counted as dropped;
  - `Hidden` when `dashed="yes"` or `hidden="yes"`.

  A `bezier="yes"` or `arc="yes"` segment is drawn straight between its ends, with one notice: "N curves on panel 'X' drawn
  straight".
- **Labels:** each `positionablelabel` with text becomes `PieceTypes.Text` at its square, with:
  - `Text`;
  - `Size` = `size` attribute;
  - `Width = max(1, ceil(text.Length × size × 0.6 / cell))`, cut to the grid;
  - `Rotation` = `degrees` when it is a multiple of 45 (other than 0), else null.

  A label that falls outside the grid is left out and counted.
- **Everything else in the drawing** (`sensoricon`, `signalmasticon`, `layoutShape`, `layoutturntable`, `memoryicon`, …):
  one notice per element name: "N {name} items on panel 'X' left out: this version does not draw them".
- **Notices:**
  - `GridResult.Approximate > 0` gives "N squares on panel 'X' drawn approximately: check them in the editor";
  - dropped references give the `DccPanelImporter` wording: "N references on panel 'X' to turnouts, blocks or buttons not
    imported were dropped".
- **The panel:** `new PanelConfig(id, cols, rows, pieces ++ labels)`. Offer `main` through `ImportLines.Offer` first, if any
  piece uses it. Then offer the panel with the merge `(old, p) => p with { Name = old.Name, Note = old.Note }`.
- **The whole-layout notice:** if the layout's `Display?.WholeLayout` is null, add a notice
  `"panel '{id}' " + WholeLayoutNotice`, kind Panels, ids `[id]`.
- **Other kinds of drawing:** a `paneleditor` or `ControlPanelEditor` element gets one notice: "N other panels left out:
  only Layout Editor drawings are imported".

- [ ] **Step 1: Write the failing tests** (on the fixture, through `JmriPanelImporter.Propose` on the demo)
- `The_drawing_becomes_one_panel`:
  - one Panels item, id `"Chelsea and Balmain Railroad"`;
  - `Cols` and `Rows` both ≤ 200;
  - at its 10-pixel grid, `Cols == round(maxX / 10) + 2` and `Rows == round(maxY / 10) + 2`, where `maxX` and `maxY`
    are the largest coordinates over the drawing's points, turnout points and labels, counted in the test from the XML
    (about 133 by 96).
- `Every_imported_turnout_the_drawing_shows_is_on_a_turnout_piece`: the set of `Turnout` ids on turnout pieces equals the set
  of `ResolveName(turnoutname)` ids from the fixture's `layoutturnout`s that resolve. Count both in the test from the XML;
  it is 54 names.
- `Mainline_track_names_the_main_line_and_it_is_offered`: some piece has `Line "main"`, and a Lines item `main` is New.
- `Track_paints_its_block`: some piece has `Block "IBB01"`.
- `Labels_become_text`: a Text piece with `Text "Chelsea Yard"`.
- `What_is_not_drawn_is_said`: notices start with `"55 sensoricon items"`, `"91 signalmasticon items"`, `"4 layoutShape items"`
  and `"1 layoutturntable items"`, plus the curves notice `"6 curves"`.
- `The_whole_layout_is_proposed`: a notice ends with `WholeLayoutNotice`.
- `The_whole_proposal_passes_the_checker`: apply every item to the demo layout; `Applied` is true.
- `A_file_without_a_drawing_proposes_no_panel`: an inline `<layout-config>` with one turnout gives no Panels item and no
  error.
- `A_large_drawing_uses_bigger_squares_to_fit`:
  - an inline drawing with `gridSize="10"` and a level segment between points at x 0 and x 3000;
  - gives `Cols ≤ 200`, and every piece's `Col < Cols`.
- `A_re_import_proposes_no_panel_change`: apply, then propose again. No Panels or Lines item is listed.

- [ ] **Step 2: Run and watch them fail**

Run: `dotnet test test/DCCRailway.Service.Test --filter FullyQualifiedName~JmriPanelDrawingTests < /dev/null`
Expected: FAIL, with no Panels item proposed.

- [ ] **Step 3: Implement `ProposeDrawings` and `ImportLines`, and move `DccPanelImporter.Panels` onto `ImportLines.Offer`**

- [ ] **Step 4: Run and watch them pass**

Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~Import" < /dev/null`
Expected: all pass, including `DccPanelImporterPanelTests`, unchanged.

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Service/Import test/DCCRailway.Service.Test/Import/JmriPanelDrawingTests.cs
git commit -m "import: a JMRI Layout Editor drawing becomes a panel, proposed as the whole layout"
```

### Task 4: The wizard offers the format; browser test; docs

**Files:**
- Modify: `src/DCCRailway.Web/Pages/Import.razor`:
  - add `JmriPanel = "jmri-panel"`;
  - add the option `(JmriPanel, "A JMRI panel file (panel.xml)")` after the roster;
  - set `accept` to `.xml` for both JMRI formats.
- Test: `test/DCCRailway.Web.Test/ImportPageTests.cs`, `test/DCCRailway.Web.E2E/ImportTests.cs`
- Modify:
  - `README.md` (the import section names the three formats and what a JMRI panel file brings);
  - `docs/superpowers/STATUS.md`:
    - "7C done";
    - iTrain and Rocrail not built (no file to confirm the format);
    - the drawing's limits: snapped to 45°, curves straight, turntable, signals and sensor icons left out;
    - next: Phase 8.

- [ ] **Step 1: Write the failing tests**
- bUnit, `A_jmri_panel_file_is_offered_and_takes_xml`:
  - the format select has an option with text `"A JMRI panel file (panel.xml)"` and value `jmri-panel`;
  - after choosing it, the file input's `accept` is `".xml"`.
- E2E, `Importing_a_jmri_panel_file_adds_its_drawing_to_run_trains`:
  - Settings › Import a file; choose the format `A JMRI panel file (panel.xml)` and connection `sim`; pick
    `fixtures/jmri-panel.xml`;
  - the summary starts `"jmri-panel.xml: "`;
  - the notices include one ending `WholeLayoutNotice`'s text;
  - press the Import button, whose name starts `"Import "`;
  - go to Run trains; a panel tab or card named `Chelsea and Balmain Railroad` is there;
  - opening it shows at least one `[data-turnout="NT137"]` piece, or whatever attribute `PanelView` already uses for a
    turnout piece's id; use that one.
- Find the e2e fixture path the same way `ImportTests.Fixture` does.

- [ ] **Step 2: Run and watch them fail**

Run:
- `dotnet test test/DCCRailway.Web.Test --filter FullyQualifiedName~ImportPageTests < /dev/null`
- `DCC_E2E=1 dotnet test test/DCCRailway.Web.E2E --filter FullyQualifiedName~ImportTests < /dev/null`

Expected: the new tests FAIL, with no such option.

- [ ] **Step 3: Add the option and the accept rule; write the README and STATUS text**

- [ ] **Step 4: Run and watch them pass, then look at the panel**

- Run the same commands. Expected: pass.
- Then take one screenshot of the imported panel on Run trains with the e2e harness (a temporary
  `page.ScreenshotAsync` to the scratchpad, not committed) and look at it. The mainline loop, the yard ladder and
  Beaconsville should be recognisable.
- Record what is drawn approximately in the ledger as a ruling, and in STATUS under the drawing's limits.

- [ ] **Step 5: Full suites, then commit**

Run:
- `./scripts/test.sh < /dev/null` (expected: all pass);
- `./scripts/test.sh --e2e < /dev/null` (expected: all pass).

```bash
git add src/DCCRailway.Web/Pages/Import.razor test/DCCRailway.Web.Test/ImportPageTests.cs test/DCCRailway.Web.E2E/ImportTests.cs README.md docs/superpowers/STATUS.md
git commit -m "import: the wizard offers JMRI panel files; browser test; docs"
```
