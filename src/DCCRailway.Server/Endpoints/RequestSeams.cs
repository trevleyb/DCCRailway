using Microsoft.AspNetCore.Http;

namespace DCCRailway.Server.Endpoints;

/// <summary>A test seam: work run before every request reaches its endpoint (a slow server, say). Null in production.</summary>
public sealed class RequestSeams {
    private Func<HttpContext, Task>? _beforeRequest;

    public Func<HttpContext, Task>? BeforeRequest {
        get => Volatile.Read(ref _beforeRequest);
        set => Volatile.Write(ref _beforeRequest, value);
    }

    private Func<IReadOnlyList<string>>? _portNames;
    private Func<DCCRailway.Controller.Connections.Config.ConnectionConfig, CancellationToken, Task>? _connectionTest;
    private TimeSpan? _connectionTestTimeout;

    /// <summary>Replaces the machine's serial port names for <c>GET /api/system/ports</c>.</summary>
    public Func<IReadOnlyList<string>>? PortNames {
        get => Volatile.Read(ref _portNames);
        set => Volatile.Write(ref _portNames, value);
    }

    /// <summary>Replaces creating and connecting the connection a test opens (it gets the config, pollers removed, and the time limit).</summary>
    public Func<DCCRailway.Controller.Connections.Config.ConnectionConfig, CancellationToken, Task>? ConnectionTest {
        get => Volatile.Read(ref _connectionTest);
        set => Volatile.Write(ref _connectionTest, value);
    }

    /// <summary>Replaces how long a connection test waits (the message still names the real limit).</summary>
    public TimeSpan? ConnectionTestTimeout {
        get { lock (this) return _connectionTestTimeout; }
        set { lock (this) _connectionTestTimeout = value; }
    }
}
