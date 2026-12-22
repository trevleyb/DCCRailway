using System.Collections.Concurrent;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Controller.Connections.Services;

namespace DCCRailway.Service.Programming;

/// <summary>
/// Decoder programming through the service: chooses the connection, checks the request, and refuses what would be unsafe
/// before anything is sent. One session at a time per programming track (a second is refused, not queued); never while a
/// train on that connection moves (on a PowerCab the programming track is the main with its power cut); on the main only
/// with the power on. Each CV's result is published as <see cref="CvProgress"/>.
/// </summary>
public sealed class ProgrammingDesk {
    public const int MinCv = 1, MaxCv = 1024, MaxCvsPerRequest = 256;

    private readonly RailwayService _service;
    private readonly ConcurrentDictionary<string, SemaphoreSlim> _tracks = new(StringComparer.OrdinalIgnoreCase);

    internal ProgrammingDesk(RailwayService service) => _service = service;

    /// <summary>
    /// The connection a programming-track request uses: <paramref name="requested"/>, else the default throttle connection if it
    /// can program, else the only connection that can.
    /// </summary>
    /// <exception cref="UnknownEntityException">no such connection, or none can program.</exception>
    /// <exception cref="ServiceNotSupportedException">the connection asked for cannot program.</exception>
    /// <exception cref="FormatException">none asked for and more than one can program.</exception>
    /// <remarks>
    /// Always the connection's name in the config: a running connection keeps the name it was started with (<see cref="IConnection.Name"/>)
    /// through a rename, while the state, the gates and the events go by the config's.
    /// </remarks>
    public string ConnectionFor(string? requested) {
        if (requested is not null) {
            var conn = _service.ConnectionNamed(requested);
            var id = _service.ConnectionId(requested);
            if (!CanProgram(conn)) throw new ServiceNotSupportedException(id, nameof(IProgrammingService));
            return id;
        }
        if (_service.DefaultThrottleConnection is { } fallback && _service.Connections.TryGetValue(fallback, out var preferred) && CanProgram(preferred)) {
            return _service.ConnectionId(fallback);
        }
        var able = _service.Connections.Where(c => CanProgram(c.Value)).Select(c => c.Key).ToList();
        return able.Count switch {
            1 => able[0],
            0 => throw new UnknownEntityException("no connection can program decoders"),
            _ => throw new FormatException("choose a connection: more than one can program")
        };
    }

    /// <summary>Whether a programming-track session is running on <paramref name="connection"/> (trains there must not start).</summary>
    public bool TrackInUse(string connection) => _tracks.TryGetValue(connection, out var gate) && gate.CurrentCount == 0;

    public Task<(string Connection, IReadOnlyList<CvResult> Results)> ReadAsync(string? connection, IReadOnlyList<int> cvs, CancellationToken ct,
                                                                               EventCause? cause = null) {
        ArgumentNullException.ThrowIfNull(cvs);
        CheckCount(cvs.Count);
        foreach (var cv in cvs) CheckCv(cv);
        return OnProgrammingTrackAsync(connection, write: false, cvs.Count, cause,
            (service, progress) => service.ReadCvsAsync(cvs, progress, ct));
    }

    public Task<(string Connection, IReadOnlyList<CvResult> Results)> WriteAsync(string? connection, IReadOnlyList<CvValue> writes, CancellationToken ct,
                                                                                EventCause? cause = null) {
        CheckWrites(writes);
        return OnProgrammingTrackAsync(connection, write: true, writes.Count, cause,
            (service, progress) => service.WriteCvsAsync(writes, progress, ct));
    }

    /// <summary>Ops-mode writes to a configured loco (id or address, as <c>SetLocoSpeedAsync</c> takes) on its own connection.</summary>
    public async Task<(string Loco, IReadOnlyList<CvResult> Results)> WriteOnMainAsync(string locoIdOrAddress, IReadOnlyList<CvValue> writes,
                                                                                      CancellationToken ct, EventCause? cause = null) {
        ArgumentNullException.ThrowIfNull(locoIdOrAddress);
        CheckWrites(writes);
        var (loco, address) = _service.LocoNamed(locoIdOrAddress);
        var conn = _service.ConnectionNamed(loco);
        var name = _service.ConnectionId(loco);
        if (!conn.TryGetService<IProgrammingService>(out var service)) throw new ServiceNotSupportedException(name, nameof(IProgrammingService));
        if (_service.State.Power(name) is null) {
            throw new ProgrammingRefusedException(
                $"the power of '{name}' is not known since the server started (the command station cannot be asked): turn it on in the app first, then program on the main");
        }
        if (_service.State.Power(name) != true) {
            throw new ProgrammingRefusedException($"turn the power on for '{name}' first: programming on the main needs it");
        }
        var results = await service.WriteCvsOnMainAsync(address, writes, Reporter(name, CvProgress.Main, write: true, writes.Count, cause), ct)
                                   .ConfigureAwait(false);
        return (locoIdOrAddress, results);
    }

    private async Task<(string Connection, IReadOnlyList<CvResult> Results)> OnProgrammingTrackAsync(
        string? requested, bool write, int total, EventCause? cause,
        Func<IProgrammingService, IProgress<CvResult>, Task<IReadOnlyList<CvResult>>> run) {
        var name = ConnectionFor(requested);
        var conn = _service.ConnectionNamed(name);
        var service = conn.GetService<IProgrammingService>();
        if (_service.State.AnyMoving(name)) {
            throw new ProgrammingRefusedException($"stop the trains on '{name}' first: programming on the programming track can cut the layout's power");
        }
        var gate = _tracks.GetOrAdd(name, _ => new SemaphoreSlim(1, 1));
        if (!gate.Wait(0)) throw new ProgrammingRefusedException($"the programming track on '{name}' is in use: wait for it to finish");
        try {
            var results = await run(service, Reporter(name, CvProgress.Programming, write, total, cause)).ConfigureAwait(false);
            return (name, results);
        } finally {
            gate.Release();
        }
    }

    private IProgress<CvResult> Reporter(string connection, string track, bool write, int total, EventCause? cause) =>
        new Publisher(this, connection, track, write, total, cause);

    private static bool CanProgram(IConnection conn) => conn.Services.Contains(typeof(IProgrammingService));

    private static void CheckCount(int count) {
        if (count is < 1 or > MaxCvsPerRequest) throw new FormatException($"list 1 to {MaxCvsPerRequest} CVs, got {count}");
    }

    private static void CheckCv(int cv) {
        if (cv is < MinCv or > MaxCv) throw new ArgumentOutOfRangeException(nameof(cv), cv, $"a CV is {MinCv} to {MaxCv}, got {cv}");
    }

    private static void CheckWrites(IReadOnlyList<CvValue> writes) {
        ArgumentNullException.ThrowIfNull(writes);
        CheckCount(writes.Count);
        var seen = new HashSet<int>();
        foreach (var w in writes) {
            ArgumentNullException.ThrowIfNull(w, nameof(writes));
            CheckCv(w.Cv);
            if (!seen.Add(w.Cv)) throw new FormatException($"CV {w.Cv} is listed twice");
        }
    }

    /// <summary>Publishes each result as it comes, on the connection's thread (so in order).</summary>
    private sealed class Publisher(ProgrammingDesk desk, string connection, string track, bool write, int total, EventCause? cause) : IProgress<CvResult> {
        private int _done;

        public void Report(CvResult value) {
            var done = Interlocked.Increment(ref _done);
            desk._service.PublishEvent(new CvProgress(connection, track, write, value.Cv, value.Value, value.Error, done, total) { Cause = cause });
        }
    }
}
