using System.Text.Json.Serialization;
using DCCRailway.Common.Types;
using DCCRailway.Controller.Connections.Config;

namespace DCCRailway.Service.Config;

public sealed record RailwayConfig {
    public string? Name { get; init; }
    public IReadOnlyList<ConnectionConfig> Connections { get; init; } = [];
    public string? DefaultThrottleConnection { get; init; }
    public IReadOnlyList<LocoConfig> Locos { get; init; } = [];
    public IReadOnlyList<TurnoutConfig> Turnouts { get; init; } = [];
    public IReadOnlyList<LightConfig> Lights { get; init; } = [];
    public IReadOnlyList<SensorConfig> Sensors { get; init; } = [];
    public IReadOnlyList<BlockConfig> Blocks { get; init; } = [];
    public IReadOnlyList<SignalSystemConfig> SignalSystems { get; init; } = [];
    public IReadOnlyList<MastConfig> Signals { get; init; } = [];
    public IReadOnlyList<RouteConfig> Routes { get; init; } = [];

    /// <summary>The throttle looks the layout defines (<c>throttles.json</c>), beside <see cref="ThrottleLooks.BuiltIn"/>.</summary>
    public IReadOnlyList<ThrottleConfig> Throttles { get; init; } = [];

    /// <summary>The lines the plan draws track in (<c>lines.json</c>); empty means <see cref="LineConfig.Defaults"/>.</summary>
    public IReadOnlyList<LineConfig> Lines { get; init; } = [];

    /// <summary>The rolling stock (<c>stock.json</c>).</summary>
    public IReadOnlyList<StockConfig> Stock { get; init; } = [];

    /// <summary>The trains (<c>trains.json</c>): locos and stock, in order.</summary>
    public IReadOnlyList<TrainConfig> Trains { get; init; } = [];

    /// <summary>The layout's own styles (<c>styles.json</c>), beside <see cref="Styles.BuiltIn"/>.</summary>
    public IReadOnlyList<StyleConfig> Styles { get; init; } = [];

    /// <summary>The turntables (<c>turntables.json</c>); none when the layout has no file.</summary>
    public IReadOnlyList<TurntableConfig> Turntables { get; init; } = [];

    /// <summary>The lines in use: the built-in lines (<see cref="LineConfig.Defaults"/>), each replaced by the layout's own line of the same id, then the layout's other lines.</summary>
    [JsonIgnore]
    public IReadOnlyList<LineConfig> EffectiveLines => LineConfig.Effective(Lines);

    /// <summary>The panels (<c>panels/*.json</c>, one file each).</summary>
    public IReadOnlyList<PanelConfig> Panels { get; init; } = [];

    /// <summary>How the plan shows state (<c>display</c> in <c>railway.json</c>); null, or a null field, means the default.</summary>
    public DisplayConfig? Display { get; init; }

    /// <summary>
    /// The pause, in milliseconds, between one turnout and the next when a route is set (kept in <c>railway.json</c>); a
    /// route's own <see cref="RouteConfig.StepMs"/> overrides it. 0 or more.
    /// </summary>
    public int RouteStepMs { get; init; } = DefaultRouteStepMs;

    public const int DefaultRouteStepMs = 250;

    /// <summary>
    /// The port dcc-server listens on, from <c>railway.json</c> (optional; 1 to 65535). Read only when the server starts:
    /// <c>--urls</c> and <c>--port</c> win over it, and with none of them the server's default (80) applies.
    /// </summary>
    public int? Port { get; init; }

    /// <summary>
    /// Rule-book files (<c>*.rules</c>); relative paths are taken from <see cref="BaseDirectory"/>. When loaded from a
    /// folder, this is every <c>rules/*.rules</c> file in it.
    /// </summary>
    public IReadOnlyList<string> RuleBooks { get; init; } = [];

    /// <summary>
    /// Rule-book texts by path as in <see cref="RuleBooks"/>: read by <c>RuleLibrary.Load</c> in
    /// place of the file. <c>ConfigStore</c> keeps the text of every running book of a folder here, so an edited book
    /// is checked before it is written, and a file changed by hand isn't picked up until a restart. Not read from JSON.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, string> RuleBookTexts { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Each rule book's declared name (<c>book "name"</c>, any case) → its path as in <see cref="RuleBooks"/>. Filled in on
    /// load for the books that could be read and declare a name; kept up to date by <c>ConfigEdits.Apply</c>. Not read from JSON.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, string> RuleBookFiles { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>The directory of the config file it was loaded from ("" when built in code); not read from JSON.</summary>
    [JsonIgnore]
    public string BaseDirectory { get; init; } = "";

    /// <summary>
    /// The header of each settings or list file that has one, by file name (<c>railway.json</c>, <c>turnouts.json</c>, ...):
    /// the comments and blank lines before its opening brace, exactly as read (<c>ConfigFolder.Header</c>), after a
    /// U+FEFF if the file began with a UTF-8 byte order mark (so a file that had one keeps it). Written back before the
    /// file's JSON every time the file is written. A single file's header is kept as <c>railway.json</c>'s,
    /// which is where <c>config split</c> puts it. Not read from JSON.
    /// </summary>
    [JsonIgnore]
    public IReadOnlyDictionary<string, string> FileHeaders { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>True when loaded from a config folder (one file per kind); not read from JSON.</summary>
    [JsonIgnore]
    public bool IsFolder { get; init; }
}

/// <summary>A loco. <c>Long</c> forces a long (4-digit) DCC address for numbers below 128; 128 and up are always long.</summary>
public sealed record LocoConfig(string Id, int Address, string? Connection, bool Long = false) {
    /// <summary>The DCC address: long if <see cref="Long"/> or 128 and up, else short.</summary>
    public DCCAddress DccAddress() => new(Address, Long || Address >= 128 ? DCCAddressType.Long : DCCAddressType.Short);

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }

    /// <summary>Roster: the loco's display name (optional).</summary>
    public string? Name { get; init; }

    /// <summary>Roster: the railroad it belongs to, e.g. "UP" (optional).</summary>
    public string? Road { get; init; }

    /// <summary>Roster: the road number, e.g. "4014" (optional). Written as <c>number</c>.</summary>
    [JsonPropertyName("number")]
    public string? RoadNumber { get; init; }

    /// <summary>Roster: the decoder functions worth naming (optional).</summary>
    public IReadOnlyList<LocoFunction>? Functions { get; init; }

    /// <summary>Roster: an image path, relative to the config folder (optional). A missing file is only a warning.</summary>
    public string? Image { get; init; }

    /// <summary>Roster: words to filter by, e.g. "diesel", "DCC sound" (optional). Each is non-blank and listed once, ignoring case.</summary>
    public IReadOnlyList<string>? Tags { get; init; }

    /// <summary>Roster: whose loco it is (optional).</summary>
    public string? Owner { get; init; }

    /// <summary>Roster: the period it belongs to, e.g. "1960s" (optional).</summary>
    public string? Era { get; init; }

    /// <summary>Roster: the decoder fitted, e.g. "ESU LokSound 5" (optional, omitted from the file when absent).</summary>
    public string? Decoder { get; init; }

    /// <summary>Roster: free text such as "In service" or "In the shop" (optional).</summary>
    public string? Status { get; init; }

    /// <summary>
    /// The function number for <paramref name="numberOrLabel"/>: the number itself if it is all digits, otherwise the number of
    /// the function whose label matches (ignoring case). Null if neither.
    /// </summary>
    public int? FunctionNumber(string numberOrLabel) {
        numberOrLabel = numberOrLabel?.Trim() ?? "";
        if (numberOrLabel.Length == 0) return null;
        if (numberOrLabel.All(char.IsAsciiDigit)) return int.TryParse(numberOrLabel, out var n) ? n : null;
        return Functions?.FirstOrDefault(f => string.Equals(f.Label.Trim(), numberOrLabel, StringComparison.OrdinalIgnoreCase))?.Number;
    }
}

/// <summary>A named decoder function of a roster loco (0-28). <c>Momentary</c> functions are on only while held.</summary>
public sealed record LocoFunction(int Number, string Label, bool Momentary = false) {
    /// <summary>The icon its button shows, one of <see cref="FunctionIcons.Names"/> (optional).</summary>
    public string? Icon { get; init; }

    /// <summary>Whether the key is in the throttle's Favourites (★ on the loco's page); omitted from the file when not.</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool Favourite { get; init; }
}

/// <summary>One turnout of a route and the position the route sets it to: "normal" or "thrown".</summary>
public sealed record RouteTurnout(string Turnout, string Position) {
    /// <summary><c>normal</c> → closed, <c>thrown</c> → thrown (any case, trimmed); null for anything else.</summary>
    public DCCTurnoutState? State() => Position?.Trim().ToLowerInvariant() switch {
        "normal" => DCCTurnoutState.Closed,
        "thrown" => DCCTurnoutState.Thrown,
        _        => null
    };
}

/// <summary>A route: a named set of turnouts, each with the position the route sets it to.</summary>
public sealed record RouteConfig(string Id, IReadOnlyList<RouteTurnout> Turnouts) {
    /// <summary>Display text (optional).</summary>
    public string? Name { get; init; }

    /// <summary>The part of the layout it belongs to, e.g. "Yard" (optional); the Status board groups by it.</summary>
    public string? Area { get; init; }

    /// <summary>A heading to list it under within its area, e.g. "Chelsea Yard ladder" (optional).</summary>
    public string? Group { get; init; }

    /// <summary>Where the route starts, as text for people (optional).</summary>
    public string? From { get; init; }

    /// <summary>Where the route ends, as text for people (optional).</summary>
    public string? To { get; init; }

    /// <summary>The pause between turnouts when this route is set, overriding <see cref="RailwayConfig.RouteStepMs"/> (optional; 0 or more).</summary>
    public int? StepMs { get; init; }

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }
}

public record AddressedConfig(string Id, string Connection, int Address) {
    /// <summary>A display name (optional, omitted from the file when absent).</summary>
    public string? Name { get; init; }

    /// <summary>The part of the layout it belongs to, e.g. "Yard" (optional); the Status board groups by it.</summary>
    public string? Area { get; init; }

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }
}

/// <summary>
/// A turnout. <c>Startup</c> is the position the service commands once connected: "normal" (closed), "thrown" or "none".
/// <c>Feedback</c> is a sensor id, or "cab:pin" on the turnout's connection, that reports the position (active = thrown,
/// unless <c>FeedbackInvert</c>). <c>FeedbackSettleMs</c> is how long the sensor must keep agreeing with a command before
/// the position is trusted (contact bounce).
/// </summary>
public sealed record TurnoutConfig(string Id, string Connection, int Address, string Startup = "normal", string? Feedback = null,
    bool FeedbackInvert = false, int FeedbackSettleMs = 500) : AddressedConfig(Id, Connection, Address) {
    /// <summary>The position to command at start: closed for "normal", thrown for "thrown"; null for "none" or anything else.</summary>
    public DCCTurnoutState? StartupState() => Startup?.Trim().ToLowerInvariant() switch {
        "normal" => DCCTurnoutState.Closed,
        "thrown" => DCCTurnoutState.Thrown,
        _        => null
    };

    /// <summary>Whether the plan shows its number or name: true, false, or null for the layout's choice (<see cref="DisplayConfig.ShowLabels"/>).</summary>
    public bool? ShowLabel { get; init; }
}

public sealed record LightConfig(string Id, string Connection, int Address, bool Invert = false) : AddressedConfig(Id, Connection, Address);

/// <summary>Aiu is "cab:pin".</summary>
public sealed record SensorConfig(string Id, string Connection, int? Number, string? Aiu, string Kind = "occupancy") {
    /// <summary>A display name (optional, omitted from the file when absent).</summary>
    public string? Name { get; init; }

    /// <summary>The part of the layout it belongs to, e.g. "Yard" (optional); the Status board groups by it.</summary>
    public string? Area { get; init; }

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }

    /// <summary>The words this sensor reads in (optional): a sensor choice (<see cref="WordChoices.Sensor"/>), over the style's.</summary>
    public string? Words { get; init; }
}

public sealed record BlockConfig(string Id, IReadOnlyList<string> Sensors) {
    /// <summary>A display name (optional, omitted from the file when absent).</summary>
    public string? Name { get; init; }

    /// <summary>The part of the layout it belongs to, e.g. "Yard" (optional); the Status board groups by it.</summary>
    public string? Area { get; init; }

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }

    /// <summary>Whether the plan shows its number or name: true, false, or null for the layout's choice (<see cref="DisplayConfig.ShowLabels"/>).</summary>
    public bool? ShowLabel { get; init; }

    /// <summary>The block's length of track in millimetres (optional; more than 0). Kept for stopping distances later.</summary>
    public double? Length { get; init; }
}

/// <summary>Aspects: aspect, head, lamp, then "on", "off" or "flash".</summary>
public sealed record SignalSystemConfig(string Id, IReadOnlyDictionary<string, IReadOnlyDictionary<string, IReadOnlyDictionary<string, string>>> Aspects) {
    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }
}

/// <summary>
/// A signal mast. <c>System</c> names a signal system or a rule book. <c>Rules</c> (only when the system is a rule book)
/// drives the mast from a pattern of that book: the key <c>pattern</c> names the pattern, and every other key binds one
/// of its slots to a block, turnout or signal id.
/// </summary>
public sealed record MastConfig(string Id, string System, IReadOnlyList<HeadConfig> Heads, IReadOnlyDictionary<string, string>? Rules = null) {
    public const string PatternKey = "pattern";

    /// <summary>A display name (optional, omitted from the file when absent).</summary>
    public string? Name { get; init; }

    /// <summary>The part of the layout it belongs to, e.g. "Yard" (optional); the Status board groups by it.</summary>
    public string? Area { get; init; }

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }

    /// <summary>Whether the plan shows its number or name: true, false, or null for the layout's choice (<see cref="DisplayConfig.ShowLabels"/>).</summary>
    public bool? ShowLabel { get; init; }
}

/// <summary>A signal head. <c>Style</c> is null or "searchlight" (a lamp-outputs head with one lens: one colour at a time).</summary>
public sealed record HeadConfig(string Name, string Driver, string Connection, int? Address,
    IReadOnlyDictionary<string, int>? Aspects, IReadOnlyDictionary<string, int>? Lamps, int FlashPeriodMs = 1000, string? Style = null) {
    public const string Searchlight = "searchlight";

    /// <summary>True when <see cref="Style"/> is "searchlight" (any case).</summary>
    [JsonIgnore]
    public bool IsSearchlight => string.Equals(Style?.Trim(), Searchlight, StringComparison.OrdinalIgnoreCase);
}

/// <summary>
/// A turntable: its bays, each turned to by one accessory command on <see cref="Connection"/> (an address, Closed or Thrown)
/// or by setting a route. Where its bridge is comes from the last bay matched; a command station cannot say.
/// </summary>
public sealed record TurntableConfig(string Id) {
    /// <summary>A display name (optional).</summary>
    public string? Name { get; init; }

    /// <summary>The connection its bays' accessory commands go out on; needed when any bay has an address.</summary>
    public string? Connection { get; init; }

    /// <summary>Where it is on the layout, to group it (optional).</summary>
    public string? Area { get; init; }

    /// <summary>A note for people (optional). It never affects the railway.</summary>
    public string? Note { get; init; }

    /// <summary>How many stopping positions there are round the circle, evenly spaced (<see cref="TurntableSteps"/>; 2 to 72).</summary>
    public int Steps { get; init; } = TurntableSteps.DefaultSteps;

    /// <summary>Both ends of the bridge line up at a step (the far end is half way round), rather than one end only.</summary>
    public bool BothEnds { get; init; } = true;

    /// <summary>The steps that have a track, each numbered by its step.</summary>
    public IReadOnlyList<TurntableBay> Bays { get; init; } = [];
}

/// <summary>
/// A step of a turntable that has a track: <paramref name="Number"/> is the step (1 at the top, clockwise; its angle comes from
/// <see cref="TurntableSteps.Angle"/>). It is turned to by accessory <see cref="Address"/> set to <see cref="State"/>, or by
/// setting <see cref="Route"/> (one or the other), and its track joins block <see cref="Join"/> on the plan.
/// </summary>
public sealed record TurntableBay(int Number) {
    /// <summary>A display name, e.g. "Roundhouse 3" (optional).</summary>
    public string? Name { get; init; }

    /// <summary>The block its track joins on the plan (optional; the check lists a step with none).</summary>
    public string? Join { get; init; }

    /// <summary>The accessory address its command goes to (1 to 2044); null when a route turns to it.</summary>
    public int? Address { get; init; }

    /// <summary>What the accessory is set to: Closed or Thrown (written "closed" or "thrown").</summary>
    [JsonConverter(typeof(AccessoryStateConverter))]
    public DCCTurnoutState State { get; init; } = DCCTurnoutState.Closed;

    /// <summary>A route that turns to it; null when an address does.</summary>
    public string? Route { get; init; }
}

/// <summary>
/// A piece of rolling stock: a car, a coach, a caboose. Everything but the id is optional: its name, its type ("boxcar"), road
/// and road number, its length in millimetres (more than 0), tags to filter by, a picture and a note.
/// </summary>
public sealed record StockConfig(string Id) {
    /// <summary>A display name (optional).</summary>
    public string? Name { get; init; }

    /// <summary>What kind of car it is, e.g. "boxcar", "hopper", "caboose" (optional, free text).</summary>
    public string? Type { get; init; }

    /// <summary>The railroad it belongs to, e.g. "UP" (optional).</summary>
    public string? Road { get; init; }

    /// <summary>The road number, e.g. "40123" (optional). Written as <c>number</c>.</summary>
    [JsonPropertyName("number")]
    public string? RoadNumber { get; init; }

    /// <summary>Its length in millimetres (optional; more than 0).</summary>
    public double? Length { get; init; }

    /// <summary>Words to filter by (optional). Each is non-blank and listed once, ignoring case.</summary>
    public IReadOnlyList<string>? Tags { get; init; }

    /// <summary>An image path, relative to the config folder (optional). A missing file is only a warning.</summary>
    public string? Image { get; init; }

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }
}

/// <summary>
/// A train: <paramref name="Locos"/>, the lead loco first (more than one is a consist), and <paramref name="Stock"/> in order
/// from the locos back. A loco or a piece of stock is in at most one train.
/// </summary>
public sealed record TrainConfig(string Id, IReadOnlyList<string> Locos, IReadOnlyList<string> Stock) {
    /// <summary>The locos, lead first; empty when the file leaves them out.</summary>
    public IReadOnlyList<string> Locos { get; init; } = Locos ?? [];

    /// <summary>The stock in order; empty when the file leaves it out (a light engine).</summary>
    public IReadOnlyList<string> Stock { get; init; } = Stock ?? [];

    /// <summary>A display name (optional): what a block's train tag shows.</summary>
    public string? Name { get; init; }

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }
}

/// <summary>A line the plan draws track in: its colour (#RRGGBB or #RRGGBBAA) and width (1 to 20).</summary>
public sealed record LineConfig(string Id, string Color, int Width) {
    /// <summary>A display name (optional, omitted from the file when absent).</summary>
    public string? Name { get; init; }

    /// <summary>A note for people (optional, omitted from the file when absent). It never affects the railway.</summary>
    public string? Note { get; init; }

    /// <summary>
    /// The lines in use, given the layout's own (<paramref name="own"/>, null or empty for none): the built-in lines in their order,
    /// each replaced by an own line of the same id, then the own lines that are not built in, in their order. The built-ins are
    /// always there, so a layout that adds a line, or removes its own copy of a built-in, never strands a piece on a missing line.
    /// </summary>
    public static IReadOnlyList<LineConfig> Effective(IReadOnlyList<LineConfig>? own) {
        if (own is not { Count: > 0 }) return Defaults;
        var builtIn = Defaults.Select(d => own.FirstOrDefault(o => o.Id == d.Id) ?? d);
        return [.. builtIn, .. own.Where(o => Defaults.All(d => d.Id != o.Id))];
    }

    /// <summary>The built-in lines: two mains and a yard.</summary>
    public static readonly IReadOnlyList<LineConfig> Defaults = [
        new("main-1", "#2E7D32", 6) { Name = "Main line 1" },
        new("main-2", "#1565C0", 6) { Name = "Main line 2" },
        new("yard", "#6D4C41", 4) { Name = "Yard" }
    ];
}

/// <summary>
/// How the plan shows state, for the whole layout (<c>display</c> in <c>railway.json</c>). Each field is optional: null means
/// the default in <see cref="Defaults"/>.
/// </summary>
public sealed record DisplayConfig {
    /// <summary>The colour of an occupied block.</summary>
    public string? OccupiedColor { get; init; }

    /// <summary>How an occupied block is shown: <c>fill</c> or <c>outline</c>.</summary>
    public string? OccupiedStyle { get; init; }

    /// <summary>The colour of a set route. Not drawn since the 2026-12-21 look: the turnouts show a route. Kept so old files load.</summary>
    public string? RouteColor { get; init; }

    /// <summary>How a set route was shown: <c>centre-line</c> or <c>fill</c>. Not drawn since the 2026-12-21 look: the turnouts show a route. Kept so old files load.</summary>
    public string? RouteStyle { get; init; }

    /// <summary>How a turnout's leg that is not set was shown: <c>dim</c>, <c>hide</c> or <c>show</c>. Not drawn since the R2 plan: a turnout breaks the way it is not set. Kept so old files load.</summary>
    public string? UnsetLeg { get; init; }

    /// <summary>Whether the plan shows numbers and names; an item's own <c>showLabel</c> overrides it.</summary>
    public bool? ShowLabels { get; init; }

    /// <summary>The panel that is the whole-layout drawing (null: none). Renamed with the panel; it must name one.</summary>
    public string? WholeLayout { get; init; }

    public static readonly IReadOnlyList<string> OccupiedStyles = ["fill", "outline"];
    public static readonly IReadOnlyList<string> RouteStyles = ["centre-line", "fill"];
    public static readonly IReadOnlyList<string> UnsetLegs = ["dim", "hide", "show"];

    /// <summary>Every field at its default.</summary>
    public static readonly DisplayConfig Defaults = new() {
        OccupiedColor = "#F2B230", OccupiedStyle = "fill", RouteColor = "#FFFFFF", RouteStyle = "centre-line", UnsetLeg = "dim", ShowLabels = true
    };

    /// <summary>True when no field is set.</summary>
    [JsonIgnore]
    public bool IsEmpty => this == new DisplayConfig();

    /// <summary>A copy with each unset field at its default.</summary>
    public DisplayConfig Resolved() => new() {
        OccupiedColor = OccupiedColor ?? Defaults.OccupiedColor,
        OccupiedStyle = OccupiedStyle ?? Defaults.OccupiedStyle,
        RouteColor = RouteColor ?? Defaults.RouteColor,
        RouteStyle = RouteStyle ?? Defaults.RouteStyle,
        UnsetLeg = UnsetLeg ?? Defaults.UnsetLeg,
        ShowLabels = ShowLabels ?? Defaults.ShowLabels,
        WholeLayout = WholeLayout
    };
}
