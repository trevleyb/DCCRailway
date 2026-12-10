using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>Routes as a config kind: the file, the checks, rename and remove, and live edits through a <see cref="ConfigStore"/>.</summary>
[TestFixture]
public class RouteConfigTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private string _folder = "";

    private static string FixturePath => Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json");

    [SetUp]
    public void SetUp() => _folder = Directory.CreateTempSubdirectory("dcc-routes-").FullName;

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static RouteTurnout T(string turnout, string position = "thrown") => new(turnout, position);

    private static RailwayConfig With(params RouteConfig[] routes) => new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Turnouts = [new TurnoutConfig("t1", "sim", 1), new TurnoutConfig("t2", "sim", 2)],
        Routes = routes,
    };

    private void Write(RailwayConfig c) {
        foreach (var (name, content) in ConfigFolder.Serialise(c)) File.WriteAllText(Path.Combine(_folder, name), content);
    }

    [Test]
    public void Routes_FolderRoundTrip() {
        var full = new RouteConfig("r", [T("t1", "normal"), T("t2")]) { Name = "Main to yard", StepMs = 100, Note = "n" };
        var plain = new RouteConfig("p", [T("t1")]);
        Write(With(full, plain) with { RouteStepMs = 400 });

        var routes = File.ReadAllText(Path.Combine(_folder, "routes.json"));
        var railway = File.ReadAllText(Path.Combine(_folder, "railway.json"));
        var loaded = ConfigFolder.Load(_folder);

        Assert.Multiple(() => {
            Assert.That(routes, Does.Contain("\"stepMs\": 100").And.Contain("\"name\": \"Main to yard\""));
            Assert.That(railway, Does.Contain("\"routeStepMs\": 400"));
            Assert.That(loaded.RouteStepMs, Is.EqualTo(400));
            Assert.That(loaded.Routes.Select(r => r.Id), Is.EqualTo(new[] { "r", "p" }));
            Assert.That(loaded.Routes[0].Turnouts, Is.EqualTo(full.Turnouts));
            Assert.That((loaded.Routes[0].Name, loaded.Routes[0].StepMs, loaded.Routes[0].Note), Is.EqualTo(("Main to yard", (int?)100, "n")));
            Assert.That((loaded.Routes[1].Name, loaded.Routes[1].StepMs, loaded.Routes[1].Note), Is.EqualTo(((string?)null, (int?)null, (string?)null)));
            Assert.That(ConfigFolder.Serialise(loaded)["routes.json"], Is.EqualTo(routes), "a null field is omitted when written");
            Assert.That(ConfigFolder.Serialise(loaded)["railway.json"], Is.EqualTo(railway));
        });
    }

    [Test]
    public void Routes_MissingFile_IsEmptyList() {
        Write(With());
        File.Delete(Path.Combine(_folder, "routes.json"));

        var loaded = ConfigFolder.Load(_folder);

        Assert.That(loaded.Routes, Is.Empty);
        Assert.That(loaded.RouteStepMs, Is.EqualTo(250), "a railway.json without routeStepMs loads as 250");
    }

    [Test]
    public void Routes_SingleFile_ReadsRoutesAndStepMs() {
        var file = Path.Combine(_folder, "layout.json");
        File.WriteAllText(file, """
            { "connections": [ { "id": "sim", "plugin": "Simulator" } ],
              "turnouts": [ { "id": "t1", "connection": "sim", "address": 1 } ],
              "routeStepMs": 50,
              "routes": [ { "id": "r", "turnouts": [ { "turnout": "t1", "position": "normal" } ] } ] }
            """);

        var loaded = ConfigLoader.Load(file);

        Assert.That(loaded.RouteStepMs, Is.EqualTo(50));
        Assert.That(loaded.Routes.Single().Turnouts, Is.EqualTo(new[] { T("t1", "normal") }));
    }

    [TestCase("normal", DCCTurnoutState.Closed)]
    [TestCase(" Thrown ", DCCTurnoutState.Thrown)]
    [TestCase("NORMAL", DCCTurnoutState.Closed)]
    public void RouteTurnout_State_ParsesPosition(string position, DCCTurnoutState expected) =>
        Assert.That(T("t1", position).State(), Is.EqualTo(expected));

    [TestCase("left")]
    [TestCase("")]
    public void RouteTurnout_State_UnknownPositionIsNull(string position) => Assert.That(T("t1", position).State(), Is.Null);

    private static IEnumerable<TestCaseData> CheckCases() {
        yield return new TestCaseData(With(new RouteConfig("r", [T("t9")])), "route 'r': unknown turnout 't9'").SetName("Routes_Checks_UnknownTurnout");
        yield return new TestCaseData(With(new RouteConfig("r", [T("t1"), T("t1", "normal")])), "route 'r': turnout 't1' listed twice").SetName("Routes_Checks_RepeatedTurnout");
        yield return new TestCaseData(With(new RouteConfig("r", [T("t1", "left")])), "route 'r': position must be normal or thrown, got 'left'").SetName("Routes_Checks_BadPosition");
        yield return new TestCaseData(With(new RouteConfig("r", [])), "route 'r': has no turnouts").SetName("Routes_Checks_Empty");
        yield return new TestCaseData(With(new RouteConfig("r", [T("t1")]) { StepMs = -1 }), "route 'r': stepMs must be 0 or more, got -1").SetName("Routes_Checks_NegativeStep");
        yield return new TestCaseData(With(new RouteConfig("r", [T("t1")])) with { RouteStepMs = -1 }, "railway: routeStepMs must be 0 or more, got -1").SetName("Routes_Checks_NegativeLayoutStep");
        yield return new TestCaseData(With(new RouteConfig("t1", [T("t2")])), "duplicate id 't1'").SetName("Routes_Checks_IdClash");
    }

    [TestCaseSource(nameof(CheckCases))]
    public void Routes_Checks(RailwayConfig config, string expected) =>
        Assert.That(ConfigValidator.Check(config, Plugins()).Errors, Is.EqualTo(new[] { expected }));

    [Test]
    public void Routes_ValidRoute_NoErrors_ZeroStepAllowed() =>
        Assert.That(ConfigValidator.Check(With(new RouteConfig("r", [T("t1"), T("t2", "normal")]) { StepMs = 0 }) with { RouteStepMs = 0 }, Plugins()).Errors, Is.Empty);

    [Test]
    public void Routes_RenameTurnout_RewritesRoute() {
        var c = With(new RouteConfig("r", [T("t1"), T("t2", "normal")]), new RouteConfig("q", [T("t2")]));

        var outcome = ConfigEdits.Apply(c, [new ConfigEdit.Rename(ConfigKind.Turnouts, "t1", "t1b")]);

        Assert.Multiple(() => {
            Assert.That(outcome.Next.Routes[0].Turnouts, Is.EqualTo(new[] { T("t1b"), T("t2", "normal") }));
            Assert.That(outcome.Next.Routes[1], Is.SameAs(c.Routes[1]), "a route that doesn't name it is kept");
            Assert.That(outcome.ChangedKinds, Does.Contain(ConfigKind.Routes));
            Assert.That(ReferenceMap.References(c), Has.Some.Matches<(ConfigKind Target, string Id, string Where)>(
                r => r.Target == ConfigKind.Turnouts && r.Id == "t1" && r.Where == "route 'r' turnouts"));
            Assert.That(ConfigValidator.Check(outcome.Next, Plugins()).Errors, Is.Empty);
        });
    }

    [Test]
    public void Routes_RouteIdIsInTheEntityNamespace() {
        var c = With(new RouteConfig("r", [T("t1")]));

        var add = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(c, [new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "r", "connection": "sim", "address": 9 }"""))]));
        var rename = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(c, [new ConfigEdit.Rename(ConfigKind.Routes, "r", "t2")]));

        Assert.That(add!.Message, Does.Contain("already used by route 'r'"));
        Assert.That(rename!.Message, Does.Contain("already used by turnout 't2'"));
    }

    [Test]
    public void Routes_AddFromJson_ParsesRoute() {
        var outcome = ConfigEdits.Apply(With(), [new ConfigEdit.Add(ConfigKind.Routes, Json("""{ "id": "r", "turnouts": [ { "turnout": "t1", "position": "thrown" } ] }"""))]);
        Assert.That(outcome.SettingsChanged, Is.False);
        Assert.That(outcome.Next.Routes.Single().Turnouts, Is.EqualTo(new[] { T("t1") }));
    }

    private Task<ConfigStore> Open() {
        var abcd = ConfigLoader.Load(FixturePath);
        foreach (var (name, content) in ConfigFolder.Serialise(abcd)) File.WriteAllText(Path.Combine(_folder, name), content);
        Directory.CreateDirectory(Path.Combine(_folder, ConfigKinds.RulesFolder));
        foreach (var book in abcd.RuleBooks) {
            File.Copy(Path.GetFullPath(book, abcd.BaseDirectory), Path.Combine(_folder, ConfigKinds.RulesFolder, Path.GetFileName(book)));
        }
        return ConfigStore.OpenAsync(_folder, Plugins(), Logger.None, new CountingTimeProvider()).WaitAsync(Wait);
    }

    private static Dictionary<string, string> Snapshot(string folder) =>
        Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(f => Path.GetRelativePath(folder, f).Replace('\\', '/'), File.ReadAllText);

    private const string RouteJson = """{ "id": "r", "turnouts": [ { "turnout": "t1", "position": "thrown" } ] }""";

    [Test]
    public async Task Routes_RemoveUsedTurnout_IsRefused() {
        await using var store = await Open();
        var added = await store.EditAsync([new ConfigEdit.Add(ConfigKind.Routes, Json(RouteJson))], CancellationToken.None).WaitAsync(Wait);
        Assert.That(added.Applied, Is.True, string.Join("; ", added.Errors));
        var before = Snapshot(_folder);

        var result = await store.EditAsync([new ConfigEdit.Remove(ConfigKind.Turnouts, "t1")], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Has.Member("route 'r': unknown turnout 't1'"));
            Assert.That(Snapshot(_folder), Is.EqualTo(before), "the files are unchanged");
        });
    }

    [Test]
    public async Task Routes_LiveAddRenameRemove() {
        await using var store = await Open();
        var service = store.Service;
        await service.WhenSignalsIdleAsync().WaitAsync(Wait); // the start-up signal sends are done
        var seen = new List<RailwayEvent>();
        service.EventRaised += (_, e) => {
            lock (seen) seen.Add(e);
        };

        int Commands() {
            lock (seen) return seen.Count(e => e is TurnoutChanged or LightChanged or SignalAspectSent or LocoStateChanged or PowerChanged);
        }

        var add = await store.EditAsync([new ConfigEdit.Add(ConfigKind.Routes, Json(RouteJson))], CancellationToken.None).WaitAsync(Wait);
        var rename = await store.EditAsync([new ConfigEdit.Rename(ConfigKind.Routes, "r", "r2")], CancellationToken.None).WaitAsync(Wait);
        var afterRouteEdits = Commands();
        var renameTurnout = await store.EditAsync([new ConfigEdit.Rename(ConfigKind.Turnouts, "t1", "t1b")], CancellationToken.None).WaitAsync(Wait);
        var onDisk = ConfigFolder.Load(_folder);
        var beforeRemove = Commands(); // the turnout rename re-sends the masts that read t1: not a route's doing
        var remove = await store.EditAsync([new ConfigEdit.Remove(ConfigKind.Routes, "r2")], CancellationToken.None).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(new[] { add, rename, renameTurnout, remove }.Select(r => r.Applied), Is.All.True,
                string.Join("; ", new[] { add, rename, renameTurnout, remove }.SelectMany(r => r.Errors)));
            Assert.That(onDisk.Routes.Single().Id, Is.EqualTo("r2"));
            Assert.That(onDisk.Routes.Single().Turnouts.Single().Turnout, Is.EqualTo("t1b"), "the rename is rewritten on disk");
            Assert.That(ConfigFolder.Load(_folder).Routes, Is.Empty);
            lock (seen) {
                var changed = seen.OfType<ConfigChanged>().ToList();
                Assert.That(changed.Select(c => string.Join(",", c.Kinds.Order())), Is.EqualTo(new[] { "routes", "routes", "routes,signals,turnouts", "routes" }));
            }
            Assert.That(afterRouteEdits, Is.Zero, "adding and renaming a route sent nothing to the hardware");
            Assert.That(Commands(), Is.EqualTo(beforeRemove), "removing a route sent nothing to the hardware");
        });
    }
}
