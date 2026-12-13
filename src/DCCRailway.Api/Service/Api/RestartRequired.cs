using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Service.Api;

/// <summary>
/// A marker in an event stream that follows the railway across restarts: a restart failed after the old service was stopped,
/// so no service is running until a restart succeeds. The server sends it as <c>{"type":"restartRequired","reason":"..."}</c>.
/// </summary>
/// <param name="Reason">Why, as the restart's refusal says it (<c>restart failed: ...</c>).</param>
public sealed record RestartRequired(string Reason) : RailwayEvent("");
