namespace DCCRailway.Controller.Connections.Exceptions;

public sealed class ConnectionUnavailableException(string connection, ConnectionState state, string? reason = null)
    : Exception($"Connection '{connection}' is {state}: {reason}");
