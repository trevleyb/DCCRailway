using Microsoft.AspNetCore.Components.WebAssembly.Http;

namespace DCCRailway.Web.State;

/// <summary>Reads the version of the app the server is serving now.</summary>
public interface IAppVersionSource {
    /// <summary>The served app's version, trimmed; null when there is none to read (not published, or not answering).</summary>
    Task<string?> ReadAsync(CancellationToken ct);
}

/// <summary>
/// Reads <c>app-version.txt</c> beside the app, which a publish writes with a new value each time. Always from the server, never
/// the browser's cache. A 404, any other failure, or an empty file reads as null.
/// </summary>
public sealed class HttpAppVersionSource(HttpClient http) : IAppVersionSource {
    /// <summary>The file a publish writes, next to index.html.</summary>
    public const string FileName = "app-version.txt";

    public async Task<string?> ReadAsync(CancellationToken ct) {
        try {
            using var request = new HttpRequestMessage(HttpMethod.Get, FileName);
            request.SetBrowserRequestCache(BrowserRequestCache.NoStore);
            using var response = await http.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;
            var text = (await response.Content.ReadAsStringAsync(ct)).Trim();
            return text.Length == 0 ? null : text;
        } catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested) {
            return null;
        }
    }
}
