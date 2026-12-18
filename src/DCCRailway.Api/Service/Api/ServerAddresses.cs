namespace DCCRailway.Service.Api;

/// <summary>
/// <c>GET /api/server/addresses</c> (main port only, token required): the addresses a phone on the same network could open, each a
/// base URL ending in <c>/</c>, for the full app (<see cref="App"/>) and for the throttle port (<see cref="Throttle"/>, empty when
/// there is none or it listens only on this computer), and the throttle port's token (null when it has none), for the "Connect a
/// phone" codes. Never a loopback address. <see cref="ThrottlePort"/> says whether a throttle port listens at all, so an empty
/// <see cref="Throttle"/> can be told as "off" or "on this computer only".
/// </summary>
public sealed record ServerAddressesReply(IReadOnlyList<string> App, IReadOnlyList<string> Throttle, string? ThrottleToken, bool ThrottlePort = true);
