using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Service.Api;

/// <summary>
/// A marker in an event stream that follows the railway across restarts: a restart replaced the service, and the events
/// after it come from the new one. The server sends it as <c>{"type":"restarted"}</c>.
/// </summary>
public sealed record ServiceRestarted() : RailwayEvent("");
