namespace DCCRailway.Service.Turnouts;

/// <summary>A turnout send that didn't complete within the bounded wait (<see cref="SendTimeout"/>, which is
/// <c>RailwayService.TurnoutSendTimeout</c>): the turnout is then reported as unknown.</summary>
/// <param name="turnoutId">The turnout as the caller named it: its id, or <c>connection:address</c>.</param>
public sealed class TurnoutSendTimeoutException(string turnoutId)
    // The text is fixed by the API; "5 s" is SendTimeout.
    : TimeoutException($"turnout '{turnoutId}' did not answer within {SendTimeout.TotalSeconds:0} s") {
    /// <summary>How long a turnout send is waited for; <c>RailwayService.TurnoutSendTimeout</c> is this value.</summary>
    internal static readonly TimeSpan SendTimeout = TimeSpan.FromSeconds(5);

    public string TurnoutId { get; } = turnoutId;
}
