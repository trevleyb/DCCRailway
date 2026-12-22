namespace DCCRailway.Controller.Connections;

/// <summary>
/// A connection that can ask its command station something harmless (its version, say) to show it really answers: an open
/// port alone does not. Used by "Test the command station".
/// </summary>
public interface IConnectionCheck {
    /// <summary>Asks the command station; returns what it said, in words ("the command station answered (USB interface 7.3.3)").</summary>
    /// <exception cref="Plugins.PluginRefusedException">it did not answer, or its answer was cut short; the connection is not faulted.</exception>
    Task<string> CheckAsync(CancellationToken ct = default);
}
