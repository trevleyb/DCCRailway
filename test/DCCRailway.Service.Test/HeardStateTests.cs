using System.Collections.Concurrent;
using System.Diagnostics;
using System.Text.Json;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Test.Fakes;
using Serilog.Core;

namespace DCCRailway.Service.Test;

/// <summary>A listen-only test plugin: what the test makes it hear is raised as the connection's events.</summary>
[ConnectionPlugin("FakeListener", ListenOnly = true, Settings = typeof(FakeListenerSettings))]
public sealed class FakeListenerFactory : IConnectionFactory {
    public static readonly ConcurrentDictionary<string, FakeConnection> Made = new(StringComparer.OrdinalIgnoreCase);

    public IConnection Create(ConnectionConfig config, Serilog.ILogger logger) => Made[config.Name] = new FakeConnection(name: config.Name);
}

public sealed record FakeListenerSettings : IConnectionSettings<FakeListenerSettings>, IListeningSettings {
    public string? ListensTo { get; init; }
    public string? Holds => null;
    public string Summary => $"hears {ListensTo}";
    public TimeSpan AnswerTime => TimeSpan.FromSeconds(1);
    public IReadOnlyList<string> Problems() => [];
    public IReadOnlyList<string> Warnings() => [];
    public static FakeListenerSettings Read(ConnectionConfig config) =>
        config.Settings?.Deserialize<FakeListenerSettings>(ApiJson.ConfigOptions) ?? new FakeListenerSettings();
}

/// <summary>What a listen-only connection hears is published as the state of the connection it hears.</summary>
[TestFixture, NonParallelizable]
public class HeardStateTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);
    private static readonly EventCause WebApp = new(EventCause.Client, "web app");

    private static RailwayConfig Layout(string listensTo = "nce") => new() {
        Connections = [
            new ConnectionConfig { Id = "nce", Plugin = "Simulator" },
            new ConnectionConfig { Id = "pa", Plugin = "FakeListener", Settings = JsonSerializer.SerializeToElement(new { listensTo }) }
        ],
        Locos = [new LocoConfig("gp9", 3, "nce")],
        Turnouts = [new TurnoutConfig("t5", "nce", 12, "none")],
        Lights = [new LightConfig("l1", "nce", 40), new LightConfig("l2", "nce", 41, Invert: true)],
        Sensors = [new SensorConfig("s1", "nce", 1, null)],
        Blocks = [new BlockConfig("A", ["s1"])],
    };

    private sealed class Harness : IAsyncDisposable {
        private readonly List<RailwayEvent> _events = [];

        public Harness(string listensTo = "nce") {
            var registry = new ConnectionPluginRegistry(Logger.None);
            registry.Register(typeof(SimulatorFactory));
            registry.Register(typeof(FakeListenerFactory));
            Service = new RailwayService(Layout(listensTo), registry, Logger.None);
            Service.EventRaised += (_, e) => { lock (_events) _events.Add(e); };
        }

        public RailwayService Service { get; }
        public FakeConnection Analyser => FakeListenerFactory.Made["pa"];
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

        /// <summary>Lets the events in flight arrive.</summary>
        public static Task Settle() => Task.Delay(100);

        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }

    private static async Task<Harness> Start(string listensTo = "nce") {
        var h = new Harness(listensTo);
        await h.Service.StartAsync().WaitAsync(Wait);
        return h;
    }

    [Test]
    public async Task A_heard_accessory_is_the_turnouts_state() {
        await using var h = await Start();

        h.Analyser.Publish(new AccessoryHeard("pa", 12, DCCTurnoutState.Thrown));

        var t = await h.WaitFor<TurnoutChanged>(e => e.Address == 12);
        Assert.That((t.Connection, t.State, t.EntityId, t.Heard, t.Cause), Is.EqualTo(("nce", DCCTurnoutState.Thrown, "t5", true, new EventCause(EventCause.Hardware))));
        Assert.That(h.Service.State.Turnout("nce", 12), Is.EqualTo(DCCTurnoutState.Thrown));
    }

    [Test]
    public async Task A_heard_accessory_at_a_light_is_the_light() {
        await using var h = await Start();

        h.Analyser.Publish(new AccessoryHeard("pa", 40, DCCTurnoutState.Thrown));
        h.Analyser.Publish(new AccessoryHeard("pa", 41, DCCTurnoutState.Thrown));

        var plain = await h.WaitFor<LightChanged>(e => e.Address == 40);
        var inverted = await h.WaitFor<LightChanged>(e => e.Address == 41);
        Assert.That((plain.Connection, plain.On, plain.EntityId), Is.EqualTo(("nce", true, "l1")));
        Assert.That((inverted.On, inverted.EntityId), Is.EqualTo((false, "l2")), "an inverted light's thrown output is off");
        Assert.That(h.Events.OfType<TurnoutChanged>(), Is.Empty);
    }

    [Test]
    public async Task A_heard_loco_merges_with_what_is_known() {
        await using var h = await Start();
        await h.Service.SetLocoSpeedAsync("gp9", 10, DCCDirection.Forward);
        await h.Service.SetLocoFunctionAsync("gp9", 1, true);
        await h.WaitFor<LocoStateChanged>(e => e.Functions.GetValueOrDefault(1));

        h.Analyser.Publish(new LocoHeard("pa", new DCCAddress(3, DCCAddressType.Short), null, null,
            new Dictionary<int, bool> { [0] = true, [1] = false, [2] = false, [3] = false, [4] = false }));

        var loco = await h.WaitFor<LocoStateChanged>(e => e.Heard);
        Assert.That((loco.Connection, loco.Speed, loco.Direction, loco.Source, loco.EntityId), Is.EqualTo(("nce", 10, DCCDirection.Forward, LocoStateSource.Reported, "gp9")));
        Assert.That((loco.Functions[0], loco.Functions[1]), Is.EqualTo((true, false)));
        Assert.That(loco.Cause, Is.EqualTo(new EventCause(EventCause.Hardware)));
    }

    [Test]
    public async Task What_the_server_sent_and_then_heard_is_published_once() {
        await using var h = await Start();
        await h.Service.SetTurnoutAsync("t5", DCCTurnoutState.Thrown, default, WebApp);
        var sent = await h.WaitFor<TurnoutChanged>(e => e.Address == 12);
        Assert.That(sent.Cause, Is.EqualTo(WebApp));

        h.Analyser.Publish(new AccessoryHeard("pa", 12, DCCTurnoutState.Thrown));
        await Harness.Settle();

        Assert.That(h.Events.OfType<TurnoutChanged>().Count(), Is.EqualTo(1));
    }

    [Test] // final review: a quick second command, then the first one heard late, brought the old state back as an event
    public async Task Server_commands_heard_late_are_not_published_again() {
        await using var h = await Start();
        await h.Service.SetTurnoutAsync("t5", DCCTurnoutState.Thrown, default, WebApp);
        await h.WaitFor<TurnoutChanged>(e => e is { Address: 12, State: DCCTurnoutState.Thrown });
        await h.Service.SetTurnoutAsync("t5", DCCTurnoutState.Closed, default, WebApp);
        await h.WaitFor<TurnoutChanged>(e => e is { Address: 12, State: DCCTurnoutState.Closed });

        h.Analyser.Publish(new AccessoryHeard("pa", 12, DCCTurnoutState.Thrown)); // the first command, heard after the second was sent
        h.Analyser.Publish(new AccessoryHeard("pa", 12, DCCTurnoutState.Closed));
        await Harness.Settle();

        Assert.That(h.Events.OfType<TurnoutChanged>().Select(e => e.State), Is.EqualTo(new[] { DCCTurnoutState.Thrown, DCCTurnoutState.Closed }));
        Assert.That(h.Service.State.Turnout("nce", 12), Is.EqualTo(DCCTurnoutState.Closed));
    }

    [Test]
    public async Task The_analysers_fault_is_its_own() {
        await using var h = await Start();
        await h.WaitFor<BlockChanged>(e => e.BlockId == "A");
        h.Clear();

        h.Analyser.Fault(new IOException("unplugged"));

        await h.WaitFor<ConnectionStateChanged>(e => e is { Connection: "pa", State: ConnectionState.Faulted });
        await Harness.Settle();
        Assert.That(h.Events.OfType<BlockChanged>(), Is.Empty, "the heard connection's blocks are kept");
        Assert.That(h.Events.OfType<ConnectionStateChanged>().Where(e => e.Connection == "nce"), Is.Empty);
        Assert.That(h.Service.State.Connection("nce"), Is.EqualTo(ConnectionState.Connected));
    }

    [Test]
    public async Task A_loco_not_in_the_roster_is_stored() {
        await using var h = await Start();

        h.Analyser.Publish(new LocoHeard("pa", new DCCAddress(77, DCCAddressType.Short), 30, DCCDirection.Reverse, new Dictionary<int, bool>()));

        var loco = await h.WaitFor<LocoStateChanged>(e => e.Address.Address == 77);
        Assert.That((loco.EntityId, loco.Speed), Is.EqualTo(((string?)null, 30)));
        Assert.That(h.Service.State.Loco("nce", new DCCAddress(77, DCCAddressType.Short))?.Speed, Is.EqualTo(30));
    }

    [Test] // final review: Stop all left a loco the app showed running (driven from a handheld, not in the roster)
    public async Task Stop_all_stops_a_heard_loco_that_is_moving() {
        await using var h = await Start();
        h.Analyser.Publish(new LocoHeard("pa", new DCCAddress(77, DCCAddressType.Short), 30, DCCDirection.Reverse, new Dictionary<int, bool>()));
        await h.WaitFor<LocoStateChanged>(e => e.Address.Address == 77);

        await h.Service.EmergencyStopAllAsync(cutPower: false);

        var stopped = await h.WaitFor<LocoStateChanged>(e => e.Address.Address == 77 && e.Speed == 0);
        Assert.That(stopped.Heard, Is.False, "the server stopped it");
    }

    [Test] // final review: events came under "NCE" when listensTo spelled it so, not the connection's id "nce"
    public async Task Heard_events_carry_the_heard_connections_own_id() {
        await using var h = await Start(listensTo: "NCE");

        h.Analyser.Publish(new AccessoryHeard("pa", 12, DCCTurnoutState.Thrown));

        var turnout = await h.WaitFor<TurnoutChanged>(e => e.Address == 12);
        Assert.That(turnout.Connection, Is.EqualTo("nce"));
    }

    [Test]
    public async Task A_flood_publishes_nothing() {
        await using var h = await Start();
        h.Analyser.Publish(new AccessoryHeard("pa", 12, DCCTurnoutState.Thrown));
        await h.WaitFor<TurnoutChanged>(e => e.Address == 12);
        h.Clear();

        for (var i = 0; i < 500; i++) h.Analyser.Publish(new AccessoryHeard("pa", 12, DCCTurnoutState.Thrown));
        await Harness.Settle();

        Assert.That(h.Events, Is.Empty);
    }

    [Test]
    public async Task Heard_events_themselves_are_not_published() {
        await using var h = await Start();

        h.Analyser.Publish(new AccessoryHeard("pa", 12, DCCTurnoutState.Thrown));
        await h.WaitFor<TurnoutChanged>(e => e.Address == 12);

        Assert.That(h.Events.OfType<AccessoryHeard>(), Is.Empty);
    }

    // ---- the deferred minors of the analyser's final review (2026-12-23)

    [Test] // a handheld throwing it back within 10 s of the web app's command was logged as the web app's doing
    public async Task A_heard_change_to_another_state_than_a_client_asked_for_is_the_layouts_own() {
        await using var h = await Start();
        await h.Service.SetTurnoutAsync("t5", DCCTurnoutState.Thrown, default, WebApp);
        await h.WaitFor<TurnoutChanged>(e => e is { Address: 12, State: DCCTurnoutState.Thrown });

        h.Analyser.Publish(new AccessoryHeard("pa", 12, DCCTurnoutState.Closed)); // a handheld, at once

        var heard = await h.WaitFor<TurnoutChanged>(e => e is { Address: 12, State: DCCTurnoutState.Closed });
        Assert.That(heard.Cause, Is.EqualTo(new EventCause(EventCause.Hardware)));
    }

    [Test]
    public async Task A_heard_light_change_to_another_state_than_a_client_asked_for_is_the_layouts_own() {
        await using var h = await Start();
        await h.Service.SetLightAsync("l1", true, default, WebApp);
        await h.WaitFor<LightChanged>(e => e is { Address: 40, On: true });

        h.Analyser.Publish(new AccessoryHeard("pa", 40, DCCTurnoutState.Closed)); // off, from a handheld

        var heard = await h.WaitFor<LightChanged>(e => e is { Address: 40, On: false });
        Assert.That(heard.Cause, Is.EqualTo(new EventCause(EventCause.Hardware)));
    }

    [Test] // final review Focus 5: a loco heard before it is in the roster shows its state once it is added
    public async Task A_roster_entry_added_later_shows_the_state_heard_for_its_loco() {
        await using var h = await Start();
        h.Analyser.Publish(new LocoHeard("pa", new DCCAddress(77, DCCAddressType.Short), 30, DCCDirection.Reverse, new Dictionary<int, bool>()));
        await h.WaitFor<LocoStateChanged>(e => e.Address.Address == 77);

        var outcome = ConfigEdits.Apply(h.Service.Config,
            [new ConfigEdit.Add(ConfigKind.Locos, JsonSerializer.SerializeToElement(new LocoConfig("sd40", 77, "nce"), ApiJson.ConfigOptions))]);
        await h.Service.ApplyConfigAsync(outcome.Next, outcome.Renames, outcome.Identity, CancellationToken.None).WaitAsync(Wait);

        var loco = RailwaySnapshots.Of(h.Service, 1).Locos.Single(l => l.Id == "sd40");
        Assert.That((loco.Speed, loco.Direction), Is.EqualTo(((int?)30, (DCCDirection?)DCCDirection.Reverse)));
    }
}
