using System.Text;
using System.Text.Json;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Import;
using Serilog.Core;

namespace DCCRailway.Service.Test.Import;

/// <summary>
/// <see cref="DccPanelImporter"/> over Trevor's ChelseaAndBalmain.json: what it proposes, what it skips and why, what it notices,
/// and that the proposal passes the checker, re-imports cleanly and keeps the user's own edits.
/// </summary>
[TestFixture]
public class DccPanelImporterTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    private static RailwayConfig Demo() => ConfigLoader.Load(Sample("layout-demo"));

    private static ImportProposal Propose(RailwayConfig? config = null, string? connection = "sim") {
        using var file = File.OpenRead(Fixture("ChelseaAndBalmain.json"));
        return new DccPanelImporter().Propose(file, config ?? Demo(), connection);
    }

    private static ImportProposal Propose(string text, RailwayConfig? config = null) =>
        new DccPanelImporter().Propose(new MemoryStream(Encoding.UTF8.GetBytes(text)), config ?? Demo(), "sim");

    private static T Item<T>(ImportProposal proposal, string id) =>
        proposal.Items.Single(i => i.Id == id).Item.Deserialize<T>(ApiJson.Options)!;

    private static ConnectionPluginRegistry SimRegistry() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(SimulatorFactory));
        return registry;
    }

    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    private string _folder = "";

    [SetUp]
    public void CopyDemo() {
        _folder = Path.Combine(Path.GetTempPath(), $"dcc-import-{Guid.NewGuid():N}");
        CopyFolder(Sample("layout-demo"), _folder);
    }

    [TearDown]
    public void RemoveDemo() {
        try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private Task<ConfigStore> OpenDemoAsync() => ConfigStore.OpenAsync(_folder, SimRegistry(), Logger.None).WaitAsync(Wait);

    private static Task<EditResult> ApplyAsync(ConfigStore store, IEnumerable<ImportItem> items) =>
        store.EditAsync([.. items.Select(i => i.Edit().ToEdit())], CancellationToken.None).WaitAsync(Wait);

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value, ApiJson.Options);

    [Test]
    public void The_fixture_proposes_its_turnouts_lights_sensors_and_blocks() {
        var p = Propose();
        Assert.That(p.Format, Is.EqualTo("dcc-panel"));
        Assert.That(p.Items.CountBy(i => i.Kind).ToDictionary(), Is.EquivalentTo(new Dictionary<ConfigKind, int> {
            [ConfigKind.Turnouts] = 93, [ConfigKind.Lights] = 1, [ConfigKind.Sensors] = 42, [ConfigKind.Blocks] = 64,
            [ConfigKind.Lines] = 2, [ConfigKind.Panels] = 6 }));
        Assert.That(p.Items.All(i => i.Change == ImportChange.New) && p.Unchanged == 0);
    }

    [Test]
    public void A_turnout_takes_its_connection_address_area_and_name_and_does_not_move_at_start_up() {
        var t = Item<TurnoutConfig>(Propose(), "NT132");
        Assert.That((t.Connection, t.Address, t.Area, t.Name, t.Startup), Is.EqualTo(("sim", 132, "Chelsea Yard", "Track 3 West", "none")));
        Assert.That(Propose().Items.Single(i => i.Id == "NT132").Address, Is.EqualTo("132"));
    }

    [Test]
    public void Turnouts_fall_into_the_areas_their_names_give() =>
        Assert.That(Propose().Items.Where(i => i.Kind == ConfigKind.Turnouts).CountBy(i => i.Area ?? "").ToDictionary(), Is.EquivalentTo(
            new Dictionary<string, int> {
                ["Shorthills"] = 6, ["Chelsea Yard"] = 20, ["Chelsea Junction"] = 9, [""] = 1, ["New Richmond"] = 10,
                ["Beaconsville"] = 8, ["Chelsea Roundhouse"] = 14, ["PSX-POWER"] = 1, ["Yard-Signal"] = 4, ["Yard Signal"] = 20
            }));

    [Test]
    public void An_nce_sensor_becomes_its_aiu_cab_and_pin() {
        Assert.That(Item<SensorConfig>(Propose(), "NS736") is { Aiu: "47:1", Number: null, Kind: "occupancy", Connection: "sim" });
        Assert.That(Item<SensorConfig>(Propose(), "NS781").Aiu, Is.EqualTo("49:14"));
        Assert.That(Propose().Items.Single(i => i.Id == "NS736").Address, Is.EqualTo("47:1"));
    }

    [Test]
    public void A_block_keeps_its_sensor_and_a_block_without_one_has_none() {
        Assert.That(Item<BlockConfig>(Propose(), "IBB01").Sensors, Is.EqualTo(new[] { "NS736" }));
        Assert.That(Item<BlockConfig>(Propose(), "IB:AUTO:0005").Sensors, Is.Empty);
    }

    [Test]
    public void Internal_sensors_signals_and_routes_are_skipped_with_a_reason() {
        var s = Propose().Skipped;
        Assert.That(s.Where(x => x.Kind == ConfigKind.Sensors).Select(x => x.Reason).Distinct(), Is.EqualTo(new[] { DccPanelImporter.InternalReason }));
        Assert.That(s.Count(x => x.Kind == ConfigKind.Sensors), Is.EqualTo(16));
        Assert.That(s.Count(x => x.Kind == ConfigKind.Signals && x.Reason == DccPanelImporter.SignalReason), Is.EqualTo(108));
        Assert.That(s.Count(x => x.Kind == ConfigKind.Routes && x.Reason == DccPanelImporter.RouteReason), Is.EqualTo(16));
        Assert.That(s, Has.Count.EqualTo(140));
    }

    [Test]
    public void Yard_signal_turnouts_are_noticed_as_signal_lamps() {
        var n = Propose().Notices.Single(x => x.Kind == ConfigKind.Turnouts);
        Assert.That(n.Text, Is.EqualTo("24 turnouts named Yard Signal look like signal lamps"));
        Assert.That(n.Ids, Is.EqualTo(Enumerable.Range(401, 24).Select(a => $"NT{a}")));
    }

    [Test]
    public async Task Every_proposed_item_applied_to_the_demo_layout_passes_the_checker() {
        await using var store = await OpenDemoAsync();
        var result = await ApplyAsync(store, Propose(store.Config).Items);
        Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
        Assert.That(store.Config.Turnouts.Select(t => t.Id), Does.Contain("NT132"));
    }

    [Test]
    public async Task Importing_the_same_file_again_proposes_nothing() {
        await using var store = await OpenDemoAsync();
        Assert.That((await ApplyAsync(store, Propose(store.Config).Items)).Applied);

        var again = Propose(store.Config);
        Assert.That(again.Items, Is.Empty);
        Assert.That(again.Unchanged, Is.EqualTo(208));
    }

    [Test]
    public async Task A_re_import_changes_only_the_importers_fields() {
        await using var store = await OpenDemoAsync();
        Assert.That((await ApplyAsync(store, Propose(store.Config).Items)).Applied);
        var edited = store.Config.Turnouts.Single(t => t.Id == "NT132") with { Name = "Old", Startup = "thrown" };
        var edit = await store.EditAsync([new ConfigEdit.Update(ConfigKind.Turnouts, "NT132", Json(edited))], CancellationToken.None).WaitAsync(Wait);
        Assert.That(edit.Applied, string.Join("; ", edit.Errors));

        var again = Propose(store.Config);
        var item = again.Items.Single();
        Assert.That((item.Id, item.Change), Is.EqualTo(("NT132", ImportChange.Changed)));
        var t = item.Item.Deserialize<TurnoutConfig>(ApiJson.Options)!;
        Assert.That((t.Name, t.Startup), Is.EqualTo(("Track 3 West", "thrown")));
        Assert.That(again.Unchanged, Is.EqualTo(207));
    }

    [Test]
    public async Task A_re_import_keeps_a_detector_the_user_gave_a_block() {
        await using var store = await OpenDemoAsync();
        Assert.That((await ApplyAsync(store, Propose(store.Config).Items)).Applied);
        var block = store.Config.Blocks.Single(b => b.Id == "IB:AUTO:0005") with { Sensors = ["NS736"] };
        var edit = await store.EditAsync([new ConfigEdit.Update(ConfigKind.Blocks, "IB:AUTO:0005", Json(block))], CancellationToken.None).WaitAsync(Wait);
        Assert.That(edit.Applied, string.Join("; ", edit.Errors));

        var again = Propose(store.Config);
        Assert.That(again.Items, Is.Empty);
        Assert.That(again.Unchanged, Is.EqualTo(208));
    }

    [Test]
    public async Task A_turnout_on_a_used_address_is_proposed_and_refused_on_its_row() {
        await using var store = await OpenDemoAsync();
        var x = new TurnoutConfig("X", "sim", 110);
        Assert.That((await store.EditAsync([new ConfigEdit.Add(ConfigKind.Turnouts, Json(x))], CancellationToken.None).WaitAsync(Wait)).Applied);

        var proposal = Propose(store.Config);
        Assert.That(proposal.Items.Single(i => i.Id == "NT110").Change, Is.EqualTo(ImportChange.New));
        var result = await ApplyAsync(store, proposal.Items);
        Assert.That(result.Applied, Is.False);
        Assert.That(result.ErrorItems.Select(m => (m.Kind, m.Id)), Does.Contain(("turnouts", "NT110")));
    }

    [Test]
    public void A_block_whose_sensor_is_skipped_loses_it_and_says_so() {
        const string one = """{ "Sensors": [ { "Id": "IS5", "Name": "Inside", "DccAddress": 5 } ], "Blocks": [ { "Id": "IB1", "Name": "One", "Sensor": "IS5", "DccAddress": 1 } ] }""";
        var p = Propose(one);
        Assert.That(Item<BlockConfig>(p, "IB1").Sensors, Is.Empty);
        var n = p.Notices.Single();
        Assert.That((n.Text, n.Kind, n.Ids), Is.EqualTo(("1 block lost its detector: its sensor was not imported", ConfigKind.Blocks, (IReadOnlyList<string>)["IB1"])).Using(new NoticeComparer()));

        const string two = """{ "Sensors": [ { "Id": "IS5", "DccAddress": 5 } ], "Blocks": [ { "Id": "IB1", "Sensor": "IS5" }, { "Id": "IB2", "Sensor": "NS9" } ] }""";
        Assert.That(Propose(two).Notices.Single().Text, Is.EqualTo("2 blocks lost their detector: their sensors were not imported"));
    }

    [TestCase("{\"foo\": 1}")]
    [TestCase("[]")]
    [TestCase("not json")]
    [TestCase("")]
    public void Anything_else_is_not_a_dccpanelcontroller_file(string text) =>
        Assert.That(() => Propose(text), Throws.TypeOf<ImportFormatException>().With.Message.StartsWith("not a DCCPanelController file"));

    [Test]
    public void The_connection_is_the_one_asked_for_else_the_default_else_the_only_one() {
        var demo = Demo();
        Assert.That(ImportConnection.Resolve(demo, "simB"), Is.EqualTo("simB"));
        Assert.That(() => ImportConnection.Resolve(demo, "nope"), Throws.TypeOf<ImportFormatException>().With.Message.EqualTo("unknown connection 'nope'"));
        Assert.That(ImportConnection.Resolve(demo with { DefaultThrottleConnection = "simB" }, null), Is.EqualTo("simB"));
        Assert.That(ImportConnection.Resolve(demo with { Connections = [demo.Connections[0]] }, null), Is.EqualTo("sim"));
        Assert.That(() => ImportConnection.Resolve(demo, null),
            Throws.TypeOf<ImportFormatException>().With.Message.EqualTo("choose a connection: this layout has several"));
        Assert.That(() => ImportConnection.Resolve(demo with { Connections = [] }, null),
            Throws.TypeOf<ImportFormatException>().With.Message.EqualTo("this layout has no connection: add one on Connections, then import"));
    }

    /// <summary>Compares (text, kind, ids) tuples by the ids' contents.</summary>
    private sealed class NoticeComparer : IEqualityComparer<(string, ConfigKind, IReadOnlyList<string>)> {
        public bool Equals((string, ConfigKind, IReadOnlyList<string>) a, (string, ConfigKind, IReadOnlyList<string>) b) =>
            a.Item1 == b.Item1 && a.Item2 == b.Item2 && a.Item3.SequenceEqual(b.Item3);

        public int GetHashCode((string, ConfigKind, IReadOnlyList<string>) x) => x.Item1.GetHashCode();
    }
}
