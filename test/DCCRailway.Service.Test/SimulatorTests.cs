using System.Diagnostics;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

[TestFixture]
public class SimulatorTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    // Continuations after FakeTimeProvider.Advance may run on another thread: poll briefly for the condition.
    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    private static SimulatorConnection NewSim(TimeProvider? time = null, Dictionary<string, string>? options = null) =>
        new(new ConnectionConfig { Name = "sim", Plugin = "Simulator", Options = options ?? new Dictionary<string, string>() },
            Logger.None, time ?? new CountingTimeProvider());

    private static List<T> Record<T>(IConnection conn) where T : RailwayEvent {
        var events = new List<T>();
        conn.EventRaised += (_, e) => {
            if (e is T t) lock (events) events.Add(t);
        };
        return events;
    }

    private static T[] Snapshot<T>(List<T> events) {
        lock (events) return events.ToArray();
    }

    [Test]
    public async Task Turnout_RaisesTurnoutChanged() {
        await using var sim = NewSim();
        await sim.ConnectAsync();
        var events = Record<TurnoutChanged>(sim);

        await sim.GetService<ITurnoutService>().SetTurnoutAsync(12, DCCTurnoutState.Thrown).WaitAsync(Wait);

        var e = Snapshot(events).Single();
        Assert.That((e.Connection, e.Address, e.State), Is.EqualTo(("sim", 12, DCCTurnoutState.Thrown)));
    }

    [Test]
    public async Task Turnout_WithThrowDelay_ReportsAfterDelay() {
        var time = new CountingTimeProvider();
        await using var sim = NewSim(time, new Dictionary<string, string> { ["throwDelayMs"] = "500" });
        await sim.ConnectAsync();
        var events = Record<TurnoutChanged>(sim);
        var before = time.TimersCreated;

        await sim.GetService<ITurnoutService>().SetTurnoutAsync(12, DCCTurnoutState.Thrown).WaitAsync(Wait);
        await WaitUntil(() => time.TimersCreated > before, "throw delay armed");
        time.Advance(TimeSpan.FromMilliseconds(499));
        await Task.Delay(20);
        Assert.That(Snapshot(events), Is.Empty, "not reported before the throw completes");

        time.Advance(TimeSpan.FromMilliseconds(1));
        await WaitUntil(() => Snapshot(events).Length == 1, "reported after 500 ms");
        var e = Snapshot(events).Single();
        Assert.That((e.Connection, e.Address, e.State), Is.EqualTo(("sim", 12, DCCTurnoutState.Thrown)));
    }

    [Test]
    public async Task Turnout_WithThrowDelay_OnlyLatestCommandIsReported() {
        var time = new CountingTimeProvider();
        await using var sim = NewSim(time, new Dictionary<string, string> { ["throwDelayMs"] = "500" });
        await sim.ConnectAsync();
        var events = Record<TurnoutChanged>(sim);
        var turnouts = sim.GetService<ITurnoutService>();
        var before = time.TimersCreated;

        await turnouts.SetTurnoutAsync(12, DCCTurnoutState.Thrown).WaitAsync(Wait);
        await turnouts.SetTurnoutAsync(12, DCCTurnoutState.Closed).WaitAsync(Wait);
        await WaitUntil(() => time.TimersCreated >= before + 2, "both throw delays armed");
        time.Advance(TimeSpan.FromMilliseconds(500));

        await WaitUntil(() => Snapshot(events).Length >= 1, "latest reported");
        await Task.Delay(20);
        Assert.That(Snapshot(events).Select(e => e.State), Is.EqualTo(new[] { DCCTurnoutState.Closed }));
    }

    [Test]
    public async Task Turnout_WithThrowDelay_CallerCancellationDoesNotLoseReport() {
        var time = new CountingTimeProvider();
        await using var sim = NewSim(time, new Dictionary<string, string> { ["throwDelayMs"] = "500" });
        await sim.ConnectAsync();
        var events = Record<TurnoutChanged>(sim);
        using var cts = new CancellationTokenSource();
        var before = time.TimersCreated;

        await sim.GetService<ITurnoutService>().SetTurnoutAsync(12, DCCTurnoutState.Thrown, cts.Token).WaitAsync(Wait);
        await cts.CancelAsync();
        await WaitUntil(() => time.TimersCreated > before, "throw delay armed");
        time.Advance(TimeSpan.FromMilliseconds(500));

        await WaitUntil(() => Snapshot(events).Length == 1, "reported despite caller cancellation");
    }

    [Test]
    public async Task Turnout_WithThrowDelay_FaultDuringThrowDropsReport() {
        var time = new CountingTimeProvider();
        await using var sim = NewSim(time, new Dictionary<string, string> { ["throwDelayMs"] = "500" });
        await sim.ConnectAsync();
        var events = Record<TurnoutChanged>(sim);
        var before = time.TimersCreated;

        await sim.GetService<ITurnoutService>().SetTurnoutAsync(12, DCCTurnoutState.Thrown).WaitAsync(Wait);
        await WaitUntil(() => time.TimersCreated > before, "throw delay armed");
        sim.GetService<ISimulatorControl>().InjectFault("unplugged");
        time.Advance(TimeSpan.FromMilliseconds(500));
        await Task.Delay(20);

        Assert.That(Snapshot(events), Is.Empty);
    }

    [Test]
    public async Task Light_RaisesLightChanged() {
        await using var sim = NewSim();
        await sim.ConnectAsync();
        var events = Record<LightChanged>(sim);

        await sim.GetService<ILightService>().SetLightAsync(7, true).WaitAsync(Wait);

        var e = Snapshot(events).Single();
        Assert.That((e.Connection, e.Address, e.On), Is.EqualTo(("sim", 7, true)));
    }

    [Test]
    public async Task Signal_RaisesSignalAspectSent() {
        await using var sim = NewSim();
        await sim.ConnectAsync();
        var events = Record<SignalAspectSent>(sim);

        await sim.GetService<ISignalService>().SetAspectAsync(20, 2).WaitAsync(Wait);

        var e = Snapshot(events).Single();
        Assert.That((e.Connection, e.Address, e.Aspect), Is.EqualTo(("sim", 20, (byte)2)));
    }

    [Test]
    public async Task Power_RaisesPowerChanged() {
        await using var sim = NewSim();
        await sim.ConnectAsync();
        var events = Record<PowerChanged>(sim);

        await sim.GetService<IPowerService>().SetPowerAsync(true).WaitAsync(Wait);

        var e = Snapshot(events).Single();
        Assert.That((e.Connection, e.On), Is.EqualTo(("sim", true)));
    }

    [Test]
    public async Task Signal_InvalidAspect_Throws() {
        await using var sim = NewSim();
        await sim.ConnectAsync();
        var signals = sim.GetService<ISignalService>();

        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => signals.SetAspectAsync(20, 16));
        Assert.DoesNotThrowAsync(() => signals.SetAspectAsync(20, 30).WaitAsync(Wait));
        Assert.DoesNotThrowAsync(() => signals.SetAspectAsync(20, 31).WaitAsync(Wait));
    }

    [Test]
    public async Task Speed_OutOfRange_Throws() {
        await using var sim = NewSim();
        await sim.ConnectAsync();
        var throttle = sim.GetService<IThrottleService>();
        var loco = new DCCAddress(3, DCCAddressType.Short);

        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => throttle.SetSpeedAsync(loco, 127, DCCDirection.Forward));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => throttle.SetSpeedAsync(loco, -1, DCCDirection.Forward));
        Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => throttle.SetFunctionAsync(loco, 29, true));
    }

    [Test]
    public async Task Speed_NoMomentum_SingleReportedEvent() {
        await using var sim = NewSim();
        await sim.ConnectAsync();
        var events = Record<LocoStateChanged>(sim);
        var loco = new DCCAddress(3, DCCAddressType.Short);

        await sim.GetService<IThrottleService>().SetSpeedAsync(loco, 40, DCCDirection.Reverse).WaitAsync(Wait);

        var e = Snapshot(events).Single();
        Assert.That((e.Connection, e.Address.Address, e.Speed, e.Direction, e.Source),
            Is.EqualTo(("sim", 3, 40, DCCDirection.Reverse, LocoStateSource.Reported)));
    }

    [Test]
    public async Task Speed_WithMomentum_RampsAndReportsReported() {
        var time = new CountingTimeProvider();
        await using var sim = NewSim(time, new Dictionary<string, string> { ["momentumMsPerStep"] = "1" });
        await sim.ConnectAsync();
        var events = Record<LocoStateChanged>(sim);
        var loco = new DCCAddress(3, DCCAddressType.Short);

        var before = time.TimersCreated;
        await sim.GetService<IThrottleService>().SetSpeedAsync(loco, 5, DCCDirection.Forward).WaitAsync(Wait);

        for (var step = 1; step <= 5; step++) {
            var armed = before + step;
            await WaitUntil(() => time.TimersCreated >= armed, $"step {step} delay armed");
            time.Advance(TimeSpan.FromMilliseconds(1));
            var count = step;
            await WaitUntil(() => Snapshot(events).Length >= count, $"step {step} reported");
        }

        var all = Snapshot(events);
        Assert.That(all.Select(e => e.Speed), Is.EqualTo(new[] { 1, 2, 3, 4, 5 }));
        Assert.That(all.Select(e => e.Source), Is.All.EqualTo(LocoStateSource.Reported));
        Assert.That(all.Select(e => e.Connection), Is.All.EqualTo("sim"));
    }

    [Test]
    public async Task Momentum_DoesNotBlockQueue_AndNewerSpeedSupersedes() {
        var time = new CountingTimeProvider();
        await using var sim = NewSim(time, new Dictionary<string, string> { ["momentumMsPerStep"] = "1000" });
        await sim.ConnectAsync();
        var events = Record<LocoStateChanged>(sim);
        var throttle = sim.GetService<IThrottleService>();
        var loco = new DCCAddress(3, DCCAddressType.Short);
        var timers = time.TimersCreated;

        async Task Step(int expectedEvents) {
            var armed = ++timers;
            await WaitUntil(() => time.TimersCreated >= armed, $"delay {armed} armed");
            time.Advance(TimeSpan.FromSeconds(1));
            await WaitUntil(() => Snapshot(events).Length >= expectedEvents, $"{expectedEvents} loco events");
        }

        await throttle.SetSpeedAsync(loco, 100, DCCDirection.Forward).WaitAsync(Wait);
        // The ramp is in progress, but other commands still flow through the queue.
        await sim.GetService<ITurnoutService>().SetTurnoutAsync(1, DCCTurnoutState.Closed).WaitAsync(Wait);
        await Step(1);
        await Step(2);

        // Let the old ramp arm its next delay first, so the timer count stays deterministic.
        var oldRampArmed = ++timers;
        await WaitUntil(() => time.TimersCreated >= oldRampArmed, "old ramp's next delay armed");
        await throttle.SetSpeedAsync(loco, 0, DCCDirection.Forward).WaitAsync(Wait);
        await Step(3);
        await Step(4);
        for (var i = 0; i < 5; i++) time.Advance(TimeSpan.FromSeconds(1));
        await Task.Delay(50);

        Assert.That(Snapshot(events).Select(e => e.Speed), Is.EqualTo(new[] { 1, 2, 1, 0 }));
    }

    [Test]
    public async Task Function_KeepsPerLocoMap() {
        await using var sim = NewSim();
        await sim.ConnectAsync();
        var events = Record<LocoStateChanged>(sim);
        var throttle = sim.GetService<IThrottleService>();
        var loco = new DCCAddress(3, DCCAddressType.Short);

        await throttle.SetFunctionAsync(loco, 0, true).WaitAsync(Wait);
        await throttle.SetFunctionAsync(loco, 28, true).WaitAsync(Wait);

        var last = Snapshot(events).Last();
        Assert.That(last.Functions[0], Is.True);
        Assert.That(last.Functions[28], Is.True);
        Assert.That(last.Functions[1], Is.False);
        Assert.That(last.Source, Is.EqualTo(LocoStateSource.Reported));
    }

    [Test]
    public async Task SetSensor_OnlyRaisesOnChange() {
        await using var sim = NewSim();
        await sim.ConnectAsync();
        var events = Record<SensorChanged>(sim);
        Assert.That(sim.TryGetService<ISimulatorControl>(out var control), Is.True);

        control!.SetSensor(50, true);
        control.SetSensor(50, true);

        var e = Snapshot(events).Single();
        Assert.That((e.Connection, e.Number, e.Active), Is.EqualTo(("sim", 50, true)));
        Assert.That(sim.GetService<ISensorService>().GetSensor(50), Is.True);
        Assert.That(sim.GetService<ISensorService>().Sensors[50], Is.True);
    }

    [Test]
    public async Task Sensors_StartClear_NeverSetReadsFalse_ListsOnlySet() {
        await using var sim = NewSim();
        await sim.ConnectAsync();
        var events = Record<SensorChanged>(sim);
        var sensors = sim.GetService<ISensorService>();

        Assert.That(sensors.GetSensor(7), Is.False, "a simulated layout starts all clear");
        Assert.That(sensors.Sensors, Is.Empty, "Sensors lists only explicitly set sensors");

        sim.GetService<ISimulatorControl>().SetSensor(7, false);
        Assert.That(Snapshot(events), Is.Empty, "clearing an already-clear sensor is not a change");
        Assert.That(sensors.Sensors[7], Is.False);
    }

    [Test]
    public async Task RandomSensors_TogglesListedSensorEveryTwoSeconds() {
        var time = new CountingTimeProvider();
        await using var sim = NewSim(time, new Dictionary<string, string> { ["randomSensors"] = "4:3" });
        var events = Record<SensorChanged>(sim);
        await sim.ConnectAsync();
        Assert.That(time.TimersCreated, Is.EqualTo(1), "poller delay armed");

        time.Advance(TimeSpan.FromSeconds(2));
        await WaitUntil(() => Snapshot(events).Length == 1, "first toggle");
        await WaitUntil(() => time.TimersCreated == 2, "poller re-armed");
        time.Advance(TimeSpan.FromSeconds(2));
        await WaitUntil(() => Snapshot(events).Length == 2, "second toggle");

        Assert.That(Snapshot(events).Select(e => (e.Number, e.Active)), Is.EqualTo(new[] { (50, true), (50, false) }));
    }

    [Test]
    public async Task InjectFault_ThenReconnects() {
        var time = new CountingTimeProvider();
        await using var sim = NewSim(time);
        await sim.ConnectAsync();
        var states = Record<ConnectionStateChanged>(sim);

        sim.GetService<ISimulatorControl>().InjectFault("unplugged");

        Assert.That(sim.State, Is.EqualTo(ConnectionState.Faulted));
        Assert.That(Snapshot(states)[0].Reason, Is.EqualTo("unplugged"));

        time.Advance(TimeSpan.FromSeconds(1));
        await WaitUntil(() => sim.State == ConnectionState.Connected, "reconnected after 1 s");
        await sim.GetService<IPowerService>().SetPowerAsync(true).WaitAsync(Wait);
    }

    [Test]
    public void Factory_ResolvesViaVirtualAlias() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(SimulatorFactory));

        Assert.That(registry.TryGet("virtual", out var info), Is.True);
        Assert.That(info!.Name, Is.EqualTo("Simulator"));
        Assert.That(info.Services, Is.EquivalentTo(new[] {
            typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
            typeof(ILightService), typeof(ISignalService), typeof(ISensorService)
        }));
    }

    [Test]
    public async Task Factory_CreatesConnectedSimulator() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(SimulatorFactory));
        await using var conn = registry.Create(new ConnectionConfig { Name = "sim", Plugin = "Virtual" });

        await conn.ConnectAsync();

        Assert.That(conn.State, Is.EqualTo(ConnectionState.Connected));
        foreach (var service in new[] { typeof(IPowerService), typeof(IThrottleService), typeof(ITurnoutService),
                     typeof(ILightService), typeof(ISignalService), typeof(ISensorService), typeof(ISimulatorControl) }) {
            Assert.That(conn.Services, Does.Contain(service));
        }
    }
}
