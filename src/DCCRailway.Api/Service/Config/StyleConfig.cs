namespace DCCRailway.Service.Config;

/// <summary>
/// How the app looks (<c>styles.json</c>), beside the built-in styles (<see cref="Styles.BuiltIn"/>). Each device picks one. A style
/// names an accent and a background colour (<c>#RRGGBB</c>, upper case); every other colour is worked out from them, so text stays
/// readable (<see cref="StyleColours"/>). The rest is optional and falls back to the defaults given on each.
/// </summary>
public sealed record StyleConfig(string Id, string Name, string Accent, string Background) {
    /// <summary>How the track plan is drawn: <c>lines</c> (default) or <c>metro</c>, each main in its own colour.</summary>
    public string? Map { get; init; }

    /// <summary>Metro only: the westbound line's colour (default <c>#C2255C</c>).</summary>
    public string? TrackWest { get; init; }

    /// <summary>Metro only: the eastbound line's colour (default: the accent).</summary>
    public string? TrackEast { get; init; }

    /// <summary>Corner radius in px, 0 to 20 (default 12); large panels get 4 more.</summary>
    public int? Radius { get; init; }

    /// <summary>A soft glow of the accent on lit things (default true).</summary>
    public bool? Glow { get; init; }

    /// <summary>Shadows under panels (default true).</summary>
    public bool? Shadows { get; init; }

    /// <summary>Dark mode: <c>light</c> (default), <c>dark</c>, or <c>device</c> to follow the device's own setting.</summary>
    public string? Mode { get; init; }

    /// <summary>Headings in capitals (default false).</summary>
    public bool? CapitalHeadings { get; init; }

    /// <summary>A note for people (optional). It never affects the railway.</summary>
    public string? Note { get; init; }
}

/// <summary>The styles every layout has, and the defaults a style falls back to.</summary>
public static class Styles {
    public const string Lines = "lines", Metro = "metro";
    public const string DefaultId = "cobalt";
    public const int DefaultRadius = 12, MaxRadius = 20;
    public const string DefaultTrackWest = "#C2255C";

    public static readonly IReadOnlyList<string> Maps = [Lines, Metro];

    /// <summary>The dark mode settings: always light, always dark, or as the device is set.</summary>
    public const string Light = "light", Dark = "dark", Device = "device";

    public static readonly IReadOnlyList<string> Modes = [Light, Dark, Device];

    /// <summary>A style's dark mode setting; light when it has none (every style saved before there was one).</summary>
    public static string ModeOf(StyleConfig style) => style.Mode ?? Light;

    /// <summary>The styles every layout has, whatever <c>styles.json</c> holds; a layout's own style may not take their ids.</summary>
    public static readonly IReadOnlyList<StyleConfig> BuiltIn = [
        new("orange", "Signal orange", "#F26B1D", "#F5F3F1") { Radius = 8, Mode = Device },
        new("cobalt", "Cobalt", "#2952E3", "#F2F4F8") { Radius = 8, Mode = Device },
        new("heritage", "Heritage", "#1E6B4A", "#F4EFE4") { Radius = 8, CapitalHeadings = true, Mode = Device },
        new("transit", "Transit", "#0B7480", "#F1F5F6") { Map = Metro, TrackWest = "#C2255C", TrackEast = "#0B7480", Radius = 6, Glow = false, Shadows = false, Mode = Device },
    ];

    /// <summary>The default style, Cobalt.</summary>
    public static StyleConfig Default => BuiltIn[1];

    /// <summary>The built-in or layout's own style with <paramref name="id"/>; Cobalt when there is none.</summary>
    public static StyleConfig Find(IReadOnlyList<StyleConfig>? own, string? id) =>
        id is null ? Default
            : BuiltIn.FirstOrDefault(s => s.Id == id) ?? own?.FirstOrDefault(s => s.Id == id) ?? Default;
}
