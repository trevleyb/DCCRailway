using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Service.Config;

public sealed record RailwayConfig {
    public IReadOnlyList<ConnectionConfig> Connections { get; init; } = [];
    public string? DefaultThrottleConnection { get; init; }
    public IReadOnlyList<LocoConfig> Locos { get; init; } = [];
    public IReadOnlyList<TurnoutConfig> Turnouts { get; init; } = [];
    public IReadOnlyList<LightConfig> Lights { get; init; } = [];
    public IReadOnlyList<SensorConfig> Sensors { get; init; } = [];
    public IReadOnlyList<BlockConfig> Blocks { get; init; } = [];
    public IReadOnlyList<SignalSystemConfig> SignalSystems { get; init; } = [];
    public IReadOnlyList<MastConfig> Signals { get; init; } = [];
}

/// <summary>A loco. <c>Long</c> forces a long (4-digit) DCC address for numbers below 128; 128 and up are always long.</summary>
public sealed record LocoConfig(string Id, int Address, string? Connection, bool Long = false) {
    /// <summary>The DCC address: long if <see cref="Long"/> or 128 and up, else short.</summary>
    public DCCAddress DccAddress() => new(Address, Long || Address >= 128 ? DCCAddressType.Long : DCCAddressType.Short);
}

public record AddressedConfig(string Id, string Connection, int Address);

/// <summary>
/// A turnout. <c>Startup</c> is the position the service commands once connected: "normal" (closed), "thrown" or "none".
/// <c>Feedback</c> is a sensor id, or "cab:pin" on the turnout's connection, that reports the position (active = thrown,
/// unless <c>FeedbackInvert</c>). <c>FeedbackSettleMs</c> is how long the sensor must keep agreeing with a command before
/// the position is trusted (contact bounce).
/// </summary>
public sealed record TurnoutConfig(string Id, string Connection, int Address, string Startup = "normal", string? Feedback = null,
    bool FeedbackInvert = false, int FeedbackSettleMs = 500) : AddressedConfig(Id, Connection, Address) {
    /// <summary>The position to command at start: closed for "normal", thrown for "thrown"; null for "none" or anything else.</summary>
    public DCCTurnoutState? StartupState() => Startup?.Trim().ToLowerInvariant() switch {
        "normal" => DCCTurnoutState.Closed,
        "thrown" => DCCTurnoutState.Thrown,
        _        => null
    };
}

public sealed record LightConfig(string Id, string Connection, int Address, bool Invert = false) : AddressedConfig(Id, Connection, Address);

/// <summary>Aiu is "cab:pin".</summary>
public sealed record SensorConfig(string Id, string Connection, int? Number, string? Aiu, string Kind = "occupancy");

public sealed record BlockConfig(string Id, IReadOnlyList<string> Sensors);

/// <summary>Aspects: aspect, head, lamp, then "on", "off" or "flash".</summary>
public sealed record SignalSystemConfig(string Id, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Aspects);

public sealed record MastConfig(string Id, string System, IReadOnlyList<HeadConfig> Heads);

public sealed record HeadConfig(string Name, string Driver, string Connection, int? Address,
    IReadOnlyDictionary<string, int>? Aspects, IReadOnlyDictionary<string, int>? Lamps, int FlashPeriodMs = 1000);
