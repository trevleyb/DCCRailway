# Web Phase 3A: the importers, the import endpoint and config export

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Give the server what the Phase 3 import wizard needs: `POST /api/import/{format}` and `GET /api/config/export`.
- `POST /api/import/{format}` reads a DCCPanelController file (`dcc-panel`) or a JMRI `roster.xml` (`jmri-roster`). It answers with a proposal: the items it would add or change, what it could not map and why, and what it noticed. Nothing is applied: the client posts the chosen items to `POST /api/config/edits`.
- `GET /api/config/export` returns the layout's config folder as a zip.

**Architecture:**
- **Importers.** Each one is a pure function in `DCCRailway.Service/Import`: a file, the running config and a connection go in; an `ImportProposal` comes out. A shared `ImportPlanner` compares each proposed item with the running config:
  - an item that is not there yet is **New**;
  - an item that is there but differs is **Changed**;
  - an identical item is only counted as unchanged.
- **Re-importing.** A Changed item is the existing item with only the importer's own fields replaced, so the user's own edits survive a re-import.
- **Server.** The endpoints sit in `ImportEndpoints.cs`, on the main port only. The throttle port refuses them by construction.
- **Client.** `IRailwayServer` gains `ProposeImportAsync` and `ExportConfigAsync`.

**Tech Stack:** .NET 11, System.Text.Json, System.Xml.Linq, System.IO.Compression, ASP.NET Core minimal APIs, NUnit 4.

**Spec:** `docs/superpowers/specs/2026-12-14-web-app-design.md`. The sections used:
- "Phase 3: Import the accessories";
- the import row of "Commands and services" ("takes a file, returns a proposed batch of edits and a list of things it could not map; nothing is applied until the client posts the batch");
- the export row ("`GET /api/config/export` returns the config folder as a zip");
- "The throttle on its own port" (the throttle port refuses import).

**Plans in Phase 3:**
- **3A (this plan):** the back end, as above.
- **3B:** the import wizard on Settings: choose a format, connection and file; see what will be created; leave rows out, and fix names and areas; apply as one batch, with refusals shown on their rows. Also:
  - "Download a backup", which uses the export;
  - the end-to-end test of "Ends with": `ChelseaAndBalmain.json` imported, and the Status board showing the turnouts by area;
  - the README.

## Global Constraints

**Environment and process**
- Every dotnet command is run after `export PATH=$HOME/.dotnet:$PATH`.
- Commits end with `Co-Authored-By: Claude Opus 5.5 <noreply@anthropic.com>`.

**Importing**
- An importer never changes the config. It returns a proposal, and the checker (`ConfigValidator`) judges the batch when the client applies it.
- An importer never throws anything but `ImportFormatException` for a bad file. The endpoint maps that exception to 400 with its message.
- XML is read with DTDs prohibited (`DtdProcessing.Prohibit`). No external entity is ever resolved.
- Ids are kept exactly as the source file has them (`NT132`, `IB:AUTO:0001`, `Yard Goat`). Phase 4's panel import refers to items by these ids.
- Every user-visible text below is exact copy. Tests compare it exactly.

**Fixtures**
- `test/fixtures/ChelseaAndBalmain.json` is the DCCPanelController template `Resources/Raw/Templates/ChelseaAndBalmain.json`, from https://github.com/trevleyb/DCCPanelController.maui (commit `cae671b`), with its six `Base64Image` panel pictures removed. It is already in this branch.
- `test/fixtures/jmri-roster.xml` is a made-up roster in the shape JMRI 5 writes. It is already in this branch.
- Test projects copy both fixtures to `fixtures/` in their output folder:

  ```xml
  <None Include="..\fixtures\*" Link="fixtures\%(Filename)%(Extension)" CopyToOutputDirectory="PreserveNewest"/>
  ```

## Review Focus

1. **Importing the same file twice.** The second proposal has no items and counts all of them as unchanged. Applying it adds nothing and duplicates nothing. (Task 1 test.)
2. **Re-importing after editing an imported item.** If the user changed a turnout's start-up position, the item comes back as Changed with that start-up position kept. Only the importer's own fields (connection, address, name, area) are replaced. (Task 1 test.)
3. **An imported turnout whose address another turnout already uses.** The proposal still lists it. Applying is refused, and the refusal's `ErrorItems` names kind `turnouts` and the imported id, so the wizard can mark the row. (Task 1 test.)
4. **The wrong file for the format.**
   - The affected files: a `roster.xml` sent as `dcc-panel`, a picture, an empty body, or JSON that is not a DCCPanelController file.
   - The expected answer: 400 with a sentence that names the format, never 500. (Task 1, 2 and 3 tests.)
5. **A full-size DCCPanelController file, panel pictures included (about 3 MB).** It is accepted, and its pictures are ignored. (Task 3 test.)

---

## File Structure

| File | What it is |
|---|---|
| `src/DCCRailway.Api/Service/Api/ImportBodies.cs` | Wire types: `ImportChange`, `ImportItem`, `ImportSkipped`, `ImportNotice`, `ImportProposal`. |
| `src/DCCRailway.Service/Import/ImportFormatException.cs` | The one exception an importer throws for a bad file. |
| `src/DCCRailway.Service/Import/Importers.cs` | `IImporter`, the format names, and the lookup. |
| `src/DCCRailway.Service/Import/ImportPlanner.cs` | Compares proposed items with the running config: New, Changed, or unchanged. |
| `src/DCCRailway.Service/Import/NameParts.cs` | Splits a source name into area and name. |
| `src/DCCRailway.Service/Import/ImportConnection.cs` | Picks the connection that hardware items use. |
| `src/DCCRailway.Service/Import/DccPanelImporter.cs` | The `dcc-panel` format. |
| `src/DCCRailway.Service/Import/JmriRosterImporter.cs` | The `jmri-roster` format. |
| `src/DCCRailway.Server/Endpoints/ImportEndpoints.cs` | `POST /api/import/{format}`, `GET /api/config/export`. |
| `src/DCCRailway.Server/ConfigExport.cs` | Zips the config folder. |
| `src/DCCRailway.Client/IRailwayServer.cs`, `RailwayApiClient.cs` | `ProposeImportAsync`, `ExportConfigAsync`. |
| `test/DCCRailway.Web.Test/Fakes/FakeControl.cs` | Stubs for the two new client calls. |
| `test/DCCRailway.Service.Test/Import/*Tests.cs` | Importer and planner tests. |
| `test/DCCRailway.Server.Test/ImportEndpointTests.cs` | Endpoint tests. |

---

### Task 1: The proposal, the planner, and the DCCPanelController importer

**Files:**
- Create:
  - `src/DCCRailway.Api/Service/Api/ImportBodies.cs`
  - `src/DCCRailway.Service/Import/ImportFormatException.cs`
  - `src/DCCRailway.Service/Import/Importers.cs`
  - `src/DCCRailway.Service/Import/ImportPlanner.cs`
  - `src/DCCRailway.Service/Import/NameParts.cs`
  - `src/DCCRailway.Service/Import/ImportConnection.cs`
  - `src/DCCRailway.Service/Import/DccPanelImporter.cs`
- Modify: `test/DCCRailway.Service.Test/DCCRailway.Service.Test.csproj` (copy the fixtures).
- Test:
  - `test/DCCRailway.Service.Test/Import/NamePartsTests.cs`
  - `test/DCCRailway.Service.Test/Import/DccPanelImporterTests.cs`

**Interfaces:**
- Produces, in `ImportBodies.cs` (namespace `DCCRailway.Service.Api`):
  - `public enum ImportChange { New, Changed }`
  - `public sealed record ImportItem(ConfigKind Kind, string Id, string? Name, string? Area, string? Address, ImportChange Change, JsonElement Item)`
    - `Address` is the text shown in a table: `"132"`, the aiu `"47:1"`, or null for blocks and locos without one.
    - Its `public EditRequest Edit()` returns `add` (Kind, Item) for New, and `update` (Kind, Id, Item) for Changed.
  - `public sealed record ImportSkipped(ConfigKind Kind, string Id, string? Name, string Reason)`
  - `public sealed record ImportNotice(string Text, ConfigKind Kind, IReadOnlyList<string> Ids)`
  - `public sealed record ImportProposal(string Format, IReadOnlyList<ImportItem> Items, int Unchanged, IReadOnlyList<ImportSkipped> Skipped, IReadOnlyList<ImportNotice> Notices)`
  - `ConfigKind` is written as its path name (`turnouts`) by the existing converter.
- Produces, in namespace `DCCRailway.Service.Import`:
  - `public sealed class ImportFormatException(string message) : Exception(message)`
  - `public interface IImporter { string Format { get; } ImportProposal Propose(Stream file, RailwayConfig config, string? connection); }`
  - `public static class Importers`:
    - `const string DccPanel = "dcc-panel"`;
    - `const string JmriRoster = "jmri-roster"`;
    - `IReadOnlyList<IImporter> All`;
    - `bool TryGet(string format, out IImporter importer)`.
    - Task 2 adds the roster importer to `All`.
  - `public static class ImportConnection { string Resolve(RailwayConfig config, string? requested) }`. It throws `ImportFormatException`.
  - `public sealed class ImportPlanner(RailwayConfig config)`:
    - `void Offer<T>(ConfigKind kind, T proposed, Func<T, T, T> merge, string? name, string? area, string? address) where T : class`. `merge(existing, proposed)` keeps the existing item's other fields.
    - `ImportProposal Build(string format, IReadOnlyList<ImportSkipped> skipped, IReadOnlyList<ImportNotice> notices)`.
  - `public static class NameParts { (string? Area, string? Name) Split(string? raw, int? address) }`

- [ ] **Step 1: Write the failing NameParts tests**

```csharp
[TestCase("Shorthills: (110) Horseshoe Canyon Crossover", 110, "Shorthills", "Horseshoe Canyon Crossover")]
[TestCase("Chelsea Yard: (132) Track 3 West", 132, "Chelsea Yard", "Track 3 West")]
[TestCase("Torch River Forest Crossover (148)", 148, null, "Torch River Forest Crossover")]
[TestCase("Yard-Signal : Service Track East - Green", 401, "Yard-Signal", "Service Track East - Green")]
[TestCase("PSX-POWER: Yard", 2001, "PSX-POWER", "Yard")]
[TestCase("B01: (47:1) Helix to Staging East", 1, null, "B01: (47:1) Helix to Staging East")]   // a code, not an area
[TestCase("B99: Chelsea Yard", 5, null, "B99: Chelsea Yard")]
[TestCase("47:1-Helix to Staging East", 736, null, "47:1-Helix to Staging East")]               // no space after the colon
[TestCase("Chelsea Yard: (999) Track 1", 128, "Chelsea Yard", "(999) Track 1")]                  // only its own address is dropped
[TestCase("SM138D", 138, null, "SM138D")]
[TestCase("  ", 1, null, null)]
[TestCase(null, null, null, null)]
public void A_name_splits_into_area_and_name(string? raw, int? address, string? area, string? name) =>
    Assert.That(NameParts.Split(raw, address), Is.EqualTo((area, name)));
```

The rule:
1. Trim the name. Blank gives `(null, null)`.
2. Match `^(?<area>[^:]+?)\s*:\s+(?<rest>.+)$`. The match counts as an area only if the area holds a letter and is not a code matching `^[A-Za-z]{1,3}\d+$`. Otherwise the whole trimmed text is the name.
3. From the name, remove a leading `(<address>)` and a trailing `(<address>)` when the number equals `address`, with the spaces around it.

- [ ] **Step 2: Run them; expect FAIL** (`NameParts` does not exist)

Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~NamePartsTests"`
Expected: build error, `NameParts` not found.

- [ ] **Step 3: Implement `NameParts.Split`** as the rule above, with a `[GeneratedRegex]`.

- [ ] **Step 4: Write the failing importer tests** in `DccPanelImporterTests`

- `Demo()`: `ConfigLoader.Load(Samples/layout-demo)`. Its connections are `sim` and `simB`, and it has no default throttle connection.
- `Propose(string? connection = "sim")`: runs `new DccPanelImporter()` over `fixtures/ChelseaAndBalmain.json`.

```csharp
[Test] public void The_fixture_proposes_its_turnouts_lights_sensors_and_blocks() {
    var p = Propose();
    Assert.That(p.Format, Is.EqualTo("dcc-panel"));
    Assert.That(p.Items.CountBy(i => i.Kind).ToDictionary(), Is.EquivalentTo(new Dictionary<ConfigKind, int> {
        [ConfigKind.Turnouts] = 93, [ConfigKind.Lights] = 1, [ConfigKind.Sensors] = 42, [ConfigKind.Blocks] = 64 }));
    Assert.That(p.Items.All(i => i.Change == ImportChange.New) && p.Unchanged == 0);
}
[Test] public void A_turnout_takes_its_connection_address_area_and_name_and_does_not_move_at_start_up() {
    var t = Item<TurnoutConfig>(Propose(), "NT132");
    Assert.That((t.Connection, t.Address, t.Area, t.Name, t.Startup), Is.EqualTo(("sim", 132, "Chelsea Yard", "Track 3 West", "none")));
}
[Test] public void Turnouts_fall_into_the_areas_their_names_give() =>
    Assert.That(Propose().Items.Where(i => i.Kind == ConfigKind.Turnouts).CountBy(i => i.Area ?? "").ToDictionary(), Is.EquivalentTo(
        new Dictionary<string, int> { ["Shorthills"] = 6, ["Chelsea Yard"] = 20, ["Chelsea Junction"] = 9, [""] = 1, ["New Richmond"] = 10,
            ["Beaconsville"] = 8, ["Chelsea Roundhouse"] = 14, ["PSX-POWER"] = 1, ["Yard-Signal"] = 4, ["Yard Signal"] = 20 }));
[Test] public void An_nce_sensor_becomes_its_aiu_cab_and_pin() {
    Assert.That(Item<SensorConfig>(Propose(), "NS736") is { Aiu: "47:1", Number: null, Kind: "occupancy", Connection: "sim" });
    Assert.That(Item<SensorConfig>(Propose(), "NS781").Aiu, Is.EqualTo("49:14"));
    Assert.That(Propose().Items.Single(i => i.Id == "NS736").Address, Is.EqualTo("47:1"));
}
[Test] public void A_block_keeps_its_sensor_and_a_block_without_one_has_none() {
    Assert.That(Item<BlockConfig>(Propose(), "IBB01").Sensors, Is.EqualTo(new[] { "NS736" }));
    Assert.That(Item<BlockConfig>(Propose(), "IB:AUTO:0005").Sensors, Is.Empty);
}
[Test] public void Internal_sensors_signals_and_routes_are_skipped_with_a_reason() {
    var s = Propose().Skipped;
    Assert.That(s.Where(x => x.Kind == ConfigKind.Sensors).Select(x => x.Reason).Distinct(), Is.EqualTo(new[] { DccPanelImporter.InternalReason }));
    Assert.That(s.Count(x => x.Kind == ConfigKind.Sensors), Is.EqualTo(16));
    Assert.That(s.Count(x => x.Kind == ConfigKind.Signals && x.Reason == DccPanelImporter.SignalReason), Is.EqualTo(108));
    Assert.That(s.Count(x => x.Kind == ConfigKind.Routes && x.Reason == DccPanelImporter.RouteReason), Is.EqualTo(16));
}
[Test] public void Yard_signal_turnouts_are_noticed_as_signal_lamps() {
    var n = Propose().Notices.Single(x => x.Kind == ConfigKind.Turnouts);
    Assert.That(n.Text, Is.EqualTo("24 turnouts named Yard Signal look like signal lamps"));
    Assert.That(n.Ids, Is.EqualTo(Enumerable.Range(401, 24).Select(a => $"NT{a}")));
}
[Test] public async Task Every_proposed_item_applied_to_the_demo_layout_passes_the_checker() { /* copy samples/layout-demo to a temp folder,
    ConfigStore.OpenAsync it, EditAsync([.. proposal.Items.Select(i => i.Edit().ToEdit())]) → Applied, no errors */ }
[Test] public async Task Importing_the_same_file_again_proposes_nothing() { /* apply, then Propose against store.Config:
    Items empty, Unchanged == 200 */ }
[Test] public async Task A_re_import_changes_only_the_importers_fields() { /* apply; edit NT132 to Name "Old", Startup "thrown";
    Propose: NT132 is Changed, its item has Name "Track 3 West" and Startup "thrown"; the other 199 are unchanged */ }
[Test] public async Task A_turnout_on_a_used_address_is_proposed_and_refused_on_its_row() { /* demo store plus turnout "X" on sim
    address 110; Propose lists NT110 as New; applying every item is refused, and ErrorItems holds ("turnouts", "NT110") */ }
[Test] public void A_block_whose_sensor_is_skipped_loses_it_and_says_so() { /* a small file: sensor "IS5" (internal), block "IB1"
    with Sensor "IS5". The block's Sensors are empty. Notice: "1 block lost its detector: its sensor was not imported", Kind
    blocks, Ids ["IB1"]. With 2 blocks: "2 blocks lost their detector: their sensors were not imported" */ }
[TestCase("{\"foo\": 1}")] [TestCase("[]")] [TestCase("not json")] [TestCase("")]
public void Anything_else_is_not_a_dccpanelcontroller_file(string text) =>
    Assert.That(() => Propose(text), Throws.TypeOf<ImportFormatException>().With.Message.StartsWith("not a DCCPanelController file"));
[Test] public void The_connection_is_the_one_asked_for_else_the_default_else_the_only_one() { /* ImportConnection.Resolve:
    "simB" → "simB"; "nope" → ImportFormatException "unknown connection 'nope'"; null with DefaultThrottleConnection "simB" →
    "simB"; null with one connection "sim" → "sim"; null with two and no default → "choose a connection: this layout has
    several"; null with none → "this layout has no connection: add one on Connections, then import" */ }
```

`Item<T>(proposal, id)` deserialises `Items.Single(i => i.Id == id).Item` with `ApiJson.Options`.

- [ ] **Step 5: Run them; expect FAIL**

Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~DccPanelImporterTests"`
Expected: build errors for the missing types.

- [ ] **Step 6: Implement the wire types, `ImportFormatException`, `Importers`, `ImportConnection`, `ImportPlanner` and `DccPanelImporter`**

**Reading the file.** `JsonDocument.Parse`, with a leading UTF-8 BOM allowed.
- Any `JsonException` becomes `"not a DCCPanelController file: " + ex.Message`. An empty file is a JsonException too.
- So does a root object without any of `Turnouts`, `Blocks`, `Sensors`, `Signals`, `Lights` or `Routes` as arrays, with the text `"not a DCCPanelController file: it lists no turnouts, blocks, sensors, signals, lights or routes"`.

**Each entry** has `Id` (string), `Name` (string) and `DccAddress` (int). An entry with no `Id` is ignored.
- An id starting with `I` is internal to JMRI.
- For `Turnouts`, `Lights` and `Sensors`, an internal entry is skipped with `InternalReason`. An entry with `DccAddress < 1` is skipped with `"it has no DCC address"`; sensors use `< 0`.

**What each kind becomes:**

| Kind | Proposed item | merge keeps from the existing item |
|---|---|---|
| Turnout | `TurnoutConfig(Id, connection, DccAddress, Startup: "none") { Name, Area }` | everything but Connection, Address, Name, Area |
| Light | `LightConfig(Id, connection, DccAddress) { Name, Area }` | everything but Connection, Address, Name, Area |
| Sensor | Id starting `NS`: `SensorConfig(Id, connection, null, $"{a / 16 + 1}:{a % 16 + 1}")`; otherwise `SensorConfig(Id, connection, DccAddress, null)`; `{ Name, Area }` | everything but Connection, Number, Aiu, Name, Area |
| Block | `BlockConfig(Id, sensors) { Name, Area }`. `sensors` is `[Sensor]` when the file's `Sensor` is non-blank and that id is proposed or already a sensor; otherwise empty, and the block goes in the detector notice. | everything but Sensors, Name, Area |
| Signal | skipped, `SignalReason` | — |
| Route | skipped, `RouteReason` | — |

Name and area come from `NameParts.Split(Name, DccAddress)`. `ImportItem.Address` is the address as text, or the aiu.

The exact texts:

```csharp
public const string InternalReason = "it is internal to JMRI: nothing on the layout answers it";
public const string SignalReason = "the file has no signal system or heads for it: add it on Accessories, under Signals";
public const string RouteReason = "the file names the route but not its turnouts: add it on Routes";
```

**Notices.**
- Turnouts whose name matches `yard[\s-]*signal` (ignoring case) give `"{n} turnouts named Yard Signal look like signal lamps"`, with their ids in file order. There is no notice when n is 0.
- Blocks that lost a detector give the notice in the Step 4 test, worded for one block or for several.

**Order.** Items are offered in the order sensors, blocks, turnouts, lights, so a block's sensor comes first.

**The planner.**
- It serialises the proposed item with `ApiJson.Options`.
- It looks for the same id in the same kind's list of the running config.
  - Not there: the item is New.
  - There: it builds `merge(existing, proposed)`. If that serialises equal to the existing item, it is only counted in `Unchanged`; otherwise it is Changed, with the merged item.
- An id that exists in another kind is still New: the checker reports the duplicate.

- [ ] **Step 7: Run the tests; expect PASS**

Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~Import"`
Expected: all pass.

- [ ] **Step 8: Commit**

```bash
git add src/DCCRailway.Api/Service/Api/ImportBodies.cs src/DCCRailway.Service/Import test/DCCRailway.Service.Test test/fixtures
git commit -m "import: a DCCPanelController file proposes its turnouts, lights, sensors and blocks; signals and routes say why not"
```

---

### Task 2: The JMRI roster importer

**Files:**
- Create: `src/DCCRailway.Service/Import/JmriRosterImporter.cs`
- Modify: `src/DCCRailway.Service/Import/Importers.cs` (add it to `All`)
- Test: `test/DCCRailway.Service.Test/Import/JmriRosterImporterTests.cs`

**Interfaces:**
- Consumes: `IImporter`, `ImportPlanner`, `ImportFormatException` and the wire types from Task 1.
- Produces: `public sealed class JmriRosterImporter : IImporter` with `Format == Importers.JmriRoster`. It ignores `connection`: locos keep `Connection: null`, which means the default throttle connection.

- [ ] **Step 1: Write the failing tests**, over `fixtures/jmri-roster.xml` against `Demo()`

```csharp
[Test] public void A_loco_takes_its_address_road_owner_functions_and_groups() {
    var l = Item<LocoConfig>(Propose(), "CN3000");
    Assert.That((l.Address, l.Long, l.Road, l.RoadNumber, l.Owner, l.Connection), Is.EqualTo((3000, true, "Canadian National", "3000", "A. Modeller", (string?)null)));
    Assert.That(l.Functions!.Select(f => (f.Number, f.Label, f.Momentary)), Is.EqualTo(new[] { (0, "Light", false), (1, "Bell", false), (2, "Horn", true) }));
    Assert.That(l.Tags, Is.EqualTo(new[] { "Canadian National", "Locos" }));
    Assert.That(l.Note, Is.EqualTo("ScaleTrains GE Tier 4 GEVO"));
}
[Test] public void A_short_address_stays_short_and_a_comment_is_the_note() =>
    Assert.That(Item<LocoConfig>(Propose(), "Yard Goat") is { Address: 7, Long: false, Note: "Shunts the coal road" });
[Test] public void A_long_address_below_128_stays_long() => Assert.That(Item<LocoConfig>(Propose(), "D&RGW 39") is { Address: 39, Long: true });
[Test] public void Functions_the_checker_would_refuse_are_left_out_and_said() {
    Assert.That(Item<LocoConfig>(Propose(), "Yard Goat").Functions!.Select(f => f.Number), Is.EqualTo(new[] { 0 }));
    Assert.That(Propose().Notices.Where(n => n.Ids.SequenceEqual(["Yard Goat"])).Select(n => n.Text), Is.EqualTo(new[] {
        "loco 'Yard Goat': function 3 left out: its label 'light' is already function 0",
        "loco 'Yard Goat': function 4 left out: its label '8' is a number",
        "loco 'Yard Goat': function 31 left out: functions go up to 28" }));
}
[Test] public void A_picture_is_not_imported_and_says_so() =>
    Assert.That(Propose().Notices.Single(n => n.Ids.SequenceEqual(["D&RGW 39"])).Text,
        Is.EqualTo("loco 'D&RGW 39': its picture was not imported; add it on the loco's page"));
[Test] public void A_loco_without_a_usable_address_is_skipped() =>
    Assert.That(Propose().Skipped.Single(), Is.EqualTo(new ImportSkipped(ConfigKind.Locos, "Broken", null, "its DCC address 0 is not 1 to 9999")));
[Test] public async Task Every_proposed_loco_applied_to_the_demo_layout_passes_the_checker() { /* as in Task 1 */ }
[Test] public async Task A_re_import_keeps_function_icons_the_user_chose() { /* apply; set CN3000 function 2's Icon to "horn";
    edit Road to "CN"; Propose: CN3000 is Changed with Road "Canadian National", and function 2 keeps Icon "horn" */ }
[TestCase("<foo/>")] [TestCase("not xml")] [TestCase("")]
[TestCase("<?xml version=\"1.0\"?><!DOCTYPE r [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><roster-config><roster/></roster-config>")]
public void Anything_else_is_not_a_jmri_roster(string text) =>
    Assert.That(() => Propose(text), Throws.TypeOf<ImportFormatException>().With.Message.StartsWith("not a JMRI roster"));
```

- [ ] **Step 2: Run them; expect FAIL**

Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~JmriRosterImporterTests"`
Expected: build error, `JmriRosterImporter` not found.

- [ ] **Step 3: Implement `JmriRosterImporter`**

**Reading the file.** `XDocument.Load` via an `XmlReader` with `DtdProcessing = DtdProcessing.Prohibit` and `XmlResolver = null`.
- An `XmlException` becomes `"not a JMRI roster: " + ex.Message`.
- So does a document with no `roster-config/roster` element, with the text `"not a JMRI roster: it has no <roster> list"`.

**Each `locomotive` element:**
- **Id:** `@id`, trimmed. An entry whose id is blank is ignored.
- **Address and long:**
  - Prefer `locoaddress/dcclocoaddress/@number` and `@longaddress == "yes"`.
  - Without them, use `@dccAddress`, with long when it is 128 or more.
  - Outside 1–9999, the loco is skipped with `"its DCC address {n} is not 1 to 9999"`. Unreadable counts as 0.
- **Name:** none.
- **Road:** `@roadName`. **RoadNumber:** `@roadNumber`. **Owner:** `@owner`. Each of these is null when blank.
- **Note:** `@comment` when not blank. Otherwise `"{mfg} {model}"` trimmed, or null when both are blank.
- **Functions:** `functionlabels/functionlabel` in file order.
  - The number is `@num`; momentary is `@lockable == "false"`.
  - A blank label is dropped silently.
  - Otherwise, the first rule that applies leaves the function out, with its notice:
    1. a number above 28;
    2. an all-digit label;
    3. a label already used, ignoring case.
  - No functions left gives null.
- **Tags:** for each `attributepairs/keyvaluepair` whose key starts `RosterGroup:` and whose value is `yes`, the rest of the key, in file order, listed once each. None gives null.
- **Picture:** a non-blank `@imageFilePath` gives the picture notice.

**Merge.** It keeps the existing item's fields, but replaces Address, Long, Road, RoadNumber, Owner, Functions and Tags. Each imported function takes the existing `Icon` of the same number. The Note is kept when the existing item has one.

- [ ] **Step 4: Run the tests; expect PASS**

Run: `dotnet test test/DCCRailway.Service.Test --filter "FullyQualifiedName~Import"`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Service/Import test/DCCRailway.Service.Test/Import
git commit -m "import: a JMRI roster proposes its locos, with functions, groups as tags and what was left out"
```

---

### Task 3: The endpoints, the client, and the README

**Files:**
- Create:
  - `src/DCCRailway.Server/Endpoints/ImportEndpoints.cs`
  - `src/DCCRailway.Server/ConfigExport.cs`
- Modify:
  - `src/DCCRailway.Server/ServerHost.cs` (map it beside `LayoutEndpoints`)
  - `src/DCCRailway.Client/IRailwayServer.cs`, `RailwayApiClient.cs`
  - `test/DCCRailway.Web.Test/Fakes/FakeControl.cs`
  - `test/DCCRailway.Server.Test/DCCRailway.Server.Test.csproj` (copy the fixtures)
  - `README.md`
- Test:
  - `test/DCCRailway.Server.Test/ImportEndpointTests.cs`
  - `test/DCCRailway.Server.Test/ServerClientTests.cs` (the client calls)

**Interfaces:**
- Consumes: `Importers.TryGet`, `IImporter.Propose`, `ImportFormatException`, `ImportProposal` (Tasks 1 and 2).
- Produces:
  - **`POST /api/import/{format}?connection=<id>`.** The body is the file's bytes (any content type).
    - 200: `ImportProposal`.
    - 404: `"unknown import format '{format}': use dcc-panel or jmri-roster"`.
    - 400: the `ImportFormatException` message.
    - 503: while restarting (`ApiResults.WhileRestarting`).
  - **`GET /api/config/export`.** 200 `application/zip`, with `Content-Disposition: attachment; filename="{folder name}-{yyyyMMdd-HHmm}.zip"`. The time is the server's local time from the host's `TimeProvider`.
  - **`IRailwayServer`:**
    - `Task<ImportProposal> ProposeImportAsync(string format, byte[] file, string? connection, CancellationToken ct)`;
    - `Task<(string FileName, byte[] Bytes)> ExportConfigAsync(CancellationToken ct)`.
    - Errors come through the client's existing `ErrorOf`: 404 is `UnknownEntityException` and 400 is `InvalidOperationException`, each with the server's text.
  - **`FakeControl`:** `ImportProposal? Proposal` (returned, or throws `InvalidOperationException(ProposalError)` when `ProposalError` is set). It records `LastImport` as `(format, bytes, connection)`. `(string, byte[]) Export` is returned by `ExportConfigAsync`.

- [ ] **Step 1: Write the failing endpoint tests**

```csharp
[Test] public async Task A_dccpanelcontroller_file_answers_its_proposal() { /* POST fixtures/ChelseaAndBalmain.json to
    /api/import/dcc-panel?connection=sim → 200; the body deserialises (ApiJson.Options) to a proposal of 200 items */ }
[Test] public async Task A_full_size_file_with_its_panel_pictures_is_accepted() { /* the fixture with a 3 MB base64 string added as
    "Base64Image" to each panel → 200, 200 items */ }
[Test] public async Task A_jmri_roster_answers_its_proposal() { /* POST fixtures/jmri-roster.xml to /api/import/jmri-roster → 200, 3 items */ }
[TestCase("dcc-panel", "jmri-roster.xml", "not a DCCPanelController file")]
[TestCase("jmri-roster", "ChelseaAndBalmain.json", "not a JMRI roster")]
[TestCase("dcc-panel", null, "not a DCCPanelController file")]                    // an empty body
public async Task The_wrong_file_is_400_naming_the_format(string format, string? file, string start) { /* errors[0] starts with start */ }
[Test] public async Task An_unknown_format_is_404_naming_the_formats() { /* /api/import/itrain → 404,
    "unknown import format 'itrain': use dcc-panel or jmri-roster" */ }
[Test] public async Task An_unknown_connection_is_400() { /* ?connection=nope → 400 "unknown connection 'nope'" */ }
[Test] public async Task A_proposal_changes_nothing_until_the_batch_is_posted() { /* store.Version and turnouts.json are unchanged
    after the import call. Posting every Edit() to /api/config/edits → 200, and the store then has NT132 */ }
[Test] public async Task Export_is_the_config_folder_as_a_zip() { /* after a loco picture is put: GET → 200 application/zip,
    filename matching ^layout-demo-\d{8}-\d{4}\.zip$ (the fixture's folder name); the entries hold railway.json, turnouts.json and
    images/locos/<file>, each byte-equal to the file on disk; no entry named .commit or ending .tmp-<32 hex> */ }
[Test] public async Task The_throttle_port_refuses_import_and_export() { /* both 403 on the throttle port */ }
[Test] public async Task Both_routes_are_in_the_openapi_document() { /* the existing OpenAPI check finds them with their reply schemas */ }
```

And in `ServerClientTests`, test both client calls against a `ServerFixture`:
- `ProposeImportAsync` returns 200 items, and on a bad file throws `InvalidOperationException` whose message starts "not a DCCPanelController file";
- `ExportConfigAsync` returns the filename and the zip bytes.

If the Server test project names its sample folder something other than `layout-demo`, the filename pattern follows the fixture's folder name. That is ledgered, not guessed.

- [ ] **Step 2: Run them; expect FAIL**

Run: `dotnet test test/DCCRailway.Server.Test --filter "FullyQualifiedName~ImportEndpointTests|FullyQualifiedName~ServerClientTests"`
Expected: build errors for the client calls, or 404 on the routes.

- [ ] **Step 3: Implement**

**The import endpoint.**
- Read the body into a `MemoryStream`, then call `importer.Propose(stream, store.Config, connection)`.
- Declare `.Accepts<byte[]>("application/octet-stream")`, `.Produces<ImportProposal>()` and `.ProducesErrors(Bad, Missing, Busy)`, in the style of the other endpoints.

**The export.**
- `ConfigExport.Zip(string path)` runs inside `store.ExclusiveAsync`.
- For a folder:
  - every file under it, recursively;
  - entry names relative, with `/`;
  - skipping `FolderWriter.ManifestName` and files matching FolderWriter's temp-file pattern (make that regex `internal` if it is private).
- For a single-file config, it zips that one file.
- The filename is the folder's name, or the file's name without its extension.

**The client.** `ProposeImportAsync` posts `ByteArrayContent` with `application/octet-stream`, and puts `connection` in the query only when it is not null. `ExportConfigAsync` reads the filename from `Content-Disposition`.

**README.** Add "Import and export" to the server API section:
- the two routes;
- the formats and what each maps;
- that nothing changes until the batch is posted to `/api/config/edits`;
- that the throttle port refuses both.

- [ ] **Step 4: Run the tests; expect PASS, then the whole suite**

Run: `dotnet test test/DCCRailway.Server.Test --filter "FullyQualifiedName~ImportEndpointTests|FullyQualifiedName~ServerClientTests"`, then `scripts/test.sh`
Expected: all pass.

- [ ] **Step 5: Commit**

```bash
git add src/DCCRailway.Server src/DCCRailway.Client test/DCCRailway.Server.Test test/DCCRailway.Web.Test/Fakes/FakeControl.cs README.md
git commit -m "server: POST /api/import/{format} proposes, GET /api/config/export zips the folder; the client calls both"
```
