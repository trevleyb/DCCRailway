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
    public void A_train_written_without_stock_or_locos_loads_with_empty_lists() {
        Write(Layout() with { Trains = [] });
        File.WriteAllText(Path.Combine(_folder, "trains.json"), """{ "version": 1, "items": [ { "id": "lite", "locos": [ "gp9" ] }, { "id": "cut", "stock": [ "bx1" ] } ] }""");

        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(loaded.Trains.Select(t => (t.Id, t.Locos.Count, t.Stock.Count)), Is.EqualTo(new[] { ("lite", 1, 0), ("cut", 0, 1) }));
            Assert.That(Errors(loaded), Is.Empty);
            Assert.That(Warnings(loaded), Does.Contain("train 'cut' has no loco"));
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

    // ---- checks

    private static (string, string?, string?) Err(string text, ConfigKind kind, string id) => (text, ApiJson.KindPath(kind), id);

    [Test]
    public void A_stock_length_of_0_is_refused() =>
        Assert.That(Errors(Layout() with { Stock = [Boxcar with { Length = 0 }] }),
            Does.Contain(Err("stock 'bx1': length must be more than 0, got 0", ConfigKind.Stock, "bx1")));

    [Test]
    public void A_blank_stock_type_is_refused() =>
        Assert.That(Errors(Layout() with { Stock = [Boxcar with { Type = " " }] }),
            Does.Contain(Err("stock 'bx1': type must not be blank; leave it out instead", ConfigKind.Stock, "bx1")));

    [Test]
    public void A_stock_tag_listed_twice_is_refused() =>
        Assert.That(Errors(Layout() with { Stock = [Boxcar with { Tags = ["40ft", "40FT"] }] }),
            Does.Contain(Err("stock 'bx1': tag '40ft' listed twice", ConfigKind.Stock, "bx1")));

    [Test]
    public void A_stock_id_used_by_a_loco_is_refused() =>
        Assert.That(Errors(Layout() with { Stock = [new StockConfig("gp9")], Trains = [] }).Select(e => e.Text), Does.Contain("duplicate id 'gp9': a loco has it already"));

    [Test]
    public void A_train_naming_unknown_locos_or_stock_is_refused() {
        var errors = Errors(Layout() with { Trains = [new TrainConfig("t1", ["nope"], ["gone"])] });

        Assert.That(errors, Does.Contain(Err("train 't1': unknown loco 'nope'", ConfigKind.Trains, "t1")));
        Assert.That(errors, Does.Contain(Err("train 't1': unknown stock 'gone'", ConfigKind.Trains, "t1")));
    }

    [Test]
    public void One_listed_twice_in_a_train_is_refused() {
        var errors = Errors(Layout() with { Trains = [new TrainConfig("t1", ["gp9", "gp9"], ["bx1", "bx1"])] });

        Assert.That(errors, Does.Contain(Err("train 't1': loco 'gp9' listed twice", ConfigKind.Trains, "t1")));
        Assert.That(errors, Does.Contain(Err("train 't1': stock 'bx1' listed twice", ConfigKind.Trains, "t1")));
    }

    [Test]
    public void One_in_two_trains_is_refused() {
        var errors = Errors(Layout() with { Trains = [new TrainConfig("t1", ["gp9"], ["bx1"]), new TrainConfig("t2", ["gp9"], ["bx1"])] });

        Assert.That(errors, Does.Contain(Err("loco 'gp9' is in trains 't1' and 't2'", ConfigKind.Trains, "t2")));
        Assert.That(errors, Does.Contain(Err("stock 'bx1' is in trains 't1' and 't2'", ConfigKind.Trains, "t2")));
    }

    [Test]
    public void A_train_with_no_loco_is_a_warning() {
        var c = Layout() with { Trains = [new TrainConfig("t1", [], ["bx1"])] };

        Assert.Multiple(() => {
            Assert.That(Errors(c), Is.Empty);
            Assert.That(Warnings(c), Does.Contain("train 't1' has no loco"));
        });
    }

    [Test]
    public void A_missing_stock_picture_is_a_warning() {
        Write(Layout() with { Stock = [Boxcar with { Image = "images/stock/none.png" }] });

        Assert.That(Warnings(ConfigFolder.Load(_folder)), Does.Contain("stock 'bx1': image 'images/stock/none.png' not found"));
    }

    // ---- references

    [Test]
    public void Renaming_a_loco_rewrites_its_train() {
        var next = ConfigEdits.Apply(Layout(), [new ConfigEdit.Rename(ConfigKind.Locos, "gp9", "gp9-4204")]).Next;

        Assert.That(next.Trains.Single().Locos, Is.EqualTo(new[] { "gp9-4204" }));
    }

    [Test]
    public void Renaming_stock_rewrites_its_train() {
        var next = ConfigEdits.Apply(Layout(), [new ConfigEdit.Rename(ConfigKind.Stock, "bx1", "bx-40123")]).Next;

        Assert.That(next.Trains.Single().Stock, Is.EqualTo(new[] { "bx-40123", "cab1" }));
    }

    [Test]
    public void Removing_a_loco_a_train_uses_leaves_the_train_refused() {
        var next = ConfigEdits.Apply(Layout(), [new ConfigEdit.Remove(ConfigKind.Locos, "gp9")]).Next;

        Assert.That(Errors(next), Does.Contain(Err("train 't1': unknown loco 'gp9'", ConfigKind.Trains, "t1")));
    }
}
