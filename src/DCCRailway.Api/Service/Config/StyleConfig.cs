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

    /// <summary>The light set's exact colours (optional): the built-in styles carry the prototype's; worked out when absent.</summary>
    public StyleShades? Shades { get; init; }

    /// <summary>The words this style uses for states (optional): a choice per kind, Cobalt's where none (<see cref="WordChoices"/>).</summary>
    public StyleWords? Words { get; init; }

    /// <summary>How a set route is drawn on the plan: <c>band</c> (default), <c>line</c> or <c>none</c>.</summary>
    public string? RouteLook { get; init; }
}

/// <summary>
/// A style's light colours given exactly (the 2026-12-23 prototype's table): the heading bar, the accent's darker edge, the soft
/// fill, the selected fill and its ink, the soft edge, cards, the track and the soft (other) track. Each <c>#RRGGBB</c>.
/// </summary>
public sealed record StyleShades(string Topbar, string Edge, string Soft, string OnBg, string OnInk, string SoftEdge, string Card, string Track, string TrackSoft);

/// <summary>The words a style uses for states: one choice key per kind (<see cref="WordChoices"/>); null takes Cobalt's.</summary>
public sealed record StyleWords {
    public string? Turnout { get; init; }
    public string? Sensor { get; init; }
    public string? Block { get; init; }
    public string? Light { get; init; }
    public string? Power { get; init; }
    public string? NotKnown { get; init; }
}

/// <summary>
/// The words a style may use for states (prototype §6), per kind, in order: a key and its two words. For a turnout the first is
/// closed and the second thrown; for a sensor, block, light or power the first is on (active, occupied, lit, live), the second
/// off. Not known has one word, given twice.
/// </summary>
public static class WordChoices {
    public static readonly IReadOnlyList<(string Key, string On, string Off)> Turnout =
        [("closed-thrown", "Closed", "Thrown"), ("normal-reverse", "Normal", "Reverse"), ("straight-diverging", "Straight", "Diverging"), ("main-turnout", "Main", "Turnout")];
    public static readonly IReadOnlyList<(string Key, string On, string Off)> Sensor =
        [("on-off", "On", "Off"), ("occupied-free", "Occupied", "Free"), ("active-inactive", "Active", "Inactive"), ("high-low", "High", "Low")];
    public static readonly IReadOnlyList<(string Key, string On, string Off)> Block =
        [("occupied-free", "Occupied", "Free"), ("occupied-clear", "Occupied", "Clear"), ("busy-empty", "Busy", "Empty")];
    public static readonly IReadOnlyList<(string Key, string On, string Off)> Light = [("on-off", "On", "Off"), ("lit-dark", "Lit", "Dark")];
    public static readonly IReadOnlyList<(string Key, string On, string Off)> Power = [("on-off", "On", "Off"), ("live-dead", "Live", "Dead")];
    public static readonly IReadOnlyList<(string Key, string On, string Off)> NotKnown =
        [("not-known", "Not known", "Not known"), ("unknown", "Unknown", "Unknown"), ("question", "?", "?")];

    /// <summary>Cobalt's words (the prototype's table): every style's where it names none.</summary>
    public static readonly StyleWords Default = new() {
        Turnout = "closed-thrown", Sensor = "occupied-free", Block = "occupied-free", Light = "on-off", Power = "on-off", NotKnown = "not-known"
    };

    /// <summary><paramref name="key"/> when it is in <paramref name="list"/>; otherwise the list's first.</summary>
    public static string Pick(string? key, IReadOnlyList<(string Key, string On, string Off)> list) =>
        list.Any(c => c.Key == key) ? key! : list[0].Key;

    /// <summary>The choice <paramref name="key"/> names in <paramref name="list"/> (the first when it names none).</summary>
    public static (string Key, string On, string Off) Find(string? key, IReadOnlyList<(string Key, string On, string Off)> list) =>
        list.FirstOrDefault(c => c.Key == key) is { Key: not null } found ? found : list[0];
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

    /// <summary>How a set route is drawn: a soft band under it, its track in the accent's dark edge, or not at all.</summary>
    public const string Band = "band", Line = "line", None = "none";

    public static readonly IReadOnlyList<string> RouteLooks = [Band, Line, None];

    /// <summary>A style's dark mode setting; light when it has none (every style saved before there was one).</summary>
    public static string ModeOf(StyleConfig style) => style.Mode ?? Light;

    /// <summary>The styles every layout has, whatever <c>styles.json</c> holds; a layout's own style may not take their ids.</summary>
    public static readonly IReadOnlyList<StyleConfig> BuiltIn = [
        new("orange", "Signal orange", "#F26B1D", "#F5F3F1") {
            Radius = 8, Mode = Device, Words = WordChoices.Default, RouteLook = Band,
            Shades = new("#2A2420", "#B4460A", "#FFF0E6", "#FFE1CC", "#8A3406", "#F7C29F", "#FFFFFF", "#4A4440", "#BDB4AD")
        },
        new("cobalt", "Cobalt", "#2952E3", "#F2F4F8") {
            Radius = 8, Mode = Device, Words = WordChoices.Default, RouteLook = Band,
            Shades = new("#17202B", "#1B3BB0", "#EAF0FF", "#DCE6FF", "#142C85", "#B7C6F5", "#FFFFFF", "#3F4E63", "#A9B4C4")
        },
        new("heritage", "Heritage", "#1E6B4A", "#F4EFE4") {
            Radius = 8, CapitalHeadings = true, Mode = Device, Words = WordChoices.Default with { Turnout = "normal-reverse" }, RouteLook = Band,
            Shades = new("#16352A", "#134A33", "#E7F1EB", "#D3E7DB", "#0F3D2A", "#A8CBB7", "#FFFDF8", "#3B4A3F", "#B5B9A8")
        },
        new("transit", "Transit", "#0B7480", "#F1F5F6") {
            Map = Metro, TrackWest = "#C2255C", TrackEast = "#0B7480", Radius = 6, Glow = false, Shadows = false, Mode = Device,
            Words = WordChoices.Default, RouteLook = Band,
            Shades = new("#0E2A33", "#075159", "#E3F3F4", "#CBE9EB", "#06454C", "#9FD1D5", "#FFFFFF", "#0B7480", "#E39AB4")
        },
    ];

    /// <summary>The default style, Cobalt.</summary>
    public static StyleConfig Default => BuiltIn[1];

    /// <summary>The built-in or layout's own style with <paramref name="id"/>; Cobalt when there is none.</summary>
    public static StyleConfig Find(IReadOnlyList<StyleConfig>? own, string? id) =>
        id is null ? Default
            : BuiltIn.FirstOrDefault(s => s.Id == id) ?? own?.FirstOrDefault(s => s.Id == id) ?? Default;
}
