namespace DCCRailway.Controller.Connections.Plugins;

[AttributeUsage(AttributeTargets.Class)]
public sealed class ConnectionPluginAttribute(string name) : Attribute {
    public string Name { get; } = name;
    public string[] Aliases { get; init; } = [];
    public Type[] Services { get; init; } = [];

    /// <summary>The <c>adapter.type</c> values the plugin accepts, in the order to offer them; none when it takes no adapter.</summary>
    public string[] Adapters { get; init; } = [];

    /// <summary>True for a simulator: it moves nothing real.</summary>
    public bool Simulator { get; init; }

    /// <summary>True for a connection that only listens (a packet analyser): it offers no services, nothing is sent through it,
    /// and what it hears is published as the state of the connection its settings name.</summary>
    public bool ListenOnly { get; init; }

    /// <summary>
    /// The plugin's own settings type (implements <c>IConnectionSettings&lt;TSelf&gt;</c>), read from the connection's
    /// <c>settings</c>; null for a plugin with none.
    /// </summary>
    public Type? Settings { get; init; }

    /// <summary>The plugin's route for its own endpoints (lower case, e.g. <c>"nce"</c>); plugins may share one.</summary>
    public string? Route { get; init; }

    /// <summary>The plugin's own endpoints (implements <see cref="IConnectionEndpoints"/>, parameterless constructor); null for none.</summary>
    public Type? Endpoints { get; init; }
}
