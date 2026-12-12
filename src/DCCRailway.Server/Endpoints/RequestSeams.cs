using Microsoft.AspNetCore.Http;

namespace DCCRailway.Server.Endpoints;

/// <summary>A test seam: work run before every request reaches its endpoint (a slow server, say). Null in production.</summary>
public sealed class RequestSeams {
    private Func<HttpContext, Task>? _beforeRequest;

    public Func<HttpContext, Task>? BeforeRequest {
        get => Volatile.Read(ref _beforeRequest);
        set => Volatile.Write(ref _beforeRequest, value);
    }
}
