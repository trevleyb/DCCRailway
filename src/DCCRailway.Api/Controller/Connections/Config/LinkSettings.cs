using System.Text.Json;
using System.Text.Json.Serialization;
using DCCRailway.Service.Api;

namespace DCCRailway.Controller.Connections.Config;

/// <summary>
/// The link to a command station that is reached over a serial port (USB counts) or the network: what the DCC-EX, Digitrax,
/// Lenz, ESU and Märklin plugins share. Each plugin's settings derive from it with their own defaults (speed, network port) and
/// may limit the links offered (<see cref="Links"/>).
/// </summary>
public abstract record LinkSettings : IConnectionSettings {
    public const string Serial = "Serial";
    public const string Network = "Network";

    /// <summary><see cref="Serial"/> or <see cref="Network"/>.</summary>
    public string Link { get; init; } = Serial;

    /// <summary>The serial port (a USB adapter's too), for <see cref="Serial"/>.</summary>
    public string? Port { get; init; }

    public int Baud { get; init; } = 115200;

    /// <summary>The command station's (or its network interface's) host name or address, for <see cref="Network"/>.</summary>
    public string? Host { get; init; }

    /// <summary>Its TCP port, for <see cref="Network"/>.</summary>
    public int NetworkPort { get; init; }

    public int TimeoutMs { get; init; } = AdapterConfig.DefaultTimeoutMs;

    /// <summary>The links this kind of command station has, in the order to offer them.</summary>
    [JsonIgnore]
    public virtual IReadOnlyList<string> Links => [Serial, Network];

    /// <summary>What the command station is called in messages ("DCC-EX").</summary>
    [JsonIgnore]
    public abstract string Station { get; }

    [JsonIgnore]
    public bool IsNetwork => string.Equals(Link, Network, StringComparison.OrdinalIgnoreCase);

    [JsonIgnore]
    public string? Holds => IsNetwork || string.IsNullOrWhiteSpace(Port) ? null : Port.Trim();

    [JsonIgnore]
    public TimeSpan AnswerTime => TimeSpan.FromMilliseconds(TimeoutMs > 0 ? TimeoutMs : AdapterConfig.DefaultTimeoutMs);

    [JsonIgnore]
    public virtual string Summary => IsNetwork
        ? $"{Station} at {Host ?? "(no address)"}:{NetworkPort}"
        : $"{Station} on {Port ?? "(no port)"} at {Baud} baud";

    public virtual IReadOnlyList<string> Problems() {
        var problems = new List<string>();
        var known = Links.FirstOrDefault(l => string.Equals(l, Link, StringComparison.OrdinalIgnoreCase));
        if (known is null) {
            problems.Add($"a {Station} is reached by {string.Join(" or ", Links.Select(l => l.ToLowerInvariant()))}, not '{Link}'");
        } else if (IsNetwork) {
            if (string.IsNullOrWhiteSpace(Host)) problems.Add($"give the {Station}'s network address");
            if (NetworkPort is < 1 or > 65535) problems.Add($"the network port must be from 1 to 65535, got {NetworkPort}");
        } else {
            if (string.IsNullOrWhiteSpace(Port)) problems.Add($"choose the port the {Station} is on");
            if (Baud <= 0) problems.Add($"the speed must be more than 0 baud, got {Baud}");
        }
        if (TimeoutMs <= 0) problems.Add($"the answer time must be more than 0 ms, got {TimeoutMs}");
        return problems;
    }

    public virtual IReadOnlyList<string> Warnings() => [];

    /// <summary>A connection's settings of type <typeparamref name="T"/>; <paramref name="defaults"/> when it has none.</summary>
    /// <exception cref="FormatException">the settings are not of this shape.</exception>
    protected static T ReadAs<T>(ConnectionConfig config, T defaults) where T : LinkSettings {
        ArgumentNullException.ThrowIfNull(config);
        if (config.Settings is not { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } json) return defaults;
        try {
            return json.Deserialize<T>(ApiJson.ConfigOptions) ?? defaults;
        } catch (JsonException ex) {
            throw new FormatException(ex.Message, ex);
        }
    }
}
