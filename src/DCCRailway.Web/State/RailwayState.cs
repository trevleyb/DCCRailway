using DCCRailway.Client;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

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
/// event is not called after that. A watcher's exception is logged (Error) with what it watches.</para>
/// <para>If the event stream fails or ends while still wanted, <see cref="Link"/> becomes <see cref="LinkState.Lost"/> with
/// <see cref="LinkReason"/> saying why, it is logged (Warning), and every watcher is told; the events are not read again
/// (the control reconnects to its server itself, inside the stream).</para>
/// </remarks>
public sealed class RailwayState : IAsyncDisposable {
    private readonly ILogger _logger;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private Watcher[] _watchers = [];
    private volatile LinkInfo _link = new(LinkState.Connecting, null);
    // The event loop, once Start has begun it: a dispose that sees Start began waits for it here.
    private readonly TaskCompletionSource<Task> _loop = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private bool _started; // under _gate
    private bool _disposed; // under _gate

    /// <param name="control">The railway; the caller's, not disposed with this.</param>
    /// <param name="logger">Where a failing watcher or event stream is logged; none when null.</param>
    public RailwayState(IRailwayControl control, ILogger<RailwayState>? logger = null) {
        ArgumentNullException.ThrowIfNull(control);
        Control = control;
        _logger = logger ?? (ILogger)NullLogger.Instance;
    }

    /// <summary>The railway: commands go to it, and every read comes from it.</summary>
    public IRailwayControl Control { get; }

    /// <summary>What only a server offers (history, ports, plugins, pictures, layouts): the control, when it is a server's client; else null.</summary>
    public IRailwayServer? Server => Control as IRailwayServer;

    /// <summary>The link to the railway; <see cref="LinkState.Connecting"/> until <see cref="Start"/>.</summary>
    public LinkState Link => _link.State;

    /// <summary>
    /// Why the link is not live, when known: for <see cref="LinkState.RestartRequired"/>, as the failed restart said it; for
    /// <see cref="LinkState.Lost"/> after the event stream failed, its error. Null otherwise.
    /// </summary>
    public string? LinkReason => _link.Reason;

    /// <summary>The railway's state now: the control's, read afresh on every call and never cached.</summary>
    public RailwaySnapshot Snapshot => Control.Snapshot();

    /// <summary>The bay turntable <paramref name="id"/>'s bridge is at, as the server last said; null when not known.</summary>
    public int? Turntable(string id) {
        try {
            return Snapshot.Turntables?.FirstOrDefault(t => t.Id == id)?.Bay;
        } catch (InvalidOperationException) {
            return null; // no snapshot yet
        }
    }

    /// <summary>Begins reading the control's events. Calling it again does nothing.</summary>
    /// <exception cref="ObjectDisposedException">this has been disposed.</exception>
    public void Start() {
        // Decided under the lock, so a dispose racing this either stops it starting or waits for the loop (and stops it).
        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_started) return;
            _started = true;
        }
        // Outside the lock, as it may call link watchers. Runs here until its first wait (so the control has subscribed when
        // this returns), then on this context. It handles its own failures, so it always gives a task.
        _loop.SetResult(RunAsync(_stop.Token));
    }

    /// <summary>Calls <paramref name="changed"/> each time the item <paramref name="key"/> may have changed, and whenever everything may have.</summary>
    /// <returns>Dispose it to stop.</returns>
    public IDisposable Watch(StateKey key, Action changed) => Watch(key, Ignore(changed));

    /// <summary>
    /// Calls <paramref name="changed"/> each time the item <paramref name="key"/> may have changed (<see cref="State.Wake.Item"/>),
    /// and whenever everything may have (<see cref="State.Wake.Everything"/>).
    /// </summary>
    /// <returns>Dispose it to stop.</returns>
    public IDisposable Watch(StateKey key, Action<Wake> changed) {
        ArgumentNullException.ThrowIfNull(key.Id);
        return Add(new Watcher(this, changed, key.Kind, key.Id));
    }

    /// <summary>Calls <paramref name="changed"/> each time any item of <paramref name="kind"/>, or the list of them, may have changed.</summary>
    /// <returns>Dispose it to stop.</returns>
    public IDisposable Watch(StateKind kind, Action changed) => Watch(kind, Ignore(changed));

    /// <summary>
    /// Calls <paramref name="changed"/> each time any item of <paramref name="kind"/> may have changed (<see cref="State.Wake.Item"/>),
    /// and whenever everything, the list of them included, may have (<see cref="State.Wake.Everything"/>).
    /// </summary>
    /// <returns>Dispose it to stop.</returns>
    public IDisposable Watch(StateKind kind, Action<Wake> changed) => Add(new Watcher(this, changed, kind, null));

    /// <summary>Calls <paramref name="changed"/> each time <see cref="Link"/> may have changed (and whenever everything may have).</summary>
    /// <returns>Dispose it to stop.</returns>
    public IDisposable WatchLink(Action changed) => Add(new Watcher(this, Ignore(changed), null, null));

    /// <summary>
    /// Calls <paramref name="changed"/> once for every event read, of every kind (a failed command, a restart and the link
    /// lost or regained included), and when the event stream is lost.
    /// </summary>
    /// <returns>Dispose it to stop.</returns>
    public IDisposable WatchEvents(Action changed) => Add(new Watcher(this, Ignore(changed), null, null, events: true));

    private static Action<Wake> Ignore(Action changed) {
        ArgumentNullException.ThrowIfNull(changed);
        return _ => changed();
    }

    /// <summary>Stops reading events and drops every watcher. The control is the caller's, and is not disposed.</summary>
    public async ValueTask DisposeAsync() {
        bool started;
        lock (_gate) {
            if (_disposed) return;
            _disposed = true;
            started = _started;
        }
        await _stop.CancelAsync().ConfigureAwait(false);
        try {
            if (started) await (await _loop.Task.ConfigureAwait(false)).ConfigureAwait(false);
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
        string failure;
        Exception? error = null;
        try {
            var events = Control.ReadEventsAsync(ct); // a subscription: nothing after it is missed
            // Read after subscribing: a change on its way is then still heard, and corrects this.
            var (link, reason) = Control switch {
                RailwayApiClient { Available: false }               => (LinkState.Lost, null),
                RailwayApiClient { RestartReason: { } restartWhy } => (LinkState.RestartRequired, restartWhy),
                _                                                   => (LinkState.Live, (string?)null)
            };
            if (SetLink(link, reason)) Notify(w => w.IsLink, Wake.Everything);
            await foreach (var e in events.WithCancellation(ct)) {
                if (ct.IsCancellationRequested) return;
                Deliver(e);
            }
            failure = "the event stream ended";
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            return;
        } catch (Exception ex) {
            failure = ex.Message; // a stream that fails is lost, as is one that ends
            error = ex;
        }
        if (ct.IsCancellationRequested) return;
        _logger.LogWarning(error, "Railway event stream lost: {Reason}", failure);
        SetLink(LinkState.Lost, failure);
        Notify(_ => true, Wake.Everything);
    }

    /// <summary>Tells the watchers an event concerns, as the table in the plan says.</summary>
    private void Deliver(RailwayEvent e) {
        Notify(w => w.Events, Wake.Everything);
        switch (e) {
            case ConnectionStateChanged c when c.Connection == RailwayApiClient.ServerConnection:
                SetLink(c.State == ConnectionState.Connected ? LinkState.Live : LinkState.Lost, null);
                Notify(w => !w.Events, Wake.Everything);
                return;
            case ConfigChanged or ServiceRestarted:
                SetLink(LinkState.Live, null);
                Notify(w => !w.Events, Wake.Everything);
                return;
            case RestartRequired r:
                SetLink(LinkState.RestartRequired, r.Reason);
                Notify(w => !w.Events, Wake.Everything);
                return;
            case CommandFailed:
                return;
            case ThrottleSessionChanged t:
                DeliverSession(t);
                return;
        }

        var (kind, ids) = Concerns(e);
        if (kind is not { } k) return; // an event that changes nothing a snapshot shows
        var comparer = k == StateKind.Connection ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
        Notify(w => w.Kind == k && (w.Id is null || ids is null || ids.Contains(w.Id, comparer)), Wake.Item);
    }

    // The locos each open session held at its last change, as this state saw it: a change concerns those and its new ones. Only
    // the event loop reads and writes it.
    private readonly Dictionary<string, IReadOnlyList<string>> _held = new(StringComparer.Ordinal);

    /// <summary>
    /// Wakes every throttle watcher, and the loco watchers of the locos the session held before the change and holds after it.
    /// A session not seen change before (it was open when this state started) wakes every loco watcher: what it held is not known.
    /// </summary>
    private void DeliverSession(ThrottleSessionChanged t) {
        Notify(w => w.Kind == StateKind.Throttle, Wake.Item);
        IReadOnlyCollection<string>? ids = null;
        if (_held.TryGetValue(t.Session, out var before) || t.Reason == ThrottleSessionChanged.Opened) ids = [..before ?? [], ..t.Locos];
        if (t.Open) _held[t.Session] = t.Locos;
        else _held.Remove(t.Session);
        if (ids is { Count: 0 }) return;
        Notify(w => w.Kind == StateKind.Loco && (w.Id is null || ids is null || ids.Contains(w.Id, StringComparer.Ordinal)), Wake.Item);
    }

    /// <summary>The kind an event concerns, and which of its items (null: every one).</summary>
    private (StateKind? Kind, IReadOnlyCollection<string>? Ids) Concerns(RailwayEvent e) => e switch {
        TurnoutPositionChanged t  => (StateKind.Turnout, [t.TurnoutId]),
        TurnoutFeedbackMismatch t => (StateKind.Turnout, [t.TurnoutId]),
        TurnoutChanged t          => (StateKind.Turnout, BySnapshot(s => s.Config.Turnouts.Where(x => Same(x.Connection, t.Connection) && x.Address == t.Address).Select(x => x.Id))),
        LightChanged l            => (StateKind.Light, BySnapshot(s => s.Config.Lights.Where(x => Same(x.Connection, l.Connection) && x.Address == l.Address).Select(x => x.Id))),
        LocoStateChanged l        => (StateKind.Loco, BySnapshot(s => s.Locos.Where(x => IsLoco(s.Config, x, l)).Select(x => x.Id))),
        SensorChanged             => (StateKind.Sensor, null),
        BlockChanged b            => (StateKind.Block, [b.BlockId]),
        BlockTagChanged b         => (StateKind.Block, [b.BlockId]),
        SignalChanged s           => (StateKind.Signal, [s.MastId]),
        SignalStateChanged s      => (StateKind.Signal, [s.MastId]),
        SignalAspectSent          => (StateKind.Signal, null),
        RouteStateChanged r       => (StateKind.Route, [r.RouteId]),
        TurntableChanged t        => (StateKind.Turntable, [t.TurntableId]),
        PowerChanged p            => (StateKind.Connection, [p.Connection]),
        ConnectionStateChanged c  => (StateKind.Connection, [c.Connection]),
        ConnectionVersionRead v   => (StateKind.Connection, [v.Connection]),
        _                         => (null, null)
    };

    /// <summary>The ids <paramref name="select"/> picks from the snapshot now; null (every item) when there is no snapshot to read.</summary>
    private IReadOnlyCollection<string>? BySnapshot(Func<RailwaySnapshot, IEnumerable<string>> select) {
        try {
            return select(Control.Snapshot()).ToList();
        } catch (Exception) {
            return null;
        }
    }

    /// <summary>
    /// The loco is on the connection the server reported for it (its own, or the default throttle connection) and has the
    /// event's DCC address as configured: as the client's mirror matches it.
    /// </summary>
    private static bool IsLoco(ConfigSnapshot config, LocoSnapshot loco, LocoStateChanged e) {
        if (loco.Connection is not { } connection || !Same(connection, e.Connection)) return false;
        if (config.Locos.FirstOrDefault(x => x.Id == loco.Id) is not { } configured) return false;
        var address = configured.DccAddress();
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
            if (_disposed) watcher.Disposed = true; // never called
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

    /// <summary>Calls each watcher <paramref name="wanted"/> picks, in the order they came, holding no lock, saying <paramref name="why"/>.</summary>
    private void Notify(Func<Watcher, bool> wanted, Wake why) {
        Watcher[] watchers;
        lock (_gate) watchers = _watchers;
        foreach (var w in watchers) {
            if (w.Disposed || !wanted(w)) continue;
            try {
                w.Changed(why);
            } catch (Exception ex) {
                // One component's failure is its own: the others, and the events, carry on.
                _logger.LogError(ex, "A watcher of {Watched} failed: {Reason}", w.Watched, ex.Message);
            }
        }
    }

    private sealed record LinkInfo(LinkState State, string? Reason);

    /// <summary>A watch: of one item (kind and id), of a kind (no id), of the link (no kind), or of every event.</summary>
    private sealed class Watcher(RailwayState owner, Action<Wake> changed, StateKind? kind, string? id, bool events = false) : IDisposable {
        public Action<Wake> Changed { get; } = changed ?? throw new ArgumentNullException(nameof(changed));
        public StateKind? Kind { get; } = kind;
        public string? Id { get; } = id;
        public bool Events { get; } = events;
        public bool IsLink => Kind is null && !Events;

        /// <summary>What it watches, for the log: <c>Turnout t1</c>, <c>Turnout (all)</c>, <c>link</c> or <c>events</c>.</summary>
        public string Watched => Events ? "events" : Kind is not { } k ? "link" : $"{k} {Id ?? "(all)"}";
        public volatile bool Disposed;

        public void Dispose() => owner.Remove(this);
    }
}
