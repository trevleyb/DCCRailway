using DCCRailway.Controller.Connections;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Service.Config;

namespace DCCRailway.Service.Plugins;

/// <summary>The railway's connections for a plugin's own endpoints: the store's current service and config.</summary>
public sealed class PluginConnections(ConfigStore store, ConnectionPluginRegistry plugins) : IPluginConnections {
    public ConnectionPluginRegistry Plugins => plugins;

    public IConnection Live(string id, string route) {
        ArgumentNullException.ThrowIfNull(id);
        var config = store.Config.Connections.FirstOrDefault(c => string.Equals(c.Id, id, StringComparison.Ordinal));
        if (config is null || !plugins.TryGet(config.Plugin, out var info) || !string.Equals(info.Route, route, StringComparison.OrdinalIgnoreCase)) {
            throw new UnknownEntityException($"no connection '{id}'");
        }
        if (!store.Service.Connections.TryGetValue(config.Id, out var live) || live.State != ConnectionState.Connected) {
            throw new PluginRefusedException($"connect '{id}' first");
        }
        return live;
    }

    public string? HeldBy(string? device) {
        if (string.IsNullOrWhiteSpace(device)) return null;
        var running = store.Service.Connections;
        foreach (var c in store.Config.Connections) {
            if (running.ContainsKey(c.Id) && string.Equals(Holds(c), device, StringComparison.OrdinalIgnoreCase)) return c.Id;
        }
        return null;
    }

    /// <summary>What a connection holds: its settings say; else its old <c>adapter.port</c>.</summary>
    private string? Holds(ConnectionConfig connection) {
        try {
            if (plugins.Settings(connection)?.Holds is { Length: > 0 } held) return held;
        } catch (Exception ex) when (ex is FormatException or ArgumentException) {
            // unreadable settings or an unknown plugin: only the old field can say
        }
        return connection.Adapter?.Port;
    }
}
