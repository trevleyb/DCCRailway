using Microsoft.Extensions.Logging;

namespace DCCRailway.Web.Test.Fakes;

/// <summary>A logger that keeps what it is given, for a test to read.</summary>
public sealed class CapturingLogger<T> : ILogger<T> {
    private readonly Lock _gate = new();
    private readonly List<(LogLevel Level, string Message, Exception? Exception)> _entries = [];

    /// <summary>Everything logged, oldest first.</summary>
    public IReadOnlyList<(LogLevel Level, string Message, Exception? Exception)> Entries {
        get { lock (_gate) return _entries.ToList(); }
    }

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) {
        lock (_gate) _entries.Add((logLevel, formatter(state, exception), exception));
    }
}
