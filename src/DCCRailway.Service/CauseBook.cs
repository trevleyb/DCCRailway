using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Service;

/// <summary>
/// What each command said it expected to change, so the events it brings carry its cause. A command records a cause for
/// each target (a turnout, light or loco by connection and address, a connection, a signal, a route) with
/// <see cref="Expect"/>; an event for that target published within <see cref="Window"/> of it carries the cause, and a later
/// expectation for the same target replaces it. With none, a sensor, a block, a turnout's feedback and a loco reported by the
/// command station carry <see cref="EventCause.Hardware"/>; anything else has no cause.
/// </summary>
/// <remarks>
/// Not an <c>AsyncLocal</c>: a connection's worker would carry the flow that started it (start-up) into every later event.
/// Its own leaf lock, never held across a call out: <see cref="Stamp"/> may run inside a connection's lock.
/// </remarks>
internal sealed class CauseBook(TimeProvider time) {
    /// <summary>How long after a command its cause is given to events for its target.</summary>
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(10);

    /// <summary>A thing an event is about. <see cref="Kind"/>: turnout, light, loco, connection, signal or route.</summary>
    internal readonly record struct StateTarget(string Kind, string Id);

    private readonly Lock _gate = new();
    private readonly Dictionary<StateTarget, (EventCause Cause, long At)> _expected = [];

    /// <summary>Records that <paramref name="cause"/> is about to change <paramref name="target"/>; null records nothing.</summary>
    public void Expect(StateTarget target, EventCause? cause) {
        if (cause is null) return;
        var now = time.GetTimestamp();
        lock (_gate) _expected[target] = (cause, now);
    }

    /// <summary>
    /// <paramref name="e"/> with its cause: kept when it has one; else the latest expectation within <see cref="Window"/> for the
    /// first of its targets that has one; else hardware for the events the layout itself raises; else none.
    /// </summary>
    public RailwayEvent Stamp(RailwayEvent e, Func<RailwayEvent, IEnumerable<StateTarget>> targetsOf) {
        if (e.Cause is not null) return e;
        var targets = targetsOf(e).ToList(); // outside the lock: it may read the layout
        EventCause? found = null;
        if (targets.Count > 0) {
            var now = time.GetTimestamp();
            lock (_gate) {
                foreach (var target in targets) {
                    if (!_expected.TryGetValue(target, out var expected)) continue;
                    if (time.GetElapsedTime(expected.At, now) <= Window) {
                        found = expected.Cause;
                        break;
                    }
                    _expected.Remove(target);
                }
            }
        }
        found ??= FromTheLayout(e) ? new EventCause(EventCause.Hardware) : null;
        return found is null ? e : e with { Cause = found };
    }

    private static bool FromTheLayout(RailwayEvent e) => e.Heard || e switch {
        SensorChanged or BlockChanged                                => true,
        TurnoutPositionChanged { Source: TurnoutSource.Feedback }    => true,
        LocoStateChanged { Source: LocoStateSource.Reported }        => true,
        _                                                            => false
    };

    // ---- targets

    public static StateTarget Turnout(string connection, int address) => new("turnout", Key(connection, address));

    public static StateTarget Light(string connection, int address) => new("light", Key(connection, address));

    public static StateTarget Loco(string connection, Common.Types.DCCAddress address) =>
        new("loco", $"{Key(connection, address.Address)}:{address.AddressType}");

    public static StateTarget Connection(string connection) => new("connection", connection.ToLowerInvariant());

    public static StateTarget Signal(string mast) => new("signal", mast);

    public static StateTarget Route(string route) => new("route", route);

    private static string Key(string connection, int address) =>
        $"{connection.ToLowerInvariant()}:{address.ToString(System.Globalization.CultureInfo.InvariantCulture)}";
}
