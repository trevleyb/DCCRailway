using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Api;
using DCCRailway.Service.Config;

namespace DCCRailway.Client;

/// <summary>One event of the server's history, with the number the event stream gave it.</summary>
public sealed record HistoryEntry(long Seq, RailwayEvent Event);

/// <summary>
/// The server's recent events. <see cref="Latest"/>: its last event number; <see cref="Oldest"/>: the oldest it still keeps (0:
/// none); <see cref="Missed"/>: events after the number asked for are no longer kept. <see cref="Events"/> are in number order.
/// <see cref="Run"/> names the server process the numbers belong to: a server started again numbers from 1 under a new run (null
/// from a server that does not say).
/// </summary>
public sealed record EventHistory(long Latest, long Oldest, bool Missed, IReadOnlyList<HistoryEntry> Events, string? Run = null);

/// <summary>
/// What only a server offers, beyond <see cref="IRailwayControl"/> (which the in-process <c>dcc</c> also implements): its event
/// history, the machine's serial ports and plugins, connection tests, pictures and layouts. A failing call throws with the server's
/// message.
/// </summary>
public interface IRailwayServer {
    /// <summary>The events numbered after <paramref name="since"/> (the first <paramref name="limit"/>), or with it null the latest <paramref name="limit"/>.</summary>
    Task<EventHistory> EventHistoryAsync(long? since, int limit, CancellationToken ct);

    /// <summary>The layout's settings as <c>railway.json</c> has them: its name, default throttle connection, route step and port.</summary>
    Task<SettingsBody> SettingsAsync(CancellationToken ct);

    /// <summary>The serial ports of the machine the server runs on, sorted.</summary>
    Task<IReadOnlyList<string>> SerialPortsAsync(CancellationToken ct);

    /// <summary>The server's connection plugins, by name.</summary>
    Task<IReadOnlyList<PluginDescription>> PluginsAsync(CancellationToken ct);

    /// <summary>Opens <paramref name="connection"/> on its own and closes it again (never a port a running connection holds): whether it works.</summary>
    Task<ConnectionTestReply> TestConnectionAsync(ConnectionConfig connection, CancellationToken ct);

    /// <summary>A loco's picture, as stored; null when it has none (or its file is missing).</summary>
    Task<byte[]?> LocoImageAsync(string loco, CancellationToken ct);

    /// <summary>Sets a loco's picture from <paramref name="bytes"/> of <paramref name="contentType"/> (png, jpeg, gif or webp; at most 5 MB).</summary>
    /// <exception cref="InvalidOperationException">refused; the message is the server's.</exception>
    Task<LocoImageReply> SetLocoImageAsync(string loco, byte[] bytes, string contentType, CancellationToken ct);

    /// <summary>Clears a loco's picture.</summary>
    /// <exception cref="InvalidOperationException">refused; the message is the server's.</exception>
    Task<LocoImageReply> RemoveLocoImageAsync(string loco, CancellationToken ct);

    /// <summary>The layouts the server keeps, and which is running.</summary>
    Task<LayoutsReply> LayoutsAsync(CancellationToken ct);

    /// <summary>Makes a layout (a copy of <see cref="NewLayoutRequest.CopyOf"/>, or a new one).</summary>
    /// <exception cref="InvalidOperationException">refused; the message is the server's.</exception>
    Task<LayoutInfo> CreateLayoutAsync(NewLayoutRequest request, CancellationToken ct);

    /// <summary>Switches the server to the layout <paramref name="folder"/>: every loco is stopped, then it loads as a restart does.</summary>
    Task<EditResult> SwitchLayoutAsync(string folder, CancellationToken ct);
}
