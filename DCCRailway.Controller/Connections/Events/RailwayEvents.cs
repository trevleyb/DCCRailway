using DCCRailway.Common.Types;

namespace DCCRailway.Controller.Connections.Events;

public enum LocoStateSource { Commanded, Reported }

public abstract record RailwayEvent(string Connection) {
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public string? EntityId { get; init; }
}

public sealed record SensorChanged(string Connection, int Number, bool Active) : RailwayEvent(Connection);
public sealed record TurnoutChanged(string Connection, int Address, DCCTurnoutState State) : RailwayEvent(Connection);
public sealed record LightChanged(string Connection, int Address, bool On) : RailwayEvent(Connection);
public sealed record SignalAspectSent(string Connection, int Address, byte Aspect) : RailwayEvent(Connection);
public sealed record LocoStateChanged(string Connection, DCCAddress Address, int Speed, DCCDirection Direction,
    IReadOnlyDictionary<int, bool> Functions, LocoStateSource Source) : RailwayEvent(Connection);
public sealed record PowerChanged(string Connection, bool On) : RailwayEvent(Connection);
public sealed record ConnectionStateChanged(string Connection, ConnectionState State, string? Reason) : RailwayEvent(Connection);
public sealed record CommandFailed(string Connection, string Command, string Error) : RailwayEvent(Connection);
/// <summary>Raised by the service.</summary>
public sealed record BlockChanged(string BlockId, bool? Occupied) : RailwayEvent("");
/// <summary>Raised by the service.</summary>
public sealed record SignalChanged(string MastId, string Aspect) : RailwayEvent("");
