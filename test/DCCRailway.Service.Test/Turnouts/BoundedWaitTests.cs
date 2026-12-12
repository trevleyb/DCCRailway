using System.Collections.Concurrent;
using System.Diagnostics;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Test.Config;
using DCCRailway.Service.Test.Fakes;
using DCCRailway.Service.Turnouts;
using Serilog;
using Serilog.Core;
using Serilog.Events;

namespace DCCRailway.Service.Test.Turnouts;

/// <summary>Turnout commands as a command station carries them out, until <see cref="Hang"/>: from then on a send never
/// answers, and ignores its cancellation.</summary>
public sealed class HangingTurnouts(FakeConnection connection) : ITurnoutService {
    private int _hung;
    public volatile bool Hang;

    /// <summary>Sends that never answered.</summary>
    public int Hung => Volatile.Read(ref _hung);

    public Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default) {
        if (Hang) {
            Interlocked.Increment(ref _hung);
            return new TaskCompletionSource().Task;
        }
        connection.Publish(new TurnoutChanged(connection.Name, address, state));
        return Task.CompletedTask;
    }
}

/// <summary>A <see cref="FakeConnection"/> offering <see cref="HangingTurnouts"/>; tests find it by connection name.</summary>
[ConnectionPlugin("HangFake", Services = [typeof(ITurnoutService)])]
public sealed class HangFakeFactory : IConnectionFactory {
    internal static readonly ConcurrentDictionary<string, HangingTurnouts> Made = new();
    /// <summary>Connections whose sends hang from the start.</summary>
    internal static readonly ConcurrentDictionary<string, bool> HangFromStart = new();

    public IConnection Create(ConnectionConfig config, Serilog.ILogger logger) {
        var conn = new FakeConnection(null, config.Name);
        var turnouts = new HangingTurnouts(conn) { Hang = HangFromStart.ContainsKey(config.Name) };
        conn.Register<ITurnoutService>(turnouts);
        Made[config.Name] = turnouts;
        return conn;
    }
}

/// <summary>
/// A turnout send that never answers: <see cref="RailwayService.StopAsync"/>, an edit that cancels the route run sending
/// it (also the run it superseded), an edit that waits for an added connection's startup set, and the caller of
/// <see cref="RailwayService.SetTurnoutAsync"/> wait for it at most 5 s (on the service's clock). Then the turnout is
/// unknown, and a warning is logged.
/// </summary>
[TestFixture]
public class BoundedWaitTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan Bound = TimeSpan.FromSeconds(5);

    private sealed class CapturingSink : ILogEventSink {
        private readonly List<LogEvent> _events = [];
        public void Emit(LogEvent logEvent) { lock (_events) _events.Add(logEvent); }
        public LogEvent[] Events { get { lock (_events) return _events.ToArray(); } }
    }

    private sealed class Harness : IAsyncDisposable {
        public CountingTimeProvider Time { get; } = new();
        public CapturingSink Log { get; } = new();
        public RailwayService Service { get; }
        public string Connection { get; } = $"hang{Guid.NewGuid():N}";
        public HangingTurnouts Turnouts => HangFakeFactory.Made[Connection];

        public Harness() {
            var plugins = new ConnectionPluginRegistry(Logger.None);
            plugins.Register(typeof(HangFakeFactory));
            var logger = new LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(Log).CreateLogger();
            Service = new RailwayService(new RailwayConfig {
                Connections = [new ConnectionConfig { Name = Connection, Plugin = "HangFake" }],
                Turnouts = [new TurnoutConfig("t1", Connection, 1, "none")],
                Routes = [new RouteConfig("r", [new RouteTurnout("t1", "thrown")])]
            }, plugins, logger, Time);
        }

        /// <summary>Started, with t1 known Closed; from then on every send hangs.</summary>
        public async Task StartAsync() {
            await Service.StartAsync().WaitAsync(Wait);
            await Service.SetTurnoutAsync("t1", DCCTurnoutState.Closed).WaitAsync(Wait);
            Assert.That(Service.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Closed));
            Turnouts.Hang = true;
        }

        /// <summary>Starts <paramref name="send"/> and waits until its send hangs and its own wait for it is armed.</summary>
        public async Task<Task> Hung(Func<Task> send) {
            var bounds = Time.SendBoundsCreated;
            var task = send();
            await WaitUntil(() => Turnouts.Hung == 1 && Time.SendBoundsCreated > bounds, "the send hangs");
            return task;
        }

        /// <summary>The route set, its send hung, then set again: the second run waits for the first to stop.</summary>
        public async Task<(Task First, Task Second)> RouteSetTwice() {
            var first = await Hung(() => Service.SetRouteAsync("r"));
            var second = Service.SetRouteAsync("r");
            Assert.That(first.IsCompleted, Is.False, "the first run is still in its send");
            return (first, second);
        }

        /// <summary>Starts <paramref name="wait"/>, waits until it has armed its bounded wait (a timer on the service's clock):
        /// it is not done just before the bound, and is done at it.</summary>
        public async Task AssertBounded(Func<Task> wait) {
            var timers = Time.SendBoundsCreated;
            var task = wait();
            await WaitUntil(() => Time.SendBoundsCreated > timers, "the bounded wait armed");
            Time.Advance(Bound - TimeSpan.FromMilliseconds(1));
            Assert.That(task.IsCompleted, Is.False, "it waits for the send");
            Time.Advance(TimeSpan.FromMilliseconds(1));
            await WaitUntil(() => task.IsCompleted, "it gives up after 5 s");
        }

        public void AssertGaveUp() {
            Assert.That(Service.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown), "the safe direction is unknown");
            Assert.That(Log.Events.Any(e => e.Level == LogEventLevel.Warning && e.RenderMessage().Contains("did not answer within 5 s")),
                "a warning is logged");
        }

        // Bounded: a stop that waits for ever must fail the test, not hang the run.
        public async ValueTask DisposeAsync() => await Service.DisposeAsync().AsTask().WaitAsync(Wait);
    }

    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    [Test]
    public async Task Stop_SendIgnoresCancel_ReturnsWithin5s_TurnoutUnknown() {
        await using var h = new Harness();
        await h.StartAsync();
        var route = await h.Hung(() => h.Service.SetRouteAsync("r"));

        await h.AssertBounded(() => h.Service.StopAsync());

        await route.WaitAsync(Wait); // the stop cancelled it: no error
        h.AssertGaveUp();
    }

    [Test]
    public async Task Edit_CancelsRouteRun_SendHangs_ReturnsWithin5s() {
        await using var h = new Harness();
        await h.StartAsync();
        var route = await h.Hung(() => h.Service.SetRouteAsync("r"));
        var next = h.Service.Config with { Routes = [] };

        await h.AssertBounded(() => h.Service.ApplyConfigAsync(next, [], TextIdentity.Of(h.Service.Config, next), CancellationToken.None));

        await route.WaitAsync(Wait);
        h.AssertGaveUp();
    }

    [Test]
    public async Task Stop_RouteSetAgainWhileSendHangs_ReturnsWithin5s() {
        await using var h = new Harness();
        await h.StartAsync();
        var (first, second) = await h.RouteSetTwice();

        await h.AssertBounded(() => h.Service.StopAsync());

        await first.WaitAsync(Wait);
        await second.WaitAsync(Wait);
        h.AssertGaveUp();
    }

    [Test]
    public async Task Edit_RemovesRouteSetAgainWhileSendHangs_ReturnsWithin5s() {
        await using var h = new Harness();
        await h.StartAsync();
        var (first, second) = await h.RouteSetTwice();
        var next = h.Service.Config with { Routes = [] };

        await h.AssertBounded(() => h.Service.ApplyConfigAsync(next, [], TextIdentity.Of(h.Service.Config, next), CancellationToken.None));

        await first.WaitAsync(Wait);
        await second.WaitAsync(Wait);
        h.AssertGaveUp();
    }

    /// <summary>An edit adds a connection whose turnouts have startup positions and whose sends hang. An edit opens a
    /// connection without a startup set, so the edit sends nothing and waits for no send, and a stop right after it is not
    /// held up (no time passes on the service's clock).</summary>
    [Test]
    public async Task Stop_AfterEditAddingConnection_WithHangingStartupTurnouts_NotHeldUp() {
        await using var h = new Harness();
        await h.StartAsync();
        var added = $"hang{Guid.NewGuid():N}";
        HangFakeFactory.HangFromStart[added] = true;
        var config = h.Service.Config;
        var next = config with {
            Connections = [.. config.Connections, new ConnectionConfig { Name = added, Plugin = "HangFake" }],
            Turnouts = [.. config.Turnouts, new TurnoutConfig("t2", added, 2, "normal")]
        };

        var apply = h.Service.ApplyConfigAsync(next, [], TextIdentity.Of(config, next), CancellationToken.None);
        var stop = h.Service.StopAsync();
        await apply.WaitAsync(Wait);
        await stop.WaitAsync(Wait);

        Assert.That(HangFakeFactory.Made[added].Hung, Is.Zero, "no startup send on a connection an edit opened");
    }

    /// <summary>A startup send that hangs: <see cref="RailwayService.StartAsync"/> (and so a stop or edit waiting behind
    /// it) waits for it at most 5 s, and the turnout is unknown.</summary>
    [Test]
    public async Task Start_StartupSendHangs_ReturnsWithin5s_TurnoutUnknown() {
        var time = new CountingTimeProvider();
        var log = new CapturingSink();
        var connection = $"hang{Guid.NewGuid():N}";
        HangFakeFactory.HangFromStart[connection] = true;
        var plugins = new ConnectionPluginRegistry(Logger.None);
        plugins.Register(typeof(HangFakeFactory));
        await using var svc = new RailwayService(new RailwayConfig {
            Connections = [new ConnectionConfig { Name = connection, Plugin = "HangFake" }],
            Turnouts = [new TurnoutConfig("t1", connection, 1, "normal")]
        }, plugins, new LoggerConfiguration().WriteTo.Sink(log).CreateLogger(), time);
        var timers = time.SendBoundsCreated;

        var start = svc.StartAsync();
        await WaitUntil(() => HangFakeFactory.Made.TryGetValue(connection, out var t) && t.Hung == 1 && time.SendBoundsCreated > timers,
            "the startup send hangs, its wait armed");
        time.Advance(Bound - TimeSpan.FromMilliseconds(1));
        Assert.That(start.IsCompleted, Is.False, "it waits for the send");
        time.Advance(TimeSpan.FromMilliseconds(1));
        await start.WaitAsync(Wait);

        Assert.That(svc.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown));
        Assert.That(log.Events.Any(e => e.Level == LogEventLevel.Warning && e.RenderMessage().Contains("turnout 't1' did not answer within 5 s")));
    }

    /// <summary>The route run's own send hangs, with no stop or edit: after 5 s it gives the send up and the caller gets the
    /// error.</summary>
    [Test]
    public async Task SetRoute_OwnSendHangs_ThrowsTimeoutAfter5s() {
        await using var h = new Harness();
        await h.StartAsync();
        var timers = h.Time.SendBoundsCreated;
        var route = h.Service.SetRouteAsync("r");
        await WaitUntil(() => h.Turnouts.Hung == 1 && h.Time.SendBoundsCreated > timers, "the send hangs, its wait armed");

        h.Time.Advance(Bound - TimeSpan.FromMilliseconds(1));
        Assert.That(route.IsCompleted, Is.False, "it waits for the send");
        h.Time.Advance(TimeSpan.FromMilliseconds(1));

        var ex = Assert.ThrowsAsync<TurnoutSendTimeoutException>(() => route.WaitAsync(Wait));
        Assert.That(ex!.Message, Is.EqualTo("turnout 't1' did not answer within 5 s"));
        h.AssertGaveUp();
        Assert.That(h.Service.State.RouteState("r"), Is.Not.EqualTo(RouteState.Setting), "the run stopped");
    }

    /// <summary>A config edit removing a route whose run hangs in a send: the edit gives the send up within 5 s and is
    /// applied; the route's caller completes without an error.</summary>
    [Test]
    public async Task ConfigEdit_GivesUpHungRouteRun_StillApplied() {
        var folder = Directory.CreateTempSubdirectory("dcc-bounded-").FullName;
        try {
            var connection = $"hang{Guid.NewGuid():N}";
            var config = new RailwayConfig {
                Connections = [new ConnectionConfig { Name = connection, Plugin = "HangFake" }],
                Turnouts = [new TurnoutConfig("t1", connection, 1, "none")],
                Routes = [new RouteConfig("r", [new RouteTurnout("t1", "thrown")])]
            };
            foreach (var (name, content) in ConfigFolder.Serialise(config)) File.WriteAllText(Path.Combine(folder, name), content);
            var plugins = new ConnectionPluginRegistry(Logger.None);
            plugins.Register(typeof(HangFakeFactory));
            var time = new CountingTimeProvider();
            var log = new CapturingSink();
            var store = await ConfigStore.OpenAsync(folder, plugins, new LoggerConfiguration().WriteTo.Sink(log).CreateLogger(), time).WaitAsync(Wait);
            try {
                await store.Service.SetTurnoutAsync("t1", DCCTurnoutState.Closed).WaitAsync(Wait);
                var turnouts = HangFakeFactory.Made[connection];
                turnouts.Hang = true;
                var timers = time.SendBoundsCreated;
                var route = store.Service.SetRouteAsync("r");
                await WaitUntil(() => turnouts.Hung == 1 && time.SendBoundsCreated > timers, "the send hangs, the run's own wait armed");

                timers = time.SendBoundsCreated;
                var edit = store.EditAsync([new ConfigEdit.Remove(ConfigKind.Routes, "r")], CancellationToken.None);
                await WaitUntil(() => time.SendBoundsCreated > timers, "the edit's bounded wait armed");
                time.Advance(Bound - TimeSpan.FromMilliseconds(1));
                Assert.That(edit.IsCompleted, Is.False, "the edit waits for the send");
                time.Advance(TimeSpan.FromMilliseconds(1));

                var result = await edit.WaitAsync(Wait);
                Assert.That(result.Applied, Is.True, string.Join("; ", result.Errors));
                await route.WaitAsync(Wait); // given up by the edit, not its caller: no error
                Assert.That(store.Service.State.TurnoutPosition("t1"), Is.EqualTo(DCCTurnoutState.Unknown));
                Assert.That(log.Events.Any(e => e.Level == LogEventLevel.Warning && e.RenderMessage().Contains("did not answer within 5 s")));
            } finally {
                await store.DisposeAsync().AsTask().WaitAsync(Wait);
            }
        } finally {
            Directory.Delete(folder, true);
        }
    }

    [Test]
    public async Task SetTurnout_SendHangs_ThrowsTimeout() {
        await using var h = new Harness();
        await h.StartAsync();
        Task set = Task.CompletedTask;
        await h.AssertBounded(() => set = h.Service.SetTurnoutAsync("t1", DCCTurnoutState.Thrown));

        var ex = Assert.ThrowsAsync<TurnoutSendTimeoutException>(() => set.WaitAsync(Wait));
        Assert.That(ex!.Message, Is.EqualTo("turnout 't1' did not answer within 5 s"));
        Assert.That(ex, Is.InstanceOf<TimeoutException>());
        h.AssertGaveUp();
    }
}
