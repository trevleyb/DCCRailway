namespace DCCRailway.Service.Turnouts;

/// <summary>A turnout send that didn't complete within the bounded wait (<see cref="SendTimeout"/>, which is
/// <c>RailwayService.TurnoutSendTimeout</c>): the turnout is then reported as unknown.</summary>
public sealed class TurnoutSendTimeoutException : TimeoutException {
    /// <summary>How long a turnout send is waited for; <c>RailwayService.TurnoutSendTimeout</c> is this value.</summary>
    internal static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(5);

    // The text is fixed by the API; "5 s" is SendTimeout.
    /// <param name="turnoutId">The turnout as the caller named it: its id, or <c>connection:address</c>.</param>
    public TurnoutSendTimeoutException(string turnoutId) : this(turnoutId, $"turnout '{turnoutId}'") { }

    /// <param name="what">What was sent, when it is not a turnout's own command (a turntable's bay: its
    /// <see cref="TurnoutId"/> is then empty).</param>
    public TurnoutSendTimeoutException(string turnoutId, string what)
        : base($"{what} did not answer within {SendTimeout.TotalSeconds:0} s") => TurnoutId = turnoutId;

    public string TurnoutId { get; }
}
