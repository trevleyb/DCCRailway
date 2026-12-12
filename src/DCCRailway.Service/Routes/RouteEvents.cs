using DCCRailway.Controller.Connections.Events;

namespace DCCRailway.Service.Routes;

/// <summary>
/// A route's state, worked out from its turnouts' known positions and never remembered: <see cref="Setting"/> while the
/// service is sending its commands, otherwise <see cref="Active"/> when every turnout's known position is the one the route
/// wants, otherwise <see cref="Inactive"/> (an unknown position never matches).
/// </summary>
public enum RouteState { Inactive, Setting, Active }

/// <summary>Raised by the service when a route's state changes. <c>EntityId</c> is the route id.</summary>
public sealed record RouteStateChanged(string RouteId, RouteState State) : RailwayEvent("");
