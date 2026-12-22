using DCCRailway.Controller.Connections.Config;
using System.Diagnostics;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service.Test.Fakes;

namespace DCCRailway.Service.Test;

[TestFixture]
public class ConnectionBaseTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(2);

    // Continuations after FakeTimeProvider.Advance may run on another thread: poll briefly for the condition.
    private static async Task WaitUntil(Func<bool> condition, string because) {
        var sw = Stopwatch.StartNew();
        while (!condition()) {
            if (sw.Elapsed > Wait) Assert.Fail($"Timed out waiting: {because}");
            await Task.Delay(5);
        }
    }

    private static List<ConnectionStateChanged> RecordStates(IConnection conn) {
        var states = new List<ConnectionStateChanged>();
        conn.EventRaised += (_, e) => {
            if (e is ConnectionStateChanged s) lock (states) states.Add(s);
        };
        return states;
    }

    private static ConnectionState[] Snapshot(List<ConnectionStateChanged> states) {
        lock (states) return states.Select(s => s.State).ToArray();
    }

    [Test]
    public async Task QueueTimeout_IsAdapterTimeoutPlus500Ms() {
        await using var conn = new FakeConnection();
        Assert.That(conn.CommandQueue.DefaultTimeout, Is.EqualTo(TimeSpan.FromMilliseconds(2000 + 500)));
    }

    [Test]
    public void Backoff_IsSpecified() {
        Assert.That(ConnectionBase.Backoff, Is.EqualTo(new[] {
            TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5),
            TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)
        }));
    }

    [Test]
    public async Task Connect_GoesConnectingThenConnected() {
        await using var conn = new FakeConnection(new CountingTimeProvider());
        var states = RecordStates(conn);

        await conn.ConnectAsync();

        Assert.That(Snapshot(states), Is.EqualTo(new[] { ConnectionState.Connecting, ConnectionState.Connected }));
        Assert.That(conn.State, Is.EqualTo(ConnectionState.Connected));
        Assert.That(await conn.CommandQueue.RunAsync("x", () => 7).WaitAsync(Wait), Is.EqualTo(7));
    }

    [Test]
    public async Task OpenFailure_RetriesWithBackoff() {
        var time = new CountingTimeProvider();
        await using var conn = new FakeConnection(time) { FailOpens = 2 };
        var states = RecordStates(conn);

        await conn.ConnectAsync();
        Assert.That(conn.State, Is.EqualTo(ConnectionState.Faulted));
        Assert.That(conn.OpenCalls, Is.EqualTo(1));
        Assert.That(time.TimersCreated, Is.EqualTo(1), "first backoff delay armed before ConnectAsync returns");

        time.Advance(TimeSpan.FromSeconds(1));
        await WaitUntil(() => conn.OpenCalls == 2, "second open attempt after 1 s");
        await WaitUntil(() => time.TimersCreated == 2, "second backoff delay armed");
        Assert.That(conn.State, Is.EqualTo(ConnectionState.Faulted));

        time.Advance(TimeSpan.FromSeconds(2));
        await WaitUntil(() => conn.State == ConnectionState.Connected, "reconnected after 2 s");

        Assert.That(conn.OpenCalls, Is.EqualTo(3));
        Assert.That(Snapshot(states), Is.EqualTo(new[] {
            ConnectionState.Connecting, ConnectionState.Faulted, ConnectionState.Connected
        }));
        lock (states) Assert.That(states[1].Reason, Is.EqualTo("open failed"));
        Assert.That(await conn.CommandQueue.RunAsync("x", () => 1).WaitAsync(Wait), Is.EqualTo(1));
    }

    [Test]
    public async Task Reconnect_ClosesAdapterBeforeReopening() {
        var time = new CountingTimeProvider();
        await using var conn = new FakeConnection(time);
        await conn.ConnectAsync();

        conn.Fault(new IOException("unplugged"));
        time.Advance(TimeSpan.FromSeconds(1));
        await WaitUntil(() => conn.State == ConnectionState.Connected, "reconnected");

        Assert.That(conn.Calls, Is.EqualTo(new[] { "open", "close", "open" }));
    }

    [Test]
    public async Task FailedOpen_ClosesBeforeEachRetry() {
        var time = new CountingTimeProvider();
        await using var conn = new FakeConnection(time) { FailOpens = 2 };
        await conn.ConnectAsync();

        time.Advance(TimeSpan.FromSeconds(1));
        await WaitUntil(() => conn.OpenCalls == 2, "second open attempt");
        await WaitUntil(() => time.TimersCreated == 2, "second backoff armed");
        time.Advance(TimeSpan.FromSeconds(2));
        await WaitUntil(() => conn.State == ConnectionState.Connected, "reconnected");

        Assert.That(conn.Calls, Is.EqualTo(new[] { "open", "close", "open", "close", "open" }));
    }

    [Test]
    public async Task Disconnect_ClosesWithUncancellableToken() {
        await using var conn = new FakeConnection(new CountingTimeProvider());
        await conn.ConnectAsync();
        using var cts = new CancellationTokenSource();

        await conn.DisconnectAsync(cts.Token);

        Assert.That(conn.LastCloseToken.CanBeCanceled, Is.False, "CloseAsync must not receive a cancellable token");
        Assert.That(conn.State, Is.EqualTo(ConnectionState.Disconnected));
    }

    [Test]
    public async Task Faulted_CommandsFailFast() {
        await using var conn = new FakeConnection(new CountingTimeProvider());
        await conn.ConnectAsync();

        conn.Fault(new IOException("unplugged"));

        Assert.That(conn.State, Is.EqualTo(ConnectionState.Faulted));
        var ex = Assert.ThrowsAsync<ConnectionUnavailableException>(() => conn.CommandQueue.RunAsync("x", () => 1));
        Assert.That(ex!.Message, Does.Contain("Faulted"));
    }

    [Test]
    public async Task ReportFault_RaisesFaultedWithExceptionMessage() {
        await using var conn = new FakeConnection(new CountingTimeProvider());
        await conn.ConnectAsync();
        var states = RecordStates(conn);

        conn.Fault(new IOException("unplugged"));

        lock (states) {
            Assert.That(states, Has.Count.EqualTo(1));
            Assert.That(states[0].State, Is.EqualTo(ConnectionState.Faulted));
            Assert.That(states[0].Reason, Is.EqualTo("unplugged"));
            Assert.That(states[0].Connection, Is.EqualTo("fake"));
        }
    }

    [Test]
    public async Task ReportFault_FailsPendingCommands() {
        await using var conn = new FakeConnection(new CountingTimeProvider());
        await conn.ConnectAsync();
        var queue = conn.CommandQueue;
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();

        var blocker = queue.RunAsync("block", () => {
            started.Set();
            release.Wait(Wait);
        });
        Assert.That(started.Wait(Wait), Is.True, "worker did not start blocking item");
        var a = queue.RunAsync("a", () => 1);
        var b = queue.RunAsync("b", () => 2);

        conn.Fault(new IOException("unplugged"));

        Assert.ThrowsAsync<ConnectionUnavailableException>(() => a.WaitAsync(Wait));
        Assert.ThrowsAsync<ConnectionUnavailableException>(() => b.WaitAsync(Wait));
        release.Set();
        await blocker.WaitAsync(Wait);
    }

    [Test]
    public async Task Pollers_OnlyRunWhenConnected() {
        var time = new CountingTimeProvider();
        await using var conn = new FakeConnection(time);
        var count = 0;
        conn.Poller("p", TimeSpan.FromMilliseconds(100), _ => {
            Interlocked.Increment(ref count);
            return Task.CompletedTask;
        });

        Assert.That(Volatile.Read(ref count), Is.Zero);
        await conn.ConnectAsync();
        time.Advance(TimeSpan.FromMilliseconds(100));
        await WaitUntil(() => Volatile.Read(ref count) >= 1, "poller ran while connected");

        conn.FailOpens = int.MaxValue; // stay Faulted
        conn.Fault(new IOException("unplugged"));
        var before = Volatile.Read(ref count);
        for (var i = 0; i < 100; i++) time.Advance(TimeSpan.FromMilliseconds(100));
        await Task.Delay(50);

        Assert.That(conn.State, Is.EqualTo(ConnectionState.Faulted));
        Assert.That(Volatile.Read(ref count), Is.EqualTo(before));
    }

    [Test]
    public async Task Pollers_ResumeAfterReconnect() {
        var time = new CountingTimeProvider();
        await using var conn = new FakeConnection(time);
        var count = 0;
        conn.Poller("p", TimeSpan.FromMilliseconds(100), _ => {
            Interlocked.Increment(ref count);
            return Task.CompletedTask;
        });
        await conn.ConnectAsync();
        conn.Fault(new IOException("unplugged"));

        time.Advance(TimeSpan.FromSeconds(1));
        await WaitUntil(() => conn.State == ConnectionState.Connected, "reconnected");
        for (var i = 0; i < 20 && Volatile.Read(ref count) == 0; i++) {
            time.Advance(TimeSpan.FromMilliseconds(100));
            await Task.Delay(10);
        }
        await WaitUntil(() => Volatile.Read(ref count) >= 1, "poller ran after reconnect");
    }

    [Test]
    public async Task PollerException_DoesNotFault() {
        var time = new CountingTimeProvider();
        await using var conn = new FakeConnection(time);
        var calls = 0;
        conn.Poller("bad", TimeSpan.FromMilliseconds(100), _ => {
            Interlocked.Increment(ref calls);
            throw new InvalidOperationException("boom");
        });
        await conn.ConnectAsync();
        Assert.That(time.TimersCreated, Is.EqualTo(1));

        time.Advance(TimeSpan.FromMilliseconds(100));
        await WaitUntil(() => Volatile.Read(ref calls) == 1, "first poll");
        await WaitUntil(() => time.TimersCreated == 2, "poller re-armed after exception");
        time.Advance(TimeSpan.FromMilliseconds(100));
        await WaitUntil(() => Volatile.Read(ref calls) == 2, "second poll");

        Assert.That(conn.State, Is.EqualTo(ConnectionState.Connected));
    }

    [Test]
    public async Task Disconnect_StopsReconnectLoop() {
        var time = new CountingTimeProvider();
        await using var conn = new FakeConnection(time);
        await conn.ConnectAsync();
        conn.Fault(new IOException("unplugged"));

        await conn.DisconnectAsync();
        time.Advance(TimeSpan.FromSeconds(60));
        await Task.Delay(50);

        Assert.That(conn.OpenCalls, Is.EqualTo(1));
        Assert.That(conn.State, Is.EqualTo(ConnectionState.Disconnected));
        Assert.That(conn.CloseCalls, Is.EqualTo(1));
    }

    [Test]
    public async Task Disconnect_StopsThenCloses_AndRaisesDisconnected() {
        await using var conn = new FakeConnection(new CountingTimeProvider());
        await conn.ConnectAsync();
        var states = RecordStates(conn);

        await conn.DisconnectAsync();

        Assert.That(conn.Calls, Is.EqualTo(new[] { "open", "stopping", "close" }));
        Assert.That(Snapshot(states), Is.EqualTo(new[] { ConnectionState.Disconnected }));
        var ex = Assert.ThrowsAsync<ConnectionUnavailableException>(() => conn.CommandQueue.RunAsync("x", () => 1));
        Assert.That(ex!.Message, Does.Contain("Disconnected"));
    }

    [Test]
    public async Task BeforeConnect_CommandsFailFast() {
        await using var conn = new FakeConnection(new CountingTimeProvider());
        Assert.That(conn.State, Is.EqualTo(ConnectionState.Disconnected));
        Assert.ThrowsAsync<ConnectionUnavailableException>(() => conn.CommandQueue.RunAsync("x", () => 1));
    }

    [Test]
    public async Task SubscriberException_DoesNotBreakConnection() {
        await using var conn = new FakeConnection(new CountingTimeProvider());
        var seen = 0;
        conn.EventRaised += (_, _) => throw new InvalidOperationException("bad subscriber");
        conn.EventRaised += (_, _) => Interlocked.Increment(ref seen);

        await conn.ConnectAsync();
        conn.Publish(new PowerChanged("fake", true));

        Assert.That(conn.State, Is.EqualTo(ConnectionState.Connected));
        Assert.That(Volatile.Read(ref seen), Is.EqualTo(3), "Connecting, Connected, PowerChanged reach later subscribers");
    }

    [Test]
    public async Task Services_RegisteredByInterface() {
        await using var conn = new FakeConnection(new CountingTimeProvider());
        var power = new StubPower();
        conn.Register<IPowerService>(power);

        Assert.That(conn.Plugin, Is.EqualTo("Fake"));
        Assert.That(conn.Name, Is.EqualTo("fake"));
        Assert.That(conn.Services, Is.EquivalentTo(new[] { typeof(IPowerService) }));
        Assert.That(conn.GetService<IPowerService>(), Is.SameAs(power));
        Assert.That(conn.TryGetService<IPowerService>(out var found), Is.True);
        Assert.That(found, Is.SameAs(power));
        Assert.That(conn.TryGetService<ILightService>(out _), Is.False);
        var ex = Assert.Throws<ServiceNotSupportedException>(() => conn.GetService<ILightService>());
        Assert.That(ex!.Message, Is.EqualTo("Connection 'fake' does not support lights"));
    }

    private sealed class StubPower : IPowerService {
        public Task SetPowerAsync(bool on, CancellationToken ct = default) => Task.CompletedTask;
    }

    // ---- a connection opened only to test it, or to scan, runs no pollers (deferred minor of the plugins review)

    private sealed class Polling(ConnectionConfig config) : ConnectionBase(config, Serilog.Core.Logger.None) {
        public int Polls;
        protected override Task OpenAsync(CancellationToken ct) {
            AddPoller("aiu", TimeSpan.FromMilliseconds(5), _ => {
                Interlocked.Increment(ref Polls);
                return Task.CompletedTask;
            });
            return Task.CompletedTask;
        }
        protected override Task CloseAsync(CancellationToken ct) => Task.CompletedTask;
    }

    [Test]
    public async Task A_connection_opened_without_polling_runs_no_poller() {
        await using var quiet = new Polling(new ConnectionConfig { Id = "t", Plugin = "Fake", NoPolling = true });
        await using var normal = new Polling(new ConnectionConfig { Id = "n", Plugin = "Fake" });

        await quiet.ConnectAsync();
        await normal.ConnectAsync();
        await Task.Delay(100);

        Assert.That(normal.Polls, Is.GreaterThan(0), "the control polls");
        Assert.That(quiet.Polls, Is.Zero);
    }
}
