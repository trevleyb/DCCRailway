using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Import;
using Serilog.Core;

namespace DCCRailway.Service.Test.Import;

/// <summary><see cref="JmriPanelImporter"/> over Trevor's JMRI 5.11 <c>panel.xml</c>: accessories, blocks, routes and what is left out.</summary>
[TestFixture]
public class JmriPanelImporterTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    private static string Fixture(string name) => Path.Combine(AppContext.BaseDirectory, "fixtures", name);

    private static RailwayConfig Demo() => ConfigLoader.Load(Sample("layout-demo"));

    private static ImportProposal Propose(RailwayConfig? config = null) {
        using var file = File.OpenRead(Fixture("jmri-panel.xml"));
        return new JmriPanelImporter().Propose(file, config ?? Demo(), "sim");
    }

    private static ImportProposal Propose(string text) =>
        new JmriPanelImporter().Propose(new MemoryStream(Encoding.UTF8.GetBytes(text)), Demo(), "sim");

    private static T Item<T>(ImportProposal proposal, string id) =>
        proposal.Items.Single(i => i.Id == id).Item.Deserialize<T>(ApiJson.Options)!;

    private static XElement FixtureXml() => XDocument.Load(Fixture("jmri-panel.xml")).Root!;

    private string _folder = "";

    [SetUp]
    public void CopyDemo() {
        _folder = Path.Combine(Path.GetTempPath(), $"dcc-jmri-panel-{Guid.NewGuid():N}");
        CopyFolder(Sample("layout-demo"), _folder);
    }

    [TearDown]
    public void RemoveDemo() {
        try { Directory.Delete(_folder, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    private async Task<ConfigStore> OpenDemoAsync() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(SimulatorFactory));
        return await ConfigStore.OpenAsync(_folder, registry, Logger.None).WaitAsync(Wait);
    }

    private static Task<EditResult> ApplyAsync(ConfigStore store, IEnumerable<ImportItem> items) =>
        store.EditAsync([.. items.Select(i => i.Edit().ToEdit())], CancellationToken.None).WaitAsync(Wait);

    private static int New(ImportProposal p, ConfigKind kind) => p.Items.Count(i => i.Kind == kind && i.Change == ImportChange.New);

    [Test]
    public void The_fixture_proposes_its_accessories_blocks_and_routes() {
        var p = Propose();
        Assert.Multiple(() => {
            Assert.That(New(p, ConfigKind.Turnouts), Is.EqualTo(93));
            Assert.That(New(p, ConfigKind.Sensors), Is.EqualTo(42));
            Assert.That(New(p, ConfigKind.Lights), Is.EqualTo(1));
            Assert.That(New(p, ConfigKind.Blocks), Is.EqualTo(64));
            Assert.That(New(p, ConfigKind.Routes), Is.EqualTo(16));
            Assert.That(p.Skipped.Count(s => s.Kind == ConfigKind.Sensors && s.Reason == DccPanelImporter.InternalReason), Is.EqualTo(16));
            Assert.That(p.Skipped.Count(s => s.Kind == ConfigKind.Signals), Is.EqualTo(93));
            Assert.That(p.Format, Is.EqualTo("jmri-panel"));
        });
    }

    [Test]
    public void An_nce_sensor_becomes_its_aiu_pin() =>
        Assert.That(Item<SensorConfig>(Propose(), "NS736"), Is.EqualTo(new SensorConfig("NS736", "sim", null, "47:1") { Name = "47:1-Helix to Staging East" }));

    [Test]
    public void A_turnout_takes_its_area_and_name() {
        var t = Item<TurnoutConfig>(Propose(), "NT110");
        Assert.That((t.Address, t.Area, t.Name, t.Startup, t.Connection), Is.EqualTo((110, "Shorthills", "Horseshoe Canyon Crossover", "none", "sim")));
    }

    [Test]
    public void A_block_keeps_its_detector_by_name() =>
        Assert.That(Item<BlockConfig>(Propose(), "IBB01").Sensors, Is.EqualTo(new[] { "NS736" }));

    [Test]
    public void A_route_names_its_turnouts_by_system_name() {
        var byUser = FixtureXml().Element("turnouts")!.Elements("turnout")
            .ToDictionary(t => t.Element("userName")!.Value.Trim(), t => t.Element("systemName")!.Value);
        var expected = new[] { "Shorthills: (110) Horseshoe Canyon Crossover", "Shorthills: (111) Staging Right", "Shorthills: (112) Chelsea Yard Switching Lead" }
            .Select(u => new RouteTurnout(byUser[u], "thrown")).ToList();
        var route = Item<RouteConfig>(Propose(), "IO:AUTO:0001");
        Assert.That(route.Name, Is.EqualTo("R2"));
        Assert.That(route.Turnouts, Is.EqualTo(expected));
        Assert.That(expected.Select(t => t.Turnout), Is.EqualTo(new[] { "NT110", "NT111", "NT112" }));
    }

    [Test]
    public void Routes_that_use_sensors_say_so() {
        var n = FixtureXml().Element("routes")!.Elements("route").Count(r => r.Elements("routeOutputSensor").Any() || r.Elements("routeSensor").Any());
        Assert.That(n, Is.GreaterThan(0));
        Assert.That(Propose().Notices.Count(x => x.Text.StartsWith($"{n} routes also set or are set by sensors", StringComparison.Ordinal)), Is.EqualTo(1));
    }

    [Test]
    public void Yard_signal_turnouts_get_the_lamps_notice() =>
        Assert.That(Propose().Notices.Select(n => n.Text), Does.Contain("24 turnouts named Yard Signal look like signal lamps"));

    [Test]
    public async Task Every_proposed_item_applied_to_the_demo_layout_passes_the_checker() {
        await using var store = await OpenDemoAsync();
        var result = await ApplyAsync(store, Propose(store.Config).Items);
        Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
    }

    [Test]
    public async Task After_the_DCCPanelController_import_nothing_is_new_twice() {
        await using var store = await OpenDemoAsync();
        ImportProposal dcc;
        using (var file = File.OpenRead(Fixture("ChelseaAndBalmain.json"))) dcc = new DccPanelImporter().Propose(file, store.Config, "sim");
        var applied = await ApplyAsync(store, dcc.Items);
        Assert.That(applied.Applied, Is.True, string.Join("; ", applied.Errors));

        var again = Propose(store.Config);
        var kinds = new[] { ConfigKind.Turnouts, ConfigKind.Sensors, ConfigKind.Lights, ConfigKind.Blocks };
        Assert.That(again.Items.Where(i => kinds.Contains(i.Kind) && i.Change == ImportChange.New).Select(i => i.Id), Is.Empty);
    }

    [Test]
    public void Another_systems_names_give_plain_addresses() {
        var p = Propose("<layout-config><turnouts><turnout><systemName>LT12</systemName></turnout></turnouts>" +
                        "<sensors><sensor><systemName>LS7</systemName></sensor></sensors></layout-config>");
        Assert.That(Item<TurnoutConfig>(p, "LT12").Address, Is.EqualTo(12));
        var s = Item<SensorConfig>(p, "LS7");
        Assert.That((s.Number, s.Aiu), Is.EqualTo(((int?)7, (string?)null)));
    }

    [Test]
    public void A_route_keeps_only_turnouts_it_can_name() {
        var p = Propose("<layout-config><turnouts><turnout><systemName>NT1</systemName></turnout></turnouts><routes>" +
                        "<route><systemName>RA</systemName><routeOutputTurnout systemName=\"NT1\" state=\"CLOSED\"/><routeOutputTurnout systemName=\"Nowhere\" state=\"THROWN\"/></route>" +
                        "<route><systemName>RB</systemName><routeOutputTurnout systemName=\"Nowhere\" state=\"THROWN\"/></route></routes></layout-config>");
        Assert.That(Item<RouteConfig>(p, "RA").Turnouts, Is.EqualTo(new[] { new RouteTurnout("NT1", "normal") }));
        Assert.That(p.Notices.Any(n => n.Kind == ConfigKind.Routes && n.Ids.Contains("RA")), Is.True);
        Assert.That(p.Skipped.Single(s => s.Id == "RB").Reason, Is.EqualTo("none of its turnouts could be imported"));
    }

    [TestCase("")]
    [TestCase("<roster-config/>")]
    [TestCase("{}")]
    public void Anything_else_is_not_a_jmri_panel_file(string text) =>
        Assert.That(() => Propose(text), Throws.TypeOf<ImportFormatException>().With.Message.StartsWith("not a JMRI panel file"));

    // ---- deferred minors of the 7C review

    [Test] // two New items with one id failed the whole batch
    public void An_item_the_file_lists_twice_is_proposed_once_and_the_second_skipped() {
        var p = Propose("<layout-config><turnouts><turnout><systemName>NT5</systemName><userName>first</userName></turnout>" +
                        "<turnout><systemName>NT5</systemName><userName>second</userName></turnout></turnouts></layout-config>");

        Assert.That(p.Items.Count(i => i.Id == "NT5"), Is.EqualTo(1));
        Assert.That(p.Skipped.Single(s => s.Id == "NT5").Reason, Is.EqualTo(JmriPanelImporter.ListedTwiceReason));
    }

    [Test]
    public void A_file_mixing_hardware_systems_says_so() {
        var p = Propose("<layout-config><turnouts><turnout><systemName>NT12</systemName></turnout><turnout><systemName>LT12</systemName></turnout></turnouts></layout-config>");

        Assert.That(p.Notices.Select(n => n.Text), Does.Contain(
            "the file uses more than one hardware system (L, N): all are put on the one connection chosen, where their addresses can clash"));
    }

    [Test]
    public void A_turnouts_feedback_sensor_not_imported_is_said() {
        var p = Propose("<layout-config><turnouts><turnout feedback=\"ONESENSOR\" sensor1=\"IS9\"><systemName>NT1</systemName></turnout></turnouts>" +
                        "<sensors><sensor><systemName>IS9</systemName></sensor></sensors></layout-config>");

        Assert.That(p.Notices.Any(n => n.Text == "1 turnouts lose their feedback sensor, which is not imported: set it on Accessories" && n.Ids.Contains("NT1")), Is.True);
    }
}
