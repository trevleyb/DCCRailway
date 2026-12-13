namespace DCCRailway.Service.Config;

/// <summary>
/// A sensor's number on its connection, from its config: the rule the service and the API client both apply, so a client
/// can match a <c>SensorChanged</c> to a configured sensor. <c>ConfigLoader</c> forwards to it.
/// </summary>
public static class SensorNumbers {
    /// <summary>Number if given, otherwise derived from Aiu "cab:pin" as (cab-1)*16 + (pin-1).</summary>
    /// <exception cref="FormatException">no number and the aiu is not "cab:pin" with cab and pin 1 or more.</exception>
    public static int Of(SensorConfig s) {
        ArgumentNullException.ThrowIfNull(s);
        if (s.Number is { } n) return n;
        if (!TryParseAiu(s.Aiu, out var cab, out var pin)) {
            throw new FormatException($"sensor '{s.Id}': aiu '{s.Aiu}' must be 'cab:pin' with cab and pin 1 or more.");
        }
        return AiuNumber(cab, pin);
    }

    /// <summary>The sensor number of an AIU pin: (cab-1)*16 + (pin-1).</summary>
    public static int AiuNumber(int cab, int pin) => (cab - 1) * 16 + (pin - 1);

    /// <summary>Parses "cab:pin"; false unless both are whole numbers of 1 or more.</summary>
    public static bool TryParseAiu(string? aiu, out int cab, out int pin) {
        cab = pin = 0;
        var parts = aiu?.Split(':');
        return parts is { Length: 2 } && int.TryParse(parts[0], out cab) && int.TryParse(parts[1], out pin) && cab >= 1 && pin >= 1;
    }
}
