using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test.Config;

/// <summary>Edit and command fixes carried over from the Phase 2 final review.</summary>
[TestFixture]
public class CarriedFixTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private static JsonElement Json(string json) => JsonDocument.Parse(json).RootElement.Clone();

    private static ConnectionPluginRegistry Plugins() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static RailwayConfig Layout(params RouteConfig[] routes) => new() {
        Connections = [new ConnectionConfig { Name = "simA", Plugin = "Simulator" }],
        Turnouts = [new TurnoutConfig("t1", "simA", 1, "none")],
        Routes = routes,
        RouteStepMs = 0
    };

    private static RailwayService NewService(RailwayConfig config) => new(config, Plugins(), Logger.None, new CountingTimeProvider());

    [Test]
    public void NestedNull_InItem_Refused() {
        var config = ConfigLoader.Load(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json"));

        var ex = Assert.Throws<ConfigEditException>(() => ConfigEdits.Apply(config,
            [new ConfigEdit.Add(ConfigKind.Blocks, Json("""{ "id": "newblock", "sensors": [null] }"""))]))!;

        Assert.That(ex.Message, Does.Contain("block 'newblock'").And.Contain("sensors[0]").And.Contain("null"));
    }

    [Test]
    public async Task RefusedEdit_ReturnsWarnings() {
        var folder = Directory.CreateTempSubdirectory("dcc-carried-").FullName;
        try {
            var abcd = ConfigLoader.Load(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json"));
            foreach (var (name, content) in ConfigFolder.Serialise(abcd)) File.WriteAllText(Path.Combine(folder, name), content);
            Directory.CreateDirectory(Path.Combine(folder, ConfigKinds.RulesFolder));
            foreach (var book in abcd.RuleBooks) {
                File.Copy(Path.GetFullPath(book, abcd.BaseDirectory), Path.Combine(folder, ConfigKinds.RulesFolder, Path.GetFileName(book)));
            }
            await using var store = await ConfigStore.OpenAsync(folder, Plugins(), Logger.None, new CountingTimeProvider()).WaitAsync(Wait);

            // A loco whose image is missing warns; a turnout on an unknown connection is an error.
            var result = await store.EditAsync([
                new ConfigEdit.Add(ConfigKind.Locos, Json("""{ "id": "pic", "address": 55, "connection": "sim", "image": "missing.png" }""")),
                new ConfigEdit.Add(ConfigKind.Turnouts, Json("""{ "id": "lost", "connection": "nowhere", "address": 9 }"""))
            ], CancellationToken.None).WaitAsync(Wait);

            Assert.That(result.Applied, Is.False);
            Assert.That(result.Errors, Is.Not.Empty);
            Assert.That(result.Warnings, Has.Some.Contains("missing.png"));
        } finally {
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public async Task ResetTurnouts_AfterStop_Refused() {
        await using var service = NewService(Layout());
        await service.StartAsync().WaitAsync(Wait);
        await service.StopAsync().WaitAsync(Wait);

        var ex = Assert.ThrowsAsync<InvalidOperationException>(async () => await service.ResetTurnoutsAsync(null, CancellationToken.None).WaitAsync(Wait));

        Assert.That(ex!.Message, Is.EqualTo("the service is stopped"));
    }

    [Test]
    public async Task ResetTurnouts_ThroughStore_AfterStop_Refused() {
        var folder = Directory.CreateTempSubdirectory("dcc-carried-").FullName;
        try {
            var abcd = ConfigLoader.Load(Path.Combine(TestContext.CurrentContext.TestDirectory, "Fixtures", "abcd-layout.json"));
            foreach (var (name, content) in ConfigFolder.Serialise(abcd)) File.WriteAllText(Path.Combine(folder, name), content);
            Directory.CreateDirectory(Path.Combine(folder, ConfigKinds.RulesFolder));
            foreach (var book in abcd.RuleBooks) {
                File.Copy(Path.GetFullPath(book, abcd.BaseDirectory), Path.Combine(folder, ConfigKinds.RulesFolder, Path.GetFileName(book)));
            }
            await using var store = await ConfigStore.OpenAsync(folder, Plugins(), Logger.None, new CountingTimeProvider()).WaitAsync(Wait);
            await store.Service.StopAsync().WaitAsync(Wait);

            var ex = Assert.ThrowsAsync<InvalidOperationException>(async () => await store.ResetTurnoutsAsync(null, CancellationToken.None).WaitAsync(Wait));

            Assert.That(ex!.Message, Is.EqualTo("the service is stopped"));
        } finally {
            Directory.Delete(folder, true);
        }
    }

    [TestCase("29")]
    [TestCase("99999999999999999999")]
    public async Task LocoFunction_String_OutOfRange_Throws(string function) {
        await using var service = NewService(Layout());
        await service.StartAsync().WaitAsync(Wait);

        Assert.ThrowsAsync<ArgumentOutOfRangeException>(async () => await service.SetLocoFunctionAsync("simA:3", function, true));
    }

    [Test]
    public async Task LocoFunction_String_InRange_Sends() {
        await using var service = NewService(Layout());
        await service.StartAsync().WaitAsync(Wait);

        Assert.DoesNotThrowAsync(async () => await service.SetLocoFunctionAsync("simA:3", "28", true).WaitAsync(Wait));
    }

    [Test]
    public async Task SetRoute_CancelAfterAllSent_CompletesNormally() {
        await using var service = NewService(Layout(new RouteConfig("r", [new RouteTurnout("t1", "thrown")])));
        using var cts = new CancellationTokenSource();
        // The route turns Active only once every command has been sent; cancelling then is "after all sent".
        service.EventRaised += (_, e) => {
            if (e is RouteStateChanged { RouteId: "r", State: RouteState.Active }) cts.Cancel();
        };
        await service.StartAsync().WaitAsync(Wait);

        Assert.DoesNotThrowAsync(async () => await service.SetRouteAsync("r", cts.Token).WaitAsync(Wait));

        Assert.That(cts.IsCancellationRequested, Is.True, "the cancel happened");
        Assert.That(service.RouteStateOf("r"), Is.EqualTo(RouteState.Active));
    }

    [Test]
    public async Task SetRoute_CancelBeforeAllSent_StillThrows() {
        await using var service = NewService(Layout(new RouteConfig("r", [new RouteTurnout("t1", "thrown")])));
        await service.StartAsync().WaitAsync(Wait);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();

        Assert.CatchAsync<OperationCanceledException>(async () => await service.SetRouteAsync("r", cts.Token).WaitAsync(Wait));
    }
}
