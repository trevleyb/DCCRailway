using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using Serilog.Core;

namespace DCCRailway.Service.Test.Api;

/// <summary>The API contracts: event messages, config kind paths, edit requests and the whole-state snapshot.</summary>
[TestFixture]
public class ApiJsonTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private static string Sample => Path.Combine(TestContext.CurrentContext.TestDirectory, "Samples", "layout-demo");
    private static string Abcd => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json");

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static IEnumerable<RailwayEvent> Events() => [
        new SensorChanged("sim", 3, true),
        new TurnoutChanged("sim", 4, DCCTurnoutState.Thrown),
        new LightChanged("sim", 5, true),
        new SignalAspectSent("sim", 6, 2),
        new LocoStateChanged("sim", new DCCAddress(3204, DCCAddressType.Long), 40, DCCDirection.Forward,
            new Dictionary<int, bool> { [0] = true, [2] = false }, LocoStateSource.Reported),
        new PowerChanged("sim", true),
        new ConnectionStateChanged("sim", ConnectionState.Faulted, "port lost"),
        new CommandFailed("sim", "turnout 4", "no answer"),
        new BlockChanged("A", true),
        new BlockChanged("B", null),
        new SignalChanged("before-A", "Stop") { Held = true, Reason = "test / block-signal / line 3" },
        new TurnoutPositionChanged("t1", DCCTurnoutState.Unknown, TurnoutSource.Feedback),
        new TurnoutFeedbackMismatch("t1", DCCTurnoutState.Closed, DCCTurnoutState.Thrown),
        new RouteStateChanged("A-to-B", RouteState.Setting),
        new ConfigChanged(new HashSet<string> { "turnouts", "railway" }, [new RenameRecord(ConfigKind.Turnouts, "t1", "t9")])
    ];

    public static IEnumerable<TestCaseData> EventCases() =>
        Events().Select(e => new TestCaseData(e).SetName($"Event_{e.GetType().Name}_{(e as BlockChanged)?.Occupied?.ToString() ?? "x"}_RoundTrips"));

    [TestCaseSource(nameof(EventCases))]
    public void EachEventRoundTrips(RailwayEvent e) {
        var json = ApiJson.Event(e);

        using var doc = JsonDocument.Parse(json);
        Assert.That(doc.RootElement.GetProperty("type").GetString(), Is.EqualTo(e.GetType().Name));
        Assert.That(doc.RootElement.EnumerateObject().First().Name, Is.EqualTo("type"), "type comes first");
        var back = ApiJson.ParseEvent(json);

        Assert.That(back, Is.Not.Null);
        Assert.That(back!.GetType(), Is.EqualTo(e.GetType()));
        Assert.That(back.Connection, Is.EqualTo(e.Connection));
        Assert.That(back.At, Is.EqualTo(e.At));
        Assert.That(ApiJson.Event(back), Is.EqualTo(json), "re-serialising the parsed event gives the same message");
        switch (e) {
            case LocoStateChanged l:
                var loco = (LocoStateChanged)back;
                Assert.That(loco.Address.Address, Is.EqualTo(l.Address.Address));
                Assert.That(loco.Address.AddressType, Is.EqualTo(l.Address.AddressType));
                Assert.That(loco.Functions, Is.EquivalentTo(l.Functions));
                Assert.That((loco.Speed, loco.Direction, loco.Source), Is.EqualTo((l.Speed, l.Direction, l.Source)));
                break;
            case ConfigChanged c:
                var changed = (ConfigChanged)back;
                Assert.That(changed.Kinds, Is.EquivalentTo(c.Kinds));
                Assert.That(changed.Renames, Is.EqualTo(c.Renames));
                break;
            default:
                Assert.That(back, Is.EqualTo(e));
                break;
        }
    }

    [Test]
    public void EventFieldsAreCamelCaseAndEnumsAreNames() {
        using var doc = JsonDocument.Parse(ApiJson.Event(new TurnoutPositionChanged("t1", DCCTurnoutState.Thrown, TurnoutSource.Feedback)));

        Assert.That(doc.RootElement.GetProperty("turnoutId").GetString(), Is.EqualTo("t1"));
        Assert.That(doc.RootElement.GetProperty("state").GetString(), Is.EqualTo("thrown"));
        Assert.That(doc.RootElement.GetProperty("source").GetString(), Is.EqualTo("feedback"));
    }

    [Test]
    public void ParseEventGivesNullForAnUnknownTypeAndThrowsForBadJson() {
        Assert.That(ApiJson.ParseEvent("""{"type":"Nonsense","x":1}"""), Is.Null);
        Assert.That(ApiJson.ParseEvent("""{"type":"snapshot"}"""), Is.Null);
        Assert.That(ApiJson.ParseEvent("""{"x":1}"""), Is.Null);
        Assert.Catch<JsonException>(() => ApiJson.ParseEvent("{ not json"));
        Assert.Catch<JsonException>(() => ApiJson.ParseEvent("""{"type":"PowerChanged","connection":7}"""));
    }

    [Test]
    public void KindPathCoversEveryConfigKindAndRoundTrips() {
        var expected = new Dictionary<ConfigKind, string> {
            [ConfigKind.Connections] = "connections", [ConfigKind.Locos] = "locos", [ConfigKind.Turnouts] = "turnouts",
            [ConfigKind.Lights] = "lights", [ConfigKind.Sensors] = "sensors", [ConfigKind.Blocks] = "blocks",
            [ConfigKind.SignalSystems] = "signal-systems", [ConfigKind.Signals] = "signals", [ConfigKind.Routes] = "routes",
            [ConfigKind.Throttles] = "throttles",
            [ConfigKind.Lines] = "lines",
            [ConfigKind.Panels] = "panels",
            [ConfigKind.Stock] = "stock", [ConfigKind.Trains] = "trains", [ConfigKind.Styles] = "styles", [ConfigKind.Turntables] = "turntables"
        };

        foreach (var kind in Enum.GetValues<ConfigKind>()) {
            Assert.That(ApiJson.KindPath(kind), Is.EqualTo(expected[kind]), kind.ToString());
            if (!ConfigKinds.IsFolder(kind)) Assert.That(ApiJson.KindPath(kind) + ".json", Is.EqualTo(ConfigKinds.FileName(kind)));
            Assert.That(ApiJson.TryKind(ApiJson.KindPath(kind), out var back), Is.True);
            Assert.That(back, Is.EqualTo(kind));
        }
        Assert.That(expected, Has.Count.EqualTo(Enum.GetValues<ConfigKind>().Length));
    }

    [Test]
    public void ConfigKindIsWrittenAsItsPathNameEverywhere() {
        foreach (var kind in Enum.GetValues<ConfigKind>()) {
            var json = ApiJson.Event(new ConfigChanged(new HashSet<string>(), [new RenameRecord(kind, "a", "b")]));
            using var doc = JsonDocument.Parse(json);
            var written = doc.RootElement.GetProperty("renames")[0].GetProperty("kind").GetString()!;

            Assert.That(written, Is.EqualTo(ApiJson.KindPath(kind)));
            Assert.That(ApiJson.TryKind(written, out var back), Is.True, "a client can feed the value back to TryKind");
            Assert.That(back, Is.EqualTo(kind));
            Assert.That(((ConfigChanged)ApiJson.ParseEvent(json)!).Renames[0].Kind, Is.EqualTo(kind));
        }
    }

    [TestCase("")]
    [TestCase("railway")]
    [TestCase("Turnouts")]
    [TestCase("signalSystems")]
    [TestCase("turnouts.json")]
    [TestCase("config")]
    public void TryKindRefusesAnythingElse(string path) => Assert.That(ApiJson.TryKind(path, out _), Is.False);

    [Test]
    public void EditRequestMapsEachOp() {
        var item = Json("""{ "id": "t2", "connection": "sim", "address": 2 }""");

        var add = new EditRequest("add", "turnouts", null, item, null).ToEdit();
        var update = new EditRequest("update", "turnouts", "t2", item, null).ToEdit();
        var remove = new EditRequest("remove", "signal-systems", "test", null, null).ToEdit();
        var rename = new EditRequest("rename", "routes", "A-to-B", null, "A-B").ToEdit();

        Assert.That(add, Is.InstanceOf<ConfigEdit.Add>());
        Assert.That(((ConfigEdit.Add)add).Kind, Is.EqualTo(ConfigKind.Turnouts));
        Assert.That(((ConfigEdit.Add)add).Item.GetProperty("id").GetString(), Is.EqualTo("t2"));
        Assert.That(update, Is.InstanceOf<ConfigEdit.Update>());
        Assert.That(((ConfigEdit.Update)update).Id, Is.EqualTo("t2"));
        Assert.That(remove, Is.EqualTo(new ConfigEdit.Remove(ConfigKind.SignalSystems, "test")));
        Assert.That(rename, Is.EqualTo(new ConfigEdit.Rename(ConfigKind.Routes, "A-to-B", "A-B")));
    }

    [Test]
    public void EditRequestParsesFromTheDocumentedJson() {
        var request = JsonSerializer.Deserialize<EditRequest>(
            """{"op":"add","kind":"turnouts","item":{"id":"t2","connection":"sim","address":2}}""", ApiJson.Options)!;

        Assert.That(request.ToEdit(), Is.InstanceOf<ConfigEdit.Add>());
        Assert.That(JsonSerializer.Deserialize<EditRequest>("""{"op":"remove","kind":"turnouts","id":"t1"}""", ApiJson.Options)!.ToEdit(),
            Is.EqualTo(new ConfigEdit.Remove(ConfigKind.Turnouts, "t1")));
    }

    [TestCase("frobnicate", "turnouts", "t1", null)]
    [TestCase("", "turnouts", "t1", null)]
    [TestCase("remove", "railway", "t1", null)]
    [TestCase("remove", "nonsense", "t1", null)]
    [TestCase("remove", "turnouts", null, null)]
    [TestCase("rename", "turnouts", "t1", null)]
    [TestCase("rename", "turnouts", null, "t2")]
    public void EditRequestRefusesAnUnknownOpKindOrMissingField(string op, string kind, string? id, string? newId) =>
        Assert.Throws<FormatException>(() => new EditRequest(op, kind, id, null, newId).ToEdit());

    [Test]
    public void EditRequestAddAndUpdateNeedAnItem() {
        Assert.Throws<FormatException>(() => new EditRequest("add", "turnouts", null, null, null).ToEdit());
        Assert.Throws<FormatException>(() => new EditRequest("update", "turnouts", "t1", null, null).ToEdit());
        Assert.Throws<FormatException>(() => new EditRequest("update", "turnouts", null, Json("{}"), null).ToEdit());
        Assert.Throws<FormatException>(() => new EditRequest("add", "turnouts", null, Json("null"), null).ToEdit());
    }

    private async Task<ConfigStore> OpenSample(string folder) {
        CopyDirectory(Sample, folder);
        return await ConfigStore.OpenAsync(folder, Plugins(), Logger.None).WaitAsync(Wait);
    }

    private static void CopyDirectory(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) CopyDirectory(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    [Test]
    public async Task SnapshotHoldsEveryFieldTheShellPrints() {
        var folder = Path.Combine(Directory.CreateTempSubdirectory("dcc-snapshot-").FullName, "layout");
        try {
            await using var store = await OpenSample(folder);
            var lit = await store.EditAsync([new ConfigEdit.Add(ConfigKind.Lights, Json("""{ "id": "l1", "connection": "sim", "address": 5 }"""))],
                CancellationToken.None).WaitAsync(Wait);
            Assert.That(lit.Applied, Is.True, string.Join("; ", lit.Errors));
            var service = store.Service;
            await service.SetPowerAsync(true, "sim").WaitAsync(Wait);
            await service.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
            await service.SetLocoSpeedAsync("gp9", 30, DCCDirection.Forward).WaitAsync(Wait);
            await service.SetLightAsync("l1", true).WaitAsync(Wait);
            await service.SetSignalAsync("D-end", "Clear").WaitAsync(Wait);
            await service.WhenSignalsIdleAsync().WaitAsync(Wait);

            var snapshot = RailwaySnapshots.Of(store);

            Assert.That(snapshot.ConfigVersion, Is.EqualTo(store.Version));
            var config = service.Config;
            // status: connections, locos, turnouts, lights, signals
            Assert.That(snapshot.Connections.Select(c => c.Id), Is.EqualTo(config.Connections.Select(c => c.Name)));
            var sim = snapshot.Connections.Single(c => c.Id == "sim");
            Assert.That(sim.Plugin, Is.EqualTo("Simulator"));
            Assert.That(sim.State, Is.EqualTo(ConnectionState.Connected));
            Assert.That(sim.Power, Is.True);
            Assert.That(sim.Reason, Is.Null);

            Assert.That(snapshot.Locos.Select(l => l.Id), Is.EqualTo(config.Locos.Select(l => l.Id)));
            var gp9 = snapshot.Locos.Single(l => l.Id == "gp9");
            Assert.That((gp9.Connection, gp9.Address), Is.EqualTo(("sim", 3204)));
            Assert.That(gp9.Speed, Is.EqualTo(30));
            Assert.That(gp9.Direction, Is.EqualTo(DCCDirection.Forward));
            Assert.That(gp9.Functions, Is.Not.Null);
            var switcher = snapshot.Locos.Single(l => l.Id == "switcher");
            Assert.That((switcher.Speed, switcher.Direction, switcher.Functions), Is.EqualTo(((int?)null, (DCCDirection?)null, (IReadOnlyDictionary<int, bool>?)null)),
                "a loco never heard from is unknown, not stopped");

            var t1 = snapshot.Turnouts.Single(t => t.Id == "t1");
            Assert.That(t1.Commanded, Is.EqualTo(DCCTurnoutState.Thrown));
            Assert.That(t1.Position, Is.EqualTo(DCCTurnoutState.Thrown));
            Assert.That(snapshot.Turnouts.Select(t => t.Id), Is.EqualTo(config.Turnouts.Select(t => t.Id)));
            var untouched = snapshot.Turnouts.FirstOrDefault(t => t.Id != "t1");
            if (untouched is not null) Assert.That(untouched.Position, Is.AnyOf(DCCTurnoutState.Closed, DCCTurnoutState.Thrown, DCCTurnoutState.Unknown));

            Assert.That(snapshot.Lights.Select(l => l.Id), Is.EqualTo(config.Lights.Select(l => l.Id)));
            Assert.That(snapshot.Lights.Single(l => l.Id == "l1").On, Is.True);

            Assert.That(snapshot.Signals.Select(s => s.Id), Is.EqualTo(config.Signals.Select(s => s.Id)));
            var dEnd = snapshot.Signals.Single(s => s.Id == "D-end");
            Assert.That(dEnd.Aspect, Is.EqualTo("Clear"));
            Assert.That(dEnd.Held, Is.True);
            Assert.That(dEnd.System, Is.EqualTo(config.Signals.Single(s => s.Id == "D-end").System));
            Assert.That(snapshot.Signals.Select(s => s.InStep), Is.All.Not.Null);

            // blocks, sensors, routes
            Assert.That(snapshot.Blocks.Select(b => b.Id), Is.EqualTo(config.Blocks.Select(b => b.Id)));
            Assert.That(snapshot.Blocks.First().Sensors, Is.EqualTo(config.Blocks.First().Sensors));
            Assert.That(snapshot.Sensors.Select(s => s.Id), Is.EqualTo(config.Sensors.Select(s => s.Id)));
            var sensor = snapshot.Sensors.First();
            Assert.That((sensor.Connection, sensor.Kind), Is.EqualTo((config.Sensors[0].Connection, config.Sensors[0].Kind)));
            Assert.That(sensor.Input, Is.Not.Empty);
            Assert.That(snapshot.Routes.Select(r => r.Id), Is.EqualTo(config.Routes.Select(r => r.Id)));
            Assert.That(snapshot.Routes.Select(r => r.State), Is.All.EqualTo(RouteState.Inactive).Or.All.Not.EqualTo(RouteState.Setting));

            // the config itself, by file kind
            Assert.That(snapshot.Config.Turnouts, Is.EqualTo(config.Turnouts));
            Assert.That(snapshot.Config.Routes, Is.EqualTo(config.Routes));
            Assert.That(snapshot.Config.Name, Is.EqualTo(config.Name));
            Assert.That(snapshot.Config.RouteStepMs, Is.EqualTo(config.RouteStepMs));
        } finally {
            Directory.Delete(Directory.GetParent(folder)!.FullName, true);
        }
    }

    [Test]
    public async Task SnapshotSerialisesWithTheFileNamesAndRoundTrips() {
        var folder = Path.Combine(Directory.CreateTempSubdirectory("dcc-snapshot-").FullName, "layout");
        try {
            await using var store = await OpenSample(folder);
            await store.Service.SetTurnoutAsync("t1", DCCTurnoutState.Thrown).WaitAsync(Wait);
            var snapshot = RailwaySnapshots.Of(store);

            var json = JsonSerializer.Serialize(snapshot, ApiJson.Options);
            using var doc = JsonDocument.Parse(json);
            var config = doc.RootElement.GetProperty("config");

            Assert.That(config.TryGetProperty("signalSystems", out _), Is.True, "config lists keep the config's own names");
            Assert.That(config.GetProperty("turnouts")[0].GetProperty("id").GetString(), Is.EqualTo("t1"));
            Assert.That(doc.RootElement.GetProperty("configVersion").GetInt64(), Is.EqualTo(store.Version));
            var t1 = doc.RootElement.GetProperty("turnouts").EnumerateArray().First(t => t.GetProperty("id").GetString() == "t1");
            Assert.That(t1.GetProperty("position").GetString(), Is.EqualTo("thrown"));
            Assert.That(JsonSerializer.Deserialize<RailwaySnapshot>(json, ApiJson.Options)!.Turnouts.Single(t => t.Id == "t1").Position,
                Is.EqualTo(DCCTurnoutState.Thrown));
        } finally {
            Directory.Delete(Directory.GetParent(folder)!.FullName, true);
        }
    }

    [Test]
    public async Task SnapshotOfABareServiceCarriesTheVersionItIsGiven() {
        var service = new RailwayService(ConfigLoader.Load(Abcd), Plugins(), Logger.None);
        await using var _ = service;
        await service.StartAsync().WaitAsync(Wait);

        var snapshot = RailwaySnapshots.Of(service, 41);

        Assert.That(snapshot.ConfigVersion, Is.EqualTo(41));
        Assert.That(snapshot.Blocks.Select(b => b.Id), Is.EqualTo(new[] { "A", "B", "C", "D", "E" }));
        Assert.That(snapshot.Blocks.Select(b => b.Occupied), Is.All.Null.Or.All.EqualTo(false), "a block is unknown or clear, never invented");
        Assert.That(snapshot.Sensors.Select(s => s.Id), Is.EqualTo(new[] { "A-occ", "B-occ", "C-occ", "D-occ", "E-occ" }));
        Assert.That(snapshot.Config.Blocks, Has.Count.EqualTo(5));
    }

    [Test]
    public async Task ConfigVersionRisesOnEveryAppliedEditAndRestartAndNotOnARefusedEdit() {
        var folder = Path.Combine(Directory.CreateTempSubdirectory("dcc-version-").FullName, "layout");
        try {
            await using var store = await OpenSample(folder);
            var start = store.Version;

            var added = await store.EditAsync([new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "tx", "connection": "sim", "address": 90 }"""))],
                CancellationToken.None).WaitAsync(Wait);
            Assert.That(added.Applied, Is.True);
            Assert.That(store.Version, Is.EqualTo(start + 1));

            var refused = await store.EditAsync([new ConfigEdit.Remove(ConfigKind.Turnouts, "no-such")], CancellationToken.None).WaitAsync(Wait);
            Assert.That(refused.Applied, Is.False);
            Assert.That(store.Version, Is.EqualTo(start + 1), "a refused edit changes nothing");

            var restarted = await store.RestartAsync(CancellationToken.None).WaitAsync(Wait);
            Assert.That(restarted.Applied, Is.True);
            Assert.That(store.Version, Is.EqualTo(start + 2));
        } finally {
            Directory.Delete(Directory.GetParent(folder)!.FullName, true);
        }
    }
}
