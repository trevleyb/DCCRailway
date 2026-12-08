using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service.Config;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Service.Signals;

/// <summary>
/// One light output per lamp (<c>head.Lamps</c>: lamp name → address), switched with <see cref="ILightService"/>.
/// Lamps are turned off before others are turned on. A <see cref="LampState.Flash"/> lamp starts lit and is toggled
/// every <c>FlashPeriodMs / 2</c> on the injected <see cref="TimeProvider"/> until the next <see cref="ApplyAsync"/>
/// or dispose. A toggle that fails (e.g. the connection is down) is logged and the flashing carries on.
/// </summary>
/// <remarks>
/// No lock is held while calling the connection. Concurrent applies to the same head are not ordered against each
/// other (<see cref="SignalMastController"/> serialises them per mast), but only the latest apply's flash loop ever runs.
/// </remarks>
public sealed class LampOutputsDriver : ISignalDriver {
    private readonly HeadConfig _head;
    private readonly IConnection _connection;
    private readonly TimeProvider _time;
    private readonly ILogger _logger;
    private readonly Dictionary<string, int> _lamps;
    private readonly TimeSpan _halfPeriod;
    private readonly Lock _gate = new();
    private long _generation;
    private CancellationTokenSource? _flashCts;
    private Task _flashTask = Task.CompletedTask;
    private bool _disposed;

    public LampOutputsDriver(HeadConfig head, IConnection connection, TimeProvider time, ILogger logger) {
        ArgumentNullException.ThrowIfNull(head);
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(logger);
        _head = head;
        _connection = connection;
        _time = time;
        _logger = logger;
        _lamps = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var (lamp, address) in head.Lamps ?? new Dictionary<string, int>()) _lamps.TryAdd(lamp, address);
        _halfPeriod = TimeSpan.FromMilliseconds(Math.Max(1, head.FlashPeriodMs / 2));
    }

    public async Task ApplyAsync(string aspect, HeadAppearance appearance, CancellationToken ct) {
        ArgumentNullException.ThrowIfNull(appearance);
        long generation;
        lock (_gate) {
            ObjectDisposedException.ThrowIf(_disposed, this);
            generation = ++_generation;
        }
        await StopFlashingAsync().ConfigureAwait(false);

        var lights = _connection.GetService<ILightService>();
        var states = _lamps.Select(l => (Address: l.Value, State: appearance.Lamps.GetValueOrDefault(l.Key, LampState.Off))).ToArray();
        foreach (var (address, _) in states.Where(s => s.State == LampState.Off)) {
            await lights.SetLightAsync(address, false, ct).ConfigureAwait(false);
        }
        foreach (var (address, _) in states.Where(s => s.State != LampState.Off)) {
            await lights.SetLightAsync(address, true, ct).ConfigureAwait(false);
        }

        var flashing = states.Where(s => s.State == LampState.Flash).Select(s => s.Address).ToArray();
        if (flashing.Length == 0) return;
        lock (_gate) {
            if (_disposed || generation != _generation) return; // superseded while switching lamps
            var cts = new CancellationTokenSource();
            _flashCts = cts;
            _flashTask = Task.Run(() => FlashAsync(lights, flashing, cts.Token), CancellationToken.None);
        }
    }

    public async ValueTask DisposeAsync() {
        lock (_gate) {
            if (_disposed) return;
            _disposed = true;
            _generation++;
        }
        await StopFlashingAsync().ConfigureAwait(false);
    }

    private async Task StopFlashingAsync() {
        CancellationTokenSource? cts;
        Task task;
        lock (_gate) {
            cts = _flashCts;
            task = _flashTask;
            _flashCts = null;
            _flashTask = Task.CompletedTask;
        }
        if (cts is null) return;
        await cts.CancelAsync().ConfigureAwait(false);
        await task.ConfigureAwait(false); // FlashAsync never throws
        cts.Dispose();
    }

    private async Task FlashAsync(ILightService lights, int[] addresses, CancellationToken ct) {
        var on = true;
        try {
            while (true) {
                await Task.Delay(_halfPeriod, _time, ct).ConfigureAwait(false);
                on = !on;
                foreach (var address in addresses) {
                    ct.ThrowIfCancellationRequested();
                    try {
                        await lights.SetLightAsync(address, on, ct).ConfigureAwait(false);
                    } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
                        throw;
                    } catch (ConnectionUnavailableException ex) {
                        _logger.Warning("Signal head {Head}: flash on {Connection}:{Address} skipped: {Reason}",
                            _head.Name, _connection.Name, address, ex.Message);
                    } catch (Exception ex) {
                        _logger.Warning(ex, "Signal head {Head}: flash on {Connection}:{Address} failed: {Reason}",
                            _head.Name, _connection.Name, address, ex.Message);
                    }
                }
            }
        } catch (OperationCanceledException) when (ct.IsCancellationRequested) {
            // next aspect or dispose
        } catch (Exception ex) {
            _logger.Error(ex, "Signal head {Head}: flashing stopped", _head.Name);
        }
    }
}
