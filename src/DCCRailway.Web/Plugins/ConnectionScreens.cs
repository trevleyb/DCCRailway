namespace DCCRailway.Web.Plugins;

/// <summary>
/// A kind of command station's own screens, for the plugins it covers (by name): <see cref="Settings"/> edits a connection's
/// settings; <see cref="Devices"/>, when it has one, shows what only that kind can (its cab bus, say). Each takes
/// <c>Item</c> and <c>ItemChanged</c> (a <c>ConnectionConfig</c>); a devices panel also takes <c>Saved</c>.
/// </summary>
public sealed record ConnectionScreen(IReadOnlyList<string> Plugins, Type Settings, Type? Devices);

/// <summary>The connection screens the app knows (a singleton). A plugin without one gets the generic fields.</summary>
public sealed class ConnectionScreens {
    private readonly List<ConnectionScreen> _screens = [];

    public ConnectionScreens Add(ConnectionScreen screen) {
        ArgumentNullException.ThrowIfNull(screen);
        _screens.Add(screen);
        return this;
    }

    /// <summary>The screen for <paramref name="plugin"/> (by name, ignoring case); null when it has none.</summary>
    public ConnectionScreen? For(string? plugin) =>
        plugin is null ? null : _screens.FirstOrDefault(s => s.Plugins.Contains(plugin, StringComparer.OrdinalIgnoreCase));
}
