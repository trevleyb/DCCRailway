using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Turnouts;

/// <summary>
/// A feedback turnout whose last command its sensor hasn't confirmed when a tracker is replaced (<see cref="TurnoutTracker.Pending"/>):
/// the sensor may still read the position the points left. Connections are in lower case.
/// </summary>
/// <param name="Address">The points themselves, whatever their id.</param>
/// <param name="Feedback">The input that was watched, or null.</param>
/// <param name="SettlingTo">What that input had reported since the command and was settling to, or null.</param>
public sealed record PendingTurnout(string Id, (string Connection, int Address) Address, (string Connection, int Number)? Feedback,
    DCCTurnoutState? SettlingTo) {
    /// <summary>The same turnout under the ids <paramref name="renames"/> give it and its connections.</summary>
    public PendingTurnout Renamed(IReadOnlyList<RenameRecord> renames) {
        return this with {
            Id = ConfigCompare.NewId(renames, ConfigKind.Turnouts, Id),
            Address = (Connection(Address.Connection), Address.Address),
            Feedback = Feedback is { } f ? (Connection(f.Connection), f.Number) : null
        };

        string Connection(string id) => ConfigCompare.NewId(renames, ConfigKind.Connections, id).ToLowerInvariant();
    }
}

/// <summary>
/// Derives each configured turnout's known position from the commands the connection reports and, when configured,
/// its feedback sensor; <see cref="DCCTurnoutState.Unknown"/> whenever it is not known.
/// <list type="bullet">
/// <item>Without feedback the position is the last command.</item>
/// <item>With feedback a command makes the position unknown until the sensor reports the commanded position, unless
/// the turnout is at rest already in the commanded position (no command in travel and the known position equals it).
/// The command stays "in travel" for <see cref="FeedbackTimeout"/>. An agreeing report only counts once the sensor has
/// kept agreeing for the turnout's settle time (a bounce re-arms it), so the commanded position is never read early; a
/// disagreeing report during travel means unknown, never the opposite position.</item>
/// <item>When the travel time is up: if the sensor disagrees (or is not known) a <see cref="TurnoutFeedbackMismatch"/> is
/// published and the position stays unknown; if it agrees and a settle is pending, the settle decides (no mismatch); if
/// it agrees and has not changed since the command, the commanded position is taken.</item>
/// <item>A sensor change with no command in travel (or after the travel time) makes the position unknown, then sets the
/// reported position once it has held for the settle time; a bounce goes through unknown, never straight to the
/// opposite position.</item>
/// <item>Losing the feedback sensor's connection makes the position unknown.</item>
/// <item>A tracker built for a new config starts from the old one's positions (<see cref="Carry"/>) and the sensor values
/// already known (<see cref="Prime"/>). A turnout whose command wasn't confirmed yet stays unknown until its sensor
/// changes after that, or it is commanded again: a value that is only read doesn't count.</item>
/// </list>
/// Thread-safe. The handlers are non-blocking (a short private lock, no calls into connections), so they may run on a
/// connection's event thread; <c>publish</c> must not block either.
/// </summary>
public sealed class TurnoutTracker : IDisposable {
    /// <summary>How long a feedback turnout may take to reach the commanded position.</summary>
    public static readonly TimeSpan FeedbackTimeout = TimeSpan.FromSeconds(10);

    private sealed class Entry(TurnoutConfig config, (string Connection, int Number)? feedback) {
        public TurnoutConfig Config { get; } = config;
        public (string Connection, int Number)? Feedback { get; } = feedback;
        public DCCTurnoutState Position = DCCTurnoutState.Unknown;
        public DCCTurnoutState? InTravel; // the command waiting for the sensor
        public ITimer? Timer;
        public ITimer? SettleTimer; // armed while the sensor holds a new report, waiting for it to settle
        public DCCTurnoutState? SettleTarget; // the report being settled; null when no settle is pending
        public bool Unconfirmed; // the last command ended in a mismatch or with the connection lost: the known value isn't trusted by a later build
        public bool AwaitsChange; // unconfirmed when this tracker was built: only a change of the sensor, or a command, may settle it
        public long Generation; // identifies the current command, so a stale timer callback does nothing
        public long SettleGeneration;
    }

    private readonly Dictionary<(string Connection, int Address), Entry> _byAddress = new();
    private readonly Dictionary<(string Connection, int Number), List<Entry>> _byFeedback = new();
    private readonly Dictionary<(string Connection, int Number), bool> _sensors = new();
    private readonly List<PendingTurnout> _removed = []; // unconfirmed when they were taken out of the config: remembered in case they come back
    private readonly TimeProvider _time;
    private readonly Action<RailwayEvent> _publish;
    private readonly object _gate = new();
    private bool _disposed;

    /// <param name="sensorLocation">(connection, number) of a configured sensor id; throws for an unknown or unresolvable id.</param>
    /// <param name="carried">Known positions from a previous build, by turnout id (see <see cref="Carry"/>); each turnout
    /// starts at its carried position, else <see cref="DCCTurnoutState.Unknown"/>. Nothing is published for them.</param>
    public TurnoutTracker(IEnumerable<TurnoutConfig> turnouts, Func<string, (string Connection, int Number)> sensorLocation,
                          TimeProvider time, Action<RailwayEvent> publish, IReadOnlyDictionary<string, DCCTurnoutState>? carried = null) {
        ArgumentNullException.ThrowIfNull(turnouts);
        ArgumentNullException.ThrowIfNull(sensorLocation);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(publish);
        _time = time;
        _publish = publish;
        var ids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in turnouts) {
            if (!ids.Add(t.Id)) continue; // duplicate ids are reported by config validation
            var entry = new Entry(t, ResolveFeedback(t, sensorLocation));
            if (carried?.TryGetValue(t.Id, out var position) == true) entry.Position = position;
            _byAddress.TryAdd((t.Connection.ToLowerInvariant(), t.Address), entry);
            if (entry.Feedback is { } key) {
                if (!_byFeedback.TryGetValue(key, out var list)) _byFeedback[key] = list = [];
                list.Add(entry);
            }
        }
    }

    // A sensor id, else "cab:pin" on the turnout's own connection; null when there is no (resolvable) feedback.
    private static (string Connection, int Number)? ResolveFeedback(TurnoutConfig t, Func<string, (string Connection, int Number)> sensorLocation) {
        if (t.Feedback is not { Length: > 0 } feedback) return null;
        try {
            var (connection, number) = sensorLocation(feedback);
            return (connection.ToLowerInvariant(), number);
        } catch (Exception ex) when (ex is KeyNotFoundException or FormatException or UnknownEntityException) {
            // not a sensor id: maybe "cab:pin"
        }
        return ConfigLoader.TryParseAiu(feedback, out var cab, out var pin)
            ? (t.Connection.ToLowerInvariant(), ConfigLoader.AiuNumber(cab, pin))
            : null; // reported by config validation
    }

    /// <summary>
    /// Every turnout's known position, by id, for <see cref="Carry"/>. A turnout in travel or settling is
    /// <see cref="DCCTurnoutState.Unknown"/>.
    /// </summary>
    public IReadOnlyDictionary<string, DCCTurnoutState> Export() {
        lock (_gate) {
            return _byAddress.Values.ToDictionary(e => e.Config.Id,
                e => e.InTravel is null && e.SettleTarget is null ? e.Position : DCCTurnoutState.Unknown, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// The turnouts whose sensor value must not simply be taken as their position, for <see cref="Prime"/>: a command is in
    /// travel, or the last one ended in a mismatch or with the connection lost. Includes those removed from the config since.
    /// </summary>
    public IReadOnlyList<PendingTurnout> Pending() {
        lock (_gate) {
            return _byAddress.Where(e => e.Value.InTravel is not null || e.Value.Unconfirmed || e.Value.AwaitsChange)
                .Select(e => new PendingTurnout(e.Value.Config.Id, e.Key, e.Value.Feedback, e.Value.SettleTarget)).Concat(_removed).ToList();
        }
    }

    /// <summary>
    /// Takes the sensor values known before this tracker was built. An unknown turnout whose sensor is known starts to
    /// settle to what it reports, unless it is in <paramref name="pending"/> (the old tracker's <see cref="Pending"/>,
    /// renamed), by id or by address. That one stays unknown until its sensor changes or it is commanded, except that a
    /// settle already running on the same points and input starts again.
    /// </summary>
    /// <param name="sensor">The known value of (connection in lower case, number), or null.</param>
    public void Prime(Func<string, int, bool?> sensor, IReadOnlyList<PendingTurnout> pending) {
        ArgumentNullException.ThrowIfNull(sensor);
        ArgumentNullException.ThrowIfNull(pending);
        lock (_gate) {
            if (_disposed) return;
            foreach (var key in _byFeedback.Keys.Concat(pending.Select(p => p.Feedback).OfType<(string Connection, int Number)>()).Distinct()) {
                if (sensor(key.Connection, key.Number) is { } active) _sensors[key] = active;
            }
            var known = new HashSet<PendingTurnout>();
            foreach (var (address, entry) in _byAddress) {
                var mine = pending.Where(p => p.Id == entry.Config.Id || p.Address == address).ToList();
                if (entry.Position != DCCTurnoutState.Unknown) { // another turnout may have taken a removed one's id
                    known.UnionWith(mine.Where(p => p.Address == address));
                    continue;
                }
                known.UnionWith(mine);
                DCCTurnoutState? reported = entry.Feedback is { } key && _sensors.TryGetValue(key, out var value) ? Reported(entry, value) : null;
                if (mine.All(p => reported is not null && p.SettlingTo == reported && p.Address == address && p.Feedback == entry.Feedback)) {
                    if (reported is not { } target) continue;
                    entry.Unconfirmed = mine.Count > 0; // until it has settled
                    StartSettle(entry, target);
                } else {
                    entry.AwaitsChange = true;
                }
            }
            _removed.AddRange(pending.Where(p => !known.Contains(p)));
        }
    }

    /// <summary>
    /// The positions a tracker built from <paramref name="next"/> starts with, by its ids: a turnout keeps its
    /// <paramref name="exported"/> position (under its new id) only when its connection, address and feedback (the sensor's
    /// connection and number, and invert) are unchanged once <paramref name="renames"/> are applied; every other turnout of
    /// <paramref name="next"/> is <see cref="DCCTurnoutState.Unknown"/>. Removed turnouts are dropped.
    /// </summary>
    /// <param name="previousSensors">(connection, number) of a sensor id in the previous config, as the constructor takes it.</param>
    /// <param name="nextSensors">The same for the next config.</param>
    public static IReadOnlyDictionary<string, DCCTurnoutState> Carry(IReadOnlyDictionary<string, DCCTurnoutState> exported,
        IEnumerable<TurnoutConfig> previous, Func<string, (string Connection, int Number)> previousSensors,
        IEnumerable<TurnoutConfig> next, Func<string, (string Connection, int Number)> nextSensors, IReadOnlyList<RenameRecord> renames) {
        ArgumentNullException.ThrowIfNull(exported);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(previousSensors);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(nextSensors);
        ArgumentNullException.ThrowIfNull(renames);
        var before = new Dictionary<string, TurnoutConfig>(StringComparer.Ordinal);
        foreach (var t in previous) before.TryAdd(ConfigCompare.NewId(renames, ConfigKind.Turnouts, t.Id), t);
        var carried = new Dictionary<string, DCCTurnoutState>(StringComparer.Ordinal);
        foreach (var t in next) {
            var position = DCCTurnoutState.Unknown;
            if (before.TryGetValue(t.Id, out var old) && exported.TryGetValue(old.Id, out var known)
                && SameHardware(ConfigCompare.Renamed(old, renames), t) && SameFeedback(old, t))
                position = known;
            carried.TryAdd(t.Id, position);
        }
        return carried;

        // By input, not by sensor id: the sensor may have been moved to another one.
        bool SameFeedback(TurnoutConfig a, TurnoutConfig b) {
            var was = ResolveFeedback(a, previousSensors);
            if (was is { } w) was = (ConfigCompare.NewId(renames, ConfigKind.Connections, w.Connection).ToLowerInvariant(), w.Number);
            return was == ResolveFeedback(b, nextSensors);
        }
    }

    private static bool SameHardware(TurnoutConfig a, TurnoutConfig b) =>
        string.Equals(a.Connection, b.Connection, StringComparison.OrdinalIgnoreCase) && a.Address == b.Address
        && a.FeedbackInvert == b.FeedbackInvert;

    /// <summary>A turnout command the connection reported (the commanded state, not a measurement).</summary>
    public void OnTurnoutChanged(TurnoutChanged e) {
        ArgumentNullException.ThrowIfNull(e);
        if (e.State == DCCTurnoutState.Unknown) return;
        lock (_gate) {
            if (_disposed || !_byAddress.TryGetValue((e.Connection.ToLowerInvariant(), e.Address), out var entry)) return;
            if (entry.Feedback is null) {
                CancelTravel(entry);
                SetPosition(entry, e.State, TurnoutSource.Command);
                return;
            }
            // At rest in the commanded position: the sensor will not change. Not when reversing a move in progress,
            // where the sensor may still read the start position while the points are elsewhere.
            if (entry.InTravel is null && entry.Position == e.State) return;
            // A settle already running towards the commanded position (e.g. the start-up read just before the start-up
            // set) keeps running: the sensor has been reporting it since then.
            var keepSettle = entry.SettleTarget == e.State;
            CancelTravel(entry, keepSettle);
            entry.InTravel = e.State;
            var generation = ++entry.Generation;
            entry.Timer = _time.CreateTimer(_ => OnTravelTimeout(entry, generation), null, FeedbackTimeout, Timeout.InfiniteTimeSpan);
            SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Command);
        }
    }

    /// <summary>A sensor value, live or re-read; sensors that are no turnout's feedback are ignored.</summary>
    /// <param name="read">The service read it (after connecting, or for an edit), so it needn't be a change: a turnout that
    /// awaits one stays unknown. A live value is taken as a change only if it differs from the known one (an NCE first
    /// poll reports every input).</param>
    public void OnSensorChanged(SensorChanged e, bool read = false) {
        ArgumentNullException.ThrowIfNull(e);
        var key = (e.Connection.ToLowerInvariant(), e.Number);
        lock (_gate) {
            if (_disposed) return;
            var entries = _byFeedback.GetValueOrDefault(key);
            if (entries is null && !_removed.Exists(p => p.Feedback == key)) return;
            var changed = !read && _sensors.TryGetValue(key, out var before) && before != e.Active;
            _sensors[key] = e.Active;
            if (changed) _removed.RemoveAll(p => p.Feedback == key);
            foreach (var entry in entries ?? []) {
                // Commanded since the edit, a live value counts as for any command in travel.
                if (entry.AwaitsChange && (read || (entry.InTravel is null && !changed))) continue;
                entry.AwaitsChange = entry.Unconfirmed = false;
                var reported = Reported(entry, e.Active);
                if (entry.InTravel is not { } commanded) {
                    // No command in travel: a change is trusted only once it has held for the settle time.
                    if (entry.SettleTarget == reported) continue; // still settling towards it
                    CancelSettle(entry);
                    if (reported == entry.Position) continue; // bounced back before settling, or a repeat
                    SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Feedback);
                    StartSettle(entry, reported);
                    continue;
                }
                // In travel: anything but the commanded position (still moving, bouncing) is unknown; the commanded
                // position is trusted only after it has held for the settle time.
                CancelSettle(entry);
                if (reported != commanded) {
                    SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Feedback);
                } else if (entry.Position != commanded) {
                    StartSettle(entry, commanded);
                }
            }
        }
    }

    /// <summary>
    /// A connection is no longer trustworthy: its feedback sensors' values are forgotten and their turnouts become unknown
    /// (the next sensor value, e.g. the re-read after reconnecting, sets them again; but when the connection is reopened by
    /// an edit, or an edit comes before it is back, a turnout that was in travel waits for a change, see <see cref="Prime"/>).
    /// </summary>
    public void ForgetConnection(string connection) {
        ArgumentNullException.ThrowIfNull(connection);
        var name = connection.ToLowerInvariant();
        lock (_gate) {
            if (_disposed) return;
            foreach (var key in _sensors.Keys.Where(k => k.Connection == name).ToList()) _sensors.Remove(key);
            foreach (var entry in _byAddress.Values) {
                if (entry.Feedback is not { } key || key.Connection != name) continue;
                entry.Unconfirmed |= entry.InTravel is not null;
                CancelTravel(entry);
                SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Feedback);
            }
        }
    }

    /// <summary>Stops every timer. The state stays as it was, for <see cref="Export"/> and <see cref="Pending"/>.</summary>
    public void Dispose() {
        lock (_gate) {
            _disposed = true;
            foreach (var entry in _byAddress.Values) {
                entry.Timer?.Dispose();
                entry.SettleTimer?.Dispose();
            }
        }
    }

    // Runs on a timer thread.
    private void OnSettled(Entry entry, long generation) {
        lock (_gate) {
            if (_disposed || entry.SettleGeneration != generation || entry.SettleTarget is not { } target) return;
            CancelSettle(entry);
            if (!_sensors.TryGetValue(entry.Feedback!.Value, out var active) || Reported(entry, active) != target) return;
            if (entry.InTravel is not null) CancelTravel(entry); // the command is done
            entry.AwaitsChange = entry.Unconfirmed = false;
            SetPosition(entry, target, TurnoutSource.Feedback);
        }
    }

    // Runs on a timer thread.
    private void OnTravelTimeout(Entry entry, long generation) {
        lock (_gate) {
            if (_disposed || entry.Generation != generation || entry.InTravel is not { } commanded) return;
            var known = _sensors.TryGetValue(entry.Feedback!.Value, out var active);
            var reported = known ? Reported(entry, active) : DCCTurnoutState.Unknown;
            if (reported == commanded) {
                if (entry.SettleTarget == commanded) {
                    // Agreeing but not yet settled: the settle decides. The command is no longer in travel, so a later
                    // change (e.g. a bounce) is treated like any uncommanded change: unknown until it settles.
                    CancelTravel(entry, keepSettle: true);
                    return;
                }
                // Agreeing since the command and unchanged for the whole travel time.
                CancelTravel(entry);
                entry.AwaitsChange = entry.Unconfirmed = false;
                SetPosition(entry, commanded, TurnoutSource.Feedback);
                return;
            }
            CancelTravel(entry);
            entry.AwaitsChange = false; // commanded since the edit, and the travel time is over
            entry.Unconfirmed = true;
            _publish(new TurnoutFeedbackMismatch(entry.Config.Id, commanded, reported) { EntityId = entry.Config.Id });
            SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Feedback);
        }
    }

    // Caller holds _gate.
    private static void CancelTravel(Entry entry, bool keepSettle = false) {
        entry.InTravel = null;
        entry.Generation++;
        entry.Timer?.Dispose();
        entry.Timer = null;
        if (!keepSettle) CancelSettle(entry);
    }

    // Caller holds _gate.
    private void StartSettle(Entry entry, DCCTurnoutState target) {
        CancelSettle(entry);
        var generation = ++entry.SettleGeneration;
        entry.SettleTarget = target;
        entry.SettleTimer = _time.CreateTimer(_ => OnSettled(entry, generation), null,
            TimeSpan.FromMilliseconds(entry.Config.FeedbackSettleMs), Timeout.InfiniteTimeSpan);
    }

    private static void CancelSettle(Entry entry) {
        entry.SettleGeneration++;
        entry.SettleTarget = null;
        entry.SettleTimer?.Dispose();
        entry.SettleTimer = null;
    }

    private static DCCTurnoutState Reported(Entry entry, bool active) =>
        active != entry.Config.FeedbackInvert ? DCCTurnoutState.Thrown : DCCTurnoutState.Closed;

    // Caller holds _gate; publishing is non-blocking.
    private void SetPosition(Entry entry, DCCTurnoutState state, TurnoutSource source) {
        if (entry.Position == state) return;
        entry.Position = state;
        _publish(new TurnoutPositionChanged(entry.Config.Id, state, source) { EntityId = entry.Config.Id });
    }
}
