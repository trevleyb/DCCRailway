using DCCRailway.Common.Types;

namespace DCCRailway.Controller.Connections.Services;

public interface IPowerService { Task SetPowerAsync(bool on, CancellationToken ct = default); }

public interface IThrottleService {
    /// <summary>Speed 0..126.</summary>
    Task SetSpeedAsync(DCCAddress loco, int speed, DCCDirection direction, CancellationToken ct = default);
    /// <summary>Function 0..28.</summary>
    Task SetFunctionAsync(DCCAddress loco, int function, bool on, CancellationToken ct = default);
    /// <summary>Queue-jumping emergency stop.</summary>
    Task EmergencyStopAsync(DCCAddress loco, CancellationToken ct = default);
}

public interface ITurnoutService { Task SetTurnoutAsync(int address, DCCTurnoutState state, CancellationToken ct = default); }

public interface ILightService { Task SetLightAsync(int address, bool on, CancellationToken ct = default); }

public interface ISignalService {
    /// <summary>Aspect 0..15, 30, 31.</summary>
    Task SetAspectAsync(int address, byte aspect, CancellationToken ct = default);
}

public interface ISensorService {
    IReadOnlyDictionary<int, bool> Sensors { get; }
    bool? GetSensor(int number);
}
