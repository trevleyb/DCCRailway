using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using DCCRailway.Controller.Connections.Events;
using DCCRailway.Service.Config;
using DCCRailway.Service.Routes;
using DCCRailway.Service.Rules;

namespace DCCRailway.Service.Api;

/// <summary>
/// The JSON of the server API: the config files' own names and shapes (<see cref="ConfigOptions"/>, camelCase), enums
/// as their names, and kinds in paths as the config's file names without <c>.json</c>.
/// </summary>
public static class ApiJson {
    /// <summary>
    /// The config files' serializer options (camelCase, comments and trailing commas allowed), as the config loader reads them
    /// (<c>ConfigLoader.Options</c> is this instance).
    /// </summary>
    /// <remarks>Declared before <see cref="Options"/>, which is built from it: static fields are set in the order written.</remarks>
    public static readonly JsonSerializerOptions ConfigOptions = new(JsonSerializerDefaults.Web) {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    /// <summary>The API's serializer options: <see cref="ConfigOptions"/> with enums written as camelCase names and nulls left out.</summary>
    public static readonly JsonSerializerOptions Options = Build();

    private static JsonSerializerOptions Build() {
        var options = new JsonSerializerOptions(ConfigOptions) {
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        };
        options.Converters.Add(new ConfigKindConverter()); // before the general enum converter: first match wins
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase));
        options.MakeReadOnly(true);
        return options;
    }

    /// <summary>Every event the API sends, by its C# record name (the message's <c>type</c>).</summary>
    private static readonly Dictionary<string, Type> EventTypes = new[] {
        typeof(SensorChanged), typeof(TurnoutChanged), typeof(LightChanged), typeof(SignalAspectSent), typeof(LocoStateChanged),
        typeof(PowerChanged), typeof(ConnectionStateChanged), typeof(CommandFailed), typeof(BlockChanged), typeof(BlockTagChanged), typeof(SignalChanged),
        typeof(TurnoutPositionChanged), typeof(TurnoutFeedbackMismatch), typeof(RouteStateChanged), typeof(ConfigChanged), typeof(SignalStateChanged),
        typeof(ThrottleSessionChanged), typeof(CvProgress), typeof(TurntableChanged), typeof(ConnectionVersionRead)
    }.ToDictionary(t => t.Name, StringComparer.Ordinal);

    /// <summary>The message for an event: <c>{"type":"&lt;record name&gt;", ...camelCase fields}</c>, <c>type</c> first.</summary>
    /// <exception cref="ArgumentException">an event type the API does not carry.</exception>
    public static string Event(RailwayEvent e) => Event(e, null);

    /// <summary>
    /// As <see cref="Event(RailwayEvent)"/>, with <c>"seq"</c>, the server's sequence number for the event, after <c>type</c>
    /// when <paramref name="seq"/> is given.
    /// </summary>
    public static string Event(RailwayEvent e, long? seq) {
        ArgumentNullException.ThrowIfNull(e);
        var type = e.GetType();
        if (!EventTypes.TryGetValue(type.Name, out var known) || known != type) throw new ArgumentException($"unknown event type {type.Name}", nameof(e));
        var fields = (JsonObject)JsonSerializer.SerializeToNode(e, type, Options)!;
        var message = new JsonObject { ["type"] = type.Name };
        if (seq is { } n) message["seq"] = n;
        foreach (var (name, value) in fields.ToList()) {
            fields.Remove(name);
            message[name] = value;
        }
        return message.ToJsonString(Options);
    }

    /// <summary>The event of a message made by <see cref="Event"/>; null when its <c>type</c> is missing or is not an event (for example <c>snapshot</c>).</summary>
    /// <exception cref="JsonException">not valid JSON, or the fields do not fit the event.</exception>
    public static RailwayEvent? ParseEvent(string json) => ParseEvent(json, out _);

    /// <summary>As <see cref="ParseEvent(string)"/>, also giving the message's <c>seq</c> (null when it has none).</summary>
    /// <exception cref="JsonException">not valid JSON, or the fields do not fit the event.</exception>
    public static RailwayEvent? ParseEvent(string json, out long? seq) {
        ArgumentNullException.ThrowIfNull(json);
        seq = null;
        var root = JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true });
        if (root is not JsonObject message || message["type"] is not JsonValue typeValue || !typeValue.TryGetValue<string>(out var name)) return null;
        if (!EventTypes.TryGetValue(name, out var type)) return null;
        message.Remove("type");
        if (message["seq"] is JsonValue seqValue && seqValue.TryGetValue<long>(out var n)) seq = n;
        message.Remove("seq");
        return (RailwayEvent?)message.Deserialize(type, Options);
    }

    /// <summary>A kind as it appears in a path: its file name without <c>.json</c> (<c>signal-systems</c>).</summary>
    public static string KindPath(ConfigKind kind) => ConfigKinds.PathName(kind);

    /// <summary>The kind of a path segment (see <see cref="KindPath"/>); false for anything else, including <c>railway</c>.</summary>
    public static bool TryKind(string path, out ConfigKind kind) {
        foreach (var k in Enum.GetValues<ConfigKind>()) {
            if (string.Equals(KindPath(k), path, StringComparison.Ordinal)) {
                kind = k;
                return true;
            }
        }
        kind = default;
        return false;
    }

    /// <summary>Writes a <see cref="ConfigKind"/> as its path name (<c>signal-systems</c>), so one spelling serves paths, edits and events.</summary>
    private sealed class ConfigKindConverter : JsonConverter<ConfigKind> {
        public override ConfigKind Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
            if (reader.TokenType == JsonTokenType.String && TryKind(reader.GetString()!, out var kind)) return kind;
            throw new JsonException("unknown config kind");
        }

        public override void Write(Utf8JsonWriter writer, ConfigKind value, JsonSerializerOptions options) => writer.WriteStringValue(KindPath(value));
    }
}
