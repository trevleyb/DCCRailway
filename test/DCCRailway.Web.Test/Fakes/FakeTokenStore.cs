using DCCRailway.Web.State;

namespace DCCRailway.Web.Test.Fakes;

/// <summary>A token store in memory: <see cref="Token"/> is what the browser would hold.</summary>
public sealed class FakeTokenStore : ITokenStore {
    public string? Token { get; set; }

    public ValueTask<string?> GetAsync() => ValueTask.FromResult(Token);

    public ValueTask SetAsync(string? token) {
        Token = token;
        return ValueTask.CompletedTask;
    }
}
