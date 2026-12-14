using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;

namespace DCCRailway.Web.State;

/// <summary>
/// The web app's live view of the railway. It holds no state of its own: <see cref="Snapshot"/> is always the control's, so
/// nothing shows that the server has not reported. What it adds is change notices by item: it reads the control's events and
/// tells each watcher when its own item changed, so a component re-renders only for what it shows; and it keeps
/// <see cref="Link"/>, so that while the server is lost everything can be shown as not known.
/// </summary>
/// <remarks>
/// <para>Watchers are called one event at a time, on the synchronisation context <see cref="Start"/> was called on (Blazor's,
/// when there is one). A watcher that throws does not stop the others or the events. No lock is held while a watcher runs,
/// so a watcher may watch, or dispose its own watch (or any other), from inside its callback: a watch disposed during an
/// event is not called after that.</para>
/// <para>If the event stream fails or ends while still wanted, <see cref="Link"/> becomes <see cref="LinkState.Lost"/> and
/// every watcher is told; the events are not read again (the control reconnects to its server itself, inside the stream).</para>
/// </remarks>
public sealed class RailwayState : IAsyncDisposable {
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private Watcher[] _watchers = [];
    private volatile LinkInfo _link = new(LinkState.Connecting, null);
    private Task _loop = Task.CompletedTask;
    private int _started;
    private int _disposed;

    public RailwayState(IRailwayControl control) {
        ArgumentNullException.ThrowIfNull(control);
        Control = control;
    }

    /// <summary>The railway: commands go to it, and every read comes from it.</summary>
    public IRailwayControl Control { get; }

    /// <summary>The link to the railway; <see cref="LinkState.Connecting"/> until <see cref="Start"/>.</summary>
    public LinkState Link => _link.State;

    /// <summary>Why a restart is required, as the failed restart said it; null in every other <see cref="Link"/> state.</summary>
    public string? LinkReason => _link.Reason;

    /// <summary>The railway's state now: the control's, read afresh on every call and never cached.</summary>
    public RailwaySnapshot Snapshot => Control.Snapshot();

    /// <summary>Begins reading the control's events. Calling it again does nothing.</summary>
    /// <exception cref="ObjectDisposedException">this has been disposed.</exception>
    public void Start() {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) == 1, this);
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        // Runs here until its first wait (so the control has subscribed when this returns), then on this context.
        _loop = RunAsync(_stop.Token);
    }

    /// <summary>Calls <paramref name="changed"/> each time the item <paramref name="key"/> may have changed, and whenever everything may have.</summary>
    /// <returns>Dispose it to stop.</returns>
    public IDisposable Watch(StateKey key, Action changed) {
        ArgumentNullException.ThrowIfNull(key.Id);
        return Add(new Watcher(this, changed, key.Kind, key.Id));
    }

    /// <summary>Calls <paramref name="changed"/> each time any item of <paramref name="kind"/>, or the list of them, may have changed.</summary>
    /// <returns>Dispose it to stop.</returns>
    public IDisposable Watch(StateKind kind, Action changed) => Add(new Watcher(this, changed, kind, null));

    /// <summary>Calls <paramref name="changed"/> each time <see cref="Link"/> may have changed (and whenever everything may have).</summary>
    /// <returns>Dispose it to stop.</returns>
    public IDisposable WatchLink(Action changed) => Add(new Watcher(this, changed, null, null));

    /// <summary>Stops reading events and drops every watcher. The control is the caller's, and is not disposed.</summary>
    public async ValueTask DisposeAsync() {
        if (Interlocked.Exchange(ref _disposed, 1) == 1) return;
        await _stop.CancelAsync().ConfigureAwait(false);
        try {
            await _loop.ConfigureAwait(false);
        } catch (Exception) {
            // RunAsync handles its own failures; nothing it could still throw is worth more than a clean dispose.
        }
        lock (_gate) {
            foreach (var w in _watchers) w.Disposed = true;
            _watchers = [];
        }
        _stop.Dispose();
    }

    // ---- the event loop

    private async Task RunAsync(CancellationToken ct) {
        try {
            var events = Control.ReadEventsAsync(ct); // a subscription: nothing after it is missed
            if (SetLink(Control is RailwayApiClient { Available: false } ? LinkState.Lost : LinkState.Live, null)) Wake(w => w.IsLink);
            await foreach (var e in events.WithCancellation(ct)) {
                if (ct.IsCancellationRequested) return;
                Deliver(e);
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return;
        } catch (Exception) {
            // Falls through: a stream that fails is lost, as is one that ends.
        }
        if (ct.IsCancellationRequested) return;
        SetLink(LinkState.Lost, null);
        Wake(_ => true);
    }

    /// <summary>Tells the watchers an event concerns, as the table in the plan says.</summary>
    private void Deliver(RailwayEvent e) {
        switch (e) {
            case ConnectionStateChanged c when c.Connection == RailwayApiClient.ServerConnection:
                SetLink(c.State == ConnectionState.Connected ? LinkState.Live : LinkState.Lost, null);
                Wake(_ => true);
                return;
            case ConfigChanged or ServiceRestarted:
                SetLink(LinkState.Live, null);
                Wake(_ => true);
                return;
            case RestartRequired r:
                SetLink(LinkState.RestartRequired, r.Reason);
                Wake(_ => true);
                return;
            case CommandFailed:
                return;
        }

        var (kind, ids) = Concerns(e);
        if (kind is not { } k) return; // an event that changes nothing a snapshot shows
        var comparer = k == StateKind.Connection ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        Wake(w => w.Kind == k && (w.Id is null || ids is null || ids.Contains(w.Id, comparer)));
    }

    /// <summary>The kind an event concerns, and which of its items (null: every one).</summary>
    private (StateKind? Kind, IReadOnlyCollection<string>? Ids) Concerns(RailwayEvent e) => e switch {
        TurnoutPositionChanged t  => (StateKind.Turnout, [t.TurnoutId]),
        TurnoutFeedbackMismatch t => (StateKind.Turnout, [t.TurnoutId]),
        TurnoutChanged t          => (StateKind.Turnout, ByConfig(c => c.Turnouts.Where(x => Same(x.Connection, t.Connection) && x.Address == t.Address).Select(x => x.Id))),
        LightChanged l            => (StateKind.Light, ByConfig(c => c.Lights.Where(x => Same(x.Connection, l.Connection) && x.Address == l.Address).Select(x => x.Id))),
        LocoStateChanged l        => (StateKind.Loco, ByConfig(c => c.Locos.Where(x => IsLoco(c, x, l)).Select(x => x.Id))),
        SensorChanged             => (StateKind.Sensor, null),
        BlockChanged b            => (StateKind.Block, [b.BlockId]),
        SignalChanged s           => (StateKind.Signal, [s.MastId]),
        SignalStateChanged s      => (StateKind.Signal, [s.MastId]),
        SignalAspectSent          => (StateKind.Signal, null),
        RouteStateChanged r       => (StateKind.Route, [r.RouteId]),
        PowerChanged p            => (StateKind.Connection, [p.Connection]),
        ConnectionStateChanged c  => (StateKind.Connection, [c.Connection]),
        _                         => (null, null)
    };

    /// <summary>The ids <paramref name="select"/> picks from the running config; null (every item) when there is no snapshot to read.</summary>
    private IReadOnlyCollection<string>? ByConfig(Func<ConfigSnapshot, IEnumerable<string>> select) {
        try {
            return select(Control.Snapshot().Config).ToList();
        } catch (Exception) {
            return null;
        }
    }

    /// <summary>A loco is on its own connection, or the default throttle connection when it names none.</summary>
    private static bool IsLoco(ConfigSnapshot config, LocoConfig loco, LocoStateChanged e) {
        if ((loco.Connection ?? config.DefaultThrottleConnection) is not { } connection || !Same(connection, e.Connection)) return false;
        var address = loco.DccAddress();
        return address.Address == e.Address.Address && address.AddressType == e.Address.AddressType;
    }

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    // ---- watchers

    /// <summary>Sets the link; true when it changed.</summary>
    private bool SetLink(LinkState state, string? reason) {
        var next = new LinkInfo(state, reason);
        if (_link == next) return false;
        _link = next;
        return true;
    }

    private IDisposable Add(Watcher watcher) {
        lock (_gate) {
            if (Volatile.Read(ref _disposed) == 1) watcher.Disposed = true; // never called
            else _watchers = [.._watchers, watcher];
        }
        return watcher;
    }

    private void Remove(Watcher watcher) {
        lock (_gate) {
            watcher.Disposed = true;
            _watchers = Array.FindAll(_watchers, w => w != watcher);
        }
    }

    /// <summary>Calls each watcher <paramref name="wanted"/> picks, in the order they came, holding no lock.</summary>
    private void Wake(Func<Watcher, bool> wanted) {
        Watcher[] watchers;
        lock (_gate) watchers = _watchers;
        foreach (var w in watchers) {
            if (w.Disposed || !wanted(w)) continue;
            try {
                w.Changed();
            } catch (Exception) {
                // One component's failure is its own: the others, and the events, carry on.
            }
        }
    }

    private sealed record LinkInfo(LinkState State, string? Reason);

    /// <summary>A watch: of one item (kind and id), of a kind (no id), or of the link (no kind).</summary>
    private sealed class Watcher(RailwayState owner, Action changed, StateKind? kind, string? id) : IDisposable {
        public Action Changed { get; } = changed ?? throw new ArgumentNullException(nameof(changed));
        public StateKind? Kind { get; } = kind;
        public string? Id { get; } = id;
        public bool IsLink => Kind is null;
        public volatile bool Disposed;

        public void Dispose() => owner.Remove(this);
    }
}
