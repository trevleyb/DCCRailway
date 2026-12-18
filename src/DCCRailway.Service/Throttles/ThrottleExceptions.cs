namespace DCCRailway.Service.Throttles;

/// <summary>No open throttle session has that id: it lapsed (or never was). The throttle opens a new one.</summary>
public class NoSessionException : Exception {
    public NoSessionException(string session) : this(session, $"no throttle session '{session}'; open a new one") { }

    protected NoSessionException(string session, string message) : base(message) => Session = session;

    public string Session { get; }
}

/// <summary>
/// The session was ended (from Connections, or by its own throttle), not lapsed: the throttle should not quietly open a new one
/// and take its loco back, but say so and wait for its user.
/// </summary>
public sealed class SessionEndedException(string session)
    : NoSessionException(session, $"throttle session '{session}' was ended; open a new one to drive again");

/// <summary>A session tried to drive a loco it has not taken.</summary>
public sealed class NotHeldException(string name, string loco) : Exception($"throttle '{name}' does not hold loco '{loco}'; take it first");

/// <summary>A session cannot open or take a loco while the layout switches: the loco would belong to the layout being left.</summary>
public sealed class SwitchingLayoutException() : Exception("the layout is being switched; open a throttle again in a moment");
