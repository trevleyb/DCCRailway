using DCCRailway.Common.Types;
namespace DCCRailway.Controller.Connections.Services;

/// <summary>
/// Test / demo hooks into a simulator connection. Obtain it through
/// <c>connection.TryGetService&lt;ISimulatorControl&gt;(out var control)</c>.
/// </summary>
public interface ISimulatorControl {
    /// <summary>Simulates a layout sensor changing. Raises <c>SensorChanged</c> only when the value actually changes.</summary>
    void SetSensor(int number, bool active);

    /// <summary>Simulates the hardware disappearing: the connection faults with <paramref name="reason"/> and reconnects.</summary>
    void InjectFault(string reason);

    /// <summary>Puts a decoder with these CVs on the programming track (a CV not listed reads 0); null takes it off.</summary>
    void SetProgrammingDecoder(IReadOnlyDictionary<int, byte>? cvs);

    /// <summary>The CVs written on the main to <paramref name="loco"/> (empty when none).</summary>
    IReadOnlyDictionary<int, byte> MainCvs(DCCAddress loco);
}
