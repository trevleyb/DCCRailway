namespace DCCRailway.Service.Throttles;

/// <summary>No open throttle session has that id: it ended or lapsed (or never was). The throttle opens a new one.</summary>
public sealed class NoSessionException(string session) : Exception($"no throttle session '{session}'; open a new one") {
    public string Session { get; } = session;
}

/// <summary>A session tried to drive a loco it has not taken.</summary>
public sealed class NotHeldException(string name, string loco) : Exception($"throttle '{name}' does not hold loco '{loco}'; take it first");

/// <summary>A session cannot open or take a loco while the layout switches: the loco would belong to the layout being left.</summary>
public sealed class SwitchingLayoutException() : Exception("the layout is being switched; open a throttle again in a moment");
