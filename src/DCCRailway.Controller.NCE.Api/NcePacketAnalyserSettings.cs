using System.Text.Json;
using System.Text.Json.Serialization;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Api;

namespace DCCRailway.Controller.NCE.Api;

/// <summary>
/// A packet analyser's settings (the connection's <c>settings</c>): the serial port it is on, its speed, and
/// <see cref="ListensTo"/>, the id of the connection whose rails it hears (what it hears is published as that connection's state).
/// </summary>
public sealed record NcePacketAnalyserSettings : IConnectionSettings<NcePacketAnalyserSettings>, IListeningSettings {
    public string? Port { get; init; }
    public int Baud { get; init; } = 9600;
    public string? ListensTo { get; init; }

    [JsonIgnore]
    public string? Holds => string.IsNullOrWhiteSpace(Port) ? null : Port;

    [JsonIgnore]
    public TimeSpan AnswerTime => TimeSpan.FromSeconds(2);

    [JsonIgnore]
    public string Summary => $"packet analyser on {Port ?? "(no port)"} at {Baud} baud, hears {ListensTo ?? "(nothing chosen)"}";

    public IReadOnlyList<string> Problems() {
        var problems = new List<string>();
        if (string.IsNullOrWhiteSpace(Port)) problems.Add("choose the port the analyser is on");
        if (Baud <= 0) problems.Add($"the speed must be more than 0 baud, got {Baud}");
        if (string.IsNullOrWhiteSpace(ListensTo)) problems.Add("choose the connection the analyser hears");
        return problems;
    }

    public IReadOnlyList<string> Warnings() => [];

    public static NcePacketAnalyserSettings Read(ConnectionConfig config) {
        ArgumentNullException.ThrowIfNull(config);
        if (config.Settings is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } json) {
            try {
                return json.Deserialize<NcePacketAnalyserSettings>(ApiJson.ConfigOptions) ?? new NcePacketAnalyserSettings();
            } catch (JsonException ex) {
                throw new FormatException(ex.Message, ex);
            }
        }
        // Before plugins owned their settings: the port and speed were the adapter's.
        return new NcePacketAnalyserSettings { Port = config.Adapter?.Port, Baud = config.Adapter?.Baud ?? 9600 };
    }
}
