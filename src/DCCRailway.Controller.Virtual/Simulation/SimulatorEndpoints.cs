using System;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Virtual.Api;
using DCCRailway.Service.Api;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Controller.Virtual.Simulation;

/// <summary>
/// The simulator's own endpoints: a pretend cab bus (<see cref="SimulatorCabBusReply.Pretend"/>), so a devices panel can be
/// shown and tested without hardware.
/// </summary>
public sealed class SimulatorEndpoints : IConnectionEndpoints {
    public const string Route = "simulator";

    public void MapConnection(RouteGroupBuilder group) =>
        group.MapGet("/cab-bus", (string id, IPluginConnections connections) => {
            connections.Live(id, Route);
            return Results.Json(SimulatorCabBusReply.Pretend, ApiJson.Options);
        }).Produces<SimulatorCabBusReply>().WithTags("Simulator");

    public void MapUnsaved(RouteGroupBuilder group) =>
        group.MapPost("/cab-bus", (SimulatorSettings settings) => {
            if (settings.Problems() is [var problem, ..]) throw new FormatException(problem);
            return Results.Json(SimulatorCabBusReply.Pretend, ApiJson.Options);
        }).Produces<SimulatorCabBusReply>().WithTags("Simulator");
}
