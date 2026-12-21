using System.Text.Json.Serialization;
using System.Globalization;
using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Api;

namespace DCCRailway.Controller.Virtual.Api;

/// <summary>
/// A simulator connection's settings (the connection's <c>settings</c>): how long a turnout takes to move, how fast speed
/// ramps, how long each CV takes to answer, and which sensors flip at random (<c>"cab:pin,cab:pin"</c>).
/// </summary>
public sealed record SimulatorSettings : IConnectionSettings<SimulatorSettings> {
    public int ThrowDelayMs { get; init; }
    public int MomentumMsPerStep { get; init; }
    public int ProgrammingDelayMs { get; init; }
    public string? RandomSensors { get; init; }

    [JsonIgnore]
    public string? Holds => null;
    [JsonIgnore]
    public TimeSpan AnswerTime => TimeSpan.FromMilliseconds(AdapterConfig.DefaultTimeoutMs);

    [JsonIgnore]
    public string Summary {
        get {
            var parts = new List<string>();
            if (ThrowDelayMs > 0) parts.Add($"turnouts take {ThrowDelayMs} ms");
            if (MomentumMsPerStep > 0) parts.Add($"momentum {MomentumMsPerStep} ms a step");
            if (ProgrammingDelayMs > 0) parts.Add($"CVs take {ProgrammingDelayMs} ms");
            if (!string.IsNullOrWhiteSpace(RandomSensors)) parts.Add($"random sensors {RandomSensors}");
            return parts.Count == 0 ? "simulator" : "simulator: " + string.Join(", ", parts);
        }
    }

    public IReadOnlyList<string> Problems() {
        var problems = new List<string>();
        void NotNegative(int value, string what) {
            if (value < 0) problems.Add($"{what} must be 0 or more, got {value}");
        }
        NotNegative(ThrowDelayMs, "the turnout move time");
        NotNegative(MomentumMsPerStep, "the momentum");
        NotNegative(ProgrammingDelayMs, "the programming answer time");
        return problems;
    }

    public IReadOnlyList<string> Warnings() => [];

    public static SimulatorSettings Read(ConnectionConfig config) {
        ArgumentNullException.ThrowIfNull(config);
        if (config.Settings is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } json) {
            try {
                return json.Deserialize<SimulatorSettings>(ApiJson.ConfigOptions) ?? new SimulatorSettings();
            } catch (JsonException ex) {
                throw new FormatException(ex.Message, ex);
            }
        }
        return new SimulatorSettings {
            ThrowDelayMs = Number(config, "throwDelayMs"),
            MomentumMsPerStep = Number(config, "momentumMsPerStep"),
            ProgrammingDelayMs = Number(config, "programmingDelayMs"),
            RandomSensors = Option(config, "randomSensors") is { Length: > 0 } random && !string.IsNullOrWhiteSpace(random) ? random : null
        };
    }

    private static string? Option(ConnectionConfig config, string key) =>
        config.Options.FirstOrDefault(kv => string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)).Value;

    private static int Number(ConnectionConfig config, string key) {
        var raw = Option(config, key);
        if (string.IsNullOrWhiteSpace(raw)) return 0;
        if (!int.TryParse(raw, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) || value < 0) {
            throw new FormatException($"Simulator option '{key}' must be a non-negative integer (got '{raw}').");
        }
        return value;
    }
}
