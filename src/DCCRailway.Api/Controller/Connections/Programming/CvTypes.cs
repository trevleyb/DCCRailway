namespace DCCRailway.Controller.Connections.Programming;

/// <summary>A value to write to one CV (1 to 1024).</summary>
public sealed record CvValue(int Cv, byte Value);

/// <summary>One CV's outcome: its value (read, or written) or why not (<see cref="Error"/>, with <see cref="Value"/> null).</summary>
public sealed record CvResult(int Cv, byte? Value, string? Error);
