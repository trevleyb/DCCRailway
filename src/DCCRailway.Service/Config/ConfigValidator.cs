using DCCRailway.Controller.Connections.Config;
using DCCRailway.Controller.Connections.Plugins;
using DCCRailway.Controller.Connections.Services;
using DCCRailway.Service.Api;
using DCCRailway.Service.Rules;
using DCCRailway.Service.Signals;

namespace DCCRailway.Service.Config;

/// <summary>Problems found in a config: <see cref="Errors"/> stop the service from starting; <see cref="Warnings"/> do not.</summary>
public sealed record ConfigValidation(IReadOnlyList<ConfigMessage> ErrorItems, IReadOnlyList<string> Warnings) {
    /// <summary>The text of each of <see cref="ErrorItems"/>, in order.</summary>
    public IReadOnlyList<string> Errors { get; } = ConfigMessage.Texts(ErrorItems);
}

public static class ConfigValidator {
    public const string AspectDecoder = "aspect-decoder";

    /// <summary>The highest accessory address a turntable bay may send (NCE's, the lowest of the command stations here).</summary>
    public const int MaxAccessoryAddress = 2044;
    public const string LampOutputs = "lamp-outputs";

    /// <summary>The errors of <see cref="Check"/>.</summary>
    public static IReadOnlyList<string> Validate(RailwayConfig c, ConnectionPluginRegistry plugins, SignalDriverRegistry? signalDrivers = null) =>
        Check(c, plugins, signalDrivers).Errors;

    /// <summary>The layout's own styles: ids, names, colours, map, radius; text hard to read on the accent or background is a warning.</summary>
    private static void CheckStyles(IReadOnlyList<StyleConfig> styles, Action<string, string?, string?> fail, List<string> warnings) {
        var kind = ApiJson.KindPath(ConfigKind.Styles);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var style in styles) {
            void Fail(string text) => fail($"style '{style.Id}': {text}", kind, style.Id);
            if (string.IsNullOrWhiteSpace(style.Id)) {
                fail("a style needs an id", kind, null);
                continue;
            }
            if (!seen.Add(style.Id)) {
                fail($"duplicate style '{style.Id}'", kind, style.Id);
                continue;
            }
            if (Styles.BuiltIn.Any(b => b.Id == style.Id)) Fail($"'{style.Id}' is a built-in style");
            if (string.IsNullOrWhiteSpace(style.Name)) Fail("a style needs a name");
            void Colour(string field, string? value) {
                if (value is not null && !StyleColours.IsHex(value)) Fail($"{field} must be a colour like #2952E3, got '{value}'");
            }
            Colour("accent", style.Accent ?? "");
            Colour("background", style.Background ?? "");
            Colour("trackWest", style.TrackWest);
            Colour("trackEast", style.TrackEast);
            if (style.Map is { } map && !Styles.Maps.Contains(map)) Fail($"unknown map '{map}'; use lines or metro");
            if (style.Map != Styles.Metro && (style.TrackWest is not null || style.TrackEast is not null)) Fail("trackWest and trackEast are only for a metro map");
            if (style.Mode is { } mode && !Styles.Modes.Contains(mode)) Fail($"mode must be light, dark or device, got '{mode}'");
            if (style.Radius is < 0 or > Styles.MaxRadius) Fail($"radius must be 0 to {Styles.MaxRadius}, got {style.Radius}");
            if (style.RouteLook is { } look && !Styles.RouteLooks.Contains(look)) Fail($"routeLook must be band, line or none, got '{look}'");
            if (style.Shades is { } sh) {
                foreach (var (field, value) in new[] { ("topbar", sh.Topbar), ("edge", sh.Edge), ("soft", sh.Soft), ("onBg", sh.OnBg), ("onInk", sh.OnInk),
                                                        ("softEdge", sh.SoftEdge), ("card", sh.Card), ("track", sh.Track), ("trackSoft", sh.TrackSoft) })
                    if (!StyleColours.IsHex(value)) Fail($"shades {field} must be a colour like #2952E3, got '{value}'");
            }
            if (style.Words is { } w) {
                void Word(string field, string? key, IReadOnlyList<(string Key, string On, string Off)> list) {
                    if (key is not null && list.All(c => c.Key != key)) Fail($"words {field} must be one of {string.Join(", ", list.Select(c => c.Key))}, got '{key}'");
                }
                Word("turnout", w.Turnout, WordChoices.Turnout);
                Word("sensor", w.Sensor, WordChoices.Sensor);
                Word("block", w.Block, WordChoices.Block);
                Word("light", w.Light, WordChoices.Light);
                Word("power", w.Power, WordChoices.Power);
                Word("notKnown", w.NotKnown, WordChoices.NotKnown);
            }
            if (StyleColours.IsHex(style.Accent) && StyleColours.InkContrast(style.Accent) < StyleColours.Readable) {
                var ratio = StyleColours.Ratio(StyleColours.InkContrast(style.Accent));
                warnings.Add($"style '{style.Id}': text on the accent is hard to read ({ratio} to 1; 4.5 is needed)");
            }
            if (StyleColours.IsHex(style.Background) && StyleColours.TextContrast(style.Background) < StyleColours.Readable) {
                var ratio = StyleColours.Ratio(StyleColours.TextContrast(style.Background));
                warnings.Add($"style '{style.Id}': text on the background is hard to read ({ratio} to 1; 4.5 is needed)");
            }
        }
    }

    /// <summary>
    /// Validates <paramref name="c"/>. Each connection with a known plugin is also created (and disposed) as a dry run,
    /// so the plugin's own checks (adapter, options, pollers) are reported; plugin constructors do no I/O. The rule books
    /// are loaded from <see cref="RailwayConfig.RuleBooks"/> (texts held in memory from <see cref="RailwayConfig.RuleBookTexts"/>) and checked with the masts by <see cref="RuleConfigChecker"/>.
    /// </summary>
    /// <param name="signalDrivers">Known signal drivers; null for just the built-ins. Aspect mappings are only checked for built-ins.</param>
    /// <summary>
    /// The layout's throttle looks: ids are their own namespace (a look is never named by a rule), and may not be a built-in's.
    /// </summary>
    private static void CheckLooks(IReadOnlyList<ThrottleConfig> looks, Action<string, string?, string?> fail) {
        var kind = ApiJson.KindPath(ConfigKind.Throttles);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var look in looks) {
            void Fail(string text) => fail($"look '{look.Id}': {text}", kind, look.Id);
            if (!seen.Add(look.Id)) {
                fail($"duplicate look '{look.Id}'", kind, look.Id);
                continue;
            }
            if (ThrottleLooks.BuiltIn.Any(b => b.Id == look.Id)) Fail($"'{look.Id}' is a built-in look");
            if (string.IsNullOrWhiteSpace(look.Name)) Fail("a look needs a name");
            var diesel = look.Cab == ThrottleLooks.Diesel;
            if (!ThrottleLooks.Cabs.Contains(look.Cab)) Fail($"unknown cab '{look.Cab}'; use simple, diesel or functions");
            if (look.Notches is { } notches) {
                if (!diesel) Fail("notches are only for a diesel cab");
                else if (notches is < 1 or > ThrottleLooks.MaxNotches) Fail($"notches must be 1 to {ThrottleLooks.MaxNotches}, got {notches}");
            }
            if (look.BrakeRate is < 1 or > ThrottleLooks.MaxBrakeRate) Fail($"brakeRate must be 1 to {ThrottleLooks.MaxBrakeRate}, got {look.BrakeRate}");
            if (look.Controls is { } controls) {
                var listed = new HashSet<string>(StringComparer.Ordinal);
                foreach (var control in controls) {
                    if (!ThrottleLooks.ControlNames.Contains(control)) Fail($"unknown control '{control}'");
                    else if (!listed.Add(control)) Fail($"control '{control}' is listed twice");
                    else if (!diesel && ThrottleLooks.DieselOnly.Contains(control)) Fail($"control '{control}' is only for a diesel cab");
                }
                if (!listed.Contains("stop")) Fail("controls must include stop");
            }
        }
    }

    /// <summary>A colour as the plan takes it: <c>#RRGGBB</c> or <c>#RRGGBBAA</c>, hex digits in either case.</summary>
    public static bool IsColour(string? text) =>
        text is { Length: 7 or 9 } && text[0] == '#' && text.AsSpan(1).IndexOfAnyExcept("0123456789abcdefABCDEF") < 0;

    /// <summary>The layout's lines: ids are their own namespace; a colour and a width of 1 to 20.</summary>
    private static void CheckLines(IReadOnlyList<LineConfig> lines, Action<string, string?, string?> fail) {
        var kind = ApiJson.KindPath(ConfigKind.Lines);
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var line in lines) {
            if (!seen.Add(line.Id)) {
                fail($"duplicate line '{line.Id}'", kind, line.Id);
                continue;
            }
            if (line.Width is < 1 or > 20) fail($"line '{line.Id}': width must be 1 to 20, got {line.Width}", kind, line.Id);
            if (!IsColour(line.Color)) fail($"line '{line.Id}': colour '{line.Color}' is not #RRGGBB or #RRGGBBAA", kind, line.Id);
        }
    }

    /// <summary>The display settings: each style one of its choices, each colour a colour.</summary>
    private static void CheckDisplay(DisplayConfig? d, Action<string, string?, string?> fail) {
        if (d is null) return;
        void Choice(string field, string? value, IReadOnlyList<string> values) {
            if (value is not null && !values.Contains(value, StringComparer.Ordinal))
                fail($"display: {field} must be one of {string.Join(", ", values)}, got '{value}'", ConfigMessage.RailwayKind, null);
        }
        void Colour(string field, string? value) {
            if (value is not null && !IsColour(value)) fail($"display: {field} colour '{value}' is not #RRGGBB or #RRGGBBAA", ConfigMessage.RailwayKind, null);
        }
        Colour("occupiedColor", d.OccupiedColor);
        Choice("occupiedStyle", d.OccupiedStyle, DisplayConfig.OccupiedStyles);
        Colour("routeColor", d.RouteColor);
        Choice("routeStyle", d.RouteStyle, DisplayConfig.RouteStyles);
        Choice("unsetLeg", d.UnsetLeg, DisplayConfig.UnsetLegs);
    }

    public static ConfigValidation Check(RailwayConfig c, ConnectionPluginRegistry plugins, SignalDriverRegistry? signalDrivers = null) {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(plugins);
        var errors = new List<ConfigMessage>();
        void Fail(string text, string? kind, string? id) => errors.Add(new ConfigMessage(text, kind, id));
        static string K(ConfigKind kind) => ApiJson.KindPath(kind);
        // The messages name an item by its singular noun.
        static string Kind(string noun) => noun switch {
            "loco" => K(ConfigKind.Locos), "turnout" => K(ConfigKind.Turnouts), "light" => K(ConfigKind.Lights), "sensor" => K(ConfigKind.Sensors),
            "block" => K(ConfigKind.Blocks), "signal" => K(ConfigKind.Signals), "route" => K(ConfigKind.Routes),
            "stock" => K(ConfigKind.Stock), "train" => K(ConfigKind.Trains), "turntable" => K(ConfigKind.Turntables), _ => throw new ArgumentOutOfRangeException(nameof(noun))
        };
        var warnings = new List<string>();

        var connections = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var services = new Dictionary<string, IReadOnlyList<Type>>(StringComparer.OrdinalIgnoreCase);
        var listenOnly = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var listensTo = new List<(string Name, string ListensTo)>();
        foreach (var conn in c.Connections) {
            if (!connections.Add(conn.Name)) {
                Fail($"duplicate connection name '{conn.Name}'", K(ConfigKind.Connections), conn.Name);
                continue;
            }
            if (!plugins.TryGet(conn.Plugin, out var info)) {
                Fail($"connection '{conn.Name}': unknown plugin '{conn.Plugin}'", K(ConfigKind.Connections), conn.Name);
                continue;
            }
            services[conn.Name] = info.Services;
            if (info.ListenOnly) listenOnly.Add(conn.Name);
            // The plugin checks its own settings; a connection whose settings have problems is not tried.
            IConnectionSettings? settings;
            try {
                settings = plugins.Settings(conn);
            } catch (FormatException ex) {
                Fail($"connection '{conn.Name}': settings: {ex.Message}", K(ConfigKind.Connections), conn.Name);
                continue;
            }
            if (settings is not null) {
                var problems = settings.Problems();
                foreach (var problem in problems) Fail($"connection '{conn.Name}': {problem}", K(ConfigKind.Connections), conn.Name);
                foreach (var warning in settings.Warnings()) warnings.Add($"connection '{conn.Name}': {warning}");
                foreach (var key in plugins.UnreadSettings(conn)) warnings.Add($"connection '{conn.Name}': settings: '{key}' is not one of its settings, and is ignored");
                if (problems.Count > 0) continue;
                if (info.ListenOnly && settings is IListeningSettings { ListensTo: { Length: > 0 } heard }) listensTo.Add((conn.Name, heard));
            }
            if (DryRunCreate(plugins, conn) is { } reason) Fail($"connection '{conn.Name}': {reason}", K(ConfigKind.Connections), conn.Name);
        }

        // A listen-only connection hears one connection that can command: not itself, not another listener.
        foreach (var (name, heard) in listensTo) {
            if (string.Equals(name, heard, StringComparison.OrdinalIgnoreCase)) Fail($"connection '{name}' cannot listen to itself", K(ConfigKind.Connections), name);
            else if (!connections.Contains(heard)) Fail($"connection '{name}': listens to unknown connection '{heard}'", K(ConfigKind.Connections), name);
            else if (listenOnly.Contains(heard)) Fail($"connection '{name}' cannot listen to '{heard}', which only listens", K(ConfigKind.Connections), name);
        }

        if (c.DefaultThrottleConnection is { } d && !connections.Contains(d)) {
            Fail($"defaultThrottleConnection: unknown connection '{d}'", ConfigMessage.RailwayKind, null);
        }

        var ids = new Dictionary<string, string>(StringComparer.Ordinal); // id → the noun of the first item that has it
        void CheckId(string id, string noun) {
            if (ids.TryAdd(id, noun)) return;
            var first = ids[id];
            Fail($"duplicate id '{id}': {(first == noun ? $"another {noun}" : $"a {first}")} has it already", null, id);
        }
        void CheckBlank(string kind, string id, string field, string? value) {
            if (value is not null && value.Trim().Length == 0) Fail($"{kind} '{id}': {field} must not be blank; leave it out instead", Kind(kind), id);
        }
        void CheckStockAndTrains() {
            foreach (var s in c.Stock) {
                CheckId(s.Id, "car");
                foreach (var (field, value) in new[] { ("name", s.Name), ("type", s.Type), ("road", s.Road), ("number", s.RoadNumber) })
                    CheckBlank("stock", s.Id, field, value);
                if (s.Length is <= 0) Fail($"stock '{s.Id}': length must be more than 0, got {s.Length}", K(ConfigKind.Stock), s.Id);
                if (s.Tags is { } tags) {
                    var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var tag in tags) {
                        var t = tag?.Trim() ?? "";
                        if (t.Length == 0) Fail($"stock '{s.Id}': a tag is blank", K(ConfigKind.Stock), s.Id);
                        else if (!seen.Add(t)) Fail($"stock '{s.Id}': tag '{t.ToLowerInvariant()}' listed twice", K(ConfigKind.Stock), s.Id);
                    }
                }
                if (s.Image is { Length: > 0 } image && c.BaseDirectory.Length > 0 && !File.Exists(Path.Combine(c.BaseDirectory, image))) {
                    warnings.Add($"stock '{s.Id}': image '{image}' not found");
                }
            }
            var locoIds = c.Locos.Select(l => l.Id).ToHashSet(StringComparer.Ordinal);
            var stockIds = c.Stock.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
            var inTrain = new Dictionary<(string Noun, string Id), string>();
            foreach (var t in c.Trains) {
                CheckId(t.Id, "train");
                CheckBlank("train", t.Id, "name", t.Name);
                if (t.Locos.Count == 0) warnings.Add($"train '{t.Id}' has no loco");
                foreach (var (noun, list, known) in new[] { ("loco", t.Locos, locoIds), ("stock", t.Stock, stockIds) }) {
                    var listed = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var id in list) {
                        if (!known.Contains(id)) Fail($"train '{t.Id}': unknown {noun} '{id}'", K(ConfigKind.Trains), t.Id);
                        if (!listed.Add(id)) { Fail($"train '{t.Id}': {noun} '{id}' listed twice", K(ConfigKind.Trains), t.Id); continue; }
                        if (!inTrain.TryAdd((noun, id), t.Id))
                            Fail($"{noun} '{id}' is in trains '{inTrain[(noun, id)]}' and '{t.Id}'", K(ConfigKind.Trains), t.Id);
                    }
                }
            }
        }
        void CheckConnection(string kind, string id, string? conn) {
            if (conn is not null && !connections.Contains(conn)) Fail($"{kind} '{id}': unknown connection '{conn}'", Kind(kind), id);
            else if (conn is not null && listenOnly.Contains(conn)) Fail($"{kind} '{id}': connection '{conn}' only listens", Kind(kind), id);
        }
        // Only for known connections with a known plugin; unknown ones are reported above (and listen-only ones by CheckConnection).
        void CheckService(string kind, string id, string? conn, Type service) {
            if (conn is null || listenOnly.Contains(conn) || !services.TryGetValue(conn, out var offered) || offered.Contains(service)) return;
            Fail($"{kind} '{id}': connection '{conn}' does not support {ServiceName(service)}", Kind(kind), id);
        }

        foreach (var l in c.Locos) {
            CheckId(l.Id, "loco");
            CheckConnection("loco", l.Id, l.Connection);
            if (l.Address == EntityResolver.NoLocoAddress) {
                // An imported roster entry with no address yet: kept, but it cannot be driven until it has one.
                warnings.Add($"loco '{l.Id}': has no DCC address (0), so it cannot be driven until it has one");
            } else if (l.Address is < EntityResolver.MinLocoAddress or > EntityResolver.MaxLocoAddress) {
                Fail($"loco '{l.Id}': address must be {EntityResolver.MinLocoAddress}-{EntityResolver.MaxLocoAddress}, got {l.Address}", K(ConfigKind.Locos), l.Id);
            }
            CheckService("loco", l.Id, l.Connection ?? c.DefaultThrottleConnection, typeof(IThrottleService));
            if (l.Functions is { } functions) {
                var numbers = new HashSet<int>();
                var labels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var f in functions) {
                    if (f.Number is < 0 or > 28) Fail($"loco '{l.Id}': function number must be 0-28, got {f.Number}", K(ConfigKind.Locos), l.Id);
                    else if (!numbers.Add(f.Number)) Fail($"loco '{l.Id}': function {f.Number} listed twice", K(ConfigKind.Locos), l.Id);
                    var label = f.Label?.Trim() ?? "";
                    if (label.Length == 0) Fail($"loco '{l.Id}': function {f.Number} has no label", K(ConfigKind.Locos), l.Id);
                    else if (label.All(char.IsAsciiDigit)) Fail($"loco '{l.Id}': function label '{label}' must not be a number", K(ConfigKind.Locos), l.Id);
                    else if (!labels.Add(label)) Fail($"loco '{l.Id}': function label '{label.ToLowerInvariant()}' used twice", K(ConfigKind.Locos), l.Id);
                    if (f.Icon is { } icon && !FunctionIcons.Names.Contains(icon)) {
                        Fail($"loco '{l.Id}': function {f.Number} has unknown icon '{icon}'; use one of {string.Join(", ", FunctionIcons.Names)}", K(ConfigKind.Locos), l.Id);
                    }
                }
            }
            if (l.Tags is { } tags) {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var tag in tags) {
                    var t = tag?.Trim() ?? "";
                    if (t.Length == 0) Fail($"loco '{l.Id}': a tag is blank", K(ConfigKind.Locos), l.Id);
                    else if (!seen.Add(t)) Fail($"loco '{l.Id}': tag '{t.ToLowerInvariant()}' listed twice", K(ConfigKind.Locos), l.Id);
                }
            }
            if (l.Image is { Length: > 0 } image && c.BaseDirectory.Length > 0 && !File.Exists(Path.Combine(c.BaseDirectory, image))) {
                warnings.Add($"loco '{l.Id}': image '{image}' not found");
            }
        }
        var sensorIdSet = c.Sensors.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        var turnoutAddresses = new Dictionary<(string Connection, int Address), string>();
        foreach (var t in c.Turnouts) {
            CheckId(t.Id, "turnout");
            CheckConnection("turnout", t.Id, t.Connection);
            CheckBlank("turnout", t.Id, "name", t.Name);
            CheckBlank("turnout", t.Id, "area", t.Area);
            CheckService("turnout", t.Id, t.Connection, typeof(ITurnoutService));
            if (!turnoutAddresses.TryAdd((t.Connection.ToLowerInvariant(), t.Address), t.Id)) {
                Fail($"turnout '{t.Id}': connection '{t.Connection}' address {t.Address} is already turnout '{turnoutAddresses[(t.Connection.ToLowerInvariant(), t.Address)]}'", K(ConfigKind.Turnouts), t.Id);
            }
            // An aiu 'cab:pin' feedback is read from the turnout's own connection (a sensor id is checked as a sensor).
            if (t.Feedback is { } aiu && !sensorIdSet.Contains(aiu) && ConfigLoader.TryParseAiu(aiu, out _, out _)) {
                CheckService("turnout", t.Id, t.Connection, typeof(ISensorService));
            }
            if (t.StartupState() is null && !string.Equals(t.Startup?.Trim(), "none", StringComparison.OrdinalIgnoreCase)) {
                Fail($"turnout '{t.Id}': startup must be normal, thrown or none, got '{t.Startup}'", K(ConfigKind.Turnouts), t.Id);
            }
            if (t.FeedbackSettleMs <= 0) Fail($"turnout '{t.Id}': feedbackSettleMs must be more than 0, got {t.FeedbackSettleMs}", K(ConfigKind.Turnouts), t.Id);
            if (t.Feedback is { } feedback && !sensorIdSet.Contains(feedback) && !ConfigLoader.TryParseAiu(feedback, out _, out _)) {
                Fail($"turnout '{t.Id}': feedback '{feedback}' must be a sensor id or an aiu 'cab:pin'", K(ConfigKind.Turnouts), t.Id);
            }
        }
        foreach (var l in c.Lights) {
            CheckId(l.Id, "light");
            CheckConnection("light", l.Id, l.Connection);
            CheckBlank("light", l.Id, "name", l.Name);
            CheckBlank("light", l.Id, "area", l.Area);
            CheckService("light", l.Id, l.Connection, typeof(ILightService));
        }
        foreach (var s in c.Sensors) {
            CheckId(s.Id, "sensor");
            CheckConnection("sensor", s.Id, s.Connection);
            CheckBlank("sensor", s.Id, "name", s.Name);
            CheckBlank("sensor", s.Id, "area", s.Area);
            if (s.Number is null && s.Aiu is null) {
                Fail($"sensor '{s.Id}': needs a number or an aiu 'cab:pin'", K(ConfigKind.Sensors), s.Id);
            } else if (s.Number is null && !ConfigLoader.TryParseAiu(s.Aiu, out _, out _)) {
                Fail($"sensor '{s.Id}': aiu '{s.Aiu}' must be 'cab:pin' with cab and pin 1 or more", K(ConfigKind.Sensors), s.Id);
            }
            if (s.Words is { } words && WordChoices.Sensor.All(c => c.Key != words))
                Fail($"sensor '{s.Id}': words must be one of {string.Join(", ", WordChoices.Sensor.Select(c => c.Key))}, got '{words}'", K(ConfigKind.Sensors), s.Id);
            CheckService("sensor", s.Id, s.Connection, typeof(ISensorService));
        }
        foreach (var b in c.Blocks) {
            CheckId(b.Id, "block");
            CheckBlank("block", b.Id, "name", b.Name);
            CheckBlank("block", b.Id, "area", b.Area);
            if (b.Length is <= 0) Fail($"block '{b.Id}': length must be more than 0, got {b.Length}", K(ConfigKind.Blocks), b.Id);
        }
        foreach (var m in c.Signals) {
            CheckId(m.Id, "signal");
            CheckBlank("signal", m.Id, "name", m.Name);
            CheckBlank("signal", m.Id, "area", m.Area);
        }
        foreach (var r in c.Routes) CheckId(r.Id, "route");
        CheckStockAndTrains();
        CheckLooks(c.Throttles, Fail);
        CheckStyles(c.Styles, Fail, warnings);
        CheckLines(c.Lines, Fail);
        CheckDisplay(c.Display, Fail);
        if (c.Display?.WholeLayout is { } whole && c.Panels.All(p => p.Id != whole))
            Fail($"display: wholeLayout names no panel '{whole}'", ConfigMessage.RailwayKind, null);
        PanelChecker.Check(c, Fail);

        if (c.RouteStepMs < 0) Fail($"railway: routeStepMs must be 0 or more, got {c.RouteStepMs}", ConfigMessage.RailwayKind, null);
        if (c.Port is < 1 or > 65535) Fail($"railway: port must be from 1 to 65535, got {c.Port}", ConfigMessage.RailwayKind, null);
        var turnoutIds = c.Turnouts.Select(t => t.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var r in c.Routes) {
            if (r.Turnouts.Count == 0) Fail($"route '{r.Id}': has no turnouts", K(ConfigKind.Routes), r.Id);
            CheckBlank("route", r.Id, "area", r.Area);
            CheckBlank("route", r.Id, "group", r.Group);
            CheckBlank("route", r.Id, "from", r.From);
            CheckBlank("route", r.Id, "to", r.To);
            if (r.StepMs is < 0) Fail($"route '{r.Id}': stepMs must be 0 or more, got {r.StepMs}", K(ConfigKind.Routes), r.Id);
            var listed = new HashSet<string>(StringComparer.Ordinal);
            foreach (var t in r.Turnouts) {
                if (!turnoutIds.Contains(t.Turnout)) Fail($"route '{r.Id}': unknown turnout '{t.Turnout}'", K(ConfigKind.Routes), r.Id);
                else if (!listed.Add(t.Turnout)) Fail($"route '{r.Id}': turnout '{t.Turnout}' listed twice", K(ConfigKind.Routes), r.Id);
                if (t.State() is null) Fail($"route '{r.Id}': position must be normal or thrown, got '{t.Position}'", K(ConfigKind.Routes), r.Id);
            }
        }

        var sensorIds = c.Sensors.Select(s => s.Id).ToHashSet(StringComparer.Ordinal);
        foreach (var b in c.Blocks) {
            foreach (var s in b.Sensors) {
                if (!sensorIds.Contains(s)) Fail($"block '{b.Id}': unknown sensor '{s}'", K(ConfigKind.Blocks), b.Id);
            }
        }

        foreach (var system in c.SignalSystems) {
            foreach (var (aspect, heads) in system.Aspects) {
                foreach (var (head, lamps) in heads) {
                    foreach (var (lamp, state) in lamps) {
                        if (SignalMastController.ParseLamp(state) is null) {
                            Fail($"signal system '{system.Id}' aspect '{aspect}' head '{head}' lamp '{lamp}': state must be on, off or flash, got '{state}'", K(ConfigKind.SignalSystems), system.Id);
                        }
                    }
                }
            }
        }

        // A mast's system (a signal system or a rule book) is checked by RuleConfigChecker; the head mappings of a
        // rule-book mast are checked there too, for the aspects it can show.
        var systems = c.SignalSystems.GroupBy(s => s.Id).ToDictionary(g => g.Key, g => g.First(), StringComparer.Ordinal);
        foreach (var mast in c.Signals) {
            systems.TryGetValue(mast.System, out var system);

            foreach (var head in mast.Heads) {
                if (head.Connection is null) {
                    Fail($"signal '{mast.Id}' head '{head.Name}': no connection", K(ConfigKind.Signals), mast.Id);
                } else {
                    CheckConnection("signal", mast.Id, head.Connection);
                }
                var decoder = string.Equals(head.Driver, AspectDecoder, StringComparison.OrdinalIgnoreCase);
                var lampOutputs = string.Equals(head.Driver, LampOutputs, StringComparison.OrdinalIgnoreCase);
                var builtIn = decoder || lampOutputs;
                if (!(signalDrivers?.Contains(head.Driver) ?? builtIn)) {
                    Fail($"signal '{mast.Id}' head '{head.Name}': unknown driver '{head.Driver}'", K(ConfigKind.Signals), mast.Id);
                    continue;
                }
                if (decoder) {
                    CheckService("signal", mast.Id, head.Connection, typeof(ISignalService));
                    foreach (var (aspect, number) in head.Aspects ?? new Dictionary<string, int>()) {
                        if (number is not (>= 0 and <= 15 or 30 or 31)) {
                            Fail($"signal '{mast.Id}' head '{head.Name}': aspect '{aspect}' number must be 0-15, 30 or 31, got {number}", K(ConfigKind.Signals), mast.Id);
                        }
                    }
                } else if (lampOutputs) {
                    CheckService("signal", mast.Id, head.Connection, typeof(ILightService));
                }
                if (system is null || !builtIn) continue;

                foreach (var (aspect, heads) in system.Aspects) {
                    if (string.Equals(head.Driver, AspectDecoder, StringComparison.OrdinalIgnoreCase)) {
                        if (head.Aspects is null || !head.Aspects.Keys.Any(k => AspectNameComparer.Instance.Equals(k, aspect))) {
                            Fail($"signal '{mast.Id}' head '{head.Name}': no mapping for aspect '{aspect}'", K(ConfigKind.Signals), mast.Id);
                        }
                    } else if (heads.TryGetValue(head.Name, out var lampStates)
                               && lampStates.Keys.Any(lamp => head.Lamps is null || !head.Lamps.ContainsKey(lamp))) {
                        Fail($"signal '{mast.Id}' head '{head.Name}': no mapping for aspect '{aspect}'", K(ConfigKind.Signals), mast.Id);
                    }
                }
            }
        }

        void CheckTurntables() {
            var routeIds = c.Routes.Select(r => r.Id).ToHashSet(StringComparer.Ordinal);
            var blockIds = c.Blocks.Select(b => b.Id).ToHashSet(StringComparer.Ordinal);
            foreach (var t in c.Turntables) {
                CheckId(t.Id, "turntable");
                void TtFail(string text) => Fail($"turntable '{t.Id}': {text}", K(ConfigKind.Turntables), t.Id);
                CheckConnection("turntable", t.Id, t.Connection);
                if (t.Connection is { } tc && !listenOnly.Contains(tc) && services.TryGetValue(tc, out var offered) && !offered.Contains(typeof(ITurnoutService)))
                    TtFail($"connection '{tc}' cannot set accessories");
                CheckBlank("turntable", t.Id, "name", t.Name);
                CheckBlank("turntable", t.Id, "area", t.Area);
                if (t.Bays.Count == 0) warnings.Add($"turntable '{t.Id}' has no bays");
                var stepsOk = t.Steps is >= TurntableSteps.MinSteps and <= TurntableSteps.MaxSteps;
                if (!stepsOk) TtFail($"steps must be {TurntableSteps.MinSteps} to {TurntableSteps.MaxSteps}, got {t.Steps}");
                else if (t.BothEnds && t.Steps % 2 != 0) TtFail($"both ends need an even number of steps, got {t.Steps}");
                var numbers = new HashSet<int>();
                var sends = new Dictionary<string, int>(StringComparer.Ordinal);
                foreach (var b in t.Bays) {
                    if (b.Number < 1) { TtFail($"bay numbers start at 1, got {b.Number}"); continue; }
                    if (!numbers.Add(b.Number)) { TtFail($"bay {b.Number} listed twice"); continue; }
                    if (stepsOk && b.Number > t.Steps) TtFail($"bay {b.Number} is beyond its {t.Steps} steps");
                    if (b.Join is { } join) {
                        if (!blockIds.Contains(join)) TtFail($"bay {b.Number} joins unknown block '{join}'");
                    } else warnings.Add($"turntable '{t.Id}': step {b.Number}{(b.Name is { Length: > 0 } n ? $" ({n})" : "")} has a track but joins nothing on the plan");
                    if ((b.Address is null) == (b.Route is null)) { TtFail($"bay {b.Number} needs an address or a route, not both"); continue; }
                    string send;
                    if (b.Address is { } address) {
                        if (address is < 1 or > MaxAccessoryAddress) { TtFail($"bay {b.Number} address must be 1 to {MaxAccessoryAddress}, got {address}"); continue; }
                        if (t.Connection is null) { TtFail($"bay {b.Number} has an address but the turntable has no connection"); continue; }
                        if (turnoutAddresses.TryGetValue((t.Connection.ToLowerInvariant(), address), out var turnout))
                            warnings.Add($"turntable '{t.Id}': bay {b.Number} uses turnout '{turnout}''s address {address}");
                        send = $"a|{address}|{b.State}";
                    } else {
                        if (!routeIds.Contains(b.Route!)) { TtFail($"bay {b.Number}: unknown route '{b.Route}'"); continue; }
                        send = $"r|{b.Route}";
                    }
                    if (!sends.TryAdd(send, b.Number)) warnings.Add($"turntable '{t.Id}': bays {sends[send]} and {b.Number} send the same command; when it is seen from elsewhere, the wheel shows bay {Math.Min(sends[send], b.Number)}");
                }
            }
        }
        CheckTurntables();

        var rules = RuleConfigChecker.CheckItems(c, RuleLibrary.Load(c));
        errors.AddRange(rules.Errors);
        warnings.AddRange(rules.Warnings);

        return new ConfigValidation(errors, warnings);
    }

    /// <summary>Creates and disposes the connection; returns the plugin's error message, or null if it was created.</summary>
    private static string? DryRunCreate(ConnectionPluginRegistry plugins, ConnectionConfig config) {
        Controller.Connections.IConnection connection;
        try {
            connection = plugins.Create(config);
        } catch (Exception ex) {
            return Message(ex);
        }
        try {
            // Never connected, so this only stops the command queue.
            connection.DisposeAsync().AsTask().GetAwaiter().GetResult();
        } catch (Exception) {
            // a dry run that cannot be disposed is not a config problem
        }
        return null;
    }

    /// <summary>Without .NET's " (Parameter 'x')" suffix.</summary>
    private static string Message(Exception ex) {
        var message = ex.Message;
        if (ex is ArgumentException && message.IndexOf(" (Parameter '", StringComparison.Ordinal) is var cut and >= 0) message = message[..cut];
        return message;
    }

    /// <summary><c>IThrottleService</c> → <c>throttle</c>.</summary>
    public static string ServiceName(Type service) {
        ArgumentNullException.ThrowIfNull(service);
        var name = service.Name;
        if (name.Length > 1 && name[0] == 'I' && char.IsUpper(name[1])) name = name[1..];
        if (name.EndsWith("Service", StringComparison.Ordinal)) name = name[..^"Service".Length];
        return name.ToLowerInvariant();
    }
}
