using System.Diagnostics;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Blocks;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

[TestFixture]
public class BlockTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private static readonly Dictionary<string, (string, int)> Sensors = new() {
        ["a"] = ("simA", 1), ["b"] = ("simB", 2)
    };

    private static BlockTracker Tracker() =>
        new([new BlockConfig("block-1", ["a", "b"])], id => Sensors[id]);

    private static BlockChanged[] Apply(BlockTracker t, string conn, int n, bool active) =>
        t.Apply(new SensorChanged(conn, n, active)).ToArray();

    private static (string, bool)[] Pairs(IEnumerable<BlockChanged> r) => r.Select(b => (b.BlockId, b.Occupied)).ToArray();

    [Test]
    public void OneSensorActive_BlockOccupied() {
        var r = Apply(Tracker(), "simA", 1, true);
        Assert.That(Pairs(r), Is.EqualTo(new[] { ("block-1", true) }));
    }

    [Test]
    public void AllClear_BlockClear() {
        var t = Tracker();
        Apply(t, "simA", 1, true);
        Apply(t, "simB", 2, true);
        Apply(t, "simA", 1, false);
        var r = Apply(t, "simB", 2, false);
        Assert.That(Pairs(r), Is.EqualTo(new[] { ("block-1", false) }));
    }

    [Test]
    public void SecondSensorActive_NoDuplicateEvent() {
        var t = Tracker();
        Assert.That(Apply(t, "simA", 1, true), Has.Length.EqualTo(1));
        Assert.That(Apply(t, "simB", 2, true), Is.Empty);
        Assert.That(Apply(t, "simA", 1, false), Is.Empty);
        Assert.That(Pairs(Apply(t, "simB", 2, false)), Is.EqualTo(new[] { ("block-1", false) }));
    }

    [Test]
    public void FirstInactiveReport_BlockKnownClear() =>
        Assert.That(Pairs(Apply(Tracker(), "simA", 1, false)), Is.EqualTo(new[] { ("block-1", false) }));

    [Test]
    public async Task AiuFirstRead_AllInactive_PublishesClearBlock() {
        // AIU cab 4 pin 3 = sensor 50; the first read reports every pin, so the block becomes known-clear.
        var tracker = new BlockTracker([new BlockConfig("yard", ["yard-occ"])], _ => ("nce", 50));
        var blocks = new List<BlockChanged>();
        var poller = new DCCRailway.Controller.NCE.Connections.AiuPoller(4, _ => Task.FromResult(new byte[] { 0x3F, 0xFF }),
            e => blocks.AddRange(tracker.Apply((SensorChanged)e)), "nce", Logger.None);

        await poller.PollAsync(CancellationToken.None);

        Assert.That(Pairs(blocks), Is.EqualTo(new[] { ("yard", false) }));
    }

    [Test]
    public void UnrelatedSensor_Ignored() => Assert.That(Apply(Tracker(), "simA", 9, true), Is.Empty);

    private static RailwayService NewService(RailwayConfig config) {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return new RailwayService(config, r, Logger.None, new CountingTimeProvider());
    }

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    [Test]
    public async Task SetSimBlock_RaisesBlockChangedViaSensors() {
        var config = new RailwayConfig {
            Connections = [new ConnectionConfig { Name = "simA", Plugin = "Simulator" }],
            Sensors = [new SensorConfig("s1", "simA", 4, null), new SensorConfig("s2", "simA", null, "1:6")],
            Blocks = [new BlockConfig("block-1", ["s1", "s2"])]
        };
        await using var svc = NewService(config);
        await svc.StartAsync();
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };

        await svc.SetSimBlockAsync("block-1", true).WaitAsync(Wait);

        await WaitUntil(() => svc.State.Block("block-1") == true, "block occupied");
        lock (events) Assert.That(events.OfType<BlockChanged>().Select(b => b.Occupied), Is.EqualTo(new[] { true }));

        await svc.SetSimBlockAsync("block-1", false).WaitAsync(Wait);
        await WaitUntil(() => svc.State.Block("block-1") == false, "block clear");
    }

    [Test]
    public async Task SetSimBlock_NonSimulatorSensor_Throws() {
        var config = new RailwayConfig {
            Connections = [new ConnectionConfig { Name = "simA", Plugin = "Simulator" }, new ConnectionConfig { Name = "hw", Plugin = "NoSuchPlugin" }],
            Sensors = [new SensorConfig("x", "hw", 1, null)],
            Blocks = [new BlockConfig("b2", ["x"])]
        };
        await using var svc = NewService(config);
        await svc.StartAsync();

        var ex = Assert.ThrowsAsync<InvalidOperationException>(() => svc.SetSimBlockAsync("b2", true));
        Assert.That(ex!.Message, Is.EqualTo("block 'b2': sensor 'x' is not on a simulator connection"));
    }

    [Test]
    public async Task SetSimBlock_UnknownBlock_Throws() {
        await using var svc = NewService(new RailwayConfig());
        await svc.StartAsync();
        var ex = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetSimBlockAsync("nope", true));
        Assert.That(ex!.Message, Is.EqualTo("no block called 'nope'"));
    }
}
