using System.Text.Json;
using System.Text.Json.Serialization;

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
    /// <summary>The connection's id; the stored and serialised field.</summary>
    public string Id { get; init; } = "";

    /// <summary>
    /// True when the connection is opened only to test it or to scan with it: its pollers (an NCE's AIU reads, say) do not run.
    /// Never saved.
    /// </summary>
    [JsonIgnore]
    public bool NoPolling { get; init; }

    /// <summary>The same value as <see cref="Id"/>, kept so existing callers compile. Not serialised.</summary>
    [JsonIgnore]
    public string Name { get => Id; init => Id = value; }

    /// <summary>JSON "name" is read as an alias for "id" when no id is given; never written.</summary>
    [JsonInclude, JsonPropertyName("name"), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private string? NameAlias {
        get => null;
        init { if (string.IsNullOrEmpty(Id)) Id = value ?? ""; }
    }

    public string Plugin { get; init; } = "";
    public AdapterConfig? Adapter { get; init; }
    public IReadOnlyList<PollerConfig> Pollers { get; init; } = [];
    public bool StopOnDisconnect { get; init; }
    public IReadOnlyDictionary<string, string> Options { get; init; } = new Dictionary<string, string>();

    /// <summary>
    /// The plugin's own settings (<see cref="IConnectionSettings"/>), read by the plugin; omitted when absent. A connection
    /// without them is read from <see cref="Adapter"/>, <see cref="Pollers"/> and <see cref="Options"/>, as files written
    /// before plugins owned their settings are.
    /// </summary>
    public JsonElement? Settings { get; init; }

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }
}
