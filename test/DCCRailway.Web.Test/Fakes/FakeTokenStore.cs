using DCCRailway.Web.State;

namespace DCCRailway.Web.Test.Fakes;

/// <summary>
/// A token store in memory: <see cref="Token"/> is what the browser would hold. When <see cref="Gate"/> is set, a write waits
/// for it before taking effect (as a JS round trip would), so a test can act while one is in flight.
/// </summary>
public sealed class FakeTokenStore : ITokenStore {
    private readonly TaskCompletionSource _writeStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private volatile string? _token;

    public string? Token {
        get => _token;
        set => _token = value;
    }

    /// <summary>Awaited by every write before it takes effect.</summary>
    public Task? Gate { get; set; }

    /// <summary>Completes when the first write begins.</summary>
    public Task WriteStarted => _writeStarted.Task;

    public ValueTask<string?> GetAsync() => ValueTask.FromResult(Token);

    public async ValueTask SetAsync(string? token) {
        _writeStarted.TrySetResult();
        if (Gate is { } gate) await gate;
        Token = token;
    }
}
