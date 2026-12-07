namespace DCCRailway.Controller.Connections.Config;

public sealed record AdapterConfig {
    public string Type { get; init; } = "";
    public string? Port { get; init; }
    public int Baud { get; init; } = 9600;
    public const int DefaultTimeoutMs = 2000;
    public int TimeoutMs { get; init; } = DefaultTimeoutMs;
}

public sealed record PollerConfig {
    public string Type { get; init; } = "AIU";
    public int Cab { get; init; }
    public int IntervalMs { get; init; } = 250;
}

public sealed record ConnectionConfig {
    public string Name { get; init; } = "";
    public string Plugin { get; init; } = "";
    public AdapterConfig? Adapter { get; init; }
    public IReadOnlyList<PollerConfig> Pollers { get; init; } = [];
    public bool StopOnDisconnect { get; init; }
    public IReadOnlyDictionary<string, string> Options { get; init; } = new Dictionary<string, string>();
}
