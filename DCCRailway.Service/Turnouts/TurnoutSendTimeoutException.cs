namespace DCCRailway.Service.Turnouts;

/// <summary>A turnout send that didn't complete within the bounded wait (see <see cref="RailwayService.TurnoutSendTimeout"/>):
/// the turnout is then reported as unknown.</summary>
/// <param name="turnoutId">The turnout as the caller named it: its id, or <c>connection:address</c>.</param>
public sealed class TurnoutSendTimeoutException(string turnoutId)
    : TimeoutException($"turnout '{turnoutId}' did not answer within 5 s") {
    public string TurnoutId { get; } = turnoutId;
}
