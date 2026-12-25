using System.Diagnostics;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

[TestFixture]
public class RailwayServiceTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    private static ConnectionPluginRegistry Registry() {
        var r = new ConnectionPluginRegistry(Logger.None);
        r.Register(typeof(SimulatorFactory));
        return r;
    }

    private static ConnectionConfig Conn(string name, string plugin = "Simulator") => new() { Name = name, Plugin = plugin };

    private static RailwayConfig Layout(params ConnectionConfig[] extra) => new() {
        Connections = [Conn("simA"), Conn("simB"), ..extra],
        DefaultThrottleConnection = "simA",
        Locos = [new LocoConfig("loco-a", 3, "simA"), new LocoConfig("loco-b", 3204, "simB")],
        Turnouts = [new TurnoutConfig("yard-1", "simB", 5), new TurnoutConfig("main-1", "simA", 7)],
        Lights = [new LightConfig("platform", "simA", 20), new LightConfig("lamp", "simA", 21, Invert: true)]
    };

    private static RailwayService NewService(RailwayConfig? config = null) =>
        new(config ?? Layout(), Registry(), Logger.None, new CountingTimeProvider());

    private static List<RailwayEvent> Record(RailwayService svc) {
        var events = new List<RailwayEvent>();
        svc.EventRaised += (_, e) => {
            lock (events) events.Add(e);
        };
        return events;
    }

    private static T[] Snapshot<T>(List<RailwayEvent> events) {
        lock (events) return events.OfType<T>().ToArray();
    }

    [Test]
    public async Task Turnout_ById_RoutesToItsConnection() {
        await using var svc = NewService();
        await svc.StartAsync();
        var events = Record(svc);

        await svc.SetTurnoutAsync("yard-1", DCCTurnoutState.Thrown).WaitAsync(Wait);

        var e = Snapshot<TurnoutChanged>(events).Single();
        Assert.That((e.Connection, e.Address, e.State, e.EntityId), Is.EqualTo(("simB", 5, DCCTurnoutState.Thrown, "yard-1")));
        Assert.That(svc.State.Turnout("simB", 5), Is.EqualTo(DCCTurnoutState.Thrown));
    }

    [Test]
    public async Task Raw_Address_Works() {
        await using var svc = NewService();
        await svc.StartAsync();
        var events = Record(svc);

        await svc.SetTurnoutAsync("simA:12", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await svc.SetTurnoutAsync("simA:7", DCCTurnoutState.Closed).WaitAsync(Wait);

        var e = Snapshot<TurnoutChanged>(events);
        Assert.Multiple(() => {
            Assert.That((e[0].Connection, e[0].Address, e[0].EntityId), Is.EqualTo(("simA", 12, (string?)null)));
            Assert.That(e[1].EntityId, Is.EqualTo("main-1"), "raw address of a configured turnout still gets its id");
            Assert.That(svc.State.Turnout("simA", 12), Is.EqualTo(DCCTurnoutState.Thrown));
        });
    }

    [Test]
    public async Task WrongKind_Throws() {
        await using var svc = NewService();
        await svc.StartAsync();

        var wrong = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetTurnoutAsync("platform", DCCTurnoutState.Thrown));
        var unknown = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetTurnoutAsync("x", DCCTurnoutState.Thrown));
        var noConn = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetTurnoutAsync("simZ:1", DCCTurnoutState.Thrown));
        var wrongLoco = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetLightAsync("loco-a", true));

        Assert.Multiple(() => {
            Assert.That(wrong!.Message, Is.EqualTo("'platform' is a light, not a turnout"));
            Assert.That(unknown!.Message, Is.EqualTo("no turnout called 'x'"));
            Assert.That(noConn!.Message, Is.EqualTo("no connection called 'simZ'"));
            Assert.That(wrongLoco!.Message, Is.EqualTo("'loco-a' is a loco, not a light"));
        });
    }

    private static RailwayConfig RosterLayout() {
        var config = Layout();
        return new RailwayConfig {
            Connections = config.Connections, DefaultThrottleConnection = "simA",
            Locos = [new LocoConfig("loco-a", 3, "simA") { Functions = [new LocoFunction(0, "Light"), new LocoFunction(1, "Bell")] }]
        };
    }

    [Test]
    public async Task LocoFunction_ByLabel_SendsNumber() {
        await using var svc = NewService(RosterLayout());
        await svc.StartAsync();

        await svc.SetLocoFunctionAsync("loco-a", "Bell", true).WaitAsync(Wait);
        await svc.SetLocoFunctionAsync("loco-a", "0", true).WaitAsync(Wait);

        var state = svc.State.Loco("simA", new DCCAddress(3, DCCAddressType.Short));
        Assert.That((state!.Functions[1], state.Functions[0]), Is.EqualTo((true, true)));
    }

    [TestCase("loco-a", "horn", "loco 'loco-a' has no function 'horn'")]
    [TestCase("3", "bell", "loco '3' has no function 'bell'")]
    public async Task LocoFunction_UnknownLabel_Throws(string loco, string label, string message) {
        await using var svc = NewService(RosterLayout());
        await svc.StartAsync();

        var ex = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetLocoFunctionAsync(loco, label, true));
        Assert.That(ex!.Message, Is.EqualTo(message));
    }

    [Test]
    public async Task SameAddress_TwoConnections_StateSeparate() {
        await using var svc = NewService();
        await svc.StartAsync();

        await svc.SetTurnoutAsync("simA:12", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await svc.SetTurnoutAsync("simB:12", DCCTurnoutState.Closed).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(svc.State.Turnout("simA", 12), Is.EqualTo(DCCTurnoutState.Thrown));
            Assert.That(svc.State.Turnout("simB", 12), Is.EqualTo(DCCTurnoutState.Closed));
        });
    }

    [Test]
    public async Task Loco_ByNumber_UsesDefaultThrottleConnection() {
        await using var svc = NewService();
        await svc.StartAsync();
        var events = Record(svc);

        await svc.SetLocoSpeedAsync("3", 40, DCCDirection.Reverse).WaitAsync(Wait);
        await svc.SetLocoFunctionAsync("3", 1, true).WaitAsync(Wait);

        var e = Snapshot<LocoStateChanged>(events);
        Assert.Multiple(() => {
            Assert.That(e.Select(x => x.Connection), Is.All.EqualTo("simA"));
            Assert.That(e[0].Address.Address, Is.EqualTo(3));
            Assert.That(e[0].Address.AddressType, Is.EqualTo(DCCAddressType.Short));
            Assert.That(e[0].EntityId, Is.EqualTo("loco-a"), "short 3 on simA is the configured loco-a");
            var state = svc.State.Loco("simA", new DCCAddress(3, DCCAddressType.Short));
            Assert.That((state!.Speed, state.Direction, state.Functions[1]), Is.EqualTo((40, DCCDirection.Reverse, true)));
            Assert.That(svc.State.Loco("simA", new DCCAddress(3, DCCAddressType.Long)), Is.Null, "long 3 is a different loco");
        });
    }

    [Test]
    public async Task Loco_ByNumber_NoDefaultThrottleConnection_Throws() {
        await using var svc = NewService(Layout() with { DefaultThrottleConnection = null });
        await svc.StartAsync();

        var ex = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetLocoSpeedAsync("3", 10, DCCDirection.Forward));
        Assert.That(ex!.Message, Does.Contain("defaultThrottleConnection"));
    }

    [Test]
    public async Task Light_Invert_SendsOppositeState() {
        await using var svc = NewService();
        await svc.StartAsync();
        var sent = new List<LightChanged>();
        svc.Connections["simA"].EventRaised += (_, e) => {
            if (e is LightChanged l) lock (sent) sent.Add(l);
        };
        var events = Record(svc);

        await svc.SetLightAsync("lamp", true).WaitAsync(Wait);
        await svc.SetLightAsync("platform", true).WaitAsync(Wait);

        var e = Snapshot<LightChanged>(events);
        LightChanged[] raw;
        lock (sent) raw = sent.ToArray();
        Assert.Multiple(() => {
            Assert.That((raw[0].Address, raw[0].On), Is.EqualTo((21, false)), "the hardware is sent the opposite state");
            Assert.That((e[0].Address, e[0].On, e[0].EntityId), Is.EqualTo((21, true, "lamp")), "event carries the logical state");
            Assert.That(svc.State.Light("simA", 21), Is.True, "state holds the logical state");
            Assert.That((e[1].Address, e[1].On, e[1].EntityId), Is.EqualTo((20, true, "platform")));
            Assert.That(svc.State.Light("simA", 20), Is.True);
        });
    }

    [Test]
    public async Task Loco_ConfiguredLong_Below128_UsesLongAddress() {
        await using var svc = NewService(Layout() with { Locos = [new LocoConfig("switcher", 3, "simA", Long: true)] });
        await svc.StartAsync();
        var events = Record(svc);

        await svc.SetLocoSpeedAsync("switcher", 10, DCCDirection.Forward).WaitAsync(Wait);

        var e = Snapshot<LocoStateChanged>(events).Single();
        Assert.That((e.Address.Address, e.Address.AddressType, e.EntityId), Is.EqualTo((3, DCCAddressType.Long, "switcher")));
    }

    [Test]
    public async Task Loco_ConfiguredAddressOutOfRange_Throws() {
        await using var svc = NewService(Layout() with { Locos = [new LocoConfig("broadcast", 0, "simA")] });
        await svc.StartAsync();

        var ex = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetLocoSpeedAsync("broadcast", 10, DCCDirection.Forward));
        Assert.That(ex!.Message, Is.EqualTo("loco 'broadcast' has no DCC address yet: give it one on its page"));
    }

    [Test]
    public async Task ConnectionReason_FaultedThenConnected() {
        await using var svc = NewService();
        await svc.StartAsync();

        svc.Connections["simA"].GetService<ISimulatorControl>().InjectFault("unplugged");

        Assert.That(svc.State.ConnectionReason("simA"), Is.EqualTo("unplugged"));
    }

    [TestCase("0")]
    [TestCase("10000")]
    [TestCase("simA:0")]
    public async Task Loco_AddressOutOfRange_Throws(string loco) {
        await using var svc = NewService();
        await svc.StartAsync();

        var ex = Assert.ThrowsAsync<UnknownEntityException>(() => svc.SetLocoSpeedAsync(loco, 10, DCCDirection.Forward));
        Assert.That(ex!.Message, Does.StartWith("loco address must be 1-9999, got "));
    }

    [Test]
    public async Task StopLoco_KeepsDirection() {
        await using var svc = NewService();
        await svc.StartAsync();

        await svc.SetLocoSpeedAsync("loco-b", 60, DCCDirection.Reverse).WaitAsync(Wait);
        await svc.StopLocoAsync("loco-b").WaitAsync(Wait);

        var state = svc.State.Loco("simB", new DCCAddress(3204, DCCAddressType.Long));
        Assert.That((state!.Speed, state.Direction), Is.EqualTo((0, DCCDirection.Reverse)));
    }

    [Test]
    public async Task LocoSpeed_NoDirection_KeepsLastDirection() {
        await using var svc = NewService();
        await svc.StartAsync();

        await svc.SetLocoSpeedAsync("loco-b", 60, DCCDirection.Reverse).WaitAsync(Wait);
        await svc.SetLocoSpeedAsync("loco-b", 20, null).WaitAsync(Wait);

        var state = svc.State.Loco("simB", new DCCAddress(3204, DCCAddressType.Long));
        Assert.That((state!.Speed, state.Direction), Is.EqualTo((20, DCCDirection.Reverse)));
    }

    [Test]
    public async Task LocoSpeed_NoDirection_UnknownLoco_GoesForward() {
        await using var svc = NewService();
        await svc.StartAsync();

        await svc.SetLocoSpeedAsync("loco-b", 20, null).WaitAsync(Wait);

        var state = svc.State.Loco("simB", new DCCAddress(3204, DCCAddressType.Long));
        Assert.That((state!.Speed, state.Direction), Is.EqualTo((20, DCCDirection.Forward)));
    }

    [Test]
    public async Task EStop_StopsKnownLocos_NoPowerCut() {
        await using var svc = NewService();
        await svc.StartAsync();
        await svc.SetPowerAsync(true).WaitAsync(Wait);
        await svc.SetLocoSpeedAsync("loco-a", 50, DCCDirection.Forward).WaitAsync(Wait);
        await svc.SetLocoSpeedAsync("loco-b", 40, DCCDirection.Reverse).WaitAsync(Wait);
        await svc.SetLocoSpeedAsync("simB:77", 30, DCCDirection.Forward).WaitAsync(Wait); // commanded, not configured
        var events = Record(svc);

        await svc.EmergencyStopAllAsync(cutPower: false).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(svc.State.Loco("simA", new DCCAddress(3, DCCAddressType.Short))!.Speed, Is.Zero);
            var b = svc.State.Loco("simB", new DCCAddress(3204, DCCAddressType.Long))!;
            Assert.That((b.Speed, b.Direction), Is.EqualTo((0, DCCDirection.Reverse)));
            Assert.That(svc.State.Loco("simB", new DCCAddress(77, DCCAddressType.Short))!.Speed, Is.Zero);
            Assert.That(svc.State.Loco("simB", new DCCAddress(3, DCCAddressType.Short))?.Speed, Is.Zero,
                "loco-a (configured on simA) is e-stopped on simB too");
            Assert.That(svc.State.Loco("simA", new DCCAddress(77, DCCAddressType.Short))?.Speed, Is.Zero,
                "simB:77 (commanded on simB) is e-stopped on simA too");
            Assert.That(svc.State.Power("simA"), Is.True);
            Assert.That(svc.State.Power("simB"), Is.True);
            Assert.That(Snapshot<PowerChanged>(events), Is.Empty);
            Assert.That(Snapshot<CommandFailed>(events), Is.Empty);
        });
    }

    [Test]
    public async Task EStop_CutPower_TurnsPowerOff() {
        await using var svc = NewService();
        await svc.StartAsync();
        await svc.SetPowerAsync(true).WaitAsync(Wait);
        await svc.SetLocoSpeedAsync("loco-a", 50, DCCDirection.Forward).WaitAsync(Wait);

        await svc.EmergencyStopAllAsync(cutPower: true).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(svc.State.Loco("simA", new DCCAddress(3, DCCAddressType.Short))!.Speed, Is.Zero);
            Assert.That(svc.State.Power("simA"), Is.False);
            Assert.That(svc.State.Power("simB"), Is.False);
        });
    }

    [Test]
    public async Task EStop_CutPower_NoLocos_StillCutsPowerEverywhere() {
        await using var svc = NewService(Layout(Conn("simC")) with { Locos = [] });
        await svc.StartAsync();
        await svc.SetPowerAsync(true).WaitAsync(Wait);
        var events = Record(svc);

        await svc.EmergencyStopAllAsync(cutPower: true).WaitAsync(Wait);

        Assert.Multiple(() => {
            Assert.That(svc.State.Power("simA"), Is.False);
            Assert.That(svc.State.Power("simB"), Is.False);
            Assert.That(svc.State.Power("simC"), Is.False);
            Assert.That(Snapshot<LocoStateChanged>(events), Is.Empty, "no locos known, none sent");
            Assert.That(Snapshot<CommandFailed>(events), Is.Empty);
        });
    }

    [Test]
    public async Task EStop_FaultedConnection_ReportsCommandFailed_OthersStillStopped() {
        await using var svc = NewService();
        await svc.StartAsync();
        await svc.SetPowerAsync(true).WaitAsync(Wait);
        await svc.SetLocoSpeedAsync("loco-b", 40, DCCDirection.Forward).WaitAsync(Wait);
        var events = Record(svc);
        svc.Connections["simA"].GetService<ISimulatorControl>().InjectFault("unplugged");

        await svc.EmergencyStopAllAsync(cutPower: true).WaitAsync(Wait);

        var failed = Snapshot<CommandFailed>(events);
        Assert.Multiple(() => {
            Assert.That(svc.State.Loco("simB", new DCCAddress(3204, DCCAddressType.Long))!.Speed, Is.Zero);
            Assert.That(svc.State.Power("simB"), Is.False);
            Assert.That(failed.Select(f => f.Connection), Is.All.EqualTo("simA"));
            Assert.That(failed.Select(f => f.Command), Is.EquivalentTo(new[] { "estop", "power off" }),
                "one for the connection's e-stop, one for its power cut");
        });
    }

    [Test]
    public async Task BadConnection_OthersStillStart() {
        await using var svc = NewService(Layout(Conn("bad", "Nope")));
        var events = Record(svc);

        await svc.StartAsync().WaitAsync(Wait);

        var bad = Snapshot<ConnectionStateChanged>(events).Where(e => e.Connection == "bad").ToArray();
        Assert.Multiple(() => {
            Assert.That(svc.Connections["simA"].State, Is.EqualTo(ConnectionState.Connected));
            Assert.That(svc.Connections["simB"].State, Is.EqualTo(ConnectionState.Connected));
            Assert.That(svc.State.Connection("simA"), Is.EqualTo(ConnectionState.Connected));
            Assert.That(svc.State.Connection("bad"), Is.EqualTo(ConnectionState.Faulted));
            Assert.That(bad, Has.Length.EqualTo(1));
            Assert.That(bad[0].State, Is.EqualTo(ConnectionState.Faulted));
            Assert.That(bad[0].Reason, Does.Contain("Unknown plugin 'Nope'"));
            Assert.That(svc.State.ConnectionReason("bad"), Does.Contain("Unknown plugin 'Nope'"));
            Assert.That(svc.State.ConnectionReason("simA"), Is.Null);
        });
        var ex = Assert.ThrowsAsync<ConnectionUnavailableException>(() => svc.SetTurnoutAsync("bad:1", DCCTurnoutState.Thrown));
        Assert.That(ex!.Message, Does.Contain("Unknown plugin 'Nope'"));
    }

    [Test]
    public async Task FaultOnOne_OtherKeepsWorking() {
        await using var svc = NewService();
        await svc.StartAsync();

        svc.Connections["simA"].GetService<ISimulatorControl>().InjectFault("unplugged");

        Assert.That(svc.State.Connection("simA"), Is.EqualTo(ConnectionState.Faulted));
        await svc.SetTurnoutAsync("simB:1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        Assert.That(svc.State.Turnout("simB", 1), Is.EqualTo(DCCTurnoutState.Thrown));
        Assert.ThrowsAsync<ConnectionUnavailableException>(() => svc.SetTurnoutAsync("simA:1", DCCTurnoutState.Thrown));
    }

    [Test]
    public async Task ReadEventsAsync_TwoReaders_BothGetEvents() {
        await using var svc = NewService();
        await svc.StartAsync();
        using var cts = new CancellationTokenSource(Wait);

        var first = Collect(svc.ReadEventsAsync(cts.Token), 3);
        var second = Collect(svc.ReadEventsAsync(cts.Token), 3);
        Assert.That(svc.ReaderCount, Is.EqualTo(2));

        await svc.SetTurnoutAsync("yard-1", DCCTurnoutState.Thrown).WaitAsync(Wait);
        await svc.SetLightAsync("platform", true).WaitAsync(Wait);

        foreach (var reader in new[] { await first, await second }) {
            Assert.That(reader[0], Is.TypeOf<TurnoutChanged>().With.Property("EntityId").EqualTo("yard-1"));
            Assert.That(reader[1], Is.TypeOf<TurnoutPositionChanged>().With.Property("TurnoutId").EqualTo("yard-1"));
            Assert.That(reader[2], Is.TypeOf<LightChanged>().With.Property("EntityId").EqualTo("platform"));
        }
        await WaitUntil(() => svc.ReaderCount == 0, "readers removed once their enumeration ends");
    }

    [Test]
    public async Task ReadEventsAsync_CancelledBeforeEnumeration_ReaderRemoved() {
        await using var svc = NewService();
        await svc.StartAsync();
        using var cts = new CancellationTokenSource();

        _ = svc.ReadEventsAsync(cts.Token); // never enumerated
        Assert.That(svc.ReaderCount, Is.EqualTo(1));
        await cts.CancelAsync();

        Assert.That(svc.ReaderCount, Is.Zero);
    }

    [Test]
    public async Task ReadEventsAsync_Cancelled_ReaderRemoved() {
        await using var svc = NewService();
        await svc.StartAsync();
        using var cts = new CancellationTokenSource();

        var reading = Collect(svc.ReadEventsAsync(cts.Token), 1);
        await cts.CancelAsync();

        Assert.ThrowsAsync(Is.InstanceOf<OperationCanceledException>(), async () => await reading);
        await WaitUntil(() => svc.ReaderCount == 0, "cancelled reader removed");
    }

    private static async Task<List<RailwayEvent>> Collect(IAsyncEnumerable<RailwayEvent> events, int count) {
        var list = new List<RailwayEvent>();
        await foreach (var e in events) {
            list.Add(e);
            if (list.Count == count) break;
        }
        return list;
    }
}
