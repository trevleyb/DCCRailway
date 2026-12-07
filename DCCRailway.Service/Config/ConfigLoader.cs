using System.Text.Json;
using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Service.Config;

public static class ConfigLoader {
    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web) {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>Loads the new format, or a legacy "*.Settings.json" that has a "Controller" and no "connections".</summary>
    public static RailwayConfig Load(string path) {
        var json = File.ReadAllText(path);
        using var doc = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });

        if (doc.RootElement.ValueKind == JsonValueKind.Object) {
            var hasConnections = Find(doc.RootElement, "connections") is not null;
            var controller = Find(doc.RootElement, "controller");
            if (!hasConnections && controller is { ValueKind: JsonValueKind.Object } c) return FromLegacy(c);
        }
        return JsonSerializer.Deserialize<RailwayConfig>(json, Options) ?? new RailwayConfig();
    }

    /// <summary>Number if given, otherwise derived from Aiu "cab:pin" as (cab-1)*16 + (pin-1).</summary>
    public static int SensorNumber(SensorConfig s) {
        if (s.Number is { } n) return n;
        var parts = s.Aiu?.Split(':');
        if (parts is not { Length: 2 } || !int.TryParse(parts[0], out var cab) || !int.TryParse(parts[1], out var pin)) {
            throw new FormatException($"sensor '{s.Id}': aiu '{s.Aiu}' must be 'cab:pin'.");
        }
        return (cab - 1) * 16 + (pin - 1);
    }

    private static RailwayConfig FromLegacy(JsonElement controller) {
        var plugin = Find(controller, "name")?.GetString() ?? "";
        var adapterType = Find(controller, "adapter") is { ValueKind: JsonValueKind.Object } a ? Find(a, "name")?.GetString() ?? "" : "";
        var connection = new ConnectionConfig {
            Name = "default",
            Plugin = plugin,
            Adapter = new AdapterConfig { Type = adapterType },
        };
        return new RailwayConfig { Connections = [connection], DefaultThrottleConnection = "default" };
    }

    private static JsonElement? Find(JsonElement obj, string name) {
        foreach (var p in obj.EnumerateObject()) {
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.Value;
        }
        return null;
    }
}
