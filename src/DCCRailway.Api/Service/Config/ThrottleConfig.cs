namespace DCCRailway.Service.Config;

/// <summary>
/// A throttle look the layout defines (<c>throttles.json</c>), beside the built-in ones (<see cref="ThrottleLooks.BuiltIn"/>).
/// <see cref="Cab"/> is <c>simple</c>, <c>diesel</c> or <c>functions</c> (R7b: only Stop and the function keys); the rest is optional and falls back to the cab's defaults.
/// </summary>
public sealed record ThrottleConfig(string Id, string Name, string Cab) {
    /// <summary>Diesel only: how many throttle notches the lever has above idle, 1 to 32 (default 8).</summary>
    public int? Notches { get; init; }

    /// <summary>Speed steps a second the brake takes off at full application, 1 to 126 (default 20).</summary>
    public int? BrakeRate { get; init; }

    /// <summary>Which controls it shows, from <see cref="ThrottleLooks.ControlNames"/>; always includes <c>stop</c> (default: the cab's).</summary>
    public IReadOnlyList<string>? Controls { get; init; }

    /// <summary>A note for people (optional). It never affects the railway.</summary>
    public string? Note { get; init; }
}

/// <summary>The cabs a look is built on, the controls it may show, and the two looks every layout has.</summary>
public static class ThrottleLooks {
    public const string Simple = "simple", Diesel = "diesel", Functions = "functions";
    public const int DefaultNotches = 8, DefaultBrakeRate = 20, MaxNotches = 32, MaxBrakeRate = 126;

    public static readonly IReadOnlyList<string> Cabs = [Simple, Diesel, Functions];

    /// <summary>Every control a look may show. <c>brake</c>, <c>horn</c> and <c>bell</c> are for a diesel cab only.</summary>
    public static readonly IReadOnlyList<string> ControlNames = ["speed", "direction", "stop", "functions", "brake", "horn", "bell"];

    /// <summary>The controls only a diesel cab has.</summary>
    public static readonly IReadOnlyList<string> DieselOnly = ["brake", "horn", "bell"];

    /// <summary>The looks every layout has, whatever <c>throttles.json</c> holds; a configured look may not take their ids.</summary>
    public static readonly IReadOnlyList<ThrottleConfig> BuiltIn = [
        new(Simple, "Simple", Simple) { Controls = DefaultControls(Simple) },
        new(Diesel, "Diesel cab", Diesel) { Notches = DefaultNotches, BrakeRate = DefaultBrakeRate, Controls = DefaultControls(Diesel) },
        new(Functions, "Functions", Functions) { Controls = DefaultControls(Functions) },
    ];

    /// <summary>The controls a cab shows when its look names none.</summary>
    public static IReadOnlyList<string> DefaultControls(string cab) =>
        cab switch {
            Diesel => ControlNames,
            Functions => ["stop", "functions"],
            _ => ["speed", "direction", "stop", "functions"]
        };
}

/// <summary>The icons a loco's function button may show (<see cref="LocoFunction.Icon"/>).</summary>
public static class FunctionIcons {
    public static readonly IReadOnlyList<string> Names =
        ["light", "horn", "bell", "sound", "mute", "coupler", "brake", "smoke", "fan", "dim", "shunt", "door", "generic"];
}
