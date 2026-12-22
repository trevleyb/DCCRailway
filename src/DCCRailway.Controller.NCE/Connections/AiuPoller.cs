using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Exceptions;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Controller.NCE.Connections;

/// <summary>
/// Polls one NCE AIU (sensor cab) and reports pin changes as <see cref="SensorChanged"/>.
/// Sensor number = (cab − 1) × 16 + (pin − 1).
/// </summary>
/// <remarks>
/// One read per <see cref="PollAsync"/>. The first good read raises an event for all 14 pins (active and inactive), so every sensor becomes known;
/// later reads raise only for pins that changed. A bad reply (short/invalid data, a command-station error reply,
/// or a timeout) raises nothing, logs one warning per run of bad reads, leaves the recorded state untouched, and makes the
/// next read wait <see cref="QuietAfterBadReply"/> (an AIU that is not there must not hold up the connection's queue).
/// Any other exception (e.g. the adapter is gone, the connection is unavailable) propagates to the caller.
/// <see cref="Reset"/> (on connection loss) forgets the last reading: <see cref="Snapshot"/> is empty again and the next
/// good read raises all 14 pins; a read that was in flight when it was called is discarded.
/// </remarks>
public sealed class AiuPoller {
    public const int Pins = 14;

    /// <summary>After a bad reply the AIU is read again only after this long, so one that never answers can't hold up the queue.</summary>
    public static readonly TimeSpan QuietAfterBadReply = TimeSpan.FromSeconds(5);

    private readonly TimeProvider _time;
    private DateTimeOffset? _quietUntil;

    private readonly Func<CancellationToken, Task<byte[]>> _read;
    private readonly Action<RailwayEvent> _raise;
    private readonly string _connection;
    private readonly ILogger _logger;
    private readonly Lock _sync = new();
    private bool[]? _last;
    private bool _warned;
    private long _generation; // bumped by Reset, so a read in flight across it is discarded

    public AiuPoller(int cab, Func<CancellationToken, Task<byte[]>> read, Action<RailwayEvent> raise, string connection, ILogger logger,
                     TimeProvider? time = null) {
        ArgumentOutOfRangeException.ThrowIfLessThan(cab, 1);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(raise);
        ArgumentNullException.ThrowIfNull(logger);
        Cab = cab;
        _read = read;
        _raise = raise;
        _connection = connection;
        _logger = logger;
        _time = time ?? TimeProvider.System;
    }

    public int Cab { get; }

    public int SensorNumber(int pin) => (Cab - 1) * 16 + (pin - 1);

    /// <summary>Last good reading as sensor number → active; empty until the first good read.</summary>
    public IReadOnlyDictionary<int, bool> Snapshot() {
        lock (_sync) {
            var result = new Dictionary<int, bool>(Pins);
            if (_last is null) return result;
            for (var i = 0; i < Pins; i++) result[SensorNumber(i + 1)] = _last[i];
            return result;
        }
    }

    /// <summary>Forgets the last reading (the connection was lost: it may be stale).</summary>
    public void Reset() {
        lock (_sync) {
            _last = null;
            _warned = false;
            _quietUntil = null;
            _generation++;
        }
    }

    public async Task PollAsync(CancellationToken ct) {
        long generation;
        lock (_sync) {
            if (_quietUntil is { } until && _time.GetUtcNow() < until) return; // it did not answer: wait before asking again
            generation = _generation;
        }
        bool[] pins;
        try {
            var reply = await _read(ct).ConfigureAwait(false);
            pins = AiuDecoder.Decode(reply);
        } catch (Exception ex) when (IsBadReply(ex)) {
            bool warn;
            lock (_sync) {
                warn = !_warned;
                _warned = true;
                _quietUntil = _time.GetUtcNow() + QuietAfterBadReply;
            }
            if (warn) {
                _logger.Warning("AIU cab {Cab} on {Connection}: bad reply ({Reason}); ignoring until the next good read",
                    Cab, _connection, ex.Message);
            }
            return;
        }

        var changes = new List<SensorChanged>();
        var allOnAtFirst = false;
        lock (_sync) {
            if (_generation != generation) return; // reset while reading: from before the loss
            allOnAtFirst = _last is null && Array.TrueForAll(pins, on => on);
            _warned = false;
            _quietUntil = null;
            for (var i = 0; i < Pins; i++) {
                var changed = _last is null || _last[i] != pins[i];
                if (changed) changes.Add(new SensorChanged(_connection, SensorNumber(i + 1), pins[i]));
            }
            _last = pins;
        }
        if (allOnAtFirst) {
            // What a reply of all zeros looks like: inputs are active-low, so a cab number with no AIU behind it can read so.
            _logger.Warning("AIU cab {Cab} on {Connection}: all 14 inputs read on; if nothing is wired to them, there may be no AIU at cab {Cab} (Find devices on the cab bus lists the cab numbers that answer)",
                Cab, _connection, Cab);
        }
        foreach (var change in changes) _raise(change);
    }

    private static bool IsBadReply(Exception ex) =>
        ex is ArgumentException or TimeoutException or NceCommandException or ExpectedDataException;
}
