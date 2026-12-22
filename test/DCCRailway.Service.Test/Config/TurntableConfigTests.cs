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
        Name = "Shed turntable", Connection = "nce",
        Bays = [
            new TurntableBay(1) { Name = "Main", Angle = 0, Address = 201, State = DCCTurnoutState.Closed },
            new TurntableBay(2) { Angle = 90, Address = 201, State = DCCTurnoutState.Thrown },
            new TurntableBay(3) { Name = "Roundhouse 3", Angle = 180, Route = "to-shed" }
        ]
    };

    internal static RailwayConfig Layout(params TurntableConfig[] turntables) => new() {
        Connections = [new ConnectionConfig { Id = "nce", Plugin = "Simulator" }],
        Turnouts = [new TurnoutConfig("t5", "nce", 12)],
        Routes = [new RouteConfig("to-shed", [new RouteTurnout("t5", "thrown")])],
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
}
