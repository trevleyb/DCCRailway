using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace DCCRailway.Server;

/// <summary>
/// The server's one shared token. With a token set, a request needs <c>Authorization: Bearer &lt;token&gt;</c>; a WebSocket
/// upgrade may instead carry <c>?token=&lt;token&gt;</c> (browsers cannot set headers on one). Without a token everything is open.
/// Comparison is constant time. The token is never logged.
/// </summary>
public sealed class TokenAuth(string? token) {
    private readonly byte[]? _token = string.IsNullOrEmpty(token) ? null : Encoding.UTF8.GetBytes(token);

    public bool Required => _token is not null;

    /// <summary>True when the request may proceed.</summary>
    public bool Allows(HttpContext context) {
        if (_token is null) return true;
        var header = context.Request.Headers.Authorization.ToString();
        const string scheme = "Bearer ";
        if (header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) && Matches(header[scheme.Length..])) return true;
        return context.WebSockets.IsWebSocketRequest && context.Request.Query.TryGetValue("token", out var query) && Matches(query.ToString());
    }

    private bool Matches(string candidate) {
        // FixedTimeEquals is constant time only for equal lengths; a length mismatch reveals the length, not the content.
        var bytes = Encoding.UTF8.GetBytes(candidate);
        return CryptographicOperations.FixedTimeEquals(bytes, _token);
    }

    /// <summary>Middleware: <c>401</c> for a request that fails <see cref="Allows"/>.</summary>
    public RequestDelegate Middleware(RequestDelegate next) => context => {
        if (Allows(context)) return next(context);
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    };
}
