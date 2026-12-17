using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Http;

namespace DCCRailway.Server;

/// <summary>
/// The server's one shared token. With a token set, a request under <c>/api/</c> or <c>/openapi/</c> needs <c>Authorization: Bearer &lt;token&gt;</c>; a WebSocket
/// upgrade may instead carry <c>?token=&lt;token&gt;</c> (browsers cannot set headers on one). The rest (the web app's files, <c>GET /api/auth</c>) is open, as is everything without a token.
/// Comparison is constant time. The token is never logged.
/// </summary>
/// <param name="alsoAccepted">A second token that passes as well, only when <paramref name="token"/> is set: on the throttle port, the
/// main token (whoever holds it may do more than drive anyway).</param>
public sealed class TokenAuth(string? token, string? alsoAccepted = null) {
    private readonly byte[]? _token = string.IsNullOrEmpty(token) ? null : Encoding.UTF8.GetBytes(token);
    private readonly byte[]? _also = string.IsNullOrEmpty(token) || string.IsNullOrEmpty(alsoAccepted) ? null : Encoding.UTF8.GetBytes(alsoAccepted);

    public bool Required => _token is not null;

    /// <summary>The token itself (null: none), for the "Connect a phone" codes only: never logged.</summary>
    internal string? Token => _token is null ? null : Encoding.UTF8.GetString(_token);

    /// <summary>True for the paths the token guards: those under <c>/api/</c> or <c>/openapi/</c>.</summary>
    internal static bool IsApiPath(PathString path) {
        var text = path.Value ?? "";
        return text.StartsWith("/api/", StringComparison.OrdinalIgnoreCase) || text.StartsWith("/openapi/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>True when the request may proceed.</summary>
    public bool Allows(HttpContext context) {
        if (_token is null) return true;
        // The web app's files are open (its sign-in page loads before there is a token), and so is GET /api/auth.
        if (!IsApiPath(context.Request.Path) || IsAuthProbe(context.Request)) return true;
        var header = context.Request.Headers.Authorization.ToString();
        const string scheme = "Bearer ";
        if (header.StartsWith(scheme, StringComparison.OrdinalIgnoreCase) && Matches(header[scheme.Length..])) return true;
        return context.WebSockets.IsWebSocketRequest && context.Request.Query.TryGetValue("token", out var query) && Matches(query.ToString());
    }

    private static bool IsAuthProbe(HttpRequest request) =>
        HttpMethods.IsGet(request.Method) && request.Path.Equals("/api/auth", StringComparison.OrdinalIgnoreCase);

    private bool Matches(string candidate) {
        // FixedTimeEquals is constant time only for equal lengths; a length mismatch reveals the length, not the content.
        var bytes = Encoding.UTF8.GetBytes(candidate);
        var matches = CryptographicOperations.FixedTimeEquals(bytes, _token);
        return _also is null ? matches : matches | CryptographicOperations.FixedTimeEquals(bytes, _also);
    }

    /// <summary>Middleware: <c>401</c> for a request that fails <see cref="Allows"/>.</summary>
    public RequestDelegate Middleware(RequestDelegate next) => context => {
        if (Allows(context)) return next(context);
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        context.Response.Headers.WWWAuthenticate = "Bearer";
        return Task.CompletedTask;
    };
}
