using System.Globalization;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Links;
using DCCRailway.Controller.Connections.Services;
using Serilog;

namespace DCCRailway.Controller.Lenz;

/// <summary>
/// A Lenz command station (or another that speaks XpressNet) through an LI-USB, LI101F or LI-USB-Ethernet.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Opening asks the station's version, then its status, which says whether the track has power.</item>
/// <item>The station broadcasts power changes (normal operation, track power off) whoever made them.</item>
/// <item>Locos run at 128 steps; a short address is 1 to 99, anything more (or a long address) is sent long. Each loco's
/// functions are kept, as a function group message sets all of its group.</item>
/// <item>Turnouts and lights are accessories: the output switched on, then off a moment later. XpressNet has no signal aspects.</item>
/// <item>Sensors are feedback-module inputs, eight to a module address, numbered from 1 (module 0 input 1 is sensor 1); a
/// sensor is known once the station has broadcast it.</item>
/// </list>
/// </remarks>
public sealed class LenzConnection : StreamConnection<XpressNetMessage>,
    IPowerService, IThrottleService, ITurnoutService, ILightService, ISensorService {
    public static readonly TimeSpan AccessoryPulse = TimeSpan.FromMilliseconds(200);

    private readonly bool _header;
    private readonly Lock _sync = new();
    private readonly Dictionary<int, bool> _sensors = new();
    private readonly Dictionary<int, (bool IsLong, uint Functions)> _locos = new();
    private bool? _power;

    public LenzConnection(ConnectionConfig config, ILogger logger, Func<CancellationToken, Task<Stream>> open, bool header, TimeSpan answerTime,
                          TimeProvider? time = null)
        : base(config, logger, open, new XpressNetFramer(header), answerTime, time) {
        _header = header;
        RegisterService<IPowerService>(this);
        RegisterService<IThrottleService>(this);
        RegisterService<ITurnoutService>(this);
        RegisterService<ILightService>(this);
        RegisterService<ISensorService>(this);
    }

    protected override string Station => "the XpressNet command station";

    public bool? Power { get { lock (_sync) return _power; } }

    private Task SendAsync(XpressNetMessage m, CancellationToken ct) => SendAsync(XpressNetFramer.Encode(m, _header), ct);

    protected override async Task OnOpenedAsync(CancellationToken ct) {
        Raise(new ConnectionVersionRead(Name, await VersionAsync(ct).ConfigureAwait(false)));
        var status = await RequestAsync(XpressNetFramer.Encode(XpressNet.StatusRequest, _header), m => m.Length == 4 && m[0] == 0x62 && m[1] == 0x22,
            "its status", ct).ConfigureAwait(false);
        SetPower((status[2] & 0x03) == 0);
    }

    public override async Task<string> VersionAsync(CancellationToken ct = default) {
        var reply = await RequestAsync(XpressNetFramer.Encode(XpressNet.VersionRequest, _header), m => m.Length == 5 && m[0] == 0x63 && m[1] == 0x21,
            "its version", ct).ConfigureAwait(false);
        var version = $"{reply[2] >> 4}.{reply[2] & 0x0F}";
        var station = reply[3] switch { 0x00 => "an LZ100 or LZV100", 0x01 => "an LH200", 0x02 => "a compact or other", _ => "a command station" };
        return string.Create(CultureInfo.InvariantCulture, $"XpressNet {version}: {station}");
    }

    protected override async Task OnStoppingAsync(CancellationToken ct) {
        if (!Config.StopOnDisconnect) return;
        KeyValuePair<int, (bool IsLong, uint Functions)>[] locos;
        lock (_sync) locos = [.. _locos];
        foreach (var (address, loco) in locos) await SendAsync(XpressNet.Stop(address, loco.IsLong), ct).ConfigureAwait(false);
    }

    protected override void OnMessage(XpressNetMessage m) {
        switch (m[0]) {
            case 0x61 when m.Length == 3 && m[1] is 0x00 or 0x01:
                SetPower(m[1] == 0x01);
                break;
            case >= 0x40 and <= 0x4F:
                foreach (var (number, active) in XpressNet.Inputs(m)) {
                    lock (_sync) {
                        if (_sensors.TryGetValue(number, out var was) && was == active) continue;
                        _sensors[number] = active;
                    }
                    Raise(new SensorChanged(Name, number, active));
                }
                break;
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

    public Task SetPowerAsync(bool on, CancellationToken ct = default) => SendAsync(XpressNet.Power(on), ct);

    private static bool IsLong(DCCAddress loco) => loco.AddressType == DCCAddressType.Long || loco.Address > 99;

    private (bool IsLong, uint Functions) Loco(DCCAddress loco) {
        lock (_sync) {
            if (!_locos.TryGetValue(loco.Address, out var known)) _locos[loco.Address] = known = (IsLong(loco), 0);
            return known;
        }
    }

    public Task SetSpeedAsync(DCCAddress loco, int speed, DCCDirection direction, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(speed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speed, 126);
        var known = Loco(loco);
        return SendAsync(XpressNet.Speed(loco.Address, known.IsLong, speed, direction != DCCDirection.Reverse), ct);
    }

    public Task SetFunctionAsync(DCCAddress loco, int function, bool on, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(function);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(function, 28);
        XpressNetMessage message;
        lock (_sync) {
            var known = Loco(loco);
            var functions = on ? known.Functions | (1u << function) : known.Functions & ~(1u << function);
            _locos[loco.Address] = (known.IsLong, functions);
            message = XpressNet.Functions(loco.Address, known.IsLong, function, functions);
        }
        return SendAsync(message, ct);
    }

    public Task EmergencyStopAsync(DCCAddress loco, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        return SendAsync(XpressNet.Stop(loco.Address, Loco(loco).IsLong), ct);
    }

    public async Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default) {
        await PulseAsync(address, state == DCCTurnoutState.Thrown, ct).ConfigureAwait(false);
        Raise(new TurnoutChanged(Name, address, state));
    }

    public async Task SetLightAsync(int address, bool on, CancellationToken ct = default) {
        await PulseAsync(address, on, ct).ConfigureAwait(false);
        Raise(new LightChanged(Name, address, on));
    }

    private async Task PulseAsync(int address, bool thrown, CancellationToken ct) {
        if (address is < 1 or > 1024) throw new ArgumentOutOfRangeException(nameof(address), address, "An XpressNet accessory address is 1 to 1024.");
        await SendAsync(XpressNet.Accessory(address, thrown, on: true), ct).ConfigureAwait(false);
        await Task.Delay(AccessoryPulse, Time, ct).ConfigureAwait(false);
        await SendAsync(XpressNet.Accessory(address, thrown, on: false), ct).ConfigureAwait(false);
    }

    public IReadOnlyDictionary<int, bool> Sensors { get { lock (_sync) return new Dictionary<int, bool>(_sensors); } }

    public bool? GetSensor(int number) { lock (_sync) return _sensors.TryGetValue(number, out var on) ? on : null; }
}
