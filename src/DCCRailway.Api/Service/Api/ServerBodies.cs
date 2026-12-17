using System.Text.Json;

namespace DCCRailway.Service.Api;

// Wire records of the routes only the server offers (not the in-process dcc): pictures, event history, the machine's ports and
// plugins, connection tests and layouts.

/// <summary>The reply to setting or removing a loco's picture: the loco and its image path now (null: none), relative to the layout folder.</summary>
public sealed record LocoImageReply(string Loco, string? Image);

/// <summary>
/// The reply of <c>GET /api/events/history</c>. <see cref="Latest"/>: the server's last event number; <see cref="Oldest"/>: the
/// oldest kept (0: none); <see cref="Missed"/>: events after the asked-for number are no longer kept. Each of <see cref="Events"/>
/// is the message the event stream sends for it, with its <c>seq</c>, in number order.
/// </summary>
public sealed record EventHistoryReply(long Latest, long Oldest, bool Missed, IReadOnlyList<JsonElement> Events);

/// <summary>The serial ports of the machine the server runs on, sorted.</summary>
public sealed record SerialPortsReply(IReadOnlyList<string> Ports);

/// <summary>
/// A connection plugin: its name and aliases (what <c>plugin</c> may say), the <c>adapter.type</c> values it takes (none: no
/// adapter), its services as short lower-case names (power, throttle, turnout, light, signal, sensor), and whether it is a
/// simulator, which moves nothing real.
/// </summary>
public sealed record PluginDescription(string Name, IReadOnlyList<string> Aliases, IReadOnlyList<string> Adapters,
    IReadOnlyList<string> Services, bool Simulator);

/// <summary>The connection plugins the server has, by name.</summary>
public sealed record PluginsReply(IReadOnlyList<PluginDescription> Plugins);

/// <summary>A connection test: whether it works, what happened in words, and how long the connect took (null: not opened).</summary>
public sealed record ConnectionTestReply(bool Ok, string Message, int? Ms);
