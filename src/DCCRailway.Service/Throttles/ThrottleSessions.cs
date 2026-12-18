using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;
using Serilog;

namespace DCCRailway.Service.Throttles;

/// <summary>
/// The throttles driving the railway. A throttle opens a session with a name, takes configured locos and beats every
/// <see cref="Heartbeat"/>. A session silent for more than <see cref="Grace"/> lapses: it closes, and every loco it held
/// that no other open session holds is emergency-stopped, because nobody is watching it. Ending a session, or releasing a
/// loco, stops (speed 0) the locos no other session holds. Two sessions may hold one loco.
/// </summary>
/// <remarks>
/// Owned by the config store, so sessions outlive edits and restarts; a switch ends them all. Every change is published as a
/// <see cref="ThrottleSessionChanged"/> through the running service. One leaf lock guards the sessions; events are published
/// under it (publishing only enqueues, and nothing else takes this lock), so a session's events go out in the order its
/// changes were made. Stops are sent after the lock is released.
/// </remarks>
public sealed class ThrottleSessions : IDisposable {
    /// <summary>How often a throttle beats.</summary>
    public static readonly TimeSpan Heartbeat = TimeSpan.FromSeconds(1);

    /// <summary>How long a session may be silent before it lapses: two lost beats and some.</summary>
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(3);

    /// <summary>How often silence is checked for: a quiet throttle's loco stops within <see cref="Grace"/> plus this.</summary>
    public static readonly TimeSpan CheckEvery = TimeSpan.FromMilliseconds(500);

    /// <summary>The longest name a session may have (the same as a client's name).</summary>
    public const int MaxName = 40;

    private sealed class Session(string id, string name, DateTimeOffset beat) {
        public string Id { get; } = id;
        public string Name { get; } = name;
        public List<string> Locos { get; } = [];
        public DateTimeOffset LastBeat { get; set; } = beat;
        public ThrottleSessionSnapshot Snapshot() => new(Id, Name, Locos.ToList());
    }

    private readonly Func<RailwayService> _service;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly ITimer _timer;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Session> _open = new(StringComparer.Ordinal);
    private bool _disposed;
    private bool _paused;    // the store is replacing the service: stops wait in _waiting (see Pause)
    private bool _switching; // ... for a switch: no session opens or takes a loco
    private readonly List<(string Loco, string Name, bool Emergency)> _waiting = [];

    /// <param name="service">The running service: commands and events go to whichever one runs when they are made.</param>
    public ThrottleSessions(Func<RailwayService> service, TimeProvider time, ILogger logger) {
        _service = service;
        _time = time;
        _logger = logger;
        _timer = time.CreateTimer(_ => Check(), null, CheckEvery, CheckEvery);
    }

    /// <summary>Opens a session named <paramref name="name"/> (trimmed).</summary>
    /// <exception cref="ArgumentException">a name that is blank or longer than <see cref="MaxName"/>.</exception>
    /// <exception cref="SwitchingLayoutException">the layout is being switched.</exception>
    public ThrottleSessionSnapshot Open(string name) {
        var trimmed = name?.Trim() ?? "";
        if (trimmed.Length is 0 or > MaxName) throw new ArgumentException($"a throttle needs a name of 1 to {MaxName} characters", nameof(name));
        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_switching) throw new SwitchingLayoutException();
            var session = new Session(Guid.NewGuid().ToString("N"), trimmed, _time.GetUtcNow());
            _open[session.Id] = session;
            Announce(session, open: true, reason: ThrottleSessionChanged.Opened);
            return session.Snapshot();
        }
    }

    /// <summary>Records a beat. False when the session is not open (it lapsed): the throttle opens a new one.</summary>
    /// <exception cref="SessionEndedException">the session was ended.</exception>
    public bool Beat(string session) {
        lock (_gate) {
            if (!_open.TryGetValue(session, out var s)) return _ended.Contains(session) ? throw new SessionEndedException(session) : false;
            s.LastBeat = _time.GetUtcNow();
            return true;
        }
    }

    /// <summary>The open sessions, oldest first.</summary>
    public IReadOnlyList<ThrottleSessionSnapshot> All() {
        lock (_gate) return _open.Values.Select(s => s.Snapshot()).ToList();
    }

    /// <summary>The session, holding <paramref name="loco"/> as well (taking one it holds changes nothing). Counts as a beat.</summary>
    /// <exception cref="NoSessionException">not an open session.</exception>
    /// <exception cref="UnknownEntityException">not a configured loco.</exception>
    /// <exception cref="SwitchingLayoutException">the layout is being switched.</exception>
    public ThrottleSessionSnapshot Take(string session, string loco) {
        var known = _service().Config.Locos.Any(l => string.Equals(l.Id, loco, StringComparison.Ordinal));
        lock (_gate) {
            var s = Find(session);
            if (_switching) throw new SwitchingLayoutException();
            if (!known) throw new UnknownEntityException($"no loco called '{loco}'");
            if (!s.Locos.Contains(loco)) {
                s.Locos.Add(loco);
                Announce(s, open: true);
            }
            return s.Snapshot();
        }
    }

    /// <summary>
    /// The session, no longer holding <paramref name="loco"/> (releasing one it does not hold changes nothing). When no other
    /// session holds it, the loco is stopped. Counts as a beat.
    /// </summary>
    /// <exception cref="NoSessionException">not an open session.</exception>
    public async Task<ThrottleSessionSnapshot> ReleaseAsync(string session, string loco, CancellationToken ct) {
        ThrottleSessionSnapshot after;
        bool stop;
        string name;
        lock (_gate) {
            var s = Find(session);
            name = s.Name;
            var removed = s.Locos.Remove(loco);
            stop = removed && !HeldElsewhere(loco, s);
            if (removed) Announce(s, open: true);
            after = s.Snapshot();
        }
        // Not the request's token: once the session has let go, nobody else will stop the loco, so an aborted request must not.
        if (stop) await StopAsync(loco, name, emergency: false).ConfigureAwait(false);
        return after;
    }

    /// <summary>Closes the session; the locos it held that no other session holds are stopped.</summary>
    /// <exception cref="NoSessionException">not an open session.</exception>
    public async Task EndAsync(string session, CancellationToken ct) {
        var (name, alone) = Close(session, ThrottleSessionChanged.Ended);
        foreach (var loco in alone) await StopAsync(loco, name, emergency: false).ConfigureAwait(false); // not ct: as ReleaseAsync
    }

    /// <summary>The session's name, for the cause of a command it sends to <paramref name="loco"/>. Counts as a beat.</summary>
    /// <exception cref="NoSessionException">not an open session.</exception>
    /// <exception cref="NotHeldException">the session does not hold the loco.</exception>
    public string Holding(string session, string loco) {
        lock (_gate) {
            var s = Find(session);
            return s.Locos.Contains(loco) ? s.Name : throw new NotHeldException(s.Name, loco);
        }
    }

    /// <summary>
    /// The store is replacing the service (a restart, or a switch when <paramref name="switching"/>): until <see cref="Resume"/>,
    /// stops wait rather than go to a service on its way out, and while switching no session opens or takes a loco.
    /// </summary>
    internal void Pause(bool switching) {
        lock (_gate) {
            _paused = true;
            _switching = switching;
        }
    }

    /// <summary>
    /// The store is done replacing the service. The stops that waited are sent on the service now running, for the locos it
    /// has that no open session holds; with <paramref name="dropWaiting"/> (a switch made: its e-stop covered every loco, and
    /// the ids were the old layout's) they are dropped.
    /// </summary>
    internal void Resume(bool dropWaiting) {
        List<(string Loco, string Name, bool Emergency)> due;
        lock (_gate) {
            _paused = false;
            _switching = false;
            due = dropWaiting ? [] : _waiting.Where(w => !_open.Values.Any(o => o.Locos.Contains(w.Loco))).ToList();
            _waiting.Clear();
        }
        if (due.Count == 0) return;
        var configured = _service().Config.Locos.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var (loco, name, emergency) in due.Where(d => configured.Contains(d.Loco))) _ = StopAsync(loco, name, emergency);
    }

    /// <summary>Closes every session with <paramref name="reason"/> and stops nothing: a switch e-stops every loco itself.</summary>
    internal void EndAll(string reason) {
        lock (_gate) {
            foreach (var s in _open.Values.ToList()) {
                _open.Remove(s.Id);
                Announce(s, open: false, reason: reason);
            }
        }
    }

    /// <summary>
    /// After a config change: each held loco follows <paramref name="identity"/> (a renamed loco is held by its new id, a
    /// removed one is released); with no map (a restart from disk), ids still configured are kept and the rest released.
    /// Nothing is stopped: edits never move hardware.
    /// </summary>
    internal void Follow(RailwayConfig next, IdentityMap? identity) {
        var configured = next.Locos.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
        lock (_gate) {
            foreach (var s in _open.Values) {
                var now = s.Locos
                    .Select(id => identity is null ? (configured.Contains(id) ? id : null) : identity.NewId(ConfigKind.Locos, id))
                    .OfType<string>().Distinct(StringComparer.Ordinal).ToList();
                if (now.SequenceEqual(s.Locos, StringComparer.Ordinal)) continue;
                s.Locos.Clear();
                s.Locos.AddRange(now);
                Announce(s, open: true);
            }
        }
    }

    public void Dispose() {
        lock (_gate) {
            if (_disposed) return;
            _disposed = true;
        }
        _timer.Dispose();
    }

    /// <summary>The timer's work: closes each session silent too long, then e-stops the locos nobody else holds.</summary>
    private void Check() {
        List<(string Loco, string Name)> stops = [];
        lock (_gate) {
            if (_disposed) return;
            var now = _time.GetUtcNow();
            foreach (var s in _open.Values.Where(s => now - s.LastBeat > Grace).ToList()) {
                _open.Remove(s.Id);
                Announce(s, open: false, reason: ThrottleSessionChanged.Lapsed);
                stops.AddRange(s.Locos.Where(l => !HeldElsewhere(l, s)).Select(l => (l, s.Name)));
            }
        }
        foreach (var (loco, name) in stops) {
            _logger.Warning("Throttle {Name} stopped answering: stopping loco {Loco}", name, loco);
            _ = StopAsync(loco, name, emergency: true);
        }
    }

    private (string Name, IReadOnlyList<string> Alone) Close(string session, string reason) {
        lock (_gate) {
            var s = Find(session);
            _open.Remove(s.Id);
            if (reason == ThrottleSessionChanged.Ended) Remember(s.Id);
            Announce(s, open: false, reason: reason);
            return (s.Name, s.Locos.Where(l => !HeldElsewhere(l, s)).ToList());
        }
    }

    // The sessions ended (not lapsed), newest last, so a throttle can be told it was ended: at most EndedKept, the oldest
    // forgotten first (a session that old answers as gone). Under the lock.
    private const int EndedKept = 1024;
    private readonly HashSet<string> _ended = new(StringComparer.Ordinal);
    private readonly Queue<string> _endedOrder = new();

    private void Remember(string ended) {
        if (!_ended.Add(ended)) return;
        _endedOrder.Enqueue(ended);
        if (_endedOrder.Count > EndedKept) _ended.Remove(_endedOrder.Dequeue());
    }

    /// <summary>The open session, its beat recorded. Under the lock.</summary>
    /// <exception cref="SessionEndedException">it was ended.</exception>
    /// <exception cref="NoSessionException">it is not open.</exception>
    private Session Find(string session) {
        if (!_open.TryGetValue(session, out var s)) throw _ended.Contains(session) ? new SessionEndedException(session) : new NoSessionException(session);
        s.LastBeat = _time.GetUtcNow();
        return s;
    }

    /// <summary>Whether a session other than <paramref name="except"/> holds the loco. Under the lock.</summary>
    private bool HeldElsewhere(string loco, Session except) => _open.Values.Any(o => !ReferenceEquals(o, except) && o.Locos.Contains(loco));

    /// <summary>Publishes the session's state, under the lock (see the remarks).</summary>
    private void Announce(Session s, bool open, string? reason = null) {
        try {
            _service().Announce(new ThrottleSessionChanged(s.Id, s.Name, s.Locos.ToList(), open) { Reason = reason });
        } catch (Exception ex) {
            // A service being replaced may refuse; the snapshot after the restart carries the sessions.
            _logger.Warning(ex, "Throttle {Name}: could not publish its change: {Reason}", s.Name, ex.Message);
        }
    }

    /// <summary>
    /// Stops the loco on the running service; a failure is logged, never thrown (the session is already gone). While the service
    /// is being replaced the stop waits for <see cref="Resume"/>, and so does one that failed because the replacing began.
    /// </summary>
    private async Task StopAsync(string loco, string name, bool emergency) {
        var cause = new EventCause(EventCause.Session, name);
        lock (_gate) {
            if (_paused) {
                _waiting.Add((loco, name, emergency));
                return;
            }
        }
        try {
            var service = _service();
            if (emergency) await service.EmergencyStopLocoAsync(loco, CancellationToken.None, cause).ConfigureAwait(false);
            else await service.StopLocoAsync(loco, CancellationToken.None, cause).ConfigureAwait(false);
        } catch (Exception ex) {
            lock (_gate) {
                if (_paused) {
                    _waiting.Add((loco, name, emergency));
                    return;
                }
            }
            _logger.Warning(ex, "Could not stop loco {Loco} after throttle {Name} let it go: {Reason}", loco, name, ex.Message);
        }
    }
}
