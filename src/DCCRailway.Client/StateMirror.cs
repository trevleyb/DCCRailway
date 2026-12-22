using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;

namespace DCCRailway.Client;

/// <summary>
/// A local copy of a server's railway state: replaced by each snapshot, then kept current by the event stream's events, so
/// reads never go to the server. While the server is unavailable it is stale: every state reads as unknown (the most
/// restrictive), never as the old state shown as live; the config is kept.
/// </summary>
/// <remarks>
/// <para>Every change and read runs under the mirror's own leaf lock, briefly; nothing is awaited or called out under it.</para>
/// <para>
/// <see cref="Seq"/> is how far through the server's event sequence the mirror is: a snapshot's number (read by the server
/// before its state), raised by each numbered event applied while it has seen every number up to it. Two events published at
/// once can arrive out of order (N+1 before N): N+1 is held aside, and <see cref="Seq"/> passes it only once N is applied.
/// Once it reaches the number a reply carried, the mirror shows everything the request did (<see cref="WaitForAsync"/>). An event with a number at or below a snapshot's may be applied
/// again after it: applying an event repeats its state, so the mirror converges.
/// </para>
/// </remarks>
public sealed class StateMirror {
    /// <summary>The reason a stale mirror gives for every connection.</summary>
    public const string UnavailableText = "server unavailable";

    private readonly Lock _gate = new();
    private RailwaySnapshot? _snapshot;
    private RailwayConfig _config = new();
    private bool _stale = true;
    // While stale: the all-unknown copy of _snapshot, built on the first read and reused while _snapshot is the same.
    private RailwaySnapshot? _unknown;
    private RailwaySnapshot? _unknownOf;
    private long _seq;
    private readonly SortedSet<long> _ahead = []; // numbers applied past a gap
    private readonly List<(long Seq, TaskCompletionSource Done)> _waiters = [];

    /// <summary>True until the first snapshot, and while the server is unavailable.</summary>
    public bool Stale {
        get { lock (_gate) return _stale; }
    }

    /// <summary>The highest number up to which the mirror has seen every event of the server's sequence.</summary>
    public long Seq {
        get { lock (_gate) return _seq; }
    }

    /// <summary>The config of the last snapshot (empty before the first).</summary>
    public RailwayConfig Config {
        get { lock (_gate) return _config; }
    }

    /// <summary>
    /// The state now; every state unknown while <see cref="Stale"/> (one copy, built on the first read and reused until the state
    /// changes: many readers on a link change cost one copy, not one each).
    /// </summary>
    /// <exception cref="InvalidOperationException">no snapshot has been taken yet.</exception>
    public RailwaySnapshot Snapshot() {
        lock (_gate) {
            var snapshot = _snapshot ?? throw new InvalidOperationException(UnavailableText);
            if (!_stale) return snapshot;
            if (!ReferenceEquals(_unknownOf, snapshot)) {
                _unknown = Unknown(snapshot);
                _unknownOf = snapshot;
            }
            return _unknown!;
        }
    }

    /// <summary>
    /// Every mast in config order, as <see cref="IRailwayControl.Signals"/> gives them: the aspect its rules want, held, in
    /// step (no reason or slots: <c>why</c> asks the server).
    /// </summary>
    public IReadOnlyList<SignalExplanation> Signals() =>
        Snapshot().Signals.Select(s => new SignalExplanation(s.Id, s.Wanted, s.Held, s.InStep, null, new Dictionary<string, string>())).ToList();

    /// <summary>A route's state (<see cref="RouteState.Inactive"/> while stale).</summary>
    /// <exception cref="Service.UnknownEntityException">no route called <paramref name="route"/>.</exception>
    public RouteState RouteStateOf(string route) =>
        Snapshot().Routes.FirstOrDefault(r => r.Id == route)?.State ?? throw new Service.UnknownEntityException($"no route called '{route}'");

    /// <summary>
    /// Takes <paramref name="snapshot"/> as the whole state (the stream's first frame, the frame after a restart, or the
    /// server's state after a config change), at its <see cref="RailwaySnapshot.Seq"/>; no longer stale.
    /// </summary>
    /// <param name="sameStream">
    /// True for a state fetched while the stream runs on (after a config change): numbers already applied past a gap are
    /// kept. False for a stream's own snapshot, which starts a new stream: the count starts again from the snapshot's number
    /// (a server restarted as a process counts again from 0).
    /// </param>
    public void Replace(RailwaySnapshot snapshot, bool sameStream = false) {
        ArgumentNullException.ThrowIfNull(snapshot);
        lock (_gate) {
            _snapshot = snapshot;
            _config = ConfigOf(snapshot.Config);
            _stale = false;
            _unknown = _unknownOf = null;
            if (sameStream) {
                _seq = Math.Max(_seq, snapshot.Seq);
                _ahead.RemoveWhere(n => n <= _seq);
                while (_ahead.Remove(_seq + 1)) _seq++;
            } else {
                _seq = snapshot.Seq;
                _ahead.Clear();
            }
            ReleaseLocked();
        }
    }

    /// <summary>The server is unavailable: every state reads as unknown until the next <see cref="Replace"/>.</summary>
    public void MarkStale() {
        lock (_gate) _stale = true;
    }

    /// <summary>
    /// Applies one event from the stream, numbered <paramref name="seq"/> by the server (null: not numbered). Events may repeat
    /// state a snapshot already has: applying one twice changes nothing.
    /// </summary>
    public void Apply(RailwayEvent e, long? seq = null) {
        ArgumentNullException.ThrowIfNull(e);
        lock (_gate) {
            if (_snapshot is not { } s) return;
            _snapshot = Applied(s, e);
            if (seq is { } n) CountLocked(n);
            ReleaseLocked();
        }
    }

    /// <summary>Counts event number <paramref name="seq"/> as seen without applying anything (an event this client does not carry).</summary>
    public void Skip(long seq) {
        lock (_gate) {
            if (_snapshot is null) return;
            CountLocked(seq);
            ReleaseLocked();
        }
    }

    /// <summary>Caller holds the lock. Counts number <paramref name="n"/>: raises <see cref="Seq"/> while there is no gap.</summary>
    private void CountLocked(long n) {
        if (n <= _seq) return; // already in a snapshot, or a repeat
        if (n != _seq + 1) {
            _ahead.Add(n);
            return;
        }
        _seq = n;
        while (_ahead.Remove(_seq + 1)) _seq++;
    }

    /// <summary>Takes a config version a reply reported (an edit's), when it is newer than the mirror's.</summary>
    public void NoteVersion(long version) {
        lock (_gate) {
            if (_snapshot is { } s && version > s.ConfigVersion) _snapshot = s with { ConfigVersion = version };
        }
    }

    /// <summary>
    /// Takes <paramref name="later"/>'s config and version when its version is newer: the server publishes a config change
    /// before it counts it, so the state fetched on the change can carry the old version.
    /// </summary>
    public void TakeConfig(RailwaySnapshot later) {
        ArgumentNullException.ThrowIfNull(later);
        lock (_gate) {
            if (_snapshot is not { } s || later.ConfigVersion <= s.ConfigVersion) return;
            _snapshot = s with { Config = later.Config, ConfigVersion = later.ConfigVersion };
            _config = ConfigOf(later.Config);
        }
    }

    /// <summary>
    /// Waits until <see cref="Seq"/> reaches <paramref name="seq"/> (the number a reply carried), so a read after the request
    /// shows what it did; at most <paramref name="wait"/>.
    /// </summary>
    /// <returns>True when it got there; false when it gave up (the stream is behind, or the server is lost).</returns>
    public async Task<bool> WaitForAsync(long seq, TimeSpan wait, CancellationToken ct) {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        lock (_gate) {
            if (!_stale && _seq >= seq) return true;
            _waiters.Add((seq, done));
        }
        try {
            await done.Task.WaitAsync(wait, ct).ConfigureAwait(false);
            return true;
        } catch (TimeoutException) {
            if (done.Task.IsCompleted) return true;
            lock (_gate) {
                // A gap that did not fill in time will not: count past it, so later waits do not each sit out the bound.
                if (_ahead.Count > 0) {
                    _seq = Math.Max(_seq, _ahead.Max);
                    _ahead.Clear();
                    ReleaseLocked();
                }
            }
            return false;
        } finally {
            lock (_gate) _waiters.RemoveAll(w => w.Done == done);
        }
    }

    /// <summary>Caller holds the lock. Releases the waiters the sequence has reached; their continuations run asynchronously.</summary>
    private void ReleaseLocked() {
        if (_stale) return;
        for (var i = _waiters.Count - 1; i >= 0; i--) {
            if (_waiters[i].Seq > _seq) continue;
            _waiters[i].Done.TrySetResult();
            _waiters.RemoveAt(i);
        }
    }

    // ---- applying events

    private static RailwaySnapshot Applied(RailwaySnapshot s, RailwayEvent e) => e switch {
        ConnectionStateChanged c => s with {
            Connections = Map(s.Connections, x => Same(x.Id, c.Connection), x => x with {
                State = c.State, Reason = string.IsNullOrEmpty(c.Reason) ? null : c.Reason,
                Version = c.State == ConnectionState.Connected ? x.Version : null // the server forgets it when the connection is lost
            }),
            // A lost connection's sensor values are stale: the server forgets them (its blocks follow as events).
            Sensors = c.State is ConnectionState.Faulted or ConnectionState.Disconnected
                ? Map(s.Sensors, x => Same(x.Connection, c.Connection), x => x with { Active = null })
                : s.Sensors,
            Readings = c.State is ConnectionState.Faulted or ConnectionState.Disconnected && s.Readings is { } lost
                ? Map(lost, x => Same(x.Connection, c.Connection), x => x with { Active = null })
                : s.Readings
        },
        ConnectionVersionRead v => s with { Connections = Map(s.Connections, x => Same(x.Id, v.Connection), x => x with { Version = v.Version }) },
        PowerChanged p => s with { Connections = Map(s.Connections, x => Same(x.Id, p.Connection), x => x with { Power = p.On }) },
        LocoStateChanged l => s with {
            Locos = Map(s.Locos, x => x.Connection is { } conn && Same(conn, l.Connection) && IsAddress(s.Config, x, l.Address),
                x => x with { Speed = l.Speed, Direction = l.Direction, Functions = new Dictionary<int, bool>(l.Functions) })
        },
        TurnoutChanged t => s with { Turnouts = Map(s.Turnouts, x => Same(x.Connection, t.Connection) && x.Address == t.Address, x => x with { Commanded = t.State }) },
        TurnoutPositionChanged p => s with { Turnouts = Map(s.Turnouts, x => x.Id == p.TurnoutId, x => x with { Position = p.State }) },
        LightChanged l => s with { Lights = Map(s.Lights, x => Same(x.Connection, l.Connection) && x.Address == l.Address, x => x with { On = l.On }) },
        SensorChanged c => s with {
            Sensors = Map(s.Sensors, x => !x.Invalid && Same(x.Connection, c.Connection) && SensorNumber(s.Config, x.Id) == c.Number, x => x with { Active = c.Active }),
            Readings = WithReading(s.Readings, c)
        },
        BlockChanged b => s with { Blocks = Map(s.Blocks, x => x.Id == b.BlockId, x => x with { Occupied = b.Occupied }) },
        BlockTagChanged t => s with { Blocks = Map(s.Blocks, x => x.Id == t.BlockId, x => x with { Tag = t.Tag }) },
        // Sent: what the mast wanted then has reached the hardware. A SignalStateChanged after the pass says what it wants now.
        SignalChanged m => s with {
            Signals = Map(s.Signals, x => x.Id == m.MastId, x => x with { Aspect = m.Aspect, Sent = m.Aspect, Wanted = m.Aspect, Held = m.Held, InStep = true })
        },
        SignalStateChanged m => s with {
            Signals = Map(s.Signals, x => x.Id == m.MastId, x => x with { Wanted = m.Wanted, Held = m.Held, InStep = m.InStep, Aspect = x.Sent ?? m.Wanted })
        },
        RouteStateChanged r => s with { Routes = Map(s.Routes, x => x.Id == r.RouteId, x => x with { State = r.State }) },
        TurntableChanged t when s.Turntables is { } turntables => s with { Turntables = Map(turntables, x => x.Id == t.TurntableId, x => x with { Bay = t.Bay }) },
        ThrottleSessionChanged t => s with { Throttles = Sessions(s.Throttles, t) },
        _ => s
    };

    /// <summary>The sessions after <paramref name="t"/>: an open one replaces (or joins) its id's, a closed one leaves; none left is null, as a snapshot says it.</summary>
    private static IReadOnlyList<ThrottleSessionSnapshot>? Sessions(IReadOnlyList<ThrottleSessionSnapshot>? sessions, ThrottleSessionChanged t) {
        var others = (sessions ?? []).Where(x => x.Session != t.Session);
        var next = (t.Open ? others.Append(new ThrottleSessionSnapshot(t.Session, t.Name, t.Locos)) : others).ToList();
        return next.Count == 0 ? null : next;
    }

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
            return SensorNumbers.Of(sensor);
        } catch (FormatException) {
            return null;
        }
    }

    /// <summary>The readings with <paramref name="c"/>'s number set (added if it is new; the name it was first heard by is kept).</summary>
    private static IReadOnlyList<SensorReading> WithReading(IReadOnlyList<SensorReading>? readings, SensorChanged c) {
        readings ??= [];
        return readings.Any(x => x.Number == c.Number && Same(x.Connection, c.Connection))
            ? Map(readings, x => x.Number == c.Number && Same(x.Connection, c.Connection), x => x with { Active = c.Active })
            : [.. readings, new SensorReading(c.Connection, c.Number, c.Active)];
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
        Signals = s.Signals.Select(x => x with { Aspect = null, Wanted = null, Sent = null, InStep = false }).ToList(),
        Routes = s.Routes.Select(r => r with { State = RouteState.Inactive }).ToList(),
        Turntables = s.Turntables?.Select(t => t with { Bay = null }).ToList(),
        Readings = s.Readings?.Select(r => r with { Active = null }).ToList()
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
