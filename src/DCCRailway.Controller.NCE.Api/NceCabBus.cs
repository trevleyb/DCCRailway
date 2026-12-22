namespace DCCRailway.Controller.NCE.Api;

/// <summary>The loco a cab is running, as the command station holds it.</summary>
public sealed record NceCabLoco(int Address, bool Long, int Speed, bool Forward);

/// <summary>A device on the cab bus: a cab, a computer interface or an AIU. <see cref="AiuInputsOn"/> lists the AIU's inputs (1–14) that are on.</summary>
public sealed record NceDevice(int Address, string Kind, bool ThisComputer, NceCabLoco? Loco, IReadOnlyList<int>? AiuInputsOn);

/// <summary>What is on the cab bus. <see cref="Link"/> says how it was read: "USB interface 7.3.3" or "serial, version 6.2.1".</summary>
public sealed record NceCabBusReply(string Link, IReadOnlyList<NceDevice> Devices);

/// <summary>The kinds of device on an NCE cab bus.</summary>
public static class NceDeviceKinds {
    public const string CabWithDisplay = "cab with a display";
    public const string CabWithoutDisplay = "cab without a display";
    public const string Computer = "computer interface";
    public const string Aiu = "AIU";
}
