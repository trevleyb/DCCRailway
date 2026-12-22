using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using Microsoft.Extensions.Time.Testing;

namespace DCCRailway.Service.Test.Fakes;

/// <summary>
/// Minimal <see cref="ConnectionBase"/> for lifecycle tests. <see cref="OpenAsync"/> throws while
/// <see cref="FailOpens"/> is greater than zero, decrementing it each time.
/// </summary>
public sealed class FakeConnection(TimeProvider? time = null, string name = "fake", Serilog.ILogger? logger = null)
    : ConnectionBase(new ConnectionConfig { Name = name, Plugin = "Fake" }, logger ?? Serilog.Core.Logger.None, time) {
    private readonly Lock _sync = new();
    private readonly List<string> _calls = [];
    private int _failOpens;
    private int _openCalls;
    private int _closeCalls;
    private CancellationToken _lastCloseToken;

    public int FailOpens {
        get { lock (_sync) return _failOpens; }
        set { lock (_sync) _failOpens = value; }
    }

    /// <summary>What a failing open throws (null: an IOException "open failed").</summary>
    public Exception? OpenError { get; set; }

    /// <summary>When set, an open doesn't finish until this completes (a slow command station).</summary>
    public Task? HoldOpen { get; set; }

    public int OpenCalls { get { lock (_sync) return _openCalls; } }
    public int CloseCalls { get { lock (_sync) return _closeCalls; } }
    public CancellationToken LastCloseToken { get { lock (_sync) return _lastCloseToken; } }
    public IReadOnlyList<string> Calls { get { lock (_sync) return _calls.ToArray(); } }

    public CommandQueue CommandQueue => Queue;
    public void Fault(Exception ex) => ReportFault(ex);
    public void Poller(string pollerName, TimeSpan interval, Func<CancellationToken, Task> poll) => AddPoller(pollerName, interval, poll);
    public void Register<T>(T service) where T : class => RegisterService(service);
    public void Publish(RailwayEvent e) => Raise(e);

    protected override Task OpenAsync(CancellationToken ct) {
        lock (_sync) {
            _openCalls++;
            _calls.Add("open");
            if (_failOpens > 0) {
                _failOpens--;
                throw OpenError ?? new IOException("open failed");
            }
        }
        return HoldOpen ?? Task.CompletedTask;
    }

    protected override Task CloseAsync(CancellationToken ct) {
        lock (_sync) {
            _closeCalls++;
            _lastCloseToken = ct;
            _calls.Add("close");
        }
        return Task.CompletedTask;
    }

    protected override Task OnStoppingAsync(CancellationToken ct) {
        lock (_sync) _calls.Add("stopping");
        return Task.CompletedTask;
    }
}

/// <summary>
/// <see cref="FakeTimeProvider"/> that counts created timers, so a test can wait until an async loop
/// has armed its next delay before advancing time (otherwise the advance can be missed).
/// </summary>
public sealed class CountingTimeProvider : FakeTimeProvider {
    private int _timersCreated;
    private int _sendBoundsCreated;

    /// <summary>Timers created, other than the waits for turnout sends (<see cref="SendBoundsCreated"/>).</summary>
    public int TimersCreated => Volatile.Read(ref _timersCreated);

    /// <summary>
    /// Waits for turnout sends (<see cref="RailwayService.SendBound"/>) created: counted apart, as whether one is armed
    /// depends on how fast the connection answers.
    /// </summary>
    public int SendBoundsCreated => Volatile.Read(ref _sendBoundsCreated);

    public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) {
        // Register first, then count: a test that sees the count and advances must not beat the registration.
        var timer = base.CreateTimer(callback, state, dueTime, period);
        Interlocked.Increment(ref state is RailwayService.SendBound ? ref _sendBoundsCreated : ref _timersCreated);
        return timer;
    }
}
