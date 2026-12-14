using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

namespace DCCRailway.Web.State;

/// <summary>
/// The token in the browser's local storage, under <see cref="Key"/>, so it survives a reload. A browser that refuses local
/// storage (some private windows) keeps nothing: the token then lasts only as long as the session, and is asked for again
/// on the next visit.
/// </summary>
public sealed class BrowserTokenStore(IJSRuntime js, ILogger<BrowserTokenStore>? logger = null) : ITokenStore {
    public const string Key = "dcc.token";

    private readonly ILogger _logger = logger ?? (ILogger)NullLogger.Instance;

    public async ValueTask<string?> GetAsync() {
        try {
            return await js.InvokeAsync<string?>("localStorage.getItem", Key);
        } catch (JSException ex) {
            _logger.LogWarning("Cannot read the token from local storage: {Reason}", ex.Message);
            return null;
        }
    }

    public async ValueTask SetAsync(string? token) {
        try {
            if (token is null) await js.InvokeVoidAsync("localStorage.removeItem", Key);
            else await js.InvokeVoidAsync("localStorage.setItem", Key, token);
        } catch (JSException ex) {
            _logger.LogWarning("Cannot keep the token in local storage: {Reason}", ex.Message);
        }
    }
}
