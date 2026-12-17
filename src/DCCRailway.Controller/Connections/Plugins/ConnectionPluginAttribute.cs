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
}
