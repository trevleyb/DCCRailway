namespace DCCRailway.Service.Programming;

/// <summary>A programming request refused for safety (the track busy, a train moving, the power off); nothing was sent. The API answers 409.</summary>
public sealed class ProgrammingRefusedException(string message) : InvalidOperationException(message);
