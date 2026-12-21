using Microsoft.AspNetCore.Routing;

namespace DCCRailway.Controller.Connections.Plugins;

/// <summary>
/// A plugin's own endpoints, for what only it can do (<see cref="ConnectionPluginAttribute.Endpoints"/>). The server maps
/// them under the plugin's <see cref="ConnectionPluginAttribute.Route"/>, on the main port only. A handler that throws
/// <c>UnknownEntityException</c> answers 404, <see cref="PluginRefusedException"/> 409, <see cref="FormatException"/> 400.
/// </summary>
public interface IConnectionEndpoints {
    /// <summary>For a saved connection: the group is <c>/api/connections/{id}/&lt;route&gt;</c>. <see cref="IPluginConnections.Live"/> gives the connection.</summary>
    void MapConnection(RouteGroupBuilder group);

    /// <summary>For settings not saved yet (the Add page): the group is <c>/api/plugins/&lt;route&gt;</c>.</summary>
    void MapUnsaved(RouteGroupBuilder group);
}
