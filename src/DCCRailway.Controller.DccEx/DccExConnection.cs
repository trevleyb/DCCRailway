using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Links;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Programming;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.DccEx.Api;
using Serilog;

namespace DCCRailway.Controller.DccEx;

/// <summary>
/// A DCC-EX command station, over USB serial or the network, in its native protocol.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Opening asks the station's status (<c>&lt;s&gt;</c>) until it answers: an Arduino restarts when its USB port opens and
/// takes a few seconds to answer. Then it asks every sensor's state (<c>&lt;Q&gt;</c>).</item>
/// <item>Power is <c>&lt;1&gt;</c>/<c>&lt;0&gt;</c>; the station reports it (<c>&lt;p1&gt;</c>), whoever changed it.</item>
/// <item>A loco is its cab number: DCC-EX takes 1 to 127 as a short address and more as long, so a long address under 128
/// cannot be driven.</item>
/// <item>Turnouts and lights are accessories by linear address (<c>&lt;a 12 1&gt;</c>, thrown or on); signals extended
/// accessories (<c>&lt;A 301 2&gt;</c>). None of them answer, so the state is reported as sent.</item>
/// <item>Sensors are DCC-EX's sensor ids: <c>&lt;Q 5&gt;</c> active, <c>&lt;q 5&gt;</c> not.</item>
/// <item>Programming-track reads and writes answer <c>&lt;v cv value&gt;</c> or <c>&lt;r cv value&gt;</c>, −1 for no answer.</item>
/// </list>
/// </remarks>
public sealed class DccExConnection : StreamConnection<DccExMessage>,
    IPowerService, IThrottleService, ITurnoutService, ILightService, ISignalService, ISensorService, IProgrammingService {
    /// <summary>How long a programming-track read or write may take: a decoder is slow to answer there.</summary>
    public static readonly TimeSpan ProgrammingWait = TimeSpan.FromSeconds(10);

    /// <summary>How long the station has to start answering after the link opens (an Arduino restarts then).</summary>
    public static readonly TimeSpan StartWait = TimeSpan.FromSeconds(8);

    private readonly Lock _sync = new();
    private readonly Dictionary<int, bool> _sensors = new();
    private readonly SemaphoreSlim _programming = new(1, 1);
    private bool? _power;
    private string? _version;

    public DccExConnection(ConnectionConfig config, ILogger logger, Func<CancellationToken, Task<Stream>> open, TimeSpan answerTime, TimeProvider? time = null)
        : base(config, logger, open, new DccExFramer(), answerTime, time) {
        RegisterService<IPowerService>(this);
        RegisterService<IThrottleService>(this);
        RegisterService<ITurnoutService>(this);
        RegisterService<ILightService>(this);
        RegisterService<ISignalService>(this);
        RegisterService<ISensorService>(this);
        RegisterService<IProgrammingService>(this);
    }

    protected override string Station => "the DCC-EX";

    /// <summary>The power the station last reported; null before it has said.</summary>
    public bool? Power { get { lock (_sync) return _power; } }

    protected override async Task OnOpenedAsync(CancellationToken ct) {
        var until = Time.GetUtcNow() + StartWait;
        while (true) {
            try {
                var reply = await RequestAsync(DccExCommands.Status, IsVersion, "its status", ct, TimeSpan.FromSeconds(1)).ConfigureAwait(false);
                lock (_sync) _version = reply.Text.Trim();
                break;
            } catch (PluginRefusedException) when (Time.GetUtcNow() < until) {
                // still starting: ask again
            }
        }
        Raise(new ConnectionVersionRead(Name, VersionText()));
        await SendAsync(DccExCommands.Sensors, ct).ConfigureAwait(false);
    }

    protected override async Task OnStoppingAsync(CancellationToken ct) {
        if (Config.StopOnDisconnect) await SendAsync(DccExCommands.Of("!"), ct).ConfigureAwait(false);
    }

    public override async Task<string> VersionAsync(CancellationToken ct = default) {
        var reply = await RequestAsync(DccExCommands.Status, IsVersion, "its status", ct).ConfigureAwait(false);
        lock (_sync) _version = reply.Text.Trim();
        return VersionText();
    }

    private string VersionText() {
        lock (_sync) {
            // "DCC-EX V-5.4.0 / MEGA / STANDARD_MOTOR_SHIELD / 7" → "DCC-EX V-5.4.0 on a MEGA"
            var parts = (_version ?? "DCC-EX").Split('/', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
            return parts.Length > 1 ? $"{parts[0]} on a {parts[1]}" : parts[0];
        }
    }

    private static bool IsVersion(DccExMessage m) => m.Opcode == 'i' && m.Text.StartsWith("DCC", StringComparison.OrdinalIgnoreCase);

    protected override void OnMessage(DccExMessage message) {
        switch (message.Opcode) {
            case 'p' when message.Number(0) is { } on and (0 or 1):
                bool changed;
                lock (_sync) {
                    changed = _power != (on == 1);
                    _power = on == 1;
                }
                if (changed) Raise(new PowerChanged(Name, on == 1));
                break;
            case 'Q' or 'q' when message.Words.Count == 1 && message.Number(0) is { } id:
                SetSensor(id, message.Opcode == 'Q');
                break;
        }
    }

    private void SetSensor(int id, bool active) {
        lock (_sync) {
            if (_sensors.TryGetValue(id, out var was) && was == active) return;
            _sensors[id] = active;
        }
        Raise(new SensorChanged(Name, id, active));
    }

    // ---- services ----------------------------------------------------------------------------

    public Task SetPowerAsync(bool on, CancellationToken ct = default) => SendAsync(DccExCommands.Power(on), ct);

    public Task SetSpeedAsync(DCCAddress loco, int speed, DCCDirection direction, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(speed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speed, 126);
        return SendAsync(DccExCommands.Throttle(loco.Address, speed, direction != DCCDirection.Reverse), ct);
    }

    public Task SetFunctionAsync(DCCAddress loco, int function, bool on, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(function);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(function, 68);
        return SendAsync(DccExCommands.Function(loco.Address, function, on), ct);
    }

    public Task EmergencyStopAsync(DCCAddress loco, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        return SendAsync(DccExCommands.Throttle(loco.Address, -1, true), ct);
    }

    public async Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default) {
        CheckAccessory(address);
        await SendAsync(DccExCommands.Accessory(address, state == DCCTurnoutState.Thrown), ct).ConfigureAwait(false);
        Raise(new TurnoutChanged(Name, address, state));
    }

    public async Task SetLightAsync(int address, bool on, CancellationToken ct = default) {
        CheckAccessory(address);
        await SendAsync(DccExCommands.Accessory(address, on), ct).ConfigureAwait(false);
        Raise(new LightChanged(Name, address, on));
    }

    public async Task SetAspectAsync(int address, byte aspect, CancellationToken ct = default) {
        CheckAccessory(address);
        if (aspect is > 15 and not 30 and not 31) throw new ArgumentOutOfRangeException(nameof(aspect), aspect, "Aspect must be 0..15, 30 or 31.");
        await SendAsync(DccExCommands.Aspect(address, aspect), ct).ConfigureAwait(false);
        Raise(new SignalAspectSent(Name, address, aspect));
    }

    private static void CheckAccessory(int address) {
        if (address is < 1 or > 2044) throw new ArgumentOutOfRangeException(nameof(address), address, "An accessory address is 1 to 2044.");
    }

    public IReadOnlyDictionary<int, bool> Sensors { get { lock (_sync) return new Dictionary<int, bool>(_sensors); } }

    public bool? GetSensor(int number) { lock (_sync) return _sensors.TryGetValue(number, out var on) ? on : null; }

    // ---- programming -------------------------------------------------------------------------

    public Task<IReadOnlyList<CvResult>> ReadCvsAsync(IReadOnlyList<int> cvs, IProgress<CvResult>? progress, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(cvs);
        return EachAsync(cvs, cv => Programmed(cv, null, DccExCommands.ReadCv(cv), ct), progress, ct);
    }

    public Task<IReadOnlyList<CvResult>> WriteCvsAsync(IReadOnlyList<CvValue> writes, IProgress<CvResult>? progress, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(writes);
        return EachAsync(writes, w => Programmed(w.Cv, w.Value, DccExCommands.WriteCv(w.Cv, w.Value), ct), progress, ct);
    }

    public Task<IReadOnlyList<CvResult>> WriteCvsOnMainAsync(DCCAddress loco, IReadOnlyList<CvValue> writes, IProgress<CvResult>? progress,
                                                             CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentNullException.ThrowIfNull(writes);
        return EachAsync(writes, async w => {
            await SendAsync(DccExCommands.WriteCvOnMain(loco.Address, w.Cv, w.Value), ct).ConfigureAwait(false);
            return new CvResult(w.Cv, w.Value, null);
        }, progress, ct);
    }

    private async Task<CvResult> Programmed(int cv, byte? written, byte[] command, CancellationToken ct) {
        if (cv is < 1 or > 1024) return new CvResult(cv, null, "a CV is 1 to 1024");
        DccExMessage reply;
        try {
            reply = await RequestAsync(command, m => m.Opcode is 'v' or 'r' && m.Words.Count >= 2 && m.Number(0) == cv,
                $"CV {cv}", ct, ProgrammingWait).ConfigureAwait(false);
        } catch (PluginRefusedException ex) {
            return new CvResult(cv, null, ex.Message);
        }
        var value = reply.Number(reply.Words.Count - 1);
        if (value is null or < 0 or > 255) return new CvResult(cv, null, written is null ? "the decoder did not answer" : "the decoder did not confirm the write");
        return new CvResult(cv, (byte)value, null);
    }

    private async Task<IReadOnlyList<CvResult>> EachAsync<T>(IReadOnlyList<T> items, Func<T, Task<CvResult>> one, IProgress<CvResult>? progress, CancellationToken ct) {
        await _programming.WaitAsync(ct).ConfigureAwait(false);
        try {
            var results = new List<CvResult>(items.Count);
            foreach (var item in items) {
                ct.ThrowIfCancellationRequested();
                var result = await one(item).ConfigureAwait(false);
                results.Add(result);
                progress?.Report(result);
            }
            return results;
        } finally {
            _programming.Release();
        }
    }
}
