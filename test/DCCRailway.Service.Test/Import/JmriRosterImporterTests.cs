using System.Text;
using System.Text.Json;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Import;
using Serilog.Core;

namespace DCCRailway.Service.Test.Import;

/// <summary><see cref="JmriRosterImporter"/> over a JMRI 5 <c>roster.xml</c>: locos, their functions and groups, and what is left out.</summary>
[TestFixture]
public class JmriRosterImporterTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(10);

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    private static RailwayConfig Demo() => ConfigLoader.Load(Sample("layout-demo"));

    private static ImportProposal Propose(RailwayConfig? config = null) {
        using var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "jmri-roster.xml"));
        return new JmriRosterImporter().Propose(file, config ?? Demo(), null);
    }

    private static ImportProposal Propose(string text) =>
        new JmriRosterImporter().Propose(new MemoryStream(Encoding.UTF8.GetBytes(text)), Demo(), null);

    private static T Item<T>(ImportProposal proposal, string id) =>
        proposal.Items.Single(i => i.Id == id).Item.Deserialize<T>(ApiJson.Options)!;

    private static JsonElement Json<T>(T value) => JsonSerializer.SerializeToElement(value, ApiJson.Options);

    private string _folder = "";

    [SetUp]
    public void CopyDemo() {
        _folder = Path.Combine(Path.GetTempPath(), $"dcc-roster-{Guid.NewGuid():N}");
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

    [Test]
    public void A_loco_takes_its_address_road_owner_functions_and_groups() {
        var l = Item<LocoConfig>(Propose(), "CN3000");
        Assert.That((l.Address, l.Long, l.Road, l.RoadNumber, l.Owner, l.Connection),
            Is.EqualTo((3000, true, "Canadian National", "3000", "A. Modeller", (string?)null)));
        Assert.That(l.Functions!.Select(f => (f.Number, f.Label, f.Momentary)), Is.EqualTo(new[] { (0, "Light", false), (1, "Bell", false), (2, "Horn", true) }));
        Assert.That(l.Tags, Is.EqualTo(new[] { "Canadian National", "Locos" }));
        Assert.That(l.Note, Is.EqualTo("ScaleTrains GE Tier 4 GEVO"));
        Assert.That(Propose().Format, Is.EqualTo("jmri-roster"));
    }

    [Test]
    public void A_short_address_stays_short_and_a_comment_is_the_note() =>
        Assert.That(Item<LocoConfig>(Propose(), "Yard Goat") is { Address: 7, Long: false, Note: "Shunts the coal road" });

    [Test]
    public void A_long_address_below_128_stays_long() => Assert.That(Item<LocoConfig>(Propose(), "D&RGW 39") is { Address: 39, Long: true });

    [Test]
    public void Functions_the_checker_would_refuse_are_left_out_and_said() {
        Assert.That(Item<LocoConfig>(Propose(), "Yard Goat").Functions!.Select(f => f.Number), Is.EqualTo(new[] { 0 }));
        Assert.That(Propose().Notices.Where(n => n.Ids.SequenceEqual(["Yard Goat"])).Select(n => n.Text), Is.EqualTo(new[] {
            "loco 'Yard Goat': function 3 left out: its label 'light' is already function 0",
            "loco 'Yard Goat': function 4 left out: its label '8' is a number",
            "loco 'Yard Goat': function 31 left out: functions go up to 28"
        }));
        Assert.That(Propose().Notices.All(n => n.Kind == ConfigKind.Locos));
    }

    [Test]
    public void A_picture_is_not_imported_and_says_so() =>
        Assert.That(Propose().Notices.Single(n => n.Ids.SequenceEqual(["D&RGW 39"])).Text,
            Is.EqualTo("loco 'D&RGW 39': its picture was not imported; add it on the loco's page"));

    [Test]
    public void A_loco_with_address_0_is_imported_but_said_to_be_undrivable() { // 2026-12-26: kept, not skipped
        var proposal = Propose();
        Assert.That(proposal.Skipped, Is.Empty);
        Assert.That(proposal.Items.Select(i => i.Id), Is.EqualTo(new[] { "CN3000", "Yard Goat", "D&RGW 39", "Broken" }));
        Assert.That(proposal.Notices.Select(n => n.Text), Does.Contain("loco 'Broken': has no DCC address (0): imported, but it cannot be driven until it has one"));
    }

    [Test]
    public async Task Every_proposed_loco_applied_to_the_demo_layout_passes_the_checker() {
        await using var store = await OpenDemoAsync();
        var result = await ApplyAsync(store, Propose(store.Config).Items);
        Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
        Assert.That(store.Config.Locos.Select(l => l.Id), Is.SupersetOf(new[] { "CN3000", "Yard Goat", "D&RGW 39" }));
    }

    [Test]
    public async Task A_re_import_keeps_function_icons_the_user_chose() {
        await using var store = await OpenDemoAsync();
        Assert.That((await ApplyAsync(store, Propose(store.Config).Items)).Applied);
        var cn = store.Config.Locos.Single(l => l.Id == "CN3000");
        var edited = cn with { Road = "CN", Functions = [.. cn.Functions!.Select(f => f.Number == 2 ? f with { Icon = "horn" } : f)] };
        var edit = await store.EditAsync([new ConfigEdit.Update(ConfigKind.Locos, "CN3000", Json(edited))], CancellationToken.None).WaitAsync(Wait);
        Assert.That(edit.Applied, string.Join("; ", edit.Errors));

        var again = Propose(store.Config);
        var item = again.Items.Single();
        Assert.That((item.Id, item.Change), Is.EqualTo(("CN3000", ImportChange.Changed)));
        var l = item.Item.Deserialize<LocoConfig>(ApiJson.Options)!;
        Assert.That(l.Road, Is.EqualTo("Canadian National"));
        Assert.That(l.Functions!.Single(f => f.Number == 2).Icon, Is.EqualTo("horn"));
        Assert.That(again.Unchanged, Is.EqualTo(3));
    }

    [TestCase("<foo/>")]
    [TestCase("not xml")]
    [TestCase("")]
    [TestCase("<?xml version=\"1.0\"?><!DOCTYPE r [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><roster-config><roster><locomotive id=\"&x;\" dccAddress=\"3\"/></roster></roster-config>")]
    public void Anything_else_is_not_a_jmri_roster(string text) =>
        Assert.That(() => Propose(text), Throws.TypeOf<ImportFormatException>().With.Message.StartsWith("not a JMRI roster"));

    [Test]
    public void An_old_roster_with_a_doctype_still_reads() {
        const string old = """
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE roster-config SYSTEM "roster-config-2-9-6.dtd">
            <roster-config><roster><locomotive id="Old 5" dccAddress="5"/></roster></roster-config>
            """;
        Assert.That(Item<LocoConfig>(Propose(old), "Old 5").Address, Is.EqualTo(5));
    }

    [Test]
    public void Locos_use_the_connection_asked_for_unless_the_layout_has_a_default() {
        using (var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "jmri-roster.xml"))) {
            var p = new JmriRosterImporter().Propose(file, Demo(), "simB");
            Assert.That(Item<LocoConfig>(p, "CN3000").Connection, Is.EqualTo("simB"));
        }
        using (var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "jmri-roster.xml"))) {
            var p = new JmriRosterImporter().Propose(file, Demo() with { DefaultThrottleConnection = "sim" }, "simB");
            Assert.That(Item<LocoConfig>(p, "CN3000").Connection, Is.Null, "the default throttle connection drives it");
        }
        using (var file = File.OpenRead(Path.Combine(AppContext.BaseDirectory, "fixtures", "jmri-roster.xml"))) {
            var demo = Demo();
            var p = new JmriRosterImporter().Propose(file, demo with { Connections = [demo.Connections[0]] }, null);
            Assert.That(Item<LocoConfig>(p, "CN3000").Connection, Is.EqualTo("sim"), "the only connection");
        }
    }

    [Test]
    public async Task A_re_import_keeps_functions_and_tags_the_user_added() {
        await using var store = await OpenDemoAsync();
        Assert.That((await ApplyAsync(store, Propose(store.Config).Items)).Applied);
        var cn = store.Config.Locos.Single(l => l.Id == "CN3000");
        var dr = store.Config.Locos.Single(l => l.Id == "D&RGW 39");
        var edits = new ConfigEdit[] {
            new ConfigEdit.Update(ConfigKind.Locos, "CN3000", Json(cn with {
                Functions = [.. cn.Functions!.Select(f => f.Number == 2 ? f with { Momentary = false } : f), new LocoFunction(5, "Dynamic brake")],
                Tags = [.. cn.Tags!, "Favourites"] })),
            new ConfigEdit.Update(ConfigKind.Locos, "D&RGW 39", Json(dr with { Functions = [new LocoFunction(0, "Headlight")], Tags = ["Narrow gauge"] }))
        };
        var edit = await store.EditAsync(edits, CancellationToken.None).WaitAsync(Wait);
        Assert.That(edit.Applied, string.Join("; ", edit.Errors));

        var again = Propose(store.Config);
        Assert.That(again.Items, Is.Empty, "nothing the roster says differs from what the user kept");
        Assert.That(again.Unchanged, Is.EqualTo(4));
    }
}
