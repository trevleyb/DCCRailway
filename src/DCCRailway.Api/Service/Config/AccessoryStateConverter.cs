using System.Text.Json;
using System.Text.Json.Serialization;
using DCCRailway.Common.Types;

namespace DCCRailway.Service.Config;

/// <summary>
/// An accessory state in a config file, as people write it: <c>"closed"</c> or <c>"thrown"</c> (any case; <c>"normal"</c>
/// reads as closed, as a route's turnouts say it). Anything else is refused when the file is read.
/// </summary>
public sealed class AccessoryStateConverter : JsonConverter<DCCTurnoutState> {
    public override DCCTurnoutState Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) {
        var text = reader.TokenType == JsonTokenType.String ? reader.GetString()?.Trim().ToLowerInvariant() : null;
        return text switch {
            "closed" or "normal" => DCCTurnoutState.Closed,
            "thrown"             => DCCTurnoutState.Thrown,
            _                    => throw new JsonException("an accessory state is \"closed\" or \"thrown\"")
        };
    }

    public override void Write(Utf8JsonWriter writer, DCCTurnoutState value, JsonSerializerOptions options) =>
        writer.WriteStringValue(value == DCCTurnoutState.Thrown ? "thrown" : "closed");
}
