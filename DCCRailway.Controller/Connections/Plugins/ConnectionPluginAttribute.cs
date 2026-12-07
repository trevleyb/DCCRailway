namespace DCCRailway.Controller.Connections.Plugins;

[AttributeUsage(AttributeTargets.Class)]
public sealed class ConnectionPluginAttribute(string name) : Attribute {
    public string Name { get; } = name;
    public string[] Aliases { get; init; } = [];
    public Type[] Services { get; init; } = [];
}
