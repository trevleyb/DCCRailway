using DCCRailway.Common.Types;

namespace DCCRailway.Controller.Connections.Events;

public enum LocoStateSource { Commanded, Reported }

/// <summary>Where a turnout's known position came from: the last command sent, or its feedback sensor.</summary>
public enum TurnoutSource { Command, Feedback }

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
/// <summary>Raised by the service. <see cref="Held"/> is true while the mast is set by hand rather than by its rules;
/// <see cref="Reason"/> says which rule chose the aspect (book, pattern and line), or is null.</summary>
public sealed record SignalChanged(string MastId, string Aspect) : RailwayEvent("") {
    public bool Held { get; init; }
    public string? Reason { get; init; }
}
/// <summary>Raised by the service when a configured turnout's known position changes (<c>Unknown</c> while it is not known).</summary>
public sealed record TurnoutPositionChanged(string TurnoutId, DCCTurnoutState State, TurnoutSource Source) : RailwayEvent("");
/// <summary>Raised by the service when a turnout's feedback sensor still disagrees with the command after the travel time.</summary>
public sealed record TurnoutFeedbackMismatch(string TurnoutId, DCCTurnoutState Commanded, DCCTurnoutState Reported) : RailwayEvent("");
