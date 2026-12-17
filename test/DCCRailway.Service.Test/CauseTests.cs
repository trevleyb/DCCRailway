using System.Diagnostics;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>Each event says what caused it where that is known: a route, a client, start-up or the layout itself.</summary>
[TestFixture]
public class CauseTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly EventCause WebApp = new(EventCause.Client, "web app");

    private static RailwayConfig Layout(string startup = "none") => new() {
        Connections = [new ConnectionConfig { Id = "sim", Plugin = "Simulator" }],
        Locos = [new LocoConfig("gp9", 3204, "sim")],
        Turnouts = [new TurnoutConfig("t1", "sim", 1, startup), new TurnoutConfig("t2", "sim", 2, "none")],
        Lights = [new LightConfig("l1", "sim", 5)],
        Sensors = [new SensorConfig("s1", "sim", 1, null)],
        Blocks = [new BlockConfig("A", ["s1"])],
        Routes = [new RouteConfig("A-to-B", [new RouteTurnout("t1", "thrown"), new RouteTurnout("t2", "normal")]) { StepMs = 0 }],
    };

    private sealed class Harness : IAsyncDisposable {
        private readonly List<RailwayEvent> _events = [];

        public Harness(RailwayConfig config, TimeProvider? time = null) {
            var registry = new ConnectionPluginRegistry(Logger.None);
            registry.Register(typeof(SimulatorFactory));
            Service = new RailwayService(config, registry, Logger.None, time);
            Service.EventRaised += (_, e) => { lock (_events) _events.Add(e); };
        }

        public RailwayService Service { get; }

        public List<RailwayEvent> Events { get { lock (_events) return _events.ToList(); } }

        public void Clear() { lock (_events) _events.Clear(); }

        public async Task<T> WaitFor<T>(Func<T, bool> match) where T : RailwayEvent {
            var watch = Stopwatch.StartNew();
            while (watch.Elapsed < Wait) {
                if (Events.OfType<T>().LastOrDefault(match) is { } found) return found;
                await Task.Delay(10);
            }
            throw new TimeoutException($"no {typeof(T).Name} as wanted; saw: {string.Join(", ", Events.Select(e => e.GetType().Name))}");
        }

        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }

    private static async Task<Harness> Start(RailwayConfig config, TimeProvider? time = null) {
        var h = new Harness(config, time);
        await h.Service.StartAsync().WaitAsync(Wait);
        return h;
    }

    [Test]
    public async Task A_turnout_set_by_a_client_carries_its_cause() {
        await using var h = await Start(Layout());

        await h.Service.SetTurnoutAsync("t1", DCCTurnoutState.Thrown, default, WebApp);

        var position = await h.WaitFor<TurnoutPositionChanged>(e => e is { TurnoutId: "t1", State: DCCTurnoutState.Thrown });
        Assert.That(position.Cause, Is.EqualTo(WebApp));
        Assert.That(h.Events.OfType<TurnoutChanged>().Last().Cause, Is.EqualTo(WebApp));
    }

    [Test]
    public async Task A_command_without_a_cause_leaves_the_event_without_one() {
        await using var h = await Start(Layout());

        await h.Service.SetTurnoutAsync("t1", DCCTurnoutState.Thrown);

        Assert.That((await h.WaitFor<TurnoutPositionChanged>(e => e.TurnoutId == "t1")).Cause, Is.Null);
    }

    [Test]
    public async Task A_route_marks_its_turnouts_and_its_state_with_the_route() {
        await using var h = await Start(Layout());
        var route = new EventCause(EventCause.Route, "A-to-B");
        h.Clear(); // the route's state published at start was caused by nothing

        await h.Service.SetRouteAsync("A-to-B", default, WebApp);

        await h.WaitFor<RouteStateChanged>(e => e is { RouteId: "A-to-B", State: RouteState.Active });
        var positions = h.Events.OfType<TurnoutPositionChanged>().ToList();
        Assert.That(positions.Select(p => p.TurnoutId), Is.SupersetOf(new[] { "t1", "t2" }));
        Assert.That(positions.Select(p => p.Cause), Has.All.EqualTo(route));
        Assert.That(h.Events.OfType<RouteStateChanged>().Where(r => r.RouteId == "A-to-B").Select(r => r.Cause), Has.All.EqualTo(route));
    }

    [Test]
    public async Task A_route_moved_off_by_a_client_turnout_carries_the_clients_cause() {
        await using var h = await Start(Layout());
        await h.Service.SetRouteAsync("A-to-B");
        await h.WaitFor<RouteStateChanged>(e => e is { RouteId: "A-to-B", State: RouteState.Active });

        await h.Service.SetTurnoutAsync("t1", DCCTurnoutState.Closed, default, WebApp);

        var inactive = await h.WaitFor<RouteStateChanged>(e => e is { RouteId: "A-to-B", State: RouteState.Inactive });
        Assert.That(inactive.Cause, Is.EqualTo(WebApp));
    }

    [Test]
    public async Task Turnouts_set_at_start_carry_startup() {
        var h = new Harness(Layout(startup: "thrown"));
        await using (h) {
            await h.Service.StartAsync().WaitAsync(Wait);

            var position = await h.WaitFor<TurnoutPositionChanged>(e => e is { TurnoutId: "t1", State: DCCTurnoutState.Thrown });
            Assert.That(position.Cause, Is.EqualTo(new EventCause(EventCause.Startup)));
        }
    }

    [Test]
    public async Task A_reset_by_a_client_carries_the_client() {
        await using var h = await Start(Layout(startup: "thrown"));
        await h.WaitFor<TurnoutPositionChanged>(e => e is { TurnoutId: "t1", State: DCCTurnoutState.Thrown });
        await h.Service.SetTurnoutAsync("t1", DCCTurnoutState.Closed);
        await h.WaitFor<TurnoutPositionChanged>(e => e is { TurnoutId: "t1", State: DCCTurnoutState.Closed });

        await h.Service.ResetTurnoutsAsync(null, default, WebApp);

        Assert.That((await h.WaitFor<TurnoutPositionChanged>(e => e is { TurnoutId: "t1", State: DCCTurnoutState.Thrown })).Cause, Is.EqualTo(WebApp));
    }

    [Test]
    public async Task A_sensor_change_with_no_command_carries_hardware() {
        await using var h = await Start(Layout());

        await h.Service.SetSimBlockAsync("A", true);

        var hardware = new EventCause(EventCause.Hardware);
        Assert.That((await h.WaitFor<SensorChanged>(e => e.Active)).Cause, Is.EqualTo(hardware));
        Assert.That((await h.WaitFor<BlockChanged>(e => e is { BlockId: "A", Occupied: true })).Cause, Is.EqualTo(hardware));
    }

    [Test]
    public async Task A_light_and_a_loco_carry_the_client() {
        await using var h = await Start(Layout());

        await h.Service.SetLightAsync("l1", true, default, WebApp);
        await h.Service.SetLocoSpeedAsync("gp9", 20, DCCDirection.Forward, default, WebApp);

        Assert.That((await h.WaitFor<LightChanged>(e => e.On)).Cause, Is.EqualTo(WebApp));
        Assert.That((await h.WaitFor<LocoStateChanged>(e => e.Speed == 20)).Cause, Is.EqualTo(WebApp));
    }

    [Test]
    public async Task Power_carries_the_client() {
        await using var h = await Start(Layout());
        h.Clear();

        await h.Service.SetPowerAsync(false, "sim", default, WebApp);

        Assert.That((await h.WaitFor<PowerChanged>(e => !e.On)).Cause, Is.EqualTo(WebApp));
    }

    [Test]
    public async Task An_expectation_ends_after_the_window() {
        var time = new CountingTimeProvider();
        await using var h = await Start(Layout(), time);
        await h.Service.SetTurnoutAsync("t1", DCCTurnoutState.Thrown, default, WebApp);
        await h.WaitFor<TurnoutPositionChanged>(e => e is { TurnoutId: "t1", State: DCCTurnoutState.Thrown });

        time.Advance(CauseBook.Window + TimeSpan.FromSeconds(1));
        h.Clear();
        await h.Service.SetTurnoutAsync("t1", DCCTurnoutState.Closed);

        Assert.That((await h.WaitFor<TurnoutPositionChanged>(e => e is { TurnoutId: "t1", State: DCCTurnoutState.Closed })).Cause, Is.Null);
    }

    [Test]
    public async Task A_later_command_replaces_the_cause() {
        await using var h = await Start(Layout());
        await h.Service.SetTurnoutAsync("t1", DCCTurnoutState.Thrown, default, WebApp);
        await h.WaitFor<TurnoutPositionChanged>(e => e is { TurnoutId: "t1", State: DCCTurnoutState.Thrown });

        var dcc = new EventCause(EventCause.Client, "dcc");
        await h.Service.SetTurnoutAsync("t1", DCCTurnoutState.Closed, default, dcc);

        Assert.That((await h.WaitFor<TurnoutPositionChanged>(e => e is { TurnoutId: "t1", State: DCCTurnoutState.Closed })).Cause, Is.EqualTo(dcc));
    }

    [Test]
    public void A_cause_already_set_is_kept() {
        var book = new CauseBook(TimeProvider.System);
        var target = new CauseBook.StateTarget("turnout", "sim:1");
        book.Expect(target, WebApp);
        var own = new EventCause(EventCause.Route, "r");

        var stamped = book.Stamp(new TurnoutChanged("sim", 1, DCCTurnoutState.Thrown) { Cause = own }, _ => [target]);

        Assert.That(stamped.Cause, Is.EqualTo(own));
    }
}
