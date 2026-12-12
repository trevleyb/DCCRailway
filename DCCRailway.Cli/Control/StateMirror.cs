using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;

namespace DCCRailway.Cli.Control;

/// <summary>
/// A local copy of a server's railway state: replaced by each snapshot, then kept current by the event stream's events, so
/// reads never go to the server. While the server is unavailable it is stale: every state reads as unknown (the most
/// restrictive), never as the old state shown as live; the config is kept.
/// </summary>
/// <remarks>
/// Every change and read runs under the mirror's own leaf lock, briefly; nothing is awaited or called out under it.
/// </remarks>
public sealed class StateMirror {
    /// <summary>The reason a stale mirror gives for every connection.</summary>
    public const string UnavailableText = "server unavailable";

    /// <summary>How many recent states are kept for <see cref="CatchUpAsync"/> to look back over.</summary>
    private const int HistoryLength = 1000;

    private readonly Lock _gate = new();
    private RailwaySnapshot? _snapshot;
    private RailwayConfig _config = new();
    private bool _stale = true;
    private long _position;
    private readonly Queue<(long Position, RailwaySnapshot State)> _history = new();
    private readonly List<Barrier> _barriers = [];

    private sealed record Barrier(RailwaySnapshot Target, TaskCompletionSource Done);

    /// <summary>True until the first snapshot, and while the server is unavailable.</summary>
    public bool Stale {
        get { lock (_gate) return _stale; }
    }

    /// <summary>Counts the changes applied: <see cref="CatchUpAsync"/> looks back only as far as a position taken before its request.</summary>
    public long Position {
        get { lock (_gate) return _position; }
    }

    /// <summary>The config of the last snapshot (empty before the first).</summary>
    public RailwayConfig Config {
        get { lock (_gate) return _config; }
    }

    /// <summary>The state now; every state unknown while <see cref="Stale"/>.</summary>
    /// <exception cref="InvalidOperationException">no snapshot has been taken yet.</exception>
    public RailwaySnapshot Snapshot() {
        lock (_gate) {
            var snapshot = _snapshot ?? throw new InvalidOperationException(UnavailableText);
            return _stale ? Unknown(snapshot) : snapshot;
        }
    }

    /// <summary>Every mast in config order, as <see cref="IRailwayControl.Signals"/> gives them (no reason or slots: <c>why</c> asks the server).</summary>
    public IReadOnlyList<SignalExplanation> Signals() =>
        Snapshot().Signals.Select(s => new SignalExplanation(s.Id, s.Aspect, s.Held, s.InStep, null, new Dictionary<string, string>())).ToList();

    /// <summary>A route's state (<see cref="RouteState.Inactive"/> while stale).</summary>
    /// <exception cref="Service.UnknownEntityException">no route called <paramref name="route"/>.</exception>
    public RouteState RouteStateOf(string route) =>
        Snapshot().Routes.FirstOrDefault(r => r.Id == route)?.State ?? throw new Service.UnknownEntityException($"no route called '{route}'");

    /// <summary>
    /// Takes <paramref name="snapshot"/> as the whole state (the stream's first frame, the frame after a restart, or the
    /// server's state after a config change); no longer stale.
    /// </summary>
    public void Replace(RailwaySnapshot snapshot) {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_gate) {
            _config = ConfigOf(snapshot.Config);
            _stale = false;
            SetLocked(snapshot);
        }
    }

    /// <summary>The server is unavailable: every state reads as unknown until the next <see cref="Replace"/>.</summary>
    public void MarkStale() {
        lock (_gate) {
            _stale = true;
            _history.Clear();
        }
    }

    /// <summary>Applies one event from the stream. Events may repeat state a snapshot already has: applying one twice changes nothing.</summary>
    public void Apply(RailwayEvent e) {
        ArgumentNullException.ThrowIfNull(e);
        lock (_gate) {
            if (_snapshot is not { } s) return;
            var next = Applied(s, e);
            if (!ReferenceEquals(next, s)) SetLocked(next);
        }
    }

    /// <summary>Caller holds the lock.</summary>
    private void SetLocked(RailwaySnapshot next) {
        _snapshot = next;
        _position++;
        _history.Enqueue((_position, next));
        while (_history.Count > HistoryLength) _history.Dequeue();
        CheckBarriersLocked();
    }

    /// <summary>
    /// Waits until the mirror has caught up with <paramref name="target"/> (a snapshot the server took after a command), so a
    /// read after the command shows what the command did: until its state equals the target's, or has done since
    /// <paramref name="since"/> (a <see cref="Position"/> taken before the target was asked for: the stream may run ahead of
    /// the reply), or its config is newer than the target's. Gives up after <paramref name="wait"/>, leaving the mirror as it
    /// is (other changes kept the stream moving, or the target was taken between two related changes).
    /// </summary>
    /// <returns>True when it caught up; false when it gave up.</returns>
    public async Task<bool> CatchUpAsync(RailwaySnapshot target, long since, TimeSpan wait, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(target);
        var barrier = new Barrier(target, new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (_gate) {
            if (TryCatchUpLocked(target)) return true;
            if (!_stale && _history.Any(h => h.Position >= since && SameState(h.State, target))) {
                TakeConfigLocked(target);
                return true;
            }
            _barriers.Add(barrier);
        }
        try {
            await barrier.Done.Task.WaitAsync(wait, ct).ConfigureAwait(false);
            return true;
        } catch (TimeoutException) {
            return barrier.Done.Task.IsCompleted;
        } finally {
            lock (_gate) _barriers.Remove(barrier);
        }
    }

    private void CheckBarriersLocked() {
        for (var i = _barriers.Count - 1; i >= 0; i--) {
            if (!TryCatchUpLocked(_barriers[i].Target)) continue;
            _barriers[i].Done.TrySetResult(); // continuations run asynchronously: nothing runs under the lock
            _barriers.RemoveAt(i);
        }
    }

    /// <summary>
    /// Caller holds the lock. True when the mirror is at <paramref name="target"/> or past it. At it, the mirror takes the
    /// target's masts (whether each is in step is not in the events) and its config if newer.
    /// </summary>
    private bool TryCatchUpLocked(RailwaySnapshot target) {
        if (_stale || _snapshot is not { } s) return false;
        if (s.ConfigVersion > target.ConfigVersion) return true; // a later state of the server, and the events since
        if (!SameState(s, target)) return false;
        _snapshot = s with { Signals = target.Signals };
        TakeConfigLocked(target);
        return true;
    }

    /// <summary>
    /// Caller holds the lock. Takes the target's config and version when its version is newer: an edit's
    /// <see cref="ConfigChanged"/> comes before the server counts the edit, so the mirror can have the new config at the old version.
    /// </summary>
    private void TakeConfigLocked(RailwaySnapshot target) {
        if (_snapshot is not { } s || target.ConfigVersion <= s.ConfigVersion) return;
        _snapshot = s with { Config = target.Config, ConfigVersion = target.ConfigVersion };
        _config = ConfigOf(target.Config);
    }

    /// <summary>
    /// True when the two have the same items and the same state of everything the event stream reports (for a mast: its
    /// aspect and whether it is held, not whether it is in step).
    /// </summary>
    public static bool SameState(RailwaySnapshot a, RailwaySnapshot b) =>
        a.Connections.SequenceEqual(b.Connections)
        && a.Locos.Count == b.Locos.Count && a.Locos.Zip(b.Locos).All(p => SameLoco(p.First, p.Second))
        && a.Turnouts.SequenceEqual(b.Turnouts)
        && a.Lights.SequenceEqual(b.Lights)
        && a.Sensors.SequenceEqual(b.Sensors)
        && a.Blocks.Count == b.Blocks.Count && a.Blocks.Zip(b.Blocks).All(p => p.First.Id == p.Second.Id && p.First.Occupied == p.Second.Occupied)
        && a.Signals.Select(x => (x.Id, x.Aspect, x.Held)).SequenceEqual(b.Signals.Select(x => (x.Id, x.Aspect, x.Held)))
        && a.Routes.SequenceEqual(b.Routes);

    private static bool SameLoco(LocoSnapshot a, LocoSnapshot b) =>
        a.Id == b.Id && a.Connection == b.Connection && a.Address == b.Address && a.Speed == b.Speed && a.Direction == b.Direction
        && (a.Functions is null ? b.Functions is null : b.Functions is not null && a.Functions.Count == b.Functions.Count
            && a.Functions.All(f => b.Functions.TryGetValue(f.Key, out var v) && v == f.Value));

    // ---- applying events

    private static RailwaySnapshot Applied(RailwaySnapshot s, RailwayEvent e) => e switch {
        ConnectionStateChanged c => s with {
            Connections = Map(s.Connections, x => Same(x.Id, c.Connection), x => x with { State = c.State, Reason = string.IsNullOrEmpty(c.Reason) ? null : c.Reason }),
            // A lost connection's sensor values are stale: the server forgets them (its blocks follow as events).
            Sensors = c.State is ConnectionState.Faulted or ConnectionState.Disconnected
                ? Map(s.Sensors, x => Same(x.Connection, c.Connection), x => x with { Active = null })
                : s.Sensors
        },
        PowerChanged p => s with { Connections = Map(s.Connections, x => Same(x.Id, p.Connection), x => x with { Power = p.On }) },
        LocoStateChanged l => s with {
            Locos = Map(s.Locos, x => x.Connection is { } conn && Same(conn, l.Connection) && IsAddress(s.Config, x, l.Address),
                x => x with { Speed = l.Speed, Direction = l.Direction, Functions = new Dictionary<int, bool>(l.Functions) })
        },
        TurnoutChanged t => s with { Turnouts = Map(s.Turnouts, x => Same(x.Connection, t.Connection) && x.Address == t.Address, x => x with { Commanded = t.State }) },
        TurnoutPositionChanged p => s with { Turnouts = Map(s.Turnouts, x => x.Id == p.TurnoutId, x => x with { Position = p.State }) },
        LightChanged l => s with { Lights = Map(s.Lights, x => Same(x.Connection, l.Connection) && x.Address == l.Address, x => x with { On = l.On }) },
        SensorChanged c => s with {
            Sensors = Map(s.Sensors, x => !x.Invalid && Same(x.Connection, c.Connection) && SensorNumber(s.Config, x.Id) == c.Number, x => x with { Active = c.Active })
        },
        BlockChanged b => s with { Blocks = Map(s.Blocks, x => x.Id == b.BlockId, x => x with { Occupied = b.Occupied }) },
        // The server publishes a mast's change once it is sent: it is then in step with what its rules want.
        SignalChanged m => s with { Signals = Map(s.Signals, x => x.Id == m.MastId, x => x with { Aspect = m.Aspect, Held = m.Held, InStep = true }) },
        RouteStateChanged r => s with { Routes = Map(s.Routes, x => x.Id == r.RouteId, x => x with { State = r.State }) },
        _ => s
    };

    private static IReadOnlyList<T> Map<T>(IReadOnlyList<T> items, Func<T, bool> match, Func<T, T> change) {
        if (!items.Any(match)) return items;
        return items.Select(x => match(x) ? change(x) : x).ToList();
    }

    /// <summary>Connection names are compared ignoring case, as the server's state does.</summary>
    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static bool IsAddress(ConfigSnapshot config, LocoSnapshot loco, DCCAddress address) {
        var configured = config.Locos.FirstOrDefault(l => l.Id == loco.Id);
        if (configured is null) return false;
        var mine = configured.DccAddress();
        return mine.Address == address.Address && mine.AddressType == address.AddressType;
    }

    private static int? SensorNumber(ConfigSnapshot config, string id) {
        var sensor = config.Sensors.FirstOrDefault(x => x.Id == id);
        if (sensor is null) return null;
        try {
            return ConfigLoader.SensorNumber(sensor);
        } catch (FormatException) {
            return null;
        }
    }

    // ---- views

    /// <summary>The state with everything unknown: what a stale mirror shows.</summary>
    private static RailwaySnapshot Unknown(RailwaySnapshot s) => s with {
        Connections = s.Connections.Select(c => c with { State = ConnectionState.Disconnected, Power = null, Reason = UnavailableText }).ToList(),
        Locos = s.Locos.Select(l => l with { Speed = null, Direction = null, Functions = null }).ToList(),
        Turnouts = s.Turnouts.Select(t => t with { Commanded = null, Position = DCCTurnoutState.Unknown }).ToList(),
        Lights = s.Lights.Select(l => l with { On = null }).ToList(),
        Sensors = s.Sensors.Select(x => x with { Active = null }).ToList(),
        Blocks = s.Blocks.Select(b => b with { Occupied = null }).ToList(),
        Signals = s.Signals.Select(x => x with { Aspect = null, InStep = false }).ToList(),
        Routes = s.Routes.Select(r => r with { State = RouteState.Inactive }).ToList()
    };

    private static RailwayConfig ConfigOf(ConfigSnapshot c) => new() {
        Name = c.Name,
        DefaultThrottleConnection = c.DefaultThrottleConnection,
        RouteStepMs = c.RouteStepMs,
        Connections = c.Connections,
        Locos = c.Locos,
        Turnouts = c.Turnouts,
        Lights = c.Lights,
        Sensors = c.Sensors,
        Blocks = c.Blocks,
        SignalSystems = c.SignalSystems,
        Signals = c.Signals,
        Routes = c.Routes,
        IsFolder = true
    };
}
