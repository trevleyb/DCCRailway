namespace DCCRailway.Web.Plugins;

/// <summary>A row of <see cref="DevicesTable"/>: "loco 1234, speed 40, forward" or "inputs 1, 3 on" for <see cref="Running"/>.</summary>
public sealed record DeviceRow(int Address, string What, string? Running, bool ThisComputer = false);
