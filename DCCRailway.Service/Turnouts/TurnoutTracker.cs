using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Turnouts;

/// <summary>
/// A command to a set of points whose position hasn't been established since: the one record of "unconfirmed" (see
/// <see cref="TurnoutTracker"/>). It belongs to the points, not to a turnout id, and is handed from tracker to tracker
/// (<see cref="TurnoutTracker.Pending"/>, <see cref="TurnoutTracker.Prime"/>). Connections are in lower case.
/// </summary>
/// <param name="Id">The turnout last configured on these points, so a turnout moved to another address takes a copy; null
/// once a turnout with that id is on other points.</param>
/// <param name="At">When it was commanded (<see cref="TimeProvider.GetTimestamp"/>).</param>
/// <param name="Input">The input watched for these points (kept when the turnout or its feedback is removed); null when they
/// have had no feedback since the command.</param>
/// <param name="Before">The input's value at the command or at its last live report since; null when it wasn't known.</param>
/// <param name="Unread">Nobody had read the input when <paramref name="Before"/> was taken, so its first report is news.</param>
/// <param name="Arrived">What a live change of the input after the command reported, while the input has kept reporting it:
/// the only evidence that confirms the command. Never a position other than the commanded one within the travel time.</param>
/// <param name="Edited">An edit found the position unknown: from then on only <paramref name="Arrived"/> may establish it.</param>
public sealed record UnconfirmedTurnout(string? Id, (string Connection, int Address) Points, DCCTurnoutState Commanded, long At,
    (string Connection, int Number)? Input, bool Invert, bool? Before, bool Unread, DCCTurnoutState? Arrived, bool Edited) {
    /// <summary>The same record under the ids <paramref name="renames"/> give its turnout and connections.</summary>
    public UnconfirmedTurnout Renamed(IReadOnlyList<RenameRecord> renames) {
        return this with {
            Id = Id is null ? null : ConfigCompare.NewId(renames, ConfigKind.Turnouts, Id),
            Points = (Connection(Points.Connection), Points.Address),
            Input = Input is { } f ? (Connection(f.Connection), f.Number) : null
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
/// <item>Losing the feedback sensor's connection makes the position unknown; the next value, e.g. the read after
/// reconnecting, sets it again.</item>
/// <item>Unconfirmed: every command makes an <see cref="UnconfirmedTurnout"/> for its points, until a settle completes on a
/// live change of their input after the command (<see cref="Confirms"/>). A tracker built for a new config starts from the
/// old one's positions (<see cref="Carry"/>), the sensor values already known and the old tracker's records
/// (<see cref="Prime"/>). A record that finds its turnout unknown there is edited: whatever this or a later tracker reads,
/// the position stays unknown until such a live change has settled, or a new command. Without feedback a record matters
/// only if an edit gives the points feedback within the travel time.</item>
/// </list>
/// Thread-safe. The handlers are non-blocking (a short private lock, no calls into connections), so they may run on a
/// connection's event thread; <c>publish</c> must not block either.
/// </summary>
public sealed class TurnoutTracker : IDisposable {
    /// <summary>How long a feedback turnout may take to reach the commanded position.</summary>
    public static readonly TimeSpan FeedbackTimeout = TimeSpan.FromSeconds(10);

    private sealed class Entry(TurnoutConfig config, (string Connection, int Address) points, (string Connection, int Number)? feedback) {
        public TurnoutConfig Config { get; } = config;
        public (string Connection, int Address) Points { get; } = points;
        public (string Connection, int Number)? Feedback { get; } = feedback;
        public DCCTurnoutState Position = DCCTurnoutState.Unknown;
        public ITimer? Timer; // armed while the last command is in travel
        public ITimer? SettleTimer; // armed while the sensor holds a new report, waiting for it to settle
        public DCCTurnoutState? SettleTarget; // the report being settled; null when no settle is pending
        public long Generation; // identifies the current travel, so a stale timer callback does nothing
        public long SettleGeneration;
        public bool InTravel => Timer is not null;
    }

    private readonly Dictionary<(string Connection, int Address), Entry> _byAddress = new();
    private readonly Dictionary<(string Connection, int Number), List<Entry>> _byFeedback = new();
    private readonly Dictionary<(string Connection, int Number), bool?> _sensors = new(); // null: forgotten (connection lost); absent: never read
    private readonly Dictionary<(string Connection, int Address), UnconfirmedTurnout> _unconfirmed = new();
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
            var points = (t.Connection.ToLowerInvariant(), t.Address);
            var entry = new Entry(t, points, ResolveFeedback(t, sensorLocation));
            if (carried?.TryGetValue(t.Id, out var position) == true) entry.Position = position;
            if (!_byAddress.TryAdd(points, entry)) continue;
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
                e => !e.InTravel && e.SettleTarget is null ? e.Position : DCCTurnoutState.Unknown, StringComparer.Ordinal);
        }
    }

    /// <summary>
    /// Every command not confirmed yet, for <see cref="Prime"/>: on configured points or not (removed, or commanded by
    /// address). One without feedback is left out once its travel time is up.
    /// </summary>
    public IReadOnlyList<UnconfirmedTurnout> Pending() {
        lock (_gate) {
            return _unconfirmed.Values.Where(r => r.Input is not null || Elapsed(r) < FeedbackTimeout).ToList();
        }
    }

    /// <summary>
    /// Takes the sensor values known before this tracker was built and the old tracker's <see cref="Pending"/> (renamed).
    /// A record stays with its points; a turnout moved to other points takes a copy of its id's record. A turnout found
    /// unknown with a record is edited (see <see cref="UnconfirmedTurnout.Edited"/>): its travel time runs on from the command,
    /// and only a settle already running on a live change of the same input starts again. Any other unknown turnout whose
    /// sensor is known starts to settle to what it reports.
    /// </summary>
    /// <param name="sensor">The known value of (connection in lower case, number), or null.</param>
    /// <param name="reopened">Connections an edit has closed and opens again: their inputs count as read before, so a first
    /// poll after the reopen is no news (it may carry the value from before the move).</param>
    public void Prime(Func<string, int, bool?> sensor, IReadOnlyList<UnconfirmedTurnout> pending, IEnumerable<string>? reopened = null) {
        ArgumentNullException.ThrowIfNull(sensor);
        ArgumentNullException.ThrowIfNull(pending);
        var down = (reopened ?? []).Select(c => c.ToLowerInvariant()).ToHashSet();
        lock (_gate) {
            if (_disposed) return;
            foreach (var r in pending) {
                if (r.Input is null && Elapsed(r) >= FeedbackTimeout) continue;
                if (!_unconfirmed.TryGetValue(r.Points, out var other) || other.At < r.At) _unconfirmed[r.Points] = r;
            }
            foreach (var key in _byFeedback.Keys.Concat(_unconfirmed.Values.Select(r => r.Input).OfType<(string Connection, int Number)>()).Distinct()) {
                if (sensor(key.Connection, key.Number) is { } active) _sensors[key] = active;
                else if (down.Contains(key.Connection)) _sensors[key] = null;
            }
            // A turnout moved to other points takes its record along; the points keep theirs.
            foreach (var (points, entry) in _byAddress) {
                var byId = _unconfirmed.Values.Where(r => r.Id == entry.Config.Id && r.Points != points).ToList();
                foreach (var r in byId) _unconfirmed[r.Points] = r with { Id = null };
                if (entry.Position == DCCTurnoutState.Unknown && !_unconfirmed.ContainsKey(points) && byId.MaxBy(r => r.At) is { } moved)
                    _unconfirmed[points] = moved with { Points = points, Arrived = null };
            }
            foreach (var (points, entry) in _byAddress) {
                if (!_unconfirmed.TryGetValue(points, out var r)) {
                    if (entry.Position == DCCTurnoutState.Unknown && entry.Feedback is { } key && _sensors.GetValueOrDefault(key) is { } value)
                        StartSettle(entry, Reported(entry, value));
                    continue;
                }
                r = r with { Id = entry.Config.Id };
                if (entry.Position == DCCTurnoutState.Unknown) {
                    if (entry.Feedback is { } input) {
                        if (r.Input != input) r = Watching(r, input, entry.Config.FeedbackInvert);
                        else if (r.Invert != entry.Config.FeedbackInvert) r = r with { Invert = entry.Config.FeedbackInvert, Arrived = null };
                        if (FeedbackTimeout - Elapsed(r) is { Ticks: > 0 } left) StartTravel(entry, left);
                        if (r.Arrived is { } arrived && _sensors.GetValueOrDefault(input) is { } value && Reported(entry, value) == arrived)
                            StartSettle(entry, arrived);
                        else r = r with { Arrived = null };
                    }
                    r = r with { Edited = true };
                }
                _unconfirmed[points] = r;
            }
            foreach (var (points, r) in _unconfirmed.ToList())
                if (!_byAddress.ContainsKey(points)) _unconfirmed[points] = r with { Edited = true };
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

    /// <summary>A turnout command the connection reported (the commanded state, not a measurement), configured or not.</summary>
    public void OnTurnoutChanged(TurnoutChanged e) {
        ArgumentNullException.ThrowIfNull(e);
        if (e.State == DCCTurnoutState.Unknown) return;
        var points = (e.Connection.ToLowerInvariant(), e.Address);
        lock (_gate) {
            if (_disposed) return;
            if (!_byAddress.TryGetValue(points, out var entry)) {
                // Not configured: the points may be added within their travel time.
                _unconfirmed[points] = Commanded(_unconfirmed.GetValueOrDefault(points)?.Id, points, e.State, null, false);
                return;
            }
            if (entry.Feedback is null) {
                EndTravel(entry);
                _unconfirmed[points] = Commanded(entry.Config.Id, points, e.State, null, false); // replaces any older wait
                SetPosition(entry, e.State, TurnoutSource.Command);
                return;
            }
            // At rest in the commanded position: the sensor will not change. Not when reversing a move in progress,
            // where the sensor may still read the start position while the points are elsewhere.
            if (!entry.InTravel && entry.Position == e.State) {
                if (_unconfirmed.TryGetValue(points, out var r))
                    _unconfirmed[points] = r with { Commanded = e.State, At = _time.GetTimestamp(), Arrived = null, Edited = false };
                return;
            }
            // A settle already running towards the commanded position (e.g. the start-up read just before the start-up
            // set) keeps running: the sensor has been reporting it since then.
            var keepSettle = entry.SettleTarget == e.State;
            EndTravel(entry, keepSettle);
            _unconfirmed[points] = Commanded(entry.Config.Id, points, e.State, entry.Feedback, entry.Config.FeedbackInvert);
            StartTravel(entry, FeedbackTimeout);
            SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Command);
        }
    }

    /// <summary>A sensor value, live or re-read; sensors that are no turnout's feedback, nor watched for unconfirmed points, are ignored.</summary>
    /// <param name="read">The service read it (after connecting, or for an edit): stored, but never evidence for a command.
    /// A live value is (see <see cref="IsNews"/>).</param>
    public void OnSensorChanged(SensorChanged e, bool read = false) {
        ArgumentNullException.ThrowIfNull(e);
        var key = (e.Connection.ToLowerInvariant(), e.Number);
        lock (_gate) {
            if (_disposed) return;
            var entries = _byFeedback.GetValueOrDefault(key);
            var watching = _unconfirmed.Values.Where(r => r.Input == key).ToList();
            if (entries is null && watching.Count == 0) return;
            var had = _sensors.GetValueOrDefault(key);
            _sensors[key] = e.Active;
            foreach (var r in watching) {
                var reported = Reported(r.Invert, e.Active);
                _unconfirmed[r.Points] = read
                    ? r with { Arrived = r.Arrived == reported ? reported : null }
                    : r with {
                        Arrived = IsNews(r, had, e.Active) ? (reported == r.Commanded || Elapsed(r) >= FeedbackTimeout ? reported : null)
                            : r.Arrived == reported ? reported : null,
                        Before = e.Active,
                        Unread = false
                    };
            }
            foreach (var entry in entries ?? []) {
                var reported = Reported(entry, e.Active);
                var record = _unconfirmed.GetValueOrDefault(entry.Points);
                if (record is { Edited: true } && record.Arrived != reported) {
                    // Edited: only a live change after the command may move it.
                    if (entry.SettleTarget != reported) CancelSettle(entry);
                    continue;
                }
                if (!entry.InTravel || record is null) {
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
                if (reported != record.Commanded) {
                    SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Feedback);
                } else if (entry.Position != record.Commanded) {
                    StartSettle(entry, record.Commanded);
                }
            }
        }
    }

    /// <summary>
    /// A connection is no longer trustworthy: its feedback sensors' values are forgotten and their turnouts become unknown
    /// (the next sensor value, e.g. the re-read after reconnecting, sets them again, unless the turnout is edited). What its
    /// inputs had reported since a command no longer counts, and a first report after this is no news.
    /// </summary>
    public void ForgetConnection(string connection) {
        ArgumentNullException.ThrowIfNull(connection);
        var name = connection.ToLowerInvariant();
        lock (_gate) {
            if (_disposed) return;
            foreach (var key in _sensors.Keys.Where(k => k.Connection == name).ToList()) _sensors[key] = null;
            foreach (var r in _unconfirmed.Values.Where(r => r.Input?.Connection == name).ToList())
                _unconfirmed[r.Points] = r with { Arrived = null, Unread = false };
            foreach (var entry in _byAddress.Values) {
                if (entry.Feedback is not { } key || key.Connection != name) continue;
                EndTravel(entry);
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

    /// <summary>
    /// The one place that decides "confirmed": a settle to <paramref name="target"/> has completed, and it rests on a live change
    /// of the input after the command, or (never for an edited record) the command is still in travel and agrees. Without a
    /// record there is nothing to confirm. Caller holds <see cref="_gate"/>.
    /// </summary>
    private bool Confirms(Entry entry, DCCTurnoutState target) =>
        !_unconfirmed.TryGetValue(entry.Points, out var r) || r.Arrived == target || (entry.InTravel && !r.Edited && r.Commanded == target);

    /// <summary>
    /// Whether a live value on <paramref name="r"/>'s input is a change after the command: it differs from the value known just
    /// before (<paramref name="had"/>, which may have been read), or from the one at the command or last live report. An input
    /// nobody had read: its first report is news when it agrees with the command (were it the value from before the move, the
    /// points were there already). One forgotten when its connection was lost: its first report isn't, unless it differs from
    /// the value known before the loss.
    /// </summary>
    private static bool IsNews(UnconfirmedTurnout r, bool? had, bool active) =>
        (had is { } h && h != active) || (r.Before is { } b ? b != active : r.Unread && Reported(r.Invert, active) == r.Commanded);

    private UnconfirmedTurnout Commanded(string? id, (string Connection, int Address) points, DCCTurnoutState state,
                                         (string Connection, int Number)? input, bool invert) =>
        Watching(new UnconfirmedTurnout(id, points, state, _time.GetTimestamp(), null, invert, null, false, null, false), input, invert);

    // The record watching another input (or none) from now on: nothing it saw before counts.
    private UnconfirmedTurnout Watching(UnconfirmedTurnout r, (string Connection, int Number)? input, bool invert) =>
        r with {
            Input = input, Invert = invert, Arrived = null,
            Before = input is { } k ? _sensors.GetValueOrDefault(k) : null,
            Unread = input is { } u && !_sensors.ContainsKey(u)
        };

    private TimeSpan Elapsed(UnconfirmedTurnout r) => _time.GetElapsedTime(r.At);

    // Runs on a timer thread.
    private void OnSettled(Entry entry, long generation) {
        lock (_gate) {
            if (_disposed || entry.SettleGeneration != generation || entry.SettleTarget is not { } target) return;
            CancelSettle(entry);
            if (_sensors.GetValueOrDefault(entry.Feedback!.Value) is not { } active || Reported(entry, active) != target) return;
            if (Confirms(entry, target)) _unconfirmed.Remove(entry.Points);
            else if (_unconfirmed[entry.Points].Edited) return;
            if (entry.InTravel) EndTravel(entry); // the command is done
            SetPosition(entry, target, TurnoutSource.Feedback);
        }
    }

    // Runs on a timer thread.
    private void OnTravelTimeout(Entry entry, long generation) {
        lock (_gate) {
            if (_disposed || entry.Generation != generation || !_unconfirmed.TryGetValue(entry.Points, out var r)) return;
            var commanded = r.Commanded;
            var reported = _sensors.GetValueOrDefault(entry.Feedback!.Value) is { } active ? Reported(entry, active) : DCCTurnoutState.Unknown;
            if (reported == commanded) {
                if (entry.SettleTarget == commanded) {
                    // Agreeing but not yet settled: the settle decides. The command is no longer in travel, so a later
                    // change (e.g. a bounce) is treated like any uncommanded change: unknown until it settles.
                    EndTravel(entry, keepSettle: true);
                    return;
                }
                // Agreeing since the command and unchanged for the whole travel time: taken, but not confirmed (no change
                // was seen), and never for an edited record, whose sensor value may be from before the command.
                EndTravel(entry);
                if (!r.Edited) SetPosition(entry, commanded, TurnoutSource.Feedback);
                return;
            }
            EndTravel(entry);
            _publish(new TurnoutFeedbackMismatch(entry.Config.Id, commanded, reported) { EntityId = entry.Config.Id });
            SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Feedback);
        }
    }

    // Caller holds _gate.
    private void StartTravel(Entry entry, TimeSpan due) {
        var generation = ++entry.Generation;
        entry.Timer = _time.CreateTimer(_ => OnTravelTimeout(entry, generation), null, due, Timeout.InfiniteTimeSpan);
    }

    // Caller holds _gate.
    private static void EndTravel(Entry entry, bool keepSettle = false) {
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

    private static DCCTurnoutState Reported(Entry entry, bool active) => Reported(entry.Config.FeedbackInvert, active);

    private static DCCTurnoutState Reported(bool invert, bool active) =>
        active != invert ? DCCTurnoutState.Thrown : DCCTurnoutState.Closed;

    // Caller holds _gate; publishing is non-blocking.
    private void SetPosition(Entry entry, DCCTurnoutState state, TurnoutSource source) {
        if (entry.Position == state) return;
        entry.Position = state;
        _publish(new TurnoutPositionChanged(entry.Config.Id, state, source) { EntityId = entry.Config.Id });
    }
}
