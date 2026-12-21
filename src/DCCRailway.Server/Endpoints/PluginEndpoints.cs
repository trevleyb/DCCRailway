using DCCRailway.Controller.Connections.Plugins;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Server.Endpoints;

/// <summary>
/// Each plugin's own endpoints (<see cref="IConnectionEndpoints"/>), under <c>/api/connections/{id}/&lt;route&gt;</c> and
/// <c>/api/plugins/&lt;route&gt;</c>; each route mapped once. Main port only. Exceptions answer as the other endpoints do.
/// </summary>
public static class PluginEndpoints {
    public static void Map(IEndpointRouteBuilder app, ConnectionPluginRegistry plugins) {
        foreach (var group in plugins.Plugins.Where(p => p.EndpointsType is not null && p.Route is not null)
                                     .GroupBy(p => p.Route!, StringComparer.OrdinalIgnoreCase)) {
            var endpoints = (IConnectionEndpoints)Activator.CreateInstance(group.First().EndpointsType!)!;
            endpoints.MapConnection(Answering(app.MapGroup($"/api/connections/{{id}}/{group.Key}")));
            endpoints.MapUnsaved(Answering(app.MapGroup($"/api/plugins/{group.Key}")));
        }
    }

    private static RouteGroupBuilder Answering(RouteGroupBuilder group) {
        group.AddEndpointFilter(async (context, next) => {
            try {
                return await next(context);
            } catch (Exception ex) when (CommandEndpoints.StatusOf(ex) is { } failure) {
                return ApiResults.Problem(failure.Status, failure.Message);
            }
        });
        return group;
    }
}
