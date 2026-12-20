using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>Rolling stock (<c>stock.json</c>) and trains (<c>trains.json</c>): loaded, saved, edited, checked and followed on rename.</summary>
[TestFixture]
public class StockAndTrainsTests {
    private string _folder = "";

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("dcc-stock-trains-").FullName;

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static readonly StockConfig Boxcar = new("bx1") { Name = "Boxcar", Type = "boxcar", Road = "UP", RoadNumber = "40123", Length = 120, Tags = ["40ft"] };

    private static RailwayConfig Layout() => new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Locos = [new LocoConfig("gp9", 9, "sim"), new LocoConfig("sw1", 10, "sim")],
        Stock = [Boxcar, new StockConfig("cab1") { Type = "caboose" }],
        Trains = [new TrainConfig("t1", ["gp9"], ["bx1", "cab1"]) { Name = "Local" }],
    };

    private void Write(RailwayConfig c) {
        foreach (var (name, content) in ConfigFolder.Serialise(c)) {
            var path = Path.Combine(_folder, name);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
    }

    private static IEnumerable<(string Text, string? Kind, string? Id)> Errors(RailwayConfig c) =>
        ConfigValidator.Check(c, Plugins()).ErrorItems.Select(e => (e.Text, e.Kind, e.Id));

    private static IReadOnlyList<string> Warnings(RailwayConfig c) => ConfigValidator.Check(c, Plugins()).Warnings;

    [Test]
    public void A_folder_with_stock_and_trains_loads_them() {
        Write(Layout());

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.Stock, Is.EqualTo(Layout().Stock).Using<StockConfig>((a, b) => JsonSerializer.Serialize(a, ApiJson.Options) == JsonSerializer.Serialize(b, ApiJson.Options)));
            Assert.That(loaded.Trains.Single().Locos, Is.EqualTo(new[] { "gp9" }));
            Assert.That(loaded.Trains.Single().Stock, Is.EqualTo(new[] { "bx1", "cab1" }));
            Assert.That(loaded.Trains.Single().Name, Is.EqualTo("Local"));
            Assert.That(File.ReadAllText(Path.Combine(_folder, "stock.json")), Does.Contain("\"number\": \"40123\""));
            Assert.That(Errors(loaded), Is.Empty);
        });
    }

    [Test]
    public void A_folder_without_them_loads_empty_lists() {
        Write(Layout() with { Stock = [], Trains = [] });
        File.Delete(Path.Combine(_folder, "stock.json"));
        File.Delete(Path.Combine(_folder, "trains.json"));

        var loaded = ConfigFolder.Load(_folder);

        Assert.That((loaded.Stock.Count, loaded.Trains.Count), Is.EqualTo((0, 0)));
    }

    [Test]
    public void An_add_edit_adds_stock_and_a_train() {
        var c = Layout();
        var outcome = ConfigEdits.Apply(c, [
            new ConfigEdit.Add(ConfigKind.Stock, JsonSerializer.SerializeToElement(new StockConfig("hp1") { Type = "hopper" }, ApiJson.Options)),
            new ConfigEdit.Add(ConfigKind.Trains, JsonSerializer.SerializeToElement(new TrainConfig("t2", ["sw1"], ["hp1"]), ApiJson.Options))
        ]);

        Assert.Multiple(() => {
            Assert.That(outcome.Next.Stock.Select(s => s.Id), Is.EqualTo(new[] { "bx1", "cab1", "hp1" }));
            Assert.That(outcome.Next.Trains.Select(t => t.Id), Is.EqualTo(new[] { "t1", "t2" }));
            Assert.That(outcome.ChangedKinds, Is.EquivalentTo(new[] { ConfigKind.Stock, ConfigKind.Trains }));
        });
    }

    [Test]
    public void Kind_names_are_stock_and_trains() {
        Assert.Multiple(() => {
            Assert.That((ApiJson.KindPath(ConfigKind.Stock), ApiJson.KindPath(ConfigKind.Trains)), Is.EqualTo(("stock", "trains")));
            Assert.That((ConfigKinds.FileName(ConfigKind.Stock), ConfigKinds.FileName(ConfigKind.Trains)), Is.EqualTo(("stock.json", "trains.json")));
        });
    }
}
