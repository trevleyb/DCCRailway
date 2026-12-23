using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>Turntables (<c>turntables.json</c>): loaded, saved, edited, in the snapshot, checked, and followed on rename.</summary>
[TestFixture]
public class TurntableConfigTests {
    private string _folder = "";

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("dcc-turntables-").FullName;

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    internal static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    internal static readonly TurntableConfig Tt = new("tt") {
        Name = "Shed turntable", Connection = "nce", Steps = 4,
        Bays = [
            new TurntableBay(1) { Name = "Main", Join = "main-road", Address = 201, State = DCCTurnoutState.Closed },
            new TurntableBay(2) { Join = "shed-road", Address = 201, State = DCCTurnoutState.Thrown },
            new TurntableBay(3) { Name = "Roundhouse 3", Join = "shed-road", Route = "to-shed" }
        ]
    };

    internal static RailwayConfig Layout(params TurntableConfig[] turntables) => new() {
        Connections = [new ConnectionConfig { Id = "nce", Plugin = "Simulator" }],
        Turnouts = [new TurnoutConfig("t5", "nce", 12)],
        Routes = [new RouteConfig("to-shed", [new RouteTurnout("t5", "thrown")])],
        Blocks = [new BlockConfig("main-road", []), new BlockConfig("shed-road", [])],
        Turntables = turntables.Length > 0 ? turntables : [Tt],
    };

    private void Write(RailwayConfig c) {
        foreach (var (name, content) in ConfigFolder.Serialise(c)) {
            var path = Path.Combine(_folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }

    private static string Json(object o) => JsonSerializer.Serialize(o, ApiJson.Options);

    [Test]
    public void A_folder_with_turntables_loads_them() {
        Write(Layout());

        var loaded = ConfigFolder.Load(_folder);

        Assert.That(loaded.Turntables.Select(Json), Is.EqualTo(new[] { Json(Tt) }));
    }

    [Test]
    public void Saving_writes_them_back() {
        var files = ConfigFolder.Serialise(Layout()).ToDictionary(f => f.Key, f => f.Value);

        Assert.Multiple(() => {
            Assert.That(files, Does.ContainKey("turntables.json"));
            Assert.That(files["turntables.json"], Does.Contain("\"route\": \"to-shed\""));
            Assert.That(files["turntables.json"], Does.Contain("\"state\": \"thrown\"").IgnoreCase);
        });
    }

    [Test]
    public void A_layout_without_a_turntables_file_loads_with_none() {
        Write(Layout() with { Turntables = [] });
        File.Delete(Path.Combine(_folder, "turntables.json"));

        Assert.That(ConfigFolder.Load(_folder).Turntables, Is.Empty);
    }

    [Test]
    public void An_add_edit_adds_a_turntable() {
        var outcome = ConfigEdits.Apply(Layout(), [
            new ConfigEdit.Add(ConfigKind.Turntables, JsonSerializer.SerializeToElement(new TurntableConfig("tt2") { Connection = "nce" }, ApiJson.Options))
        ]);

        Assert.Multiple(() => {
            Assert.That(outcome.Next.Turntables.Select(s => s.Id), Is.EqualTo(new[] { "tt", "tt2" }));
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] { ConfigKind.Turntables }));
        });
    }

    [Test]
    public async Task The_snapshot_lists_them_with_no_position() {
        Write(Layout());
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);

        var snapshot = RailwaySnapshots.Of(store);

        Assert.Multiple(() => {
            Assert.That(snapshot.Config.Turntables!.Select(t => t.Id), Is.EqualTo(new[] { "tt" }));
            Assert.That(snapshot.Turntables, Is.EqualTo(new[] { new TurntableSnapshot("tt", null) }));
        });
    }

    [Test]
    public void The_kind_names() {
        Assert.Multiple(() => {
            Assert.That(ApiJson.KindPath(ConfigKind.Turntables), Is.EqualTo("turntables"));
            Assert.That(ConfigKinds.FileName(ConfigKind.Turntables), Is.EqualTo("turntables.json"));
        });
    }

    // ---- Task 2: checked, and followed on rename ---------------------------------------------------------------------------

    private static ConfigValidation Check(RailwayConfig c) {
        var plugins = Plugins();
        plugins.Register(typeof(DCCRailway.Service.Test.Rules.LampFakeFactory));
        return ConfigValidator.Check(c, plugins);
    }

    private static string[] Errors(params TurntableBay[] bays) => Errors(Tt with { Bays = bays });

    private static string[] Errors(TurntableConfig tt) => Check(Layout(tt)).ErrorItems.Select(e => e.Text).Where(t => t.StartsWith("turntable")).ToArray();

    private static string[] Warnings(TurntableConfig tt) => Check(Layout(tt)).Warnings.Where(t => t.StartsWith("turntable")).ToArray();

    [Test]
    public void The_demo_turntable_is_clean() => Assert.That((Errors(Tt), Warnings(Tt)), Is.EqualTo((Array.Empty<string>(), Array.Empty<string>())));

    [Test]
    public void An_unknown_connection_is_an_error() =>
        Assert.That(Errors(Tt with { Connection = "x" }), Is.EqualTo(new[] { "turntable 'tt': unknown connection 'x'" }));

    [Test]
    public void A_connection_that_cannot_set_accessories_is_an_error() {
        var c = Layout() with { Connections = [new ConnectionConfig { Id = "nce", Plugin = "Simulator" }, new ConnectionConfig { Id = "lamps", Plugin = "LampFake" }] };
        c = c with { Turntables = [Tt with { Connection = "lamps" }] };
        Assert.That(Check(c).ErrorItems.Select(e => e.Text).Where(t => t.StartsWith("turntable")),
            Is.EqualTo(new[] { "turntable 'tt': connection 'lamps' cannot set accessories" }));
    }

    [Test]
    public void Bay_numbers_start_at_1() =>
        Assert.That(Errors(new TurntableBay(0) { Address = 5 }), Is.EqualTo(new[] { "turntable 'tt': bay numbers start at 1, got 0" }));

    [Test]
    public void A_bay_listed_twice_is_an_error() =>
        Assert.That(Errors(new TurntableBay(3) { Address = 5 }, new TurntableBay(3) { Address = 6 }),
            Is.EqualTo(new[] { "turntable 'tt': bay 3 listed twice" }));

    [Test]
    public void Steps_must_be_2_to_72() => Assert.Multiple(() => {
        Assert.That(Errors(Tt with { Steps = 1, Bays = [] }), Is.EqualTo(new[] { "turntable 'tt': steps must be 2 to 72, got 1" }));
        Assert.That(Errors(Tt with { Steps = 73, Bays = [] }), Is.EqualTo(new[] { "turntable 'tt': steps must be 2 to 72, got 73" }));
    });

    [Test]
    public void Both_ends_need_an_even_number_of_steps() {
        Assert.That(Errors(Tt with { Steps = 5 }), Is.EqualTo(new[] { "turntable 'tt': both ends need an even number of steps, got 5" }));
        Assert.That(Errors(Tt with { Steps = 5, BothEnds = false }), Is.Empty);
    }

    [Test]
    public void A_bay_beyond_the_steps_is_refused() =>
        Assert.That(Errors(Tt with { Steps = 2 }), Is.EqualTo(new[] { "turntable 'tt': bay 3 is beyond its 2 steps" }));

    [Test]
    public void Joins_must_be_blocks_and_unjoined_steps_are_warned() {
        Assert.That(Errors(new TurntableBay(3) { Join = "nowhere", Address = 5 }), Is.EqualTo(new[] { "turntable 'tt': bay 3 joins unknown block 'nowhere'" }));
        Assert.That(Warnings(Tt with { Bays = [new TurntableBay(2) { Name = "Ash pit", Address = 5 }, new TurntableBay(3) { Address = 6 }] }),
            Is.EqualTo(new[] { "turntable 'tt': step 2 (Ash pit) has a track but joins nothing on the plan", "turntable 'tt': step 3 has a track but joins nothing on the plan" }));
    }

    [TestCase(true)]
    [TestCase(false)]
    public void A_bay_sends_an_address_or_a_route(bool both) =>
        Assert.That(Errors(new TurntableBay(3) { Address = both ? 5 : null, Route = both ? "to-shed" : null }),
            Is.EqualTo(new[] { "turntable 'tt': bay 3 needs an address or a route, not both" }));

    [Test]
    public void An_address_is_1_to_2044() =>
        Assert.That(Errors(new TurntableBay(3) { Address = 0 }), Is.EqualTo(new[] { "turntable 'tt': bay 3 address must be 1 to 2044, got 0" }));

    [Test]
    public void An_unknown_route_is_an_error() =>
        Assert.That(Errors(new TurntableBay(3) { Route = "r" }), Is.EqualTo(new[] { "turntable 'tt': bay 3: unknown route 'r'" }));

    [Test]
    public void An_address_needs_the_turntables_connection() =>
        Assert.That(Errors(Tt with { Connection = null, Bays = [new TurntableBay(3) { Address = 5 }] }),
            Is.EqualTo(new[] { "turntable 'tt': bay 3 has an address but the turntable has no connection" }));

    [Test]
    public void No_bays_is_a_warning() => Assert.That(Warnings(Tt with { Bays = [] }), Is.EqualTo(new[] { "turntable 'tt' has no bays" }));

    [Test]
    public void A_turnouts_address_is_a_warning() =>
        Assert.That(Warnings(Tt with { Bays = [new TurntableBay(3) { Join = "shed-road", Address = 12 }] }), Is.EqualTo(new[] { "turntable 'tt': bay 3 uses turnout 't5''s address 12" }));

    [Test]
    public void Two_bays_sending_the_same_is_a_warning() =>
        Assert.That(Warnings(Tt with { Bays = [new TurntableBay(2) { Join = "shed-road", Address = 7 }, new TurntableBay(4) { Join = "shed-road", Address = 7 }] }),
            Is.EqualTo(new[] { "turntable 'tt': bays 2 and 4 send the same command; when it is seen from elsewhere, the wheel shows bay 2" }));

    [Test]
    public void Renaming_a_block_rewrites_the_steps_that_join_it() {
        var outcome = ConfigEdits.Apply(Layout(), [new ConfigEdit.Rename(ConfigKind.Blocks, "shed-road", "roundhouse")]);

        Assert.That(outcome.Next.Turntables.Single().Bays.Select(b => b.Join), Is.EqualTo(new[] { "main-road", "roundhouse", "roundhouse" }));
    }

    [Test]
    public void Renaming_a_route_rewrites_its_bay() {
        var outcome = ConfigEdits.Apply(Layout(), [new ConfigEdit.Rename(ConfigKind.Routes, "to-shed", "shed")]);

        Assert.That(outcome.Next.Turntables.Single().Bays.Single(b => b.Number == 3).Route, Is.EqualTo("shed"));
        Assert.That(outcome.ChangedKinds, Does.Contain(ConfigKind.Turntables));
    }

    [Test]
    public async Task Removing_a_route_a_bay_uses_is_refused() {
        Write(Layout());
        await using var store = await ConfigStore.OpenAsync(_folder, Plugins(), Logger.None);

        var removed = await store.EditAsync([new ConfigEdit.Remove(ConfigKind.Routes, "to-shed")], CancellationToken.None);

        Assert.That(removed.Applied, Is.False);
        Assert.That(removed.ErrorItems.Select(e => (e.Text, e.Kind, e.Id)),
            Does.Contain(("turntable 'tt': bay 3: unknown route 'to-shed'", (string?)"turntables", (string?)"tt")));
    }

    [Test]
    public void Renaming_the_connection_rewrites_the_turntable() {
        var outcome = ConfigEdits.Apply(Layout(), [new ConfigEdit.Rename(ConfigKind.Connections, "nce", "cab")]);

        Assert.That(outcome.Next.Turntables.Single().Connection, Is.EqualTo("cab"));
    }
}
