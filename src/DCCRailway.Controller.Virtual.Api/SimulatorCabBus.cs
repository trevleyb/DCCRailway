namespace DCCRailway.Controller.Virtual.Api;

/// <summary>A device on the simulator's pretend cab bus.</summary>
public sealed record SimulatorDevice(int Address, string Kind, bool ThisComputer, string? Loco, int? Speed, bool? Forward);

/// <summary>The simulator's pretend cab bus: two cabs, itself as the computer, and an AIU.</summary>
public sealed record SimulatorCabBusReply(IReadOnlyList<SimulatorDevice> Devices) {
    /// <summary>What the simulator always answers.</summary>
    public static SimulatorCabBusReply Pretend { get; } = new([
        new SimulatorDevice(2, "cab with a display", false, "3", 0, true),
        new SimulatorDevice(3, "computer interface", true, null, null, null),
        new SimulatorDevice(4, "cab without a display", false, null, null, null),
        new SimulatorDevice(8, "AIU", false, null, null, null)
    ]);
}
