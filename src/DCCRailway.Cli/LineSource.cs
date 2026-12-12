namespace DCCRailway.Cli;

/// <summary>
/// Async line reads from a blocking <see cref="TextReader"/> (the console). A read that is cancelled keeps running and
/// its line goes to the next caller, so no input is lost.
/// </summary>
public sealed class LineSource(TextReader reader) {
    private readonly Lock _gate = new();
    private Task<string?>? _pending;

    /// <returns>The next line, or null at end of input.</returns>
    public async Task<string?> ReadLineAsync(CancellationToken ct) {
        Task<string?> read;
        lock (_gate) read = _pending ??= Task.Run(reader.ReadLine, CancellationToken.None);
        var line = await read.WaitAsync(ct).ConfigureAwait(false);
        lock (_gate) {
            if (ReferenceEquals(_pending, read)) _pending = null;
        }
        return line;
    }
}
