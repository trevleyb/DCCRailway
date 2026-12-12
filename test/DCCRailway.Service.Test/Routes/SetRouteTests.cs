using System.Diagnostics;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.Virtual.Simulation;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Test.Config;
using DCCRailway.Service.Test.Fakes;
using DCCRailway.Service.Turnouts;
using Serilog.Core;

namespace DCCRailway.Service.Test.Routes;

[TestFixture]
public class SetRouteTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    private const DCCTurnoutState Closed = DCCTurnoutState.Closed;
    private const DCCTurnoutState Thrown = DCCTurnoutState.Thrown;

    private static RouteTurnout T(string turnout, string position = "thrown") => new(turnout, position);

    private static RouteConfig Route(string id, params RouteTurnout[] turnouts) => new(id, turnouts);

    private static TurnoutConfig Turnout(string id, int address, string connection = "simA") => new(id, connection, address, "none");

    private static RailwayConfig Layout(RouteConfig[] routes, int stepMs = 250, params TurnoutConfig[] turnouts) => new() {
        Connections = [new ConnectionConfig { Name = "simA", Plugin = "Simulator" }],
        Turnouts = turnouts.Length > 0 ? turnouts : [Turnout("t1", 1), Turnout("t2", 2), Turnout("t3", 3)],
        Routes = routes,
        RouteStepMs = stepMs
    };

    /// <summary>A started service on the simulator, and every event it publishes.</summary>
    private sealed class Harness : IAsyncDisposable {
        public CountingTimeProvider Time { get; } = new();
        public RailwayService Service { get; }
        private readonly List<RailwayEvent> _events = [];

        public Harness(RailwayConfig config) {
            var registry = new ConnectionPluginRegistry(Logger.None);
            registry.Register(typeof(SimulatorFactory));
            Service = new RailwayService(config, registry, Logger.None, Time);
            Service.EventRaised += (_, e) => { lock (_events) _events.Add(e); };
        }

        public List<RailwayEvent> Events { get { lock (_events) return _events.ToList(); } }

        /// <summary>The turnout commands that reached the simulator, in order.</summary>
        public List<(string? Turnout, DCCTurnoutState State)> Sent => Events.OfType<TurnoutChanged>().Select(t => (t.EntityId, t.State)).ToList();

        public List<(string RouteId, RouteState State)> Routes(string id) =>
            Events.OfType<RouteStateChanged>().Where(r => r.RouteId == id).Select(r => (r.RouteId, r.State)).ToList();

        /// <summary>Applies a config built by hand (no batch): items are matched by their ids and the renames.</summary>
        public Task Apply(RailwayConfig next, params RenameRecord[] renames) =>
            Service.ApplyConfigAsync(next, renames, TextIdentity.Of(Service.Config, next, renames), CancellationToken.None);

        public ValueTask DisposeAsync() => Service.DisposeAsync();
    }

    private static async Task<Harness> Start(RailwayConfig config) {
        var h = new Harness(config);
        await h.Service.StartAsync().WaitAsync(Wait);
        return h;
    }

    [Test]
    public async Task SetRoute_CommandsInOrder_WithStepGap() {
        await using var h = await Start(Layout([Route("r", T("t1"), T("t2", "normal"))]));
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Time.TimersCreated > timers, "the step wait armed after the first command");
        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown) }));

        h.Time.Advance(TimeSpan.FromMilliseconds(249));
        Assert.That(h.Sent, Has.Count.EqualTo(1), "not before the step has passed");
        h.Time.Advance(TimeSpan.FromMilliseconds(1));
        await set.WaitAsync(Wait);

        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown), ("t2", Closed) }));
        Assert.That(h.Time.TimersCreated, Is.EqualTo(timers + 1), "no wait after the last command");
    }

    [Test]
    public async Task SetRoute_PerRouteStep_Overrides() {
        await using var h = await Start(Layout([Route("r", T("t1"), T("t2")) with { StepMs = 1000 }]));
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Time.TimersCreated > timers, "the step wait armed");
        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        Assert.That(h.Sent, Has.Count.EqualTo(1), "the route's own step, not routeStepMs");
        h.Time.Advance(TimeSpan.FromMilliseconds(750));
        await set.WaitAsync(Wait);

        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown), ("t2", Thrown) }));
    }

    [Test]
    public async Task SetRoute_StepZero_NoWait() {
        await using var h = await Start(Layout([Route("r", T("t1"), T("t2"), T("t3", "normal"))], stepMs: 0));
        var timers = h.Time.TimersCreated;

        await h.Service.SetRouteAsync("r").WaitAsync(Wait);

        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown), ("t2", Thrown), ("t3", Closed) }));
        Assert.That(h.Time.TimersCreated, Is.EqualTo(timers), "no wait at all");
    }

    [Test]
    public async Task SetRoute_StatesGoSettingThenActive() {
        await using var h = await Start(Layout([Route("r", T("t1"), T("t2", "normal"))], stepMs: 0));

        await h.Service.SetRouteAsync("r").WaitAsync(Wait);

        Assert.That(h.Routes("r"), Is.EqualTo(new[] { ("r", RouteState.Inactive), ("r", RouteState.Setting), ("r", RouteState.Active) }));
        Assert.That(h.Service.State.RouteState("r"), Is.EqualTo(RouteState.Active));
        Assert.That(h.Service.RouteStateOf("r"), Is.EqualTo(RouteState.Active));
    }

    [Test]
    public async Task SetRoute_Twice_RestartsAndClearsOnce() {
        await using var h = await Start(Layout([Route("r", T("t1"), T("t2"))]));
        var timers = h.Time.TimersCreated;

        var first = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Time.TimersCreated == timers + 1, "the first sequence waits its step");
        var second = h.Service.SetRouteAsync("r");
        await first.WaitAsync(Wait); // cancelled by the second
        await WaitUntil(() => h.Time.TimersCreated == timers + 2, "the second sequence waits its step");
        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown), ("t1", Thrown) }), "restarted from the first turnout");

        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await second.WaitAsync(Wait);

        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown), ("t1", Thrown), ("t2", Thrown) }), "the first sequence sent nothing more");
        Assert.That(h.Routes("r"), Is.EqualTo(new[] { ("r", RouteState.Inactive), ("r", RouteState.Setting), ("r", RouteState.Active) }),
            "setting once, cleared once");
    }

    [Test]
    public async Task SetRoute_FailedTurnout_PublishesCommandFailed_AndContinues() {
        var config = Layout([Route("r", T("t1"), T("t2"))], 0, Turnout("t1", 1, "dead"), Turnout("t2", 2)) with {
            Connections = [new ConnectionConfig { Name = "simA", Plugin = "Simulator" }, new ConnectionConfig { Name = "dead", Plugin = "NoSuchPlugin" }]
        };
        await using var h = await Start(config);

        await h.Service.SetRouteAsync("r").WaitAsync(Wait);

        var failed = h.Events.OfType<CommandFailed>().Where(f => f.Command.StartsWith("route", StringComparison.Ordinal)).ToList();
        Assert.That(failed.Select(f => (f.Connection, f.Command)), Is.EqualTo(new[] { ("dead", "route r turnout t1") }));
        Assert.That(failed[0].Error, Is.Not.Empty);
        Assert.That(h.Sent, Is.EqualTo(new[] { ("t2", Thrown) }), "the rest carry on");
        Assert.That(h.Service.RouteStateOf("r"), Is.EqualTo(RouteState.Inactive), "t1 is unknown");
    }

    [Test]
    public async Task SetRoute_EditRemovesRoute_StopsSending_NoEventForGoneId() {
        var config = Layout([Route("gone", T("t1"), T("t2")), Route("kept", T("t3"))]);
        await using var h = await Start(config);
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("gone");
        await WaitUntil(() => h.Time.TimersCreated > timers, "the step wait armed");
        Assert.That(h.Routes("gone"), Is.EqualTo(new[] { ("gone", RouteState.Inactive), ("gone", RouteState.Setting) }));

        await h.Apply(config with { Routes = [Route("kept", T("t3"))] }).WaitAsync(Wait);
        await set.WaitAsync(Wait);
        h.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown) }), "nothing sent after the route went");
        Assert.That(h.Routes("gone"), Is.EqualTo(new[] { ("gone", RouteState.Inactive), ("gone", RouteState.Setting) }), "no event for the gone id");
        Assert.That(h.Service.State.RouteState("gone"), Is.EqualTo(RouteState.Inactive));
        Assert.That(h.Service.RouteStateOf("gone"), Is.EqualTo(RouteState.Inactive));
    }

    [Test]
    public async Task SetRoute_EditChangesRoute_FinishesWithCapturedTurnouts() {
        var config = Layout([Route("r", T("t1"), T("t2", "normal"))]);
        await using var h = await Start(config);
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Time.TimersCreated > timers, "the step wait armed");
        await h.Apply(config with { Routes = [Route("r", T("t3"))] }).WaitAsync(Wait);
        Assert.That(h.Service.RouteStateOf("r"), Is.EqualTo(RouteState.Setting), "still being set");

        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await set.WaitAsync(Wait);

        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown), ("t2", Closed) }), "the turnouts it started with; t3 never moved");
        Assert.That(h.Routes("r"), Is.EqualTo(new[] { ("r", RouteState.Inactive), ("r", RouteState.Setting), ("r", RouteState.Inactive) }),
            "worked out from the new turnout list (t3 unknown) once setting ends");
        Assert.That(h.Service.State.RouteState("r"), Is.EqualTo(RouteState.Inactive));
    }

    [Test]
    public async Task SetRoute_EditRenamesRoute_ClearsUnderNewId() {
        var config = Layout([Route("r", T("t1"), T("t2"))]);
        await using var h = await Start(config);
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Time.TimersCreated > timers, "the step wait armed");
        await h.Apply(config with { Routes = [Route("r2", T("t1"), T("t2"))] }, new RenameRecord(ConfigKind.Routes, "r", "r2")).WaitAsync(Wait);
        Assert.That(h.Service.RouteStateOf("r2"), Is.EqualTo(RouteState.Setting), "setting moved to the new id");

        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await set.WaitAsync(Wait);

        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown), ("t2", Thrown) }));
        Assert.That(h.Routes("r2"), Is.EqualTo(new[] { ("r2", RouteState.Active) }));
        Assert.That(h.Service.State.RouteState("r2"), Is.EqualTo(RouteState.Active));
        Assert.That(h.Routes("r").Last(), Is.EqualTo(("r", RouteState.Setting)), "nothing more under the old id");
    }

    [Test]
    public async Task SetRoute_EditRenamesTurnout_SendsToRenamedTurnout() {
        var config = Layout([Route("r", T("t1"), T("t2"))]);
        await using var h = await Start(config);
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Time.TimersCreated > timers, "the step wait armed");
        await h.Apply(config with { Turnouts = [Turnout("t1", 1), Turnout("t2b", 2), Turnout("t3", 3)], Routes = [Route("r", T("t1"), T("t2b"))] },
            new RenameRecord(ConfigKind.Turnouts, "t2", "t2b")).WaitAsync(Wait);
        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await set.WaitAsync(Wait);

        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown), ("t2b", Thrown) }), "the renamed turnout is commanded");
        Assert.That(h.Events.OfType<CommandFailed>(), Is.Empty);
        Assert.That(h.Service.RouteStateOf("r"), Is.EqualTo(RouteState.Active));
    }

    [Test]
    public async Task SetRoute_EditSwapsTurnoutIds_SendsToOriginalHardware() {
        var config = Layout([Route("r", T("t1"), T("t2", "normal"))]);
        await using var h = await Start(config);
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Time.TimersCreated > timers, "the step wait armed");
        // t1 (address 1) and t2 (address 2) swap ids through a spare one, as the edit's renames do.
        await h.Apply(config with { Turnouts = [Turnout("t2", 1), Turnout("t1", 2), Turnout("t3", 3)], Routes = [Route("r", T("t2"), T("t1", "normal"))] },
            new RenameRecord(ConfigKind.Turnouts, "t1", "tmp"), new RenameRecord(ConfigKind.Turnouts, "t2", "t1"), new RenameRecord(ConfigKind.Turnouts, "tmp", "t2")).WaitAsync(Wait);
        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await set.WaitAsync(Wait);

        var sent = h.Events.OfType<TurnoutChanged>().Select(t => (t.Address, t.State)).ToList();
        Assert.That(sent, Is.EqualTo(new[] { (1, Thrown), (2, Closed) }), "each physical turnout gets its own wanted position");
        Assert.That(h.Events.OfType<CommandFailed>(), Is.Empty);
        Assert.That(h.Service.RouteStateOf("r"), Is.EqualTo(RouteState.Active));
    }

    [Test]
    public async Task SetRoute_EditRemovesTurnout_FailsIt_AndContinues() {
        var config = Layout([Route("r", T("t1"), T("t2"), T("t3"))]);
        await using var h = await Start(config);
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Time.TimersCreated == timers + 1, "the first step wait armed");
        await h.Apply(config with { Turnouts = [Turnout("t1", 1), Turnout("t3", 3)], Routes = [Route("r", T("t1"), T("t3"))] }).WaitAsync(Wait);
        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await WaitUntil(() => h.Time.TimersCreated == timers + 2, "the second step wait armed");
        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await set.WaitAsync(Wait);

        var failed = h.Events.OfType<CommandFailed>().ToList();
        Assert.That(failed.Select(f => (f.Connection, f.Command)), Is.EqualTo(new[] { ("simA", "route r turnout t2") }));
        Assert.That(failed[0].Error, Does.Contain("t2"));
        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown), ("t3", Thrown) }), "the rest carry on");
    }

    [Test]
    public async Task SetRoute_EditRemovesTurnoutAndRenamesAnotherIntoItsId_FailsIt() {
        var config = Layout([Route("r", T("t1"), T("t2", "normal"), T("t3"))]);
        await using var h = await Start(config);
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Time.TimersCreated == timers + 1, "the first step wait armed");
        // One batch: t2 removed, t3 renamed into its id. The id t2 now names old t3's points (address 3).
        await h.Apply(config with { Turnouts = [Turnout("t1", 1), Turnout("t2", 3)], Routes = [Route("r", T("t1"), T("t2"))] },
            new RenameRecord(ConfigKind.Turnouts, "t3", "t2")).WaitAsync(Wait);
        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await WaitUntil(() => h.Time.TimersCreated == timers + 2, "the second step wait armed");
        h.Time.Advance(TimeSpan.FromMilliseconds(250));
        await set.WaitAsync(Wait);

        var sent = h.Events.OfType<TurnoutChanged>().Select(t => (t.Address, t.State)).ToList();
        Assert.That(sent, Is.EqualTo(new[] { (1, Thrown), (3, Thrown) }), "old t2's position never reaches old t3's points");
        Assert.That(h.Events.OfType<CommandFailed>().Select(f => (f.Connection, f.Command)), Is.EqualTo(new[] { ("simA", "route r turnout t2") }));
    }

    [Test]
    public async Task SetRoute_EditRemovesRouteAndRenamesAnotherIntoItsId_StopsSending() {
        var config = Layout([Route("A", T("t1"), T("t2")), Route("B", T("t3"))]);
        await using var h = await Start(config);
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("A");
        await WaitUntil(() => h.Time.TimersCreated > timers, "the step wait armed");
        // One batch: route A removed, B renamed into its id.
        await h.Apply(config with { Routes = [Route("A", T("t3"))] }, new RenameRecord(ConfigKind.Routes, "B", "A")).WaitAsync(Wait);
        await set.WaitAsync(Wait);
        h.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown) }), "the removed route sends nothing more");
        Assert.That(h.Service.RouteStateOf("A"), Is.Not.EqualTo(RouteState.Setting), "the new A is not being set");
    }

    [Test]
    public async Task SetRoute_Stop_CancelsSequence() {
        await using var h = await Start(Layout([Route("r", T("t1"), T("t2"))]));
        var timers = h.Time.TimersCreated;

        var set = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Time.TimersCreated > timers, "the step wait armed");
        await h.Service.StopAsync().WaitAsync(Wait);
        await set.WaitAsync(Wait);
        h.Time.Advance(TimeSpan.FromSeconds(1));

        Assert.That(h.Sent, Is.EqualTo(new[] { ("t1", Thrown) }));
        Assert.That(h.Service.RouteStateOf("r"), Is.Not.EqualTo(RouteState.Setting));
        Assert.ThrowsAsync<ObjectDisposedException>(() => h.Service.SetRouteAsync("r"));
    }

    [Test]
    public async Task SetRoute_Unknown_Throws() {
        await using var h = await Start(Layout([Route("r", T("t1"))]));

        var ex = Assert.ThrowsAsync<UnknownEntityException>(() => h.Service.SetRouteAsync("nope"));

        Assert.That(ex!.Message, Is.EqualTo("unknown route 'nope'"));
        Assert.That(h.Sent, Is.Empty);
    }

    [Test]
    public async Task RoutesAndRouteStateOf() {
        await using var h = await Start(Layout([Route("a", T("t1")) with { Name = "Alpha" }, Route("b", T("t2"))], stepMs: 0));

        Assert.That(h.Service.Routes().Select(r => r.Id), Is.EqualTo(new[] { "a", "b" }));
        await h.Service.SetRouteAsync("a").WaitAsync(Wait);
        Assert.That((h.Service.RouteStateOf("a"), h.Service.RouteStateOf("b")), Is.EqualTo((RouteState.Active, RouteState.Inactive)));
    }

    [Test]
    public async Task SetSetting_RacesTurnoutMoves_StoreEqualsTracker() {
        await using var h = await Start(Layout([Route("r", T("t1"), T("t2"))], stepMs: 0));

        for (var round = 0; round < 50; round++) {
            var tasks = new List<Task>();
            for (var i = 0; i < 4; i++) {
                tasks.Add(Task.Run(() => h.Service.SetRouteAsync("r")));
                var state = i % 2 == 0 ? Closed : Thrown;
                tasks.Add(Task.Run(() => h.Service.SetTurnoutAsync("t1", state)));
                tasks.Add(Task.Run(() => h.Service.SetTurnoutAsync("t2", state)));
            }
            await Task.WhenAll(tasks).WaitAsync(Wait);
            Assert.That(h.Service.State.RouteState("r"), Is.EqualTo(h.Service.RouteStateOf("r")), $"round {round}: the store agrees with the tracker");
            Assert.That(h.Service.RouteStateOf("r"), Is.Not.EqualTo(RouteState.Setting), $"round {round}: setting cleared");
        }
    }

    [Test]
    public async Task SetSetting_RacesFeedbackSettles_StoreEqualsTracker() {
        // A feedback turnout's position comes from a settle timer, fired here on the thread advancing the clock: outside
        // the service's event lock, under the turnout tracker's. The route is set over and over meanwhile.
        // A stress guard, not a proof: it is probabilistic (it caught a lock removed in 2 runs of 3). The ordering itself rests on
        // the lock design: every RouteStateChanged is worked out and published under the turnout tracker's lock.
        var config = Layout([Route("r", T("t1", "normal"))], 0, new TurnoutConfig("t1", "simA", 1, "none", Feedback: "1:1"));
        await using var h = await Start(config);
        Assert.That(h.Service.Connections["simA"].TryGetService<ISimulatorControl>(out var sim), Is.True);
        var states = new List<RouteState>();
        h.Service.EventRaised += (_, e) => {
            if (e is RouteStateChanged { RouteId: "r" } r) lock (states) states.Add(r.State);
        };

        var done = 0;
        var mover = Task.Run(() => {
            for (var i = 0; Volatile.Read(ref done) == 0; i++) {
                sim!.SetSensor(0, i % 2 == 0); // thrown, then closed: a settle each time
                h.Time.Advance(TimeSpan.FromMilliseconds(600));
            }
        });
        var setter = Task.Run(async () => {
            try {
                for (var i = 0; i < 300; i++) {
                    try {
                        await h.Service.SetRouteAsync("r");
                    } catch (TurnoutSendTimeoutException) {
                        // The mover's clock can pass 5 s while the simulator's queue (real time) still has the send: given
                        // up, t1 is unknown. Another route state change for the race, not a failure of what it guards.
                    }
                }
            } finally {
                Volatile.Write(ref done, 1);
            }
        });
        await Task.WhenAll(mover, setter).WaitAsync(TimeSpan.FromSeconds(20));

        Assert.That(h.Service.State.RouteState("r"), Is.EqualTo(h.Service.RouteStateOf("r")), "the store agrees with the tracker");
        lock (states) {
            Assert.That(states, Has.Count.GreaterThan(10), "the race ran");
            var repeats = states.Zip(states.Skip(1)).Count(p => p.First == p.Second);
            Assert.That(repeats, Is.Zero, "each change is published once, in the order the tracker made it");
        }
    }

    private static async Task WaitUntil(Func<bool> condition, string because, TimeSpan? timeout = null) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > (timeout ?? Wait)) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }
}
