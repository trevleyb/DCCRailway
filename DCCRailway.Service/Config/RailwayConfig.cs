using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Service.Config;

public sealed record RailwayConfig {
    public IReadOnlyList<ConnectionConfig> Connections { get; init; } = [];
    public string? DefaultThrottleConnection { get; init; }
    public IReadOnlyList<LocoConfig> Locos { get; init; } = [];
    public IReadOnlyList<AddressedConfig> Turnouts { get; init; } = [];
    public IReadOnlyList<LightConfig> Lights { get; init; } = [];
    public IReadOnlyList<SensorConfig> Sensors { get; init; } = [];
    public IReadOnlyList<BlockConfig> Blocks { get; init; } = [];
    public IReadOnlyList<SignalSystemConfig> SignalSystems { get; init; } = [];
    public IReadOnlyList<MastConfig> Signals { get; init; } = [];
}

public sealed record LocoConfig(string Id, int Address, string? Connection);

public record AddressedConfig(string Id, string Connection, int Address);

public sealed record LightConfig(string Id, string Connection, int Address, bool Invert = false) : AddressedConfig(Id, Connection, Address);

/// <summary>Aiu is "cab:pin".</summary>
public sealed record SensorConfig(string Id, string Connection, int? Number, string? Aiu, string Kind = "occupancy");

public sealed record BlockConfig(string Id, IReadOnlyList<string> Sensors);

/// <summary>Aspects: aspect, head, lamp, then "on", "off" or "flash".</summary>
public sealed record SignalSystemConfig(string Id, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Aspects);

public sealed record MastConfig(string Id, string System, IReadOnlyList<HeadConfig> Heads);

public sealed record HeadConfig(string Name, string Driver, string Connection, int? Address,
    IReadOnlyDictionary<string, int>? Aspects, IReadOnlyDictionary<string, int>? Lamps, int FlashPeriodMs = 1000);
