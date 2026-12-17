using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Client;

/// <summary>One event of the server's history, with the number the event stream gave it.</summary>
public sealed record HistoryEntry(long Seq, RailwayEvent Event);

/// <summary>
/// The server's recent events. <see cref="Latest"/>: its last event number; <see cref="Oldest"/>: the oldest it still keeps (0:
/// none); <see cref="Missed"/>: events after the number asked for are no longer kept. <see cref="Events"/> are in number order.
/// </summary>
public sealed record EventHistory(long Latest, long Oldest, bool Missed, IReadOnlyList<HistoryEntry> Events);

/// <summary>
/// What only a server offers, beyond <see cref="IRailwayControl"/> (which the in-process <c>dcc</c> also implements): its event
/// history, the machine's serial ports and plugins, connection tests, pictures and layouts. A failing call throws with the server's
/// message.
/// </summary>
public interface IRailwayServer {
    /// <summary>The events numbered after <paramref name="since"/> (the first <paramref name="limit"/>), or with it null the latest <paramref name="limit"/>.</summary>
    Task<EventHistory> EventHistoryAsync(long? since, int limit, CancellationToken ct);
}
