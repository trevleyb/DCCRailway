using System.Text.Json;
using DCCRailway.Controller.Connections.Config;
using DCCRailway.Service.Api;

namespace DCCRailway.Service.Config;

public static class ConfigLoader {
    /// <summary>The config files' serializer options: <see cref="ApiJson.ConfigOptions"/>.</summary>
    internal static JsonSerializerOptions Options => ApiJson.ConfigOptions;

    /// <summary>
    /// Loads a config folder (see <see cref="ConfigFolder"/>), or a single file: the new format, or a legacy "*.Settings.json" that has a "Controller" and no "connections".
    /// <see cref="RailwayConfig.BaseDirectory"/> is set to the file's directory. A single file's header (see
    /// <see cref="ConfigFolder.Header"/>) is kept as <c>railway.json</c>'s, for <c>config split</c>.
    /// </summary>
    public static RailwayConfig Load(string path) {
        if (Directory.Exists(path)) return ConfigFolder.Load(path);
        var (json, bom) = ConfigFolder.ReadText(path);
        var config = Parse(json);
        var baseDirectory = Path.GetDirectoryName(Path.GetFullPath(path)) ?? "";
        var headers = new Dictionary<string, string>(StringComparer.Ordinal);
        if (ConfigFolder.StoredHeader(json, bom) is { Length: > 0 } header) headers[ConfigKinds.RailwayFile] = header;
        return config with {
            BaseDirectory = baseDirectory, RuleBookFiles = Rules.RuleLibrary.DeclaredNames(config.RuleBooks, baseDirectory), FileHeaders = headers
        };
    }

    private static RailwayConfig Parse(string json) {
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        if (doc.RootElement.ValueKind == JsonValueKind.Object) {
            var hasConnections = Find(doc.RootElement, "connections") is not null;
            var controller = Find(doc.RootElement, "controller");
            if (!hasConnections && controller is { ValueKind: JsonValueKind.Object } c) return FromLegacy(c);
        }
        return JsonSerializer.Deserialize<RailwayConfig>(json, Options) ?? new RailwayConfig();
    }

    /// <inheritdoc cref="SensorNumbers.Of"/>
    public static int SensorNumber(SensorConfig s) => SensorNumbers.Of(s);

    /// <inheritdoc cref="SensorNumbers.AiuNumber"/>
    public static int AiuNumber(int cab, int pin) => SensorNumbers.AiuNumber(cab, pin);

    /// <inheritdoc cref="SensorNumbers.TryParseAiu"/>
    public static bool TryParseAiu(string? aiu, out int cab, out int pin) => SensorNumbers.TryParseAiu(aiu, out cab, out pin);

    private static RailwayConfig FromLegacy(JsonElement controller) {
        var plugin = Find(controller, "name")?.GetString() ?? "";
        var adapter = new AdapterConfig();
        if (Find(controller, "adapter") is { ValueKind: JsonValueKind.Object } a) {
            adapter = adapter with { Type = Find(a, "name")?.GetString() ?? "" };
            if (LegacyValue(a, "portName", "port") is { } port && !string.IsNullOrWhiteSpace(port)) adapter = adapter with { Port = port };
            if (int.TryParse(LegacyValue(a, "baudRate", "baud"), out var baud) && baud > 0) adapter = adapter with { Baud = baud };
        }
        var connection = new ConnectionConfig {
            Name = "default",
            Plugin = plugin,
            Adapter = adapter,
        };
        return new RailwayConfig { Connections = [connection], DefaultThrottleConnection = "default" };
    }

    /// <summary>A legacy adapter setting: a direct property, or an entry of its "Parameters" list ({ "Name", "Value" }).</summary>
    private static string? LegacyValue(JsonElement adapter, params string[] names) {
        foreach (var name in names) {
            if (Find(adapter, name) is { } direct && Text(direct) is { } d) return d;
        }
        if (Find(adapter, "parameters") is not { ValueKind: JsonValueKind.Array } parameters) return null;
        foreach (var p in parameters.EnumerateArray()) {
            if (p.ValueKind != JsonValueKind.Object || Find(p, "name")?.GetString() is not { } pname) continue;
            if (names.Any(n => string.Equals(n, pname, StringComparison.OrdinalIgnoreCase)) && Find(p, "value") is { } v) return Text(v);
        }
        return null;
    }

    private static string? Text(JsonElement e) => e.ValueKind switch {
        JsonValueKind.String => e.GetString(),
        JsonValueKind.Number => e.GetRawText(),
        _                    => null
    };

    private static JsonElement? Find(JsonElement obj, string name) {
        foreach (var p in obj.EnumerateObject()) {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        }
        return null;
    }
}
