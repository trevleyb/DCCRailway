namespace DCCRailway.Controller.Connections.Plugins;

/// <summary>A plugin's own operation cannot be done now (answered 409, with <see cref="Exception.Message"/>).</summary>
public sealed class PluginRefusedException(string message) : Exception(message);
