namespace DCCRailway.Service;

/// <summary>
/// A power command failed on some connections (the others were changed). <see cref="Failures"/> names each failed connection and why.
/// </summary>
public sealed class PowerFailedException(string message, IReadOnlyList<(string Connection, Exception Error)> failures)
    : AggregateException(message, failures.Select(f => f.Error)) {
    public IReadOnlyList<(string Connection, Exception Error)> Failures { get; } = failures;
}
