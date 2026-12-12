using System.Diagnostics;
using System.Text.Json;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>
/// Phase 2 acceptance: the roster and routes of the layout-demo sample, edited live through a <see cref="ConfigStore"/>
/// and seen end to end: a route sets its turnouts, goes active, and the signals that read them follow.
/// </summary>
[TestFixture]
public class RosterRoutesAcceptanceTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Step = TimeSpan.FromMilliseconds(400);

    private string _folder = "";
    private CountingTimeProvider _time = new();

    private static string Sample => Path.Combine(TestContext.CurrentContext.TestDirectory, "Samples", "layout-demo");

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    [SetUp]
    public void SetUp() {
        _folder = Directory.CreateTempSubdirectory("dcc-roster-routes-").FullName;
        Copy(Sample, _folder);
        _time = new CountingTimeProvider();
    }

    [TearDown]
    public void TearDown() {
        if (Directory.Exists(_folder)) Directory.Delete(_folder, true);
    }

    private static void Copy(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) Copy(dir, Path.Combine(to, Path.GetFileName(dir)));
    }

    private async Task<ConfigStore> OpenSettled() {
        var plugins = new ConnectionPluginRegistry(Logger.None);
        plugins.Register(typeof(SimulatorFactory));
        var store = await ConfigStore.OpenAsync(_folder, plugins, Logger.None, _time).WaitAsync(Wait);
        // D-end and E-end have no rules: set them by hand so the masts behind them can clear.
        await store.Service.SetSignalAsync("D-end", "Clear").WaitAsync(Wait);
        await store.Service.SetSignalAsync("E-end", "Clear").WaitAsync(Wait);
        await store.Service.WhenSignalsIdleAsync().WaitAsync(Wait);
        return store;
    }

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    /// <summary>Sets the route: the first turnout goes at once, the second after one <c>routeStepMs</c>.</summary>
    private async Task SetRouteAsync(RailwayService service, string route) {
        var timers = _time.TimersCreated;
        var set = service.SetRouteAsync(route);
        await WaitUntil(() => _time.TimersCreated > timers, "the step wait after the first turnout");
        Assert.That(service.RouteStateOf(route), Is.EqualTo(RouteState.Setting));
        _time.Advance(Step);
        await set.WaitAsync(Wait);
        await service.WhenSignalsIdleAsync().WaitAsync(Wait);
    }

    [Test]
    public async Task Live_BuildRosterAndTwoRoutes_SetRoute_SignalsFollow() {
        await using var store = await OpenSettled();
        var service = store.Service;
        Assert.That(service.State.Mast("A-end"), Is.EqualTo("Clear"), "t1 normal: A to B straight");

        // Build live: a loco with its roster entry, and a third route next to the sample's two.
        var result = await store.EditAsync([
            new ConfigEdit.Add(ConfigKind.Locos, Json("""
                { "id": "yard", "address": 77, "connection": "sim", "name": "Yard goat", "road": "CN", "number": "7700",
                  "functions": [ { "number": 0, "label": "Light" }, { "number": 3, "label": "Whistle", "momentary": true } ] }
                """)),
            new ConfigEdit.Add(ConfigKind.Routes, Json("""
                { "id": "C-only", "turnouts": [ { "turnout": "t1", "position": "thrown" } ] }
                """)),
        ], CancellationToken.None).WaitAsync(Wait);
        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
            Assert.That(service.Routes().Select(r => r.Id), Is.EqualTo(new[] { "A-to-B", "A-to-C", "C-only" }));
            Assert.That(store.Config.Locos.Select(l => l.Name), Is.EqualTo(new[] { "GP9", "Switcher", "Yard goat" }));
            Assert.That(service.RouteStateOf("A-to-B"), Is.EqualTo(RouteState.Inactive), "t2 is normal, the route wants it thrown");
        });
        Assert.DoesNotThrowAsync(() => service.SetLocoFunctionAsync("yard", "whistle", true).WaitAsync(Wait), "a function by its label");
        Assert.DoesNotThrowAsync(() => service.SetLocoFunctionAsync("gp9", "bell", true).WaitAsync(Wait), "the sample roster");

        await SetRouteAsync(service, "A-to-C");

        Assert.Multiple(() => {
            Assert.That(service.RouteStateOf("A-to-C"), Is.EqualTo(RouteState.Active));
            Assert.That(service.State.TurnoutPosition("t1"), Is.EqualTo(DCCRailway.Common.Types.DCCTurnoutState.Thrown));
            Assert.That(service.State.Mast("A-end"), Is.EqualTo("Medium to Clear"), "the mast follows t1 to the diverging route");
            Assert.That(service.RouteStateOf("A-to-B"), Is.EqualTo(RouteState.Inactive));
        });

        await SetRouteAsync(service, "A-to-B");

        Assert.Multiple(() => {
            Assert.That(service.RouteStateOf("A-to-B"), Is.EqualTo(RouteState.Active));
            Assert.That(service.RouteStateOf("A-to-C"), Is.EqualTo(RouteState.Inactive));
            Assert.That(service.State.Mast("A-end"), Is.EqualTo("Clear"), "and back to the straight route");
        });

        var saved = ConfigFolder.Load(_folder);
        Assert.Multiple(() => {
            Assert.That(saved.Routes.Select(r => r.Id), Has.Member("C-only"));
            Assert.That(saved.Locos.Single(l => l.Id == "yard").Functions!.Select(f => (f.Number, f.Label, f.Momentary)),
                Is.EqualTo(new[] { (0, "Light", false), (3, "Whistle", true) }));
        });
    }

    [Test]
    public async Task Live_RenameTurnout_RouteStillSets() {
        await using var store = await OpenSettled();
        var service = store.Service;

        var result = await store.EditAsync([new ConfigEdit.Rename(ConfigKind.Turnouts, "t1", "junction")], CancellationToken.None).WaitAsync(Wait);
        await service.WhenSignalsIdleAsync().WaitAsync(Wait);
        Assert.Multiple(() => {
            Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
            Assert.That(service.Routes().Single(r => r.Id == "A-to-C").Turnouts.Select(t => t.Turnout), Is.EqualTo(new[] { "junction", "t2" }));
            Assert.That(ConfigFolder.Load(_folder).Routes.Single(r => r.Id == "A-to-C").Turnouts[0].Turnout, Is.EqualTo("junction"), "saved");
        });

        await SetRouteAsync(service, "A-to-C");

        Assert.Multiple(() => {
            Assert.That(service.RouteStateOf("A-to-C"), Is.EqualTo(RouteState.Active));
            Assert.That(service.State.TurnoutPosition("junction"), Is.EqualTo(DCCRailway.Common.Types.DCCTurnoutState.Thrown));
            Assert.That(service.State.Mast("A-end"), Is.EqualTo("Medium to Clear"));
        });
    }
}
