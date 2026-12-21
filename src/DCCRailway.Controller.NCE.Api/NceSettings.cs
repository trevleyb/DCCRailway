using System.Text.Json.Serialization;
using System.Globalization;
using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Api;

namespace DCCRailway.Controller.NCE.Api;

/// <summary>An AIU the connection reads every <see cref="IntervalMs"/>.</summary>
public sealed record NceAiuPoll(int Cab, int IntervalMs = 250);

/// <summary>
/// An NCE connection's settings (the connection's <c>settings</c>): the adapter and its port, speed and answer time, the
/// AIUs to read, and the cab numbers a USB interface lets it read.
/// </summary>
public sealed record NceSettings : IConnectionSettings<NceSettings> {
    public const string UsbSerial = "NCEUSBSerial";
    public const string Serial = "NCESerial";
    public const int MinCab = 1, MaxCab = 63;

    /// <summary><see cref="UsbSerial"/> or <see cref="Serial"/>.</summary>
    public string Adapter { get; init; } = UsbSerial;
    public string? Port { get; init; }
    public int Baud { get; init; } = 9600;
    public int TimeoutMs { get; init; } = AdapterConfig.DefaultTimeoutMs;
    public IReadOnlyList<NceAiuPoll> Aiu { get; init; } = [];

    /// <summary>The cab numbers the USB interface lets the computer read (null: any, 1 to 63).</summary>
    public IReadOnlyList<int>? AiuAllowedCabs { get; init; }

    [JsonIgnore]
    public string? Holds => string.IsNullOrWhiteSpace(Port) ? null : Port;

    [JsonIgnore]
    public TimeSpan AnswerTime => TimeSpan.FromMilliseconds(TimeoutMs > 0 ? TimeoutMs : AdapterConfig.DefaultTimeoutMs);

    [JsonIgnore]
    public string Summary =>
        $"{Adapter} {Port ?? "(no port)"} at {Baud} baud" + (Aiu.Count == 0 ? "" : "; AIU " + string.Join(", ", Aiu.Select(a => $"cab {a.Cab} every {a.IntervalMs} ms")));

    public IReadOnlyList<string> Problems() {
        var problems = new List<string>();
        if (!IsUsb && !string.Equals(Adapter, Serial, StringComparison.OrdinalIgnoreCase)) problems.Add($"unknown NCE adapter '{Adapter}' ({UsbSerial} or {Serial})");
        if (string.IsNullOrWhiteSpace(Port)) problems.Add("choose the port the NCE adapter is on");
        if (Baud <= 0) problems.Add($"the speed must be more than 0 baud, got {Baud}");
        if (TimeoutMs <= 0) problems.Add($"the answer time must be more than 0 ms, got {TimeoutMs}");
        foreach (var aiu in Aiu) {
            if (aiu.Cab is < MinCab or > MaxCab) problems.Add($"AIU cab {aiu.Cab} is not a cab number ({MinCab} to {MaxCab})");
            else if (AiuAllowedCabs is { } allowed && !allowed.Contains(aiu.Cab)) {
                problems.Add($"AIU cab {aiu.Cab} is not one of the cabs the USB interface allows ({string.Join(", ", allowed)})");
            }
            if (aiu.IntervalMs <= 0) problems.Add($"AIU cab {aiu.Cab}: the interval must be more than 0 ms, got {aiu.IntervalMs}");
        }
        if (AiuAllowedCabs is { } cabs && cabs.Any(c => c is < MinCab or > MaxCab)) problems.Add($"the allowed cabs must be {MinCab} to {MaxCab}");
        return problems;
    }

    public IReadOnlyList<string> Warnings() =>
        IsUsb && Aiu.Count > 0 && AiuAllowedCabs is null ? ["AIU over USB: set the cab numbers your USB interface allows"] : [];

    private bool IsUsb => string.Equals(Adapter, UsbSerial, StringComparison.OrdinalIgnoreCase);

    public static NceSettings Read(ConnectionConfig config) {
        ArgumentNullException.ThrowIfNull(config);
        if (config.Settings is { ValueKind: not (JsonValueKind.Null or JsonValueKind.Undefined) } json) {
            try {
                var read = json.Deserialize<NceSettings>(ApiJson.ConfigOptions) ?? new NceSettings();
                // JSON may say null where the record has none: no list is no AIUs, a null AIU is a mistake to report.
                if (read.Aiu is null) read = read with { Aiu = [] };
                if (read.Aiu.Any(a => a is null)) throw new FormatException("aiu: each AIU must be an object with its cab");
                return read;
            } catch (JsonException ex) {
                throw new FormatException(ex.Message, ex);
            }
        }
        var adapter = config.Adapter;
        var allowed = config.Options.FirstOrDefault(kv => string.Equals(kv.Key, "aiuAllowedCabs", StringComparison.OrdinalIgnoreCase)).Value;
        return new NceSettings {
            Adapter = adapter?.Type is { Length: > 0 } type ? type : UsbSerial,
            Port = adapter?.Port,
            Baud = adapter?.Baud ?? 9600,
            TimeoutMs = adapter?.TimeoutMs ?? AdapterConfig.DefaultTimeoutMs,
            Aiu = config.Pollers.Where(p => string.Equals(p.Type, "AIU", StringComparison.OrdinalIgnoreCase))
                        .Select(p => new NceAiuPoll(p.Cab, p.IntervalMs)).ToList(),
            AiuAllowedCabs = string.IsNullOrWhiteSpace(allowed) ? null : ParseCabs(allowed)
        };
    }

    /// <summary>Parses <c>"4-10"</c>, <c>"4-10,12"</c> etc. into cab numbers (1 to 63), in order.</summary>
    /// <exception cref="FormatException">an entry that is not a cab or range within 1 to 63.</exception>
    public static IReadOnlyList<int> ParseCabs(string spec) {
        var cabs = new SortedSet<int>();
        foreach (var part in spec.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)) {
            var bounds = part.Split('-', StringSplitOptions.TrimEntries);
            if (bounds.Length is < 1 or > 2
                || !int.TryParse(bounds[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out var from)
                || !int.TryParse(bounds[^1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var to)
                || from < MinCab || to > MaxCab || from > to) {
                throw new FormatException($"NCE option 'aiuAllowedCabs' entry '{part}' must be a cab or range within {MinCab}-{MaxCab}.");
            }
            for (var cab = from; cab <= to; cab++) cabs.Add(cab);
        }
        return cabs.ToList();
    }
}
