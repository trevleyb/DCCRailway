using System.Diagnostics;
using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>Turning a turntable, and knowing where its bridge is: from the server's commands, the routes, and what is heard.</summary>
[TestFixture]
public class TurntableTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly EventCause WebApp = new(EventCause.Client, "web app");

    private static RailwayConfig Layout() => new() {
        Connections = [
            new ConnectionConfig { Id = "ttc", Plugin = "SensorFake" },
            new ConnectionConfig { Id = "ttpa", Plugin = "FakeListener", Settings = JsonSerializer.SerializeToElement(new { listensTo = "ttc" }) }
        ],
        Turnouts = [new TurnoutConfig("t5", "ttc", 12, "none")],
        Routes = [
            new RouteConfig("to-shed", [new RouteTurnout("t5", "thrown")]),
            new RouteConfig("other", [new RouteTurnout("t5", "thrown")])
        ],
        Turntables = [
            new TurntableConfig("tt") {
                Connection = "ttc",
                Bays = [
                    new TurntableBay(1) { Name = "Main", Angle = 0, Address = 201, State = DCCTurnoutState.Closed },
                    new TurntableBay(2) { Angle = 90, Address = 201, State = DCCTurnoutState.Thrown },
                    new TurntableBay(3) { Name = "Roundhouse 3", Angle = 180, Route = "to-shed" },
                    new TurntableBay(4) { Angle = 270, Address = 201, State = DCCTurnoutState.Thrown }
                ]
            }
        ]
    };

    private sealed class Harness : IAsyncDisposable {
        private readonly List<RailwayEvent> _events = [];

        public Harness() {
            var registry = new ConnectionPluginRegistry(Logger.None);
            registry.Register(typeof(SensorFakeFactory));
            registry.Register(typeof(FakeListenerFactory));
            Service = new RailwayService(Layout(), registry, Logger.None);
            Service.EventRaised += (_, e) => { lock (_events) _events.Add(e); };
        }

        public RailwayService Service { get; }
        public FakeConnection Connection => SensorFakeFactory.Made["ttc"].Connection;
        public FakeTurnouts Turnouts => SensorFakeFactory.Turnouts["ttc"];
        public FakeConnection Analyser => FakeListenerFactory.Made["ttpa"];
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

        public static Task Settle() => Task.Delay(100);

        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }

    private static async Task<Harness> Start() {
        var h = new Harness();
        await h.Service.StartAsync().WaitAsync(Wait);
        return h;
    }

    [Test]
    public async Task The_position_is_not_known_at_first() {
        await using var h = await Start();

        Assert.That(h.Service.TurntableBay("tt"), Is.Null);
        Assert.That(RailwaySnapshots.Of(h.Service, 1).Turntables!.Single(), Is.EqualTo(new TurntableSnapshot("tt", null)));
    }

    [Test]
    public async Task Turning_to_an_address_bay_sends_its_command() {
        await using var h = await Start();

        await h.Service.TurnTurntableAsync("tt", 2, default, WebApp);

        Assert.That(h.Turnouts.Commands, Is.EqualTo(new[] { (201, DCCTurnoutState.Thrown) }));
        var turned = await h.WaitFor<TurntableChanged>(e => e.TurntableId == "tt");
        Assert.That((turned.Bay, turned.Cause, turned.EntityId), Is.EqualTo(((int?)2, WebApp, "tt")));
        Assert.That(RailwaySnapshots.Of(h.Service, 1).Turntables!.Single().Bay, Is.EqualTo(2));
    }

    [Test]
    public async Task Turning_to_a_route_bay_sets_the_route() {
        await using var h = await Start();

        await h.Service.TurnTurntableAsync("tt", 3, default, WebApp);

        await h.WaitFor<RouteStateChanged>(e => e is { RouteId: "to-shed", State: RouteState.Active });
        var turned = await h.WaitFor<TurntableChanged>(e => e.TurntableId == "tt");
        Assert.That((turned.Bay, turned.Cause), Is.EqualTo(((int?)3, WebApp)));
        Assert.That(h.Turnouts.Commands, Is.EqualTo(new[] { (12, DCCTurnoutState.Thrown) }));
    }

    [Test]
    public async Task A_turnout_command_from_elsewhere_moves_it() {
        await using var h = await Start();

        h.Analyser.Publish(new AccessoryHeard("ttpa", 201, DCCTurnoutState.Closed));

        var turned = await h.WaitFor<TurntableChanged>(e => e.TurntableId == "tt");
        Assert.That((turned.Bay, turned.Cause?.Kind), Is.EqualTo(((int?)1, EventCause.Hardware)));
    }

    [Test]
    public async Task The_same_command_twice_names_the_first_bay() {
        await using var h = await Start();

        h.Connection.Publish(new TurnoutChanged("ttc", 201, DCCTurnoutState.Thrown));

        Assert.That((await h.WaitFor<TurntableChanged>(e => e.TurntableId == "tt")).Bay, Is.EqualTo(2));
    }

    [Test] // Ruling, Task 3: the server knows which bay it asked for
    public async Task Turning_to_a_bay_that_shares_its_command_names_that_bay() {
        await using var h = await Start();

        await h.Service.TurnTurntableAsync("tt", 4, default, WebApp);

        Assert.That((await h.WaitFor<TurntableChanged>(e => e.TurntableId == "tt")).Bay, Is.EqualTo(4));
    }

    [Test]
    public async Task An_unknown_bay_is_refused() {
        await using var h = await Start();

        var ex = Assert.ThrowsAsync<ArgumentOutOfRangeException>(() => h.Service.TurnTurntableAsync("tt", 9, default, WebApp));

        Assert.That(ex!.Message, Is.EqualTo("bay 9 is not one of turntable 'tt''s bays"));
        Assert.That(h.Turnouts.Commands, Is.Empty);
    }

    [Test]
    public async Task An_unknown_turntable_is_refused() {
        await using var h = await Start();

        Assert.ThrowsAsync<UnknownEntityException>(() => h.Service.TurnTurntableAsync("nope", 1, default, WebApp));
    }

    [Test] // final review M3: the timeout read "turnout 'turntable 'tt' bay 2' did not answer"
    public async Task A_send_that_never_answers_says_the_turntable() {
        var registry = new ConnectionPluginRegistry(Logger.None);
        registry.Register(typeof(Turnouts.HangFakeFactory));
        var name = $"tthang{Guid.NewGuid():N}";
        Turnouts.HangFakeFactory.HangFromStart[name] = true;
        var layout = new RailwayConfig {
            Connections = [new ConnectionConfig { Id = name, Plugin = "HangFake" }],
            Turntables = [new TurntableConfig("tt") { Connection = name, Bays = [new TurntableBay(2) { Angle = 0, Address = 201, State = DCCTurnoutState.Thrown }] }]
        };
        await using var service = new RailwayService(layout, registry, Logger.None);
        await service.StartAsync().WaitAsync(Wait);

        var ex = Assert.ThrowsAsync<DCCRailway.Service.Turnouts.TurnoutSendTimeoutException>(() => service.TurnTurntableAsync("tt", 2, default, WebApp).WaitAsync(TimeSpan.FromSeconds(10)));

        Assert.That(ex!.Message, Is.EqualTo("turntable 'tt' bay 2 (accessory 201) did not answer within 5 s"));
    }

    [Test]
    public async Task A_lost_connection_forgets_the_position() {
        await using var h = await Start();
        await h.Service.TurnTurntableAsync("tt", 2, default, WebApp);
        await h.WaitFor<TurntableChanged>(e => e.Bay == 2);

        h.Connection.Fault(new IOException("unplugged"));

        await h.WaitFor<TurntableChanged>(e => e is { TurntableId: "tt", Bay: null });
        Assert.That(h.Service.TurntableBay("tt"), Is.Null);
    }

    [Test]
    public async Task A_bay_route_set_another_way_moves_it() {
        await using var h = await Start();

        await h.Service.SetTurnoutAsync("t5", DCCTurnoutState.Thrown, default, WebApp);

        var turned = await h.WaitFor<TurntableChanged>(e => e.TurntableId == "tt");
        Assert.That((turned.Bay, turned.Cause), Is.EqualTo(((int?)3, WebApp)));
    }

    [Test]
    public async Task A_bay_route_set_by_another_route_moves_it() {
        await using var h = await Start();

        await h.Service.SetRouteAsync("other", default, WebApp);

        Assert.That((await h.WaitFor<TurntableChanged>(e => e.TurntableId == "tt")).Bay, Is.EqualTo(3));
    }

    [Test]
    public async Task Nothing_new_is_not_news() {
        await using var h = await Start();
        await h.Service.TurnTurntableAsync("tt", 1, default, WebApp);
        await h.WaitFor<TurntableChanged>(e => e.Bay == 1);
        h.Clear();

        h.Connection.Publish(new TurnoutChanged("ttc", 201, DCCTurnoutState.Closed));
        await Harness.Settle();

        Assert.That(h.Events.OfType<TurntableChanged>(), Is.Empty);
    }
}
