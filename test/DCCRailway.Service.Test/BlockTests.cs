using DCCRailway.Common.Types;
using System.Collections.Concurrent;
using System.Diagnostics;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Blocks;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>Sensor values a test sets directly; reading them raises nothing (like hardware read while disconnected).</summary>
public sealed class FakeSensors : ISensorService {
    private readonly ConcurrentDictionary<int, bool> _values = new();
    public IReadOnlyDictionary<int, bool> Sensors => new Dictionary<int, bool>(_values);
    /// <summary>Runs at the start of every read, so a test can hold a read mid-flight.</summary>
    public Action? OnRead { get; set; }
    public bool? GetSensor(int number) {
        OnRead?.Invoke();
        return _values.TryGetValue(number, out var v) ? v : null;
    }
    public void Set(int number, bool active) => _values[number] = active;
    /// <summary>Forgets every value, as an NCE AIU does on a loss: reads give null until the next poll.</summary>
    public void Clear() => _values.Clear();
}

/// <summary>Records turnout commands and reports each one as <see cref="TurnoutChanged"/> (like a command station).</summary>
public sealed class FakeTurnouts(FakeConnection connection) : ITurnoutService {
    private readonly ConcurrentQueue<(int Address, DCCTurnoutState State)> _commands = new();
    public (int Address, DCCTurnoutState State)[] Commands => _commands.ToArray();
    /// <summary>When set, the next command fails with it and sends nothing (a command station that refused it).</summary>
    public Exception? FailNext { get; set; }
    public Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default) {
        if (FailNext is { } fail) {
            FailNext = null;
            throw fail;
        }
        if (connection.State != ConnectionState.Connected) {
            throw new Controller.Connections.Exceptions.ConnectionUnavailableException(connection.Name, connection.State, "not connected");
        }
        _commands.Enqueue((address, state));
        connection.Publish(new TurnoutChanged(connection.Name, address, state));
        return Task.CompletedTask;
    }
}

/// <summary>
/// Creates a <see cref="FakeConnection"/> offering <see cref="FakeSensors"/> and <see cref="FakeTurnouts"/>; tests find
/// them by connection name.
/// </summary>
[ConnectionPlugin("SensorFake", Services = [typeof(ISensorService), typeof(ITurnoutService)])]
public sealed class SensorFakeFactory : IConnectionFactory {
    internal static readonly ConcurrentDictionary<string, (FakeConnection Connection, FakeSensors Sensors)> Made = new();
    internal static readonly ConcurrentDictionary<string, FakeTurnouts> Turnouts = new();
    internal static readonly ConcurrentDictionary<string, TimeProvider> Times = new();
    internal static readonly ConcurrentDictionary<string, Action<FakeSensors>> Setup = new();
    internal static readonly ConcurrentDictionary<string, Action<FakeConnection>> ConnectionSetup = new();

    public IConnection Create(ConnectionConfig config, Serilog.ILogger logger) {
        var sensors = new FakeSensors();
        if (Setup.TryGetValue(config.Name, out var setup)) setup(sensors);
        var conn = new FakeConnection(Times.GetValueOrDefault(config.Name), config.Name);
        conn.Register<ISensorService>(sensors);
        var turnouts = new FakeTurnouts(conn);
        conn.Register<ITurnoutService>(turnouts);
        if (ConnectionSetup.TryGetValue(config.Name, out var connectionSetup)) connectionSetup(conn);
        Made[config.Name] = (conn, sensors);
        Turnouts[config.Name] = turnouts;
        return conn;
    }
}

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

    private static (string, bool?)[] Pairs(IEnumerable<BlockChanged> r) => r.Select(b => (b.BlockId, b.Occupied)).ToArray();

    [Test]
    public void OneSensorActive_BlockOccupied() {
        var r = Apply(Tracker(), "simA", 1, true);
        Assert.That(Pairs(r), Is.EqualTo(new[] { ("block-1", (bool?)true) }));
    }

    [Test]
    public void AllClear_BlockClear() {
        var t = Tracker();
        Apply(t, "simA", 1, true);
        Apply(t, "simB", 2, true);
        Apply(t, "simA", 1, false);
        var r = Apply(t, "simB", 2, false);
        Assert.That(Pairs(r), Is.EqualTo(new[] { ("block-1", (bool?)false) }));
    }

    [Test]
    public void SecondSensorActive_NoDuplicateEvent() {
        var t = Tracker();
        Assert.That(Apply(t, "simA", 1, true), Has.Length.EqualTo(1));
        Assert.That(Apply(t, "simB", 2, true), Is.Empty);
        Assert.That(Apply(t, "simA", 1, false), Is.Empty);
        Assert.That(Pairs(Apply(t, "simB", 2, false)), Is.EqualTo(new[] { ("block-1", (bool?)false) }));
    }

    [Test]
    public void TwoSensorBlock_OneClearReport_StaysUnknown() {
        var t = Tracker();
        Assert.That(Apply(t, "simA", 1, false), Is.Empty);
        Assert.That(Pairs(Apply(t, "simB", 2, false)), Is.EqualTo(new[] { ("block-1", (bool?)false) }));
    }

    [Test]
    public void TwoSensorBlock_OneActiveReport_IsOccupiedAtOnce() =>
        Assert.That(Pairs(Apply(Tracker(), "simA", 1, true)), Is.EqualTo(new[] { ("block-1", (bool?)true) }));

    [Test]
    public void SingleSensorBlock_FirstInactiveReport_KnownClear() {
        var t = new BlockTracker([new BlockConfig("solo", ["a"])], id => Sensors[id]);
        Assert.That(Pairs(Apply(t, "simA", 1, false)), Is.EqualTo(new[] { ("solo", (bool?)false) }));
    }

    [Test]
    public void ForgetConnection_MakesBlockUnknown() {
        var t = Tracker();
        Apply(t, "simA", 1, false);
        Apply(t, "simB", 2, false);
        Assert.That(Pairs(t.ForgetConnection("simA")), Is.EqualTo(new[] { ("block-1", (bool?)null) }));
        Assert.That(t.ForgetConnection("simA"), Is.Empty);
    }

    [Test]
    public void ForgetConnection_OccupiedByOtherConnection_StaysOccupied() {
        var t = Tracker();
        Apply(t, "simA", 1, false);
        Apply(t, "simB", 2, true);
        Assert.That(t.ForgetConnection("simA"), Is.Empty);
    }

    [Test]
    public async Task AiuFirstRead_AllInactive_PublishesClearBlock() {
        // AIU cab 4 pin 3 = sensor 50; the first read reports every pin, so the block becomes known-clear.
        var tracker = new BlockTracker([new BlockConfig("yard", ["yard-occ"])], _ => ("nce", 50));
        var blocks = new List<BlockChanged>();
        var poller = new DCCRailway.Controller.NCE.Connections.AiuPoller(4, _ => Task.FromResult(new byte[] { 0x3F, 0xFF }),
            e => blocks.AddRange(tracker.Apply((SensorChanged)e)), "nce", Logger.None);

        await poller.PollAsync(CancellationToken.None);

        Assert.That(Pairs(blocks), Is.EqualTo(new[] { ("yard", (bool?)false) }));
    }

    [Test]
    public void UnrelatedSensor_Ignored() => Assert.That(Apply(Tracker(), "simA", 9, true), Is.Empty);

    private static RailwayService NewService(RailwayConfig config) {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return new RailwayService(config, r, Logger.None, new CountingTimeProvider());
    }

    private static async Task WaitUntil(Func<bool> condition, string because, TimeSpan? timeout = null) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > (timeout ?? Wait)) Assert.Fail($"Timed out waiting: {because}");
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
    public async Task Start_Simulator_ConfiguredSensorsAndBlockKnownClear() {
        var config = new RailwayConfig {
            Connections = [new ConnectionConfig { Name = "simA", Plugin = "Simulator" }],
            Sensors = [new SensorConfig("s1", "simA", 4, null), new SensorConfig("s2", "simA", null, "1:6")],
            Blocks = [new BlockConfig("block-1", ["s1", "s2"])]
        };
        await using var svc = NewService(config);
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };

        await svc.StartAsync();

        Assert.That(svc.State.Sensor("simA", 4), Is.False);
        Assert.That(svc.State.Sensor("simA", 5), Is.False);
        Assert.That(svc.State.Block("block-1"), Is.False, "block known clear without any sensor being set");
        lock (events) {
            Assert.That(events.OfType<BlockChanged>().Select(b => (b.BlockId, b.Occupied)), Is.EqualTo(new[] { ("block-1", (bool?)false) }));
            Assert.That(events.OfType<SensorChanged>().Select(e => (e.Number, e.Active, e.EntityId)),
                Is.EquivalentTo(new[] { (4, false, "s1"), (5, false, "s2") }));
        }

        await svc.SetSimBlockAsync("block-1", true).WaitAsync(Wait);
        await WaitUntil(() => svc.State.Block("block-1") == true, "block occupied");
        lock (events) Assert.That(events.OfType<BlockChanged>().Select(b => b.Occupied), Is.EqualTo(new[] { false, true }));
    }

    private static RailwayService NewFakeService(string conn, Action<FakeSensors>? setup = null, TimeProvider? time = null) {
        if (setup is not null) SensorFakeFactory.Setup[conn] = setup;
        if (time is not null) SensorFakeFactory.Times[conn] = time;
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SensorFakeFactory));
        var config = new RailwayConfig {
            Connections = [new ConnectionConfig { Name = conn, Plugin = "SensorFake" }],
            Sensors = [new SensorConfig("s1", conn, 5, null)],
            Blocks = [new BlockConfig("b1", ["s1"])]
        };
        return new RailwayService(config, r, Logger.None, new CountingTimeProvider());
    }

    [Test]
    public async Task Start_SensorServiceReportsNull_StaysUnknown() {
        var conn = $"hw{Guid.NewGuid():N}";
        await using var svc = NewFakeService(conn);
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };

        await svc.StartAsync();
        await Task.Delay(50);

        Assert.That(svc.State.Sensor(conn, 5), Is.Null);
        Assert.That(svc.State.Block("b1"), Is.Null);
        lock (events) Assert.That(events.Where(e => e is SensorChanged or BlockChanged), Is.Empty);
    }

    [Test]
    public async Task Reconnect_FeedsSensorsThatChangedWhileDown() {
        var conn = $"hw{Guid.NewGuid():N}";
        var time = new CountingTimeProvider();
        await using var svc = NewFakeService(conn, s => s.Set(5, false), time);
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };
        await svc.StartAsync();
        Assert.That(svc.State.Block("b1"), Is.False);
        var (fake, sensors) = SensorFakeFactory.Made[conn];

        var armed = time.TimersCreated;
        fake.Fault(new IOException("unplugged"));
        sensors.Set(5, true); // changes while down; no event
        await WaitUntil(() => time.TimersCreated > armed, "reconnect delay armed");
        time.Advance(ConnectionBase.Backoff[0]);

        await WaitUntil(() => svc.State.Block("b1") == true, "block occupied after reconnect");
        Assert.That(svc.State.Sensor(conn, 5), Is.True);
        lock (events) Assert.That(events.OfType<BlockChanged>().Select(b => b.Occupied), Is.EqualTo(new bool?[] { false, null, true }));
    }

    [Test]
    public async Task Service_ConnectionFault_BlockGoesUnknown_ThenRecovers() {
        var config = new RailwayConfig {
            Connections = [new ConnectionConfig { Name = "simA", Plugin = "Simulator" }],
            Sensors = [new SensorConfig("s1", "simA", 4, null), new SensorConfig("s2", "simA", null, "1:6")],
            Blocks = [new BlockConfig("block-1", ["s1", "s2"])]
        };
        await using var svc = NewService(config);
        await svc.StartAsync();
        Assert.That(svc.State.Block("block-1"), Is.False);
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => { lock (events) events.Add(e); };

        svc.Connections["simA"].GetService<ISimulatorControl>().InjectFault("unplugged");

        await WaitUntil(() => svc.State.Block("block-1") is null, "block unknown after fault");
        Assert.That(svc.State.Sensor("simA", 4), Is.Null);
        lock (events) Assert.That(events.OfType<BlockChanged>().Select(b => (b.BlockId, b.Occupied)), Is.EqualTo(new[] { ("block-1", (bool?)null) }));

        // The simulator reconnects on the real clock (first backoff step), then re-reads its sensors.
        await WaitUntil(() => svc.State.Block("block-1") == false, "block clear after reconnect", TimeSpan.FromSeconds(10));
    }

    [Test]
    public async Task FaultDuringSensorRead_DoesNotRefeedStaleValues() {
        var conn = $"hw{Guid.NewGuid():N}";
        var reading = new ManualResetEventSlim();
        var release = new ManualResetEventSlim();
        await using var svc = NewFakeService(conn, s => {
            s.Set(5, false);
            s.OnRead = () => { reading.Set(); release.Wait(Wait); };
        }, new CountingTimeProvider());
        var start = svc.StartAsync();
        Assert.That(reading.Wait(Wait), "sensor read started");

        SensorFakeFactory.Made[conn].Connection.Fault(new IOException("unplugged"));
        await WaitUntil(() => svc.State.Connection(conn) == ConnectionState.Faulted, "faulted");
        release.Set();
        await start.WaitAsync(Wait);
        await Task.Delay(50);

        Assert.That(svc.State.Sensor(conn, 5), Is.Null, "stale cached value not re-fed while faulted");
        Assert.That(svc.State.Block("b1"), Is.Null);
    }

    [Test]
    public async Task FaultAfterConnectedBeforeReadStarts_DoesNotRefeedStaleValues() {
        var conn = $"hw{Guid.NewGuid():N}";
        var time = new CountingTimeProvider();
        SensorFakeFactory.ConnectionSetup[conn] = c => c.FailOpens = 1; // down at start
        await using var svc = NewFakeService(conn, s => s.Set(5, false), time);
        await svc.StartAsync();
        var fake = SensorFakeFactory.Made[conn].Connection;
        Assert.That(fake.State, Is.EqualTo(ConnectionState.Faulted));

        // Subscribed after the service, so on Connected it runs just after the service has queued its sensor read:
        // the fault arrives after Connected but before the queued read gets going.
        var faulted = 0;
        fake.EventRaised += (_, e) => {
            if (e is ConnectionStateChanged { State: ConnectionState.Connected } && Interlocked.Exchange(ref faulted, 1) == 0) {
                fake.Fault(new IOException("unplugged again"));
            }
        };
        await WaitUntil(() => time.TimersCreated >= 1, "reconnect delay armed");
        time.Advance(ConnectionBase.Backoff[0]);
        await WaitUntil(() => Volatile.Read(ref faulted) == 1 && svc.State.Connection(conn) == ConnectionState.Faulted, "reconnected then faulted");
        await Task.Delay(100);

        Assert.That(svc.State.Sensor(conn, 5), Is.Null, "a read queued before the loss must not feed the pre-loss value");
        Assert.That(svc.State.Block("b1"), Is.Null);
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
