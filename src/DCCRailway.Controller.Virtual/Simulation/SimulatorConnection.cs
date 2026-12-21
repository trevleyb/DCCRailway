using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Exceptions;
using DCCRailway.Controller.Connections.Services;
using ILogger = Serilog.ILogger;

namespace DCCRailway.Controller.Virtual.Simulation;

/// <summary>
/// A connection that behaves like command-station hardware without a layout: every command goes through the
/// connection's <see cref="CommandQueue"/> and the "hardware" reports the resulting state back as events.
/// </summary>
/// <remarks>
/// Options (<see cref="ConnectionConfig.Options"/>, keys case-insensitive):
/// <list type="bullet">
/// <item><c>throwDelayMs</c> (default 0): time a turnout takes to move before <see cref="TurnoutChanged"/> is reported.
/// The command completes once the queue item stores the new state; the report follows after the delay as its own
/// queue item (only if no newer command for that turnout arrived and the connection was not closed meanwhile).</item>
/// <item><c>momentumMsPerStep</c> (default 0 = instant): speed changes ramp one step per interval, reporting each step.
/// Ramps run off the queue (each step is its own short queue item) so other commands keep flowing; a newer speed
/// command or an emergency stop for the same loco supersedes a ramp in progress. A direction change takes effect
/// with the command; the ramp then moves the speed towards the new target.</item>
/// <item><c>randomSensors</c> (default none): <c>"cab:pin,cab:pin"</c>; every 2 s one of them is toggled at random.
/// Sensor number = (cab − 1) × 16 + (pin − 1).</item>
/// <item><c>programmingDelayMs</c> (default 0): time each CV takes to answer on the programming track or the main.</item>
/// </list>
/// The programming track starts with <see cref="DefaultDecoder"/> on it (see <see cref="ISimulatorControl.SetProgrammingDecoder"/>);
/// it is a track of its own, so programming does not change the power.
/// Sensor input injected through <see cref="ISimulatorControl.SetSensor"/> is applied immediately (it models the
/// layout, not a command); the random-sensor poller toggles through the queue like a hardware poll would. The layout
/// starts all clear: <see cref="GetSensor"/> reads <c>false</c> for a sensor never set.
/// </remarks>
public sealed partial class SimulatorConnection : ConnectionBase,
    IPowerService, IThrottleService, ITurnoutService, ILightService, ISignalService, ISensorService, ISimulatorControl {
    public const int MaxSpeed = 126;
    public const int MaxFunction = 28;
    public static readonly TimeSpan RandomSensorInterval = TimeSpan.FromSeconds(2);

    private readonly TimeProvider _time;
    private readonly TimeSpan _throwDelay;
    private readonly TimeSpan _momentumStep;
    private readonly int[] _randomSensors;
    private readonly Lock _sync = new();
    private readonly Dictionary<int, bool> _sensors = new();
    private readonly Dictionary<int, DCCTurnoutState> _turnouts = new();
    private readonly Dictionary<int, long> _turnoutSeq = new();
    private readonly Dictionary<int, bool> _lights = new();
    private readonly Dictionary<int, byte> _signals = new();
    private readonly Dictionary<int, LocoState> _locos = new();
    private bool _power;
    private long _nextTurnoutSeq;
    private CancellationTokenSource? _lifetime; // cancelled by CloseAsync: ends delayed reports and ramps tied to this open

    public SimulatorConnection(ConnectionConfig config, ILogger logger, TimeProvider? time = null) : base(config, logger, time) {
        _time = time ?? TimeProvider.System;
        _throwDelay = TimeSpan.FromMilliseconds(ReadNonNegativeInt(config, "throwDelayMs"));
        _momentumStep = TimeSpan.FromMilliseconds(ReadNonNegativeInt(config, "momentumMsPerStep"));
        _randomSensors = ParseRandomSensors(Option(config, "randomSensors"));
        _programmingDelay = TimeSpan.FromMilliseconds(ReadNonNegativeInt(config, "programmingDelayMs"));

        RegisterService<IPowerService>(this);
        RegisterService<IThrottleService>(this);
        RegisterService<ITurnoutService>(this);
        RegisterService<ILightService>(this);
        RegisterService<ISignalService>(this);
        RegisterService<ISensorService>(this);
        RegisterService<ISimulatorControl>(this);
        RegisterService<IProgrammingService>(this);

        if (_randomSensors.Length > 0) AddPoller("random sensors", RandomSensorInterval, ToggleRandomSensorAsync);
    }

    // ---- lifecycle ---------------------------------------------------------------------------

    protected override Task OpenAsync(CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        lock (_sync) {
            _lifetime?.Cancel();
            _lifetime = new CancellationTokenSource();
        }
        Logger.Information("Simulator {Connection} opened", Name);
        return Task.CompletedTask;
    }

    protected override Task CloseAsync(CancellationToken ct) {
        lock (_sync) {
            _lifetime?.Cancel();
            _lifetime = null;
            foreach (var loco in _locos.Values) loco.CancelRamp();
        }
        return Task.CompletedTask;
    }

    /// <summary>With <see cref="ConnectionConfig.StopOnDisconnect"/>, e-stops every loco this connection has run, as the
    /// NCE connection does.</summary>
    protected override async Task OnStoppingAsync(CancellationToken ct) {
        if (!Config.StopOnDisconnect) return;
        DCCAddress[] locos;
        lock (_sync) locos = _locos.Values.Select(l => l.Address).ToArray();
        foreach (var loco in locos) {
            try {
                await EmergencyStopAsync(loco, ct).ConfigureAwait(false);
            } catch (Exception ex) {
                Logger.Warning(ex, "Simulator {Connection}: stop-on-disconnect e-stop for loco {Loco} failed", Name, loco.Address);
            }
        }
    }

    // ---- power / accessories -----------------------------------------------------------------

    /// <summary>Last commanded track power state.</summary>
    public bool PowerOn {
        get {
            lock (_sync) return _power;
        }
    }

    public Task SetPowerAsync(bool on, CancellationToken ct = default) =>
        Queue.RunAsync($"power {(on ? "on" : "off")}", () => {
            lock (_sync) _power = on;
            Raise(new PowerChanged(Name, on));
        }, ct: ct);

    public Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        return Queue.RunAsync($"turnout {address} {state}", () => {
            long seq;
            CancellationToken lifetime;
            lock (_sync) {
                _turnouts[address] = state;
                seq = ++_nextTurnoutSeq;
                _turnoutSeq[address] = seq;
                lifetime = _lifetime?.Token ?? new CancellationToken(true);
            }
            if (_throwDelay <= TimeSpan.Zero) {
                Raise(new TurnoutChanged(Name, address, state));
                return;
            }
            // Runs synchronously until the delay is armed; independent of the caller's token.
            _ = ReportTurnoutLaterAsync(address, state, seq, lifetime);
        }, ct: ct);
    }

    private async Task ReportTurnoutLaterAsync(int address, DCCTurnoutState state, long seq, CancellationToken lifetime) {
        try {
            await Task.Delay(_throwDelay, _time, lifetime).ConfigureAwait(false);
            await Queue.RunAsync($"turnout {address} report {state}", () => {
                lock (_sync) {
                    if (lifetime.IsCancellationRequested) return;
                    if (!_turnoutSeq.TryGetValue(address, out var current) || current != seq) return; // superseded
                }
                Raise(new TurnoutChanged(Name, address, state));
            }, ct: lifetime).ConfigureAwait(false);
        } catch (OperationCanceledException) {
            // connection closed during the throw
        } catch (ConnectionUnavailableException) {
            // faulted / disconnected during the throw
        } catch (ObjectDisposedException) {
            // connection disposed during the throw
        } catch (Exception ex) {
            Logger.Warning(ex, "Simulator {Connection}: delayed report for turnout {Address} failed", Name, address);
        }
    }

    public Task SetLightAsync(int address, bool on, CancellationToken ct = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        return Queue.RunAsync($"light {address} {(on ? "on" : "off")}", () => {
            lock (_sync) _lights[address] = on;
            Raise(new LightChanged(Name, address, on));
        }, ct: ct);
    }

    public Task SetAspectAsync(int address, byte aspect, CancellationToken ct = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        if (aspect is > 15 and not 30 and not 31) {
            throw new ArgumentOutOfRangeException(nameof(aspect), aspect, "Aspect must be 0..15, 30 or 31.");
        }
        return Queue.RunAsync($"signal {address} aspect {aspect}", () => {
            lock (_sync) _signals[address] = aspect;
            Raise(new SignalAspectSent(Name, address, aspect));
        }, ct: ct);
    }

    // ---- throttle ----------------------------------------------------------------------------

    public Task SetSpeedAsync(DCCAddress loco, int speed, DCCDirection direction, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(speed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speed, MaxSpeed);
        return Queue.RunAsync($"loco {loco.Address} speed {speed} {direction}", () => {
            LocoStateChanged? report = null;
            CancellationTokenSource? ramp = null;
            lock (_sync) {
                var state = Loco(loco);
                state.CancelRamp();
                state.Direction = direction;
                if (_momentumStep <= TimeSpan.Zero || state.Speed == speed) {
                    state.Speed = speed;
                    report = Report(loco, state);
                } else {
                    ramp = state.Ramp = new CancellationTokenSource();
                }
            }
            if (report is not null) Raise(report);
            // Runs synchronously until its first step delay is armed, then continues off the queue.
            if (ramp is not null) _ = RampAsync(loco, speed, ramp);
        }, ct: ct);
    }

    public Task SetFunctionAsync(DCCAddress loco, int function, bool on, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(function);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(function, MaxFunction);
        return Queue.RunAsync($"loco {loco.Address} F{function} {(on ? "on" : "off")}", () => {
            LocoStateChanged report;
            lock (_sync) {
                var state = Loco(loco);
                state.Functions[function] = on;
                report = Report(loco, state);
            }
            Raise(report);
        }, ct: ct);
    }

    public Task EmergencyStopAsync(DCCAddress loco, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        return Queue.RunAsync($"loco {loco.Address} emergency stop", () => {
            LocoStateChanged report;
            lock (_sync) {
                var state = Loco(loco);
                state.CancelRamp();
                state.Speed = 0;
                report = Report(loco, state);
            }
            Raise(report);
        }, priority: true, ct: ct);
    }

    private async Task RampAsync(DCCAddress loco, int target, CancellationTokenSource ramp) {
        var ct = ramp.Token;
        try {
            var done = false;
            while (!done) {
                await Task.Delay(_momentumStep, _time, ct).ConfigureAwait(false);
                done = await Queue.RunAsync($"loco {loco.Address} momentum step", () => {
                    LocoStateChanged report;
                    bool finished;
                    lock (_sync) {
                        var state = Loco(loco);
                        if (!ReferenceEquals(state.Ramp, ramp)) return true; // superseded
                        state.Speed += Math.Sign(target - state.Speed);
                        finished = state.Speed == target;
                        if (finished) state.Ramp = null;
                        report = Report(loco, state);
                    }
                    Raise(report);
                    return finished;
                }, ct: ct).ConfigureAwait(false);
            }
        } catch (OperationCanceledException) {
            // superseded, emergency-stopped or closed
        } catch (ConnectionUnavailableException) {
            // faulted / disconnected mid-ramp
        } catch (ObjectDisposedException) {
            // connection disposed mid-ramp
        } catch (Exception ex) {
            Logger.Warning(ex, "Simulator {Connection}: momentum ramp for loco {Loco} failed", Name, loco.Address);
        }
    }

    // ---- sensors -----------------------------------------------------------------------------

    /// <summary>Only sensors that have been set (by <see cref="SetSensor"/> or the random poller); every other sensor is clear.</summary>
    public IReadOnlyDictionary<int, bool> Sensors {
        get {
            lock (_sync) return new Dictionary<int, bool>(_sensors);
        }
    }

    /// <summary>A simulated layout starts all clear: a sensor never set reads <c>false</c>, never null.</summary>
    public bool? GetSensor(int number) {
        lock (_sync) return _sensors.GetValueOrDefault(number);
    }

    /// <summary>Sets a sensor; raises <see cref="SensorChanged"/> only when it changes (a never-set sensor counts as clear).</summary>
    public void SetSensor(int number, bool active) {
        ArgumentOutOfRangeException.ThrowIfNegative(number);
        lock (_sync) {
            var current = _sensors.GetValueOrDefault(number);
            _sensors[number] = active;
            if (current == active) return;
        }
        Raise(new SensorChanged(Name, number, active));
    }

    public void InjectFault(string reason) {
        ArgumentException.ThrowIfNullOrWhiteSpace(reason);
        ReportFault(new IOException(reason));
    }

    private Task ToggleRandomSensorAsync(CancellationToken ct) {
        var number = _randomSensors[Random.Shared.Next(_randomSensors.Length)];
        return Queue.RunAsync($"sensor {number} toggle", () => SetSensor(number, GetSensor(number) != true), ct: ct);
    }

    // ---- helpers -----------------------------------------------------------------------------

    // Caller holds _sync.
    private LocoState Loco(DCCAddress loco) {
        if (!_locos.TryGetValue(loco.Address, out var state)) _locos[loco.Address] = state = new LocoState(loco);
        return state;
    }

    // Caller holds _sync.
    private LocoStateChanged Report(DCCAddress loco, LocoState state) {
        var functions = new Dictionary<int, bool>(MaxFunction + 1);
        for (var f = 0; f <= MaxFunction; f++) functions[f] = state.Functions[f];
        return new LocoStateChanged(Name, loco, state.Speed, state.Direction, functions, LocoStateSource.Reported);
    }

    private static string? Option(ConnectionConfig config, string key) =>
        config.Options.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    private static int ReadNonNegativeInt(ConnectionConfig config, string key) {
        var raw = Option(config, key);
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 0) {
            throw new ArgumentException($"Simulator option '{key}' must be a non-negative integer (got '{raw}').", nameof(config));
        }
        return value;
    }

    /// <summary>Parses <c>"cab:pin,cab:pin"</c> into sensor numbers (cab ≥ 1, pin 1..16).</summary>
    public static int[] ParseRandomSensors(string? spec) {
        if (string.IsNullOrWhiteSpace(spec)) return [];
        var numbers = new List<int>();
        foreach (var entry in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            var parts = entry.Split(':', StringSplitOptions.TrimEntries);
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var cab)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var pin)
                || cab < 1 || pin is < 1 or > 16) {
                throw new ArgumentException($"Simulator option 'randomSensors' entry '{entry}' must be 'cab:pin' (cab ≥ 1, pin 1..16).", nameof(spec));
            }
            var number = (cab - 1) * 16 + (pin - 1);
            if (!numbers.Contains(number)) numbers.Add(number);
        }
        return numbers.ToArray();
    }

    private sealed class LocoState(DCCAddress address) {
        public DCCAddress Address { get; } = address;
        public int Speed;
        public DCCDirection Direction = DCCDirection.Forward;
        public readonly bool[] Functions = new bool[MaxFunction + 1];
        public CancellationTokenSource? Ramp;

        public void CancelRamp() {
            Ramp?.Cancel();
            Ramp = null;
        }
    }
}
