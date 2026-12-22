using System.Diagnostics.CodeAnalysis;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Controller.Connections;

/// <summary>
/// Base class for controller plugins: owns the connection state machine, the reconnect loop,
/// pollers and the per-connection <see cref="CommandQueue"/>.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item><see cref="ConnectAsync"/>: Connecting → <see cref="OpenAsync"/> → Connected (queue accepts, pollers start).
/// An open failure goes to Faulted and starts the reconnect loop; ConnectAsync itself does not throw for it.</item>
/// <item>While Faulted the reconnect loop calls <see cref="CloseAsync"/> then retries <see cref="OpenAsync"/> after each <see cref="Backoff"/> delay
/// (the last entry repeats) on the injected <see cref="TimeProvider"/>. The state stays Faulted between attempts;
/// a successful attempt goes straight to Connected.</item>
/// <item>Pollers run only while Connected. A poller exception is logged; the poller calls
/// <see cref="ReportFault"/> itself when the failure means the hardware is gone.</item>
/// <item><see cref="DisconnectAsync"/> cancels the reconnect loop, stops pollers, runs <see cref="OnStoppingAsync"/>
/// (queue still accepting, only if Connected), then stops the queue and calls <see cref="CloseAsync"/> → Disconnected.</item>
/// <item>Lifecycle operations (connect, disconnect, reconnect attempts) are serialised; <see cref="ReportFault"/>
/// is synchronous and safe to call from any thread, including pollers and queue work.</item>
/// <item>State-change events are raised while holding an internal lock so they are delivered in order;
/// subscribers must not block. A subscriber exception is logged and ignored.</item>
/// </list>
/// </remarks>
public abstract class ConnectionBase : IConnection {
    public static readonly IReadOnlyList<TimeSpan> Backoff = [
        TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(2), TimeSpan.FromSeconds(5),
        TimeSpan.FromSeconds(10), TimeSpan.FromSeconds(30)
    ];

    /// <summary>Added to the adapter timeout for the queue's per-item timeout.</summary>
    public static readonly TimeSpan QueueTimeoutMargin = TimeSpan.FromMilliseconds(500);

    private readonly TimeProvider _time;

    /// <summary>The clock the connection runs its pollers and reconnects on (a test's fake one in tests).</summary>
    protected TimeProvider Time => _time;
    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly Lock _gate = new();
    private readonly Dictionary<Type, object> _services = new();
    private readonly List<Poller> _pollers = [];
    private readonly List<Task> _pollerTasks = [];
    private volatile ConnectionState _state = ConnectionState.Disconnected;
    private bool _wanted; // user asked to be connected (ConnectAsync without a later DisconnectAsync)
    private CancellationTokenSource? _reconnectCts;
    private CancellationTokenSource? _pollCts;
    private bool _disposed;

    /// <param name="answerTime">how long one command may take to answer (the plugin's settings); default 2 s.</param>
    protected ConnectionBase(ConnectionConfig config, ILogger logger, TimeProvider? time = null, TimeSpan? answerTime = null) {
        ArgumentNullException.ThrowIfNull(config);
        ArgumentNullException.ThrowIfNull(logger);
        Config = config;
        Logger = logger;
        _time = time ?? TimeProvider.System;
        // The adapter's own read timeout fires first (with its clearer TimeoutException); the queue's is the backstop.
        Queue = new CommandQueue(config.Name, (answerTime ?? TimeSpan.FromMilliseconds(AdapterConfig.DefaultTimeoutMs)) + QueueTimeoutMargin) {
            IsAccepting = false,
            StateForErrors = ConnectionState.Disconnected
        };
    }

    protected CommandQueue Queue { get; }
    protected ConnectionConfig Config { get; }
    protected ILogger Logger { get; }

    public string Name => Config.Name;
    public string Plugin => Config.Plugin;
    public ConnectionState State => _state;

    public IReadOnlyCollection<Type> Services {
        get {
            lock (_services) return _services.Keys.ToArray();
        }
    }

    public event EventHandler<RailwayEvent>? EventRaised;

    /// <summary>Open the adapter / hardware. Throw on failure.</summary>
    protected abstract Task OpenAsync(CancellationToken ct);

    /// <summary>
    /// Close the adapter / hardware. Called on disconnect (also when Faulted) and also before each reconnect attempt,
    /// so it must be idempotent and tolerate a half-open or already-closed adapter. Always receives
    /// <see cref="CancellationToken.None"/> so closing the port is never skipped.
    /// </summary>
    protected abstract Task CloseAsync(CancellationToken ct);

    /// <summary>Last chance to send commands (e.g. stop-on-disconnect e-stop) before the queue closes. Only called when Connected.</summary>
    protected virtual Task OnStoppingAsync(CancellationToken ct) => Task.CompletedTask;

    protected void RegisterService<T>(T service) where T : class {
        ArgumentNullException.ThrowIfNull(service);
        lock (_services) _services[typeof(T)] = service;
    }

    public bool TryGetService<T>([NotNullWhen(true)] out T? service) where T : class {
        lock (_services) {
            if (_services.TryGetValue(typeof(T), out var found)) {
                service = (T)found;
                return true;
            }
        }
        service = null;
        return false;
    }

    public T GetService<T>() where T : class =>
        TryGetService<T>(out var service) ? service : throw new ServiceNotSupportedException(Name, typeof(T).Name);

    /// <summary>Adds a poller that runs every <paramref name="interval"/> while Connected.</summary>
    protected void AddPoller(string name, TimeSpan interval, Func<CancellationToken, Task> poll) {
        ArgumentNullException.ThrowIfNull(poll);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(interval, TimeSpan.Zero);
        if (Config.NoPolling) return; // opened only to test it or to scan: nothing is read on a timer
        var poller = new Poller(name, interval, poll);
        CancellationToken token;
        lock (_gate) {
            _pollers.Add(poller);
            if (_state != ConnectionState.Connected || _pollCts is null) return;
            token = _pollCts.Token;
        }
        StartPoller(poller, token);
    }

    /// <summary>Raises <paramref name="e"/> to every subscriber; a throwing subscriber is logged and skipped.</summary>
    protected void Raise(RailwayEvent e) {
        ArgumentNullException.ThrowIfNull(e);
        var handlers = EventRaised;
        if (handlers is null) return;
        foreach (var handler in handlers.GetInvocationList().Cast<EventHandler<RailwayEvent>>()) {
            try {
                handler(this, e);
            } catch (Exception ex) {
                Logger.Error(ex, "Connection {Connection}: event subscriber threw handling {Event}", Name, e.GetType().Name);
            }
        }
    }

    /// <summary>
    /// Report that the hardware has gone away: → Faulted, queue stops accepting, pending commands fail with
    /// <see cref="ConnectionUnavailableException"/>, reconnect loop starts. Ignored unless Connected.
    /// </summary>
    protected void ReportFault(Exception ex) {
        ArgumentNullException.ThrowIfNull(ex);
        if (EnterFaulted(ex.Message, fromConnecting: false)) {
            Logger.Error(ex, "Connection {Connection} faulted: {Reason}", Name, ex.Message);
        } else {
            // Already faulted, reconnecting or closing: a command or poll cut off by that, not a new fault.
            Logger.Debug("Connection {Connection}: {Reason} (while {State}; not a new fault)", Name, ex.Message, State);
        }
    }

    public async Task ConnectAsync(CancellationToken ct = default) {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _lifecycle.WaitAsync(ct).ConfigureAwait(false);
        try {
            lock (_gate) {
                if (_state == ConnectionState.Connected) return;
                _wanted = true;
                CancelReconnectLocked();
                SetStateLocked(ConnectionState.Connecting, null);
            }

            try {
                await OpenAsync(ct).ConfigureAwait(false);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                lock (_gate) {
                    _wanted = false;
                    SetStateLocked(ConnectionState.Disconnected, "connect cancelled");
                }
                await SafeCloseAsync().ConfigureAwait(false);
                throw;
            } catch (DCCRailway.Controller.Exceptions.AdapterException ex) {
                // The port could not be opened (not there, in use): the cable or the port, not the program, so no stack trace.
                Logger.Warning("Connection {Connection}: open failed: {Reason}", Name, ex.Message);
                EnterFaulted(ex.Message, fromConnecting: true);
                return;
            } catch (Exception ex) {
                Logger.Warning(ex, "Connection {Connection}: open failed: {Reason}", Name, ex.Message);
                EnterFaulted(ex.Message, fromConnecting: true);
                return;
            }

            EnterConnected(CancellationToken.None);
        } finally {
            _lifecycle.Release();
        }
    }

    public async Task DisconnectAsync(CancellationToken ct = default) {
        lock (_gate) {
            _wanted = false;
            CancelReconnectLocked();
        }

        await _lifecycle.WaitAsync(ct).ConfigureAwait(false);
        try {
            ConnectionState was;
            Task[] pollers;
            lock (_gate) {
                was = _state;
                if (was == ConnectionState.Disconnected) return;
                pollers = StopPollersLocked();
            }

            try {
                await Task.WhenAll(pollers).ConfigureAwait(false);
            } catch (Exception ex) {
                Logger.Warning(ex, "Connection {Connection}: poller failed while stopping", Name);
            }

            if (was == ConnectionState.Connected) {
                try {
                    await OnStoppingAsync(ct).ConfigureAwait(false);
                } catch (Exception ex) {
                    Logger.Warning(ex, "Connection {Connection}: OnStopping failed", Name);
                }
            }

            lock (_gate) {
                Queue.IsAccepting = false;
                Queue.StateForErrors = ConnectionState.Disconnected;
                Queue.FailPending(new ConnectionUnavailableException(Name, ConnectionState.Disconnected, "disconnected"));
            }

            await SafeCloseAsync().ConfigureAwait(false);

            lock (_gate) SetStateLocked(ConnectionState.Disconnected, null);
        } finally {
            _lifecycle.Release();
        }
    }

    public async ValueTask DisposeAsync() {
        if (_disposed) return;
        try {
            await DisconnectAsync().ConfigureAwait(false);
        } finally {
            _disposed = true;
            await Queue.DisposeAsync().ConfigureAwait(false);
        }
        GC.SuppressFinalize(this);
    }

    // ---- state transitions -------------------------------------------------------------------

    private void EnterConnected(CancellationToken guard) {
        CancellationToken pollToken;
        Poller[] pollers;
        lock (_gate) {
            if (!_wanted || guard.IsCancellationRequested) return; // disconnect requested meanwhile; it will close
            _reconnectCts = null;
            Queue.StateForErrors = ConnectionState.Connected;
            Queue.IsAccepting = true;
            _pollCts = new CancellationTokenSource();
            pollToken = _pollCts.Token;
            pollers = _pollers.ToArray();
            SetStateLocked(ConnectionState.Connected, null);
        }
        // Started outside the lock: each loop arms its first delay synchronously.
        foreach (var poller in pollers) StartPoller(poller, pollToken);
    }

    /// <returns>True when the connection went to Faulted; false when it was not connected (nothing changed).</returns>
    private bool EnterFaulted(string reason, bool fromConnecting) {
        CancellationToken reconnectToken;
        lock (_gate) {
            if (!_wanted) return false;
            if (_state != ConnectionState.Connected && !(fromConnecting && _state == ConnectionState.Connecting)) return false;
            Queue.IsAccepting = false;
            Queue.StateForErrors = ConnectionState.Faulted;
            StopPollersLocked();
            Queue.FailPending(new ConnectionUnavailableException(Name, ConnectionState.Faulted, reason));
            CancelReconnectLocked();
            _reconnectCts = new CancellationTokenSource();
            reconnectToken = _reconnectCts.Token;
            SetStateLocked(ConnectionState.Faulted, reason);
        }
        // Runs synchronously until the first backoff delay is armed.
        _ = ReconnectLoopAsync(reconnectToken);
        return true;
    }

    private async Task ReconnectLoopAsync(CancellationToken ct) {
        try {
            for (var attempt = 0; !ct.IsCancellationRequested; attempt++) {
                var delay = Backoff[Math.Min(attempt, Backoff.Count - 1)];
                try {
                    await Task.Delay(delay, _time, ct).ConfigureAwait(false);
                    await _lifecycle.WaitAsync(ct).ConfigureAwait(false);
                } catch (OperationCanceledException) {
                    return;
                }

                try {
                    if (ct.IsCancellationRequested) return;
                    Logger.Information("Connection {Connection}: reconnect attempt {Attempt}", Name, attempt + 1);
                    // Release whatever the fault / failed open left half-open before reopening.
                    await SafeCloseAsync().ConfigureAwait(false);
                    if (ct.IsCancellationRequested) return;
                    try {
                        await OpenAsync(ct).ConfigureAwait(false);
                    } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                        return;
                    } catch (Exception ex) {
                        var next = Backoff[Math.Min(attempt + 1, Backoff.Count - 1)];
                        Logger.Warning("Connection {Connection}: reconnect attempt {Attempt} failed ({Reason}); retrying in {Delay}",
                            Name, attempt + 1, ex.Message, next);
                        continue;
                    }

                    Logger.Information("Connection {Connection}: reconnected", Name);
                    EnterConnected(ct);
                    return;
                } finally {
                    _lifecycle.Release();
                }
            }
        } catch (Exception ex) {
            Logger.Error(ex, "Connection {Connection}: reconnect loop failed", Name);
        }
    }

    // Caller holds _gate.
    private void SetStateLocked(ConnectionState state, string? reason) {
        if (_state == state) return;
        _state = state;
        Logger.Information("Connection {Connection} → {State} {Reason}", Name, state, reason);
        Raise(new ConnectionStateChanged(Name, state, reason));
    }

    // Caller holds _gate.
    private void CancelReconnectLocked() {
        _reconnectCts?.Cancel();
        _reconnectCts = null;
    }

    // Caller holds _gate. Returns the running poller loops so the caller can await them outside the lock.
    private Task[] StopPollersLocked() {
        _pollCts?.Cancel();
        _pollCts = null;
        var tasks = _pollerTasks.ToArray();
        _pollerTasks.Clear();
        return tasks;
    }

    // Always CancellationToken.None: a cancelled caller token must not skip closing the port.
    private async Task SafeCloseAsync() {
        try {
            await CloseAsync(CancellationToken.None).ConfigureAwait(false);
        } catch (Exception ex) {
            Logger.Warning(ex, "Connection {Connection}: close failed", Name);
        }
    }

    // ---- pollers -----------------------------------------------------------------------------

    private void StartPoller(Poller poller, CancellationToken ct) {
        var task = PollLoopAsync(poller, ct);
        lock (_gate) {
            if (!task.IsCompleted) _pollerTasks.Add(task);
        }
    }

    private async Task PollLoopAsync(Poller poller, CancellationToken ct) {
        while (!ct.IsCancellationRequested) {
            try {
                await Task.Delay(poller.Interval, _time, ct).ConfigureAwait(false);
            } catch (OperationCanceledException) {
                return;
            }
            try {
                await poller.Poll(ct).ConfigureAwait(false);
            } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                return;
            } catch (Exception ex) when (_state != ConnectionState.Connected) {
                // Cut off by the connection's own loss, reconnect or close: the fault is reported once, elsewhere.
                Logger.Debug("Connection {Connection}: poller {Poller} stopped by the connection going {State}: {Reason}", Name, poller.Name, _state, ex.Message);
            } catch (Exception ex) {
                Logger.Warning(ex, "Connection {Connection}: poller {Poller} failed", Name, poller.Name);
            }
        }
    }

    private sealed record Poller(string Name, TimeSpan Interval, Func<CancellationToken, Task> Poll);
}
