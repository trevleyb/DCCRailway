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
