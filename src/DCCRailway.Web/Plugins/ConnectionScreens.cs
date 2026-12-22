namespace DCCRailway.Web.Plugins;

/// <summary>
/// A kind of command station's own screens, for the plugins it covers (by name): <see cref="Settings"/> edits a connection's
/// settings, in a section headed <see cref="Heading"/> that ends with the test button (<see cref="TestText"/>);
/// <see cref="Devices"/>, when it has one, is a section of its own under it (its own heading included) for what only that
/// kind has (its cab bus, say). Each takes <c>Item</c> and <c>ItemChanged</c> (a <c>ConnectionConfig</c>); a devices panel
/// also takes <c>SavedId</c> (the saved connection's id, null on Add). <see cref="Card"/>, when it has one, is drawn under the
/// connection's card on Connections and takes <c>Item</c> alone.
/// </summary>
public sealed record ConnectionScreen(IReadOnlyList<string> Plugins, Type Settings, Type? Devices, string Heading = "Settings",
                                      string TestText = ConnectionScreen.DefaultTestText, Type? Card = null) {
    public const string DefaultTestText = "Test these settings";
}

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
