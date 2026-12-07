using System.Diagnostics;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Exceptions;

namespace DCCRailway.Service.Test;

[TestFixture]
public class CommandQueueTests {
    private static readonly TimeSpan Wait = TimeSpan.FromSeconds(5);

    [Test]
    public async Task RunsItemsOneAtATime() {
        await using var queue = new CommandQueue("test", TimeSpan.FromSeconds(5));
        var inFlight = 0;
        var maxInFlight = 0;

        var tasks = Enumerable.Range(0, 20).Select(i => Task.Run(() => queue.RunAsync($"item {i}", () => {
            var now = Interlocked.Increment(ref inFlight);
            int seen;
            do {
                seen = Volatile.Read(ref maxInFlight);
            } while (now > seen && Interlocked.CompareExchange(ref maxInFlight, now, seen) != seen);
            Thread.Sleep(5);
            Interlocked.Decrement(ref inFlight);
            return i;
        }))).ToArray();

        var results = await Task.WhenAll(tasks).WaitAsync(Wait);

        Assert.That(maxInFlight, Is.EqualTo(1));
        Assert.That(results, Is.EquivalentTo(Enumerable.Range(0, 20)));
    }

    [Test]
    public async Task PriorityJumpsQueue() {
        await using var queue = new CommandQueue("test", TimeSpan.FromSeconds(5));
        var order = new List<string>();
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();

        var first = queue.RunAsync("first", () => {
            started.Set();
            release.Wait(Wait);
            lock (order) order.Add("first");
        });
        Assert.That(started.Wait(Wait), Is.True, "worker did not start first item");

        var a = queue.RunAsync("A", () => { lock (order) order.Add("A"); });
        var b = queue.RunAsync("B", () => { lock (order) order.Add("B"); });
        var e = queue.RunAsync("E", () => { lock (order) order.Add("E"); }, priority: true);
        release.Set();

        await Task.WhenAll(first, a, b, e).WaitAsync(Wait);
        Assert.That(order, Is.EqualTo(new[] { "first", "E", "A", "B" }));
    }

    [Test]
    public async Task TimeoutFailsCaller() {
        await using var queue = new CommandQueue("test", TimeSpan.FromMilliseconds(50));

        var ex = Assert.ThrowsAsync<TimeoutException>(() => queue.RunAsync("slow", () => Thread.Sleep(200)));
        Assert.That(ex!.Message, Is.EqualTo("'slow' timed out after 50 ms"));

        var next = await queue.RunAsync("next", () => 42).WaitAsync(Wait);
        Assert.That(next, Is.EqualTo(42));
    }

    [Test]
    public async Task NotAccepting_FailsFast() {
        await using var queue = new CommandQueue("nce", TimeSpan.FromSeconds(5));
        queue.IsAccepting = false;
        queue.StateForErrors = ConnectionState.Faulted;
        var ran = false;

        var sw = Stopwatch.StartNew();
        var task = queue.RunAsync("x", () => ran = true);
        Assert.That(task.IsCompleted, Is.True, "should fail synchronously, not queue");
        var ex = Assert.ThrowsAsync<ConnectionUnavailableException>(() => task);
        sw.Stop();

        Assert.That(sw.ElapsedMilliseconds, Is.LessThan(10));
        Assert.That(ex!.Message, Does.Contain("'nce'").And.Contain("Faulted"));
        Assert.That(ran, Is.False);
    }

    [Test]
    public async Task WorkException_PropagatesToCaller() {
        await using var queue = new CommandQueue("test", TimeSpan.FromSeconds(5));

        var ex = Assert.ThrowsAsync<InvalidOperationException>(
            () => queue.RunAsync<int>("bad", () => throw new InvalidOperationException("boom")));
        Assert.That(ex!.Message, Is.EqualTo("boom"));

        var next = await queue.RunAsync("next", () => "ok").WaitAsync(Wait);
        Assert.That(next, Is.EqualTo("ok"));
    }

    [Test]
    public async Task FailPending_CompletesQueuedItems() {
        await using var queue = new CommandQueue("test", TimeSpan.FromSeconds(5));
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var ranCount = 0;

        var blocker = queue.RunAsync("blocker", () => {
            started.Set();
            release.Wait(Wait);
        });
        Assert.That(started.Wait(Wait), Is.True);

        var pending = new[] {
            queue.RunAsync("p1", () => Interlocked.Increment(ref ranCount)),
            queue.RunAsync("p2", () => Interlocked.Increment(ref ranCount), priority: true),
            queue.RunAsync("p3", () => Interlocked.Increment(ref ranCount))
        };
        var reason = new ConnectionUnavailableException("test", ConnectionState.Faulted, "port lost");
        queue.FailPending(reason);

        foreach (var p in pending) {
            var ex = Assert.ThrowsAsync<ConnectionUnavailableException>(() => p);
            Assert.That(ex, Is.SameAs(reason));
        }

        release.Set();
        await blocker.WaitAsync(Wait);
        // A later item proves the worker drained past the failed ones without running them.
        await queue.RunAsync("after", () => { }).WaitAsync(Wait);
        Assert.That(ranCount, Is.EqualTo(0));
    }

    [Test]
    public async Task CancelledBeforeStart_DoesNotRun() {
        await using var queue = new CommandQueue("test", TimeSpan.FromSeconds(5));
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var cts = new CancellationTokenSource();
        var ran = false;

        var blocker = queue.RunAsync("blocker", () => {
            started.Set();
            release.Wait(Wait);
        });
        Assert.That(started.Wait(Wait), Is.True);

        var cancelled = queue.RunAsync("cancelled", () => ran = true, ct: cts.Token);
        cts.Cancel();
        Assert.CatchAsync<OperationCanceledException>(() => cancelled);

        release.Set();
        await blocker.WaitAsync(Wait);
        await queue.RunAsync("after", () => { }).WaitAsync(Wait);
        Assert.That(ran, Is.False);
    }

    [Test]
    public async Task Dispose_FailsQueuedItemsWithObjectDisposed() {
        var queue = new CommandQueue("test", TimeSpan.FromSeconds(5));
        using var started = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var ran = false;

        var blocker = queue.RunAsync("blocker", () => {
            started.Set();
            release.Wait(Wait);
        });
        Assert.That(started.Wait(Wait), Is.True);
        var queued = queue.RunAsync("queued", () => ran = true);

        var dispose = queue.DisposeAsync().AsTask();
        Assert.ThrowsAsync<ObjectDisposedException>(() => queued);
        release.Set();
        await dispose.WaitAsync(Wait);
        await blocker.WaitAsync(Wait);

        Assert.That(ran, Is.False);
        Assert.ThrowsAsync<ObjectDisposedException>(() => queue.RunAsync("late", () => { }));
    }
}
