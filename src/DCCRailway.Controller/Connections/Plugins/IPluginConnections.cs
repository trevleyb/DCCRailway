namespace DCCRailway.Controller.Connections.Plugins;

/// <summary>The railway's connections, for a plugin's own endpoints (from the server's services).</summary>
public interface IPluginConnections {
    /// <summary>The running connection <paramref name="id"/>, whose plugin's route is <paramref name="route"/>.</summary>
    /// <exception cref="DCCRailway.Service.UnknownEntityException">no such connection, or another plugin's: "no connection '{id}'".</exception>
    /// <exception cref="PluginRefusedException">it is not connected: "connect '{id}' first".</exception>
    IConnection Live(string id, string route);

    /// <summary>The id of a running connection holding <paramref name="device"/> (compared ignoring case); null when none.</summary>
    string? HeldBy(string? device);

    ConnectionPluginRegistry Plugins { get; }
}
