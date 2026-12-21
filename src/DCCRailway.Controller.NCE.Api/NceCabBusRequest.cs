namespace DCCRailway.Controller.NCE.Api;

/// <summary>A cab bus scan for settings not saved yet (the Add page): the NCE plugin and its settings.</summary>
public sealed record NceCabBusRequest(string Plugin, NceSettings Settings);
