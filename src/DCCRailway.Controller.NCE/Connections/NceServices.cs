using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Actions.Commands;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Controller.NCE.Actions.Commands;

namespace DCCRailway.Controller.NCE.Connections;

/// <summary>Service implementations: validate, then run the NCE command through the queue and raise the event from the queue item.</summary>
public sealed partial class NceConnection
    : IPowerService, IThrottleService, ITurnoutService, ILightService, ISignalService, ISensorService {
    // ---- power / accessories -----------------------------------------------------------------

    public Task SetPowerAsync(bool on, CancellationToken ct = default) {
        if (!on) HaltSession(powerOff: true);
        return RunCommandAsync($"power {(on ? "on" : "off")}",
            station => on ? Create<ICmdPowerSetOn>(station).Execute() : Create<ICmdPowerSetOff>(station).Execute(),
            _ => {
                lock (_sync) _power = on;
                Raise(new PowerChanged(Name, on));
            }, ct: ct);
    }

    public Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        return RunCommandAsync($"turnout {address} {state}", station => {
            var cmd = Create<ICmdTurnoutSet>(station);
            cmd.Address = Accessory(address);
            cmd.State = state;
            return cmd.Execute();
        }, _ => Raise(new TurnoutChanged(Name, address, state)), ct: ct);
    }

    public Task SetLightAsync(int address, bool on, CancellationToken ct = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        return RunCommandAsync($"light {address} {(on ? "on" : "off")}", station => {
            var cmd = Create<ICmdAccySetState>(station);
            cmd.Address = Accessory(address);
            cmd.State = on ? DCCAccessoryState.On : DCCAccessoryState.Off;
            return cmd.Execute();
        }, _ => Raise(new LightChanged(Name, address, on)), ct: ct);
    }

    public Task SetAspectAsync(int address, byte aspect, CancellationToken ct = default) {
        ArgumentOutOfRangeException.ThrowIfNegative(address);
        if (aspect is > 15 and not 30 and not 31) {
            throw new ArgumentOutOfRangeException(nameof(aspect), aspect, "Aspect must be 0..15, 30 or 31.");
        }
        return RunCommandAsync($"signal {address} aspect {aspect}", station => {
            var cmd = Create<ICmdSignalSetAspect>(station);
            cmd.Address = Accessory(address);
            cmd.Aspect = aspect;
            return cmd.Execute();
        }, _ => Raise(new SignalAspectSent(Name, address, aspect)), ct: ct);
    }

    // ---- throttle ----------------------------------------------------------------------------

    public Task SetSpeedAsync(DCCAddress loco, int speed, DCCDirection direction, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(speed);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(speed, MaxSpeed);
        return RunCommandAsync($"loco {loco.Address} speed {speed} {direction}", station => {
            Track(loco);
            var cmd = Create<ICmdLocoSetSpeed>(station);
            cmd.Address = loco;
            cmd.Speed = new DCCSpeed((byte)speed);
            cmd.Direction = direction;
            cmd.SpeedSteps = DCCProtocol.DCC128;
            return cmd.Execute();
        }, _ => Raise(UpdateLoco(loco, state => {
            state.Speed = speed;
            state.Direction = direction;
        })), ct: ct);
    }

    public Task SetFunctionAsync(DCCAddress loco, int function, bool on, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        ArgumentOutOfRangeException.ThrowIfNegative(function);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(function, MaxFunction);
        return RunCommandAsync($"loco {loco.Address} F{function} {(on ? "on" : "off")}", station => {
            Track(loco);
            var cmd = Create<ICmdLocoSetFunction>(station);
            cmd.Address = loco;
            cmd.Function = (byte)function;
            cmd.State = on;
            return cmd.Execute();
        }, _ => Raise(UpdateLoco(loco, state => state.Functions[function] = on)), ct: ct);
    }

    public Task EmergencyStopAsync(DCCAddress loco, CancellationToken ct = default) {
        ArgumentNullException.ThrowIfNull(loco);
        HaltSession(powerOff: false);
        return RunCommandAsync($"loco {loco.Address} emergency stop", station => {
            var direction = Track(loco).Direction;
            var cmd = Create<ICmdLocoStop>(station);
            cmd.Address = loco;
            // NCE e-stop keeps the direction bit: 0x06 forward, 0x05 reverse (ICmdLocoStop has no Direction).
            if (cmd is NCELocoStop nce) nce.Direction = direction == DCCDirection.Reverse ? DCCDirection.Reverse : DCCDirection.Forward;
            return cmd.Execute();
        }, _ => Raise(UpdateLoco(loco, state => state.Speed = 0)), priority: true, ct: ct);
    }

    // ---- sensors -----------------------------------------------------------------------------

    public IReadOnlyDictionary<int, bool> Sensors {
        get {
            var result = new Dictionary<int, bool>();
            foreach (var poller in _aiuPollers) {
                foreach (var (number, active) in poller.Snapshot()) result[number] = active;
            }
            return result;
        }
    }

    public bool? GetSensor(int number) {
        foreach (var poller in _aiuPollers) {
            if (poller.Snapshot().TryGetValue(number, out var active)) return active;
        }
        return null;
    }

    // ---- helpers -----------------------------------------------------------------------------

    private static DCCAddress Accessory(int address) => new(address, DCCAddressType.Accessory);

    /// <summary>Records the loco as commanded (for stop-on-disconnect) and returns a copy of its state.</summary>
    private LocoState Track(DCCAddress loco) {
        lock (_sync) {
            var state = Loco(loco);
            return new LocoState(state.Address) { Speed = state.Speed, Direction = state.Direction };
        }
    }

    private LocoStateChanged UpdateLoco(DCCAddress loco, Action<LocoState> update) {
        lock (_sync) {
            var state = Loco(loco);
            update(state);
            var functions = new Dictionary<int, bool>(MaxFunction + 1);
            for (var f = 0; f <= MaxFunction; f++) functions[f] = state.Functions[f];
            return new LocoStateChanged(Name, loco, state.Speed, state.Direction, functions, LocoStateSource.Commanded);
        }
    }

    // Caller holds _sync.
    private LocoState Loco(DCCAddress loco) {
        var key = (loco.Address, loco.AddressType);
        if (!_locos.TryGetValue(key, out var state)) _locos[key] = state = new LocoState(loco);
        return state;
    }
}
