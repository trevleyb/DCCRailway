using System.Threading.Channels;
using DCCRailway.Controller.Connections.Exceptions;

namespace DCCRailway.Controller.Connections;

/// <summary>
/// Serialises all adapter I/O for one controller connection. Work items are synchronous
/// delegates (blocking serial I/O) executed one at a time on a dedicated long-running worker.
/// Priority items (emergency stop) are always taken before normal items.
/// </summary>
/// <remarks>
/// Semantics:
/// <list type="bullet">
/// <item>Timeout is measured from when the item <em>starts executing</em>, not from enqueue, so a
/// slow predecessor does not cause followers to time out. On timeout the caller receives
/// <see cref="TimeoutException"/>; the work itself cannot be aborted and runs to completion
/// on the worker, after which the worker continues with the next item.</item>
/// <item>A caller's <see cref="CancellationToken"/> cancelled before the item starts completes the
/// caller with <see cref="OperationCanceledException"/> and the item never runs. Cancellation after
/// the item has started is ignored (blocking I/O cannot be interrupted safely).</item>
/// <item>When <see cref="IsAccepting"/> is false, RunAsync returns an already-faulted task with
/// <see cref="ConnectionUnavailableException"/> carrying <see cref="StateForErrors"/>.</item>
/// <item><see cref="DisposeAsync"/> stops accepting work, fails every queued not-yet-started item with
/// <see cref="ObjectDisposedException"/>, lets any in-flight item finish (waiting at most the default
/// timeout) and stops the worker. RunAsync after disposal returns a task faulted with
/// <see cref="ObjectDisposedException"/>.</item>
/// </list>
/// </remarks>
public sealed class CommandQueue : IAsyncDisposable {
    private readonly string _connectionName;
    private readonly TimeSpan _defaultTimeout;
    private readonly Channel<WorkItem> _priority = Channel.CreateUnbounded<WorkItem>();
    private readonly Channel<WorkItem> _normal = Channel.CreateUnbounded<WorkItem>();
    private readonly SemaphoreSlim _available = new(0);
    private readonly CancellationTokenSource _stop = new();
    private readonly Lock _gate = new();
    private readonly Task _worker;
    private volatile bool _isAccepting = true;
    private volatile ConnectionState _stateForErrors = ConnectionState.Disconnected;
    private bool _disposed;

    public CommandQueue(string connectionName, TimeSpan defaultTimeout) {
        _connectionName = connectionName;
        _defaultTimeout = defaultTimeout;
        _worker = Task.Factory.StartNew(WorkerLoop, CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    /// <summary>Timeout for items that do not give their own.</summary>
    public TimeSpan DefaultTimeout => _defaultTimeout;

    /// <summary>When false, RunAsync fails immediately with <see cref="ConnectionUnavailableException"/>.</summary>
    public bool IsAccepting {
        get => _isAccepting;
        set => _isAccepting = value;
    }

    /// <summary>The connection state reported in the fail-fast <see cref="ConnectionUnavailableException"/>.</summary>
    public ConnectionState StateForErrors {
        get => _stateForErrors;
        set => _stateForErrors = value;
    }

    /// <param name="timeout">this item's own timeout, for a command known to answer slowly; null: <see cref="DefaultTimeout"/>.</param>
    public Task<T> RunAsync<T>(string description, Func<T> work, bool priority = false, CancellationToken ct = default, TimeSpan? timeout = null) {
        ArgumentNullException.ThrowIfNull(work);
        var item = new WorkItem<T>(description, work) { Timeout = timeout };
        Enqueue(item, priority, ct);
        return item.Completion.Task;
    }

    public Task RunAsync(string description, Action work, bool priority = false, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(work);
        return RunAsync<object?>(description, () => {
            work();
            return null;
        }, priority, ct);
    }

    /// <summary>Completes every queued, not-yet-started item with <paramref name="reason"/>.</summary>
    public void FailPending(Exception reason) {
        ArgumentNullException.ThrowIfNull(reason);
        lock (_gate) {
            Drain(reason);
        }
    }

    public async ValueTask DisposeAsync() {
        lock (_gate) {
            if (_disposed) return;
            _disposed = true;
            _isAccepting = false;
            Drain(new ObjectDisposedException(nameof(CommandQueue), $"Command queue for '{_connectionName}' was disposed"));
        }
        _priority.Writer.TryComplete();
        _normal.Writer.TryComplete();
        await _stop.CancelAsync().ConfigureAwait(false);

        try {
            if (_defaultTimeout == Timeout.InfiniteTimeSpan) await _worker.ConfigureAwait(false);
            else await _worker.WaitAsync(_defaultTimeout).ConfigureAwait(false);
        } catch (TimeoutException) {
            // In-flight item is still blocked; the worker exits once it returns.
        }
        // Worker may still be finishing an in-flight item if we timed out, so only dispose
        // what the worker no longer touches.
        if (_worker.IsCompleted) {
            _available.Dispose();
            _stop.Dispose();
        }
    }

    private void Enqueue(WorkItem item, bool priority, CancellationToken ct) {
        if (ct.IsCancellationRequested) {
            item.TryAbandon(new OperationCanceledException(ct));
            return;
        }
        lock (_gate) {
            if (_disposed) {
                item.TryAbandon(new ObjectDisposedException(nameof(CommandQueue), $"Command queue for '{_connectionName}' was disposed"));
                return;
            }
            if (!_isAccepting) {
                item.TryAbandon(new ConnectionUnavailableException(_connectionName, _stateForErrors, "not accepting commands"));
                return;
            }
            if (ct.CanBeCanceled) {
                item.CancellationRegistration = ct.Register(static (state, token) =>
                    ((WorkItem)state!).TryAbandon(new OperationCanceledException(token)), item);
            }
            (priority ? _priority : _normal).Writer.TryWrite(item);
            _available.Release();
        }
    }

    // Caller holds _gate. Semaphore counts are left in place; the worker treats a wake with
    // nothing to read as a no-op.
    private void Drain(Exception reason) {
        while (_priority.Reader.TryRead(out var item)) item.Discard(reason);
        while (_normal.Reader.TryRead(out var item)) item.Discard(reason);
    }

    private void WorkerLoop() {
        var stop = _stop.Token;
        while (true) {
            try {
                _available.Wait(stop);
            } catch (OperationCanceledException) {
                return;
            }

            if (!_priority.Reader.TryRead(out var item) && !_normal.Reader.TryRead(out item)) continue;
            if (!item.TryStart()) continue; // cancelled or failed while queued

            item.Execute(item.Timeout ?? _defaultTimeout);
        }
    }

    private abstract class WorkItem(string description) {
        private const int Queued = 0, Started = 1, Abandoned = 2;
        private int _state = Queued;

        public string Description { get; } = description;
        public CancellationTokenRegistration CancellationRegistration { get; set; }

        /// <summary>Its own timeout; null: the queue's default.</summary>
        public TimeSpan? Timeout { get; init; }

        public bool TryStart() {
            var started = Interlocked.CompareExchange(ref _state, Started, Queued) == Queued;
            CancellationRegistration.Dispose();
            return started;
        }

        public void Discard(Exception reason) {
            TryAbandon(reason);
            CancellationRegistration.Dispose();
        }

        public void TryAbandon(Exception reason) {
            if (Interlocked.CompareExchange(ref _state, Abandoned, Queued) == Queued) {
                if (reason is OperationCanceledException oce) SetCanceled(oce);
                else SetException(reason);
            }
        }

        public void Execute(TimeSpan timeout) {
            _timeout = timeout;
            using var timer = timeout == System.Threading.Timeout.InfiniteTimeSpan
                ? null
                : new Timer(static s => {
                    var self = (WorkItem)s!;
                    self.SetException(new TimeoutException(
                        $"'{self.Description}' timed out after {(long)self._timeout.TotalMilliseconds} ms"));
                }, this, timeout, System.Threading.Timeout.InfiniteTimeSpan);
            try {
                Invoke();
            } catch (Exception ex) {
                SetException(ex);
            }
        }

        private TimeSpan _timeout;

        protected abstract void Invoke();
        protected abstract void SetException(Exception ex);
        protected abstract void SetCanceled(OperationCanceledException oce);
    }

    private sealed class WorkItem<T>(string description, Func<T> work) : WorkItem(description) {
        public TaskCompletionSource<T> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override void Invoke() => Completion.TrySetResult(work());
        protected override void SetException(Exception ex) => Completion.TrySetException(ex);
        protected override void SetCanceled(OperationCanceledException oce) => Completion.TrySetCanceled(oce.CancellationToken);
    }
}
