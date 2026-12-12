using DCCRailway.Cli.Control;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog.Core;

namespace DCCRailway.Service.Test;

[TestFixture]
public class InProcessControlTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    private static string Sample(string name) => Path.Combine(AppContext.BaseDirectory, "Samples", name);

    private static ConnectionPluginRegistry SimRegistry() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(SimulatorFactory));
        return registry;
    }

    [Test]
    public async Task ReadEvents_CarriesOnAcrossARestart_WithTheMarkerFirst() {
        var folder = Path.Combine(Path.GetTempPath(), $"dcc-control-{Guid.NewGuid():N}");
        CopyFolder(Sample("layout-demo"), folder);
        var store = await ConfigStore.OpenAsync(folder, SimRegistry(), Logger.None).WaitAsync(Wait);
        try {
            await using var control = new InProcessControl(store);
            using var stop = new CancellationTokenSource();
            await using var events = control.ReadEventsAsync(stop.Token).GetAsyncEnumerator(stop.Token);

            var restart = await control.RestartAsync(CancellationToken.None).WaitAsync(Wait);
            Assert.That(restart.Applied, Is.True, string.Join("; ", restart.Errors));
            await control.SetSimBlockAsync("B", true, CancellationToken.None).WaitAsync(Wait);

            var seen = new List<RailwayEvent>();
            while (await events.MoveNextAsync().AsTask().WaitAsync(Wait)) {
                seen.Add(events.Current);
                if (events.Current is BlockChanged { BlockId: "B", Occupied: true }) break;
            }
            var marker = seen.FindIndex(e => e is ServiceRestarted);
            Assert.That(marker, Is.GreaterThanOrEqualTo(0), "the restart is marked");
            Assert.That(seen.Count(e => e is ServiceRestarted), Is.EqualTo(1));
            Assert.That(marker, Is.LessThan(seen.Count - 1), "the new service's events follow the marker");
            Assert.That(control.Snapshot().ConfigVersion, Is.EqualTo(store.Version));
            await stop.CancelAsync();
        } finally {
            await store.DisposeAsync();
            if (Directory.Exists(folder)) Directory.Delete(folder, true);
        }
    }

    [Test]
    public async Task BareService_VersionZero_EditsGiveTheNoConfigError() {
        await using var service = new RailwayService(ConfigLoader.Load(Sample("simulator.json")), SimRegistry(), Logger.None);
        await service.StartAsync().WaitAsync(Wait);
        await using var control = new InProcessControl(service);

        Assert.That(control.Snapshot().ConfigVersion, Is.EqualTo(0));
        Assert.That(control.HasSimulator, Is.True);
        Assert.That(control.ConnectionNames, Is.EquivalentTo(service.Connections.Keys));
        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => control.RestartAsync(CancellationToken.None));
        Assert.That(ex!.Message, Does.Contain("this shell has no config to edit"));
    }

    [Test]
    public async Task EmergencyStop_ReturnsTheFailuresRaisedWhileItRan() {
        await using var service = new RailwayService(ConfigLoader.Load(Sample("simulator.json")), SimRegistry(), Logger.None);
        await service.StartAsync().WaitAsync(Wait);
        await using var control = new InProcessControl(service);
        await control.InjectFaultAsync("sim2", "cable pulled", CancellationToken.None).WaitAsync(Wait);
        using (var deadline = new CancellationTokenSource(Wait)) {
            while (service.State.ConnectionReason("sim2")?.Contains("cable pulled") != true) {
                if (deadline.IsCancellationRequested) Assert.Fail("sim2 never faulted");
                await Task.Delay(10);
            }
        }

        var failures = await control.EmergencyStopAllAsync(true, CancellationToken.None).WaitAsync(Wait);

        Assert.That(failures, Is.Not.Empty);
        Assert.That(failures.Select(f => f.Connection), Is.All.EqualTo("sim2"));
    }

    private static void CopyFolder(string from, string to) {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from)) File.Copy(file, Path.Combine(to, Path.GetFileName(file)));
        foreach (var dir in Directory.GetDirectories(from)) CopyFolder(dir, Path.Combine(to, Path.GetFileName(dir)));
    }
}
