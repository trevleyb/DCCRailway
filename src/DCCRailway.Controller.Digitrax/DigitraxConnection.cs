using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Links;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using Serilog;

namespace DCCRailway.Controller.Digitrax;

/// <summary>
/// A Digitrax command station on LocoNet, through a PR3, PR4 or LocoBuffer, or through an LbServer.
/// </summary>
/// <remarks>
/// <list type="bullet">
/// <item>Opening reads slot 0, which says whether the track has power; LocoNet has no version to ask.</item>
/// <item>A loco is driven through a slot: asking for its address gets one (the station's answer, a slot read), then a null
/// move marks it in use, and it is set to 128 speed steps. Slots are kept until the connection closes, when they are handed
/// back (marked common) and, with stop-on-disconnect, stopped first.</item>
/// <item>F0 to F8 are slot messages; F9 to F28 are DCC packets the station sends for the connection.</item>
/// <item>Turnouts and lights are switch requests (output on, then off a moment later); signals are extended-accessory DCC
/// packets.</item>
/// <item>Sensors are input reports, numbered as LocoNet numbers them (from 1). Switch requests other throttles send are
/// reported as heard turnout changes.</item>
/// </list>
/// </remarks>
public sealed class DigitraxConnection : StreamConnection<LocoNetMessage>,
    IPowerService, IThrottleService, ITurnoutService, ILightService, ISignalService, ISensorService {
    /// <summary>How long a switch's output stays on before it is turned off.</summary>
    public static readonly TimeSpan SwitchPulse = TimeSpan.FromMilliseconds(200);

    private readonly bool _lbServer;
    private readonly Lock _sync = new();
    private readonly SemaphoreSlim _slotGate = new(1, 1);
    private readonly Dictionary<int, Slot> _slots = new();     // by loco address
    private readonly Dictionary<int, bool> _sensors = new();
    private bool? _power;

    public DigitraxConnection(ConnectionConfig config, ILogger logger, Func<CancellationToken, Task<Stream>> open, bool lbServer, TimeSpan answerTime,
                              TimeProvider? time = null)
        : base(config, logger, open, lbServer ? new LbServerFramer() : new LocoNetFramer(), answerTime, time) {
        _lbServer = lbServer;
        RegisterService<IPowerService>(this);
        RegisterService<IThrottleService>(this);
        RegisterService<ITurnoutService>(this);
        RegisterService<ILightService>(this);
        RegisterService<ISignalService>(this);
        RegisterService<ISensorService>(this);
    }

    protected override string Station => "LocoNet";

    public bool? Power { get { lock (_sync) return _power; } }

    /// <summary>The slot each loco driven has.</summary>
    public IReadOnlyDictionary<int, int> Slots { get { lock (_sync) return _slots.ToDictionary(s => s.Key, s => s.Value.Number); } }

    private Task SendAsync(LocoNetMessage m, CancellationToken ct) => SendAsync(_lbServer ? LbServerFramer.Encode(m) : m.Bytes, ct);

    private Task<LocoNetMessage> RequestAsync(LocoNetMessage m, Func<LocoNetMessage, bool> answers, string what, CancellationToken ct) =>
        RequestAsync(_lbServer ? LbServerFramer.Encode(m) : m.Bytes, answers, what, ct);

    protected override async Task OnOpenedAsync(CancellationToken ct) {
        lock (_sync) _slots.Clear();
        await ReadSlotZeroAsync(ct).ConfigureAwait(false);
    }

    private Task<LocoNetMessage> ReadSlotZeroAsync(CancellationToken ct) =>
        RequestAsync(LocoNet.ReadSlot(0), m => m.Opcode == LocoNet.SlotRead && m.Length >= 14 && m[2] == 0, "a slot read", ct);

    public override async Task<string> VersionAsync(CancellationToken ct = default) {
        var slot = await ReadSlotZeroAsync(ct).ConfigureAwait(false);
        return $"a LocoNet command station, track power {((slot[7] & LocoNet.TrackPower) != 0 ? "on" : "off")}";
    }

    protected override async Task OnStoppingAsync(CancellationToken ct) {
        Slot[] slots;
        lock (_sync) slots = [.. _slots.Values];
        foreach (var slot in slots) {
            if (Config.StopOnDisconnect) await SendAsync(LocoNet.Speed(slot.Number, 0, emergency: true), ct).ConfigureAwait(false);
            await SendAsync(LocoNet.Status1(slot.Number, (byte)((slot.Stat1 & ~LocoNet.StatusMask) | LocoNet.Common)), ct).ConfigureAwait(false);
        }
    }

    protected override void OnMessage(LocoNetMessage m) {
        switch (m.Opcode) {
            case LocoNet.PowerOn or LocoNet.PowerOff:
                SetPower(m.Opcode == LocoNet.PowerOn);
                break;
            case LocoNet.SlotRead when m.Length >= 14:
                SetPower((m[7] & LocoNet.TrackPower) != 0);
                break;
            case LocoNet.InputReport: {
                var (number, active) = LocoNet.Input(m);
                lock (_sync) {
                    if (_sensors.TryGetValue(number, out var was) && was == active) return;
                    _sensors[number] = active;
                }
                Raise(new SensorChanged(Name, number, active));
                break;
            }
            case LocoNet.SwitchRequest: {
                var (address, closed, on) = LocoNet.SwitchOf(m);
                // Heard: the service drops the echo of what it sent itself, and takes another throttle's as the turnout's state.
                if (on) Raise(new TurnoutChanged(Name, address, closed ? DCCTurnoutState.Closed : DCCTurnoutState.Thrown) { Heard = true });
                break;
            }
            case LocoNet.LocoDirF or LocoNet.LocoSound:
                // another throttle (or the echo of ours) on a slot we hold: keep its functions in step
                lock (_sync) {
                    foreach (var slot in _slots.Values.Where(s => s.Number == m[1])) {
                        if (m.Opcode == LocoNet.LocoDirF) slot.DirF = m[2];
                        else slot.Sound = m[2];
                    }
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

    public Task SetPowerAsync(bool on, CancellationToken ct = default) => SendAsync(LocoNet.Power(on), ct);

    public async Task SetSpeedAsync(DCCAddress loco, int speed, DCCDirection direction, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(speed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speed, 126);
        var slot = await SlotAsync(loco, ct).ConfigureAwait(false);
        var forward = direction != DCCDirection.Reverse;
        byte? dirf = null;
        lock (_sync) {
            var want = (byte)(forward ? slot.DirF | LocoNet.DirForward : slot.DirF & ~LocoNet.DirForward);
            if (want != slot.DirF) dirf = slot.DirF = want;
        }
        if (dirf is { } d) await SendAsync(LocoNet.DirF(slot.Number, d), ct).ConfigureAwait(false);
        await SendAsync(LocoNet.Speed(slot.Number, speed), ct).ConfigureAwait(false);
    }

    public async Task SetFunctionAsync(DCCAddress loco, int function, bool on, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(function);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(function, 28);
        var slot = await SlotAsync(loco, ct).ConfigureAwait(false);
        LocoNetMessage message;
        lock (_sync) {
            if (on) slot.Functions |= 1u << function;
            else slot.Functions &= ~(1u << function);
            switch (function) {
                case 0:
                    slot.DirF = (byte)(on ? slot.DirF | LocoNet.DirF0 : slot.DirF & ~LocoNet.DirF0);
                    message = LocoNet.DirF(slot.Number, slot.DirF);
                    break;
                case <= 4: {
                    var bit = (byte)(1 << (function - 1));
                    slot.DirF = (byte)(on ? slot.DirF | bit : slot.DirF & ~bit);
                    message = LocoNet.DirF(slot.Number, slot.DirF);
                    break;
                }
                case <= 8: {
                    var bit = (byte)(1 << (function - 5));
                    slot.Sound = (byte)(on ? slot.Sound | bit : slot.Sound & ~bit);
                    message = LocoNet.Sound(slot.Number, slot.Sound);
                    break;
                }
                default:
                    var first = function <= 12 ? 9 : function <= 20 ? 13 : 21;
                    message = LocoNet.Packet(LocoNet.FunctionPacket(loco.Address, IsLong(loco), first, slot.Functions));
                    break;
            }
        }
        await SendAsync(message, ct).ConfigureAwait(false);
    }

    public async Task EmergencyStopAsync(DCCAddress loco, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        var slot = await SlotAsync(loco, ct).ConfigureAwait(false);
        await SendAsync(LocoNet.Speed(slot.Number, 0, emergency: true), ct).ConfigureAwait(false);
    }

    public async Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default) {
        await PulseAsync(address, state != DCCTurnoutState.Thrown, ct).ConfigureAwait(false);
        Raise(new TurnoutChanged(Name, address, state));
    }

    public async Task SetLightAsync(int address, bool on, CancellationToken ct = default) {
        await PulseAsync(address, !on, ct).ConfigureAwait(false);
        Raise(new LightChanged(Name, address, on));
    }

    private async Task PulseAsync(int address, bool closed, CancellationToken ct) {
        if (address is < 1 or > 2048) throw new ArgumentOutOfRangeException(nameof(address), address, "A LocoNet switch address is 1 to 2048.");
        await SendAsync(LocoNet.Switch(address, closed, on: true), ct).ConfigureAwait(false);
        await Task.Delay(SwitchPulse, Time, ct).ConfigureAwait(false);
        await SendAsync(LocoNet.Switch(address, closed, on: false), ct).ConfigureAwait(false);
    }

    public async Task SetAspectAsync(int address, byte aspect, CancellationToken ct = default) {
        if (address is < 1 or > 2044) throw new ArgumentOutOfRangeException(nameof(address), address, "A signal address is 1 to 2044.");
        if (aspect is > 15 and not 30 and not 31) throw new ArgumentOutOfRangeException(nameof(aspect), aspect, "Aspect must be 0..15, 30 or 31.");
        await SendAsync(LocoNet.Packet(LocoNet.AspectPacket(address, aspect)), ct).ConfigureAwait(false);
        Raise(new SignalAspectSent(Name, address, aspect));
    }

    public IReadOnlyDictionary<int, bool> Sensors { get { lock (_sync) return new Dictionary<int, bool>(_sensors); } }

    public bool? GetSensor(int number) { lock (_sync) return _sensors.TryGetValue(number, out var on) ? on : null; }

    // ---- slots -------------------------------------------------------------------------------

    private static bool IsLong(DCCAddress loco) => loco.AddressType == DCCAddressType.Long || loco.Address > 127;

    /// <summary>The loco's slot: asked for, marked in use and set to 128 steps the first time.</summary>
    /// <exception cref="PluginRefusedException">the station has no slot free, or would not give it.</exception>
    private async Task<Slot> SlotAsync(DCCAddress loco, CancellationToken ct) {
        lock (_sync) if (_slots.TryGetValue(loco.Address, out var held)) return held;
        await _slotGate.WaitAsync(ct).ConfigureAwait(false);
        try {
            lock (_sync) if (_slots.TryGetValue(loco.Address, out var held)) return held;
            var read = await RequestAsync(LocoNet.Address(loco.Address),
                m => (m.Opcode == LocoNet.SlotRead && m.Length >= 14 && LocoNet.SlotAddress(m) == loco.Address)
                     || (m.Opcode == LocoNet.LongAck && m[1] == (LocoNet.LocoAddress & 0x7F)),
                $"a slot for loco {loco.Address}", ct).ConfigureAwait(false);
            if (read.Opcode == LocoNet.LongAck) throw new PluginRefusedException($"LocoNet has no slot free for loco {loco.Address}");
            var number = read[2];
            if ((read[3] & LocoNet.StatusMask) != LocoNet.InUse) {
                read = await RequestAsync(LocoNet.NullMove(number),
                    m => (m.Opcode == LocoNet.SlotRead && m.Length >= 14 && m[2] == number) || (m.Opcode == LocoNet.LongAck && m[1] == (LocoNet.MoveSlots & 0x7F)),
                    $"slot {number} for loco {loco.Address}", ct).ConfigureAwait(false);
                if (read.Opcode == LocoNet.LongAck) throw new PluginRefusedException($"LocoNet would not give slot {number} to loco {loco.Address}");
            }
            var slot = new Slot(number) { Stat1 = read[3], DirF = read[6], Sound = read[10] };
            if ((slot.Stat1 & LocoNet.ModeMask) != LocoNet.Mode128) {
                slot.Stat1 = (byte)((slot.Stat1 & ~LocoNet.ModeMask) | LocoNet.Mode128);
                await SendAsync(LocoNet.Status1(number, slot.Stat1), ct).ConfigureAwait(false);
            }
            lock (_sync) _slots[loco.Address] = slot;
            return slot;
        } finally {
            _slotGate.Release();
        }
    }

    private sealed class Slot(int number) {
        public int Number { get; } = number;
        public byte Stat1 { get; set; }
        public byte DirF { get; set; }
        public byte Sound { get; set; }
        public uint Functions { get; set; }
    }
}
