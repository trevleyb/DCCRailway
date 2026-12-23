using DCCRailway.Controller.Connections.Config;
namespace DCCRailway.Service.Config;

/// <summary>
/// The one list of config fields that name another entity: what <see cref="ConfigEdits"/> rewrites on a rename. A new
/// field that names an entity is added here once (<see cref="Fields"/> is checked against the records by a test).
/// </summary>
public static class ReferenceMap {
    /// <summary>
    /// One field: its owner record and property, how to list its references and how to rewrite them for a rename.
    /// <c>Rewrite</c> returns the same instance when nothing named the renamed id.
    /// </summary>
    private sealed record Field(Type Owner, string Property,
        Func<RailwayConfig, IEnumerable<(ConfigKind Target, string Id, string Where)>> List,
        Func<RailwayConfig, RenameRecord, RailwayConfig> Rewrite);

    private static readonly Field[] All = [
        // A listen-only connection's settings name the connection it hears (settings.listensTo, any case).
        new(typeof(ConnectionConfig), nameof(ConnectionConfig.Settings),
            c => c.Connections.Where(x => ListensTo(x) is not null).Select(x => (ConfigKind.Connections, ListensTo(x)!, $"connection '{x.Id}' listensTo")),
            (c, r) => c with {
                Connections = Map(c.Connections, x => Names(r, ConfigKind.Connections, ListensTo(x)) ? x with { Settings = WithListensTo(x.Settings!.Value, r.NewId) } : x)
            }),

        new(typeof(RailwayConfig), nameof(RailwayConfig.DefaultThrottleConnection),
            c => c.DefaultThrottleConnection is { } d ? [(ConfigKind.Connections, d, "railway defaultThrottleConnection")] : [],
            (c, r) => Names(r, ConfigKind.Connections, c.DefaultThrottleConnection) ? c with { DefaultThrottleConnection = r.NewId } : c),

        new(typeof(DisplayConfig), nameof(DisplayConfig.WholeLayout),
            c => c.Display?.WholeLayout is { } w ? [(ConfigKind.Panels, w, "railway display wholeLayout")] : [],
            (c, r) => Names(r, ConfigKind.Panels, c.Display?.WholeLayout) ? c with { Display = c.Display! with { WholeLayout = r.NewId } } : c),

        new(typeof(LocoConfig), nameof(LocoConfig.Connection),
            c => c.Locos.Where(l => l.Connection is not null).Select(l => (ConfigKind.Connections, l.Connection!, $"loco '{l.Id}' connection")),
            (c, r) => c with { Locos = Map(c.Locos, l => Names(r, ConfigKind.Connections, l.Connection) ? l with { Connection = r.NewId } : l) }),

        new(typeof(TurnoutConfig), nameof(TurnoutConfig.Connection),
            c => c.Turnouts.Select(t => (ConfigKind.Connections, t.Connection, $"turnout '{t.Id}' connection")),
            (c, r) => c with { Turnouts = Map(c.Turnouts, t => Names(r, ConfigKind.Connections, t.Connection) ? t with { Connection = r.NewId } : t) }),

        // Feedback is a sensor id, or an aiu "cab:pin" read from the turnout's connection (not a reference).
        new(typeof(TurnoutConfig), nameof(TurnoutConfig.Feedback),
            c => c.Turnouts.Where(t => t.Feedback is { } f && (c.Sensors.Any(s => s.Id == f) || !ConfigLoader.TryParseAiu(f, out _, out _)))
                           .Select(t => (ConfigKind.Sensors, t.Feedback!, $"turnout '{t.Id}' feedback")),
            (c, r) => c with { Turnouts = Map(c.Turnouts, t => Names(r, ConfigKind.Sensors, t.Feedback) ? t with { Feedback = r.NewId } : t) }),

        new(typeof(LightConfig), nameof(LightConfig.Connection),
            c => c.Lights.Select(l => (ConfigKind.Connections, l.Connection, $"light '{l.Id}' connection")),
            (c, r) => c with { Lights = Map(c.Lights, l => Names(r, ConfigKind.Connections, l.Connection) ? l with { Connection = r.NewId } : l) }),

        new(typeof(SensorConfig), nameof(SensorConfig.Connection),
            c => c.Sensors.Select(s => (ConfigKind.Connections, s.Connection, $"sensor '{s.Id}' connection")),
            (c, r) => c with { Sensors = Map(c.Sensors, s => Names(r, ConfigKind.Connections, s.Connection) ? s with { Connection = r.NewId } : s) }),

        new(typeof(BlockConfig), nameof(BlockConfig.Sensors),
            c => c.Blocks.SelectMany(b => b.Sensors.Select(s => (ConfigKind.Sensors, s, $"block '{b.Id}' sensors"))),
            (c, r) => c with {
                Blocks = Map(c.Blocks, b => b.Sensors.Any(s => Names(r, ConfigKind.Sensors, s))
                    ? b with { Sensors = b.Sensors.Select(s => Names(r, ConfigKind.Sensors, s) ? r.NewId : s).ToList() }
                    : b)
            }),

        new(typeof(TrainConfig), nameof(TrainConfig.Locos),
            c => c.Trains.SelectMany(t => t.Locos.Select(l => (ConfigKind.Locos, l, $"train '{t.Id}' locos"))),
            (c, r) => c with {
                Trains = Map(c.Trains, t => t.Locos.Any(l => Names(r, ConfigKind.Locos, l))
                    ? t with { Locos = t.Locos.Select(l => Names(r, ConfigKind.Locos, l) ? r.NewId : l).ToList() }
                    : t)
            }),

        new(typeof(TrainConfig), nameof(TrainConfig.Stock),
            c => c.Trains.SelectMany(t => t.Stock.Select(s => (ConfigKind.Stock, s, $"train '{t.Id}' stock"))),
            (c, r) => c with {
                Trains = Map(c.Trains, t => t.Stock.Any(s => Names(r, ConfigKind.Stock, s))
                    ? t with { Stock = t.Stock.Select(s => Names(r, ConfigKind.Stock, s) ? r.NewId : s).ToList() }
                    : t)
            }),

        new(typeof(TurntableConfig), nameof(TurntableConfig.Connection),
            c => c.Turntables.Where(t => t.Connection is not null).Select(t => (ConfigKind.Connections, t.Connection!, $"turntable '{t.Id}' connection")),
            (c, r) => c with { Turntables = Map(c.Turntables, t => Names(r, ConfigKind.Connections, t.Connection) ? t with { Connection = r.NewId } : t) }),

        new(typeof(TurntableBay), nameof(TurntableBay.Route),
            c => c.Turntables.SelectMany(t => t.Bays.Where(b => b.Route is not null).Select(b => (ConfigKind.Routes, b.Route!, $"turntable '{t.Id}' bay {b.Number}"))),
            (c, r) => c with {
                Turntables = Map(c.Turntables, t => t.Bays.Any(b => Names(r, ConfigKind.Routes, b.Route))
                    ? t with { Bays = t.Bays.Select(b => Names(r, ConfigKind.Routes, b.Route) ? b with { Route = r.NewId } : b).ToList() }
                    : t)
            }),

        new(typeof(TurntableBay), nameof(TurntableBay.Join),
            c => c.Turntables.SelectMany(t => t.Bays.Where(b => b.Join is not null).Select(b => (ConfigKind.Blocks, b.Join!, $"turntable '{t.Id}' step {b.Number}"))),
            (c, r) => c with {
                Turntables = Map(c.Turntables, t => t.Bays.Any(b => Names(r, ConfigKind.Blocks, b.Join))
                    ? t with { Bays = t.Bays.Select(b => Names(r, ConfigKind.Blocks, b.Join) ? b with { Join = r.NewId } : b).ToList() }
                    : t)
            }),

        new(typeof(RouteConfig), nameof(RouteConfig.Turnouts),
            c => c.Routes.SelectMany(r => r.Turnouts.Select(t => (ConfigKind.Turnouts, t.Turnout, $"route '{r.Id}' turnouts"))),
            (c, r) => c with {
                Routes = Map(c.Routes, route => route.Turnouts.Any(t => Names(r, ConfigKind.Turnouts, t.Turnout))
                    ? route with { Turnouts = route.Turnouts.Select(t => Names(r, ConfigKind.Turnouts, t.Turnout) ? t with { Turnout = r.NewId } : t).ToList() }
                    : route)
            }),

        // A signal system or a rule book. Books are not renamed (SetRuleBook replaces them), so only systems are rewritten.
        new(typeof(MastConfig), nameof(MastConfig.System),
            c => c.Signals.Select(m => (ConfigKind.SignalSystems, m.System, $"signal '{m.Id}' system")),
            (c, r) => c with { Signals = Map(c.Signals, m => Names(r, ConfigKind.SignalSystems, m.System) ? m with { System = r.NewId } : m) }),

        new(typeof(HeadConfig), nameof(HeadConfig.Connection),
            c => c.Signals.SelectMany(m => m.Heads.Where(h => h.Connection is not null)
                                               .Select(h => (ConfigKind.Connections, h.Connection, $"signal '{m.Id}' head '{h.Name}' connection"))),
            (c, r) => c with {
                Signals = Map(c.Signals, m => m.Heads.Any(h => Names(r, ConfigKind.Connections, h.Connection))
                    ? m with { Heads = m.Heads.Select(h => Names(r, ConfigKind.Connections, h.Connection) ? h with { Connection = r.NewId } : h).ToList() }
                    : m)
            }),

        // Every key but "pattern" binds a slot to a block, turnout or signal. Entity ids are unique across kinds, so the
        // id says which; an id that names none of them is listed as a block (the checker reports it).
        new(typeof(MastConfig), nameof(MastConfig.Rules),
            c => c.Signals.SelectMany(m => Slots(m).Select(s => (SlotTarget(c, s.Value), s.Value, $"signal '{m.Id}' rules '{s.Key}'"))),
            (c, r) => r.Kind is not (ConfigKind.Blocks or ConfigKind.Turnouts or ConfigKind.Signals) ? c : c with {
                Signals = Map(c.Signals, m => Slots(m).Any(s => s.Value == r.OldId)
                    ? m with { Rules = m.Rules!.ToDictionary(e => e.Key, e => e.Key != MastConfig.PatternKey && e.Value == r.OldId ? r.NewId : e.Value) }
                    : m)
            }),

        // A panel's pieces: each field that names an item. Turnout pieces, turnout buttons and button actions name turnouts.
        PieceField(nameof(PieceConfig.Turnout), ConfigKind.Turnouts, p => p.Turnout, (p, id) => p with { Turnout = id }),
        PieceField(nameof(PieceConfig.Block), ConfigKind.Blocks, p => p.Block, (p, id) => p with { Block = id }),
        PieceField(nameof(PieceConfig.Signal), ConfigKind.Signals, p => p.Signal, (p, id) => p with { Signal = id }),
        PieceField(nameof(PieceConfig.Turntable), ConfigKind.Turntables, p => p.Turntable, (p, id) => p with { Turntable = id }),
        PieceField(nameof(PieceConfig.Route), ConfigKind.Routes, p => p.Route, (p, id) => p with { Route = id }),
        PieceField(nameof(PieceConfig.Panel), ConfigKind.Panels, p => p.Panel, (p, id) => p with { Panel = id }),
        PieceField(nameof(PieceConfig.Line), ConfigKind.Lines, p => p.Line, (p, id) => p with { Line = id }),

        new(typeof(PieceTurnoutAction), nameof(PieceTurnoutAction.Turnout),
            c => c.Panels.SelectMany(panel => panel.Pieces.SelectMany((p, i) => (p.Turnouts ?? [])
                .Select(a => (ConfigKind.Turnouts, a.Turnout, $"panel '{panel.Id}' piece {i + 1} turnouts")))),
            (c, r) => c with {
                Panels = Map(c.Panels, panel => panel with {
                    Pieces = Map(panel.Pieces, p => p.Turnouts is { } actions && actions.Any(a => Names(r, ConfigKind.Turnouts, a.Turnout))
                        ? p with { Turnouts = actions.Select(a => Names(r, ConfigKind.Turnouts, a.Turnout) ? a with { Turnout = r.NewId } : a).ToList() }
                        : p)
                } is var next && ReferenceEquals(next.Pieces, panel.Pieces) ? panel : next)
            }),
    ];

    /// <summary>Every field in the map, as owner record and property name.</summary>
    public static IReadOnlyList<(Type Owner, string Property)> Fields { get; } = All.Select(f => (f.Owner, f.Property)).ToList();

    /// <summary>How ids of a kind compare: connections without case (as the checker does), everything else exactly.</summary>
    public static StringComparer IdComparer(ConfigKind kind) =>
        kind == ConfigKind.Connections ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    /// <summary>Every reference in <paramref name="c"/>: the kind it names, the id, and where it is (for messages).</summary>
    public static IEnumerable<(ConfigKind Target, string Id, string Where)> References(RailwayConfig c) {
        ArgumentNullException.ThrowIfNull(c);
        return All.SelectMany(f => f.List(c));
    }

    /// <summary>
    /// Rewrites every reference to <paramref name="r"/>'s old id to its new id. The renamed entity itself is not changed.
    /// Lists with no reference to it are kept as the same instances.
    /// </summary>
    public static RailwayConfig RewriteAll(RailwayConfig c, RenameRecord r) {
        ArgumentNullException.ThrowIfNull(c);
        ArgumentNullException.ThrowIfNull(r);
        return All.Aggregate(c, (config, f) => f.Rewrite(config, r));
    }

    /// <summary>A field of <see cref="PieceConfig"/> that names an item of <paramref name="target"/>.</summary>
    private static Field PieceField(string property, ConfigKind target, Func<PieceConfig, string?> get, Func<PieceConfig, string, PieceConfig> set) =>
        new(typeof(PieceConfig), property,
            c => c.Panels.SelectMany(panel => panel.Pieces.Select((p, i) => (p, i)).Where(x => get(x.p) is not null)
                .Select(x => (target, get(x.p)!, $"panel '{panel.Id}' piece {x.i + 1} {char.ToLowerInvariant(property[0])}{property[1..]}"))),
            (c, r) => c with {
                Panels = Map(c.Panels, panel => Map(panel.Pieces, p => Names(r, target, get(p)) ? set(p, r.NewId) : p) is var pieces
                    && ReferenceEquals(pieces, panel.Pieces) ? panel : panel with { Pieces = pieces })
            });

    /// <summary>The connection a connection's settings say it hears (<c>listensTo</c>, any case); null for none.</summary>
    private static string? ListensTo(ConnectionConfig c) {
        if (c.Settings is not { ValueKind: System.Text.Json.JsonValueKind.Object } settings) return null;
        foreach (var p in settings.EnumerateObject()) {
            if (string.Equals(p.Name, "listensTo", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == System.Text.Json.JsonValueKind.String) return p.Value.GetString();
        }
        return null;
    }

    private static System.Text.Json.JsonElement WithListensTo(System.Text.Json.JsonElement settings, string id) {
        var node = System.Text.Json.Nodes.JsonObject.Create(settings)!;
        var key = node.Select(p => p.Key).First(k => string.Equals(k, "listensTo", StringComparison.OrdinalIgnoreCase));
        node[key] = id;
        return System.Text.Json.JsonSerializer.SerializeToElement(node);
    }

    private static bool Names(RenameRecord r, ConfigKind target, string? value) =>
        r.Kind == target && value is not null && IdComparer(target).Equals(value, r.OldId);

    private static IEnumerable<KeyValuePair<string, string>> Slots(MastConfig m) =>
        m.Rules?.Where(e => e.Key != MastConfig.PatternKey) ?? [];

    private static ConfigKind SlotTarget(RailwayConfig c, string id) =>
        c.Turnouts.Any(t => t.Id == id) ? ConfigKind.Turnouts
        : c.Signals.Any(m => m.Id == id) ? ConfigKind.Signals
        : ConfigKind.Blocks;

    /// <summary>The list with <paramref name="f"/> applied; the same instance if <paramref name="f"/> changed nothing.</summary>
    private static IReadOnlyList<T> Map<T>(IReadOnlyList<T> list, Func<T, T> f) where T : class {
        List<T>? changed = null;
        for (var i = 0; i < list.Count; i++) {
            var item = f(list[i]);
            if (ReferenceEquals(item, list[i])) continue;
            changed ??= [.. list];
            changed[i] = item;
        }
        return changed ?? list;
    }
}
