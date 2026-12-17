using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Service.Api;

/// <summary>An open throttle session: its id, the name its owner gave it, and the configured locos it holds, in the order taken.</summary>
public sealed record ThrottleSessionSnapshot(string Session, string Name, IReadOnlyList<string> Locos);

/// <summary>
/// Raised by the server when a throttle session opens, takes or releases a loco, or closes (<see cref="Open"/> false). It carries
/// the session's whole state each time. A session just opened says <see cref="Opened"/> in <see cref="Reason"/>; a closed one says
/// why: <see cref="Ended"/>, <see cref="Lapsed"/> (its heartbeat stopped) or <see cref="Switched"/> (the layout was switched).
/// A take or release has none.
/// </summary>
public sealed record ThrottleSessionChanged(string Session, string Name, IReadOnlyList<string> Locos, bool Open) : RailwayEvent("") {
    public const string Opened = "opened", Ended = "ended", Lapsed = "lapsed", Switched = "switched";

    public string? Reason { get; init; }
}

/// <summary>The body of <c>POST /api/throttles</c>: the name the session shows to others ("Trevor's phone").</summary>
public sealed record OpenThrottleRequest(string Name);

/// <summary>A session just opened: beat every <see cref="HeartbeatMs"/>; after <see cref="GraceMs"/> of silence it lapses.</summary>
public sealed record ThrottleSessionReply(string Session, string Name, int HeartbeatMs, int GraceMs);

/// <summary>The reply of <c>GET /api/throttles</c>.</summary>
public sealed record ThrottlesReply(IReadOnlyList<ThrottleSessionSnapshot> Sessions);
