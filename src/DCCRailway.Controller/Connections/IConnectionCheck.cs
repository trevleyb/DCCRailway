namespace DCCRailway.Controller.Connections;

/// <summary>
/// A connection that can ask its command station something harmless (its version, say) to show it really answers: an open
/// port alone does not. Used by "Test the command station".
/// </summary>
public interface IConnectionCheck {
    /// <summary>Asks the command station; returns what it said, in words ("the command station answered (USB interface 7.3.3)").</summary>
    /// <exception cref="Plugins.PluginRefusedException">it did not answer, or its answer was cut short; the connection is not faulted.</exception>
    Task<string> CheckAsync(CancellationToken ct = default);

    /// <summary>
    /// The command station's version, in words, as the connection's card shows it ("USB interface 7.3.4: a Power Cab 1.65 or
    /// later"). Read by the service each time the connection comes up.
    /// </summary>
    /// <exception cref="Plugins.PluginRefusedException">it did not answer, or its answer was cut short; the connection is not faulted.</exception>
    Task<string> VersionAsync(CancellationToken ct = default);
}
