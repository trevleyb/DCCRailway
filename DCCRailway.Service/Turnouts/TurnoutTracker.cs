using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Turnouts;

/// <summary>
/// Derives each configured turnout's known position from the commands the connection reports and, when configured,
/// its feedback sensor; <see cref="DCCTurnoutState.Unknown"/> whenever it is not known.
/// <list type="bullet">
/// <item>Without feedback the position is the last command.</item>
/// <item>With feedback a command makes the position unknown until the sensor reports the commanded position. The
/// command stays "in travel" for <see cref="FeedbackTimeout"/>. An agreeing report only counts once the sensor has kept
/// agreeing for the turnout's settle time (a bounce re-arms it), so the commanded position is never read early; a
/// disagreeing report during travel means unknown, never the opposite position. If the sensor does not agree when the time is up, a
/// <see cref="TurnoutFeedbackMismatch"/> is published and the position stays unknown.</item>
/// <item>A sensor change with no command in travel sets the position at once.</item>
/// <item>Losing the feedback sensor's connection makes the position unknown.</item>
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
        public ITimer? SettleTimer; // armed while the sensor agrees with the command in travel
        public long Generation; // identifies the current command, so a stale timer callback does nothing
        public long SettleGeneration;
    }

    private readonly Dictionary<(string Connection, int Address), Entry> _byAddress = new();
    private readonly Dictionary<(string Connection, int Number), List<Entry>> _byFeedback = new();
    private readonly Dictionary<(string Connection, int Number), bool> _sensors = new();
    private readonly TimeProvider _time;
    private readonly Action<RailwayEvent> _publish;
    private readonly object _gate = new();
    private bool _disposed;

    /// <param name="sensorLocation">(connection, number) of a configured sensor id; throws for an unknown or unresolvable id.</param>
    public TurnoutTracker(IEnumerable<TurnoutConfig> turnouts, Func<string, (string Connection, int Number)> sensorLocation,
                          TimeProvider time, Action<RailwayEvent> publish) {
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

    /// <summary>A turnout command the connection reported (the commanded state, not a measurement).</summary>
    public void OnTurnoutChanged(TurnoutChanged e) {
        ArgumentNullException.ThrowIfNull(e);
        if (e.State == DCCTurnoutState.Unknown) return;
        lock (_gate) {
            if (_disposed || !_byAddress.TryGetValue((e.Connection.ToLowerInvariant(), e.Address), out var entry)) return;
            CancelTravel(entry);
            if (entry.Feedback is not { } key) {
                SetPosition(entry, e.State, TurnoutSource.Command);
                return;
            }
            if (_sensors.TryGetValue(key, out var active) && Reported(entry, active) == e.State) {
                SetPosition(entry, e.State, TurnoutSource.Feedback); // already there, the sensor will not change
                return;
            }
            entry.InTravel = e.State;
            var generation = ++entry.Generation;
            entry.Timer = _time.CreateTimer(_ => OnTravelTimeout(entry, generation), null, FeedbackTimeout, Timeout.InfiniteTimeSpan);
            SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Command);
        }
    }

    /// <summary>A sensor value, live or re-read; sensors that are no turnout's feedback are ignored.</summary>
    public void OnSensorChanged(SensorChanged e) {
        ArgumentNullException.ThrowIfNull(e);
        var key = (e.Connection.ToLowerInvariant(), e.Number);
        lock (_gate) {
            if (_disposed || !_byFeedback.TryGetValue(key, out var entries)) return;
            _sensors[key] = e.Active;
            foreach (var entry in entries) {
                var reported = Reported(entry, e.Active);
                if (entry.InTravel is not { } commanded) {
                    SetPosition(entry, reported, TurnoutSource.Feedback);
                    continue;
                }
                // In travel: anything but the commanded position (still moving, bouncing) is unknown; the commanded
                // position is trusted only after it has held for the settle time.
                CancelSettle(entry);
                if (reported != commanded) {
                    SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Feedback);
                } else if (entry.Position != commanded) {
                    var generation = ++entry.SettleGeneration;
                    entry.SettleTimer = _time.CreateTimer(_ => OnSettled(entry, generation), null,
                        TimeSpan.FromMilliseconds(entry.Config.FeedbackSettleMs), Timeout.InfiniteTimeSpan);
                }
            }
        }
    }

    /// <summary>
    /// A connection is no longer trustworthy: its feedback sensors' values are forgotten and their turnouts become unknown
    /// (the next sensor value, e.g. the re-read after reconnecting, sets them again).
    /// </summary>
    public void ForgetConnection(string connection) {
        ArgumentNullException.ThrowIfNull(connection);
        var name = connection.ToLowerInvariant();
        lock (_gate) {
            if (_disposed) return;
            foreach (var key in _sensors.Keys.Where(k => k.Connection == name).ToList()) _sensors.Remove(key);
            foreach (var entry in _byAddress.Values) {
                if (entry.Feedback is not { } key || key.Connection != name) continue;
                CancelTravel(entry);
                SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Feedback);
            }
        }
    }

    public void Dispose() {
        lock (_gate) {
            _disposed = true;
            foreach (var entry in _byAddress.Values) CancelTravel(entry);
        }
    }

    // Runs on a timer thread.
    private void OnSettled(Entry entry, long generation) {
        lock (_gate) {
            if (_disposed || entry.SettleGeneration != generation || entry.InTravel is not { } commanded) return;
            CancelSettle(entry);
            if (_sensors.TryGetValue(entry.Feedback!.Value, out var active) && Reported(entry, active) == commanded) {
                SetPosition(entry, commanded, TurnoutSource.Feedback);
            }
        }
    }

    // Runs on a timer thread.
    private void OnTravelTimeout(Entry entry, long generation) {
        lock (_gate) {
            if (_disposed || entry.Generation != generation || entry.InTravel is not { } commanded) return;
            CancelTravel(entry);
            var known = _sensors.TryGetValue(entry.Feedback!.Value, out var active);
            var reported = known ? Reported(entry, active) : DCCTurnoutState.Unknown;
            if (reported == commanded) {
                SetPosition(entry, commanded, TurnoutSource.Feedback); // it got there in time
                return;
            }
            _publish(new TurnoutFeedbackMismatch(entry.Config.Id, commanded, reported) { EntityId = entry.Config.Id });
            SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Feedback);
        }
    }

    // Caller holds _gate.
    private static void CancelTravel(Entry entry) {
        entry.InTravel = null;
        entry.Generation++;
        entry.Timer?.Dispose();
        entry.Timer = null;
        CancelSettle(entry);
    }

    private static void CancelSettle(Entry entry) {
        entry.SettleGeneration++;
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
