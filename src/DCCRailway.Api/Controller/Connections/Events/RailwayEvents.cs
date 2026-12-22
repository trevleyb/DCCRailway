using DCCRailway.Common.Types;

namespace DCCRailway.Controller.Connections.Events;

public enum LocoStateSource { Commanded, Reported }

/// <summary>Where a turnout's known position came from: the last command sent, or its feedback sensor.</summary>
public enum TurnoutSource { Command, Feedback }

/// <summary>
/// What caused an event, where it is known: <see cref="Route"/> (its <see cref="Id"/> is the route), <see cref="Client"/> (its
/// <see cref="Id"/> is the client's name when it gave one), <see cref="Startup"/> (a turnout set as the layout started), or
/// <see cref="Hardware"/> (the layout itself: a sensor, a feedback contact, a loco reported by the command station), or
/// <see cref="Session"/> (a throttle session ended or lapsed and its loco was stopped; its <see cref="Id"/> is the session's name).
/// </summary>
public sealed record EventCause(string Kind, string? Id = null) {
    public const string Route = "route", Client = "client", Startup = "startup", Hardware = "hardware", Session = "session";
}

public abstract record RailwayEvent(string Connection) {
    public DateTimeOffset At { get; init; } = DateTimeOffset.Now;
    public string? EntityId { get; init; }

    /// <summary>What caused it, where known (null: not known). Set by the service as it publishes.</summary>
    public EventCause? Cause { get; init; }

    /// <summary>True when the service made it from what a listen-only connection heard on the rails (<see cref="LocoHeard"/>,
    /// <see cref="AccessoryHeard"/>).</summary>
    public bool Heard { get; init; }
}

/// <summary>
/// A loco packet a listen-only connection (a packet analyser) heard on the rails. A speed packet carries
/// <see cref="Speed"/> (0 to 126) and <see cref="Direction"/> with no functions; a function packet carries only its group's
/// functions, with speed and direction null. The service makes it the state of the connection the analyser hears.
/// </summary>
public sealed record LocoHeard(string Connection, DCCAddress Address, int? Speed, DCCDirection? Direction,
    IReadOnlyDictionary<int, bool> Functions) : RailwayEvent(Connection);

/// <summary>An accessory output (1 to 2044) a listen-only connection heard switched: normal is Closed, reverse is Thrown.</summary>
public sealed record AccessoryHeard(string Connection, int Address, DCCTurnoutState State) : RailwayEvent(Connection);

public sealed record SensorChanged(string Connection, int Number, bool Active) : RailwayEvent(Connection);
public sealed record TurnoutChanged(string Connection, int Address, DCCTurnoutState State) : RailwayEvent(Connection);

/// <summary>Raised by the service when where a turntable's bridge is changes: the bay, or null when no longer known. <c>EntityId</c> is the turntable id.</summary>
public sealed record TurntableChanged(string TurntableId, int? Bay) : RailwayEvent("");
public sealed record LightChanged(string Connection, int Address, bool On) : RailwayEvent(Connection);
public sealed record SignalAspectSent(string Connection, int Address, byte Aspect) : RailwayEvent(Connection);
public sealed record LocoStateChanged(string Connection, DCCAddress Address, int Speed, DCCDirection Direction,
    IReadOnlyDictionary<int, bool> Functions, LocoStateSource Source) : RailwayEvent(Connection);
public sealed record PowerChanged(string Connection, bool On) : RailwayEvent(Connection);
public sealed record ConnectionStateChanged(string Connection, ConnectionState State, string? Reason) : RailwayEvent(Connection);
/// <summary>
/// Raised by the service when a connection that has come up has told its command station's version, in words ("USB interface
/// 7.3.4: a Power Cab 1.65 or later"). Forgotten when the connection is lost.
/// </summary>
public sealed record ConnectionVersionRead(string Connection, string Version) : RailwayEvent(Connection);
public sealed record CommandFailed(string Connection, string Command, string Error) : RailwayEvent(Connection);
/// <summary>
/// One CV read or written: on the programming track (<see cref="Programming"/>) or on the main to a loco (<see cref="Main"/>).
/// <see cref="Value"/> is what the decoder answered (or what was written); null with <see cref="Error"/> when it did not.
/// <see cref="Done"/> counts from 1 to <see cref="Total"/> within one request.
/// </summary>
public sealed record CvProgress(string Connection, string Track, bool Write, int Cv, byte? Value, string? Error, int Done, int Total) : RailwayEvent(Connection) {
    public const string Programming = "programming", Main = "main";
}
/// <summary>Raised by the service.</summary>
public sealed record BlockChanged(string BlockId, bool? Occupied) : RailwayEvent("");
/// <summary>Raised by the service when a block's train tag is set by hand; <see cref="Tag"/> is null when it is cleared.</summary>
public sealed record BlockTagChanged(string BlockId, string? Tag) : RailwayEvent("");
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
