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
/// or a timeout) raises nothing, logs one warning per run of bad reads, and leaves the recorded state untouched.
/// Any other exception (e.g. the adapter is gone, the connection is unavailable) propagates to the caller.
/// <see cref="Reset"/> (on connection loss) forgets the last reading: <see cref="Snapshot"/> is empty again and the next
/// good read raises all 14 pins; a read that was in flight when it was called is discarded.
/// </remarks>
public sealed class AiuPoller {
    public const int Pins = 14;

    private readonly Func<CancellationToken, Task<byte[]>> _read;
    private readonly Action<RailwayEvent> _raise;
    private readonly string _connection;
    private readonly ILogger _logger;
    private readonly Lock _sync = new();
    private bool[]? _last;
    private bool _warned;
    private long _generation; // bumped by Reset, so a read in flight across it is discarded

    public AiuPoller(int cab, Func<CancellationToken, Task<byte[]>> read, Action<RailwayEvent> raise, string connection, ILogger logger) {
        ArgumentOutOfRangeException.ThrowIfLessThan(cab, 1);
        ArgumentNullException.ThrowIfNull(read);
        ArgumentNullException.ThrowIfNull(raise);
        ArgumentNullException.ThrowIfNull(logger);
        Cab = cab;
        _read = read;
        _raise = raise;
        _connection = connection;
        _logger = logger;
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
            _generation++;
        }
    }

    public async Task PollAsync(CancellationToken ct) {
        long generation;
        lock (_sync) generation = _generation;
        bool[] pins;
        try {
            var reply = await _read(ct).ConfigureAwait(false);
            pins = AiuDecoder.Decode(reply);
        } catch (Exception ex) when (IsBadReply(ex)) {
            bool warn;
            lock (_sync) {
                warn = !_warned;
                _warned = true;
            }
            if (warn) {
                _logger.Warning("AIU cab {Cab} on {Connection}: bad reply ({Reason}); ignoring until the next good read",
                    Cab, _connection, ex.Message);
            }
            return;
        }

        var changes = new List<SensorChanged>();
        lock (_sync) {
            if (_generation != generation) return; // reset while reading: from before the loss
            _warned = false;
            for (var i = 0; i < Pins; i++) {
                var changed = _last is null || _last[i] != pins[i];
                if (changed) changes.Add(new SensorChanged(_connection, SensorNumber(i + 1), pins[i]));
            }
            _last = pins;
        }
        foreach (var change in changes) _raise(change);
    }

    private static bool IsBadReply(Exception ex) =>
        ex is ArgumentException or TimeoutException or NceCommandException or ExpectedDataException;
}
