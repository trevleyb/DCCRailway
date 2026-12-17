using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

namespace DCCRailway.Web.State;

/// <summary>What this device keeps between visits: small strings by key (the browser's local storage, in the app).</summary>
public interface IDeviceStore {
    /// <summary>The value kept under <paramref name="key"/>, or null.</summary>
    ValueTask<string?> GetAsync(string key);

    /// <summary>Keeps <paramref name="value"/> under <paramref name="key"/>; null forgets it.</summary>
    ValueTask SetAsync(string key, string? value);
}

/// <summary>
/// The browser's local storage. A browser that refuses it (some private windows) keeps nothing: the throttle then starts each
/// visit afresh, and a warning is logged, as <see cref="BrowserTokenStore"/> does.
/// </summary>
public sealed class BrowserDeviceStore(IJSRuntime js, ILogger<BrowserDeviceStore>? logger = null) : IDeviceStore {
    private readonly ILogger _logger = logger ?? (ILogger)NullLogger.Instance;

    public async ValueTask<string?> GetAsync(string key) {
        try {
            return await js.InvokeAsync<string?>("localStorage.getItem", key);
        } catch (JSException ex) {
            _logger.LogWarning("Cannot read {Key} from local storage: {Reason}", key, ex.Message);
            return null;
        }
    }

    public async ValueTask SetAsync(string key, string? value) {
        try {
            if (value is null) await js.InvokeVoidAsync("localStorage.removeItem", key);
            else await js.InvokeVoidAsync("localStorage.setItem", key, value);
        } catch (JSException ex) {
            _logger.LogWarning("Cannot keep {Key} in local storage: {Reason}", key, ex.Message);
        }
    }
}
