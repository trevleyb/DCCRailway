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
/// <param name="Unread">The input had never been reported or read, and its connection was never lost (see
/// <see cref="TrackerMemory.Lost"/>): its first report is news when it agrees with the command.</param>
/// <param name="Arrived">What a live change of the input after the command reported, while the input has kept reporting it.
/// Never a position other than the commanded one within the travel time.</param>
/// <param name="Settling">The settle the turnout had running when its tracker was replaced, if any (see
/// <see cref="TurnoutTracker.Pending"/>), so an edit that changes nothing about its input lets it finish on time.</param>
/// <param name="SettleAt">When that settle started (a <see cref="TimeProvider.GetTimestamp"/>).</param>
/// <param name="SettleMs">How long that settle was to hold.</param>
/// <param name="Travelling">Its travel time has not been judged nor cut short: true from the command (with feedback or
/// not) until the travel timeout runs for it or a connection loss cuts it short (see <see cref="TurnoutTracker.Prime"/>).
/// A command to points at rest in the commanded position has none.</param>
/// <param name="Rewired">An edit changed which input or connection reports these points while the command was unconfirmed:
/// it gave them feedback, moved it to another input or changed its invert, moved the turnout to these points, or reopened
/// the input's connection. From then on only <paramref name="Arrived"/> may establish the position (see
/// <see cref="TurnoutTracker"/>).</param>
/// <param name="MovedIn">The command (position, and when) of a turnout an edit moved onto these points while both it and they
/// were unconfirmed: the points keep their own record, but the turnout's command may be what they follow. Once the record is
/// <paramref name="Rewired"/> (only then does it need an arrival), a change of the input counts only if it would for both
/// commands (see <see cref="TurnoutTracker.Prime"/>); unrewired, the points' own command decides, as without the edit.
/// The accepted cost: while both commands are in their travel times and differ, no change counts, so points that arrive
/// then and never report again stay unknown until the next command. Only the newest moved-in command is kept. Null: none.</param>
public sealed record UnconfirmedTurnout(string? Id, (string Connection, int Address) Points, DCCTurnoutState Commanded, long At,
    (string Connection, int Number)? Input, bool Invert, bool? Before, bool Unread, DCCTurnoutState? Arrived,
    DCCTurnoutState? Settling, long SettleAt, int SettleMs, bool Travelling, bool Rewired,
    (DCCTurnoutState Commanded, long At)? MovedIn = null) {
    /// <summary>
    /// The same record under the ids its turnout and connections have after the batch of <paramref name="identity"/>
    /// (<see cref="TrackerMemory.Connection"/>). A removed turnout leaves no <see cref="Id"/>.
    /// <list type="bullet">
    /// <item>Points on a connection the batch removed and added again stay on it, rewired: as a reopen, they wait for a
    /// fresh change of their input.</item>
    /// <item>Points on a connection the batch removed for good are on none (<see cref="IdentityMap.Nothing"/>), rewired, so
    /// the record serves only its turnout, which has moved (see <see cref="TurnoutTracker.Prime"/>); with its turnout
    /// removed too, the record is dropped (null).</item>
    /// <item>An input on a connection removed for good is put on none: it never reports.</item>
    /// </list>
    /// </summary>
    /// <param name="reopened">The connections (any case) this edit closes to open again, or opens new.</param>
    public UnconfirmedTurnout? Renamed(IdentityMap identity, IReadOnlySet<string> reopened) {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(reopened);
        var id = Id is null ? null : identity.NewId(ConfigKind.Turnouts, Id);
        var points = TrackerMemory.Connection(identity, Points.Connection, reopened);
        if (points is null && id is null) return null;
        var rewired = points is null || identity.NewId(ConfigKind.Connections, Points.Connection) is null;
        return this with {
            Id = id,
            Points = (points ?? IdentityMap.Nothing(Points.Connection), Points.Address),
            Input = Input is { } f ? (TrackerMemory.Connection(identity, f.Connection, reopened) ?? IdentityMap.Nothing(f.Connection), f.Number) : null,
            Arrived = rewired ? null : Arrived,
            Rewired = Rewired || rewired
        };
    }
}

/// <summary>
/// What a tracker knew besides its commands (<see cref="TurnoutTracker.Memory"/>), handed to the tracker built for an edit
/// (<see cref="TurnoutTracker.Prime"/>) so that it goes on as the old one would have. Connections are in lower case.
/// </summary>
/// <param name="Sensors">Every input's last value reported or read; null once forgotten with its connection.</param>
/// <param name="Lost">Connections lost since the service started (<see cref="TurnoutTracker.ForgetConnection"/>) or
/// reopened by an edit: none of their inputs counts as unread (a first report once back may carry the value from before a
/// move). Only what the same history without edits would have lost too: being down or still connecting at an edit adds
/// nothing.</param>
/// <param name="Watches">Each turnout with feedback: its points, input and invert, position, and the settle it had running
/// (target, start and length), if any.</param>
public sealed record TrackerMemory(
    IReadOnlyDictionary<(string Connection, int Number), bool?> Sensors,
    IReadOnlyCollection<string> Lost,
    IReadOnlyList<(((string Connection, int Address) Points, (string Connection, int Number) Input, bool Invert) Watch,
        DCCTurnoutState Position, DCCTurnoutState? Settling, long SettleAt, int SettleMs)> Watches) {
    /// <summary>
    /// The same under the connection ids the batch of <paramref name="identity"/> gives (<see cref="Connection"/>); what was
    /// known of a connection the batch removed for good is dropped.
    /// </summary>
    /// <param name="reopened">The connections (any case) this edit closes to open again, or opens new.</param>
    public TrackerMemory Renamed(IdentityMap identity, IReadOnlySet<string> reopened) {
        ArgumentNullException.ThrowIfNull(identity);
        ArgumentNullException.ThrowIfNull(reopened);
        var sensors = new Dictionary<(string Connection, int Number), bool?>();
        foreach (var (key, value) in Sensors)
            if (Connection(identity, key.Connection, reopened) is { } c) sensors[(c, key.Number)] = value;
        var watches = new List<(((string Connection, int Address) Points, (string Connection, int Number) Input, bool Invert) Watch,
            DCCTurnoutState Position, DCCTurnoutState? Settling, long SettleAt, int SettleMs)>();
        foreach (var w in Watches)
            if (Connection(identity, w.Watch.Points.Connection, reopened) is { } points
                && Connection(identity, w.Watch.Input.Connection, reopened) is { } input)
                watches.Add((((points, w.Watch.Points.Address), (input, w.Watch.Input.Number), w.Watch.Invert), w.Position, w.Settling, w.SettleAt, w.SettleMs));
        return new TrackerMemory(sensors, Lost.Select(c => Connection(identity, c, reopened)).OfType<string>().ToHashSet(), watches);
    }

    /// <summary>
    /// The connection's id after the batch, in lower case. One the batch removed and added again (the id is in
    /// <paramref name="reopened"/> and names an added connection, not one renamed into it) keeps its id, as a reopen does.
    /// Null when the batch removed it for good, even when another connection was renamed into its id.
    /// </summary>
    internal static string? Connection(IdentityMap identity, string id, IReadOnlySet<string>? reopened = null) =>
        (identity.NewId(ConfigKind.Connections, id)
         ?? (reopened?.Contains(id) == true && identity.OldId(ConfigKind.Connections, id) is null ? id : null))?.ToLowerInvariant();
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
/// <item>Unconfirmed: every command makes an <see cref="UnconfirmedTurnout"/> for its points, until the position is
/// established as above (a settle completes, or the travel time ends with the sensor agreeing). A tracker built for a new
/// config starts from the old one's positions (<see cref="Carry"/>), its records and what it knew besides
/// (<see cref="Prime"/>). An edit leaves a turnout exactly where the same history without the edit would: a travel time
/// still running and any settle run on, and an edit's read of an input already known is ignored. Only
/// when the edit changes which input or connection reports it (<see cref="UnconfirmedTurnout.Rewired"/>) does it wait for
/// a live change of that input after the command (<see cref="Counts"/>). Without feedback a record matters only if an
/// edit gives the points feedback within the travel time.</item>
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
        public long SettleAt; // when it started
        public int SettleMs; // how long it must hold
        public long Generation; // identifies the current travel, so a stale timer callback does nothing
        public long SettleGeneration;
        public bool InTravel => Timer is not null;
    }

    private readonly Dictionary<(string Connection, int Address), Entry> _byAddress = new();
    private readonly Dictionary<(string Connection, int Number), List<Entry>> _byFeedback = new();
    // Every input's value as reported or read, never a value only an edit read of an input known already (see
    // OnSensorChanged): the one source for every decision. null: forgotten (connection lost); absent: never read.
    private readonly Dictionary<(string Connection, int Number), bool?> _sensors = new();
    private readonly HashSet<string> _lost = []; // see TrackerMemory.Lost
    private readonly Dictionary<(string Connection, int Address), UnconfirmedTurnout> _unconfirmed = new();
    // Points no turnout is configured on whose last turnout watched an input and was at rest at a known position that the
    // input still reports. A command to them in that position is no move, as it was none for that turnout
    // (OnTurnoutChanged), and a turnout put back on them watching the same input the same way goes on from it (Prime).
    // Dropped once the input reports otherwise, its connection is lost, or the points are commanded to the other position.
    private readonly Dictionary<(string Connection, int Address), ((string Connection, int Number) Input, bool Invert, DCCTurnoutState Position)> _vacated = new();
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
    /// address), with the settle each turnout has running. One without feedback is left out once its travel time is up.
    /// </summary>
    public IReadOnlyList<UnconfirmedTurnout> Pending() {
        lock (_gate) {
            return _unconfirmed.Values.Where(r => r.Input is not null || Elapsed(r) < FeedbackTimeout)
                .Select(r => _byAddress.GetValueOrDefault(r.Points) is { } e ? r with { Settling = e.SettleTarget, SettleAt = e.SettleAt, SettleMs = e.SettleMs } : r)
                .ToList();
        }
    }

    /// <summary>What this tracker knows besides its commands, for <see cref="Prime"/>.</summary>
    public TrackerMemory Memory() {
        lock (_gate) {
            return new TrackerMemory(new Dictionary<(string Connection, int Number), bool?>(_sensors), _lost.ToHashSet(),
                _byAddress.Values.Where(e => e.Feedback is not null)
                    .Select(e => ((e.Points, e.Feedback!.Value, e.Config.FeedbackInvert), e.Position, e.SettleTarget, e.SettleAt, e.SettleMs))
                    .Concat(_vacated.Select(v => ((v.Key, v.Value.Input, v.Value.Invert), v.Value.Position, (DCCTurnoutState?)null, 0L, 0)))
                    .ToList());
        }
    }

    /// <summary>
    /// Takes the old tracker's <see cref="Pending"/> and <see cref="Memory"/>, both renamed.
    /// A record stays with its points; a turnout moved to other points takes a copy of its id's record. For a turnout found
    /// unknown with a record, the edit changes nothing unless it rewired it (see <see cref="UnconfirmedTurnout.Rewired"/>):
    /// a travel time still running goes on from the command, a settle it had running goes on, and a travel time that ended
    /// while it was out of the config is judged now as the timeout would have. A rewired one only resumes a settle on
    /// <see cref="UnconfirmedTurnout.Arrived"/>. Any other unknown turnout whose sensor is known goes on as the turnout
    /// before the edit on the same points watching the same input the same way: a settle it had running goes on, a known
    /// position the sensor still reports is kept, and unknown without a settle it stays so; otherwise it starts to settle
    /// to what the sensor reports. A moved turnout whose new points have a record of their own adds its command to it
    /// (<see cref="UnconfirmedTurnout.MovedIn"/>). Points left with no turnout keep what their last one knew while its input
    /// agrees, so a turnout put back on them watching the same input the same way goes on from it (as without the edits).
    /// </summary>
    /// <param name="sensor">The known value of (connection in lower case, number), or null: for inputs
    /// <paramref name="memory"/> doesn't have.</param>
    /// <param name="reopened">Whether this edit closed a connection (by id, any case) to open it again: its inputs count as
    /// forgotten, and the unconfirmed turnouts they report are rewired. Null: none.</param>
    /// <param name="memory">The old tracker's <see cref="Memory"/>, renamed. Null: none.</param>
    public void Prime(Func<string, int, bool?> sensor, IReadOnlyList<UnconfirmedTurnout> pending, Func<string, bool>? reopened = null,
                      TrackerMemory? memory = null) {
        ArgumentNullException.ThrowIfNull(sensor);
        ArgumentNullException.ThrowIfNull(pending);
        reopened ??= _ => false;
        lock (_gate) {
            if (_disposed) return;
            foreach (var r in pending) {
                if (r.Input is null && Elapsed(r) >= FeedbackTimeout) continue;
                if (!_unconfirmed.TryGetValue(r.Points, out var other) || other.At < r.At) _unconfirmed[r.Points] = r;
            }
            var keys = _byFeedback.Keys.Concat(_unconfirmed.Values.Select(r => r.Input).OfType<(string Connection, int Number)>()).Distinct();
            foreach (var (key, value) in memory?.Sensors ?? new Dictionary<(string Connection, int Number), bool?>()) _sensors[key] = value;
            _lost.UnionWith(memory?.Lost ?? []);
            var watched = (memory?.Watches ?? []).ToDictionary(w => w.Watch);
            foreach (var key in keys) {
                if (_sensors.ContainsKey(key) || sensor(key.Connection, key.Number) is not { } active) continue;
                _sensors[key] = active;
            }
            foreach (var key in _sensors.Keys.Where(k => reopened(k.Connection)).ToList()) _sensors[key] = null;
            foreach (var key in keys.Where(k => reopened(k.Connection))) _lost.Add(key.Connection);
            foreach (var (watch, position, settling, _, _) in memory?.Watches ?? []) {
                if (_byAddress.ContainsKey(watch.Points) || position == DCCTurnoutState.Unknown || settling is not null
                    || reopened(watch.Points.Connection) || reopened(watch.Input.Connection)
                    || _sensors.GetValueOrDefault(watch.Input) is not { } now || Reported(watch.Invert, now) != position) continue;
                _vacated[watch.Points] = (watch.Input, watch.Invert, position); // see _vacated
            }
            // A turnout moved to other points takes its record along (rewired). Points with a record keep theirs, but the
            // turnout's command holds there too (MovedIn): what it waits for must not be taken from the points' older one.
            foreach (var (points, entry) in _byAddress) {
                var byId = _unconfirmed.Values.Where(r => r.Id == entry.Config.Id && r.Points != points).ToList();
                foreach (var r in byId) _unconfirmed[r.Points] = r with { Id = null };
                if (entry.Position != DCCTurnoutState.Unknown || byId.MaxBy(r => r.At) is not { } moved) continue;
                if (!_unconfirmed.TryGetValue(points, out var own))
                    _unconfirmed[points] = moved with { Points = points, Arrived = null, Settling = null, Rewired = true };
                else
                    _unconfirmed[points] = own with {
                        MovedIn = own.MovedIn is { } earlier && earlier.At > moved.At ? earlier : (moved.Commanded, moved.At),
                        Arrived = own.Rewired ? null : own.Arrived // seen before the edit: maybe before the moved turnout's command
                    };
            }
            // Points on a removed connection served only their turnout's move: none are configured there.
            foreach (var points in _unconfirmed.Keys.Where(p => IdentityMap.NamesNothing(p.Connection)).ToList()) _unconfirmed.Remove(points);
            foreach (var (points, entry) in _byAddress) {
                if (!_unconfirmed.TryGetValue(points, out var r)) {
                    if (entry.Position != DCCTurnoutState.Unknown || entry.Feedback is not { } key || _sensors.GetValueOrDefault(key) is not { } value)
                        continue;
                    var reported = Reported(entry, value);
                    if (!reopened(key.Connection) && watched.TryGetValue((points, key, entry.Config.FeedbackInvert), out var before)) {
                        // The same as before the edit (only the turnout on the points is another): a settle goes on, a known
                        // position the sensor still reports is kept, and unknown without a settle it stays so.
                        if (before.Settling == reported) StartSettle(entry, reported, before.SettleAt, before.SettleMs);
                        else if (before.Position == reported && before.Settling is null) SetPosition(entry, reported, TurnoutSource.Feedback);
                        else if (before.Position != DCCTurnoutState.Unknown) StartSettle(entry, reported);
                        continue;
                    }
                    StartSettle(entry, reported);
                    continue;
                }
                r = r with { Id = entry.Config.Id };
                if (entry.Position == DCCTurnoutState.Unknown && entry.Feedback is { } input) {
                    if (r.Input != input) r = Watching(r, input, entry.Config.FeedbackInvert) with { Rewired = true };
                    else if (r.Invert != entry.Config.FeedbackInvert) r = r with { Invert = entry.Config.FeedbackInvert, Arrived = null, Rewired = true };
                    if (reopened(input.Connection)) r = r with { Arrived = null, Rewired = true };
                    var value = _sensors.GetValueOrDefault(input) is { } active ? Reported(entry, active) : (DCCTurnoutState?)null;
                    var settling = r.Rewired ? r.Arrived : r.Settling ?? r.Arrived;
                    var left = FeedbackTimeout - Elapsed(r);
                    if (r.Travelling && left > TimeSpan.Zero) StartTravel(entry, left);
                    if (settling is { } target && value == target) {
                        // A settle that was running goes on where it was; one on what a rewired record saw arrive starts now.
                        if (!r.Rewired && r.Settling == target) StartSettle(entry, target, r.SettleAt, r.SettleMs);
                        else StartSettle(entry, target);
                    }
                    else if (r.Travelling && left <= TimeSpan.Zero && !r.Rewired && value == r.Commanded) {
                        // Its travel time ended while it was out of the config: agreeing then, as the timeout takes it.
                        _unconfirmed.Remove(points);
                        SetPosition(entry, r.Commanded, TurnoutSource.Feedback);
                        continue;
                    }
                    if (value != r.Arrived) r = r with { Arrived = null };
                }
                _unconfirmed[points] = r with { Settling = null };
            }
        }
    }

    /// <summary>
    /// The positions a tracker built from <paramref name="next"/> starts with, by its ids: a turnout keeps its
    /// <paramref name="exported"/> position (under its new id) only when it is the same item (<paramref name="identity"/>)
    /// and its connection, address and feedback (the sensor's connection and number, and invert) are unchanged once moved to
    /// the ids after the batch; every other turnout of <paramref name="next"/> is <see cref="DCCTurnoutState.Unknown"/>.
    /// Removed turnouts are dropped.
    /// </summary>
    /// <param name="previousSensors">(connection, number) of a sensor id in the previous config, as the constructor takes it.</param>
    /// <param name="nextSensors">The same for the next config.</param>
    public static IReadOnlyDictionary<string, DCCTurnoutState> Carry(IReadOnlyDictionary<string, DCCTurnoutState> exported,
        IEnumerable<TurnoutConfig> previous, Func<string, (string Connection, int Number)> previousSensors,
        IEnumerable<TurnoutConfig> next, Func<string, (string Connection, int Number)> nextSensors, IdentityMap identity) {
        ArgumentNullException.ThrowIfNull(exported);
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(previousSensors);
        ArgumentNullException.ThrowIfNull(next);
        ArgumentNullException.ThrowIfNull(nextSensors);
        ArgumentNullException.ThrowIfNull(identity);
        var before = new Dictionary<string, TurnoutConfig>(StringComparer.Ordinal);
        foreach (var t in previous) before.TryAdd(t.Id, t);
        var carried = new Dictionary<string, DCCTurnoutState>(StringComparer.Ordinal);
        foreach (var t in next) {
            var position = DCCTurnoutState.Unknown;
            if (identity.OldId(ConfigKind.Turnouts, t.Id) is { } was && before.TryGetValue(was, out var old) && exported.TryGetValue(old.Id, out var known)
                && SameHardware(ConfigCompare.Renamed(old, identity), t) && SameFeedback(old, t))
                position = known;
            carried.TryAdd(t.Id, position);
        }
        return carried;

        // By input, not by sensor id: the sensor may have been moved to another one. An input on a removed connection is gone.
        bool SameFeedback(TurnoutConfig a, TurnoutConfig b) {
            var now = ResolveFeedback(b, nextSensors);
            if (ResolveFeedback(a, previousSensors) is not { } w) return now is null;
            return TrackerMemory.Connection(identity, w.Connection) is { } c && (c, w.Number) == now;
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
                if (_vacated.TryGetValue(points, out var left) && left.Position == e.State) {
                    // At rest where their last turnout left them: no move, as it was none for that turnout.
                    CommandedAtRest(points, e.State);
                    return;
                }
                _vacated.Remove(points);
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
                CommandedAtRest(points, e.State);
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

    // Caller holds _gate. A command to points at rest in the commanded position: any record they have no longer waits.
    private void CommandedAtRest((string Connection, int Address) points, DCCTurnoutState state) {
        if (_unconfirmed.TryGetValue(points, out var r))
            _unconfirmed[points] = r with { Commanded = state, At = _time.GetTimestamp(), Arrived = null, Travelling = false, Rewired = false, MovedIn = null };
    }

    /// <summary>A sensor value, live or re-read; sensors that are no turnout's feedback, nor watched for unconfirmed points, are ignored.</summary>
    /// <param name="read">The service read it (after connecting, or for an edit), so it needn't be a change. A live value is
    /// a change after a command only if <see cref="IsNews"/>.</param>
    /// <param name="edit">Read by an edit. Of an input known already, ignored: the same history without the edit would never
    /// have seen it, so nothing may follow it before a live report or another read says it. Of one never read, a read.</param>
    public void OnSensorChanged(SensorChanged e, bool read = false, bool edit = false) {
        ArgumentNullException.ThrowIfNull(e);
        var key = (e.Connection.ToLowerInvariant(), e.Number);
        lock (_gate) {
            if (_disposed) return;
            if (edit && _sensors.ContainsKey(key)) return;
            read |= edit;
            var had = _sensors.GetValueOrDefault(key);
            _sensors[key] = e.Active; // every input, watched or not: one may be watched after an edit
            foreach (var (points, left) in _vacated.Where(v => v.Value.Input == key).ToList())
                if (Reported(left.Invert, e.Active) != left.Position) _vacated.Remove(points);
            var entries = _byFeedback.GetValueOrDefault(key);
            var watching = _unconfirmed.Values.Where(r => r.Input == key).ToList();
            if (entries is null && watching.Count == 0) return;
            foreach (var r in watching) {
                var reported = Reported(r.Invert, e.Active);
                _unconfirmed[r.Points] = read ? r with { Arrived = r.Arrived == reported ? reported : null, Unread = false }
                    : r with {
                        Arrived = IsNews(r, had, e.Active) ? (MayArrive(r, reported) ? reported : null)
                            : r.Arrived == reported ? reported : null,
                        Before = e.Active,
                        Unread = false
                    };
            }
            foreach (var entry in entries ?? []) {
                var reported = Reported(entry, e.Active);
                var record = _unconfirmed.GetValueOrDefault(entry.Points);
                if (record is not null && !Counts(record, reported)) {
                    // Not evidence for this command: a settle it contradicts stops.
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
    /// (the next sensor value, e.g. the re-read after reconnecting, sets them again, unless the turnout is rewired). What its
    /// inputs had reported since a command no longer counts, and a first report after this is no news.
    /// </summary>
    /// <param name="closedByEdit">An edit closed it to open it again: a travel time keeps running (the same history without
    /// the edit would still be in travel), though the turnouts are unknown and rewired (see <see cref="Prime"/>).</param>
    public void ForgetConnection(string connection, bool closedByEdit = false) {
        ArgumentNullException.ThrowIfNull(connection);
        var name = connection.ToLowerInvariant();
        lock (_gate) {
            if (_disposed) return;
            _lost.Add(name);
            foreach (var key in _sensors.Keys.Where(k => k.Connection == name).ToList()) _sensors[key] = null;
            foreach (var points in _vacated.Where(v => v.Key.Connection == name || v.Value.Input.Connection == name).Select(v => v.Key).ToList())
                _vacated.Remove(points);
            foreach (var r in _unconfirmed.Values.Where(r => r.Input?.Connection == name).ToList())
                _unconfirmed[r.Points] = r with { Arrived = null, Unread = false, Travelling = r.Travelling && closedByEdit };
            foreach (var entry in _byAddress.Values) {
                if (entry.Feedback is not { } key || key.Connection != name) continue;
                if (closedByEdit) CancelSettle(entry);
                else EndTravel(entry);
                SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Feedback);
            }
        }
    }

    /// <summary>
    /// A command to the points was sent but its send never completed (see <see cref="RailwayService.SetTurnoutAsync"/>): it
    /// may yet reach them, or never. Their turnout becomes unknown, with no travel or settle running and no record (a later
    /// change of its input settles it as any uncommanded change does; without feedback, the next command sets it); points
    /// no turnout is on are no longer known at rest.
    /// </summary>
    public void SendTimedOut(string connection, int address) {
        ArgumentNullException.ThrowIfNull(connection);
        var points = (connection.ToLowerInvariant(), address);
        lock (_gate) {
            if (_disposed) return;
            _vacated.Remove(points);
            if (!_byAddress.TryGetValue(points, out var entry)) return;
            EndTravel(entry);
            _unconfirmed.Remove(points);
            SetPosition(entry, DCCTurnoutState.Unknown, TurnoutSource.Command);
        }
    }

    /// <summary>
    /// Runs <paramref name="action"/> under the lock every <see cref="TurnoutPositionChanged"/> is published under, so what it
    /// publishes is ordered with them. It must not block, await or call into a connection.
    /// </summary>
    internal void Serialised(Action action) {
        lock (_gate) action();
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
    /// The one place that decides whether sensor evidence may establish an unconfirmed command's position as
    /// <paramref name="position"/>: always, unless an edit rewired the points (see <see cref="UnconfirmedTurnout.Rewired"/>).
    /// Then only a live change of the input after the command, still reported (<see cref="UnconfirmedTurnout.Arrived"/>), does.
    /// What a settle or the travel timeout may conclude without a rewiring edit is exactly what it concludes without any
    /// edit: e.g. a settle started on a read just before the command (the start-up set) still establishes the position,
    /// and the travel time ending with the sensor agreeing takes the commanded position. No value that only an edit read of
    /// an input known already gets here, nor into the settle, the travel timeout or <see cref="Prime"/>: such a read is
    /// ignored (<see cref="OnSensorChanged"/>). An edit's read of an input nothing had reported yet counts as a read: one the
    /// edit started watching (the same history without the edit doesn't watch it), since a connection that reports nothing
    /// until polled gives such a read nothing either.
    /// </summary>
    private static bool Counts(UnconfirmedTurnout r, DCCTurnoutState position) => !r.Rewired || r.Arrived == position;

    /// <summary>
    /// Whether a live value on <paramref name="r"/>'s input is a change after the command: it differs from the value known just
    /// before (<paramref name="had"/>, which may have been read), or from the one at the command or last live report. An input
    /// nobody had read: its first report is news when it agrees with the command (were it the value from before the move, the
    /// points were there already). One forgotten when its connection was lost: its first report isn't, unless it differs from
    /// the value known before the loss.
    /// </summary>
    private static bool IsNews(UnconfirmedTurnout r, bool? had, bool active) =>
        (had is { } h && h != active) || (r.Before is { } b ? b != active : r.Unread && Reported(r.Invert, active) == r.Commanded);

    /// <summary>
    /// Whether a live change of <paramref name="r"/>'s input to <paramref name="reported"/> may be the points arriving: within
    /// the travel time only at the commanded position, and the same for a command moved in with a turnout
    /// (<see cref="UnconfirmedTurnout.MovedIn"/>).
    /// </summary>
    private bool MayArrive(UnconfirmedTurnout r, DCCTurnoutState reported) =>
        (reported == r.Commanded || Elapsed(r) >= FeedbackTimeout)
        && (r.MovedIn is not { } moved || reported == moved.Commanded || _time.GetElapsedTime(moved.At) >= FeedbackTimeout);

    private UnconfirmedTurnout Commanded(string? id, (string Connection, int Address) points, DCCTurnoutState state,
                                         (string Connection, int Number)? input, bool invert) =>
        Watching(new UnconfirmedTurnout(id, points, state, _time.GetTimestamp(), null, invert, null, false, null, null, 0, 0, true, false),
            input, invert);

    // The record watching another input (or none) from now on: nothing it saw before counts.
    private UnconfirmedTurnout Watching(UnconfirmedTurnout r, (string Connection, int Number)? input, bool invert) =>
        r with {
            Input = input, Invert = invert, Arrived = null,
            Before = input is { } k ? _sensors.GetValueOrDefault(k) : null,
            Unread = input is { } u && !_sensors.ContainsKey(u) && !_lost.Contains(u.Connection)
        };

    private TimeSpan Elapsed(UnconfirmedTurnout r) => _time.GetElapsedTime(r.At);

    // Runs on a timer thread.
    private void OnSettled(Entry entry, long generation) {
        lock (_gate) {
            if (_disposed || entry.SettleGeneration != generation || entry.SettleTarget is not { } target) return;
            CancelSettle(entry);
            if (_sensors.GetValueOrDefault(entry.Feedback!.Value) is not { } active || Reported(entry, active) != target) return;
            if (_unconfirmed.TryGetValue(entry.Points, out var r)) {
                if (!Counts(r, target)) return;
                _unconfirmed.Remove(entry.Points); // established
            }
            if (entry.InTravel) EndTravel(entry); // the command is done
            SetPosition(entry, target, TurnoutSource.Feedback);
        }
    }

    // Runs on a timer thread.
    private void OnTravelTimeout(Entry entry, long generation) {
        lock (_gate) {
            if (_disposed || entry.Generation != generation || !_unconfirmed.TryGetValue(entry.Points, out var r)) return;
            _unconfirmed[entry.Points] = r = r with { Travelling = false }; // judged now
            var commanded = r.Commanded;
            var reported = _sensors.GetValueOrDefault(entry.Feedback!.Value) is { } active ? Reported(entry, active) : DCCTurnoutState.Unknown;
            if (reported == commanded) {
                if (entry.SettleTarget == commanded) {
                    // Agreeing but not yet settled: the settle decides. The command is no longer in travel, so a later
                    // change (e.g. a bounce) is treated like any uncommanded change: unknown until it settles.
                    EndTravel(entry, keepSettle: true);
                    return;
                }
                // Agreeing and unchanged for the whole travel time: established, as without any edit. Not for a rewired
                // record, whose input's value may be from before the command.
                EndTravel(entry);
                if (!Counts(r, commanded)) return;
                _unconfirmed.Remove(entry.Points);
                SetPosition(entry, commanded, TurnoutSource.Feedback);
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
    // started, ms: when the settle began and how long it was to hold, if it goes on (across an edit): it holds for the
    // longer of that and the turnout's settle time now, from when it began, so an edit never ends it sooner.
    private void StartSettle(Entry entry, DCCTurnoutState target, long? started = null, int ms = 0) {
        CancelSettle(entry);
        var generation = ++entry.SettleGeneration;
        entry.SettleTarget = target;
        entry.SettleAt = started ?? _time.GetTimestamp();
        entry.SettleMs = Math.Max(ms, entry.Config.FeedbackSettleMs);
        var left = TimeSpan.FromMilliseconds(entry.SettleMs) - _time.GetElapsedTime(entry.SettleAt);
        entry.SettleTimer = _time.CreateTimer(_ => OnSettled(entry, generation), null,
            left > TimeSpan.Zero ? left : TimeSpan.FromTicks(1), Timeout.InfiniteTimeSpan);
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
