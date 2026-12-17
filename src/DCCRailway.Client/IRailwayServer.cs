using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;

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

    /// <summary>The serial ports of the machine the server runs on, sorted.</summary>
    Task<IReadOnlyList<string>> SerialPortsAsync(CancellationToken ct);

    /// <summary>The server's connection plugins, by name.</summary>
    Task<IReadOnlyList<PluginDescription>> PluginsAsync(CancellationToken ct);

    /// <summary>Opens <paramref name="connection"/> on its own and closes it again (never a port a running connection holds): whether it works.</summary>
    Task<ConnectionTestReply> TestConnectionAsync(ConnectionConfig connection, CancellationToken ct);
}
