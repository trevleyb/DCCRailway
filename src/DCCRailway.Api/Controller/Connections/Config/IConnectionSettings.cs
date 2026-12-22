namespace DCCRailway.Controller.Connections.Config;

/// <summary>
/// A plugin's own connection settings: their shape is the plugin's, stored as the connection's <c>settings</c> object
/// (<see cref="ConnectionConfig.Settings"/>). The shared parts of a connection (id, plugin, note, stop-on-disconnect) are not here.
/// </summary>
public interface IConnectionSettings {
    /// <summary>What stops the connection from starting, in plain words; empty when none.</summary>
    IReadOnlyList<string> Problems();

    /// <summary>What may be wrong but does not stop it.</summary>
    IReadOnlyList<string> Warnings();

    /// <summary>The device the connection holds for itself (a serial port), compared ignoring case; null for none.</summary>
    string? Holds { get; }

    /// <summary>One line for <c>dcc config check</c>.</summary>
    string Summary { get; }

    /// <summary>How long one command may take to answer.</summary>
    TimeSpan AnswerTime { get; }
}

/// <summary>Settings a plugin reads from a connection.</summary>
public interface IConnectionSettings<TSelf> : IConnectionSettings where TSelf : IConnectionSettings<TSelf> {
    /// <summary>
    /// The connection's <c>settings</c> when present, else built from its old <c>adapter</c>, <c>pollers</c> and <c>options</c>
    /// (files written before plugins owned their settings).
    /// </summary>
    /// <exception cref="FormatException">the settings are not of this plugin's shape.</exception>
    static abstract TSelf Read(ConnectionConfig config);
}

/// <summary>A listen-only plugin's settings: the id of the connection whose rails it hears (written <c>listensTo</c>).</summary>
public interface IListeningSettings : IConnectionSettings {
    string? ListensTo { get; }
}
