using System.Buffers.Binary;
using System.Globalization;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Links;
using DCCRailway.Controller.Connections.Services;
using Serilog;

namespace DCCRailway.Controller.Marklin;

/// <summary>
/// A Märklin Central Station 2 or 3 on the network, through its CAN-over-TCP port.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Opening pings the bus; the Central Station's answer gives its software version. The track's power is known from the
/// first go or stop anyone sends (the station repeats each as a response).</item>
/// <item>Locos are DCC (UID 0xC000 + address), their speed 0 to 1000. Turning one round stops it on the station, so the
/// direction is sent only when it changes, before the speed.</item>
/// <item>Turnouts and lights are accessories, DCC or Motorola as set: switched with current, then without a moment later.
/// The CAN protocol here sends no signal aspects.</item>
/// <item>Sensors are S88 contacts as the station reports them: its own bus numbered from 1, a Link S88's as device × 1000 +
/// contact.</item>
/// </list>
/// </remarks>
public sealed class MarklinConnection : StreamConnection<MarklinFrame>,
    IPowerService, IThrottleService, ITurnoutService, ILightService, ISensorService {
    public static readonly TimeSpan SwitchPulse = TimeSpan.FromMilliseconds(200);

    private readonly bool _motorola;
    private readonly Lock _sync = new();
    private readonly Dictionary<int, bool> _sensors = new();
    private readonly Dictionary<uint, bool> _forward = new();
    private bool? _power;

    public MarklinConnection(ConnectionConfig config, ILogger logger, Func<CancellationToken, Task<Stream>> open, bool motorolaAccessories, TimeSpan answerTime,
                             TimeProvider? time = null)
        : base(config, logger, open, new MarklinFramer(), answerTime, time) {
        _motorola = motorolaAccessories;
        RegisterService<IPowerService>(this);
        RegisterService<IThrottleService>(this);
        RegisterService<ITurnoutService>(this);
        RegisterService<ILightService>(this);
        RegisterService<ISensorService>(this);
    }

    protected override string Station => "the Central Station";

    public bool? Power { get { lock (_sync) return _power; } }

    private Task SendAsync(MarklinFrame frame, CancellationToken ct) => SendAsync(frame.Bytes, ct);

    protected override async Task OnOpenedAsync(CancellationToken ct) {
        lock (_sync) _forward.Clear();
        Raise(new ConnectionVersionRead(Name, await VersionAsync(ct).ConfigureAwait(false)));
    }

    public override async Task<string> VersionAsync(CancellationToken ct = default) {
        // Every device on the bus answers a ping; the Central Station is device 0xFFFF (a CS2) or 0xFFF0 and above.
        var answer = await RequestAsync(CanCommands.PingAll.Bytes,
            m => m.Command == CanCommands.Ping && m.Response && m.Data.Length == 8 && BinaryPrimitives.ReadUInt16BigEndian(m.Data.AsSpan(6)) >= 0xFFF0,
            "a ping", ct).ConfigureAwait(false);
        return string.Create(CultureInfo.InvariantCulture, $"Märklin Central Station, software {answer[4]}.{answer[5]}");
    }

    protected override async Task OnStoppingAsync(CancellationToken ct) {
        if (!Config.StopOnDisconnect) return;
        uint[] locos;
        lock (_sync) locos = [.. _forward.Keys];
        foreach (var loco in locos) await SendAsync(CanCommands.EmergencyStop(loco), ct).ConfigureAwait(false);
    }

    protected override void OnMessage(MarklinFrame m) {
        switch (m.Command) {
            case CanCommands.System when m.Response && m.Data.Length == 5 && m.Uid == 0 && m[4] is CanCommands.Stop or CanCommands.Go:
                SetPower(m[4] == CanCommands.Go);
                break;
            case CanCommands.S88Event when m.Response && m.Data.Length == 8: {
                var number = CanCommands.SensorOf(m);
                var active = m[5] != 0;
                lock (_sync) {
                    if (_sensors.TryGetValue(number, out var was) && was == active) return;
                    _sensors[number] = active;
                }
                Raise(new SensorChanged(Name, number, active));
                break;
            }
        }
    }

    private void SetPower(bool on) {
        lock (_sync) {
            if (_power == on) return;
            _power = on;
        }
        Raise(new PowerChanged(Name, on));
    }

    // ---- services ----------------------------------------------------------------------------

    public Task SetPowerAsync(bool on, CancellationToken ct = default) => SendAsync(CanCommands.Power(on), ct);

    private static uint Uid(DCCAddress loco) {
        ArgumentNullException.ThrowIfNull(loco);
        if (loco.Address is < 1 or > 10239) throw new ArgumentOutOfRangeException(nameof(loco), loco.Address, "A DCC loco address is 1 to 10239.");
        return CanCommands.DccLoco(loco.Address);
    }

    public async Task SetSpeedAsync(DCCAddress loco, int speed, DCCDirection direction, CancellationToken ct = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(speed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speed, 126);
        var uid = Uid(loco);
        var forward = direction != DCCDirection.Reverse;
        bool turn;
        lock (_sync) {
            turn = !_forward.TryGetValue(uid, out var was) || was != forward;
            _forward[uid] = forward;
        }
        if (turn) await SendAsync(CanCommands.Direction(uid, forward), ct).ConfigureAwait(false);
        await SendAsync(CanCommands.Speed(uid, speed), ct).ConfigureAwait(false);
    }

    public Task SetFunctionAsync(DCCAddress loco, int function, bool on, CancellationToken ct = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(function);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(function, 31);
        return SendAsync(CanCommands.Function(Uid(loco), function, on), ct);
    }

    public Task EmergencyStopAsync(DCCAddress loco, CancellationToken ct = default) => SendAsync(CanCommands.EmergencyStop(Uid(loco)), ct);

    public async Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default) {
        await PulseAsync(address, green: state != DCCTurnoutState.Thrown, ct).ConfigureAwait(false);
        Raise(new TurnoutChanged(Name, address, state));
    }

    public async Task SetLightAsync(int address, bool on, CancellationToken ct = default) {
        await PulseAsync(address, green: on, ct).ConfigureAwait(false);
        Raise(new LightChanged(Name, address, on));
    }

    private async Task PulseAsync(int address, bool green, CancellationToken ct) {
        var most = _motorola ? 320 : 2048;
        if (address < 1 || address > most) throw new ArgumentOutOfRangeException(nameof(address), address, $"An accessory address here is 1 to {most}.");
        var uid = CanCommands.Turnout(address, _motorola);
        await SendAsync(CanCommands.Switch(uid, green, current: true), ct).ConfigureAwait(false);
        await Task.Delay(SwitchPulse, Time, ct).ConfigureAwait(false);
        await SendAsync(CanCommands.Switch(uid, green, current: false), ct).ConfigureAwait(false);
    }

    public IReadOnlyDictionary<int, bool> Sensors { get { lock (_sync) return new Dictionary<int, bool>(_sensors); } }

    public bool? GetSensor(int number) { lock (_sync) return _sensors.TryGetValue(number, out var on) ? on : null; }
}
