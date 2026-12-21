using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Programming;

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

/// <summary>
/// Reading and writing decoder CVs: on the programming track (one session per call, CVs in order), or on the main to a loco
/// on the layout (ops mode). A CV the decoder does not answer is a result with an error, not an exception.
/// </summary>
public interface IProgrammingService {
    /// <summary>Reads each CV on the programming track, in order, in one session; <paramref name="progress"/> hears each result.</summary>
    Task<IReadOnlyList<CvResult>> ReadCvsAsync(IReadOnlyList<int> cvs, IProgress<CvResult>? progress, CancellationToken ct = default);

    /// <summary>Writes each CV on the programming track, in order, in one session.</summary>
    Task<IReadOnlyList<CvResult>> WriteCvsAsync(IReadOnlyList<CvValue> writes, IProgress<CvResult>? progress, CancellationToken ct = default);

    /// <summary>Ops-mode writes to <paramref name="loco"/> on the main. Nothing is read back: a result's Value is what was sent.</summary>
    Task<IReadOnlyList<CvResult>> WriteCvsOnMainAsync(DCCAddress loco, IReadOnlyList<CvValue> writes, IProgress<CvResult>? progress, CancellationToken ct = default);
}
