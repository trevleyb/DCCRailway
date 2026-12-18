namespace DCCRailway.Service;

/// <summary>
/// The server ended the throttle session on request (from Connections, say), as against one it lost because the throttle went
/// quiet: the throttle should say so, not open a new session and take its loco back.
/// </summary>
public sealed class ThrottleEndedException(string message) : Exception(message);
