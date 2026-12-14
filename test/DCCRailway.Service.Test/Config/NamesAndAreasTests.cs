using System.Text.Json;
using System.Text.Json.Nodes;
using DCCRailway.Cli;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;
using Spectre.Console.Testing;

namespace DCCRailway.Service.Test.Config;

/// <summary>
/// The optional <c>name</c> and <c>area</c> on turnouts, lights, sensors, blocks and signals, and <c>area</c>, <c>group</c>,
/// <c>from</c> and <c>to</c> on routes: kept by every load and save, refused when blank, and never affecting the railway.
/// </summary>
[TestFixture]
public class NamesAndAreasTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);
    private static readonly ConfigKind[] Kinds = [ConfigKind.Turnouts, ConfigKind.Lights, ConfigKind.Sensors, ConfigKind.Blocks, ConfigKind.Signals, ConfigKind.Routes];
    private string _folder = "";

    private static string FixturePath => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json");

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    [SetUp]
    public void SetUp() {
        _folder = Directory.CreateTempSubdirectory("dcc-names-areas-").FullName;
        var abcd = ConfigLoader.Load(FixturePath);
        foreach (var (name, content) in ConfigFolder.Serialise(abcd)) File.WriteAllText(PathOf(name), content);
        Directory.CreateDirectory(PathOf("rules"));
        foreach (var book in abcd.RuleBooks) File.Copy(Path.GetFullPath(book, abcd.BaseDirectory), PathOf($"rules/{Path.GetFileName(book)}"));
    }

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private string PathOf(string file) => Path.Combine(_folder, file);

    private Task<ConfigStore> Open() => ConfigStore.OpenAsync(_folder, Plugins(), Logger.None, new CountingTimeProvider()).WaitAsync(Wait);

    private static void Applied(EditResult r) => Assert.That(r.Applied, Is.True, string.Join("; ", r.Errors));

    /// <summary>The sample item of <paramref name="kind"/> with a name and an area (a route: an area, group, from and to).</summary>
    private static JsonObject Named(ConfigKind kind) {
        var item = NoteSamples.Item(kind);
        if (kind != ConfigKind.Routes) item["name"] = "Track 3 West";
        item["area"] = "Chelsea Yard";
        if (kind == ConfigKind.Routes) {
            item["group"] = "Chelsea Yard ladder";
            item["from"] = "Main";
            item["to"] = "Track 3";
        }
        return item;
    }

    private static (string? Name, string? Area) NameArea(RailwayConfig c, ConfigKind kind) {
        var id = NoteSamples.Id(kind);
        return kind switch {
            ConfigKind.Turnouts => (c.Turnouts.Single(x => x.Id == id).Name, c.Turnouts.Single(x => x.Id == id).Area),
            ConfigKind.Lights   => (c.Lights.Single(x => x.Id == id).Name, c.Lights.Single(x => x.Id == id).Area),
            ConfigKind.Sensors  => (c.Sensors.Single(x => x.Id == id).Name, c.Sensors.Single(x => x.Id == id).Area),
            ConfigKind.Blocks   => (c.Blocks.Single(x => x.Id == id).Name, c.Blocks.Single(x => x.Id == id).Area),
            ConfigKind.Signals  => (c.Signals.Single(x => x.Id == id).Name, c.Signals.Single(x => x.Id == id).Area),
            _                   => (null, c.Routes.Single(x => x.Id == id).Area)
        };
    }

    private static void AssertAll(RailwayConfig c, string when) {
        Assert.Multiple(() => {
            foreach (var kind in Kinds) {
                var (name, area) = NameArea(c, kind);
                if (kind != ConfigKind.Routes) Assert.That(name, Is.EqualTo("Track 3 West"), $"{kind} name, {when}");
                Assert.That(area, Is.EqualTo("Chelsea Yard"), $"{kind} area, {when}");
            }
            var route = c.Routes.Single(r => r.Id == NoteSamples.Id(ConfigKind.Routes));
            Assert.That((route.Group, route.From, route.To), Is.EqualTo(("Chelsea Yard ladder", "Main", "Track 3")), $"route group, from, to, {when}");
        });
    }

    [Test]
    public async Task Names_and_areas_round_trip_through_a_folder() {
        await using var store = await Open();
        Applied(await store.EditAsync(Kinds.Select(k => (ConfigEdit)new ConfigEdit.Add(k, NoteSamples.Element(Named(k)))).ToList(),
            CancellationToken.None).WaitAsync(Wait));
        Applied(await store.SaveAllAsync(CancellationToken.None).WaitAsync(Wait));
        AssertAll(store.Config, "running");

        var loaded = ConfigFolder.Load(_folder);
        AssertAll(loaded, "loaded");

        var copy = Directory.CreateTempSubdirectory("dcc-names-areas-copy-").FullName;
        try {
            foreach (var (name, content) in ConfigFolder.Serialise(loaded)) File.WriteAllText(Path.Combine(copy, name), content);
            AssertAll(ConfigFolder.Load(copy), "saved to a new folder and loaded again");
            Assert.That(File.ReadAllText(Path.Combine(copy, "turnouts.json")), Does.Contain("\"area\": \"Chelsea Yard\""));
        } finally {
            Directory.Delete(copy, true);
        }
    }

    [Test]
    public async Task Names_and_areas_round_trip_through_a_single_file_config() {
        var single = JsonNode.Parse(File.ReadAllText(FixturePath))!.AsObject();
        foreach (var kind in Kinds) {
            var list = single[NoteSamples.Property(kind)]?.AsArray();
            if (list is null) single[NoteSamples.Property(kind)] = list = [];
            list.Add(Named(kind));
        }
        var file = Path.Combine(Path.GetDirectoryName(FixturePath)!, $"names-{Guid.NewGuid():N}.json"); // beside the fixture: its rule book path is relative
        File.WriteAllText(file, single.ToJsonString());
        try {
            AssertAll(ConfigLoader.Load(file), "single file");

            var target = Path.Combine(Path.GetTempPath(), $"dcc-names-split-{Guid.NewGuid():N}");
            try {
                var console = new TestConsole { Profile = { Width = 300 } };
                var code = await CliApp.RunAsync(["config", "split", file, target], console).WaitAsync(TimeSpan.FromSeconds(5));
                Assert.That(code, Is.EqualTo(0), console.Output);
                AssertAll(ConfigFolder.Load(target), "split");
            } finally {
                if (Directory.Exists(target)) Directory.Delete(target, true);
            }
        } finally {
            File.Delete(file);
        }
    }

    [Test]
    public void An_item_without_them_saves_without_them() {
        var files = ConfigFolder.Serialise(ConfigFolder.Load(_folder));
        Assert.Multiple(() => {
            foreach (var kind in Kinds) {
                using var doc = JsonDocument.Parse(files[ConfigKinds.FileName(kind)]);
                foreach (var item in doc.RootElement.GetProperty("items").EnumerateArray()) { // a signal's heads have names of their own
                    foreach (var key in new[] { "name", "area", "group", "from", "to" }) {
                        Assert.That(item.TryGetProperty(key, out _), Is.False, $"{kind} '{item.GetProperty("id").GetString()}' has no {key}");
                    }
                }
            }
        });
    }

    [TestCase("name")]
    [TestCase("area")]
    public void A_blank_name_or_area_is_refused(string field) {
        var config = ConfigLoader.Load(FixturePath);
        var blank = JsonSerializer.Deserialize<TurnoutConfig>($$"""{ "id": "132", "connection": "sim", "address": 132, "{{field}}": "  " }""", ApiJson.ConfigOptions)!;

        var result = ConfigValidator.Check(config with { Turnouts = [blank] }, Plugins());

        Assert.That(result.Errors, Has.Member($"turnout '132': {field} must not be blank; leave it out instead"));
    }

    [Test]
    public void A_blank_name_or_area_is_refused_on_every_kind_and_a_blank_route_field_too() {
        var config = ConfigLoader.Load(FixturePath);
        var blank = (ConfigKind kind, string[] fields) => {
            var item = NoteSamples.Item(kind);
            foreach (var f in fields) item[f] = "";
            return item;
        };
        T Read<T>(JsonObject o) => JsonSerializer.Deserialize<T>(o.ToJsonString(), ApiJson.ConfigOptions)!;
        var next = config with {
            Lights = [Read<LightConfig>(blank(ConfigKind.Lights, ["name", "area"]))],
            Sensors = [Read<SensorConfig>(blank(ConfigKind.Sensors, ["name", "area"]))],
            Blocks = [Read<BlockConfig>(blank(ConfigKind.Blocks, ["name", "area"]))],
            Signals = [Read<MastConfig>(blank(ConfigKind.Signals, ["name", "area"]))],
            Routes = [Read<RouteConfig>(blank(ConfigKind.Routes, ["area", "group", "from", "to"]))]
        };

        var errors = ConfigValidator.Check(next, Plugins()).Errors;

        Assert.That(errors, Is.SupersetOf(new[] {
            "light 'lN': name must not be blank; leave it out instead", "light 'lN': area must not be blank; leave it out instead",
            "sensor 'N-occ': name must not be blank; leave it out instead", "sensor 'N-occ': area must not be blank; leave it out instead",
            "block 'N': name must not be blank; leave it out instead", "block 'N': area must not be blank; leave it out instead",
            "signal 'N-end': name must not be blank; leave it out instead", "signal 'N-end': area must not be blank; leave it out instead",
            "route 'rN': area must not be blank; leave it out instead", "route 'rN': group must not be blank; leave it out instead",
            "route 'rN': from must not be blank; leave it out instead", "route 'rN': to must not be blank; leave it out instead"
        }));
    }

    [Test]
    public async Task An_edit_can_set_and_clear_an_area() {
        await using var store = await Open();
        var t1 = store.Config.Turnouts.Single(t => t.Id == "t1");
        Assert.That(t1.Area, Is.Null);

        Applied(await store.EditAsync([new ConfigEdit.Update(ConfigKind.Turnouts, "t1", WithArea(t1, "Yard"))], CancellationToken.None).WaitAsync(Wait));
        Assert.That(store.Config.Turnouts.Single(t => t.Id == "t1").Area, Is.EqualTo("Yard"));
        Assert.That(RailwaySnapshots.Of(store).Config.Turnouts.Single(t => t.Id == "t1").Area, Is.EqualTo("Yard"), "the snapshot follows");

        Applied(await store.EditAsync([new ConfigEdit.Update(ConfigKind.Turnouts, "t1", WithArea(t1, null))], CancellationToken.None).WaitAsync(Wait));
        Assert.That(store.Config.Turnouts.Single(t => t.Id == "t1").Area, Is.Null);
        Assert.That(RailwaySnapshots.Of(store).Config.Turnouts.Single(t => t.Id == "t1").Area, Is.Null, "the snapshot follows");
    }

    [Test]
    public async Task Setting_an_area_moves_no_hardware() {
        await using var store = await Open();
        var service = store.Service;
        await service.WhenSignalsIdleAsync().WaitAsync(Wait); // the masts' start-up lamps are not the edit's
        var events = new List<RailwayEvent>();
        service.EventRaised += (_, e) => { lock (events) events.Add(e); };
        var t1 = store.Config.Turnouts.Single(t => t.Id == "t1");

        Applied(await store.EditAsync([new ConfigEdit.Update(ConfigKind.Turnouts, "t1", WithArea(t1, "Yard"))], CancellationToken.None).WaitAsync(Wait));
        await store.Service.WhenSignalsIdleAsync().WaitAsync(Wait);

        lock (events) {
            Assert.That(events.Where(e => e is TurnoutChanged or LightChanged or SignalAspectSent or LocoStateChanged or PowerChanged), Is.Empty, "nothing sent");
        }
        Assert.That(store.Service, Is.SameAs(service), "the service was not replaced");
    }

    private static JsonElement WithArea(TurnoutConfig turnout, string? area) {
        var node = JsonSerializer.SerializeToNode(turnout with { Area = null }, new JsonSerializerOptions(JsonSerializerDefaults.Web))!.AsObject();
        if (area is not null) node["area"] = area;
        return JsonDocument.Parse(node.ToJsonString()).RootElement.Clone();
    }
}
