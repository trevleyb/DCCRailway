using DCCRailway.Service.Config;

namespace DCCRailway.Service.Api;

/// <summary>Builds a <see cref="RailwaySnapshot"/> from the running service (the snapshot records are wire types; this reads the service).</summary>
public static class RailwaySnapshots {
    /// <summary>The snapshot of the store's running service, at the store's current config version.</summary>
    public static RailwaySnapshot Of(ConfigStore store) {
        ArgumentNullException.ThrowIfNull(store);
        // The version first: if an edit lands between the reads, the snapshot is newer than its version, never older.
        var version = store.Version;
        var service = store.Service;
        // Read after the service: a switch moves the folder before it publishes the new service.
        var layout = store.ReadOnly ? null : new LayoutSnapshot(Path.GetFileName(Path.TrimEndingDirectorySeparator(store.Folder)), service.Config.Name);
        var throttles = store.Throttles.All();
        return Of(service, version) with { Layout = layout, Throttles = throttles.Count > 0 ? throttles : null };
    }

    /// <summary>The snapshot of <paramref name="service"/> (a bare service, for a single-file config), labelled with <paramref name="version"/>.</summary>
    public static RailwaySnapshot Of(RailwayService service, long version) {
        ArgumentNullException.ThrowIfNull(service);
        var config = service.Config;
        var state = service.State;

        var connections = config.Connections
            .Select(c => new ConnectionSnapshot(c.Id, c.Plugin, state.Connection(c.Id), state.Power(c.Id), state.ConnectionReason(c.Id), state.ConnectionVersion(c.Id))).ToList();

        var locos = config.Locos.Select(l => {
            var connection = l.Connection ?? config.DefaultThrottleConnection;
            var s = connection is null ? null : state.Loco(connection, l.DccAddress());
            return new LocoSnapshot(l.Id, connection, l.Address, s?.Speed, s?.Direction, s is null ? null : new Dictionary<int, bool>(s.Functions));
        }).ToList();

        var turnouts = config.Turnouts
            .Select(t => new TurnoutSnapshot(t.Id, t.Connection, t.Address, state.Turnout(t.Connection, t.Address), state.TurnoutPosition(t.Id))).ToList();

        var lights = config.Lights.Select(l => new LightSnapshot(l.Id, l.Connection, l.Address, state.Light(l.Connection, l.Address))).ToList();

        var sensors = config.Sensors.Select(s => {
            try {
                var number = ConfigLoader.SensorNumber(s);
                return new SensorSnapshot(s.Id, s.Connection, s.Aiu ?? number.ToString(), s.Kind, state.Sensor(s.Connection, number), false);
            } catch (FormatException) {
                return new SensorSnapshot(s.Id, s.Connection, s.Aiu ?? "?", s.Kind, null, true);
            }
        }).ToList();

        var blocks = config.Blocks.Select(b => new BlockSnapshot(b.Id, b.Sensors, state.Block(b.Id)) { Tag = state.BlockTag(b.Id) }).ToList();

        var systems = config.Signals.GroupBy(m => m.Id, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().System, StringComparer.Ordinal);
        var signals = service.Signals()
            .Select(x => {
                var sent = state.Mast(x.Mast);
                return new SignalSnapshot(x.Mast, systems.GetValueOrDefault(x.Mast, ""), sent ?? x.Aspect, x.Held, x.InStep, x.Aspect, sent);
            }).ToList();

        var routes = config.Routes.Select(r => new RouteSnapshot(r.Id, r.Name, service.RouteStateOf(r.Id))).ToList();

        var settings = new ConfigSnapshot(config.Name, config.DefaultThrottleConnection, config.RouteStepMs, config.Connections, config.Locos,
            config.Turnouts, config.Lights, config.Sensors, config.Blocks, config.SignalSystems, config.Signals, config.Routes) {
            Throttles = config.Throttles.Count > 0 ? config.Throttles : null,
            Lines = config.Lines.Count > 0 ? config.Lines : null,  // a client adds the built-ins: LineConfig.Effective
            Display = config.Display is { IsEmpty: false } d ? d : null, // as set; a client resolves it, so it can tell set from default
            Panels = config.Panels.Count > 0 ? config.Panels : null,
            Stock = config.Stock.Count > 0 ? config.Stock : null,
            Trains = config.Trains.Count > 0 ? config.Trains : null,
            Styles = config.Styles.Count > 0 ? config.Styles : null,
            Turntables = config.Turntables.Count > 0 ? config.Turntables : null
        };
        var readings = state.SensorReadings().Select(r => new SensorReading(r.Connection, r.Number, r.Active)).OrderBy(r => r.Connection).ThenBy(r => r.Number).ToList();
        return new RailwaySnapshot(settings, connections, locos, turnouts, lights, sensors, blocks, signals, routes, version) {
            Readings = readings.Count > 0 ? readings : null,
            Turntables = config.Turntables.Count > 0 ? config.Turntables.Select(t => new TurntableSnapshot(t.Id, service.TurntableBay(t.Id))).ToList() : null
        };
    }
}
